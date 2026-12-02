using System.Globalization;
using System.Diagnostics;
using CoreFoundation;
using Microsoft.SwiftUI;
using SentenceStudio.Native.iOS.Features.Browse;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Native.iOS.Features.Dashboard;
using SentenceStudio.Native.iOS.Features.Import;
using SentenceStudio.Native.iOS.Features.LearningResources;
using SentenceStudio.Native.iOS.Features.Onboarding;
using SentenceStudio.Native.iOS.Features.Quiz;
using SentenceStudio.Native.iOS.Features.Sam;
using SentenceStudio.Native.iOS.Features.Skills;
using SentenceStudio.Native.iOS.Features.Vocabulary;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Native.iOS.Styling;
using Views = Microsoft.SwiftUI.SwiftUI;

namespace SentenceStudio.Native.iOS.App;

internal sealed partial class ApplicationScene : IDisposable
{
    private readonly ApplicationController _app;
    private SourceUiStyle _style;
    private readonly SwiftView _root;
    private SwiftView? _signInSlot;
    private SwiftView? _onboardingSlot;
    private OnboardingPageSource? _onboardingPageSource;
    private SwiftView? _tabs;
    private SwiftView? _starterOverlay;
    private SwiftView? _overlayCancel;
    private bool _renderedOverlayCancellable;
    private SwiftView? _dashboardSlot;
    private SwiftView? _dashboardStack;
    private SwiftView? _selectorSlot;
    private SwiftView? _selectorSearch;
    private SwiftView? _selectorSheet;
    private SwiftView? _quizSlot;
    // What the mounted quiz page was drawn from (issue 431).
    private QuizPageSource? _quizPageSource;
    private SwiftView? _quizDetailsSlot;
    private SwiftView? _quizSheet;
    private SwiftView? _quizPhotoCover;
    private SwiftView? _quizProgress;
    private CancellationTokenSource? _quizProgressCancellation;
    private SwiftView? _resourcesSlot;
    private SwiftView? _resourcesSearch;
    // The Resources page's phone filter sheet and what the mounted page and sheet show.
    private SwiftView? _resourcesFilterSlot;
    private SwiftView? _resourcesSheet;
    private string? _renderedResourcesArrangement;
    private object? _renderedResourcesKey;
    private string? _renderedResourceSheetKey;
    private SwiftView? _samTab;
    private SwiftView? _samUnavailableNotice;
    private SwiftView? _skillsSlot;
    private SwiftView? _skillFormSlot;
    private SwiftView? _skillDeleteConfirmation;
    private long _renderedSkillsListVersion = -1;
    private long _renderedSkillFormVersion = -1;
    private int _renderedSettingsVersion = -1;
    private SwiftView? _formSlot;
    private SwiftView? _fileImporter;
    private SwiftView? _importSheet;
    private SwiftView? _importSheetSlot;
    private SwiftView? _deleteConfirmation;
    private SwiftView? _conflictAlert;
    private long _renderedFormVersion = -1;
    private bool _renderedResourceFormHidesTabBar = true;
    private RootKind _kind;
    private bool _conflictAcknowledged;
    private bool _updating;
    private bool _updateRequested;
    private bool _disposed;
    private SwiftDynamicTypeSize _dynamicType = SwiftDynamicTypeSize.Large;

    internal ApplicationScene(ApplicationController app)
    {
        _app = app;
        _style = new SourceUiStyle(app.Appearance, 402);
        _root = _style.Page(Views.VStack(Views.Text("SentenceStudio"))
                .WithFlexibleWidth())
            .WithPreferredColorScheme(PreferredSchemeFor(app.Appearance.Selection.Mode))
            .WithAccessibilityIdentifier("native.app.root")
            .OnViewportChanged(ViewportChanged)
            .OnAppear(app.Start);
        _app.Changed += Update;
        _app.ResourceFormTitleChanged += UpdateResourceTitle;
        Update();
    }

    internal SwiftView Root => _root;

    internal static SwiftColorScheme PreferredSchemeFor(ThemeMode mode) => mode switch
    {
        ThemeMode.System => SwiftColorScheme.System,
        ThemeMode.Light => SwiftColorScheme.Light,
        ThemeMode.Dark => SwiftColorScheme.Dark,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unrecognized theme mode.")
    };

    private void Update()
    {
        if (_disposed)
            return;
        if (_updating)
        {
            _updateRequested = true;
            return;
        }
        _updating = true;
        try
        {
            do
            {
                _updateRequested = false;
                UpdateCore();
            }
            while (_updateRequested);
        }
        finally
        {
            _updating = false;
        }
    }

