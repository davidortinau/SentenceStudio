using System.Collections.Immutable;
using CoreFoundation;
using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Data;
using SentenceStudio.Native.iOS.Features.Authentication;
using SentenceStudio.Native.iOS.Features.Dashboard;
using SentenceStudio.Native.iOS.Features.LearningResources;
using SentenceStudio.Native.iOS.Features.Onboarding;
using SentenceStudio.Native.iOS.Features.Quiz;
using SentenceStudio.Native.iOS.Features.Settings;
using SentenceStudio.Native.iOS.Features.Skills;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services;
using Views = Microsoft.SwiftUI.SwiftUI;

namespace SentenceStudio.Native.iOS.App;

internal sealed partial class ApplicationController : IDisposable
{
    private readonly CancellationTokenSource _lifetime = new();
    private NativeServices? _services;
    private NativeAuthPresenter? _auth;
    private NativeDashboardPresenter? _dashboard;
    private NativeQuizPresenter? _quiz;
    private NativeQuizLaunch? _quizLaunch;
    private LearningResourcesCoordinator? _resources;
    private SkillsCoordinator? _skills;
    private ILogger<ApplicationController>? _logger;
    private NativeDestination _destination = NativeDestination.SignIn;
    private NativeAuthState _authState =
        new(NativePhase.Loading, NativeDestination.SignIn);
    private NativeDashboardState _dashboardState = new(NativePhase.Idle);
    private NativeQuizState _quizState =
        new(NativePhase.Idle, NativeDestination.VocabularyQuiz);
    private NativeOnboardingDraft _onboardingDraft =
        new("", "English", "Korean");
    private string _email = string.Empty;
    private string _password = string.Empty;
    private string _answer = string.Empty;
    private bool _quizInputFocused;
    private bool _sentenceInputFocused;
    private bool _quizKeyboardVisible;
    private bool _quizCorrectionCompleted;
    private string _sentenceInput = string.Empty;
    private string? _sentenceDraftRestoredTurn;
    private CancellationTokenSource? _autoAdvanceCancellation;
    private bool _feedbackAutoAdvanceCanceled;
    private DateTimeOffset? _autoAdvanceDisplayStartedAt;
    private SettingsCoordinator? _settings;
    private LearningModeSetting? _learningMode;
    private SwiftView? _signInSubmit;
    private SwiftView? _onboardingNextButton;
    private string _chooseOwnSearch = string.Empty;
    private ImmutableArray<NativeChooseOwnOption> _chooseOwnResourcesListed;
    private ImmutableArray<NativeChooseOwnOption> _chooseOwnResourceOrder;
    private string? _onboardingOwner;
    private string? _onboardingErrorKey;
    private string? _chooseOwnSelector;
    private bool _rememberMe;
    private bool _showPassword;
    private bool _insightExpanded;
    private bool _resourceFormFromDashboard;
    private bool _settingsOpen;
    private NativeSettingsPage? _settingsPage;
    private bool _refreshChooseOwnAfterSkills;
    private bool _dashboardStarterBusy;
    private string? _dashboardStarterErrorKey;
    private string? _dashboardName;
    private bool _preview;
    private bool _authenticatedSample;
    private bool _nativePopPending;
    private bool _handlingNativePop;
    private bool _busy;
    private bool _dashboardRefreshing;
    private bool _started;
    private bool _disposed;
    private int _onboardingStep;
    private int _onboardingStepsDone;
    private bool _onboardingCreatingStarter;
    private int _selectedTab;
    internal SourceUiAppearance Appearance { get; private set; } =
        LoadAppearance();

    private static SourceUiAppearance LoadAppearance()
    {
#if DEBUG
        return SourceUiAppearance.Load(new NativePreferences(),
            NativePreviewFixture.FromAssembly()?.AppearanceToken,
            preferStoredPreviewAppearance: NSBundle.MainBundle.BundleIdentifier
                == SettingsOwnerAccess.FixtureBundleId);
#else
        return SourceUiAppearance.Load(new NativePreferences());
#endif
    }

    internal event Action? Changed;
    internal event Action<string>? ResourceFormTitleChanged;
    internal NativeDestination Destination => _destination;
    internal bool IsBusy => _busy;
    internal bool IsDashboardRefreshing => _dashboardRefreshing;
    internal bool IsQuizOpen => _destination is
        NativeDestination.VocabularyQuiz or NativeDestination.QuizSummary;
    internal bool IsQuizReturnPending => _nativePopPending;
    internal bool IsResourcesFormOpen => _resources?.IsFormOpen == true;
    internal string ResourcesSearchText =>
        _resources?.ListState.SearchText ?? string.Empty;
    internal bool IsStarterBusy =>
        _dashboardStarterBusy || _resources?.IsStarterBusy == true;
    internal string StarterBusyTitle => Text(_dashboardStarterBusy
        ? "Dashboard_SettingUp" : "Resources_CreatingStarter");
    internal bool IsFileImporterPresented => _resources?.IsFileImporterPresented == true;
    internal bool IsResourceSheetPresented =>
        _resources?.IsSheetPresented == true;
    internal SwiftView RenderResourceSheet(SourceUiStyle style) =>
        _resources?.RenderSheet(style) ?? Views.Text(string.Empty);
    internal void OnResourceSheetDismissed() =>
        _resources?.OnSheetDismissed();
    internal void RefreshResourceAddWords(SourceUiStyle style) =>
        _resources?.RefreshAddWords(style);
    internal long ResourceFormProjectionVersion =>
        _resources?.FormProjectionVersion ?? -1;
    internal bool IsDeleteConfirmationPresented =>
        _resources?.FormState.ShowDeleteConfirmation == true;
    internal bool IsResourceDeletePending =>
        _resources?.IsDeletePending == true;
    internal string ResourceFormTitle => _resources?.IsCreatingForm == true
        ? Text("ResourceAdd_Title")
        : _resources?.FormState.Title is { Length: > 0 } title
            ? title : Text("Resources_Title");
    /// <summary>The open resource detail came from a Study link; its Back returns to Study.</summary>
    internal bool IsResourceFormFromStudy => _resourceFormFromDashboard && IsResourcesFormOpen;
    /// <summary>An open smart resource: the page is read, not edited.</summary>
    internal bool IsResourceFormReadOnly => _resources is { IsFormOpen: true, IsCreatingForm: false } resources
        && resources.FormState.IsSmartResource;
    internal bool IsConflictPresented =>
        _resources?.FormState.Phase == NativeResourceDetailPhase.Conflict;
    internal bool IsChooseOwnSelectorPresented => _chooseOwnSelector is not null;
    internal string ChooseOwnSearch => _chooseOwnSearch;
    internal bool IsQuizDetailsPresented =>
        _quizState.Overlay == NativeQuizOverlay.LearningDetails;
    internal int SelectedTab => _selectedTab;
    internal bool IsSkillsOpen => _skills?.IsOpen == true;
    internal bool IsSkillFormOpen => _skills?.IsFormOpen == true;
    internal bool IsSkillDeletePresented =>
        _skills?.IsDeleteConfirmationPresented == true;
    internal bool IsSkillDeletePending => _skills?.IsDeletePending == true;
    internal long SkillsListVersion => _skills?.ListVersion ?? -1;
    internal string SkillsSearchText => _skills?.SearchText ?? string.Empty;
    /// <summary>
    /// The Skills title's subtitle (Captain 2026-11-13, as Vocabulary and Resources): how many
    /// skills the list shows (following the search), "N archived" in the archive; while it
    /// loads, only "Archived" in the archive.
    /// </summary>
    internal string SkillsSubtitle
    {
        get
        {
            if (_skills is not { IsOpen: true } skills)
                return string.Empty;
            var state = skills.ListState;
            if (state.Phase is not (global::SentenceStudio.Native.Features.Skills.SkillsListPhase.Populated
                or global::SentenceStudio.Native.Features.Skills.SkillsListPhase.Empty))
                return state.Archived ? Text("Skills_ShowArchived") : string.Empty;
            return string.Format(System.Globalization.CultureInfo.CurrentCulture,
                Text(state.Archived ? "Skills_ArchivedCount" : "Skills_ProfileCount"),
                state.Profiles.Count);
        }
    }
    internal long SkillFormVersion => _skills?.FormVersion ?? -1;
    internal string SkillFormTitle => Text(_skills?.FormState.Creating == true
        ? "SkillAdd_Title" : "SkillEdit_Title");
    /// <summary>The scene reads it only while Settings is in front.</summary>
    internal int SettingsProjectionVersion => !_settingsOpen ? -1
        : HashCode.Combine(_settingsGeneration, _settings?.ViewVersion ?? -2,
            SamSettingsVersion, _profileSummary, _learningMode?.State, SettingsPageKey);
    internal string Localize(string key) => Text(key);
    internal string DashboardTitle => Text(_dashboardState.IsNewUser
        ? "Dashboard_Welcome" : "Nav_Study");
    internal bool IsNewDashboardUser => _dashboardState.IsNewUser;
    internal string SignOutTitle => Text("Nav_Logout");
    internal bool CanRegeneratePlan =>
        _dashboardState.Mode == NativeDashboardMode.TodaysPlan
        && _dashboardState.Phase == NativePhase.Ready && !_busy;
    internal bool NavigationBlocked => _busy
        || _resources?.IsNavigationBlocked == true
        || _skills?.IsPending == true
        || _vocabulary?.IsNavigationBlocked == true
        || IsImportNavigationBlocked
        || IsYouTubeImportNavigationBlocked
        || IsSamSlotCheckingShown;

