using System.Globalization;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.iOS.Next;

// The vocabulary quiz page. Texts and automation IDs match the old head's QuizView,
// QuizQuestionView, QuizFeedbackView, QuizSentenceView and QuizSummaryView.
internal sealed class QuizComponent(NextApplicationController controller) : Component
{
    private static string Text(string key) => NextApplicationController.Text(key);

    private static string Format(string key, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, Text(key), values);

    protected override Element Body()
    {
        var state = controller.Quiz ?? new(NativePhase.Loading, NativeDestination.VocabularyQuiz);
        var sections = new List<Element>();
        switch (state.Phase)
        {
            case NativePhase.Idle:
            case NativePhase.Loading when state.Sentence is null:
                sections.Add(Group("native.quiz.status", new Progress("native.quiz.loading.spinner")
                {
                    Title = Text("Common_Loading")
                }));
                break;
            case NativePhase.ResumeChoice:
                sections.Add(Resume(state));
                break;
            case NativePhase.Summary:
                sections.AddRange(Summary(state));
                break;
            case NativePhase.Empty:
            case NativePhase.Error:
            case NativePhase.Blocked:
                sections.AddRange(Failure(state));
                if (state.Prompt is not null && state.Sentence is null
                    && state.Destination != NativeDestination.QuizSummary)
                    sections.AddRange(Question(state));
                break;
            default:
                if (state.Sentence is not null)
                    sections.AddRange(Sentence(state));
                else
                    sections.AddRange(Question(state));
                break;
        }
        if (state.Prompt is not null && state.Sentence is null
            && state.Phase is NativePhase.Ready or NativePhase.Feedback or NativePhase.Error
            && state.Destination != NativeDestination.QuizSummary)
            sections.Add(Counts(state));
        var page = new Form(NativeAccess.QuizQuestion + ".page")
        {
            ScrollDismissesKeyboard = "interactively",
            TitleDisplayMode = "inline",
            TabBarHidden = true,
            BackgroundLight = NextRoles.Page,
            BackgroundDark = NextRoles.Page,
            RowBackgroundLight = NextRoles.Card,
            RowBackgroundDark = NextRoles.Card,
            Title = Text(NativeText.Quiz),
            Children = [.. sections],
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
                    Detents = "medium,large",
                    Dismissed = reason => controller.DismissQuizOverlay(NativeQuizOverlay.LearningDetails, reason),
                    Children = [WithToolbar(state, page)],
                },
            ],
        };
    }

    // Source QuizView.WithToolbarAndPhoto: Mark known, Use in sentence and the photo text
    // toggle are in the toolbar menu "More" ("native.quiz.menu"), shown while one is offered.
    private Toolbar WithToolbar(NativeQuizState state, Element page)
    {
        var actions = new List<Element>();
        var open = state is { Phase: NativePhase.Ready, Sentence: null };
        if (state.CanMarkKnown)
            actions.Add(Button("native.quiz.mark-known", Text("Vocabulary_MarkKnown"),
                "checkmark.circle", controller.MarkQuizWordKnown));
        if (open)
            actions.Add(Button("native.quiz.use-in-sentence",
                Text("NativeVocabQuiz_UseInSentence"), "text.bubble", controller.OpenSentenceShortcut));
        if (open && state.Prompt?.CanTogglePhotoText == true)
            actions.Add(Button("native.quiz.photo-text",
                Text(state.Prompt.ShowTextWithPhoto
                    ? "VocabQuiz_HideText" : "VocabQuiz_ShowText"),
                "textformat", controller.ToggleQuizPhotoText));
        var children = new List<Element> { page };
        if (actions.Count > 0)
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
                            Children = [new Symbol("native.quiz.photo.close.symbol") { Name = "xmark", ImageScale = NextStyle.SourceImageScale }],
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

    private Form Details(NativeQuizLearningDetails details)
    {
        var style = controller.Style;
        Element Value(string key, string value, string id) => new VStack(id)
        {
            Children =
            [
                style.Text(id + ".label", Text(key), SourceTextRole.Caption1, NextTextTone.Secondary),
                style.Text(id + ".value", value, SourceTextRole.Body2Strong),
            ],
        };
        var status = Text(details.Status switch
        {
            LearningStatus.Known => "VocabWordEdit_StatusKnown",
            LearningStatus.Learning => "VocabWordEdit_StatusLearning",
            _ => "VocabWordEdit_StatusUnknown",
        });
        var culture = CultureInfo.CurrentCulture;
        var context = new List<Element>
        {
            Value("NativeVocabQuiz_Details_QuizMode", Text(details.Mode == "Text"
                ? "NativeVocabQuiz_Details_TextMode"
                : "NativeVocabQuiz_Details_MultipleChoiceMode"), "native.quiz.details.mode"),
            Value("NativeVocabQuiz_Details_DueOnly", Text(details.DueOnly ? "Yes" : "No"),
                "native.quiz.details.due-only"),
            Value("NativeVocabQuiz_Details_WhyMode", Text(details.WhyModeKey),
                "native.quiz.details.why-mode"),
        };
        if (details.WhyModeKey == "NativeVocabQuiz_ModeFocusRecognition")
            context.Add(Value("NativeVocabQuiz_Details_RecognitionDemonstrations",
                $"{details.RecognitionDemonstrations}/3",
                "native.quiz.details.recognition-demonstrations"));
        // Source LearningDetailsView: a status badge over a two-column metric grid.
        return new Form("native.quiz.details.screen")
        {
            TitleDisplayMode = "inline",
            BackgroundLight = NextRoles.Page,
            BackgroundDark = NextRoles.Page,
            RowBackgroundLight = NextRoles.Card,
            RowBackgroundDark = NextRoles.Card,
            Title = Text("VocabQuiz_LearningDetails"),
            Children =
            [
                new Section("native.quiz.details.metrics")
                {
                    Children =
                    [
                        new HStack("native.quiz.details.heading.row")
                        {
                            Children =
                            [
                                new Symbol("native.quiz.details.heading.symbol") { Name = "info.circle", ImageScale = NextStyle.SourceImageScale },
                                style.Text("native.quiz.details.heading", Text("VocabQuiz_LearningDetails"),
                                    SourceTextRole.Title3, heading: true),
                                new Spacer("native.quiz.details.heading.gap"),
                                new Button("native.quiz.details.close")
                                {
                                            Action = controller.CloseQuizOverlay,
                                    Children = [new Symbol("native.quiz.details.close.symbol") { Name = "xmark", ImageScale = NextStyle.SourceImageScale }],
                                },
                            ],
                        },
                        new Surface("native.quiz.details.status.badge")
                        {
                            PaddingTop = 4,
                            PaddingBottom = 4,
                            PaddingLeading = 10,
                            PaddingTrailing = 10,
                            CornerRadius = 12,
                            FillLight = details.Status == LearningStatus.Known ? NextRoles.Success : NextRoles.Track,
                            FillDark = details.Status == LearningStatus.Known ? NextRoles.Success : NextRoles.Track,
                            Children = [style.Text("native.quiz.details.status", status, SourceTextRole.BadgeSmall,
                                details.Status == LearningStatus.Known ? NextTextTone.OnPrimary : NextTextTone.Body)],
                        },
                        new VGrid("native.quiz.details.grid")
                        {
                            Columns = 2,
                            Spacing = 12,
                            RowSpacing = 12,
                            Children =
                            [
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
                                    details.MasteryScore.ToString("P0", culture), "native.quiz.details.mastery"),
                            ],
                        },
                    ],
                },
                new Section("native.quiz.details.srs")
                {
                    HeaderColorLight = NextRoles.Text,
                    HeaderColorDark = NextRoles.Text,
                    Title = Text("NativeVocabQuiz_Details_SrsSchedule"),
                    Children =
                    [
                        Value("VocabWordEdit_NextReviewLabel",
                            details.NextReviewDate?.ToLocalTime().ToString("d", culture) ?? Text("NotScheduled"),
                            "native.quiz.details.next-review"),
                        Value("NativeVocabQuiz_Details_ReviewInterval",
                            string.Format(culture, Text("NativeVocabQuiz_Details_Days"), details.ReviewInterval),
                            "native.quiz.details.interval"),
                        Value("NativeVocabQuiz_Details_EaseFactor",
                            details.EaseFactor.ToString("F2", culture), "native.quiz.details.ease"),
                        Value("NativeVocabQuiz_Details_IsDueForReview",
                            Text(details.IsDueForReview ? "Yes" : "No"), "native.quiz.details.due"),
                    ],
                },
                new Section("native.quiz.details.context")
                {
                    HeaderColorLight = NextRoles.Text,
                    HeaderColorDark = NextRoles.Text,
                    Title = Text("NativeVocabQuiz_Details_QuizContext"),
                    Children = [.. context],
                },
            ],
        };
    }

    private Section Resume(NativeQuizState state)
    {
        var children = new List<Element>
        {
            new Text("native.quiz.resume.prompt") { Value = Text("VocabQuiz_ResumePrompt") },
        };
        if (state.ErrorKey is { } error)
            children.Add(new Caption("native.quiz.error") { Value = Text(error) });
        else
            children.Add(Button("native.quiz.resume.continue", Text(NativeText.Resume),
                "play.fill", controller.ResumeQuiz));
        children.Add(Button("native.quiz.start-fresh", Text(NativeText.StartFresh),
            "arrow.counterclockwise", controller.StartFreshQuiz));
        return new Section(NativeAccess.QuizResume) { Children = [.. children] };
    }

    private IEnumerable<Element> Question(NativeQuizState state)
    {
        var prompt = state.Prompt!;
        var question = new List<Element>();
        // Source QuizQuestionView: the prompt is a centered Display line in the primary tone.
        var promptText = prompt.ShowWrittenPrompt && prompt.PromptText is { Length: > 0 } written
            ? written
            : Text(prompt.CanPlayPromptAudio && prompt.ShowPhoto
                ? "VocabQuiz_ListenLookAnswer"
                : prompt.ShowPhoto ? "VocabQuiz_LookAndAnswer" : "VocabQuiz_ListenAndAnswer");
        // Source: at most 500 wide, centred (Features/Quiz/QuizQuestionView.cs:46,55).
        question.Add(new Surface(NativeAccess.QuizQuestion + ".frame")
        {
            Alignment = "center",
            FlexibleWidth = true,
            MaxWidth = 500,
            FrameAlignment = "center",
            Children = [controller.Style.Text(NativeAccess.QuizQuestion, promptText, SourceTextRole.Display,
                NextTextTone.Primary)],
        });
        var actions = new List<Element>();
        if (prompt.CanPlayPromptAudio)
            actions.Add(Button("native.quiz.play", Text("VocabWordEdit_PlayAudio"),
                "speaker.wave.2", controller.PlayQuizPrompt));
        var open = state.Phase is NativePhase.Ready or NativePhase.Feedback;
        if (open)
            actions.Add(Button(NativeAccess.QuizDetails, Text("VocabQuiz_LearningDetails"),
                "info.circle", controller.OpenQuizDetails, !controller.IsBusy));
        if (prompt.Photo is not null && (prompt.PhotoRequested || prompt.ShowPhoto || prompt.CanTogglePhoto))
            actions.Add(Button("native.quiz.photo.toggle", Text(prompt.ShowPhoto
                    ? "NativeVocabQuiz_HideImage" : "NativeVocabQuiz_ShowImage"),
                prompt.ShowPhoto ? "eye.slash" : "photo", controller.ToggleQuizPhoto, !controller.IsBusy));
        if (actions.Count > 0)
            question.Add(new HStack("native.quiz.prompt.actions") { Children = [.. actions] });
        if (open && prompt.PhotoRequested && prompt.Photo is { Bytes.Length: > 0 } photo
            && state.TurnId is { } turnId)
        {
            question.Add(new Button("native.quiz.photo.thumbnail")
            {
                IsEnabled = !controller.IsBusy && prompt.ShowPhoto,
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
            });
            controller.QuizPhotoShown(turnId);
        }
        // Source: the prompt sits on the page. The source info.circle is an icon-only circle
        // (SourceUiStyle.QuizPromptIconButton); it keeps its title here until Next has an
        // accessibility label for an icon-only Button.
        yield return new Section("native.quiz.prompt")
        {
            RowBackgroundLight = NextRoles.Page,
            RowBackgroundDark = NextRoles.Page,
            RowSeparator = "hidden",
            Children = [.. question],
        };

        if (state.Mode == "Text")
            yield return TextAnswer(state);
        else if (!state.Choices.IsDefaultOrEmpty)
            yield return Choices(state);

        if (state.Phase == NativePhase.Feedback)
            yield return Feedback(state);

    }

    private Section Choices(NativeQuizState state)
    {
        var buttons = new List<Element>();
        for (var index = 0; index < state.Choices.Length; index++)
        {
            var choice = state.Choices[index];
            var selected = string.Equals(choice.Text, state.SelectedAnswer,
                StringComparison.OrdinalIgnoreCase);
            var correct = state.Phase == NativePhase.Feedback && string.Equals(choice.Text,
                state.CorrectAnswerAfterGrading, StringComparison.OrdinalIgnoreCase);
            var wrong = selected && state.Phase == NativePhase.Feedback && !correct;
            buttons.Add(Choice($"{choice.AccessibilityId}.{index}", choice.Text, correct, wrong,
                state.Phase == NativePhase.Ready && state.CanSubmit && !controller.IsBusy,
                () => controller.SelectQuizChoice(choice.Text)));
        }
        return new Section("native.quiz.choices")
        {
            RowBackgroundLight = NextRoles.Page,
            RowBackgroundDark = NextRoles.Page,
            RowSeparator = "hidden",
            Children = [.. buttons],
        };
    }

    // Source QuizQuestionView.QuizChoice: a bordered tile at the theme radius with a Title3
    // answer; a graded tile fills Success or Danger with white text and its result mark.
    // The width of checkmark.circle.fill at the body size.
    private const double MarkDiameter = 20;

    private Button Choice(string id, string answer, bool correct, bool wrong, bool enabled, Action select)
    {
        var style = controller.Style;
        var appearance = style.Appearance;
        var graded = correct || wrong;
        var fill = correct ? appearance.Success : wrong ? appearance.Danger : appearance.BodyBackground;
        var border = graded ? fill : appearance.BootstrapButtonBorder;
        var white = new SourceColorPair("#FFFFFF", "#FFFFFF");
        return new Button(id)
        {
            Style = "bootstrap",
            Action = select,
            IsEnabled = enabled,
            // Source: at most 500 wide, centred (Features/Quiz/QuizQuestionView.cs:350). The label
            // fills the box (its Spacer), so the text stays at the leading edge.
            FlexibleWidth = true,
            MaxWidth = 500,
            FrameAlignment = "center",
            MinHeight = SourceUiLayout.MinimumTouchHeight,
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
            Children = [new HStack(id + ".label")
            {
                Children =
                [
                    style.Text(id + ".text", answer.Trim(), SourceTextRole.Title3,
                        color: graded ? white : null),
                    new Spacer(id + ".gap"),
                    // The mark keeps its place on every tile, so grading does not move the text.
                    // Until a tile is graded a plain circle in the tile color holds the place:
                    // a hidden symbol would still be read by VoiceOver (no Hidden API on Next).
                    graded
                        ? NextStyle.Glyph(id + ".mark", wrong ? "xmark.circle.fill" : "checkmark.circle.fill",
                            "#FFFFFF", imageScale: NextStyle.SourceImageScale)
                        : new Circle(id + ".mark.space")
                        {
                            Diameter = MarkDiameter,
                            FillLight = NextRoles.Page,
                            FillDark = NextRoles.Page,
                        },
                ],
            }],
        };
    }

    private Section TextAnswer(NativeQuizState state)
    {
        var correcting = state.RequiresCorrection;
        var children = new List<Element>();
        if (state.Phase == NativePhase.Ready || correcting)
        {
            children.Add(new TextField(NativeAccess.QuizAnswer)
            {
                LineHeight = NextStyle.InputLineHeight,
                Placeholder = Text(correcting ? NativeText.CorrectionRequired : NativeText.AnswerRequired),
                Value = controller.QuizAnswer,
                Changed = controller.ChangeQuizAnswer,
                // Source QuizQuestionView: Return submits the answer or the correction.
                Submitted = _ =>
                {
                    if (correcting)
                        controller.SubmitQuizCorrection();
                    else
                        controller.SubmitQuizText();
                },
            });
            children.Add(Button(correcting ? "native.quiz.correction" : "native.quiz.submit",
                Text("VocabQuiz_SubmitAnswer"), "arrow.up.circle",
                correcting ? controller.SubmitQuizCorrection : controller.SubmitQuizText,
                !string.IsNullOrWhiteSpace(controller.QuizAnswer)));
            if (correcting)
                children.Add(Button("native.quiz.override", Text(NativeText.QuizOverride),
                    "checkmark", controller.OverrideQuizAsCorrect));
        }
        else if (state.SelectedAnswer is { Length: > 0 } answered)
            children.Add(new Text("native.quiz.answered") { Value = answered });
        return new Section("native.quiz.text-answer") { Children = [.. children] };
    }

    private Section Feedback(NativeQuizState state)
    {
        var status = state.CompleteForm is { Length: > 0 } fullForm && state.AnswerWasCorrect == true
            ? Format("NativeVocabQuiz_FuzzyFeedback", fullForm)
            : state.AnswerWasCorrect == true
                ? Text("NativeVocabQuiz_CorrectFeedback")
                : state.CorrectAnswerAfterGrading is { Length: > 0 } solution
                    ? Format("NativeVocabQuiz_IncorrectFeedback", solution.Trim())
                    : Text(NativeText.QuizIncorrect);
        var children = new List<Element>
        {
            new Text(NativeAccess.QuizFeedback) { Value = status },
        };
        if (state.AnswerWasCorrect != true && state.CorrectAnswerAfterGrading is { Length: > 0 } answer)
            children.Add(new Caption("native.quiz.correct-answer") { Value = answer });
        if (state.FeedbackMnemonicText is { Length: > 0 } mnemonic)
            children.Add(new Caption("native.quiz.mnemonic")
            {
                Value = $"{Text(NativeText.QuizMnemonic)}: {mnemonic}"
            });
        if (!state.RequiresCorrection)
            children.Add(Button("native.quiz.next", Text(NativeText.QuizNext), "chevron.right",
                controller.NextQuizTurn));
        return new Section("native.quiz.feedback.section") { Children = [.. children] };
    }

    private IEnumerable<Element> Sentence(NativeQuizState state)
    {
        var sentence = state.Sentence!;
        var results = state.SentenceResults;
        var graded = !results.IsDefaultOrEmpty && !results.All(result => result.GradeUnavailable);
        var allUnavailable = !results.IsDefaultOrEmpty && results.All(result => result.GradeUnavailable);
        var submitting = state.IsSentenceSubmitting || controller.IsBusy;
        yield return new Section("native.quiz.sentence.screen")
        {
            HeaderColorLight = NextRoles.Text,
            HeaderColorDark = NextRoles.Text,
            Title = Text("VocabQuiz_SentenceShortcut"),
            Children =
            [
                new Text("native.quiz.sentence.instruction")
                {
                    Value = Format(sentence.InstructionKey, sentence.TargetLanguageTerm)
                },
                new TextField(sentence.AccessibilityId)
                {
                    LineHeight = NextStyle.InputLineHeight,
                    Placeholder = Text("VocabQuiz_SentencePlaceholder"),
                    Value = controller.SentenceInput,
                    Changed = controller.ChangeSentenceInput,
                },
                new Caption("native.quiz.sentence.only-meaningful") { Value = Text("VocabQuiz_OnlyMeaningful") },
                new Caption("native.quiz.sentence.separate") { Value = Text("VocabQuiz_SeparateMultiple") },
                Button("native.quiz.sentence.grade",
                    Text(submitting ? "Common_Loading"
                        : allUnavailable ? NativeText.Retry : "VocabQuiz_GradeSentences"),
                    "checkmark.circle", controller.SubmitSentence,
                    !submitting && !string.IsNullOrWhiteSpace(controller.SentenceInput)),
                graded
                    ? Button("native.quiz.sentence.continue", Text("VocabQuiz_ContinueQuiz"),
                        "chevron.right", controller.ContinueAfterSentence)
                    : Button("native.quiz.sentence.cancel", Text("Common_Cancel"),
                        "xmark", controller.CancelSentence, !state.IsSentenceSubmitting),
            ],
        };
        if (results.IsDefaultOrEmpty)
            yield break;
        var rows = new List<Element>();
        for (var index = 0; index < results.Length; index++)
        {
            var result = results[index];
            var verified = result.HasVerifiedTargetUse && result.TargetUsedForm is { Length: > 0 }
                && !result.GradeUnavailable;
            var usage = verified ? result.UsageExplanation
                : Format(NativeText.SentenceTargetUnconfirmed, sentence.TargetLanguageTerm);
            var lines = new List<string>
            {
                result.Sentence,
                Text(result.GradeUnavailable ? NativeText.SentenceGradeUnavailable
                    : result.UsageCorrect ? "VocabQuiz_CountsTowardMastery" : "VocabQuiz_NeedsAnotherTry"),
            };
            if (!result.GradeUnavailable)
            {
                lines.Add($"{Text("VocabQuiz_TargetWordFeedback")} {usage}");
                if (result.Accuracy is { } accuracy && result.Fluency is { } fluency)
                    lines.Add($"{Text("Common_Accuracy")}: {accuracy:F0}% · {Text("Writing_Fluency")}: {fluency:F0}%");
                if (result.RecommendedSentence is { Length: > 0 } suggested)
                    lines.Add($"{Text("Common_Suggested")} {suggested}");
            }
            rows.Add(new Text($"native.quiz.sentence.result.{index}")
            {
                Value = string.Join("\n", lines)
            });
        }
        yield return new Section("native.quiz.sentence.summary")
        {
            HeaderColorLight = NextRoles.Text,
            HeaderColorDark = NextRoles.Text,
            Title = Text("NativeVocabQuiz_SentenceResults"),
            Children = [.. rows],
        };
    }

    private IEnumerable<Element> Summary(NativeQuizState state)
    {
        var header = new List<Element>();
        if (state.AllWordsKnown)
            header.Add(new Text("native.quiz.all-known") { Value = Text(NativeText.QuizAllKnown) });
        else
        {
            header.Add(Statistic("correct", state.CorrectCount, NativeText.QuizCorrect));
            header.Add(Statistic("total", state.TotalTurns, "VocabQuiz_Total"));
            header.Add(Statistic("mastered", state.WordsMastered, "VocabQuiz_Mastered"));
            header.Add(Statistic("rounds", state.RoundsCompleted, "VocabQuiz_Rounds"));
        }
        if (state.NoWordsLeft)
            header.Add(new Caption("native.quiz.no-words-left") { Value = Text(NativeText.QuizNoWordsLeft) });
        yield return new Section(NativeAccess.QuizSummary)
        {
            HeaderColorLight = NextRoles.Text,
            HeaderColorDark = NextRoles.Text,
            Title = Text(NativeText.QuizSummary),
            Children = [.. header],
        };
        if (!state.Results.IsDefaultOrEmpty)
        {
            var rows = new List<Element>();
            for (var index = 0; index < state.Results.Length; index++)
            {
                var result = state.Results[index];
                var status = result.MarkedKnown ? "Vocabulary_Known"
                    : result.WasCorrect
                        ? result.ReadyToRotateOut ? "VocabQuiz_Mastered" : NativeText.QuizCorrect
                        : NativeText.QuizIncorrect;
                rows.Add(new HStack($"{NativeAccess.QuizSummaryResult}.{index}")
                {
                    Children =
                    [
                        new Symbol($"{NativeAccess.QuizSummaryResult}.{index}.icon")
                        {
                            Name = result.MarkedKnown ? "checkmark.seal"
                                : result.WasCorrect
                                    ? result.ReadyToRotateOut ? "checkmark.circle.fill" : "checkmark.circle"
                                    : "xmark.circle",
                            ColorLight = result.MarkedKnown || result.WasCorrect ? NextRoles.Success : NextRoles.Danger,
                            ColorDark = result.MarkedKnown || result.WasCorrect ? NextRoles.Success : NextRoles.Danger,
                            ImageScale = NextStyle.SourceImageScale,
                        },
                        new VStack($"{NativeAccess.QuizSummaryResult}.{index}.terms")
                        {
                            Children =
                            [
                                new Text($"{NativeAccess.QuizSummaryResult}.{index}.target")
                                { Value = result.TargetLanguageTerm },
                                new Caption($"{NativeAccess.QuizSummaryResult}.{index}.native")
                                { Value = result.NativeLanguageTerm },
                            ],
                        },
                        new Spacer($"{NativeAccess.QuizSummaryResult}.{index}.spacer"),
                        new Caption($"{NativeAccess.QuizSummaryResult}.{index}.status")
                        { Value = Text(status) },
                    ],
                });
            }
            yield return new Section("native.quiz.summary.results") { Children = [.. rows] };
        }
        var actions = new List<Element>();
        if (state.TotalTurns > 0 && !state.NoWordsLeft)
            actions.Add(Button("native.quiz.continue", Text("VocabQuiz_ContinueQuiz"),
                "arrow.right.circle", controller.ContinueQuizRound));
        if (state.NoWordsLeft)
            actions.Add(Button("native.quiz.fresh-words", Text(NativeText.QuizFreshWords),
                "sparkles", controller.StartFreshWords));
        actions.Add(Button("native.quiz.done", Text(NativeText.Done), "checkmark",
            controller.FinishQuiz));
        yield return new Section("native.quiz.summary.actions") { Children = [.. actions] };
    }

    private IEnumerable<Element> Failure(NativeQuizState state)
    {
        var children = new List<Element>();
        children.Add(new Text("native.quiz.error")
        {
            Value = Text(state.ErrorKey ?? NativeText.QuizUnavailable)
        });
        if (state.Destination == NativeDestination.QuizSummary)
            children.Add(new Text(NativeAccess.QuizSummary)
            {
                Value = $"{Text(NativeText.QuizSummary)}: {state.CorrectCount}/{state.TotalTurns}"
            });
        if (CanRetry(state))
            children.Add(Button("native.quiz.retry", Text(NativeText.Retry),
                "arrow.clockwise", controller.RetryQuiz));
        yield return new Section("native.quiz.failure") { Children = [.. children] };
    }

    private static bool CanRetry(NativeQuizState state) =>
        state.Phase == NativePhase.Error && (state.ErrorKey == NativeText.SaveFailed
            || state.CurrentTurn == 0 && state.ErrorKey == NativeText.ConnectionError);

    private Section Counts(NativeQuizState state) => new("native.quiz.counts")
    {
        RowBackgroundLight = NextRoles.Page,
        RowBackgroundDark = NextRoles.Page,
        Children =
        [
            .. Countdown(state),
            new HStack("native.quiz.counts.row")
            {
                Children =
                [
                    controller.Style.Text("native.quiz.progress", $"{state.CurrentTurn} / {state.TurnsInRound}",
                        SourceTextRole.Body1, NextTextTone.Secondary),
                    new Spacer("native.quiz.counts.spacer"),
                    // Source QuizView footer: the count is a white badge on a Success capsule.
                    new Surface("native.quiz.correct-count.badge")
                    {
                        PaddingTop = 4,
                        PaddingBottom = 4,
                        PaddingLeading = 12,
                        PaddingTrailing = 12,
                        CornerRadius = 16,
                        FillLight = NextRoles.Success,
                        FillDark = NextRoles.Success,
                        Children = [controller.Style.Text("native.quiz.correct-count",
                            Format("VocabQuiz_CorrectCount", state.CorrectCount), SourceTextRole.BadgeSmall,
                            color: new SourceColorPair("#FFFFFF", "#FFFFFF"))],
                    },
                ],
            },
        ],
    };

    // Source QuizView footer: the auto-advance delay fills a bar above the counts.
    private IEnumerable<Element> Countdown(NativeQuizState state)
    {
        if (state is not { Phase: NativePhase.Feedback, RequiresCorrection: false,
            FeedbackStartedAt: not null, AutoAdvanceDurationMs: > 0 })
            yield break;
        // Source QuizView.cs:208-210: a 3 pt bar.
        yield return NextStyle.Bar("native.quiz.auto-advance.progress",
            controller.QuizCountdownElapsedMs(state), state.AutoAdvanceDurationMs, 3,
            completion: false, Text(NativeText.QuizNext));
    }

    private static Element Statistic(string id, int value, string key) =>
        new Text($"native.quiz.summary.{id}") { Value = $"{Text(key)}: {value}" };

    private static Section Group(string id, Element child) => new(id) { Children = [child] };

    private ActionButton Button(string id, string title, string symbol, Action action,
        bool enabled = true) => new(id)
    {
        Title = title,
        Symbol = symbol,
        IsEnabled = enabled && !controller.IsBusy,
        Action = action,
    };
}
