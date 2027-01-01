using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Native.Features.Settings;
using SentenceStudio.Services;

namespace SentenceStudio.Native.iOS.App;

// Settings by language (docs/settings-by-language.md): the Languages page, on the shared
// LanguageSettingsCoordinator and LanguageVoicesCoordinator. Each control saves as it changes.
// The Quiz page shows the same language, with a Language row of its own.
internal sealed partial class AppController
{
    private LanguageSettingsCoordinator? _languageSettings;
    private LanguageVoicesCoordinator? _languageVoices;

    internal LanguageSettingsState LanguageSettings => _languageSettings?.State ?? LanguageSettingsState.Closed;

    /// <summary>The voice rows of the Languages page.</summary>
    internal LanguageVoicesState LanguageVoices => _languageVoices?.State ?? LanguageVoicesState.None;

    /// <summary>A change is being stored: the Profile page's Save waits, as both send the profile.</summary>
    internal bool IsLanguageSettingSaving => _languageSettings?.State.IsSaving == true;

    /// <summary>Each visit to Settings, and each profile save, reads the owner's settings again.</summary>
    private void OpenLanguageSettings()
    {
        if (_disposed || _services is null)
            return;
        if (ShellOwner is not { } owner)
        {
            _languageSettings?.Close();
            _languageVoices?.Close();
            return;
        }
        if (_languageSettings is null)
        {
            var provider = _services.Provider;
            _languageSettings = new LanguageSettingsCoordinator(
                provider.GetRequiredService<SentenceStudio.Data.Stores.IUserProfileWriteStore>(),
                provider.GetRequiredService<DeviceUserScopeProvider>(),
                provider.GetRequiredService<ILogger<LanguageSettingsCoordinator>>(),
                provider.GetRequiredService<DeviceStudySettings>(),
                provider.GetRequiredService<INativeProfileRemoteStore>());
            _languageSettings.Changed += Publish;
            _languageVoices = new LanguageVoicesCoordinator(_languageSettings,
                provider.GetRequiredService<NativeQuizSettings>(),
                provider.GetRequiredService<ILogger<LanguageVoicesCoordinator>>());
            _languageVoices.Changed += Publish;
        }
        _languageSettings.OpenAsync(owner, _lifetime.Token).Observe(error =>
            _logger?.LogWarning(error, "The per-language settings could not be opened."));
    }

    internal void RetryLanguageSettings() => OpenLanguageSettings();

    /// <summary>The picker: All languages (null or empty) or one study language.</summary>
    internal void SelectLanguageSettingsScope(string? language)
    {
        // A refused selection (a save is running) draws the picker again from what is shown.
        if (_languageSettings?.SelectScope(language) != true)
            Publish();
    }

    internal void SetLanguageLevel(string name, string? stored) =>
        SaveLanguageSetting(settings => settings.SetLevelAsync(name, stored, _lifetime.Token));

    internal void SetLanguageSessionMinutes(int minutes) =>
        SaveLanguageSetting(settings => settings.SetSessionMinutesAsync(minutes, _lifetime.Token));

    internal void SetLanguageAppLanguage(string choice) =>
        SaveLanguageSetting(settings => settings.SetAppLanguageAsync(choice, _lifetime.Token));

    /// <summary>The voice of a language shown on the Languages page.</summary>
    internal void SetLanguageVoice(string language, string voice)
    {
        if (_languageVoices is { } voices)
            SaveLanguageSetting(_ => voices.SetAsync(language, voice, _lifetime.Token));
    }

    internal void ResetLanguageSetting(string name) =>
        SaveLanguageSetting(settings => settings.ResetAsync(name, _lifetime.Token));

    private void SaveLanguageSetting(Func<LanguageSettingsCoordinator, Task<LanguageSettingsSaveResult>> save)
    {
        // Not while another action runs: it may change the owner or the language being studied.
        if (_disposed || IsBusy || _languageSettings is not { } settings)
        {
            // The control the learner moved is drawn again from what is stored.
            Publish();
            return;
        }
        SaveAsync().Observe(error => _logger?.LogError(error, "A per-language setting change failed."));

        async Task SaveAsync()
        {
            var result = await save(settings);
            // The app language follows the language being studied: when this change moved it,
            // it is shown at once.
            if (result.AppLanguageMoved)
                await RefreshProfileSummaryAsync();
            // Settings' introduction names two guesses, and one may just have been changed.
            RefreshIntroductions();
        }
    }

    private void CloseLanguageSettings()
    {
        if (_languageSettings is not { } settings)
            return;
        // The Quiz page is drawn from these settings: it closes with them.
        CloseSettings();
        if (_languageVoices is { } voices)
        {
            _languageVoices = null;
            voices.Changed -= Publish;
            voices.Dispose();
        }
        _languageSettings = null;
        settings.Changed -= Publish;
        settings.Dispose();
    }
}
