using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SmokeMkk.Cms;

// Declaration order is the display and sort order of inventory items (docs/PLAN.md §4.2, §5); Other = no keyword matched.
public enum Category { Vape, Tobacco, Accessory, Drink, Snack, Other }

// Vendon's `GET machine/{id}/products` — only the fields docs/PLAN.md §4.2 reads; everything else is ignored.
record VendonProducts([property: JsonPropertyName("result")] List<VendonProduct>? Result);
record VendonProduct(
    [property: JsonPropertyName("type")] string? Type,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("amount")] int Amount,
    [property: JsonPropertyName("amount_max")] int? AmountMax,
    [property: JsonPropertyName("selections")] List<VendonSelection>? Selections);
// price in EUR: 10 = 10,00 €, 2.5 = 2,50 €. selection = the slot number ("Wahlnummer", R-B2 / Pflichtenheft B7), read as a raw
// element because Vendon's JSON is untrusted: a number or a numeric string is kept, anything else dropped (Vendon.Slot).
record VendonSelection(
    [property: JsonPropertyName("price")] decimal? Price,
    [property: JsonPropertyName("selection")] JsonElement? Selection);

// docs/PLAN.md §4.2 "Stock traffic light" (B12): what visitors see instead of a stock count. Declaration order = sort order.
// Unknown (B13, "Stale stock"): set per request by the inventory route when the list is older than VENDON_STALE_MINUTES.
public enum Availability { Available, Low, SoldOut, Unknown }

// docs/PLAN.md §4.2 "Vendon poll" (B8). One loop for the whole fleet: every `interval`, fetch each published machine's stock
// list from Vendon sequentially and replace its entry in `stock`; the inventory route answers from that dictionary.
// Rebuild (R-B1): each pass reads the published `machine` nodes and the `settings` threshold from Umbraco's published
// cache, so an editor's change acts on the next pass.
// A failed fetch keeps the previous entry (stale beats empty); a failed pass never stops the loop.
// The key lives only in the named client's Authorization header (Program.cs): never logged, never in a URL.
// ponytail: 39 calls per pass around the clock; turn VENDON_POLL_SECONDS up if Vendon's quota complains, or fall back to
// the B7 on-demand proxy (git history, commit "B7").
class VendonPoller(PublishedSite site, IHttpClientFactory http, ILogger<VendonPoller> log, TimeSpan interval,
    ConcurrentDictionary<int, InventoryDto> stock) : BackgroundService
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
        var machines = site.Machines().Select(m => (m.Number, m.VendonId)).Distinct().OrderBy(m => m.Number).ToList();
        var lowPercent = site.LowPercent();
        var client = http.CreateClient("vendon");
        var fetched = 0;
        foreach (var (id, vendonId) in machines)
        {
            var items = await FetchAsync(client, id, vendonId, lowPercent, ct);
            if (items is null) continue;
            stock[id] = new InventoryDto(id, items.Count == 0 ? null : DateTime.UtcNow, items);
            fetched++;
        }
        log.LogInformation("Vendon pass done: {Fetched}/{Machines} machines in {Elapsed:F1} s.", fetched, machines.Count, watch.Elapsed.TotalSeconds);
    }

    // null = this fetch failed (already logged); the caller keeps the previous entry.
    async Task<List<InventoryItemDto>?> FetchAsync(HttpClient client, int id, int vendonId, int lowPercent, CancellationToken ct)
    {
        try
        {
            using var response = await client.GetAsync($"machine/{vendonId}/products", ct);
            if (!response.IsSuccessStatusCode)
            {
                log.LogWarning("Vendon answered {StatusCode} for machine {MachineId}.", (int)response.StatusCode, id);
                return null;
            }
            var products = (await response.Content.ReadFromJsonAsync<VendonProducts>(ct))?.Result;
            if (products is null)
            {
                log.LogWarning("Vendon answered without a result list for machine {MachineId}.", id);
                return null;
            }
            return Vendon.Map(products, lowPercent);
        }
        catch (Exception e) when ((e is HttpRequestException or TaskCanceledException or JsonException) && !ct.IsCancellationRequested)
        {
            log.LogWarning("Vendon request failed for machine {MachineId}: {Error}.", id, e.GetType().Name);
            return null;
        }
    }
}

