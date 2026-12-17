using System.Globalization;
using CoreFoundation;
using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Services;

namespace SentenceStudio.Native.iOS.App;

internal sealed partial class AppController : IDisposable
{
    private readonly CancellationTokenSource _lifetime = new();
    private NativeServices? _services;
    private NativeAuthPresenter? _auth;
    private SettingsCoordinator? _settings;
    private ILogger<AppController>? _logger;
    private string? _voiceOperationErrorKey;
    private bool _started;
    private bool _disposed;

    internal event Action? Changed;
    internal NativeAuthState Auth { get; private set; } =
        new(NativePhase.Loading, NativeDestination.SignIn);
    internal bool IsLaunching { get; private set; } = true;
    internal bool IsBusy { get; private set; }
    internal string Email { get; private set; } = string.Empty;
    internal string Password { get; private set; } = string.Empty;
    internal bool RememberMe { get; private set; }
    internal bool ShowPassword { get; private set; }
    internal bool HasAuthenticatedShell => Auth is
        { Phase: NativePhase.Ready, Destination: NativeDestination.Dashboard, UserId: { Length: > 0 } };
    // Source ApplicationController canAuthenticate: the sign-in form waits for the auth service
    // and for a stored session to finish restoring.
    internal bool CanAuthenticate => _auth is not null && Auth.Phase != NativePhase.Loading;
    internal bool CanSignIn => !IsBusy && CanAuthenticate
        && !string.IsNullOrWhiteSpace(Email) && !string.IsNullOrWhiteSpace(Password);
    internal SettingsState Settings
    {
        get
        {
            var state = _settings?.State ?? new(false, true, null, false, null, null);
            return _voiceOperationErrorKey is null ? state
                : state with { VoiceLoading = false, VoiceErrorKey = _voiceOperationErrorKey };
        }
    }

    internal static string Text(string key) =>
        NativeLocalizedText.Get(key, CultureInfo.CurrentUICulture);

    // Profiles store language names in English ("Korean"); the learner reads them in the
    // display language. A name the app does not list is shown as stored.
    internal static string LanguageName(string language) =>
        NativeStudyBoard.LanguageNameKey(language) is { } key ? Text(key) : language;

    internal void Start()
    {
        if (_started || _disposed)
            return;
        _started = true;
        Run(InitializeAsync);
    }

    private async Task InitializeAsync()
    {
        try
        {
            _services = NativeServices.Create();
            _logger = _services.Provider.GetRequiredService<ILogger<AppController>>();
            NativeAudioSession.UsePlayback(_logger);
            var preferences = _services.Provider.GetRequiredService<IPreferencesService>();
            RememberMe = preferences.Get("remember_me", false);
            if (RememberMe)
                Email = preferences.Get("remember_email", string.Empty);
            await _services.InitializeDatabaseAsync(_lifetime.Token);
            if (NativeApiEndpoint.FromAssembly() is null)
            {
                Auth = new(NativePhase.Blocked, NativeDestination.SignIn,
                    ErrorKey: NativeText.SignInUnavailable);
                return;
            }
            // Before the session is restored, so the sync confirmation sees the owner arrive.
            StartSyncMonitor(_services.Provider);
            StartNotices(_services.Provider);
            _auth = _services.Provider.GetRequiredService<NativeAuthPresenter>();
            _auth.StateChanged += OnAuthChanged;
            Auth = await _auth.RestoreAsync(_lifetime.Token);
        }
        finally
        {
            IsLaunching = false;
        }
    }

    internal void ChangeEmail(string value)
    {
        if (IsBusy || Email == value)
            return;
        Email = value;
        Publish();
    }

    internal void ChangePassword(string value)
    {
        if (IsBusy || Password == value)
            return;
        Password = value;
        Publish();
    }

    internal void ChangeRememberMe(bool value)
    {
        if (IsBusy || RememberMe == value)
            return;
        RememberMe = value;
        Publish();
    }

    private void ClearSecretFocusOnIOS()
    {
        if (!OperatingSystem.IsMacOS())
            FocusedSecret = null;
    }

    internal void TogglePassword()
    {
        if (IsBusy)
            return;
        ShowPassword = !ShowPassword;
        // Source SignInView.cs:136-138 swaps the field, which closes the keyboard. On macOS the
        // released field keeps the focus (ac92b130 review M1).
        ClearSecretFocusOnIOS();
        Publish();
    }