    private void UpdateCore()
    {
        var previousAppearance = _style.Appearance.Selection;
        var selectedAppearance = _app.Appearance.Selection;
        var themeChanged = previousAppearance.ThemeId != selectedAppearance.ThemeId;
        var modeChanged = previousAppearance.Mode != selectedAppearance.Mode;
        var fontScaleChanged =
            previousAppearance.FontScale != selectedAppearance.FontScale;
        if (themeChanged || modeChanged || fontScaleChanged)
        {
            _style = new SourceUiStyle(_app.Appearance, _style.ViewportWidth)
            {
                DynamicType = _dynamicType
            };
            _style.Page(_root);
            _root.PreferredColorScheme = PreferredSchemeFor(selectedAppearance.Mode);
            if (fontScaleChanged || themeChanged)
                SourceUiStyle.RefreshTypography(
                    _root, _app.Appearance, _style.ViewportWidth);
        }

        var target = _app.IsLaunching ? RootKind.Launch : _app.Destination switch
        {
            NativeDestination.Onboarding => RootKind.Onboarding,
            NativeDestination.Dashboard or NativeDestination.VocabularyQuiz
                or NativeDestination.QuizSummary
                or NativeDestination.Activity => RootKind.Tabs,
            _ => RootKind.SignIn,
        };
        if (target == RootKind.Launch)
        {
            if (_kind != target)
                Install(LaunchSurface(), RootKind.Launch);
            return;
        }
        if (_kind != target)
        {
            _kind = target;
            switch (target)
            {
                case RootKind.SignIn:
                    Install(Views.VStack(_app.RenderSignIn(_style)), RootKind.SignIn);
                    _signInSlot = _root.Children.Single();
                    return;
                case RootKind.Onboarding:
                    _onboardingPageSource = _app.OnboardingPageSourceFor(_style);
                    Install(Views.VStack(_app.RenderOnboarding(_style)), RootKind.Onboarding);
                    _onboardingSlot = _root.Children.Single();
                    return;
                case RootKind.Tabs:
                    InstallTabs();
                    break;
            }
        }

        if (target == RootKind.SignIn)
        {
            Replace(_signInSlot!, _app.RenderSignIn(_style));
            return;
        }
        if (target == RootKind.Onboarding)
        {
            // Issue 446: a new page is a new name field, and mounting one under the learner's
            // typing closes the keyboard and opens it again. Suggested names arrive while the
            // learner types: their rows change in the mounted page, and an update that would
            // draw the same page changes nothing.
            var focused = FindFocusedInput(_onboardingSlot!);
            var source = _app.OnboardingPageSourceFor(_style);
            var update = OnboardingPageSource.UpdateFor(_onboardingPageSource, source, focused);
            if (update == OnboardingPageUpdate.Keep)
                return;
            _onboardingPageSource = source;
            if (update == OnboardingPageUpdate.Suggestions
                && _app.UpdateOnboardingSuggestions(_onboardingSlot!, _style))
                return;
            // A name chosen from the suggestions fills the field the learner is in.
            if (update == OnboardingPageUpdate.Name
                && _app.UpdateOnboardingName(_onboardingSlot!))
                return;
            // Any other change draws a new page; its field takes the focus the old one had.
            var focusedId = focused?.AccessibilityIdentifier;
            Replace(_onboardingSlot!, _app.RenderOnboarding(_style));
            if (!string.IsNullOrEmpty(focusedId)
                && Find(_onboardingSlot, focusedId) is { IsEnabled: true } focusedInput)
                focusedInput.FocusRequested = true;
            return;
        }

        if (_tabs is not null && _tabs.SelectedIndex != _app.SelectedTab)
            _tabs.SelectedIndex = _app.SelectedTab;
        if (_tabs is not null)
            _tabs.IsEnabled = !_app.NavigationBlocked;
        // Before the pages are drawn again: a page field must not ask for the keyboard in the
        // update that presents Sam.
        BeginSamFocusHandoff();
        if (_starterOverlay is not null)
        {
            _starterOverlay.Text = _app.BlockingOverlayTitle;
            _starterOverlay.IsPresented = _app.IsBlockingOverlayPresented;
        }
        if (_overlayCancel is not null && _renderedOverlayCancellable != _app.IsBlockingOverlayCancellable)
        {
            _renderedOverlayCancellable = _app.IsBlockingOverlayCancellable;
            _overlayCancel.WithHidden(!_renderedOverlayCancellable);
        }
        if (_dashboardStack is not null)
            _dashboardStack.CanNavigateBack =
                !_app.NavigationBlocked || _app.CanNavigateBackDuringQuizAudio;
        _dashboardSlot?.WithNavigationTitle(_app.DashboardTitle);
        if (_libraryStack is not null)
            _libraryStack.CanNavigateBack = !_app.NavigationBlocked;
        if (_app.SelectedTab == NativeTabs.Study || _app.IsQuizOpen || themeChanged || modeChanged)
            Replace(_dashboardSlot!, _app.RenderDashboardContent(_style));
        UpdateLibrary(themeChanged || modeChanged);
        if (_resourcesSearch is { } search)
        {
            var query = _app.ResourcesSearchText;
            if (!string.Equals(search.Text, query, StringComparison.Ordinal))
                search.Text = query;
        }

        UpdateChooseOwn();
        UpdateQuiz();
        UpdateActivity();
        UpdateResourceForm(themeChanged || modeChanged);
        UpdateSettings(themeChanged, modeChanged, fontScaleChanged);
        UpdateProfile(themeChanged || modeChanged || fontScaleChanged);
        UpdateActivityLog(themeChanged || modeChanged || fontScaleChanged);
        UpdateSkills(themeChanged || modeChanged || fontScaleChanged);
        UpdateVocabulary(themeChanged || modeChanged || fontScaleChanged);
        if (themeChanged || modeChanged || fontScaleChanged)
            _renderedSamPanel = null;
        UpdateSam();
        UpdateNoticeToast();
    }

