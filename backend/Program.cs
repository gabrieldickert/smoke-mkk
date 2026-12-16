using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using SmokeMkk.Cms;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.Notifications;
using Umbraco.Cms.Core.PublishedCache;
using Umbraco.Cms.Core.Services;
using Umbraco.Cms.Core.Services.Navigation;
using Umbraco.Cms.Core.Sync;
using Umbraco.Cms.Infrastructure.DependencyInjection;
using Umbraco.Extensions;

// §5.17 B2 (R-B26): every startup self-check runs first, before the host is built; a mismatch throws and the process exits
// non-zero. With --self-check the process stops here: the SmokeSelfCheck target in the csproj runs that after every build, so a
// broken rule fails `dotnet build` (and the Docker publish) instead of the next start. No test project (§10).
SelfChecks();
if (args.Contains("--self-check"))
{
    Console.WriteLine("Smoke MKK self-check passed.");
    return;
}

var builder = WebApplication.CreateBuilder(args);

// Secrets come only from the environment (.env via scripts/dev.ps1, compose) and are mapped onto Umbraco's keys in memory,
// so no value is ever written to a file (docs/PLAN.md §4.2 "Rebuild"). An unset DELIVERY_API_KEY leaves the Delivery API
// closed (PublicAccess=false in appsettings.json), never open.
var cfg = builder.Configuration;
// §5.4 mail: SMTP_* / MAIL_FROM onto Umbraco:CMS:Global:Smtp. SMTP_HOST empty → Umbraco writes .eml files into the pickup
// folder instead of sending (development; umbraco/Data is git-ignored). Port 465 = TLS on connect, anything else STARTTLS
// (required, never a silent downgrade). SMTP_USER / SMTP_PASSWORD are mapped only when set and are never logged.
var smtpHost = cfg["SMTP_HOST"]?.Trim();
var smtpPort = int.TryParse(cfg["SMTP_PORT"], out var port) && port is > 0 and < 65536 ? port : 587;
var mailPickup = Path.Combine(builder.Environment.ContentRootPath, "umbraco", "Data", "mail-pickup");
if (string.IsNullOrEmpty(smtpHost)) Directory.CreateDirectory(mailPickup);
builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Umbraco:CMS:Unattended:UnattendedUserName"] = cfg["UMBRACO_ADMIN_NAME"],
        ["Umbraco:CMS:Unattended:UnattendedUserEmail"] = cfg["UMBRACO_ADMIN_EMAIL"],
        ["Umbraco:CMS:Unattended:UnattendedUserPassword"] = cfg["UMBRACO_ADMIN_PASSWORD"],
        ["Umbraco:CMS:DeliveryApi:ApiKey"] = cfg["DELIVERY_API_KEY"],
        // Signed image URLs (R-B5): IMAGING_HMAC_KEY is any string (dev.ps1 generates 32 random bytes as base64url); its UTF-8
        // bytes are the key, so no format can fail Umbraco's byte[] binding. Set → crop URLs stay valid across restarts.
        // Unset → Umbraco__CMS__Imaging__HMACSecretKey if present, else a fresh random key per process (without any key the
        // installer would write one into appsettings.json: a secret in git, and a read-only file in the container).
        // ponytail: with no key set, every restart re-signs the §5.2/§5.3 image URLs and an old URL still cached (Nuxt ≤ 60 s)
        // answers 400 until it expires; set IMAGING_HMAC_KEY wherever that minute matters — production, before the first photo.
        ["Umbraco:CMS:Imaging:HMACSecretKey"] = !string.IsNullOrWhiteSpace(cfg["IMAGING_HMAC_KEY"])
            ? Convert.ToBase64String(Encoding.UTF8.GetBytes(cfg["IMAGING_HMAC_KEY"]!.Trim()))
            : string.IsNullOrEmpty(cfg["Umbraco:CMS:Imaging:HMACSecretKey"]) ? Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)) : null,
        ["Umbraco:CMS:Global:Smtp:From"] = string.IsNullOrWhiteSpace(cfg["MAIL_FROM"]) ? Mail.DefaultFrom : cfg["MAIL_FROM"]!.Trim(),
        ["Umbraco:CMS:Global:Smtp:Host"] = smtpHost,
        ["Umbraco:CMS:Global:Smtp:Port"] = string.IsNullOrEmpty(smtpHost) ? null : smtpPort.ToString(CultureInfo.InvariantCulture),
        ["Umbraco:CMS:Global:Smtp:SecureSocketOptions"] = string.IsNullOrEmpty(smtpHost) ? null : smtpPort == 465 ? "SslOnConnect" : "StartTls",
        ["Umbraco:CMS:Global:Smtp:Username"] = cfg["SMTP_USER"],
        ["Umbraco:CMS:Global:Smtp:Password"] = cfg["SMTP_PASSWORD"],
        ["Umbraco:CMS:Global:Smtp:DeliveryMethod"] = string.IsNullOrEmpty(smtpHost) ? "SpecifiedPickupDirectory" : null,
        ["Umbraco:CMS:Global:Smtp:PickupDirectoryLocation"] = string.IsNullOrEmpty(smtpHost) ? mailPickup : null,
        // §5.5 preview: the public origin of `web` (no secret); appsettings.Development.json defaults it to the Nuxt dev server.
        ["Smoke:SiteUrl"] = cfg["SITE_URL"],
    }
    .Where(p => !string.IsNullOrWhiteSpace(p.Value)));

builder.CreateUmbracoBuilder()
    .AddBackOffice()
    .AddWebsite()
    .AddDeliveryApi()
    .AddComposers()
    // R-B38: a recreated container has a new hostname, so Umbraco would elect it Subscriber and skip uSync import, seeders and migrations. ponytail: one instance only, revisit if ever load balanced.
    .SetServerRegistrar<SingleServerRoleAccessor>()
    .AddNotificationAsyncHandler<UnattendedInstallNotification, GermanAdmin>()
    .AddNotificationAsyncHandler<uSync.BackOffice.uSyncImportStartingNotification, HomeSnapshot>()   // §5.6: saves home's flat values before uSync drops them
    .AddUrlProvider<PreviewUrls>()   // §5.5: preview URLs on the Nuxt site; normal URLs stay with Umbraco's default provider
    .AddNotificationHandler<ContentSavingNotification, TrackingCode>()   // §5.11: Tracking & Code — admins only, bad lines refused
    .AddNotificationHandler<ContentCopyingNotification, TrackingCode>()   // R-B34: a non-admin cannot copy settings into a second node
    .AddNotificationHandler<ContentSavingNotification, LocationMachines>()   // §5.14: picked Vendon machines → address, slug, validation
    .AddNotificationHandler<ContentSavedNotification, LocationMachines>()   // §5.14: … and the unpublished machine children
    .AddNotificationHandler<MediaSavingNotification, MediaDownscale>()   // §5.17 ST6: originals over 2400 px downscaled on save
    .AddNotificationHandler<ContentDeletedNotification, ProductWishVotes>()   // §5.17 B12: a deleted wish takes its votes along
    .Build();
// R-B34: replaces Umbraco's NoopHtmlSanitizer, so every rich-text save is sanitized (RteSanitizer below).
builder.Services.AddUnique<Umbraco.Cms.Core.Security.IHtmlSanitizer, RteSanitizer>();
// §5.17 L5 showInBanner (R-B27): the Delivery API's own response builder, wrapped so a banner whose category has showInBanner
// off is never delivered (query, item, children — every content endpoint goes through it).
var deliveryBuilder = builder.Services.Last(d => d.ServiceType == typeof(Umbraco.Cms.Core.DeliveryApi.IApiContentResponseBuilder));
builder.Services.Remove(deliveryBuilder);
builder.Services.Add(new ServiceDescriptor(typeof(Umbraco.Cms.Core.DeliveryApi.IApiContentResponseBuilder), sp => new BannerGate(
    (Umbraco.Cms.Core.DeliveryApi.IApiContentResponseBuilder)(deliveryBuilder.ImplementationInstance ?? deliveryBuilder.ImplementationFactory?.Invoke(sp)
        ?? ActivatorUtilities.CreateInstance(sp, deliveryBuilder.ImplementationType!))), deliveryBuilder.Lifetime));
// §5.17 A4 (R-B26): TOTP two-factor sign-in for backoffice users through Umbraco's own provider interface (own RFC 6238 code,
// no package). UMBRACO_REQUIRE_2FA=true (compose) makes it mandatory: TwoFactorRequired blocks the Management API for a
// signed-in user without 2FA except what the setup needs, and the SmokeBackoffice entry point opens the setup. Default false.
new Umbraco.Cms.Core.Security.BackOfficeIdentityBuilder(builder.Services).AddTwoFactorProvider<SmokeTotpProvider>(SmokeTotpProvider.Name);
builder.Services.AddSingleton(new TwoFactorPolicy(bool.TryParse(cfg["UMBRACO_REQUIRE_2FA"], out var require2fa) && require2fa));
builder.Services.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(o => o.Filters.Add<TwoFactorRequired>());
// R-B10: keys on the umbraco-data volume, so rebuilding the api container keeps backoffice sign-ins, form and preview tokens.
// ponytail: keys sit unencrypted on that volume (startup warns "No XML encryptor configured"); fine while only the host and
// the api container can read it. Upgrade: .ProtectKeysWithCertificate(...) with a certificate supplied through the environment.
builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(builder.Environment.ContentRootPath, "umbraco", "Data", "DataProtection-Keys")));

// §5 routes only: minimal-API JSON (camelCase by default) gets string enums. Umbraco's own controllers use their own
// MVC JSON options and are not touched.
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOutputCache();
builder.Services.AddProblemDetails();
builder.Services.AddSingleton<PublishedSite>();

// §5.4 forms and mail queue (K5–K10).
builder.Services.AddSingleton<FormTokens>();
builder.Services.AddSingleton<MaintenancePass>();   // §5.17 R-B31
builder.Services.AddSingleton<FaultSites>();
builder.Services.AddSingleton<MailQueue>();
builder.Services.AddHostedService<MailSender>();
builder.Services.AddSingleton<ProductWishVotes>();   // §5.17 B12 votes (ProductWishVote table)
// K8 rate limit, ASP.NET Core's built-in limiter, only on POST /api/forms/*: 5 per client IP per 10 minutes over all four
// forms (sliding window), then 60 per minute per form route in total. The per-IP limiter runs first, so a blocked client does
// not use up the shared minute. IPs live only in the limiter's memory. The client IP is RemoteIpAddress after the forwarded
// headers below, so behind Nuxt each visitor gets their own partition.
// R-B5 (Pflichtenheft A4): the backoffice sign-in POST gets its own per-IP window, 10 per 10 minutes (sliding), same client
// IP rule; it complements Umbraco's per-user lockout (appsettings.json Security) against guessing across many accounts.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // §5.17 B12 (R-B27): the product-wish POSTs (new wish, vote) get the same two rules — 5 per client IP per 10 minutes, then
    // 60 per minute in total — in their own partitions, so voting does not use up a visitor's contact-form allowance.
    // ponytail: 5 per 10 minutes also caps votes (a visitor voting for a 6th wish within 10 minutes gets 429); raise the
    // `wish ip` permits if OMS sees that in practice.
    static bool FormPost(HttpContext c) => HttpMethods.IsPost(c.Request.Method) && c.Request.Path.StartsWithSegments("/api/forms");
    static bool WishPost(HttpContext c) => HttpMethods.IsPost(c.Request.Method) && c.Request.Path.StartsWithSegments("/api/product-wishes");
    // R-B28: a new wish (not a vote) has its own window instead, 3 per client IP per 24 hours (sliding, hourly segments).
    // R-B34: exact-path partitions compare without trailing '/' — routing answers "/api/product-wishes/" too, so the bare
    // Equals let that spelling skip its window.
    static bool PathIs(HttpContext c, string path) => (c.Request.Path.Value ?? "").TrimEnd('/').Equals(path, StringComparison.OrdinalIgnoreCase);
    static bool WishCreate(HttpContext c) => HttpMethods.IsPost(c.Request.Method) && PathIs(c, "/api/product-wishes");
    // §5.17 Maintenance mode (R-B31): the public pass check gets the forms limiter's shape in its own partitions — per client IP
    // 30 per 10 minutes (Nuxt checks a passing editor's cookie at most once a minute per token, and in dev every check comes
    // from Nuxt's one address), then 60 per minute in total.
    static bool PassCheck(HttpContext c) => HttpMethods.IsGet(c.Request.Method) && c.Request.Path.StartsWithSegments("/api/maintenance-pass");
    // R-B34: the 2FA code step shares the sign-in window, so a code cannot be guessed faster than a password.
    static bool LoginPost(HttpContext c) => HttpMethods.IsPost(c.Request.Method)
        && (PathIs(c, "/umbraco/management/api/v1/security/back-office/login") || PathIs(c, "/umbraco/management/api/v1/security/back-office/verify-2fa"));
    static RateLimitPartition<string> PerIp(string key, int permits, int segments = 10, TimeSpan? window = null) =>
        RateLimitPartition.GetSlidingWindowLimiter(key, _ => new SlidingWindowRateLimiterOptions
            { PermitLimit = permits, Window = window ?? TimeSpan.FromMinutes(10), SegmentsPerWindow = segments, QueueLimit = 0 });
    // R-B35: the per-IP key is ClientIp.Key — an IPv6 client counts by its /64 (one household or VPS gets a whole /64, so
    // per-address windows were free to rotate around), IPv4 and IPv4-mapped IPv6 by the address.
    static string Ip(HttpContext c) => ClientIp.Key(c.Connection.RemoteIpAddress);
    o.GlobalLimiter = PartitionedRateLimiter.CreateChained(
        PartitionedRateLimiter.Create<HttpContext, string>(c =>
            FormPost(c) ? PerIp("ip " + Ip(c), 5) :
            WishCreate(c) ? PerIp("wish create ip " + Ip(c), 3, 24, TimeSpan.FromHours(24)) :
            WishPost(c) ? PerIp("wish ip " + Ip(c), 5) :
            PassCheck(c) ? PerIp("pass ip " + Ip(c), 30) :
            LoginPost(c) ? PerIp("login " + Ip(c), 10) : RateLimitPartition.GetNoLimiter("")),
        // R-B35: a vote (a wish POST that is not a new wish) also counts in a day window, 20 per client IP per 24 hours
        // (sliding, hourly segments), on top of the 5 per 10 minutes above.
        PartitionedRateLimiter.Create<HttpContext, string>(c =>
            WishPost(c) && !WishCreate(c) ? PerIp("vote day ip " + Ip(c), 20, 24, TimeSpan.FromHours(24)) : RateLimitPartition.GetNoLimiter("")),
        PartitionedRateLimiter.Create<HttpContext, string>(c => !FormPost(c) && !WishPost(c) && !PassCheck(c) ? RateLimitPartition.GetNoLimiter("") :
            RateLimitPartition.GetFixedWindowLimiter("route " + (PassCheck(c) ? "maintenance-pass" : WishPost(c) ? "product-wishes" : Forms.KindOf(c.Request.Path)),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 })));
});
// The client IP behind Nuxt (PM decision, R-B4): X-Forwarded-For, one hop, and only from a peer that
// is loopback (dev: Nuxt on the same machine) or in a private range (the compose network; api publishes no host port, so
// only web reaches it). Nuxt overwrites the header with its own socket peer's IP. Any other peer, or a request without the
// header, keeps the socket IP. Runs first in the pipeline (before UseUmbraco), so the limiter sees the forwarded address.
// ponytail: trusts any private-range peer, not just the web container; fine while api has no published port. When Caddy
// fronts web, Nuxt forwards Caddy's client IP (Caddy sets X-Forwarded-For, Nuxt passes its peer = Caddy on) — then either
// let Nuxt forward the header it got from Caddy and set ForwardLimit 2 with Caddy as a known proxy, or pin KnownProxies to
// the web container's address.
// R-FX1: Nuxt also sends host and proto so the backoffice's OpenIddict redirect_uri matches the browser's address (:5190/umbraco failed with "redirect_uri is not valid for this host").
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedHost | ForwardedHeaders.XForwardedProto;
    o.ForwardLimit = 1;
    o.KnownProxies.Clear();
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Add(IPAddress.Loopback);
    o.KnownProxies.Add(IPAddress.IPv6Loopback);
    foreach (var network in new[] { "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16" }) o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
});

