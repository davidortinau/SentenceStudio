using AndroidX.Compose;
using AndroidX.Compose.Runtime;
using SentenceStudio.Native;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The Vocabulary Quiz (iOS QuizComponent), on the screen the activities share: what is asked on one side,
/// the answer on the other. The questions, answers and saving are the presenter's.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private static readonly ActivityScreenIds QuizScreen = new("native.quiz.screen", "native.quiz.subject", "native.quiz.action");

    private static readonly VocabQuizText QuizWords = new(Localize);

    /// <summary>Quiz effects that run after a composition: photo render reports and focus.</summary>
    private void RememberQuizEffects(IComposer composer)
    {
        _detailsFocus = composer.Remember(() => new FocusRequester());

        var quizOwner = Destination == NativeDestination.VocabularyQuiz
            ? QuizPhotoOwner() : null;
        (string Owner, string Turn, NativeQuizPhotoAsset Asset)? drawn = null;
        if (quizOwner is not null && _media is { } media
            && AndroidQuizPhotoPolicy.NeedsRenderReport(Quiz, quizOwner)
            && Quiz.Prompt?.Photo is { } asset
            && media.TryGetPhoto(asset, out _))
            drawn = (quizOwner, Quiz.TurnId!, asset);
        composer.Effect(AndroidEffectKey.Of(drawn?.Owner, drawn?.Turn, drawn?.Asset),
            cancellationToken =>
        {
            if (drawn is { } photo)
                _ = ReportQuizPhotoRenderedAsync(photo.Owner, photo.Turn, photo.Asset);
            return Task.CompletedTask;
        });

        // The turn's question is composed on screen: report it. The presenter decides whether it
        // autoplays (AutoPlayPending: once, after a requested photo is drawn, no overlay or
        // sentence shortcut); the key changes when that becomes true for the same turn.
        var shownTurn = quizOwner is not null
            && Quiz is { Prompt: not null, Sentence: null,
                Phase: NativePhase.Ready or NativePhase.Feedback }
            ? Quiz.TurnId : null;
        var autoPlay = shownTurn is not null && Quiz.AutoPlayPending;
        composer.Effect(AndroidEffectKey.Of(shownTurn, autoPlay), _ =>
        {
            if (shownTurn is not null)
                OnQuizPromptShown(shownTurn, autoPlay);
            return Task.CompletedTask;
        });

        var detailsVersion = _detailsFocusRestoreVersion;
        composer.Effect(detailsVersion, _ =>
        {
            if (detailsVersion > 0 && detailsVersion == _detailsFocusRestoreVersion
                && Destination == NativeDestination.VocabularyQuiz
                && Quiz.Overlay == NativeQuizOverlay.None
                && Quiz.Phase is NativePhase.Ready or NativePhase.Feedback
                && !QuizTakesText(Quiz))
                RequestFocusQuietly(_detailsFocus);
            return Task.CompletedTask;
        });
    }

    private static void RequestFocusQuietly(FocusRequester? requester)
    {
        try
        {
            requester?.RequestFocus();
        }
        catch (Java.Lang.IllegalStateException)
        {
            // The target left the composition before the effect ran.
        }
    }

    /// <summary>Source PageHeader: Back, title, and "Use in a sentence" / Hide Text under More.</summary>
    private ComposableNode QuizHeader(NativeQuizState state, AndroidVisualPalette palette)
    {
        var bar = (TopAppBar)ScreenHeader(Localize(NativeText.Quiz), palette, back: true);
        var canSentence = AndroidQuizTurnPolicy.CanOpenSentence(state, busy: false);
        var canPhotoText = AndroidQuizTurnPolicy.CanTogglePhotoText(state, busy: false);
        var canMarkKnown = state.CanMarkKnown;
        if (!canSentence && !canPhotoText && !canMarkKnown)
        {
            _quizMenuOpen = false;
            return bar;
        }
        var more = Localize("More");
        var overflow = new IconButton(
            () => Publish(() => _quizMenuOpen = true), enabled: !Busy.Value)
        {
            Modifier = Modifier.TestTag("native.quiz.menu")
                .Semantics(semantics => semantics.ContentDescription(more)),
        };
        overflow.Add(new Icon(Icons.Default.MoreVert, more)
        {
            Modifier = Modifier.Size(24),
            Tint = palette.Text,
        });
        var menu = PopupMenu(expanded: _quizMenuOpen && !Busy.Value,
            onDismissRequest: () => Publish(() => _quizMenuOpen = false));
        if (canMarkKnown)
            menu.Add(new DropdownMenuItem(
                text: new Text(Localize("Vocabulary_MarkKnown")),
                onClick: MarkQuizWordKnown)
            {
                Modifier = Modifier.TestTag("native.quiz.mark-known"),
            });
        if (canSentence)
            menu.Add(new DropdownMenuItem(
                text: new Text(Localize("NativeVocabQuiz_UseInSentence")),
                onClick: OpenQuizSentence)
            {
                Modifier = Modifier.TestTag("native.quiz.use-in-sentence"),
            });
        if (canPhotoText)
            menu.Add(new DropdownMenuItem(
                text: new Text(Localize(state.Prompt?.ShowTextWithPhoto == true
                    ? "VocabQuiz_HideText" : "VocabQuiz_ShowText")),
                onClick: ToggleQuizPhotoText)
            {
                Modifier = Modifier.TestTag("native.quiz.photo-text"),
            });
        bar.Actions = new Box { overflow, menu };
        return bar;
    }

    // ---- The screen ---------------------------------------------------------------------------

    private ComposableNode RenderQuiz(AndroidVisualPalette palette)
    {
        var state = Quiz;
        if (MaterialFor(_quizLaunch) is { } material)
            return RenderMaterial(material, QuizHeader(state, palette), palette);
        // An answered choice leaves the page where the learner has it.
        var step = QuizIsSteady(state) ? "choices" : $"{state.Phase}:{state.AnswerWasCorrect}";
        return RenderActivityScreen(QuizScreen, QuizHeader(state, palette), two => QuizPage(state, two, palette), QuizTakesText(state),
            $"{step}:{state.QuestionScrollRequest}:{state.Overlay}:{state.Sentence is not null}:{IsSentenceGraded(state)}", palette);
    }

    /// <summary>A question with choices, before and after it is answered.</summary>
    private static bool QuizIsSteady(NativeQuizState state) =>
        state is { Prompt: not null, Sentence: null, Phase: NativePhase.Ready or NativePhase.Feedback } && state.Mode != "Text";

    /// <summary>The question whose picture was there to look at, and not only shown for a right answer.</summary>
    private string? _quizPicturedTurn;

    private void NoteQuizPicture(NativeQuizState state)
    {
        if (state.AnswerWasCorrect is null)
            _quizPicturedTurn = AndroidQuizPhotoPolicy.ShowsToggle(state) ? state.TurnId : null;
    }

    /// <summary>A field is on screen: the answer, the right one typed again, or a sentence.</summary>
    private static bool QuizTakesText(NativeQuizState state) =>
        state is { Prompt: not null, Overlay: NativeQuizOverlay.None, Phase: NativePhase.Ready or NativePhase.Feedback or NativePhase.Error }
        && (state.Sentence is not null ? !IsSentenceGraded(state) : state.Mode == "Text" && (state.AnswerWasCorrect is null || state.RequiresCorrection))
        || state is { Sentence: not null, IsSentenceSubmitting: true };

    private ActivityPage QuizPage(NativeQuizState state, bool two, AndroidVisualPalette palette)
    {
        switch (state.Phase)
        {
            case NativePhase.Idle:
            case NativePhase.Loading when state.Sentence is null:
                return ActivityWaiting("native.quiz.status", Localize("Common_Loading"), two, palette, ActivityAsks.Word, choices: true);
            case NativePhase.ResumeChoice:
                return QuizPickUpPage(state, two, palette);
            case NativePhase.Summary:
            case NativePhase.Error when state is { Destination: NativeDestination.QuizSummary, Words.IsDefaultOrEmpty: false }:
                return state.NoWordsLeft ? QuizDonePage(state, two, palette)
                    : state.AllWordsKnown ? QuizAllKnownPage(state, two, palette) : QuizSummaryPage(state, two, palette);
        }
        // A failed way back from an ungraded sentence holds both: the sentence, with its Retry, comes first.
        if (state.Sentence is { } sentence)
            return QuizSentencePage(state, sentence, two, palette);
        if (state is { Prompt: { } prompt, Phase: NativePhase.Ready or NativePhase.Feedback or NativePhase.Error })
            return state is { Overlay: NativeQuizOverlay.LearningDetails, Details: { } facts }
                ? QuizFactsPage(state, prompt, facts, two, palette) : QuizQuestionPage(state, prompt, two, palette);
        return QuizFailurePage(state, palette);
    }

    /// <summary>Nothing to ask, or a quiz that cannot be opened.</summary>
    private ActivityPage QuizFailurePage(NativeQuizState state, AndroidVisualPalette palette)
    {
        var error = state.ErrorKey ?? NativeText.QuizUnavailable;
        if (state.Phase != NativePhase.Empty)
            return ActivityPlain([MessageBlock(Localize(error), NativeMessageKind.Error, palette, "native.quiz.error")], QuizRetryButtons());
        var tag = error == NativeText.QuizNoFreshWords ? "native.quiz.no-fresh-words" : "native.quiz.empty";
        var said = ActivitySized(tag, Localize(error), 22, palette.Text, FontWeight.SemiBold);
        said.Modifier = Modifier.TestTag(tag).Semantics(semantics => semantics.Heading());
        return ActivityPlain([said], []);
    }

    /// <summary>What went wrong with saving or sound, over whatever is on screen.</summary>
    private static List<ComposableNode> QuizNotices(NativeQuizState state, AndroidVisualPalette palette) =>
        state.ErrorKey is { } error && error is not (NativeText.CorrectionRequired or NativeText.AnswerRequired or NativeText.QuizUnavailable)
            ? [MessageBlock(Localize(error), NativeMessageKind.Error, palette, "native.quiz.error", compact: true)] : [];

    /// <summary>Retry for the current error, routed to the command whose save failed; none when nothing can be repeated.</summary>
    private List<ComposableNode> QuizRetryButtons() =>
        AndroidQuizTurnPolicy.Route(Quiz, _quizFailedCommand, _quizLaunch is not null) switch
        {
            AndroidQuizRetry.None => [],
            AndroidQuizRetry.Sentence => [QuizButton(Localize(NativeText.Retry), "native.quiz.sentence.retry", RetryQuiz)],
            _ => [QuizButton(Localize(NativeText.Retry), "native.quiz.retry", RetryQuiz)],
        };

    private ComposableNode QuizButton(string title, string id, Action command, bool primary = true, bool enabled = true) =>
        Action(title, id, command, enabled && !Busy.Value, primary);

    // ---- Shared by the screens ----------------------------------------------------------------

    private ComposableNode QuizProgress(NativeQuizState state, bool bare, AndroidVisualPalette palette) =>
        RoundProgress("native.quiz.progress", state.Marks, QuizWords.Progress(state.CurrentTurn, state.TurnsInRound), bare, palette);

    private ComposableNode QuizNext(NativeQuizState state, AndroidVisualPalette palette) =>
        FillingNext("native.quiz.next", Localize(NativeText.QuizNext), state.WaitsForNext ? null : state.FeedbackStartedAt, state.AutoAdvanceDurationMs,
            NextQuestion, !Busy.Value, WindowDensity, palette);
}
