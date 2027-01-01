using SentenceStudio.Services;
using System.Collections.Immutable;
using SentenceStudio.Contracts.Coach;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Native;
using SentenceStudio.Native.Features.Settings;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Binds the shared <see cref="NativeSamPresenter"/> to the Compose shell. Sam
/// runs its own commands (not the shell's single-action gate) so a running
/// turn never blocks the Dashboard, and the presenter, not this head, decides
/// owner, offline, availability and every write.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private NativeSamPresenter? _sam;

    private NativeSamState SamState => _sam?.State ?? new NativeSamState();

    private AndroidSamEntryPlacement SamEntryPlacement =>
        AndroidSamProjection.EntryPlacement(Destination, _preview, ShowsBottomTabs, SamState) is var placement
        && placement != AndroidSamEntryPlacement.None && HasDashboardOwner(Auth.UserId)
            ? placement : AndroidSamEntryPlacement.None;

    private bool IsSamEntryVisible => SamEntryPlacement != AndroidSamEntryPlacement.None;

    private bool IsSamPresented =>
        AndroidSamProjection.IsPresented(Destination, _preview, SamState)
        && HasDashboardOwner(Auth.UserId);

    private int WindowWidthDp => activity.Resources?.Configuration?.ScreenWidthDp ?? 0;

    private int WindowHeightDp => activity.Resources?.Configuration?.ScreenHeightDp ?? 0;

    /// <summary>The activity's font scale: the system size times the app's text size (AndroidFontScale).</summary>
    private float WindowFontScale => activity.Resources?.Configuration?.FontScale is > 0f and var scale
        ? scale : 1f;

    private NativeSamPresenter? EnsureSam()
    {
        if (_sam is not null || _scope is null || _preview || _disposed)
            return _sam;
        _sam = _scope.ServiceProvider.GetRequiredService<NativeSamPresenter>();
        _sam.ScreenContext = SamScreenContext;
        _sam.Changed += OnSamChanged;
        _sam.PlanChanged += OnSamPlanChanged;
        _sam.VocabularyReviewRequested += OnSamVocabularyReview;
        _sam.WordRequested += OnSamWordRequested;
        _sam.ActivityRequested += OnSamActivityRequested;
        // Opens by itself only from Study with nothing else open, and never under TalkBack.
        _sam.CanAutoOpenActivity = () => !_screenReaderRunning
            && Destination is NativeDestination.Dashboard or NativeDestination.TodaysPlan
            && !IsMoreScreenOpen && !IsResourceFormOpen;
        return _sam;
    }

    /// <summary>
    /// What the shell is showing, for a bug report filed through Sam and for Sam's
    /// get_current_screen: the most specific open screen, shared screen names with iOS, the shell
    /// state behind it, and what that screen shows (<see cref="NativeSamScreen"/>), all private.
    /// </summary>
    private SentenceStudio.Contracts.Coach.CoachClientScreenContext SamScreenContext()
    {
        var screen = MorePage switch
        {
            MoreScreen.Vocabulary => _vocabulary?.IsFormOpen == true ? "vocabulary.word-form" : "vocabulary.list",
            MoreScreen.Skills => _skills?.IsFormOpen == true ? "skills.form" : "skills.list",
            MoreScreen.ActivityLog => "activity-log",
            MoreScreen.ImportContent => IsImportWordOpen ? "import.word-form" : "import.content",
            MoreScreen.YouTubeImport => IsYouTubeChannelOpen ? "youtube.channel" : "youtube.import",
            _ when IsResourceFormOpen => "resources.form",
            _ when Destination == NativeDestination.Dashboard && _tab == ShellTab.Settings
                && _settingsPage == NativeSettingsPage.Profile => "profile",
            _ => NativeSamScreenContext.ForDestination(Destination, _tab switch
            {
                ShellTab.Library => NativeSamScreenContext.LibraryTab,
                ShellTab.Settings => NativeSamScreenContext.SettingsTab,
                _ => NativeSamScreenContext.StudyTab
            })
        };

        var night = activity.Resources?.Configuration?.UiMode & global::Android.Content.Res.UiMode.NightMask;
        return NativeSamScreenContext.Build(
            "android",
            screen,
            typeof(AndroidSliceShell).Assembly,
            "Android " + global::Android.OS.Build.VERSION.Release,
            global::Android.OS.Build.Model,
            night == global::Android.Content.Res.UiMode.NightYes ? "dark" : "light",
#if DEBUG
            debugBuild: true,
#else
            debugBuild: false,
#endif
            [
                ("destination", Destination.ToString()),
                ("tab", _tab.ToString()),
                ("morePage", MorePage.ToString()),
                ("activityRoute", _activityRoute),
                ("samPanel", _sam?.State.Size.ToString()),
            ],
            SamScreenSnapshot(screen));
    }

    /// <summary>
    /// What <paramref name="screen"/> shows, from the presenter behind it. Chosen from the screen
    /// name itself, so the description is always of the screen named; the same description iOS
    /// sends for the same screen.
    /// </summary>
    private NativeSamScreenSnapshot SamScreenSnapshot(string screen)
    {
        object? source = screen switch
        {
            "vocabulary.word-form" => _vocabulary,
            "skills.form" => _skills,
            "resources.form" or "resources.detail" => _resources?.Presenter,
            "activity" => ActivityPresenter(),
            "vocabulary-quiz" or "quiz-summary" => _quiz,
            NativeSamScreenContext.StudyTab => _dashboard,
            _ => null
        };
        var shown = NativeSamScreen.Describe(source);
        return screen == "activity" && _activityLaunch is { } launch
            ? NativeSamScreen.WithLaunch(shown, launch, null)
            : shown;
    }

    private object? ActivityPresenter() => _activityRoute switch
    {
        NativeActivityCatalog.VocabularyMatching => _matching,
        NativeActivityCatalog.Cloze => _cloze,
        NativeActivityCatalog.Translation => _translation,
        NativeActivityCatalog.NumberDrill => _numberDrill,
        NativeActivityCatalog.Writing => _writing,
        NativeActivityCatalog.Reading => _reading,
        NativeActivityCatalog.Shadowing => _shadowing,
        NativeActivityCatalog.HowDoYouSay => _howDoYouSay,
        NativeActivityCatalog.WordAssociation => _wordAssociation,
        NativeActivityCatalog.Conversation => _conversation,
        NativeActivityCatalog.Diary => _diary,
        NativeActivityCatalog.VideoWatching => _videoWatching,
        NativeActivityCatalog.FlashcardPreview => _flashcards,
        NativeActivityCatalog.Scene => _scene,
        NativeActivityCatalog.MinimalPairs => _minimalPairs,
        NativeActivityCatalog.DailyReview or NativeActivityCatalog.Conjugation => _dailyReview,
        _ => null
    };

    private void RefreshSamAvailability()
    {
        if (_preview || !HasDashboardOwner(Auth.UserId))
            return;
        RunSam(sam => sam.RefreshAvailabilityAsync(_lifetime.Token));
    }

    /// <summary>Sign-out or owner change: nothing of the previous owner's Sam survives.</summary>
    private void ClearSamForAccountBoundary()
    {
        ResetSettingsSyncForAccountBoundary();
        _samPlanRefreshPending = false;
        _samListOwner = null;
        _samLastKey = null;
        _samLastConversation = null;
        // Unsynced keystrokes must never reach the next owner's presenter.
        _samDraftSynced = string.Empty;
        _samDraft.Value = AndroidX.Compose.ComposeExtensions.NewTextFieldValue(string.Empty);
        _samRenameEdit.Seed(null, string.Empty);
        _samCandidateEdit.Seed(null, string.Empty);
        _samMemoryEdit.Seed(null, string.Empty);
        _samConversationMenu = null;
        ResetSamSlot();
        ResetNoticesForAccountBoundary();
        _sam?.ClearForAccountBoundary();
    }

    /// <summary>The scope that owns the presenter is going away (preview switch or dispose).</summary>
    private void DetachSam()
    {
        if (_sam is not { } sam)
            return;
        _sam = null;
        sam.ClearForAccountBoundary();
        sam.Changed -= OnSamChanged;
        sam.PlanChanged -= OnSamPlanChanged;
        sam.VocabularyReviewRequested -= OnSamVocabularyReview;
        sam.WordRequested -= OnSamWordRequested;
        sam.ActivityRequested -= OnSamActivityRequested;
    }

    // Draft edits re-render synchronously on the UI thread so Compose keeps the
    // composer's selection and IME (Korean) composition in step with the draft.
    private void OnSamChanged()
    {
        if (global::Android.OS.Looper.MyLooper() == global::Android.OS.Looper.MainLooper)
        {
            if (_disposed)
                return;
            SyncSamDraftFromPresenter();
            SeedSamEdits();
            // A draft-only change is not structural (same Version): the composer
            // scope already shows it, so the whole shell does not re-render per key.
            if (SamState.Version == _samPublishedVersion)
                return;
            _samPublishedVersion = SamState.Version;
            ApplyPublishedState();
        }
        else
            Publish(() =>
            {
                SyncSamDraftFromPresenter();
                SeedSamEdits();
                _samPublishedVersion = SamState.Version;
            });
    }

    private long _samPublishedVersion = -1;

    /// <summary>
    /// The presenter changed the draft itself (cleared on send, or reset at an
    /// account boundary): the composer field follows. Typed edits never loop
    /// back because they are recorded as synced before they reach the presenter.
    /// </summary>
    private void SyncSamDraftFromPresenter()
    {
        var draft = SamState.Draft;
        if (string.Equals(draft, _samDraftSynced, StringComparison.Ordinal))
            return;
        _samDraftSynced = draft;
        if (!string.Equals(_samDraft.Value.Text, draft, StringComparison.Ordinal))
            _samDraft.Value = AndroidX.Compose.ComposeExtensions.NewTextFieldValue(draft);
    }

    private void RunSam(Func<NativeSamPresenter, Task> action) =>
        RunSamAsync(action).Observe(ex => global::Android.Util.Log.Error("SentenceStudio.Native",
            $"Android Sam action failed after its work ({ex.GetType().Name})."));

    private async Task RunSamAsync(Func<NativeSamPresenter, Task> action)
    {
        if (_disposed || EnsureSam() is not { } sam)
            return;
        try
        {
            await action(sam);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Error("SentenceStudio.Native",
                $"Android Sam action failed ({ex.GetType().Name}).");
        }
        Publish(() => { });
    }

    /// <summary>The header entry on a screen without the tab bar.</summary>
    private void OpenSam()
    {
        if (!IsSamEntryVisible)
            return;
        OpenSamPanel();
    }

    /// <summary>The same Sam panel for the header entry and the tab slot.</summary>
    private void OpenSamPanel() =>
        RunSam(sam => sam.OpenAsync(AndroidSamProjection.DefaultSize(WindowWidthDp), _lifetime.Token));

    private void CloseSam() => _sam?.Close();

    private void ToggleSamSize() => _sam?.SetSize(SamState.Size == NativeSamPanelSize.Compact
        ? NativeSamPanelSize.Expanded : NativeSamPanelSize.Compact);

    private void ToggleSamConversations() => RunSam(sam => sam.ToggleConversationsAsync(_lifetime.Token));

    private void NewSamConversation() => RunSam(sam => sam.NewConversationAsync(_lifetime.Token));

    private void OpenSamConversation(string id) => RunSam(sam => sam.OpenConversationAsync(id, _lifetime.Token));

    private void SendSam()
    {
        // Push the field's latest text first: the composer syncs the draft after
        // composition, so a keystroke and Send in one frame would send stale text.
        var typed = _samDraft.Value.Text ?? string.Empty;
        if (!string.Equals(typed, _samDraftSynced, StringComparison.Ordinal))
        {
            _samDraftSynced = typed;
            _sam?.SetDraft(typed);
        }
        if (SamState.CanSend)
            RunSam(sam => sam.SendAsync(_lifetime.Token));
    }

    private void RetrySam() => RunSam(sam => sam.RetryAsync(_lifetime.Token));

    private void StopSam() => RunSam(sam => sam.StopAsync(_lifetime.Token));

    private void DismissSamNotice() => _sam?.DismissNotice();

    private void ReloadSamPlan() => RunSam(sam => sam.ReloadPlanAsync(_lifetime.Token));

    private void AcceptSamSuggestion() => RunSam(sam => sam.AcceptSuggestionAsync(_lifetime.Token));

    private void RejectSamSuggestion() => RunSam(sam => sam.RejectSuggestionAsync(_lifetime.Token));

    private void UndoSam() => RunSam(sam => sam.UndoAsync(_lifetime.Token));

    private void SendSamStarter(NativeSamStarter starter, string text) =>
        RunSam(sam => sam.SendStarterAsync(starter, text, _lifetime.Token));

    private void ToggleSamEvidence(string entryId) => _sam?.ToggleEvidence(entryId);

    private void ApproveSamSet() => RunSam(sam => sam.ApproveVocabularySetAsync(_lifetime.Token));

    private void DeclineSamSet() => RunSam(sam => sam.DeclineVocabularySetAsync(_lifetime.Token));

    private void StartSamReview() => _sam?.StartVocabularyReview();

    // ------------------------------------------------ proposed changes (source SamWriteCard)

    private void RunSamWrite(AndroidSamWriteAction action, string operationId)
    {
        switch (action)
        {
            case AndroidSamWriteAction.Accept:
                RunSam(sam => sam.AcceptWriteAsync(operationId, _lifetime.Token));
                break;
            case AndroidSamWriteAction.Review:
                RunSam(sam => sam.BeginWriteConfirmationAsync(operationId, _lifetime.Token));
                break;
            case AndroidSamWriteAction.Confirm:
                // The one-use value stays inside the presenter; this head never sees it.
                RunSam(sam => sam.ConfirmWriteAsync(_lifetime.Token));
                break;
            case AndroidSamWriteAction.CancelConfirm:
                _sam?.CancelWriteConfirmation();
                break;
            case AndroidSamWriteAction.Decline:
                RunSam(sam => sam.DeclineWriteAsync(operationId, _lifetime.Token));
                break;
            case AndroidSamWriteAction.Undo:
                RunSam(sam => sam.UndoWriteAsync(operationId, _lifetime.Token));
                break;
            case AndroidSamWriteAction.Refresh:
                RunSam(sam => sam.RefreshWriteAsync(operationId, _lifetime.Token));
                break;
        }
    }

    // ------------------------------------------------ Copy and report (CoachCopyButton, CoachReportControl)

    /// <summary>Copy uses the Essentials clipboard (non-UI service); the control states the outcome.</summary>
    private void CopySamMessage(string messageId) => RunSam(async sam =>
    {
        if (sam.CopyTextFor(messageId) is not { } text)
            return;
        var owner = Auth.UserId;
        bool copied;
        try
        {
            await AndroidSamClipboard.SetTextAsync(text);
            copied = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Never the message text: only the failure type.
            global::Android.Util.Log.Warn("SentenceStudio.Native",
                $"Sam message could not be copied ({ex.GetType().Name}).");
            copied = false;
        }
        // The owner changed while the clipboard call was in flight: the result belongs to a
        // previous account's message and must not surface in this one (fail closed).
        if (!AndroidSamCards.ShouldApplyCopyResult(owner, Auth.UserId) || !ReferenceEquals(sam, _sam))
            return;
        sam.ReportCopyResult(messageId, copied);
    });

    private void OpenSamReport(string messageId) => _sam?.OpenReport(messageId);

    private void SelectSamReportReason(SentenceStudio.Contracts.Coach.CoachResponseReportReason reason) =>
        _sam?.SelectReportReason(reason);

    private void SubmitSamReport() => RunSam(sam => sam.SubmitReportAsync(_lifetime.Token));

    private void CancelSamReport() => _sam?.CancelReport();

    // ------------------------------------------------ memory candidate (CoachMemoryCandidateCard)

    private void SaveSamMemoryCandidate() => RunSam(sam => sam.SaveMemoryCandidateAsync(_lifetime.Token));

    private void BeginSamMemoryCandidateEdit() => _sam?.BeginMemoryCandidateEdit();

    private void SaveEditedSamMemoryCandidate()
    {
        PushSamEdit(_samCandidateEdit, text => _sam?.SetMemoryCandidateEdit(text));
        RunSam(sam => sam.SaveEditedMemoryCandidateAsync(_lifetime.Token));
    }

    private void CancelSamMemoryCandidateEdit() => _sam?.CancelMemoryCandidateEdit();

    private void DeclineSamMemoryCandidate() => RunSam(sam => sam.DeclineMemoryCandidateAsync(_lifetime.Token));

    // ------------------------------------------------ conversation shelf (CoachConversationList)

    private void BeginSamConversationDialog(NativeSamConversationDialogKind kind, string conversationId)
    {
        _samConversationMenu = null;
        _sam?.BeginConversationDialog(kind, conversationId);
    }

    private void ConfirmSamConversationDialog()
    {
        PushSamEdit(_samRenameEdit, text => _sam?.SetRenameText(text));
        RunSam(sam => sam.ConfirmConversationDialogAsync(_lifetime.Token));
    }

    private void CancelSamConversationDialog() => _sam?.CancelConversationDialog();

    private void ReopenSamConversation(string conversationId)
    {
        _samConversationMenu = null;
        RunSam(sam => sam.ReopenConversationAsync(conversationId, _lifetime.Token));
    }

    private void ToggleSamConversationMenu(string? conversationId) =>
        Publish(() => _samConversationMenu = conversationId);

    // ------------------------------------------------ Settings: Learning Coach + What Sam remembers

    /// <summary>Opening Settings reads availability and what Sam remembers for the current owner.</summary>
    private void OpenSamSettings()
    {
        if (_preview || !HasDashboardOwner(Auth.UserId))
            return;
        RunSam(async sam =>
        {
            await sam.RefreshAvailabilityAsync(_lifetime.Token);
            await sam.LoadMemoryAsync(_lifetime.Token);
        });
    }

    private void AskDeleteSamHistory() => EnsureSam()?.AskDeleteHistory();

    private void CancelDeleteSamHistory() => _sam?.CancelDeleteHistory();

    private void ConfirmDeleteSamHistory() => RunSam(sam => sam.ConfirmDeleteHistoryAsync(_lifetime.Token));

    private void SelectSamMemoryTab(NativeSamMemoryTab tab) => _sam?.SelectMemoryTab(tab);

    private void ApproveSamMemory(string id) => RunSam(sam => sam.ApproveMemoryAsync(id, _lifetime.Token));

    private void RejectSamMemory(string id) => RunSam(sam => sam.RejectMemoryAsync(id, _lifetime.Token));

    private void ForgetSamMemory(string id) => RunSam(sam => sam.ForgetMemoryAsync(id, _lifetime.Token));

    private void BeginSamMemoryEdit(string id) => _sam?.BeginMemoryEdit(id);

    private void SaveSamMemoryEdit()
    {
        PushSamEdit(_samMemoryEdit, text => _sam?.SetMemoryEditText(text));
        RunSam(sam => sam.SaveMemoryEditAsync(_lifetime.Token));
    }

    private void CancelSamMemoryEdit() => _sam?.CancelMemoryEdit();

    private void AskForgetAllSamMemories() => _sam?.AskForgetAllMemories();

    private void CancelForgetAllSamMemories() => _sam?.CancelForgetAllMemories();

    private void ConfirmForgetAllSamMemories() => RunSam(sam => sam.ForgetAllMemoriesAsync(_lifetime.Token));

    // ------------------------------------------------ edit fields

    /// <summary>
    /// A Sam text field owns its TextFieldValue (selection, Korean IME composition);
    /// the presenter's text follows each committed edit. Seeding happens only when
    /// the edit target changes, so a structural re-render never overwrites typing.
    /// </summary>
    private sealed class SamTextEdit
    {
        internal readonly AndroidX.Compose.MutableState<AndroidX.Compose.UI.Text.Input.TextFieldValue> Value =
            new(AndroidX.Compose.ComposeExtensions.NewTextFieldValue(string.Empty));
        internal string? Key;
        internal string Synced = string.Empty;

        internal void Seed(string? key, string text)
        {
            if (string.Equals(key, Key, StringComparison.Ordinal))
                return;
            Key = key;
            Synced = text;
            Value.Value = AndroidX.Compose.ComposeExtensions.NewTextFieldValue(text);
        }
    }

    private readonly SamTextEdit _samRenameEdit = new();
    private readonly SamTextEdit _samCandidateEdit = new();
    private readonly SamTextEdit _samMemoryEdit = new();
    private string? _samConversationMenu;

    private void SeedSamEdits()
    {
        var state = SamState;
        var rename = AndroidSamCards.RenameSeed(state);
        _samRenameEdit.Seed(rename.Key, rename.Text);
        var candidate = AndroidSamCards.CandidateSeed(state);
        _samCandidateEdit.Seed(candidate.Key, candidate.Text);
        var memory = AndroidSamCards.MemorySeed(state);
        _samMemoryEdit.Seed(memory.Key, memory.Text);
    }

    /// <summary>Pushes the field's latest text before a save, as Send does for the composer.</summary>
    private static void PushSamEdit(SamTextEdit edit, Action<string> push)
    {
        var typed = edit.Value.Value.Text ?? string.Empty;
        if (edit.Key is null || string.Equals(typed, edit.Synced, StringComparison.Ordinal))
            return;
        edit.Synced = typed;
        push(typed);
    }

    /// <summary>A server-side plan revision must reach the device's Today's Plan (sync, then reload).</summary>
    private void OnSamPlanChanged()
    {
        if (_dashboard is null || !HasDashboardOwner(Auth.UserId))
            return;
        // Sam is open over another screen: refresh when the learner is back on the Dashboard.
        if (Destination is not (NativeDestination.Dashboard or NativeDestination.TodaysPlan))
        {
            _samPlanRefreshPending = true;
            return;
        }
        _samPlanRefreshPending = false;
        Execute(async cancellationToken => await _dashboard.RefreshAsync(cancellationToken));
    }

    private bool _samPlanRefreshPending;

    /// <summary>Runs a plan refresh that Sam asked for while another screen was open.</summary>
    private void RunPendingSamPlanRefresh()
    {
        if (_samPlanRefreshPending && !_disposed
            && Destination is NativeDestination.Dashboard or NativeDestination.TodaysPlan)
            OnSamPlanChanged();
    }

    /// <summary>
    /// Start Vocab Review on a Sam-approved set: the set was created on the
    /// server, so it must sync to this device before the native quiz validates
    /// it against the owner's local resources.
    /// </summary>
    private void OnSamVocabularyReview(string owner, string resourceId)
    {
        // The quiz replaces the current screen: an activity, a running quiz, a More
        // screen (Skills, Vocabulary, Activity Log), Profile with unsaved edits
        // or an open resource form must close first, as on iOS.
        if (AndroidSamProjection.ReviewBlockedByScreen(Destination,
                IsMoreScreenOpen || IsResourceFormOpen || IsNewWordShown || IsLevelsShown || _profile?.HasUnsavedChanges == true))
        {
            _sam?.ReportVocabularyReviewBlockedByScreen();
            return;
        }
        StartSamVocabularyReview(owner, resourceId);
    }

    /// <summary>
    /// A word row in one of Sam's lists: Sam closes and the Vocabulary page opens on that word's
    /// editor, as on iOS. Over a running quiz or activity the page opens above it and Back returns
    /// to the same question (issue 755). Not over another open page.
    /// </summary>
    private void OnSamWordRequested(string owner, string wordId)
    {
        if (!(Destination is NativeDestination.Dashboard or NativeDestination.TodaysPlan || IsRunOpen)
            || _photoDialog is not null || IsMoreScreenOpen || IsResourceFormOpen || IsNewWordShown || IsLevelsShown || Busy.Value || !HasDashboardOwner(owner))
        {
            _sam?.ReportWordOpenBlockedByScreen();
            return;
        }
        OpenMoreScreen(MoreScreen.Vocabulary, openWordId: wordId);
    }

    /// <summary>
    /// The activity Sam prepared opens, as its Choose My Own tile would, with the resources, skill,
    /// scenario and language the server checked (as on iOS).
    /// </summary>
    private void OnSamActivityRequested(string owner, CoachActivityLaunchDto launch)
    {
        if (Destination is not (NativeDestination.Dashboard or NativeDestination.TodaysPlan)
            || IsMoreScreenOpen || IsResourceFormOpen || IsNewWordShown || IsLevelsShown || !HasDashboardOwner(owner)
            || CoachActivityRoutes.Route(launch.Activity) is not { } route)
        {
            _sam?.ReportActivityBlockedByScreen();
            return;
        }
        if (!ActivityResources.Asks(route))
        {
            OpenSamActivity(owner, launch, route);
            return;
        }
        // The picker, and why it could not open, are on Study.
        Publish(() =>
        {
            if (_tab != ShellTab.Study && !SelectTabNow(ShellTab.Study))
                _sam?.ReportActivityBlockedByScreen();
            else
                OpenSamActivity(owner, launch, route);
        });
    }

    private void OpenSamActivity(string owner, CoachActivityLaunchDto launch, string route) =>
        Execute(async cancellationToken =>
        {
            if (_scope is null)
                return;
            var provider = _scope.ServiceProvider;
            var resources = launch.ResourceIds.ToImmutableArray();
            if (launch.Activity == CoachActivityKind.VocabularyQuiz)
            {
                var quiz = await provider.GetRequiredService<NativeQuizLaunchService>()
                    .CreateChooseOwnAsync(owner, resources, launch.SkillId, cancellationToken: cancellationToken);
                if (quiz is null)
                {
                    _sam?.ReportActivityNotOpened();
                    return;
                }
                Post(() => _sam?.Close());
                await StartQuizAsync(quiz, cancellationToken);
                return;
            }
            if (ActivityResources.Asks(route))
            {
                Post(() => _sam?.Close());
                await ChooseResourceAsync(route, resources, launch.SkillId, cancellationToken);
                return;
            }
            var selection = new NativeQuizLaunch(owner, DateOnly.FromDateTime(DateTime.Today), string.Empty,
                resources, launch.SkillId, []);
            var activity = await provider.GetRequiredService<NativeActivityLaunchService>()
                .FromChooseOwnAsync(selection, route, cancellationToken);
            if (activity is null)
            {
                _sam?.ReportActivityNotOpened();
                return;
            }
            Post(() => _sam?.Close());
            await StartActivityAsync(activity with { ScenarioId = launch.ScenarioId, Language = launch.Language },
                cancellationToken);
        });

    private void StartSamVocabularyReview(string owner, string resourceId) => Execute(async cancellationToken =>
    {
        if (_scope is null || !HasDashboardOwner(owner) || Auth.UserId != owner
            || Destination is not (NativeDestination.Dashboard or NativeDestination.TodaysPlan
                or NativeDestination.Resources))
            return;
        var provider = _scope.ServiceProvider;
        var outcome = await provider.GetRequiredService<INativeSyncReadiness>()
            .SynchronizeAsync(owner, cancellationToken);
        var launch = outcome == NativeSyncOutcome.Confirmed && HasDashboardOwner(owner)
            ? await provider.GetRequiredService<NativeQuizLaunchService>()
                .CreateChooseOwnAsync(owner, [resourceId], skillId: null,
                    cancellationToken: cancellationToken)
            : null;
        if (launch is null)
        {
            global::Android.Util.Log.Warn("SentenceStudio.Native",
                $"Sam vocabulary set is not launchable yet ({outcome}).");
            _sam?.ReportVocabularyReviewNotReady();
            return;
        }
        Post(() => _sam?.Close());
        await StartQuizAsync(launch, cancellationToken);
    });
}
