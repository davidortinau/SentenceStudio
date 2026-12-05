using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Native.Features.Profile;
using SentenceStudio.Native.Features.Settings;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.iOS.Next;

// Source ApplicationController.Profile, .About and the Settings sidebar
// (ApplicationController.Library OpenLearningMode, RefreshProfileSummaryAsync): the Profile,
// Learning mode and About pages on the shared coordinators.
internal sealed partial class NextApplicationController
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
            _services.Provider.GetRequiredService<UserProfileRepository>(), scope,
            _services.Provider.GetRequiredService<ILogger<ProfileCoordinator>>(),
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
        if (_profile is not { IsOpen: true, State.CanSave: true } profile)
            return;
        Run(async () =>
        {
            // The Settings profile row follows a save.
            if (await profile.SaveAsync(_lifetime.Token))
                await RefreshProfileSummaryAsync();
        });
    }

    /// <summary>A profile edit; ignored while the profile saves (the pickers cannot be turned off yet).</summary>
    internal void EditProfile(Func<ProfileCoordinator, bool> edit)
    {
        if (_profile is { IsOpen: true } profile && !profile.State.IsSaving && !IsBusy)
            edit(profile);
    }

    internal void RequestProfileDelete() => _profile?.RequestDelete();

    internal void CancelProfileDelete() => _profile?.CancelDelete();

    /// <summary>Leaving Profile keeps unsaved edits (source keeps the coordinator open), unless forced.</summary>
    private void CloseProfile(bool force)
    {
        if (_profile is not { } profile || (!force && profile.HasUnsavedChanges))
            return;
        profile.Changed -= Publish;
        profile.Close();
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
                provider.GetRequiredService<VocabularyProgressRepository>(),
                provider.GetRequiredService<UserProfileRepository>(),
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

    /// <summary>Each visit to Settings reads the row again, and an open, unedited Profile.</summary>
    private void OnSettingsSelected()
    {
        RefreshProfileSummaryAsync().Observe(error =>
            _logger?.LogWarning(error, "The Settings profile row could not read the profile."));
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
            var profile = await _services.Provider.GetRequiredService<UserProfileRepository>()
                .GetByIdAsync(owner, _lifetime.Token);
            if (profile is null || Auth.UserId != owner)
                return;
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
            _profileSummary = null;
    }
}
