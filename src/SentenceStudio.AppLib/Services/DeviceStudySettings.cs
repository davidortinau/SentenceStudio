#nullable enable
using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;

namespace SentenceStudio.Services;

/// <summary>
/// The quiz and voice settings on this device (docs/settings-by-language.md, "Quiz and voice").
/// The learner's rows are the settings; the device's preferences hold the values in effect for
/// the language being studied, so the quiz and the speech code keep reading them at once. This
/// class is the only writer of those preferences: it copies the rows onto them
/// (<see cref="ApplyAsync"/>) and stores a change as a row first (<see cref="SetAsync"/>,
/// <see cref="SetVoiceAsync"/>).
/// </summary>
public sealed class DeviceStudySettings
{
    /// <summary>
    /// Set once the values this device held before the settings were rows have been moved to
    /// rows. The vocab_quiz_ prefix keeps it per learner on the web, whose preferences are; on
    /// a phone the preferences belong to the device, and so does the move.
    /// </summary>
    public const string MovedKey = "vocab_quiz_settings_moved_to_rows";

    private readonly SentenceStudio.Data.Stores.IUserProfileStore _profiles;
    private readonly VocabularyQuizPreferences _quiz;
    private readonly SpeechVoicePreferences _voices;
    private readonly IPreferencesService _preferences;
    private readonly ILogger<DeviceStudySettings> _logger;
    // One at a time for a learner: a change and a sync's apply must not interleave their
    // writes. Per learner, because the web serves every learner from this one instance.
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new(StringComparer.Ordinal);

    public DeviceStudySettings(
        SentenceStudio.Data.Stores.IUserProfileStore profiles, VocabularyQuizPreferences quiz, SpeechVoicePreferences voices,
        IPreferencesService preferences, ILogger<DeviceStudySettings> logger)
    {
        _profiles = profiles;
        _quiz = quiz;
        _voices = voices;
        _preferences = preferences;
        _logger = logger;
    }

