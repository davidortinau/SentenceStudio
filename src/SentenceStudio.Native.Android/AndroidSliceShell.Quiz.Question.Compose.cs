using System.Globalization;
using AndroidX.Compose;
using AndroidX.Compose.UI.Graphics;
using AndroidX.Compose.UI.Graphics.Painter;
using SentenceStudio.Native;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.Android;

/// <summary>A question and what became of its answer, chosen or typed, and how well the word is known.</summary>
internal sealed partial class AndroidSliceShell
{
    /// <summary>Latin letters are about half as wide as a syllable, so a meaning may be typed larger than its count of letters allows a word.</summary>
    private const double LettersOnALine = 9;

    private ActivityPage QuizQuestionPage(NativeQuizState state, NativeQuizPrompt prompt, bool two, AndroidVisualPalette palette)
    {
        var typed = state.Mode == "Text";
        var takesText = QuizTakesText(state);
        var verdict = QuizVerdict(state, prompt);
        var buttons = QuizQuestionButtons(state, palette);
        List<ComposableNode> Top(bool tight)
        {
            List<ComposableNode> top = [.. QuizNotices(state, palette), QuizProgress(state, tight, palette)];
            // A missed typed answer has the word it asks for there, and what is wrong with it below.
            if (verdict is not null && !(typed && !verdict.IsRight))
                top.Add(SteadyTitle(NativeAccess.QuizFeedback, verdict.Title, two, verdict.IsRight ? palette.Success : palette.Text));
            else if (!typed)
                top.Add(SteadyTitle("native.quiz.instruction", QuizInstruction(state, prompt), two, palette.Text));
            return top;
        }
        if (two)
        {
            // Over the keyboard of a phone on its side there is room for two lines, as in Daily Review.
            var flat = takesText && NativeAdaptiveLayout.ActivityIsShort(WindowHeightDp, WindowFontScale);
            return new(room => new(Top(flat), QuizAbout(state, prompt, room, two, flat, palette), QuizExplained(state, prompt, verdict, two, flat, palette)),
                room => new([], !typed ? QuizChoices(state, prompt, room, two, palette)
                    : flat ? FlatAnswer(NativeAccess.QuizAnswer, QuizMissed(state, prompt), room, buttons, oneButton: !state.RequiresCorrection,
                        dp => QuizLine(state, prompt, dp, palette), palette)
                    : QuizTyped(state, prompt, room, two, palette), []), flat ? [] : buttons, Flat: flat, Steady: !typed);
        }
        // The choices stand on the buttons. What is said of the answer has the space over them, from its top, so
        // a sentence that was opened there stays when more is said with it.
        if (!typed)
            return new(room => new([.. Top(tight: false), .. QuizAbout(state, prompt, room, two, tight: false, palette), SteadyExplained(QuizExplained(state, prompt, verdict, two, tight: false, palette))], [], QuizChoices(state, prompt, room, two, palette)), null, buttons);
        return new(room =>
        {
            // Over the keyboard the rows, the line, the reason and Check all have to stay in view.
            var tight = takesText && room.Height < ShortActivity * WindowFontScale;
            return new([.. Top(tight), .. QuizAbout(state, prompt, room, two, tight, palette)], QuizTyped(state, prompt, room, two, palette),
                QuizExplained(state, prompt, verdict, two, tight, palette));
        }, null, buttons);
    }

    private static bool QuizAsksWord(NativeQuizPrompt prompt) => !prompt.IsTargetLanguagePrompt;

    private static string QuizInstruction(NativeQuizState state, NativeQuizPrompt prompt)
    {
        var word = QuizAsksWord(prompt);
        return QuizWords.Question(prompt.ShowWrittenPrompt ? VocabQuizCue.Read
                : prompt.ShowPhoto || prompt.PhotoRequested ? VocabQuizCue.Look : VocabQuizCue.Listen,
            word, state.Mode == "Text", LanguageName(word ? state.TargetLanguage : state.NativeLanguage));
    }