// Vendon Cloud API (docs/PLAN.md §3, §4.2). The key is the trust boundary (CLAUDE.md §5.2): it lives only in this
// header, is never logged, never put in a URL, never returned. Empty or unset = not configured → the route answers 503
// and the poller does not start.
var vendonKey = cfg["VENDON_API_KEY"];
var vendonConfigured = !string.IsNullOrWhiteSpace(vendonKey);
var pollSeconds = int.TryParse(cfg["VENDON_POLL_SECONDS"], out var s) ? Math.Max(10, s) : 60;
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
        c.MaxResponseContentBufferSize = 5 * 1024 * 1024;   // R-B35: one answer over 5 MB fails that request, not the process
        if (vendonConfigured) c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Token", vendonKey);
        c.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    })
    .RedactLoggedHeaders(["Authorization"]);   // the factory's handler logs headers at Trace; never the key, even then

// §5.17 ST6 (R-B26): Vendon machine pictures → media library. Its own client: no Authorization header (the key never goes to an
// image URL), no redirects (the host rule cannot be bypassed), 20 s. Runs with or without VENDON_API_KEY.
builder.Services.AddHttpClient("vendonPhotos", c => c.Timeout = TimeSpan.FromSeconds(20))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddSingleton<VendonPhotos>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<VendonPhotos>());

// The poller's dictionary (docs/PLAN.md §4.2 "Vendon poll"): machine number → the last list fetched from Vendon, still in
// Vendon's terms; the routes below project it per request (§5.3 visibility, L5 switches, editor fields).
var stock = new ConcurrentDictionary<int, MachineStock>();
builder.Services.AddSingleton(stock);
builder.Services.AddSingleton<ProductNodes>();
builder.Services.AddSingleton<SyncRuns>();   // §5.17 NF11: one SyncRun row per stock and master-data pass
if (vendonConfigured)
    builder.Services.AddHostedService(sp => new VendonPoller(sp.GetRequiredService<PublishedSite>(),
        sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<VendonPoller>>(),
        TimeSpan.FromSeconds(pollSeconds), stock, sp.GetRequiredService<ProductNodes>(), sp.GetRequiredService<SyncRuns>()));
// §5.7 master-data sync (R-B8 = ST7): every 5 minutes (R-B20; was 15), the first pass 2 minutes after start, through the same
// named client. VENDON_SYNC_DELAY_SECONDS / VENDON_SYNC_SECONDS move both for a check (minimum 0 s / 60 s); production keeps
// the defaults. One instance, a singleton, so the backoffice button (VendonSyncController) shares the timer's semaphore.
var syncDelay = int.TryParse(cfg["VENDON_SYNC_DELAY_SECONDS"], out var sd) ? Math.Max(0, sd) : 120;
var syncSeconds = int.TryParse(cfg["VENDON_SYNC_SECONDS"], out var ss) ? Math.Max(60, ss) : 300;
if (vendonConfigured)
{
    builder.Services.AddSingleton(sp => new VendonSync(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<IContentService>(),
        sp.GetRequiredService<IContentTypeService>(), sp.GetRequiredService<Umbraco.Cms.Core.Scoping.ICoreScopeProvider>(),
        sp.GetRequiredService<ILogger<VendonSync>>(), TimeSpan.FromSeconds(syncDelay), TimeSpan.FromSeconds(syncSeconds),
        sp.GetRequiredService<SyncRuns>()));
    builder.Services.AddHostedService(sp => sp.GetRequiredService<VendonSync>());
}

var app = builder.Build();

// Unattended install, then uSync's startup import (doc types and data types; it runs inside the boot, BackgroundStartup
// is off), then the one-time content seed. Hosted services — the poller — start only with app.RunAsync(), after the seed.
await app.BootUmbracoAsync();
await Mail.MigrateAsync(app.Services);   // §5.4 OutboundMail table, §5.6 home sections — once per database (Umbraco migration plan)
await Seeder.RunAsync(app.Services);

app.UseForwardedHeaders();   // before Umbraco and the rate limiter: RemoteIpAddress = the forwarded client IP (options above)
app.UseUmbraco()
    .WithMiddleware(u =>
    {
        u.UseBackOffice();
        u.UseWebsite();
        u.AppBuilder.UseOutputCache();   // after routing, so CacheOutput() on /api/locations applies
        u.AppBuilder.UseRateLimiter();   // K8 + R-B5: the global limiter above, form POSTs and the backoffice sign-in only
    })
    .WithEndpoints(u =>
    {
        u.UseBackOfficeEndpoints();
        u.UseWebsiteEndpoints();
        MapApi(u.EndpointRouteBuilder);
    });

await app.RunAsync();

// The startup self-checks (B2): the one runnable check per rule, each throws InvalidOperationException naming what failed.
static void SelfChecks()
{
    PreviewUrls.Check();          // §5.5 token sign/verify
    TrackingCode.Check();         // §5.11 line rules the frontend re-applies
    RteSanitizer.Check();         // R-B34 rich-text allow-list: XSS out, TipTap/Umbraco markup unchanged
    SiteColors.Check();           // §5.17 R-B30 contrast maths and floors
    MaintenancePass.Check();      // §5.17 R-B31 pass token: valid, expired, tampered, other purpose
    Mail.Check();                 // §5.4 subject sanitising, address check, retry schedule
    Vendon.CheckAvailability();   // B12 traffic light against the Lastenheft cases
    VendonSync.Check();           // §5.7 address parse, [NN]/label, slug rule
    LocationMachines.CheckHours(); // §5.15 R-B32 lenient opening-hours input
    Totp.Check();                 // §5.17 A4 RFC 6238 test vectors, ±1 step window, Base32
    ProductWishes.Check();        // §5.17 B12 vote cookie format and hash, wish name clean-up
    ClientIp.Check();             // R-B35 limiter key: IPv6 by /64, IPv4 and mapped IPv4 by address
    if (VendonPhotos.Allowed("https://cloud.vendon.net/images/vending_pic/1_large.jpg") is null
        || VendonPhotos.Allowed("http://CLOUD.vendon.net/x.jpg") is null
        || VendonPhotos.Allowed("https://cloud.vendon.net.evil.example/x.jpg") is not null
        || VendonPhotos.Allowed("https://user@cloud.vendon.net/x.jpg") is not null
        || VendonPhotos.Allowed("ftp://cloud.vendon.net/x.jpg") is not null
        || VendonPhotos.Allowed("/images/x.jpg") is not null)
        throw new InvalidOperationException("Vendon photo self-check failed: §5.17 ST6 host rule.");
    if (PublishedSite.RouteUrl("Poststraße 33", "63607", "Wächtersbach")
            != "https://www.google.com/maps/dir/?api=1&destination=Poststra%C3%9Fe%2033%2C%2063607%20W%C3%A4chtersbach"
        || PublishedSite.RouteUrl("", "", "") is not null)
        throw new InvalidOperationException("Route link self-check failed: §5.17 ST4 URL.");
}

// docs/PLAN.md §5. Explicit routes outrank Umbraco's catch-all content route.
void MapApi(IEndpointRouteBuilder api)
{
    // Liveness, plus §5.13 K6 (R-B22): 503 `unhealthy` whenever /health/mail would say so, so the monitor's one URL sees a
    // failed mail. Otherwise `ok` as before.
    api.MapGet("/health", (MailQueue queue, ILoggerFactory logs) =>
        MailHealthy(queue, logs) ? Results.Text("ok") : Results.Text("unhealthy", statusCode: StatusCodes.Status503ServiceUnavailable));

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
                    .Select(m => new MachineDto(m.Number, m.Label, PublishedSite.Photo(m.Node)))
                    .ToList()))
                .Where(l => l.Machines.Count > 0)
                .OrderBy(l => l.Node.Name, PublishedSite.German)
                .Select(l => (l.Node, l.Machines, Street: PublishedSite.Text(l.Node, "street") ?? "",
                    PostalCode: PublishedSite.Text(l.Node, "postalCode") ?? "", City: PublishedSite.Text(l.Node, "city") ?? ""))
                .Select(l => new LocationDto(l.Node.Id, PublishedSite.Text(l.Node, "slug") ?? "", l.Node.Name,
                    l.Street, l.PostalCode, l.City,
                    (double)PublishedSite.Value<decimal>(l.Node, "lat"), (double)PublishedSite.Value<decimal>(l.Node, "lng"),
                    PublishedSite.RouteUrl(l.Street, l.PostalCode, l.City), l.Machines,
                    PublishedSite.Text(l.Node, "note"), PublishedSite.Access(l.Node), PublishedSite.Photo(l.Node),
                    PublishedSite.OpeningHours(l.Node)))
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
        var percent = site.LowPercent();   // B3 (R-B22): the threshold of this request
        var shown = Shown(entry, machine, site.Catalog()).ToList();
        return Results.Ok(new InventoryDto(id, entry.UpdatedAt,
            shown.OrderBy(s => s.Category.Order).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                .Select(s => new InventoryItemDto(s.Item.ProductKey, s.Name, s.Category.Key, Availability(s, stale, percent),
                    s.Category.ShowPrice ? s.Item.PriceCents : null, s.Category.ShowSelection ? s.Item.Selections : [], Image(s)))
                .ToList(),
            shown.Select(s => s.Category).Where(c => c.ShowFilter).DistinctBy(c => c.Key).OrderBy(c => c.Order)
                .Select(c => new CategoryInfoDto(c.Key, c.Name)).ToList()));
    }).AddEndpointFilter(NoStore);

    // Product search over the poller's dictionary (docs/PLAN.md §4.2 "Product search", §5.2 B10, §5.3). No Vendon call, no
    // cache, Cache-Control: no-store. Only machines published right now (the dictionary keeps an entry of a machine
    // unpublished after it was polled), only rows the visibility rule shows on that machine, and only categories whose
    // `searchable` is on — hidden products are never found. The query matches the Vendon name or the display name, both
    // sides through Vendon.SearchFold (§5.13 B10, R-B22: ä → ae …, so kaese = käse). Sold-out included; per machine at most 5,
    // best availability first (Available, Low, Unknown or L5-null, SoldOut), then name; machines by number — the frontend
    // ranks machines with an available match first. Availability with the threshold of this request (B3, R-B22).
    // ponytail: linear scan (and fold) over ≈ 39 × 60 rows per request, fine for a decade.
    api.MapGet("/api/search", (string? q, PublishedSite site) =>
    {
        var query = Vendon.SearchFold(q ?? "");
        if (query.Length is < 2 or > 60) return Results.Ok(new List<SearchHitDto>());
        var staleMinutes = site.StaleMinutes();
        var percent = site.LowPercent();
        var catalog = site.Catalog();
        var hits = site.Machines().DistinctBy(m => m.Number)
            .Select(m => (Machine: m, Entry: stock.GetValueOrDefault(m.Number)))
            .Where(x => x.Entry is not null)
            .Select(x =>
            {
                var stale = Stale(x.Entry!, staleMinutes);
                return new SearchHitDto(x.Machine.Number, Shown(x.Entry!, x.Machine, catalog)
                    .Where(s => s.Category.Searchable && (Vendon.SearchFold(s.Item.Name).Contains(query, StringComparison.Ordinal)
                        || Vendon.SearchFold(s.Name).Contains(query, StringComparison.Ordinal)))
                    .OrderBy(s => SearchRank(Availability(s, stale, percent))).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Take(5)
                    .Select(s => new SearchProductDto(s.Name, s.Category.Key, s.Category.ShowPrice ? s.Item.PriceCents : null, Availability(s, stale, percent), Image(s)))
                    .ToList());
            })
            .Where(h => h.Products.Count > 0)
            .OrderBy(h => h.MachineId)
            .ToList();
        return Results.Ok(hits);
    }).AddEndpointFilter(NoStore);

    // §5.4 forms (Pflichtenheft K1–K10). The token is the K8 spam check: a signed issue time, valid 3 s … 24 h after issue.
    api.MapGet("/api/forms/token", (FormTokens tokens) => Results.Ok(new FormTokenDto(tokens.Issue()))).AddEndpointFilter(NoStore);

    // §5.17 Maintenance mode (R-B31): 204 valid pass · 404 invalid, tampered or expired (R-B35: or its user is gone, disabled or locked out). No body, no-store, rate-limited above.
    api.MapGet("/api/maintenance-pass/{token}", async (string token, MaintenancePass passes) =>
        await passes.Valid(token) ? Results.NoContent() : Results.NotFound()).AddEndpointFilter(NoStore);

    // K3 select lists: every location and machine, unpublished included (a hidden machine can still be reported); 60 s cache.
    api.MapGet("/api/forms/fault-locations", (FaultSites faults) => Results.Ok(faults.Get()));

    api.MapPost("/api/forms/{kind}", SubmitForm);

    // §5.17 B12 product wishes (R-B27). Published wishes under the published productWishList, German alphabetical order, key
    // and name only — never a vote count (counts exist only on the backoffice ranking route).
    api.MapGet("/api/product-wishes", (PublishedSite site) =>
            Results.Ok(site.Wishes().OrderBy(w => w.Name, PublishedSite.German).Select(w => new ProductWishDto(w.Key, w.Name)).ToList()))
        .AddEndpointFilter(NoStore);
    api.MapPost("/api/product-wishes", SubmitWish);
    api.MapPost("/api/product-wishes/{key:guid}/vote", Vote).AddEndpointFilter(NoStore);

    // NF10 like /health/vendon: one word, nothing else. A database error counts as unhealthy.
    api.MapGet("/health/mail", (MailQueue queue, ILoggerFactory logs) =>
        MailHealthy(queue, logs) ? Results.Text("healthy") : Results.Text("unhealthy", statusCode: StatusCodes.Status503ServiceUnavailable));
}

