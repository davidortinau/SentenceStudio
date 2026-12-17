using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Api.Coach.Operations;
using SentenceStudio.Api.Coach.Operations.Handlers;
using SentenceStudio.Api.Coach.Persistence;
using SentenceStudio.Api.Coach.Tools;
using SentenceStudio.Data;
using SentenceStudio.Contracts.Coach;
using SentenceStudio.Contracts.Coach.Intent;
using SentenceStudio.Contracts.Plans;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Tests.Coach.Operations;

/// <summary>
/// "Increase to 45 minutes from now on" (Captain, 2026-11-17): one approval saves the session
/// length and resizes today's plan; one undo puts both back. Only the profile's own lengths are
/// accepted, and only the signed-in learner's row is written.
/// <para>
/// A study language can hold its own length (docs/settings-by-language.md). The change goes
/// where a change made in Settings would: the studied language's own value for a learner with
/// two or more languages, or one whose language already has its own, and the value for all
/// languages otherwise.
/// </para>
/// </summary>
public sealed class CoachSessionMinutesHandlerTests : IDisposable
{
    private const string Owner = "user-owner";
    private const string Other = "user-other";

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _provider;
    private readonly ApplicationDbContext _db;
    private readonly FakePlanService _plans = new(DateOnly.FromDateTime(DateTime.UtcNow));

    public CoachSessionMinutesHandlerTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        var services = new ServiceCollection();
        services.AddDbContext<ApplicationDbContext>(opt =>
            opt.UseSqlite(_connection)
               .ConfigureWarnings(w => w.Ignore(
                   Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning)));
        _provider = services.BuildServiceProvider();

        using (var bootstrap = _provider.CreateScope())
        {
            var db = bootstrap.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Database.EnsureCreated();
            db.UserProfiles.AddRange(
                new UserProfile { Id = Owner, Name = "Owner", PreferredSessionMinutes = 20, TargetLanguage = "Korean" },
                new UserProfile { Id = Other, Name = "Other", PreferredSessionMinutes = 20, TargetLanguage = "Korean" });
            db.SaveChanges();
        }

