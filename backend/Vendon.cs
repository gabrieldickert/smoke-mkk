using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Scoping;
using Umbraco.Cms.Core.Services;

namespace SmokeMkk.Cms;

// Declaration order is the display and sort order of inventory items (docs/PLAN.md §4.2, §5); Other = no keyword matched.
public enum Category { Vape, Tobacco, Accessory, Drink, Snack, Other }

// Vendon's `GET machine/{id}/products` — only the fields docs/PLAN.md §4.2 reads; everything else is ignored.
// stock_id (R-B3) feeds only the product node's vendonIds field; read as a raw element like the slot number (Vendon.Int).
record VendonProducts([property: JsonPropertyName("result")] List<VendonProduct>? Result);
record VendonProduct(
    [property: JsonPropertyName("type")] string? Type,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("amount")] int Amount,
    [property: JsonPropertyName("amount_max")] int? AmountMax,
    [property: JsonPropertyName("selections")] List<VendonSelection>? Selections,
    [property: JsonPropertyName("stock_id")] JsonElement? StockId = null);
// price in EUR: 10 = 10,00 €, 2.5 = 2,50 €. selection = the slot number ("Wahlnummer", R-B2 / Pflichtenheft B7), read as a raw
// element because Vendon's JSON is untrusted: a number or a numeric string is kept, anything else dropped (Vendon.Int).
record VendonSelection(
    [property: JsonPropertyName("price")] decimal? Price,
    [property: JsonPropertyName("selection")] JsonElement? Selection);

// The poller's dictionary entry (docs/PLAN.md §4.2 "Vendon poll"): one machine's last list, still in Vendon's terms. Never sent
// as is — the §5.3 routes project it per request through the visibility rule and the L5 switches (Program.cs). VendonIds and
// the keyword Category stay on the server: the ids feed product.vendonIds, the category seeds product.category.
// R-B22 (B3): Stock and Capacity are the group's summed counts, kept in memory only so the routes can apply the threshold read
// at request time (AvailabilityAt). They never reach a DTO, a log line or an error: ignored by JSON, left out of ToString.
record MachineStock(int MachineId, DateTime? UpdatedAt, List<StockItem> Items);
record StockItem(string ProductKey, string Name, Category Category, [property: JsonIgnore] int Stock, [property: JsonIgnore] int Capacity,
    int? PriceCents, List<int> Selections, List<int> VendonIds)
{
    public Availability AvailabilityAt(int percent) => Vendon.Availability(Stock, Capacity, percent);
    public override string ToString() => ProductKey;
}

// docs/PLAN.md §4.2 "Stock traffic light" (B12): what visitors see instead of a stock count. Declaration order = sort order.
// Unknown (B13, "Stale stock"): set per request by the inventory route when the list is older than VENDON_STALE_MINUTES.
public enum Availability { Available, Low, SoldOut, Unknown }

// docs/PLAN.md §4.2 "Vendon poll" (B8). One loop for the whole fleet: every `interval`, fetch each published machine's stock
// list from Vendon sequentially and replace its entry in `stock`; the inventory route answers from that dictionary.
// Rebuild (R-B1): each pass reads the published `machine` nodes from Umbraco's published cache, so an editor's change acts on
// the next pass. The `settings` threshold is not read here since R-B22 (B3): the routes apply it per request to the counts
// the entries hold in memory.
// A failed fetch keeps the previous entry (stale beats empty); a failed pass never stops the loop.
// The key lives only in the named client's Authorization header (Program.cs): never logged, never in a URL.
// ponytail: 39 calls per pass around the clock; turn VENDON_POLL_SECONDS up if Vendon's quota complains, or fall back to
// the B7 on-demand proxy (git history, commit "B7").
// §5.17 NF11 (R-B26): every pass writes one SyncRun row (kind stock).
class VendonPoller(PublishedSite site, IHttpClientFactory http, ILogger<VendonPoller> log, TimeSpan interval,
    ConcurrentDictionary<int, MachineStock> stock, ProductNodes products, SyncRuns runs) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        log.LogInformation("Vendon poller started, interval {Interval} s.", interval.TotalSeconds);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PassAsync(stoppingToken);
                await Task.Delay(interval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)   // e.g. the database is down: log, wait, try again
            {
                log.LogWarning("Vendon pass failed: {Error}.", e.GetType().Name);
                try { await Task.Delay(interval, stoppingToken); } catch (OperationCanceledException) { return; }
            }
        }
    }

    async Task PassAsync(CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        var started = DateTime.UtcNow;
        var errors = new List<string>();
        var fetched = 0;
        try
        {
            var machines = site.Machines().Select(m => (m.Number, m.VendonId)).Distinct().OrderBy(m => m.Number).ToList();
            var client = http.CreateClient("vendon");
            foreach (var (id, vendonId) in machines)
            {
                var items = await FetchAsync(client, id, vendonId, errors, ct);
                if (items is null) continue;
                stock[id] = new MachineStock(id, items.Count == 0 ? null : DateTime.UtcNow, items);
                fetched++;
            }
            log.LogInformation("Vendon pass done: {Fetched}/{Machines} machines in {Elapsed:F1} s.", fetched, machines.Count, watch.Elapsed.TotalSeconds);
        }
        catch (Exception e) when (!ct.IsCancellationRequested) { errors.Add($"pass failed: {e.GetType().Name}"); throw; }
        finally { if (!ct.IsCancellationRequested) runs.Record(SyncRuns.Stock, started, errors.Count == 0, fetched, errors); }

        // §5.3: product nodes for new product keys, after the pass, over every list held (a machine whose fetch failed this
        // time still counts with its previous list). Own catch: a content-side failure never costs a stock refresh.
        try { products.Sync(stock.Values.SelectMany(s => s.Items)); }
        catch (Exception e) { log.LogWarning("Product nodes not synced: {Error}: {Message}", e.GetType().Name, e.Message); }
    }

    // null = this fetch failed (already logged); the caller keeps the previous entry.
    async Task<List<StockItem>?> FetchAsync(HttpClient client, int id, int vendonId, List<string> errors, CancellationToken ct)
    {
        try
        {
            using var response = await client.GetAsync($"machine/{vendonId}/products", ct);
            if (!response.IsSuccessStatusCode)
            {
                log.LogWarning("Vendon answered {StatusCode} for machine {MachineId}.", (int)response.StatusCode, id);
                errors.Add($"machine {id}: HTTP {(int)response.StatusCode}");
                return null;
            }
            var products = (await response.Content.ReadFromJsonAsync<VendonProducts>(ct))?.Result;
            if (products is null)
            {
                log.LogWarning("Vendon answered without a result list for machine {MachineId}.", id);
                errors.Add($"machine {id}: no result list");
                return null;
            }
            return Vendon.Map(products);
        }
        // R-B35: any failure of one machine (also an unexpected one in the mapping, e.g. an overflow from absurd counts) is
        // logged and skipped; the pass goes on with the next machine. A body over the client's 5 MB cap is an HttpRequestException.
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            log.LogWarning("Vendon request failed for machine {MachineId}: {Error}.", id, e.GetType().Name);
            errors.Add($"machine {id}: {e.GetType().Name}");
            return null;
        }
    }
}

static class Vendon
{
    // docs/PLAN.md §4.2 "Mapping of result[]" with the §5.2 changes (R-B2) and B6 (R-B3). Vendon lists one product under several
    // stock ids and slots on one machine, so rows are grouped by the folded cleaned name — the group's productKey (NF6), unique
    // within the list by construction: availability from the summed stock and capacity (B12), price the lowest, selections
    // every slot number of the group's rows, distinct and ascending (B7). B6 (§5.3): a row in a slot without a price counts,
    // and a group with no price at all keeps priceCents null ("ohne Preisangabe", never 0,00 €); a row in no slot at all
    // (no selections) is not in the machine and is ignored, as is a bookkeeping row (HiddenPrefixes, B10).
    // The counts stay in memory (StockItem.Stock/Capacity, B3 since R-B22): only the Availability value leaves the server
    // (B12), computed by the routes with the threshold of that request. The stock ids stay on the server too (NF6): they go
    // only into the product node's vendonIds. B6 (R-B22): a lowest price of 0,00 € or below is null as well, never 0.
    public static List<StockItem> Map(List<VendonProduct> products) =>
        products
            .Where(p => p.Type == "PRODUCT" && p.Name is not null && p.Selections is { Count: > 0 })
            .Select(p => (Name: CleanName(p.Name!), p.Amount, p.AmountMax, Selections: p.Selections!, StockId: Int(p.StockId),
                Prices: p.Selections!.Select(s => s.Price).OfType<decimal>().Where(PlausiblePrice).ToList()))
            .Where(p => p.Name.Length > 0 && !HiddenPrefixes.Any(h => p.Name.StartsWith(h, StringComparison.OrdinalIgnoreCase)))
            .GroupBy(p => Fold(p.Name), StringComparer.Ordinal)
            .Select(g => new StockItem(g.Key, g.First().Name, Categorize(g.First().Name),
                g.Sum(p => p.Amount), g.Sum(p => p.AmountMax > 0 ? p.AmountMax.Value : 0),
                g.SelectMany(p => p.Prices).ToList() is { Count: > 0 } prices && (int)Math.Round(prices.Min() * 100) is var cents and > 0 ? cents : null,
                g.SelectMany(p => p.Selections).Select(s => Int(s.Selection)).OfType<int>().Distinct().Order().ToList(),
                g.Select(p => p.StockId).OfType<int>().Distinct().Order().ToList()))
            .OrderBy(i => i.Category)
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    // R-B35: a selection price outside 0 … 100 000 € is treated as no price (untrusted input; the cents cast cannot overflow).
    public const decimal MaxPrice = 100_000m;
    static bool PlausiblePrice(decimal price) => price is >= 0 and <= MaxPrice;

    // docs/PLAN.md §5.3 "Visibility (B11 + L5)", in this order: the category's showProducts is the legal gate (nothing
    // overrides it) → the machine's hideHere → the machine's showHere → the product's hiddenGlobally.
    public static bool Visible(bool showProducts, bool hiddenHere, bool shownHere, bool hiddenGlobally) =>
        showProducts && !hiddenHere && (shownHere || !hiddenGlobally);