    private bool _launching = true;

    /// <summary>
    /// The app is starting: the launch look (the launch screen's color and logo) stays
    /// until sign-in is resolved and, for a remembered session, until Study's first load
    /// starts; Sign In is drawn only when there is no session to restore or the restore failed.
    /// </summary>
    internal bool IsLaunching => _launching;

    internal void Start() =>
        StartAsync().Observe(ex => _logger?.LogError(ex, "Native iOS SwiftUI startup failed after its handler."));

    private async Task StartAsync()
    {
        if (_started || _disposed)
            return;
        _started = true;
        try
        {
            _services = NativeServices.Create();
            _logger = _services.Provider
                .GetRequiredService<ILogger<ApplicationController>>();
            NativeAudioSession.UsePlayback(_logger);
            var preferences = _services.Provider.GetRequiredService<IPreferencesService>();
            _rememberMe = preferences.Get("remember_me", false);
            if (_rememberMe)
                _email = preferences.Get("remember_email", string.Empty);
            await _services.InitializeDatabaseAsync(_lifetime.Token);
#if DEBUG
            if (NativePreviewFixture.FromAssembly() is { } fixture)
            {
                await RunPreviewJourneyAsync(fixture);
                _launching = false;
                Publish();
                return;
            }
#endif
            if (NativeApiEndpoint.FromAssembly() is null)
                _authState = new(NativePhase.Blocked, NativeDestination.SignIn,
                    ErrorKey: NativeText.SignInUnavailable);
            else
            {
                _auth = _services.Provider.GetRequiredService<NativeAuthPresenter>();
                _auth.StateChanged += OnAuthProgress;
                _dashboard = _services.Provider
                    .GetRequiredService<NativeDashboardPresenter>();
                _dashboard.StateChanged += OnDashboardProgress;
                // Background confirmation of local writes and the notices that follow from it.
                StartNotices(_services.Provider);
                _authState = await _auth.RestoreAsync(_lifetime.Token);
                await RouteAfterAuthAsync();
            }
        }
        catch (OperationCanceledException) when (_disposed)
        {
            return;
        }
        catch (Exception ex)
        {
            _launching = false;
            _logger?.LogError(ex, "Native iOS SwiftUI startup failed.");
            ClearSamForAccountBoundary();
            _destination = NativeDestination.SignIn;
            _preview = false;
            _authenticatedSample = false;
            CancelQuizAutoPlay();
            _quiz?.Dispose();
            _quiz = null;
            _quizLaunch = null;
            _authState = new(NativePhase.Error, NativeDestination.SignIn,
                ErrorKey: NativeText.UnexpectedError);
        }
        _launching = false;
        Publish();
    }

