using System.Globalization;
using CoreFoundation;
using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Native.Features.Profile;
using SentenceStudio.Native.Features.Settings;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.iOS.App;

// Source ApplicationController.Profile, .About and the Settings sidebar
// (ApplicationController.Library OpenLearningMode, RefreshProfileSummaryAsync): the Profile,
// Learning mode and About pages on the shared coordinators.
internal sealed partial class AppController
{
    private ProfileCoordinator? _profile;
    private LearningModeSetting? _learningMode;
    private (string Owner, string Name, string Native, string Target)? _profileSummary;
    private NativeReleaseNotes? _releaseNotes;

    internal ProfileCoordinator? Profile => _profile is { IsOpen: true } profile ? profile : null;
    internal bool IsProfileSaving => _profile?.State.IsSaving == true;
    internal LearningModeState LearningMode => _learningMode?.State ?? new(null, false, null);
    internal NativeReleaseNotes? ReleaseNotes => _releaseNotes;
    internal bool IsWhatsNewPresented { get; private set; }
    internal bool IsReleaseNotesLoading { get; private set; }
    internal string? AboutNoticeKey { get; private set; }

    internal static string AppVersion =>
        NSBundle.MainBundle.ObjectForInfoDictionary("CFBundleShortVersionString")?.ToString() ?? string.Empty;

    /// <summary>The Settings profile row: the owner's name and language pair, or null.</summary>
    internal (string Name, string Native, string Target)? ProfileSummary =>
        _profileSummary is { } summary && summary.Owner == Auth.UserId
            ? (summary.Name, summary.Native, summary.Target) : null;

    private string? ShellOwner => Auth is
    {
        Phase: NativePhase.Ready, Destination: NativeDestination.Dashboard, UserId: { Length: > 0 } owner
    } ? owner : null;

    /// <summary>Source OpenProfile: the Settings profile row, for the trusted signed-in owner only.</summary>
    internal void OpenProfile()
    {
        if (_disposed || IsLibraryNavigationBlocked || _services is null)
            return;
        OpenSettingsPage(NativeSettingsPage.Profile);
        if (SettingsPage != NativeSettingsPage.Profile || _profile?.IsOpen == true)
            return;
        var scope = _services.Provider.GetRequiredService<DeviceUserScopeProvider>();
        if (ShellOwner is not { } expected || !scope.TryGetUserProfileId(out var active)
            || !string.Equals(expected, active, StringComparison.Ordinal))
        {
            _logger?.LogWarning("Profile navigation refused an absent or untrusted owner.");
            return;
        }
        _profile ??= new ProfileCoordinator(
            _services.Provider.GetRequiredService<SentenceStudio.Data.Stores.IUserProfileWriteStore>(), scope,
            _services.Provider.GetRequiredService<ILogger<ProfileCoordinator>>(),
            _services.Provider.GetRequiredService<DeviceStudySettings>(),
            _services.Provider.GetRequiredService<INativeProfileRemoteStore>());
        _profile.Changed -= Publish;
        _profile.Changed += Publish;
        var profile = _profile;
        Run(async () => await profile.OpenAsync(expected, _lifetime.Token));
    }

    internal void RetryProfile() => Run(async () =>
    {
        if (_profile is { IsOpen: true } profile)
            await profile.ReloadAsync(_lifetime.Token);
    });

    internal void SaveProfile()
    {
        if (_profile is not { IsOpen: true, State.CanSave: true } profile || IsLanguageSettingSaving)
            return;
        Run(async () =>
        {
            // The Settings profile row and the per-language settings follow a save.
            if (await profile.SaveAsync(_lifetime.Token))
            {
                await RefreshProfileSummaryAsync();
                OpenLanguageSettings();
            }
        });
    }

    /// <summary>A profile edit; ignored while the profile saves (the pickers cannot be turned off yet).</summary>
    internal void EditProfile(Func<ProfileCoordinator, bool> edit)
    {
        if (_profile is { IsOpen: true } profile && !profile.State.IsSaving && !IsBusy)
            edit(profile);
    }

    internal void RequestProfileDelete()
    {
        ProfileDeleteErrorKey = null;
        ProfileDeleteErrorDetailKey = null;
        _profile?.RequestDelete();
    }

    internal void CancelProfileDelete()
    {
        if (!IsDeletingAccount)
            _profile?.CancelDelete();
    }

