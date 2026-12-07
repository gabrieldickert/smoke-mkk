using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using SmokeMkk.Cms;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.Notifications;
using Umbraco.Cms.Core.PublishedCache;
using Umbraco.Cms.Core.Services.Navigation;
using Umbraco.Extensions;

var builder = WebApplication.CreateBuilder(args);

// Secrets come only from the environment (.env via scripts/dev.ps1, compose) and are mapped onto Umbraco's keys in memory,
// so no value is ever written to a file (docs/PLAN.md §4.2 "Rebuild"). An unset DELIVERY_API_KEY leaves the Delivery API
// closed (PublicAccess=false in appsettings.json), never open.
var cfg = builder.Configuration;
builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Umbraco:CMS:Unattended:UnattendedUserName"] = cfg["UMBRACO_ADMIN_NAME"],
        ["Umbraco:CMS:Unattended:UnattendedUserEmail"] = cfg["UMBRACO_ADMIN_EMAIL"],
        ["Umbraco:CMS:Unattended:UnattendedUserPassword"] = cfg["UMBRACO_ADMIN_PASSWORD"],
        ["Umbraco:CMS:DeliveryApi:ApiKey"] = cfg["DELIVERY_API_KEY"],
        // Without a configured key the installer generates one and writes it into appsettings.json (a secret in git, and a
        // read-only file in the container). ponytail: a fresh key per process start, so every restart re-signs the §5.2 photo
        // URLs and an old URL still cached (Nuxt ≤ 60 s) answers 400 until it expires; set Umbraco__CMS__Imaging__HMACSecretKey
        // in the environment (it wins here) wherever that minute matters — production, before the first editor photo.
        ["Umbraco:CMS:Imaging:HMACSecretKey"] = string.IsNullOrEmpty(cfg["Umbraco:CMS:Imaging:HMACSecretKey"])
            ? Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)) : null,
    }
    .Where(p => !string.IsNullOrWhiteSpace(p.Value)));

builder.CreateUmbracoBuilder()
    .AddBackOffice()
    .AddWebsite()
    .AddDeliveryApi()
    .AddComposers()
    .AddNotificationAsyncHandler<UnattendedInstallNotification, GermanAdmin>()
    .Build();

// §5 routes only: minimal-API JSON (camelCase by default) gets string enums. Umbraco's own controllers use their own
// MVC JSON options and are not touched.
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOutputCache();
builder.Services.AddProblemDetails();
builder.Services.AddSingleton<PublishedSite>();

// Vendon Cloud API (docs/PLAN.md §3, §4.2). The key is the trust boundary (CLAUDE.md §5.2): it lives only in this
// header, is never logged, never put in a URL, never returned. Empty or unset = not configured → the route answers 503
// and the poller does not start.
var vendonKey = cfg["VENDON_API_KEY"];
var vendonConfigured = !string.IsNullOrWhiteSpace(vendonKey);
var pollSeconds = int.TryParse(cfg["VENDON_POLL_SECONDS"], out var s) ? Math.Max(10, s) : 60;
Vendon.CheckAvailability();   // B12: throws before the host starts if the rule disagrees with the Lastenheft cases
var vendonBaseUrl = cfg["VENDON_BASE_URL"];
if (string.IsNullOrWhiteSpace(vendonBaseUrl)) vendonBaseUrl = "https://cloud.vendon.net/rest/v1.9.0/";
if (!vendonBaseUrl.EndsWith('/')) vendonBaseUrl += "/";   // relative "machine/{id}/products" must append, not replace the last segment
// Registered even without the key so the poller's IHttpClientFactory always resolves; without the key the poller
// never starts and the client carries no header. HttpClient's own log lines are held at Warning by the Serilog
// "System" override in appsettings.json.
builder.Services.AddHttpClient("vendon", c =>
    {
        c.BaseAddress = new Uri(vendonBaseUrl);
        c.Timeout = TimeSpan.FromSeconds(10);
        if (vendonConfigured) c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Token", vendonKey);
        c.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    })
    .RedactLoggedHeaders(["Authorization"]);   // the factory's handler logs headers at Trace; never the key, even then

// The poller's dictionary (docs/PLAN.md §4.2 "Vendon poll"): machine number → the last list fetched from Vendon, still in
// Vendon's terms; the routes below project it per request (§5.3 visibility, L5 switches, editor fields).
var stock = new ConcurrentDictionary<int, MachineStock>();
builder.Services.AddSingleton(stock);
builder.Services.AddSingleton<ProductNodes>();
if (vendonConfigured)
    builder.Services.AddHostedService(sp => new VendonPoller(sp.GetRequiredService<PublishedSite>(),
        sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<VendonPoller>>(),
        TimeSpan.FromSeconds(pollSeconds), stock, sp.GetRequiredService<ProductNodes>()));

