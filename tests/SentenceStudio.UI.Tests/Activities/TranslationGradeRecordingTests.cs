using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebUI.Services;
using TranslationPage = SentenceStudio.WebUI.Pages.Translation;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// Backports B9 (a failed Translation grade was saved as a 0% attempt), the Translation half of
/// B33 (Previous/Next stayed available while a grade was in flight, so a late result could land
/// on another sentence) and B25 (the activity row is written in UTC for its owner).
/// </summary>
public sealed class TranslationGradeRecordingTests
{
    private const string GradeFailed = "Error grading your translation. Please try again.";

    private static GradeResponse Grade(double accuracy, params string[] usedWords) => new()
    {
        Accuracy = accuracy,
        Fluency = 60,
        VocabularyAnalysis = usedWords.Select(word => new VocabularyAnalysis
        {
            DictionaryForm = word,
            UsedForm = word,
            UsageCorrect = true
        }).ToList()
    };

    private static TranslationResponse Sentences() => new()
    {
        Sentences =
        [
            new TranslationDto { SentenceText = "바다가 파래요.", RecommendedTranslation = "The sea is blue.", TranslationVocabulary = ["바다", "파래요"] },
            new TranslationDto { SentenceText = "바다에 가요.", RecommendedTranslation = "I go to the sea.", TranslationVocabulary = ["바다", "가요"] },
        ]
    };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Grade_AiFailsOrReturnsNoGrade_ShowsGradeFailedAndRecordsNothing(bool fails)
    {
        await using var translation = await OpenWithSentencesAsync();
        translation.Fixture.Ai.Respond = _ => fails ? throw new HttpRequestException("AI unavailable") : null;

        await translation.WriteAsync("The sea is blue.");

        translation.Text().Should().Contain(GradeFailed);
        translation.Has("feedback").Should().BeFalse("a failed grade is not a 0% result");
        (await translation.Fixture.RowsAsync<UserActivity>()).Should().BeEmpty("a failed grade is not a 0% attempt");
        (await translation.Fixture.RowsAsync<VocabularyProgress>()).Should().BeEmpty();
    }

    [Fact]
    public async Task Grade_RecordsTheSubmittedTextForTheOwnerInUtc_AndScoresOnlyOwnedWords()
    {
        await using var translation = await OpenWithSentencesAsync();
        var fixture = translation.Fixture;
        fixture.Ai.Respond = _ => Grade(88, "바다", "파래요");
        fixture.Ai.Hold();
        await translation.TypeAsync("The sea is blue.");
        var before = DateTime.UtcNow.AddSeconds(-1);

        var grading = translation.SubmitAsync();
        await fixture.Ai.Started;
        await translation.TypeAsync("typed while grading");
        await translation.SubmitAsync();   // Enter again while grading
        fixture.Ai.Release();
        await grading;

        fixture.Ai.Prompts.Count(p => p.StartsWith("GradeTranslation")).Should().Be(1,
            "a second submit while grading is ignored");
        var activity = (await fixture.RowsAsync<UserActivity>()).Should().ContainSingle().Subject;
        activity.Input.Should().Be("The sea is blue.");
        activity.UserProfileId.Should().Be(ActivityPageFixture.OwnerA);
        activity.CreatedAt.Should().BeOnOrAfter(before).And.BeOnOrBefore(DateTime.UtcNow.AddSeconds(1),
            "streaks read UserActivity.CreatedAt as a UTC instant");
        var progress = (await fixture.RowsAsync<VocabularyProgress>()).Should().ContainSingle(
            "파래요 is a block the AI suggested, not a saved word, so only 바다 is scored").Subject;
        progress.UserId.Should().Be(ActivityPageFixture.OwnerA);
        translation.Has("notice").Should().BeFalse("everything was saved");
    }