// §5.4 /health/mail and §5.13 K6 /health: no Failed mail younger than 7 days; a database error counts as unhealthy.
static bool MailHealthy(MailQueue queue, ILoggerFactory logs)
{
    try { return queue.Healthy(); }
    catch (Exception e) { logs.CreateLogger("SmokeMkk.Cms.Forms").LogWarning("Mail health check failed: {Error}.", e.GetType().Name); return false; }
}

// POST /api/forms/{kind}, docs/PLAN.md §5.4. Order: 404 unknown kind → 415 not JSON → 413 over 32 KB (K9) → 400 unreadable
// JSON → 400 honeypot or token (no field errors, so a bot learns nothing about the fields) → 400 field errors → 204 once the
// notification and the K7 confirmation are in OutboundMail (one transaction). The 429 comes from the rate limiter before all
// of this. Field error values are codes the frontend maps to §6 form.error.*: required · email · contact · tooLong · amount ·
// invalid (a choice, location, machine, job or date the server does not know). The log names the kind and row ids only.
static async Task<IResult> SubmitForm(string kind, HttpContext http, FormTokens tokens, FaultSites faults, PublishedSite site,
    MailQueue queue, ILoggerFactory logs)
{
    if (!Forms.Kinds.Contains(kind)) return Results.Problem(statusCode: StatusCodes.Status404NotFound);
    var (error, body) = await ReadForm(http, tokens);
    if (error is not null) return error;

    var fields = new FormFields(body);
    var form = kind switch
    {
        "partner" => Forms.Partner(fields),
        "wholesale" => Forms.Wholesale(fields),
        "contact" => Forms.Contact(fields, faults),
        _ => Forms.Application(fields, site),
    };
    if (fields.Errors.Count > 0) return Results.ValidationProblem(fields.Errors);

    // Notification to settings.contactEmail (the §5.1 seed address when the field is empty or not an address); Reply-To and
    // the confirmation only with an address that passed Mail.ValidAddress (FormFields.Email).
    var now = DateTime.UtcNow;
    var to = site.SettingsText("contactEmail") is { } c && Mail.ValidAddress(c) ? c : Forms.FallbackTo;
    var hasEmail = form.Email.Length > 0;
    List<OutboundMailRow> rows =
    [
        new() { Kind = "notification", FormKind = kind, To = to, ReplyTo = hasEmail ? form.Email : null,
            Subject = Mail.Subject($"{form.Topic} – {form.Who}"), Body = Forms.Body(form.Lines), NextAttemptAt = now, CreatedAt = now },
    ];
    // R-B35: at most Forms.MaxConfirmationsPerDay K7 confirmations in 24 h over all forms, counted from OutboundMail, so the form
    // cannot be used to mail strangers in bulk; above that the operator still gets the notification. The warning carries no address.
    // ponytail: count then insert is not atomic — two parallel submissions at the cap can both send (one over); fine for a cap.
    if (hasEmail && queue.ConfirmationsSince(now.AddHours(-24)) >= Forms.MaxConfirmationsPerDay)
    {
        hasEmail = false;
        logs.CreateLogger("SmokeMkk.Cms.Forms").LogWarning("Form {Kind}: daily confirmation cap ({Max} in 24 h) reached; confirmation not sent.",
            kind, Forms.MaxConfirmationsPerDay);
    }
    if (hasEmail)
        rows.Add(new() { Kind = "confirmation", FormKind = kind, To = form.Email, Subject = Mail.Subject(Forms.ConfirmSubject),
            Body = $"{site.SettingsText(Forms.ConfirmAlias[kind]) ?? Forms.ConfirmSeed}\n\nAnliegen: {form.Topic}\n"
                + $"Eingang: {TimeZoneInfo.ConvertTimeFromUtc(now, Forms.Berlin).ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)}",
            NextAttemptAt = now, CreatedAt = now });
    queue.Enqueue(rows);
    logs.CreateLogger("SmokeMkk.Cms.Forms").LogInformation("Form {Kind} queued as mail {Ids}.", kind, string.Join(",", rows.Select(r => r.Id)));
    return Results.NoContent();
}

// The K8/K9 part every public JSON POST shares (§5.4 forms, §5.17 product wishes): 415 not JSON → 413 over 32 KB → 400 unreadable
// JSON or not an object → 400 honeypot `website` not empty or `token` invalid (no field errors). Error null = go on with Body.
static async Task<(IResult? Error, JsonElement Body)> ReadForm(HttpContext http, FormTokens tokens)
{
    const int maxBody = 32 * 1024;
    static IResult Status(int code) => Results.Problem(statusCode: code);
    if (!http.Request.HasJsonContentType()) return (Status(StatusCodes.Status415UnsupportedMediaType), default);
    if (http.Request.ContentLength > maxBody) return (Status(StatusCodes.Status413PayloadTooLarge), default);
    if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size) size.MaxRequestBodySize = maxBody;   // chunked bodies
    JsonElement body;
    try { body = await JsonSerializer.DeserializeAsync<JsonElement>(http.Request.Body, cancellationToken: http.RequestAborted); }
    catch (BadHttpRequestException e) when (e.StatusCode == StatusCodes.Status413PayloadTooLarge) { return (Status(StatusCodes.Status413PayloadTooLarge), default); }
    catch (JsonException) { return (Status(StatusCodes.Status400BadRequest), default); }
    if (body.ValueKind != JsonValueKind.Object) return (Status(StatusCodes.Status400BadRequest), default);

    var honeypot = body.TryGetProperty("website", out var w) ? w : default;
    var token = body.TryGetProperty("token", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
    if (honeypot.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null) && !(honeypot.ValueKind == JsonValueKind.String && honeypot.GetString() == "")
        || !tokens.Valid(token))
        return (Status(StatusCodes.Status400BadRequest), default);
    return (null, body);
}

// POST /api/product-wishes, docs/PLAN.md §5.17 B12: { name, website, token } → ReadForm's checks → 400 field error on `name`
// (required · tooLong, the §5.4 codes) → 204 once the wish exists as an unpublished productWish under productWishList; editors
// publish or delete it. 503 when the productWishList node is missing (doc types not imported yet). No mail. 429 from the rate
// limiter (R-B28: 3 per IP per 24 h) or the queue cap below. The log names the node id only, never the text.
static async Task<IResult> SubmitWish(HttpContext http, FormTokens tokens, IContentService content, ILoggerFactory logs)
{
    var (error, body) = await ReadForm(http, tokens);
    if (error is not null) return error;
    var fields = new FormFields(body);
    var name = ProductWishes.Clean(fields.Text("name", int.MaxValue));
    if (!fields.Errors.ContainsKey("name"))
    {
        if (name.Length == 0) fields.Fail("name", "required");
        else if (name.Length > ProductWishes.MaxName) fields.Fail("name", "tooLong");
    }
    if (fields.Errors.Count > 0) return Results.ValidationProblem(fields.Errors);

    if (content.GetRootContent().FirstOrDefault(c => c.ContentType.Alias == "productWishList" && !c.Trashed) is not { } list)
        return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable);
    // R-B28: a duplicate (published or not; trashed nodes have left the list) creates nothing and still answers 204; more than
    // ProductWishes.MaxQueued unpublished → 429, warned once per full spell, without wish text.
    // ponytail: reads all children per create (fine at hundreds); a name index if the list ever grows to thousands.
    var wishes = content.GetPagedChildren(list.Id, 0, int.MaxValue, out _, propertyAliases: null, filter: null, ordering: null).Where(w => !w.Trashed).ToList();
    var log = logs.CreateLogger("SmokeMkk.Cms.ProductWishes");
    var key = ProductWishes.Key(name);
    if (wishes.Any(w => ProductWishes.Key(w.Name ?? "") == key)) return Results.NoContent();
    if (wishes.Count(w => !w.Published) >= ProductWishes.MaxQueued)
    {
        if (Interlocked.Exchange(ref ProductWishes.QueueFullWarned, 1) == 0)
            log.LogWarning("Product wish queue full ({Max} unpublished); new wishes get 429 until editors publish or delete some.", ProductWishes.MaxQueued);
        return Results.Problem(statusCode: StatusCodes.Status429TooManyRequests);
    }
    Interlocked.Exchange(ref ProductWishes.QueueFullWarned, 0);
    var wish = content.Create(name, list, "productWish", ProductWishes.SuperUser);
    if (!content.Save(wish, ProductWishes.SuperUser).Success)
        return Results.Problem(statusCode: StatusCodes.Status500InternalServerError);
    log.LogInformation("Product wish {Id} created (unpublished).", wish.Id);
    return Results.NoContent();
}

// POST /api/product-wishes/{key}/vote, §5.17 B12: 404 no published wish with that key (under the published list) → the smk_vote
// cookie (a missing or malformed one is replaced by 128 random bits, Base64url) → 204 vote stored as SHA-256 of the cookie, or
// 409 this cookie has voted for this wish. No body, no IP, no count in any answer. Cookie: HttpOnly, Secure on https,
// SameSite=Strict, 24 months, Path limited to these routes (the browser sends it nowhere else).
static IResult Vote(Guid key, HttpContext http, PublishedSite site, ProductWishVotes votes)
{
    if (!site.Wishes().Any(w => w.Key == key)) return Results.Problem(statusCode: StatusCodes.Status404NotFound);
    var cookie = http.Request.Cookies[ProductWishes.Cookie];
    if (ProductWishes.Hash(cookie) is not { } hash)
    {
        cookie = ProductWishes.NewCookie();
        hash = ProductWishes.Hash(cookie)!;
        http.Response.Cookies.Append(ProductWishes.Cookie, cookie, new CookieOptions
        {
            HttpOnly = true, Secure = http.Request.IsHttps, SameSite = SameSiteMode.Strict, MaxAge = TimeSpan.FromDays(730),
            Path = "/api/product-wishes", IsEssential = true,
        });
    }
    return votes.Add(key, hash) ? Results.NoContent() : Results.Problem(statusCode: StatusCodes.Status409Conflict);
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
// L5: null when the category hides the traffic light; B13: Unknown when the list is stale; else the traffic light from the
// held counts at this request's settings.stockLowPercent (B3, R-B22).
static Availability? Availability(ShownRow s, bool stale, int percent) =>
    !s.Category.ShowAvailability ? null : stale ? SmokeMkk.Cms.Availability.Unknown : s.Item.AvailabilityAt(percent);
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
    string? Note, AccessDto? Access, string? PhotoUrl, List<OpeningHoursDto>? OpeningHours);
// §5.15 (R-B24): one row of the location's openingHours; days "Mon".."Sun" in week order, from/to "HH:mm" (to < from = past midnight).
record OpeningHoursDto(List<string> Days, string From, string To);
record AccessDto(AccessKind Kind, string? Text);   // ST8; null on the location when the editor chose no kind
enum AccessKind { Always, OpeningHours, Other }
record MachineDto(int Id, string Label, string? PictureUrl);   // §5.17 ST6 (R-B26): the photo (site-relative, signed) or null; never a Vendon URL
// §5.3 (R-B3): L5 nulls (availability, priceCents; selections []), imageUrl, the editor's name and category, chips.
record CategoryInfoDto(Category Key, string Name);   // name = the category node's name (B9)
record InventoryItemDto(string ProductKey, string Name, Category Category, Availability? Availability, int? PriceCents, List<int> Selections,
    string? ImageUrl);   // B12: never a count
record InventoryDto(int MachineId, DateTime? UpdatedAt, List<InventoryItemDto> Items, List<CategoryInfoDto> Categories);
record SearchProductDto(string Name, Category Category, int? PriceCents, Availability? Availability, string? ImageUrl);
record SearchHitDto(int MachineId, List<SearchProductDto> Products);   // B10: a machine whose current stock matches a product search
// §5.4 (R-B4).
record FormTokenDto(string Token);
record VendonSyncDto(int Changes);   // §5.7 "Manual pass" (R-B20): values written (§5.14: the sync creates no nodes any more)
record UnassignedMachineDto(int Number, string Name, string Address);   // §5.14 (R-B23): no Vendon id, key or URL
record FaultLocationDto(int Id, string Name, List<FaultMachineDto> Machines);
record FaultMachineDto(int Number, string Label);
record ProductWishDto(Guid Key, string Name);   // §5.17 B12 public: no count
record ProductWishRankDto(Guid Key, string Name, int Votes, bool Published);   // §5.17 B12 backoffice ranking only

// R-B35: the rate limiter's per-client key. IPv4 → the address; IPv4-mapped IPv6 (::ffff:a.b.c.d) → the IPv4 address, so a
// dual-stack socket and a plain one count alike; other IPv6 → its /64 prefix ("2001:db8:1:2::/64"), the smallest block a
// provider hands to one customer. No address (a test host) → "".
static class ClientIp
{
    public static string Key(IPAddress? ip)
    {
        if (ip is null) return "";
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6) return ip.ToString();
        var bytes = ip.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes) + "/64";
    }

    // Startup self-check (B2): same /64 shares a key, the next /64 does not, scope ids and mapped IPv4 fold, IPv4 unchanged.
    public static void Check()
    {
        void Expect(bool ok, string what) { if (!ok) throw new InvalidOperationException($"Client IP self-check failed: {what}."); }
        string K(string ip) => Key(IPAddress.Parse(ip));
        Expect(K("2001:db8:1:2::1") == "2001:db8:1:2::/64" && K("2001:db8:1:2:ffff:ffff:ffff:ffff") == K("2001:db8:1:2::1"), "same /64");
        Expect(K("2001:db8:1:3::1") != K("2001:db8:1:2::1"), "next /64 shares the key");
        Expect(K("fe80::1%12") == K("fe80::2"), "scope id");
        Expect(K("203.0.113.7") == "203.0.113.7" && K("::ffff:203.0.113.7") == "203.0.113.7" && K("203.0.113.8") != K("203.0.113.7"), "IPv4");
        Expect(Key(null) == "", "no address");
    }
}

// docs/PLAN.md §5.17 B12 (R-B27): product wishes and their votes. A wish is a productWish node under the one productWishList
// (name = node name, ≤ 100); a vote is a ProductWishVote row (WishKey, TokenHash = lower-case hex SHA-256 of the smk_vote
// cookie, CreatedUtc), unique on the pair. No IP, no count outside the backoffice.
static class ProductWishes
{
    public const string Cookie = "smk_vote";
    public const int MaxName = 100;
    public const int SuperUser = -1;   // Umbraco's super user, as in the seeder: the API creates the node, editors decide

