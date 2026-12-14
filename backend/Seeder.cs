using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Events;
using Umbraco.Cms.Core.Models.Blocks;
using Umbraco.Cms.Core.Models.Membership;
using Umbraco.Cms.Core.Strings;
using Umbraco.Cms.Core.Notifications;
using Umbraco.Cms.Core.Serialization;
using Umbraco.Cms.Core.Services;
using Umbraco.Cms.Infrastructure.Migrations;
using uSync.BackOffice;

namespace SmokeMkk.Cms;

// One-time content seed (docs/PLAN.md §4.2 "Rebuild", §5.1): creates and publishes the settings, home (+ two legal pages)
// and locationList → location → machine tree from §3 and the §6 / §6.1 texts — only when no `location` exists, so editors'
// changes survive every restart. Runs after uSync's startup import; missing doc types → Warning and skip (the next start
// retries). Each root is created only when no node of its type exists, so a second run never adds a second tree.
// §5.3 (R-B3): the catalog containers and the six categories are a second, separate seed guarded by "no categoryList exists",
// so it runs once on an existing database too.
public static class Seeder
{
    const int SuperUser = -1;   // Umbraco's super user (Constants.Security.SuperUserId, obsolete as a name but the int APIs still take it)

    public static async Task RunAsync(IServiceProvider services)
    {
        var log = services.GetRequiredService<ILoggerFactory>().CreateLogger("SmokeMkk.Cms.Seeder");
        if (services.GetRequiredService<IRuntimeState>().Level != RuntimeLevel.Run)
        {
            log.LogWarning("Seeder skipped: Umbraco is not running (install or upgrade pending).");
            return;
        }
        var content = services.GetRequiredService<IContentService>();
        var types = services.GetRequiredService<IContentTypeService>();
        Site(content, types, services.GetRequiredService<IJsonSerializer>(), log);
        Catalog(content, types, log);
        Forms(content, types, log);
        WishList(content, types, log);
        await EditorGroup(services.GetRequiredService<IUserGroupService>(), services.GetRequiredService<IShortStringHelper>(), log);
        await TrackingPermissions(services.GetRequiredService<IUserGroupService>(), types, log);
        await SettingsPermissions(services.GetRequiredService<IUserGroupService>(), types, log);
    }

    public const string EditorGroupAlias = "redakteur";

    // docs/PLAN.md §5.17 A4 (R-B26): on `settings` a Redakteur may change only stockLowPercent. Same mechanism as
    // TrackingPermissions: the group `redakteur` gets a read-only entry ("{property key}|Umb.Document.PropertyValue.Read") for
    // every other settings property that has no entry for it yet (the three Tracking & Code ones already have "none"), and
    // explicit read + write on stockLowPercent. UI only in 17.8.2; the server-side guard is in TrackingCode (Program.cs).
    // A property added to settings later gets its read-only entry on the next start; an Administrator's own change to an
    // existing entry is kept.
    static async Task SettingsPermissions(IUserGroupService groups, IContentTypeService types, ILogger log)
    {
        var settings = types.Get("settings");
        var group = await groups.GetAsync(EditorGroupAlias);
        if (settings is null || group is null || !settings.PropertyTypeExists(TrackingCode.EditorWritable))
        {
            log.LogWarning("Settings permissions skipped: settings, stockLowPercent or the redakteur group missing.");
            return;
        }
        var added = 0;
        foreach (var property in settings.CompositionPropertyTypes)
        {
            if (group.GranularPermissions.Any(p => p is Umbraco.Cms.Core.Models.Membership.Permissions.DocumentPropertyValueGranularPermission
                    && p.Key == settings.Key && p.Permission.StartsWith($"{property.Key}|", StringComparison.OrdinalIgnoreCase))) continue;
            string[] verbs = property.Alias == TrackingCode.EditorWritable ? ["Umb.Document.PropertyValue.Read", "Umb.Document.PropertyValue.Write"] : ["Umb.Document.PropertyValue.Read"];
            foreach (var verb in verbs)
                group.GranularPermissions.Add(new Umbraco.Cms.Core.Models.Membership.Permissions.DocumentPropertyValueGranularPermission { Key = settings.Key, Permission = $"{property.Key}|{verb}" });
            added++;
        }
        if (added == 0) { log.LogInformation("Settings permissions skipped: redakteur has its entries."); return; }
        var result = await groups.UpdateAsync(group, Constants.Security.SuperUserKey);
        if (result.Success) log.LogInformation("Settings permissions: {Count} settings properties set for redakteur.", added);
        else log.LogWarning("Settings permissions for redakteur failed: {Status}; the next start retries.", result.Status);
    }

    // docs/PLAN.md §5.11 (R-B19): the settings group "Tracking & Code" is for Administrators only, through Umbraco 17's granular
    // property-value permissions: every user group except `admin` gets an entry per property with no verb (no read, no write),
    // which hides the three fields from it in the backoffice; `admin` gets explicit read + write, because a user's groups are
    // merged and an explicit entry beats the fallback (the unattended admin is also in Sensitive data, which would otherwise hide
    // the fields from it). 17.8.2 enforces all this in the UI only; the server-side guard is TrackingCode in Program.cs.
    // Stored as Key = settings doc type key, Permission = "{property type key}|{verb}" (the backoffice's own format; an empty
    // verb = none). Added only where a group has no entry for that property yet: an Administrator who later grants a group
    // access there is never overridden, and a group created later is restricted on the next start.
    // ponytail: deleting an entry by hand is undone at the next start; change its verbs instead.
    static async Task TrackingPermissions(IUserGroupService groups, IContentTypeService types, ILogger log)
    {
        var settings = types.Get("settings");
        var properties = settings?.PropertyTypes.Where(p => TrackingCode.Aliases.Contains(p.Alias)).Select(p => p.Key).ToList() ?? [];
        if (settings is null || properties.Count != TrackingCode.Aliases.Length)
        {
            log.LogWarning("Tracking permissions skipped: settings or its Tracking & Code properties are missing; is the uSync import done?");
            return;
        }
        var changed = 0;
        foreach (var group in (await groups.GetAllAsync(0, 1000)).Items)
        {
            string[] verbs = group.Alias == Constants.Security.AdminGroupAlias ? ["Umb.Document.PropertyValue.Read", "Umb.Document.PropertyValue.Write"] : [""];
            var missing = properties.Where(key => !group.GranularPermissions.Any(p => p is Umbraco.Cms.Core.Models.Membership.Permissions.DocumentPropertyValueGranularPermission
                && p.Key == settings.Key && p.Permission.StartsWith($"{key}|", StringComparison.OrdinalIgnoreCase))).ToList();
            if (missing.Count == 0) continue;
            foreach (var key in missing)
                foreach (var verb in verbs)
                    group.GranularPermissions.Add(new Umbraco.Cms.Core.Models.Membership.Permissions.DocumentPropertyValueGranularPermission { Key = settings.Key, Permission = $"{key}|{verb}" });
            var result = await groups.UpdateAsync(group, Constants.Security.SuperUserKey);
            if (result.Success) changed++;
            else log.LogWarning("Tracking permissions for {Group} failed: {Status}; the next start retries.", group.Alias, result.Status);
        }
        if (changed > 0) log.LogInformation("Tracking permissions: {Count} user groups updated.", changed);
        else log.LogInformation("Tracking permissions skipped: every group has its entries.");
    }

