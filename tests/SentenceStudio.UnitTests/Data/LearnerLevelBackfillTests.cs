using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UnitTests.Data;

/// <summary>
/// The profile's one level becomes the studied language's current level once
/// (docs/settings-by-language.md), and the overview every reader uses, on real SQLite.
/// </summary>
public sealed class LearnerLevelBackfillTests : IDisposable
{
    private static readonly DateTime Noon = new(2026, 12, 17, 18, 0, 0, DateTimeKind.Utc);
    private readonly SqliteConnection _connection;
    private readonly ApplicationDbContext _db;

    public LearnerLevelBackfillTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_connection).Options);
        _db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private void Profile(string id, string target, string? level, string? targets = null, string? display = "English", int minutes = 20) =>
        _db.UserProfiles.Add(new UserProfile
        {
            Id = id, Name = id, NativeLanguage = "English", TargetLanguage = target, TargetLanguages = targets,
            TargetCEFRLevel = level, DisplayLanguage = display, PreferredSessionMinutes = minutes,
        });

    private async Task<int> BackfillAsync(string? owner = null)
    {
        var added = await LearnerLevelBackfill.AddFirstLevelsAsync(_db, owner);
        await _db.SaveChangesAsync();
        return added;
    }

    private async Task<string?> CurrentAsync(string owner, string language) =>
        (await LearnerSettingStore.LoadAsync(_db, owner, NullLogger.Instance)).Own(language, LearnerSettings.CurrentLevel);

    [Fact]
    public async Task TheProfilesLevel_BecomesTheStudiedLanguagesCurrentLevel_Once()
    {
        Profile("a", " korean ", "b1");
        Profile("no-level", "Korean", " ");
        Profile("no-language", " ", "B1");
        Profile("not-a-level", "Korean", "Intermediate");
        await _db.SaveChangesAsync();

        Assert.Equal(1, await BackfillAsync());
        Assert.Equal("cefr:B1", await CurrentAsync("a", "Korean"));
        // Stamped as the oldest copy: a level the learner chose on another device wins the sync.
        Assert.Equal(DateTime.UnixEpoch, (await _db.LearnerSettings.AsNoTracking().SingleAsync()).UpdatedAt);

        // The learner takes up Chinese, and later takes Korean's level away: neither inherits
        // the profile's old level on a later run.
        var profile = await _db.UserProfiles.SingleAsync(row => row.Id == "a");
        (profile.TargetLanguage, profile.TargetLanguages) = ("Chinese", "Korean,Chinese");
        await _db.SaveChangesAsync();
        Assert.Equal(0, await BackfillAsync());
        Assert.Null(await CurrentAsync("a", "Chinese"));

        Assert.True(await LearnerSettingStore.SetAsync(
            _db, "a", "Korean", LearnerSettings.CurrentLevel, null, Noon.AddHours(1), NullLogger.Instance));
        profile.TargetLanguage = "Korean";
        await _db.SaveChangesAsync();
        Assert.Equal(0, await BackfillAsync());
        Assert.Null(await CurrentAsync("a", "Korean"));
    }

    [Fact]
    public async Task EveryProfileSave_GivesALearnerWithoutOneTheirFirstLevel_AndNeverASecond()
    {
        var services = new ServiceCollection();
        services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(_connection));
        await using var provider = services.BuildServiceProvider();
        var repository = new UserProfileRepository(provider, NullLogger<UserProfileRepository>.Instance);
        // Registration made the row; onboarding fills it in through each client's save.
        Profile("web", "Korean", null);
        Profile("api", "Korean", null);
        Profile("native", "Korean", null);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var web = await _db.UserProfiles.AsNoTracking().SingleAsync(row => row.Id == "web");
        web.TargetCEFRLevel = "B2";
        Assert.True(await repository.SaveAsync(web) >= 0);
        Assert.True(await repository.SaveEditableProfileForOwnerAsync("api", "Api", "English", "Korean", "English", 20, "A2") >= 0);
        Assert.True(await repository.SaveOnboardingProfileForOwnerAsync("native", "Native", "English", "Japanese", 20, "C1", null) >= 0);

        Assert.Equal("cefr:B2", await CurrentAsync("web", "Korean"));
        Assert.Equal("cefr:A2", await CurrentAsync("api", "Korean"));
        Assert.Equal("cefr:C1", await CurrentAsync("native", "Japanese"));

        // The learner chooses TOPIK 5; a later profile save with the old column leaves it.
        Assert.True(await repository.SetLanguageSettingAsync("web", "Korean", LearnerSettings.CurrentLevel, "topik:5"));
        web.Name = "Renamed";
        Assert.True(await repository.SaveAsync(web) >= 0);
        Assert.Equal("topik:5", await CurrentAsync("web", "Korean"));
        Assert.Equal(3, await _db.LearnerSettings.CountAsync());
    }

    [Fact]
    public async Task ForOneLearner_NoOtherLearnerIsTouched()
    {
        Profile("a", "Korean", "A2");
        Profile("b", "Korean", "C1");
        await _db.SaveChangesAsync();

        Assert.Equal(1, await BackfillAsync("a"));

        Assert.Equal("cefr:A2", await CurrentAsync("a", "Korean"));
        Assert.Null(await CurrentAsync("b", "Korean"));
        Assert.Equal("a", (await _db.LearnerSettings.AsNoTracking().SingleAsync()).UserProfileId);
    }

    [Fact]
    public async Task TheOverview_ResolvesTheStudiedLanguage_AndListsEveryLanguage()
    {
        Profile("a", "Korean", "B1", targets: "Chinese, korean", display: "Korean", minutes: 20);
        Profile("b", "Chinese", "A1");
        Profile("one", "Chinese", "A1");
        // The learner's own content adds its language; another learner's does not.
        _db.LearningResources.AddRange(
            new LearningResource { Id = "r-a", UserProfileId = "a", Title = "German text", Language = "German" },
            new LearningResource { Id = "r-b", UserProfileId = "b", Title = "French text", Language = "French" });
        await _db.SaveChangesAsync();
        await BackfillAsync();
        Assert.True(await LearnerSettingStore.SetAsync(
            _db, "a", "Chinese", LearnerSettings.SessionMinutes, "5", Noon, NullLogger.Instance));

        var overview = await UserProfileRepository.GetLanguageSettingsAsync(_db, "a", NullLogger.Instance);

        Assert.NotNull(overview);
        Assert.Equal("Korean", overview.StudiedLanguage);
        Assert.Equal(["Korean", "German", "Chinese"], overview.Languages);
        Assert.Equal(("B1", 20, "ko"), (overview.Studied!.CurrentCefr, overview.Studied.SessionMinutes, overview.InterfaceCulture));
        Assert.Equal(new LanguageLevel("topik", "3"),
            LanguageLevelScales.OnScale(overview.Studied.CurrentLevel!.Value, LanguageLevelScales.ScaleFor("Korean")));
        var chinese = overview.For("Chinese");
        Assert.Equal((5, true, null, "en"),
            (chinese.SessionMinutes, chinese.SessionMinutesIsOwn, chinese.CurrentCefr, chinese.InterfaceCulture("English")));
        Assert.Equal(new LanguageLevel("topik", "3"), LanguageLevelScales.ShownFor(overview.Studied.CurrentLevel, "Korean"));
        Assert.Equal(["topik:1", "topik:2", "topik:3", "topik:4", "topik:5", "topik:6"],
            LanguageLevelScales.LevelsFor("Korean").Select(level => level.Stored));
        Assert.Equal("cefr:A1", LanguageLevelScales.LevelsFor("Chinese")[0].Stored);
        // The profile names Korean: Korean shows it, and the choice for all languages is native.
        Assert.Equal(LearnerSettings.DisplayNative, overview.AllLanguagesDisplayChoice);
        Assert.True(LearnerSettingsOverview.AppIsTranslatedInto("Korean"));
        Assert.False(LearnerSettingsOverview.AppIsTranslatedInto("Chinese"));
        Assert.Equal("Target", overview.ProfileDisplayLanguageFor(LearnerSettings.DisplayTarget));
        Assert.Equal("English", overview.ProfileDisplayLanguageFor(LearnerSettings.DisplayNative));

        // Two or more languages: a change made looking at a language is that language's own.
        Assert.True(overview.WritesOwn("Korean", LearnerSettings.SessionMinutes));
        Assert.False(overview.WritesOwn(null, LearnerSettings.SessionMinutes));
        // English speaker: Korean is a choice (en or ko), Chinese is not (en either way).
        Assert.True(overview.AppLanguageIsAChoice("Korean"));
        Assert.False(overview.AppLanguageIsAChoice("Chinese"));
        Assert.True(overview.AppLanguageIsAChoice(null));
        Assert.Equal("ko", overview.CultureFor(LearnerSettings.DisplayTarget, "Korean"));
        Assert.Equal("en", overview.CultureFor(LearnerSettings.DisplayTarget, "Chinese"));

        // One language: the value for all languages, unless the language already has its own.
        var single = await UserProfileRepository.GetLanguageSettingsAsync(_db, "one", NullLogger.Instance);
        Assert.Equal(["Chinese"], single!.Languages);
        Assert.False(single.WritesOwn("Chinese", LearnerSettings.SessionMinutes));
        Assert.True(await LearnerSettingStore.SetAsync(
            _db, "one", "Chinese", LearnerSettings.SessionMinutes, "30", Noon, NullLogger.Instance));
        single = await UserProfileRepository.GetLanguageSettingsAsync(_db, "one", NullLogger.Instance);
        Assert.True(single!.WritesOwn("Chinese", LearnerSettings.SessionMinutes));
        Assert.False(single.WritesOwn("Chinese", LearnerSettings.DisplayLanguage));

        Assert.Null(await UserProfileRepository.GetLanguageSettingsAsync(_db, " ", NullLogger.Instance));
        Assert.Null(await UserProfileRepository.GetLanguageSettingsAsync(_db, "nobody", NullLogger.Instance));
    }
}