    private void InstallTabs()
    {
        var localize = _app.Localize;
        _dashboardSlot = Views.VStack(_app.RenderDashboardContent(_style))
            .WithNavigationTitle(_app.DashboardTitle)
            .WithInlineNavigationTitle();
        _selectorSlot = Views.VStack(
            Views.Text(localize("Common_Loading")));
        _selectorSearch = Views.Searchable(_selectorSlot,
            localize("Resources_SearchPlaceholder"),
            _app.ChooseOwnSearch, _app.FilterChooseOwn);
        _selectorSheet = Views.Sheet(_dashboardSlot,
            Views.NavigationStack(_selectorSearch),
            _app.DismissChooseOwnSelector);
        _dashboardStack = Views.NavigationStack(_selectorSheet,
            routes =>
            {
                if (_app.IsActivityLogOpen)
                {
                    OnActivityLogRoutesChanged(routes.Count);
                    return;
                }
                if (OnActivityRoutesChanged(routes.Count) || routes.Count != 0)
                    return;
                if (_app.IsQuizOpen)
                {
                    _quizSlot = null;
                    _quizDetailsSlot = null;
                    _quizSheet = null;
                    _quizPhotoCover = null;
                    _app.OnQuizPopped();
                }
            });

        var library = BuildLibraryStack();
        var settings = BuildSettingsSplit();
        // iOS tab shell trial (Captain, 2026-11-05): Study, Library, Settings, and Sam in the
        // trailing search-role slot with his own symbol and name. Selecting Sam's slot opens
        // Sam and keeps the current tab. A sidebar on iPad.
        _samTab = Views.Tab(SamView.Title(_app.SamState, localize),
                "bubble.left.and.bubble.right.fill",
                Views.VStack().WithAccessibilityIdentifier("native.tab.sam.content"))
            .WithTabRole(SwiftTabRole.Search)
            .WithTabHidden(!_app.IsSamSlotShown)
            .WithAccessibilityIdentifier("native.tab.sam");
        _tabs = Views.TabView(_app.SelectedTab, _app.SelectTab,
                Views.Tab(localize("Nav_Study"), "graduationcap", _dashboardStack)
                    .WithAccessibilityIdentifier("native.tab.study"),
                Views.Tab(localize("Nav_Library"), "books.vertical", library)
                    .WithAccessibilityIdentifier("native.tab.library"),
                Views.Tab(localize("Settings_Title"), "gearshape", settings)
                    .WithAccessibilityIdentifier("native.tab.settings"),
                _samTab)
            // Tabs only (Captain 2026-11-12): the tabs stay in the tab bar (at the side on the
            // iPhone Duo); the Library's split view has its own sidebar of its places.
            .WithTabViewStyle(SwiftTabViewStyle.TabBarOnly);
        // iOS 26 on iPhone: the tab bar shrinks while a page scrolls down (Sam's slot with
        // it) and returns on scroll up or a tap.
        if (NativeDeviceIdiom.IsPhone)
            _tabs.WithTabBarMinimizeBehavior(SwiftTabBarMinimizeBehavior.OnScrollDown);
        // The slot's answer when it cannot open Sam: not offered, offline or not reachable
        // (its title). It presents once, with the answer; checking is the busy overlay.
        // A notice that just began is announced over the tab shell (and under Sam's panel).
        var noticeToasts = Views.VStack().WithFlexibleWidth();
        var shell = WrapWithSam(Views.Overlay(_tabs, noticeToasts, SwiftOverlayEdge.Top));
        _noticeToastLayer = noticeToasts;
        _samUnavailableNotice = Views.Alert(shell,
                _app.SamSlotNoticeText, string.Empty,
                Views.Button(localize("Common_Close"), _app.DismissSamUnavailableNotice)
                    .WithAccessibilityIdentifier("native.tab.sam.unavailable.close"))
            .WithAccessibilityIdentifier("native.tab.sam.unavailable");
        // Cancel shows only for Sam's check (starter creation cannot be cancelled).
        _renderedOverlayCancellable = _app.IsBlockingOverlayCancellable;
        _overlayCancel = Views.Button(localize("Common_Cancel"), _app.CancelSamSlotCheck)
            .WithAccessibilityIdentifier("native.tab.sam.checking.cancel")
            .WithHidden(!_renderedOverlayCancellable);
        _starterOverlay = Views.StarterBlockingOverlay(
                _samUnavailableNotice, _app.BlockingOverlayTitle, _overlayCancel)
            .WithAccessibilityIdentifier("native.starter.blocking-overlay");
        _starterOverlay.IsPresented = _app.IsBlockingOverlayPresented;
        Install(_starterOverlay, RootKind.Tabs);
    }

    private void OnSkillsRoutesChanged(int count)
    {
        if (count == 0 && _skillsSlot is not null)
        {
            DropSkillsReferences();
            _app.OnSkillsPopped();
        }
        else if (count == 1 && _skillFormSlot is not null)
        {
            DropSkillFormReferences();
            _app.OnSkillFormPopped();
        }
    }

    /// <summary>
    /// A browse page mounted in <paramref name="slot"/> takes <paramref name="next"/> in place
    /// (its rows swapped, the search field and toolbar kept), so the field keeps its focus while
    /// typing; otherwise <paramref name="next"/> is mounted whole and the field's focus carried over.
    /// </summary>
    private static void UpdateBrowsePage(SwiftView slot, SwiftView next, BrowserPageUpdate update,
        bool replaceAll, string searchText)
    {
        var current = slot.Children.Single();
        var oldSearch = Find(current, update.SearchId);
        if (replaceAll || oldSearch is null || !update.TryUpdateInPlace(current, next))
        {
            var focused = oldSearch?.FocusRequested == true;
            Replace(slot, next);
            if (focused && Find(slot, update.SearchId) is { } search)
                search.FocusRequested = true;
            return;
        }
        if (!string.Equals(oldSearch.Text, searchText, StringComparison.Ordinal))
            oldSearch.Text = searchText;
        next.Dispose();
    }

    /// <summary>
    /// The Skills list in place (its rows swapped, the search field and toolbar kept), so the
    /// field keeps its focus while typing; a new appearance draws it again.
    /// </summary>
    private void UpdateSkillsList(bool replaceAll)
    {
        if (_skillsSlot is null)
            return;
        UpdateBrowsePage(_skillsSlot, _app.RenderSkillsList(_style), BrowserPageUpdate.Skills, replaceAll,
            _app.SkillsSearchText);
    }

    private void UpdateSkills(bool appearanceChanged)
    {
        if (!_app.IsSkillsOpen)
            return;
        // The Library list's Skills row pushes the list; the form sits above it.
        var stack = _libraryStack;
        if (stack is null)
            return;
        if (_skillsSlot is null && stack.NavigationPath.Count == 0)
        {
            // A browse page: the tab bar stays.
            _skillsSlot = Views.VStack(_app.RenderSkillsList(_style))
                .WithNavigationTitle(_app.Localize("Skills_Title"))
                .WithNavigationSubtitle(_app.SkillsSubtitle)
                .WithInlineNavigationTitle();
            _renderedSkillsListVersion = _app.SkillsListVersion;
            stack.Push("skills", _skillsSlot);
        }
        if (_skillsSlot is null)
            return;
        if (appearanceChanged
            || _renderedSkillsListVersion != _app.SkillsListVersion)
        {
            UpdateSkillsList(appearanceChanged);
            _renderedSkillsListVersion = _app.SkillsListVersion;
        }
        // "Archived" under the title while the archive shows.
        _skillsSlot.WithNavigationSubtitle(_app.SkillsSubtitle);

        if (_app.IsSkillFormOpen && _skillFormSlot is null
            && stack.NavigationPath.Count == 1)
        {
            _skillFormSlot = Views.VStack(_app.RenderSkillForm(_style))
                .WithNavigationTitle(_app.SkillFormTitle)
                .WithInlineNavigationTitle();
            _renderedSkillFormVersion = _app.SkillFormVersion;
            _skillDeleteConfirmation = SystemDeleteDialog(_skillFormSlot,
                _app.Localize("SkillEdit_DeleteMessage"), _app.CancelSkillDelete,
                _app.ConfirmSkillDelete,
                () => _app.IsSkillDeletePresented && !_app.IsSkillDeletePending,
                "native.skills.edit.delete");
            stack.Push("skill-form", WithSamToolbar(stack, "skill-form",
                _skillDeleteConfirmation.WithTabBarHidden()));
        }
        else if (ApplicationFormRoutes.ShouldPopSkillForm(
            _app.IsSkillFormOpen, _skillFormSlot is not null,
            stack.CanNavigateBack, stack.NavigationPath))
        {
            stack.Pop();
            DropSkillFormReferences();
        }
        else if (_app.IsSkillFormOpen && _skillFormSlot is not null
            && (appearanceChanged
                || _renderedSkillFormVersion != _app.SkillFormVersion))
        {
            Replace(_skillFormSlot, _app.RenderSkillForm(_style));
            _renderedSkillFormVersion = _app.SkillFormVersion;
            // Another row chosen beside the list can turn Add into Edit.
            _skillFormSlot.WithNavigationTitle(_app.SkillFormTitle);
        }
        if (_skillDeleteConfirmation is not null)
        {
            var asking = _app.IsSkillDeletePresented && !_app.IsSkillDeletePending;
            if (_skillDeleteConfirmation.IsPresented != asking)
                _skillDeleteConfirmation.IsPresented = asking;
        }
    }