    private async Task RouteAfterAuthAsync()
    {
        if (_authState.Phase != NativePhase.Ready)
            return;
        if (_authState.Destination == NativeDestination.Dashboard)
        {
            _destination = NativeDestination.Dashboard;
#if DEBUG
            if (_services is not null)
            {
                var authenticatedSample = await NativePreviewFixture
                    .ForAuthenticatedOwnerAsync(
                        _services.Provider, _authState.UserId, _lifetime.Token);
                if (authenticatedSample is not null)
                {
                    await RunPreviewJourneyAsync(authenticatedSample,
                        authenticated: true);
                    return;
                }
            }
#endif
            EnsureResources();
            // The Library rows' counts, ready if Library is (or becomes) the page shown.
            RefreshLibraryCounts();
            if (_authState.UserId is { Length: > 0 } owner)
            {
                var profile = await _services!.Provider
                    .GetRequiredService<UserProfileRepository>()
                    .GetByIdAsync(owner, _lifetime.Token);
                _dashboardName = profile?.Name;
                if (profile is not null)
                    _profileSummary = (profile.Name ?? string.Empty,
                        profile.NativeLanguage ?? string.Empty,
                        profile.TargetLanguage ?? string.Empty);
            }
            if (_dashboard is not null)
            {
                // The launch look ends as Study's first load starts: Study shows that load
                // (its Loading state is published at once), and Refresh and the mode switch
                // wait for it like any running action instead of racing it.
                _launching = false;
                var wasBusy = _busy;
                _busy = true;
                try
                {
                    _dashboardState = await _dashboard.LoadAfterSignInAsync(_lifetime.Token);
                }
                finally
                {
                    _busy = wasBusy;
                }
                // The first load can be the one the phone cut off (the app opened, then left).
                ReloadStudyIfDue();
                // The owner and their profile pointer are both in place now. Whatever is still
                // unconfirmed is tried at once; with nothing pending the monitor says so, which
                // ends a sync notice kept from an earlier run of the app.
                _syncMonitor?.Nudge();
            }
            RefreshSamAvailability();
        }
        else if (_authState.Destination == NativeDestination.Onboarding)
        {
            if (_services is null || _authState.UserId is not { Length: > 0 } owner)
            {
                _authState = _authState with {
                    Phase = NativePhase.Blocked,
                    ErrorKey = NativeText.InvalidCredentials
                };
                ClearSamForAccountBoundary();
                _destination = NativeDestination.SignIn;
                return;
            }
            _destination = NativeDestination.Onboarding;
            if (_onboardingOwner == owner)
                return;
            var profile = await _services.Provider
                .GetRequiredService<UserProfileRepository>()
                .GetByIdAsync(owner, _lifetime.Token);
            if (_auth?.State is not {
                Phase: NativePhase.Ready,
                Destination: NativeDestination.Onboarding,
                UserId: { } currentOwner } || currentOwner != owner)
            {
                _authState = _auth?.State ?? _authState;
                ClearSamForAccountBoundary();
                _destination = NativeDestination.SignIn;
                return;
            }
            _onboardingOwner = owner;
            _onboardingDraft = new NativeOnboardingDraft(
                profile?.Name ?? string.Empty,
                string.IsNullOrWhiteSpace(profile?.NativeLanguage)
                    ? "English" : profile.NativeLanguage,
                string.IsNullOrWhiteSpace(profile?.TargetLanguage)
                    ? "Korean" : profile.TargetLanguage);
            _onboardingStep = 0;
            _onboardingErrorKey = null;
            _onboardingStepsDone = 0;
            ResetOnboardingNames();
        }
    }

    private void EnsureResources()
    {
        if (_resources is not null || _services is null)
            return;
        _resources = new LearningResourcesCoordinator(
            _services.Provider.GetRequiredService<NativeResourcePresenter>(),
            _services.Provider
                .GetRequiredService<ILogger<LearningResourcesCoordinator>>(),
            Text,
            _services.Provider.GetRequiredService<NativeResourceStudyHistory>());
        _resources.Changed += Publish;
        _resources.FormOpenChanged += open =>
        {
            // Switching to another resource beside the list is not a return.
            if (!open && !_resources.IsSwitchingForm)
                ReturnToDashboardAfterResourceForm();
            Publish();
        };
        _resources.FileImporterChanged += _ => Publish();
        _resources.FormTitleChanged += title => ResourceFormTitleChanged?.Invoke(title);
        _resources.StudyRequested += StudyResource;
    }

    private void EnsureSkills()
    {
        if (_skills is not null || _services is null)
            return;
        _skills = new SkillsCoordinator(
            _services.Provider.GetRequiredService<SkillProfileRepository>(),
            _services.Provider.GetRequiredService<DeviceUserScopeProvider>(),
            _services.Provider.GetRequiredService<ILogger<SkillsCoordinator>>());
        _skills.Changed += Publish;
    }

    private SwiftView RenderSignInForm(SourceUiStyle style) =>
        SignInView.Page(
            style, _authState, _email, _password, _rememberMe, _showPassword,
            _busy, _auth is not null
                && _authState.Phase != NativePhase.Loading, Text,
            emailChanged: value =>
            {
                _email = value;
                UpdateSignInSubmitAvailability();
            },
            passwordChanged: value =>
            {
                _password = value;
                UpdateSignInSubmitAvailability();
            },
            rememberChanged: value => _rememberMe = value,
            togglePassword: () =>
            {
                _showPassword = !_showPassword;
                Publish();
            },
            signIn: () => Run(async () =>
            {
                if (_auth is null || _authState.Phase == NativePhase.Loading
                    || string.IsNullOrWhiteSpace(_email)
                    || string.IsNullOrWhiteSpace(_password))
                    return;
                var password = _password;
                _password = string.Empty;
                _authState = await _auth.SignInAsync(
                    _email, password, _rememberMe, _lifetime.Token);
                await RouteAfterAuthAsync();
            }),
            retry: RetryAuthReadiness,
            forgotPassword: () => OpenAccountEntry(AccountEntry.Recovery),
            createAccount: () => OpenAccountEntry(AccountEntry.Register),
            registerSubmit: submit => _signInSubmit = submit);

    private void UpdateSignInSubmitAvailability()
    {
        if (_signInSubmit is { } submit)
            submit.IsEnabled = !_busy
                && _auth is not null
                && _authState.Phase != NativePhase.Loading
                && !string.IsNullOrWhiteSpace(_email)
                && !string.IsNullOrWhiteSpace(_password);
    }

    internal SwiftView RenderOnboarding(SourceUiStyle style) =>
        OnboardingView.Page(
            style, _onboardingStep, _onboardingDraft, _onboardingErrorKey,
            _authState.HasPendingSync, _busy, _onboardingStepsDone,
            _onboardingCreatingStarter,
            Text, changed: draft =>
            {
                _onboardingDraft = draft;
                if (_onboardingStep == 3)
                {
                    if (_onboardingNextButton is not null)
                        _onboardingNextButton.IsEnabled =
                            NativeOnboardingOptions.CanGoNext(3, draft, _busy);
                }
                else if (_onboardingStep != 4)
                    Publish();
            },
            back: () =>
            {
                if (_busy)
                    return;
                _onboardingStep = Math.Max(0, _onboardingStep - 1);
                Publish();
            },
            next: NextOnboardingStep,
            finish: createStarter =>
            {
                _onboardingCreatingStarter = createStarter;
                Run(() => FinishOnboardingAsync(createStarter));
            },
            signOut: () => Run(SignOutAsync),
            registerNext: next => _onboardingNextButton = next,
            suggestions: OnboardingSuggestions);

    private void NextOnboardingStep()
    {
        if (!NativeOnboardingOptions.CanGoNext(_onboardingStep, _onboardingDraft, _busy))
            return;
        // Source Onboarding.razor NextStep: leaving the target language step loads names.
        if (_onboardingStep == 2)
            LoadOnboardingNames(_onboardingDraft.TargetLanguage);
        _onboardingStep = Math.Min(5, _onboardingStep + 1);
        Publish();
    }