    private static VocabQuizVerdict? QuizVerdict(NativeQuizState state, NativeQuizPrompt prompt)
    {
        if (state.AnswerWasCorrect is not { } right)
            return null;
        var asksWord = QuizAsksWord(prompt);
        var (asked, answer) = (NativeShownTerm.Of(state.Asked), NativeShownTerm.Of(state.CorrectAnswerAfterGrading));
        var chosen = right || state.Mode == "Text" || state.Choices.IsDefault ? null
            : state.Choices.FirstOrDefault(choice => string.Equals(choice.Text, state.SelectedAnswer, StringComparison.OrdinalIgnoreCase))?.Other;
        return QuizWords.Verdict(asksWord ? answer : asked, asksWord ? asked : answer, asksWord, right, state.Overridden, chosen,
            state.Overridden ? null : state.CompleteForm, state.Example);
    }

    /// <summary>The answer that missed, beside the right one; null when none is typed or it was right.</summary>
    private static MissedAnswer? QuizMissed(NativeQuizState state, NativeQuizPrompt prompt)
    {
        if (state is not { Mode: "Text", AnswerWasCorrect: false })
            return null;
        var (input, correct) = (NativeShownTerm.Of(state.SelectedAnswer), NativeShownTerm.Of(state.CorrectAnswerAfterGrading));
        return new(input, correct, VocabQuizText.Compare(input, correct, QuizAsksWord(prompt)));
    }

    /// <summary>The word that is asked, in writing. One that was only heard or seen is shown once it is answered; empty until then.</summary>
    private static string QuizWritten(NativeQuizState state, NativeQuizPrompt prompt) =>
        NativeShownTerm.Of(state.Asked ?? (prompt.ShowWrittenPrompt ? prompt.PromptText : null));

    // ---- What is asked ------------------------------------------------------------------------

