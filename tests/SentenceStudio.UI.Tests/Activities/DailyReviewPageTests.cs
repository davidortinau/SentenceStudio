using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Services.Timer;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebUI.Services;
using SentenceStudio.WebUI.Shared.DailyReview;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// The web and MAUI Daily Review, quick pass and Conjugation page over the real runner and the real
/// EF store on scratch SQLite with two learners; the grader, the recorder and the timer's rows are
/// stand-ins. The rules themselves are tested with the runner.
/// </summary>
public sealed class DailyReviewPageTests
{
    private const string Owner = ActivityPageFixture.OwnerA;
    private const string Other = ActivityPageFixture.OwnerB;
    private static readonly BlazorLocalizationService Text = new();
    private readonly Help _help = new();
    private readonly Recorder _recorder = new();
    private readonly FailingSaves _saves = new();
    private readonly Rows _rows = (Rows)(object)DispatchProxy.Create<IProgressService, Rows>();

    [Fact]
    public async Task ASession_RunsToItsEnd_SavesItsAnswersAndVisits_AndScoresNothing()
    {
        await using var fixture = await CreateAsync();
        var before = await fixture.RowsAsync<VocabularyProgress>();
        var (id, page) = await OpenAsync(fixture);

        Shows(fixture, id, Format("DailyReview_ComingBack", 2));
        Shows(fixture, id, "듣다");
        await ClickAsync(fixture, id, "daily-review-start");
        var steps = await FinishAsync(fixture, id, page);

        steps.Should().StartWith([DailyReviewStepKind.Recall, DailyReviewStepKind.Sentence])
            .And.Contain([DailyReviewStepKind.Meaning, DailyReviewStepKind.Say, DailyReviewStepKind.Offer]);
        Shows(fixture, id, Text["DailyReview_FinishTitle"]);
        Shows(fixture, id, Text["DailyReview_WhenTomorrow"]);
        var answers = await fixture.RowsAsync<DailyReviewAnswer>();
        answers.Should().OnlyContain(answer => answer.UserProfileId == Owner).And.Contain(answer => answer.Kind == "mix");
        (await fixture.RowsAsync<DailyReviewWord>()).Where(row => row.UserProfileId == Owner).Should().HaveCount(3, "the new pick is a row now");
        (await fixture.RowsAsync<ActivitySession>()).Should().ContainSingle(row => row.UserId == Owner)
            .Which.Status.Should().Be(ActivitySessionStatus.Completed);
        (await fixture.RowsAsync<VocabularyProgress>()).Should().BeEquivalentTo(before, "nothing here is scored");
        (await fixture.RowsAsync<VocabularyLearningContext>()).Should().HaveCount(3, "the misses the day was seeded with");
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task NoReturningWord_IsOnThePageBeforeItIsRecalled_NotEvenInAccessibleText()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await OpenAsync(fixture);
        string[] returning = ["익숙", "날씨"];

        fixture.Renderer.Everything(id).Should().NotContainAny(returning);
        await ClickAsync(fixture, id, "daily-review-start");

        while (Runner(page).Session!.Current is { Stage: DailyReviewStage.Returning, Kind: DailyReviewStepKind.Recall } step)
        {
            var hidden = returning.Single(word => step.Word.StartsWith(word, StringComparison.Ordinal));
            fixture.Renderer.Everything(id).Should().NotContain(hidden, "its meaning is asked with");
            Has(fixture, id, "daily-review-hear").Should().BeFalse("hearing it would answer the question");
            await TypeAsync(fixture, id, step.Answers[0]);
            Shows(fixture, id, step.Word);
            await ClickAsync(fixture, id, "daily-review-next");
            await TypeAsync(fixture, id, step.Answers[0] + " 좋아요");
            await ClickAsync(fixture, id, "daily-review-next");
        }
    }

    [Fact]
    public async Task AMissedAnswer_IsTypedOnce_BeforeGoingOn_AndIWasCorrectIsOffered()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await OpenAsync(fixture);
        await ClickAsync(fixture, id, "daily-review-start");
        var step = Runner(page).Session!.Current!;

        await TypeAsync(fixture, id, "가방");