    /// <summary>
    /// Draws the Resources page again. A page with the same outline is updated in place
    /// (<see cref="BrowserPageUpdate"/>), so the search field keeps focus and Korean composition
    /// while typing; another layout, sort or grid/list choice mounts a new page (its results start
    /// at the top), with focus handed to its search field.
    /// </summary>
    private void UpdateResources(bool replaceAll = false)
    {
        if (_resourcesSlot is null)
            return;
        _renderedResourcesKey = _app.ResourcesRenderKey;
        _resourcesSlot.WithNavigationSubtitle(_app.ResourcesSubtitle);
        var next = _app.RenderResources(_style);
        var current = _resourcesSlot.Children.Single();
        var oldSearch = Find(current, BrowserPageUpdate.Resources.SearchId);
        var arrangement = _app.ResourcesArrangement;
        replaceAll |= !string.Equals(arrangement, _renderedResourcesArrangement, StringComparison.Ordinal);
        _renderedResourcesArrangement = arrangement;
        if (replaceAll || oldSearch is null
            || !BrowserPageUpdate.Resources.TryUpdateInPlace(current, next))
        {
            var focused = oldSearch?.FocusRequested == true;
            Replace(_resourcesSlot, next);
            _resourcesSearch = Find(_resourcesSlot, BrowserPageUpdate.Resources.SearchId);
            if (focused && _resourcesSearch?.IsEnabled == true)
                _resourcesSearch.FocusRequested = true;
            return;
        }
        if (!string.Equals(oldSearch.Text, _app.ResourcesSearchText, StringComparison.Ordinal))
            oldSearch.Text = _app.ResourcesSearchText;
        _resourcesSearch = oldSearch;
        next.Dispose();
    }

    /// <summary>The phone filter sheet over the Resources page: drawn again when what it shows changes.</summary>
    private void UpdateResourceFilters(bool appearanceChanged)
    {
        if (_resourcesSheet is null || _resourcesFilterSlot is null)
            return;
        var key = _app.ResourceFilterSheetKey;
        if (appearanceChanged || !string.Equals(key, _renderedResourceSheetKey, StringComparison.Ordinal))
        {
            Replace(_resourcesFilterSlot, _app.RenderResourceFilters(_style));
            _renderedResourceSheetKey = key;
        }
        _resourcesSheet.IsPresented = _app.IsResourceFilterPresented;
    }

    private void DropResourcesReferences()
    {
        _resourcesSlot = null;
        _resourcesSearch = null;
        _resourcesFilterSlot = null;
        _resourcesSheet = null;
        _renderedResourcesArrangement = null;
        _renderedResourcesKey = null;
        _renderedResourceSheetKey = null;
    }

    private void UpdateChooseOwn()
    {
        if (_selectorSheet is null || _selectorSlot is null)
            return;
        if (_app.IsChooseOwnSelectorPresented)
        {
            Replace(_selectorSlot, _app.RenderChooseOwnSelector(_style));
            if (_selectorSearch!.Text != _app.ChooseOwnSearch)
                _selectorSearch.Text = _app.ChooseOwnSearch;
        }
        _selectorSheet.IsPresented = _app.IsChooseOwnSelectorPresented;
    }

    private void UpdateQuiz()
    {
        if (_dashboardStack is null)
            return;
        if (_app.IsQuizOpen && !_app.IsQuizReturnPending)
        {
            StopQuizProgress();
            if (_dashboardStack.NavigationPath.Count == 0)
            {
                _quizPageSource = _app.QuizPageSourceFor(_style);
                _quizSlot = Views.VStack(
                        _app.RenderQuizContent(_style, out _quizPhotoCover))
                    .WithNavigationTitle(_app.Localize(NativeText.Quiz))
                    .WithInlineNavigationTitle();
                _quizDetailsSlot = Views.VStack(
                    Views.Text(_app.Localize("Common_Loading")));
                _quizSheet = Views.Sheet(_quizSlot, _quizDetailsSlot,
                    _app.DismissQuizDetails)
                    .WithSheetDetentFraction(0.7)
                    .WithTabBarHidden();
                _dashboardStack.Push("quiz", WithSamToolbar(_dashboardStack, "quiz", _quizSheet));
            }
            else if (_quizSlot is not null)
            {
                // Issue 431: a new page is a new answer field, and mounting one under the
                // learner's typing closes the keyboard and opens it again. The mounted page
                // stays when the next one would draw the same. Issue 444: so does the page
                // of a sentence turn, whose editor would lose the keyboard for good.
                var source = _app.QuizPageSourceFor(_style);
                if (!QuizPageSource.KeepsMounted(_quizPageSource, source,
                        Find(_quizSlot, NativeAccess.QuizAnswer)
                        ?? Find(_quizSlot, QuizSentenceView.InputId)))
                {
                    Replace(_quizSlot,
                        _app.RenderQuizContent(_style, out _quizPhotoCover));
                    _quizPageSource = source;
                }
            }
            if (_quizSheet is not null)
            {
                if (_app.IsQuizDetailsPresented)
                    Replace(_quizDetailsSlot!, _app.RenderQuizDetails(_style));
                _quizSheet.IsPresented = _app.IsQuizDetailsPresented;
            }
            if (_quizPhotoCover is not null)
                _quizPhotoCover.IsPresented = _app.IsQuizPhotoPresented;
            StartQuizProgressIfGraded();
        }
        else if (!_app.IsQuizOpen && _quizSlot is not null
            && _dashboardStack.NavigationPath.Count > 0)
        {
            StopQuizProgress();
            // The action that left the quiz is still running: the page goes with the update
            // that follows its end.
            if (ApplicationFormRoutes.MustWaitToPopClosedPage(
                    _dashboardStack.CanNavigateBack, _dashboardStack.NavigationPath.Count))
                return;
            _dashboardStack.Pop();
            _quizSlot = null;
            _quizDetailsSlot = null;
            _quizSheet = null;
            _quizPhotoCover = null;
        }
    }

