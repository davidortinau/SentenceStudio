using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Api.Tests.AppOperations;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.Services;
using SentenceStudio.Services.Starting;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Sync.Simulation.Tests;

/// <summary>
/// The start saved on a device and on the web (docs/moeum.md, "Milestone 7"): one set of rows for one learner and
/// draft, whoever saves it and however often, and a word the learner has is linked.
/// </summary>
public sealed class StartSyncTests(SyncSimulationTests.Server server) : IClassFixture<SyncSimulationTests.Server>
{
    private static readonly StartWordList List = StartWords.For("Korean", "English", showUnreviewed: true)!;

    private static StartDraft Draft(params string[] tapped) =>
        StartDraft.New("Korean", "English") with { LanguagesChosen = true, WordsDone = true, Tapped = tapped };

    private static StartSave Save(string owner, StartDraft draft) => new(owner, null, "Korean",
        new StartProfile("Jamie", "English", "Korean", "English", StartDefaults.SessionMinutes, StartDefaults.Level),
        StartContent.Skill(owner, draft, key => key, DateTime.UtcNow),
        StartContent.FromTapped(owner, draft, List, key => key, DateTime.UtcNow), Finished: true);

    private Task OnTheWebAsync(StartSave save) => OnServerAsync(async store =>
    {
        await store.SaveAsync(save);
        return true;
    });

    private async Task<T> OnServerAsync<T>(Func<IStartStore, Task<T>> work)
    {
        var services = new ServiceCollection();
        services.AddDbContext<ApplicationDbContext>(options => options.UseNpgsql(server.Harness.ConnectionString)
            .ConfigureWarnings(ApplicationOperationPostgresHarness.IgnoreKnownLegacyTimestampDrift));
        await using var provider = services.BuildServiceProvider();
        return await work(new StartRepository(provider, NullLogger<StartRepository>.Instance));
    }

    private async Task<string> NewAccountAsync()
    {
        var owner = Guid.NewGuid().ToString();
        await using var db = server.Harness.NewContext();
        db.UserProfiles.Add(new UserProfile { Id = owner, Name = "j@example.test", CreatedAt = StartDefaults.NewAccountsFrom.AddDays(1) });
        await db.SaveChangesAsync();
        return owner;
    }

    /// <summary>The start's rows on the server; the smart lists and their links are the server's own.</summary>
    private async Task<string> ServerRowsAsync(string owner)
    {
        await using var db = server.Harness.NewContext();
        var words = await db.VocabularyWords.AsNoTracking().Where(row => row.UserProfileId == owner).OrderBy(row => row.Id)
            .Select(row => row.Id + row.TargetLanguageTerm).ToListAsync();
        var resources = await db.LearningResources.AsNoTracking().Where(row => row.UserProfileId == owner && !row.IsSmartResource)
            .OrderBy(row => row.Id).Select(row => row.Id + row.SourceKind).ToListAsync();
        var links = await db.ResourceVocabularyMappings.AsNoTracking()
            .Where(row => row.Resource.UserProfileId == owner && !row.Resource.IsSmartResource).OrderBy(row => row.Id)
            .Select(row => row.Id).ToListAsync();
        var skills = await db.SkillProfiles.AsNoTracking().Where(row => row.UserProfileId == owner).Select(row => row.Id).ToListAsync();
        var settings = await db.LearnerSettings.AsNoTracking().Where(row => row.UserProfileId == owner).OrderBy(row => row.Name)
            .Select(row => row.Id + row.Value).ToListAsync();
        var profile = await db.UserProfiles.AsNoTracking().SingleAsync(row => row.Id == owner);
        return string.Join("\n", [.. words, .. resources, .. links, .. skills, .. settings,
            $"{profile.Name} {profile.PreferredSessionMinutes} {profile.TargetCEFRLevel} {profile.DisplayLanguage}"]);
    }

