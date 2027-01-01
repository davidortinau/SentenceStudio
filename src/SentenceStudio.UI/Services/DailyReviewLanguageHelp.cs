using SentenceStudio.Services;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.WebUI.Services;

/// <summary>
/// The quiz's "Use in a sentence" grader without what records it, so nothing is scored, and one short
/// prompt for a phrase. Registered for the WebApp and the MAUI heads.
/// </summary>
public sealed class DailyReviewLanguageHelp(
    TeacherService teacher, AiService ai, BlazorLocalizationService localize) : IDailyReviewLanguageHelp
{
    public async Task<DailyReviewSentenceGrade> GradeAsync(string owner, string sentence, VocabularyWord word,
        string targetLanguage, string nativeLanguage, CancellationToken cancellationToken)
    {
        var grade = await teacher.GradeTargetWordSentence(sentence, word, targetLanguage, nativeLanguage);
        cancellationToken.ThrowIfCancellationRequested();
        var analysis = VocabQuizSentenceUsagePolicy.GetTargetWordAnalysis(grade, word, targetLanguage);
        var right = analysis is { UsageCorrect: true };
        return DailyReviewSentenceGrade.From(new VocabQuizSentenceGrade(sentence, right,
            string.IsNullOrWhiteSpace(analysis?.UsageExplanation)
                ? localize.Get(right ? "NativeVocabQuiz_SentenceMeaningful" : "NativeVocabQuiz_SentenceUnclear", word.TargetLanguageTerm)
                : analysis.UsageExplanation,
            grade.Accuracy, grade.Fluency, grade.AccuracyExplanation ?? string.Empty, grade.FluencyExplanation ?? string.Empty,
            grade.GrammarNotes?.RecommendedTranslation ?? string.Empty, grade.GrammarNotes?.Explanation ?? string.Empty)
        {
            TargetUsedForm = analysis?.UsedForm,
            CorrectedSentence = grade.CorrectedSentence,
            HasVerifiedTargetUse = analysis is not null
                && VocabQuizSentenceUsagePolicy.HasVerifiedTargetUse(sentence, word, targetLanguage, analysis.UsedForm),
        }, word.TargetLanguageTerm ?? string.Empty);
    }

    public async Task<string?> WritePhraseAsync(string owner, string prompt, CancellationToken cancellationToken) =>
        await ai.SendPrompt<string>(prompt, cancellationToken);

    // The fast models said things of the learner's answers that had not happened.
    public async Task<string?> WriteNoteAsync(string owner, string prompt, CancellationToken cancellationToken) =>
        await ai.SendPrompt<string>(prompt, cancellationToken, AiTier.Reasoning, "low");

    public async Task<BulkTranslationResponse?> TranslateAsync(string owner, string prompt, CancellationToken cancellationToken) =>
        await ai.SendPrompt<BulkTranslationResponse>(prompt, cancellationToken);
}