    public static string NewCookie() => System.Buffers.Text.Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));

    // The stored form of a cookie, or null unless it is exactly 22 Base64url characters (128 bits) — anything else is replaced.
    public static string? Hash(string? cookie)
    {
        if (cookie is not { Length: 22 } || !cookie.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) return null;
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(cookie)));
    }

    // Control characters (CR, LF, tab …) and runs of whitespace become one space, then trimmed: a node name stays one line.
    public static string Clean(string name) =>
        Regex.Replace(string.Concat(name.Select(c => char.IsControl(c) ? ' ' : c)), @"\s+", " ").Trim();

    // R-B28 (§5.17 "Anti-spam for suggestions"): two names are the same wish when their keys match — SearchFold (lower case,
    // ä → ae …, accents off) with whitespace collapsed. Unpublished wishes beyond MaxQueued are refused with 429.
    public static string Key(string name) => Clean(Vendon.SearchFold(name));
    public const int MaxQueued = 50;
    public static int QueueFullWarned;   // 1 while the queue is full and the warning has been logged

    // Startup self-check (B2): cookie format, hash shape, clean-up.
    public static void Check()
    {
        void Expect(bool ok, string what) { if (!ok) throw new InvalidOperationException($"Product wish self-check failed: {what}."); }
        var cookie = NewCookie();
        Expect(cookie.Length == 22 && Hash(cookie) is { Length: 64 } h && h.All(char.IsAsciiHexDigitLower), "new cookie");
        Expect(NewCookie() != cookie, "cookie not random");
        Expect(Hash("abc-_ABC0123456789xyzQ") == Convert.ToHexStringLower(SHA256.HashData("abc-_ABC0123456789xyzQ"u8)), "hash");
        Expect(Hash(null) is null && Hash("") is null && Hash(cookie + "A") is null && Hash("AAAAAAAAAAAAAAAAAAAAA=") is null
            && Hash("AAAAAAAAAAAAAAAAAAAA+/") is null, "malformed cookie accepted");
        Expect(Clean("  Club\r\nMate \t Zero ") == "Club Mate Zero" && Clean("\n\t ") == "", "clean-up");
        Expect(Key("Club-Mate  ") == Key("club-mate") && Key("Käse") == Key("kaese") && Key(" Club \t Mate") == Key("club mate")
            && Key("Club-Mate") != Key("Club Mate"), "duplicate-name key");
    }
}

// The votes table and its plan step (Mail.MigrateAsync runs plan "SmokeMkk.ProductWishVote"). Created with plain SQL so the
// columns are exactly §5.17's: uniqueidentifier, char(64), datetime2; the primary key is the pair (one vote per cookie and wish).
public class CreateProductWishVote(Umbraco.Cms.Infrastructure.Migrations.IMigrationContext context) : Umbraco.Cms.Infrastructure.Migrations.AsyncMigrationBase(context)
{
    public const string Table = "ProductWishVote";

    protected override Task MigrateAsync()
    {
        if (!TableExists(Table))
            Execute.Sql($"CREATE TABLE [{Table}] ([WishKey] uniqueidentifier NOT NULL, [TokenHash] char(64) NOT NULL, [CreatedUtc] datetime2 NOT NULL, "
                + $"CONSTRAINT [PK_{Table}] PRIMARY KEY ([WishKey], [TokenHash]))").Do();
        return Task.CompletedTask;
    }
}

// Reads and writes ProductWishVote; also the ContentDeleted handler, so emptying a wish from the recycle bin deletes its votes.
class ProductWishVotes(Umbraco.Cms.Infrastructure.Scoping.IScopeProvider scopes)
    : Umbraco.Cms.Core.Events.INotificationHandler<ContentDeletedNotification>
{
    const string Table = CreateProductWishVote.Table;

    // true = stored; false = this cookie already voted for this wish (also when a parallel request won the race).
    public bool Add(Guid wish, string hash)
    {
        using var scope = scopes.CreateScope();
        try
        {
            var rows = scope.Database.Execute($"INSERT INTO [{Table}] ([WishKey], [TokenHash], [CreatedUtc]) SELECT @0, @1, @2 "
                + $"WHERE NOT EXISTS (SELECT 1 FROM [{Table}] WHERE [WishKey] = @0 AND [TokenHash] = @1)", wish, hash, DateTime.UtcNow);
            scope.Complete();
            return rows == 1;
        }
        catch (Microsoft.Data.SqlClient.SqlException e) when (e.Number is 2627 or 2601) { return false; }
    }

    public Dictionary<Guid, int> Counts()
    {
        using var scope = scopes.CreateScope(autoComplete: true);
        return scope.Database.Fetch<VoteCount>($"SELECT [WishKey], COUNT(*) AS [Votes] FROM [{Table}] GROUP BY [WishKey]")
            .ToDictionary(c => c.WishKey, c => c.Votes);
    }

    public void Handle(ContentDeletedNotification notification)
    {
        var keys = notification.DeletedEntities.Where(c => c.ContentType.Alias == "productWish").Select(c => c.Key).ToList();
        if (keys.Count == 0) return;
        using var scope = scopes.CreateScope();
        foreach (var key in keys) scope.Database.Execute($"DELETE FROM [{Table}] WHERE [WishKey] = @0", key);
        scope.Complete();
    }

    public class VoteCount
    {
        public Guid WishKey { get; set; }
        public int Votes { get; set; }
    }
}

// §5.4 form bodies → mail: per-kind field rules (max lengths and required fields as in §5.4) and the German labels of §6
// "New for R4", which are also the `Feld:` labels in the notification. Choices are stored as the wire value and mailed as
// their German label.
record FormMail(string Topic, string Who, List<(string Label, string Value)> Lines, string Email);

static class Forms
{
    public static readonly HashSet<string> Kinds = new(["partner", "wholesale", "contact", "application"], StringComparer.Ordinal);
    public static string KindOf(PathString path) =>
        path.Value?.Split('/', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(2) is { } k && Kinds.Contains(k) ? k : "other";

    public const string FallbackTo = "info@smokemkk.de";
    public const int MaxConfirmationsPerDay = 200;   // R-B35 (K7)
    public const string ConfirmSubject = "Deine Anfrage bei Smoke MKK";   // §6 form.confirm.subject
    // §6 *seed* form.confirm.*: the same text for all four; also used when an editor empties the settings field.
    public const string ConfirmSeed = "Hallo, danke für deine Nachricht an Smoke MKK. Wir haben sie erhalten und melden uns so schnell wie möglich. Bitte antworte nicht auf diese E-Mail. Viele Grüße, dein Smoke-MKK-Team";
    public static readonly Dictionary<string, string> ConfirmAlias = new()
    {
        ["partner"] = "confirmPartner", ["wholesale"] = "confirmWholesale", ["contact"] = "confirmContact", ["application"] = "confirmApplication",
    };
    public static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    static readonly Dictionary<string, string> SiteTypes = new()
    {
        ["petrol"] = "Tankstelle", ["kiosk"] = "Kiosk / Einzelhandel", ["gastro"] = "Gastronomie", ["leisure"] = "Freizeit / Sport",
        ["office"] = "Gewerbe / Büro", ["other"] = "Sonstiges",
    };
    static readonly Dictionary<string, string> CustomerTypes = new() { ["business"] = "gewerblich", ["private"] = "privat" };
    static readonly Dictionary<string, string> Topics = new() { ["general"] = "Allgemeine Frage", ["fault"] = "Störung am Automaten", ["other"] = "Sonstiges" };
    // §6 form.subject.* per contact topic.
    static readonly Dictionary<string, string> ContactSubjects = new() { ["general"] = "Kontakt: Allgemeine Frage", ["fault"] = "Störungsmeldung", ["other"] = "Kontakt: Sonstiges" };

    // K1
    public static FormMail Partner(FormFields f)
    {
        var company = f.Text("company", 100, true);
        var contactName = f.Text("contactName", 100, true);
        var siteAddress = f.Text("siteAddress", 200, true);
        var siteType = f.Choice("siteType", SiteTypes);
        var siteTypeOther = f.Text("siteTypeOther", 100, siteType == "other");
        var email = f.Email(true);
        return new("Standortpartner", company,
        [
            ("Firma", company), ("Ansprechpartner", contactName), ("Adresse des möglichen Standorts", siteAddress),
            ("Art des Standorts", SiteTypes.GetValueOrDefault(siteType, "")), ("Welche Art?", siteType == "other" ? siteTypeOther : ""),
            ("E-Mail", email), ("Telefon", f.Text("phone", 100)), ("Nachricht", f.Text("message", 2000)),
        ], email);
    }

    // K2. The subject names the company, or the address for a private customer (the form has no name field).
    public static FormMail Wholesale(FormFields f)
    {
        var customerType = f.Choice("customerType", CustomerTypes);
        var company = f.Text("company", 100, customerType == "business");
        var products = f.Text("products", 2000, true);
        var email = f.Email(true);
        return new("Großhandelsanfrage", company.Length > 0 ? company : email,
        [
            ("Kundentyp", CustomerTypes.GetValueOrDefault(customerType, "")), ("Firmenname", company), ("Produkte und Mengen", products),
            ("E-Mail", email), ("Telefon", f.Text("phone", 100)), ("Nachricht", f.Text("message", 2000)),
        ], email);
    }

    // K3. For a fault the location name and machine number come from the server's list (unpublished included), never the body.
    public static FormMail Contact(FormFields f, FaultSites faults)
    {
        var topic = f.Choice("topic", Topics);
        var name = f.Text("name", 100, true);
        var email = f.Email(true);
        List<(string, string)> lines = [("Anliegen", Topics.GetValueOrDefault(topic, "")), ("Name", name), ("E-Mail", email), ("Telefon", f.Text("phone", 100))];
        var message = f.Text("message", 2000, true);
        if (topic == "fault")
        {
            var locationId = f.Number("locationId");
            var number = f.Number("machineNumber");
            var location = locationId is { } id ? faults.Get().FirstOrDefault(l => l.Id == id) : null;
            if (locationId is not null && location is null) f.Fail("locationId", "invalid");
            var machine = number is { } n ? location?.Machines.FirstOrDefault(m => m.Number == n) : null;
            if (location is not null && number is not null && machine is null) f.Fail("machineNumber", "invalid");
            var occurredText = f.Text("occurredAt", 19, true);
            var occurred = DateTime.TryParseExact(occurredText, ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss"], CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var at) ? at.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture) : "";
            if (occurredText.Length > 0 && occurred.Length == 0) f.Fail("occurredAt", "invalid");
            var amount = f.Text("amountEuro", 10);
            if (amount.Length > 0 && !Regex.IsMatch(amount, @"^\d+([.,]\d{1,2})?$")) f.Fail("amountEuro", "amount");
            lines.AddRange([("Standort", location?.Name ?? ""), ("Automat", machine is null ? "" : $"Automat {machine.Number}" + (machine.Label.Length > 0 ? $" {machine.Label}" : "")),
                ("Wann ist es passiert?", occurred), ("Betrag in Euro", amount)]);
        }
        lines.Add((topic == "fault" ? "Was ist passiert?" : "Nachricht", message));
        return new(ContactSubjects.GetValueOrDefault(topic, ""), name, lines, email);
    }

    // K4. At least one of email / phone (error `contact` on `email`); the job title comes from the published, active job.
    public static FormMail Application(FormFields f, PublishedSite site)
    {
        var name = f.Text("name", 100, true);
        var email = f.Email(false);
        var phone = f.Text("phone", 100);
        if (email.Length == 0 && phone.Length == 0 && !f.Errors.ContainsKey("email") && !f.Errors.ContainsKey("phone")) f.Fail("email", "contact");
        var jobId = f.Text("jobId", 64, true);
        var title = Guid.TryParse(jobId, out var key) ? site.Job(key) : null;
        if (jobId.Length > 0 && title is null) f.Fail("jobId", "invalid");
        return new($"Bewerbung: {title}", name,
            [("Name", name), ("E-Mail", email), ("Telefon", phone), ("Stelle", title ?? ""), ("Nachricht", f.Text("message", 2000))], email);
    }

    // `Feld: Wert` per filled field; continuation lines of a multi-line value indented by two spaces.
    public static string Body(IEnumerable<(string Label, string Value)> lines) => string.Join("\n", lines.Where(l => l.Value.Length > 0)
        .Select(l => $"{l.Label}: {string.Join("\n  ", l.Value.ReplaceLineEndings("\n").Split('\n'))}"));
}

// Reads one JSON body field by field: trims, enforces required and max length, records the first error per camelCase field.
// A field of the wrong JSON type (a number where text belongs, …) is `invalid`; absent, null and "" are all "not given".
class FormFields(JsonElement body)
{
    public Dictionary<string, string[]> Errors { get; } = new(StringComparer.Ordinal);
    public void Fail(string field, string code) => Errors.TryAdd(field, [code]);

    public string Text(string field, int max, bool required = false)
    {
        var value = "";
        if (body.TryGetProperty(field, out var e) && e.ValueKind != JsonValueKind.Null)
        {
            if (e.ValueKind != JsonValueKind.String) { Fail(field, "invalid"); return ""; }
            value = e.GetString()!.Trim();
        }
        if (value.Length == 0 && required) Fail(field, "required");
        else if (value.Length > max) Fail(field, "tooLong");
        return value;
    }

    // "" unless the address passed Mail.ValidAddress, so nothing unchecked reaches Reply-To or a confirmation's To.
    public string Email(bool required)
    {
        var value = Text("email", 254, required);
        if (value.Length > 0 && !Errors.ContainsKey("email") && !Mail.ValidAddress(value)) Fail("email", "email");
        return Errors.ContainsKey("email") ? "" : value;
    }

    public string Choice(string field, IReadOnlyDictionary<string, string> options)
    {
        var value = Text(field, 50, true);
        if (value.Length > 0 && !options.ContainsKey(value)) Fail(field, "invalid");
        return Errors.ContainsKey(field) ? "" : value;
    }

    public int? Number(string field)
    {
        if (!body.TryGetProperty(field, out var e) || e.ValueKind == JsonValueKind.Null) { Fail(field, "required"); return null; }
        if (e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var n)) return n;
        Fail(field, "invalid");
        return null;
    }
}

// docs/PLAN.md §5.17 "Maintenance mode" (R-B31): the pass that lets a backoffice user see the site while maintenanceMode is on.
// Token = Data Protection over {userKey, expiresUtc} (JSON), purpose SmokeMkk.MaintenancePass, valid 8 h. Protect() output is
// base64url, so it travels in a path segment and a query string unescaped. Not single-use; the expiry bounds it.
// ponytail: keys are Data Protection's own (a restart of a container without persisted keys ends every pass — the editor
// clicks "Website ansehen" again); the pass travels once in a URL (Nuxt strips it with a 302). Upgrade: a one-time code.
// R-B35: a pass is valid only while its issuing user exists, is approved (not disabled) and not locked out — one user lookup per
// check (Nuxt checks at most once a minute per token), so disabling or locking a user ends their pass within that minute.
class MaintenancePass(IDataProtectionProvider protection, IUserService users)
{
    public const string Purpose = "SmokeMkk.MaintenancePass";
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(8);
    record Payload(Guid UserKey, DateTime ExpiresUtc);
    readonly IDataProtector protector = protection.CreateProtector(Purpose);