    private void StartQuizProgressIfGraded()
    {
        if (_app.IsBusy)
            return;
        var state = _app.QuizViewState;
        if (state is not {
            Phase: NativePhase.Feedback, RequiresCorrection: false,
            TurnId: not null, FeedbackStartedAt: not null,
            AutoAdvanceDurationMs: > 0 })
            return;
        var progress = Find(_quizSlot, "native.quiz.auto-advance.progress");
        if (progress is null)
            return;
        _quizProgress = progress;
        var duration = state.AutoAdvanceDurationMs;
        var startOffset = Math.Clamp(
            (DateTimeOffset.UtcNow - state.FeedbackStartedAt.Value)
                .TotalMilliseconds, 0, duration);
        progress.Value = startOffset;
        var cancellation = new CancellationTokenSource();
        _quizProgressCancellation = cancellation;
        _ = DriveQuizProgressAsync(progress, startOffset, duration,
            cancellation.Token);
    }

    private async Task DriveQuizProgressAsync(SwiftView progress,
        double startOffset, int durationMs, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(33));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                var elapsed = Math.Min(durationMs,
                    startOffset + clock.Elapsed.TotalMilliseconds);
                DispatchQueue.MainQueue.DispatchAsync(() =>
                {
                    if (!_disposed && !cancellationToken.IsCancellationRequested
                        && ReferenceEquals(_quizProgress, progress))
                        progress.Value = elapsed;
                });
                if (elapsed >= durationMs)
                    break;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void StopQuizProgress()
    {
        _quizProgress = null;
        _quizProgressCancellation?.Cancel();
        _quizProgressCancellation?.Dispose();
        _quizProgressCancellation = null;
    }

    /// <summary>
    /// A Delete that asks first in the system confirmation dialog (Captain 2026-11-13, the
    /// native form pattern): Delete (destructive) and Cancel. SwiftUI can report the dialog's
    /// close before Delete's action runs, so a close cancels only on the next turn of the main
    /// loop, and only while the request still waits (<paramref name="stillAsking"/>).
    /// </summary>
    private SwiftView SystemDeleteDialog(SwiftView content, string message,
        Action cancel, Action confirm, Func<bool> stillAsking, string id) =>
        Views.ConfirmationDialog(content, message,
                () => DispatchQueue.MainQueue.DispatchAsync(() =>
                {
                    if (stillAsking())
                        cancel();
                }),
                Views.Button(_app.Localize("Common_Delete"), confirm)
                    .WithButtonRole(SwiftButtonRole.Destructive)
                    .WithAccessibilityIdentifier($"{id}.confirm"),
                Views.Button(_app.Localize("Common_Cancel"), cancel)
                    .WithButtonRole(SwiftButtonRole.Cancel)
                    .WithAccessibilityIdentifier($"{id}.cancel"))
            .WithAccessibilityIdentifier(id);