    // docs/PLAN.md §9.1 R-B5 (Pflichtenheft A4): the user group `Redakteur`, created once (guard: no group with alias
    // `redakteur`; an editor's later changes to it are kept). Sections Inhalte + Medien only — no Benutzer, Einstellungen,
    // Pakete — with access from the content and media roots and all languages; the document rights of Umbraco's Editors group
    // minus the admin ones (public access, cultures and hostnames, permissions). The unattended admin stays Administrator.
    static async Task EditorGroup(IUserGroupService groups, IShortStringHelper strings, ILogger log)
    {
        if (await groups.GetAsync("redakteur") is not null)
        {
            log.LogInformation("Editor group seed skipped: redakteur exists.");
            return;
        }
        var group = new UserGroup(strings)
        {
            Alias = "redakteur",
            Name = "Redakteur",
            Icon = "icon-edit",
            StartContentId = Constants.System.Root,
            StartMediaId = Constants.System.Root,
            HasAccessToAllLanguages = true,
            Permissions = new HashSet<string>
            {
                "Umb.Document.Read", "Umb.Document.Create", "Umb.Document.Update", "Umb.Document.Delete", "Umb.Document.Move",
                "Umb.Document.Duplicate", "Umb.Document.Sort", "Umb.Document.Publish", "Umb.Document.Unpublish",
                "Umb.Document.Rollback", "Umb.Document.Notifications",
                "Umb.Document.PropertyValue.Read", "Umb.Document.PropertyValue.Write",
            },
        };
        // The stored aliases are "content" / "media"; the Management API shows them as Umb.Section.* — storing those names
        // instead would grant a section no authorization check knows (every content route 403).
        group.AddAllowedSection(Constants.Applications.Content);   // Inhalte
        group.AddAllowedSection(Constants.Applications.Media);     // Medien
        var result = await groups.CreateAsync(group, Constants.Security.SuperUserKey);
        if (result.Success) log.LogInformation("Editor group seed: redakteur created.");
        else log.LogWarning("Editor group seed failed: {Status}; the next start retries.", result.Status);
    }

    // docs/PLAN.md §5.4 (R-B4), three separate one-time seeds, each with its own guard, so they run once on an existing
    // database too: the four form pages under home (guard: no formPage exists), the jobList container (guard: no jobList
    // exists; no seed job), and the four confirmation texts on settings (each written only while empty). Node names give the
    // routes /standortpartner/, /grosshandel/ (ß → ss), /kontakt/, /karriere/; the heading carries the §6 page.* title.
    // §5.10 "Change 2026-12-13" (R-B14): the partner, wholesale and careers pages are created with showIn = [Footer];
    // Kontakt gets none (it is the header pill). Pages that already exist are never touched.
    static void Forms(IContentService content, IContentTypeService types, ILogger log)
    {
        string[] aliases = ["formPage", "jobList", "job", "home", "settings"];
        var missing = aliases.Where(a => types.Get(a) is null).ToList();
        if (missing.Count > 0)
        {
            log.LogWarning("Forms seed skipped: document types missing ({Missing}); is the uSync import done?", string.Join(", ", missing));
            return;
        }
        var created = 0;
        var roots = content.GetRootContent().ToList();
        if (content.Count("formPage") == 0 && roots.FirstOrDefault(c => c.ContentType.Alias == "home") is { } home)
            foreach (var (name, kind, heading, intro) in FormPages)
            {
                Create(content, name, "formPage", home, n =>
                {
                    n.SetValue("heading", heading);
                    n.SetValue("intro", $"<p>{intro}</p>");
                    n.SetValue("formKind", JsonSerializer.Serialize(new[] { kind }));   // dropdown: a JSON array, as the backoffice stores it
                    if (kind != "contact") n.SetValue("showIn", JsonSerializer.Serialize(new[] { "Footer" }));   // checkbox list: same JSON array
                });
                created++;
            }
        if (content.Count("jobList") == 0) { Create(content, "Stellen", "jobList", null, _ => { }); created++; }

        var filled = 0;
        if (roots.FirstOrDefault(c => c.ContentType.Alias == "settings") is { } settings)
        {
            var republish = settings.Published && !settings.Edited;   // read before SetValue: an editor's pending draft stays a draft
            foreach (var alias in new[] { "confirmPartner", "confirmWholesale", "confirmContact", "confirmApplication" })
                if (string.IsNullOrWhiteSpace(settings.GetValue<string>(alias))) { settings.SetValue(alias, global::Forms.ConfirmSeed); filled++; }
            if (filled > 0)
            {
                content.Save(settings, SuperUser);
                if (republish) content.Publish(settings, ["*"], SuperUser);
            }
        }
        if (created + filled > 0) log.LogInformation("Forms seed: {Created} nodes created, {Filled} confirmation texts written.", created, filled);
        else log.LogInformation("Forms seed skipped: form pages, jobList and confirmation texts exist.");
    }

    // docs/PLAN.md §5.17 B12 (R-B27): the one productWishList "Produktwünsche" at the root, created and published once (guard: no
    // productWishList exists, so an editor's changes to it are kept). The public POST adds unpublished productWish children; editors publish or delete them.
    static void WishList(IContentService content, IContentTypeService types, ILogger log)
    {
        if (types.Get("productWishList") is null || types.Get("productWish") is null)
        {
            log.LogWarning("Product wish seed skipped: document types missing; is the uSync import done?");
            return;
        }
        if (content.Count("productWishList") > 0) { log.LogInformation("Product wish seed skipped: productWishList exists."); return; }
        Create(content, "Produktwünsche", "productWishList", null, _ => { });
        log.LogInformation("Product wish seed: productWishList created.");
    }