        Shows(fixture, id, Format("DailyReview_AnswerIs", step.Answers[0]));
        Shows(fixture, id, Text["DailyReview_TypeTheAnswer"]);
        Has(fixture, id, "daily-review-next").Should().BeFalse();
        Has(fixture, id, "daily-review-override").Should().BeTrue();
        await TypeAsync(fixture, id, "가방");
        Has(fixture, id, "daily-review-next").Should().BeFalse("that is still not the word");
        await TypeAsync(fixture, id, step.Answers[0]);
        await ClickAsync(fixture, id, "daily-review-next");

        Runner(page).Session!.Current!.Kind.Should().Be(DailyReviewStepKind.Sentence);
        var answer = (await fixture.RowsAsync<DailyReviewAnswer>()).Should().ContainSingle().Subject;
        (answer.WasCorrect, answer.UserInput).Should().Be((false, "가방"));
    }

    [Fact]
    public async Task ASentenceNobodyCouldGrade_SaysSo_AndOneWithoutTheWordIsSentBackOnce()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await OpenAsync(fixture);
        await ClickAsync(fixture, id, "daily-review-start");
        var word = Runner(page).Session!.Current!.Answers[0];
        await TypeAsync(fixture, id, word);
        await ClickAsync(fixture, id, "daily-review-next");

        await TypeAsync(fixture, id, "커피가 맛있어요");
        Shows(fixture, id, Text["DailyReview_NotInThereBody"]);
        Has(fixture, id, "daily-review-input").Should().BeTrue();
        _help.Sentences.Should().BeEmpty();

        _help.Grade = DailyReviewSentenceGrade.Unavailable;
        await TypeAsync(fixture, id, word + " 좋아요");
        Shows(fixture, id, Text["DailyReview_NotGradedBody"]);
        await ClickAsync(fixture, id, "daily-review-next");

        (await fixture.RowsAsync<DailyReviewAnswer>()).Single(answer => answer.Step == nameof(DailyReviewStepKind.Sentence))
            .WasCorrect.Should().BeNull();
    }

    [Fact]
    public async Task ASentenceTheGraderFindsNoWordIn_IsSentBackOnce_ThenCounts()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await OpenAsync(fixture);
        await ClickAsync(fixture, id, "daily-review-start");
        var word = Runner(page).Session!.Current!.Answers[0];
        await TypeAsync(fixture, id, word);
        await ClickAsync(fixture, id, "daily-review-next");
        _help.Grade = new(false, null, null, WordMissing: true);

        await TypeAsync(fixture, id, word + " 좋아요");
        Shows(fixture, id, Text["DailyReview_NotInThereBody"]);
        Attribute(fixture, id, "daily-review-input", "value").Should().Be(word + " 좋아요");
        await TypeAsync(fixture, id, word + " 좋아요");

        Shows(fixture, id, Format("DailyReview_NotUsedRight", word));
    }

    [Fact]
    public async Task OpeningAndLeaving_WritesNoSession()
    {
        await using var fixture = await CreateAsync();
        var (_, page) = await OpenAsync(fixture);

        await fixture.Renderer.InvokeAsync(page, "GoBackAsync");

        (await fixture.RowsAsync<ActivitySession>()).Should().BeEmpty();
        fixture.Navigation.Visited.Should().Equal("/");
    }

    [Fact]
    public async Task Back_WorksWhileASentenceIsGraded_AndTheStepIsThereAgain()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await OpenAsync(fixture);
        await ClickAsync(fixture, id, "daily-review-start");
        var word = Runner(page).Session!.Current!.Answers[0];
        await TypeAsync(fixture, id, word);
        await ClickAsync(fixture, id, "daily-review-next");
        _help.Hold = new();
        await fixture.Renderer.ChangeElementAsync(id, "daily-review-input", word + " 좋아요", "oninput");
        var grading = fixture.Renderer.ChangeElementAsync(id, "daily-review-form", null, "onsubmit");
        Shows(fixture, id, Text["DailyReview_Grading"]);

        await fixture.Renderer.InvokeAsync(page, "GoBackAsync").WaitAsync(TimeSpan.FromSeconds(5));

        fixture.Navigation.Visited.Should().Equal("/");
        await grading.WaitAsync(TimeSpan.FromSeconds(5));
        fixture.Toasts.Should().BeEmpty();
        var (again, reopened) = await OpenAsync(fixture);
        Runner(reopened).Session!.Current!.Kind.Should().Be(DailyReviewStepKind.Sentence);
        Attribute(fixture, again, "daily-review-input", "value").Should().Be(word + " 좋아요", "what was typed is kept");
    }

    [Fact]
    public async Task WhatIsTyped_IsSavedAMomentAfterTheLastLetter()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await OpenAsync(fixture);
        Members.Set(page, "DraftDelay", TimeSpan.Zero);
        await ClickAsync(fixture, id, "daily-review-start");

        await fixture.Renderer.ChangeElementAsync(id, "daily-review-input", "익숙", "oninput");

        await UntilAsync(async () => (await fixture.RowsAsync<ActivitySession>()).Single().StateJson.Contains("\\uC775\\uC219", StringComparison.OrdinalIgnoreCase)
            || (await fixture.RowsAsync<ActivitySession>()).Single().StateJson.Contains("익숙\"", StringComparison.Ordinal));
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task AFailedSave_IsShown_TheLearnerGoesOn_AndRetrySendsEverything()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await OpenAsync(fixture);
        await ClickAsync(fixture, id, "daily-review-start");
        var word = Runner(page).Session!.Current!.Answers[0];
        await TypeAsync(fixture, id, word);
        _saves.Fails = true;

        await ClickAsync(fixture, id, "daily-review-next");

        Runner(page).Session!.Current!.Kind.Should().Be(DailyReviewStepKind.Sentence, "a save that fails holds nobody up");
        Shows(fixture, id, Text["DailyReview_SaveFailed"]);
        (await fixture.RowsAsync<DailyReviewAnswer>()).Should().BeEmpty();

        _saves.Fails = false;
        await ClickAsync(fixture, id, "daily-review-save-retry");

        Has(fixture, id, "daily-review-save-failed").Should().BeFalse();
        (await fixture.RowsAsync<DailyReviewAnswer>()).Should().ContainSingle();
    }

    [Fact]
    public async Task AnAnsweredChoice_StaysReadable_AndSaysRightOrWrongInWords()
    {
        await using var fixture = await CreateAsync(returning: false);
        var (id, page) = await OpenAsync(fixture);
        await ClickAsync(fixture, id, "daily-review-start");
        var step = Runner(page).Session!.Current!;
        step.Kind.Should().Be(DailyReviewStepKind.Meaning);
        var wrong = step.Options.ToList().FindIndex(option => !option.IsRight);
        var right = step.Options.ToList().FindIndex(option => option.IsRight);

        await ClickAsync(fixture, id, $"daily-review-option-{wrong}");

        Attribute(fixture, id, $"daily-review-option-{wrong}", "data-state").Should().Be("wrong");
        Attribute(fixture, id, $"daily-review-option-{right}", "data-state").Should().Be("right");
        fixture.Renderer.ElementTexts(id, "div", "data-testid", value => value == $"daily-review-option-{wrong}").Single()
            .Should().Contain(Text["DailyReview_YourChoice"]).And.Contain(step.Options[wrong].Note);
        fixture.Renderer.ElementTexts(id, "div", "data-testid", value => value == $"daily-review-option-{right}").Single()
            .Should().Contain(Text["DailyReview_Correct"]);
        fixture.Renderer.ElementTexts(id, "button", "data-testid", value => value.StartsWith("daily-review-option", StringComparison.Ordinal))
            .Should().BeEmpty("a disabled button would fade what the learner now has to read");
    }

    [Fact]
    public async Task ARefusedMicrophone_IsSaid_AndTheLearnerGoesOn_AndARecordingIsDroppedAtTheNextStep()
    {
        await using var fixture = await CreateAsync(returning: false);
        var (id, page) = await OpenAsync(fixture);
        await ClickAsync(fixture, id, "daily-review-start");
        await FinishAsync(fixture, id, page, until: DailyReviewStepKind.Say);

        _recorder.Start = VoiceRecordingStart.Denied;
        await ClickAsync(fixture, id, "daily-review-record");
        Shows(fixture, id, Text["DailyReview_MicDenied"]);
        Shows(fixture, id, Text["DailyReview_CantSpeak"]);

        _recorder.Start = VoiceRecordingStart.Started;
        await ClickAsync(fixture, id, "daily-review-record");
        Shows(fixture, id, Text["DailyReview_Recording"]);
        Attribute(fixture, id, "daily-review-next", "disabled").Should().Be("True", "the recording is still going on");
        await ClickAsync(fixture, id, "daily-review-record");
        await ClickAsync(fixture, id, "daily-review-play-mine");
        Attribute(fixture, id, "daily-review-play-mine", "aria-pressed").Should().Be("true");
        _recorder.Discarded = 0;

        await ClickAsync(fixture, id, "daily-review-next");

        Runner(page).Session!.Current!.Kind.Should().Be(DailyReviewStepKind.Sentence);
        _recorder.Discarded.Should().Be(1);
    }

    [Fact]
    public async Task AQuickPass_AsksAboutTodaysMisses_AndChangesNoVisit()
    {
        await using var fixture = await CreateAsync();
        await MissTodayAsync(fixture);
        var visits = await fixture.RowsAsync<DailyReviewWord>();
        var (id, page) = await OpenAsync(fixture, DailyReviewMode.QuickPass);

        await FinishAsync(fixture, id, page);

        Shows(fixture, id, Text["DailyReview_QuickFinishBody"]);
        (await fixture.RowsAsync<DailyReviewAnswer>()).Should().OnlyContain(answer => answer.Kind == "quick").And.NotBeEmpty();
        (await fixture.RowsAsync<DailyReviewWord>()).Should().BeEquivalentTo(visits);
    }

    [Fact]
    public async Task Conjugation_PracticesForms_SavesNothing_AndGoesOnToMore()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await OpenAsync(fixture, DailyReviewMode.Conjugation);

        var steps = await FinishAsync(fixture, id, page);

        steps.Should().OnlyContain(kind => kind == DailyReviewStepKind.WhatChanged || kind == DailyReviewStepKind.SpotForms || kind == DailyReviewStepKind.TypeForm);
        (await fixture.RowsAsync<ActivitySession>()).Should().BeEmpty();
        _rows.Started.Should().Equal((Owner, PlanActivityType.Conjugation, null));
        await ClickAsync(fixture, id, "daily-review-more");
        Runner(page).Session!.Current.Should().NotBeNull();
    }

    [Fact]
    public async Task APlanStep_StartsWithItsOwnId_AndARefusedOneReadsNothing()
    {
        await using var fixture = await CreateAsync();

        await OpenAsync(fixture, planItemId: "step-1");
        _rows.Started.Should().Equal((Owner, PlanActivityType.DailyReview, "step-1"));

        var (id, page) = await OpenAsync(fixture, planItemId: "gone");
        Shows(fixture, id, Text["DailyReview_Unavailable"]);
        Members.Get<DailyReviewRunner?>(page, "runner").Should().BeNull();
    }

    [Fact]
    public async Task WithNoLearner_NothingIsReadAndNothingIsWritten()
    {
        await using var fixture = await CreateAsync();
        fixture.Preferences.ActiveId = string.Empty;

        foreach (var mode in Enum.GetValues<DailyReviewMode>())
        {
            var (id, page) = await OpenAsync(fixture, mode);
            Shows(fixture, id, Text["DailyReview_Unavailable"]);
            Members.Get<DailyReviewRunner?>(page, "runner").Should().BeNull();
        }

        _rows.Started.Should().BeEmpty();
        (await fixture.RowsAsync<ActivitySession>()).Should().BeEmpty();
    }

    [Fact]
    public async Task ALearnerWhoSignsOutMidSession_WritesNothingMore()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await OpenAsync(fixture);
        await ClickAsync(fixture, id, "daily-review-start");
        var word = Runner(page).Session!.Current!.Answers[0];
        await TypeAsync(fixture, id, word);
        fixture.Preferences.ActiveId = Other;

        await ClickAsync(fixture, id, "daily-review-next");

        Shows(fixture, id, Text["DailyReview_Unavailable"]);
        (await fixture.RowsAsync<DailyReviewAnswer>()).Should().BeEmpty();
        (await fixture.RowsAsync<ActivitySession>()).Should().OnlyContain(row => row.UserId == Owner);
    }

    [Fact]
    public async Task TheOtherLearnersDay_IsEmpty_AndSaysWhy()
    {
        await using var fixture = await CreateAsync();
        fixture.Preferences.ActiveId = Other;

        var (id, _) = await OpenAsync(fixture);

        Shows(fixture, id, Text["DailyReview_EmptyBody"]);
        fixture.Renderer.Everything(id).Should().NotContain("듣다");
    }

    // ---- The grader ----------------------------------------------------------------------------

    [Theory]
    [InlineData("익숙해졌어요", true, true)]
    [InlineData("익숙해졌어요", false, false)]
    [InlineData("커피", true, null)]
    public async Task TheGrade_IsTheQuizs_AndOneThatDidNotFindTheWordIsNoVerdict(string found, bool correct, bool? expected)
    {
        await using var fixture = await ActivityPageFixture.CreateAsync();
        fixture.Ai.Respond = _ => new GradeResponse
        {
            VocabularyAnalysis = [new() { UsedForm = found, DictionaryForm = found == "커피" ? "커피" : "익숙하다", UsageCorrect = correct, UsageExplanation = "why" }],
        };
        var help = ActivatorUtilities.CreateInstance<DailyReviewLanguageHelp>(fixture.Services);

        var grade = await help.GradeAsync(Owner, "이 일에 익숙해졌어요.", new VocabularyWord { TargetLanguageTerm = "익숙하다", NativeLanguageTerm = "to be used to" },
            "Korean", "English", default);

        (grade.UsedRight, grade.Feedback).Should().Be((expected, expected is null ? null : "why"));
        (await fixture.RowsAsync<VocabularyLearningContext>()).Should().BeEmpty();
    }

    // ---- Fixture -------------------------------------------------------------------------------

    private async Task<ActivityPageFixture> CreateAsync(bool returning = true)
    {
        var fixture = await ActivityPageFixture.CreateAsync(services =>
        {
            ActivityPageFixture.WithLearnerScope(services);
            services.AddSingleton((IProgressService)(object)_rows);
            services.AddSingleton<IActivityTimerService>(sp => new ActivityTimerService(sp.GetRequiredService<IProgressService>()));
            services.AddSingleton<IJSRuntime>(new ScriptedJsRuntime());
            services.AddSingleton<StreamHistoryRepository>();
            services.AddSingleton<IDailyReviewLanguageHelp>(_help);
            services.AddSingleton<IVoiceRecorder>(_recorder);
            services.ConfigureDbContext<ApplicationDbContext>(options => options.AddInterceptors(_saves));
        });
        var (_, words) = await fixture.SeedResourceAsync(Owner,
            ("듣다", "to listen"), ("익숙하다", "to be used to"), ("날씨", "weather"), ("바쁘다", "to be busy"), ("돕다", "to help"),
            ("읽다", "to read"), ("이기다", "to win"), ("만들다", "to make"), ("빌리다", "to borrow"), ("약속", "promise"));
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        foreach (var word in words)
            db.VocabularyWords.Attach(word).Entity.PartOfSpeech = word.TargetLanguageTerm switch
            {
                "날씨" or "약속" => VocabularyPartOfSpeech.Noun, "익숙하다" or "바쁘다" => VocabularyPartOfSpeech.Adjective, _ => VocabularyPartOfSpeech.Verb,
            };
        var now = DateTime.UtcNow;
        db.DailyPlanCompletions.Add(new DailyPlanCompletion
        {
            Id = "yesterday", UserProfileId = Owner, Language = "Korean", Date = now.Date.AddDays(-1), PlanItemId = "yesterday",
            ActivityType = nameof(PlanActivityType.VocabularyReview), IsCompleted = true, CompletedAt = now.AddDays(-1), CreatedAt = now, UpdatedAt = now,
        });
        await db.SaveChangesAsync();
        await MissAsync(db, words[0].Id, now.Date.AddDays(-1).AddHours(12), 2);
        await MissAsync(db, words[5].Id, now.Date.AddDays(-1).AddHours(12), 1);
        if (returning)
            foreach (var word in words.Skip(1).Take(2))
                db.DailyReviewWords.Add(new DailyReviewWord
                {
                    Id = "due-" + word.Id, UserProfileId = Owner, VocabularyWordId = word.Id, Language = "Korean",
                    SourceDay = DailyReviewRules.DayKey(DateOnly.FromDateTime(now).AddDays(-2)), PickedOn = DailyReviewRules.DayKey(DateOnly.FromDateTime(now).AddDays(-1)),
                    NextVisitOn = DailyReviewRules.DayKey(DateOnly.FromDateTime(now)), CreatedAt = now.AddDays(-1), UpdatedAt = now.AddDays(-1),
                });
        await db.SaveChangesAsync();
        return fixture;
    }

    private static async Task MissTodayAsync(ActivityPageFixture fixture)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var word = await db.VocabularyWords.SingleAsync(word => word.TargetLanguageTerm == "약속");
        await MissAsync(db, word.Id, DateTime.UtcNow, 1);
        await db.SaveChangesAsync();
    }

    private static Task MissAsync(ApplicationDbContext db, string wordId, DateTime at, int times)
    {
        db.VocabularyProgresses.Add(new VocabularyProgress { Id = "p-" + wordId, UserId = Owner, VocabularyWordId = wordId });
        for (var i = 0; i < times; i++)
            db.VocabularyLearningContexts.Add(new VocabularyLearningContext
            {
                VocabularyProgressId = "p-" + wordId, Activity = "VocabularyQuiz", InputMode = "Text", WasCorrect = false, LearnedAt = at.AddSeconds(-i),
            });
        return Task.CompletedTask;
    }

    private static async Task<(int Id, DailyReviewActivity Page)> OpenAsync(ActivityPageFixture fixture,
        DailyReviewMode mode = DailyReviewMode.Session, string? planItemId = null)
    {
        var (id, page) = await fixture.Renderer.RenderAsync<DailyReviewActivity>(ParameterView.FromDictionary(
            new Dictionary<string, object?> { ["Mode"] = mode, ["PlanItemId"] = planItemId }));
        await UntilAsync(() => Task.FromResult(!Has(fixture, id, "daily-review-loading")));
        return (id, page);
    }

    /// <summary>Answers everything rightly, the way the learner would, to the finish or a step.</summary>
    private static async Task<List<DailyReviewStepKind>> FinishAsync(ActivityPageFixture fixture, int id, DailyReviewActivity page,
        DailyReviewStepKind? until = null)
    {
        var steps = new List<DailyReviewStepKind>();
        while (Runner(page).Session!.Current is { } step && step.Kind != until)
        {
            steps.Add(step.Kind);
            steps.Count.Should().BeLessThan(80);
            switch (step.Kind)
            {
                case DailyReviewStepKind.Meaning or DailyReviewStepKind.MeaningForm or DailyReviewStepKind.MixMeaning or DailyReviewStepKind.MixWord:
                    await ClickAsync(fixture, id, $"daily-review-option-{step.Options.ToList().FindIndex(option => option.IsRight)}");
                    break;
                case DailyReviewStepKind.SpotForms:
                    for (var i = 0; i < step.Options.Length; i++)
                        if (step.Options[i].IsRight)
                            await ClickAsync(fixture, id, $"daily-review-option-{i}");
                    await ClickAsync(fixture, id, "daily-review-check");
                    break;
                case DailyReviewStepKind.Recall or DailyReviewStepKind.TypeForm:
                    await TypeAsync(fixture, id, step.Answers[0]);
                    break;
                case DailyReviewStepKind.Sentence:
                    await TypeAsync(fixture, id, step.Word + " 좋아요");
                    break;
            }
            await ClickAsync(fixture, id, "daily-review-next");
            Runner(page).Session!.Current?.Id.Should().NotBe(step.Id);
        }
        return steps;
    }

    private static DailyReviewRunner Runner(DailyReviewActivity page) => Members.Get<DailyReviewRunner>(page, "runner");

    private static Task ClickAsync(ActivityPageFixture fixture, int id, string testId) =>
        fixture.Renderer.ClickElementAsync(id, "data-testid", testId);

    private static async Task TypeAsync(ActivityPageFixture fixture, int id, string text)
    {
        await fixture.Renderer.ChangeElementAsync(id, "daily-review-input", text, "oninput");
        await fixture.Renderer.ChangeElementAsync(id, "daily-review-form", null, "onsubmit");
    }

    private static void Shows(ActivityPageFixture fixture, int id, string text) =>
        fixture.Renderer.RenderedText(id).Should().Contain(text);

    private static string Format(string key, params object[] values) => string.Format(Text[key], values);

    private static bool Has(ActivityPageFixture fixture, int id, string testId) =>
        fixture.Renderer.TryGetAttribute(id, "data-testid", testId, "data-testid", out _);

    private static string? Attribute(ActivityPageFixture fixture, int id, string testId, string attribute)
    {
        fixture.Renderer.TryGetAttribute(id, "data-testid", testId, attribute, out var found).Should().BeTrue($"the page has {testId}");
        return found;
    }

    private static async Task UntilAsync(Func<Task<bool>> holds)
    {
        for (var i = 0; i < 200; i++)
        {
            if (await holds())
                return;
            await Task.Delay(25);
        }
        throw new TimeoutException("The page did not get there.");
    }

    private sealed class Help : IDailyReviewLanguageHelp
    {
        public DailyReviewSentenceGrade Grade { get; set; } = new(true, null, null);
        public TaskCompletionSource? Hold { get; set; }
        public List<string> Sentences { get; } = [];

        public async Task<DailyReviewSentenceGrade> GradeAsync(string owner, string sentence, VocabularyWord word, string targetLanguage,
            string nativeLanguage, CancellationToken cancellationToken)
        {
            Sentences.Add(sentence);
            if (Hold is { } hold)
                await hold.Task;
            return Grade;
        }

        public string? Note { get; set; }
        public Task<string?> WriteNoteAsync(string owner, string prompt, CancellationToken cancellationToken) => Task.FromResult(Note);

        public Task<string?> WritePhraseAsync(string owner, string prompt, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }

    private sealed class Recorder : IVoiceRecorder
    {
        public VoiceRecordingStart Start { get; set; }
        public int Discarded { get; set; }

        public event Action? PlaybackEnded { add { } remove { } }

        public Task<VoiceRecordingStart> StartAsync(CancellationToken cancellationToken = default) => Task.FromResult(Start);
        public Task<bool> StopAsync() => Task.FromResult(true);
        public Task<bool> PlayAsync() => Task.FromResult(true);
        public Task StopPlaybackAsync() => Task.CompletedTask;

        public Task DiscardAsync()
        {
            Discarded++;
            return Task.CompletedTask;
        }
    }

    /// <summary>Saves that fail as the database's do on the web: EF wraps its exception.</summary>
    private sealed class FailingSaves : SaveChangesInterceptor
    {
        public bool Fails { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default) =>
            Fails ? throw new DbUpdateException("busy", new Microsoft.Data.Sqlite.SqliteException("busy", 5)) : ValueTask.FromResult(result);
    }

    /// <summary>The timer's rows: it starts for the learner it is given, and a plan step only when it is today's.</summary>
    public class Rows : DispatchProxy
    {
        public List<(string Owner, PlanActivityType Activity, string? PlanItemId)> Started { get; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod!.Name)
            {
                case nameof(IProgressService.StartAdHocSessionAsync):
                    Started.Add(((string)args![0]!, (PlanActivityType)args[1]!, null));
                    return Task.FromResult("adhoc-1");
                case nameof(IProgressService.ValidatePlanItemAsync) when (string)args![1]! == "gone":
                    return Task.FromResult<ValidatedPlanItemProgress?>(null);
                case nameof(IProgressService.ValidatePlanItemAsync):
                    Started.Add(((string)args![0]!, (PlanActivityType)args[2]!, (string)args[1]!));
                    return Task.FromResult<ValidatedPlanItemProgress?>(new((string)args[1]!, 0, 8));
                default:
                    throw new NotSupportedException(targetMethod.Name);
            }
        }
    }
}
