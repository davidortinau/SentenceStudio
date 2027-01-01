using SentenceStudio.Services;
using System.Collections.Immutable;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Coach;
using SentenceStudio.Native.iOS.Platform;

namespace SentenceStudio.Native.iOS.App;

/// <summary>The slot-check phases of Sam's tab (source ApplicationController.Library SamSlotPhase).</summary>
internal enum SamSlotPhase
{
    Idle,
    /// <summary>Reading availability; nothing shown for the first moment.</summary>
    Checking,
    /// <summary>Still reading after the delay: the checking notice with Cancel is up.</summary>
    CheckingShown,
    /// <summary>The answer notice is up (not offered, offline or not reachable).</summary>
    Answered,
}

// Source ApplicationController.Sam and ApplicationController.Library (Sam's tab slot): the shared
// NativeSamPresenter drives the conversation, the settings page and the slot check. The
// presenter's owner scoping is unchanged: an absent owner reads and writes nothing.
internal sealed partial class AppController
{
    internal const string SamTab = "native.tab.sam";

    /// <summary>A check that answers within this time shows its answer without a "checking" step.</summary>
    private static readonly TimeSpan SamSlotCheckingDelay = TimeSpan.FromMilliseconds(300);

    /// <summary>The longest the slot waits for the server's answer.</summary>
    private static readonly TimeSpan SamSlotCheckLimit = TimeSpan.FromSeconds(10);

    private NativeSamPresenter? _sam;
    private SamSlotPhase _samSlotPhase;
    private CancellationTokenSource? _samSlotCheck;
    private string _samSlotCheckingText = string.Empty;
    private string _samSlotAnswerText = string.Empty;

    internal NativeSamState SamState => _sam?.State ?? new NativeSamState();

    /// <summary>Sam's persona name in his own culture (source SamView.Persona).</summary>
    internal string SamPersona => Persona(SamState);

    internal static string Persona(NativeSamState state) =>
        NativeLocalizedText.Get("Coach_RoleCoach", new CultureInfo(state.PersonaCulture));

    /// <summary>Sam's slot shows to every signed-in owner, also while Sam is not offered (source IsSamSlotShown).</summary>
    internal bool IsSamSlotShown => HasAuthenticatedShell;

    internal bool IsSamAvailable => HasAuthenticatedShell && SamState.IsVisible;

    internal bool IsSamPresented => HasAuthenticatedShell && SamState.IsOpen;

    internal SamSlotPhase SamSlotPhase => _samSlotPhase;

    /// <summary>The answer alert is up: not offered, offline, or not reachable.</summary>
    internal bool IsSamSlotNoticePresented => _samSlotPhase == SamSlotPhase.Answered;

    /// <summary>The answer, formatted once when the check finished.</summary>
    internal string SamSlotNoticeText => _samSlotAnswerText;

    /// <summary>Starter creation on Study or in Resources (source IsStarterBusy).</summary>
    internal bool IsStarterBusy => DashboardStarterBusy || _resources?.ListState.StarterBusy == true;

    /// <summary>
    /// The busy overlay over the whole app: starter creation, or Sam's slot check once it has
    /// taken longer than a moment (source IsBlockingOverlayPresented).
    /// </summary>
    internal bool IsBlockingOverlayPresented =>
        IsStarterBusy || _samSlotPhase == SamSlotPhase.CheckingShown;

    internal string BlockingOverlayTitle => !IsStarterBusy && _samSlotPhase == SamSlotPhase.CheckingShown
        ? _samSlotCheckingText
        : Text(DashboardStarterBusy ? "Dashboard_SettingUp" : "Resources_CreatingStarter");

    /// <summary>The overlay's Cancel shows only for Sam's check (starter creation cannot be cancelled).</summary>
    internal bool IsBlockingOverlayCancellable =>
        !IsStarterBusy && _samSlotPhase == SamSlotPhase.CheckingShown;