    [Fact]
    public async Task Grade_CreditsTheSavedWordWhoseStoredTermCarriesWhiteSpace()
    {
        // Issue 483: a word saved before issue 357 can hold a line break after its term. The
        // generator and the grader name the clean term. The sentence must still link to the
        // saved word, or its use is graded and never recorded.
        const string storedTerm = "바다\n";
        await using var translation = await OpenWithSentencesAsync(storedTerm);
        var fixture = translation.Fixture;
        var word = (await fixture.RowsAsync<VocabularyWord>()).Should().ContainSingle().Subject;
        word.TargetLanguageTerm.Should().Be(storedTerm, "the test's word is stored untrimmed");
        fixture.Ai.Respond = _ => Grade(88, "바다", "파래요");

        await translation.WriteAsync("The sea is blue.");

        translation.Has("notice").Should().BeFalse("everything was saved");
        var progress = (await fixture.RowsAsync<VocabularyProgress>()).Should().ContainSingle(
            "the saved word is scored, and 파래요 is a block the AI suggested").Subject;
        progress.VocabularyWordId.Should().Be(word.Id, "the attempt belongs to the original word");
        progress.UserId.Should().Be(ActivityPageFixture.OwnerA);
        progress.TotalAttempts.Should().Be(1, "one use is one attempt");
        (await fixture.RowsAsync<VocabularyLearningContext>()).Should().ContainSingle()
            .Which.VocabularyProgressId.Should().Be(progress.Id);
        (await fixture.RowsAsync<VocabularyWord>()).Should().ContainSingle()
            .Which.TargetLanguageTerm.Should().Be(storedTerm, "the stored term is left as it is");
    }

    [Fact]
    public async Task Repeat_GoesBackToTheFirstOfTheSameSentences()
    {
        // Issue 892: the same sentences again, with nothing written yet.
        await using var translation = await OpenWithSentencesAsync();
        translation.Fixture.Ai.Respond = _ => Grade(88);
        await translation.WriteAsync("The sea is blue.");
        await translation.ClickAsync("next");
        await translation.ClickAsync("skip");
        translation.Has("finish-title").Should().BeTrue();
        translation.Text().Should().Contain("Same 2 again").And.Contain("5 new sentences").And.Contain("Finish");

        await translation.ClickAsync("repeat");

        translation.Text().Should().Contain("Sentence 1 of 2").And.Contain("The sea is blue.");
        translation.Line().Should().BeNullOrEmpty();
        translation.Fixture.Ai.Prompts.Should().NotContain(p => p.Contains("GetTranslations"), "Repeat does not generate new sentences");
        await translation.ClickAsync("skip");
        translation.Text().Should().Contain("I go to the sea.");
        await translation.ClickAsync("skip");
        translation.Texts("h2", "finish-title").Should().Equal("Nothing was checked this time");
    }

    [Fact]
    public async Task Grade_InFlight_NothingMovesOn_SoTheGradeLandsOnItsSentence()
    {
        await using var translation = await OpenWithSentencesAsync();
        translation.Fixture.Ai.Respond = _ => Grade(70);
        translation.Fixture.Ai.Hold();
        await translation.TypeAsync("The sea is blue.");

        var grading = translation.SubmitAsync();
        await translation.Fixture.Ai.Started;
        await translation.Fixture.Renderer.InvokeAsync(translation.Component, "SkipSentence");
        await translation.Fixture.Renderer.InvokeAsync(translation.Component, "NextSentence");
        translation.Text().Should().Contain("Sentence 1 of 2", "the sentence cannot change while it is being graded");
        translation.Fixture.Ai.Release();
        await grading;

        translation.Text().Should().Contain("Sentence 1 of 2");
        translation.Texts("div", "feedback-wrote").Should().Equal("The sea is blue.");
        (await translation.Fixture.RowsAsync<UserActivity>()).Should().ContainSingle();
        await translation.ClickAsync("next");
        translation.Text().Should().Contain("Sentence 2 of 2");
        translation.Has("feedback").Should().BeFalse();
    }