    private static async Task<string> DeviceRowsAsync(SimulatedDevice device)
    {
        var rows = new List<string>();
        rows.AddRange(await device.QueryAsync("SELECT \"Id\" || \"TargetLanguageTerm\" FROM \"VocabularyWord\" ORDER BY \"Id\"", r => r.GetString(0)));
        rows.AddRange(await device.QueryAsync("SELECT \"Id\" || \"SourceKind\" FROM \"LearningResource\" WHERE \"IsSmartResource\" = 0 ORDER BY \"Id\"", r => r.GetString(0)));
        rows.AddRange(await device.QueryAsync(
            """
            SELECT m."Id" FROM "ResourceVocabularyMapping" m JOIN "LearningResource" r ON r."Id" = m."ResourceId"
            WHERE r."IsSmartResource" = 0 ORDER BY m."Id"
            """, r => r.GetString(0)));
        rows.AddRange(await device.QueryAsync("SELECT \"Id\" FROM \"SkillProfile\"", r => r.GetString(0)));
        rows.AddRange(await device.QueryAsync("SELECT \"Id\" || \"Value\" FROM \"LearnerSetting\" ORDER BY \"Name\"", r => r.GetString(0)));
        rows.AddRange(await device.QueryAsync(
            "SELECT \"Name\" || ' ' || \"PreferredSessionMinutes\" || ' ' || \"TargetCEFRLevel\" || ' ' || \"DisplayLanguage\" FROM \"UserProfile\"", r => r.GetString(0)));
        return string.Join("\n", rows);
    }