    // §6 "New for R4" *seed* page.*: node name (→ route), form kind, heading, intro.
    static readonly (string Name, string Kind, string Heading, string Intro)[] FormPages =
    [
        ("Standortpartner", "partner", "Standortpartner werden",
            "Du hast eine Fläche mit Laufkundschaft – eine Tankstelle, einen Kiosk, ein Sportgelände oder einen Betrieb mit Schichtarbeit? Wir stellen einen Automaten auf, befüllen und warten ihn. Du stellst Platz und Strom. Schreib uns, wo, und wir melden uns."),
        ("Großhandel", "wholesale", "Großhandel & Mengenanfragen",
            "Du brauchst größere Mengen für deinen Laden, deinen Verein oder eine Veranstaltung? Sag uns, was und wie viel – wir machen dir ein Angebot."),
        ("Kontakt", "contact", "Kontakt",
            "Frage, Lob oder ein Automat, der nicht so will wie du? Schreib uns. Bei einer Störung hilft uns der genaue Standort und Automat."),
        ("Karriere", "application", "Karriere",
            "Wir sind ein kleines Team aus dem Main-Kinzig-Kreis und suchen Leute, die mit anpacken."),
    ];

    static IContent Create(IContentService content, string name, string alias, IContent? parent, Action<IContent> fill)
    {
        var node = parent is null ? content.Create(name, Constants.System.Root, alias, SuperUser) : content.Create(name, parent, alias, SuperUser);
        fill(node);
        content.Save(node, SuperUser);
        var result = content.Publish(node, ["*"], SuperUser);
        if (!result.Success) throw new InvalidOperationException($"Seeder: publishing '{name}' failed: {result.Result}.");
        return node;
    }

    // docs/PLAN.md §5.3: categoryList with the six categories in category order (node name = display name, categoryKey = the
    // key) and the L5 seed — every switch of Vape, Tobacco and Accessory off, of Drink, Snack and Other on, until OMS hands over
    // the approved matrix — plus the empty productList (the poller fills it) and bannerList. Guard: no categoryList exists.
    static void Catalog(IContentService content, IContentTypeService types, ILogger log)
    {
        string[] aliases = ["categoryList", "category", "productList", "product", "bannerList", "banner"];
        var missing = aliases.Where(a => types.Get(a) is null).ToList();
        if (missing.Count > 0)
        {
            log.LogWarning("Catalog seed skipped: document types missing ({Missing}); is the uSync import done?", string.Join(", ", missing));
            return;
        }
        if (content.Count("categoryList") > 0)
        {
            log.LogInformation("Catalog seed skipped: categories exist.");
            return;
        }
        string[] switches = ["showProducts", "showImage", "showPrice", "showAvailability", "searchable", "showFilter", "showSelection",
            "showInBanner", "allowWish", "inMetadata"];
        var list = Create(content, "Kategorien", "categoryList", null, _ => { });
        foreach (var (key, name) in Vendon.CategoryNames)
            Create(content, name, "category", list, n =>
            {
                n.SetValue("categoryKey", key.ToString());
                foreach (var s in switches) n.SetValue(s, key is Category.Drink or Category.Snack or Category.Other);
            });
        var created = 1 + Vendon.CategoryNames.Length;
        if (content.Count("productList") == 0) { Create(content, "Produkte", "productList", null, _ => { }); created++; }
        if (content.Count("bannerList") == 0) { Create(content, "Aktionsbanner", "bannerList", null, _ => { }); created++; }
        log.LogInformation("Catalog seed created {Created} nodes: categoryList, {Categories} categories, productList, bannerList.", created, Vendon.CategoryNames.Length);
    }

    static void Site(IContentService content, IContentTypeService types, IJsonSerializer json, ILogger log)
    {
        string[] aliases = ["settings", "home", "legalPage", "locationList", "location", "machine", "machineSlide", .. HomeSections.ElementTypes, HomeSections.WishType];
        var missing = aliases.Where(a => types.Get(a) is null).ToList();
        if (missing.Count > 0)
        {
            log.LogWarning("Seeder skipped: document types missing ({Missing}); is the uSync import done?", string.Join(", ", missing));
            return;
        }
        var existing = content.Count("location");
        if (existing > 0)
        {
            log.LogInformation("Seeder skipped: {Count} locations exist.", existing);
            return;
        }

        var created = 0;
        IContent Create(string name, string alias, IContent? parent, Action<IContent> fill)
        {
            created++;
            return Seeder.Create(content, name, alias, parent, fill);
        }

        // Root order is sort order: home first, so it owns the site's "/" (Delivery API content/item/).
        if (content.Count("home") == 0)
        {
            var home = Create("Startseite", "home", null, n => Home(n, types, json));
            Create("Impressum", "legalPage", home, n => { n.SetValue("heading", "Impressum"); n.SetValue("body", Imprint); });
            Create("Datenschutz", "legalPage", home, n => { n.SetValue("heading", "Datenschutzerklärung"); n.SetValue("body", Privacy()); });
        }
        if (content.Count("settings") == 0)
            Create("Einstellungen", "settings", null, n =>
            {
                n.SetValue("instagramUrl", "https://www.instagram.com/smoke.mkk");
                n.SetValue("contactEmail", "info@smokemkk.de");
                n.SetValue("footerClaim", "© {year} Smoke MKK - Vapes, Drinks, Snacks & More!");
                n.SetValue("stockLowPercent", 45);
                n.SetValue("staleMinutes", 30);
                n.SetValue("ageGateEnabled", true);
                // §5.17 (R-B33): the CI colours prefilled, so the eye dropper shows the live theme.
                foreach (var (alias, _, hex) in SiteColors.Fields)
                    if (n.HasProperty(alias)) n.SetValue(alias, hex);
            });
        var list = content.Count("locationList") == 0
            ? Create("Standorte", "locationList", null, _ => { })
            : content.GetRootContent().First(c => c.ContentType.Alias == "locationList");

        var machines = 0;
        foreach (var (slug, name, street, postalCode, city, lat, lng, mapsUrl, devices) in Sites)
        {
            var location = Create(name, "location", list, n =>
            {
                n.SetValue("slug", slug);
                n.SetValue("street", street);
                n.SetValue("postalCode", postalCode);
                n.SetValue("city", city);
                n.SetValue("lat", lat);
                n.SetValue("lng", lng);
                n.SetValue("googleMapsUrl", mapsUrl ?? "https://www.google.com/maps/search/?api=1&query=" + Uri.EscapeDataString($"{street}, {postalCode} {city}"));
            });
            foreach (var (number, label, vendonId) in devices)
            {
                Create(label == "" ? $"Automat {number}" : $"Automat {number} {label}", "machine", location, n =>
                {
                    n.SetValue("number", number);
                    n.SetValue("label", label);
                    n.SetValue("vendonId", vendonId);
                    if (Photos.TryGetValue(number, out var url)) n.SetValue("pictureUrl", url);
                });
                machines++;
            }
        }
        log.LogInformation("Seeder created {Created} nodes: {Locations} locations, {Machines} machines.", created, Sites.Length, machines);
    }

