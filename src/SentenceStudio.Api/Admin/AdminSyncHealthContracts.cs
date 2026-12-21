namespace SentenceStudio.Api.Admin;

/// <summary>A learner as the admin pages name one: profile id, display name and email. Nothing else.</summary>
public sealed record AdminLearnerSummary(string ProfileId, string? DisplayName, string? Email);

/// <summary>One page of learners, ordered by profile id.</summary>
/// <param name="NextAfter">Pass as <c>after</c> to read the next page; null at the end.</param>
public sealed record AdminLearnerPage(IReadOnlyList<AdminLearnerSummary> Items, string? NextAfter);

/// <summary>Codes for <see cref="AdminSyncTableHealth.Status"/>. Fixed strings, never enum names.</summary>
public static class AdminSyncTableStatus
{
    /// <summary>The table's rows name their owner (or take it from a parent row) and were counted.</summary>
    public const string Counted = "counted";

    /// <summary>The table syncs but its rows carry no owner, so no learner's share can be counted.</summary>
    public const string NoOwner = "no_owner";
}

/// <summary>Codes for what the server does not record. The page says "not recorded" for each.</summary>
public static class AdminSyncNotRecorded
{
    /// <summary>A pull names no device and leaves no record, so a device's last pull is not known.</summary>
    public const string LastPullTime = "last_pull_time";

    /// <summary>A refused change is answered to the device and logged; nothing is stored.</summary>
    public const string RefusedRows = "refused_rows";
}

/// <summary>One synced table, for one learner.</summary>
/// <param name="Table">The table's name in the sync registration.</param>
/// <param name="Status">A code from <see cref="AdminSyncTableStatus"/>.</param>
/// <param name="RowCount">Rows the learner owns on the server; null when <paramref name="Status"/> is <c>no_owner</c>.</param>
/// <param name="NewestChangeField">The table's own last-changed column the newest value is read from; null when it has none.</param>
/// <param name="NewestChangeUtc">
/// The newest value of that column over the learner's rows, as stored. Null when the learner has no
/// rows or the table has no such column.
/// </param>
public sealed record AdminSyncTableHealth(
    string Table,
    string Status,
    long? RowCount,
    string? NewestChangeField,
    DateTime? NewestChangeUtc);

/// <summary>A device that has pushed changes for this learner (the device sync's "SyncAppliedChange").</summary>
/// <param name="DeviceId">The ID the app made for its install (a random id, not an account or device name).</param>
/// <param name="FirstPushUtc">When the server applied the first change it still records from this device.</param>
/// <param name="LastPushUtc">When the server applied this device's latest change.</param>
/// <param name="ChangesApplied">Changes from this device the server applied (refused ones are not kept).</param>
public sealed record AdminSyncDevice(
    string DeviceId,
    DateTime FirstPushUtc,
    DateTime LastPushUtc,
    long ChangesApplied);

/// <summary>One entry of the learner's change log ("SyncChange"): the latest change to a row, which devices pull.</summary>
/// <param name="Version">The learner's change number; pulls ask for the changes after a number.</param>
/// <param name="Deleted">The row was removed (devices pull it as gone).</param>
public sealed record AdminSyncRecentChange(string Table, string RowId, long Version, bool Deleted);

/// <summary>A change a device pushed and the server applied: its kind (a sync change kind), never its data.</summary>
public sealed record AdminSyncRecentPush(string DeviceId, string Kind, DateTime AppliedAtUtc);

/// <summary>Everything the sync health page shows for one learner.</summary>
/// <param name="NewestChangeUtc">The newest of the tables' newest changes.</param>
/// <param name="Devices">Devices that pushed for this learner, latest push first, at most 50.</param>
/// <param name="ServerChangeVersion">The learner's change counter ("SyncOwnerVersion"); null before any change.</param>
/// <param name="RecentChanges">The learner's latest change log entries, newest first, at most 50.</param>
/// <param name="RecentPushes">The latest applied pushed changes, newest first, at most 50.</param>
/// <param name="NotRecorded">Codes from <see cref="AdminSyncNotRecorded"/>: what the server keeps no record of.</param>
/// <param name="NonConformingValues">
/// For a token only: values left out because they did not have an allowed shape
/// (<see cref="AdminSyncHealthTokenView"/>). Null for an admin, who is shown everything.
/// </param>
public sealed record AdminSyncHealthLearner(
    AdminLearnerSummary Learner,
    IReadOnlyList<AdminSyncTableHealth> Tables,
    DateTime? NewestChangeUtc,
    IReadOnlyList<AdminSyncDevice> Devices,
    long? ServerChangeVersion,
    IReadOnlyList<AdminSyncRecentChange> RecentChanges,
    IReadOnlyList<AdminSyncRecentPush> RecentPushes,
    IReadOnlyList<string> NotRecorded,
    int? NonConformingValues = null);

/// <summary>What is deployed (the API build and the database's migrations), and the device sync at a glance.</summary>
/// <param name="LatestMigration">The newest migration applied to the database; null when none is recorded.</param>
/// <param name="DevicesSeen">Devices whose pushed changes the server records, for every learner.</param>
/// <param name="LearnersSyncing">Learners with at least one recorded pushed change.</param>
/// <param name="LastPushUtc">When the server last applied a pushed change; null when none is recorded.</param>
/// <param name="NonConformingValues">
/// For a token only: values left out because they did not have an allowed shape
/// (<see cref="AdminSyncHealthTokenView"/>). Null for an admin.
/// </param>
public sealed record AdminSyncHealthApp(
    string ApiVersion,
    string? LatestMigration,
    int AppliedMigrations,
    int PendingMigrations,
    long DevicesSeen,
    long LearnersSyncing,
    DateTime? LastPushUtc,
    int? NonConformingValues = null);

/// <summary>A search of the learner list.</summary>
/// <param name="Q">Part of a name or email. Sent in the body so it is not in a logged URL.</param>
public sealed record AdminLearnerSearchRequest(string? Q);