    [SimulationTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Saved_on_a_device_and_on_the_web_it_is_one_set_of_rows_everywhere(bool deviceFirst)
    {
        var (owner, other) = (await NewAccountAsync(), await NewAccountAsync());
        var draft = Draft("물", "왜", "학교", "노래");
        using var phone = server.Device("phone", owner, Folder());
        await phone.SyncAsync();

        if (!deviceFirst)
            await OnTheWebAsync(Save(owner, draft));
        await phone.Start.SaveAsync(Save(owner, draft));
        await phone.Start.SaveAsync(Save(owner, draft));
        // The answer is lost, so the same changes are sent twice.
        await phone.SyncAsync(loseTheAnswer: true);
        await phone.SyncAsync();
        var rows = await ServerRowsAsync(owner);
        await Task.WhenAll(OnTheWebAsync(Save(owner, draft)), OnTheWebAsync(Save(owner, draft)));
        await OnTheWebAsync(Save(other, draft));
        await phone.SyncAsync();

        Assert.Equal(rows, await ServerRowsAsync(owner));
        Assert.Equal(rows, await DeviceRowsAsync(phone));
        Assert.Equal(4 + 4 + 4 + 1 + 2 + 1, rows.Split('\n').Length);
        Assert.EndsWith("Jamie 15 A1 English", rows);
        Assert.Empty(rows.Split('\n').SkipLast(1).Intersect((await ServerRowsAsync(other)).Split('\n')));
        // Installed again: what comes down is the same.
        using var tablet = server.Device("tablet", owner, Folder());
        await tablet.SyncAsync();
        Assert.Equal(rows, await DeviceRowsAsync(tablet));
    }

    [SimulationTheory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task A_word_the_learner_has_or_once_deleted_is_linked_with_its_history(bool onDevice, bool deleted)
    {
        var owner = await NewAccountAsync();
        var mine = Guid.NewGuid().ToString();
        using var phone = server.Device("phone", owner, Folder());
        if (onDevice && !deleted)
            // Added on the web after this device last synced.
            await phone.SyncAsync();
        await using (var db = server.Harness.NewContext())
        {
            db.VocabularyWords.Add(new VocabularyWord { Id = mine, UserProfileId = owner, TargetLanguageTerm = "물 ", NativeLanguageTerm = "water",
                Language = "korean", LexicalUnitType = LexicalUnitType.Word, CreatedAt = DateTime.UtcNow.AddDays(-2), UpdatedAt = DateTime.UtcNow.AddDays(-2) });
            db.VocabularyProgresses.Add(new VocabularyProgress { UserId = owner, VocabularyWordId = mine, TotalAttempts = 4, MasteryScore = 0.5f });
            await db.SaveChangesAsync();
            if (deleted)
                await HiddenRows.HideWordAsync(db, owner, mine, DateTime.UtcNow.AddDays(-1), default);
        }

        var draft = Draft("물", "커피");
        if (onDevice)
        {
            if (deleted)
                await phone.SyncAsync();
            await phone.Start.SaveAsync(Save(owner, draft));
            // Practised before the sync, on the device's own copy.
            await phone.Progress.RecordAttemptAsync(new VocabularyAttempt { UserId = owner, VocabularyWordId = SyncIds.StartWord(owner, draft.Id, "물"),
                Activity = "VocabularyQuiz", InputMode = "Text", WasCorrect = true, DifficultyWeight = 1f });
        }
        else
            await OnTheWebAsync(Save(owner, draft));
        for (var i = 0; i < 3; i++)
            await phone.SyncAsync();

        await using (var db = server.Harness.NewContext())
        {
            var words = await db.VocabularyWords.AsNoTracking().Where(word => word.UserProfileId == owner).ToListAsync();
            Assert.Equal(2, words.Count);
            Assert.Contains(words, word => word.Id == mine);
            Assert.Equal(onDevice ? 5 : 4, (await db.VocabularyProgresses.AsNoTracking().SingleAsync(row => row.VocabularyWordId == mine)).TotalAttempts);
            Assert.True(await db.ResourceVocabularyMappings.AnyAsync(link => link.VocabularyWordId == mine
                && link.ResourceId == SyncIds.StartResource(owner, draft.Id, WordSources.App)));
        }
        Assert.Equal(await ServerRowsAsync(owner), await DeviceRowsAsync(phone));
        Assert.Equal(0, await phone.PendingAsync());
    }

    private static string Said(string key) => LocalizationManager.Instance.GetString(key, new System.Globalization.CultureInfo("en"));

    private Task<int> AddLevelAsync(string owner, int level) => OnServerAsync(async store =>
    {
        var page = (await LevelAdding.OpenAsync(store, owner, "Korean", "English"))!;
        page.Pick(level);
        return await page.AddAsync(Said);
    });

    private async Task<(int Words, int Lists, int Links)> LevelRowsAsync(string owner)
    {
        await using var db = server.Harness.NewContext();
        return (await db.VocabularyWords.CountAsync(row => row.UserProfileId == owner),
            await db.LearningResources.CountAsync(row => row.UserProfileId == owner && !row.IsSmartResource),
            await db.ResourceVocabularyMappings.CountAsync(row => row.Resource.UserProfileId == owner && !row.Resource.IsSmartResource));
    }

    [SimulationFact]
    public async Task Words_by_level_are_added_on_the_web_once_for_the_learner_who_asked_and_come_down_to_a_device()
    {
        var (owner, other) = (await NewAccountAsync(), await NewAccountAsync());
        using var phone = server.Device("phone", owner, Folder());
        await phone.SyncAsync();

        Assert.Equal(881, await AddLevelAsync(owner, 1));
        Assert.Equal((881, 1, 881), await LevelRowsAsync(owner));
        Assert.Equal((0, 0, 0), await LevelRowsAsync(other));

        // The same page again, after an answer that was lost.
        await OnServerAsync(async store =>
        {
            var page = (await LevelAdding.OpenAsync(store, owner, "Korean", "English"))!;
            Assert.Equal((true, 2, 1928), (page.IsAdded(1), page.Level, page.Count(2)));
            var clock = System.Diagnostics.Stopwatch.StartNew();
            await page.AddAsync(Said);
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), clock.Elapsed.ToString());
            return await page.AddAsync(Said);
        });
        Assert.Equal((2809, 2, 2809), await LevelRowsAsync(owner));
        // Two tabs that were opened before either added anything.
        var third = await NewAccountAsync();
        await OnServerAsync(async store =>
        {
            var tabs = await Task.WhenAll(LevelAdding.OpenAsync(store, third, "Korean", "English"), LevelAdding.OpenAsync(store, third, "Korean", "English"));
            await Task.WhenAll(tabs.Select(tab => tab!.AddAsync(Said)));
            return true;
        });
        Assert.Equal((881, 1, 881), await LevelRowsAsync(third));
        Assert.True(await OnServerAsync(async store => (await LevelAdding.OpenAsync(store, owner, "Korean", "English"))!.IsAdded(2)));

        // Another learner has all of it to add, and gets rows of their own.
        Assert.Equal(881, await AddLevelAsync(other, 1));
        Assert.Equal((881, 1, 881), await LevelRowsAsync(other));
        Assert.Equal((2809, 2, 2809), await LevelRowsAsync(owner));
        await phone.SyncAsync();
        Assert.Equal(["2809"], await phone.QueryAsync("SELECT CAST(COUNT(*) AS TEXT) FROM \"VocabularyWord\"", r => r.GetString(0)));
        Assert.Equal(["2809"], await phone.QueryAsync(
            "SELECT CAST(COUNT(*) AS TEXT) FROM \"ResourceVocabularyMapping\" m JOIN \"LearningResource\" r ON r.\"Id\" = m.\"ResourceId\" WHERE r.\"IsSmartResource\" = 0", r => r.GetString(0)));
    }