    // §6 seed values of the keys §5.1 maps onto `home` (owner's wording from the website draft). §5.6 (R-B7): everything but
    // the meta fields lives in the `sections` Block List, five blocks in page order, all switched on; (R-B29) plus the
    // product-wish block at the end, as the `home-wish-section-1` step gives an existing database.
    static void Home(IContent n, IContentTypeService types, IJsonSerializer json)
    {
        n.SetValue("metaTitle", "Smoke MKK - Vapes, Drinks, Snacks & More!");
        n.SetValue("metaDescription", "Vapes, Drinks und Snacks aus dem Automaten, rund um die Uhr. Alle Standorte zwischen Rodgau und Fulda, mit Bestand auf der Karte.");
        n.SetValue("sections", HomeSections.AppendWish(types, json,
            HomeSections.Build(types, json, HomeSeed(json, types.Get("machineSlide")!.Key), HomeSections.NewKeys())));
    }

    // The flat values per §5.1 alias, in the stored format (repeatable textstrings newline-separated, the slides as Block
    // List JSON). Also the migration's fallback when no saved values exist (HomeSectionsStep).
    internal static Dictionary<string, string?> HomeSeed(IJsonSerializer json, Guid slideType) => new()
    {
        ["heroKicker"] = "Dein 24/7 Automat im Main-Kinzig-Kreis & Umgebung",
        ["heroLogoAlt"] = "Smoke MKK – 24/7 Premium Stuff",
        ["sliderLead"] = "Get your",
        ["sliderTail"] = "here!",
        ["sliderWords"] = "Snack\nVape\nDrink",
        ["heroLead"] = "Ob mitten in der Nacht oder einfach zwischendurch. Entdecke Snacks, Drinks & Mehr. Rund um die Uhr.",
        ["heroCta"] = "Automat finden",
        ["uspTitle"] = "24/7 Premium Stuff",
        ["uspLead"] = "Entdecke die Vielfalt in unseren Automaten",
        ["uspItems"] = "24/7 geöffnet\nGroße Auswahl\nRegional",
        ["insideTitle"] = "What’s inside?",
        ["insideLead"] = "Neugierig, was drin steckt?",
        ["machineSlides"] = MachineSlides(json, slideType),
        ["locationsTitle"] = "Find your spot",
        ["locationsKicker"] = "Entdecke unsere Automaten-Standorte",
        ["locationsLead"] = "Such dir einen Automaten in deiner Nähe aus und schau, ob deine Lieblingssachen verfügbar sind!",
    };

    static string MachineSlides(IJsonSerializer json, Guid slideType)
    {
        // §6 machines.*: one block per colour, carousel order. The two-line lead is one Textstring (lines joined by a space).
        (string Color, string Title, string Lead)[] slides =
        [
            ("bunt", "Vapes, Snacks, Drinks & More", "Den bunten Automat findest du outdoor an verschiedenen Standorten"),
            ("gruen", "Vapes & Tabakwaren", "Den grünen Automat findest du im Kiosk an verschiedenen Standorten"),
            ("pink", "Vapes & More", "Den pinken Automat findest du im Kiosk an verschiedenen Standorten"),
            ("blau", "Cool Drinks", "Den blauen Automat findest du im Kiosk an verschiedenen Standorten"),
            ("gelb", "Yummy Snacks", "Den gelben Automat findest du im Kiosk an verschiedenen Standorten"),
        ];
        var keys = slides.Select(_ => Guid.NewGuid()).ToArray();
        var value = new BlockListValue(keys.Select(k => new BlockListLayoutItem(k)))
        {
            ContentData = slides.Select((sl, i) => new BlockItemData(keys[i], slideType, "machineSlide")
            {
                Values =
                [
                    new BlockPropertyValue { Alias = "color", Value = json.Serialize(new[] { sl.Color }) },   // dropdown: a JSON string, as the backoffice stores it
                    new BlockPropertyValue { Alias = "title", Value = sl.Title },
                    new BlockPropertyValue { Alias = "lead", Value = sl.Lead },
                ],
            }).ToList(),
            Expose = keys.Select(k => new BlockItemVariation(k, null, null)).ToList(),
        };
        return json.Serialize(value);
    }

    // §6 legal.imprint.*, in this order; nothing the Lastenheft does not give.
    const string Imprint =
        "<p>Angaben gemäß § 5 DDG</p>" +
        "<address>OMS GmbH<br>Füllweinstraße 4<br>63619 Bad Orb</address>" +
        "<h2>Kontakt</h2>" +
        "<p>E-Mail: <a href=\"mailto:info@smokemkk.de\">info@smokemkk.de</a></p>" +
        "<p>Smoke MKK ist eine Marke der OMS GmbH.</p>";

