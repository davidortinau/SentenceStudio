using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Coach;
using SentenceStudio.Services;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Services.Speech;
using SentenceStudio.Services.Timer;
using SentenceStudio.Shared.Reading;
using SentenceStudio.WebUI.Services;

namespace SentenceStudio.WebUI.Shared.DailyReview;

public sealed partial class DailyReviewActivity
{
    private enum Phase { Loading, Blocked, Error, Empty, Ready }
    private enum Sound { None, Loading, Example, Mine }

    /// <summary>After this the learner is not kept waiting: the sentence goes ungraded, or the form alone is said.</summary>
    private static readonly TimeSpan HelpLimit = TimeSpan.FromSeconds(30);
    /// <summary>How long after the last letter what is typed is saved, so a reload keeps it.</summary>
    private TimeSpan DraftDelay { get; set; } = TimeSpan.FromMilliseconds(800);
    private static readonly TimeSpan LongestRecording = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan LeaveLimit = TimeSpan.FromSeconds(5);

    [Parameter] public DailyReviewMode Mode { get; set; }
    [Parameter] public string? PlanItemId { get; set; }
    [Parameter] public string? ResourceId { get; set; }
    [Parameter] public string? SkillId { get; set; }

    [Inject] private SentenceStudio.Data.Stores.IDailyReviewStore Store { get; set; } = default!;
    [Inject] private IDailyReviewLanguageHelp Help { get; set; } = default!;
    [Inject] private IProgressService Plans { get; set; } = default!;
    [Inject] private IPlanDateContext DateContext { get; set; } = default!;
    [Inject] private SentenceStudio.Data.Stores.IUserProfileAppStore Profiles { get; set; } = default!;
    [Inject] private IPreferencesService Preferences { get; set; } = default!;
    [Inject] private LearnerDeviceSettings DeviceSettings { get; set; } = default!;
    [Inject] private IActivityTimerService ActivityTimer { get; set; } = default!;
    [Inject] private ActivityMaterialOffers Materials { get; set; } = default!;
    [Inject] private NavigationManager NavManager { get; set; } = default!;
    [Inject] private ToastService Toast { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private IAudioPlayerFactory AudioPlayers { get; set; } = default!;
    [Inject] private IVoiceRecorder Voice { get; set; } = default!;
    [Inject] private ElevenLabsSpeechService Speech { get; set; } = default!;
    [Inject] private SpeechVoicePreferences Voices { get; set; } = default!;
    [Inject] private SentenceStudio.Data.Stores.IStreamHistoryPageStore StreamHistory { get; set; } = default!;
    [Inject] private IFileSystemService Files { get; set; } = default!;
    [Inject] private IConnectivityService Connectivity { get; set; } = default!;
    [Inject] private ILogger<DailyReviewActivity> Logger { get; set; } = default!;

    // Holds the session: an answer and the save it makes are one step, so a second tap waits. Grading,
    // a phrase, audio and the microphone's question never hold it, so Back always works.
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly System.Diagnostics.Stopwatch onStep = new();
    private readonly HashSet<string> phrasesTried = new(StringComparer.Ordinal);
    private readonly UiAudioPlayerSession nativeAudio = new();
    private DailyReviewText? text;
    private UiSpeechClipCache? clips;
    private DailyReviewRunner? runner;
    private string? owner;
    private ActivityTimerLease? timerLease;
    // What can be added when there is nothing to work with; null when it is empty for another reason.
    private ActivityMaterialOffer? material;
    private DotNetObjectReference<DailyReviewActivity>? self;
    private IDisposable? coachScreen;
    private CancellationTokenSource? draftSave;
    private CancellationTokenSource? playback;
    private CancellationTokenSource? recordingLimit;
    private Phase phase = Phase.Loading;
    private string? shownStep;
    private string? phraseWriting;
    private string? noticeKey;
    private Sound sound;
    private int soundRequest;
    private bool browserAudioAttempted;
    private bool isRecording;
    private bool hasRecording;
    private bool isAskingForMicrophone;
    private bool isEndingRecording;
    private bool isGrading;
    private bool notInThere;
    private bool isSwapping;
    private bool isResuming;
    private bool leaving;
    private bool disposed;

    private ElementReference next;
    private string? focusedFor;

    private bool IsConjugation => Mode == DailyReviewMode.Conjugation;
    private (string Title, string Body) Empty => Text.Empty(IsConjugation, runner?.Day?.Material.Language);

    private string TitleKey => IsConjugation ? "Activity_Conjugation" : "Activity_DailyReview";
    private DailyReviewText Text => text ??= new(key => Localize[key]);
    private DailyReviewState State => runner!.Session!.State;
    private DailyReviewStep? Step => runner?.Session?.Current;
    private DailyReviewAnswerState Answer => runner!.Session!.Answer;

    /// <summary>The start screen is up: nothing was begun, or a session begun earlier waits to be gone on with.</summary>
    private bool IsAtStart => isResuming || !State.Started;

    /// <summary>The new word can still be another one: at its first question, until that is answered.</summary>
    private bool CanSwap => !isResuming && runner?.Session is { CanSwap: true, State.Started: true };

    /// <summary>The day was read, and has nothing to do.</summary>
    private bool HasNothing => runner!.Session is not { } session || session.State is { Started: false } && !runner.Day!.Material.HasWork
        || session.State is { IsQuickPass: true, Steps.IsEmpty: true };

    private int PickMisses => State.Candidates.FirstOrDefault(word => word.WordId == State.PickWordId)?.Misses ?? 0;
    private bool IsAnswered => Answer.Verdict != DailyReviewVerdict.None;
    private string Language => runner?.Day?.Material.Language ?? string.Empty;
    private string LanguageName => Localize.LanguageName(Language);
    private string? LanguageTag => ReadingText.PassageLanguageTag(Language, null);
    private int Elapsed => (int)Math.Min(int.MaxValue, onStep.ElapsedMilliseconds);
    private bool Owned => owner is not null
        && string.Equals(Preferences.Get(ActiveProfile.PreferenceKey, string.Empty), owner, StringComparison.Ordinal);

    /// <summary>A field is on screen and takes text: the first answer, or the right one typed once.</summary>
    private bool Types => Step?.Kind is DailyReviewStepKind.Recall or DailyReviewStepKind.TypeForm or DailyReviewStepKind.Sentence
        && !ShowsPlaces && (!IsAnswered || Answer.MustRetype);

    private string Announcement => phase != Phase.Ready || IsAtStart || Step is not { } step ? string.Empty
        : isGrading ? Localize["DailyReview_Grading"]
        : ShowsPlaces ? translatingPlace is not null ? Localize["DailyReview_Translating"] : translated is { } said && said.StepId == step.Id ? said.Meaning : string.Empty
        : notInThere && !IsAnswered ? Text.Format("DailyReview_NotInThere", step.Word)
        : SpokenComparison(step) is { } compared ? compared
        : Text.Feedback(step, Answer) is { } feedback ? $"{feedback.Title}. {feedback.Body} {feedback.Example}" : string.Empty;

    /// <summary>What was typed beside what is right, where it differs and why, in one breath; null when there is nothing to compare.</summary>
    private string? SpokenComparison(DailyReviewStep step) => DailyReviewText.Compare(step, Answer) is not { } compared ? null
        : string.Join(" ", new[]
        {
            Text.Format("DailyReview_YouWroteSpoken", Answer.Input),
            Text.Format("DailyReview_CorrectAnswerSpoken", DailyReviewText.Nearest(step, Answer.Input)),
            Text.Difference(compared), Text.Reason(step, compared),
        }.Where(part => part is not null));

    /// <summary>What may be heard: the prompt in the language being learned, or the word once it is answered.</summary>
    private string? Audible => Step switch
    {
        null or { Kind: DailyReviewStepKind.Offer } => null,
        { } step when step.Id == phraseWriting => null,
        { PromptIsTarget: true } step => step.Prompt,
        _ when !IsAnswered => null,
        { Kind: DailyReviewStepKind.TypeForm } step => step.Answers[0],
        { } step => step.Word,
    };

    // ---- Opening ----

    protected override void OnInitialized()
    {
        Localize.CultureChanged += OnCultureChanged;
        Voice.PlaybackEnded += OnMineEnded;
        coachScreen = CoachScreenSubject.Publish(CoachScreenServices, InvokeAsync, DescribeForSam);
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        // Opened in the live page only: a prerender would start the timer, and its row, a second time.
        if (firstRender)
        {
            await OpenAsync();
            StateHasChanged();
            return;
        }
        await FocusAsync();
    }

    private async Task OpenAsync()
    {
        await gate.WaitAsync();
        try
        {
            var profile = await Profiles.GetAsync();
            owner = string.IsNullOrWhiteSpace(profile?.Id) ? null : profile.Id;
            if (!Owned)
            {
                Logger.LogWarning("{Mode} was not opened: no signed-in learner.", Mode);
                phase = Phase.Blocked;
                return;
            }
            // The voice is the learner's row for the language, read from the preferences.
            await DeviceSettings.ApplyAsync(lifetime.Token);
            // A plan step that is not the learner's reads nothing.
            if (!string.IsNullOrWhiteSpace(PlanItemId) && !await StartTimeAsync())
            {
                phase = Phase.Blocked;
                return;
            }
            runner = new(Store, Help, DateContext, owner!, Mode);
            await LoadAsync();
        }
        catch (OperationCanceledException) when (leaving)
        {
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "{Mode} could not be opened.", Mode);
            phase = Phase.Error;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Starts to count the time. False when the plan step is not the learner's, or they left.</summary>
    private async Task<bool> StartTimeAsync()
    {
        var activity = IsConjugation ? PlanActivityType.Conjugation : PlanActivityType.DailyReview;
        var isStep = !string.IsNullOrWhiteSpace(PlanItemId);
        var lease = await ActivityTimer.StartValidatedSessionAsync(new ActivityTimerStartRequest(owner!, activity,
            PlanItemId, isStep ? ResourceId : null, isStep ? SkillId : null, VocabularyWordIds: null), lifetime.Token);
        if (lease is null)
            return false;
        if (leaving || !Owned)
        {
            ActivityTimer.CancelSession(lease);
            return false;
        }
        timerLease = lease;
        return true;
    }

    /// <summary>The learner had no words, and the activity begins with the ones added for it.</summary>
    private async Task UseAddedAsync()
    {
        if (leaving)
            return;
        (phase, material) = (Phase.Loading, null);
        await OpenAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            if (!await runner!.LoadAsync(lifetime.Token) || !Owned)
                phase = Phase.Blocked;
            else if (HasNothing)
            {
                // No time is counted where there is nothing to do.
                if (timerLease is not null)
                    ActivityTimer.CancelSession(timerLease);
                timerLease = null;
                material = await Materials.OpenAsync(IsConjugation ? StudyBoardRules.ConjugationRoute : StudyBoardRules.DailyReviewRoute);
                phase = Phase.Empty;
            }
            else if (timerLease is null && !await StartTimeAsync())
                phase = Phase.Blocked;
            else
            {
                // A session begun before is gone on with from a start screen of its own.
                isResuming = Mode == DailyReviewMode.Session && runner.Session is { State: { Started: true, Finished: false } begun }
                    && (begun.Index > 0 || begun.Answer != new DailyReviewAnswerState());
                await ShowAsync();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.LogError(ex, "{Mode} could not read its day.", Mode);
            phase = Phase.Error;
        }
    }

    /// <summary>Reads the day again after it could not be read, or saves again what could not be saved.</summary>
    private async Task RetryAsync()
    {
        if (phase == Phase.Error)
        {
            phase = Phase.Loading;
            StateHasChanged();
            if (runner is null)
            {
                await OpenAsync();
                return;
            }
            await gate.WaitAsync();
            try
            {
                await LoadAsync();
            }
            catch (OperationCanceledException) when (leaving)
            {
            }
            finally
            {
                gate.Release();
            }
            return;
        }
        await RunAsync(null, current => current.RetryAsync(CancellationToken.None));
    }

    // ---- Answering ----

    // A tap names the step it was made on, so a second tap that arrives after the page moved on does nothing.
    private bool CanAct(string? stepId)
    {
        if (leaving || runner is null || phase != Phase.Ready || stepId is not null && Step?.Id != stepId)
            return false;
        if (Owned)
            return true;
        Logger.LogWarning("{Mode} stopped: its learner is no longer signed in.", Mode);
        phase = Phase.Blocked;
        return false;
    }

    private Task ApplyAsync(string? stepId, Func<DailyReviewSession, bool> change) => isGrading ? Task.CompletedTask
        : RunAsync(stepId, current => current.ApplyAsync(change, CancellationToken.None));

    private Task NextAsync(string stepId) => isGrading ? Task.CompletedTask
        : RunAsync(stepId, current => current.NextAsync(CancellationToken.None));

    /// <summary>Start, or Continue on a session begun before: the time on its step counts from here.</summary>
    private Task StartAsync()
    {
        if (!isResuming)
            return ApplyAsync(null, session => session.Begin());
        isResuming = false;
        onStep.Restart();
        return Task.CompletedTask;
    }

    private Task SwapAsync(string stepId, string wordId)
    {
        isSwapping = false;
        return ApplyAsync(stepId, session => session.Swap(wordId));
    }

    private Task MoreAsync() => RunAsync(null, current =>
    {
        current.NextRound();
        return Task.CompletedTask;
    });

    private async Task RunAsync(string? stepId, Func<DailyReviewRunner, Task> action)
    {
        await gate.WaitAsync();
        try
        {
            if (!CanAct(stepId))
                return;
            // A phrase that arrives by itself does not take a message away.
            if (stepId is not null)
                noticeKey = null;
            await action(runner!);
            LogUnsaved();
            await ShowAsync();
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "A {Mode} action failed.", Mode);
            noticeKey = "Login_UnexpectedError";
        }
        finally
        {
            gate.Release();
        }
    }

    private void LogUnsaved()
    {
        if (runner is { HasUnsaved: true })
            Logger.LogError(runner.SaveFailure, "A {Mode} answer could not be saved; it is kept and sent again.", Mode);
    }

    /// <summary>Takes up what the session shows now: a new step starts its clock and drops the last one's sound and recording.</summary>
    private async Task ShowAsync()
    {
        LogAgainFailure();
        if (HasNothing)
        {
            phase = Phase.Empty;
            return;
        }
        var session = runner!.Session!;
        phase = Phase.Ready;
        if (session.Current?.Id != shownStep)
        {
            shownStep = session.Current?.Id;
            onStep.Restart();
            notInThere = false;
            await StopSoundAsync();
            await DiscardRecordingAsync();
        }
        isSwapping &= CanSwap;
        WritePhraseAhead(session);
        MakeFinish(session);
    }

    // Not a save of its own: what is typed is saved a moment after the last letter.
    private void SetDraft(string? draft)
    {
        if (isGrading || Step is not { } step || !CanAct(step.Id))
            return;
        runner!.Session!.SetDraft(draft);
        notInThere = false;
        CancelDraftSave();
        draftSave = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        SaveDraftAsync(step.Id, draftSave.Token).Observe(ex => Logger.LogError(ex, "What was typed in {Mode} could not be saved.", Mode));
    }

    private async Task SaveDraftAsync(string stepId, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(DraftDelay, cancellationToken);
            await gate.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        try
        {
            if (!CanAct(stepId))
                return;
            await runner!.KeepAsync(CancellationToken.None);
            LogUnsaved();
        }
        finally
        {
            gate.Release();
        }
        StateHasChanged();
    }

    private void CancelDraftSave()
    {
        draftSave?.Cancel();
        draftSave?.Dispose();
        draftSave = null;
    }

    /// <summary>Check: a typed word or form, or a sentence.</summary>
    private async Task CheckAsync(string stepId)
    {
        if (isGrading || Step is not { } step || step.Id != stepId || string.IsNullOrWhiteSpace(Answer.Draft))
            return;
        CancelDraftSave();
        if (step.Kind != DailyReviewStepKind.Sentence)
        {
            await ApplyAsync(stepId, session => session.Type(session.Answer.Draft, Elapsed, runner!.UtcNow));
            return;
        }
        if (IsAnswered || !CanAct(stepId))
            return;
        var active = runner!;
        var sentence = Answer.Draft.ReplaceLineEndings(" ").Trim();
        var elapsed = Elapsed;
        noticeKey = null;
        notInThere = active.SendsBack(step, sentence);
        if (notInThere)
            return;
        isGrading = true;
        StateHasChanged();
        DailyReviewSentenceGrade grade;
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token))
        {
            limit.CancelAfter(HelpLimit);
            try
            {
                // WaitAsync: a grader that ignores its token still cannot keep the learner here.
                grade = await active.GradeAsync(step, sentence, limit.Token).WaitAsync(limit.Token);
            }
            catch (OperationCanceledException)
            {
                grade = DailyReviewSentenceGrade.Unavailable;
            }
        }
        isGrading = false;
        if (leaving || Step?.Id != stepId)
            return;
        notInThere = active.SendsBack(grade, sentence);
        if (notInThere)
            return;
        if (grade.UsedRight is null)
            Logger.LogWarning(active.GradeFailure, "A Daily Review sentence could not be graded.");
        await RunAsync(stepId, current => current.ApplyGradeAsync(stepId, sentence, grade, elapsed, CancellationToken.None));
    }

    /// <summary>
    /// A word with no saved example gets a phrase written around the form the rules made. It is asked
    /// for as soon as the session holds the step, so it is usually there when the learner is.
    /// </summary>
    private void WritePhraseAhead(DailyReviewSession session)
    {
        if (phraseWriting is not null || leaving || session.State.Finished)
            return;
        var step = session.State.Steps.Skip(session.State.Index).FirstOrDefault(step =>
            step is { Kind: DailyReviewStepKind.Say, Answers.IsEmpty: false } && !phrasesTried.Contains(step.Id));
        if (step is null)
            return;
        phraseWriting = step.Id;
        phrasesTried.Add(step.Id);
        WritePhraseAsync(runner!, step).Observe(ex => Logger.LogError(ex, "Daily Review could not keep a phrase."));
    }

    private async Task WritePhraseAsync(DailyReviewRunner active, DailyReviewStep step)
    {
        (string Phrase, string? Meaning)? written = null;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            limit.CancelAfter(HelpLimit);
            written = await active.WritePhraseAsync(step, limit.Token).WaitAsync(limit.Token);
            if (written is null)
                Logger.LogInformation(active.GradeFailure, "Daily Review says the form alone: no usable phrase was written.");
        }
        catch (OperationCanceledException)
        {
            // Left, or it took too long: the form alone stands.
        }
        if (leaving)
            return;
        phraseWriting = null;
        if (written is { } phrase)
            await RunAsync(null, current => current.ApplyAsync(session => session.SetPhrase(step.Id, phrase.Phrase, phrase.Meaning), CancellationToken.None));
        else
            WritePhraseAhead(active.Session!);
        StateHasChanged();
    }

    // ---- Leaving ----

    private Task GoBackAsync() => LeaveForAsync("/");

    /// <summary>Leaves for Study or the plan's next step, once the answers and the minutes are saved.</summary>
    private async Task LeaveForAsync(string url)
    {
        if (leaving)
            return;
        if (!await LeaveAsync())
            Toast.ShowError(Localize["NativeCommon_SaveFailed"]);
        NavManager.NavigateTo(url);
    }

    /// <summary>Stops everything and keeps the learner's place. False when an answer could not be saved.</summary>
    private async Task<bool> LeaveAsync()
    {
        leaving = true;
        CancelDraftSave();
        await lifetime.CancelAsync();
        await StopSoundAsync();
        await DiscardRecordingAsync();
        var saved = true;
        // A save that hangs does not hold the learner here.
        if (await gate.WaitAsync(LeaveLimit))
        {
            try
            {
                if (runner is not null && Owned)
                {
                    await runner.KeepAsync(CancellationToken.None);
                    LogUnsaved();
                    saved = !runner.HasUnsaved;
                }
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "{Mode} could not keep its place.", Mode);
                saved = false;
            }
            finally
            {
                gate.Release();
            }
        }
        else
        {
            Logger.LogError("{Mode} was left while a save was still going on.", Mode);
            saved = false;
        }
        ActivityTimer.PauseAndStopOwnedSession(timerLease);
        timerLease = null;
        return saved;
    }

    public async ValueTask DisposeAsync()
    {
        if (disposed)
            return;
        disposed = true;
        Localize.CultureChanged -= OnCultureChanged;
        Voice.PlaybackEnded -= OnMineEnded;
        coachScreen?.Dispose();
        try
        {
            if (!leaving)
                await LeaveAsync();
        }
        finally
        {
            self?.Dispose();
            lifetime.Dispose();
        }
    }

    // ---- Shared ----

    // An answered step moves on to its button, and any other new screen to what it says. A field takes the
    // keyboard by itself (TypingLine).
    private async Task FocusAsync()
    {
        var target = phase != Phase.Ready ? null
            : IsAtStart ? "start"
            : State.Finished ? $"finish|{finish is not null}"
            : isSwapping ? $"{Step!.Id}|swap"
            : Types ? $"{Step!.Id}|field"
            : IsAnswered ? $"{Step!.Id}|next" : Step!.Id;
        if (target == focusedFor || leaving)
            return;
        focusedFor = target;
        if (target is null || !IsAtStart && Types && !isSwapping)
            return;
        try
        {
            if (!IsAtStart && !State.Finished && IsAnswered)
                await next.FocusAsync(preventScroll: true);
            else
            {
                await using var module = await JS.InvokeAsync<IJSObjectReference>("import", "./_content/SentenceStudio.UI/js/app.js");
                await module.InvokeVoidAsync("focusElement", "daily-review-instruction");
            }
        }
        catch (Exception ex) when (JsInteropFailure.IsExpected(ex))
        {
            // The page is gone, or it was already on the next step.
        }
    }

    /// <summary>
    /// What is asked, for Sam, and that its answer is hidden until it is given. Before the start only how
    /// many words come back: which ones is the first thing the learner has to recall.
    /// </summary>
    private CoachScreenDescription DescribeForSam()
    {
        if (phase != Phase.Ready)
            return new([]);
        if (IsAtStart || Step is not { Kind: not DailyReviewStepKind.Offer } step)
            return new([], AnswerHidden: IsAtStart && State.ReturningCount > 0,
                Facts: [CoachScreenDescription.Fact("returning", State.ReturningCount.ToString(System.Globalization.CultureInfo.InvariantCulture))]);
        return new([CoachScreenDescription.Item(CoachClientScreenItemKinds.VocabularyWord, step.WordId,
                step.Prompt.Length > 0 ? step.Prompt : step.Word, focus: true)],
            AnswerHidden: !IsAnswered && step.Kind is not (DailyReviewStepKind.WhatChanged or DailyReviewStepKind.Say),
            Facts: [CoachScreenDescription.Fact("step", step.Kind.ToString()), CoachScreenDescription.Fact("stage", step.Stage.ToString())]);
    }

    private void OnCultureChanged() => InvokeAsync(StateHasChanged).Observe(ex => Logger.LogWarning(ex, "Daily Review was not drawn in the new language."));
}
