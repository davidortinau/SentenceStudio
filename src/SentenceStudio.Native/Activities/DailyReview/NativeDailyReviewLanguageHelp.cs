using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native;

/// <summary>
/// The quiz's sentence grader, without its committer, so nothing is scored; and one short prompt
/// for a phrase. Both go through the signed-in learner's own gateways.
/// </summary>
internal sealed class NativeDailyReviewLanguageHelp(
    IServiceScopeFactory scopes, IOwnerBoundNativeAiGateway? ai) : IDailyReviewLanguageHelp
{
    public async Task<DailyReviewSentenceGrade> GradeAsync(string owner, string sentence, VocabularyWord word,
        string targetLanguage, string nativeLanguage, CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        return DailyReviewSentenceGrade.From(await scope.ServiceProvider.GetRequiredService<INativeQuizSentenceGrader>()
            .GradeAsync(owner, sentence, word, targetLanguage, nativeLanguage, cancellationToken), word.TargetLanguageTerm ?? string.Empty);
    }

    public async Task<string?> WritePhraseAsync(string owner, string prompt, CancellationToken cancellationToken) =>
        ai is null ? null : await ai.SendPromptAsync<string>(owner, prompt, cancellationToken);

    // The fast models said things of the learner's answers that had not happened.
    public async Task<string?> WriteNoteAsync(string owner, string prompt, CancellationToken cancellationToken) =>
        ai is null ? null : await ai.SendPromptAsync<string>(owner, prompt, SentenceStudio.Services.AiTier.Reasoning, "low", cancellationToken);

    public async Task<BulkTranslationResponse?> TranslateAsync(string owner, string prompt, CancellationToken cancellationToken) =>
        ai is null ? null : await ai.SendPromptAsync<BulkTranslationResponse>(owner, prompt, cancellationToken);
}

/// <summary>A head without a microphone: the learner goes on without recording.</summary>
internal sealed class UnavailableNativeVoiceAudio : INativeVoiceAudio
{
    public Task<bool> RequestMicrophoneAsync(CancellationToken cancellationToken) => Task.FromResult(false);
    public Task StartAsync(Action<byte[]> microphone, Action<double> level, Action playbackIdle) =>
        Task.FromException(new InvalidOperationException("This head has no microphone."));
    public void Play(byte[] pcm16) { }
    public void ClearPlayback() { }
    public void Stop() { }
}