    internal void SignIn()
    {
        if (!CanSignIn)
            return;
        var password = Password;
        // Released iOS clears the field on submit; the released macOS app (Blazor LoginPage) keeps it
        // after a failed sign-in so the user can correct it.
        var macOS = OperatingSystem.IsMacOS();
        if (!macOS)
            Password = string.Empty;
        Run(async () =>
        {
            Auth = await _auth!.SignInAsync(Email, password, RememberMe, _lifetime.Token);
            if (macOS && Auth.UserId is not null)
                Password = string.Empty;
        });
    }

    internal void RetryReadiness() => Run(async () =>
    {
        if (_auth is null)
            throw new InvalidOperationException("Authentication has not initialized.");
        Auth = Auth is { Phase: NativePhase.PendingSync, UserId: not null }
            ? await _auth.RetryReadinessAsync(_lifetime.Token)
            : await _auth.RestoreAsync(_lifetime.Token);
    });

    internal void SignOut() => Run(async () =>
    {
        if (_auth is null)
            throw new InvalidOperationException("Authentication has not initialized.");
        CloseSettings();
        CloseSettingsPages(force: true);
        // Sign Out is on the Settings tab, so a Study page can still be open.
        // Save it while the owner is still active.
        await SaveOpenStudyAsync();
        Auth = await _auth.SignOutAsync(_lifetime.Token);
        Password = string.Empty;
        ShowPassword = false;
        FocusedSecret = null;
        LeaveOnboardingIfDone();
    });

    internal void OpenVoiceQuiz() => OpenSettingsPage(NativeSettingsPage.VoiceQuiz);

    internal void OpenSettingsPage(NativeSettingsPage page)
    {
        // Source SelectSettingsPage: a row is refused only while navigation is blocked.
        if (_disposed || IsLibraryNavigationBlocked)
            return;
        if (_services is null)
            throw new InvalidOperationException("Application services have not initialized.");
        var provider = _services.Provider;
        var scope = provider.GetRequiredService<DeviceUserScopeProvider>();
        var preferences = provider.GetRequiredService<IPreferencesService>();
        var owner = SettingsOwnerAccess.Resolve(Auth, preview: false, debugBuild: false,
            NSBundle.MainBundle.BundleIdentifier, () => null, scope, preferences, _logger!);
        if (owner is null)
        {
            CloseSettings();
            Publish();
            return;
        }
        if (_settings is not { State: { IsOpen: true, OwnerBlocked: false } })
        {
            CloseSettings();
            // Voice and Quiz shows the owner's settings by language, in the scope of the
            // Settings list's picker.
            if (LanguageSettings.Phase == LanguageSettingsPhase.Closed)
                OpenLanguageSettings();
            var settings = new SettingsCoordinator(scope, preferences,
                provider.GetRequiredService<NativeQuizSettings>(),
                provider.GetRequiredService<ILogger<SettingsCoordinator>>(),
                _languageSettings);
            if (!settings.Open(owner))
            {
                settings.Dispose();
                _logger!.LogWarning("Next Settings refused an unavailable owner.");
                return;
            }
            settings.Changed += Publish;
            _settings = settings;
        }
        SettingsPage = page;
        var state = _settings.State;
        if (page == NativeSettingsPage.VoiceQuiz)
        {
            _voiceOperationErrorKey = null;
            // The voices of the language shown, which then follow the scope; a list that could
            // not be loaded is asked for again on each visit.
            var voices = state is { VoiceErrorKey: not null, Quiz.VoiceLanguage: { Length: > 0 } language }
                ? _settings.LoadVoicesAsync(owner, language, _lifetime.Token)
                : _settings.LoadVoicesAsync(_lifetime.Token);
            voices.Observe(ReportVoiceFailure);
        }
        Publish();
    }

    // Source ApplicationController.CloseSettingsPage (App/ApplicationController.cs:759-771): Back
    // to the list closes only the page. The owner's settings stay open between visits
    // (ApplicationController.Library.cs:301-304), so an unsaved edit and "Preferences saved" stay.
    internal void CloseSettingsPage()
    {
        if (SettingsPage is null)
            return;
        CloseSettingsPages(force: false);
        SettingsPage = null;
        Publish();
    }

    internal void SelectVoiceLanguage(string language)
    {
        if (_settings is not { } settings)
            return;
        _voiceOperationErrorKey = null;
        if (settings.SelectVoiceLanguage(language) is { } owner)
            settings.LoadVoicesAsync(owner, language, _lifetime.Token)
                .Observe(ReportVoiceFailure);
    }

    internal void EditQuiz(Func<QuizSettingsDraft, QuizSettingsDraft> change)
    {
        // A change that was not taken draws its control again from what is stored.
        if (_settings?.Edit(change) != true)
            Publish();
    }