    private async Task FinishOnboardingAsync(bool createStarter)
    {
        if (_auth is null)
            return;
        _onboardingErrorKey = null;
        _onboardingStepsDone = 0;
        var saved = await _auth.SaveOnboardingProfileAsync(
            _onboardingDraft, _lifetime.Token);
        _onboardingStepsDone = saved.ContentStepsDone;
        if (saved.Outcome != NativeOnboardingOutcome.Success)
        {
            SetOnboardingFailure(saved);
            return;
        }
        Publish();
        var completed = await _auth.FinishOnboardingAsync(
            createStarter, _lifetime.Token);
        _onboardingStepsDone = completed.ContentStepsDone;
        if (completed.Outcome != NativeOnboardingOutcome.Success)
        {
            SetOnboardingFailure(completed);
            return;
        }
        _authState = _auth.State;
        if (_authState is not {
            Phase: NativePhase.Ready,
            Destination: NativeDestination.Dashboard })
        {
            _onboardingErrorKey = "NativeOnboarding_SaveFailed";
            return;
        }
        await RouteAfterAuthAsync();
    }

    private void SetOnboardingFailure(NativeOnboardingResult result)
    {
        if (result.Outcome == NativeOnboardingOutcome.Blocked)
        {
            _authState = new(NativePhase.Blocked, NativeDestination.SignIn,
                ErrorKey: result.ErrorKey ?? NativeText.InvalidCredentials);
            ClearSamForAccountBoundary();
            _destination = NativeDestination.SignIn;
            return;
        }
        _onboardingErrorKey = result.ErrorKey is "Resources_StarterFailed"
            ? "NativeOnboarding_StarterFailed"
            : result.ErrorKey ?? "NativeOnboarding_SaveFailed";
    }

    internal SwiftView RenderDashboard(SourceUiStyle style) =>
        DashboardView.Page(
            style, _dashboardState, _busy, Text,
            starterBusy: _dashboardStarterBusy,
            starterErrorKey: _dashboardStarterErrorKey,
            profileName: _dashboardName,
            insightExpanded: _insightExpanded,
            actions: new DashboardActions(
            Generate: () => Run(async () => _dashboardState =
                await _dashboard!.GenerateAsync(_lifetime.Token)),
            CreateStarter: () => Run(CreateDashboardStarterAsync),
            ToggleInsight: () =>
            {
                _insightExpanded = !_insightExpanded;
                Publish();
            },
            SelectMode: mode => Run(() => SetDashboardModeAsync(mode)),
            OpenResourceSelector: () => OpenChooseOwnSelector("resources"),
            OpenSkillSelector: () => OpenChooseOwnSelector("skill"),
            RetryChooseOwn: () => Run(async () => _dashboardState =
                await _dashboard!.LoadChooseOwnAsync(_lifetime.Token)),
            ExpandActivities: expanded =>
            {
                _dashboardState = _dashboard!.SetChooseOwnExpanded(expanded);
                Publish();
            },
            LaunchChooseOwnActivity: route =>
            {
                if (route == "vocab-quiz")
                    Run(OpenChooseOwnQuizAsync);
                else if (NativeActivityCatalog.IsImplemented(route))
                    Run(() => OpenChooseOwnActivityAsync(route));
            },
            AddResource: OpenResourceAddFromDashboard,
            OpenQuiz: id => Run(() => OpenPlanCardAsync(id)),
            OpenResource: OpenResourceFromDashboard,
            PreviewPlanVocabulary: OpenFlashcardPreview),
            isTablet: style.ViewportWidth >= 768);

    internal SwiftView RenderDashboardContent(SourceUiStyle style) =>
        DashboardView.WithToolbar(
            DashboardView.WithPlanToast(RenderDashboard(style), style, Text,
                DashboardPlanToast, DismissDashboardPlanToast),
            style, Text,
            _dashboardState.IsNewUser, _busy, _dashboardRefreshing,
            CanRegeneratePlan,
            new DashboardToolbarActions(RefreshDashboard, RegeneratePlan,
                OpenActivityLog));

    private NativeToastScheduler? _dashboardPlanToasts;

    /// <summary>What Regenerate Plan did (same plan, or a changed one), shown once as a toast.</summary>
    private NativeMessage? DashboardPlanToast
    {
        get
        {
            var toasts = _dashboardPlanToasts ??= CreateDashboardPlanToasts();
            toasts.Offer(_dashboardState.PlanNotice);
            return toasts.Current;
        }
    }

    private void DismissDashboardPlanToast()
    {
        if (_dashboardPlanToasts?.Dismiss() == true)
            Publish();
    }

    private NativeToastScheduler CreateDashboardPlanToasts()
    {
        var toasts = new NativeToastScheduler();
        toasts.Changed += Publish;
        return toasts;
    }

    private async Task CreateDashboardStarterAsync()
    {
        if (_services is null || _dashboard is null
            || !_dashboardState.IsNewUser || _dashboardStarterBusy)
            return;
        _dashboardStarterErrorKey = null;
        _dashboardStarterBusy = true;
        Publish();
        try
        {
            if (_authState.UserId is not { Length: > 0 } owner)
            {
                _dashboardStarterErrorKey = "Dashboard_StarterCreateFailed";
                return;
            }
            var profile = await _services.Provider
                .GetRequiredService<UserProfileRepository>()
                .GetByIdAsync(owner, _lifetime.Token);
            if (profile is null)
            {
                _dashboardStarterErrorKey = "Dashboard_StarterCreateFailed";
                return;
            }
            if (string.IsNullOrWhiteSpace(profile.TargetLanguage))
            {
                // Source Index.razor:804-811: no target language sends the learner to onboarding.
                if (!await RouteToOnboardingForMissingTargetLanguageAsync())
                    _dashboardStarterErrorKey = "NativeResources_SetTargetLanguage";
                return;
            }
            var created = await _services.Provider
                .GetRequiredService<NativeResourcePresenter>()
                .CreateStarterAsync(_lifetime.Token);
            if (created.ErrorKey == "NativeResources_SetTargetLanguage"
                && await RouteToOnboardingForMissingTargetLanguageAsync())
                return;
            if (created.Result is NativeResourceMutationResult.Success
                or NativeResourceMutationResult.AlreadyPresent)
            {
                if (created.Result == NativeResourceMutationResult.Success)
                    await _dashboard.EnsureStarterSkillAsync(_lifetime.Token);
                _dashboardState = await _dashboard.LoadAsync(_lifetime.Token);
                // A resource made on this device (a recorded write): the list reads it again.
                ReadResourcesIfStale();
            }
            else
                _dashboardStarterErrorKey = created.ErrorKey switch
                {
                    "Resources_SetNativeLanguage"
                        or "NativeResources_SetTargetLanguage"
                        or "NativeResources_SavedReloadError" => created.ErrorKey,
                    _ => "Dashboard_StarterCreateFailed"
                };
        }
        catch (OperationCanceledException) when (_disposed)
        {
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Owned starter resource could not be opened.");
            _dashboardStarterErrorKey = "Dashboard_StarterCreateFailed";
        }
        finally
        {
            _dashboardStarterBusy = false;
        }
    }