    internal string ProfileCurrentPassword { get; private set; } = string.Empty;
    internal string ProfileNewPassword { get; private set; } = string.Empty;
    internal string ProfileConfirmPassword { get; private set; } = string.Empty;
    internal bool IsChangingPassword { get; private set; }
    internal string? ProfilePasswordErrorKey { get; private set; }
    internal bool IsDeletingAccount { get; private set; }
    internal string? ProfileDeleteErrorKey { get; private set; }
    /// <summary>The resource key for the server's reason for a refused delete; null shows the generic reason.</summary>
    internal string? ProfileDeleteErrorDetailKey { get; private set; }
    private NativeMessage? _profileToast;
    private NativeMessage? _accountToast;
    private long _profileToastClosedId;
    private long _accountToastClosedId;

    /// <summary>Source Profile.razor CanChangePassword: all three fields and a password the policy accepts.</summary>
    internal bool CanChangePassword =>
        !string.IsNullOrWhiteSpace(ProfileCurrentPassword)
        && SentenceStudio.Contracts.Auth.PasswordPolicy.IsSatisfied(ProfileNewPassword)
        && !string.IsNullOrWhiteSpace(ProfileConfirmPassword);

    /// <summary>The Profile success toast (password changed), until its timer or a tap closes it.</summary>
    internal NativeMessage? ProfileToast =>
        _profileToast is { } toast && toast.Id > _profileToastClosedId ? toast : null;

    /// <summary>The Sign In toast after the account is deleted, until its timer or a tap closes it.</summary>
    internal NativeMessage? AccountToast =>
        _accountToast is { } toast && toast.Id > _accountToastClosedId ? toast : null;

    internal void CloseProfileToast(long id)
    {
        if (id <= _profileToastClosedId)
            return;
        _profileToastClosedId = id;
        Publish();
    }

    internal void CloseAccountToast(long id)
    {
        if (id <= _accountToastClosedId)
            return;
        _accountToastClosedId = id;
        Publish();
    }

    internal void ChangeProfileCurrentPassword(string value) =>
        EditPassword(() => ProfileCurrentPassword = value, ProfileCurrentPassword != value);

    internal void ChangeProfileNewPassword(string value) =>
        EditPassword(() => ProfileNewPassword = value, ProfileNewPassword != value);

    internal void ChangeProfileConfirmPassword(string value) =>
        EditPassword(() => ProfileConfirmPassword = value, ProfileConfirmPassword != value);

    private void EditPassword(Action set, bool changed)
    {
        if (!changed || IsChangingPassword)
            return;
        set();
        ProfilePasswordErrorKey = null;
        Publish();
    }

    /// <summary>Source Profile.razor ChangePassword: match, then policy, then the server.</summary>
    internal void ChangeProfilePassword()
    {
        if (_auth is null || IsChangingPassword || IsBusy || _profile is not { IsOpen: true })
            return;
        if (ProfileNewPassword != ProfileConfirmPassword)
        {
            ProfilePasswordErrorKey = "Profile_PasswordsDoNotMatch";
            Publish();
            return;
        }
        if (!SentenceStudio.Contracts.Auth.PasswordPolicy.IsSatisfied(ProfileNewPassword))
        {
            ProfilePasswordErrorKey = "PasswordPolicy_Error_Generic";
            Publish();
            return;
        }
        var current = ProfileCurrentPassword;
        var replacement = ProfileNewPassword;
        IsChangingPassword = true;
        ProfilePasswordErrorKey = null;
        Run(async () =>
        {
            try
            {
                if (await _auth.ChangePasswordAsync(current, replacement, _lifetime.Token))
                {
                    ProfileCurrentPassword = ProfileNewPassword = ProfileConfirmPassword = string.Empty;
                    _profileToast = NativeMessage.Success("Profile_PasswordChanged");
                }
                else
                {
                    ProfilePasswordErrorKey = "Profile_PasswordChangeFailed";
                }
            }
            finally
            {
                IsChangingPassword = false;
            }
        });
    }

