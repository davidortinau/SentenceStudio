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
        _screen.Question = state.Mode == "Text" || state.Sentence is not null ? 0 : state.QuestionScrollRequest;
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
                return _screen.Plain(ActivityParts.Loading("native.quiz.status", Text("Common_Loading"), style), []);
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

    /// <summary>One mark for each question, and which one this is. The marks differ in shape as well as colour.</summary>
    private Surface Progress(NativeQuizState state, bool bare, AppStyle style)
    {
        var line = _text.Progress(state.CurrentTurn, state.TurnsInRound);
        List<Element> rows =
        [
            new HStack("native.quiz.progress.marks") { Spacing = 4, Children = [.. state.Marks.Select((mark, index) => Mark($"native.quiz.progress.{index}", mark))] },
        ];
        if (!bare)
            rows.Add(style.Text("native.quiz.progress.line", line, TextRole.Small, AppTextTone.Secondary));
        return new Surface("native.quiz.progress") { Spacing = 4, FlexibleWidth = true, AccessibilityText = line, Children = [.. rows] };
    }

    private static Element Mark(string id, VocabQuizMark mark)
    {
        var shape = Shape.RoundedRectangle(3);
        var bar = new VStack(id) { Children = [] }.Frame(maxWidth: double.PositiveInfinity, minHeight: 7, maxHeight: 7);
        return mark switch
        {
            VocabQuizMark.Right => bar.Background(shape.Fill(AppColors.Primary.ToColor())),
            VocabQuizMark.Wrong => bar.Overlay(shape.StrokeBorder(AppColors.Danger.ToColor(), 2)),
            VocabQuizMark.Current => bar.Background(shape.Fill(AppColors.Text.ToColor())),
            _ => bar.Background(shape.Fill(AppColors.Border.ToColor())),
        };
    }

    private Element Primary(string key, string title, Action action, AppStyle style, bool enabled = true, string announcement = "") =>
        style.Button(key, title, action, enabled: enabled && !controller.IsBusy, fullWidth: true, customAvailability: true,
            announcement: announcement, announcementRequest: _announcer.Request(announcement));

    private Element Secondary(string key, string title, Action action, AppStyle style, bool enabled = true) =>
        style.Button(key, title, action, AppButtonRole.Secondary, enabled && !controller.IsBusy, fullWidth: true);

    /// <summary>Next, filling while it counts down to going on by itself. Without motion it stays still; the time is the same.</summary>
    private Element Next(NativeQuizState state, string announcement, AppStyle style)
    {
        const string id = "native.quiz.next";
        var title = Text(NativeText.QuizNext);
        if (state is not { FeedbackStartedAt: not null, AutoAdvanceDurationMs: > 0 } || NativeMotion.IsReduced)
            return Primary(id, title, controller.NextQuizTurn, style, announcement: announcement);
        var done = Math.Clamp(controller.QuizCountdownElapsedMs(state) / state.AutoAdvanceDurationMs, 0, 1);
        var radius = style.Appearance.BootstrapRadius;
        var shape = Shape.RoundedRectangle(radius);
        var fill = AppColors.Primary.ToColor();
        var metrics = Typography.For(TextRole.Button, style.ViewportWidth, 1, style.Appearance.Selection.ThemeId);
        return new ActionButton(id)
        {
            Style = "plain",
            FullWidth = true,
            IsEnabled = !controller.IsBusy,
            AccessibilityText = title,
            Announcement = announcement,
            AnnouncementRequest = _announcer.Request(announcement),
            Action = controller.NextQuizTurn,
            Children =
            [
                style.Sized(id + ".title", title, metrics.Size * style.TextScale, style.Appearance.FontWeight(metrics.Weight), AppColors.OnPrimary)
                    .Padding(new EdgeInsets(10, 0, 10, 0)).Frame(maxWidth: double.PositiveInfinity, minHeight: LayoutMetrics.MinimumTouchHeight)
                    .Background(new LinearGradient(new GradientStop[] { new(fill, 0), new(fill, done), new(fill.Opacity(0.8), done), new(fill.Opacity(0.8), 1) }, UnitPoint.Leading, UnitPoint.Trailing))
                    .ClipShape(shape).Overlay(shape.StrokeBorder(fill, 2)).ContentShape(shape),
            ],
        };
    }
}