    // §6.1 verbatim: the GA-unset variant of section 2, without section 7a, numbered as the alpha rendered it (1–10, 11 Stand).
    // External URLs and the mail address become links (§6.1 "Rendering").
    static string Privacy()
    {
        (string Title, string Body)[] sections =
        [
            ("Wer ist verantwortlich?", "OMS GmbH, Füllweinstraße 4, 63619 Bad Orb. E-Mail: info@smokemkk.de. Smoke MKK ist eine Marke der OMS GmbH."),
            ("Das Wichtigste in Kürze", "Wir setzen keine Cookies, kein Tracking und keine Analyse-Tools ein, und du brauchst kein Konto. Daten, die beim Aufruf der Seite technisch anfallen, werden nur genutzt, um dir die Seite auszuliefern und sie sicher zu betreiben."),
            ("Hosting und Server-Logdateien", "Diese Website liegt bei GitHub Pages, einem Dienst der GitHub Inc., 88 Colin P. Kelly Jr. Street, San Francisco, CA 94107, USA. Beim Aufruf verarbeitet GitHub deine IP-Adresse, Datum und Uhrzeit, die aufgerufene Seite, die zuvor besuchte Seite und Angaben zu Browser und Betriebssystem, um die Seite auszuliefern und Angriffe abzuwehren. Dabei können Daten in die USA übermittelt werden; GitHub stützt solche Übermittlungen nach eigenen Angaben auf das EU-US Data Privacy Framework und Standardvertragsklauseln. Rechtsgrundlage ist unser berechtigtes Interesse an einer sicheren, funktionierenden Website (Art. 6 Abs. 1 lit. f DSGVO). Mehr dazu: https://docs.github.com/de/site-policy/privacy-policies/github-general-privacy-statement"),
            ("Karte (OpenStreetMap)", "Die Karte im Bereich „Find your spot“ lädt Kartenkacheln von Servern der OpenStreetMap Foundation, St John’s Innovation Centre, Cowley Road, Cambridge, CB4 0WS, Vereinigtes Königreich. Dabei erhält die OpenStreetMap Foundation deine IP-Adresse und Angaben zu deinem Browser. Für das Vereinigte Königreich gilt ein Angemessenheitsbeschluss der EU-Kommission. Rechtsgrundlage ist unser berechtigtes Interesse, dir die Standorte auf einer Karte zu zeigen (Art. 6 Abs. 1 lit. f DSGVO). Die Liste der Standorte neben der Karte funktioniert auch ohne sie. Mehr dazu: https://osmfoundation.org/wiki/Privacy_Policy"),
            ("Dein Standort", "Wenn du den nächsten Automaten suchen lässt (zum Beispiel über „Automat finden“), fragt dein Browser, ob die Website deinen Standort verwenden darf. Nur wenn du zustimmst, wird er genutzt – ausschließlich in deinem Browser, um die nächstgelegenen Automaten zu markieren und zu sortieren. Dein Standort wird weder gespeichert noch an uns oder Dritte übertragen. Rechtsgrundlage ist deine Einwilligung (Art. 6 Abs. 1 lit. a DSGVO); du kannst sie jederzeit in den Einstellungen deines Browsers widerrufen."),
            ("Altersabfrage", "Beim ersten Besuch fragen wir, ob du mindestens 18 Jahre alt bist. Bestätigst du das, speichern wir einen Eintrag („ageConfirmed“) im lokalen Speicher deines Browsers, damit die Frage nicht bei jedem Besuch wieder erscheint. Der Eintrag verlässt deinen Browser nicht; du kannst ihn jederzeit löschen, indem du die Websitedaten in deinem Browser löschst. Rechtsgrundlage ist § 25 Abs. 2 Nr. 2 TDDDG, weil der Eintrag für die von dir gewünschte Nutzung unbedingt erforderlich ist."),
            ("Schriften", "Alle Schriften werden mit der Website selbst ausgeliefert. Es werden keine Schriften von Drittanbietern wie Google Fonts geladen."),
            ("Links zu Instagram und Google Maps", "Die Seite enthält Links zu unserem Instagram-Profil und zur Routenplanung in Google Maps. Das sind einfache Links: Erst wenn du darauf klickst, wirst du zum jeweiligen Anbieter weitergeleitet, und erst dann erhält er Daten von dir. Für die Verarbeitung dort ist der Anbieter verantwortlich – für Instagram die Meta Platforms Ireland Ltd., für Google Maps die Google Ireland Ltd."),
            ("Kontakt per E-Mail", "Wenn du uns eine E-Mail schreibst, verarbeiten wir deine E-Mail-Adresse und den Inhalt deiner Nachricht, um dein Anliegen zu bearbeiten. Rechtsgrundlage ist Art. 6 Abs. 1 lit. b DSGVO, wenn es um einen Vertrag oder eine Anfrage dazu geht, sonst unser berechtigtes Interesse an der Beantwortung (Art. 6 Abs. 1 lit. f DSGVO). Wir löschen die Daten, sobald sie nicht mehr nötig sind und keine gesetzlichen Aufbewahrungspflichten entgegenstehen."),
            ("Deine Rechte", "Du hast das Recht auf Auskunft (Art. 15 DSGVO), Berichtigung (Art. 16), Löschung (Art. 17), Einschränkung der Verarbeitung (Art. 18) und Datenübertragbarkeit (Art. 20). Verarbeitungen auf Grundlage unseres berechtigten Interesses kannst du widersprechen (Art. 21). Eine Einwilligung kannst du jederzeit mit Wirkung für die Zukunft widerrufen. Schreib uns dazu an info@smokemkk.de. Außerdem kannst du dich bei einer Datenschutz-Aufsichtsbehörde beschweren, zum Beispiel beim Hessischen Beauftragten für Datenschutz und Informationsfreiheit: https://datenschutz.hessen.de"),
            ("Stand", "Stand: Dezember 2026. Ändert sich die Website, zum Beispiel durch neue Dienste, passen wir diese Erklärung an."),
        ];
        return string.Concat(sections.Select((sec, i) => $"<h2>{i + 1}. {Escape(sec.Title)}</h2><p>{Links(sec.Body)}</p>"));

        static string Links(string body) => string.Concat(Regex.Split(body, @"(https://\S+|info@smokemkk\.de)")
            .Select(part => part.StartsWith("https://") ? $"<a href=\"{part}\" target=\"_blank\" rel=\"noopener\">{part}</a>"
                : part == "info@smokemkk.de" ? $"<a href=\"mailto:{part}\">{part}</a>"
                : Escape(part)));
        // Only the markup-significant characters: umlauts and typographic quotes stay literal, so the text stays searchable.
        static string Escape(string t) => t.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
    }

    // docs/PLAN.md §3 "Machine photos": Vendon's picture_url_large, only these three machines have one.
    static readonly Dictionary<int, string> Photos = new()
    {
        [2] = "https://cloud.vendon.net/images/vending_pic/337324_654cc6cbaa811_large.jpg",
        [22] = "https://cloud.vendon.net/images/vending_pic/337325_65f2e6bfef3e5_large.jpg",
        [35] = "https://cloud.vendon.net/images/vending_pic/396122_6781202fc424f_large.jpg",
    };

