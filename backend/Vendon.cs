using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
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
record MachineStock(int MachineId, DateTime? UpdatedAt, List<StockItem> Items);
record StockItem(string ProductKey, string Name, Category Category, Availability Availability, int? PriceCents, List<int> Selections,
    List<int> VendonIds);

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
    ConcurrentDictionary<int, MachineStock> stock, ProductNodes products) : BackgroundService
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
            stock[id] = new MachineStock(id, items.Count == 0 ? null : DateTime.UtcNow, items);
            fetched++;
        }
        log.LogInformation("Vendon pass done: {Fetched}/{Machines} machines in {Elapsed:F1} s.", fetched, machines.Count, watch.Elapsed.TotalSeconds);

        // §5.3: product nodes for new product keys, after the pass, over every list held (a machine whose fetch failed this
        // time still counts with its previous list). Own catch: a content-side failure never costs a stock refresh.
        try { products.Sync(stock.Values.SelectMany(s => s.Items)); }
        catch (Exception e) { log.LogWarning("Product nodes not synced: {Error}: {Message}", e.GetType().Name, e.Message); }
    }

    // null = this fetch failed (already logged); the caller keeps the previous entry.
    async Task<List<StockItem>?> FetchAsync(HttpClient client, int id, int vendonId, int lowPercent, CancellationToken ct)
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
    // docs/PLAN.md §4.2 "Mapping of result[]" with the §5.2 changes (R-B2) and B6 (R-B3). Vendon lists one product under several
    // stock ids and slots on one machine, so rows are grouped by the folded cleaned name — the group's productKey (NF6), unique
    // within the list by construction: availability from the summed stock and capacity (B12), price the lowest, selections
    // every slot number of the group's rows, distinct and ascending (B7). B6 (§5.3): a row in a slot without a price counts,
    // and a group with no price at all keeps priceCents null ("ohne Preisangabe", never 0,00 €); a row in no slot at all
    // (no selections) is not in the machine and is ignored, as is a bookkeeping row (HiddenPrefixes, B10).
    // The counts stay inside this method: only the Availability value leaves the server (B12). The stock ids stay on the
    // server too (NF6): they go only into the product node's vendonIds.
    public static List<StockItem> Map(List<VendonProduct> products, int lowPercent) =>
        products
            .Where(p => p.Type == "PRODUCT" && p.Name is not null && p.Selections is { Count: > 0 })
            .Select(p => (Name: CleanName(p.Name!), p.Amount, p.AmountMax, Selections: p.Selections!, StockId: Int(p.StockId),
                Prices: p.Selections!.Select(s => s.Price).OfType<decimal>().ToList()))
            .Where(p => p.Name.Length > 0 && !HiddenPrefixes.Any(h => p.Name.StartsWith(h, StringComparison.OrdinalIgnoreCase)))
            .GroupBy(p => Fold(p.Name), StringComparer.Ordinal)
            .Select(g => new StockItem(g.Key, g.First().Name, Categorize(g.First().Name),
                Availability(g.Sum(p => p.Amount), g.Sum(p => p.AmountMax > 0 ? p.AmountMax.Value : 0), lowPercent),
                g.SelectMany(p => p.Prices).ToList() is { Count: > 0 } prices ? Math.Max(0, (int)Math.Round(prices.Min() * 100)) : null,
                g.SelectMany(p => p.Selections).Select(s => Int(s.Selection)).OfType<int>().Distinct().Order().ToList(),
                g.Select(p => p.StockId).OfType<int>().Distinct().Order().ToList()))
            .OrderBy(i => i.Category)
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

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

    // The startup self-check — the one runnable check, no test project (docs/PLAN.md §10). A mismatch throws, so a broken rule
    // never serves a page. Pflichtenheft B2 cases at the default 45 % (no max → only Available or SoldOut), the R-B2 merge
    // rule, B6 (no price → null) and the §5.3 visibility precedence (Pflichtenheft B11 + L5).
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
            ("no max / stock 1", Map([Row(1, null)], 45)[0].Availability, Cms.Availability.Available),
            ("no max / stock 0", Map([Row(0, null)], 45)[0].Availability, Cms.Availability.SoldOut),
        ];
        var failed = cases.Where(c => c.Actual != c.Expected).Select(c => $"{c.Case}: {c.Actual}, expected {c.Expected}").ToList();

        // R-B2 merge rule, through the same JSON reader the poller uses: two rows of one product (one with the "SM:" prefix)
        // become one item with both slot numbers ascending — one sent as a string, one as a number, a non-numeric one
        // dropped — productKey = Fold(name), and both stock ids kept for vendonIds.
        const string twoRows = """
            {"result":[
              {"stock_id":7,"type":"PRODUCT","name":"SM: Red Bull","amount":2,"amount_max":10,"selections":[{"price":2.5,"selection":"12"}]},
              {"stock_id":3,"type":"PRODUCT","name":"Red Bull","amount":1,"amount_max":10,"selections":[{"price":2,"selection":3},{"price":2,"selection":"A1"}]},
              {"stock_id":9,"type":"PRODUCT","name":"Gratis Wasser","amount":1,"amount_max":10,"selections":[{"price":null,"selection":5}]}
            ]}
            """;
        var merged = Map(JsonSerializer.Deserialize<VendonProducts>(twoRows, JsonSerializerOptions.Web)!.Result!, 45);
        if (merged is not [{ ProductKey: "gratis wasser", PriceCents: null }, { ProductKey: "red bull", Name: "Red Bull", PriceCents: 200, Selections: [3, 12], VendonIds: [3, 7] } item]
            || item.ProductKey != Fold(item.Name))
            failed.Add("merge / no price: " + JsonSerializer.Serialize(merged));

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
