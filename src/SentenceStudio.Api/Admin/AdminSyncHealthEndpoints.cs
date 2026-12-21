using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SentenceStudio.Data;

namespace SentenceStudio.Api.Admin;

/// <summary>
/// Sync and data health, read-only: what the server holds for a learner, which devices pushed for
/// it and what the device sync recorded, and what is deployed. Counts, timestamps, ids and change
/// kinds; no row's content is read.
/// </summary>
/// <remarks>
/// <para>
/// These routes do not ask for the password again: they return numbers and no content. Each is
/// audited; a per-learner read names the learner as its target.
/// </para>
/// <para>
/// A <c>diagnostics</c> token may read <c>app</c>, <c>schema</c> and <c>tables</c>, and nothing
/// else here. What a token is given passes <see cref="AdminSyncHealthTokenView"/> or is built from
/// <see cref="AdminDiagnosticsPatterns"/> alone, so no client-chosen text reaches it. The learner
/// routes return it as well for a token, so opening one is its <c>AllowAdminToken</c> line.
/// </para>
/// </remarks>
internal static class AdminSyncHealthEndpoints
{
    private const string Prefix = "/sync-health";
    private const int DefaultLearnerPageSize = 50;
    private const int MaxLearnerPageSize = 200;
    private const int MaxSearchLength = 100;
    private const int MaxIdLength = 64;

    /// <summary>The longest a diagnostics report may take, all its statements together.</summary>
    internal static readonly TimeSpan ReportDeadline = TimeSpan.FromSeconds(15);

    /// <summary>The environment variable Container Apps sets to the revision's name.</summary>
    internal const string RevisionVariable = "CONTAINER_APP_REVISION";

    public static RouteGroupBuilder MapAdminSyncHealthEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet($"{Prefix}/app", GetAppAsync)
            .WithName("GetAdminSyncHealthApp")
            .WithAdminAction(AdminActions.SyncHealthAppRead)
            .AllowAdminToken(AdminTokenPermissions.Diagnostics);

        group.MapGet($"{Prefix}/schema", GetSchemaAsync)
            .WithName("GetAdminSyncHealthSchema")
            .WithAdminAction(AdminActions.SyncHealthSchemaRead)
            .AllowAdminToken(AdminTokenPermissions.Diagnostics);

        group.MapGet($"{Prefix}/tables", GetTablesAsync)
            .WithName("GetAdminSyncHealthTables")
            .WithAdminAction(AdminActions.SyncHealthTablesRead)
            .AllowAdminToken(AdminTokenPermissions.Diagnostics);

        group.MapGet($"{Prefix}/learners", ListLearnersAsync)
            .WithName("ListAdminSyncHealthLearners")
            .WithAdminAction(AdminActions.SyncHealthLearnersRead);

        // A search is a learner's name or email. It is posted in the body, because a host logs
        // the URL of every request it starts, query string included.
        group.MapPost($"{Prefix}/learners/search", SearchLearnersAsync)
            .WithName("SearchAdminSyncHealthLearners")
            .WithAdminAction(AdminActions.SyncHealthLearnersSearch);

        group.MapGet($"{Prefix}/learners/{{learnerId}}", GetLearnerAsync)
            .WithName("GetAdminSyncHealthLearner")
            .WithAdminAction(AdminActions.SyncHealthLearnerRead, AdminTargetKinds.Learner, "learnerId");