    // docs/PLAN.md §3: 24 sites with their machines (number, label — "" when alone —, Vendon Cloud API id). #7 burgjoss is
    // not seeded. Google Maps: the Linktree short link for #5–#12, else (null) a search on the street address.
    static readonly (string Slug, string Name, string Street, string PostalCode, string City, decimal Lat, decimal Lng, string? MapsUrl, (int Number, string Label, int VendonId)[] Machines)[] Sites =
    [
        ("fulda", "SMOKE Fulda", "Niesiger Str. 69", "36039", "Fulda", 50.56904m, 9.66508m, null, [(38, "", 396121)]),
        ("weisskirchen", "SMOKE Weisskirchen", "Hoher Nickel 14", "63110", "Rodgau", 50.05631m, 8.88709m, null, [(22, "", 337325)]),
        ("langenselbold", "SMOKE Langenselbold", "Steinweg 1A", "63505", "Langenselbold", 50.17617m, 9.04094m, null,
            [(23, "Blau", 574652), (24, "Pink", 574645), (25, "Gelb", 574653), (26, "Grün", 574553)]),
        ("schluechtern", "SMOKE Schlüchtern", "Krämerstraße 14A", "36381", "Schlüchtern", 50.34755m, 9.52710m, null,
            [(28, "Pink", 574637), (29, "Gelb", 574555), (30, "Grün", 574648), (31, "Blau", 574659), (32, "Bunt", 578254)]),
        ("bad-orb", "SMOKE Bad Orb Jahnstraße", "Jahnstraße 33", "63619", "Bad Orb", 50.22030m, 9.35482m, "https://goo.gl/maps/xXyGLJiPCcnzB36h9", [(7, "", 574647)]),
        ("jossgrund", "SMOKE Jossgrund", "Burgstraße 15", "63637", "Jossgrund (Burgjoß)", 50.20363m, 9.48257m, "https://goo.gl/maps/xX4skQTj9qrPxpgu8",
            [(15, "Bunt", 574650), (16, "Grün", 520743)]),
        ("waechtersbach", "SMOKE Wächtersbach", "Poststraße 33", "63607", "Wächtersbach", 50.25546m, 9.29360m, "https://goo.gl/maps/r33J2pLgynRgCQ8K8",
            [(2, "Grün", 337324), (3, "Bunt", 574646)]),
        ("rothenbergen", "SMOKE Rothenbergen", "Alte Dorfstraße 2A", "63584", "Gründau", 50.19871m, 9.10919m, "https://maps.app.goo.gl/4w2qC9V7qHrYzuxk9", [(27, "", 574581)]),
        ("hesseldorf", "SMOKE Hesseldorf", "Brachttalstraße 18", "63607", "Wächtersbach", 50.27203m, 9.30658m, "https://goo.gl/maps/AxoLgpYdEnATwhj67", [(1, "", 574641)]),
        ("hellstein", "SMOKE Hellstein", "Sandwerkstraße 2", "63636", "Brachttal", 50.32064m, 9.29995m, "https://maps.app.goo.gl/z3jF2pLDndePZfL87", [(6, "", 574603)]),
        ("lauterbach", "SMOKE Lauterbach", "Marktplatz 7", "36341", "Lauterbach", 50.63638m, 9.39617m, "https://maps.app.goo.gl/9j1BeUM7qcCZ44b67",
            [(34, "Gelb", 574658), (35, "Pink", 396122), (36, "Grün", 574651), (37, "Blau", 574644)]),
        ("bad-orb-kanalstrasse", "SMOKE Bad Orb Kanalstraße", "Kanalstraße 37", "63619", "Bad Orb", 50.22502m, 9.34829m, null,
            [(9, "Blau", 574654), (10, "Pink", 574633), (11, "Grün", 574655)]),
        ("bad-orb-martinusstrasse", "SMOKE Bad Orb Martinusstraße", "Martinusstraße 14", "63619", "Bad Orb", 50.23148m, 9.34326m, null, [(8, "", 574649)]),
        ("bad-orb-frankfurter-strasse", "SMOKE Bad Orb Frankfurter Straße", "Frankfurter Straße 4", "63619", "Bad Orb", 50.22887m, 9.34495m, null, [(12, "", 576113)]),
        ("bad-orb-wuerzburger-strasse", "SMOKE Bad Orb Würzburger Straße", "Würzburger Straße 51", "63619", "Bad Orb", 50.22133m, 9.35580m, null, [(13, "", 577852)]),
        ("neuenschmidten", "SMOKE Neuenschmidten", "Birsteiner Straße 55", "63636", "Brachttal", 50.31426m, 9.29194m, null, [(5, "", 554489)]),
        ("spielberg", "SMOKE Spielberg", "Schulwaldstraße 2", "63636", "Brachttal", 50.30785m, 9.26896m, null, [(4, "", 542301)]),
        ("lettgenbrunn", "SMOKE Lettgenbrunn", "Hindenburgstraße 7", "63637", "Jossgrund", 50.17620m, 9.39456m, null,
            [(17, "Halfway House", 552712), (18, "Driving Range", 552711)]),
        ("mernes", "SMOKE Mernes", "Orber Weg 35", "63628", "Bad Soden-Salmünster", 50.23579m, 9.46929m, null, [(14, "", 549886)]),
        ("neuberg", "SMOKE Neuberg", "Siedlung 2A", "63543", "Neuberg", 50.19158m, 8.99060m, null, [(21, "", 396123)]),
        ("steinau", "SMOKE Steinau", "Leipziger Straße 85", "36396", "Steinau an der Straße", 50.31905m, 9.47210m, null, [(33, "", 574656)]),
        ("kempfenbrunn", "SMOKE Kempfenbrunn", "Würzburger Straße 26", "63639", "Flörsbachtal", 50.11118m, 9.44013m, null, [(19, "", 577262)]),
        ("alsfeld", "SMOKE Alsfeld", "Enggasse 7", "36304", "Alsfeld", 50.75151m, 9.27258m, null, [(39, "", 574657)]),
        ("lohr", "SMOKE Lohr", "Willi-Bleicher-Straße 1", "97816", "Lohr a. Main", 50.00629m, 9.57408m, null, [(20, "", 574613)]),
    ];
}

// docs/PLAN.md §4.2 "Rebuild": German backoffice. Global:DefaultUILanguage covers new users; the unattended install creates
// the admin in English, so this sets it once, right after the install — a language the admin picks later is kept.
public class GermanAdmin(IUserService users) : INotificationAsyncHandler<UnattendedInstallNotification>
{
    public async Task HandleAsync(UnattendedInstallNotification notification, CancellationToken cancellationToken)
    {
        if (await users.GetAsync(Constants.Security.SuperUserKey) is not { } admin) return;
        admin.Language = "de-DE";
        users.Save(admin);
    }
}

// docs/PLAN.md §5.6 (R-B7): the home page's sections as one Block List, `home.sections`. Each §5.1 flat home property moves,
// alias and editor unchanged, into the element type of its section; `active` (Anzeigen) is set explicitly, because the
// toggle's "default on" exists only in the backoffice editor — an absent value reads as false in the Delivery API.
//
// Upgrading an existing database without losing content. Startup order: BootUmbracoAsync runs uSync's import, which removes
// the flat property types from `home` and with them their values; only then does Mail.MigrateAsync run the migration plan.
// 1. HomeSnapshot, on uSync's own "import starting" notification — before any doc type changes — copies the flat values of
//    `home` (draft and published) into Umbraco's key-value table while `home` still has them. Durable, so a crash between
//    the import and step 2 loses nothing; written again on every import until the flat properties are gone.
// 2. HomeSectionsStep, a step in the migration plan, builds `sections` from that copy and deletes it.
// uSync carries the doc types only (the flat properties are already absent from home.config); no content passes through it.
public static class HomeSections
{
    public const string SnapshotKey = "SmokeMkk.HomeSections.FlatValues";

