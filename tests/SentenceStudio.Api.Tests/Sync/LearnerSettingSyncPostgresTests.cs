using System.Net;
using System.Net.Http.Json;
using CoreSync;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Api.Tests.AppOperations;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Tests.Sync;

/// <summary>
/// Settings by language (docs/settings-by-language.md) through the real API sync endpoints on
/// disposable PostgreSQL: a language's setting reaches the owner's other device, two devices'
/// copies of one setting keep the one changed last (a reset included), and another learner never
/// receives, changes or plants a row.
/// </summary>
public sealed class LearnerSettingSyncPostgresTests : IClassFixture<NativeOwnerSyncPostgresFixture>
{
    private static readonly DateTime Day = new(2026, 12, 17, 9, 0, 0, DateTimeKind.Utc);
    private readonly NativeOwnerSyncPostgresFixture _fixture;

    public LearnerSettingSyncPostgresTests(NativeOwnerSyncPostgresFixture fixture) => _fixture = fixture;

    [ApplicationOperationPostgresFact]
    public async Task ASetting_ReachesTheOwnersOtherDevice_AndTheCopyChangedLastWins()
    {
        var (owner, _) = await _fixture.SeedOwnersAsync();
        var id = SyncIds.LearnerSetting(owner, "Korean", LearnerSettings.SessionMinutes);
        using var client = _fixture.CreateClient();
        var storeB = Guid.NewGuid();
        var initial = await _fixture.StartDownloadAsync(client, owner, storeId: storeB);
        using (var saved = await _fixture.SaveVersionAsync(client, owner, storeB, initial.SourceAnchor.Version))
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        // Device A gives Korean 30 minutes at 11:00.
        using (var a = await UploadFromStoreAsync(client, owner, Guid.NewGuid(), Setting(id, owner, "30", Day.AddHours(2))))
            Assert.Equal(HttpStatusCode.OK, a.StatusCode);
        Assert.Equal("30", Value(await DownloadAsync(client, owner, storeB), id));

        // Device C chose 45 at 10:00, offline, and syncs later: the copy changed last stays, and
        // C is sent it.
        var storeC = Guid.NewGuid();
        using (var c = await UploadFromStoreAsync(client, owner, storeC, Setting(id, owner, "45", Day.AddHours(1))))
            Assert.Equal(HttpStatusCode.OK, c.StatusCode);
        Assert.Equal(("30", Day.AddHours(2)), await StoredAsync(id));
        Assert.Equal("30", Value(await DownloadAsync(client, owner, storeC), id));

        // Reset to the all-languages value at 12:00 on C: the newer copy, with no value, replaces
        // it and reaches B.
        using (var reset = await UploadFromStoreAsync(client, owner, storeC,
            Setting(id, owner, null, Day.AddHours(3), ChangeType.Update)))
            Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        Assert.Equal(((string?)null, Day.AddHours(3)), await StoredAsync(id));
        Assert.Null(Value(await DownloadAsync(client, owner, storeB), id));
        await using var db = _fixture.NewContext();
        Assert.Null((await LearnerSettingStore.LoadAsync(db, owner, NullLogger.Instance))
            .Own("Korean", LearnerSettings.SessionMinutes));
    }

    [ApplicationOperationPostgresFact]
    public async Task AnotherLearner_NeverReceivesChangesOrPlantsTheRows()
    {
        var (owner, foreign) = await _fixture.SeedOwnersAsync();
        var id = SyncIds.LearnerSetting(owner, "Korean", LearnerSettings.CurrentLevel);
        await using (var db = _fixture.NewContext())
            Assert.True(await LearnerSettingStore.SetAsync(
                db, owner, "Korean", LearnerSettings.CurrentLevel, "topik:3", Day, NullLogger.Instance));
        using var client = _fixture.CreateClient();

        var foreignDownload = await DownloadAsync(client, foreign, Guid.NewGuid());
        Assert.DoesNotContain(foreignDownload, item => item.TableName == "LearnerSetting" && Id(item) == id);
        var ownerDownload = await DownloadAsync(client, owner, Guid.NewGuid());
        Assert.Contains(ownerDownload, item => item.TableName == "LearnerSetting" && Id(item) == id);

        // Overwriting the owner's row (claiming it as the foreign learner's) is never applied.
        foreach (var changeType in new[] { ChangeType.Insert, ChangeType.Update })
        {
            using var stolen = await UploadFromStoreAsync(client, foreign, Guid.NewGuid(),
                Setting(id, foreign, "topik:6", Day.AddDays(1), changeType, LearnerSettings.CurrentLevel));
            Assert.Equal(HttpStatusCode.OK, stolen.StatusCode);
        }
        // Writing a row in the owner's name is refused.
        using (var named = await UploadFromStoreAsync(client, foreign, Guid.NewGuid(),
            Setting("planted-" + Guid.NewGuid().ToString("N"), owner, "topik:6", Day, name: LearnerSettings.CurrentLevel)))
            Assert.Equal(HttpStatusCode.Forbidden, named.StatusCode);
        // A row with no owner is left out and stays on the device.
        var ownerless = "ownerless-" + Guid.NewGuid().ToString("N");
        using (var unowned = await UploadFromStoreAsync(client, owner, Guid.NewGuid(),
            Setting(ownerless, string.Empty, "topik:6", Day, name: LearnerSettings.CurrentLevel)))
            Assert.Equal(HttpStatusCode.OK, unowned.StatusCode);

        await using var check = _fixture.NewContext();
        var stored = await check.LearnerSettings.AsNoTracking().SingleAsync(row => row.Id == id);
        Assert.Equal((owner, "topik:3", Day), (stored.UserProfileId, stored.Value, stored.UpdatedAt));
        Assert.False(await check.LearnerSettings.AnyAsync(row => row.Id == ownerless || row.Id.StartsWith("planted-")));
        Assert.Null((await LearnerSettingStore.LoadAsync(check, foreign, NullLogger.Instance))
            .Own("Korean", LearnerSettings.CurrentLevel));
    }