    /// <summary>
    /// Source Profile.razor ConfirmDelete: the server deletes the account, then Sign In shows
    /// "Account deleted." A refused request keeps the session and shows the reason on Profile.
    /// </summary>
    internal void ConfirmProfileDelete()
    {
        if (_auth is null || IsDeletingAccount || IsBusy || _profile is not { IsOpen: true })
            return;
        IsDeletingAccount = true;
        ProfileDeleteErrorKey = null;
        ProfileDeleteErrorDetailKey = null;
        Run(async () =>
        {
            NativeAccountDeletionResult result;
            try
            {
                result = await _auth.DeleteAccountAsync(_lifetime.Token);
            }
            finally
            {
                IsDeletingAccount = false;
            }
            if (!result.Deleted)
            {
                _profile?.CancelDelete();
                // A changed owner already blocked the session; Sign In shows that state.
                if (result.AuthState.UserId is not null)
                {
                    ProfileDeleteErrorKey = "Profile_DeletionFailed";
                    ProfileDeleteErrorDetailKey = result.FailureDetailKey;
                }
                Auth = result.AuthState;
                return;
            }
            CloseSettings();
            CloseSettingsPages(force: true);
            ClearProfilePasswords();
            Auth = result.AuthState;
            Password = string.Empty;
            ShowPassword = false;
            FocusedSecret = null;
            _accountToast = NativeMessage.Success("Profile_AccountDeleted");
        });
    }

    private void ClearProfilePasswords()
    {
        ProfileCurrentPassword = ProfileNewPassword = ProfileConfirmPassword = string.Empty;
        ProfilePasswordErrorKey = null;
        ProfileDeleteErrorKey = null;
        ProfileDeleteErrorDetailKey = null;
        _profileToast = null;
    }

    /// <summary>Leaving Profile keeps unsaved edits (source keeps the coordinator open), unless forced.</summary>
    private void CloseProfile(bool force)
    {
        if (_profile is not { } profile || (!force && profile.HasUnsavedChanges))
            return;
        profile.Changed -= Publish;
        profile.Close();
        // Typed passwords never outlive the page.
        ClearProfilePasswords();
        if (force)
        {
            profile.Dispose();
            _profile = null;
        }
    }

    internal void OpenLearningMode()
    {
        if (_disposed || IsLibraryNavigationBlocked || _services is null)
            return;
        OpenSettingsPage(NativeSettingsPage.LearningMode);
        if (SettingsPage != NativeSettingsPage.LearningMode)
            return;
        var provider = _services.Provider;
        if (ShellOwner is not { } owner)
        {
            _learningMode?.Close();
            return;
        }
        if (_learningMode is null)
        {
            _learningMode = new LearningModeSetting(
                provider.GetRequiredService<DeviceUserScopeProvider>(),
                provider.GetRequiredService<SentenceStudio.Data.Stores.IVocabularyProgressStore>(),
                provider.GetRequiredService<SentenceStudio.Data.Stores.IUserProfileWriteStore>(),
                provider.GetRequiredService<INativeProfileRemoteStore>(),
                provider.GetRequiredService<ILogger<LearningModeSetting>>());
            _learningMode.Changed += Publish;
        }
        _learningMode.OpenAsync(owner).Observe(error =>
            _logger?.LogWarning(error, "Learning mode could not be read."));
    }

    internal void SelectLearningMode(LearningMode mode)
    {
        if (_learningMode is not { } setting || setting.State is not { Mode: { } current, Saving: false }
            || current == mode)
            return;
        setting.SetAsync(mode).Observe(error =>
            _logger?.LogWarning(error, "Learning mode could not be saved."));
    }

    internal void OpenAbout()
    {
        OpenSettingsPage(NativeSettingsPage.About);
        if (SettingsPage == NativeSettingsPage.About)
            AboutNoticeKey = null;
    }

    /// <summary>Source OpenWhatsNew: the release notes for this version, read once.</summary>
    internal void OpenWhatsNew()
    {
        if (_disposed || _services is null || IsReleaseNotesLoading || SettingsPage != NativeSettingsPage.About)
            return;
        AboutNoticeKey = null;
        if (_releaseNotes is not null)
        {
            IsWhatsNewPresented = true;
            Publish();
            return;
        }
        IsReleaseNotesLoading = true;
        Publish();
        LoadReleaseNotesAsync(_services.Provider.GetRequiredService<ReleaseNotesService>())
            .Observe(error => _logger?.LogWarning(error, "Release notes could not be shown."));
    }