    // §5.3 seeded category names in category order; also the items of the `Produktkategorie` dropdown on `product`, which
    // stores the shown text (Umbraco 17's flexible dropdown takes no value/label pairs, the R-B2 finding).
    public static readonly (Category Key, string Name)[] CategoryNames =
        [(Category.Vape, "Vapes"), (Category.Tobacco, "Tabak"), (Category.Accessory, "Rauchzubehör"),
         (Category.Drink, "Drinks"), (Category.Snack, "Snacks"), (Category.Other, "Sonstiges")];

    // A stored category text → the key: the dropdown's German item or the key itself (`Vape` …), case-insensitive; else null.
    public static Category? ParseCategory(string? text) =>
        text is null ? null
        : CategoryNames.FirstOrDefault(c => c.Name.Equals(text, StringComparison.OrdinalIgnoreCase)) is { Name: not null } hit ? hit.Key
        : Enum.TryParse<Category>(text, true, out var key) && Enum.IsDefined(key) ? key : null;

    // Vendon's `selections[].selection` and `stock_id`: a JSON number or a numeric string → the int; anything else (letters, a
    // fraction, null, an object) → null, i.e. dropped. Never throws, so one odd row cannot fail a machine's whole list.
    public static int? Int(JsonElement? e) => e switch
    {
        { ValueKind: JsonValueKind.Number } n when n.TryGetInt32(out var i) => i,
        { ValueKind: JsonValueKind.String } t when int.TryParse(t.GetString()?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var i) => i,
        _ => null,
    };

    // docs/PLAN.md §4.2 "Stock traffic light" (B12), in this order: nothing left → SoldOut; capacity unknown → Available;
    // at or below `percent` of capacity → Low (integer maths, exactly at the threshold is Low); else Available (overstock too).
    // The threshold is the `settings` node's `stockLowPercent` (Pflichtenheft B3), read per request since R-B22.
    public static Availability Availability(int stock, int capacity, int percent) =>
        stock <= 0 ? Cms.Availability.SoldOut
        : capacity <= 0 ? Cms.Availability.Available
        : (long)stock * 100 <= (long)capacity * percent ? Cms.Availability.Low
        : Cms.Availability.Available;

    // settings.stockLowPercent: integer 1–99; empty or out of range → 45.
    public static int LowPercent(int? p) => p is >= 1 and <= 99 ? p.Value : 45;

    // settings.staleMinutes (B13): integer 1–1440; empty or out of range → 30.
    public static int StaleMinutes(int? m) => m is >= 1 and <= 1440 ? m.Value : 30;

    // The startup self-check — the one runnable check, no test project (docs/PLAN.md §10). A mismatch throws, so a broken rule
    // never serves a page. Pflichtenheft B2 cases at the default 45 % (no max → only Available or SoldOut), the R-B2 merge
    // rule, B6 (no price or 0 → null) and the §5.3 visibility precedence (Pflichtenheft B11 + L5). R-B22: one held entry
    // judged at two thresholds (B3 per request), whole-word keywords (B9) and the search fold (B10).
    public static void CheckAvailability()
    {
        (string Case, Availability Actual, Availability Expected)[] cases =
        [
            ("max 10 / stock 4", Availability(4, 10, 45), Cms.Availability.Low),
            ("max 10 / stock 0", Availability(0, 10, 45), Cms.Availability.SoldOut),
            ("max 10 / stock 5", Availability(5, 10, 45), Cms.Availability.Available),
            ("max 20 / stock 9", Availability(9, 20, 45), Cms.Availability.Low),
            ("max 10+10 / stock 3+5", Map([Row(3, 10), Row(5, 10)])[0].AvailabilityAt(45), Cms.Availability.Low),
            ("no max / stock 3", Map([Row(3, null)])[0].AvailabilityAt(45), Cms.Availability.Available),
            ("no max / stock 1", Map([Row(1, null)])[0].AvailabilityAt(45), Cms.Availability.Available),
            ("no max / stock 0", Map([Row(0, null)])[0].AvailabilityAt(45), Cms.Availability.SoldOut),
            ("max 10 / stock 5 at 80 %", Map([Row(5, 10)])[0].AvailabilityAt(80), Cms.Availability.Low),
            ("max 10 / stock 9 at 80 %", Map([Row(9, 10)])[0].AvailabilityAt(80), Cms.Availability.Available),
        ];
        var failed = cases.Where(c => c.Actual != c.Expected).Select(c => $"{c.Case}: {c.Actual}, expected {c.Expected}").ToList();

        // R-B2 merge rule, through the same JSON reader the poller uses: two rows of one product (one with the "SM:" prefix)
        // become one item with both slot numbers ascending — one sent as a string, one as a number, a non-numeric one
        // dropped — productKey = Fold(name), and both stock ids kept for vendonIds.
        const string twoRows = """
            {"result":[
              {"stock_id":7,"type":"PRODUCT","name":"SM: Red Bull","amount":2,"amount_max":10,"selections":[{"price":2.5,"selection":"12"}]},
              {"stock_id":3,"type":"PRODUCT","name":"Red Bull","amount":1,"amount_max":10,"selections":[{"price":2,"selection":3},{"price":2,"selection":"A1"}]},
              {"stock_id":9,"type":"PRODUCT","name":"Gratis Wasser","amount":1,"amount_max":10,"selections":[{"price":null,"selection":5}]},
              {"stock_id":11,"type":"PRODUCT","name":"Null Wasser","amount":1,"amount_max":10,"selections":[{"price":0,"selection":6},{"price":1,"selection":7}]}
            ]}
            """;
        var merged = Map(JsonSerializer.Deserialize<VendonProducts>(twoRows, JsonSerializerOptions.Web)!.Result!);
        // R-B35: prices outside 0 … 100 000 € are no price — a negative, an absurd and one just above the cap; the cap itself counts.
        const string ranges = """
            {"result":[
              {"stock_id":1,"type":"PRODUCT","name":"Huge","amount":1,"amount_max":10,"selections":[{"price":1e20,"selection":1}]},
              {"stock_id":2,"type":"PRODUCT","name":"Negative","amount":1,"amount_max":10,"selections":[{"price":-5,"selection":2},{"price":100000.01,"selection":3}]},
              {"stock_id":4,"type":"PRODUCT","name":"Mixed","amount":1,"amount_max":10,"selections":[{"price":-1,"selection":4},{"price":3.5,"selection":5}]},
              {"stock_id":5,"type":"PRODUCT","name":"Top","amount":1,"amount_max":10,"selections":[{"price":100000,"selection":6}]}
            ]}
            """;
        if (Map(JsonSerializer.Deserialize<VendonProducts>(ranges, JsonSerializerOptions.Web)!.Result!) is not
                [{ ProductKey: "huge", PriceCents: null }, { ProductKey: "mixed", PriceCents: 350 }, { ProductKey: "negative", PriceCents: null },
                 { ProductKey: "top", PriceCents: 10_000_000 }])
            failed.Add("price range: " + JsonSerializer.Serialize(Map(JsonSerializer.Deserialize<VendonProducts>(ranges, JsonSerializerOptions.Web)!.Result!)));

        if (merged is not [{ ProductKey: "gratis wasser", PriceCents: null }, { ProductKey: "null wasser", PriceCents: null },
                { ProductKey: "red bull", Name: "Red Bull", PriceCents: 200, Selections: [3, 12], VendonIds: [3, 7] } item]
            || item.ProductKey != Fold(item.Name))
            failed.Add("merge / no price: " + JsonSerializer.Serialize(merged));   // Stock/Capacity are [JsonIgnore]: no count in the message

        // B9 (R-B22, PM): substrings as before, only "cola" is a whole word — "chocolate" no longer hits it.
        (string Name, Category Expected)[] words =
        [
            ("Chocolate Chip Cookie", Category.Snack), ("Coca-Cola Zero", Category.Drink),
            ("Only Grams 600 Puffs 1ml - Cherry", Category.Vape), ("Elf Bar 600 - Cola", Category.Vape),
        ];
        failed.AddRange(words.Where(w => Categorize(w.Name) != w.Expected).Select(w => $"keyword '{w.Name}': {Categorize(w.Name)}, expected {w.Expected}"));

        // B10 (R-B22): kaese, käse, KÄSE (also decomposed) fold alike; ß → ss; other marks dropped.
        if (SearchFold("kaese") != "kaese" || SearchFold("käse") != "kaese" || SearchFold(" KÄSE ") != "kaese"
            || SearchFold("käse") != "kaese" || SearchFold("Straße") != "strasse" || SearchFold("Crème Brûlée") != "creme brulee")
            failed.Add("search fold");

        // §5.3 precedence: (showProducts, hideHere, showHere, hiddenGlobally) → visible.
        (bool, bool, bool, bool, bool)[] visibility =
        [
            (true, false, false, false, true),    // nothing set → as Vendon lists it
            (true, false, false, true, false),    // hidden globally → nowhere …
            (true, false, true, true, true),      // … except where the machine shows it anyway
            (true, true, false, false, false),    // hidden on this machine only
            (true, true, true, false, false),     // both machine lists: hideHere comes first
            (false, false, true, false, false),   // L5 gate off: nothing overrides it, not even showHere
            (false, false, false, false, false),
        ];
        failed.AddRange(visibility.Where(v => Visible(v.Item1, v.Item2, v.Item3, v.Item4) != v.Item5)
            .Select(v => $"visibility {v}: expected {v.Item5}"));

        if (failed.Count > 0) throw new InvalidOperationException("Vendon mapping check failed: " + string.Join("; ", failed));

        static VendonProduct Row(int amount, int? amountMax) =>
            new("PRODUCT", "Check", amount, amountMax, [new VendonSelection(1m, null)]);
    }

    // Vendon name → display name: leading "SM:" and surrounding whitespace removed, inner whitespace runs collapsed.
    public static string CleanName(string raw)
    {
        var n = raw.Trim();
        if (n.StartsWith("SM:", StringComparison.OrdinalIgnoreCase)) n = n[3..];
        return string.Join(' ', n.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    // The productKey (§5.3, NF6): accent- and case-insensitive. Not the search fold any more (R-B22): changing this would re-key
    // every product node with an umlaut, so it stays as the nodes were created.
    public static string Fold(string s) =>
        string.Concat(s.Normalize(NormalizationForm.FormD)
                .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark))
            .ToLowerInvariant().Trim();

    // docs/PLAN.md §5.13 B10 (R-B22): the search fold, applied to the query and to every name searched — lower-case,
    // ä → ae, ö → oe, ü → ue, ß → ss, then the remaining marks dropped; so kaese, käse and KÄSE find the same products.
    // FormC first, so a decomposed "a + ¨" folds like "ä".
    public static string SearchFold(string s) =>
        string.Concat(s.Normalize(NormalizationForm.FormC).ToLowerInvariant()
                .Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue").Replace("ß", "ss")
                .Normalize(NormalizationForm.FormD)
                .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark))
            .Trim();

