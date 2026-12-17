using System.Collections.Immutable;
using System.Net.Http;
using System.Text.Json;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Services;

namespace SentenceStudio.Native;

/// <summary>
/// What the device's quiz and speech preferences hold for the signed-in owner: the settings in
/// effect for the language being studied (docs/settings-by-language.md, "Quiz and voice"), and
/// the voices offered for a language. It only reads: <see cref="DeviceStudySettings"/> is the
/// one writer of these preferences.
/// </summary>
public sealed class NativeQuizSettings(
    DeviceUserScopeProvider scope,
    IPreferencesService preferences,
    VocabularyQuizPreferences quiz,
    SpeechVoicePreferences voices,
    INativeQuizSpeechSource? speech = null)
{
    /// <summary>The languages the app offers voices for.</summary>
    public static ImmutableArray<string> Languages { get; } =
        ["Korean", "English", "French", "German", "Spanish"];

    private bool HasOwner(string owner) =>
        !string.IsNullOrWhiteSpace(owner)
        && scope.TryGetUserProfileId(out var active) && active == owner
        && preferences.Get(UserProfileRepository.ActiveProfileIdKey, string.Empty) == owner;

    public NativeQuizSettingsState? Read(string owner, string language = "Korean")
    {
        if (!HasOwner(owner) || !Languages.Contains(language))
            return null;
        return new NativeQuizSettingsState(
            quiz.DisplayDirection,
            quiz.AutoPlayVocabAudio,
            quiz.ShowMnemonicImage,
            quiz.UseTextPrompt,
            quiz.UseAudioPrompt,
            quiz.UsePhotoPrompt,
            quiz.AutoAdvanceDuration,
            language,
            voices.GetVoiceForLanguage(language))
        {
            HideChoicesUntilRevealed = quiz.HideChoicesUntilRevealed,
            HideChoicesRevealDelayMs = quiz.HideChoicesRevealDelayMs,
            HideReferenceTranslationsUntilTapped = quiz.HideReferenceTranslationsUntilTapped
        };
    }

    public async Task<NativeQuizSettingsState?> GetAsync(
        string owner, string language = "Korean",
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var state = Read(owner, language);
        if (state is null)
            return null;
        if (speech is null)
            return state with { ErrorKey = NativeText.ConnectionError };
        try
        {
            var options = await speech.GetVoicesAsync(owner, language, cancellationToken);
            if (!HasOwner(owner))
                return null;
            return state with
            {
                VoiceOptions = options
                    .Where(option => !string.IsNullOrWhiteSpace(option.Id))
                    .Select(option => new NativeQuizVoiceOption(option.Id, option.Name))
                    .ToImmutableArray()
            };
        }
        catch (HttpRequestException) when (HasOwner(owner))
        {
            return state with { ErrorKey = NativeText.ConnectionError };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested
            && HasOwner(owner))
        {
            return state with { ErrorKey = NativeText.ConnectionError };
        }
        catch (JsonException) when (HasOwner(owner))
        {
            return state with { ErrorKey = NativeText.ConnectionError };
        }
    }
}