    private List<ComposableNode> QuizAbout(NativeQuizState state, NativeQuizPrompt prompt, ActivityRoom room, bool two, bool tight, AndroidVisualPalette palette)
    {
        var lines = new List<ComposableNode>();
        var typed = state.Mode == "Text";
        var answered = state.AnswerWasCorrect is not null;
        var written = QuizWritten(state, prompt);
        var pictured = !QuizPictureCame(state) && (prompt.ShowPhoto || prompt.PhotoRequested);
        // Answered with a choice, a word that was heard stands where its button said to play it again.
        var heard = !typed && !prompt.ShowWrittenPrompt && prompt.CanPlayPromptAudio && !pictured;
        var listens = heard || written.Length == 0 && prompt.CanPlayPromptAudio && !pictured;
        var tools = tight && answered ? [] : QuizTools(state, prompt, listens, palette);
        // In one column the height is the answer's: the buttons stand beside the word when there is room for them,
        // and under a large one. Over the keyboard they are always beside it, so the line stays in view.
        var beside = !two && tools.Count is > 0 and var count && (tight || !ActivityStacks && count < 3);
        // Short of room the picture stays only when it is what is asked.
        if (!QuizPictureCame(state) && (!tight || written.Length == 0) && RenderQuizThumbnail(state, prompt, two && !tight ? 180 : tight ? 96 : 120, palette) is { } photo)
            lines.Add(photo);
        var at = lines.Count;
        if (listens)
            lines.Add(QuizListen(state, tight ? 64 : two ? 132 : 88, tight ? null : written.Length > 0 ? written : QuizWords["VocabQuiz_PlayAgain"], palette));
        else if (pictured && !typed && !prompt.ShowWrittenPrompt)
            // A word that is only seen has its place under the picture before it comes.
            lines.Add(new Box
            {
                Modifier.FillMaxWidth().HeightIn(min: (float)((two ? 76 : 60) * Math.Min(WindowFontScale, 1.5))),
                written.Length > 0 ? QuizAsked(written, prompt, room.Width - (beside ? tools.Count * (AndroidVisualTheme.ControlHeight + 12) : 0), two, tight, palette) : new Box(),
            });
        else if (written.Length > 0)
            lines.Add(QuizAsked(written, prompt, room.Width - (beside ? tools.Count * (AndroidVisualTheme.ControlHeight + 12) : 0), two, tight, palette));
        if (typed && !answered)
            lines.Add(ActivitySized("native.quiz.instruction", QuizInstruction(state, prompt), two && !tight ? 22 : 18, palette.Text));
        if (beside && lines.Count > 0)
        {
            at = Math.Min(at, lines.Count - 1);
            var row = new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().TestTag("native.quiz.prompt.row"),
                new Box { Modifier.Weight(1f), lines[at] },
            };
            foreach (var tool in tools)
                row.Add(tool);
            lines[at] = row;
        }
        else if (tools.Count > 0)
        {
            var row = new Row(Arrangement.SpacedBy(10)) { Modifier.TestTag("native.quiz.tools") };
            foreach (var tool in tools)
                row.Add(tool);
            lines.Add(row);
        }
        return lines;
    }

    /// <summary>The picture came with the answer to a choice: it and its button stand with what is said of the answer, where they move nothing.</summary>
    private bool QuizPictureCame(NativeQuizState state) =>
        QuizIsSteady(state) && state.AnswerWasCorrect is not null && AndroidQuizPhotoPolicy.ShowsToggle(state) && _quizPicturedTurn != state.TurnId;

    private ComposableNode QuizAsked(string asked, NativeQuizPrompt prompt, double width, bool two, bool tight, AndroidVisualPalette palette)
    {
        const string id = NativeAccess.QuizQuestion;
        if (!QuizAsksWord(prompt))
            return SquaresOrText(id, asked, tight ? 48 : two ? 76 : 60, width, SquareTone.Plain, asked, palette);
        var longest = asked.Split(' ').Max(word => word.Length);
        double size = tight ? 24 : two ? longest > 9 || asked.Length > 24 ? 34 : 46 : asked.Length > 24 ? 24 : 32;
        // A line is never broken inside a word.
        return ActivityFixed(id, asked, Math.Min(ActivityDp(size), width / Math.Max(1, longest * 0.6)), palette.Text, FontWeight.Bold);
    }

    /// <summary>What is heard and not shown: one large button that plays it again.</summary>
    /// <param name="under">What it does, and once the word may be read, the word.</param>
    private ComposableNode QuizListen(NativeQuizState state, int size, string? under, AndroidVisualPalette palette)
    {
        const string id = "native.quiz.audio";
        var label = QuizWords["VocabQuiz_PlayAgain"];
        var play = new FilledIconButton(PlayPrompt, enabled: state.Phase is NativePhase.Ready or NativePhase.Feedback && !Busy.Value)
        {
            Modifier = Modifier.Size(size).TestTag(id).Semantics(semantics => semantics.ContentDescription(label)),
        };
        play.Add(new Icon(Resource.Drawable.ic_volume_up, null) { Modifier = Modifier.Size(size * 2 / 5), Tint = palette.OnPrimary });
        var listen = new Column(Arrangement.SpacedBy(10), Alignment.Horizontal.CenterHorizontally) { Modifier.FillMaxWidth().TestTag("native.quiz.listen"), play };
        if (under is not null)
            // The word is in another font than the label, and its line is taller.
            listen.Add(new Box { Modifier.HeightIn(min: (float)(ActivityDp(20) * 1.5)), ActivitySized(id + ".label", under, 20, palette.Text, FontWeight.SemiBold) });
        return listen;
    }

    /// <summary>The round buttons under the word: its sound, a sentence with it, its picture, and how well it is known.</summary>
    private List<ComposableNode> QuizTools(NativeQuizState state, NativeQuizPrompt prompt, bool listens, AndroidVisualPalette palette)
    {
        var tools = new List<ComposableNode>();
        if (prompt.CanPlayPromptAudio && !listens)
            tools.Add(QuizTool("native.quiz.audio", Resource.Drawable.ic_volume_up, Localize("VocabWordEdit_PlayAudio"), PlayPrompt,
                state.Phase is NativePhase.Ready or NativePhase.Feedback && !Busy.Value, palette));
        if (prompt.IsTargetLanguagePrompt && state.CanShowSentenceHints && (state.Phase == NativePhase.Ready || QuizIsSteady(state)))
            tools.Add(QuizTool("native.quiz.hints.toggle", Resource.Drawable.ic_notes, Localize(state.SentenceHintWriting ? "VocabQuiz_SampleSentenceWriting"
                    : state.SentenceHintsExpanded ? "VocabQuiz_HideSampleSentences" : "VocabQuiz_ShowSampleSentences"),
                ToggleQuizSentenceHints, state.Phase == NativePhase.Ready && AndroidQuizTurnPolicy.CanToggleSentenceHints(state, Busy.Value), palette));
        if (AndroidQuizPhotoPolicy.ShowsToggle(state) && !QuizPictureCame(state))
            tools.Add(QuizPhotoToggle(prompt, palette));
        if (state.Phase is NativePhase.Ready or NativePhase.Feedback)
            tools.Add(QuizTool("native.quiz.details.open", null, QuizWords["VocabQuiz_HowWell"], OpenQuizDetails,
                AndroidQuizTurnPolicy.CanOpenDetails(state, Busy.Value), palette, _detailsFocus));
        return tools;
    }

    private ComposableNode QuizPhotoToggle(NativeQuizPrompt prompt, AndroidVisualPalette palette) =>
        QuizTool("native.quiz.photo.toggle", prompt.ShowPhoto ? Resource.Drawable.ic_visibility_off : Resource.Drawable.ic_image,
            Localize(prompt.ShowPhoto ? "NativeVocabQuiz_HideImage" : "NativeVocabQuiz_ShowImage"), ToggleQuizPhotoVisible, !Busy.Value, palette);

    /// <param name="icon">Null for the information sign.</param>
    private static ComposableNode QuizTool(string id, int? icon, string label, Action command, bool enabled, AndroidVisualPalette palette, FocusRequester? focus = null)
    {
        var modifier = Modifier.Size(AndroidVisualTheme.ControlHeight).Border(1, palette.Border, AndroidVisualTheme.ControlHeight / 2);
        if (focus is not null)
            modifier = modifier.FocusRequester(focus);
        var button = new IconButton(command, enabled: enabled)
        {
            Modifier = modifier.TestTag(id).Semantics(semantics => semantics.ContentDescription(label)),
        };
        var tint = enabled ? palette.Text : palette.SecondaryText.WithOpacity(0.5f);
        button.Add(icon is { } drawable ? new Icon(drawable, null) { Modifier = Modifier.Size(22), Tint = tint }
            : new Icon(Icons.Default.Info, null) { Modifier = Modifier.Size(22), Tint = tint });
        return button;
    }

    /// <summary>
    /// The turn's photo, drawn from the decoded owner bitmap. It opens full
    /// screen once the presenter counts it as shown, in the question or after a
    /// correct answer reveals the mnemonic image.
    /// </summary>
    private ComposableNode? RenderQuizThumbnail(
        NativeQuizState state, NativeQuizPrompt prompt, int height, AndroidVisualPalette palette)
    {
        if (!AndroidQuizPhotoPolicy.ShowsThumbnail(state) || _media is null
            || !_media.TryGetPhoto(prompt.Photo, out var bitmap) || bitmap is null)
            return null;
        var imageBitmap = AndroidImageBitmap_androidKt.AsImageBitmap(bitmap);
        var painter = BitmapPainterKt.BitmapPainter(
            image: imageBitmap, srcOffset: 0L,
            srcSize: ((long)bitmap.Width << 32) | (uint)bitmap.Height,
            filterQuality: 1);
        var photoLabel = Localize(prompt.PhotoAccessibilityKey);
        var enlarge = Localize("VocabQuiz_EnlargePhoto");
        var interactive = AndroidQuizPhotoPolicy.CanOpenFullScreen(state) && !Busy.Value;
        var modifier = Modifier.FillMaxWidth().HeightIn(min: height)
            .TestTag("native.quiz.photo.thumbnail");
        modifier = interactive
            ? modifier.FocusRequester(_photoFocus!)
                .Clickable(OpenPhoto)
                .Semantics(semantics =>
                {
                    semantics.ContentDescription(enlarge);
                    semantics.Role(SemanticsRole.Button);
                })
            : modifier.Semantics(semantics => semantics.ContentDescription(photoLabel));
        var photo = new Surface
        {
            Modifier = modifier,
            Shape = Shape.RoundedCorners(AndroidVisualTheme.ControlRadius),
            Color = palette.Elevated,
        };
        photo.Add(new Image(painter, photoLabel)
        {
            Modifier = Modifier.FillMaxWidth().Height(height).TestTag("native.quiz.photo.image"),
            ContentScale = ContentScale.Fit,
        });
        return photo;
    }

    /// <summary>The word in a sentence: the same piece whether it is opened before the answer or shown for a right one.</summary>
    private List<ComposableNode> QuizInASentence(IEnumerable<string> sentences, bool two, AndroidVisualPalette palette) =>
    [
        ActivitySmall(NativeAccess.QuizFeedback + ".caption", QuizWords["VocabQuiz_InASentence"], palette),
        .. sentences.Select((sentence, at) => ActivityWords($"{NativeAccess.QuizFeedback}.detail{(at == 0 ? string.Empty : $".{at}")}", sentence, two ? 24 : 20, palette.Text, FontWeight.SemiBold)),
    ];

    /// <summary>Sentences with the word, before it is answered: being written, written, or not to be had.</summary>
    private List<ComposableNode> QuizSampleSentences(NativeQuizState state, bool two, AndroidVisualPalette palette)
    {
        if (state.SentenceHintWriting)
            return
            [
                new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically)
                {
                    Modifier.FillMaxWidth().TestTag("native.quiz.hints.writing"),
                    new CircularProgressIndicator { Modifier = Modifier.Size(20) },
                    ActivitySmall("native.quiz.hints.writing.text", Localize("VocabQuiz_SampleSentenceWriting"), palette),
                },
            ];
        if (state.SentenceHintFailed)
            return [MessageBlock(Localize("VocabQuiz_SampleSentenceFailed"), NativeMessageKind.Warning, palette, "native.quiz.hints.failed", compact: true)];
        return state.SentenceHintsExpanded && !state.SentenceHints.IsDefaultOrEmpty
            ? QuizInASentence(state.SentenceHints.Select(hint => hint.TargetSentence), two, palette) : [];
    }

    // ---- The answer ---------------------------------------------------------------------------

    private List<ComposableNode> QuizChoices(NativeQuizState state, NativeQuizPrompt prompt, ActivityRoom room, bool two, AndroidVisualPalette palette)
    {
        var choices = state.Choices.IsDefault ? [] : state.Choices;
        var hidden = state is { ChoicesHidden: true, Phase: NativePhase.Ready };
        var answered = state.AnswerWasCorrect is not null;
        var lettered = AndroidQuizTurnPolicy.UsesAudioChoices(state);
        var enabled = hidden ? !Busy.Value : AndroidQuizTurnPolicy.CanChoose(state, Busy.Value);
        var title = QuizVerdict(state, prompt)?.Title;
        var height = ChoiceHeight(room, choices.Length, two);
        var rows = new List<ComposableNode>();
        for (var index = 0; index < choices.Length; index++)
        {
            var (at, choice) = (index, choices[index]);
            var right = answered && string.Equals(choice.Text, state.CorrectAnswerAfterGrading, StringComparison.OrdinalIgnoreCase);
            var chosen = string.Equals(choice.Text, state.SelectedAnswer, StringComparison.OrdinalIgnoreCase);
            var letter = AndroidQuizTurnPolicy.Letter(index);
            // What is behind a letter is heard, and read only once it is answered.
            var said = lettered && !answered ? letter : NativeShownTerm.Of(choice.Text);
            var spoken = lettered && !answered ? string.Format(CultureInfo.CurrentCulture, Localize("NativeVocabQuiz_ChooseChoice"), letter) : said;
            var row = ListedChoice($"{NativeAccess.QuizChoice}.{index}", said, right, answered && chosen && !right,
                answered, hidden, chosen, spoken, answered && chosen ? title : null, enabled, two, height,
                hidden ? RevealQuizChoices : () => AnswerQuiz(choice.Text), palette);
            rows.Add(!lettered || hidden ? row : new Row(Arrangement.SpacedBy(10), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().TestTag($"native.quiz.choice.row.{index}"),
                QuizTool($"native.quiz.choice.audio.{index}", Resource.Drawable.ic_volume_up,
                    string.Format(CultureInfo.CurrentCulture, Localize("NativeVocabQuiz_PlayChoice"), letter),
                    () => PlayQuizChoice(at), AndroidQuizTurnPolicy.CanPlayChoice(state, Busy.Value), palette),
                new Box { Modifier.Weight(1f), row },
            });
        }
        return ChoiceList("native.quiz.choices", rows);
    }

    private List<ComposableNode> QuizTyped(NativeQuizState state, NativeQuizPrompt prompt, ActivityRoom room, bool two, AndroidVisualPalette palette)
    {
        const string id = NativeAccess.QuizAnswer;
        var asksWord = QuizAsksWord(prompt);
        ComposableNode Line(double dp, double width) => QuizLine(state, prompt, Math.Min(dp, width / (asksWord ? SyllablesOnALine : LettersOnALine)), palette);
        var wanted = two ? 76 : room.Width >= NativeAdaptiveLayout.ActivityColumnWidth - 2 * AndroidVisualTheme.PagePadding ? 104 : 58;
        if (state.AnswerWasCorrect is null)
            return [Line(ActivityDp(asksWord ? 56 : 40), room.Width)];
        if (QuizMissed(state, prompt) is { } missed)
            return MissedAnswerRows(id, missed, room, wanted, two, state.RequiresCorrection ? Line : null, palette);
        var input = NativeShownTerm.Of(state.SelectedAnswer);
        return [SquaresOrLine(id, asksWord ? [.. AnswerComparison.Cells(input).Select(cell => new AnswerCell(cell, true))] : [new(input, true)],
            asksWord && AnswerComparison.InSquares(input), wanted * 1.4 * WindowFontScale, room.Width, SquareTone.Right,
            DailyReviewWords.Format("DailyReview_YouWroteSpoken", input), palette)];
    }

    /// <summary>
    /// The line stays enabled while a check runs: a disabled field gives up the keyboard. TalkBack goes to it
    /// when it appears, so for a missed answer it first says what was wrong.
    /// </summary>
    private ComposableNode QuizLine(NativeQuizState state, NativeQuizPrompt prompt, double dp, AndroidVisualPalette palette)
    {
        var again = state.RequiresCorrection;
        var label = DailyReviewWords.Format("DailyReview_YourAnswer", LanguageName(QuizAsksWord(prompt) ? state.TargetLanguage : state.NativeLanguage));
        return TypingLine(again ? "native.quiz.correction" : NativeAccess.QuizAnswer,
            again ? JoinSaid(" ", QuizMissedSaid(state, prompt), QuizWords["VocabQuiz_TypeToGoOn"]) : label,
            state.TurnId, again ? Correction : Answer, wraps: false, again,
            enabled: state.Phase == NativePhase.Ready && state.CanSubmit || again, dp, () => { }, again ? SubmitCorrection : SubmitTextAnswer, palette);
    }

    private static string? QuizMissedSaid(NativeQuizState state, NativeQuizPrompt prompt) => QuizMissed(state, prompt) is not { } missed ? null
        : JoinSaid(" ", DailyReviewWords.Format("DailyReview_YouWroteSpoken", missed.Input), DailyReviewWords.Format("DailyReview_CorrectAnswerSpoken", missed.Correct),
            QuizDifference(missed, prompt));

    private static string? QuizDifference(MissedAnswer missed, NativeQuizPrompt prompt) =>
        QuizAsksWord(prompt) ? DailyReviewWords.Difference(missed.Compared) : null;

    // ---- What follows from it -----------------------------------------------------------------

    private List<ComposableNode> QuizExplained(NativeQuizState state, NativeQuizPrompt prompt, VocabQuizVerdict? verdict, bool two, bool tight, AndroidVisualPalette palette)
    {
        const string id = NativeAccess.QuizFeedback;
        if (verdict is null)
            return state.Phase == NativePhase.Ready && prompt.IsTargetLanguagePrompt ? QuizSampleSentences(state, two, palette) : [];
        var lines = new List<ComposableNode>();
        double size = two ? tight ? 17 : 20 : 18;
        if (QuizMissed(state, prompt) is { } missed)
        {
            // What was typed again is not it either.
            var again = state.ErrorKey == NativeText.CorrectionRequired;
            if (!(again && tight) && QuizDifference(missed, prompt) is { } difference)
                lines.Add(ActivitySized(id, difference, size, palette.Text, FontWeight.SemiBold));
            if ((!tight || again) && state.RequiresCorrection)
                lines.Add(TypeToGoOn(id + ".go-on", again, palette));
            return lines;
        }
        // Only the word that was mixed up with this one is named: the others may still be asked.
        // A sentence that was open before the answer stays as it is.
        List<ComposableNode> said = [];
        if (verdict.IsRight && state is { SentenceHintsExpanded: true, SentenceHints.IsDefaultOrEmpty: false })
            said = QuizInASentence(state.SentenceHints.Select(hint => hint.TargetSentence), two, palette);
        else if (verdict is { Caption: { } caption, Detail: { } detail })
            said.AddRange([ActivitySmall(id + ".caption", caption, palette), ActivityWords(id + ".detail", detail, two ? 24 : 20, palette.Text, FontWeight.SemiBold)]);
        if (QuizPictureCame(state))
        {
            var came = new Row(Arrangement.SpacedBy(12), two ? Alignment.Vertical.Bottom : Alignment.Vertical.Top) { Modifier.FillMaxWidth().TestTag("native.quiz.photo.came") };
            var photo = RenderQuizThumbnail(state, prompt, two ? 140 : 56, palette);
            if (two)
            {
                // The place of the picture is there without it, so its button stays under the finger.
                came.Add(new Box { Modifier.Weight(1f), photo ?? new Box() });
                came.Add(QuizPhotoToggle(prompt, palette));
                lines.Add(came);
            }
            else
            {
                // Over the choices there is little height: small, beside what is said, whose lines stay as far
                // apart as without it, so a sentence that was open does not move. It opens large.
                var beside = new Column(Arrangement.SpacedBy(12)) { Modifier.Weight(1f) };
                foreach (var line in said)
                    beside.Add(line);
                came.Add(beside);
                came.Add(photo is null ? QuizPhotoToggle(prompt, palette) : new Box { Modifier.Size(80, 56), photo });
                said = [came];
            }
        }
        if (state.FeedbackMnemonicText is { Length: > 0 } mnemonic)
            lines.Add(new Column(Arrangement.SpacedBy(4))
            {
                Modifier.FillMaxWidth().TestTag(id + ".mnemonic"),
                ActivitySmall(id + ".mnemonic.label", Localize(NativeText.QuizMnemonic), palette),
                ActivitySized(id + ".mnemonic.text", mnemonic, size, palette.Text),
            });
        // Beside the choices this ends at the foot of its pane, and under the word it begins there: the rest goes where it moves nothing.
        return two ? [.. lines, .. said] : [.. said, .. lines];
    }

    private List<ComposableNode> QuizQuestionButtons(NativeQuizState state, AndroidVisualPalette palette)
    {
        // Check follows the field on its own, so the other letters redraw nothing.
        ComposableNode Check(string id, Action command, bool enabled) => new Composed(_ => QuizButton(QuizWords["DailyReview_Check"], id, command,
            enabled: enabled && !string.IsNullOrWhiteSpace((state.RequiresCorrection ? Correction : Answer).Value.Text)));
        if (state.Phase == NativePhase.Error)
            return QuizRetryButtons();
        if (state.RequiresCorrection)
            return ActivityPair(QuizScreen, QuizButton(Localize(NativeText.QuizOverride), "native.quiz.override", OverrideQuiz, primary: false),
                Check("native.quiz.correction.submit", SubmitCorrection, true));
        if (state.Phase == NativePhase.Feedback)
            return [QuizNext(state, palette)];
        if (state.Mode == "Text")
            return [Check("native.quiz.answer.submit", SubmitTextAnswer, state.CanSubmit)];
        return [state.ChoicesHidden ? QuizButton(Localize("NativeVocabQuiz_ShowChoices"), "native.quiz.choices.reveal", RevealQuizChoices)
            : KeptPlace(Action(Localize(NativeText.QuizNext), "native.quiz.next.place", () => { }, false))];
    }

    // ---- How well the word is known -----------------------------------------------------------

    /// <summary>In the place of the answer; the question stays where it was, and the answer is not shown.</summary>
    private ActivityPage QuizFactsPage(NativeQuizState state, NativeQuizPrompt prompt, VocabQuizWordFacts facts, bool two, AndroidVisualPalette palette)
    {
        const string id = NativeAccess.QuizDetails;
        List<ComposableNode> buttons = [QuizButton(QuizWords["VocabQuiz_BackToQuestion"], id + ".back", DismissOverlay)];
        List<ComposableNode> rows =
        [
            ActivityTitle(id + ".heading", QuizWords["VocabQuiz_HowWell"], two ? 26 : 22, palette.Text),
            ActivitySized(id + ".status", QuizWords.Status(facts.Status), 20, facts.Status == LearningStatus.Known ? palette.Success : palette.PrimaryText, FontWeight.SemiBold),
        ];
        foreach (var fact in QuizWords.Facts(facts, DateTime.UtcNow))
        {
            var key = $"{id}.{fact.Id}";
            var said = new Column(Arrangement.SpacedBy(2)) { Modifier.Weight(1f), ActivitySized(key + ".label", fact.Label, 20, palette.Text, FontWeight.SemiBold) };
            if (fact.Note is { } note)
                said.Add(ActivitySmall(key + ".note", note, palette));
            var row = new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().TestTag(key).Semantics(mergeDescendants: true, _ => { }),
                said,
            };
            if (fact.Value.Length > 0)
                row.Add(ActivitySized(key + ".value", fact.Value, 22, palette.Text, FontWeight.SemiBold));
            rows.AddRange([row, new HorizontalDivider { Color = palette.Border }]);
        }
        rows.Add(ActivitySmall(id + ".schedule", QuizWords.Schedule(facts), palette));
        if (!two)
            return new(_ => new([QuizProgress(state, bare: false, palette)], rows, []), null, buttons);
        var asked = QuizWritten(state, prompt);
        return new(room => new([QuizProgress(state, bare: false, palette), SteadyTitle("native.quiz.instruction", QuizInstruction(state, prompt), two, palette.Text)],
                asked.Length > 0 ? [QuizAsked(asked, prompt, room.Width, two, tight: false, palette)] : [], []),
            _ => new([], rows, []), buttons, Steady: true);
    }
}