    // docs/PLAN.md §4.2 "Category keywords" with §5.13 B9 (R-B22, PM): the first list with a substring hit on the lower-cased
    // name wins; none → Other. Only `cola` must be a whole word (\bcola\b), so "chocolate" no longer counts as a drink while
    // "Coca-Cola" still does. Only new product nodes get this category (product.category is the editor's, §5.3).
    public static Category Categorize(string name)
    {
        var n = name.ToLowerInvariant();
        foreach (var (category, keywords) in Keywords)
            if (keywords.Any(k => k == "cola" ? Cola.IsMatch(n) : n.Contains(k))) return category;
        return Category.Other;
    }

    static readonly Regex Cola = new(@"\bcola\b", RegexOptions.CultureInvariant);

    // ponytail: the rule is a substring list (`cola` a whole word since R-B22), not a brand database — it will misfile a few of the 2779 catalogue items
    // (`Smash - Schokolade` is a snack, `Gizeh - Hemp Grinder` an accessory, fine; an unknown brand lands in `Sonstiges`,
    // visibly). Upgrade path: the owner tags products in Vendon Cloud with the six category names, and the mapping reads
    // `stock.tags` instead — one function. A keyword change is a PM edit in docs/PLAN.md §4.2 first; this is a verbatim copy.
    // docs/PLAN.md §4.2 hide rule (B10): Vendon bookkeeping entries, not products (`Divers - Abverkauf Vapes mwst 19%`,
    // `Neues Produkt Us Snacks - Spirale Testen`). A new prefix is a PM edit in §4.2 first.
    static readonly string[] HiddenPrefixes = ["Divers", "Neues Produkt"];

    static readonly (Category, string[])[] Keywords =
    [
        (Category.Vape, ["elf", "pod", "liquid", "vape", "vozol", "crystal", "hqd", "lost mar", "flerbar", "innocigs", "k#rwa", "kurwa", "puff", "e-shisha", "ivg", "la fume", "device", "nikotinfrei", "mg/ml", "ske ", "187 stra"]),
        (Category.Accessory, ["gizeh", "filter", "papes", "paper", "blättchen", "tips", "feuerzeug", "clipper", "grinder", "kohle", "cocos", "phunnel", "mundstück", "schlauch", "kohlenzange", "ocb", "raw ", "actitube", "hemp", "jaysafe", "cones", "aufsatz", "steinkopf", "aluminium", "kondom", "billy boy", "durex", "gaskartusche", "lachgas", "exotic whip", "luftballon", "hygiene", "lip gloss", "pokemon", "booster", "cards", "bazooka", "pulver", "squeeze"]),
        (Category.Tobacco, ["tobacco", "tabak", "pablo", "siberia", "snus", "pouches", "zigarett", "velo", "dry base", "hookain", "shisha", "nameless", "hasso", "holster", "almassiva", "argileh", "banger", "adalya", "aino", "al-waha", "7 days", "savu", "shades", "loyal", "moe's", "nakhla", "o's", "o`s", "true passion", "fadi", "element", "electro smog", "blackburn", "dschinni", "aqma", "babos", "maridan", "legacy", "lenon", "zomo", "fatality", "feders", "gun shot", "hard-korn", "havanna", "extreme", "xschischa", "zed ", "hookah", "da vinci", "fog your law", "aqua mentha"]),
        (Category.Drink, ["cola", "fanta", "sprite", "spezi", "red bull", "monster", "energy", "energie", "wasser", "water", "tea", "tee", "eiskaffe", "coffee", "kaffee", "saft", "juice", "drink", "getränk", "0,33", "0,5", "0.33", "0,25", "ml)", "ml ", "dose", "bier", "heineken", "krombacher", "corona", "desperados", "astra", "schlapp", "mooser", "pepsi", "7up", "mezzo mix", "mountain dew", "dr pepper", "powerade", "gatored", "capri", "arizona", "snapple", "ramune", "lipton", "moloko", "28 black", "silberpfeil", "rockstar", "effect", "smirnoff", "gordon", "gin ", "vodka", "morgan", "pitu", "gorbatschow", "msk", "jim beam", "calypso", "kool aid", "hawaiin punch", "big red", "cream soda", "aloe vera", "durstlöscher", "schwip schwap", "starbucks", "mr. brown", "scooper", "hot blood", "dirttea", "prime", "alkohol", "bembel", "schorle", "apfelwein"]),
        (Category.Snack, ["chips", "haribo", "kitkat", "kit kat", "twix", "mars", "snickers", "bueno", "kinder", "milka", "oreo", "schoko", "riegel", "keks", "cookie", "candy", "gummy", "gum", "airwaves", "hubba", "skittles", "skittels", "sour patch", "warheads", "takis", "cheetos", "chipseetos", "pringles", "pringels", "nic nac", "nic nak", "erdn", "peanut", "nuts", "m&m", "reese", "hostess", "bauli", "croissant", "cake", "kuchen", "donut", "pocky", "pepero", "ramen", "samyang", "jerky", "bifi", "salami", "pickle", "lutscher", "lollipop", "chup", "hitschies", "maoam", "jelly", "nerds", "toblerone", "maltesers", "mikado", "hanuta", "pick up", "mr.tom", "mr. beast", "ferrero", "nestle", "nestel", "cerali", "stroopwafel", "willis", "pretzel", "brezel", "flipz", "sticks", "spongebob", "popping", "airheads", "jolly rancher", "schokobon", "country", "snack", "sweets", "koala", "smash", "kinderini", "hot chip", "salt chip", "sunflower", "treats", "barbebells", "ibis", "space", "zinger", "lebensmittel", "klopfer", "herr's", "chio", "funny frisch", "flic", "pig", "brain blasterz", "striking", "fresh drink - jelly"]),
    ];}

// docs/PLAN.md §5.3 "Product nodes are created by the backend": after each poll pass, one `product` node under `productList`
// per productKey that has no node yet (trashed ones count as existing), created and published in one scope, so the batch is
// one transaction and one cache refresh. lastSeen, vendonName and vendonIds are the backend's fields and are written at most
// once per product per Berlin day; the editor fields (node name after creation, displayName, category, image, hiddenGlobally)
// are never written after creation. A node with unpublished editor changes is only saved, never published, so the backend
// never publishes an editor's draft.
// The known keys come from one content-service read, repeated once a day (a deleted node is recreated by the next day);
// between those reads a pass costs no database query unless something is new or due.
// ponytail: one in-memory key map for ≈ 300–500 products; fine for thousands. The Pflichtenheft 5.2 limit stands: a product
// renamed in Vendon gets a new node, the old one keeps its last lastSeen.
class ProductNodes(IContentService content, IContentTypeService types, ICoreScopeProvider scopes, ILogger<ProductNodes> log)
{
    const int SuperUser = -1;
    readonly TimeZoneInfo berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
    Dictionary<string, (int Id, DateTime? LastSeen)>? known;
    DateTime knownOn;
    bool warned;

    public void Sync(IEnumerable<StockItem> items)
    {
        var now = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, berlin);
        var seen = items.GroupBy(i => i.ProductKey, StringComparer.Ordinal).ToDictionary(g => g.Key, g => (g.First().Name,
            g.First().Category, Ids: string.Join(",", g.SelectMany(i => i.VendonIds).Distinct().Order())), StringComparer.Ordinal);
        if (seen.Count == 0) return;

        var type = types.Get("product");
        var list = type is null ? null : content.GetRootContent().FirstOrDefault(c => c.ContentType.Alias == "productList");
        if (type is null || list is null)
        {
            if (!warned) log.LogWarning("Product nodes skipped: no product document type or productList node; is the seed done?");
            warned = true;
            return;
        }
        if (known is null || knownOn != now.Date) { known = Load(type.Id); knownOn = now.Date; }

        var watch = Stopwatch.StartNew();
        var due = seen.Keys.Where(k => known.TryGetValue(k, out var n) && !(n.LastSeen?.Date >= now.Date)).ToList();
        var missing = seen.Keys.Where(k => !known.ContainsKey(k)).ToList();
        if (missing.Count == 0 && due.Count == 0) return;

        using (var scope = scopes.CreateCoreScope())
        {
            foreach (var key in missing)
            {
                var (name, category, ids) = seen[key];
                var node = content.Create(name.Length > 255 ? name[..255] : name, list.Id, "product", SuperUser);
                node.SetValue("productKey", key);
                node.SetValue("vendonName", name);
                node.SetValue("vendonIds", ids);
                node.SetValue("lastSeen", now);
                node.SetValue("category", JsonSerializer.Serialize(new[] { Vendon.CategoryNames.First(c => c.Key == category).Name }));
                content.Save(node, SuperUser);
                var result = content.Publish(node, ["*"], SuperUser);
                if (!result.Success) throw new InvalidOperationException($"publishing product '{key}' failed: {result.Result}");
                known[key] = (node.Id, now);
            }
            foreach (var node in due.Count == 0 ? Enumerable.Empty<IContent>() : content.GetByIds(due.Select(k => known[k].Id)))
            {
                var key = node.GetValue<string>("productKey");
                if (key is null || !seen.TryGetValue(key, out var s) || node.Trashed) continue;
                var republish = node.Published && !node.Edited;   // read before SetValue: an editor's pending draft stays a draft
                node.SetValue("vendonName", s.Name);
                node.SetValue("vendonIds", s.Ids);
                node.SetValue("lastSeen", now);
                content.Save(node, SuperUser);
                if (republish) content.Publish(node, ["*"], SuperUser);
                known[key] = (node.Id, now);
            }
            foreach (var key in due) known[key] = (known[key].Id, now);   // trashed or re-keyed nodes: not again today
            scope.Complete();
        }
        log.LogInformation("Product nodes: {Created} created, {Updated} marked seen in {Elapsed:F1} s.", missing.Count, due.Count, watch.Elapsed.TotalSeconds);
    }

    // Every product node, published or not, trashed included: productKey → (id, lastSeen as stored, Berlin time).
    Dictionary<string, (int, DateTime?)> Load(int typeId)
    {
        var map = new Dictionary<string, (int, DateTime?)>(StringComparer.Ordinal);
        for (long page = 0, total = 1; page * 500 < total; page++)
            foreach (var node in content.GetPagedOfType(typeId, page, 500, out total, scopes.CreateQuery<IContent>()))   // an empty query = no filter
                if (node.GetValue<string>("productKey") is { Length: > 0 } key)
                    map.TryAdd(key, (node.Id, node.GetValue("lastSeen") as DateTime?));
        return map;
    }
}