    public string Issue(Guid userKey) => Issue(protector, userKey, DateTime.UtcNow + Lifetime);
    public async Task<bool> Valid(string? token) =>
        UserOf(protector, token, DateTime.UtcNow) is { } key && Allowed(await users.GetAsync(key));

    static bool Allowed(Umbraco.Cms.Core.Models.Membership.IUser? user) => user is { IsApproved: true, IsLockedOut: false };

    static string Issue(IDataProtector p, Guid userKey, DateTime expiresUtc) =>
        p.Protect(System.Text.Json.JsonSerializer.Serialize(new Payload(userKey, expiresUtc)));

    // The issuing user's key of a well-formed, unexpired pass; null otherwise.
    static Guid? UserOf(IDataProtector p, string? token, DateTime now)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 1024) return null;
        try
        {
            var payload = System.Text.Json.JsonSerializer.Deserialize<Payload>(p.Unprotect(token));
            return payload is not null && payload.UserKey != Guid.Empty && payload.ExpiresUtc > now ? payload.UserKey : null;
        }
        catch (Exception e) when (e is CryptographicException or System.Text.Json.JsonException or FormatException) { return null; }
    }
    static bool Valid(IDataProtector p, string? token, DateTime now) => UserOf(p, token, now) is not null;

    // Startup self-check with an ephemeral key ring: a fresh pass is valid, one past its expiry is not, a changed character
    // is not, and a token of another purpose (the forms token's) is not.
    public static void Check()
    {
        void Expect(bool ok, string what) { if (!ok) throw new InvalidOperationException($"Maintenance pass self-check failed: {what}."); }
        var provider = new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider();
        var p = provider.CreateProtector(Purpose);
        var now = DateTime.UtcNow;
        var token = Issue(p, Guid.NewGuid(), now + Lifetime);
        Expect(Valid(p, token, now) && Valid(p, token, now + Lifetime - TimeSpan.FromMinutes(1)), "fresh pass refused");
        Expect(!Valid(p, token, now + Lifetime + TimeSpan.FromSeconds(1)), "expired pass accepted");
        var i = token.Length / 2;
        Expect(!Valid(p, token[..i] + (token[i] == 'A' ? 'B' : 'A') + token[(i + 1)..], now), "tampered pass accepted");
        Expect(!Valid(p, provider.CreateProtector("SmokeMkk.Forms.Token.v1").Protect(System.Text.Json.JsonSerializer.Serialize(new Payload(Guid.NewGuid(), now + Lifetime))), now),
            "other purpose accepted");
        Expect(!Valid(p, Issue(p, Guid.Empty, now + Lifetime), now) && !Valid(p, "", now) && !Valid(p, null, now), "empty pass accepted");
        // R-B35: the issuing user must exist, be approved and not locked out.
        var user = new Umbraco.Cms.Core.Models.Membership.User(new Umbraco.Cms.Core.Configuration.Models.GlobalSettings()) { IsApproved = true };
        Expect(Allowed(user), "active user refused");
        user.IsLockedOut = true;
        Expect(!Allowed(user), "locked-out user accepted");
        user.IsLockedOut = false;
        user.IsApproved = false;
        Expect(!Allowed(user) && !Allowed(null), "disabled or missing user accepted");
    }
}

// K8 token: ASP.NET Data Protection's time-limited protector over the issue time (PM decision §5.4: no extra secret). Valid 3 s
// … 24 h after issue; it is not single-use (the rate limit bounds reuse). Keys are Data Protection's own, so a restart of a
// container without persisted keys invalidates open forms (accepted in §5.4).
class FormTokens(IDataProtectionProvider protection)
{
    readonly ITimeLimitedDataProtector protector = protection.CreateProtector("SmokeMkk.Forms.Token.v1").ToTimeLimitedDataProtector();

    public string Issue() => protector.Protect(DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture), TimeSpan.FromHours(24));

    public bool Valid(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 1024) return false;
        try
        {
            var issued = new DateTime(long.Parse(protector.Unprotect(token, out _), CultureInfo.InvariantCulture), DateTimeKind.Utc);
            var age = DateTime.UtcNow - issued;
            return age >= TimeSpan.FromSeconds(3) && age <= TimeSpan.FromHours(24);
        }
        catch (Exception e) when (e is CryptographicException or FormatException or OverflowException or ArgumentOutOfRangeException) { return false; }
    }
}

// K3 select lists from the content service, so unpublished locations and machines are included (trashed ones are not); the
// draft name and values count. Cached 60 s in memory; the POST validates a fault report against the same list.
class FaultSites(IContentService content, IContentTypeService types, Umbraco.Cms.Core.Scoping.ICoreScopeProvider scopes)
{
    record Snapshot(DateTime At, List<FaultLocationDto> Locations);
    volatile Snapshot? cached;

    public List<FaultLocationDto> Get()
    {
        if (cached is { } c && c.At > DateTime.UtcNow.AddSeconds(-60)) return c.Locations;
        var machines = All(content, types, scopes, "machine").ToLookup(m => m.ParentId);
        var list = All(content, types, scopes, "location").OrderBy(l => l.Name, PublishedSite.German)
            .Select(l => new FaultLocationDto(l.Id, l.Name ?? "", machines[l.Id]
                .Select(m => new FaultMachineDto(m.GetValue<int>("number"), (m.GetValue<string>("label") ?? "").Trim()))
                .Where(m => m.Number > 0).OrderBy(m => m.Number).ToList()))
            .ToList();
        cached = new(DateTime.UtcNow, list);
        return list;
    }

    // Every node of one type, unpublished included, trashed excluded (also the §5.17 B12 ranking).
    public static List<Umbraco.Cms.Core.Models.IContent> All(IContentService content, IContentTypeService types,
        Umbraco.Cms.Core.Scoping.ICoreScopeProvider scopes, string alias)
    {
        var result = new List<Umbraco.Cms.Core.Models.IContent>();
        if (types.Get(alias) is not { } type) return result;
        for (long page = 0, total = 1; page * 500 < total; page++)
            result.AddRange(content.GetPagedOfType(type.Id, page, 500, out total, scopes.CreateQuery<Umbraco.Cms.Core.Models.IContent>()).Where(n => !n.Trashed));
        return result;
    }
}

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

    // §5.17 B12: the published productWish nodes under the published productWishList.
    public IEnumerable<IPublishedContent> Wishes() => Roots("productWishList").SelectMany(l => Children(l, "productWish"));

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
    public string? SettingsText(string alias) => Settings() is { } s ? Text(s, alias) : null;   // §5.4 contactEmail, confirm*

    // §5.4 K4: the title (node name) of a published job under a published jobList whose `active` is on; null otherwise.
    public string? Job(Guid key) =>
        Roots("jobList").SelectMany(l => Children(l, "job")).FirstOrDefault(j => j.Key == key && Value<bool>(j, "active"))?.Name;

    public static T? Value<T>(IPublishedElement node, string alias) => node.GetProperty(alias)?.GetValue() is T v ? v : default;
    // Empty text = null (§5.1: empty googleMapsUrl / pictureUrl are null in §5).
    public static string? Text(IPublishedElement node, string alias) =>
        Value<string>(node, alias) is { } t && !string.IsNullOrWhiteSpace(t) ? t.Trim() : null;

    // §5.17 ST4 (R-B26): the route link is built from the address for every location; the editor field googleMapsUrl is no
    // longer read. Null only when the address is empty (a location Vendon has not filled yet).
    public static string? RouteUrl(string street, string postalCode, string city) =>
        street.Length + postalCode.Length + city.Length == 0 ? null
            : "https://www.google.com/maps/dir/?api=1&destination=" + Uri.EscapeDataString($"{street}, {postalCode} {city}");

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

    // §5.15 (R-B24): the openingHours Block List (element openingHoursRow: days Mo–So checkbox list, from/to HH:mm) → rows in
    // editor order, days as "Mon".."Sun" in week order; a row without a known day or a valid time is skipped; no rows → null.
    static readonly (string Label, string Wire)[] Days = [("Mo", "Mon"), ("Di", "Tue"), ("Mi", "Wed"), ("Do", "Thu"), ("Fr", "Fri"), ("Sa", "Sat"), ("So", "Sun")];
    static readonly Regex Time = new(@"^([01]\d|2[0-3]):[0-5]\d$", RegexOptions.CultureInvariant);
    public static List<OpeningHoursDto>? OpeningHours(IPublishedContent node)
    {
        var rows = ((IEnumerable<Umbraco.Cms.Core.Models.Blocks.BlockListItem>?)Value<Umbraco.Cms.Core.Models.Blocks.BlockListModel>(node, "openingHours") ?? [])
            .Select(b => (Days: (Value<IEnumerable<string>>(b.Content, "days") ?? []).Select(d => d.Trim()).ToHashSet(StringComparer.Ordinal),
                From: Text(b.Content, "from") ?? "", To: Text(b.Content, "to") ?? ""))
            .Select(r => new OpeningHoursDto(Days.Where(d => r.Days.Contains(d.Label)).Select(d => d.Wire).ToList(), r.From, r.To))
            .Where(r => r.Days.Count > 0 && Time.IsMatch(r.From) && Time.IsMatch(r.To))
            .ToList();
        return rows.Count > 0 ? rows : null;
    }
}

// docs/PLAN.md §5.5 (R-B6): "Speichern und Vorschau" for a headless site. Umbraco's own preview renders Razor templates (this
// site has none); this provider hands the backoffice an external URL on the Nuxt site instead, carrying a one-hour token Nuxt
// verifies with the same DELIVERY_API_KEY it already holds (no new secret, no new route). The backoffice option that asks for
// it is App_Plugins/SmokePreview/umbraco-package.json. GetUrl/GetOtherUrls return nothing, so normal URLs are unchanged.
// The key and the token are never logged. ponytail: the token is a bearer capability for every draft for one hour (§5.5
// "known ceiling"); per-document or revocable tokens would need a store — not wanted while only editors receive it.
class PreviewUrls(IConfiguration config, Microsoft.Extensions.Options.IOptionsMonitor<Umbraco.Cms.Core.Configuration.Models.DeliveryApiSettings> delivery,
    IContentService contents, IDocumentNavigationQueryService nav, Umbraco.Cms.Core.Strings.IShortStringHelper strings,
    Umbraco.Cms.Core.Strings.UrlSegmentProviderCollection segments) : Umbraco.Cms.Core.Routing.IUrlProvider
{
    public string Alias => "smokePreview";

    public Umbraco.Cms.Core.Routing.UrlInfo? GetUrl(IPublishedContent content, UrlMode mode, string? culture, Uri current) => null;

    public IEnumerable<Umbraco.Cms.Core.Routing.UrlInfo> GetOtherUrls(int id, Uri current) => [];

    // {SiteUrl}{path}?preview={token}; null when SITE_URL or DELIVERY_API_KEY is empty (or SITE_URL is not an http(s) origin).
    public Task<Umbraco.Cms.Core.Routing.UrlInfo?> GetPreviewUrlAsync(IContent content, string? culture, string? segment)
    {
        var site = config["Smoke:SiteUrl"]?.Trim().TrimEnd('/');
        var key = delivery.CurrentValue.ApiKey;
        if (string.IsNullOrEmpty(site) || string.IsNullOrWhiteSpace(key)
            || !Uri.TryCreate($"{site}{Path(content, culture)}?preview={Token(key, DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 3600)}", UriKind.Absolute, out var url)
            || url.Scheme is not ("http" or "https"))
            return Task.FromResult<Umbraco.Cms.Core.Routing.UrlInfo?>(null);
        return Task.FromResult<Umbraco.Cms.Core.Routing.UrlInfo?>(
            new Umbraco.Cms.Core.Routing.UrlInfo(url: url, provider: Alias, culture: culture, message: null, isExternal: true));
    }

    // §5.5/§5.10 path by document type. legalPage/formPage/contentPage sit under home, whose own segment Umbraco hides, so their Nuxt route is
    // /{segment}/; the segment comes from the draft (works for a page never published). job → the application form page.
    string Path(IContent content, string? culture) => content.ContentType.Alias switch
    {
        "legalPage" or "formPage" or "contentPage" => Segment(content, culture),
        "job" => ApplicationPage() is { } page ? Segment(page, culture) : "/",
        _ => "/",   // home, settings, banner, location, machine, product, category, the list containers
    };

    // Umbraco's own segment providers over the draft; an invariant node takes no culture (the site has one culture).
    string Segment(IContent content, string? culture) =>
        content.GetUrlSegment(strings, segments, content.ContentType.VariesByCulture() ? culture : null, published: false) is { Length: > 0 } s
            ? $"/{Uri.EscapeDataString(s)}/" : "/";

    // The formPage under home whose formKind is `application` (draft value; the dropdown stores a JSON array, e.g. ["application"]).
    IContent? ApplicationPage() =>
        (nav.TryGetRootKeysOfType("home", out var homes) ? homes : [])
            .SelectMany(h => nav.TryGetChildrenKeysOfType(h, "formPage", out var keys) ? keys : [])
            .Select(k => contents.GetById(k))
            .FirstOrDefault(p => p is { Trashed: false } && p.GetValue<string>("formKind") is { } kind
                && (kind.Trim() == "application" || kind.Contains("\"application\"", StringComparison.Ordinal)));

    // §5.5 token "{exp}.{sig}": exp = Unix seconds; sig = base64url without padding of HMAC-SHA256(key = UTF-8 of the Delivery
    // API key, message = UTF-8 of "smk-preview:" + exp). The signature covers exp exactly as written in the token.
    public static string Token(string key, long exp) => $"{exp.ToString(CultureInfo.InvariantCulture)}.{Sign(key, exp.ToString(CultureInfo.InvariantCulture))}";

    static string Sign(string key, string exp) =>
        System.Buffers.Text.Base64Url.EncodeToString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes("smk-preview:" + exp)));

    // Valid = exp is plain digits, the signature matches (constant-time) and exp > now. Nuxt does the check in production
    // (R-F5); this copy is the reference the startup self-check runs.
    public static bool Valid(string key, string? token, long now)
    {
        var dot = token?.IndexOf('.') ?? -1;
        if (token is null || dot < 1 || dot > 19 || token.Length > 80) return false;
        var exp = token[..dot];
        if (!exp.All(char.IsAsciiDigit) || !long.TryParse(exp, NumberStyles.None, CultureInfo.InvariantCulture, out var expires)) return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Sign(key, exp)), Encoding.UTF8.GetBytes(token[(dot + 1)..]))
            && expires > now;
    }

    // Startup self-check (the one runnable check, like Vendon.CheckAvailability and Mail.Check; no test project, §10): a fixed
    // vector pins the format the frontend must reproduce; sign → verify round trip; expired, tampered and foreign-key tokens fail.
    public static void Check()
    {
        void Expect(bool ok, string what) { if (!ok) throw new InvalidOperationException($"Preview token self-check failed: {what}."); }
        const string key = "smk-check-key";
        Expect(Token(key, 1800000000) == "1800000000.g8DptM-wXQpr39hNec2KCejIvN_0vg8W5kTxkp4Wsss", "fixed vector");
        const long now = 1800000000;
        var token = Token(key, now + 3600);
        Expect(Valid(key, token, now), "round trip");
        Expect(!Valid(key, token, now + 3600) && !Valid(key, token, now + 7200), "expired token accepted");
        var sig = token[(token.IndexOf('.') + 1)..];
        Expect(!Valid(key, $"{now + 7200}.{sig}", now), "tampered exp accepted");
        Expect(!Valid(key, token[..^1] + (token[^1] == 'A' ? 'B' : 'A'), now), "tampered signature accepted");
        Expect(!Valid("other-key", token, now), "foreign key accepted");
        Expect(!Valid(key, null, now) && !Valid(key, "", now) && !Valid(key, sig, now) && !Valid(key, "+" + token, now), "malformed token accepted");
    }
}

