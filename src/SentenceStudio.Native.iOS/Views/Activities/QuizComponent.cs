using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Shared.Reading;
using SentenceStudio.Shared.Services;
using Microsoft.SwiftUI.Elements;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>
/// The Vocabulary Quiz, in the screen the activities share: what is asked on one side, the answer on the
/// other. The questions, answers and saving are the presenter's, through the controller.
/// </summary>
internal sealed partial class QuizComponent(AppController controller) : Component
{
    private const double LabelSize = ActivityScreen.LabelSize;

    private readonly VocabQuizText _text = new(AppController.Text);
    private readonly Announcer _announcer = new();
    private readonly ActivityScreen _screen = new(controller.QuizHost, new("native.quiz.screen", "native.quiz.subject", "native.quiz.action", "native.quiz.title"));
    private readonly TypingLine _line = new(controller.QuizHost, NativeAccess.QuizAnswer, () => controller.QuizAnswer, controller.TypeQuizAnswer,
        () => { if (controller.Quiz?.RequiresCorrection == true) controller.SubmitQuizCorrection(); else controller.SubmitQuizText(); });
    private readonly TypingLine _sentence = new(controller.QuizHost, "native.quiz.sentence.input", () => controller.SentenceInput, controller.TypeSentence, controller.SubmitSentence);

    private static string Text(string key) => AppController.Text(key);

    private string Speech => ReadingText.PassageLanguageTag(controller.Quiz?.TargetLanguage, null) ?? string.Empty;
    private string LanguageName => AppController.LanguageName(controller.Quiz?.TargetLanguage ?? string.Empty);
    private string NativeName => AppController.LanguageName(controller.Quiz?.NativeLanguage ?? string.Empty);

    private AnswerParts Parts(AppStyle style) => new(_text.Answers, Speech, style);

    protected override Element Body()
    {
        var state = controller.Quiz ?? new(NativePhase.Loading, NativeDestination.VocabularyQuiz);
        // The keyboard comes with the line, and again when the answer has to be typed.
        _line.FocusFor(state is { Mode: "Text", Sentence: null, Prompt: not null, Overlay: NativeQuizOverlay.None } && (state.Phase == NativePhase.Ready || state.RequiresCorrection)
            ? $"{state.TurnId}:{state.RequiresCorrection}" : null);
        _sentence.FocusFor(state.Sentence is not null && !IsGraded(state) ? state.TurnId : null);
        // A line to type on is brought into view over the keyboard by its focus.
        _screen.Reveals = state is { Mode: "Text", Sentence: null, RequiresCorrection: true } && ActivityScreen.Stacks(controller.QuizHost.Style()) ? NativeAccess.QuizAnswer + ".line" : null;
        _screen.Question = (state.Mode == "Text" || state.Sentence is not null) && _screen.Reveals is null ? 0 : state.QuestionScrollRequest;
        _screen.Steady = false;
        // The root keys stay the same on every render; only what is in them changes.
        return new Cover("native.quiz.photo.cover")
        {
            Destination = state.Overlay == NativeQuizOverlay.FullscreenPhoto
                && state.Prompt?.Photo is { Bytes.Length: > 0 } photo
                    ? FullPhoto(state, photo) : null,
            Dismissed = reason => controller.DismissQuizOverlay(NativeQuizOverlay.FullscreenPhoto, reason),
            Children = [WithToolbar(state, _screen.Root(Layout(state, controller.Style)))],
        };
    }

    private Element Layout(NativeQuizState state, AppStyle style)
    {
        switch (state.Phase)
        {
            case NativePhase.Idle:
            case NativePhase.Loading when state.Sentence is null:
                return _screen.Waiting("native.quiz.status", Text("Common_Loading"), style, ActivityAsks.Word, choices: true);
            case NativePhase.ResumeChoice:
                return PickUpLayout(state, style);
            case NativePhase.Summary:
            case NativePhase.Error when state is { Destination: NativeDestination.QuizSummary, Words.IsDefaultOrEmpty: false }:
                return state.NoWordsLeft ? DoneLayout(state, style) : state.AllWordsKnown ? AllKnownLayout(state, style) : SummaryLayout(state, style);
        }
        if (state.Sentence is not null)
            return SentenceLayout(state, state.Sentence, style);
        if (state is { Prompt: { } prompt, Phase: NativePhase.Ready or NativePhase.Feedback or NativePhase.Error })
            return state is { Overlay: NativeQuizOverlay.LearningDetails, Details: { } facts } ? FactsLayout(state, prompt, facts, style) : QuestionLayout(state, prompt, style);
        return Failure(state, style);
    }