        return group;
    }

    private static async Task<IResult> GetAppAsync(
        HttpContext http, [FromServices] ApplicationDbContext db, CancellationToken cancellationToken)
    {
        var applied = (await db.Database.GetAppliedMigrationsAsync(cancellationToken)).ToList();
        var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).Count();

        var records = await AdminSyncRecordsReader.ReadAppAsync(db, cancellationToken);
        var app = new AdminSyncHealthApp(
            AdminSyncHealthReader.ApiVersion(),
            applied.Count == 0 ? null : applied[^1],
            applied.Count,
            pending,
            records.DevicesSeen,
            records.LearnersSyncing,
            records.LastPushUtc);
        return Results.Ok(IsToken(http) ? AdminSyncHealthTokenView.For(app) : app);
    }

    private static Task<IResult> GetSchemaAsync(
        HttpContext http,
        [FromServices] AdminDiagnosticsDataSource source,
        [FromServices] IConfiguration configuration,
        CancellationToken cancellationToken) =>
        WithDeadlineAsync(http, async deadline =>
        {
            await using var connection = await source.OpenConnectionAsync(deadline);
            var raw = await AdminDiagnosticsReader.ReadSchemaAsync(connection, deadline);
            return Results.Ok(AdminDiagnosticsReader.BuildSchema(
                raw,
                AdminDiagnosticsReader.InformationalVersion(),
                configuration[RevisionVariable],
                AdminDiagnosticsReader.KnownMigrations));
        }, cancellationToken);

    private static Task<IResult> GetTablesAsync(
        HttpContext http,
        [FromServices] AdminDiagnosticsDataSource source,
        CancellationToken cancellationToken) =>
        WithDeadlineAsync(http, async deadline =>
        {
            await using var connection = await source.OpenConnectionAsync(deadline);
            var raw = await AdminDiagnosticsReader.ReadTableCountsAsync(connection, deadline);
            return Results.Ok(AdminDiagnosticsReader.BuildTableCounts(raw));
        }, cancellationToken);

    /// <summary>
    /// Runs a report under <see cref="ReportDeadline"/>. A report that runs out of time, or whose
    /// statement or lock wait the server stopped, is answered 503 <c>timed_out</c>; a caller that
    /// left is the audit's own cancellation.
    /// </summary>
    private static async Task<IResult> WithDeadlineAsync(
        HttpContext http, Func<CancellationToken, Task<IResult>> report, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(ReportDeadline);
        try
        {
            return await report(deadline.Token);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && IsTimeout(ex, deadline.Token))
        {
            http.RequestServices.GetRequiredService<ILoggerFactory>()
                .CreateLogger("SentenceStudio.Api.Admin.Diagnostics")
                .LogWarning(ex, "A diagnostics report ran out of time");
            return AdminRefusal.Create(http, StatusCodes.Status503ServiceUnavailable, AdminFailureCodes.TimedOut,
                "The report took too long and was stopped. Try again later.");
        }
    }

    // 57014: a statement cancelled (statement_timeout, or the deadline's cancel); 55P03: a lock not granted in time.
    private static bool IsTimeout(Exception ex, CancellationToken deadline) =>
        (ex is OperationCanceledException && deadline.IsCancellationRequested)
        || ex is PostgresException { SqlState: PostgresErrorCodes.QueryCanceled or PostgresErrorCodes.LockNotAvailable }
        || ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.QueryCanceled or PostgresErrorCodes.LockNotAvailable };

    private static bool IsToken(HttpContext http) => http.GetAdminActor().Kind == AdminActorKind.AgentToken;

    private static Task<IResult> ListLearnersAsync(
        HttpContext http,
        [FromServices] ApplicationDbContext db,
        CancellationToken cancellationToken,
        [FromQuery] string? after = null,
        [FromQuery] string? take = null) =>
        LearnersAsync(http, db, after, take, q: null, cancellationToken);

    private static async Task<IResult> SearchLearnersAsync(
        HttpContext http,
        [FromServices] ApplicationDbContext db,
        CancellationToken cancellationToken,
        [FromQuery] string? after = null,
        [FromQuery] string? take = null)
    {
        // Read here rather than bound by the framework, for the same reason the query values
        // are: a body that is not the expected JSON is this route's own 400 in every environment.
        AdminLearnerSearchRequest? request = null;
        try
        {
            request = await http.Request.ReadFromJsonAsync<AdminLearnerSearchRequest>(cancellationToken);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or BadHttpRequestException)
        {
            // Not JSON, not an object with a text q, or not sent as JSON at all.
        }

        if (request is null)
        {
            return AdminRefusal.Create(http, StatusCodes.Status400BadRequest,
                AdminFailureCodes.InvalidRequest, "The body must be JSON: {\"q\": \"text\"}.");
        }

        return await LearnersAsync(http, db, after, take, request.Q, cancellationToken);
    }

    private static async Task<IResult> LearnersAsync(
        HttpContext http, ApplicationDbContext db, string? after, string? take, string? q,
        CancellationToken cancellationToken)
    {
        // Bound as text and parsed here, so a malformed value is this route's own 400 in every
        // environment rather than the framework's binding failure.
        var pageSize = DefaultLearnerPageSize;
        if ((take is not null && (!int.TryParse(take, NumberStyles.None, CultureInfo.InvariantCulture, out pageSize)
                                  || pageSize < 1 || pageSize > MaxLearnerPageSize))
            || (after is not null && (after.Length == 0 || after.Length > MaxIdLength))
            || (q is not null && q.Length > MaxSearchLength))
        {
            return AdminRefusal.Create(http, StatusCodes.Status400BadRequest,
                AdminFailureCodes.InvalidRequest,
                $"take must be 1 to {MaxLearnerPageSize}; after must be a profile id; q is at most {MaxSearchLength} characters.");
        }

        var profiles = db.UserProfiles.AsNoTracking().AsQueryable();
        if (after is not null)
        {
            profiles = profiles.Where(p => p.Id.CompareTo(after) > 0);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var needle = q.Trim().ToLowerInvariant();
            profiles = profiles.Where(p =>
                (p.Email != null && p.Email.ToLower().Contains(needle))
                || (p.Name != null && p.Name.ToLower().Contains(needle))
                || db.Users.Any(u => u.UserProfileId == p.Id && u.Email != null && u.Email.ToLower().Contains(needle)));
        }

        // One more than asked for, to know whether a later page exists.
        var page = await profiles
            .OrderBy(p => p.Id)
            .Take(pageSize + 1)
            .Select(p => new { p.Id, p.Name, p.Email })
            .ToListAsync(cancellationToken);

        var hasMore = page.Count > pageSize;
        if (hasMore)
        {
            page.RemoveAt(page.Count - 1);
        }

        var ids = page.Select(p => p.Id).ToList();
        var accounts = ids.Count == 0
            ? []
            : await db.Users.AsNoTracking()
                .Where(u => u.UserProfileId != null && ids.Contains(u.UserProfileId))
                .Select(u => new { u.UserProfileId, u.Email, u.DisplayName })
                .ToListAsync(cancellationToken);

        var items = page
            .Select(p =>
            {
                var account = accounts.FirstOrDefault(a => a.UserProfileId == p.Id);
                return new AdminLearnerSummary(p.Id, account?.DisplayName ?? p.Name, account?.Email ?? p.Email);
            })
            .ToList();

        return Results.Ok(new AdminLearnerPage(items, hasMore ? items[^1].ProfileId : null));
    }

    private static async Task<IResult> GetLearnerAsync(
        string learnerId,
        HttpContext http,
        [FromServices] ApplicationDbContext db,
        CancellationToken cancellationToken)
    {
        // An unknown learner is the same answer as an unknown route. A token names a learner by
        // a canonical id only.
        var token = IsToken(http);
        if (learnerId.Length > MaxIdLength || (token && !AdminDiagnosticsPatterns.IsGuid(learnerId)))
        {
            return Results.NotFound();
        }

        var profile = await db.UserProfiles.AsNoTracking()
            .Where(p => p.Id == learnerId)
            .Select(p => new { p.Id, p.Name, p.Email })
            .SingleOrDefaultAsync(cancellationToken);
        if (profile is null)
        {
            return Results.NotFound();
        }

        var account = await db.Users.AsNoTracking()
            .Where(u => u.UserProfileId == learnerId)
            .Select(u => new { u.Email, u.DisplayName })
            .FirstOrDefaultAsync(cancellationToken);
        var learner = new AdminLearnerSummary(
            profile.Id, account?.DisplayName ?? profile.Name, account?.Email ?? profile.Email);

        var tables = await AdminSyncHealthReader.ReadTablesAsync(db, learnerId, cancellationToken);
        DateTime? newest = tables.Where(t => t.NewestChangeUtc is not null).Select(t => t.NewestChangeUtc).Max();

        var records = await AdminSyncRecordsReader.ReadLearnerAsync(db, learnerId, cancellationToken);
        var health = new AdminSyncHealthLearner(
            learner,
            tables,
            newest,
            records.Devices,
            records.ChangeCounter,
            records.RecentChanges,
            records.RecentPushes,
            [AdminSyncNotRecorded.LastPullTime, AdminSyncNotRecorded.RefusedRows]);
        return Results.Ok(token ? AdminSyncHealthTokenView.For(health) : health);
    }
}