    /// <summary>
    /// Copies the learner's settings for the language they study onto this device. Call it once
    /// the owner is known, after a sync, after the studied language changes and after a change
    /// to a setting. False, with the device left as it was, for an absent owner or a learner
    /// with no profile here.
    /// </summary>
    public async Task<bool> ApplyAsync(string? owner, CancellationToken cancellationToken = default)
    {
        var gate = Gate(owner);
        await gate.WaitAsync(cancellationToken);
        try
        {
            return await ApplyLockedAsync(owner, cancellationToken) is not null;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Stores a quiz setting and applies it. <paramref name="scope"/> is the language Settings
    /// shows, or null for All languages; where the value goes follows
    /// <see cref="LearnerSettingsOverview.WritesOwn"/>. A null <paramref name="value"/> takes
    /// the scope language's own value away. False, with nothing changed, when it was not stored.
    /// </summary>
    public async Task<bool> SetAsync(
        string? owner, string? scope, string name, string? value, CancellationToken cancellationToken = default)
    {
        if (!LearnerSettings.QuizNames.Contains(name))
        {
            _logger.LogWarning("A quiz setting was not saved: {Name} is not one.", name);
            return false;
        }
        var gate = Gate(owner);
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (await ApplyLockedAsync(owner, cancellationToken) is not { } overview)
                return false;
            var language = LearnerProfileOptions.NormalizeLanguage(scope);
            if (value is null && language is null)
            {
                _logger.LogWarning("A quiz setting was not reset: a reset belongs to one language.");
                return false;
            }
            var target = value is null || overview.WritesOwn(language, name) ? language! : LearnerSettings.AllLanguages;
            // Rows with every prompt type off show the word as text (LearnerQuizSettings.Resolve).
            // A prompt turned on ends that, so the text the learner sees on is stored first, or
            // it would go off by itself.
            if (value == LearnerSettings.Yes
                && name is LearnerSettings.QuizPromptAudio or LearnerSettings.QuizPromptPhoto
                && overview.Own.InEffect(language, LearnerSettings.QuizPromptText) is { Value: LearnerSettings.No } text
                && LearnerQuizSettings.Resolve(overview.Own, language).PromptText
                && !await _profiles.SetLanguageSettingAsync(owner, text.IsOwn ? language! : LearnerSettings.AllLanguages,
                    LearnerSettings.QuizPromptText, LearnerSettings.Yes, cancellationToken))
                return false;
            if (!await _profiles.SetLanguageSettingAsync(owner, target, name, value, cancellationToken))
                return false;
            return await ApplyLockedAsync(owner, cancellationToken) is not null;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Stores the speech voice of one language and applies it; a null or empty
    /// <paramref name="voiceId"/> goes back to the language's default voice.
    /// </summary>
    public async Task<bool> SetVoiceAsync(
        string? owner, string language, string? voiceId, CancellationToken cancellationToken = default)
    {
        var gate = Gate(owner);
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (await ApplyLockedAsync(owner, cancellationToken) is null)
                return false;
            if (!await _profiles.SetLanguageSettingAsync(
                    owner, language, LearnerSettings.Voice, string.IsNullOrEmpty(voiceId) ? null : voiceId, cancellationToken))
                return false;
            return await ApplyLockedAsync(owner, cancellationToken) is not null;
        }
        finally
        {
            gate.Release();
        }
    }

    private SemaphoreSlim Gate(string? owner) => _gates.GetOrAdd(owner ?? string.Empty, _ => new SemaphoreSlim(1, 1));

    private async Task<LearnerSettingsOverview?> ApplyLockedAsync(string? owner, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(owner))
        {
            _logger.LogWarning("The quiz and voice settings were not applied: no owner.");
            return null;
        }
        var overview = await _profiles.GetLanguageSettingsAsync(owner, cancellationToken);
        if (overview is null)
            return null;
        if (!_preferences.Get(MovedKey, false))
        {
            // Before the first apply, which would replace them with the rows' values.
            if (!await _profiles.AddDeviceSettingsWhereAbsentAsync(owner, HeldOnThisDevice(overview), cancellationToken))
                return null;
            _preferences.Set(MovedKey, true);
            overview = await _profiles.GetLanguageSettingsAsync(owner, cancellationToken);
            if (overview is null)
                return null;
        }

        var quiz = LearnerQuizSettings.Resolve(overview.Own, overview.StudiedLanguage);
        if (_quiz.DisplayDirection != quiz.Direction) _quiz.DisplayDirection = quiz.Direction;
        if (_quiz.AutoPlayVocabAudio != quiz.AutoplayWord) _quiz.AutoPlayVocabAudio = quiz.AutoplayWord;
        if (_quiz.ShowMnemonicImage != quiz.ShowMnemonic) _quiz.ShowMnemonicImage = quiz.ShowMnemonic;
        if (_quiz.AutoAdvanceDuration != quiz.AdvanceMs) _quiz.AutoAdvanceDuration = quiz.AdvanceMs;
        if (_quiz.UseTextPrompt != quiz.PromptText) _quiz.UseTextPrompt = quiz.PromptText;
        if (_quiz.UseAudioPrompt != quiz.PromptAudio) _quiz.UseAudioPrompt = quiz.PromptAudio;
        if (_quiz.UsePhotoPrompt != quiz.PromptPhoto) _quiz.UsePhotoPrompt = quiz.PromptPhoto;
        if (_quiz.HideChoicesUntilRevealed != quiz.ChoicesHidden) _quiz.HideChoicesUntilRevealed = quiz.ChoicesHidden;
        if (_quiz.HideChoicesRevealDelayMs != quiz.ChoicesRevealMs) _quiz.HideChoicesRevealDelayMs = quiz.ChoicesRevealMs;
        if (_quiz.HideReferenceTranslationsUntilTapped != quiz.ReferenceTranslationsHidden)
            _quiz.HideReferenceTranslationsUntilTapped = quiz.ReferenceTranslationsHidden;

        foreach (var language in VoiceLanguages(overview))
        {
            var chosen = overview.Own.Own(language, LearnerSettings.Voice) ?? string.Empty;
            if (_preferences.Get(SpeechVoicePreferences.GetPreferenceKey(language), string.Empty) != chosen)
                _voices.SetVoiceForLanguage(language, chosen);
        }
        return overview;
    }

    // What this device holds that differs from a learner who chose nothing: only that is worth
    // a row, and a device left on the defaults must not outvote another device's choice.
    private List<(string Language, string Name, string Value)> HeldOnThisDevice(LearnerSettingsOverview overview)
    {
        var held = new LearnerQuizSettings(
            _quiz.DisplayDirection, _quiz.AutoPlayVocabAudio, _quiz.ShowMnemonicImage, _quiz.AutoAdvanceDuration,
            _quiz.UseTextPrompt, _quiz.UseAudioPrompt, _quiz.UsePhotoPrompt,
            _quiz.HideChoicesUntilRevealed, _quiz.HideChoicesRevealDelayMs, _quiz.HideReferenceTranslationsUntilTapped);
        var values = new List<(string Language, string Name, string Value)>();
        foreach (var name in LearnerSettings.QuizNames)
        {
            var stored = held.Stored(name);
            if (stored != LearnerQuizSettings.Defaults.Stored(name))
                values.Add((LearnerSettings.AllLanguages, name, stored));
        }
        foreach (var language in VoiceLanguages(overview))
        {
            var voice = _preferences.Get(SpeechVoicePreferences.GetPreferenceKey(language), string.Empty);
            if (voice.Length > 0)
                values.Add((language, LearnerSettings.Voice, voice));
        }
        return values;
    }

    // Every language the app has a voice list for, and any other the learner studies.
    private static IEnumerable<string> VoiceLanguages(LearnerSettingsOverview overview) =>
        LearnerProfileOptions.Languages.Concat(overview.Languages).Distinct(StringComparer.Ordinal);
}
