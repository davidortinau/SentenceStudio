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
public sealed partial class DailyReviewPageTests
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

        Shows(fixture, id, Format("DailyReview_StartReturning", 2));
        Shows(fixture, id, Text["DailyReview_ThenNew"]);
        Shows(fixture, id, Format("DailyReview_MixOf", 3));
        Shows(fixture, id, Text["DailyReview_NoScore"]);
        await ClickAsync(fixture, id, "daily-review-start");
        var steps = await FinishAsync(fixture, id, page);

        steps.Should().StartWith([DailyReviewStepKind.Recall, DailyReviewStepKind.Sentence])
            .And.Contain([DailyReviewStepKind.Meaning, DailyReviewStepKind.Say, DailyReviewStepKind.Offer]);
        Shows(fixture, id, Text["DailyReview_FinishLabel"]);
        await UntilAsync(() => Task.FromResult(Has(fixture, id, "daily-review-finish-word-2")));
        Shows(fixture, id, Text["DailyReview_BackTomorrow"]);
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

        fixture.Renderer.Everything(id).Should().NotContainAny([.. returning, "듣다", "to listen"], "a word named here would answer a question about to be asked");
        await ClickAsync(fixture, id, "daily-review-start");

        while (Runner(page).Session!.Current is { Stage: DailyReviewStage.Returning, Kind: DailyReviewStepKind.Recall } step)
        {
            var hidden = returning.Single(word => step.Word.StartsWith(word, StringComparison.Ordinal));
            fixture.Renderer.Everything(id).Should().NotContain(hidden, "its meaning is asked with");
            Has(fixture, id, "daily-review-hear").Should().BeFalse("hearing it would answer the question");
            await TypeAsync(fixture, id, step.Answers[0]);
            Label(fixture, id, "daily-review-answer").Should().Be(Format("DailyReview_YouWroteSpoken", step.Answers[0]));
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

        Label(fixture, id, "daily-review-wrote").Should().Be(Format("DailyReview_YouWroteSpoken", "가방"));
        Label(fixture, id, "daily-review-correct").Should().Be(Format("DailyReview_CorrectAnswerSpoken", step.Answers[0]));
        Shows(fixture, id, Text["DailyReview_WriteIt"]);
        Attribute(fixture, id, "daily-review-input", "value").Should().BeNullOrEmpty("the right one is typed from the start");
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
        Shows(fixture, again, Text["DailyReview_ResumeTitle"]);
        fixture.Renderer.Everything(again).Should().NotContain(word, "the way back in names no word either");
        await ClickAsync(fixture, again, "daily-review-start");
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
            .Should().Contain(Text["DailyReview_YourChoice"]).And.Contain(step.Options[wrong].Text);
        (Label(fixture, id, $"daily-review-option-{wrong}-word"), Attribute(fixture, id, $"daily-review-option-{wrong}-word", "data-tone")).Should().Be((step.Options[wrong].Note, "wrong"));
        (Label(fixture, id, $"daily-review-option-{right}-word"), Attribute(fixture, id, $"daily-review-option-{right}-word", "data-tone")).Should().Be(("듣다", "right"));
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
        Shows(fixture, id, Text["DailyReview_Skip"]);
        Has(fixture, id, "daily-review-play-both").Should().BeFalse("there is nothing to compare yet");

        _recorder.Start = VoiceRecordingStart.Started;
        await ClickAsync(fixture, id, "daily-review-record");
        Shows(fixture, id, Text["DailyReview_Recording"]);
        Attribute(fixture, id, "daily-review-next", "disabled").Should().Be("True", "the recording is still going on");
        await ClickAsync(fixture, id, "daily-review-record");
        Has(fixture, id, "daily-review-skip").Should().BeTrue("skipping is always possible");
        await ClickAsync(fixture, id, "daily-review-play-both");
        // This fixture has no speech: the example's failure is said, and the learner still hears their own.
        await UntilAsync(() => Task.FromResult(Attribute(fixture, id, "daily-review-play-both", "aria-pressed") == "true" && _recorder.Played == 1));
        Shows(fixture, id, Text["DailyReview_AudioFailed"]);
        await ClickAsync(fixture, id, "daily-review-play-both");
        (Attribute(fixture, id, "daily-review-play-both", "aria-pressed"), _recorder.Played).Should().Be(("false", 1), "pressed again it stops");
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

        await UntilAsync(() => Task.FromResult(Has(fixture, id, "daily-review-finish")));
        Shows(fixture, id, Text["DailyReview_AllThisTimeOne"]);
        Shows(fixture, id, Text["DailyReview_RightThisTime"]);
        Has(fixture, id, "daily-review-next-step").Should().BeFalse("a quick pass is no step of the plan");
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
        await UntilAsync(() => Task.FromResult(Has(fixture, id, "daily-review-finish")));
        Shows(fixture, id, Text["DailyReview_ConjugationFinishLabel"]);
        Shows(fixture, id, Text["DailyReview_EveryForm"]);
        await ClickAsync(fixture, id, "daily-review-more");
        Runner(page).Session!.Current.Should().NotBeNull();
        Has(fixture, id, "daily-review-finish").Should().BeFalse("the next round has begun");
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
        await fixture.SeedResourceAsync(Other, ("집", "house"));

        var (id, _) = await OpenAsync(fixture);

        Shows(fixture, id, Text["DailyReview_EmptyBody"]);
        fixture.Renderer.Everything(id).Should().NotContain("듣다");
        _rows.Started.Should().BeEmpty("no time is counted where there is nothing to do");
    }

    // ---- The start, the swap and the resume -----------------------------------------------------

    [Fact]
    public async Task TheNewWord_CanBeAnotherOne_AtItsFirstQuestionOnly()
    {
        await using var fixture = await CreateAsync(returning: false);
        var (id, page) = await OpenAsync(fixture);
        Has(fixture, id, "daily-review-different-word").Should().BeFalse("the start names no word");
        await ClickAsync(fixture, id, "daily-review-start");
        Runner(page).Session!.Current!.Word.Should().Be("듣다");
        Shows(fixture, id, Format("DailyReview_MissedTimes", 2));

        await ClickAsync(fixture, id, "daily-review-different-word");
        Shows(fixture, id, Text["DailyReview_PickAnother"]);
        Has(fixture, id, "daily-review-option-0").Should().BeFalse("one or the other is asked");
        await ClickAsync(fixture, id, "daily-review-keep-word");
        Has(fixture, id, "daily-review-option-0").Should().BeTrue();
        await ClickAsync(fixture, id, "daily-review-different-word");
        Label(fixture, id, "daily-review-word-0").Should().Be($"읽다, to read, {Text["DailyReview_MissedOne"]}");
        await ClickAsync(fixture, id, "daily-review-word-0");

        var step = Runner(page).Session!.Current!;
        (step.Word, step.Kind).Should().Be(("읽다", DailyReviewStepKind.Meaning));
        Label(fixture, id, "daily-review-prompt").Should().Be("읽다");
        await ClickAsync(fixture, id, "daily-review-option-0");
        Has(fixture, id, "daily-review-different-word").Should().BeFalse("it is answered now");
        await ClickAsync(fixture, id, "daily-review-next");
        Has(fixture, id, "daily-review-different-word").Should().BeFalse();
        (await fixture.RowsAsync<DailyReviewAnswer>()).Should().ContainSingle().Which.VocabularyWordId.Should().Be(step.WordId);
    }

    [Fact]
    public async Task WithTooFewWordsForChoices_TheFirstQuestionIsTyped_AndTheWordCanStillBeAnother()
    {
        await using var fixture = await CreateAsync(returning: false, fewWords: true);
        var (id, page) = await OpenAsync(fixture);
        await ClickAsync(fixture, id, "daily-review-start");
        (Runner(page).Session!.Current!.Word, Has(fixture, id, "daily-review-input")).Should().Be(("듣다", true));

        await ClickAsync(fixture, id, "daily-review-different-word");
        Has(fixture, id, "daily-review-input").Should().BeFalse();
        await ClickAsync(fixture, id, "daily-review-word-0");

        (Runner(page).Session!.Current!.Word, Has(fixture, id, "daily-review-input")).Should().Be(("읽다", true));
        await TypeAsync(fixture, id, Runner(page).Session!.Current!.Answers[0]);
        Has(fixture, id, "daily-review-different-word").Should().BeFalse("it is answered now");
    }

    [Fact]
    public async Task ASessionBegunBefore_IsGoneOnWithFromAStartOfItsOwn_WithWhatWasTyped()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await OpenAsync(fixture);
        await ClickAsync(fixture, id, "daily-review-start");
        await fixture.Renderer.ChangeElementAsync(id, "daily-review-input", "익", "oninput");
        await fixture.Renderer.InvokeAsync(page, "GoBackAsync");

        var (again, _) = await OpenAsync(fixture);

        Shows(fixture, again, Text["DailyReview_ResumeTitle"]);
        Shows(fixture, again, Text["DailyReview_StillToDo"]);
        Shows(fixture, again, Format("DailyReview_LeftReturning", 2));
        Shows(fixture, again, Text["DailyReview_LeftNew"]);
        Has(fixture, again, "daily-review-input").Should().BeFalse();
        await ClickAsync(fixture, again, "daily-review-start");
        Attribute(fixture, again, "daily-review-input", "value").Should().Be("익");
    }

    // ---- What an answer shows ---------------------------------------------------------------------

    [Fact]
    public async Task AMissedForm_StandsOverTheRightOne_WithTheReason_AndIsAskedForAgainInTheMix()
    {
        await using var fixture = await CreateAsync(returning: false);
        var (id, page) = await OpenAsync(fixture);
        await ClickAsync(fixture, id, "daily-review-start");
        await FinishAsync(fixture, id, page, until: DailyReviewStepKind.MeaningForm);
        // Not known, so its forms are worked on.
        await ClickAsync(fixture, id, "daily-review-dont-know");
        await ClickAsync(fixture, id, "daily-review-next");
        while (Runner(page).Session!.Current is { } waiting && waiting is not { Kind: DailyReviewStepKind.TypeForm, Form: KoreanForm.PolitePresent })
            await StepAsync(fixture, id, page);

        await TypeAsync(fixture, id, "듣어요");

        Label(fixture, id, "daily-review-wrote").Should().Be(Format("DailyReview_YouWroteSpoken", "듣어요"));
        Label(fixture, id, "daily-review-correct").Should().Be(Format("DailyReview_CorrectAnswerSpoken", "들어요"));
        Shows(fixture, id, Format("DailyReview_OneChanged", "듣", "들"));
        fixture.Renderer.ElementTexts(id, "div", "data-testid", value => value == "daily-review-reason").Should().Equal(Format("DailyReview_ChangeDigeut", "듣"));
        fixture.Renderer.ElementTexts(id, "span", "class", value => value.Contains("word-wrong")).Should().Equal("듣");
        fixture.Renderer.ElementTexts(id, "span", "class", value => value.Contains("word-right")).Should().Equal("들");
        await TypeAsync(fixture, id, "들어요");
        await ClickAsync(fixture, id, "daily-review-next");

        var steps = await FinishAsync(fixture, id, page);

        steps[^1].Should().Be(DailyReviewStepKind.TypeForm, "the form that was missed comes back in the mix");
        await UntilAsync(() => Task.FromResult(Has(fixture, id, "daily-review-note") || Has(fixture, id, "daily-review-finish")));
        Shows(fixture, id, Format("DailyReview_Fixed", "들어요"));
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task ASentenceThatNeedsCorrecting_StandsOverTheCorrectedOne_WithTheChangedWordsMarked()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await OpenAsync(fixture);
        await ClickAsync(fixture, id, "daily-review-start");
        var word = Runner(page).Session!.Current!.Answers[0];
        await TypeAsync(fixture, id, word);
        await ClickAsync(fixture, id, "daily-review-next");
        _help.Grade = new(true, "The past does not go with tomorrow.", $"내일 {word} 갈 거예요.");

        await TypeAsync(fixture, id, $"어제 {word} 갈 거예요.");

        Shows(fixture, id, Format("DailyReview_UsedWord", word));
        Shows(fixture, id, "The past does not go with tomorrow.");
        Label(fixture, id, "daily-review-answer").Should().Be($"어제 {word} 갈 거예요.");
        Label(fixture, id, "daily-review-corrected").Should().Be($"내일 {word} 갈 거예요.");
        fixture.Renderer.ElementTexts(id, "span", "class", value => value.Contains("word-wrong")).Should().Equal("어제");
        fixture.Renderer.ElementTexts(id, "span", "class", value => value.Contains("word-right")).Should().Equal("내일");
    }

    [Fact]
    public async Task OnlyTheParticleThatChangedIsMarked_AndItStaysWithItsWord()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await OpenAsync(fixture);
        await ClickAsync(fixture, id, "daily-review-start");
        var word = Runner(page).Session!.Current!.Answers[0];
        await TypeAsync(fixture, id, word);
        await ClickAsync(fixture, id, "daily-review-next");
        _help.Grade = new(true, "Being late takes 에.", $"약속에 {word}");

        await TypeAsync(fixture, id, $"약속을 {word}");

        fixture.Renderer.ElementTexts(id, "span", "class", value => value.Contains("word-wrong")).Should().Equal("을");
        fixture.Renderer.ElementTexts(id, "span", "class", value => value.Contains("word-right")).Should().Equal("에");
        fixture.Renderer.ElementTexts(id, "span", "data-testid", value => value == "daily-review-corrected").Single().Trim().Should().Be($"약속에 {word}");
    }

    [Fact]
    public async Task ASentence_WrapsInItsField_AndAWordStaysOnALine_WithoutTheKeyboardsHelp()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await OpenAsync(fixture);
        await ClickAsync(fixture, id, "daily-review-start");
        void Plain()
        {
            foreach (var (attribute, value) in new[] { ("autocorrect", "off"), ("autocapitalize", "none"), ("spellcheck", "false"), ("autocomplete", "off"), ("lang", "ko-KR") })
                Attribute(fixture, id, "daily-review-input", attribute).Should().Be(value);
        }

        Attribute(fixture, id, "daily-review-input", "type").Should().Be("text");
        Plain();
        var word = Runner(page).Session!.Current!.Answers[0];
        await TypeAsync(fixture, id, word);
        await ClickAsync(fixture, id, "daily-review-next");

        Attribute(fixture, id, "daily-review-input", "rows").Should().Be("1", "a field that wraps");
        Plain();
        await TypeAsync(fixture, id, $"{word}\n좋아요");
        _help.Sentences.Should().Equal($"{word} 좋아요");
    }

    [Fact]
    public async Task WhatIsTyped_IsNeverWrittenBackIntoTheField_WhichWouldBreakTheSyllableBeingComposed()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await OpenAsync(fixture);
        await ClickAsync(fixture, id, "daily-review-start");
        fixture.Renderer.WrittenValues.Clear();

        foreach (var text in new[] { "ㅇ", "이", "익" })
            await fixture.Renderer.TypeIntoAsync(id, "daily-review-input", text);

        fixture.Renderer.WrittenValues.Should().BeEmpty("the field holds what was typed");
        Runner(page).Session!.Answer.Draft.Should().Be("익");
    }

    // ---- The finish -------------------------------------------------------------------------------

    [Fact]
    public async Task TheFinish_IsThereAtOnce_AndItsNoteWhenItIsWritten_AndKept()
    {
        await using var fixture = await CreateAsync(returning: false);
        _help.HoldNote = new();
        _help.Note = "You wrote 듣다 on your own today. That is a good place to start tomorrow.";
        var (id, page) = await OpenAsync(fixture);
        await ClickAsync(fixture, id, "daily-review-start");
        await FinishAsync(fixture, id, page);

        await UntilAsync(() => Task.FromResult(Has(fixture, id, "daily-review-finish")));
        Shows(fixture, id, Format("DailyReview_WentWell", "듣다"));
        Has(fixture, id, "daily-review-note-loading").Should().BeTrue();
        Has(fixture, id, "daily-review-note").Should().BeFalse();
        _help.HoldNote.SetResult();
        await UntilAsync(() => Task.FromResult(Has(fixture, id, "daily-review-note")));
        Shows(fixture, id, _help.Note);
        Has(fixture, id, "daily-review-note-loading").Should().BeFalse();

        _help.Note = "Something else.";
        var (again, _) = await OpenAsync(fixture);
        await UntilAsync(() => Task.FromResult(Has(fixture, again, "daily-review-note")));
        Shows(fixture, again, "That is a good place to start tomorrow.");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("You have mastered 듣다 and will never forget it again.")]
    public async Task WithoutAUsableNote_OrAfterWaiting_TheRulesOwnWordsStand(string? written)
    {
        await using var fixture = await CreateAsync(returning: false);
        _help.Note = written;
        if (written is null)
            _help.HoldNote = new();
        var (id, page) = await OpenAsync(fixture);
        Members.Set(page, "NoteLimit", TimeSpan.FromMilliseconds(50));
        await ClickAsync(fixture, id, "daily-review-start");
        await FinishAsync(fixture, id, page);

        await UntilAsync(() => Task.FromResult(Has(fixture, id, "daily-review-note")));

        fixture.Renderer.ElementTexts(id, "p", "data-testid", value => value == "daily-review-note").Should().Equal(Text["DailyReview_WentWellBody"]);
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task TheFinish_GoesOnToThePlansNextStep_OrBackToStudyWhenNothingIsLeft()
    {
        await using var fixture = await CreateAsync(returning: false);
        DailyPlanItem Item(string id, PlanActivityType activity, bool done, int priority = 1) => new(id, "t", "d", activity, 10, priority, done, null, "", null, "res", null,
            "skill", null, null, null);
        TodaysPlan Plan(params DailyPlanItem[] items) => new(DateTime.UtcNow.Date, [.. items], 20, 0, items.Length, 0, new StreakInfo(0, 0, null));
        _rows.Plan = Plan(Item("dr", PlanActivityType.DailyReview, false), Item("quiz", PlanActivityType.VocabularyReview, true),
            Item("reading", PlanActivityType.Reading, false), Item("extra", PlanActivityType.Cloze, false, PlanStepTypes.FirstExtraPriority));
        var (id, page) = await OpenAsync(fixture, planItemId: "dr");
        await ClickAsync(fixture, id, "daily-review-start");
        await FinishAsync(fixture, id, page);
        await UntilAsync(() => Task.FromResult(Has(fixture, id, "daily-review-finish")));

        fixture.Renderer.ElementTexts(id, "button", "data-testid", value => value == "daily-review-next-step").Should().Equal(Format("DailyReview_NextStep", Text["Activity_Reading"]));
        Has(fixture, id, "daily-review-done").Should().BeTrue();
        await ClickAsync(fixture, id, "daily-review-next-step");
        fixture.Navigation.Visited.Should().Equal("/reading?resourceId=res&skillId=skill&planItemId=reading");

        _rows.Plan = Plan(Item("reading", PlanActivityType.Reading, true), Item("extra", PlanActivityType.Cloze, false, PlanStepTypes.FirstExtraPriority));
        var (again, _) = await OpenAsync(fixture);
        await UntilAsync(() => Task.FromResult(Has(fixture, again, "daily-review-finish")));
        Has(fixture, again, "daily-review-next-step").Should().BeFalse("a step past the study time is never next");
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

    private async Task<ActivityPageFixture> CreateAsync(bool returning = true, bool fewWords = false)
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
        var (_, words) = fewWords ? await fixture.SeedResourceAsync(Owner, ("듣다", "to listen"), ("읽다", "to read")) : await fixture.SeedResourceAsync(Owner,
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
        await MissAsync(db, words.Single(word => word.TargetLanguageTerm == "읽다").Id, now.Date.AddDays(-1).AddHours(12), 1);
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
            await StepAsync(fixture, id, page);
        }
        return steps;
    }

    private static async Task StepAsync(ActivityPageFixture fixture, int id, DailyReviewActivity page)
    {
        var step = Runner(page).Session!.Current!;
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

    /// <summary>What a screen reader says for a word in squares.</summary>
    private static string? Label(ActivityPageFixture fixture, int id, string testId) => Attribute(fixture, id, testId, "aria-label");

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
        public TaskCompletionSource? HoldNote { get; set; }

        public async Task<string?> WriteNoteAsync(string owner, string prompt, CancellationToken cancellationToken)
        {
            if (HoldNote is { } hold)
                await hold.Task;
            return Note;
        }

        public Task<string?> WritePhraseAsync(string owner, string prompt, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        /// <summary>What each sentence means, from the question; null when there is no translation.</summary>
        public Func<string, string?> Translate { get; set; } = _ => null;
        public TaskCompletionSource? HoldTranslation { get; set; }
        public int Translations { get; private set; }

        public async Task<BulkTranslationResponse?> TranslateAsync(string owner, string prompt, CancellationToken cancellationToken)
        {
            Translations++;
            if (HoldTranslation is { } hold)
                await hold.Task;
            return Translate(prompt) is not { } meaning ? null : new() { Translations = [new() { TargetLanguageTerm = "-", NativeLanguageTerm = meaning }] };
        }
    }

    private sealed class Recorder : IVoiceRecorder
    {
        public VoiceRecordingStart Start { get; set; }
        public int Discarded { get; set; }

        public event Action? PlaybackEnded { add { } remove { } }

        public Task<VoiceRecordingStart> StartAsync(CancellationToken cancellationToken = default) => Task.FromResult(Start);
        public Task<bool> StopAsync() => Task.FromResult(true);
        public int Played { get; private set; }

        public Task<bool> PlayAsync()
        {
            Played++;
            return Task.FromResult(true);
        }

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
        public TodaysPlan? Plan { get; set; }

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
                case nameof(IProgressService.GetCachedPlanAsync):
                    return Task.FromResult(Plan);
                default:
                    throw new NotSupportedException(targetMethod.Name);
            }
        }
    }
}
