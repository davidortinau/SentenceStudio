using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// Issue 791: the web and MAUI quiz honours Hide answer choices like the native quiz does
/// (issue 757). A multiple-choice question opens with its options blurred and not pickable,
/// Show answers (or a click on the blurred group) reveals them, and the next question hides
/// them again. Runs the real page in English and Korean.
/// </summary>
public sealed class VocabQuizHiddenChoicesTests
{
    [Theory]
    [InlineData("en", "Show answers")]
    [InlineData("ko", "답 보기")]
    public async Task HiddenChoices_AreBlurredUntilShowAnswers_AndHiddenAgainOnTheNextQuestion(
        string culture, string showAnswersLabel)
    {
        await using var harness = await VocabQuizSentenceShortcutTests.OpenQuizAsync(
            culture: culture,
            beforeRender: h => h.Services.GetRequiredService<VocabularyQuizPreferences>()
                .HideChoicesUntilRevealed = true);

        await StartMultipleChoiceTurnAsync(harness);

        var hidden = harness.Html();
        Group(hidden).Should().Contain("practice-choices-hidden", "the options start blurred");
        OptionButtons(hidden).Should().NotBeEmpty().And.OnlyContain(
            b => b.Contains("disabled") && b.Contains("aria-hidden=\"true\""),
            "a hidden option can neither be picked nor read by assistive tech");
        hidden.Should().Contain($">{showAnswersLabel}<", "the reveal control is labelled in the UI language")
            .And.Contain("id=\"quiz-show-choices\"");

        // Show answers and a click on the blurred group both run RevealChoices.
        await harness.DispatchAsync("RevealChoices");

        var shown = harness.Html();
        Group(shown).Should().NotContain("practice-choices-hidden");
        OptionButtons(shown).Should().OnlyContain(b => !b.Contains("disabled") && !b.Contains("aria-hidden"));
        shown.Should().NotContain("id=\"quiz-show-choices\"");

        await StartMultipleChoiceTurnAsync(harness);

        var next = harness.Html();
        Group(next).Should().Contain("practice-choices-hidden", "each question hides its options again");
        next.Should().Contain("id=\"quiz-show-choices\"");
    }

    // Issue 789: with a reveal delay the hidden options show by themselves; a new question
    // cancels the previous question's timer and starts its own.
    [Fact]
    public async Task WithARevealDelay_TheChoicesShowByThemselves_AndTheNextQuestionStartsAgain()
    {
        await using var harness = await VocabQuizSentenceShortcutTests.OpenQuizAsync(
            beforeRender: h =>
            {
                var prefs = h.Services.GetRequiredService<VocabularyQuizPreferences>();
                prefs.HideChoicesUntilRevealed = true;
                prefs.HideChoicesRevealDelayMs = 3000;
            });

        await StartMultipleChoiceTurnAsync(harness);
        Group(harness.Html()).Should().Contain("practice-choices-hidden");

        // Two seconds in, the next question replaces this one's timer with its own.
        await Task.Delay(2000);
        await StartMultipleChoiceTurnAsync(harness);
        await Task.Delay(1800);
        Group(harness.Html()).Should().Contain("practice-choices-hidden",
            "the first question's timer ended with it; the new one has run under two seconds");

        await harness.WaitUntilAsync(() => !Group(harness.Html()).Contains("practice-choices-hidden"), 4000);
        harness.Html().Should().NotContain("id=\"quiz-show-choices\"");
        OptionButtons(harness.Html()).Should().NotBeEmpty().And.OnlyContain(b => !b.Contains("disabled"));
    }

    [Fact]
    public async Task TapOnly_NeverRevealsByItself()
    {
        await using var harness = await VocabQuizSentenceShortcutTests.OpenQuizAsync(
            beforeRender: h => h.Services.GetRequiredService<VocabularyQuizPreferences>()
                .HideChoicesUntilRevealed = true);

        await StartMultipleChoiceTurnAsync(harness);
        harness.Get<CancellationTokenSource?>("choicesRevealCts").Should().BeNull("tap only starts no timer");
        Group(harness.Html()).Should().Contain("practice-choices-hidden");
    }

    [Fact]
    public async Task LeavingTheQuiz_CancelsTheRevealTimer()
    {
        var harness = await VocabQuizSentenceShortcutTests.OpenQuizAsync(
            beforeRender: h =>
            {
                var prefs = h.Services.GetRequiredService<VocabularyQuizPreferences>();
                prefs.HideChoicesUntilRevealed = true;
                prefs.HideChoicesRevealDelayMs = 3000;
            });
        await StartMultipleChoiceTurnAsync(harness);
        var timer = harness.Get<CancellationTokenSource?>("choicesRevealCts");
        timer.Should().NotBeNull();
        var token = timer!.Token;

        await harness.DisposeAsync();

        token.IsCancellationRequested.Should().BeTrue("a page that has gone draws nothing");
    }

    [Fact]
    public async Task WithTheSettingOff_TheChoicesShowAtOnce()
    {
        await using var harness = await VocabQuizSentenceShortcutTests.OpenQuizAsync();
        await StartMultipleChoiceTurnAsync(harness);

        var page = harness.Html();
        Group(page).Should().NotContain("practice-choices-hidden");
        page.Should().NotContain("id=\"quiz-show-choices\"");
        OptionButtons(page).Should().NotBeEmpty().And.OnlyContain(b => !b.Contains("disabled"));
    }

    // The setting is the learner's row (docs/settings-by-language.md): the quiz reads the value
    // of the language being studied when it opens, whichever device stored it, and another
    // language's own value is not this quiz's.
    [Theory]
    [InlineData("Korean", true)]
    [InlineData("Spanish", false)]
    public async Task ALanguagesOwnSetting_StoredElsewhere_IsReadWhenTheQuizOpens_ForTheLanguageBeingStudied(
        string language, bool hidden)
    {
        await using var harness = await VocabQuizSentenceShortcutTests.OpenQuizAsync(
            // As a sync or the server's database delivers it: the row alone, no preference written.
            beforeRender: h => h.Services.GetRequiredService<SentenceStudio.Data.UserProfileRepository>()
                .SetLanguageSettingAsync(ActivityPageHarness.OwnerA, language,
                    SentenceStudio.Contracts.Profiles.LearnerSettings.QuizChoicesHidden,
                    SentenceStudio.Contracts.Profiles.LearnerSettings.Yes)
                .GetAwaiter().GetResult().Should().BeTrue());

        await StartMultipleChoiceTurnAsync(harness);

        harness.Services.GetRequiredService<VocabularyQuizPreferences>().HideChoicesUntilRevealed.Should().Be(hidden);
        if (hidden)
            Group(harness.Html()).Should().Contain("practice-choices-hidden", "Korean is the language being studied");
        else
            Group(harness.Html()).Should().NotContain("practice-choices-hidden", "Spanish's own value is not Korean's");
    }

    private static async Task StartMultipleChoiceTurnAsync(ActivityPageHarness harness)
    {
        harness.Get<VocabularyQuizItem>("currentItem").PendingRecognitionCheck = true;
        await harness.DispatchAsync("ShowCurrentItemAsync", false);
        await harness.DispatchAsync("StateHasChanged");
    }

    private static string Group(string html) =>
        Regex.Match(html, @"<div[^>]*id=""quiz-choices""[^>]*>").Value;

    private static List<string> OptionButtons(string html) =>
        Regex.Matches(html, @"<button[^>]*id=""quiz-option-[a-z]""[^>]*>")
            .Select(m => m.Value).ToList();
}