    [ApplicationOperationPostgresFact]
    public async Task AQuizSettingForAllLanguages_AndAVoice_ReachOnlyTheOwnersDevices_AndAMovedValueLosesToAChosenOne()
    {
        var (owner, foreign) = await _fixture.SeedOwnersAsync();
        var direction = SyncIds.LearnerSetting(owner, LearnerSettings.AllLanguages, LearnerSettings.QuizDirection);
        var voice = SyncIds.LearnerSetting(owner, "Korean", LearnerSettings.Voice);
        using var client = _fixture.CreateClient();

        // Device A chose Mixed for all languages, and a Korean voice.
        using (var a = await UploadFromStoreAsync(client, owner, Guid.NewGuid(),
            Setting(direction, owner, LearnerSettings.QuizMixed, Day.AddHours(1),
                name: LearnerSettings.QuizDirection, language: LearnerSettings.AllLanguages),
            Setting(voice, owner, "KoreanVoice1", Day, name: LearnerSettings.Voice)))
            Assert.Equal(HttpStatusCode.OK, a.StatusCode);

        // Device B held another direction before the settings were rows. Its move is stamped at
        // the start of time, so the value chosen on A stays and B is sent it.
        var storeB = Guid.NewGuid();
        using (var b = await UploadFromStoreAsync(client, owner, storeB,
            Setting(direction, owner, LearnerSettings.QuizNativeToTarget, LearnerLevelBackfill.ChangedAt,
                name: LearnerSettings.QuizDirection, language: LearnerSettings.AllLanguages)))
            Assert.Equal(HttpStatusCode.OK, b.StatusCode);
        Assert.Equal((LearnerSettings.QuizMixed, Day.AddHours(1)), await StoredAsync(direction));
        var download = await DownloadAsync(client, owner, storeB);
        Assert.Equal(LearnerSettings.QuizMixed, Value(download, direction));
        Assert.Equal("KoreanVoice1", Value(download, voice));

        await using var db = _fixture.NewContext();
        var row = await db.LearnerSettings.AsNoTracking().SingleAsync(stored => stored.Id == direction);
        Assert.Equal((owner, LearnerSettings.AllLanguages), (row.UserProfileId, row.Language));
        var values = await LearnerSettingStore.LoadAsync(db, owner, NullLogger.Instance);
        Assert.Equal(LearnerSettings.QuizMixed, LearnerQuizSettings.Resolve(values, "Spanish").Direction);
        Assert.Equal("KoreanVoice1", values.Own("Korean", LearnerSettings.Voice));

        // The other learner is sent neither row and keeps the defaults.
        var foreignDownload = await DownloadAsync(client, foreign, Guid.NewGuid());
        Assert.DoesNotContain(foreignDownload,
            item => item.TableName == "LearnerSetting" && Id(item) is { } id && (id == direction || id == voice));
        var foreignValues = await LearnerSettingStore.LoadAsync(db, foreign, NullLogger.Instance);
        Assert.Equal(LearnerQuizSettings.Defaults, LearnerQuizSettings.Resolve(foreignValues, "Korean"));
        Assert.Null(foreignValues.Own("Korean", LearnerSettings.Voice));
    }