    [Fact]
    public async Task Grade_InFlightWhenTheLearnerLeaves_RecordsNothing()
    {
        await using var translation = await OpenWithSentencesAsync();
        translation.Fixture.Ai.Respond = _ => Grade(95);
        translation.Fixture.Ai.Hold();
        await translation.TypeAsync("The sea is blue.");

        var grading = translation.SubmitAsync();
        await translation.Fixture.Ai.Started;
        await translation.Fixture.Renderer.InvokeAsync(translation.Component, "GoBack");
        translation.Fixture.Ai.Release();
        await grading;

        translation.Fixture.Navigation.Visited.Should().ContainSingle();
        (await translation.Fixture.RowsAsync<UserActivity>()).Should().BeEmpty();
        translation.Has("feedback").Should().BeFalse();
    }

    [Fact]
    public async Task Tiles_AreTheSentenceWords_NotThePlanFocusWords()
    {
        // Issue 233: a plan launch showed the plan's focus words as the blocks.
        var fixture = await ActivityPageFixture.CreateAsync(OpenActivity.Services);
        var (_, words) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA,
            ("바다", "sea"), ("많다", "to be many"), ("도착하다", "to arrive"), ("엽서", "postcard"));
        fixture.Ai.Respond = type => type == typeof(TranslationResponse) ? Sentences() : null;
        await using var translation = await OpenActivity.OpenAsync<TranslationPage>(fixture, "translation", "LoadSentences",
            ("FocusVocabularyIdsParam", string.Join(',', words.Select(word => word.Id))));
        await translation.ClickAsync("start");

        await translation.ClickAsync("mode");
        Tiles().Should().BeEquivalentTo(["바다가", "파래요"], "the tiles are the words of the sentence being translated");

        await translation.ClickAsync("skip");
        translation.Has("tiles").Should().BeFalse("each sentence begins with typing");
        await translation.ClickAsync("mode");
        Tiles().Should().BeEquivalentTo(["바다에", "가요"]);

        IEnumerable<string> Tiles() => Enumerable.Range(0, 2).SelectMany(at => translation.Texts("button", $"tile-{at}"));
    }

    [Fact]
    public async Task NoActiveProfile_LoadsNothingAndGradesNothing()
    {
        await using var fixture = await ActivityPageFixture.CreateAsync();
        fixture.Preferences.ActiveId = string.Empty;
        var (_, page) = await fixture.Renderer.RenderAsync<TranslationPage>();
        fixture.Toasts.Should().Contain(t => t.Text == "No active user profile. Please select a profile first.");

        await fixture.Renderer.InvokeAsync(page, "GradeMe");

        fixture.Ai.Prompts.Should().BeEmpty();
        (await fixture.RowsAsync<UserActivity>()).Should().BeEmpty();
    }

    /// <summary>Opens the page on the owner's focus word, so the real load generates two sentences.</summary>
    private static async Task<OpenActivity> OpenWithSentencesAsync(string? storedTerm = null)
    {
        var fixture = await ActivityPageFixture.CreateAsync(OpenActivity.Services);
        var (_, words) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("바다", "sea"));
        if (storedTerm is not null)
        {
            // Written past the save hook, which trims since issue 357.
            await using var scope = fixture.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database
                .ExecuteSqlInterpolatedAsync(
                    $"UPDATE VocabularyWord SET TargetLanguageTerm = {storedTerm} WHERE Id = {words[0].Id}");
        }
        fixture.Ai.Respond = type => type == typeof(TranslationResponse) ? Sentences() : null;
        var translation = await OpenActivity.OpenAsync<TranslationPage>(fixture, "translation", "LoadSentences", ("FocusVocabularyIdsParam", words[0].Id));
        await translation.ClickAsync("start");
        translation.Text().Should().Contain("Sentence 1 of 2");
        fixture.Ai.Prompts.Clear();
        return translation;
    }
}
