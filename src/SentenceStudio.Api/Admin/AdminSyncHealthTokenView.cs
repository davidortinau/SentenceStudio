namespace SentenceStudio.Api.Admin;

/// <summary>
/// What the sync health answers become for an agent token: only values of an allowed shape
/// (<see cref="AdminDiagnosticsPatterns"/>), the rest counted, and no name or email.
/// </summary>
/// <remarks>
/// A device id, a row id and a change kind come from a client. An admin reading the page sees
/// them as stored; an agent with a shell must not be handed text a learner chose.
/// </remarks>
internal static class AdminSyncHealthTokenView
{
    public static AdminSyncHealthApp For(AdminSyncHealthApp app)
    {
        var nonConforming = 0;

        var (version, commit) = AdminDiagnosticsReader.SplitVersion(app.ApiVersion);
        var apiVersion = app.ApiVersion;
        if (version is null || (apiVersion.Contains('+') && commit is null))
        {
            nonConforming++;
            apiVersion = "unknown";
        }

        var latest = app.LatestMigration;
        if (latest is not null && !AdminDiagnosticsPatterns.IsMigrationId(latest))
        {
            nonConforming++;
            latest = null;
        }

        return app with { ApiVersion = apiVersion, LatestMigration = latest, NonConformingValues = nonConforming };
    }

    public static AdminSyncHealthLearner For(AdminSyncHealthLearner learner)
    {
        var nonConforming = 0;

        bool Keep(bool conforms)
        {
            if (!conforms)
            {
                nonConforming++;
            }

            return conforms;
        }

        var profileId = learner.Learner.ProfileId;
        if (!Keep(AdminDiagnosticsPatterns.IsClientId(profileId)))
        {
            profileId = "unknown";
        }

        return learner with
        {
            Learner = new AdminLearnerSummary(profileId, null, null),
            Tables = [.. learner.Tables.Where(t =>
                Keep(AdminDiagnosticsPatterns.IsName(t.Table)
                     && AdminDiagnosticsPatterns.IsName(t.Status)
                     && (t.NewestChangeField is null || AdminDiagnosticsPatterns.IsName(t.NewestChangeField))))],
            Devices = [.. learner.Devices.Where(d => Keep(AdminDiagnosticsPatterns.IsClientId(d.DeviceId)))],
            RecentChanges = [.. learner.RecentChanges.Where(c =>
                Keep(AdminDiagnosticsPatterns.IsName(c.Table) && AdminDiagnosticsPatterns.IsClientId(c.RowId)))],
            RecentPushes = [.. learner.RecentPushes.Where(p =>
                Keep(AdminDiagnosticsPatterns.IsClientId(p.DeviceId) && AdminDiagnosticsPatterns.IsKind(p.Kind)))],
            NotRecorded = [.. learner.NotRecorded.Where(code => Keep(AdminDiagnosticsPatterns.IsName(code)))],
            NonConformingValues = nonConforming
        };
    }
}