    [SimulationFact]
    public async Task A_level_links_the_learners_own_word_and_brings_a_deleted_one_back()
    {
        var owner = await NewAccountAsync();
        var (mine, gone) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await using (var db = server.Harness.NewContext())
        {
            foreach (var (id, term, meaning) in new[] { (mine, "가게", "my corner shop"), (gone, "커피", "my coffee") })
            {
                db.VocabularyWords.Add(new VocabularyWord { Id = id, UserProfileId = owner, TargetLanguageTerm = term, NativeLanguageTerm = meaning, Language = "Korean",
                    LexicalUnitType = LexicalUnitType.Word, CreatedAt = DateTime.UtcNow.AddDays(-9), UpdatedAt = DateTime.UtcNow.AddDays(-9) });
                db.VocabularyProgresses.Add(new VocabularyProgress { UserId = owner, VocabularyWordId = id, TotalAttempts = 4, MasteryScore = 0.5f });
            }
            await db.SaveChangesAsync();
            await HiddenRows.HideWordAsync(db, owner, gone, DateTime.UtcNow.AddDays(-1), default);
        }
        Assert.Equal((1, 0, 0), await LevelRowsAsync(owner));

        await AddLevelAsync(owner, 1);

        Assert.Equal((881, 1, 881), await LevelRowsAsync(owner));
        await using var after = server.Harness.NewContext();
        foreach (var (id, meaning) in new[] { (mine, "my corner shop"), (gone, "my coffee") })
        {
            Assert.Equal(meaning, (await after.VocabularyWords.AsNoTracking().SingleAsync(row => row.Id == id)).NativeLanguageTerm);
            Assert.Equal(4, (await after.VocabularyProgresses.AsNoTracking().SingleAsync(row => row.VocabularyWordId == id)).TotalAttempts);
            Assert.True(await after.ResourceVocabularyMappings.AnyAsync(link => link.VocabularyWordId == id && link.Resource.UserProfileId == owner && !link.Resource.IsSmartResource));
        }
    }