// docs/PLAN.md §5.17 "Website colours" (R-B30): the four `settings` colours. Empty = the CI default, applied before the
// check; a value must be #RRGGBB (stored lower case). Floors per WCAG 2.x relative luminance: Off White text on the page
// background and on boxes >= 4.5:1, accent and second colour on the background >= 3:1, the dark button text on the accent
// >= 3:1. Checked in TrackingCode.Handle (the settings saving handler), so a save and a publish are both refused.
static class SiteColors
{
    public static readonly (string Alias, string Label, string Default)[] Fields =
    [
        ("colorAccent", "Akzentfarbe", "#c4518f"),
        ("colorSecond", "Zweitfarbe", "#6d88c2"),
        ("colorBackground", "Seitenhintergrund", "#12182a"),
        ("colorCard", "Boxen", "#142034"),
    ];
    const string OffWhite = "#edecec", ButtonText = "#12101e";
    static readonly Regex Hex = new("^#[0-9a-fA-F]{6}$", RegexOptions.CultureInvariant);
    static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    // "#RRGGBB" in any case → lower case; anything else unchanged (null for empty).
    public static string? Normalize(string? value)
    {
        var v = value?.Trim();
        if (string.IsNullOrEmpty(v)) return null;
        return Hex.IsMatch(v) ? v.ToLowerInvariant() : value;
    }

