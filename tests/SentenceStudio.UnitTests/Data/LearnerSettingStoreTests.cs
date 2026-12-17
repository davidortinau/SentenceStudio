using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UnitTests.Data;

/// <summary>
/// Settings by language (docs/settings-by-language.md) on real SQLite: a language's own value,
/// taking it away, the catalogue's refusals, two learners kept apart, and the written contract
/// for row IDs, level scales and the profile's display language.
/// </summary>
public sealed class LearnerSettingStoreTests : IDisposable
{
    private const string OwnerA = "settings-owner-a";
    private const string OwnerB = "settings-owner-b";
    private static readonly DateTime Noon = new(2026, 12, 17, 18, 0, 0, DateTimeKind.Utc);

    private readonly SqliteConnection _connection;
    private readonly ApplicationDbContext _db;

    public LearnerSettingStoreTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(_connection)
            .Options);
        _db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private Task<bool> SetAsync(string? owner, string? language, string name, string? value, DateTime? at = null) =>
        LearnerSettingStore.SetAsync(_db, owner, language, name, value, at ?? Noon, NullLogger.Instance);

    private Task<LearnerSettingValues> LoadAsync(string? owner) =>
        LearnerSettingStore.LoadAsync(_db, owner, NullLogger.Instance);

    [Fact]
    public async Task ALanguageKeepsItsOwnValue_AndAnotherLanguageIsUntouched()
    {
        Assert.True(await SetAsync(OwnerA, "Korean", LearnerSettings.CurrentLevel, "topik:3"));
        Assert.True(await SetAsync(OwnerA, "Korean", LearnerSettings.SessionMinutes, "30"));

        var values = await LoadAsync(OwnerA);
        Assert.Equal("topik:3", values.Own("Korean", LearnerSettings.CurrentLevel));
        Assert.Null(values.Own("Chinese", LearnerSettings.CurrentLevel));
        Assert.Equal(["Korean"], values.LanguagesWithOwn(LearnerSettings.SessionMinutes));

        var korean = LearnerLanguageSettings.Resolve(values, "Korean", "English", "English", 20);
        var chinese = LearnerLanguageSettings.Resolve(values, "Chinese", "English", "English", 20);
        Assert.Equal((30, true), (korean.SessionMinutes, korean.SessionMinutesIsOwn));
        Assert.Equal((20, false), (chinese.SessionMinutes, chinese.SessionMinutesIsOwn));
        Assert.Equal(new LanguageLevel("topik", "3"), korean.CurrentLevel);
        Assert.Null(chinese.CurrentLevel);
    }

    [Fact]
    public async Task ADifferentSpellingOfTheLanguage_IsTheSameRow()
    {
        Assert.True(await SetAsync(OwnerA, " korean ", LearnerSettings.DisplayLanguage, LearnerSettings.DisplayTarget));
        Assert.True(await SetAsync(OwnerA, "Korean", LearnerSettings.DisplayLanguage, LearnerSettings.DisplayNative, Noon.AddMinutes(1)));

        var row = await _db.LearnerSettings.AsNoTracking().SingleAsync();
        Assert.Equal(("Korean", LearnerSettings.DisplayNative, Noon.AddMinutes(1)), (row.Language, row.Value, row.UpdatedAt));
        Assert.Equal(SyncIds.LearnerSetting(OwnerA, "KOREAN", LearnerSettings.DisplayLanguage), row.Id);
    }

    [Fact]
    public async Task TakingAValueAway_KeepsTheRowWithNoValue_SoTheResetSyncs()
    {
        Assert.True(await SetAsync(OwnerA, "Korean", LearnerSettings.SessionMinutes, "45"));
        Assert.True(await SetAsync(OwnerA, "Korean", LearnerSettings.SessionMinutes, null, Noon.AddMinutes(5)));
        // A value this device never held may be on another one: the reset is a row all the same.
        Assert.True(await SetAsync(OwnerA, "Chinese", LearnerSettings.SessionMinutes, null));

        var rows = await _db.LearnerSettings.AsNoTracking().OrderBy(row => row.Language).ToListAsync();
        Assert.Equal(new[] { ("Chinese", (string?)null, Noon), ("Korean", null, Noon.AddMinutes(5)) },
            rows.Select(row => (row.Language, row.Value, row.UpdatedAt)));
        var values = await LoadAsync(OwnerA);
        Assert.Null(values.Own("Korean", LearnerSettings.SessionMinutes));
        Assert.Empty(values.LanguagesWithOwn(LearnerSettings.SessionMinutes));
        Assert.Equal(20, LearnerLanguageSettings.Resolve(values, "Korean", "English", null, 20).SessionMinutes);
    }

    [Fact]
    public async Task AChangeStampedEarlierThanTheStoredRow_IsStillTheLaterCopy()
    {
        Assert.True(await SetAsync(OwnerA, "Korean", LearnerSettings.SessionMinutes, "45", Noon.AddHours(1)));
        Assert.True(await SetAsync(OwnerA, "Korean", LearnerSettings.SessionMinutes, "10", Noon));

        var row = await _db.LearnerSettings.AsNoTracking().SingleAsync();
        Assert.Equal("10", row.Value);
        Assert.True(row.UpdatedAt > Noon.AddHours(1));
    }

    [Fact]
    public async Task AChangeAfterASyncReplacedTheRow_IsComparedWithTheStoredRow()
    {
        // A long-lived context (a web circuit) has the row tracked when a sync replaces it.
        Assert.True(await SetAsync(OwnerA, "Korean", LearnerSettings.SessionMinutes, "10"));
        var id = SyncIds.LearnerSetting(OwnerA, "Korean", LearnerSettings.SessionMinutes);
        await using (var sync = new ApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_connection).Options))
        {
            var synced = await sync.LearnerSettings.SingleAsync(row => row.Id == id);
            (synced.Value, synced.UpdatedAt) = ("20", Noon.AddHours(2));
            await sync.SaveChangesAsync();
        }

        Assert.True(await SetAsync(OwnerA, "Korean", LearnerSettings.SessionMinutes, "10", Noon.AddHours(1)));

        var row = await _db.LearnerSettings.AsNoTracking().SingleAsync();
        Assert.Equal("10", row.Value);
        Assert.True(row.UpdatedAt > Noon.AddHours(2));
    }

    [Fact]
    public async Task RowsTheContractDoesNotDescribe_AreIgnoredWhenRead()
    {
        Assert.True(await SetAsync(OwnerA, "Korean", LearnerSettings.SessionMinutes, null, Noon.AddHours(1)));
        LearnerSetting Row(string id, string language, string name, string? value) => new()
        {
            Id = id, UserProfileId = OwnerA, Language = language, Name = name, Value = value, UpdatedAt = Noon,
        };
        _db.LearnerSettings.AddRange(
            // Another spelling under an ID of its own never stands in for the reset row.
            Row("other-client-1", "korean", LearnerSettings.SessionMinutes, "45"),
            Row("other-client-2", "Korean", LearnerSettings.SessionMinutes, "30"),
            // The contract's ID, with a name or a value the list does not have.
            Row(SyncIds.LearnerSetting(OwnerA, "Korean", "quiz.unknown"), "Korean", "quiz.unknown", "true"),
            Row(SyncIds.LearnerSetting(OwnerA, "Korean", LearnerSettings.CurrentLevel), "Korean", LearnerSettings.CurrentLevel, "B1"),
            Row(SyncIds.LearnerSetting(OwnerA, "Chinese", LearnerSettings.SessionMinutes), "Chinese", LearnerSettings.SessionMinutes, "030"),
            Row(SyncIds.LearnerSetting(OwnerA, "", LearnerSettings.SessionMinutes), "", LearnerSettings.SessionMinutes, "30"),
            Row("blank-name", "Korean", " ", "30"),
            // The contract's ID with the language spelled another way is the same row.
            Row(SyncIds.LearnerSetting(OwnerA, "German", LearnerSettings.SessionMinutes), " german ", LearnerSettings.SessionMinutes, "45"));
        await _db.SaveChangesAsync();

        var values = await LoadAsync(OwnerA);

        Assert.Equal(["German"], values.LanguagesWithOwn(LearnerSettings.SessionMinutes));
        Assert.Equal("45", values.Own("German", LearnerSettings.SessionMinutes));
        Assert.Null(values.Own("Korean", LearnerSettings.SessionMinutes));
        Assert.Null(values.Own("Korean", LearnerSettings.CurrentLevel));
        Assert.Null(values.Own(LearnerSettings.AllLanguages, LearnerSettings.SessionMinutes));
    }

    [Fact]
    public async Task TwoLearners_NeverSeeOrChangeEachOthersSettings()
    {
        Assert.True(await SetAsync(OwnerA, "Korean", LearnerSettings.CurrentLevel, "topik:5"));
        Assert.True(await SetAsync(OwnerB, "Korean", LearnerSettings.CurrentLevel, "topik:1"));
        Assert.True(await SetAsync(OwnerB, "Korean", LearnerSettings.CurrentLevel, null, Noon.AddMinutes(1)));

        Assert.Equal("topik:5", (await LoadAsync(OwnerA)).Own("Korean", LearnerSettings.CurrentLevel));
        Assert.Null((await LoadAsync(OwnerB)).Own("Korean", LearnerSettings.CurrentLevel));
        Assert.Equal(2, await _db.LearnerSettings.CountAsync());
        Assert.NotEqual(
            SyncIds.LearnerSetting(OwnerA, "Korean", LearnerSettings.CurrentLevel),
            SyncIds.LearnerSetting(OwnerB, "Korean", LearnerSettings.CurrentLevel));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task AnAbsentOwner_ReadsNothingAndWritesNothing(string? owner)
    {
        Assert.True(await SetAsync(OwnerA, "Korean", LearnerSettings.CurrentLevel, "topik:5"));

        Assert.False(await SetAsync(owner, "Korean", LearnerSettings.CurrentLevel, "topik:1"));
        Assert.Null((await LoadAsync(owner)).Own("Korean", LearnerSettings.CurrentLevel));
        Assert.Equal(1, await _db.LearnerSettings.CountAsync());
    }

    [Theory]
    [InlineData("Korean", "quiz.unknown", "true")]              // not a listed setting
    [InlineData("Korean", LearnerSettings.CurrentLevel, "B1")]  // no scale
    [InlineData("Korean", LearnerSettings.CurrentLevel, "topik:7")]
    [InlineData("Korean", LearnerSettings.CurrentLevel, "hsk:3")]
    [InlineData("Korean", LearnerSettings.SessionMinutes, "25")]
    [InlineData("Korean", LearnerSettings.SessionMinutes, "twenty")]
    [InlineData("Korean", LearnerSettings.SessionMinutes, "030")]   // one spelling per value
    [InlineData("Korean", LearnerSettings.DisplayLanguage, "Korean")]
    [InlineData(null, LearnerSettings.SessionMinutes, "30")]
    [InlineData(" ", LearnerSettings.SessionMinutes, "30")]
    // The all-languages value of these settings is the profile's column, never a row.
    [InlineData(LearnerSettings.AllLanguages, LearnerSettings.SessionMinutes, "30")]
    [InlineData(LearnerSettings.AllLanguages, LearnerSettings.CurrentLevel, "cefr:B1")]
    public async Task WhatTheCatalogueDoesNotAllow_IsNotWritten(string? language, string name, string value)
    {
        Assert.False(await SetAsync(OwnerA, language, name, value));
        Assert.Equal(0, await _db.LearnerSettings.CountAsync());
    }

    [Fact]
    public void RowIdsMatchTheWrittenContract()
    {
        // docs/settings-by-language.md, "Row ID": every client builds the same ID.
        Assert.Equal("ls:5da45dc67dcb9e5c6f2d54e5c7cccb63", SyncIds.LearnerSetting("owner-1", "Korean", "level.current"));
        Assert.Equal("ls:5da45dc67dcb9e5c6f2d54e5c7cccb63", SyncIds.LearnerSetting("owner-1", " korean ", "level.current"));
        Assert.Equal("ls:c9bc3a253f287cc67991afa04f8ba723", SyncIds.LearnerSetting("owner-1", "Chinese", "display.language"));
        Assert.Equal("ls:db65ea2b384f03a1a46d4689b9035c36", SyncIds.LearnerSetting("owner-1", "", "session.minutes"));
        Assert.Throws<ArgumentException>(() => SyncIds.LearnerSetting(" ", "Korean", "level.current"));
        Assert.Throws<ArgumentException>(() => SyncIds.LearnerSetting("owner-1", "Korean", ""));
    }

    [Fact]
    public void LevelsAreStoredWithTheirScale_AndKoreanIsGradedOnTopik()
    {
        Assert.Equal(LanguageLevelScales.Topik, LanguageLevelScales.ScaleFor(" korean "));
        Assert.Equal(LanguageLevelScales.Cefr, LanguageLevelScales.ScaleFor("Chinese"));
        Assert.Equal(LanguageLevelScales.Cefr, LanguageLevelScales.ScaleFor(null));

        Assert.True(LanguageLevel.TryParse("cefr:B1", out var b1));
        Assert.Equal("cefr:B1", b1.Stored);
        Assert.Equal(new LanguageLevel("topik", "3"), LanguageLevelScales.OnScale(b1, LanguageLevelScales.Topik));
        Assert.Equal(new LanguageLevel("cefr", "C2"),
            LanguageLevelScales.OnScale(new LanguageLevel("topik", "6"), LanguageLevelScales.Cefr));
        Assert.Equal(b1, LanguageLevelScales.OnScale(b1, LanguageLevelScales.Cefr));
        Assert.Null(LanguageLevelScales.OnScale(b1, "hsk"));
        foreach (var refused in new[] { null, "", "B1", "cefr:", ":B1", "cefr:b1", "topik:0", "TOPIK:3" })
            Assert.False(LanguageLevel.TryParse(refused, out _));
    }

    [Theory]
    // profile display language, native, studied language => choice, culture
    [InlineData("Target", "English", "Korean", LearnerSettings.DisplayTarget, "ko")]
    [InlineData("Target", "English", "Chinese", LearnerSettings.DisplayTarget, "en")]   // no Chinese translation
    [InlineData("Korean", "English", "Korean", LearnerSettings.DisplayTarget, "ko")]
    [InlineData("Korean", "English", "Chinese", LearnerSettings.DisplayNative, "en")]
    [InlineData("English", "English", "Korean", LearnerSettings.DisplayNative, "en")]
    [InlineData("Korean", "Korean", "English", LearnerSettings.DisplayNative, "ko")]
    [InlineData("Korean", "Korean", "Korean", LearnerSettings.DisplayNative, "ko")]
    [InlineData(null, "English", "Korean", LearnerSettings.DisplayNative, "en")]
    [InlineData("English", "French", "Korean", LearnerSettings.DisplayNative, "en")]    // no French translation
    // A display language that is neither native nor studied has no place in the two-way choice.
    [InlineData("English", "Korean", "Japanese", LearnerSettings.DisplayNative, "ko")]
    public void TheProfilesDisplayLanguage_IsTheAllLanguagesChoice(
        string? profileDisplay, string native, string studied, string choice, string culture)
    {
        var settings = LearnerLanguageSettings.Resolve(LearnerSettingValues.Empty, studied, native, profileDisplay, 20);

        Assert.Equal((choice, false), (settings.DisplayLanguage, settings.DisplayLanguageIsOwn));
        Assert.Equal(culture, settings.InterfaceCulture(native));
    }

    [Fact]
    public async Task ALanguagesOwnDisplayChoice_ReplacesTheProfiles()
    {
        Assert.True(await SetAsync(OwnerA, "Korean", LearnerSettings.DisplayLanguage, LearnerSettings.DisplayTarget));
        var values = await LoadAsync(OwnerA);

        var korean = LearnerLanguageSettings.Resolve(values, "Korean", "English", "English", 20);
        var chinese = LearnerLanguageSettings.Resolve(values, "Chinese", "English", "English", 20);
        Assert.Equal((LearnerSettings.DisplayTarget, true, "ko"),
            (korean.DisplayLanguage, korean.DisplayLanguageIsOwn, korean.InterfaceCulture("English")));
        Assert.Equal((LearnerSettings.DisplayNative, false, "en"),
            (chinese.DisplayLanguage, chinese.DisplayLanguageIsOwn, chinese.InterfaceCulture("English")));
    }
}