// docs/PLAN.md §5.7 (R-B8 = Pflichtenheft ST7, "keine Doppelpflege") as changed by §5.14 (R-B23): Vendon is the source of the
// master data it owns. Every `interval` (5 min since R-B20; the first pass `firstDelay` = 2 min after start) this reads Vendon's
// location and machine lists through the poller's named client and writes the Vendon-owned fields — location: vendonLocationId,
// street, postalCode, city, lat, lng, vendonStatus; machine: number, vendonId, vendonName, vendonStatus. Those are Label
// (read-only) in the backoffice; every other field is the editor's. Since R-B23 the sync creates no node: an active [NN] Vendon
// machine without a machine node (trashed counts as known) is "unassigned" and kept in memory for the location editor's picker
// (LocationMachines below creates the node when an editor picks it). Nothing is ever published for the first time, deleted or
// unpublished; a node with an editor's pending draft is only saved, never published. Each changed value is logged at
// Information as `node · field · old → new`.
// Failure behaviour like the poller's: a failed or unreadable Vendon answer (403 included) skips the whole pass with one
// Warning and the next try is `interval` later — a partial list never marks anything as gone, and the unassigned list stays
// the last good one.
// ponytail: reads every location and machine node per pass (≈ 70); fine for thousands. A machine moved to another Vendon
// location is only logged (§5.7); moving nodes automatically comes when that happens often.
// R-B20 manual pass: ManualAsync runs one pass now for the backoffice button. One SemaphoreSlim(1) for both: the timer waits
// for a running manual pass, a manual request while any pass runs is turned away at once (busy). The timer is not reset.
// §5.17 NF11 (R-B26): every pass, timer or manual, writes one SyncRun row (kind masterdata).
class VendonSync(IHttpClientFactory http, IContentService content, IContentTypeService types, ICoreScopeProvider scopes,
    ILogger<VendonSync> log, TimeSpan firstDelay, TimeSpan interval, SyncRuns runs) : BackgroundService
{
    public const string StatusNew = "Neu aus Vendon – wartet auf Freigabe";
    public const string StatusGone = "In Vendon nicht mehr vorhanden";
    const int SuperUser = -1;
    const int PageSize = 100;
    readonly HashSet<string> logged = new(StringComparer.Ordinal);   // notes logged once per process
    readonly SemaphoreSlim gate = new(1, 1);   // one pass at a time, timer and manual
    // §5.14 unassigned machines of the last good pass (null before the first). `claimed` = numbers the picker has turned into
    // nodes since; they are left out until a pass sees their node (then the pass drops them from `claimed`).
    volatile List<Unassigned>? unassigned;
    readonly ConcurrentDictionary<int, byte> claimed = new();

    // One unassigned Vendon machine with what the picker needs to create its node and fill a new location (§5.14). Only Number,
    // Name and Address leave the server (UnassignedMachineDto); VendonId, the picture URL and the location stay here.
    public record Unassigned(int Number, string Name, string Address, int VendonId, string? PictureUrl, int? LocationId, decimal? Lat, decimal? Lng);

    // Sorted by number; [] before the first pass.
    public List<Unassigned> UnassignedMachines() => (unassigned ?? []).Where(u => !claimed.ContainsKey(u.Number)).ToList();
    public void Claim(int number) => claimed.TryAdd(number, 0);

    // Outcome of a manual pass: Busy = another pass is running; Changes = values written, null = skipped
    // because Vendon failed or answered nothing usable; Failed = the pass threw or the document types are missing.
    public record Outcome(bool Busy, int? Changes, bool Failed = false);

    // §5.7 "Vendon input": only these fields are read; every value is checked for its JSON type (untrusted input).
    record Page([property: JsonPropertyName("result")] List<JsonElement>? Result, [property: JsonPropertyName("paging")] Paging? Paging);
    record Paging([property: JsonPropertyName("total")] int? Total);
    record VLocation(int Id, string? Address, decimal? Lat, decimal? Lng);
    record VMachine(int Id, string Name, int? LocationId, bool Inactive, string? PictureUrl);
    public record Address(string Street, string PostalCode, string City);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        log.LogInformation("Vendon sync started, first pass in {Delay} s, then every {Interval} min.", firstDelay.TotalSeconds, interval.TotalMinutes);
        try
        {
            await Task.Delay(firstDelay, ct);
            while (true)
            {
                await gate.WaitAsync(ct);
                try { await PassAsync(ct); }
                catch (Exception e) when (!ct.IsCancellationRequested) { log.LogWarning("Vendon sync pass failed: {Error}: {Message}", e.GetType().Name, e.Message); }
                finally { gate.Release(); }
                await Task.Delay(interval, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    // The backoffice button (§5.7 "Manual pass"). Not cancelled by the request: a started pass finishes (each Vendon call has
    // the client's 10 s timeout), so a closed tab never leaves half a pass.
    public async Task<Outcome> ManualAsync()
    {
        if (!await gate.WaitAsync(0)) return new(true, null);
        try
        {
            log.LogInformation("Vendon sync: manual pass started from the backoffice.");
            return await PassAsync(CancellationToken.None) switch
            {
                null => new(false, null),
                < 0 => new(false, null, true),
                var n => new(false, n),
            };
        }
        catch (Exception e)
        {
            log.LogWarning("Vendon sync manual pass failed: {Error}: {Message}", e.GetType().Name, e.Message);
            return new(false, null, true);
        }
        finally { gate.Release(); }
    }

    // Values written; null = skipped because of Vendon; -1 = skipped, document types missing. One SyncRun row per pass:
    // Machines = numbered Vendon machines seen, Ok = the pass applied, Errors = why not (no keys, no URLs).
    async Task<int?> PassAsync(CancellationToken ct)
    {
        var started = DateTime.UtcNow;
        var errors = new List<string>();
        int? result = null;
        try { return result = await PassCoreAsync(errors, ct); }
        catch (Exception e) when (!ct.IsCancellationRequested) { errors.Add($"pass failed: {e.GetType().Name}"); throw; }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                if (result is null && errors.Count == 0) errors.Add("pass skipped");
                if (result < 0) errors.Add("document types missing");
                runs.Record(SyncRuns.MasterData, started, result >= 0, lastMachines, errors);
            }
        }
    }

    int lastMachines;   // numbered Vendon machines of the running pass, for its SyncRun row

    async Task<int?> PassCoreAsync(List<string> errors, CancellationToken ct)
    {
        lastMachines = 0;
        var client = http.CreateClient("vendon");
        if (await FetchAsync(client, "location", errors, ct) is not { } locationRows || await FetchAsync(client, "machine", errors, ct) is not { } machineRows) return null;
        var vLocations = new Dictionary<int, VLocation>();
        foreach (var l in locationRows.Select(ReadLocation).OfType<VLocation>()) vLocations.TryAdd(l.Id, l);
        var vMachines = new Dictionary<int, VMachine>();
        foreach (var m in machineRows.Select(ReadMachine).OfType<VMachine>())
        {
            if (Number(m.Name) is not { } number)
                Once($"prefix {m.Id}", () => log.LogInformation("Vendon sync: Vendon machine {VendonId} '{Name}' has no [NN] prefix; skipped.", m.Id, m.Name));
            else if (!vMachines.TryAdd(number, m))
                Once($"dup {number} {m.Id}", () => log.LogWarning("Vendon sync: [{Number}] is listed twice in Vendon ({First}, {Second}); the first one counts.", number, vMachines[number].Id, m.Id));
        }
        lastMachines = vMachines.Count;
        if (vMachines.Count == 0)
        {
            log.LogWarning("Vendon sync: no Vendon machine with a [NN] prefix; pass skipped, nothing marked as gone.");
            errors.Add("no Vendon machine with a [NN] prefix");
            return null;
        }
        return Apply(vLocations, vMachines);
    }

    // Every page of one list route (`?limit=&offset=`, paging.total); null = the pass is skipped (already logged).
    async Task<List<JsonElement>?> FetchAsync(HttpClient client, string route, List<string> errors, CancellationToken ct)
    {
        var rows = new List<JsonElement>();
        try
        {
            for (var page = 0; page < 100; page++)
            {
                using var response = await client.GetAsync($"{route}?limit={PageSize}&offset={rows.Count}", ct);
                if (!response.IsSuccessStatusCode)
                {
                    log.LogWarning("Vendon sync: {Route} answered {StatusCode}; pass skipped.", route, (int)response.StatusCode);
                    errors.Add($"{route}: HTTP {(int)response.StatusCode}");
                    return null;
                }
                var body = await response.Content.ReadFromJsonAsync<Page>(ct);
                if (body?.Result is null)
                {
                    log.LogWarning("Vendon sync: {Route} answered without a result list; pass skipped.", route);
                    errors.Add($"{route}: no result list");
                    return null;
                }
                rows.AddRange(body.Result);
                if (body.Result.Count == 0 || rows.Count >= (body.Paging?.Total ?? 0)) return rows;
            }
            log.LogWarning("Vendon sync: {Route} has more than 100 pages; pass skipped.", route);
            errors.Add($"{route}: more than 100 pages");
            return null;
        }
        // R-B35: any failure of one machine (also an unexpected one in the mapping, e.g. an overflow from absurd counts) is
        // logged and skipped; the pass goes on with the next machine. A body over the client's 5 MB cap is an HttpRequestException.
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            log.LogWarning("Vendon sync: {Route} request failed: {Error}; pass skipped.", route, e.GetType().Name);
            errors.Add($"{route}: {e.GetType().Name}");
            return null;
        }
    }

    static VLocation? ReadLocation(JsonElement e) =>
        e.ValueKind == JsonValueKind.Object && Vendon.Int(Prop(e, "id")) is { } id
            ? new VLocation(id, Str(Prop(e, "address")), Dec(Prop(Prop(e, "gps"), "lat")), Dec(Prop(Prop(e, "gps"), "lon")))
            : null;

    static VMachine? ReadMachine(JsonElement e) =>
        e.ValueKind == JsonValueKind.Object && Vendon.Int(Prop(e, "id")) is { } id && Str(Prop(e, "name")) is { } name
            ? new VMachine(id, name, Vendon.Int(Prop(e, "location_id")), Prop(e, "inactive") is { ValueKind: JsonValueKind.True }, Str(Prop(e, "picture_url")))
            : null;

    static JsonElement? Prop(JsonElement? e, string name) =>
        e is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var v) ? v : null;
    static string? Str(JsonElement? e) => e is { ValueKind: JsonValueKind.String } s && s.GetString() is { } t && !string.IsNullOrWhiteSpace(t) ? t : null;
    static decimal? Dec(JsonElement? e) => e switch
    {
        { ValueKind: JsonValueKind.Number } n when n.TryGetDecimal(out var d) => d,
        { ValueKind: JsonValueKind.String } t when decimal.TryParse(t.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => d,
        _ => null,
    };

    // One pass over the content tree, in one scope (one transaction, one cache refresh at the end).
    int Apply(Dictionary<int, VLocation> vLocations, Dictionary<int, VMachine> vMachines)
    {
        var watch = Stopwatch.StartNew();
        var locationType = types.Get("location");
        var machineType = types.Get("machine");
        if (locationType?.PropertyTypeExists("vendonLocationId") != true || machineType?.PropertyTypeExists("vendonStatus") != true)
        {
            Once("types", () => log.LogWarning("Vendon sync skipped: location/machine document types without the §5.7 fields; is the uSync import done?"));
            return -1;
        }
        var allLocations = All(locationType.Id);
        var allMachines = All(machineType.Id);
        var locations = allLocations.Where(l => !l.Trashed).OrderBy(l => l.Id).ToList();
        // A Label value is kept on a backoffice save, but a Management API save that leaves the property out clears it (R-B8
        // finding). So a machine without a number is matched by its vendonId, then by the [NN] of its vendonName, and gets the
        // number back below — instead of being taken for unknown and created a second time.
        int NumberOf(IContent m) => m.GetValue<int>("number") is var n and > 0 ? n
            : vMachines.FirstOrDefault(p => p.Value.Id == m.GetValue<int>("vendonId")).Key is var byId and > 0 ? byId
            : Number(m.GetValue<string>("vendonName")) ?? 0;
        var numbered = allMachines.Select(m => (Node: m, Number: NumberOf(m))).Where(m => m.Number > 0).ToList();
        var machines = numbered.Where(m => !m.Node.Trashed).OrderBy(m => m.Node.Id).ToList();
        // A machine in the recycle bin still counts as known, so the editor's delete is not undone by recreating it.
        var known = numbered.Select(m => m.Number).ToHashSet();
        var changed = 0;

        using var scope = scopes.CreateCoreScope();

        // Locations. vendonLocationId, when empty, is backfilled from the location's machines (most common Vendon location_id).
        var children = machines.ToLookup(m => m.Node.ParentId, m => m.Number);
        var vendonLocationOf = new Dictionary<int, int>();   // location node id → Vendon location id
        var byVendonLocation = new Dictionary<int, IContent>();
        foreach (var location in locations)
        {
            var vid = location.GetValue<int>("vendonLocationId") is var stored and > 0 ? stored
                : MostCommon(children[location.Id].Select(n => vMachines.GetValueOrDefault(n)?.LocationId));
            if (vid is not { } id)
            {
                Once($"nolocation {location.Id}", () => log.LogWarning("Vendon sync: {Node} matches no Vendon location (none of its machines is in Vendon); left alone.", Name(location)));
                continue;
            }
            vendonLocationOf[location.Id] = id;
            if (!byVendonLocation.TryAdd(id, location))
                Once($"twice {id}", () => log.LogWarning("Vendon sync: {Node} and {Other} both belong to Vendon location {VendonLocationId}.", Name(byVendonLocation[id]), Name(location), id));
            List<(string, object?)> owned = [("vendonLocationId", id)];
            if (vLocations.TryGetValue(id, out var v))
            {
                if (ParseAddress(v.Address) is { } a) owned.AddRange([("street", a.Street), ("postalCode", a.PostalCode), ("city", a.City)]);
                else Once($"address {id} {v.Address}", () => log.LogWarning("Vendon sync: address of Vendon location {VendonLocationId} not understood ('{Address}'); street, postal code and city left alone.", id, v.Address));
                if (v.Lat is { } lat && v.Lng is { } lng) owned.AddRange([("lat", Coordinate(lat)), ("lng", Coordinate(lng))]);
                owned.Add(("vendonStatus", Status(location, gone: false)));
            }
            else owned.Add(("vendonStatus", StatusGone));
            changed += Write(location, owned);
        }

        // Machines, matched by number. Gone = no longer listed, or inactive in Vendon.
        foreach (var (machine, number) in machines)
        {
            if (!vMachines.TryGetValue(number, out var v))
            {
                changed += Write(machine, [("number", number), ("vendonStatus", StatusGone)]);
                continue;
            }
            if (machine.GetValue<int>("vendonId") is var old and > 0 && old != v.Id)
                log.LogWarning("Vendon sync: {Node} had Vendon id {Old}, Vendon lists [{Number}] as {New}; Vendon wins.", Name(machine), old, number, v.Id);
            if (v.LocationId is { } at && vendonLocationOf.TryGetValue(machine.ParentId, out var here) && at != here)
                Once($"moved {number} {at}", () => log.LogWarning("Vendon sync: {Node} is at Vendon location {VendonLocationId} in Vendon but under {Parent} here; left where it is.",
                    Name(machine), at, locations.FirstOrDefault(l => l.Id == machine.ParentId) is { } p ? Name(p) : machine.ParentId.ToString(CultureInfo.InvariantCulture)));
            changed += Write(machine, [("number", number), ("vendonId", v.Id), ("vendonName", v.Name), ("vendonStatus", Status(machine, v.Inactive))]);
        }

        // §5.14 (R-B23): no node is created any more. Active [NN] machines without a node are the picker's list.
        foreach (var n in claimed.Keys) if (known.Contains(n)) claimed.TryRemove(n, out _);
        var open = vMachines.Where(p => !known.Contains(p.Key) && !p.Value.Inactive).OrderBy(p => p.Key)
            .Select(p => (Number: p.Key, M: p.Value, L: p.Value.LocationId is { } at ? vLocations.GetValueOrDefault(at) : null))
            .Select(x => new Unassigned(x.Number, x.M.Name.Trim(), x.L?.Address?.Trim() ?? "", x.M.Id, x.M.PictureUrl?.Trim(), x.M.LocationId, x.L?.Lat, x.L?.Lng))
            .ToList();
        foreach (var u in open)
            Once($"unassigned {u.Number}", () => log.LogInformation("Vendon sync: [{Number}] has no machine node yet; listed for the location picker.", u.Number));
        unassigned = open;

        scope.Complete();
        log.LogInformation("Vendon sync done: {Locations} Vendon locations, {Machines} numbered Vendon machines; {Changed} values changed, {Unassigned} machines unassigned in {Elapsed:F1} s.",
            vLocations.Count, vMachines.Count, changed, open.Count, watch.Elapsed.TotalSeconds);
        return changed;
    }

    // Writes the owned values that differ; logs each; publishes again only a published node without a pending draft.
    int Write(IContent node, List<(string Alias, object? Value)> owned)
    {
        var diff = owned.Where(o => Show(node.GetValue(o.Alias)) != Show(o.Value)).ToList();
        if (diff.Count == 0) return 0;
        var republish = node.Published && !node.Edited;   // read before SetValue: an editor's pending draft stays a draft
        foreach (var (alias, value) in diff)
        {
            log.LogInformation("Vendon sync: {Node} · {Field} · {Old} → {New}", Name(node), alias, Show(node.GetValue(alias)), Show(value));
            node.SetValue(alias, value);
        }
        content.Save(node, SuperUser);
        if (republish && content.Publish(node, ["*"], SuperUser) is { Success: false } result)
            log.LogWarning("Vendon sync: {Node} saved but not published again: {Result}.", Name(node), result.Result);
        return diff.Count;
    }

    // §5.7: gone → "In Vendon nicht mehr vorhanden"; else a published node has no status, and an unpublished one keeps "Neu …"
    // (a gone status is cleared when the machine is back).
    static string? Status(IContent node, bool gone) =>
        gone ? StatusGone : node.Published ? null : node.GetValue<string>("vendonStatus") is { Length: > 0 } s && s != StatusGone ? s : null;

    List<IContent> All(int typeId)
    {
        var result = new List<IContent>();
        for (long page = 0, total = 1; page * 500 < total; page++)
            result.AddRange(content.GetPagedOfType(typeId, page, 500, out total, scopes.CreateQuery<IContent>()));
        return result;
    }

    void Once(string key, Action write) { if (logged.Add(key)) write(); }
    static string Name(IContent node) => $"{node.Name} ({node.Id})";
    static string Show(object? v) => v switch
    {
        null => "",
        decimal d => d.ToString("0.######", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString()?.Trim() ?? "",
    };
    static int? MostCommon(IEnumerable<int?> ids) =>
        ids.OfType<int>().GroupBy(i => i).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => (int?)g.Key).FirstOrDefault();

    // §3: coordinates are Vendon's GPS rounded to 5 decimals (≈ 1 m); also keeps them inside the 6 decimals Umbraco stores.
    public static decimal Coordinate(decimal d) => Math.Round(d, 5, MidpointRounding.AwayFromZero);

    // §5.7 address parse, verbatim; no match → null (the caller leaves the fields alone and warns).
    static readonly Regex AddressPattern = new(@"^\s*(?<street>.+?),\s*(?<zip>\d{5})\s+(?<city>.+?)(?:,\s*(?:Germany|Deutschland))?\s*$",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    public static Address? ParseAddress(string? address) =>
        address is not null && AddressPattern.Match(address) is { Success: true } m
            ? new Address(m.Groups["street"].Value.Trim(), m.Groups["zip"].Value, m.Groups["city"].Value.Trim())
            : null;

    // "[02] Poststraße 33, 63607 Wächtersbach (Grün)" → 2; a name without the [NN] prefix → null.
    public static int? Number(string? name) =>
        name is not null && Regex.Match(name, @"^\s*\[(\d{1,4})\]", RegexOptions.CultureInvariant) is { Success: true } m
            && int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) is var n and > 0 ? n : null;

    // The trailing "(…)" of a Vendon machine name → the label of a new machine node; none → "".
    public static string Label(string name) =>
        Regex.Match(name, @"\(([^()]*)\)\s*$", RegexOptions.CultureInvariant) is { Success: true } m ? m.Groups[1].Value.Trim() : "";

    // A unique slug from the city, like the §3 slugs: umlauts folded (ä → ae, ß → ss), other accents dropped, lower case, runs
    // of anything else → "-"; on a collision with `taken` (every location's slug, ignoring case) "-2", "-3", ….
    public static string Slug(string city, IReadOnlySet<string> taken)
    {
        var s = city.ToLowerInvariant().Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue").Replace("ß", "ss");
        s = string.Concat(s.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));
        s = Regex.Replace(s, "[^a-z0-9]+", "-").Trim('-');
        if (s.Length == 0) s = "location";
        var slug = s;
        for (var i = 2; taken.Contains(slug); i++) slug = $"{s}-{i}";
        return slug;
    }

    // Startup self-check (like Vendon.CheckAvailability; no test project, §10): the §5.7 address parse on today's Vendon
    // shapes, the [NN] prefix and label, slug folding with collisions, coordinate rounding. A mismatch throws.
    public static void Check()
    {
        var failed = new List<string>();
        void Expect(bool ok, string what) { if (!ok) failed.Add(what); }
        Expect(ParseAddress(" Fellenerstraße 52, 97775 Burgsinn") == new Address("Fellenerstraße 52", "97775", "Burgsinn"), "address with leading space");
        Expect(ParseAddress("Alte Dorfstraße 2a, 63584 Gründau, Germany") == new Address("Alte Dorfstraße 2a", "63584", "Gründau"), "address with Germany");
        Expect(ParseAddress("Am Engelbach 20, 36043 Fulda-Bronnzell, Deutschland ") == new Address("Am Engelbach 20", "36043", "Fulda-Bronnzell"), "address with Deutschland");
        Expect(ParseAddress("Rodgau") is null && ParseAddress("Hauptstr. 1, 6311 Rodgau") is null && ParseAddress(null) is null, "address without a postal code accepted");
        Expect(Number("[02] Poststraße 33, 63607 Wächtersbach (Grün)") == 2 && Number("[41] Fellenerstraße 52, 97775 Burgsinn") == 41, "[NN] prefix");
        Expect(Number("OMS GmbH-Weiskirchen_Defekt") is null && Number("Automat [12]") is null && Number("[00] x") is null && Number(null) is null, "name without prefix accepted");
        Expect(Label("[02] Poststraße 33, 63607 Wächtersbach (Grün)") == "Grün", "label");
        Expect(Label("[17] Hindenburgstraße 7, 63637 Jossgrund (Halfway House unten) ") == "Halfway House unten", "label with spaces");
        Expect(Label("[41] Fellenerstraße 52, 97775 Burgsinn") == "", "label without brackets");
        var taken = new HashSet<string>(["waechtersbach", "waechtersbach-2", "fulda"], StringComparer.OrdinalIgnoreCase);
        Expect(Slug("Fulda-Bronnzell", taken) == "fulda-bronnzell", "slug");
        Expect(Slug("Bad Soden-Salmünster", taken) == "bad-soden-salmuenster" && Slug("Lohr a. Main", taken) == "lohr-a-main", "slug folding");
        Expect(Slug("Wächtersbach", taken) == "waechtersbach-3" && Slug("FULDA", taken) == "fulda-2", "slug collision");
        Expect(Slug("Großkrotzenburg", taken) == "grosskrotzenburg" && Slug("Montbéliard", taken) == "montbeliard", "slug ß and accents");
        Expect(Coordinate(50.1477849m) == 50.14778m && Coordinate(9.6444703m) == 9.64447m, "coordinate rounding");
        if (failed.Count > 0) throw new InvalidOperationException("Vendon sync self-check failed: " + string.Join("; ", failed));
    }
}