    /// <summary>
    /// The Voice and Quiz controls take a change: not while another action runs (it may change
    /// the owner or the language being studied) or a Settings list change is being stored.
    /// </summary>
    internal bool QuizSettingsEnabled => !IsBusy && !LanguageSettings.IsSaving;

    /// <summary>"Reset to All languages" under a quiz setting, by the setting's name.</summary>
    internal void ResetQuizSetting(string name)
    {
        if (_settings?.Reset(name) != true)
            Publish();
    }

    internal void SaveQuiz() => _settings?.SaveQuiz();

    internal void DismissSettingsNotice(long id) => _settings?.DismissNotice(id);

    private void OnAuthChanged(NativeAuthState state)
    {
        Auth = state;
        if (!HasAuthenticatedShell)
        {
            CloseSettings();
            CloseSettingsPages(force: true);
            CloseLibrary();
            CloseStudy();
            ClearSamForAccountBoundary();
        }
        else
            StartDashboardIfNeeded();
        LeaveOnboardingIfDone();
        StartOnboardingIfNeeded();
        Publish();
    }

    private void CloseSettings()
    {
        CloseSettingsPages(force: false);
        if (_settings is not { } settings)
            return;
        _settings = null;
        SettingsPage = null;
        _voiceOperationErrorKey = null;
        settings.Changed -= Publish;
        settings.Dispose();
    }

    private void Run(Func<Task> action)
    {
        if (_disposed || IsBusy)
            return;
        RunAsync(action).Observe(ReportFailure);
    }

    private async Task RunAsync(Func<Task> action)
    {
        IsBusy = true;
        try
        {
            Publish();
            await action();
            // Every way into the shell (restore, sign-in, readiness retry) ends here.
            await LoadDashboardIfNeededAsync();
            // Every way into onboarding (sign-in, registration, restore) ends here too.
            LeaveOnboardingIfDone();
            await EnterOnboardingIfNeededAsync();
            if (HasAuthenticatedShell && _profileSummary?.Owner != Auth.UserId)
                await RefreshProfileSummaryAsync();
        }
        catch (OperationCanceledException) when (_disposed)
        {
        }
        catch (Exception ex)
        {
            ReportFailure(ex);
        }
        finally
        {
            IsBusy = false;
            ApplySentenceHintIfPending();
            Publish();
            LeaveQuizIfPending();
            LeaveActivityIfPending();
            // The load in flight when the app came back has ended.
            ReloadStudyIfDue();
        }
    }

    private void ReportFailure(Exception error)
    {
        if (_disposed)
            return;
        if (_logger is not null)
            _logger.LogError(error, "Next application operation failed.");
        else
            Console.Error.WriteLine($"Next application startup failed: {error}");
        if (Quiz is { } quiz)
        {
            Quiz = quiz with { Phase = NativePhase.Error, ErrorKey = NativeText.UnexpectedError };
            Publish();
            return;
        }
        if (HasAuthenticatedShell && _dashboard is not null)
        {
            Dashboard = _dashboard.ReportFailure(NativeText.UnexpectedError);
            Publish();
            return;
        }
        Auth = Auth with { Phase = NativePhase.Error, ErrorKey = NativeText.UnexpectedError };
        Publish();
    }

    private void ReportVoiceFailure(Exception error)
    {
        if (_disposed)
            return;
        _logger!.LogError(error, "Next voice discovery operation failed.");
        _voiceOperationErrorKey = NativeText.ConnectionError;
        Publish();
    }

    private void Publish()
    {
        if (_disposed)
            return;
        if (NSThread.IsMain)
            NotifyChanged();
        else
            DispatchQueue.MainQueue.DispatchAsync(() =>
            {
                if (!_disposed)
                    NotifyChanged();
            });
    }

    private void NotifyChanged()
    {
        try
        {
            Changed?.Invoke();
        }
        catch (Exception error)
        {
            if (_logger is not null)
                _logger.LogError(error, "Next application render failed.");
            else
                Console.Error.WriteLine($"Next application render failed: {error}");
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _lifetime.Cancel();
        CloseSettings();
        CloseSettingsPages(force: true);
        ResetOnboardingNames();
        CloseLibrary();
        ReleaseActivity();
        ReleaseActivityLog();
        CloseQuiz();
        ReleaseSam();
        StopNotices();
        if (_dashboard is not null)
            _dashboard.StateChanged -= OnDashboardChanged;
        if (_auth is not null)
            _auth.StateChanged -= OnAuthChanged;
        OnDisposingPlatform();
        _services?.Dispose();
        _lifetime.Dispose();
    }

    // Lets a platform partial (macOS) remove its own handlers before services are disposed.
    partial void OnDisposingPlatform();
}