    private void UpdateResourceForm(bool themeChanged = false)
    {
        if (_libraryStack is null)
            return;
        if (_app.IsResourcesFormOpen)
        {
            if (_formSlot is null
                && !_libraryStack.NavigationPath.Contains(ApplicationFormRoutes.ResourceForm))
            {
                _formSlot = Views.VStack(ResourceFormContent())
                    .WithNavigationTitle(_app.ResourceFormTitle)
                    .WithInlineNavigationTitle();
                _renderedFormVersion = _app.ResourceFormProjectionVersion;
                // An existing resource's bulk import and quick add (Captain 2026-11-13):
                // sheets over the form, outside it, so the form's updates never redraw an
                // open sheet.
                _importSheetSlot = Views.VStack();
                _importSheet = Views.Sheet(_formSlot, _importSheetSlot,
                    _app.OnResourceSheetDismissed);
                _fileImporter = Views.FileImporter(_importSheet,
                    _app.OnResourceFileImported,
                    _app.OnResourceFileImportError,
                    _app.OnFileImporterDismissed);
                // Captain 2026-11-13 (the native pass): Delete asks in the system
                // confirmation dialog, as the Library lists do, not a custom overlay.
                _deleteConfirmation = Views.ConfirmationDialog(_fileImporter,
                        _app.Localize("ResourceEdit_DeleteMessage"),
                        _app.ResourceDeleteDialogClosed,
                        Views.Button(_app.Localize("Common_Delete"), _app.ConfirmResourceDelete)
                            .WithButtonRole(SwiftButtonRole.Destructive)
                            .WithAccessibilityIdentifier("native.resources.edit.delete.confirm"),
                        Views.Button(_app.Localize("Common_Cancel"), _app.CancelResourceDelete)
                            .WithButtonRole(SwiftButtonRole.Cancel)
                            .WithAccessibilityIdentifier("native.resources.edit.delete.cancel"))
                    .WithAccessibilityIdentifier("native.resources.edit.delete");
                _conflictAlert = Views.Alert(_deleteConfirmation,
                    _app.Localize("NativeResources_ConflictTitle"),
                    _app.Localize("NativeResources_Conflict"),
                    Views.Button(_app.Localize("NativeResources_ReloadDiscard"),
                            _app.ReloadResourceDraft)
                        .WithAccessibilityIdentifier(NativeAccess.ResourceReload),
                    Views.Button(_app.Localize("NativeResources_KeepEditing"),
                            () =>
                            {
                                _conflictAcknowledged = true;
                                if (_conflictAlert is not null)
                                    _conflictAlert.IsPresented = false;
                            })
                        .WithAccessibilityIdentifier(
                            "native.resources.edit.conflict.keep"));
                _libraryStack.Push("resource-form", WithSamToolbar(_libraryStack, "resource-form",
                    _conflictAlert.WithTabBarHidden(),
                    // A smart resource read in the Library keeps the tab bar and Sam's slot.
                    tabBarShown: () => !_renderedResourceFormHidesTabBar));
            }
            else if (_formSlot is not null
                && (_renderedFormVersion != _app.ResourceFormProjectionVersion
                    || themeChanged))
            {
                Replace(_formSlot, ResourceFormContent());
                _renderedFormVersion = _app.ResourceFormProjectionVersion;
            }

            _formSlot?.WithNavigationTitle(_app.ResourceFormTitle);
            // An editor hides the tab bar (Save or Cancel decides how you leave); a smart
            // resource, which you only read, keeps it, except when Study opened it: its Back
            // returns to Study, as the source detail returns to the plan.
            var hideTabBar = !_app.IsResourceFormReadOnly || _app.IsResourceFormFromStudy;
            if (_conflictAlert is not null && _renderedResourceFormHidesTabBar != hideTabBar)
            {
                _conflictAlert.WithTabBarHidden(hideTabBar);
                _renderedResourceFormHidesTabBar = hideTabBar;
            }
            // The add sheet's results follow the search in place (its field keeps focus).
            _app.RefreshResourceAddWords(_style);
            if (_importSheet is { } importSheet && _importSheetSlot is { } importSlot)
            {
                var showImport = _app.IsResourceSheetPresented;
                // Drawn when it opens; its fields keep what is typed until it closes.
                if (showImport && !importSheet.IsPresented)
                    ReplaceContainerChildren(importSlot,
                        Views.VStack(_app.RenderResourceSheet(_style)));
                if (importSheet.IsPresented != showImport)
                    importSheet.IsPresented = showImport;
            }
            if (_fileImporter is not null)
                _fileImporter.IsPresented = _app.IsFileImporterPresented;
            if (_deleteConfirmation is not null)
            {
                // While the delete runs the form shows it is busy; the dialog has gone.
                var asking = _app.IsDeleteConfirmationPresented && !_app.IsResourceDeletePending;
                if (_deleteConfirmation.IsPresented != asking)
                    _deleteConfirmation.IsPresented = asking;
            }
            if (_conflictAlert is not null)
            {
                if (!_app.IsConflictPresented)
                {
                    _conflictAcknowledged = false;
                    _conflictAlert.IsPresented = false;
                }
                else if (!_conflictAcknowledged)
                {
                    _conflictAlert.IsPresented = true;
                    _conflictAcknowledged = true;
                }
            }
        }
        else if (ApplicationFormRoutes.ShouldPopResourceForm(
            _formSlot is not null, _libraryStack.NavigationPath))
        {
            // Sam closes a resource opened from Study inside the action that starts a quiz
            // or an activity, and that action draws the scene before it ends: the form goes
            // with the update that follows it.
            if (ApplicationFormRoutes.MustWaitToPopClosedPage(
                    _libraryStack.CanNavigateBack, _libraryStack.NavigationPath.Count))
                return;
            _libraryStack.Pop();
            DropFormReferences();
        }
    }

    // Quick add is a sheet (Captain 2026-11-13); the form needs no suggestion popup.
    private SwiftView ResourceFormContent() => _app.RenderResourceForm(_style);

    /// <summary>
    /// A Form page's in-place redraw (the native form pattern): when the mounted page and the
    /// next draw have the same shape (the Form with <paramref name="formId"/>, alone or under a
    /// toolbar with the same actions), the next Form's Sections move into the mounted Form, so
    /// it keeps its place and scroll position, and the toolbar actions take the new
    /// availability. False when the
    /// shapes differ; the caller then redraws the page whole.
    /// </summary>
    private static bool TrySwapFormSections(SwiftView slot, SwiftView next, string formId)
    {
        if (slot.Children.Count != 1)
            return false;
        var current = slot.Children[0];
        if (current.Kind != next.Kind
            || FormOf(current, formId) is not { } form || FormOf(next, formId) is not { } nextForm)
            return false;
        // Under a toolbar, the actions must be the same ones (a Form alone has none to compare).
        var toolbar = current.Kind == "toolbar";
        if (toolbar && current.Children.Count != next.Children.Count)
            return false;
        for (var index = 1; toolbar && index < current.Children.Count; index++)
        {
            var action = current.Children[index];
            var nextAction = next.Children[index];
            if (action.Kind != nextAction.Kind || action.Text != nextAction.Text
                || action.AccessibilityIdentifier != nextAction.AccessibilityIdentifier)
                return false;
            if (action.IsEnabled != nextAction.IsEnabled)
                action.IsEnabled = nextAction.IsEnabled;
        }
        // The next Form's Sections move into the mounted Form; the rest of the next draw (its
        // emptied Form, and its toolbar, which is not a container to detach from) ends here.
        while (form.Children.Count > 0)
        {
            var previous = form.Children[0];
            form.RemoveAt(0);
            previous.Dispose();
        }
        while (nextForm.Children.Count > 0)
        {
            var section = nextForm.Children[0];
            nextForm.RemoveAt(0);
            form.Add(section);
        }
        next.Dispose();
        return true;

        static SwiftView? FormOf(SwiftView page, string id)
        {
            var form = page.Kind == "toolbar" && page.Children.Count > 0 ? page.Children[0] : page;
            return form is { Kind: "form" } && form.AccessibilityIdentifier == id ? form : null;
        }
    }

    private static void ReplaceContainerChildren(SwiftView slot, SwiftView next)
    {
        while (slot.Children.Count > 0)
        {
            var previous = slot.Children[0];
            slot.RemoveAt(0);
            previous.Dispose();
        }
        while (next.Children.Count > 0)
        {
            var child = next.Children[0];
            next.RemoveAt(0);
            slot.Add(child);
        }
        if (slot.Spacing != next.Spacing)
            slot.Spacing = next.Spacing;
        next.Dispose();
    }

