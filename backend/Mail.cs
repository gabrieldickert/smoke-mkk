using System.Globalization;
using System.Net.Mail;
using Microsoft.Extensions.Options;
using NPoco;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Configuration.Models;
using Umbraco.Cms.Core.Mail;
using Umbraco.Cms.Core.Migrations;
using Umbraco.Cms.Core.Models.Email;
using Umbraco.Cms.Core.Scoping;
using Umbraco.Cms.Core.Services;
using Umbraco.Cms.Infrastructure.Migrations;
using Umbraco.Cms.Infrastructure.Migrations.Upgrade;
using Umbraco.Cms.Infrastructure.Persistence.DatabaseAnnotations;
using IScopeProvider = Umbraco.Cms.Infrastructure.Scoping.IScopeProvider;

namespace SmokeMkk.Cms;

// docs/PLAN.md §5.4 "Mail" (Pflichtenheft K5–K7, K10, 5.3 OutboundMail): the form routes write rows here before they answer;
// MailSender delivers them through Umbraco's own IEmailSender (Umbraco:CMS:Global:Smtp, mapped from env in Program.cs).
// Kind: notification | confirmation · FormKind: partner | wholesale | contact | application · Status: Pending | Sent | Failed.
// Times are UTC. After Sent, To / ReplyTo / Subject / Body are emptied (K10); rows older than 30 days are deleted.
[TableName(Table)]
[PrimaryKey("Id", AutoIncrement = true)]
[ExplicitColumns]
public class OutboundMailRow
{
    public const string Table = "OutboundMail";

    [Column("Id")] [PrimaryKeyColumn(AutoIncrement = true)] public int Id { get; set; }
    [Column("Kind")] [Length(20)] public string Kind { get; set; } = "";
    [Column("FormKind")] [Length(20)] public string FormKind { get; set; } = "";
    [Column("To")] [Length(254)] public string To { get; set; } = "";
    [Column("ReplyTo")] [Length(254)] [NullSetting(NullSetting = NullSettings.Null)] public string? ReplyTo { get; set; }
    [Column("Subject")] [Length(200)] public string Subject { get; set; } = "";
    [Column("Body")] [SpecialDbType(SpecialDbTypes.NVARCHARMAX)] public string Body { get; set; } = "";
    [Column("Attempts")] public int Attempts { get; set; }
    [Column("NextAttemptAt")] public DateTime NextAttemptAt { get; set; }
    [Column("Status")] [Length(10)] public string Status { get; set; } = "Pending";
    [Column("LastError")] [Length(500)] [NullSetting(NullSetting = NullSettings.Null)] public string? LastError { get; set; }
    [Column("CreatedAt")] public DateTime CreatedAt { get; set; }
    [Column("SentAt")] [NullSetting(NullSetting = NullSettings.Null)] public DateTime? SentAt { get; set; }
}

// Umbraco migration plan (PM decision §5.4: own table, NPoco DTO, no EF). The executed state is kept in Umbraco's key-value
// table, so this runs once per database; a later column change is a second `To<…>` step, never an edit of this one.
public class CreateOutboundMail(IMigrationContext context) : AsyncMigrationBase(context)
{
    protected override Task MigrateAsync()
    {
        if (!TableExists(OutboundMailRow.Table)) Create.Table<OutboundMailRow>().Do();
        return Task.CompletedTask;
    }
}

// The queue as the routes see it: one scope = one transaction for the notification and its K7 confirmation.
class MailQueue(IScopeProvider scopes)
{
    public void Enqueue(IReadOnlyList<OutboundMailRow> rows)
    {
        using var scope = scopes.CreateScope();
        foreach (var row in rows) scope.Database.Insert(row);
        scope.Complete();
    }

    // R-B35: K7 confirmations queued since `since` (rows stay 30 days, so a 24 h count is exact across restarts).
    public int ConfirmationsSince(DateTime since)
    {
        using var scope = scopes.CreateScope(autoComplete: true);
        return scope.Database.ExecuteScalar<int>($"SELECT COUNT(*) FROM [{OutboundMailRow.Table}] WHERE [Kind] = @0 AND [CreatedAt] > @1",
            "confirmation", since);
    }

    // §5.4 /health/mail: healthy = no Failed row younger than 7 days.
    public bool Healthy()
    {
        using var scope = scopes.CreateScope(autoComplete: true);
        return scope.Database.ExecuteScalar<int>($"SELECT COUNT(*) FROM [{OutboundMailRow.Table}] WHERE [Status] = @0 AND [CreatedAt] > @1",
            "Failed", DateTime.UtcNow.AddDays(-7)) == 0;
    }
}

