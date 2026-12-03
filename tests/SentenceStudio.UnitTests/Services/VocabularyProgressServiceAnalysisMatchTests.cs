using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using SentenceStudio.UnitTests.PlanGeneration;
using Xunit;

namespace SentenceStudio.UnitTests.Services;

/// <summary>
/// Issue 483: Writing, Translation, Scene and Conversation hand the grader's vocabulary analysis
/// to <see cref="VocabularyProgressService.ExtractAndScoreVocabularyAsync"/>, which finds each
/// dictionary form among the learner's words. A word saved before issue 357 can hold white space
/// around its term, and must still be credited when the grader names the clean form. On real
/// SQLite: the attempt and the stored term are read back from the database.
/// </summary>
public class VocabularyProgressServiceAnalysisMatchTests : IClassFixture<PlanGenerationTestFixture>
{
    private const string UserId = PlanGenerationTestFixture.TestUserId;

    private readonly PlanGenerationTestFixture _fixture;
    private readonly VocabularyProgressService _service;

    public VocabularyProgressServiceAnalysisMatchTests(PlanGenerationTestFixture fixture)
    {
        _fixture = fixture;
        _fixture.ClearAllData();
        _fixture.SeedUserProfile();
        var scope = fixture.ServiceProvider.CreateScope();
        var loggers = scope.ServiceProvider.GetRequiredService<ILoggerFactory>();
        _service = new VocabularyProgressService(
            scope.ServiceProvider.GetRequiredService<VocabularyProgressRepository>(),
            new VocabularyLearningContextRepository(fixture.ServiceProvider,
                loggers.CreateLogger<VocabularyLearningContextRepository>()),
            loggers.CreateLogger<VocabularyProgressService>(), fixture.ServiceProvider);
    }

    [Theory]
    [InlineData("먹다\n")]
    [InlineData("먹다\r\n")]
    [InlineData(" 먹다")]
    [InlineData("\t먹다 ")]
    public async Task AWordStoredWithWhiteSpaceAroundItsTerm_IsCreditedWhenTheGraderNamesTheCleanTerm(string storedTerm)
    {
        var words = SeedWordsStoredAs("학교", storedTerm);
        var word = words[1];

        var results = await Score(words, Graded("먹다", "먹었어요"));

        results.Should().ContainSingle("the graded form is this learner's word")
            .Which.Word.Id.Should().Be(word.Id);
        results[0].UpdatedProgress.TotalAttempts.Should().Be(1, "one use is one attempt");
        var row = Progress().Should().ContainSingle("only the word that was used gets a progress row").Subject;
        (row.VocabularyWordId, row.UserId, row.TotalAttempts, row.CorrectAttempts)
            .Should().Be((word.Id, UserId, 1, 1));
        var attempt = Attempts().Should().ContainSingle("the attempt is recorded once").Subject;
        (attempt.VocabularyProgressId, attempt.Activity, attempt.WasCorrect).Should().Be((row.Id, "Writing", true));
        StoredTerm(word.Id).Should().Be(storedTerm, "the stored term is left as it is");
    }

    [Fact]
    public async Task ACleanStoredTerm_IsCreditedWhenTheGraderPutsWhiteSpaceAroundItsForm()
    {
        var words = SeedWordsStoredAs("먹다");

        var results = await Score(words, Graded("먹다 \n"));

        results.Should().ContainSingle().Which.Word.Id.Should().Be(words[0].Id);
        Attempts().Should().ContainSingle()
            .Which.ExpectedAnswer.Should().Be("먹다", "the attempt keeps the form without the grader's white space");
    }

    [Fact]
    public async Task TheSameFormGivenWithAndWithoutWhiteSpace_IsOneAttempt()
    {
        var words = SeedWordsStoredAs("먹다\n");

        var results = await Score(words, Graded("먹다"), Graded("먹다 "));

        results.Should().ContainSingle("first occurrence wins");
        Progress().Should().ContainSingle().Which.TotalAttempts.Should().Be(1);
        Attempts().Should().ContainSingle();
    }

    [Fact]
    public async Task TheWordStoredExactlyAsGraded_IsTakenBeforeOneThatOnlyMatchesTrimmed()
    {
        var words = SeedWordsStoredAs("먹다\n", "먹다");

        var results = await Score(words, Graded("먹다"));

        results.Should().ContainSingle().Which.Word.Id.Should().Be(words[1].Id,
            "the word that matched before the trim still gets the attempt");
        Progress().Should().ContainSingle().Which.VocabularyWordId.Should().Be(words[1].Id);
    }

    [Fact]
    public async Task AWordWithNoTerm_DoesNotStopTheOthersBeingCredited()
    {
        var words = SeedWordsStoredAs(null, "  ", "먹다");

        var results = await Score(words, Graded("   "), Graded("먹다"));

        results.Should().ContainSingle("a blank form names no word, and a word with no term matches nothing")
            .Which.Word.Id.Should().Be(words[2].Id);
        Progress().Should().ContainSingle().Which.VocabularyWordId.Should().Be(words[2].Id);
    }

    [Fact]
    public async Task ADifferentTerm_IsStillNotCredited()
    {
        var words = SeedWordsStoredAs("먹다\n");

        var results = await Score(words, Graded("먹"), Graded("먹다가"), Graded("마시다"));

        results.Should().BeEmpty("trimming white space does not make a part of a term the term");
        Progress().Should().BeEmpty();
        Attempts().Should().BeEmpty();
    }

    private static VocabularyAnalysis Graded(string dictionaryForm, string usedForm = "used") =>
        new() { DictionaryForm = dictionaryForm, UsedForm = usedForm, UsageCorrect = true };

    private Task<List<VocabScoringResult>> Score(List<VocabularyWord> words, params VocabularyAnalysis[] analysis) =>
        _service.ExtractAndScoreVocabularyAsync(analysis.ToList(), words, UserId, "Writing", 1.5f);

    /// <summary>
    /// The learner's words as an activity loads them, each stored with exactly the term given.
    /// Every save trims a term now (issue 357), so the term is written past the save, the way a
    /// row from before that fix sits in a learner's database.
    /// </summary>
    private List<VocabularyWord> SeedWordsStoredAs(params string?[] storedTerms)
    {
        var resource = _fixture.SeedResource(vocabWordCount: storedTerms.Length);
        var ids = _fixture.GetResourceVocabularyWordIds(resource.Id);
        using var scope = _fixture.ServiceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        for (var i = 0; i < ids.Count; i++)
        {
            db.Database.ExecuteSqlInterpolated(
                $"UPDATE VocabularyWord SET TargetLanguageTerm = {storedTerms[i]} WHERE Id = {ids[i]}");
        }

        var stored = db.VocabularyWords.AsNoTracking().Where(w => ids.Contains(w.Id)).ToList();
        var words = ids.Select(id => stored.Single(w => w.Id == id)).ToList();
        words.Select(w => w.TargetLanguageTerm).Should().Equal(storedTerms, "the test's words are stored untrimmed");
        return words;
    }

    private string? StoredTerm(string wordId)
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        return scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().VocabularyWords
            .AsNoTracking().Single(w => w.Id == wordId).TargetLanguageTerm;
    }

    private List<VocabularyProgress> Progress()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        return scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().VocabularyProgresses
            .AsNoTracking().ToList();
    }

    private List<VocabularyLearningContext> Attempts()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        return scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().VocabularyLearningContexts
            .AsNoTracking().ToList();
    }
}