// docs/PLAN.md §5.14 (R-B23): the location editor's "Automaten aus Vendon" picker (property vendonMachines, a JSON array of
// machine numbers; App_Plugins/SmokeBackoffice/vendon-machines.js). On every save of a location:
// - Saving: the checked numbers that are still unassigned (VendonSync's list) are taken. A backoffice user's save of a location
//   without vendonLocationId and without such a number is refused with the §5.14 message. Without a vendonLocationId the
//   location gets vendonLocationId, street, postalCode, city, lat, lng from the first taken machine's Vendon location, and
//   googleMapsUrl as §5.7 when empty. An empty slug is generated from the city (§5.7 rule). vendonMachines is cleared.
// - Saved (the location has its id now): one unpublished machine child per taken number, named and filled as §5.7 named new
//   machines, vendonStatus "Neu aus Vendon – wartet auf Freigabe"; the number is claimed so it leaves the list at once.
// Saves without a backoffice user (seeder, sync) are not validated. Saving and Saved share `State` (same handler type).
// ponytail: the list is the last sync pass (≤ 5 min old); a machine created in Vendon after that shows up on the next pass or
// after "Jetzt mit Vendon abgleichen".
class LocationMachines(IServiceProvider services, IContentService content, IContentTypeService types, ICoreScopeProvider scopes,
    Umbraco.Cms.Core.Security.IBackOfficeSecurityAccessor security, ILogger<LocationMachines> log)
    : Umbraco.Cms.Core.Events.INotificationHandler<Umbraco.Cms.Core.Notifications.ContentSavingNotification>,
      Umbraco.Cms.Core.Events.INotificationHandler<Umbraco.Cms.Core.Notifications.ContentSavedNotification>
{
    public const string Required = "Wähle mindestens einen Automaten aus Vendon. Adresse und Koordinaten kommen von dort.";
    const string StateKey = "smoke.locationMachines";

    public void Handle(Umbraco.Cms.Core.Notifications.ContentSavingNotification notification)
    {
        var sync = services.GetService<VendonSync>();   // registered only with VENDON_API_KEY set
        var open = sync?.UnassignedMachines().ToDictionary(u => u.Number) ?? [];
        var user = security.BackOfficeSecurity?.CurrentUser;
        var pending = new List<(IContent Node, List<VendonSync.Unassigned> Machines)>();
        foreach (var node in notification.SavedEntities.Where(c => c.ContentType.Alias == "location"))
        {
            // §5.15 lenient input (R-B32): every opening-hours row's from/to becomes HH:mm before storing; 24:30 and above refused.
            switch (NormalizeHours(node.GetValue<string>("openingHours")))
            {
                case (false, _):
                    notification.CancelOperation(new Umbraco.Cms.Core.Events.EventMessage("Öffnungszeiten", HoursMessage, Umbraco.Cms.Core.Events.EventMessageType.Error));
                    return;
                case (true, { } hours):
                    node.SetValue("openingHours", hours);
                    break;
            }
            var taken = Picked(node.GetValue<string>("vendonMachines")).Select(n => open.GetValueOrDefault(n)).OfType<VendonSync.Unassigned>().ToList();
            var vendonLocation = node.GetValue<int>("vendonLocationId");
            if (vendonLocation <= 0 && taken.Count == 0 && user is not null)
            {
                notification.CancelOperation(new Umbraco.Cms.Core.Events.EventMessage("Automaten aus Vendon", Required, Umbraco.Cms.Core.Events.EventMessageType.Error));
                return;
            }
            if (vendonLocation <= 0 && taken.FirstOrDefault() is { LocationId: { } at } first)
            {
                vendonLocation = at;
                node.SetValue("vendonLocationId", at);
                if (VendonSync.ParseAddress(first.Address) is { } a)
                {
                    node.SetValue("street", a.Street);
                    node.SetValue("postalCode", a.PostalCode);
                    node.SetValue("city", a.City);
                }
                else log.LogWarning("Location picker: address of Vendon location {VendonLocationId} not understood ('{Address}'); street, postal code and city left empty.", at, first.Address);
                if (first.Lat is { } lat && first.Lng is { } lng)
                {
                    node.SetValue("lat", VendonSync.Coordinate(lat));
                    node.SetValue("lng", VendonSync.Coordinate(lng));
                    if (string.IsNullOrWhiteSpace(node.GetValue<string>("googleMapsUrl")))
                        node.SetValue("googleMapsUrl", string.Create(CultureInfo.InvariantCulture,
                            $"https://www.google.com/maps/search/?api=1&query={VendonSync.Coordinate(lat)},{VendonSync.Coordinate(lng)}"));
                }
            }
            foreach (var m in taken.Where(m => m.LocationId != vendonLocation))
                log.LogWarning("Location picker: [{Number}] is at Vendon location {Other}, but goes under {Node} (Vendon location {VendonLocationId}).", m.Number, m.LocationId, node.Name, vendonLocation);
            if (string.IsNullOrWhiteSpace(node.GetValue<string>("slug")) && node.GetValue<string>("city") is { Length: > 0 } city && !string.IsNullOrWhiteSpace(city))
                node.SetValue("slug", VendonSync.Slug(city.Trim(), Slugs(node.Id)));
            node.SetValue("vendonMachines", null);
            if (taken.Count > 0) pending.Add((node, taken));
        }
        if (pending.Count > 0) notification.State[StateKey] = pending;
    }

    public void Handle(Umbraco.Cms.Core.Notifications.ContentSavedNotification notification)
    {
        if (notification.State.TryGetValue(StateKey, out var value) is false || value is not List<(IContent Node, List<VendonSync.Unassigned> Machines)> pending) return;
        var sync = services.GetService<VendonSync>();
        var userId = security.BackOfficeSecurity?.CurrentUser?.Id ?? -1;
        var existing = MachineNumbers();
        foreach (var (location, machines) in pending)
            foreach (var m in machines.Where(m => existing.Add(m.Number)))
            {
                var label = VendonSync.Label(m.Name);
                var node = content.Create(label.Length > 0 ? $"Automat {m.Number} {label}" : $"Automat {m.Number}", location.Id, "machine", userId);
                node.SetValue("number", m.Number);
                node.SetValue("label", label);
                node.SetValue("vendonId", m.VendonId);
                node.SetValue("vendonName", m.Name);
                if (m.PictureUrl is { Length: > 0 } picture) node.SetValue("pictureUrl", picture);
                node.SetValue("vendonStatus", VendonSync.StatusNew);
                content.Save(node, userId);
                sync?.Claim(m.Number);
                if (m.PictureUrl is { Length: > 0 }) services.GetService<VendonPhotos>()?.Trigger();   // §5.17 ST6: into the media library
                log.LogInformation("Location picker: created machine {Node} ({Id}, Vendon {VendonId}) under {Parent} ({ParentId}), unpublished.", node.Name, node.Id, m.VendonId, location.Name, location.Id);
            }
    }

    // §5.15 (R-B32): the editor's regex ^([01]?\d|2[0-4])[:.][0-5]\d$ lets 7:00, 7.00 and 24:00 through; stored is always HH:mm.
    public const string HoursMessage = "Bitte als HH:mm eingeben, z. B. 07:00.";
    static readonly Regex HoursInput = new(@"^([01]?\d|2[0-4])[:.]([0-5]\d)$", RegexOptions.CultureInvariant);

    // "7.00" → "07:00", "24:00" → "00:00" (until midnight); 24:01–24:59 or anything else → null.
    public static string? Time(string? input)
    {
        var m = HoursInput.Match(input?.Trim() ?? "");
        if (!m.Success) return null;
        var h = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        if (h == 24 && m.Groups[2].Value != "00") return null;
        return $"{h % 24:00}:{m.Groups[2].Value}";
    }

    // The openingHours Block List value with every from/to normalized: (true, null) nothing to change, (true, json) changed,
    // (false, _) a time the rule refuses. Empty from/to are left to the editor's mandatory check. Only the two aliases are touched.
    public static (bool Ok, string? Json) NormalizeHours(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return (true, null);
        JsonNode? root;
        try { root = JsonNode.Parse(json); } catch (JsonException) { return (true, null); }
        if (root?["contentData"] is not JsonArray rows) return (true, null);
        var changed = false;
        foreach (var value in rows.OfType<JsonObject>().SelectMany(r => r["values"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if ((string?)value["alias"] is not ("from" or "to") || value["value"] is not JsonValue v || !v.TryGetValue<string>(out var raw)
                || string.IsNullOrWhiteSpace(raw)) continue;
            if (Time(raw) is not { } time) return (false, null);
            if (time == raw) continue;
            value["value"] = time;
            changed = true;
        }
        return (true, changed ? root.ToJsonString() : null);
    }

    // Startup self-check (§10: no test project): the four R-B32 cases plus the stored shape.
    public static void CheckHours()
    {
        void Expect(bool ok, string what) { if (!ok) throw new InvalidOperationException($"Opening hours self-check failed: {what}."); }
        Expect(Time("7:00") == "07:00" && Time("7.00") == "07:00" && Time(" 07:30 ") == "07:30" && Time("22:00") == "22:00", "lenient times");
        Expect(Time("24:00") == "00:00" && Time("24.00") == "00:00", "24:00 is midnight");
        Expect(Time("24:30") is null && Time("25:00") is null && Time("7:60") is null && Time("7") is null && Time("7 Uhr") is null, "bad time accepted");
        var (ok, json) = NormalizeHours("""{"contentData":[{"values":[{"alias":"days","value":["Mo"]},{"alias":"from","value":"7.00"},{"alias":"to","value":"24:00"}]}]}""");
        Expect(ok && json is not null && json.Contains("\"07:00\"") && json.Contains("\"00:00\"") && json.Contains("\"Mo\""), "row normalized");
        Expect(NormalizeHours("""{"contentData":[{"values":[{"alias":"from","value":"07:00"},{"alias":"to","value":"22:00"}]}]}""") == (true, null), "valid row rewritten");
        Expect(!NormalizeHours("""{"contentData":[{"values":[{"alias":"from","value":"07:00"},{"alias":"to","value":"24:30"}]}]}""").Ok, "24:30 accepted");
    }

    // The picker's value: a JSON array of numbers (strings of digits tolerated); anything else → none.
    static List<int> Picked(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind != JsonValueKind.Array ? []
                : doc.RootElement.EnumerateArray().Select(e => Vendon.Int(e)).OfType<int>().Where(n => n > 0).Distinct().ToList();
        }
        catch (JsonException) { return []; }
    }

    // Every location's slug except this node's, ignoring case (trashed ones too, like the sync's rule).
    HashSet<string> Slugs(int self) =>
        All("location").Where(l => l.Id != self).Select(l => l.GetValue<string>("slug")?.Trim()).OfType<string>().Where(s => s.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    // Numbers of every machine node, trashed included (a trashed machine still counts as known, §5.14).
    HashSet<int> MachineNumbers() =>
        All("machine").Select(m => m.GetValue<int>("number") is var n and > 0 ? n : VendonSync.Number(m.GetValue<string>("vendonName")) ?? 0)
            .Where(n => n > 0).ToHashSet();

    List<IContent> All(string alias)
    {
        var result = new List<IContent>();
        if (types.Get(alias) is not { } type) return result;
        for (long page = 0, total = 1; page * 500 < total; page++)
            result.AddRange(content.GetPagedOfType(type.Id, page, 500, out total, scopes.CreateQuery<IContent>()));
        return result;
    }
}

// docs/PLAN.md §5.17 NF11 (R-B26): one SyncRun row per stock pass (VendonPoller, Kind "stock") and per master-data pass
// (VendonSync, Kind "masterdata"). Errors is plain text the pass composes itself — machine numbers, Vendon route names, HTTP
// status codes and exception type names; never a key, a header, a URL or a Vendon payload. No UI: read it with SQL.
// Rows older than 30 days are deleted with the first insert of each day.
[NPoco.TableName(Table)]
[NPoco.PrimaryKey("Id", AutoIncrement = true)]
[NPoco.ExplicitColumns]
public class SyncRunRow
{
    public const string Table = "SyncRun";

    [NPoco.Column("Id")] [Umbraco.Cms.Infrastructure.Persistence.DatabaseAnnotations.PrimaryKeyColumn(AutoIncrement = true)] public int Id { get; set; }
    [NPoco.Column("Kind")] [Umbraco.Cms.Infrastructure.Persistence.DatabaseAnnotations.Length(20)] public string Kind { get; set; } = "";
    [NPoco.Column("StartedUtc")] public DateTime StartedUtc { get; set; }
    [NPoco.Column("FinishedUtc")] public DateTime FinishedUtc { get; set; }
    [NPoco.Column("Ok")] public bool Ok { get; set; }
    [NPoco.Column("Machines")] public int Machines { get; set; }
    [NPoco.Column("Errors")] [Umbraco.Cms.Infrastructure.Persistence.DatabaseAnnotations.SpecialDbType(Umbraco.Cms.Infrastructure.Persistence.DatabaseAnnotations.SpecialDbTypes.NVARCHARMAX)]
    [Umbraco.Cms.Infrastructure.Persistence.DatabaseAnnotations.NullSetting(NullSetting = Umbraco.Cms.Infrastructure.Persistence.DatabaseAnnotations.NullSettings.Null)]
    public string? Errors { get; set; }
}

// Own migration plan "SmokeMkk.SyncRun" (Mail.MigrateAsync runs it), so it does not depend on the conditional home step.
public class CreateSyncRun(Umbraco.Cms.Infrastructure.Migrations.IMigrationContext context) : Umbraco.Cms.Infrastructure.Migrations.AsyncMigrationBase(context)
{
    protected override Task MigrateAsync()
    {
        if (!TableExists(SyncRunRow.Table)) Create.Table<SyncRunRow>().Do();
        return Task.CompletedTask;
    }
}

class SyncRuns(Umbraco.Cms.Infrastructure.Scoping.IScopeProvider scopes, ILogger<SyncRuns> log)
{
    public const string Stock = "stock", MasterData = "masterdata";
    const int MaxErrors = 4000;
    DateTime cleanedOn;

    // Never throws: a database hiccup costs the row, not the pass (one Warning).
    public void Record(string kind, DateTime startedUtc, bool ok, int machines, IReadOnlyCollection<string> errors)
    {
        try
        {
            var text = errors.Count == 0 ? null : string.Join("; ", errors);
            if (text?.Length > MaxErrors) text = text[..MaxErrors];
            var now = DateTime.UtcNow;
            using var scope = scopes.CreateScope();
            scope.Database.Insert(new SyncRunRow { Kind = kind, StartedUtc = startedUtc, FinishedUtc = now, Ok = ok, Machines = machines, Errors = text });
            if (cleanedOn != now.Date)
            {
                scope.Database.Execute($"DELETE FROM [{SyncRunRow.Table}] WHERE [StartedUtc] < @0", now.AddDays(-30));
                cleanedOn = now.Date;
            }
            scope.Complete();
        }
        catch (Exception e) { log.LogWarning("SyncRun row not written: {Error}.", e.GetType().Name); }
    }
}

// docs/PLAN.md §5.17 ST6 (R-B26): Vendon machine photos move into the media library, so no visitor request goes to Vendon.
// At every start (a "one-time" step that is idempotent: done machines have no pictureUrl left) and whenever the §5.14 picker
// has created machines (Trigger), every machine node with a pictureUrl and no photo is handled: the URL must be an absolute
// http(s) URL on cloud.vendon.net exactly (anything else is skipped with a Warning), it is fetched through the "vendonPhotos"
// client (no Authorization header — the Vendon key never travels to an image URL —, no redirects, 20 s, at most 15 MB), must
// decode as an image, and becomes an Image in the media folder "Automaten aus Vendon". The machine then gets `photo`, loses
// `pictureUrl`, and is saved — and published again only if it was published without a pending draft (the sync's rule, §5.7),
// so an editor's draft is never published. A machine that already has a photo is skipped. A failure is logged and the next
// start (or trigger) retries.
class VendonPhotos(IHttpClientFactory http, IContentService content, IContentTypeService types, IMediaService media,
    Umbraco.Cms.Core.IO.MediaFileManager files, Umbraco.Cms.Core.PropertyEditors.MediaUrlGeneratorCollection urlGenerators,
    Umbraco.Cms.Core.Strings.IShortStringHelper strings, IContentTypeBaseServiceProvider typeProvider, ICoreScopeProvider scopes,
    ILogger<VendonPhotos> log) : BackgroundService
{
    public const string Folder = "Automaten aus Vendon";
    public const string Host = "cloud.vendon.net";
    const int SuperUser = -1;
    const long MaxBytes = 15 * 1024 * 1024;
    readonly System.Threading.Channels.Channel<bool> wake = System.Threading.Channels.Channel.CreateBounded<bool>(
        new System.Threading.Channels.BoundedChannelOptions(1) { FullMode = System.Threading.Channels.BoundedChannelFullMode.DropWrite });

    public void Trigger() => wake.Writer.TryWrite(true);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        Trigger();
        try
        {
            await foreach (var _ in wake.Reader.ReadAllAsync(ct))
            {
                try { await ImportAsync(ct); }
                catch (Exception e) when (!ct.IsCancellationRequested) { log.LogWarning("Vendon photos: pass failed: {Error}: {Message}", e.GetType().Name, e.Message); }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    // §5.17 ST6 URL rule: absolute, http or https, host exactly cloud.vendon.net, no user info.
    public static Uri? Allowed(string? url) =>
        Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u) && u.Scheme is "http" or "https"
            && string.Equals(u.IdnHost, Host, StringComparison.OrdinalIgnoreCase) && u.UserInfo.Length == 0 ? u : null;

    async Task ImportAsync(CancellationToken ct)
    {
        if (types.Get("machine") is not { } type || !type.PropertyTypeExists("photo") || !type.PropertyTypeExists("pictureUrl")) return;
        var due = new List<IContent>();
        for (long page = 0, total = 1; page * 500 < total; page++)
            due.AddRange(content.GetPagedOfType(type.Id, page, 500, out total, scopes.CreateQuery<IContent>())
                .Where(m => !m.Trashed && !string.IsNullOrWhiteSpace(m.GetValue<string>("pictureUrl")) && string.IsNullOrWhiteSpace(m.GetValue<string>("photo"))));
        if (due.Count == 0) return;
        var client = http.CreateClient("vendonPhotos");
        int done = 0;
        foreach (var machine in due)
        {
            ct.ThrowIfCancellationRequested();
            if (Allowed(machine.GetValue<string>("pictureUrl")) is not { } url)
            {
                log.LogWarning("Vendon photos: {Node} ({Id}) has a pictureUrl that is not an http(s) URL on {Host}; skipped.", machine.Name, machine.Id, Host);
                continue;
            }
            try
            {
                using var image = await DownloadAsync(client, url, ct);
                if (image is null)
                {
                    log.LogWarning("Vendon photos: {Node} ({Id}): the picture is not a readable image up to 15 MB; retried on the next start.", machine.Name, machine.Id);
                    continue;
                }
                var item = media.CreateMedia(machine.Name ?? $"Automat {machine.GetValue<int>("number")}", FolderId(), Umbraco.Cms.Core.Constants.Conventions.MediaTypes.Image, SuperUser);
                var fileName = Path.GetFileName(url.AbsolutePath) is { Length: > 0 and <= 100 } f && Regex.IsMatch(f, @"^[A-Za-z0-9._-]+$") ? f : $"automat-{machine.Id}.jpg";
                item.SetValue(files, urlGenerators, strings, typeProvider, Umbraco.Cms.Core.Constants.Conventions.Media.File, fileName, image, null, null);
                if (media.Save(item, SuperUser) is { Success: false } saved)
                {
                    log.LogWarning("Vendon photos: {Node} ({Id}): media not saved: {Result}.", machine.Name, machine.Id, saved.Result?.Result);
                    continue;
                }
                var republish = machine.Published && !machine.Edited;   // read before SetValue: an editor's pending draft stays a draft
                machine.SetValue("photo", JsonSerializer.Serialize(new[] { new { key = Guid.NewGuid(), mediaKey = item.Key, mediaTypeAlias = "Image", crops = Array.Empty<object>(), focalPoint = (object?)null } }));
                machine.SetValue("pictureUrl", null);
                content.Save(machine, SuperUser);
                if (republish && content.Publish(machine, ["*"], SuperUser) is { Success: false } result)
                    log.LogWarning("Vendon photos: {Node} ({Id}) saved but not published again: {Result}.", machine.Name, machine.Id, result.Result);
                log.LogInformation("Vendon photos: {Node} ({Id}) now uses media {MediaId}; pictureUrl cleared{Published}.", machine.Name, machine.Id, item.Id, republish ? ", published again" : "");
                done++;
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                log.LogWarning("Vendon photos: {Node} ({Id}) failed: {Error}; retried on the next start.", machine.Name, machine.Id, e.GetType().Name);
            }
        }
        log.LogInformation("Vendon photos: {Done}/{Due} machines imported.", done, due.Count);
    }

    // The picture as a seekable stream, or null when it is not 200, too large, or not an image ImageSharp can decode.
    async Task<MemoryStream?> DownloadAsync(HttpClient client, Uri url, CancellationToken ct)
    {
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxBytes) return null;
        await using var body = await response.Content.ReadAsStreamAsync(ct);
        var buffer = new MemoryStream();
        var chunk = new byte[81920];
        for (int n; (n = await body.ReadAsync(chunk, ct)) > 0;)
        {
            buffer.Write(chunk, 0, n);
            if (buffer.Length > MaxBytes) { await buffer.DisposeAsync(); return null; }
        }
        buffer.Position = 0;
        try { SixLabors.ImageSharp.Image.Identify(buffer); }
        catch (Exception e) when (e is SixLabors.ImageSharp.ImageFormatException or SixLabors.ImageSharp.UnknownImageFormatException or NotSupportedException)
        { await buffer.DisposeAsync(); return null; }
        buffer.Position = 0;
        return buffer;
    }

    // The root media folder "Automaten aus Vendon", created on first use.
    int FolderId()
    {
        if (media.GetRootMedia().FirstOrDefault(m => m.ContentType.Alias == Umbraco.Cms.Core.Constants.Conventions.MediaTypes.Folder && m.Name == Folder) is { } existing)
            return existing.Id;
        var folder = media.CreateMedia(Folder, Umbraco.Cms.Core.Constants.System.Root, Umbraco.Cms.Core.Constants.Conventions.MediaTypes.Folder, SuperUser);
        media.Save(folder, SuperUser);
        return folder.Id;
    }
}

// docs/PLAN.md §5.17 ST6 (R-B26) upload limit: an image original whose long side is over 2400 px is downscaled to 2400 px
// (aspect kept, EXIF orientation applied, same format) when the media item is saved with a new file — editor uploads and the
// Vendon import alike. Umbraco's imaging still resizes on delivery. umbracoWidth/Height/Bytes are set to the new file.
// A file that cannot be read or decoded is left as it is (one Warning); the save always goes on. SVG and other non-raster
// files are not touched.
class MediaDownscale(Umbraco.Cms.Core.IO.MediaFileManager files, ILogger<MediaDownscale> log)
    : Umbraco.Cms.Core.Events.INotificationHandler<Umbraco.Cms.Core.Notifications.MediaSavingNotification>
{
    public const int MaxSide = 2400;
    static readonly HashSet<string> Raster = new([".jpg", ".jpeg", ".png", ".webp", ".gif"], StringComparer.OrdinalIgnoreCase);

    public void Handle(Umbraco.Cms.Core.Notifications.MediaSavingNotification notification)
    {
        foreach (var item in notification.SavedEntities)
        {
            if (!item.Properties.TryGetValue(Umbraco.Cms.Core.Constants.Conventions.Media.File, out var property) || property is null || !property.IsDirty()) continue;
            if (Src(item.GetValue(Umbraco.Cms.Core.Constants.Conventions.Media.File)) is not { Length: > 0 } src || !Raster.Contains(Path.GetExtension(src))) continue;
            try
            {
                var path = files.FileSystem.GetRelativePath(src);
                using var output = new MemoryStream();
                int width, height;
                using (var input = files.FileSystem.OpenFile(path))
                using (var image = SixLabors.ImageSharp.Image.Load(input))
                {
                    if (Math.Max(image.Width, image.Height) <= MaxSide) continue;
                    var format = image.Metadata.DecodedImageFormat ?? SixLabors.ImageSharp.Formats.Jpeg.JpegFormat.Instance;
                    SixLabors.ImageSharp.Processing.ProcessingExtensions.Mutate(image, x => SixLabors.ImageSharp.Processing.ResizeExtensions.Resize(
                        SixLabors.ImageSharp.Processing.AutoOrientExtensions.AutoOrient(x),
                        new SixLabors.ImageSharp.Processing.ResizeOptions { Mode = SixLabors.ImageSharp.Processing.ResizeMode.Max, Size = new SixLabors.ImageSharp.Size(MaxSide, MaxSide) }));
                    SixLabors.ImageSharp.ImageExtensions.Save(image, output, format);
                    (width, height) = (image.Width, image.Height);
                }
                output.Position = 0;
                files.FileSystem.AddFile(path, output, true);
                if (item.HasProperty(Umbraco.Cms.Core.Constants.Conventions.Media.Width)) item.SetValue(Umbraco.Cms.Core.Constants.Conventions.Media.Width, width);
                if (item.HasProperty(Umbraco.Cms.Core.Constants.Conventions.Media.Height)) item.SetValue(Umbraco.Cms.Core.Constants.Conventions.Media.Height, height);
                if (item.HasProperty(Umbraco.Cms.Core.Constants.Conventions.Media.Bytes)) item.SetValue(Umbraco.Cms.Core.Constants.Conventions.Media.Bytes, output.Length);
                log.LogInformation("Media {Name}: original downscaled to {Width}×{Height} (long side ≤ {Max} px).", item.Name, width, height, MaxSide);
            }
            catch (Exception e)
            {
                log.LogWarning("Media {Name}: original not downscaled: {Error}.", item.Name, e.GetType().Name);
            }
        }
    }

    // umbracoFile is ImageCropper JSON {"src": "/media/…"} (or a plain path for an upload field, or the in-memory value object).
    static string? Src(object? value)
    {
        if (value is Umbraco.Cms.Core.PropertyEditors.ValueConverters.ImageCropperValue cropper) return cropper.Src;
        if (value is not string s || string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        if (!s.StartsWith('{')) return s;
        try
        {
            using var doc = JsonDocument.Parse(s);
            return doc.RootElement.TryGetProperty("src", out var src) && src.ValueKind == JsonValueKind.String ? src.GetString() : null;
        }
        catch (JsonException) { return null; }
    }
}
