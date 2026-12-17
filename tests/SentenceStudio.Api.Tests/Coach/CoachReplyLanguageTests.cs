using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Api.Coach.Application;
using SentenceStudio.Api.Tests.Coach.Operations;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Tests.Coach;

/// <summary>
/// Sam explains in the language the app shows (docs/settings-by-language.md): the app language
/// of the language being studied, its own choice or the one for all languages, so Sam and the
/// screen around it are never in two languages. Read for the signed-in learner alone.
/// </summary>
public sealed class CoachReplyLanguageTests : IDisposable
{
    private const string Owner = "user-owner";
    private const string Other = "user-other";

    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<ApplicationDbContext> _options;

    public CoachReplyLanguageTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();
        _options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_connection).Options;
        using var db = new ApplicationDbContext(_options);
        db.Database.EnsureCreated();
    }

    public void Dispose() => _connection.Dispose();

    private void Seed(string id, string native, string studied, string? display, string? studies = null)
    {
        using var db = new ApplicationDbContext(_options);
        db.UserProfiles.Add(new UserProfile
        {
            Id = id, Name = id, NativeLanguage = native, TargetLanguage = studied,
            TargetLanguages = studies ?? studied, DisplayLanguage = display
        });
        db.SaveChanges();
    }

    private void Study(string id, string language)
    {
        using var db = new ApplicationDbContext(_options);
        db.UserProfiles.Single(p => p.Id == id).TargetLanguage = language;
        db.SaveChanges();
    }

    private void SetOwnAppLanguage(string id, string language, string? choice)
    {
        using var db = new ApplicationDbContext(_options);
        LearnerSettingStore.SetAsync(
                db, id, language, LearnerSettings.DisplayLanguage, choice, DateTime.UtcNow, NullLogger.Instance)
            .GetAwaiter().GetResult().Should().BeTrue();
    }

    private async Task<CoachLanguageProfile> ResolveAsync(string? id)
    {
        await using var db = new ApplicationDbContext(_options);
        return await new CoachLanguageResolver(db, new FakeUserScope(id)).ResolveAsync();
    }

    [Fact]
    public async Task A_languages_own_app_language_is_the_language_sam_explains_in()
    {
        Seed(Owner, native: "English", studied: "Korean", display: "English", studies: "Korean,Chinese");
        (await ResolveAsync(Owner)).DisplayLanguageTag.Should().Be("en-US");

        // Korean alone is shown in the language studied; the profile still says English.
        SetOwnAppLanguage(Owner, "Korean", LearnerSettings.DisplayTarget);

        var korean = await ResolveAsync(Owner);
        korean.DisplayLanguageTag.Should().Be("ko-KR");
        korean.TargetLanguageTag.Should().Be("ko-KR");
        korean.NativeLanguageTag.Should().Be("en-US");

        Study(Owner, "Chinese");
        var chinese = await ResolveAsync(Owner);
        chinese.DisplayLanguageTag.Should().Be("en-US", "Chinese has no choice of its own and uses the one for all languages");
        chinese.TargetLanguageTag.Should().Be("zh-CN");
    }

    [Fact]
    public async Task A_languages_own_choice_of_the_native_language_wins_over_the_profiles_target()
    {
        Seed(Owner, native: "English", studied: "Korean", display: LearnerProfileOptions.DisplayLanguageSameAsTarget);
        (await ResolveAsync(Owner)).DisplayLanguageTag.Should().Be("ko-KR");

        SetOwnAppLanguage(Owner, "Korean", LearnerSettings.DisplayNative);

        (await ResolveAsync(Owner)).DisplayLanguageTag.Should().Be("en-US");
    }

    [Fact]
    public async Task Taking_a_languages_own_choice_away_goes_back_to_the_one_for_all_languages()
    {
        Seed(Owner, native: "English", studied: "Korean", display: "English");
        SetOwnAppLanguage(Owner, "Korean", LearnerSettings.DisplayTarget);
        (await ResolveAsync(Owner)).DisplayLanguageTag.Should().Be("ko-KR");

        SetOwnAppLanguage(Owner, "Korean", null);

        (await ResolveAsync(Owner)).DisplayLanguageTag.Should().Be("en-US");
    }

    /// <summary>
    /// Once a language holds a choice Sam follows the app, and the app shows English for a first
    /// language it is not translated into.
    /// </summary>
    [Fact]
    public async Task A_languages_own_choice_of_a_native_language_the_app_lacks_follows_the_app()
    {
        Seed(Owner, native: "Spanish", studied: "Korean", display: null);
        SetOwnAppLanguage(Owner, "Korean", LearnerSettings.DisplayNative);

        (await ResolveAsync(Owner)).DisplayLanguageTag.Should().Be("en-US");
    }

    /// <summary>
    /// The profile's display language names one language: it is shown while that language is
    /// studied and the native language is shown for the others, as the app itself does.
    /// </summary>
    [Fact]
    public async Task A_profile_that_names_one_studied_language_shows_it_for_that_language_alone()
    {
        Seed(Owner, native: "English", studied: "Korean", display: "Korean", studies: "Korean,Chinese");
        (await ResolveAsync(Owner)).DisplayLanguageTag.Should().Be("ko-KR");

        Study(Owner, "Chinese");

        (await ResolveAsync(Owner)).DisplayLanguageTag.Should().Be("en-US");
    }

    [Fact]
    public async Task A_learner_who_chose_no_app_language_is_answered_in_their_first_language()
    {
        Seed(Owner, native: "Spanish", studied: "Korean", display: null);

        (await ResolveAsync(Owner)).DisplayLanguageTag.Should().Be("es-ES");
    }

    [Fact]
    public async Task Another_learners_choice_is_never_read()
    {
        Seed(Owner, native: "English", studied: "Korean", display: "English");
        Seed(Other, native: "English", studied: "Korean", display: "English");
        SetOwnAppLanguage(Other, "Korean", LearnerSettings.DisplayTarget);

        (await ResolveAsync(Owner)).DisplayLanguageTag.Should().Be("en-US");
        (await ResolveAsync(Other)).DisplayLanguageTag.Should().Be("ko-KR");
    }

    [Fact]
    public async Task A_learner_with_no_profile_gets_the_fallback()
    {
        Seed(Other, native: "Korean", studied: "English", display: "Korean");

        (await ResolveAsync(Owner)).Should().Be(CoachLanguageProfile.Default);
    }
}
