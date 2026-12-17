using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Api.Coach.Operations;
using SentenceStudio.Api.Coach.Operations.Handlers;
using SentenceStudio.Api.Coach.Persistence;
using SentenceStudio.Api.Coach.Tools;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Tests.Coach.Operations;

/// <summary>
/// "Set my level to TOPIK 3": one approval stores the learner's current level for the language
/// they are studying (docs/settings-by-language.md), where the quiz reads it, and one undo puts
/// back what that language had. The profile's old level column is not written, and no other
/// language and no other learner is touched.
/// </summary>
public sealed class CoachLevelChangeHandlerTests : IDisposable
{
    private const string Owner = "user-owner";
    private const string Other = "user-other";

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _provider;

    public CoachLevelChangeHandlerTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        var services = new ServiceCollection();
        services.AddDbContext<ApplicationDbContext>(opt => opt.UseSqlite(_connection));
        _provider = services.BuildServiceProvider();

        using var bootstrap = _provider.CreateScope();
        var db = bootstrap.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.Database.EnsureCreated();
        db.UserProfiles.AddRange(
            new UserProfile
            {
                Id = Owner, Name = "Owner", NativeLanguage = "English", TargetLanguage = "Korean",
                TargetLanguages = "Korean,Spanish", TargetCEFRLevel = "A1"
            },
            new UserProfile
            {
                Id = Other, Name = "Other", NativeLanguage = "English", TargetLanguage = "Korean",
                TargetLanguages = "Korean,Spanish", TargetCEFRLevel = "A1"
            });
        db.SaveChanges();
    }

    public void Dispose()
    {
        _provider.Dispose();
        _connection.Dispose();
    }

    private UserProfileRepository Profiles => new(_provider, NullLogger<UserProfileRepository>.Instance);

    // A fresh context per handler, as each request (approve, then undo) gets its own scope.
    private CoachPreferenceChangeHandler NewHandler() =>
        new(Profiles,
            new CoachWriteOwnership(_provider.CreateScope().ServiceProvider.GetRequiredService<ApplicationDbContext>()));

    private LearnerSettingsOverview SettingsOf(string userId) =>
        Profiles.GetLanguageSettingsAsync(userId).GetAwaiter().GetResult()!;

    private T Read<T>(Func<ApplicationDbContext, T> read)
    {
        using var scope = _provider.CreateScope();
        return read(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    /// <summary>How many per-language setting rows there are, for one learner or for everyone.</summary>
    private int SettingRows(string? userId = null) => Read(db =>
        db.LearnerSettings.AsNoTracking().Count(row => userId == null || row.UserProfileId == userId));

    private void Study(string userId, string language) => Read(db =>
    {
        db.UserProfiles.Single(p => p.Id == userId).TargetLanguage = language;
        return db.SaveChanges();
    });

    private static string Json(string value) =>
        System.Text.Json.JsonSerializer.Serialize(new CoachPreferenceChangeArgs("cefr_level", value), CoachNormalizedJson.Options);

    private async Task<(CoachWritePreview Preview, CoachWriteExecution Execution)> ApproveAsync(string value)
    {
        var preview = await NewHandler().PrepareAsync(Owner, Json(value), CancellationToken.None);
        var execution = await NewHandler().ExecuteAsync(Owner, preview.CanonicalArgumentsJson, CancellationToken.None);
        return (preview, execution);
    }

    [Fact]
    public async Task A_topik_level_is_stored_for_korean_and_the_quiz_reads_it_as_cefr()
    {
        var (preview, execution) = await ApproveAsync("TOPIK 3");

        preview.Summary.Should().Be("Change current level for Korean to TOPIK 3");
        preview.Lines.Should().Equal("Current level (Korean): (not set) → TOPIK 3");
        execution.Summary.Should().Be("Changed current level for Korean to TOPIK 3");

        var settings = SettingsOf(Owner);
        settings.Own.Own("Korean", LearnerSettings.CurrentLevel).Should().Be("topik:3");
        settings.Studied!.CurrentLevel.Should().Be(new LanguageLevel(LanguageLevelScales.Topik, "3"));
        settings.Studied!.CurrentCefr.Should().Be("B1", "the quiz chooses and writes sentences by CEFR level");
        settings.Studied!.GoalLevel.Should().BeNull("the level the learner is at is not a goal");
    }

    [Fact]
    public async Task A_cefr_level_is_stored_as_cefr_whatever_the_language()
    {
        var (preview, _) = await ApproveAsync("b1");

        preview.Lines.Should().Equal("Current level (Korean): (not set) → B1 (shown as TOPIK 3)");
        var settings = SettingsOf(Owner);
        settings.Own.Own("Korean", LearnerSettings.CurrentLevel).Should().Be("cefr:B1");
        settings.Studied!.CurrentCefr.Should().Be("B1");
    }

    [Fact]
    public async Task Only_the_studied_language_of_the_signed_in_learner_gets_the_level()
    {
        await ApproveAsync("TOPIK 4");

        SettingsOf(Owner).For("Spanish").CurrentLevel.Should().BeNull("a level belongs to one language");
        SettingsOf(Other).Studied!.CurrentLevel.Should().BeNull("another learner's level is their own");
        SettingRows(Other).Should().Be(0);
        SettingRows(Owner).Should().Be(1);
        Read(db => db.UserProfiles.AsNoTracking().Single(p => p.Id == Owner).TargetCEFRLevel)
            .Should().Be("A1", "the profile's old level column is no longer what anything reads");
    }

    [Fact]
    public async Task The_level_follows_the_language_being_studied()
    {
        Study(Owner, "Spanish");

        var (preview, _) = await ApproveAsync("B2");

        preview.Lines.Should().Equal("Current level (Spanish): (not set) → B2");
        SettingsOf(Owner).For("Spanish").CurrentLevel!.Value.Stored.Should().Be("cefr:B2");
        SettingsOf(Owner).For("Korean").CurrentLevel.Should().BeNull();
    }

    [Theory]
    [InlineData("topik:3")]
    [InlineData("TOPIK3")]
    [InlineData("topik level 3")]
    [InlineData("3")]
    [InlineData("3급")]
    [InlineData("토픽 3급")]
    public async Task Korean_takes_a_topik_level_however_it_is_written(string value)
    {
        await ApproveAsync(value);

        SettingsOf(Owner).Own.Own("Korean", LearnerSettings.CurrentLevel).Should().Be("topik:3");
    }

    [Theory]
    [InlineData("Korean", "TOPIK 7")]
    [InlineData("Korean", "TOPIK II")]
    [InlineData("Korean", "D1")]
    [InlineData("Korean", "cefr:3")]
    [InlineData("Korean", "topik:B1")]
    [InlineData("Korean", "advanced")]
    [InlineData("Spanish", "TOPIK 3")]
    [InlineData("Spanish", "3")]
    public async Task A_level_the_language_does_not_have_is_refused_and_nothing_is_stored(string language, string value)
    {
        Study(Owner, language);

        var act = () => NewHandler().PrepareAsync(Owner, Json(value), CancellationToken.None);

        var refusal = (await act.Should().ThrowAsync<CoachToolException>()).Which;
        refusal.Kind.Should().Be(CoachToolFailureKind.InvalidArgument);
        refusal.Reason.Should().StartWith("A level ");
        SettingRows().Should().Be(0);
    }

    [Fact]
    public async Task The_level_settings_already_shows_is_already_set()
    {
        await ApproveAsync("TOPIK 3");

        // Settings shows a Korean level on TOPIK, where B1 is TOPIK 3.
        var act = () => NewHandler().PrepareAsync(Owner, Json("B1"), CancellationToken.None);

        (await act.Should().ThrowAsync<CoachToolException>()).Which.Kind.Should().Be(CoachToolFailureKind.InvalidArgument);
        SettingsOf(Owner).Own.Own("Korean", LearnerSettings.CurrentLevel).Should().Be("topik:3");
    }

    [Fact]
    public async Task A_learner_studying_no_language_has_no_level_to_set()
    {
        Study(Owner, "");

        var act = () => NewHandler().PrepareAsync(Owner, Json("B1"), CancellationToken.None);

        (await act.Should().ThrowAsync<CoachToolException>()).Which.Kind.Should().Be(CoachToolFailureKind.InvalidArgument);
        SettingRows().Should().Be(0);
    }

    [Fact]
    public async Task One_undo_puts_back_the_level_the_language_had()
    {
        await ApproveAsync("TOPIK 2");
        var (preview, execution) = await ApproveAsync("TOPIK 4");
        preview.Lines.Should().Equal("Current level (Korean): TOPIK 2 → TOPIK 4");

        var undo = await NewHandler().UndoAsync(
            Owner, preview.CanonicalArgumentsJson, execution.PriorStateJson!, CancellationToken.None);

        SettingsOf(Owner).Own.Own("Korean", LearnerSettings.CurrentLevel).Should().Be("topik:2");
        undo.Summary.Should().Be("Put current level for Korean back to TOPIK 2");
        undo.Lines.Should().Equal("Current level (Korean): TOPIK 2");
    }

    [Fact]
    public async Task One_undo_leaves_a_language_that_had_no_level_with_none()
    {
        var (preview, execution) = await ApproveAsync("TOPIK 4");

        var undo = await NewHandler().UndoAsync(
            Owner, preview.CanonicalArgumentsJson, execution.PriorStateJson!, CancellationToken.None);

        SettingsOf(Owner).Studied!.CurrentLevel.Should().BeNull();
        SettingsOf(Owner).Studied!.CurrentCefr.Should().BeNull();
        undo.Lines.Should().Equal("Current level (Korean): (not set)");
    }

    [Fact]
    public async Task Undo_goes_to_the_language_the_change_was_for_whatever_is_studied_now()
    {
        var (preview, execution) = await ApproveAsync("TOPIK 4");
        Study(Owner, "Spanish");
        (await Profiles.SetLanguageSettingAsync(Owner, "Spanish", LearnerSettings.CurrentLevel, "cefr:A2"))
            .Should().BeTrue();

        await NewHandler().UndoAsync(
            Owner, preview.CanonicalArgumentsJson, execution.PriorStateJson!, CancellationToken.None);

        SettingsOf(Owner).For("Korean").CurrentLevel.Should().BeNull();
        SettingsOf(Owner).For("Spanish").CurrentLevel!.Value.Stored.Should().Be("cefr:A2");
    }

    [Fact]
    public async Task Undo_leaves_a_level_the_learner_changed_since()
    {
        var (preview, execution) = await ApproveAsync("TOPIK 4");
        (await Profiles.SetLanguageSettingAsync(Owner, "Korean", LearnerSettings.CurrentLevel, "topik:5"))
            .Should().BeTrue();

        var act = () => NewHandler().UndoAsync(
            Owner, preview.CanonicalArgumentsJson, execution.PriorStateJson!, CancellationToken.None);

        (await act.Should().ThrowAsync<CoachToolException>()).Which.Kind.Should().Be(CoachToolFailureKind.InvalidArgument);
        SettingsOf(Owner).Own.Own("Korean", LearnerSettings.CurrentLevel)
            .Should().Be("topik:5", "the learner's own later choice stands");
    }

    [Fact]
    public async Task An_approval_does_not_set_the_level_of_another_language_than_its_card_named()
    {
        var preview = await NewHandler().PrepareAsync(Owner, Json("B1"), CancellationToken.None);
        Study(Owner, "Spanish");

        var act = () => NewHandler().ExecuteAsync(Owner, preview.CanonicalArgumentsJson, CancellationToken.None);

        (await act.Should().ThrowAsync<CoachToolException>()).Which.Kind.Should().Be(CoachToolFailureKind.InvalidArgument);
        SettingRows().Should().Be(0, "the card said Korean");
    }

    [Fact]
    public async Task An_approval_that_names_no_language_sets_no_level()
    {
        var act = () => NewHandler().ExecuteAsync(Owner, Json("B1"), CancellationToken.None);

        (await act.Should().ThrowAsync<CoachToolException>()).Which.Kind.Should().Be(CoachToolFailureKind.InvalidArgument);
        SettingRows().Should().Be(0, "a level is written only for the language its card named");
    }

    [Fact]
    public async Task No_learner_means_no_read_and_no_write()
    {
        var act = () => NewHandler().ExecuteAsync(" ", Json("B1"), CancellationToken.None);

        (await act.Should().ThrowAsync<CoachToolException>()).Which.Kind.Should().Be(CoachToolFailureKind.Unauthorized);
        SettingRows().Should().Be(0);
    }
}