    // Block order on a fresh or migrated database = today's page order: Hero, Slider, Vorteile, Automaten-Typen, Standorte.
    static readonly (string Type, bool Toggle, string[] Aliases)[] Layout =
    [
        ("homeHeroSection", true, ["heroKicker", "heroLogoAlt"]),
        ("homeSliderSection", true, ["sliderLead", "sliderWords", "sliderTail", "heroLead", "heroCta"]),
        ("homeUspSection", true, ["uspTitle", "uspLead", "uspItems"]),
        ("homeMachinesSection", true, ["insideTitle", "insideLead", "machineSlides"]),
        ("homeLocationsSection", false, ["locationsTitle", "locationsKicker", "locationsLead"]),   // the store finder cannot be switched off
    ];

    public static readonly string[] ElementTypes = Layout.Select(s => s.Type).ToArray();
    public static readonly string[] FlatAliases = Layout.SelectMany(s => s.Aliases).ToArray();

    public record Snapshot(Dictionary<string, string?> Draft, Dictionary<string, string?> Published);

    public static Guid[] NewKeys() => Layout.Select(_ => Guid.NewGuid()).ToArray();

    // uSync has given `home` its `sections` property and created the five element types.
    public static bool Ready(IContentTypeService types) =>
        types.Get("home")?.PropertyTypeExists("sections") == true && ElementTypes.All(t => types.Get(t) is not null);

    // The Block List value in its stored format, from flat values keyed by §5.1 alias (empty ones are left out). The nested
    // slides go in as a JSON object, as the backoffice stores a block list inside a block.
    public static string Build(IContentTypeService types, IJsonSerializer json, IReadOnlyDictionary<string, string?> values, Guid[] keys)
    {
        var value = new BlockListValue(keys.Select(k => new BlockListLayoutItem(k)))
        {
            ContentData = Layout.Select((s, i) => new BlockItemData(keys[i], types.Get(s.Type)!.Key, s.Type)
            {
                Values = (s.Toggle ? [new BlockPropertyValue { Alias = "active", Value = true }] : new List<BlockPropertyValue>())
                    .Concat(s.Aliases.Where(a => !string.IsNullOrEmpty(values.GetValueOrDefault(a))).Select(a => new BlockPropertyValue
                    {
                        Alias = a,
                        Value = a == "machineSlides" ? JsonNode.Parse(values[a]!) : values[a],
                    }))
                    .ToList(),
            }).ToList(),
            Expose = keys.Select(k => new BlockItemVariation(k, null, null)).ToList(),
        };
        return json.Serialize(value);
    }

    // §5.6 (R-B29) the product-wish block: not part of Layout above, so `home-sections-1` keeps building exactly the five
    // R-B7 blocks; the seeder and `home-wish-section-1` append it after the last block.
    public const string WishType = "homeWishSection";

    public static bool WishReady(IContentTypeService types) => Ready(types) && types.Get(WishType) is not null;

    // The stored `sections` value with one wish block (active, the §6 heading, no lead) appended — or null when it already
    // holds a block of that type. The block is serialized like Build's, then its layout/contentData/expose entries are added
    // to the existing arrays, so every existing block (keys, values, settings) passes through untouched.
    public static string? AppendWish(IContentTypeService types, IJsonSerializer json, string? sections)
    {
        var typeKey = types.Get(WishType)!.Key;
        var key = Guid.NewGuid();
        var block = JsonNode.Parse(json.Serialize(new BlockListValue([new BlockListLayoutItem(key)])
        {
            ContentData =
            [
                new BlockItemData(key, typeKey, WishType)
                {
                    Values =
                    [
                        new BlockPropertyValue { Alias = "active", Value = true },
                        new BlockPropertyValue { Alias = "wishTitle", Value = "Was fehlt dir im Automaten?" },
                    ],
                },
            ],
            Expose = [new BlockItemVariation(key, null, null)],
        }))!.AsObject();
        if (string.IsNullOrWhiteSpace(sections)) return block.ToJsonString();

        var value = JsonNode.Parse(sections)!.AsObject();
        if (value["contentData"] is JsonArray existing
            && existing.Any(d => Guid.TryParse((string?)d?["contentTypeKey"], out var k) && k == typeKey)) return null;
        void Add(JsonObject target, JsonObject source, string name)
        {
            if (target[name] is not JsonArray list) target[name] = list = [];
            foreach (var item in source[name]!.AsArray()) list.Add(item!.DeepClone());
        }
        if (value["layout"] is not JsonObject layout) value["layout"] = layout = [];
        Add(layout, block["layout"]!.AsObject(), Constants.PropertyEditors.Aliases.BlockList);
        Add(value, block, "contentData");
        Add(value, block, "expose");
        return value.ToJsonString();
    }
}

// §5.6 (R-B29) "home-wish-section-1" in the SmokeMkk migration plan (Mail.MigrateAsync), once per database: appends the
// product-wish block when `home` has none. Published without pending edits → published (the live page gains the section);
// a pending draft or never published → saved only, so no editor's unpublished work goes live. Fresh install: no `home` yet,
// the seeder includes the block.
public class HomeWishSectionStep(IMigrationContext context, IContentService content, IContentTypeService types, IJsonSerializer json,
    ILogger<HomeWishSectionStep> log) : AsyncMigrationBase(context)
{
    const int SuperUser = -1;

    protected override Task MigrateAsync()
    {
        if (content.GetRootContent().FirstOrDefault(c => c.ContentType.Alias == "home") is not { } home)
        {
            log.LogInformation("Home wish section: no home node yet; the seeder creates it.");
            return Task.CompletedTask;
        }
        if (HomeSections.AppendWish(types, json, home.GetValue<string>("sections")) is not { } value)
        {
            log.LogInformation("Home wish section: home {Id} already has one; nothing added.", home.Id);
            return Task.CompletedTask;
        }
        var publish = home.Published && !home.Edited;
        home.SetValue("sections", value);
        content.Save(home, SuperUser);
        if (publish)
        {
            var result = content.Publish(home, ["*"], SuperUser);
            if (!result.Success) throw new InvalidOperationException($"Home wish section: publishing home failed: {result.Result}.");
        }
        RebuildCache = true;
        log.LogInformation("Home wish section: block appended to home {Id} (published: {Published}).", home.Id, publish);
        return Task.CompletedTask;
    }
}

