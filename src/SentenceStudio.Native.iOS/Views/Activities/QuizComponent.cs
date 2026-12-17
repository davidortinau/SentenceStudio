using System.Globalization;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.iOS.Views.Activities;

// The vocabulary quiz page. Layout, texts and automation IDs match the released app's QuizView,
// QuizQuestionView, QuizSentenceView, QuizSummaryView and QuizLearningDetailsView.
internal sealed class QuizComponent(AppController controller) : Component
{
    // SwiftUI DynamicTypeSize.accessibility1 (AppStyle.DynamicTypeIndex order).
    private const int AccessibilityDynamicType = 7;

    private static readonly ColorPair White = new("#FFFFFF", "#FFFFFF");

    private static string Text(string key) => AppController.Text(key);

    private static string Format(string key, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, Text(key), values);

    private AppStyle Style => controller.Style;

    protected override Element Body()
    {
        var state = controller.Quiz ?? new(NativePhase.Loading, NativeDestination.VocabularyQuiz);
        var items = new List<Element>();
        Element? footer = null;
        switch (state.Phase)
        {
            case NativePhase.Idle:
            case NativePhase.Loading when state.Sentence is null:
                items.Add(new Progress("native.quiz.loading.spinner") { Title = string.Empty,
                    AccessibilityText = Text("Common_Loading") });
                items.Add(Style.Text("native.quiz.status", Text("Common_Loading"), TextRole.Body1,
                    AppTextTone.Secondary));
                break;
            case NativePhase.ResumeChoice:
                if (state.ErrorKey is { } resumeError)
                    items.Add(Notice(state, resumeError));
                items.Add(Resume(state));
                break;
            case NativePhase.Summary:
                footer = Summary(items, state);
                break;
            // Released QuizView: a failed summary save keeps the summary, with Retry below it.
            case NativePhase.Error when state.Destination == NativeDestination.QuizSummary:
                if (state.ErrorKey is { } summaryError)
                    items.Add(Notice(state, summaryError));
                footer = Summary(items, state);
                break;
            case NativePhase.Error when state.Sentence is not null:
                if (state.ErrorKey is { } sentenceError)
                    items.Add(Notice(state, sentenceError));
                items.Add(Sentence(state));
                // Retry goes through RetryQuiz, so a failed cancel save is retried, not re-graded.
                if (CanRetry(state))
                    items.Add(Style.Button("native.quiz.sentence.retry", Text(NativeText.Retry),
                        controller.RetryQuiz, enabled: !controller.IsBusy));
                break;
            case NativePhase.Empty:
            case NativePhase.Error:
            case NativePhase.Blocked:
                if (state.ErrorKey is { } error)
                    items.Add(Notice(state, error));
                if (state.Phase == NativePhase.Error && state.Prompt is not null
                    && state.ErrorKey == NativeText.SaveFailed)
                {
                    Question(items, state);
                    items.Add(Style.Button("native.quiz.retry", Text(NativeText.Retry),
                        controller.RetryQuiz, enabled: !controller.IsBusy));
                }
                else
                    Failure(items, state);
                break;
            default:
                if (state.Sentence is not null)
                    items.Add(Sentence(state));
                else if (state.Prompt is not null)
                    Question(items, state);
                break;
        }
        if (state.Prompt is not null && state.Sentence is null
            && state.Phase is NativePhase.Ready or NativePhase.Feedback or NativePhase.Error
            && state.Destination != NativeDestination.QuizSummary)
            footer = Counts(state);
        // Released QuizView: a feedback page that waits for a typed correction keeps the field
        // above the keyboard by holding the scroll at its bottom.
        var anchorBottom = state is { Phase: NativePhase.Feedback, Mode: "Text", RequiresCorrection: true };
        var scroll = new Scroll("native.quiz.screen")
        {
            Title = Text(NativeText.Quiz),
            TitleDisplayMode = "inline",
            TabBarHidden = true,
            ScrollDismissesKeyboard = "interactively",
            // A new question (not a round position: a removed word keeps it) scrolls back to the
            // top; otherwise it opens at the previous answer list's position (issue 811).
            ScrollTarget = anchorBottom ? string.Empty : "native.quiz.scroll.content",
            ScrollAnchor = anchorBottom ? "bottom" : "top",
            ScrollRequest = state.QuestionScrollRequest,
            Padding = 0,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children =
            [
                new Surface("native.quiz.scroll.content")
                {
                    Spacing = LayoutMetrics.PageGap,
                    FlexibleWidth = true,
                    Alignment = "leading",
                    FrameAlignment = "leading",
                    PaddingTop = 16,
                    PaddingLeading = 16,
                    PaddingBottom = 12,
                    PaddingTrailing = 16,
                    Children = [.. items],
                },
            ],
        };
        var page = new AppBottomInset("native.quiz.inset")
        {
            Spacing = 0,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            // macOS: the scroll background reaches under the transparent title bar, so scrolled
            // content drew over the title and More (review I4); clip it to the page frame.
            Children = OperatingSystem.IsMacOS()
                ? footer is null ? [scroll.ClipShape(Shape.Rectangle)] : [scroll.ClipShape(Shape.Rectangle), footer]
                : footer is null ? [scroll] : [scroll, footer],
        };
        // The root keys stay the same on every render; only the presented destinations change.
        return new Cover("native.quiz.photo.cover")
        {
            Destination = state.Overlay == NativeQuizOverlay.FullscreenPhoto
                && state.Prompt?.Photo is { Bytes.Length: > 0 } photo
                    ? FullPhoto(state, photo) : null,
            Dismissed = reason => controller.DismissQuizOverlay(NativeQuizOverlay.FullscreenPhoto, reason),
            Children =
            [
                new Sheet("native.quiz.details.sheet")
                {
                    Destination = state.Overlay == NativeQuizOverlay.LearningDetails
                        && state.Details is { } details ? Details(details) : null,
                    Detents = "fraction:0.7",
                    Dismissed = reason => controller.DismissQuizOverlay(NativeQuizOverlay.LearningDetails, reason),
                    Children = [WithToolbar(state, page)],
                },
            ],
        };
    }

    // Released QuizView.WithToolbarAndPhoto: the "More" menu. Mark Known is a Label with
    // checkmark.circle; "Use in a sentence" and the photo text toggle are plain text items.
    private Toolbar WithToolbar(NativeQuizState state, Element page)
    {
        var actions = new List<Element>();
        var open = state is { Phase: NativePhase.Ready, Sentence: null };
        if (state.CanMarkKnown)
            actions.Add(MenuItem("native.quiz.mark-known", Text("Vocabulary_MarkKnown"),
                "checkmark.circle", controller.MarkQuizWordKnown));
        if (open)
            actions.Add(MenuItem("native.quiz.use-in-sentence",
                Text("NativeVocabQuiz_UseInSentence"), string.Empty, controller.OpenSentenceShortcut));
        if (open && state.Prompt?.CanTogglePhotoText == true)
            actions.Add(MenuItem("native.quiz.photo-text",
                Text(state.Prompt.ShowTextWithPhoto
                    ? "VocabQuiz_HideText" : "VocabQuiz_ShowText"),
                string.Empty, controller.ToggleQuizPhotoText));
        var children = new List<Element> { page };
        // Released macOS VocabQuiz.razor:16 draws the header (and its More menu) only while no
        // answer shows, no correction is required and the sentence shortcut is closed.
        var macHeaderHidden = OperatingSystem.IsMacOS()
            && (state.Phase == NativePhase.Feedback || state.RequiresCorrection || state.Sentence is not null);
        if (actions.Count > 0 && !macHeaderHidden)
            children.Add(new ToolbarItem("native.quiz.menu.item")
            {
                Placement = "primaryAction",
                Children = [new Menu("native.quiz.menu") { Title = Text("More"), Children = [.. actions] }],
            });
        return new Toolbar("native.quiz.toolbar") { Children = [.. children] };
    }