// Hosted sender: every 10 s, the due Pending rows in id order, one at a time. A send that throws keeps the row Pending with the
// next attempt per Mail.NextAttempt, or marks it Failed after 48 h. Logs carry ids, kinds and exception types only — never an
// address, a subject or a body (CLAUDE.md §5.2); LastError (type + message, ≤ 500 chars) stays in the table for the operator.
// ponytail: a crash between a successful send and the status update sends that one mail again on the next start (at-least-once);
// fine for a contact form. Single replica only — a second instance would need row locking (UPDLOCK/READPAST) here.
class MailSender(IScopeProvider scopes, IEmailSender email, IOptionsMonitor<GlobalSettings> global, ILogger<MailSender> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        try
        {
            do
            {
                try { await PassAsync(stoppingToken); }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogWarning("Mail pass failed: {Error}.", e.GetType().Name); }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    async Task PassAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        List<OutboundMailRow> due;
        using (var scope = scopes.CreateScope())
        {
            scope.Database.Execute($"DELETE FROM [{OutboundMailRow.Table}] WHERE [CreatedAt] < @0", now.AddDays(-30));
            due = scope.Database.Fetch<OutboundMailRow>(
                $"SELECT TOP 20 * FROM [{OutboundMailRow.Table}] WHERE [Status] = @0 AND [NextAttemptAt] <= @1 ORDER BY [Id]", "Pending", now);
            scope.Complete();
        }
        foreach (var row in due)
        {
            ct.ThrowIfCancellationRequested();
            row.Attempts++;
            try
            {
                var message = new EmailMessage(global.CurrentValue.Smtp?.From, [row.To], null, null,
                    string.IsNullOrEmpty(row.ReplyTo) ? null : [row.ReplyTo], row.Subject, row.Body, false, null);
                await email.SendAsync(message, "SmokeMkk.Form", false, null);
                row.Status = "Sent";
                row.SentAt = DateTime.UtcNow;
                row.To = row.Subject = row.Body = "";
                row.ReplyTo = row.LastError = null;
                log.LogInformation("Mail {Id} ({Kind}, {FormKind}) sent, attempt {Attempts}.", row.Id, row.Kind, row.FormKind, row.Attempts);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                var error = $"{e.GetType().Name}: {e.Message}";
                row.LastError = error.Length > 500 ? error[..500] : error;
                var next = Mail.NextAttempt(row.CreatedAt, row.Attempts, DateTime.UtcNow);
                if (next is { } at) row.NextAttemptAt = at; else row.Status = "Failed";
                log.LogWarning("Mail {Id} ({Kind}, {FormKind}) attempt {Attempts} failed: {Error}; {Outcome}.", row.Id, row.Kind, row.FormKind,
                    row.Attempts, e.GetType().Name, next is null ? "marked Failed" : "retry scheduled");
            }
            using var update = scopes.CreateScope();
            update.Database.Update(row);
            update.Complete();
        }
    }
}

static class Mail
{
    public const string DefaultFrom = "website@smokemkk.de";

    // Runs the plan after Umbraco's boot (Program.cs) — i.e. after uSync's startup import —, before the seeder and before the
    // sender starts. The plan name predates R-B7; the executed state is stored under it, so it stays.
    // §5.6 (R-B29) "home-wish-section-1" follows it: appends the product-wish block (HomeWishSectionStep in Seeder.cs).
    // §5.6 (R-B7) "home-sections-1": builds home.sections from the values saved before the import (HomeSections in Seeder.cs).
    // Added only once uSync has created `sections` and the element types, so a failed import is a Warning and the next start
    // retries (like the seeder) instead of marking the step done; once done, it always stays in the plan.
    public static async Task MigrateAsync(IServiceProvider services)
    {
        if (services.GetRequiredService<IRuntimeState>().Level != RuntimeLevel.Run) return;
        var keyValues = services.GetRequiredService<IKeyValueService>();
        var plan = new MigrationPlan("SmokeMkk.OutboundMail");
        plan.From(string.Empty).To<CreateOutboundMail>("outbound-mail-1");
        var upgrader = new Upgrader(plan);
        var state = keyValues.GetValue(upgrader.StateValueKey);
        var types = services.GetRequiredService<IContentTypeService>();
        if (state is "home-sections-1" or "home-wish-section-1" || HomeSections.Ready(types))
        {
            plan.To<HomeSectionsStep>("home-sections-1");
            // §5.6 (R-B29): same postpone rule, once uSync has created homeWishSection.
            if (state == "home-wish-section-1" || HomeSections.WishReady(types))
                plan.To<HomeWishSectionStep>("home-wish-section-1");
            else
                services.GetRequiredService<ILoggerFactory>().CreateLogger("SmokeMkk.Cms.HomeSections")
                    .LogWarning("Home wish section step postponed: homeWishSection missing; is the uSync import done?");
        }
        else
            services.GetRequiredService<ILoggerFactory>().CreateLogger("SmokeMkk.Cms.HomeSections")
                .LogWarning("Home sections step postponed: home.sections or its element types missing; is the uSync import done?");
        await upgrader.ExecuteAsync(services.GetRequiredService<IMigrationPlanExecutor>(),
            services.GetRequiredService<ICoreScopeProvider>(), keyValues);

        // §5.17 NF11 (R-B26): the SyncRun table, its own plan (independent of the conditional home step above).
        var syncRun = new MigrationPlan("SmokeMkk.SyncRun");
        syncRun.From(string.Empty).To<CreateSyncRun>("sync-run-1");
        await new Upgrader(syncRun).ExecuteAsync(services.GetRequiredService<IMigrationPlanExecutor>(),
            services.GetRequiredService<ICoreScopeProvider>(), keyValues);

        // §5.17 B12 (R-B27): the ProductWishVote table, its own plan.
        var votes = new MigrationPlan("SmokeMkk.ProductWishVote");
        votes.From(string.Empty).To<CreateProductWishVote>("product-wish-vote-1");
        await new Upgrader(votes).ExecuteAsync(services.GetRequiredService<IMigrationPlanExecutor>(),
            services.GetRequiredService<ICoreScopeProvider>(), keyValues);

        // §5.17 (R-B33): the CI colours prefilled in `settings` (SiteColorsStep in Seeder.cs), its own plan. Postponed like the
        // home steps until uSync has created the colour properties, so a failed import retries on the next start.
        if (types.Get("settings")?.PropertyTypeExists(SiteColors.Fields[0].Alias) == true)
        {
            var colors = new MigrationPlan("SmokeMkk.SiteColors");
            colors.From(string.Empty).To<SiteColorsStep>("site-colors-1");
            await new Upgrader(colors).ExecuteAsync(services.GetRequiredService<IMigrationPlanExecutor>(),
                services.GetRequiredService<ICoreScopeProvider>(), keyValues);
        }
        else
            services.GetRequiredService<ILoggerFactory>().CreateLogger("SmokeMkk.Cms.SiteColors")
                .LogWarning("Site colours step postponed: settings colour properties missing; is the uSync import done?");
    }