    private void UpdateResourceTitle(string title) =>
        _formSlot?.WithNavigationTitle(title);

    private void ViewportChanged(double width, SwiftDynamicTypeSize dynamicType)
    {
        if (_disposed || !double.IsFinite(width) || width <= 0
            || Math.Abs(_style.ViewportWidth - width) < 0.5
                && _dynamicType == dynamicType)
            return;

        var crossedDesktopBreakpoint =
            (_style.ViewportWidth < SourceUiLayout.DesktopWidth)
                != (width < SourceUiLayout.DesktopWidth);
        // The Vocabulary page's reported width belonged to the old window; it reports again.
        if (Math.Abs(_style.ViewportWidth - width) >= 0.5)
        {
            _app.ForgetVocabularyPageWidth();
            _app.ForgetResourcesPageWidth();
        }
        var systemTextSizeChanged = _dynamicType != dynamicType;
        _style.ViewportWidth = width;
        _dynamicType = dynamicType;
        _style.DynamicType = dynamicType;
        SourceUiStyle.RefreshTypography(_root, _app.Appearance, width);
        // Submit and Next choose their padding by the system's text size when they are built
        // (issue 365), so the open quiz page is drawn again at the new size (issue 466) and
        // does not wait for the next publish with a label wrapped inside the word. UpdateQuiz
        // finds the other size in the mounted page's source and replaces the page; the new
        // one takes the typed answer and the focus from the controller. A width alone draws
        // nothing here. Nor does a size under a learner who is in a sentence turn's editor:
        // nothing on that page is chosen by the size when it is built, and a new editor
        // never asks for the keyboard (issue 444), so the page stays with its draft and its
        // focus, and its source takes the new size (QuizPageSource.KeptThroughSystemTextSize).
        if (systemTextSizeChanged && _quizSlot is not null && _app.IsQuizOpen)
        {
            if (QuizPageSource.KeptThroughSystemTextSize(_quizPageSource,
                    Find(_quizSlot, QuizSentenceView.InputId), dynamicType) is { } kept)
                _quizPageSource = kept;
            else if (_updating)
                _updateRequested = true;
            else
                UpdateQuiz();
        }
        // Word Association's Next or Finish round keeps its own width only up to the system's
        // default text size (issue 463). An open round's button is changed where it is: the
        // bar is not drawn again, so the clue being typed and its focus stay.
        if (_activitySlot is not null)
            Features.Activities.WordAssociationScreen.SystemTextSizeChanged(_activitySlot, _style);
        Find(_dashboardSlot, "native.dashboard.scroll.content")?.WithPadding(
            SourceUiLayout.PageGutter(width));
        // A browse page's column is either the padded stack or a native List (its own insets).
        if (Find(_resourcesSlot, "native.resources.scroll.content") is { Kind: not "list" } resourcesColumn)
            resourcesColumn.WithPadding(SourceUiLayout.PageGutter(width));
        Find(_activityLogSlot, "native.activity-log.scroll.content")?.WithPadding(
            SourceUiLayout.PageGutter(width));
        if (Find(_vocabularySlot, "native.vocabulary.scroll.content") is { Kind: not "list" } vocabularyColumn)
            vocabularyColumn.WithPadding(SourceUiLayout.PageGutter(width));
        if (Find(_resourcesSlot, "native.resources.grid") is { } resourceGrid)
            resourceGrid.GridColumns = LearningResourcesView.GridColumns(
                _app.ResourcesPageWidth ?? width, _style.TextScale, _app.ResourcesFilterPanelShown);
        if (Find(_resourcesSlot, "native.resources.filters.panel") is { } resourcePanel)
            resourcePanel.WithFixedWidth(BrowserPage.FilterColumnWidth(
                _app.ResourcesPageWidth ?? width, _style.TextScale));
        if (Find(_vocabularySlot, "native.vocabulary.cards") is { } wordsGrid)
            wordsGrid.GridColumns = VocabularyListView.CardColumns(
                _app.VocabularyPageWidth ?? width, _style.TextScale,
                _app.VocabularyListMode, _app.VocabularyFilterPanelShown,
                VocabularyListView.IsWide(_app.VocabularyPageWidth ?? width));
        if (Find(_vocabularySlot, "native.vocabulary.filters.panel") is { } filterPanel)
            filterPanel.WithFixedWidth(VocabularyListView.FilterColumnWidth(
                _app.VocabularyPageWidth ?? width, _style.TextScale));
        if (Find(_dashboardSlot, "native.dashboard.chooseown.grid") is { } activityGrid)
            activityGrid.GridColumns = SourceUiLayout.ActivityColumns(width, _style.TextScale);
        // The open YouTube import page is not drawn again for a width (issue 430): its
        // transcript editor's height follows here, at every width, because the input font it
        // counts lines of changes above 768 points and the breakpoint below is from 768.
        if (_youTubeSlot is not null && _app.IsYouTubeImportOpen)
            YouTubeImportView.WidthChanged(_youTubeSlot, _style);
        // The Import page's type buttons and result filter choose their columns at 520 points,
        // which no redraw below marks: the open page's grids take them in place (issue 429).
        if (_importContentSlot is not null)
            Features.Import.ImportContentView.ViewportChanged(_importContentSlot, _style);
        if (crossedDesktopBreakpoint)
        {
            if (_app.IsVocabularyFilterPresented)
                _app.CancelVocabularyFilters();
            if (_app.IsResourceFilterPresented)
                _app.CancelResourceFilters();
            if (_dashboardSlot is not null)
                Replace(_dashboardSlot, _app.RenderDashboardContent(_style));
            if (_resourcesSlot is not null)
            {
                var wasSearching = _resourcesSearch?.FocusRequested == true;
                UpdateResources(replaceAll: true);
                if (wasSearching && _resourcesSearch?.IsEnabled == true)
                    _resourcesSearch.FocusRequested = true;
            }
            if (_formSlot is not null && _app.IsResourcesFormOpen)
            {
                var focusedId = FindFocusedInput(_formSlot)?.AccessibilityIdentifier;
                Replace(_formSlot, ResourceFormContent());
                _renderedFormVersion = _app.ResourceFormProjectionVersion;
                if (!string.IsNullOrEmpty(focusedId)
                    && Find(_formSlot, focusedId) is { } input)
                    input.FocusRequested = true;
            }
            if (_skillsSlot is not null && _app.IsSkillsOpen)
            {
                // Drawn again for the new width; the search field keeps its focus.
                UpdateSkillsList(replaceAll: true);
                _renderedSkillsListVersion = _app.SkillsListVersion;
            }
            if (_activityLogSlot is not null && _app.IsActivityLogOpen)
            {
                Replace(_activityLogSlot, _app.RenderActivityLog(_style));
                _renderedActivityLogVersion = _app.ActivityLogViewVersion;
            }
            if (_skillFormSlot is not null && _app.IsSkillFormOpen)
            {
                var focusedId = FindFocusedInput(_skillFormSlot)?.AccessibilityIdentifier;
                Replace(_skillFormSlot, _app.RenderSkillForm(_style));
                _renderedSkillFormVersion = _app.SkillFormVersion;
                if (!string.IsNullOrEmpty(focusedId)
                    && Find(_skillFormSlot, focusedId) is { } input)
                    input.FocusRequested = true;
            }
            if (_vocabularySlot is not null && _app.IsVocabularyOpen)
                UpdateVocabularyList(replaceAll: true);
            if (_vocabularyWordSlot is not null && _app.IsVocabularyWordOpen)
                UpdateVocabularyWord();
            // A failed video's row has two lines under this breakpoint and one from it (issue
            // 308): the open channel page's rows change in place, the rest of it stays.
            if (_youTubeChannelContent is not null && _app.IsYouTubeChannelOpen)
                _app.YouTubeChannelViewportChanged(_youTubeChannelContent, _style);
            // Every import history row has another shape on the other side of this breakpoint
            // (the channel column; Retry's second line): the open import page's rows change in
            // place too, also under an open channel page, which Back returns from (issue 352).
            if (_youTubeSlot is not null && _app.IsYouTubeImportOpen)
                _app.YouTubeImportViewportChanged(_youTubeSlot, _style);
            // Sam moves between the sheet and the side panel at this breakpoint.
            if (_updating)
                _updateRequested = true;
            else
                UpdateSam();
        }
    }

