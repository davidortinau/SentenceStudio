using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Native;
using SentenceStudio.Native.Device.Library;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Sync.Simulation.Tests;

/// <summary>
/// What one device did while another was offline: a resource edited on a copy from before a harvested
/// transcript, and a word learned the day before it is synced (docs/sync-contract.md).
/// </summary>
public sealed class OfflineEditSyncTests(SyncSimulationTests.Server server) : IClassFixture<SyncSimulationTests.Server>
{
    [SimulationTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_title_edited_on_a_stale_device_keeps_the_transcript_harvested_on_another(bool nativeForm)
    {
        var (owner, folder) = await SeedAsync();
        using var phone = server.Device("phone", owner, folder);
        using var tablet = server.Device("tablet", owner, folder);
        try
        {
            await phone.SyncAsync();
            var film = (await phone.Library().CreateAsync(owner,
                new NativeResourceDraft("Film", "About", null, MediaType: "Video", Language: "Korean"), default)).ResourceId!;
            await phone.SyncAsync();
            await tablet.SyncAsync();

            await HarvestAsync(phone, owner, film);
            await phone.SyncAsync();

            // The tablet has not pulled the harvest and edits only the title, later.
            await Task.Delay(5);
            if (nativeForm)
            {
                var original = (await tablet.Library().GetAsync(owner, film, default))!.OriginalContent!;
                Assert.Equal(ResourceMetadataUpdateResult.Success, await tablet.Library().SaveContentAsync(owner, film, original,
                    new ResourceContentUpdate("Film 2", "About", null, "Video", "Korean", null, null, null, null), default));
            }
            else
            {
                var pages = new DeviceLearningResourceStore(tablet.Databases, new Learner(owner), NullLogger<DeviceLearningResourceStore>.Instance);
                var page = (await pages.GetResourceAsync(film, owner))!;
                page.Title = "Film 2";
                Assert.Equal(film, await pages.SaveResourceAsync(page, owner));
            }
            await tablet.SyncAsync();
            await phone.SyncAsync();

            await using var db = server.Harness.NewContext();
            var stored = await db.LearningResources.AsNoTracking().SingleAsync(row => row.Id == film);
            Assert.Equal(("Film 2", "Transcript", "안녕하세요", WordSources.Drama), (stored.Title, stored.MediaType, stored.Transcript, stored.SourceKind));
            foreach (var device in new[] { phone, tablet })
            {
                var shown = (await device.Library().GetAsync(owner, film, default))!;
                Assert.Equal(("Film 2", "Transcript", "안녕하세요"), (shown.Title, shown.MediaType, shown.Transcript));
                Assert.Equal(0, await device.PendingAsync());
            }
        }
        finally
        {
            Cleanup(folder);
        }
    }

    [SimulationTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Edits_saved_one_after_another_offline_all_arrive_when_the_web_changed_another_field_between_them(
        bool harvestedFirst, bool harvestedLast)
    {
        var (owner, folder) = await SeedAsync();
        using var phone = server.Device("phone", owner, folder);
        try
        {
            await phone.SyncAsync();
            var film = (await phone.Library().CreateAsync(owner,
                new NativeResourceDraft("Film", "About", null, MediaType: "Video", Language: "Korean"), default)).ResourceId!;
            await phone.SyncAsync();
            var pages = new DeviceLearningResourceStore(phone.Databases, new Learner(owner), NullLogger<DeviceLearningResourceStore>.Instance);
            var page = (await pages.GetResourceAsync(film, owner))!;

            phone.Online = false;
            if (harvestedFirst)
            {
                await HarvestAsync(phone, owner, film);
                page = (await pages.GetResourceAsync(film, owner))!;
            }
            else
            {
                page.Title = "Film 2";
                await pages.SaveResourceAsync(page, owner);
            }
            await Task.Delay(5);
            await using (var web = server.Harness.NewContext())
            {
                var row = await web.LearningResources.SingleAsync(resource => resource.Id == film);
                (row.Tags, row.UpdatedAt) = ("web", DateTime.UtcNow);
                await web.SaveChangesAsync();
            }
            await Task.Delay(5);
            if (harvestedLast)
                await HarvestAsync(phone, owner, film);
            else
            {
                page.Description = "New";
                await pages.SaveResourceAsync(page, owner);
            }
            phone.Online = true;
            await phone.SyncAsync();

            await using var db = server.Harness.NewContext();
            var stored = await db.LearningResources.AsNoTracking().SingleAsync(row => row.Id == film);
            var harvested = harvestedFirst || harvestedLast;
            Assert.Equal((harvestedFirst ? "Film" : "Film 2", harvestedLast ? "About" : "New", "web"), (stored.Title, stored.Description, stored.Tags));
            Assert.Equal(harvested ? ("Transcript", "안녕하세요", WordSources.Drama) : ("Video", null, null),
                (stored.MediaType, stored.Transcript, stored.SourceKind));
            var shown = (await phone.Library().GetAsync(owner, film, default))!;
            Assert.Equal((stored.Title, stored.Transcript, "web"), (shown.Title, shown.Transcript, shown.Tags));
            Assert.Equal(0, await phone.PendingAsync());
        }
        finally
        {
            Cleanup(folder);
        }
    }

    /// <summary>
    /// A source or type set in the form and a transcript harvested, both before the sync: they go as one edit,
    /// and the resource ends with the source it would have had if each had been sent when it was made.
    /// </summary>
    [SimulationTheory]
    [InlineData("Video", WordSources.Class, null, null, false, "Transcript", WordSources.Drama)]
    [InlineData("Article", null, "Video", null, false, "Transcript", WordSources.Drama)]
    [InlineData("Article", null, "Other", null, false, "Transcript", null)]
    [InlineData("Video", null, null, WordSources.Class, false, "Transcript", WordSources.Class)]
    [InlineData("Video", WordSources.Class, null, null, true, "Transcript", null)]
    [InlineData("Video", null, "Article", WordSources.Drama, true, "Article", WordSources.Drama)]
    [InlineData("Video", null, null, WordSources.Audio, true, "Transcript", WordSources.Audio)]
    public async Task A_source_or_type_changed_around_a_harvest_offline_is_kept(string type, string? source, string? newType,
        string? newSource, bool harvestFirst, string endType, string? endSource)
    {
        var (owner, folder) = await SeedAsync();
        using var phone = server.Device("phone", owner, folder);
        try
        {
            await phone.SyncAsync();
            var film = (await phone.Library().CreateAsync(owner,
                new NativeResourceDraft("Film", null, null, MediaType: type, Language: "Korean", SourceKind: source), default)).ResourceId!;
            await phone.SyncAsync();

            phone.Online = false;
            if (harvestFirst)
                await HarvestAsync(phone, owner, film);
            var original = (await phone.Library().GetAsync(owner, film, default))!.OriginalContent!;
            Assert.Equal(ResourceMetadataUpdateResult.Success, await phone.Library().SaveContentAsync(owner, film, original,
                new ResourceContentUpdate("Film", null, null, newType ?? original.MediaType, "Korean", null, original.Transcript, null, newSource), default));
            if (!harvestFirst)
                await HarvestAsync(phone, owner, film);
            var held = (await phone.Library().ListAsync(owner, default)).Single(item => item.Id == film);
            phone.Online = true;
            await phone.SyncAsync();

            await using var db = server.Harness.NewContext();
            var stored = await db.LearningResources.AsNoTracking().SingleAsync(row => row.Id == film);
            Assert.Equal((endType, endSource, "안녕하세요"), (stored.MediaType, stored.SourceKind, stored.Transcript));
            Assert.Equal((endType, endSource), (held.MediaType, held.SourceKind));
        }
        finally
        {
            Cleanup(folder);
        }
    }

    private static Task HarvestAsync(SimulatedDevice device, string owner, string resource) =>
        new DeviceContentImport(null!, device.Databases, new Learner(owner), NullLoggerFactory.Instance).CommitAsync(owner, new ContentImportCommit
        {
            Target = new ImportTarget { Mode = ImportTargetMode.Existing, ExistingResourceId = resource, TargetLanguage = "Korean" },
            HarvestTranscript = true, TranscriptText = "안녕하세요", Preview = new ContentImportPreview { SourceText = "안녕하세요" },
        }, default);

    [SimulationFact]
    public async Task A_word_learned_offline_yesterday_fills_in_yesterday_wherever_it_is_synced()
    {
        var (owner, folder) = await SeedAsync();
        using var phone = server.Device("phone", owner, folder);
        using var tablet = server.Device("tablet", owner, folder);
        try
        {
            await phone.SyncAsync();
            await tablet.SyncAsync();
            var word = (await phone.QueryAsync("SELECT \"Id\" FROM \"VocabularyWord\" ORDER BY \"Id\" LIMIT 1", r => r.GetString(0))).Single();
            Assert.Null((await phone.Progress.SetLearnerMarkAsync([word], VocabularyLearnerAction.MarkKnown, owner)).RefusalKey);
            await Task.Delay(1500);
            // A day that began after the word was learned and before it is synced.
            var today = new DayFrom(DateTime.UtcNow.AddSeconds(-1));
            var set = new TodaysSet([word], []);

            await phone.SyncAsync();
            await tablet.SyncAsync();

            foreach (var device in new[] { phone, tablet })
            {
                var store = new DeviceMountainWordStore(device.Databases, new Learner(owner), NullLogger<DeviceMountainWordStore>.Instance);
                var words = await store.GetTodaysWordsAsync(owner, set, today);
                Assert.True(Assert.Single(words.Words).IsKnown);
                Assert.Empty(words.BecameKnown);
                Assert.Single(Assert.Single((await store.GetMountainHistoryAsync(owner)).Words, past => past.Word.Id == word).Changes);
            }
        }
        finally
        {
            Cleanup(folder);
        }
    }

    private async Task<(string Owner, string Folder)> SeedAsync()
    {
        var owner = Guid.NewGuid().ToString();
        await server.SeedLearnerAsync(owner, 3);
        return (owner, Path.Combine(Path.GetTempPath(), "ss-sync-simulation", $"stale-{Guid.NewGuid():N}"));
    }

    private static void Cleanup(string folder)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    private sealed class DayFrom(DateTime startUtc) : IPlanDateContext
    {
        public DateOnly UserLocalDate => DateOnly.FromDateTime(startUtc);
        public TimeZoneInfo TimeZone => TimeZoneInfo.Utc;
        public DateTime UtcNow => DateTime.UtcNow;
        public DateOnly ToUserLocal(DateTime utc) => UserLocalDate;
        public DateTime ToUtcMidnight(DateOnly userLocal) => startUtc.AddDays(userLocal.DayNumber - UserLocalDate.DayNumber);
    }

    private sealed class Learner(string owner) : IUserScopeProvider
    {
        public string UserProfileId => owner;

        public bool TryGetUserProfileId(out string userProfileId)
        {
            userProfileId = owner;
            return true;
        }
    }
}
