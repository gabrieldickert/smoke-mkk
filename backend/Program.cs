using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using SmokeMkk.Cms;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.Notifications;
using Umbraco.Cms.Core.PublishedCache;
using Umbraco.Cms.Core.Services.Navigation;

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
        // read-only file in the container). ponytail: a fresh key per process start — R1 serves no image crops; when editors
        // upload images, set Umbraco__CMS__Imaging__HMACSecretKey in the environment for stable crop URLs (it wins here).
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

// The poller's dictionary (docs/PLAN.md §4.2 "Vendon poll"): machine number → the last list fetched from Vendon.
var stock = new ConcurrentDictionary<int, InventoryDto>();
builder.Services.AddSingleton(stock);
if (vendonConfigured)
    builder.Services.AddHostedService(sp => new VendonPoller(sp.GetRequiredService<PublishedSite>(),
        sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<VendonPoller>>(),
        TimeSpan.FromSeconds(pollSeconds), stock));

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

    // Published locations with at least one published machine; ids are the location node ids, machines keep their number.
    api.MapGet("/api/locations", (PublishedSite site) =>
            site.Locations()
                .Select(l => (Node: l, Machines: site.Machines(l)
                    .OrderBy(m => m.Label, StringComparer.Ordinal).ThenBy(m => m.Number)
                    .Select(m => new MachineDto(m.Number, m.Label, m.PictureUrl)).ToList()))
                .Where(l => l.Machines.Count > 0)
                .OrderBy(l => l.Node.Name, PublishedSite.German)
                .Select(l => new LocationDto(l.Node.Id, PublishedSite.Text(l.Node, "slug") ?? "", l.Node.Name,
                    PublishedSite.Text(l.Node, "street") ?? "", PublishedSite.Text(l.Node, "postalCode") ?? "",
                    PublishedSite.Text(l.Node, "city") ?? "",
                    (double)PublishedSite.Value<decimal>(l.Node, "lat"), (double)PublishedSite.Value<decimal>(l.Node, "lng"),
                    PublishedSite.Text(l.Node, "googleMapsUrl"), l.Machines))
                .ToList())
        .CacheOutput(p => p.Expire(TimeSpan.FromSeconds(60)));

    // Live stock from the poller's dictionary (docs/PLAN.md §4.2 "Vendon poll", §5). Order: 404 machine not published →
    // 503 key not configured → 503 nothing fetched yet for this machine → 200. No output cache: the dictionary is the cache.
    // B13 "Stale stock": a list older than settings.staleMinutes goes out with every availability Unknown (names and prices
    // stay); decided per request from the clock, the dictionary is never changed. A null updatedAt (empty list) is never stale.
    api.MapGet("/api/machines/{id:int}/inventory", (int id, PublishedSite site) =>
    {
        if (!site.Machines().Any(m => m.Number == id))
            return Results.Problem(statusCode: StatusCodes.Status404NotFound);
        if (!vendonConfigured)
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, detail: "Live stock is not configured.");
        if (!stock.TryGetValue(id, out var entry))
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, detail: "Stock not loaded yet.");
        if (entry.UpdatedAt < DateTime.UtcNow.AddMinutes(-site.StaleMinutes()))
            entry = entry with { Items = entry.Items.Select(i => i with { Availability = Availability.Unknown }).ToList() };
        return Results.Ok(entry);
    });

    // Product search over the poller's dictionary (docs/PLAN.md §4.2 "Product search", §5). No Vendon call, no cache.
    // Only machines published right now: the dictionary keeps an entry of a machine unpublished after it was polled.
    // ponytail: linear scan over ≈ 39 × 60 strings per request, fine for a decade.
    api.MapGet("/api/search", (string? q, PublishedSite site) =>
    {
        var query = Vendon.Fold(q ?? "");
        if (query.Length is < 2 or > 60) return Results.Ok(new List<SearchHitDto>());
        var published = site.Machines().Select(m => m.Number).ToHashSet();
        var hits = stock.Values
            .Where(inv => published.Contains(inv.MachineId))
            .Select(inv => new SearchHitDto(inv.MachineId,
                inv.Items.Where(i => i.Availability != Availability.SoldOut && Vendon.Fold(i.Name).Contains(query, StringComparison.Ordinal))
                    .Select(i => i.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).Take(5).ToList()))
            .Where(h => h.Products.Count > 0)
            .OrderBy(h => h.MachineId)
            .ToList();
        return Results.Ok(hits);
    });
}

// docs/PLAN.md §5 — wire names are camelCase (System.Text.Json web defaults), enums as strings.
record LocationDto(int Id, string Slug, string Name, string Street, string PostalCode, string City, double Lat, double Lng, string? GoogleMapsUrl, List<MachineDto> Machines);
record MachineDto(int Id, string Label, string? PictureUrl);
record InventoryItemDto(int ProductId, string Name, Category Category, Availability Availability, int PriceCents);   // B12: never a count
record InventoryDto(int MachineId, DateTime? UpdatedAt, List<InventoryItemDto> Items);
record SearchHitDto(int MachineId, List<string> Products);   // B9: a machine whose current stock matches a product search

// docs/PLAN.md §5.1 read side: the published tree locationList → location → machine and the settings node, walked from the
// roots so only nodes whose whole path is published count ("published = public"). Used by the §5 routes and the poller.
// ponytail: walks ≈ 65 cached nodes per call, no index; fine for hundreds of machines.
class PublishedSite(IDocumentNavigationQueryService nav, IPublishedContentCache cache)
{
    public static readonly StringComparer German = StringComparer.Create(CultureInfo.GetCultureInfo("de-DE"), false);

    public record MachineNode(int Number, int VendonId, string Label, string? PictureUrl);

    IEnumerable<IPublishedContent> Published(IEnumerable<Guid> keys) => keys.Select(k => cache.GetById(k)).OfType<IPublishedContent>();
    IEnumerable<IPublishedContent> Roots(string alias) => nav.TryGetRootKeysOfType(alias, out var keys) ? Published(keys) : [];
    IEnumerable<IPublishedContent> Children(IPublishedContent parent, string alias) =>
        nav.TryGetChildrenKeysOfType(parent.Key, alias, out var keys) ? Published(keys) : [];

    public IEnumerable<IPublishedContent> Locations() => Roots("locationList").SelectMany(l => Children(l, "location"));

    public IEnumerable<MachineNode> Machines(IPublishedContent location) =>
        Children(location, "machine").Select(m => new MachineNode(Value<int>(m, "number"), Value<int>(m, "vendonId"),
            Text(m, "label") ?? "", Text(m, "pictureUrl")));

    public IEnumerable<MachineNode> Machines() => Locations().SelectMany(Machines);

    IPublishedContent? Settings() => Roots("settings").FirstOrDefault();
    public int LowPercent() => Vendon.LowPercent(Settings() is { } s ? Value<int?>(s, "stockLowPercent") : null);
    public int StaleMinutes() => Vendon.StaleMinutes(Settings() is { } s ? Value<int?>(s, "staleMinutes") : null);

    public static T? Value<T>(IPublishedContent node, string alias) => node.GetProperty(alias)?.GetValue() is T v ? v : default;
    // Empty text = null (§5.1: empty googleMapsUrl / pictureUrl are null in §5).
    public static string? Text(IPublishedContent node, string alias) => Value<string>(node, alias) is { Length: > 0 } t ? t.Trim() : null;
}