    /// <summary>A Sam action with the app lifetime token (source SamActions).</summary>
    internal void SamDo(Func<NativeSamPresenter, CancellationToken, Task> action) =>
        RunSam(sam => action(sam, _lifetime.Token));

    /// <summary>A synchronous Sam action; the presenter publishes its own change.</summary>
    internal void SamAct(Action<NativeSamPresenter> action)
    {
        if (_disposed || EnsureSam() is not { } sam)
            return;
        action(sam);
    }

    internal void CloseSam() => _sam?.Close();

    internal void ToggleSamSize() => _sam?.SetSize(SamState.Size == NativeSamPanelSize.Compact
        ? NativeSamPanelSize.Expanded : NativeSamPanelSize.Compact);

    internal void CopySamMessage(string messageId) =>
        RunSam(sam => CopySamMessageAsync(sam, messageId));

    internal void OpenSamSettings()
    {
        OpenSettingsPage(NativeSettingsPage.Coach);
        if (SettingsPage != NativeSettingsPage.Coach)
            return;
        RunSam(async sam =>
        {
            await sam.RefreshAvailabilityAsync(_lifetime.Token);
            await sam.LoadMemoryAsync(_lifetime.Token);
        });
    }

    /// <summary>The tab bar's Sam slot: Sam opens over the current tab, which stays selected.</summary>
    internal void OpenSamFromTab()
    {
        if (_disposed || !IsSamSlotShown)
            return;
        if (IsSamAvailable)
        {
            // His slot carries the unread count, so with something unread he opens on it.
            WantNoticesWhenSamOpens(always: false);
            OpenSamPanelFromTab();
            return;
        }
        if (_samSlotPhase is SamSlotPhase.Checking or SamSlotPhase.CheckingShown
            || EnsureSam() is not { } sam)
            return;
        var check = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        check.CancelAfter(SamSlotCheckLimit);
        _samSlotCheck = check;
        _samSlotPhase = SamSlotPhase.Checking;
        _samSlotCheckingText = SamSlotText(NativeSamAvailabilityText.Checking);
        ShowSamSlotCheckingAsync(check, check.Token).Observe(error =>
            _logger?.LogError(error, "Sam's slot could not show its checking state."));
        CheckSamForSlotAsync(sam, check, check.Token).Observe(error =>
            _logger?.LogError(error, "Sam's slot check failed."));
    }

    internal void DismissSamSlotNotice()
    {
        if (_samSlotPhase != SamSlotPhase.Answered)
            return;
        _samSlotPhase = SamSlotPhase.Idle;
        Publish();
    }

    /// <summary>Cancel on the checking overlay: the request stops and says nothing.</summary>
    internal void CancelSamSlotCheck()
    {
        if (_samSlotPhase is not (SamSlotPhase.Checking or SamSlotPhase.CheckingShown))
            return;
        ResetSamSlot();
        Publish();
    }

    /// <summary>Source SamView.EntryLabel: "Ask {coach}".</summary>
    internal string SamEntryLabel => SamSlotText("Coach_OpenNamed");

    /// <summary>Source SamActions.Open: compact below 992 pt, expanded at or above it.</summary>
    internal void OpenSamFromEntry()
    {
        if (_disposed || !IsSamAvailable || SamState.IsOpen)
            return;
        var size = _viewportWidth < 992 ? NativeSamPanelSize.Compact : NativeSamPanelSize.Expanded;
        SamDo((sam, token) => sam.OpenAsync(size, token));
    }

    private void OpenSamPanelFromTab()
    {
        if (!IsSamAvailable || SamState.IsOpen)
            return;
        // A phone always opens Sam full height (source OpenSamPanelFromTab).
        SamDo((sam, token) => sam.OpenAsync(NativeSamPanelSize.Expanded, token));
    }