    public static double Luminance(string hex)
    {
        double Channel(int i)
        {
            var c = Convert.ToInt32(hex.Substring(i, 2), 16) / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(1) + 0.7152 * Channel(3) + 0.0722 * Channel(5);
    }

    public static double Ratio(string a, string b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    // values in Fields order; the first problem as a German sentence, or null.
    public static string? Problem(string?[] values)
    {
        var c = new string[Fields.Length];
        for (var i = 0; i < Fields.Length; i++)
        {
            var v = Normalize(values[i]) ?? Fields[i].Default;
            // ponytail: format message not in §6 (the eye dropper only produces #rrggbb; reachable via the API only).
            if (!Hex.IsMatch(v)) return $"{Fields[i].Label}: Bitte eine Farbe im Format #RRGGBB angeben.";
            c[i] = v;
        }
        (string Pair, string Fore, string Back, double Min)[] pairs =
        [
            ("Text auf Seitenhintergrund", OffWhite, c[2], 4.5),
            ("Text auf Boxen", OffWhite, c[3], 4.5),
            ("Akzentfarbe auf Seitenhintergrund", c[0], c[2], 3),
            ("Zweitfarbe auf Seitenhintergrund", c[1], c[2], 3),
            ("Buttontext auf Akzentfarbe", ButtonText, c[0], 3),
        ];
        foreach (var (pair, fore, back, min) in pairs)
        {
            var ratio = Ratio(fore, back);
            if (ratio < min)   // shown rounded down, so a refused 4.49 never reads "4,5:1"
                return $"Diese Farbe ist zu schwach für gut lesbaren Text: {pair} hat {(Math.Floor(ratio * 10) / 10).ToString("0.#", German)}:1, nötig sind {min.ToString("0.#", German)}:1.";
        }
        return null;
    }

    // Startup self-check: the CI pair #edecec/#12182a = 14.97:1, the extremes 21:1, defaults pass, weak pairs refused.
    public static void Check()
    {
        void Expect(bool ok, string what) { if (!ok) throw new InvalidOperationException($"Site colours self-check failed: {what}."); }
        Expect(Math.Abs(Ratio("#edecec", "#12182a") - 14.969) < 0.01, "CI pair ratio");
        Expect(Math.Abs(Ratio("#ffffff", "#000000") - 21) < 1e-9 && Math.Abs(Ratio("#000000", "#ffffff") - 21) < 1e-9, "black/white ratio");
        Expect(Problem([null, "", null, null]) is null && Problem(["#C4518F", "#6d88c2", "#12182a", "#142034"]) is null, "defaults refused");
        // R-B33: the defaults are what the seeder and site-colors-1 store, so they must be stored-form "#rrggbb" and pass.
        Expect(Fields.All(f => Normalize(f.Default) == f.Default && Hex.IsMatch(f.Default)) && Problem(Fields.Select(f => f.Default).ToArray()) is null, "defaults not stored form");
        Expect(Problem([null, null, "#777777", null])?.Contains("Text auf Seitenhintergrund") == true, "weak background accepted");
        Expect(Problem(["#3a3f5a", null, null, null])?.Contains("Akzentfarbe auf Seitenhintergrund hat 1,7:1, nötig sind 3:1") == true, "weak accent accepted");
        Expect(Problem(["#c4518", null, null, null]) is not null && Problem([null, "rgb(0,0,0)", null, null]) is not null, "bad format accepted");
        Expect(Normalize(" #ABCDEF ") == "#abcdef" && Normalize("") is null, "normalize");
    }
}

// R-B34 (security audit 2026-12-14): Umbraco's rich-text value editor passes every saved markup — backoffice UI and Management
// API alike — through IHtmlSanitizer, whose default is a no-op. This one is mganss HtmlSanitizer with its default allow-list
// (headings, lists, links, bold/italic, tables, figure, img, address, class/style with a CSS allow-list; no `id`, against
// DOM clobbering — the Seiteninhalt toolbar has no anchor/id tool) minus form controls,
// plus Umbraco's own markup: <umb-rte-block(-inline)>, data-* (data-udi, data-anchor, data-content-key), `type` on links
// ("document"/"media"), and "/{localLink:…}" hrefs (relative, so they pass). Scripts, on* attributes, javascript:/data: URLs,
// iframe/object/embed/style/form are dropped. Only http, https, mailto, tel survive as schemes.
// ponytail: values saved before R-B34 are not rewritten (trusted editors wrote them); re-saving a page sanitizes it.
sealed class RteSanitizer : Umbraco.Cms.Core.Security.IHtmlSanitizer
{
    static readonly Ganss.Xss.HtmlSanitizer Sanitizer = Create();

    static Ganss.Xss.HtmlSanitizer Create()
    {
        var s = new Ganss.Xss.HtmlSanitizer { AllowDataAttributes = true };
        foreach (var tag in new[] { "form", "input", "button", "select", "option", "optgroup", "textarea", "label", "fieldset", "legend", "datalist", "output" })
            s.AllowedTags.Remove(tag);
        foreach (var tag in new[] { "umb-rte-block", "umb-rte-block-inline" }) s.AllowedTags.Add(tag);
        s.AllowedAttributes.Add("class");   // not in HtmlSanitizer's defaults since v9; the row keeps it
        s.AllowedAttributes.Add("type");
        s.AllowedSchemes.Clear();
        foreach (var scheme in new[] { "http", "https", "mailto", "tel" }) s.AllowedSchemes.Add(scheme);
        return s;
    }

    // HtmlSanitizer instances are thread-safe once configured (its docs); one shared instance.
    public string Sanitize(string html) => string.IsNullOrEmpty(html) ? html : Sanitizer.Sanitize(html);

    public static void Check()
    {
        var s = new RteSanitizer();
        void Expect(bool ok, string what) { if (!ok) throw new InvalidOperationException($"Rich-text sanitizer self-check failed: {what}."); }
        var img = s.Sanitize("<img src=x onerror=alert(1)>");
        Expect(!img.Contains("onerror", StringComparison.OrdinalIgnoreCase), "onerror kept");
        var js = s.Sanitize("<a href=\"javascript:alert(1)\">x</a>");
        Expect(!js.Contains("javascript", StringComparison.OrdinalIgnoreCase) && js.Contains(">x</a>"), "javascript: href kept or text lost");
        Expect(!s.Sanitize("<a href=\"JaVaScRiPt&#58;alert(1)\">x</a>").Contains("alert", StringComparison.OrdinalIgnoreCase), "encoded javascript: kept");
        Expect(!s.Sanitize("<img src=\"data:image/svg+xml;base64,PHN2Zz4=\">").Contains("data:", StringComparison.OrdinalIgnoreCase), "data: URL kept");
        Expect(s.Sanitize("<p>a<script>alert(1)</script></p><iframe src=\"https://x.example\"></iframe><object></object><embed><style>p{}</style><form><input></form>") == "<p>a</p>", "script/iframe/object/embed/style/form kept");
        foreach (var same in new[]
        {
            "<p><a href=\"/x\">a</a></p>",
            "<h2>Kontakt</h2><p>E-Mail: <a href=\"mailto:info@smokemkk.de\">info@smokemkk.de</a></p><address>OMS GmbH<br>63619 Bad Orb</address>",
            "<ul><li><strong>b</strong> <em>i</em></li></ul><ol><li>1</li></ol>",
            "<p><a type=\"document\" href=\"/{localLink:3b2b4d6a-0c8e-4f39-9a63-7c1f0e2d5a11}\" title=\"Start\">Start</a></p>",
            "<p><a href=\"https://example.com/\" target=\"_blank\" rel=\"noopener\">e</a></p>",
            "<figure><img src=\"/media/abc/x.jpg\" alt=\"x\" width=\"300\" height=\"200\" data-udi=\"umb://media/0f7c3a7b2a9b4c1e8d6f5e4d3c2b1a09\"><figcaption>f</figcaption></figure>",
            "<umb-rte-block data-content-key=\"8c0b6f2e-5d1a-4b7e-9f3c-2a1d0e9b8c7f\"></umb-rte-block>",
            "<h3 data-anchor=\"top\">t</h3><table><tbody><tr><td colspan=\"2\">t</td></tr></tbody></table>",
        })
            Expect(s.Sanitize(same) == same, $"changed allowed markup {same} into {s.Sanitize(same)}");
        // style is re-serialised by the CSS parser ("text-align: center;"), the declaration survives.
        var styled = s.Sanitize("<p class=\"note\" style=\"text-align: center\">c</p>");
        Expect(styled.Contains("class=\"note\"") && styled.Contains("text-align: center"), $"class/style lost: {styled}");
    }
}

// docs/PLAN.md §5.11 (R-B19): the "Tracking & Code" group on settings. Every save of a settings node is checked here and
// refused with a German message naming the field and line (shown as a backoffice error toast). Parse rule, mirrored by the
// frontend's settings reader: split on \n, trim each line, skip empty lines; line numbers count every line, empty ones too.
// scriptVariables: NAME=Wert at the first '=', both sides trimmed, NAME ^[A-Z][A-Z0-9_]{0,39}$, Wert ≤ 200 chars.
// scriptDomains: one host per line, ^(\*\.)?([a-z0-9-]+\.)+[a-z]{2,}$ (lower case, no scheme, no path). customScript ≤ 20 000 chars.
// Admins only, in two layers: Seeder.TrackingPermissions takes read and write on the three properties away from every other
// user group, which hides the group in the backoffice. Umbraco 17.8.2 enforces those permissions in the UI only (the Management
// API still returns the values and accepts writes, and a PUT without them clears them), so the guard below is the trust
// boundary: when the saving backoffice user is not an Administrator, the three stored values are put back before the save.
// Saves without a backoffice user (seeder, uSync, background jobs) pass unchanged.
class TrackingCode(Umbraco.Cms.Core.Security.IBackOfficeSecurityAccessor security, IContentService contents, ILogger<TrackingCode> log)
    : Umbraco.Cms.Core.Events.INotificationHandler<ContentSavingNotification>, Umbraco.Cms.Core.Events.INotificationHandler<ContentCopyingNotification>
{
    public static readonly string[] Aliases = ["scriptVariables", "customScript", "scriptDomains"];
    const string OneSettings = "Es gibt bereits Einstellungen. Bitte bearbeite die vorhandenen.";

    // R-B34: ContentService.Copy saves the copy without a ContentSavingNotification, so "Kopieren" would bypass the guard below.
    public void Handle(ContentCopyingNotification notification)
    {
        var user = security.BackOfficeSecurity?.CurrentUser;
        if (user is null || user.IsAdmin() || notification.Copy.ContentType.Alias != "settings") return;
        log.LogWarning("Settings: non-admin user {UserId} tried to copy the settings node; refused.", user.Id);
        notification.CancelOperation(new Umbraco.Cms.Core.Events.EventMessage("Einstellungen", OneSettings, Umbraco.Cms.Core.Events.EventMessageType.Error));
    }
    public const string EditorWritable = "stockLowPercent";   // §5.17 A4: the one settings field a Redakteur may change
    static bool Same(object? a, object? b) => string.Equals(Convert.ToString(a, CultureInfo.InvariantCulture) ?? "", Convert.ToString(b, CultureInfo.InvariantCulture) ?? "", StringComparison.Ordinal);
    public const int MaxScript = 20_000, MaxValue = 200;
    static readonly Regex VarName = new(@"^[A-Z][A-Z0-9_]{0,39}$", RegexOptions.CultureInvariant);
    static readonly Regex Host = new(@"^(\*\.)?([a-z0-9-]+\.)+[a-z]{2,}$", RegexOptions.CultureInvariant);

    public void Handle(ContentSavingNotification notification)
    {
        var user = security.BackOfficeSecurity?.CurrentUser;
        foreach (var node in notification.SavedEntities.Where(c => c.ContentType.Alias == "settings"))
        {
            if (user is not null && !user.IsAdmin())
            {
                // R-B34: one settings node only — a non-admin may not create a second one (the site reads the first it finds).
                if (!node.HasIdentity && contents.Count("settings") > 0)
                {
                    log.LogWarning("Settings: non-admin user {UserId} tried to create a second settings node; refused.", user.Id);
                    notification.CancelOperation(new Umbraco.Cms.Core.Events.EventMessage("Einstellungen", OneSettings, Umbraco.Cms.Core.Events.EventMessageType.Error));
                    return;
                }
                var stored = node.HasIdentity ? contents.GetById(node.Id) : null;   // a fresh copy of the saved draft, not this instance
                var restored = 0;
                foreach (var alias in Aliases)
                {
                    var before = stored?.GetValue<string>(alias);
                    if ((before ?? "") == (node.GetValue<string>(alias) ?? "")) continue;
                    node.SetValue(alias, before);
                    restored++;
                }
                if (restored > 0) log.LogWarning("Tracking & Code: {Count} values from non-admin user {UserId} kept at their stored values.", restored, user.Id);
                // §5.17 A4 (R-B26): a Redakteur may change only stockLowPercent on settings. Seeder.SettingsPermissions makes the
                // other fields read-only in the UI (17.8.2 enforces that in the UI only); this puts every other stored value back.
                // R-B34: applies to every non-admin user, whatever group they are in — not only `redakteur`.
                if (stored is not null)
                {
                    var kept = 0;
                    foreach (var property in node.Properties.Where(p => p.Alias != EditorWritable))
                    {
                        var before = stored.GetValue(property.Alias);
                        if (Same(before, node.GetValue(property.Alias))) continue;
                        node.SetValue(property.Alias, before);
                        kept++;
                    }
                    if (node.Name != stored.Name) { node.Name = stored.Name; kept++; }
                    if (kept > 0) log.LogWarning("Settings: {Count} values from non-admin user {UserId} kept at their stored values (only {Alias} is theirs).", kept, user.Id, EditorWritable);
                }
            }
            if (Problem(node.GetValue<string>("scriptVariables"), node.GetValue<string>("customScript"), node.GetValue<string>("scriptDomains")) is { } message)
            {
                notification.CancelOperation(new Umbraco.Cms.Core.Events.EventMessage("Tracking & Code", message, Umbraco.Cms.Core.Events.EventMessageType.Error));
                return;
            }
            // §5.17 (R-B30): the four website colours, stored as "#rrggbb" (or empty), refused when a pair is too weak.
            if (node.Properties.Any(p => p.Alias == SiteColors.Fields[0].Alias))
            {
                foreach (var (alias, _, _) in SiteColors.Fields)
                    if (SiteColors.Normalize(node.GetValue<string>(alias)) is { } hex && hex != node.GetValue<string>(alias)) node.SetValue(alias, hex);
                if (SiteColors.Problem(SiteColors.Fields.Select(f => node.GetValue<string>(f.Alias)).ToArray()) is { } colorMessage)
                {
                    notification.CancelOperation(new Umbraco.Cms.Core.Events.EventMessage("Farben", colorMessage, Umbraco.Cms.Core.Events.EventMessageType.Error));
                    return;
                }
            }
            // R-B35/R-B36: the Instagram and TikTok links are empty or https://, the contact address empty or one Mail.ValidAddress accepts.
            if (LinkProblem(node.GetValue<string>("instagramUrl"), node.GetValue<string>("contactEmail"), node.GetValue<string>("tiktokUrl")) is { } linkMessage)
            {
                notification.CancelOperation(new Umbraco.Cms.Core.Events.EventMessage("Einstellungen", linkMessage, Umbraco.Cms.Core.Events.EventMessageType.Error));
                return;
            }
        }
    }

    // R-B35/R-B36: instagramUrl, tiktokUrl and contactEmail, the §9.1 R-B35 messages; null when all are valid (empty counts as valid).
    public const string HttpsOnly = "Bitte gib einen Link an, der mit https:// beginnt.";
    public const string BadAddress = "Bitte gib eine gültige E-Mail-Adresse an.";
    public static string? LinkProblem(string? instagramUrl, string? contactEmail, string? tiktokUrl = null)
    {
        foreach (var raw in new[] { instagramUrl, tiktokUrl })
        {
            var url = (raw ?? "").Trim();
            if (url.Length > 0 && !(url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                    && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host.Length > 0))
                return HttpsOnly;
        }
        var email = (contactEmail ?? "").Trim();
        return email.Length > 0 && !Mail.ValidAddress(email) ? BadAddress : null;
    }

    // The first problem as a German sentence, or null when all three fields are valid.
    public static string? Problem(string? variables, string? script, string? domains)
    {
        foreach (var (no, line) in Lines(variables))
        {
            var eq = line.IndexOf('=');
            if (eq < 0 || !VarName.IsMatch(line[..eq].Trim()))
                return $"Variablen, Zeile {no} („{Short(line)}“): Erwartet wird NAME=Wert. NAME besteht aus Großbuchstaben, Ziffern und _, beginnt mit einem Buchstaben und hat höchstens 40 Zeichen.";
            if (line[(eq + 1)..].Trim().Length > MaxValue)
                return $"Variablen, Zeile {no} („{Short(line)}“): Der Wert hat mehr als {MaxValue} Zeichen.";
        }
        if ((script?.Length ?? 0) > MaxScript)
            return $"Eigener Code: höchstens 20 000 Zeichen erlaubt, jetzt sind es {script!.Length}.";
        foreach (var (no, line) in Lines(domains))
            if (!Host.IsMatch(line))
                return $"Erlaubte Domains, Zeile {no} („{Short(line)}“): Das ist keine gültige Domain. Erlaubt sind z. B. connect.facebook.net oder *.example.com – kleingeschrieben, ohne https:// und ohne Pfad.";
        return null;
    }

    static IEnumerable<(int No, string Line)> Lines(string? text) =>
        (text ?? "").Split('\n').Select((l, i) => (i + 1, l.Trim())).Where(l => l.Item2.Length > 0);

    static string Short(string line) => line.Length <= 60 ? line : line[..60] + "…";

    // Startup self-check (one runnable check per rule, no test project, §10): one bad and one good value per rule.
    public static void Check()
    {
        void Expect(bool ok, string what) { if (!ok) throw new InvalidOperationException($"Tracking code self-check failed: {what}."); }
        Expect(Problem("TEST_ID=abc123\n\n GA_ID = G-1 ", null, null) is null, "valid variables refused");
        Expect(Problem("TEST_ID=abc\ntest_id=abc", null, null)?.Contains("Zeile 2") == true, "lower-case name accepted");
        Expect(Problem("NOVALUE", null, null) is not null && Problem("A=" + new string('x', MaxValue + 1), null, null) is not null, "bad variable accepted");
        Expect(Problem(null, new string('x', MaxScript), null) is null && Problem(null, new string('x', MaxScript + 1), null) is not null, "script cap");
        Expect(Problem(null, null, "example.org\r\n*.example.com\r\nconnect.facebook.net") is null, "valid hosts refused");
        Expect(Problem(null, null, "example.org\nhttps://evil.example/x")?.Contains("Zeile 2") == true
            && Problem(null, null, "Example.org") is not null && Problem(null, null, "localhost") is not null, "bad host accepted");
        // R-B35 instagramUrl / contactEmail.
        Expect(LinkProblem(null, null) is null && LinkProblem(" ", "") is null && LinkProblem("https://www.instagram.com/smoke.mkk", "info@smokemkk.de") is null, "valid links refused");
        Expect(LinkProblem("javascript:alert(1)", null) == HttpsOnly && LinkProblem("http://x", null) == HttpsOnly && LinkProblem("https://", null) == HttpsOnly
            && LinkProblem("//instagram.com/x", null) == HttpsOnly && LinkProblem("data:text/html,https://x", null) == HttpsOnly, "bad link accepted");
        Expect(LinkProblem(null, null, "https://www.tiktok.com/@smokemkk") is null && LinkProblem(null, null, "http://x") == HttpsOnly
            && LinkProblem("https://www.instagram.com/smoke.mkk", null, "javascript:alert(1)") == HttpsOnly, "tiktok link check");
        Expect(LinkProblem(null, "no address") == BadAddress && LinkProblem(null, "a@b.de\r\nBcc: c@d.de") == BadAddress && LinkProblem(null, "max@localhost") == BadAddress, "bad address accepted");
    }
}

// docs/PLAN.md §5.7 "Manual pass" (R-B20) and §5.14 unassigned list (R-B23): the Willkommen dashboard's "Jetzt mit Vendon abgleichen" button. A Management API
// controller, so Umbraco's own backoffice bearer-token auth applies (ManagementApiControllerBase carries the BackOfficeAccess
// policy: any signed-in backoffice user, Administrator and Redakteur alike; no token → 401). Route:
// POST /umbraco/management/api/v1/smoke/vendon-sync → 200 {"changes": n} · 409 a pass is running · 503 Vendon not configured ·
// 502 the pass was skipped because Vendon failed · 500 the pass threw or the document types are missing. Bodies carry no
// detail, key, URL or Vendon field. The semaphore in VendonSync is the guard; the forms/login rate limiter does not apply.
[Asp.Versioning.ApiVersion("1.0")]
[Microsoft.AspNetCore.Mvc.ApiExplorerSettings(GroupName = "Smoke")]
[Umbraco.Cms.Api.Management.Routing.VersionedApiBackOfficeRoute("smoke")]
public class VendonSyncController : Umbraco.Cms.Api.Management.Controllers.ManagementApiControllerBase
{
    [Microsoft.AspNetCore.Mvc.HttpPost("vendon-sync")]
    public async Task<Microsoft.AspNetCore.Mvc.IActionResult> Sync()
    {
        if (HttpContext.RequestServices.GetService<VendonSync>() is not { } sync)   // registered only with VENDON_API_KEY set
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable);
        var outcome = await sync.ManualAsync();
        return outcome switch
        {
            { Busy: true } => Problem(statusCode: StatusCodes.Status409Conflict),
            { Failed: true } => Problem(statusCode: StatusCodes.Status500InternalServerError),
            { Changes: { } n } => Ok(new VendonSyncDto(n)),
            _ => Problem(statusCode: StatusCodes.Status502BadGateway),
        };
    }

    // §5.14 (R-B23): GET /umbraco/management/api/v1/smoke/vendon-machines/unassigned → 200 [{number, name, address}] sorted by
    // number, the last sync pass's active [NN] Vendon machines without a machine node; [] before the first pass or without
    // VENDON_API_KEY. Same auth as the sync button (any backoffice user, no token → 401).
    [Microsoft.AspNetCore.Mvc.HttpGet("vendon-machines/unassigned")]
    public Microsoft.AspNetCore.Mvc.IActionResult Unassigned() =>
        Ok((HttpContext.RequestServices.GetService<VendonSync>()?.UnassignedMachines() ?? [])
            .Select(u => new UnassignedMachineDto(u.Number, u.Name, u.Address)).ToList());
}

// docs/PLAN.md §5.17 "Maintenance mode" (R-B31): POST /umbraco/management/api/v1/smoke/maintenance-pass → 200 {"url":
// "<site>/?smk_pass=<token>"} for the signed-in backoffice user (any, Administrator and Redakteur; no token → 401). <site> =
// SITE_URL (Smoke:SiteUrl) when set, else this request's origin (after the forwarded headers: through Nuxt's /umbraco proxy
// that is the site; straight on :5000 it is :5000). Logs the user key only, never the token. Issued whether or not the switch
// is on (the dashboard shows the button only while it is).
[Asp.Versioning.ApiVersion("1.0")]
[Microsoft.AspNetCore.Mvc.ApiExplorerSettings(GroupName = "Smoke")]
[Umbraco.Cms.Api.Management.Routing.VersionedApiBackOfficeRoute("smoke")]
public class MaintenancePassController : Umbraco.Cms.Api.Management.Controllers.ManagementApiControllerBase
{
    [Microsoft.AspNetCore.Mvc.HttpPost("maintenance-pass")]
    public Microsoft.AspNetCore.Mvc.IActionResult Issue()
    {
        var services = HttpContext.RequestServices;
        if (services.GetRequiredService<Umbraco.Cms.Core.Security.IBackOfficeSecurityAccessor>().BackOfficeSecurity?.CurrentUser is not { } user)
            return Unauthorized();
        var site = services.GetRequiredService<IConfiguration>()["Smoke:SiteUrl"]?.Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(site) || !Uri.TryCreate(site, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https"))
            site = $"{Request.Scheme}://{Request.Host}";
        var token = services.GetRequiredService<MaintenancePass>().Issue(user.Key);
        services.GetRequiredService<ILoggerFactory>().CreateLogger("SmokeMkk.Cms.MaintenancePass")
            .LogInformation("Maintenance pass issued for user {UserKey}.", user.Key);
        return Ok(new MaintenancePassDto($"{site}/?smk_pass={token}"));
    }
}

record MaintenancePassDto(string Url);   // POST …/smoke/maintenance-pass

// docs/PLAN.md §5.17 B12 (R-B27): GET /umbraco/management/api/v1/smoke/product-wishes/ranking → 200 [{key, name, votes,
// published}] for the "Produktwünsche" dashboard: every productWish not in the recycle bin (unpublished ones too, so editors see
// new wishes), most votes first, then name (German order). Any signed-in backoffice user (no token → 401), like the sync button.
// The only place vote counts leave the database.
[Asp.Versioning.ApiVersion("1.0")]
[Microsoft.AspNetCore.Mvc.ApiExplorerSettings(GroupName = "Smoke")]
[Umbraco.Cms.Api.Management.Routing.VersionedApiBackOfficeRoute("smoke")]
public class ProductWishRankingController : Umbraco.Cms.Api.Management.Controllers.ManagementApiControllerBase
{
    [Microsoft.AspNetCore.Mvc.HttpGet("product-wishes/ranking")]
    public Microsoft.AspNetCore.Mvc.IActionResult Ranking()
    {
        var services = HttpContext.RequestServices;
        var counts = services.GetRequiredService<ProductWishVotes>().Counts();
        return Ok(FaultSites.All(services.GetRequiredService<IContentService>(), services.GetRequiredService<IContentTypeService>(),
                services.GetRequiredService<Umbraco.Cms.Core.Scoping.ICoreScopeProvider>(), "productWish")
            .Select(w => new ProductWishRankDto(w.Key, w.Name ?? "", counts.GetValueOrDefault(w.Key), w.Published))
            .OrderByDescending(w => w.Votes).ThenBy(w => w.Name, PublishedSite.German)
            .ToList());
    }
}

// docs/PLAN.md §5.17 L5 showInBanner (R-B27): wraps the Delivery API's content response builder (registered in Program.cs).
// A banner with a picked category is delivered only while that category is published with showInBanner on; a banner without a
// category is delivered as before. Fails closed: a picked category that is unpublished or deleted hides the banner too. The
// Delivery API leaves out an item its builder returns null for (query, children) and answers 404 for it (by id or route).
// Read per request from the published cache (drafts in preview), so a switched category acts with the next read.
// ponytail: the query's `total` still counts a hidden banner; the frontend reads the items, never the total.
class BannerGate(Umbraco.Cms.Core.DeliveryApi.IApiContentResponseBuilder inner) : Umbraco.Cms.Core.DeliveryApi.IApiContentResponseBuilder
{
    public Umbraco.Cms.Core.Models.DeliveryApi.IApiContentResponse? Build(IPublishedContent content) =>
        content.ContentType.Alias == "banner" && Hidden(content) ? null : inner.Build(content);

