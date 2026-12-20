using System.Net;
using System.Net.Http.Json;
using CoreSync;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SentenceStudio.Api.Tests.AppOperations;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Tests.Sync;

/// <summary>
/// The Study dashboard's tables (redesign 2026-12-15, docs/sync-all-tables-plan.md "Study
/// dashboard") through the real API sync endpoints on disposable PostgreSQL: a Recent combination
/// and a stage change reach the owner's other device, two devices' copies of one combination keep
/// the one studied last, and another learner never receives, changes or plants a row.
/// </summary>
public sealed class StudyDashboardSyncPostgresTests : IClassFixture<NativeOwnerSyncPostgresFixture>
{
    private static readonly DateTime Day = new(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc);
    private readonly NativeOwnerSyncPostgresFixture _fixture;

    public StudyDashboardSyncPostgresTests(NativeOwnerSyncPostgresFixture fixture) => _fixture = fixture;

    [ApplicationOperationPostgresFact]
    public async Task RecentAndStageRows_ReachTheOwnersOtherDevice_AndTheLaterStudiedCopyWins()
    {
        var (owner, _) = await _fixture.SeedOwnersAsync();
        var recent = SyncIds.SelfStudyRecent(owner, "Korean", ["resource-cafe"], null);
        var change = "stage-" + Guid.NewGuid().ToString("N");
        using var client = _fixture.CreateClient();
        var storeB = Guid.NewGuid();
        var initial = await _fixture.StartDownloadAsync(client, owner, storeId: storeB);
        using (var saved = await _fixture.SaveVersionAsync(client, owner, storeB, initial.SourceAnchor.Version))
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        // Device A studies the combination at 11:00 and a word moves up.
        using (var a = await UploadFromStoreAsync(client, owner, Guid.NewGuid(),
            Recent(recent, owner, Day.AddHours(2)), Stage(change, owner)))
            Assert.Equal(HttpStatusCode.OK, a.StatusCode);
        var toB = await DownloadAsync(client, owner, storeB);
        Assert.Contains(toB, item => item.TableName == "SelfStudyRecent" && Id(item) == recent);
        Assert.Contains(toB, item => item.TableName == "VocabularyStageChange" && Id(item) == change);

        // Device C studied the same combination at 10:00, offline, and syncs later: the copy
        // studied last stays.
        using (var c = await UploadFromStoreAsync(client, owner, Guid.NewGuid(),
            Recent(recent, owner, Day.AddHours(1))))
            Assert.Equal(HttpStatusCode.OK, c.StatusCode);
        Assert.Equal(Day.AddHours(2), (await StoredRecentAsync(recent)).LastStudiedAt);

        // Studied again at 12:00 on C: the newer copy replaces it.
        using (var later = await UploadFromStoreAsync(client, owner, Guid.NewGuid(),
            Recent(recent, owner, Day.AddHours(3), ChangeType.Update)))
            Assert.Equal(HttpStatusCode.OK, later.StatusCode);
        Assert.Equal(Day.AddHours(3), (await StoredRecentAsync(recent)).LastStudiedAt);
    }

    [ApplicationOperationPostgresFact]
    public async Task AnotherLearner_NeverReceivesChangesOrPlantsTheRows()
    {
        var (owner, foreign) = await _fixture.SeedOwnersAsync();
        var recent = SyncIds.SelfStudyRecent(owner, "Korean", ["resource-market"], null);
        var change = "stage-" + Guid.NewGuid().ToString("N");
        await using (var db = _fixture.NewContext())
        {
            db.SelfStudyRecents.Add(new SelfStudyRecent
            {
                Id = recent, UserProfileId = owner, Language = "Korean", ResourceIds = "resource-market",
                LastStudiedAt = Day, CreatedAt = Day,
            });
            db.VocabularyStageChanges.Add(new VocabularyStageChange
            {
                Id = change, UserProfileId = owner, VocabularyWordId = "word-a",
                FromStage = VocabularyStage.Learning, ToStage = VocabularyStage.Known, ChangedAt = Day,
            });
            await db.SaveChangesAsync();
        }
        using var client = _fixture.CreateClient();

        var foreignDownload = await DownloadAsync(client, foreign, Guid.NewGuid());
        Assert.DoesNotContain(foreignDownload, item => Id(item) == recent || Id(item) == change);
        var ownerDownload = await DownloadAsync(client, owner, Guid.NewGuid());
        Assert.Contains(ownerDownload, item => Id(item) == recent);
        Assert.Contains(ownerDownload, item => Id(item) == change);

        // Overwriting the owner's rows (claiming them as the foreign learner's) is never applied.
        foreach (var changeType in new[] { ChangeType.Insert, ChangeType.Update })
        {
            using var stolen = await UploadFromStoreAsync(client, foreign, Guid.NewGuid(),
                Recent(recent, foreign, Day.AddDays(1), changeType), Stage(change, foreign, changeType));
            Assert.Equal(HttpStatusCode.OK, stolen.StatusCode);
        }
        // Writing rows in the owner's name is refused.
        using (var named = await UploadFromStoreAsync(client, foreign, Guid.NewGuid(),
            Stage("planted-" + Guid.NewGuid().ToString("N"), owner)))
            Assert.Equal(HttpStatusCode.Forbidden, named.StatusCode);
        // A row with no owner is left out and stays on the device.
        var ownerless = "ownerless-" + Guid.NewGuid().ToString("N");
        using (var unowned = await UploadFromStoreAsync(client, owner, Guid.NewGuid(), Stage(ownerless, string.Empty)))
            Assert.Equal(HttpStatusCode.OK, unowned.StatusCode);

        await using var check = _fixture.NewContext();
        var storedRecent = await StoredRecentAsync(recent);
        Assert.Equal((owner, Day), (storedRecent.UserProfileId, storedRecent.LastStudiedAt));
        Assert.Equal(owner, (await check.VocabularyStageChanges.AsNoTracking().SingleAsync(row => row.Id == change)).UserProfileId);
        Assert.False(await check.VocabularyStageChanges.AnyAsync(row => row.Id == ownerless));
        Assert.False(await check.VocabularyStageChanges.AnyAsync(row => row.Id.StartsWith("planted-")));
    }