var app = builder.Build();

// Unattended install, then uSync's startup import (doc types and data types; it runs inside the boot, BackgroundStartup
// is off), then the one-time content seed. Hosted services — the poller — start only with app.RunAsync(), after the seed.
await app.BootUmbracoAsync();
Seeder.Run(app.Services);

app.UseUmbraco()
    .WithMiddleware(u =>
    {
        u.UseBackOffice();
        u.UseWebsite();
        u.AppBuilder.UseOutputCache();   // after routing, so CacheOutput() on /api/locations applies
    })
    .WithEndpoints(u =>
    {
        u.UseBackOfficeEndpoints();
        u.UseWebsiteEndpoints();
        MapApi(u.EndpointRouteBuilder);
    });

await app.RunAsync();

// docs/PLAN.md §5. Explicit routes outrank Umbraco's catch-all content route.
void MapApi(IEndpointRouteBuilder api)
{
    api.MapGet("/health", () => "ok");

    // NF10 (docs/PLAN.md §5.2): healthy = the key is configured and every published machine has a poller entry that is not
    // stale by settings.staleMinutes (the inventory route's rule: an empty list, updatedAt null, is never stale). The body is
    // the one word, nothing else — no machine ids, no counts.
    api.MapGet("/health/vendon", (PublishedSite site) =>
    {
        var staleMinutes = site.StaleMinutes();
        var healthy = vendonConfigured && site.Machines().All(m => stock.TryGetValue(m.Number, out var e) && !Stale(e, staleMinutes));
        return healthy ? Results.Text("healthy") : Results.Text("unhealthy", statusCode: StatusCodes.Status503ServiceUnavailable);
    });

    // Published locations with at least one published machine; ids are the location node ids, machines keep their number.
    api.MapGet("/api/locations", (PublishedSite site) =>
            site.Locations()
                .Select(l => (Node: l, Machines: site.Machines(l)
                    .OrderBy(m => m.Label, StringComparer.Ordinal).ThenBy(m => m.Number)
                    .Select(m => new MachineDto(m.Number, m.Label, PublishedSite.Photo(m.Node) ?? PublishedSite.Text(m.Node, "pictureUrl")))
                    .ToList()))
                .Where(l => l.Machines.Count > 0)
                .OrderBy(l => l.Node.Name, PublishedSite.German)
                .Select(l => new LocationDto(l.Node.Id, PublishedSite.Text(l.Node, "slug") ?? "", l.Node.Name,
                    PublishedSite.Text(l.Node, "street") ?? "", PublishedSite.Text(l.Node, "postalCode") ?? "",
                    PublishedSite.Text(l.Node, "city") ?? "",
                    (double)PublishedSite.Value<decimal>(l.Node, "lat"), (double)PublishedSite.Value<decimal>(l.Node, "lng"),
                    PublishedSite.Text(l.Node, "googleMapsUrl"), l.Machines,
                    PublishedSite.Text(l.Node, "note"), PublishedSite.Access(l.Node), PublishedSite.Photo(l.Node)))
                .ToList())
        .CacheOutput(p => p.Expire(TimeSpan.FromSeconds(60)));

    // Live stock from the poller's dictionary (docs/PLAN.md §4.2 "Vendon poll", §5, §5.3). Order: 404 machine not published →
    // 503 key not configured → 503 nothing fetched yet for this machine → 200. No output cache: the dictionary is the cache,
    // and every answer (errors too) says Cache-Control: no-store (Pflichtenheft B2).
    // §5.3: only the rows the visibility rule lets through, with the editor's name and category, the L5 nulls and the
    // product image; sorted by the category nodes' order, then name; chips = the present categories whose showFilter is on.
    // B13 "Stale stock": a list older than settings.staleMinutes goes out with every shown availability Unknown.
    api.MapGet("/api/machines/{id:int}/inventory", (int id, PublishedSite site) =>
    {
        var machine = site.Machines().FirstOrDefault(m => m.Number == id);
        if (machine is null)
            return Results.Problem(statusCode: StatusCodes.Status404NotFound);
        if (!vendonConfigured)
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, detail: "Live stock is not configured.");
        if (!stock.TryGetValue(id, out var entry))
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, detail: "Stock not loaded yet.");
        var stale = Stale(entry, site.StaleMinutes());
        var shown = Shown(entry, machine, site.Catalog()).ToList();
        return Results.Ok(new InventoryDto(id, entry.UpdatedAt,
            shown.OrderBy(s => s.Category.Order).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                .Select(s => new InventoryItemDto(s.Item.ProductKey, s.Name, s.Category.Key, Availability(s, stale),
                    s.Category.ShowPrice ? s.Item.PriceCents : null, s.Category.ShowSelection ? s.Item.Selections : [], Image(s)))
                .ToList(),
            shown.Select(s => s.Category).Where(c => c.ShowFilter).DistinctBy(c => c.Key).OrderBy(c => c.Order)
                .Select(c => new CategoryInfoDto(c.Key, c.Name)).ToList()));
    }).AddEndpointFilter(NoStore);

    // Product search over the poller's dictionary (docs/PLAN.md §4.2 "Product search", §5.2 B10, §5.3). No Vendon call, no
    // cache, Cache-Control: no-store. Only machines published right now (the dictionary keeps an entry of a machine
    // unpublished after it was polled), only rows the visibility rule shows on that machine, and only categories whose
    // `searchable` is on — hidden products are never found. The query matches the productKey (folded Vendon name) or the
    // folded display name. Sold-out included; per machine at most 5, best availability first (Available, Low, Unknown or
    // L5-null, SoldOut), then name; machines by number — the frontend ranks machines with an available match first.
    // ponytail: linear scan over ≈ 39 × 60 rows per request, fine for a decade.
    api.MapGet("/api/search", (string? q, PublishedSite site) =>
    {
        var query = Vendon.Fold(q ?? "");
        if (query.Length is < 2 or > 60) return Results.Ok(new List<SearchHitDto>());
        var staleMinutes = site.StaleMinutes();
        var catalog = site.Catalog();
        var hits = site.Machines().DistinctBy(m => m.Number)
            .Select(m => (Machine: m, Entry: stock.GetValueOrDefault(m.Number)))
            .Where(x => x.Entry is not null)
            .Select(x =>
            {
                var stale = Stale(x.Entry!, staleMinutes);
                return new SearchHitDto(x.Machine.Number, Shown(x.Entry!, x.Machine, catalog)
                    .Where(s => s.Category.Searchable && (s.Item.ProductKey.Contains(query, StringComparison.Ordinal)
                        || Vendon.Fold(s.Name).Contains(query, StringComparison.Ordinal)))
                    .OrderBy(s => SearchRank(Availability(s, stale))).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Take(5)
                    .Select(s => new SearchProductDto(s.Name, s.Category.ShowPrice ? s.Item.PriceCents : null, Availability(s, stale), Image(s)))
                    .ToList());
            })
            .Where(h => h.Products.Count > 0)
            .OrderBy(h => h.MachineId)
            .ToList();
        return Results.Ok(hits);
    }).AddEndpointFilter(NoStore);
}

