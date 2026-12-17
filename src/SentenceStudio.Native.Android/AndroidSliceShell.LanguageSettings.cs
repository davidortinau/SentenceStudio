using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Native.Features.Settings;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Settings by language (docs/settings-by-language.md): the cards at the top of the Settings
/// list, on the shared LanguageSettingsCoordinator iOS uses. Each control saves as it changes.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private LanguageSettingsCoordinator? _languageSettings;

    private LanguageSettingsState LanguageSettings => _languageSettings?.State ?? LanguageSettingsState.Closed;

    /// <summary>A change is being stored: the Profile page's Save waits its turn at the server.</summary>
    private bool IsLanguageSettingSaving => _languageSettings?.State.IsSaving == true;

    /// <summary>
    /// Each Settings visit, each Profile save and each confirmed Sync now reads the owner's
    /// settings again; the scope the learner chose stays. An absent or untrusted owner closes
    /// them, and the next visit tries again.
    /// </summary>
    private void OpenLanguageSettings()
    {
        // The Debug preview has no profile to hold them.
        if (_disposed || _scope is null || _preview)
            return;
        if (MoreOwner() is not { } owner)
        {
            _languageSettings?.Close();
            return;
        }
        if (_languageSettings is null)
        {
            var provider = _scope.ServiceProvider;
            _languageSettings = new LanguageSettingsCoordinator(
                provider.GetRequiredService<UserProfileRepository>(),
                provider.GetRequiredService<DeviceUserScopeProvider>(),
                provider.GetRequiredService<ILogger<LanguageSettingsCoordinator>>(),
                provider.GetRequiredService<DeviceStudySettings>(),
                provider.GetRequiredService<INativeProfileRemoteStore>());
            _languageSettings.Changed += OnMoreChanged;
        }
        var settings = _languageSettings;
        RunMore(() => settings.OpenAsync(owner, _lifetime.Token));
    }

    /// <summary>The picker and the rows of Each language: All languages (empty) or one study language.</summary>
    private void SelectLanguageSettingsScope(string? language)
    {
        if (LanguageSettingsEnabled)
            _languageSettings?.SelectScope(language);
    }

    private void SetLanguageLevel(string name, string? stored) =>
        SaveLanguageSetting(settings => settings.SetLevelAsync(name, stored, _lifetime.Token));

    private void SetLanguageSessionMinutes(int minutes) =>
        SaveLanguageSetting(settings => settings.SetSessionMinutesAsync(minutes, _lifetime.Token));

    private void SetLanguageAppLanguage(string choice) =>
        SaveLanguageSetting(settings => settings.SetAppLanguageAsync(choice, _lifetime.Token));

    private void ResetLanguageSetting(string name) =>
        SaveLanguageSetting(settings => settings.ResetAsync(name, _lifetime.Token));

    /// <summary>
    /// Off while a change is being stored, and while another action or a Profile save runs (a
    /// Profile save changes the studied language these settings are read for).
    /// </summary>
    private bool LanguageSettingsEnabled =>
        !Busy.Value && !IsSettingsPageBlocked && !IsLanguageSettingSaving;

    private void SaveLanguageSetting(Func<LanguageSettingsCoordinator, Task<LanguageSettingsSaveResult>> save)
    {
        if (_disposed || Busy.Value || IsSettingsPageBlocked || _languageSettings is not { } settings)
        {
            // The control the learner moved is drawn again from what is stored.
            Publish(() => { });
            return;
        }
        RunMore(async () =>
        {
            var result = await save(settings);
            // The app language follows the language being studied: when this change moved it,
            // it is shown at once.
            if (result.AppLanguageMoved)
                await RefreshProfileSummaryAsync();
        });
    }

    /// <summary>Owner change, sign-out or disposal: nothing of the earlier owner stays.</summary>
    private void ReleaseLanguageSettings()
    {
        if (_languageSettings is not { } settings)
            return;
        _languageSettings = null;
        settings.Changed -= OnMoreChanged;
        settings.Dispose();
    }
}