    /// <summary>
    /// The Settings sidebar: the profile row first (iOS Settings starts with your name), then the
    /// settings pages. Sign out is at the bottom of Profile.
    /// </summary>
    internal SwiftView RenderSettingsSidebar(SourceUiStyle style) =>
        SettingsView.Sidebar(style, Text, _profileSummary, _settingsPage,
            coachShown: IsSamSettingsShown, SelectSettingsPage,
            // The Debug preview has no profile of its own: its exit stays in the list.
            previewExit: _preview ? SignOutRow(style) : null);

    /// <summary>The open settings page's Form (Profile is drawn by RenderProfile).</summary>
    internal SwiftView RenderSettings(SourceUiStyle style)
    {
        if (!_settingsOpen || _settingsPage is not { } page)
            return SettingsView.Loading(style, Text);
        var settings = _settings;
        var state = settings?.State;
        if (settings is null || state is not { IsOpen: true, OwnerBlocked: false,
                Quiz: { } quiz })
            return SettingsView.OwnerUnavailable(style, Text);
        return SettingsView.Page(style, page, Appearance.Selection,
            quiz, Text,
            theme => SetAppearance(settings, Appearance.Selection.WithTheme(theme)),
            mode => SetAppearance(settings, Appearance.Selection.WithMode(mode)),
            scale => SetAppearance(settings, Appearance.Selection.WithFontScale(scale)),
            language => SelectSettingsVoiceLanguage(settings, language),
            changed => settings.Edit(changed),
            () => SaveQuizSettings(settings), state.FeedbackKey,
            state.VoiceLoading, state.VoiceErrorKey, RenderSamSettings(style),
            learning: _learningMode is { } learningMode
                ? SettingsView.LearningMode(style, learningMode.State, Text,
                    mode => _ = learningMode.SetAsync(mode))
                : null);
    }

    /// <summary>What the Settings sidebar shows: the profile row, the open page and the coach row.</summary>
    internal int SettingsSidebarVersion => !_settingsOpen ? -1
        : HashCode.Combine(_profileSummary, SettingsPageKey, IsSamSettingsShown);

    /// <summary>
    /// The open page for a version hash: no page and Profile (enum value 0) both hash to 0,
    /// so opening Profile would not change the version.
    /// </summary>
    private int SettingsPageKey => _settingsPage is { } page ? (int)page + 1 : 0;

    /// <summary>The settings page in the detail column; null while the sidebar shows alone.</summary>
    internal NativeSettingsPage? SettingsPage => _settingsPage;

    /// <summary>
    /// A sidebar row: the page fills the detail column. Leaving Profile closes it, unless it has
    /// edits not saved yet: then it stays open in the background and shows them again on return
    /// (the sidebar is beside the form, so one tap must not lose them). Nothing changes while
    /// navigation is blocked, or when Profile cannot open.
    /// </summary>
    internal void SelectSettingsPage(NativeSettingsPage page)
    {
        // Choosing Profile again while it could not open tries again.
        if (!_settingsOpen || NavigationBlocked
            || _settingsPage == page && !(page == NativeSettingsPage.Profile && !IsProfileOpen))
            return;
        var previous = _settingsPage;
        if (previous == NativeSettingsPage.Profile)
            CloseSettingsProfile();
        // The What's New sheet belongs to About: it does not come back with the next visit.
        _whatsNewPresented = false;
        _settingsPage = page;
        if (page == NativeSettingsPage.Profile)
        {
            // A refused open still shows the page: it says so, with Sign Out under it.
            OpenProfile();
            if (!IsProfileOpen)
                _logger?.LogWarning("The Settings Profile page could not open its profile.");
        }
        Publish();
    }

    /// <summary>
    /// The detail column showed beside the sidebar with no page open (a wide width): Profile
    /// opens, as iPad Settings opens on your account. While navigation is blocked nothing opens
    /// and the scene asks again.
    /// </summary>
    internal void SelectDefaultSettingsPage()
    {
        if (_settingsPage is not null || NavigationBlocked)
            return;
        // The preview has no profile of its own, so it opens on Appearance.
        SelectSettingsPage(_preview ? NativeSettingsPage.Appearance : NativeSettingsPage.Profile);
    }

    /// <summary>
    /// In a compact width the person went back to the sidebar: the page closes, as Back from a
    /// pushed page does. False (nothing changes) while navigation is blocked.
    /// </summary>
    internal bool CloseSettingsPage()
    {
        if (_settingsPage is null)
            return true;
        if (NavigationBlocked)
            return false;
        if (_settingsPage == NativeSettingsPage.Profile)
            CloseSettingsProfile();
        _whatsNewPresented = false;
        _settingsPage = null;
        Publish();
        return true;
    }

    private void CloseSettingsProfile()
    {
        if (!IsProfileOpen || IsProfileEditing)
            return;
        _profile?.Close();
        // A saved name or language shows on the Settings profile row.
        _ = RefreshProfileSummaryAsync();
    }

    private void OnSettingsChanged() => Publish();

    private void SelectSettingsVoiceLanguage(
        SettingsCoordinator settings, string language)
    {
        if (!_settingsOpen || !ReferenceEquals(_settings, settings))
            return;
        if (settings.SelectVoiceLanguage(language) is { } owner)
            _ = LoadSettingsVoicesAsync(settings, owner, language);
    }

    private Task LoadSettingsVoicesAsync(
        SettingsCoordinator settings, string owner, string language) =>
        settings.LoadVoicesAsync(owner, language, _lifetime.Token);

    private void SetAppearance(
        SettingsCoordinator settings, AppearanceSelection selection)
    {
        if (!_settingsOpen || !ReferenceEquals(_settings, settings)
            || selection == Appearance.Selection)
            return;
        if (settings.SaveAppearance(selection) is { } saved)
        {
            Appearance = saved;
            Publish();
        }
    }

    private void SaveQuizSettings(SettingsCoordinator settings)
    {
        if (_settingsOpen && ReferenceEquals(_settings, settings))
            settings.SaveQuiz();
    }

    internal void RefreshDashboard()
    {
        if (_disposed || _busy || _dashboard is null)
            return;
        _dashboardRefreshing = true;
        Run(async () =>
        {
            try
            {
                _dashboardState = await _dashboard.RefreshAsync(_lifetime.Token);
            }
            finally
            {
                _dashboardRefreshing = false;
            }
        });
    }

    internal void RegeneratePlan() => Run(async () =>
        _dashboardState = await _dashboard!.RegenerateAsync(_lifetime.Token));

    internal void SignOut() => Run(SignOutAsync);

    /// <summary>
    /// A Library row's Study (Captain 2026-11-12, "Choose an activity"): Study opens on Choose
    /// My Own with this resource selected, for the person to pick the activity.
    /// </summary>
    internal void StudyResource(string resourceId) => StudyResources([resourceId]);