    static bool Hidden(IPublishedContent banner)
    {
        var property = banner.GetProperty("category");
        if (property?.GetSourceValue() is not string raw || string.IsNullOrWhiteSpace(raw) || raw.Trim() == "[]") return false;
        var category = property.GetValue() switch
        {
            IPublishedContent c => c,
            IEnumerable<IPublishedContent> list => list.FirstOrDefault(),
            _ => null,
        };
        return category is null || !PublishedSite.Value<bool>(category, "showInBanner");
    }
}

// docs/PLAN.md §5.17 A4 (R-B26): RFC 6238 TOTP — HMAC-SHA1, 30 s steps, 6 digits, accepted one step either side. The secret is
// 20 random bytes as unpadded RFC 4648 Base32 (what authenticator apps take); the shared key is its decoded bytes.
// R-B35: a code's time step is accepted once per user — Use() remembers the last step accepted per secret (a secret belongs to
// one user; Umbraco hands the provider the secret, not the user) and refuses that step and every earlier one, so a replayed or
// older code fails exactly like a wrong one. Umbraco's own lockout (5 failed sign-ins) and the sign-in rate limit bound guessing.
// ponytail: the last steps live in this process's memory (keyed by SHA-256 of the secret, one entry per user who signed in);
// a restart forgets them, so a code seen in the 90 s before a restart could be replayed once right after it. Upgrade: a
// column or key-value row per user (Umbraco's IKeyValueService) written in the same check.
static class Totp
{
    static readonly Dictionary<string, long> lastStep = new(StringComparer.Ordinal);

    public static bool Use(string? secret, string? code, DateTimeOffset now) => Use(lastStep, secret, code, now);

    static bool Use(Dictionary<string, long> used, string? secret, string? code, DateTimeOffset now)
    {
        if (Match(secret, code, now) is not { } step) return false;
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret!)));
        lock (used)
        {
            if (used.TryGetValue(id, out var last) && step <= last) return false;
            used[id] = step;
            return true;
        }
    }

    const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    public const int Step = 30, Digits = 6;

    public static string NewSecret() => Base32(RandomNumberGenerator.GetBytes(20));

    public static string Code(byte[] key, long counter, int digits = Digits)
    {
        Span<byte> message = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(message, counter);
        var hash = HMACSHA1.HashData(key, message);
        var offset = hash[^1] & 0x0f;
        var binary = (hash[offset] & 0x7f) << 24 | hash[offset + 1] << 16 | hash[offset + 2] << 8 | hash[offset + 3];
        return (binary % (int)Math.Pow(10, digits)).ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0');
    }

    // Spaces in the typed code are ignored; anything but 6 digits is refused before any HMAC.
    public static bool Valid(string? secret, string? code, DateTimeOffset now) => Match(secret, code, now) is not null;

    // The time step (counter) the code belongs to, within ±1 of now; null = wrong or malformed. All three are compared.
    static long? Match(string? secret, string? code, DateTimeOffset now)
    {
        var typed = (code ?? "").Replace(" ", "", StringComparison.Ordinal);
        if (typed.Length != Digits || !typed.All(char.IsAsciiDigit) || FromBase32(secret) is not { Length: >= 10 } key) return null;
        var counter = now.ToUnixTimeSeconds() / Step;
        long? hit = null;
        for (var d = -1; d <= 1; d++)
            if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(key, counter + d)), Encoding.ASCII.GetBytes(typed)))
                hit = counter + d;
        return hit;
    }

    public static string Base32(ReadOnlySpan<byte> data)
    {
        var sb = new StringBuilder((data.Length * 8 + 4) / 5);
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = buffer << 8 | b;
            bits += 8;
            while (bits >= 5) { sb.Append(Alphabet[(buffer >> (bits - 5)) & 31]); bits -= 5; }
        }
        if (bits > 0) sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    // Case-insensitive, spaces and '=' ignored; null for any other character.
    public static byte[]? FromBase32(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var bytes = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (var c in text.ToUpperInvariant())
        {
            if (c is ' ' or '=') continue;
            var v = Alphabet.IndexOf(c);
            if (v < 0) return null;
            buffer = buffer << 5 | v;
            bits += 5;
            if (bits >= 8) { bytes.Add((byte)(buffer >> (bits - 8))); bits -= 8; }
        }
        return bytes.ToArray();
    }

    // "ABCD EFGH …" for reading aloud / typing.
    public static string Grouped(string secret) => string.Join(' ', secret.Chunk(4).Select(c => new string(c)));

    // Startup self-check (B2): the RFC 6238 appendix B SHA-1 vectors (8 digits; the 6-digit code is their tail), the window,
    // and Base32 against RFC 4648.
    public static void Check()
    {
        void Expect(bool ok, string what) { if (!ok) throw new InvalidOperationException($"TOTP self-check failed: {what}."); }
        var key = Encoding.ASCII.GetBytes("12345678901234567890");
        foreach (var (time, code) in new (long, string)[] { (59, "94287082"), (1111111109, "07081804"), (1111111111, "14050471"),
                     (1234567890, "89005924"), (2000000000, "69279037"), (20000000000, "65353130") })
        {
            Expect(Code(key, time / Step, 8) == code, $"RFC 6238 vector T={time}");
            Expect(Code(key, time / Step) == code[2..], $"6-digit code T={time}");
        }
        var secret = Base32(key);
        Expect(secret == "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ" && FromBase32(secret.ToLowerInvariant())!.SequenceEqual(key), "Base32");
        Expect(Base32("f"u8) == "MY" && Base32("foobar"u8) == "MZXW6YTBOI" && Encoding.ASCII.GetString(FromBase32("MZXW6YTBOI======")!) == "foobar", "RFC 4648 vectors");
        var at = DateTimeOffset.FromUnixTimeSeconds(1111111111);
        Expect(Valid(secret, "050471", at) && Valid(secret, "050 471", at), "current step");
        Expect(Valid(secret, "050471", at.AddSeconds(Step)) && Valid(secret, "050471", at.AddSeconds(-Step)), "±1 step");
        Expect(!Valid(secret, "050471", at.AddSeconds(2 * Step + 1)) && !Valid(secret, "050471", at.AddSeconds(-2 * Step - 1)), "outside the window");
        Expect(!Valid(secret, "05047", at) && !Valid(secret, "0504711", at) && !Valid(secret, "05047a", at) && !Valid("not base32!", "050471", at) && !Valid(null, "050471", at), "malformed input");
        Expect(FromBase32(NewSecret())!.Length == 20 && Grouped("ABCDEFGHIJ") == "ABCD EFGH IJ", "new secret");
        // R-B35 replay: a step is used once per secret; a later step passes, an earlier one is refused; secrets are separate.
        var used = new Dictionary<string, long>(StringComparer.Ordinal);
        Expect(Use(used, secret, "050471", at) && !Use(used, secret, "050471", at) && !Use(used, secret, "050471", at.AddSeconds(Step)), "replay accepted");
        var next = Code(key, at.ToUnixTimeSeconds() / Step + 1);
        var earlier = Code(key, at.ToUnixTimeSeconds() / Step - 1);
        Expect(Use(used, secret, next, at.AddSeconds(Step)) && !Use(used, secret, earlier, at), "step order");
        var wrong = ((int.Parse(Code(key, at.ToUnixTimeSeconds() / Step + 5), CultureInfo.InvariantCulture) + 1) % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        Expect(!Use(used, secret, wrong, at.AddSeconds(5 * Step)), "wrong code accepted");
        Expect(Use(used, Base32(Encoding.ASCII.GetBytes("abcdefghijklmnopqrst")), Code(Encoding.ASCII.GetBytes("abcdefghijklmnopqrst"), at.ToUnixTimeSeconds() / Step), at), "secrets share a step");
        Expect(used.Count == 2, "replay store");
    }
}

// What the setup screen (App_Plugins/SmokeBackoffice/totp-setup.js) shows: the Base32 secret (sent back with the first code to
// enable the provider, Umbraco's own flow), the same grouped by four, and the otpauth:// link (issuer Smoke MKK, account = the
// user's e-mail). No QR library (§5.17; PRÜFEN: a QR code later if OMS wants it).
public record TotpSetup(string Secret, string GroupedSecret, string OtpauthUri) : Umbraco.Cms.Core.Security.ISetupTwoFactorModel;

// Umbraco's 2FA provider for backoffice users (registered in Program.cs with AddTwoFactorProvider). Umbraco hands in its own
// generated secret; the setup returns a fresh Base32 one instead, and the client sends that one back with the first code, so
// what Umbraco stores (TwoFactorLogin.Secret) is always this provider's format.
public class SmokeTotpProvider(IUserService users) : Umbraco.Cms.Core.Security.ITwoFactorProvider
{
    public const string Name = "SmokeTotp";
    public const string Issuer = "Smoke MKK";
    public string ProviderName => Name;

    public async Task<Umbraco.Cms.Core.Security.ISetupTwoFactorModel> GetSetupDataAsync(Guid userOrMemberKey, string secret)
    {
        var fresh = Totp.NewSecret();
        var account = (await users.GetAsync(userOrMemberKey))?.Email is { Length: > 0 } email ? email : userOrMemberKey.ToString();
        var label = Uri.EscapeDataString($"{Issuer}:{account}");
        return new TotpSetup(fresh, Totp.Grouped(fresh),
            $"otpauth://totp/{label}?secret={fresh}&issuer={Uri.EscapeDataString(Issuer)}&algorithm=SHA1&digits={Totp.Digits}&period={Totp.Step}");
    }

    // R-B35: both go through Totp.Use, so the setup's first code cannot be replayed at the next sign-in either.
    public bool ValidateTwoFactorPIN(string secret, string token) => Totp.Use(secret, token, DateTimeOffset.UtcNow);
    public bool ValidateTwoFactorSetup(string secret, string token) => Totp.Use(secret, token, DateTimeOffset.UtcNow);
}

record TwoFactorPolicy(bool Required);
record TwoFactorStatusDto(bool Required, bool Enabled);   // GET …/smoke/two-factor

// §5.17 A4 mandatory 2FA, the server half (the trust boundary; the entry point is only the UX). With UMBRACO_REQUIRE_2FA=true a
// signed-in backoffice user without any enabled 2FA provider gets 403 from every Management API action except the ones the
// sign-in, the shell and the setup need: security/* (sign-in, sign-out, tokens), user/current* (profile, 2FA setup and
// enable), server/* (status, config), manifest* (extensions), smoke/two-factor. Requests without a user (Delivery API, §5 routes,
// sign-in) are not touched. "Enabled" is cached 60 s per user once true, so a user with 2FA costs one query a minute; a user
// without it is checked on every call, so finishing the setup unlocks at once.
// ponytail: the allow-list follows 17.8.2's Management API routes; check it after every upgrade (a renamed route the shell needs
// would show errors behind the setup dialog, never let a user through).
class TwoFactorRequired(TwoFactorPolicy policy, Umbraco.Cms.Core.Security.IBackOfficeSecurityAccessor security, ITwoFactorLoginService twoFactor)
    : Microsoft.AspNetCore.Mvc.Filters.IAsyncActionFilter
{
    static readonly ConcurrentDictionary<Guid, DateTime> enabledUntil = new();   // user key → "has 2FA" known until (UTC)
    const string Api = "/umbraco/management/api/v1/";
    static readonly string[] Allowed = ["security/", "user/current", "server/", "manifest", "smoke/two-factor"];

    public async Task OnActionExecutionAsync(Microsoft.AspNetCore.Mvc.Filters.ActionExecutingContext context, Microsoft.AspNetCore.Mvc.Filters.ActionExecutionDelegate next)
    {
        var path = context.HttpContext.Request.Path.Value ?? "";
        if (!policy.Required || !path.StartsWith(Api, StringComparison.OrdinalIgnoreCase)
            || Allowed.Any(a => path.AsSpan(Api.Length).StartsWith(a, StringComparison.OrdinalIgnoreCase))
            || security.BackOfficeSecurity?.CurrentUser is not { } user
            || await Enabled(user.Key))
        {
            await next();
            return;
        }
        context.Result = new Microsoft.AspNetCore.Mvc.ObjectResult(new Microsoft.AspNetCore.Mvc.ProblemDetails
        {
            Status = StatusCodes.Status403Forbidden,
            Title = "Two-factor authentication required",
        }) { StatusCode = StatusCodes.Status403Forbidden };
    }

    async Task<bool> Enabled(Guid userKey)
    {
        if (enabledUntil.TryGetValue(userKey, out var until) && until > DateTime.UtcNow) return true;
        if (!await twoFactor.IsTwoFactorEnabledAsync(userKey)) return false;
        enabledUntil[userKey] = DateTime.UtcNow.AddSeconds(60);
        return true;
    }
}

// GET /umbraco/management/api/v1/smoke/two-factor → 200 {"required": bool, "enabled": bool} for the signed-in user (any
// backoffice user; no token → 401). The SmokeBackoffice entry point opens the setup when required && !enabled.
[Asp.Versioning.ApiVersion("1.0")]
[Microsoft.AspNetCore.Mvc.ApiExplorerSettings(GroupName = "Smoke")]
[Umbraco.Cms.Api.Management.Routing.VersionedApiBackOfficeRoute("smoke")]
public class TwoFactorStatusController : Umbraco.Cms.Api.Management.Controllers.ManagementApiControllerBase
{
    [Microsoft.AspNetCore.Mvc.HttpGet("two-factor")]
    public async Task<Microsoft.AspNetCore.Mvc.IActionResult> Status()
    {
        var services = HttpContext.RequestServices;
        if (services.GetRequiredService<Umbraco.Cms.Core.Security.IBackOfficeSecurityAccessor>().BackOfficeSecurity?.CurrentUser is not { } user)
            return Unauthorized();
        var enabled = await services.GetRequiredService<ITwoFactorLoginService>().IsTwoFactorEnabledAsync(user.Key);
        return Ok(new TwoFactorStatusDto(services.GetRequiredService<TwoFactorPolicy>().Required, enabled));
    }
}