    private Element FullPhoto(NativeQuizState state, NativeQuizPhotoAsset photo) =>
        new VStack("native.quiz.photo.screen")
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
                        new Button("native.quiz.photo.close")
                        {
                            Action = controller.CloseQuizOverlay,
                            Children = [new AppSymbol("native.quiz.photo.close.symbol") { Name = "xmark", ImageScale = AppStyle.SourceImageScale, ColorLight = Style.Appearance.Text.Light, ColorDark = Style.Appearance.Text.Dark }],
                        },
                    ],
                },
                new ByteImage("native.quiz.photo.zoom")
                {
                    Data = photo.Bytes,
                    ContentMode = "fit",
                    Zoomable = true,
                    Label = Text(state.Prompt!.PhotoAccessibilityKey),
                },
            ],
        };

    // Released QuizLearningDetailsView: one grouped Form; each field is one row.
    private Form Details(NativeQuizLearningDetails details)
    {
        var style = Style;
        var appearance = style.Appearance;
        var culture = CultureInfo.CurrentCulture;
        // Measured in the released app: the label and the value are leading-aligned.
        Element Value(string key, string value, string id) => new VStack(id)
        {
            Alignment = HorizontalAlignment.Leading,
            Children =
            [
                style.Text(id + ".label", Text(key), TextRole.Caption1, AppTextTone.Secondary),
                style.Text(id + ".value", value, TextRole.Body2Strong),
            ],
        };
        VGrid Grid(string id, int columns, params Element[] values) => new(id)
        {
            Columns = columns,
            Children = values,
        };
        var known = details.Status == LearningStatus.Known;
        var status = Text(details.Status switch
        {
            LearningStatus.Known => "VocabWordEdit_StatusKnown",
            LearningStatus.Learning => "VocabWordEdit_StatusLearning",
            _ => "VocabWordEdit_StatusUnknown",
        });
        var badgeFill = known ? appearance.Success : appearance.BootstrapSecondary;
        var rows = new List<Element>
        {
            new HStack("native.quiz.details.heading.row")
            {
                Children =
                [
                    new AppSymbol("native.quiz.details.heading.symbol") { Name = "info.circle", ImageScale = AppStyle.SourceImageScale, ColorLight = style.Appearance.Text.Light, ColorDark = style.Appearance.Text.Dark },
                    // Measured in the released app: the close button follows the title.
                    style.Text("native.quiz.details.heading", Text("VocabQuiz_LearningDetails"),
                        TextRole.Title3, heading: true),
                    new ActionButton("native.quiz.details.close")
                    {
                        Style = "plain",
                        AccessibilityText = Text("Common_Close"),
                        Action = controller.CloseQuizOverlay,
                        Children = [new AppSymbol("native.quiz.details.close.symbol") { Name = "xmark", ImageScale = AppStyle.SourceImageScale, ColorLight = style.Appearance.Text.Light, ColorDark = style.Appearance.Text.Dark }],
                    },
                ],
            },
            new Surface("native.quiz.details.status.badge")
            {
                PaddingTop = 5,
                PaddingBottom = 5,
                PaddingLeading = 10,
                PaddingTrailing = 10,
                CornerRadius = 12,
                FillLight = badgeFill.Light,
                FillDark = badgeFill.Dark,
                Children = [style.Text("native.quiz.details.status", status, TextRole.BadgeSmall,
                    color: known ? White : appearance.OnBootstrapSecondary)],
            },
            Grid("native.quiz.details.metrics", 3,
                Value("NativeVocabQuiz_Details_TotalAttempts",
                    details.TotalAttempts.ToString(culture), "native.quiz.details.total-attempts"),
                Value("NativeVocabQuiz_Details_CorrectAttempts",
                    details.CorrectAttempts.ToString(culture), "native.quiz.details.correct-attempts"),
                Value("Accuracy", details.Accuracy.ToString("P0", culture), "native.quiz.details.accuracy"),
                Value("NativeVocabQuiz_Details_CurrentStreak",
                    details.CurrentStreak.ToString("F1", culture), "native.quiz.details.current-streak"),
                Value("NativeVocabQuiz_Details_ProductionInStreak",
                    $"{details.ProductionInStreak} / 2", "native.quiz.details.production"),
                Value("NativeVocabQuiz_Details_EffectiveStreak",
                    details.EffectiveStreak.ToString("F1", culture), "native.quiz.details.effective-streak"),
                Value("NativeVocabQuiz_Details_MasteryScore",
                    details.MasteryScore.ToString("P0", culture), "native.quiz.details.mastery")),
            new Divider("native.quiz.details.srs.divider"),
            style.Text("native.quiz.details.srs.title", Text("NativeVocabQuiz_Details_SrsSchedule"),
                TextRole.Body2Strong),
            Grid("native.quiz.details.srs", 2,
                Value("VocabWordEdit_NextReviewLabel",
                    details.NextReviewDate?.ToLocalTime().ToString("d", culture) ?? Text("NotScheduled"),
                    "native.quiz.details.next-review"),
                Value("NativeVocabQuiz_Details_ReviewInterval",
                    string.Format(culture, Text("NativeVocabQuiz_Details_Days"), details.ReviewInterval),
                    "native.quiz.details.interval"),
                Value("NativeVocabQuiz_Details_EaseFactor",
                    details.EaseFactor.ToString("F2", culture), "native.quiz.details.ease"),
                Value("NativeVocabQuiz_Details_IsDueForReview",
                    Text(details.IsDueForReview ? "Yes" : "No"), "native.quiz.details.due")),
            new Divider("native.quiz.details.context.divider"),
            style.Text("native.quiz.details.context.title", Text("NativeVocabQuiz_Details_QuizContext"),
                TextRole.Body2Strong),
            Grid("native.quiz.details.context", 2,
                Value("NativeVocabQuiz_Details_QuizMode", Text(details.Mode == "Text"
                    ? "NativeVocabQuiz_Details_TextMode"
                    : "NativeVocabQuiz_Details_MultipleChoiceMode"), "native.quiz.details.mode"),
                Value("NativeVocabQuiz_Details_DueOnly", Text(details.DueOnly ? "Yes" : "No"),
                    "native.quiz.details.due-only")),
            Value("NativeVocabQuiz_Details_WhyMode", Text(details.WhyModeKey),
                "native.quiz.details.why-mode"),
        };
        if (details.WhyModeKey == "NativeVocabQuiz_ModeFocusRecognition")
            rows.Add(Value("NativeVocabQuiz_Details_RecognitionDemonstrations",
                $"{details.RecognitionDemonstrations}/3",
                "native.quiz.details.recognition-demonstrations"));
        return new Form("native.quiz.details.screen")
        {
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            RowBackgroundLight = AppColors.Card.Light,
            RowBackgroundDark = AppColors.Card.Dark,
            Children = [new Section("native.quiz.details.section") { Children = [.. rows] }],
        };
    }

    // Released QuizView error notice: the empty or error message, compact, without a Go back.
    private Element Notice(NativeQuizState state, string error)
    {
        var id = state.Phase == NativePhase.Empty && error == NativeText.QuizNoFreshWords
            ? "native.quiz.no-fresh-words" : "native.quiz.error";
        return state.Phase == NativePhase.Empty
            ? Style.Text(id, Text(error), TextRole.Body1, AppTextTone.Secondary)
            : Style.InlineMessage(id, Text(error), NativeMessageKind.Error, Text, compact: true);
    }

    private Surface Resume(NativeQuizState state)
    {
        var children = new List<Element>
        {
            Style.Text("native.quiz.resume.prompt", Text("VocabQuiz_ResumePrompt"), TextRole.Title1,
                heading: true),
        };
        if (state.ErrorKey is null)
            children.Add(Style.Button("native.quiz.resume.continue", Text(NativeText.Resume),
                controller.ResumeQuiz, enabled: !controller.IsBusy));
        children.Add(Style.Button("native.quiz.start-fresh", Text(NativeText.StartFresh),
            controller.StartFreshQuiz, AppButtonRole.Secondary, enabled: !controller.IsBusy));
        return Style.Card(NativeAccess.QuizResume, [.. children], spacing: LayoutMetrics.PageGap,
            padding: LayoutMetrics.LargeCardInset, maxWidth: 520);
    }

    // Issue 810: 500 pt on a phone, 640 pt from 768 effective points (iPad).
    private double QuizColumn => NativeAdaptiveLayout.QuizColumnWidth(Style.ViewportWidth, Style.TextScale);

    private static Surface Centered(string key, Element child, double maxWidth) => new(key)
    {
        Alignment = "center",
        FlexibleWidth = true,
        MaxWidth = maxWidth,
        FrameAlignment = "center",
        Children = [child],
    };

    // Released QuizQuestionView.QuizPromptIconButton: an icon-only 44-point circle.
    private ActionButton PromptCircle(string id, string symbol, string label, Action action, bool enabled = true)
    {
        var appearance = Style.Appearance;
        var fill = appearance.BootstrapOutlineSecondaryFill;
        var border = appearance.BootstrapButtonBorder;
        var ink = appearance.SecondaryText;
        return new ActionButton(id)
        {
            Style = "plain",
            AccessibilityText = label,
            IsEnabled = enabled,
            Action = action,
            Children =
            [
                new AppCircle(id + ".circle")
                {
                    Diameter = LayoutMetrics.QuizPromptButtonDiameter,
                    FillLight = fill?.Light ?? string.Empty,
                    FillDark = fill?.Dark ?? string.Empty,
                    BorderLight = border.Light,
                    BorderDark = border.Dark,
                    BorderWidth = appearance.BootstrapBaseButtonBorderWidth,
                    Children =
                    [
                        new AppSymbol(id + ".symbol")
                        {
                            Name = symbol,
                            ColorLight = ink.Light,
                            ColorDark = ink.Dark,
                            Size = LayoutMetrics.QuizPromptSymbolBaseSize * appearance.Selection.FontScale,
                            AccessibilityHidden = true,
                        },
                    ],
                },
            ],
        };
    }

    private void Question(List<Element> items, NativeQuizState state)
    {
        var style = Style;
        var prompt = state.Prompt!;
        var busy = controller.IsBusy;
        var promptText = prompt.ShowWrittenPrompt && prompt.PromptText is { Length: > 0 } written
            ? written.Trim()
            : Text(prompt.CanPlayPromptAudio && prompt.ShowPhoto
                ? "VocabQuiz_ListenLookAnswer"
                : prompt.ShowPhoto ? "VocabQuiz_LookAndAnswer" : "VocabQuiz_ListenAndAnswer");
        items.Add(Centered(NativeAccess.QuizQuestion + ".frame",
            style.Text(NativeAccess.QuizQuestion, promptText, TextRole.QuizPrompt, AppTextTone.Primary),
            QuizColumn));
        var open = state.Phase is NativePhase.Ready or NativePhase.Feedback;
        var actions = new List<Element>();
        if (prompt.CanPlayPromptAudio)
            actions.Add(PromptCircle("native.quiz.play-prompt", "speaker.wave.2",
                Text("VocabWordEdit_PlayAudio"), controller.PlayQuizPrompt));
        if (open)
            actions.Add(PromptCircle(NativeAccess.QuizDetails, "info.circle",
                Text("VocabQuiz_LearningDetails"), controller.OpenQuizDetails, !busy));
        if (prompt.Photo is not null && (prompt.PhotoRequested || prompt.ShowPhoto || prompt.CanTogglePhoto))
            actions.Add(PromptCircle("native.quiz.photo.toggle", prompt.ShowPhoto ? "eye.slash" : "photo",
                Text(prompt.ShowPhoto ? "NativeVocabQuiz_HideImage" : "NativeVocabQuiz_ShowImage"),
                controller.ToggleQuizPhoto, !busy));
        if (prompt.IsTargetLanguagePrompt && state.CanShowSentenceHints && open)
            actions.Add(PromptCircle("native.quiz.hints.toggle",
                state.SentenceHintsExpanded ? "text.quote" : "quote.bubble",
                Text(state.SentenceHintWriting ? "VocabQuiz_SampleSentenceWriting"
                    : state.SentenceHintsExpanded ? "VocabQuiz_HideSampleSentences" : "VocabQuiz_ShowSampleSentences"),
                controller.ToggleQuizSentenceHints, !busy && !state.SentenceHintWriting));
        if (actions.Count > 0)
            items.Add(new Surface("native.quiz.prompt.actions.frame")
            {
                FlexibleWidth = true,
                FrameAlignment = "center",
                Children = [new Surface("native.quiz.prompt.actions")
                {
                    Axis = "horizontal",
                    Spacing = LayoutMetrics.PageGap,
                    Children = [.. actions],
                }],
            });
        if (open && prompt.PhotoRequested && prompt.Photo is { Bytes.Length: > 0 } photo
            && state.TurnId is { } turnId)
        {
            items.Add(Centered("native.quiz.photo.thumbnail.frame", new ActionButton("native.quiz.photo.thumbnail")
            {
                Style = "plain",
                IsEnabled = !busy && prompt.ShowPhoto,
                Action = controller.OpenQuizPhoto,
                Children =
                [
                    new ByteImage("native.quiz.photo.image")
                    {
                        Data = photo.Bytes,
                        ContentMode = "fit",
                        Height = 160,
                        Label = Text(prompt.PhotoAccessibilityKey),
                    },
                ],
            }, 0));
            controller.QuizPhotoShown(turnId);
        }
        if (state.SentenceHintWriting && open)
        {
            var ink = style.AlertColors(NativeMessageKind.Info).Text;
            items.Add(Centered("native.quiz.hints.writing.frame", style.AlertPanel("native.quiz.hints.writing",
                [
                    new Surface("native.quiz.hints.writing.row")
                    {
                        Axis = "horizontal",
                        Spacing = LayoutMetrics.ItemGap,
                        Alignment = "center",
                        Children =
                        [
                            new Progress("native.quiz.hints.writing.spinner")
                            {
                                Title = string.Empty,
                                AccessibilityText = Text("VocabQuiz_SampleSentenceWriting"),
                            },
                            style.Text("native.quiz.hints.writing.text", Text("VocabQuiz_SampleSentenceWriting"),
                                TextRole.Body2, color: ink),
                        ],
                    },
                ], NativeMessageKind.Info, compact: true), 560));
        }
        else if (state.SentenceHintFailed && open)
        {
            var ink = style.AlertColors(NativeMessageKind.Warning).Text;
            items.Add(Centered("native.quiz.hints.failed.frame", style.AlertPanel("native.quiz.hints.failed",
                [
                    style.Text("native.quiz.hints.failed.text", Text("VocabQuiz_SampleSentenceFailed"),
                        TextRole.Body2, color: ink),
                    style.Button("native.quiz.hints.retry", Text(NativeText.Retry),
                        controller.ToggleQuizSentenceHints, AppButtonRole.Secondary, enabled: !busy,
                        compact: true),
                ], NativeMessageKind.Warning, compact: true, spacing: LayoutMetrics.ItemGap), 560));
        }
        else if (state.SentenceHintsExpanded && !state.SentenceHints.IsDefaultOrEmpty)
        {
            var ink = style.AlertColors(NativeMessageKind.Info).Text;
            var hints = new List<Element>
            {
                style.Text("native.quiz.hints.label", Text("VocabQuiz_SampleSentencesLabel"),
                    TextRole.Body2Strong, color: ink),
            };
            foreach (var hint in state.SentenceHints)
                hints.Add(style.Text($"native.quiz.hints.sentence.{hint.ExampleSentenceId}",
                    hint.TargetSentence, TextRole.Body2, color: ink));
            items.Add(Centered("native.quiz.hints.frame", style.AlertPanel("native.quiz.hints.panel", [.. hints],
                NativeMessageKind.Info, compact: true, spacing: LayoutMetrics.ItemGap), 560));
        }
        if (state.Phase == NativePhase.Feedback && state.AnswerWasCorrect == true
            && state.FeedbackMnemonicText is { Length: > 0 } mnemonic)
        {
            var ink = style.AlertColors(NativeMessageKind.Info).Text;
            items.Add(Centered("native.quiz.feedback.mnemonic.frame", style.AlertPanel(
                "native.quiz.feedback.mnemonic",
                [
                    new Surface("native.quiz.feedback.mnemonic.row")
                    {
                        Axis = "horizontal",
                        Spacing = 4,
                        Alignment = "top",
                        Children =
                        [
                            style.Text("native.quiz.feedback.mnemonic.label", Text(NativeText.QuizMnemonic) + ":",
                                TextRole.Body2Strong, color: ink),
                            style.Text("native.quiz.feedback.mnemonic.text", mnemonic, TextRole.Body2, color: ink),
                        ],
                    },
                ], NativeMessageKind.Info, compact: true), 560));
        }

        var audioChoices = state.Mode == "MultipleChoice" && !prompt.IsTargetLanguagePrompt
            && state.CanPlayAnswerAudio;
        var choicesShowResult = state.Mode == "MultipleChoice" && !state.Choices.IsDefault
            && state.Choices.Any(choice => IsCorrectChoice(state, choice.Text));
        var bannerGivesAnswer = state.Mode == "Text" && state.AnswerWasCorrect != true;
        // Released macOS (VocabQuiz.razor:363-376) shows the answer and the alert over the
        // colored rows; released iOS (QuizQuestionView.cs:173-192) lets the rows carry the result.
        var rowsReplaceFeedback = choicesShowResult && !OperatingSystem.IsMacOS();
        if (state.Phase == NativePhase.Feedback && (!rowsReplaceFeedback || audioChoices) && !bannerGivesAnswer
            && state.CorrectAnswerAfterGrading is { Length: > 0 } correctAnswer)
            items.Add(Centered("native.quiz.correct-answer.frame", style.Text("native.quiz.correct-answer",
                correctAnswer.Trim(), TextRole.Title2), QuizColumn));
        if (state.Phase == NativePhase.Feedback && !rowsReplaceFeedback)
        {
            var kind = state.AnswerWasCorrect == true ? NativeMessageKind.Success : NativeMessageKind.Error;
            items.Add(Centered(NativeAccess.QuizFeedback + ".frame", style.AlertPanel(NativeAccess.QuizFeedback,
                [style.Text(NativeAccess.QuizFeedback + ".text", FeedbackStatus(state), TextRole.DefaultBody,
                    color: style.AlertColors(kind).Text)], kind, compact: true,
                centered: OperatingSystem.IsMacOS()), QuizColumn));
        }

        if (state.Mode == "MultipleChoice" && !state.Choices.IsDefaultOrEmpty)
            Choices(items, state, audioChoices, choicesShowResult);
        else if (state.Mode == "Text")
            TextAnswer(items, state);

        if (state.Phase == NativePhase.Feedback && !state.RequiresCorrection)
            items.Add(AppStyle.CenteredRow("native.quiz.next.frame", QuizPrimary("native.quiz.next",
                Text(NativeText.QuizNext), "chevron.right", leadingSymbol: false, controller.NextQuizTurn,
                !busy)));
    }

    private void Choices(List<Element> items, NativeQuizState state, bool audioChoices, bool choicesShowResult)
    {
        var busy = controller.IsBusy;
        // Issue 757: hidden options keep their tiles (the layout does not jump) with the text
        // unseen and unread; Show answers, or a tap on a tile, shows them. The runtime has no
        // blur modifier, so the text is hidden outright.
        var hidden = state.ChoicesHidden && state.Phase == NativePhase.Ready;
        if (hidden)
            items.Add(AppStyle.CenteredRow("native.quiz.choices.reveal.frame", QuizPrimary(
                "native.quiz.choices.reveal", Text("NativeVocabQuiz_ShowChoices"), "eye",
                leadingSymbol: true, controller.RevealQuizChoices, !busy)));
        var rows = hidden ? new List<Element>() : items;
        // Issue 810: four short text options at iPad width sit in a 2x2 grid; ids keep their order.
        var grid = NativeAdaptiveLayout.QuizOptionsAsGrid(Style.ViewportWidth, Style.TextScale,
            [.. state.Choices.Select(choice => choice.Text)], audioChoices);
        var gridTiles = new List<Element>();
        for (var index = 0; index < state.Choices.Length; index++)
        {
            var optionIndex = index;
            var choice = state.Choices[index];
            var answered = state.Phase is NativePhase.Feedback or NativePhase.Error;
            var correct = answered && IsCorrectChoice(state, choice.Text);
            var wrong = answered && !correct && string.Equals(choice.Text, state.SelectedAnswer,
                StringComparison.OrdinalIgnoreCase);
            var letter = ((char)('A' + index)).ToString();
            var id = $"{NativeAccess.QuizChoice}.{index}";
            var label = audioChoices
                ? Format("NativeVocabQuiz_ChooseChoice", letter)
                    + (correct ? $", {Text(NativeText.QuizCorrect)}" : wrong ? $", {Text(NativeText.QuizIncorrect)}" : string.Empty)
                : string.Empty;
            var tile = Choice(id, audioChoices ? letter : choice.Text, correct, wrong,
                hidden ? !busy : state.Phase == NativePhase.Ready && state.CanSubmit && !busy,
                hidden ? controller.RevealQuizChoices : () => controller.SelectQuizChoice(choice.Text), label,
                index == 0 && state.Phase == NativePhase.Feedback && choicesShowResult
                    ? FeedbackStatus(state) : string.Empty, hidden);
            if (grid)
            {
                gridTiles.Add(tile);
                continue;
            }
            if (!audioChoices || hidden)
            {
                rows.Add(tile);
                continue;
            }
            items.Add(new Surface($"{id}.option")
            {
                Axis = "horizontal",
                Spacing = LayoutMetrics.ItemGap,
                FlexibleWidth = true,
                MaxWidth = QuizColumn,
                FrameAlignment = "center",
                Children =
                [
                    new ActionButton($"native.quiz.choice.audio.{index}")
                    {
                        Style = "bordered",
                        Symbol = "speaker.wave.2",
                        AccessibilityText = Format("NativeVocabQuiz_PlayChoice", letter),
                        MinHeight = LayoutMetrics.MinimumTouchHeight,
                        IsEnabled = !busy && state.Phase is NativePhase.Ready or NativePhase.Feedback,
                        Action = () => controller.PlayQuizChoiceAudio(optionIndex),
                    },
                    tile,
                ],
            });
        }
        for (var row = 0; row * 2 < gridTiles.Count; row++)
            rows.Add(new Surface($"native.quiz.choices.grid.{row}")
            {
                Axis = "horizontal",
                Spacing = LayoutMetrics.ItemGap,
                FlexibleWidth = true,
                MaxWidth = QuizColumn,
                FrameAlignment = "center",
                Children = [gridTiles[row * 2], gridTiles[row * 2 + 1]],
            });
        if (hidden)
            items.Add(new Group("native.quiz.choices.hidden") { AccessibilityHidden = true, Children = rows.ToArray() });
    }

    // Released QuizQuestionView.QuizChoice: a bordered tile at the theme radius with a Title3
    // answer; a graded tile fills Success or Danger with white text and its result mark.
    // The width of checkmark.circle.fill at the body size.
    private const double MarkDiameter = 20;

    private ActionButton Choice(string id, string answer, bool correct, bool wrong, bool enabled, Action select,
        string label, string announcement, bool hidden = false)
    {
        var style = Style;
        var appearance = style.Appearance;
        var graded = correct || wrong;
        var fill = correct ? appearance.Success : wrong ? appearance.Danger : appearance.BodyBackground;
        var border = graded ? fill : appearance.BootstrapButtonBorder;
        return new ActionButton(id)
        {
            Style = "bootstrap",
            Action = select,
            IsEnabled = enabled,
            AccessibilityText = label,
            Announcement = announcement,
            FlexibleWidth = true,
            MaxWidth = QuizColumn,
            FrameAlignment = "center",
            MinHeight = LayoutMetrics.MinimumTouchHeight,
            PaddingTop = 16,
            PaddingBottom = 16,
            PaddingLeading = 16,
            PaddingTrailing = 16,
            CornerRadius = appearance.BootstrapRadius,
            FillLight = fill.Light,
            FillDark = fill.Dark,
            BorderLight = border.Light,
            BorderDark = border.Dark,
            BorderWidth = 1,
            DisabledOpacity = 1,
            Children = [OperatingSystem.IsMacOS() ? MacChoiceLabel(id, answer, graded, hidden) : new HStack(id + ".label")
            {
                Spacing = LayoutMetrics.ItemGap,
                Children =
                [
                    // Released: title.WithFlexibleWidth(), then the mark. A Spacer here let the
                    // runtime split the row, so a short answer wrapped at half width.
                    new Surface(id + ".title")
                    {
                        FlexibleWidth = true,
                        FrameAlignment = "leading",
                        Alignment = "leading",
                        Opacity = hidden ? 0 : 1,
                        Children =
                        [
                            style.Text(id + ".text", answer.Trim(), TextRole.Title3,
                                color: graded ? White : null),
                        ],
                    },
                    // The mark keeps its place on every tile, so grading does not move the text.
                    // The released app hides the mark until the tile is graded (WithHidden).
                    graded
                        ? AppStyle.Glyph(id + ".mark", wrong ? "xmark.circle.fill" : "checkmark.circle.fill",
                            new ColorPair("#FFFFFF", "#FFFFFF"), imageScale: AppStyle.SourceImageScale)
                        : new AppCircle(id + ".mark.space")
                        {
                            Diameter = MarkDiameter,
                            AccessibilityHidden = true,
                        },
                ],
            }],
        };
    }

    // Released macOS VocabQuiz.razor:425-445: a .btn row with the answer centered and no result
    // mark; the Success or Danger fill alone carries the grade.
    private Element MacChoiceLabel(string id, string answer, bool graded, bool hidden) =>
        new Surface(id + ".title")
        {
            Opacity = hidden ? 0 : 1,
            FlexibleWidth = true,
            FrameAlignment = "center",
            Alignment = "center",
            Children =
            [
                ((Element)Style.Text(id + ".text", answer.Trim(), TextRole.Title3,
                    color: graded ? White : null)).MultilineTextAlignment(TextAlignment.Center),
            ],
        };

    // Released SourceUiStyle.QuizPrimaryButton: a Primary button with 48 points each side
    // (ordinary padding at the accessibility text sizes) and a glyph at 4 points from the title.
    private ActionButton QuizPrimary(string id, string title, string symbol, bool leadingSymbol, Action action,
        bool enabled, bool customAvailability = false)
    {
        var style = Style;
        var appearance = style.Appearance;
        var metrics = Typography.For(TextRole.Button, style.ViewportWidth, 1,
            appearance.Selection.ThemeId);
        var horizontal = style.DynamicType >= AccessibilityDynamicType
            ? ThemeAppearance.BootstrapCustomButtonHorizontalPadding(style.ViewportWidth) : 48;
        var hardShadow = appearance.Selection.ThemeId == "brite";
        Element glyph = new Symbol(id + ".symbol") { Name = symbol, AccessibilityHidden = true };
        Element words = new Text(id + ".title") { Value = title };
        return new ActionButton(id)
        {
            Style = "bootstrap",
            AccessibilityText = title,
            IsEnabled = enabled,
            Action = action,
            FrameAlignment = "center",
            MinHeight = LayoutMetrics.MinimumTouchHeight,
            PaddingTop = 10,
            PaddingBottom = 10,
            PaddingLeading = horizontal,
            PaddingTrailing = horizontal,
            CornerRadius = appearance.BootstrapRadius,
            FillLight = appearance.Primary.Light,
            FillDark = appearance.Primary.Dark,
            BorderLight = appearance.Primary.Light,
            BorderDark = appearance.Primary.Dark,
            BorderWidth = appearance.BootstrapBaseButtonBorderWidth,
            ForegroundLight = appearance.OnPrimary.Light,
            ForegroundDark = appearance.OnPrimary.Dark,
            // Released SetCustomButtonAvailability: disabled, a clear fill with the text colour.
            DisabledFillLight = customAvailability ? "#00000000" : string.Empty,
            DisabledFillDark = customAvailability ? "#00000000" : string.Empty,
            DisabledBorderLight = customAvailability ? appearance.Text.Light : string.Empty,
            DisabledBorderDark = customAvailability ? appearance.Text.Dark : string.Empty,
            DisabledForegroundLight = customAvailability ? appearance.Text.Light : string.Empty,
            DisabledForegroundDark = customAvailability ? appearance.Text.Dark : string.Empty,
            DisabledOpacity = 0.65,
            ShadowColorLight = hardShadow ? "#000000" : string.Empty,
            ShadowColorDark = hardShadow ? "#000000" : string.Empty,
            ShadowOpacity = hardShadow ? 1 : 0,
            ShadowX = hardShadow ? 3 : 0,
            ShadowY = hardShadow ? 3 : 0,
            FontSize = metrics.Size * style.TextScale,
            FontWeight = appearance.FontWeight(metrics.Weight),
            FontName = appearance.FontPostScriptName(metrics.Weight) ?? string.Empty,
            LineHeight = metrics.LineHeight,
            Children = [new HStack(id + ".label")
            {
                Spacing = 4,
                Children = leadingSymbol ? [glyph, words] : [words, glyph],
            }],
        };
    }

    private void TextAnswer(List<Element> items, NativeQuizState state)
    {
        var correcting = state.RequiresCorrection;
        var busy = controller.IsBusy;
        var answer = controller.QuizAnswer;
        // The field stays enabled through a busy action (Submit being graded, the prompt playing):
        // a disabled field gives up the keyboard, and a wrong answer's correction would raise it
        // again. Only Submit dims; the controller refuses a second action while one runs.
        var displayed = state.Phase == NativePhase.Feedback && !correcting
            ? controller.QuizCorrectionCompleted ? answer : state.SelectedAnswer ?? answer : answer;
        items.Add(Centered(NativeAccess.QuizAnswer + ".frame", Style.InputBox(NativeAccess.QuizAnswer + ".box",
            ActivityParts.Field(NativeAccess.QuizAnswer,
                Text(correcting ? NativeText.CorrectionRequired : NativeText.AnswerRequired),
                displayed, controller.ChangeQuizAnswer,
                correcting ? controller.SubmitQuizCorrection : controller.SubmitQuizText,
                correcting || state.Phase == NativePhase.Ready && state.CanSubmit,
                focused: false, focusChanged: _ => { })), QuizColumn));
        if (state.Phase != NativePhase.Ready && !correcting)
            return;
        var submit = QuizPrimary(correcting ? "native.quiz.correction" : "native.quiz.submit",
            Text("VocabQuiz_SubmitAnswer"), "checkmark", leadingSymbol: true,
            correcting ? controller.SubmitQuizCorrection : controller.SubmitQuizText,
            !busy && (correcting || state.CanSubmit) && !string.IsNullOrWhiteSpace(answer),
            customAvailability: true);
        var row = new List<Element> { submit };
        if (correcting)
            row.Add(Override());
        // Released: the row stacks when the two buttons do not fit one line (WithStackingWhenTooWide).
        // Next has no measured stack, so the accessibility text sizes stack it.
        var stacked = correcting && Style.DynamicType >= AccessibilityDynamicType;
        items.Add(new Surface("native.quiz.submit.row.frame")
        {
            FlexibleWidth = true,
            FrameAlignment = "center",
            Children = [new Surface("native.quiz.submit.row")
            {
                Axis = stacked ? "vertical" : "horizontal",
                Spacing = LayoutMetrics.ItemGap,
                Alignment = "center",
                Children = [.. row],
            }],
        });
    }

    // Released SuccessOutlineSmallButton "I was correct": the success border and ink, 4-point
    // label padding, with a leading checkmark 4 points from the title.
    private ActionButton Override()
    {
        var appearance = Style.Appearance;
        var success = appearance.Success;
        var horizontal = appearance.BootstrapSmallButtonHorizontalPadding(Style.ViewportWidth);
        return new ActionButton("native.quiz.override")
        {
            Title = Text(NativeText.QuizOverride),
            Symbol = "checkmark",
            IconSpacing = 4,
            ImageScale = AppStyle.SourceImageScale,
            Style = "bootstrap",
            IsEnabled = !controller.IsBusy,
            Action = controller.OverrideQuizAsCorrect,
            MinHeight = LayoutMetrics.MinimumTouchHeight,
            PaddingTop = 4,
            PaddingBottom = 4,
            PaddingLeading = horizontal,
            PaddingTrailing = horizontal,
            CornerRadius = appearance.BootstrapRadius,
            FillLight = "#00000000",
            FillDark = "#00000000",
            BorderLight = success.Light,
            BorderDark = success.Dark,
            BorderWidth = appearance.BootstrapBaseButtonBorderWidth,
            ForegroundLight = success.Light,
            ForegroundDark = success.Dark,
            DisabledOpacity = 0.65,
        };
    }

    private static bool IsCorrectChoice(NativeQuizState state, string answer) =>
        string.Equals(answer, state.CorrectAnswerAfterGrading, StringComparison.OrdinalIgnoreCase);

    private static string FeedbackStatus(NativeQuizState state) =>
        state.CompleteForm is { Length: > 0 } fullForm && state.AnswerWasCorrect == true
            ? Format("NativeVocabQuiz_FuzzyFeedback", fullForm)
            : state.AnswerWasCorrect == true
                ? Text("NativeVocabQuiz_CorrectFeedback")
                : state.CorrectAnswerAfterGrading is { Length: > 0 } solution
                    ? Format("NativeVocabQuiz_IncorrectFeedback", solution.Trim())
                    : Text(NativeText.QuizIncorrect);

    // Released QuizSentenceView: one card with the header, the editor and the grade button,
    // then the graded results.
    private Surface Sentence(NativeQuizState state)
    {
        var style = Style;
        var sentence = state.Sentence!;
        var results = state.SentenceResults;
        var graded = !results.IsDefaultOrEmpty && !results.All(result => result.GradeUnavailable);
        var submitting = state.IsSentenceSubmitting || controller.IsBusy;
        var headerButton = graded
            ? style.Button("native.quiz.sentence.continue", Text("VocabQuiz_ContinueQuiz"),
                controller.ContinueAfterSentence, AppButtonRole.Secondary, enabled: !submitting)
            : style.Button("native.quiz.sentence.cancel", Text("Common_Cancel"),
                controller.CancelSentence, AppButtonRole.Secondary, enabled: !state.IsSentenceSubmitting);
        // Released: the header stacks under 368 effective points (adaptive HStack).
        var wide = NativeAdaptiveLayout.EffectiveWidth(style.ViewportWidth, style.TextScale) >= 368;
        var children = new List<Element>
        {
            new Surface("native.quiz.sentence.header")
            {
                Axis = wide ? "horizontal" : "vertical",
                Spacing = LayoutMetrics.ItemGap,
                FlexibleWidth = true,
                Alignment = wide ? "center" : "leading",
                Children =
                [
                    new Surface("native.quiz.sentence.heading")
                    {
                        Spacing = 2,
                        Alignment = "leading",
                        FlexibleWidth = wide,
                        Children =
                        [
                            style.Text("native.quiz.sentence.title", Text("VocabQuiz_SentenceShortcut"),
                                TextRole.Caption1, AppTextTone.Primary),
                            style.Text("native.quiz.sentence.target-term", sentence.TargetLanguageTerm,
                                TextRole.Title2, AppTextTone.Primary),
                        ],
                    },
                    headerButton,
                ],
            },
            style.Text("native.quiz.sentence.instruction",
                Format(sentence.InstructionKey, sentence.TargetLanguageTerm), TextRole.Body1),
            style.Text("native.quiz.sentence.only-meaningful", Text("VocabQuiz_OnlyMeaningful"),
                TextRole.Body2, AppTextTone.Secondary),
            style.InputBox(sentence.AccessibilityId + ".box", new TextEditor(sentence.AccessibilityId)
            {
                AccessibilityText = Text("VocabQuiz_SentenceShortcut"),
                Placeholder = Format("VocabQuiz_SentencePlaceholder", sentence.TargetLanguageTerm),
                Value = controller.SentenceInput,
                Changed = controller.ChangeSentenceInput,
                IsEnabled = !submitting,
                MinHeight = 140,
                HidesBackground = true,
                PlaceholderColorLight = AppColors.Tertiary.Light,
                PlaceholderColorDark = AppColors.Tertiary.Dark,
            }),
            style.Text("native.quiz.sentence.separate", Text("VocabQuiz_SeparateMultiple"),
                TextRole.Caption1, AppTextTone.Secondary),
            style.Button("native.quiz.sentence.grade",
                Text(submitting ? "Common_Loading" : state.SentenceGradeButtonIsRetry ? NativeText.Retry : "VocabQuiz_GradeSentences"),
                controller.SubmitSentence,
                enabled: !submitting && !string.IsNullOrWhiteSpace(controller.SentenceInput)),
        };
        for (var index = 0; index < (results.IsDefault ? 0 : results.Length); index++)
            children.Add(SentenceResult(index, results[index], sentence.TargetLanguageTerm));
        return style.Card("native.quiz.sentence.screen", [.. children], spacing: LayoutMetrics.PageGap,
            padding: LayoutMetrics.LargeCardInset, maxWidth: 720);
    }

    private Element SentenceResult(int index, VocabQuizSentenceGrade result, string term)
    {
        var style = Style;
        var id = $"native.quiz.sentence.result.{index}";
        var verified = result.HasVerifiedTargetUse && result.TargetUsedForm is { Length: > 0 }
            && !result.GradeUnavailable;
        var kind = result.GradeUnavailable ? NativeMessageKind.Warning
            : result.UsageCorrect ? NativeMessageKind.Success : NativeMessageKind.Error;
        var ink = style.AlertColors(kind).Text;
        var rows = new List<Element>
        {
            style.Text(id + ".sentence", result.Sentence, TextRole.Body1Bold, color: ink),
            style.Text(id + ".status", Text(result.GradeUnavailable ? NativeText.SentenceGradeUnavailable
                : result.UsageCorrect ? "VocabQuiz_CountsTowardMastery" : "VocabQuiz_NeedsAnotherTry"),
                TextRole.Body2, color: ink),
        };
        if (!result.GradeUnavailable)
        {
            rows.Add(style.Text(id + ".usage", $"{Text("VocabQuiz_TargetWordFeedback")} " + (verified
                ? result.UsageExplanation : Format(NativeText.SentenceTargetUnconfirmed, term)),
                TextRole.Body2, color: ink));
            if (result.Accuracy is { } accuracy && result.Fluency is { } fluency)
                rows.Add(style.Text(id + ".scores",
                    $"{Text("Common_Accuracy")}: {accuracy:F0}% · {Text("Writing_Fluency")}: {fluency:F0}%",
                    TextRole.Body2, color: ink));
            if (result.RecommendedSentence is { Length: > 0 } suggested)
                rows.Add(style.Text(id + ".suggested", $"{Text("Common_Suggested")} {suggested}",
                    TextRole.Body2, color: ink));
        }
        return style.AlertPanel(id, [.. rows], kind, compact: true);
    }

    // Released QuizSummaryView: the title row, the results card and a docked footer.
    private Element? Summary(List<Element> items, NativeQuizState state)
    {
        var style = Style;
        var appearance = style.Appearance;
        items.Add(Centered("native.quiz.summary.title.frame", new HStack("native.quiz.summary.title.row")
        {
            Children =
            [
                new AppSymbol("native.quiz.summary.title.symbol") { Name = "book.closed", ImageScale = AppStyle.SourceImageScale, ColorLight = style.Appearance.Text.Light, ColorDark = style.Appearance.Text.Dark },
                style.Text("native.quiz.summary.title", Text(NativeText.QuizSummary), TextRole.Title1,
                    heading: true),
            ],
        }, 500));
        var summary = new List<Element>();
        if (state.AllWordsKnown)
            summary.Add(style.Text("native.quiz.summary.all-known", Text(NativeText.QuizAllKnown),
                TextRole.Body1));
        else
        {
            Element[] stats =
            [
                Statistic("correct", state.CorrectCount, NativeText.QuizCorrect, true),
                Statistic("total", state.TotalTurns, "VocabQuiz_Total", false),
                Statistic("mastered", state.WordsMastered, "VocabQuiz_Mastered", true),
                Statistic("rounds", state.RoundsCompleted, "VocabQuiz_Rounds", false),
            ];
            // Four columns in one row leave each label a quarter of the width; at the
            // accessibility text sizes that breaks "Correct" mid-word (issue 801), so each
            // stat takes the full width in a column of its own.
            summary.Add(style.DynamicType >= AccessibilityDynamicType
                ? new Surface("native.quiz.summary.stats")
                {
                    Spacing = LayoutMetrics.ItemGap,
                    FlexibleWidth = true,
                    Alignment = "center",
                    Children = stats,
                }
                : new HStack("native.quiz.summary.stats") { Children = stats });
        }
        if (state.NoWordsLeft)
            summary.Add(style.Text("native.quiz.summary.no-words-left", Text(NativeText.QuizNoWordsLeft),
                TextRole.Body1));
        var results = state.Results.IsDefault ? [] : state.Results;
        for (var index = 0; index < results.Length; index++)
        {
            var result = results[index];
            var id = $"{NativeAccess.QuizSummaryResult}.{index}";
            var positive = result.MarkedKnown || result.WasCorrect;
            var status = result.MarkedKnown ? "Vocabulary_Known"
                : result.WasCorrect
                    ? result.ReadyToRotateOut ? "VocabQuiz_Mastered" : NativeText.QuizCorrect
                    : NativeText.QuizIncorrect;
            var ink = positive ? appearance.Success : appearance.Danger;
            var statusSymbol = new AppSymbol($"{id}.status")
            {
                Name = result.MarkedKnown ? "checkmark.seal"
                    : result.WasCorrect
                        ? result.ReadyToRotateOut ? "checkmark.circle.fill" : "checkmark.circle"
                        : "xmark.circle",
                ColorLight = ink.Light,
                ColorDark = ink.Dark,
                ImageScale = AppStyle.SourceImageScale,
                AccessibilityText = Text(status),
            };
            var word = style.Text($"{id}.word", result.TargetLanguageTerm.Trim(), TextRole.Body1Bold,
                AppTextTone.Primary);
            var arrow = style.Text($"{id}.arrow", "→", TextRole.Body1, AppTextTone.Secondary);
            var meaning = style.Text($"{id}.meaning", result.NativeLanguageTerm.Trim(), TextRole.Body1);
            // Released: a plain HStack (default spacing) padded 4 top and bottom. At the
            // accessibility text sizes one line leaves the meaning a letter of width (issue 788),
            // so the word and arrow keep a line and the meaning wraps by word beneath them.
            summary.Add(new HStack(id)
            {
                Children = style.DynamicType >= AccessibilityDynamicType
                    ? [statusSymbol, new Surface($"{id}.text")
                    {
                        FlexibleWidth = true,
                        Children = [new HStack($"{id}.heading") { Children = [word, arrow] }, meaning],
                    }]
                    : [statusSymbol, word, arrow, meaning],
            }.Padding(new EdgeInsets(4, 0, 4, 0)));
        }
        // Measured in the released app: the rows start at the card's leading inset.
        items.Add(style.Card(NativeAccess.QuizSummary,
        [
            new Surface("native.quiz.summary.content")
            {
                Spacing = LayoutMetrics.ItemGap,
                FlexibleWidth = true,
                Children = [.. summary],
            },
        ], padding: LayoutMetrics.LargeCardInset, maxWidth: 500));
        if (state.Phase != NativePhase.Summary)
        {
            if (CanRetry(state))
                items.Add(PlainRetry());
            return null;
        }
        var actions = new List<Element>();
        if (state.TotalTurns > 0 && !state.NoWordsLeft)
            actions.Add(style.Button("native.quiz.continue", Text("VocabQuiz_ContinueQuiz"),
                controller.ContinueQuizRound, enabled: !controller.IsBusy));
        if (state.NoWordsLeft)
            actions.Add(style.Button("native.quiz.fresh-words", Text(NativeText.QuizFreshWords),
                controller.StartFreshWords, enabled: !controller.IsBusy));
        actions.Add(style.Button("native.quiz.done", Text(NativeText.Done), controller.FinishQuiz,
            AppButtonRole.Secondary, enabled: !controller.IsBusy));
        // Issue 701 (Captain): side by side. Only the accessibility text sizes ask the width, so
        // neither label wraps on a phone there (issue 467).
        var sideBySide = style.DynamicType < AccessibilityDynamicType
            || NativeAdaptiveLayout.EffectiveWidth(style.ViewportWidth, style.TextScale) >= 568;
        Element row = sideBySide
            ? new Surface("native.quiz.summary.actions")
            {
                Axis = "horizontal",
                Spacing = LayoutMetrics.ItemGap,
                Children = [.. actions],
            }
            : new Surface("native.quiz.summary.actions")
            {
                Spacing = LayoutMetrics.ItemGap,
                Alignment = "center",
                FlexibleWidth = true,
                FrameAlignment = "center",
                Children = [.. actions],
            };
        return new VStack("native.quiz.summary.footer")
        {
            Spacing = 0,
            Children =
            [
                new Divider("native.quiz.summary.footer.divider"),
                ActivityParts.DockedBar("native.quiz.summary.bar",
                    [AppStyle.CenteredRow("native.quiz.summary.actions.frame", row)], style),
            ],
        };
    }

    private Surface Statistic(string name, int count, string key, bool success) =>
        new($"native.quiz.summary.stat.{name}")
        {
            Alignment = "center",
            Children =
            [
                Style.Text($"native.quiz.summary.stat.{name}.value", count.ToString(CultureInfo.CurrentCulture),
                    TextRole.Title2, success ? AppTextTone.Success : AppTextTone.Body),
                Style.Text($"native.quiz.summary.stat.{name}.label", Text(key), TextRole.Small,
                    AppTextTone.Secondary),
            ],
        };

    // Released QuizView: an empty, error or blocked quiz without a question to retry.
    private void Failure(List<Element> items, NativeQuizState state)
    {
        if (state.ErrorKey is null)
            items.Add(Style.Text("native.quiz.unavailable", Text(NativeText.QuizUnavailable), TextRole.Body1,
                AppTextTone.Secondary));
        if (state.Destination == NativeDestination.QuizSummary)
            items.Add(Style.Card(NativeAccess.QuizSummary,
            [
                Style.Text("native.quiz.summary.title", Text(NativeText.QuizSummary), TextRole.Title1,
                    heading: true),
                Style.Text("native.quiz.summary.count", $"{state.CorrectCount}/{state.TotalTurns}",
                    TextRole.Body1),
            ]));
        if (CanRetry(state))
            items.Add(PlainRetry());
    }

    private Button PlainRetry() => new("native.quiz.retry")
    {
        Title = Text(NativeText.Retry),
        Action = controller.RetryQuiz,
    };

    private static bool CanRetry(NativeQuizState state) =>
        state.Phase == NativePhase.Error && (state.ErrorKey == NativeText.SaveFailed
            || state.CurrentTurn == 0 && state.ErrorKey == NativeText.ConnectionError);

    // Released QuizView footer: a divider, the optional countdown, then the counts row.
    private VStack Counts(NativeQuizState state)
    {
        var children = new List<Element> { new Divider("native.quiz.footer.divider") };
        if (state is { Phase: NativePhase.Feedback, RequiresCorrection: false,
            FeedbackStartedAt: not null, AutoAdvanceDurationMs: > 0 })
            children.Add(AppStyle.Bar("native.quiz.auto-advance.progress",
                controller.QuizCountdownElapsedMs(state), state.AutoAdvanceDurationMs, 3,
                completion: false, Text(NativeText.QuizNext)));
        children.Add(new Surface("native.quiz.footer")
        {
            Axis = "horizontal",
            FlexibleWidth = true,
            PaddingTop = 12,
            PaddingBottom = 12,
            PaddingLeading = 16,
            PaddingTrailing = 16,
            FillLight = AppColors.Page.Light,
            FillDark = AppColors.Page.Dark,
            Children =
            [
                new Surface("native.quiz.progress.frame")
                {
                    FlexibleWidth = true,
                    Alignment = "leading",
                    FrameAlignment = "leading",
                    Children = [Style.Text("native.quiz.progress", $"{state.CurrentTurn} / {state.TurnsInRound}",
                        TextRole.Body1, AppTextTone.Secondary)],
                },
                new Surface("native.quiz.correct-count.badge")
                {
                    PaddingTop = 4,
                    PaddingBottom = 4,
                    PaddingLeading = 12,
                    PaddingTrailing = 12,
                    CornerRadius = 16,
                    FillLight = AppColors.Success.Light,
                    FillDark = AppColors.Success.Dark,
                    Children = [OperatingSystem.IsMacOS()
                        // Released macOS badge: bi-check-lg before the count (VocabQuiz.razor:504).
                        ? new HStack("native.quiz.correct-count.row")
                        {
                            Spacing = 4,
                            Children =
                            [
                                new AppSymbol("native.quiz.correct-count.symbol")
                                {
                                    Name = "checkmark", ImageScale = "small", ColorLight = White.Light,
                                    ColorDark = White.Dark, AccessibilityHidden = true,
                                },
                                Style.Text("native.quiz.correct-count",
                                    Format("VocabQuiz_CorrectCount", state.CorrectCount), TextRole.BadgeSmall,
                                    color: White),
                            ],
                        }
                        : Style.Text("native.quiz.correct-count",
                            Format("VocabQuiz_CorrectCount", state.CorrectCount), TextRole.BadgeSmall,
                            color: White)],
                },
            ],
        });
        return new VStack("native.quiz.footer.stack") { Spacing = 0, Children = [.. children] };
    }

    private ActionButton MenuItem(string id, string title, string symbol, Action action) => new(id)
    {
        Title = title,
        Symbol = symbol,
        IsEnabled = !controller.IsBusy,
        Action = action,
    };
}