    private static SwiftView? FindFocusedInput(SwiftView root)
    {
        if (root.Kind is ("textField" or "textEditor" or "secureField")
            && root.FocusRequested)
            return root;
        foreach (var child in root.Children)
            if (FindFocusedInput(child) is { } focused)
                return focused;
        return null;
    }

    private static SwiftView? Find(SwiftView? root, string identifier)
    {
        if (root is null)
            return null;
        if (root.AccessibilityIdentifier == identifier)
            return root;
        foreach (var child in root.Children)
            if (Find(child, identifier) is { } found)
                return found;
        return null;
    }

    private void DropFormReferences()
    {
        _formSlot = null;
        _fileImporter = null;
        _importSheet = null;
        _importSheetSlot = null;
        _deleteConfirmation = null;
        _conflictAlert = null;
        _conflictAcknowledged = false;
        _renderedResourceFormHidesTabBar = true;
        _renderedFormVersion = -1;
    }

    private void DropSkillFormReferences()
    {
        _skillFormSlot = null;
        _skillDeleteConfirmation = null;
        _renderedSkillFormVersion = -1;
    }

    private void DropSkillsReferences()
    {
        DropSkillFormReferences();
        _skillsSlot = null;
        _renderedSkillsListVersion = -1;
    }

    private void Install(SwiftView view, RootKind kind)
    {
        if (_root.Children.Count > 0)
        {
            var old = _root.Children[0];
            _root.RemoveAt(0);
            old.Dispose();
        }
        _root.Add(view);
        _kind = kind;
        _signInSlot = null;
        _onboardingSlot = null;
        if (kind != RootKind.Tabs)
        {
            DropSamReferences();
            _tabs = null;
            _starterOverlay = null;
            _overlayCancel = null;
            _dashboardSlot = null;
            _dashboardStack = null;
            DropResourcesReferences();
            _libraryStack = null;
            _librarySplit = null;
            _libraryRoot = null;
            _libraryListSlot = null;
            _renderedLibraryList = null;
            DropPairsReferences();
            _samTab = null;
            _renderedSamTabPersona = null;
            _samUnavailableNotice = null;
            DropSettingsReferences();
            DropActivityLogReferences();
            _selectorSlot = null;
            _selectorSearch = null;
            _selectorSheet = null;
            _quizSlot = null;
            _quizDetailsSlot = null;
            _quizSheet = null;
            _quizPhotoCover = null;
            DropFormReferences();
            DropSkillsReferences();
            DropVocabularyReferences();
        }
    }

    private static void Replace(SwiftView slot, SwiftView value)
    {
        if (slot.Children.Count != 1)
            throw new InvalidOperationException(
                "A SwiftUI scene slot must have exactly one mounted view; it has "
                + $"{slot.Children.Count} ({string.Join(", ", slot.Children.Select(child => child.Kind))}).");
        var previous = slot.Children[0];
        slot.RemoveAt(0);
        previous.Dispose();
        slot.Add(value);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        StopQuizProgress();
        _app.Changed -= Update;
        _app.ResourceFormTitleChanged -= UpdateResourceTitle;
        _root.Dispose();
    }

    private enum RootKind { None, Launch, SignIn, Onboarding, Tabs }

    /// <summary>
    /// The LaunchBackground color asset that Info.plist's UILaunchScreen names (the bridge
    /// takes hex colors only); a contract test keeps the two equal, so the handover from the
    /// system launch screen never flashes.
    /// </summary>
    internal const string LaunchBackgroundHex = "#0C0B10";

    /// <summary>
    /// The launch look (Info.plist UILaunchScreen: LaunchBackground and LaunchLogo) while a
    /// remembered session is restored, so the launch screen hands over without a Sign In
    /// frame. Laid out under the safe areas so the logo stays where the launch screen drew it.
    /// </summary>
    private static SwiftView LaunchSurface() =>
        Views.VStack(Views.AssetImage("LaunchLogo"))
            .WithFlexibleWidth(alignment: SwiftHorizontalAlignment.Center)
            .WithFlexibleHeight()
            .WithBackgroundColor(LaunchBackgroundHex)
            .WithIgnoresSafeArea()
            .WithAccessibilityIdentifier("native.launch");
}