    private async Task ShowSamSlotCheckingAsync(CancellationTokenSource check, CancellationToken token)
    {
        try
        {
            await Task.Delay(SamSlotCheckingDelay, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
        if (_disposed || !ReferenceEquals(check, _samSlotCheck) || _samSlotPhase != SamSlotPhase.Checking)
            return;
        _samSlotPhase = SamSlotPhase.CheckingShown;
        Publish();
    }

    /// <summary>
    /// Only this read's answer decides the text: a failed or timed-out read is "not reachable";
    /// a cancelled check (Cancel, sign-out) says nothing.
    /// </summary>
    private async Task CheckSamForSlotAsync(NativeSamPresenter sam, CancellationTokenSource check,
        CancellationToken token)
    {
        try
        {
            NativeSamAvailability answer;
            if (_services?.Provider.GetService<IConnectivityService>() is { IsInternetAvailable: false })
                answer = NativeSamAvailability.Offline;
            else
            {
                answer = NativeSamAvailability.Unreachable;
                try
                {
                    answer = await sam.RefreshAvailabilityAsync(token);
                }
                catch (OperationCanceledException) when (_disposed || !ReferenceEquals(check, _samSlotCheck))
                {
                    return;
                }
                catch (Exception ex)
                {
                    _logger?.LogWarning(ex, "Sam's slot could not read availability.");
                }
            }
            if (_disposed || !ReferenceEquals(check, _samSlotCheck))
                return;
            _logger?.LogInformation("Sam's slot read availability: {Availability}.", answer);
            if (IsSamAvailable)
            {
                _samSlotPhase = SamSlotPhase.Idle;
                WantNoticesWhenSamOpens(always: false);
                OpenSamPanelFromTab();
            }
            else
            {
                var reason = SamSlotText(NativeSamAvailabilityText.NoticeKey(answer)
                    ?? NativeSamAvailabilityText.Unreachable);
                // With notifications to show, Sam's panel opens on them alone and carries the
                // reason; with none, the answer is the alert as before.
                _samSlotPhase = SamSlotPhase.Idle;
                if (!TryOpenNoticesAlone(reason))
                {
                    _samSlotAnswerText = reason;
                    _samSlotPhase = SamSlotPhase.Answered;
                }
            }
            Publish();
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Sam's slot check failed.");
            if (!_disposed && ReferenceEquals(check, _samSlotCheck))
            {
                _samSlotAnswerText = SamSlotText(NativeSamAvailabilityText.Unreachable);
                _samSlotPhase = SamSlotPhase.Answered;
                Publish();
            }
        }
        finally
        {
            if (ReferenceEquals(check, _samSlotCheck))
                _samSlotCheck = null;
            check.Dispose();
        }
    }

    private string SamSlotText(string key) =>
        string.Format(CultureInfo.CurrentCulture, Text(key), SamPersona);

    private void ResetSamSlot()
    {
        var check = _samSlotCheck;
        _samSlotCheck = null;
        check?.Cancel();
        _samSlotPhase = SamSlotPhase.Idle;
    }

    private async Task CopySamMessageAsync(NativeSamPresenter sam, string messageId)
    {
        if (sam.CopyTextFor(messageId) is not { } text)
            return;
        try
        {
            await NativeClipboard.SetTextAsync(text);
            sam.ReportCopyResult(messageId, copied: true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger?.LogWarning(ex, "Sam message could not be copied.");
            sam.ReportCopyResult(messageId, copied: false);
        }
    }

    private NativeSamPresenter? EnsureSam()
    {
        if (_sam is not null || _services is null || _disposed)
            return _sam;
        _sam = _services.Provider.GetRequiredService<NativeSamPresenter>();
        _sam.ScreenContext = SamScreenContext;
        _sam.Changed += Publish;
        _sam.PlanChanged += OnSamPlanChanged;
        _sam.VocabularyReviewRequested += OnSamVocabularyReview;
        _sam.WordRequested += OnSamWordRequested;
        _sam.ActivityRequested += OnSamActivityRequested;
        // An activity opens by itself only from the Study tab with nothing else open.
        _sam.CanAutoOpenActivity = () => SelectedTab == StudyTab && !IsActivityOpen && !IsQuizOpen;
        return _sam;
    }

    private CoachClientScreenContext SamScreenContext()
    {
        var tab = SelectedTab switch
        {
            LibraryTab => NativeSamScreenContext.LibraryTab,
            SettingsTab => NativeSamScreenContext.SettingsTab,
            _ => NativeSamScreenContext.StudyTab,
        };
        var screen = SelectedTab == StudyTab && IsActivityOpen ? "activity"
            : SelectedTab == StudyTab && IsQuizOpen ? "vocabulary-quiz"
            : tab;
        object? source = screen switch
        {
            "vocabulary-quiz" => _quiz,
            NativeSamScreenContext.StudyTab => _dashboard,
            _ => null,
        };
        var theme = Appearance.Selection.Mode switch
        {
            SentenceStudio.Contracts.Theme.ThemeMode.Light => "light",
            SentenceStudio.Contracts.Theme.ThemeMode.Dark => "dark",
            _ => "system",
        };
        return NativeSamScreenContext.Build(
            "ios",
            screen,
            typeof(AppController).Assembly,
            "iOS",
            null,
            theme,
#if DEBUG
            debugBuild: true,
#else
            debugBuild: false,
#endif
            [
                ("tab", SelectedTab),
                ("samPanel", SamState.Size.ToString()),
            ],
            NativeSamScreen.Describe(source));
    }

    private void RunSam(Func<NativeSamPresenter, Task> action) =>
        RunSamAsync(action).Observe(ex => _logger?.LogError(ex, "Next Sam action failed after its work."));

    private async Task RunSamAsync(Func<NativeSamPresenter, Task> action)
    {
        if (_disposed || EnsureSam() is not { } sam)
            return;
        try
        {
            await action(sam);
        }
        catch (OperationCanceledException) when (_disposed)
        {
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Next Sam action failed.");
        }
        Publish();
    }

    private void OnSamPlanChanged()
    {
        if (_dashboard is null || _disposed)
            return;
        RefreshDashboardForSamAsync(_dashboard).Observe(ex =>
            _logger?.LogWarning(ex, "Dashboard refresh after a Sam plan change failed."));
    }

    private async Task RefreshDashboardForSamAsync(NativeDashboardPresenter dashboard)
    {
        try
        {
            Dashboard = await dashboard.RefreshAsync(_lifetime.Token);
        }
        catch (OperationCanceledException) when (_disposed)
        {
            return;
        }
        Publish();
    }

    private void OnSamVocabularyReview(string owner, string resourceId)
    {
        if (IsQuizOpen || IsActivityOpen || IsStudyPairsOpen || ActivityLog is not null || _services is null)
        {
            _sam?.ReportVocabularyReviewBlockedByScreen();
            return;
        }
        Run(async () =>
        {
            var outcome = await _services.Provider.GetRequiredService<INativeSyncReadiness>()
                .SynchronizeAsync(owner, _lifetime.Token);
            var launch = outcome == NativeSyncOutcome.Confirmed
                ? await _services.Provider.GetRequiredService<NativeQuizLaunchService>()
                    .CreateChooseOwnAsync(owner, [resourceId], skillId: null, cancellationToken: _lifetime.Token)
                : null;
            if (launch is null)
            {
                _logger?.LogWarning("Sam vocabulary set {Resource} is not launchable yet ({Outcome}).",
                    resourceId, outcome);
                _sam?.ReportVocabularyReviewNotReady();
                return;
            }
            _sam?.Close();
            // Source ApplicationController.Sam.cs:389/421/436.
            CloseResourceOpenedFromStudy();
            SelectedTab = StudyTab;
            await StartQuizAsync(launch);
        });
    }

    private void OnSamActivityRequested(string owner, CoachActivityLaunchDto launch)
    {
        if (IsQuizOpen || IsActivityOpen || IsStudyPairsOpen || ActivityLog is not null || _services is null
            || CoachActivityRoutes.Route(launch.Activity) is not { } route)
        {
            _sam?.ReportActivityBlockedByScreen();
            return;
        }
        Run(async () =>
        {
            var resources = launch.ResourceIds.ToImmutableArray();
            if (launch.Activity == CoachActivityKind.VocabularyQuiz)
            {
                var quiz = await _services.Provider.GetRequiredService<NativeQuizLaunchService>()
                    .CreateChooseOwnAsync(owner, resources, launch.SkillId, cancellationToken: _lifetime.Token);
                if (quiz is null)
                {
                    _sam?.ReportActivityNotOpened();
                    return;
                }
                _sam?.Close();
                // Source ApplicationController.Sam.cs:389/421/436.
                CloseResourceOpenedFromStudy();
                SelectedTab = StudyTab;
                await StartQuizAsync(quiz);
                return;
            }
            if (ActivityResources.Asks(route))
            {
                _sam?.Close();
                CloseResourceOpenedFromStudy();
                SelectedTab = StudyTab;
                await ChooseResourceAsync(route, resources, launch.SkillId);
                return;
            }
            var selection = new NativeQuizLaunch(owner, DateOnly.FromDateTime(DateTime.Today), string.Empty,
                resources, launch.SkillId, []);
            var activity = await _services.Provider.GetRequiredService<NativeActivityLaunchService>()
                .FromChooseOwnAsync(selection, route, _lifetime.Token);
            // A route Next does not draw cannot open from Sam either.
            if (activity is null || !ActivityPages.SupportsRoute(activity.Route))
            {
                _sam?.ReportActivityNotOpened();
                return;
            }
            _sam?.Close();
            // Source ApplicationController.Sam.cs:389/421/436.
            CloseResourceOpenedFromStudy();
            SelectedTab = StudyTab;
            StartActivity(activity with { ScenarioId = launch.ScenarioId, Language = launch.Language });
        });
    }

    /// <summary>
    /// A word row in one of Sam's lists: Sam closes and the Library opens that word's editor.
    /// Sam stays open, with a notice, until the editor has actually opened. A quiz or activity on
    /// the Study tab keeps its page while the Library tab is selected (each tab has its own stack),
    /// so the learner finds it as they left it.
    /// </summary>
    private void OnSamWordRequested(string owner, string wordId)
    {
        if (IsStudyPairsOpen || _services is null || LibraryOwner() is not { } libraryOwner
            || libraryOwner != owner || (IsLibraryPageOpen && Vocabulary is null) || NewWord is not null)
        {
            // Another Library page sits over the vocabulary browser, so the editor would not show.
            _sam?.ReportWordOpenBlockedByScreen();
            return;
        }
        var vocabulary = _vocabulary ??= CreateVocabularyBrowser();
        RunVocabulary(async () =>
        {
            bool listed;
            if (vocabulary.IsOpen)
            {
                // Read again: the word may be newer than the list on screen.
                await vocabulary.ReloadAsync();
                listed = true;
            }
            else
                listed = await vocabulary.OpenAsync(owner);
            if (!listed || !await vocabulary.OpenWordAsync(wordId))
            {
                _logger?.LogWarning("A word Sam listed could not open in the vocabulary editor.");
                _sam?.ReportListedWordNotOpened();
                return;
            }
            _sam?.Close();
            SelectedTab = LibraryTab;
        });
    }

    /// <summary>Sign-out: Sam forgets the account and the slot check stops.</summary>
    private void ClearSamForAccountBoundary()
    {
        _sam?.ClearForAccountBoundary();
        ResetSamSlot();
        ResetNoticesForAccountBoundary();
        ResetSettingsSyncForAccountBoundary();
    }

    private void ReleaseSam()
    {
        ResetSamSlot();
        if (_sam is not { } sam)
            return;
        _sam = null;
        sam.Changed -= Publish;
        sam.PlanChanged -= OnSamPlanChanged;
        sam.VocabularyReviewRequested -= OnSamVocabularyReview;
        sam.WordRequested -= OnSamWordRequested;
        sam.ActivityRequested -= OnSamActivityRequested;
        sam.CanAutoOpenActivity = null;
        sam.ScreenContext = null;
    }
}