// Pflichtenheft B2: inventory and search answers are never stored by a browser or proxy, error answers included.
static async ValueTask<object?> NoStore(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
{
    context.HttpContext.Response.Headers.CacheControl = "no-store";
    return await next(context);
}

// docs/PLAN.md §5.3 "Visibility (B11 + L5)" for one machine: the product node (if any) supplies display name, editor category
// and hiddenGlobally; without a node the row keeps its Vendon name and keyword category and is not hidden globally. A row
// whose category has no published category node is absent: the L5 switches are unknown, and the legal gate fails closed.
static IEnumerable<ShownRow> Shown(MachineStock entry, PublishedSite.MachineNode machine, PublishedSite.CatalogView catalog)
{
    var hideHere = PublishedSite.ProductKeys(machine.Node, "hideHere");
    var showHere = PublishedSite.ProductKeys(machine.Node, "showHere");
    foreach (var item in entry.Items)
    {
        var product = catalog.Products.GetValueOrDefault(item.ProductKey);
        if (!catalog.Categories.TryGetValue(product?.Category ?? item.Category, out var category)) continue;
        if (!Vendon.Visible(category.ShowProducts, hideHere.Contains(item.ProductKey), showHere.Contains(item.ProductKey),
                product?.HiddenGlobally ?? false)) continue;
        yield return new ShownRow(item, product, category, product?.DisplayName ?? item.Name);
    }
}
// L5: null when the category hides the traffic light; B13: Unknown when the list is stale.
static Availability? Availability(ShownRow s, bool stale) =>
    !s.Category.ShowAvailability ? null : stale ? SmokeMkk.Cms.Availability.Unknown : s.Item.Availability;
// B8 + L5: the product image as a signed 400×400 WebP crop; built here because it needs the request (never in the poller).
static string? Image(ShownRow s) => s.Category.ShowImage && s.Product is { } p ? PublishedSite.Image(p.Node) : null;

// B13 "Stale stock": a list older than settings.staleMinutes goes out with every availability Unknown (names and prices stay);
// decided per request from the clock, the dictionary is never changed. A null updatedAt (empty list) is never stale.
static bool Stale(MachineStock entry, int staleMinutes) => entry.UpdatedAt < DateTime.UtcNow.AddMinutes(-staleMinutes);
static int SearchRank(Availability? a) => a switch
{
    SmokeMkk.Cms.Availability.Available => 0, SmokeMkk.Cms.Availability.Low => 1, SmokeMkk.Cms.Availability.SoldOut => 3, _ => 2,
};

record ShownRow(StockItem Item, PublishedSite.ProductNode? Product, PublishedSite.CategoryNode Category, string Name);

// docs/PLAN.md §5 — wire names are camelCase (System.Text.Json web defaults), enums as strings.
// §5.2 (R-B2): Location gains note / access / photoUrl, InventoryItem trades productId for productKey + selections, SearchHit
// carries name, price and traffic light per product.
record LocationDto(int Id, string Slug, string Name, string Street, string PostalCode, string City, double Lat, double Lng, string? GoogleMapsUrl, List<MachineDto> Machines,
    string? Note, AccessDto? Access, string? PhotoUrl);
record AccessDto(AccessKind Kind, string? Text);   // ST8; null on the location when the editor chose no kind
enum AccessKind { Always, OpeningHours, Other }
record MachineDto(int Id, string Label, string? PictureUrl);   // the uploaded photo first, else the Vendon URL text field
// §5.3 (R-B3): L5 nulls (availability, priceCents; selections []), imageUrl, the editor's name and category, chips.
record CategoryInfoDto(Category Key, string Name);   // name = the category node's name (B9)
record InventoryItemDto(string ProductKey, string Name, Category Category, Availability? Availability, int? PriceCents, List<int> Selections,
    string? ImageUrl);   // B12: never a count
record InventoryDto(int MachineId, DateTime? UpdatedAt, List<InventoryItemDto> Items, List<CategoryInfoDto> Categories);
record SearchProductDto(string Name, int? PriceCents, Availability? Availability, string? ImageUrl);
record SearchHitDto(int MachineId, List<SearchProductDto> Products);   // B10: a machine whose current stock matches a product search

// docs/PLAN.md §5.1 read side: the published tree locationList → location → machine and the settings node, walked from the
// roots so only nodes whose whole path is published count ("published = public"). Used by the §5 routes and the poller.
// ponytail: walks ≈ 65 cached nodes per call, no index; fine for hundreds of machines.
class PublishedSite(IDocumentNavigationQueryService nav, IPublishedContentCache cache)
{
    public static readonly StringComparer German = StringComparer.Create(CultureInfo.GetCultureInfo("de-DE"), false);

    // Node stays attached so a §5 route can build the photo URL inside its request; the poller never touches it.
    public record MachineNode(int Number, int VendonId, string Label, IPublishedContent Node);

    IEnumerable<IPublishedContent> Published(IEnumerable<Guid> keys) => keys.Select(k => cache.GetById(k)).OfType<IPublishedContent>();
    IEnumerable<IPublishedContent> Roots(string alias) => nav.TryGetRootKeysOfType(alias, out var keys) ? Published(keys) : [];
    IEnumerable<IPublishedContent> Children(IPublishedContent parent, string alias) =>
        nav.TryGetChildrenKeysOfType(parent.Key, alias, out var keys) ? Published(keys) : [];

    public IEnumerable<IPublishedContent> Locations() => Roots("locationList").SelectMany(l => Children(l, "location"));

    public IEnumerable<MachineNode> Machines(IPublishedContent location) =>
        Children(location, "machine").Select(m => new MachineNode(Value<int>(m, "number"), Value<int>(m, "vendonId"),
            Text(m, "label") ?? "", m));

    public IEnumerable<MachineNode> Machines() => Locations().SelectMany(Machines);

    // §5.3 read side: the published category nodes (key → L5 switches, display name, position in the backoffice order) and
    // the published product nodes (productKey → editor fields). Read per request from the published cache, no content service.
    // ponytail: walks ≈ 6 + 500 cached nodes per inventory or search request; if that ever shows in the response times, cache
    // the view and drop it on ContentCacheRefresherNotification.
    public record CategoryNode(Category Key, string Name, int Order, bool ShowProducts, bool ShowImage, bool ShowPrice,
        bool ShowAvailability, bool Searchable, bool ShowFilter, bool ShowSelection);
    public record ProductNode(string? DisplayName, Category? Category, bool HiddenGlobally, IPublishedContent Node);
    public record CatalogView(Dictionary<Category, CategoryNode> Categories, Dictionary<string, ProductNode> Products);

    public CatalogView Catalog()
    {
        var categories = new Dictionary<Category, CategoryNode>();
        var order = 0;
        foreach (var c in Roots("categoryList").SelectMany(l => Children(l, "category")).OrderBy(c => c.SortOrder))
            if (Vendon.ParseCategory(Text(c, "categoryKey")) is { } key)
                categories.TryAdd(key, new CategoryNode(key, c.Name, order++, Value<bool>(c, "showProducts"), Value<bool>(c, "showImage"),
                    Value<bool>(c, "showPrice"), Value<bool>(c, "showAvailability"), Value<bool>(c, "searchable"),
                    Value<bool>(c, "showFilter"), Value<bool>(c, "showSelection")));
        var products = new Dictionary<string, ProductNode>(StringComparer.Ordinal);
        foreach (var p in Roots("productList").SelectMany(l => Children(l, "product")))
            if (Text(p, "productKey") is { } key)
                products.TryAdd(key, new ProductNode(Text(p, "displayName"), Vendon.ParseCategory(Text(p, "category")),
                    Value<bool>(p, "hiddenGlobally"), p));
        return new(categories, products);
    }

    // machine.hideHere / showHere (Multinode Treepicker limited to `product`): the productKeys of the picked published products.
    public static HashSet<string> ProductKeys(IPublishedContent machine, string alias) =>
        (Value<IEnumerable<IPublishedContent>>(machine, alias) ?? []).Select(p => Text(p, "productKey")).OfType<string>()
            .ToHashSet(StringComparer.Ordinal);

    // §5.3 B8: product.image as a 400×400 WebP crop, signed like the §5.2 photos; needs the request's UmbracoContext.
    public static string? Image(IPublishedContent product) =>
        Value<MediaWithCrops>(product, "image")?.GetCropUrl(width: 400, height: 400, furtherOptions: "&format=webp") is { Length: > 0 } url ? url : null;

    IPublishedContent? Settings() => Roots("settings").FirstOrDefault();
    public int LowPercent() => Vendon.LowPercent(Settings() is { } s ? Value<int?>(s, "stockLowPercent") : null);
    public int StaleMinutes() => Vendon.StaleMinutes(Settings() is { } s ? Value<int?>(s, "staleMinutes") : null);

    public static T? Value<T>(IPublishedContent node, string alias) => node.GetProperty(alias)?.GetValue() is T v ? v : default;
    // Empty text = null (§5.1: empty googleMapsUrl / pictureUrl are null in §5).
    public static string? Text(IPublishedContent node, string alias) =>
        Value<string>(node, alias) is { } t && !string.IsNullOrWhiteSpace(t) ? t.Trim() : null;

    // §5.2 photo (single-image Media Picker): Umbraco's crop-URL builder, ≤ 960 px wide as WebP, site-relative and HMAC-signed
    // (an unsigned resize query is refused). It needs the request's UmbracoContext, so only §5 routes call it, never the poller.
    public static string? Photo(IPublishedContent node) =>
        Value<MediaWithCrops>(node, "photo")?.GetCropUrl(width: 960, furtherOptions: "&format=webp") is { Length: > 0 } url ? url : null;

    // §5.2 ST8. Umbraco 17's Dropdown stores the shown text (its server rejects value/label pairs), so the `Zugang` data type
    // lists the German labels and they are mapped here; the §5.2 values are accepted too, should the items ever become
    // `always` / `openingHours` / `other`. Nothing chosen (or an unknown text) → null, whatever accessText holds.
    public static AccessDto? Access(IPublishedContent node) => Text(node, "accessKind") switch
    {
        "Rund um die Uhr (24/7)" or "always" => new AccessDto(AccessKind.Always, Text(node, "accessText")),
        "Zu Öffnungszeiten" or "openingHours" => new AccessDto(AccessKind.OpeningHours, Text(node, "accessText")),
        "Sonstiges" or "other" => new AccessDto(AccessKind.Other, Text(node, "accessText")),
        _ => null,
    };
}