// §5.17 (R-B33) "site-colors-1" in the SmokeMkk.SiteColors migration plan (Mail.MigrateAsync), once per database: writes
// the CI default into each empty colour field of `settings`, so the eye dropper shows the live colours (empty still means
// the default, so the site looks the same). Same publish rule as HomeWishSectionStep: published without pending edits →
// published; a pending draft or never published → saved only. Fresh install: no `settings` yet, the seeder writes them.
public class SiteColorsStep(IMigrationContext context, IContentService content, ILogger<SiteColorsStep> log) : AsyncMigrationBase(context)
{
    const int SuperUser = -1;

    protected override Task MigrateAsync()
    {
        if (content.GetRootContent().FirstOrDefault(c => c.ContentType.Alias == "settings") is not { } settings)
        {
            log.LogInformation("Site colours: no settings node yet; the seeder creates it.");
            return Task.CompletedTask;
        }
        var publish = settings.Published && !settings.Edited;
        var filled = 0;
        foreach (var (alias, _, hex) in SiteColors.Fields)
            if (string.IsNullOrWhiteSpace(settings.GetValue<string>(alias))) { settings.SetValue(alias, hex); filled++; }
        if (filled == 0)
        {
            log.LogInformation("Site colours: settings {Id} has all four colours; nothing written.", settings.Id);
            return Task.CompletedTask;
        }
        content.Save(settings, SuperUser);
        if (publish)
        {
            var result = content.Publish(settings, ["*"], SuperUser);
            if (!result.Success) throw new InvalidOperationException($"Site colours: publishing settings failed: {result.Result}.");
        }
        RebuildCache = true;
        log.LogInformation("Site colours: {Count} defaults written to settings {Id} (published: {Published}).", filled, settings.Id, publish);
        return Task.CompletedTask;
    }
}

// Step 1 above. Registered in Program.cs; does nothing once `home` has no flat properties, or before `home` exists.
public class HomeSnapshot(IContentService content, IContentTypeService types, IKeyValueService keyValues, ILogger<HomeSnapshot> log)
    : INotificationAsyncHandler<uSyncImportStartingNotification>
{
    public Task HandleAsync(uSyncImportStartingNotification notification, CancellationToken cancellationToken)
    {
        if (types.Get("home")?.PropertyTypeExists("heroKicker") != true) return Task.CompletedTask;
        if (content.GetRootContent().FirstOrDefault(c => c.ContentType.Alias == "home") is not { } home) return Task.CompletedTask;
        Dictionary<string, string?> Values(bool published) =>
            HomeSections.FlatAliases.ToDictionary(a => a, a => home.GetValue(a, published: published)?.ToString());
        keyValues.SetValue(HomeSections.SnapshotKey, JsonSerializer.Serialize(new HomeSections.Snapshot(Values(false), Values(true))));
        log.LogInformation("Home sections: flat values of home {Id} saved before the uSync import.", home.Id);
        return Task.CompletedTask;
    }
}

// Step 2 above: "home-sections-1" in the SmokeMkk migration plan (Mail.MigrateAsync), so it runs once per database.
// Fresh install: no `home` yet, nothing to do (the seeder creates `sections`). Existing `home`: `sections` from the saved
// values, with the publish state kept — published without pending edits → published; published with a pending draft → the
// published version gets the sections built from the published values, then the draft (every other property and the node
// name too) is put back on top, unpublished; never published → saved only.
public class HomeSectionsStep(IMigrationContext context, IContentService content, IContentTypeService types, IKeyValueService keyValues,
    IJsonSerializer json, ILogger<HomeSectionsStep> log) : AsyncMigrationBase(context)
{
    const int SuperUser = -1;

    protected override Task MigrateAsync()
    {
        if (content.GetRootContent().FirstOrDefault(c => c.ContentType.Alias == "home") is not { } home)
        {
            log.LogInformation("Home sections: no home node yet; the seeder creates the sections.");
            return Task.CompletedTask;
        }
        if (!string.IsNullOrWhiteSpace(home.GetValue<string>("sections")))
        {
            log.LogInformation("Home sections: home {Id} already has sections; nothing copied.", home.Id);
            return Task.CompletedTask;
        }
        var saved = keyValues.GetValue(HomeSections.SnapshotKey) is { Length: > 0 } s ? JsonSerializer.Deserialize<HomeSections.Snapshot>(s) : null;
        if (saved is null)
        {
            log.LogWarning("Home sections: no saved flat values for home {Id}; building the sections from the §6 seed texts.", home.Id);
            var seed = Seeder.HomeSeed(json, types.Get("machineSlide")!.Key);
            saved = new(seed, seed);
        }

        var keys = HomeSections.NewKeys();   // the same block keys in the published version and the draft
        var wasPublished = home.Published;
        var hadDraft = home.Published && home.Edited;
        if (hadDraft)
        {
            var draft = home.Properties.ToDictionary(p => p.Alias, p => p.GetValue());
            var draftName = home.Name;
            foreach (var p in home.Properties) p.SetValue(p.GetValue(published: true));
            home.Name = home.PublishName;
            home.SetValue("sections", HomeSections.Build(types, json, saved.Published, keys));
            Publish(home);
            foreach (var (alias, value) in draft) home.SetValue(alias, value);
            home.Name = draftName;
            home.SetValue("sections", HomeSections.Build(types, json, saved.Draft, keys));
            content.Save(home, SuperUser);
        }
        else
        {
            home.SetValue("sections", HomeSections.Build(types, json, saved.Draft, keys));
            if (wasPublished) Publish(home); else content.Save(home, SuperUser);
        }
        Delete.FromTable(Constants.DatabaseSchema.Tables.KeyValue).Row(new { key = HomeSections.SnapshotKey }).Do();
        RebuildCache = true;   // the published cache picks up the new version even if the migration scope held back notifications
        log.LogInformation("Home sections: 5 sections built on home {Id} (published: {Published}, pending draft kept: {Draft}).",
            home.Id, wasPublished, hadDraft);
        return Task.CompletedTask;
    }

    void Publish(IContent home)
    {
        content.Save(home, SuperUser);
        var result = content.Publish(home, ["*"], SuperUser);
        if (!result.Success) throw new InvalidOperationException($"Home sections: publishing home failed: {result.Result}.");
    }
}