    /// <summary>
    /// Study opens on Choose My Own with these resources selected (a resource row's, or the
    /// resources a word row's word belongs to), for the person to pick the activity.
    /// </summary>
    internal void StudyResources(IReadOnlyList<string> resourceIds)
    {
        if (_dashboard is null || NavigationBlocked || resourceIds.Count == 0)
            return;
        // One step: the tab switch inside it cannot start a competing load first.
        Run(async () =>
        {
            SelectTab(NativeTabs.Study);
            _dashboardState = _dashboard.SetMode(NativeDashboardMode.ChooseOwn);
            _dashboardState = await _dashboard.LoadChooseOwnAsync(_lifetime.Token);
            // Only resources Choose My Own offers are selected. With none of them offered the
            // selection is cleared rather than left on unrelated resources (review): the person
            // chooses from what is offered.
            if (_dashboardState.ChooseOwn is { } chooseOwn
                && !chooseOwn.Resources.IsDefault)
            {
                var offered = resourceIds.Where(id =>
                        chooseOwn.Resources.Any(option => option.Id == id))
                    .Distinct(StringComparer.Ordinal).ToArray();
                _dashboardState = _dashboard.SelectChooseOwn(offered,
                    chooseOwn.SelectedSkillId);
            }
        });
    }

    private async Task SetDashboardModeAsync(NativeDashboardMode mode)
    {
        if (_dashboard is null)
            return;
        _dashboardState = _dashboard.SetMode(mode);
        _dashboardState = mode == NativeDashboardMode.ChooseOwn
            ? await _dashboard.LoadChooseOwnAsync(_lifetime.Token)
            : await _dashboard.LoadAsync(_lifetime.Token);
    }

    internal SwiftView RenderResources(SourceUiStyle style)
    {
        EnsureResources();
        return _resources is { } resources
            ? resources.RenderBrowser(style)
            : Views.Text(Text("Common_Loading"));
    }

    internal SwiftView RenderResourceForm(SourceUiStyle style) =>
        _resources?.RenderForm(style)
        ?? Views.Text(Text("NativeResources_LoadError"));

    internal void OpenSkills() => OpenSkills(create: false);

    /// <summary>The Skills page; with <paramref name="create"/>, its Add form opens above it.</summary>
    private void OpenSkills(bool create)
    {
        if (_destination != NativeDestination.Dashboard || NavigationBlocked
            || IsSkillsOpen || IsQuizOpen || IsResourcesFormOpen || _services is null)
            return;
        var scope = _services.Provider.GetRequiredService<DeviceUserScopeProvider>();
        var expectedOwner = _authState is {
            Phase: NativePhase.Ready,
            Destination: NativeDestination.Dashboard,
            UserId: { Length: > 0 } authenticated }
            ? authenticated : null;
#if DEBUG
        if (expectedOwner is null && _preview)
            expectedOwner = NativePreviewFixture.FromAssembly()?.Owner;
#endif
        if (string.IsNullOrWhiteSpace(expectedOwner)
            || !scope.TryGetUserProfileId(out var current)
            || current != expectedOwner)
        {
            _logger?.LogWarning("Skills navigation refused an absent or untrusted owner.");
            return;
        }
        EnsureSkills();
        RunLibrary(async () =>
        {
            if (await _skills!.OpenAsync(expectedOwner))
            {
                _refreshChooseOwnAfterSkills =
                    _dashboardState.Mode == NativeDashboardMode.ChooseOwn;
                if (create)
                    _skills.OpenCreate();
            }
        });
    }

    internal SwiftView RenderSkillsList(SourceUiStyle style) =>
        _skills is { IsOpen: true } coordinator
            ? SkillsView.Page(coordinator.ListState, style, Text,
                new SkillsListActions(
                    coordinator.OpenCreate,
                    id => _ = coordinator.OpenEditAsync(id),
                    () => _ = coordinator.ReloadAsync(),
                    archived => RunSkills(() => coordinator.ShowArchivedAsync(archived)),
                    id => RunSkills(() => coordinator.ToggleArchivedAsync(id)),
                    coordinator.RequestListDelete,
                    () => RunSkills(() => coordinator.ConfirmListDeleteAsync()),
                    CancelSkillListDeleteLater,
                    coordinator.SetSearch),
                coordinator.PendingListDeleteTitle)
            : Views.Text(Text("Common_Loading"));

    /// <summary>
    /// A Skills list action. The coordinator refuses overlapping work itself (and says so), so
    /// this does not wait on the controller's busy flag, which would drop the action silently.
    /// </summary>
    private void RunSkills(Func<Task> action)
    {
        if (_disposed)
            return;
        _ = RunSkillsAsync(action);
    }