    /// <summary>Nothing to ask, or a quiz that cannot be opened.</summary>
    private Element Failure(NativeQuizState state, AppStyle style)
    {
        var error = state.ErrorKey ?? NativeText.QuizUnavailable;
        var empty = state.Phase == NativePhase.Empty;
        Element said = empty
            ? style.Text(error == NativeText.QuizNoFreshWords ? "native.quiz.no-fresh-words" : "native.quiz.empty", Text(error), TextRole.Title2, heading: true)
            : style.InlineMessage("native.quiz.error", Text(error), NativeMessageKind.Error, Text);
        return _screen.Plain([said], CanRetry(state) ? [Primary("native.quiz.retry", Text(NativeText.Retry), controller.RetryQuiz, style)] : []);
    }

    /// <summary>What went wrong with saving or sound, over whatever is on screen.</summary>
    private static List<Element> Notices(NativeQuizState state, AppStyle style) =>
        state.ErrorKey is { } error && error is not (NativeText.CorrectionRequired or NativeText.AnswerRequired or NativeText.QuizUnavailable)
            ? [style.InlineMessage("native.quiz.error", Text(error), NativeMessageKind.Error, Text, compact: true)] : [];

    private static bool CanRetry(NativeQuizState state) =>
        state.Phase == NativePhase.Error && (state.ErrorKey == NativeText.SaveFailed
            || state.CurrentTurn == 0 && state.ErrorKey == NativeText.ConnectionError);

    // ---- The menu -----------------------------------------------------------------------------

    private Toolbar WithToolbar(NativeQuizState state, Element page)
    {
        var actions = new List<Element>();
        var open = state is { Phase: NativePhase.Ready, Sentence: null, Prompt: not null, Overlay: NativeQuizOverlay.None };
        if (state.CanMarkKnown)
            actions.Add(MenuItem("native.quiz.mark-known", Text("Vocabulary_MarkKnown"), "checkmark.circle", controller.MarkQuizWordKnown));
        if (open)
            actions.Add(MenuItem("native.quiz.use-in-sentence", Text("NativeVocabQuiz_UseInSentence"), string.Empty, controller.OpenSentenceShortcut));
        if (open && state.Prompt?.CanTogglePhotoText == true)
            actions.Add(MenuItem("native.quiz.photo-text", Text(state.Prompt.ShowTextWithPhoto ? "VocabQuiz_HideText" : "VocabQuiz_ShowText"),
                string.Empty, controller.ToggleQuizPhotoText));
        var children = new List<Element> { page };
        if (actions.Count > 0)
            children.Add(new ToolbarItem("native.quiz.menu.item")
            {
                Placement = "primaryAction",
                Children = [new Menu("native.quiz.menu") { Title = Text("More"), Symbol = "ellipsis", Children = [.. actions] }],
            });
        return new Toolbar("native.quiz.toolbar") { Children = [.. children] };
    }

    private ActionButton MenuItem(string id, string title, string symbol, Action action) => new(id)
    {
        Title = title,
        Symbol = symbol,
        IsEnabled = !controller.IsBusy,
        Action = action,
    };

    private VStack FullPhoto(NativeQuizState state, NativeQuizPhotoAsset photo) => new("native.quiz.photo.screen")
    {
        Alignment = HorizontalAlignment.Leading,
        Spacing = 4,
        Children =
        [
            new HStack("native.quiz.photo.bar")
            {
                Children =
                [
                    new Spacer("native.quiz.photo.bar.gap"),
                    AnswerParts.Circle("native.quiz.photo.close", "xmark", Text("Common_Close"), controller.CloseQuizOverlay),
                ],
            },
            new ByteImage("native.quiz.photo.zoom") { Data = photo.Bytes, ContentMode = "fit", Zoomable = true, Label = Text(state.Prompt!.PhotoAccessibilityKey) },
        ],
    };

    // ---- Shared by the screens ----------------------------------------------------------------

    private Surface Progress(NativeQuizState state, bool bare, AppStyle style) =>
        RoundParts.Progress("native.quiz.progress", state.Marks, _text.Progress(state.CurrentTurn, state.TurnsInRound), bare, style);

    private Element Primary(string key, string title, Action action, AppStyle style, bool enabled = true, string announcement = "") =>
        style.Button(key, title, action, enabled: enabled && !controller.IsBusy, fullWidth: true, customAvailability: true,
            announcement: announcement, announcementRequest: _announcer.Request(announcement));

    private Element Secondary(string key, string title, Action action, AppStyle style, bool enabled = true) =>
        style.Button(key, title, action, AppButtonRole.Secondary, enabled && !controller.IsBusy, fullWidth: true);

    private Element Next(NativeQuizState state, string announcement, AppStyle style)
    {
        var title = Text(NativeText.QuizNext);
        return RoundParts.Waited(state.FeedbackStartedAt, state.AutoAdvanceDurationMs) is { } done
            ? RoundParts.Filling("native.quiz.next", title, controller.NextQuizTurn, !controller.IsBusy, done, announcement, _announcer.Request(announcement), style)
            : Primary("native.quiz.next", title, controller.NextQuizTurn, style, announcement: announcement);
    }
}