    [ApplicationOperationPostgresFact]
    public async Task Migration_UpCreatesTheTable_DownDropsOnlyIt()
    {
        await using var database = await ApplicationOperationPostgresHarness.CreateAsync("learner_setting_migration");
        await using (var db = database.NewContext())
        {
            Assert.Contains("20261217140000_AddLearnerSetting", await db.Database.GetAppliedMigrationsAsync());
            db.UserProfiles.Add(new UserProfile { Id = "owner-a", Email = "a@example.test", PreferredSessionMinutes = 30 });
            await db.SaveChangesAsync();
            Assert.True(await LearnerSettingStore.SetAsync(
                db, "owner-a", "Korean", LearnerSettings.DisplayLanguage, LearnerSettings.DisplayTarget, Day, NullLogger.Instance));
        }
        await using (var reread = database.NewContext())
        {
            var row = await reread.LearnerSettings.AsNoTracking().SingleAsync();
            Assert.Equal(("owner-a", "Korean", "display.language", "target", DateTimeKind.Utc),
                (row.UserProfileId, row.Language, row.Name, row.Value, row.UpdatedAt.Kind));
        }

        await using (var down = database.NewContext())
            await down.GetService<IMigrator>().MigrateAsync("20261215190000_AddPlanLanguage");
        await using (var check = database.NewContext())
        {
            var connection = check.Database.GetDbConnection();
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT to_regclass('\"LearnerSetting\"') IS NULL";
            Assert.Equal(true, await command.ExecuteScalarAsync());
            Assert.Equal(30, (await check.UserProfiles.SingleAsync()).PreferredSessionMinutes);
        }

        await using (var up = database.NewContext())
        {
            await up.Database.MigrateAsync();
            Assert.Empty(await up.Database.GetPendingMigrationsAsync());
            Assert.Equal(0, await up.LearnerSettings.CountAsync());
        }
    }

    [ApplicationOperationPostgresFact]
    public async Task TheProfilesLevel_BecomesTheStudiedLanguagesCurrentLevel_OncePerLearner()
    {
        await using var database = await ApplicationOperationPostgresHarness.CreateAsync("learner_level_backfill");
        await using (var db = database.NewContext())
        {
            db.UserProfiles.AddRange(
                new UserProfile { Id = "owner-a", Email = "a@example.test", TargetLanguage = "Korean", TargetCEFRLevel = "B1" },
                new UserProfile { Id = "owner-b", Email = "b@example.test", TargetLanguage = "Chinese", TargetCEFRLevel = "A1" },
                new UserProfile { Id = "owner-c", Email = "c@example.test", TargetLanguage = "Korean", TargetCEFRLevel = "" });
            await db.SaveChangesAsync();
            // B already chose a level for another language: B has been through this.
            Assert.True(await LearnerSettingStore.SetAsync(
                db, "owner-b", "Korean", LearnerSettings.CurrentLevel, "topik:2", Day, NullLogger.Instance));
        }

        await using (var db = database.NewContext())
        {
            Assert.Equal(1, await LearnerLevelBackfill.AddFirstLevelsAsync(db, owner: null));
            await db.SaveChangesAsync();
            Assert.Equal(0, await LearnerLevelBackfill.AddFirstLevelsAsync(db, owner: null));
        }

        await using var check = database.NewContext();
        var rows = await check.LearnerSettings.AsNoTracking().OrderBy(row => row.UserProfileId).ToListAsync();
        Assert.Equal(
            new[] { ("owner-a", "Korean", "cefr:B1", LearnerLevelBackfill.ChangedAt), ("owner-b", "Korean", "topik:2", Day) },
            rows.Select(row => (row.UserProfileId, row.Language, row.Value!, row.UpdatedAt)));
        var a = await UserProfileRepository.GetLanguageSettingsAsync(check, "owner-a", NullLogger.Instance);
        Assert.Equal("B1", a!.Studied!.CurrentCefr);
    }

    private static SyncItem Setting(
        string id, string owner, string? value, DateTime changed,
        ChangeType changeType = ChangeType.Insert, string name = LearnerSettings.SessionMinutes,
        string language = "Korean") =>
        new("LearnerSetting", changeType, new Dictionary<string, object?>
        {
            ["Id"] = id, ["UserProfileId"] = owner, ["Language"] = language, ["Name"] = name,
            ["Value"] = value, ["UpdatedAt"] = changed,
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

    private async Task<(string? Value, DateTime UpdatedAt)> StoredAsync(string id)
    {
        await using var db = _fixture.NewContext();
        var row = await db.LearnerSettings.AsNoTracking().SingleAsync(stored => stored.Id == id);
        return (row.Value, row.UpdatedAt);
    }

    /// <summary>
    /// The value a download carries for the row, which it may list more than once; fails when
    /// the row is not in it or its entries disagree.
    /// </summary>
    private static string? Value(SyncItem[] items, string id)
    {
        var changes = items.Where(item => item.TableName == "LearnerSetting" && Id(item) == id).ToArray();
        Assert.NotEmpty(changes);
        Assert.All(changes, change => Assert.NotEqual(ChangeType.Delete, change.ChangeType));
        return Assert.Single(changes.Select(change => change.Values["Value"].Value?.ToString()).Distinct());
    }

    private static string? Id(SyncItem item) =>
        item.Values.TryGetValue("Id", out var value) ? value.Value?.ToString() : null;
}