static class Vendon
{
    // docs/PLAN.md §4.2 "Mapping of result[]" with the §5.2 changes (R-B2). Vendon lists one product under several stock ids
    // and slots on one machine, so rows are grouped by the folded cleaned name — the group's productKey (NF6), unique within
    // the list by construction: availability from the summed stock and capacity (B12), price the lowest, selections every
    // slot number of the group's rows, distinct and ascending (B7). A row without a selection price is ignored, as is a
    // bookkeeping row (HiddenPrefixes, B10); a name with no remaining row is skipped. Sorted by category, then name.
    // The counts stay inside this method: only the Availability value leaves the server (B12); no Vendon id leaves it (NF6).
    public static List<InventoryItemDto> Map(List<VendonProduct> products, int lowPercent) =>
        products
            .Where(p => p.Type == "PRODUCT" && p.Name is not null)
            .Select(p => (Name: CleanName(p.Name!), p.Amount, p.AmountMax, Selections: p.Selections ?? [],
                Prices: (p.Selections ?? []).Select(s => s.Price).OfType<decimal>().ToList()))
            .Where(p => p.Prices.Count > 0 && !HiddenPrefixes.Any(h => p.Name.StartsWith(h, StringComparison.OrdinalIgnoreCase)))
            .GroupBy(p => Fold(p.Name), StringComparer.Ordinal)
            .Select(g => new InventoryItemDto(g.Key, g.First().Name, Categorize(g.First().Name),
                Availability(g.Sum(p => p.Amount), g.Sum(p => p.AmountMax > 0 ? p.AmountMax.Value : 0), lowPercent),
                Math.Max(0, (int)Math.Round(g.SelectMany(p => p.Prices).Min() * 100)),
                g.SelectMany(p => p.Selections).Select(s => Slot(s.Selection)).OfType<int>().Distinct().Order().ToList()))
            .OrderBy(i => i.Category)
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    // Vendon's `selections[].selection`: a JSON number or a numeric string → the slot number; anything else (letters, a
    // fraction, null, an object) → null, i.e. dropped. Never throws, so one odd row cannot fail a machine's whole list.
    public static int? Slot(JsonElement? e) => e switch
    {
        { ValueKind: JsonValueKind.Number } n when n.TryGetInt32(out var i) => i,
        { ValueKind: JsonValueKind.String } t when int.TryParse(t.GetString()?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var i) => i,
        _ => null,
    };

    // docs/PLAN.md §4.2 "Stock traffic light" (B12), in this order: nothing left → SoldOut; capacity unknown → Available;
    // at or below `percent` of capacity → Low (integer maths, exactly at the threshold is Low); else Available (overstock too).
    // The threshold is the `settings` node's `stockLowPercent` since the rebuild (Pflichtenheft B3), read once per pass.
    public static Availability Availability(int stock, int capacity, int percent) =>
        stock <= 0 ? Cms.Availability.SoldOut
        : capacity <= 0 ? Cms.Availability.Available
        : (long)stock * 100 <= (long)capacity * percent ? Cms.Availability.Low
        : Cms.Availability.Available;

    // settings.stockLowPercent: integer 1–99; empty or out of range → 45.
    public static int LowPercent(int? p) => p is >= 1 and <= 99 ? p.Value : 45;

    // settings.staleMinutes (B13): integer 1–1440; empty or out of range → 30.
    public static int StaleMinutes(int? m) => m is >= 1 and <= 1440 ? m.Value : 30;

    // The Lastenheft's cases (B2/B3) at the default 45 % and the R-B2 merge rule, checked once at startup — the one runnable
    // check, no test project (docs/PLAN.md §10). A mismatch throws, so a broken rule never serves a page.
    public static void CheckAvailability()
    {
        (string Case, Availability Actual, Availability Expected)[] cases =
        [
            ("max 10 / stock 4", Availability(4, 10, 45), Cms.Availability.Low),
            ("max 10 / stock 0", Availability(0, 10, 45), Cms.Availability.SoldOut),
            ("max 10 / stock 5", Availability(5, 10, 45), Cms.Availability.Available),
            ("max 20 / stock 9", Availability(9, 20, 45), Cms.Availability.Low),
            ("max 10+10 / stock 3+5", Map([Row(3, 10), Row(5, 10)], 45)[0].Availability, Cms.Availability.Low),
            ("no max / stock 3", Map([Row(3, null)], 45)[0].Availability, Cms.Availability.Available),
        ];
        var failed = cases.Where(c => c.Actual != c.Expected).Select(c => $"{c.Case}: {c.Actual}, expected {c.Expected}").ToList();

        // R-B2 merge rule, through the same JSON reader the poller uses: two rows of one product (one with the "SM:" prefix)
        // become one item with both slot numbers ascending — one sent as a string, one as a number, a non-numeric one
        // dropped — and productKey = Fold(name).
        const string twoRows = """
            {"result":[
              {"stock_id":7,"type":"PRODUCT","name":"SM: Red Bull","amount":2,"amount_max":10,"selections":[{"price":2.5,"selection":"12"}]},
              {"stock_id":3,"type":"PRODUCT","name":"Red Bull","amount":1,"amount_max":10,"selections":[{"price":2,"selection":3},{"price":2,"selection":"A1"}]}
            ]}
            """;
        var merged = Map(JsonSerializer.Deserialize<VendonProducts>(twoRows, JsonSerializerOptions.Web)!.Result!, 45);
        if (merged is not [{ ProductKey: "red bull", Name: "Red Bull", PriceCents: 200, Selections: [3, 12] } item] || item.ProductKey != Fold(item.Name))
            failed.Add("two rows of one product: " + JsonSerializer.Serialize(merged));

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

    // docs/PLAN.md §4.2 "Product search" (B9): accent- and case-insensitive key, the same rule the frontend uses for places.
    public static string Fold(string s) =>
        string.Concat(s.Normalize(NormalizationForm.FormD)
                .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark))
            .ToLowerInvariant().Trim();

    // docs/PLAN.md §4.2 "Category keywords": first list with a substring hit on the lower-cased name wins; none → Other.
    public static Category Categorize(string name)
    {
        var n = name.ToLowerInvariant();
        foreach (var (category, keywords) in Keywords)
            if (keywords.Any(n.Contains)) return category;
        return Category.Other;
    }

    // ponytail: the rule is a substring list, not a brand database — it will misfile a few of the 2779 catalogue items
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
    ];
}