    private async Task LoadReleaseNotesAsync(ReleaseNotesService service)
    {
        try
        {
            _releaseNotes = await NativeReleaseNotes.ForAppVersionAsync(service, AppVersion);
            if (_releaseNotes is null)
                AboutNoticeKey = "Settings_NoReleaseNotes";
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Release notes could not be read.");
            AboutNoticeKey = "NativeSettings_ReleaseNotesFailed";
        }
        finally
        {
            IsReleaseNotesLoading = false;
        }
        if (_disposed)
            return;
        IsWhatsNewPresented = _releaseNotes is not null && SettingsPage == NativeSettingsPage.About;
        Publish();
    }

    internal void DismissWhatsNew()
    {
        if (!IsWhatsNewPresented)
            return;
        IsWhatsNewPresented = false;
        Publish();
    }

    /// <summary>
    /// Each visit to Settings reads the row again, the per-language settings, and an open,
    /// unedited Profile.
    /// </summary>
    private void OnSettingsSelected()
    {
        RefreshProfileSummaryAsync().Observe(error =>
            _logger?.LogWarning(error, "The Settings profile row could not read the profile."));
        OpenLanguageSettings();
        if (_profile is { IsOpen: true, HasUnsavedChanges: false } profile && !IsBusy)
            Run(() => profile.ReloadAsync(_lifetime.Token));
    }

    /// <summary>The name and languages on the Settings profile row, read for the signed-in owner only.</summary>
    private async Task RefreshProfileSummaryAsync()
    {
        if (_services is null || ShellOwner is not { } owner)
            return;
        try
        {
            var profile = await _services.Provider.GetRequiredService<SentenceStudio.Data.Stores.IUserProfileStore>()
                .GetByIdAsync(owner, _lifetime.Token);
            if (profile is null || Auth.UserId != owner)
                return;
            var languageSettings = await _services.Provider.GetRequiredService<SentenceStudio.Data.Stores.IUserProfileStore>()
                .GetLanguageSettingsAsync(owner, _lifetime.Token);
            if (Auth.UserId != owner)
                return;
            ApplyDisplayCulture(owner, profile, languageSettings);
            var summary = (owner, profile.Name ?? string.Empty,
                profile.NativeLanguage ?? string.Empty, profile.TargetLanguage ?? string.Empty);
            if (_profileSummary == summary)
                return;
            _profileSummary = summary;
            Publish();
        }
        catch (OperationCanceledException) when (_disposed)
        {
        }
        catch (Exception ex) when (!_disposed)
        {
            _logger?.LogWarning(ex, "The Settings profile row could not read the profile.");
        }
    }

    private async Task ApplyAccountLanguageAsync(string owner)
    {
        if (_services is null)
            return;
        try
        {
            var profiles = _services.Provider.GetRequiredService<SentenceStudio.Data.Stores.IUserProfileStore>();
            if (await profiles.GetByIdAsync(owner, _lifetime.Token) is { } profile)
                ApplyDisplayCulture(owner, profile, await profiles.GetLanguageSettingsAsync(owner, _lifetime.Token));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !_disposed)
        {
            _logger?.LogWarning(ex, "The language of the signed-in account could not be read.");
        }
    }

    /// <summary>
    /// Source Profile.razor Save (Localize.SetCulture) and IdentityAuthService
    /// ApplyLocaleFromActiveProfileAsync at sign-in and restore: the owner's display
    /// language becomes the UI language at once. Native auth has no profile repository
    /// (NativeSliceRegistration), so the shell applies it from its owner-checked read.
    /// The main thread's culture is the one the views read, so it is set there.
    /// </summary>
    private void ApplyDisplayCulture(string owner, UserProfile profile, LearnerSettingsOverview? languageSettings)
    {
        void Apply()
        {
            if (_disposed || Auth.UserId != owner)
                return;
            var before = CultureInfo.CurrentUICulture.Name;
            LocaleProfileApplication.ApplyLocaleFromProfile(profile, _logger, languageSettings);
            if (CultureInfo.CurrentUICulture.Name != before)
                NotifyChanged();
        }

        if (NSThread.IsMain)
            Apply();
        else
            DispatchQueue.MainQueue.DispatchAsync(Apply);
    }

    private void CloseSettingsPages(bool force)
    {
        CloseProfile(force);
        if (force && _learningMode is { } learning)
        {
            learning.Close();
            learning.Changed -= Publish;
            learning.Dispose();
            _learningMode = null;
        }
        IsWhatsNewPresented = false;
        AboutNoticeKey = null;
        if (force)
        {
            _profileSummary = null;
            CloseLanguageSettings();
        }
    }
}