    // §5.4: every control character (CR, LF, tab and the rest) and the Unicode line/paragraph separators become a space, so a
    // subject can never start a second header line; then cut to 150 chars without splitting a surrogate pair.
    public static string Subject(string s)
    {
        var one = string.Concat(s.Select(c => char.IsControl(c) || char.GetUnicodeCategory(c) is UnicodeCategory.LineSeparator
            or UnicodeCategory.ParagraphSeparator ? ' ' : c));
        if (one.Length <= 150) return one;
        return one[..(char.IsHighSurrogate(one[149]) ? 149 : 150)];
    }

    // §5.4 Reply-To / confirmation address: MailAddress parses it to exactly the input (no display name, no comments), no
    // whitespace or control characters (so no CR/LF), ≤ 254 chars, and a dot in the domain (a dotless host would fail for 48 h).
    public static bool ValidAddress(string s) =>
        s.Length is > 0 and <= 254 && !s.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
        && MailAddress.TryCreate(s, out var a) && a.Address == s && a.Host.Contains('.');

    // §5.4 retry schedule: after the 1st, 2nd, 3rd, 4th failed attempt wait 1, 5, 15, 60 minutes, then hourly; an attempt that
    // would fall later than 48 h after CreatedAt is not made — null = Failed.
    public static DateTime? NextAttempt(DateTime createdAt, int attempts, DateTime now)
    {
        var next = now.AddMinutes(attempts switch { 1 => 1, 2 => 5, 3 => 15, _ => 60 });
        return next > createdAt.AddHours(48) ? null : next;
    }

    // Startup self-check (the one runnable check, like Vendon.CheckAvailability; no test project, §10): header injection through
    // the subject stays one line, the address check refuses CR/LF and display names, and the retry schedule matches §5.4.
    public static void Check()
    {
        void Expect(bool ok, string what) { if (!ok) throw new InvalidOperationException($"Mail self-check failed: {what}."); }
        var injected = Subject("Kontakt: Allgemeine Frage – Max\r\nBcc: x@y\n\tz");
        Expect(injected == "Kontakt: Allgemeine Frage – Max  Bcc: x@y  z", "subject keeps CR/LF/tab");
        Expect(Subject(new string('a', 200)).Length == 150, "subject not cut to 150");
        Expect(!ValidAddress("max@example.de\r\nBcc: x@y.de") && !ValidAddress("Max <max@example.de>") && !ValidAddress("max@localhost")
            && ValidAddress("max.muster@example.de"), "address check");
        var c = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        int[] minutes = [1, 5, 15, 60, 60, 60];
        for (var i = 0; i < minutes.Length; i++)
            Expect(NextAttempt(c, i + 1, c) == c.AddMinutes(minutes[i]), $"retry after attempt {i + 1}");
        Expect(NextAttempt(c, 20, c.AddHours(46)) == c.AddHours(47), "hourly retry before 48 h");
        Expect(NextAttempt(c, 50, c.AddHours(47.5)) is null, "Failed after 48 h");
    }
}