    [ApplicationOperationPostgresFact]
    public async Task Migration_UpCreatesTheTables_ProgressSavesRecordStages_DownDropsOnlyThem()
    {
        await using var database = await ApplicationOperationPostgresHarness.CreateAsync("study_dashboard_migration");
        await using (var db = database.NewContext())
        {
            Assert.Contains("20261215180000_AddStudyDashboardTables", await db.Database.GetAppliedMigrationsAsync());
            db.UserProfiles.Add(new UserProfile { Id = "owner-a", Email = "a@example.test" });
            db.VocabularyWords.Add(new VocabularyWord
            {
                Id = "word-a", UserProfileId = "owner-a", TargetLanguageTerm = "가", NativeLanguageTerm = "a",
            });
            await db.SaveChangesAsync();
            // The save hook on PostgreSQL: a first answer records New to Learning.
            db.VocabularyProgresses.Add(new VocabularyProgress
            {
                Id = "progress-a", UserId = "owner-a", VocabularyWordId = "word-a", TotalAttempts = 1,
            });
            await db.SaveChangesAsync();
        }
        await using (var reread = database.NewContext())
        {
            var row = await reread.VocabularyStageChanges.AsNoTracking().SingleAsync();
            Assert.Equal(("owner-a", VocabularyStage.New, VocabularyStage.Learning),
                (row.UserProfileId, row.FromStage, row.ToStage));
            Assert.Equal(DateTimeKind.Utc, row.ChangedAt.Kind);
        }

        await using (var down = database.NewContext())
            await down.GetService<IMigrator>().MigrateAsync("20261114233928_AddUserProfileLearningMode");
        await using (var check = database.NewContext())
        {
            var connection = check.Database.GetDbConnection();
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT to_regclass('\"SelfStudyRecent\"') IS NULL AND to_regclass('\"VocabularyStageChange\"') IS NULL";
            Assert.Equal(true, await command.ExecuteScalarAsync());
            // The older schema has no hidden rows table for the hidden-rows filter to read.
            Assert.Equal(1, await check.VocabularyProgresses
                .IgnoreQueryFilters([SentenceStudio.Data.HiddenRows.Filter]).CountAsync());
        }

        await using (var up = database.NewContext())
        {
            await up.Database.MigrateAsync();
            Assert.Empty(await up.Database.GetPendingMigrationsAsync());
            Assert.Equal(0, await up.VocabularyStageChanges.CountAsync());
        }
    }

    private static SyncItem Recent(string id, string owner, DateTime studied, ChangeType changeType = ChangeType.Insert) =>
        new("SelfStudyRecent", changeType, new Dictionary<string, object?>
        {
            ["Id"] = id, ["UserProfileId"] = owner, ["Language"] = "Korean", ["ResourceIds"] = "resource-cafe",
            ["SkillId"] = null, ["LastStudiedAt"] = studied, ["CreatedAt"] = Day,
        });

    private static SyncItem Stage(string id, string owner, ChangeType changeType = ChangeType.Insert) =>
        new("VocabularyStageChange", changeType, new Dictionary<string, object?>
        {
            ["Id"] = id, ["UserProfileId"] = owner, ["VocabularyWordId"] = "word-a",
            ["FromStage"] = "Learning", ["ToStage"] = "Known", ["ChangedAt"] = Day,
        });

    private async Task<HttpResponseMessage> UploadFromStoreAsync(
        HttpClient client, string owner, Guid storeId, params SyncItem[] items)
    {
        var sessionId = Guid.NewGuid();
        using (var begin = await _fixture.BeginUploadAsync(client, owner, sessionId, storeId, items.Length))
            Assert.Equal(HttpStatusCode.OK, begin.StatusCode);
        using (var chunk = await _fixture.UploadChunkAsync(client, owner, sessionId, items))
            Assert.Equal(HttpStatusCode.OK, chunk.StatusCode);
        return await _fixture.CompleteUploadAsync(client, owner, sessionId);
    }

    private async Task<SyncItem[]> DownloadAsync(HttpClient client, string owner, Guid storeId)
    {
        var session = await _fixture.StartDownloadAsync(client, owner, storeId: storeId);
        using var chunk = await _fixture.GetAsync(client,
            $"/api/sync-agent/changes-bulk-item/{session.SessionId}/0/5000", owner);
        Assert.Equal(HttpStatusCode.OK, chunk.StatusCode);
        return await chunk.Content.ReadFromJsonAsync<SyncItem[]>() ?? [];
    }

    private async Task<SelfStudyRecent> StoredRecentAsync(string id)
    {
        await using var db = _fixture.NewContext();
        return await db.SelfStudyRecents.AsNoTracking().SingleAsync(row => row.Id == id);
    }

    private static string? Id(SyncItem item) =>
        item.Values.TryGetValue("Id", out var value) ? value.Value?.ToString() : null;
}