    [SimulationFact]
    public async Task An_introduction_answered_on_one_device_is_not_shown_on_another_and_an_unknown_setting_disturbs_nobody()
    {
        var owner = await NewAccountAsync();
        await using (var db = server.Harness.NewContext())
            await db.UserProfiles.Where(row => row.Id == owner)
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.CreatedAt, StartDefaults.NewAccountsFrom.AddDays(1)));
        using var phone = server.Device("phone", owner, Folder());
        using var tablet = server.Device("tablet", owner, Folder());
        await phone.SyncAsync();
        await phone.Start.SaveAsync(Save(owner, Draft("물")));
        await phone.SyncAsync();
        await tablet.SyncAsync();
        foreach (var device in new[] { phone, tablet })
            Assert.Equal(Enum.GetValues<IntroducedTab>(), (await TabIntroductions.OpenAsync(device.Profiles, owner)).Order());

        Assert.True(await TabIntroductions.GotItAsync(phone.Profiles, owner, IntroducedTab.Study));
        Assert.True(await TabIntroductions.GotItAsync(tablet.Profiles, owner, IntroducedTab.Sam));
        // A newer app's setting, which neither this server nor these apps know: kept, and read by nobody.
        await phone.WriteAsync((connection, transaction) => SentenceStudio.DeviceData.Sync.DeviceOutbox.EnqueueRowAsync(connection, transaction, owner,
            "LearnerSetting", SyncIds.LearnerSetting(owner, "", "intro.later"),
            [("UserProfileId", owner), ("Language", ""), ("Name", "intro.later"), ("Value", "x"), ("UpdatedAt", DateTime.UtcNow)], DateTime.UtcNow, default));
        for (var i = 0; i < 2; i++)
        {
            await phone.SyncAsync();
            await tablet.SyncAsync();
        }

        foreach (var device in new[] { phone, tablet })
            Assert.Equal([IntroducedTab.Library, IntroducedTab.Settings], (await TabIntroductions.OpenAsync(device.Profiles, owner)).Order());
        Assert.Equal(0, await phone.PendingAsync());
        Assert.Single(await tablet.QueryAsync("SELECT \"Id\" FROM \"LearnerSetting\" WHERE \"Name\" = 'intro.later'", r => r.GetString(0)));

        // Settings' card ends when what was guessed is changed.
        Assert.True(await tablet.Profiles.SavePreferredSessionMinutesAsync(owner, 30));
        Assert.Equal([IntroducedTab.Library], await TabIntroductions.OpenAsync(tablet.Profiles, owner));
    }

    [SimulationFact]
    public async Task A_word_deleted_after_the_start_was_saved_offline_stays_deleted()
    {
        var owner = await NewAccountAsync();
        using var phone = server.Device("phone", owner, Folder());
        await phone.SyncAsync();
        var mine = Guid.NewGuid().ToString();
        var draft = Draft("물", "커피");
        await phone.Start.SaveAsync(Save(owner, draft));
        await using (var db = server.Harness.NewContext())
        {
            db.VocabularyWords.Add(new VocabularyWord { Id = mine, UserProfileId = owner, TargetLanguageTerm = "물", NativeLanguageTerm = "water",
                Language = "Korean", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
            await HiddenRows.HideWordAsync(db, owner, mine, DateTime.UtcNow.AddMinutes(1), default);
        }

        await phone.SyncAsync();
        await phone.SyncAsync();

        await using (var db = server.Harness.NewContext())
            Assert.Equal(["커피"], await db.VocabularyWords.Where(word => word.UserProfileId == owner).Select(word => word.TargetLanguageTerm).ToListAsync());
        Assert.Equal(["커피"], await phone.QueryAsync("SELECT \"TargetLanguageTerm\" FROM \"VocabularyWord\"", r => r.GetString(0)));
        Assert.Equal(0, await phone.PendingAsync());
    }

    [SimulationFact]
    public async Task A_change_refused_in_part_is_repaired_like_an_applied_one()
    {
        var owner = await NewAccountAsync();
        using var phone = server.Device("phone", owner, Folder());
        await phone.SyncAsync();
        await using (var db = server.Harness.NewContext())
        {
            db.VocabularyWords.Add(new VocabularyWord { Id = Guid.NewGuid().ToString(), UserProfileId = owner, TargetLanguageTerm = "물", NativeLanguageTerm = "water",
                Language = "Korean", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
            db.LearningResources.Add(new LearningResource { Id = SyncIds.SmartResource(owner, "NewWords"), UserProfileId = owner, Title = "New Words",
                IsSmartResource = true, SmartResourceType = "NewWords", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        // An existing account: no other change of the push asks for the lists.
        await phone.Start.SaveAsync(Save(owner, Draft("물", "커피")) with { Profile = null });
        await phone.SyncAsync();
        await phone.SyncAsync();

        // The New Words list, which the server fills after a push that changed words.
        await using (var db = server.Harness.NewContext())
            Assert.Contains("커피", await db.ResourceVocabularyMappings
                .Where(link => link.Resource.UserProfileId == owner && link.Resource.IsSmartResource)
                .Select(link => link.VocabularyWord.TargetLanguageTerm).ToListAsync());
    }

    [SimulationTheory]
    [InlineData(null)]
    [InlineData("resource")]
    [InlineData("hidden word")]
    [InlineData("activity")]
    [InlineData("minutes")]
    [InlineData("old")]
    public async Task On_the_server_too_one_trace_of_a_learner_is_enough(string? trace)
    {
        var owner = await NewAccountAsync();
        await using (var db = server.Harness.NewContext())
        {
            var profile = await db.UserProfiles.SingleAsync(row => row.Id == owner);
            var at = profile.CreatedAt;
            switch (trace)
            {
                case "resource": db.LearningResources.Add(new LearningResource { UserProfileId = owner, Title = "R", CreatedAt = at, UpdatedAt = at }); break;
                case "hidden word":
                    db.VocabularyWords.Add(new VocabularyWord { Id = "h-" + owner, UserProfileId = owner, TargetLanguageTerm = "물", NativeLanguageTerm = "water", CreatedAt = at, UpdatedAt = at });
                    await db.SaveChangesAsync();
                    await HiddenRows.HideWordAsync(db, owner, "h-" + owner, at, default);
                    break;
                case "activity": db.UserActivities.Add(new UserActivity { UserProfileId = owner, CreatedAt = at, UpdatedAt = at }); break;
                case "minutes": profile.PreferredSessionMinutes = 45; break;
                case "old": profile.CreatedAt = StartDefaults.NewAccountsFrom.AddSeconds(-1); break;
            }
            await db.SaveChangesAsync();
        }
        Assert.Equal(trace is null, (await OnServerAsync(store => store.LookAsync(owner, [])))!.IsUntouched);
    }

    private static string Folder() => Path.Combine(Path.GetTempPath(), "ss-sync-simulation", $"start-{Guid.NewGuid():N}");
}