        _db = _provider.CreateScope().ServiceProvider.GetRequiredService<ApplicationDbContext>();
    }

    public void Dispose()
    {
        _provider.Dispose();
        _connection.Dispose();
    }

    // A fresh context per handler, as each request (approve, then undo) gets its own scope.
    private CoachPreferenceChangeHandler NewHandler(IPlanService? plans) =>
        new(new UserProfileRepository(_provider, NullLogger<UserProfileRepository>.Instance),
            new CoachWriteOwnership(_provider.CreateScope().ServiceProvider.GetRequiredService<ApplicationDbContext>()), plans);

    private int MinutesOf(string userId)
    {
        using var scope = _provider.CreateScope();
        return scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .UserProfiles.AsNoTracking().Single(p => p.Id == userId).PreferredSessionMinutes;
    }

    private UserProfileRepository Profiles => new(_provider, NullLogger<UserProfileRepository>.Instance);

    private LearnerSettingsOverview SettingsOf(string userId) =>
        Profiles.GetLanguageSettingsAsync(userId).GetAwaiter().GetResult()!;

    private int LearnerSettingRowsOf(string userId)
    {
        using var scope = _provider.CreateScope();
        return scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .LearnerSettings.AsNoTracking().Count(row => row.UserProfileId == userId);
    }

    /// <summary>A second study language: a change is then the studied language's own.</summary>
    private void StudyAlso(string userId, string languages)
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.UserProfiles.Single(p => p.Id == userId).TargetLanguages = languages;
        db.SaveChanges();
    }

    private static string Json(string setting, string value) =>
        System.Text.Json.JsonSerializer.Serialize(new CoachPreferenceChangeArgs(setting, value), CoachNormalizedJson.Options);

    [Fact]
    public async Task One_approval_saves_the_length_and_resizes_todays_plan()
    {
        var handler = NewHandler(_plans);

        var preview = await handler.PrepareAsync(Owner, Json("session_minutes", "45"), CancellationToken.None);
        preview.Lines.Should().Contain(l => l.Contains("resized to 45 minutes"));

        var execution = await handler.ExecuteAsync(Owner, Json("session_minutes", "45"), CancellationToken.None);

        MinutesOf(Owner).Should().Be(45);
        MinutesOf(Other).Should().Be(20, "only the signed-in learner's row is written");
        _plans.ApplyCallCount.Should().Be(1);
        _plans.LastAppliedConstraints!.AvailableMinutes.Should().Be(45);
        execution.Lines.Should().Contain(l => l.StartsWith("Today’s Plan:"));
    }

    [Fact]
    public async Task One_undo_puts_back_the_length_and_the_plan()
    {
        var handler = NewHandler(_plans);
        var args = Json("session_minutes", "45");
        var execution = await handler.ExecuteAsync(Owner, args, CancellationToken.None);

        var undo = await NewHandler(_plans).UndoAsync(Owner, args, execution.PriorStateJson!, CancellationToken.None);

        MinutesOf(Owner).Should().Be(20);
        _plans.UndoCallCount.Should().Be(1);
        undo.Lines.Should().Contain("Today’s Plan is back as it was.");
    }

    [Fact]
    public async Task With_no_plan_today_only_the_length_changes()
    {
        _plans.SetItems([]);
        var handler = NewHandler(_plans);

        var execution = await handler.ExecuteAsync(Owner, Json("session_minutes", "30"), CancellationToken.None);

        MinutesOf(Owner).Should().Be(30);
        _plans.ApplyCallCount.Should().Be(0);
        execution.Lines.Should().ContainSingle();
    }

    [Fact]
    public async Task A_plan_that_cannot_be_resized_keeps_the_saved_length_and_says_so()
    {
        var handler = NewHandler(new ThrowingPlans(_plans));

        var execution = await handler.ExecuteAsync(Owner, Json("session_minutes", "45"), CancellationToken.None);

        MinutesOf(Owner).Should().Be(45);
        execution.Lines.Should().Contain("Today\u2019s Plan is unchanged.");
        execution.PriorStateJson.Should().NotBeNull("undo stays offered for the saved setting");
    }

    [Fact]
    public async Task Undo_leaves_a_length_the_learner_changed_since()
    {
        var handler = NewHandler(_plans);
        var args = Json("session_minutes", "45");
        var execution = await handler.ExecuteAsync(Owner, args, CancellationToken.None);
        using (var scope = _provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.UserProfiles.Single(p => p.Id == Owner).PreferredSessionMinutes = 30;
            db.SaveChanges();
        }

        var act = () => NewHandler(_plans).UndoAsync(Owner, args, execution.PriorStateJson!, CancellationToken.None);

        await act.Should().ThrowAsync<Exception>();
        MinutesOf(Owner).Should().Be(30, "the learner's own later choice stands");
        _plans.UndoCallCount.Should().Be(0);
    }

    [Fact]
    public async Task With_one_study_language_the_length_is_the_one_for_all_languages()
    {
        var handler = NewHandler(_plans);

        var preview = await handler.PrepareAsync(Owner, Json("session_minutes", "45"), CancellationToken.None);
        await handler.ExecuteAsync(Owner, preview.CanonicalArgumentsJson, CancellationToken.None);

        preview.Lines[0].Should().Be("Session length: 20 \u2192 45");
        preview.Lines.Should().NotContain(l => l.StartsWith("Only for"));
        MinutesOf(Owner).Should().Be(45);
        LearnerSettingRowsOf(Owner).Should().Be(0, "the value for all languages is the profile's own column");
        SettingsOf(Owner).Studied!.SessionMinutes.Should().Be(45);
        SettingsOf(Owner).Studied!.SessionMinutesIsOwn.Should().BeFalse();
    }

    [Fact]
    public async Task With_two_study_languages_the_length_is_the_studied_languages_own()
    {
        StudyAlso(Owner, "Korean,Chinese");
        StudyAlso(Other, "Korean,Chinese");
        var handler = NewHandler(_plans);

        var preview = await handler.PrepareAsync(Owner, Json("session_minutes", "45"), CancellationToken.None);
        var execution = await handler.ExecuteAsync(Owner, preview.CanonicalArgumentsJson, CancellationToken.None);

        preview.Summary.Should().Be("Change session length for Korean to 45");
        preview.Lines[0].Should().Be("Session length (Korean): 20 \u2192 45");
        preview.Lines.Should().Contain("Only for Korean. All languages stays at 20 minutes.");
        execution.Summary.Should().Be("Changed session length for Korean to 45");

        var settings = SettingsOf(Owner);
        settings.Studied!.SessionMinutes.Should().Be(45, "the plan is made for the studied language's length");
        settings.Studied!.SessionMinutesIsOwn.Should().BeTrue();
        settings.For("Chinese").SessionMinutes.Should().Be(20, "another language keeps the length for all languages");
        MinutesOf(Owner).Should().Be(20, "the value for all languages is not the one that changed");
        _plans.LastAppliedConstraints!.AvailableMinutes.Should().Be(45);

        MinutesOf(Other).Should().Be(20);
        LearnerSettingRowsOf(Other).Should().Be(0, "only the signed-in learner's rows are written");
        SettingsOf(Other).Studied!.SessionMinutes.Should().Be(20);
    }

    [Fact]
    public async Task A_language_that_already_has_its_own_length_keeps_its_own()
    {
        (await Profiles.SetLanguageSettingAsync(Owner, "Korean", LearnerSettings.SessionMinutes, "10")).Should().BeTrue();
        var handler = NewHandler(_plans);

        var preview = await handler.PrepareAsync(Owner, Json("session_minutes", "30"), CancellationToken.None);
        await handler.ExecuteAsync(Owner, preview.CanonicalArgumentsJson, CancellationToken.None);

        preview.Lines[0].Should().Be("Session length (Korean): 10 \u2192 30");
        SettingsOf(Owner).Studied!.SessionMinutes.Should().Be(30);
        MinutesOf(Owner).Should().Be(20, "a change to the profile's length would not have reached the plan");
    }

    [Fact]
    public async Task The_length_in_effect_is_the_one_that_is_already_set()
    {
        (await Profiles.SetLanguageSettingAsync(Owner, "Korean", LearnerSettings.SessionMinutes, "45")).Should().BeTrue();

        var same = () => NewHandler(_plans).PrepareAsync(Owner, Json("session_minutes", "45"), CancellationToken.None);
        var profiles = await NewHandler(_plans).PrepareAsync(Owner, Json("session_minutes", "20"), CancellationToken.None);

        (await same.Should().ThrowAsync<CoachToolException>("Korean's own 45 is in effect, whatever the profile holds")).Which.Kind.Should().Be(CoachToolFailureKind.InvalidArgument);
        profiles.Lines[0].Should().Be("Session length (Korean): 45 \u2192 20");
    }

    [Fact]
    public async Task One_undo_takes_a_languages_own_length_away_again()
    {
        StudyAlso(Owner, "Korean,Chinese");
        var preview = await NewHandler(_plans).PrepareAsync(Owner, Json("session_minutes", "45"), CancellationToken.None);
        var execution = await NewHandler(_plans)
            .ExecuteAsync(Owner, preview.CanonicalArgumentsJson, CancellationToken.None);

        var undo = await NewHandler(_plans).UndoAsync(
            Owner, preview.CanonicalArgumentsJson, execution.PriorStateJson!, CancellationToken.None);

        var settings = SettingsOf(Owner);
        settings.Studied!.SessionMinutes.Should().Be(20);
        settings.Studied!.SessionMinutesIsOwn.Should().BeFalse("Korean had no length of its own before");
        undo.Summary.Should().Be("Put session length for Korean back to 20");
        undo.Lines.Should().Contain("Korean uses the length for all languages again.");
        undo.Lines.Should().Contain("Today\u2019s Plan is back as it was.");
        _plans.UndoCallCount.Should().Be(1);
    }

    [Fact]
    public async Task One_undo_puts_back_the_length_a_language_had_of_its_own()
    {
        (await Profiles.SetLanguageSettingAsync(Owner, "Korean", LearnerSettings.SessionMinutes, "10")).Should().BeTrue();
        var preview = await NewHandler(_plans).PrepareAsync(Owner, Json("session_minutes", "45"), CancellationToken.None);
        var execution = await NewHandler(_plans)
            .ExecuteAsync(Owner, preview.CanonicalArgumentsJson, CancellationToken.None);

        var undo = await NewHandler(_plans).UndoAsync(
            Owner, preview.CanonicalArgumentsJson, execution.PriorStateJson!, CancellationToken.None);

        SettingsOf(Owner).Studied!.SessionMinutes.Should().Be(10);
        SettingsOf(Owner).Studied!.SessionMinutesIsOwn.Should().BeTrue();
        undo.Lines[0].Should().Be("Session length (Korean): 10");
    }

    [Fact]
    public async Task Undo_leaves_a_languages_own_length_the_learner_changed_since()
    {
        StudyAlso(Owner, "Korean,Chinese");
        var preview = await NewHandler(_plans).PrepareAsync(Owner, Json("session_minutes", "45"), CancellationToken.None);
        var execution = await NewHandler(_plans)
            .ExecuteAsync(Owner, preview.CanonicalArgumentsJson, CancellationToken.None);
        (await Profiles.SetLanguageSettingAsync(Owner, "Korean", LearnerSettings.SessionMinutes, "30")).Should().BeTrue();

        var act = () => NewHandler(_plans).UndoAsync(
            Owner, preview.CanonicalArgumentsJson, execution.PriorStateJson!, CancellationToken.None);

        (await act.Should().ThrowAsync<CoachToolException>()).Which.Kind.Should().Be(CoachToolFailureKind.InvalidArgument);
        SettingsOf(Owner).Studied!.SessionMinutes.Should().Be(30, "the learner's own later choice stands");
        _plans.UndoCallCount.Should().Be(0);
    }

    [Fact]
    public async Task An_approval_does_not_write_to_another_store_than_its_card_named()
    {
        // The card said the length for all languages; the learner then took up a second language,
        // so the same request would now be Korean's own.
        var preview = await NewHandler(_plans).PrepareAsync(Owner, Json("session_minutes", "45"), CancellationToken.None);
        StudyAlso(Owner, "Korean,Chinese");

        var act = () => NewHandler(_plans).ExecuteAsync(Owner, preview.CanonicalArgumentsJson, CancellationToken.None);

        (await act.Should().ThrowAsync<CoachToolException>()).Which.Kind.Should().Be(CoachToolFailureKind.InvalidArgument);
        MinutesOf(Owner).Should().Be(20);
        LearnerSettingRowsOf(Owner).Should().Be(0);
        _plans.ApplyCallCount.Should().Be(0);
    }

    [Fact]
    public async Task An_approval_does_not_write_to_another_language_than_its_card_named()
    {
        StudyAlso(Owner, "Korean,Chinese");
        var preview = await NewHandler(_plans).PrepareAsync(Owner, Json("session_minutes", "45"), CancellationToken.None);
        using (var scope = _provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.UserProfiles.Single(p => p.Id == Owner).TargetLanguage = "Chinese";
            db.SaveChanges();
        }

        var act = () => NewHandler(_plans).ExecuteAsync(Owner, preview.CanonicalArgumentsJson, CancellationToken.None);

        (await act.Should().ThrowAsync<CoachToolException>()).Which.Kind.Should().Be(CoachToolFailureKind.InvalidArgument);
        LearnerSettingRowsOf(Owner).Should().Be(0, "neither Korean nor Chinese was given a length");
    }

    /// <summary>
    /// A card made before a language could hold its own length named the length for all
    /// languages. It still does exactly that, and never becomes a language's own.
    /// </summary>
    [Fact]
    public async Task An_approval_that_names_no_store_writes_the_length_for_all_languages_or_nothing()
    {
        await NewHandler(_plans).ExecuteAsync(Owner, Json("session_minutes", "45"), CancellationToken.None);
        MinutesOf(Owner).Should().Be(45);

        StudyAlso(Other, "Korean,Chinese");
        var act = () => NewHandler(_plans).ExecuteAsync(Other, Json("session_minutes", "45"), CancellationToken.None);

        (await act.Should().ThrowAsync<CoachToolException>()).Which.Kind.Should().Be(CoachToolFailureKind.InvalidArgument);
        MinutesOf(Other).Should().Be(20);
        LearnerSettingRowsOf(Other).Should().Be(0);
    }

    [Fact]
    public async Task An_undo_record_from_before_languages_had_their_own_length_still_puts_the_length_back()
    {
        var args = Json("session_minutes", "45");
        await NewHandler(_plans).ExecuteAsync(Owner, args, CancellationToken.None);
        var recordedThen = System.Text.Json.JsonSerializer.Serialize(
            new { Setting = "session_minutes", Value = "20" }, CoachNormalizedJson.Options);

        var undo = await NewHandler(_plans).UndoAsync(Owner, args, recordedThen, CancellationToken.None);

        MinutesOf(Owner).Should().Be(20);
        undo.Summary.Should().Be("Put session length back to 20");
    }

    [Fact]
    public async Task A_learner_studying_no_language_changes_the_length_for_all_languages()
    {
        using (var scope = _provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var profile = db.UserProfiles.Single(p => p.Id == Owner);
            profile.TargetLanguage = "";
            profile.TargetLanguages = "Korean,Chinese";
            db.SaveChanges();
        }

        var preview = await NewHandler(_plans).PrepareAsync(Owner, Json("session_minutes", "45"), CancellationToken.None);
        await NewHandler(_plans).ExecuteAsync(Owner, preview.CanonicalArgumentsJson, CancellationToken.None);

        preview.Lines[0].Should().Be("Session length: 20 \u2192 45");
        MinutesOf(Owner).Should().Be(45);
        LearnerSettingRowsOf(Owner).Should().Be(0);
    }

    [Fact]
    public async Task Undoing_the_length_for_all_languages_says_when_the_studied_language_has_its_own_since()
    {
        var preview = await NewHandler(_plans).PrepareAsync(Owner, Json("session_minutes", "45"), CancellationToken.None);
        var execution = await NewHandler(_plans)
            .ExecuteAsync(Owner, preview.CanonicalArgumentsJson, CancellationToken.None);
        (await Profiles.SetLanguageSettingAsync(Owner, "Korean", LearnerSettings.SessionMinutes, "30")).Should().BeTrue();

        var undo = await NewHandler(_plans).UndoAsync(
            Owner, preview.CanonicalArgumentsJson, execution.PriorStateJson!, CancellationToken.None);

        MinutesOf(Owner).Should().Be(20);
        SettingsOf(Owner).Studied!.SessionMinutes.Should().Be(30, "Korean's own length is not the one that was undone");
        undo.Lines[0].Should().Be("Session length: 20");
        undo.Lines.Should().Contain("Korean keeps its own length of 30 minutes.");
    }

    [Fact]
    public async Task The_language_and_store_the_model_names_are_not_the_ones_used()
    {
        var sent = System.Text.Json.JsonSerializer.Serialize(
            new CoachPreferenceChangeArgs("session_minutes", "45", "Chinese", "language"), CoachNormalizedJson.Options);

        var preview = await NewHandler(_plans).PrepareAsync(Owner, sent, CancellationToken.None);
        await NewHandler(_plans).ExecuteAsync(Owner, preview.CanonicalArgumentsJson, CancellationToken.None);

        preview.Lines[0].Should().Be("Session length: 20 \u2192 45");
        MinutesOf(Owner).Should().Be(45);
        LearnerSettingRowsOf(Owner).Should().Be(0, "the application decides the language and the store");
    }

    [Theory]
    [InlineData("45 minute sessions", CoachWriteChangeKind.SettingChange, true)]
    [InlineData("매일 30분", CoachWriteChangeKind.SettingChange, true)]
    [InlineData("I like K-dramas", CoachWriteChangeKind.SettingChange, false)]
    [InlineData("45 minute sessions", CoachWriteChangeKind.VocabularyAdd, false)]
    public void Only_a_memory_of_the_same_session_length_is_dropped(string goal, CoachWriteChangeKind kind, bool dropped)
    {
        var proposal = new CoachMemoryProposalIntent { Kind = CoachProposedMemoryKind.PersistentStudyGoal, StudyGoalText = goal };

        SentenceStudio.Api.Coach.Application.CoachSessionService.DuplicatesSessionLengthSetting(proposal, kind)
            .Should().Be(dropped);
    }

    [Theory]
    [InlineData("25")]
    [InlineData("180")]
    [InlineData("forty-five")]
    public async Task A_length_the_profile_screen_does_not_offer_is_refused(string value)
    {
        var act = () => NewHandler(_plans).PrepareAsync(Owner, Json("session_minutes", value), CancellationToken.None);

        await act.Should().ThrowAsync<Exception>();
        MinutesOf(Owner).Should().Be(20);
    }

    [Theory]
    [InlineData("target_language", "German")]
    [InlineData("display_language", "Korean")]
    [InlineData("quiz_show_text_with_photo", "true")]
    public async Task Every_other_setting_is_still_refused(string setting, string value)
    {
        var act = () => NewHandler(_plans).ExecuteAsync(Owner, Json(setting, value), CancellationToken.None);

        await act.Should().ThrowAsync<Exception>();
    }

    /// <summary>Today's plan as the fake has it, with every resize failing.</summary>
    private sealed class ThrowingPlans(FakePlanService inner) : IPlanService
    {
        public Task<PlanSnapshot> GetTodaySnapshotAsync(CancellationToken ct = default) => inner.GetTodaySnapshotAsync(ct);
        public Task<PlanRevisionResult> ApplyCoachConstraintsAsync(CoachPlanRevisionRequest request, CancellationToken ct = default) =>
            throw new InvalidOperationException("planner unavailable");
        public Task<TodaysPlanDto?> GetTodayAsync(CancellationToken ct = default) => inner.GetTodayAsync(ct);
        public Task<TodaysPlanDto> GenerateTodayAsync(GenerateTodaysPlanRequest request, CancellationToken ct = default) => inner.GenerateTodayAsync(request, ct);
        public Task<bool> UpdateProgressAsync(DateOnly planDate, string planItemId, int minutesSpent, CancellationToken ct = default) => inner.UpdateProgressAsync(planDate, planItemId, minutesSpent, ct);
        public Task<PlanItemDto?> MarkCompleteAsync(DateOnly planDate, string planItemId, int minutesSpent, CancellationToken ct = default) => inner.MarkCompleteAsync(planDate, planItemId, minutesSpent, ct);
        public Task ResetTodayAsync(CancellationToken ct = default) => inner.ResetTodayAsync(ct);
        public Task<TodaysPlanDto?> RegenerateTodayAsync(CancellationToken ct = default) => inner.RegenerateTodayAsync(ct);
        public Task<PlanPreviewResult> PreviewPlanAsync(PlanConstraints? constraints, CancellationToken ct = default) => inner.PreviewPlanAsync(constraints, ct);
        public Task<PlanPreviewResult> PreviewPlanAsync(PlanConstraints? constraints, IReadOnlyList<string>? focusVocabularyWordIds, CancellationToken ct = default) => inner.PreviewPlanAsync(constraints, focusVocabularyWordIds, ct);
        public Task<PlanRevisionResult> UndoCoachRevisionAsync(CoachPlanUndoRequest request, CancellationToken ct = default) => inner.UndoCoachRevisionAsync(request, ct);
    }
}
