using System.Text.RegularExpressions;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// A typed question on the real page: the line it is typed on, what a miss shows, and the right answer typed once
/// before going on, which is never scored.
/// </summary>
public sealed class VocabQuizTypedAnswerTests
{
    [Fact]
    public async Task TheTypedAnswerField_HasNoLabelAboveIt_AndSaysWhatToWrite()
    {
        await using var harness = await OpenTypedAsync();

        var page = harness.Html();
        Field(page).Should().Contain("aria-label=\"Your answer in Korean\"", "the field keeps an accessible name")
            .And.Contain("aria-describedby=\"quiz-prompt quiz-instruction\"");
        page.Should().Contain("Write it in Korean.").And.NotContain("Type the translation");
        Regex.IsMatch(page, @"<label").Should().BeFalse("nothing sits between the prompt and the field");
        page.Should().Contain("form=\"quiz-text-form\"", "Check and Return send the same form");
    }

    [Fact]
    public async Task AMiss_ShowsBothAnswers_AndWaitsForTheRightOne_WhichIsNotScored()
    {
        await using var harness = await OpenTypedAsync();
        var word = harness.Get<VocabularyQuizItem>("currentItem").Word;

        await SubmitAsync(harness, "가나");

        var missed = harness.Html();
        missed.Should().Contain("aria-label=\"You wrote 가나.\"").And.Contain($"aria-label=\"Correct answer: {word.TargetLanguageTerm}.\"")
            .And.Contain("I was correct").And.Contain("Type the correct answer to go on.").And.NotContain("id=\"quiz-next\"");
        Announcement(missed).Should().Contain("You wrote 가나.").And.Contain($"Correct answer: {word.TargetLanguageTerm}.");
        Field(missed).Should().NotBeEmpty("the same line takes the right answer");
        var pending = harness.Get<VocabularyAttempt?>("pendingAttempt")!;

        await SubmitAsync(harness, "다라");
        harness.Get<bool>("requireCorrectTyping").Should().BeTrue("another wrong answer does not go on");
        harness.Get<int>("totalTurns").Should().Be(1);

        await SubmitAsync(harness, $" {word.TargetLanguageTerm} ");
        var retyped = harness.Html();
        Field(retyped).Should().BeEmpty();
        retyped.Should().Contain("round-next-filling", "a retyped answer goes on by itself").And.Contain("data-testid=\"quiz-answer-answer\"");
        harness.Get<int>("totalTurns").Should().Be(1);
        harness.Get<int>("correctCount").Should().Be(0);
        harness.Get<VocabularyAttempt?>("pendingAttempt").Should().BeSameAs(pending);
        (pending.WasCorrect, pending.UserInput).Should().Be((false, "가나"));
    }

    [Fact]
    public async Task IWasCorrect_MakesItRight_AndTheRoundHasNoMiss()
    {
        await using var harness = await OpenTypedAsync();
        await SubmitAsync(harness, "가나");
        var item = harness.Get<VocabularyQuizItem>("currentItem");
        item.WrongAnswer.Should().Be(new VocabQuizWrongAnswer("가나", true));

        await harness.DispatchAsync("OverrideAsCorrect");

        item.WrongAnswer.Should().BeNull();
        harness.Html().Should().Contain("Marked correct").And.Contain("round-next-filling").And.NotContain("You wrote 가나.\" data-testid=\"quiz-answer-wrote\"");
        (await harness.WithDbAsync(db => Task.FromResult(db.VocabularyLearningContexts.Single().WasCorrect))).Should().BeTrue();
    }

    [Fact]
    public async Task ATypedAnswerSentTwice_IsScoredOnce()
    {
        await using var harness = await OpenTypedAsync();
        harness.Set("userInput", harness.Get<VocabularyQuizItem>("currentItem").Word.TargetLanguageTerm);

        await harness.DispatchAsync("SubmitTextInput");
        await harness.DispatchAsync("SubmitTextInput");

        harness.Get<int>("totalTurns").Should().Be(1);
        harness.Get<int>("correctCount").Should().Be(1);
    }

    private static async Task<ActivityPageHarness> OpenTypedAsync()
    {
        var harness = await VocabQuizSentenceShortcutTests.OpenQuizAsync();
        harness.Set("userMode", "Text");
        await harness.DispatchAsync("StateHasChanged");
        return harness;
    }

    private static Task SubmitAsync(ActivityPageHarness harness, string answer)
    {
        harness.Set("userInput", answer);
        return harness.DispatchAsync("SubmitTextInput");
    }

    private static string Field(string html) => Regex.Match(html, @"<input id=""quiz-text-input""[^>]*>").Value;

    private static string Announcement(string html) => Regex.Match(html, @"data-testid=""quiz-announcement"">(?<text>[^<]*)<").Groups["text"].Value;
}