    private async Task RunSkillsAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Skills list action failed.");
            OnLibraryActionFailed();
            Publish();
        }
        // Archive, Restore and Delete change the Skills row's count (a side read: it never
        // reports the action as failed).
        RefreshLibraryCounts();
    }

    /// <summary>
    /// The list's delete dialog closed (Cancel, a tap outside it, or after Delete). SwiftUI can
    /// report the close before the Delete action runs, so the cancel waits for the next turn of
    /// the main loop: Delete has read the pending skill by then.
    /// </summary>
    private void CancelSkillListDeleteLater()
    {
        if (_skills?.PendingListDeleteId is not { } id)
            return;
        CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (_skills is { } coordinator && coordinator.PendingListDeleteId == id)
                coordinator.CancelListDelete();
        });
    }

    internal SwiftView RenderSkillForm(SourceUiStyle style) =>
        _skills is { IsFormOpen: true } coordinator
            ? SkillProfileFormView.Page(coordinator.FormState, style, Text,
                new SkillProfileFormActions(
                    coordinator.SetTitle, coordinator.SetDescription,
                    () => _ = coordinator.SaveAsync(),
                    () => _ = coordinator.RetryEditAsync(),
                    coordinator.RequestDelete,
                    () => RunSkills(() => coordinator.ToggleFormArchivedAsync())))
            : Views.Text(Text("Common_Loading"));

    internal void CancelSkillDelete() => _skills?.CancelDelete();

    internal void ConfirmSkillDelete()
    {
        if (_skills is { } coordinator)
            _ = coordinator.ConfirmDeleteAsync();
    }

    internal void OnSkillFormPopped() => _skills?.CancelForm();

    internal void OnSkillsPopped()
    {
        if (!IsSkillsOpen)
            return;
        _skills!.Close();
        RefreshLibraryCounts();
        if (_selectedTab == NativeTabs.Study && _refreshChooseOwnAfterSkills)
            ReloadChooseOwnAfterSkills();
    }

    private void ReloadChooseOwnAfterSkills()
    {
        _refreshChooseOwnAfterSkills = false;
        if (_dashboard is null
            || _dashboardState.Mode != NativeDashboardMode.ChooseOwn)
            return;
        Run(async () => _dashboardState =
            await _dashboard.LoadChooseOwnAsync(_lifetime.Token));
    }

    internal void OnResourcesFormPopped()
    {
        _resources?.OnFormPopped();
        ReturnToDashboardAfterResourceForm();
    }

    // Source Today's Insight resource titles link to /resources/{id}; Back from
    // that detail returns to the plan, so a detail opened from the Dashboard
    // returns to the Dashboard tab when it closes.
    private void OpenResourceFromDashboard(string resourceId)
    {
        if (_destination != NativeDestination.Dashboard || NavigationBlocked
            || string.IsNullOrWhiteSpace(resourceId) || IsQuizOpen
            || _dashboardState.Phase != NativePhase.Ready
            || _dashboardState.Narrative?.Resources.Any(resource =>
                resource.Id == resourceId) != true)
            return;
        if (HasLibraryEditor)
        {
            ShowLibraryEditor();
            return;
        }
        EnsureResources();
        if (_resources is null)
            return;
        // A smart resource being read in the Library gives way to the one Study opens;
        // the detail sits above whatever page the Library shows and Back returns to Study.
        if (IsResourcesFormOpen)
            _resources.OnFormPopped();
        _resourceFormFromDashboard = true;
        _selectedTab = NativeTabs.Library;
        ReadResourcesIfStale();
        _resources.Open(resourceId);
        if (!IsResourcesFormOpen)
        {
            _resourceFormFromDashboard = false;
            _selectedTab = NativeTabs.Study;
        }
        Publish();
    }

    private void ReturnToDashboardAfterResourceForm()
    {
        if (!_resourceFormFromDashboard || IsResourcesFormOpen)
            return;
        _resourceFormFromDashboard = false;
        _selectedTab = NativeTabs.Study;
        Publish();
    }

    internal void SearchResources(string query) => _resources?.Search(query);

    internal void CancelResourceDelete() => _resources?.CancelDelete();

    internal void ResourceDeleteDialogClosed() => _resources?.DeleteDialogClosed();

    internal void ConfirmResourceDelete() => _resources?.ConfirmDelete();

    internal void ReloadResourceDraft() => _resources?.ReloadDraft();

    internal void OnFileImporterDismissed() => _resources?.OnFileImporterDismissed();

    internal void OnResourceFileImported(SwiftImportedFile file) =>
        _resources?.OnFileImported(file);

    internal void OnResourceFileImportError(string code) =>
        _resources?.OnFileImportError(code);

    /// <summary>
    /// Study's Add resource opens the form above the Library's Resources page, so the saved
    /// resource is in front of the learner when the form closes (source: the browser).
    /// </summary>
    private void OpenResourceAddFromDashboard() => OpenResourceCreate();

    /// <summary>
    /// The resource form above the Library's Resources page (Study's Add resource and the
    /// Library's quick add): the saved resource shows on the page when the form closes.
    /// </summary>
    private void OpenResourceCreate()
    {
        if (_destination != NativeDestination.Dashboard || NavigationBlocked || IsQuizOpen)
            return;
        // An import draft would be closed by this entry (the Library returns to its list): it is
        // shown instead, like an editor. Other entries keep it (they do not close the page).
        if (HasLibraryEditor || HasImportContentWork || HasYouTubeImportWork)
        {
            ShowLibraryEditor();
            return;
        }
        EnsureResources();
        if (_resources is null)
            return;
        if (IsResourcesFormOpen)
            _resources.OnFormPopped();
        // Vocabulary, Skills or Minimal Pairs (and Recent lookups above Vocabulary) close.
        if (IsLibraryPageOpen && !_libraryResourcesOpen)
            ResetLibraryToList();
        _resourceFormFromDashboard = false;
        _libraryErrorKey = null;
        _libraryResourcesOpen = true;
        _selectedTab = NativeTabs.Library;
        ReadResourcesIfStale();
        _resources.OpenCreate();
        Publish();
    }

    private void OpenChooseOwnSelector(string kind)
    {
        if (_dashboardState.Mode != NativeDashboardMode.ChooseOwn
            || _dashboardState.ChooseOwn is not { ErrorKey: null })
            return;
        _chooseOwnSelector = kind;
        _chooseOwnSearch = string.Empty;
        _chooseOwnResourceOrder = default;
        Publish();
    }

    internal void DismissChooseOwnSelector()
    {
        _chooseOwnSelector = null;
        _chooseOwnSearch = string.Empty;
        _chooseOwnResourceOrder = default;
        Publish();
    }

    internal SwiftView RenderChooseOwnSelector(SourceUiStyle style) =>
        ChooseOwnSelectorView.Page(style, _chooseOwnSelector,
            _dashboardState.ChooseOwn, ChooseOwnResourceOrder(), _chooseOwnSearch, Text,
            SelectChooseOwn, DismissChooseOwnSelector);

    /// <summary>
    /// Issue 244: the chosen resources lead the list as the selection stood when the sheet
    /// opened or the list was last reloaded. Switching a row does not reorder the list.
    /// </summary>
    private ImmutableArray<NativeChooseOwnOption> ChooseOwnResourceOrder()
    {
        if (_dashboardState.ChooseOwn is not { } state)
            return [];
        if (_chooseOwnResourceOrder.IsDefault || state.Resources != _chooseOwnResourcesListed)
        {
            _chooseOwnResourcesListed = state.Resources;
            _chooseOwnResourceOrder = NativeChooseOwnOrder.SelectedFirst(
                state.Resources, state.SelectedResourceIds);
        }
        return _chooseOwnResourceOrder;
    }

    internal void FilterChooseOwn(string query)
    {
        if (_chooseOwnSelector is null)
            return;
        _chooseOwnSearch = query;
        Publish();
    }

    private void SelectChooseOwn(string? id)
    {
        if (_dashboard is null || _dashboardState.ChooseOwn is not { } state)
            return;
        if (_chooseOwnSelector == "resources")
        {
            if (id is null)
                return;
            var selected = state.SelectedResourceIds.IsDefault
                ? new List<string>() : state.SelectedResourceIds.ToList();
            if (!selected.Remove(id))
                selected.Add(id);
            _dashboardState = _dashboard.SelectChooseOwn(selected,
                state.SelectedSkillId);
            if (_dashboardState is {
                ChooseOwn: { ErrorKey: not null } } ||
                _dashboardState.Phase == NativePhase.Blocked)
                DismissChooseOwnSelector();
        }
        else
        {
            _dashboardState = _dashboard.SelectChooseOwn(
                state.SelectedResourceIds, id);
            DismissChooseOwnSelector();
        }
        Publish();
    }

    private async Task SignOutAsync()
    {
        CancelAutoAdvance();
        ClearSamForAccountBoundary();
        if (_preview)
        {
#if DEBUG
            var owner = NativePreviewFixture.FromAssembly()?.Owner
                ?? throw new InvalidOperationException(
                    "The Debug preview owner is unavailable.");
            var preferences = _services!.Provider.GetRequiredService<IPreferencesService>();
            var scope = _services.Provider.GetRequiredService<DeviceUserScopeProvider>();
            if (preferences.Get(UserProfileRepository.ActiveProfileIdKey, string.Empty)
                    != owner
                || !scope.TryGetUserProfileId(out var currentOwner)
                || currentOwner != owner)
                throw new InvalidOperationException(
                    "The Debug preview owner changed before leaving the preview.");
            preferences.Remove(UserProfileRepository.ActiveProfileIdKey);
            scope.SetActiveUser(null);
#endif
            _preview = false;
            _auth ??= _services!.Provider.GetRequiredService<NativeAuthPresenter>();
            _authState = new(NativePhase.Ready, NativeDestination.SignIn);
        }
        else
        {
            if (_auth is null)
                throw new InvalidOperationException("Authentication has not initialized.");
            _authState = await _auth.SignOutAsync(_lifetime.Token);
        }
        _resources?.Dispose();
        _resources = null;
        ReleaseVocabulary();
        ReleaseLibraryPairs();
        ReleaseImportContent();
        ReleaseYouTubeImport();
        _libraryResourcesOpen = false;
        _libraryErrorKey = null;
        _profileSummary = null;
        ResetSamSlot();
        _skills?.Dispose();
        _skills = null;
        _profile?.Dispose();
        _profile = null;
        _activityLog?.Dispose();
        _activityLog = null;
        _settings?.Dispose();
        _settings = null;
        _learningMode?.Dispose();
        _learningMode = null;
        _refreshChooseOwnAfterSkills = false;
        _authenticatedSample = false;
        _insightExpanded = false;
        _settingsOpen = false;
        _settingsPage = null;
        _dashboardStarterBusy = false;
        _dashboardStarterErrorKey = null;
        _dashboardName = null;
        _dashboardState = new(NativePhase.Idle);
        _chooseOwnSelector = null;
        _onboardingOwner = null;
        CancelQuizAutoPlay();
        _quiz?.Dispose();
        _quiz = null;
        _quizLaunch = null;
        ReleaseActivity();
        _feedbackAutoAdvanceCanceled = false;
        _selectedTab = NativeTabs.Study;
        _destination = NativeDestination.SignIn;
    }

    private void Run(Func<Task> action)
    {
        if (_disposed || _busy)
            return;
        _ = RunSafelyAsync(action);
    }

    /// <summary>A Library row's action: a failure is the Library's, not Study's plan.</summary>
    private void RunLibrary(Func<Task> action) => RunWithFailure(action, OnLibraryActionFailed);

    /// <summary>An action off Study whose failure is shown where it happened (not as Study's plan error).</summary>
    private void RunWithFailure(Func<Task> action, Action onFailure)
    {
        if (_disposed || _busy)
            return;
        _ = RunSafelyAsync(action, onFailure);
    }

    private async Task RunSafelyAsync(Func<Task> action, Action? onFailure = null)
    {
        _busy = true;
        // A render failure is logged and the action still runs, so _busy is always
        // cleared below; otherwise every later action and Back is refused until restart.
        PublishLoggingFailure();
        try
        {
            await action();
        }
        catch (OperationCanceledException) when (_disposed)
        {
            return;
        }
        catch (Exception ex)
        {
            // Where the learner was is in the line, so the log alone tells which screen
            // showed the failure and what it had been doing.
            _logger?.LogError(ex,
                "Native iOS SwiftUI action failed at {Destination} on tab {Tab} (Study {StudyPhase}, scene {ScenePhase}).",
                _destination, NativeTabs.Name(_selectedTab), _dashboardState.Phase, _scenePhase);
            try
            {
                if (onFailure is not null)
                    onFailure();
                else if (_destination == NativeDestination.Dashboard)
                    OnShellActionFailed(ex);
                else if (_destination is NativeDestination.VocabularyQuiz
                    or NativeDestination.QuizSummary)
                    _quizState = _quizState with {
                        Phase = NativePhase.Error, ErrorKey = NativeText.QuizUnavailable };
                else if (_destination == NativeDestination.Onboarding)
                    _onboardingErrorKey = "NativeOnboarding_SaveFailed";
                else if (_destination == NativeDestination.Activity)
                    _activityPopPending = false;
                else
                    _authState = _authState with {
                        Phase = NativePhase.Error, ErrorKey = NativeText.UnexpectedError };
            }
            catch (Exception handling)
            {
                // Saying what failed can draw the scene again (a kept notice does), and a
                // scene that cannot be drawn must not turn one failure into two: this task
                // is not awaited, so the second would be lost as an unobserved exception.
                _logger?.LogError(handling, "Native iOS failure handling failed.");
            }
        }
        finally
        {
            _busy = false;
            ReloadStudyIfDue();
            var queuedNavigation = _quizNavigationAfterAudio;
            _quizNavigationAfterAudio = QuizAudioNavigation.None;
            try
            {
                if (_nativePopPending && !_handlingNativePop && IsQuizOpen)
                    HandlePoppedQuiz();
                else if (_activityPopPending && IsActivityOpen && !_disposed)
                    HandlePoppedActivity();
                else if (queuedNavigation != QuizAudioNavigation.None
                    && !_disposed && IsQuizOpen)
                    Run(queuedNavigation == QuizAudioNavigation.Back
                        ? BackFromQuizAsync : AdvanceQuizAsync);
                else
                    Publish();
            }
            catch (Exception ex)
            {
                // This task is not awaited: log instead of leaving an unobserved exception.
                _logger?.LogError(ex, "Native iOS render after an action failed.");
            }
        }
    }

    private void PublishLoggingFailure()
    {
        try
        {
            Publish();
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Native iOS render before an action failed.");
        }
    }

    private static string Text(string key) =>
        NativeLocalizedText.Get(key,
            System.Globalization.CultureInfo.CurrentUICulture);

    private void Publish()
    {
        if (_disposed)
            return;
        if (NSThread.IsMain)
            Changed?.Invoke();
        else
            DispatchQueue.MainQueue.DispatchAsync(() =>
            {
                if (!_disposed)
                    Changed?.Invoke();
            });
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        CancelAutoAdvance();
        CancelQuizAudioPlayback();
        CancelQuizAutoPlay();
        _lifetime.Cancel();
        _quiz?.Dispose();
        ReleaseActivity();
        _activityToasts?.Dispose();
        StopNotices();
        _libraryPairsToasts?.Dispose();
        _importContentToasts?.Dispose();
        _dashboardPlanToasts?.Dispose();
        _youTubeImportToasts?.Dispose();
        _youTubeChannelToasts?.Dispose();
        _resources?.Dispose();
        ReleaseVocabulary();
        ReleaseLibraryPairs();
        ReleaseImportContent();
        ReleaseYouTubeImport();
        _skills?.Dispose();
        _profile?.Dispose();
        _activityLog?.Dispose();
        _settings?.Dispose();
        _learningMode?.Dispose();
        _services?.Dispose();
        _lifetime.Dispose();
    }
}
