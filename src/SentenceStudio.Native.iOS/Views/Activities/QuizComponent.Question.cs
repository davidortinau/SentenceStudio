using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>A question and what became of its answer, chosen or typed, and how well the word is known.</summary>
internal sealed partial class QuizComponent
{
    private static bool AsksWord(NativeQuizPrompt prompt) => !prompt.IsTargetLanguagePrompt;

    private static bool IsAnswered(NativeQuizState state) => state.AnswerWasCorrect is not null;

    private Element QuestionLayout(NativeQuizState state, NativeQuizPrompt prompt, AppStyle style)
    {
        var two = _screen.TwoPanes(style);
        var typed = state.Mode == "Text";
        // One column over the keyboard: the rows, the line, the reason and Check all have to stay in view.
        var tight = typed && _screen.IsShort(style) && (!IsAnswered(state) || state.RequiresCorrection);
        var verdict = Verdict(state, prompt);
        List<Element> top = [.. Notices(state, style), Progress(state, tight, style)];
        _screen.Steady = !typed;
        if (!IsAnswered(state))
            _picturedTurn = HasPicture(prompt) ? state.TurnId : null;
        // A missed typed answer has the word it asks for there, and what is wrong with it below.
        if (verdict is not null && !(typed && !verdict.IsRight))
            top.Add(ActivityScreen.Title(NativeAccess.QuizFeedback, verdict.Title, two, style, verdict.IsRight ? AppColors.Success : null, Speech));
        else if (!typed)
            top.Add(ActivityScreen.Title("native.quiz.instruction", Instruction(state, prompt), two, style));
        var about = About(state, prompt, two, tight, style);
        var answer = typed ? Typed(state, prompt, two, style) : Choices(state, prompt, two, style);
        return _screen.Practice(top, about, answer, Explained(state, prompt, verdict, two, tight, style), Buttons(state, prompt, verdict, style), style);
    }

    private string Instruction(NativeQuizState state, NativeQuizPrompt prompt)
    {
        var word = AsksWord(prompt);
        return _text.Question(prompt.ShowWrittenPrompt ? VocabQuizCue.Read : prompt.ShowPhoto || prompt.PhotoRequested ? VocabQuizCue.Look : VocabQuizCue.Listen,
            word, state.Mode == "Text", word ? LanguageName : NativeName);
    }

    private (string Word, string Meaning) Sides(NativeQuizState state, NativeQuizPrompt prompt)
    {
        var (asked, answer) = (state.Asked ?? string.Empty, state.CorrectAnswerAfterGrading?.Trim() ?? string.Empty);
        return AsksWord(prompt) ? (answer, asked) : (asked, answer);
    }

    private VocabQuizVerdict? Verdict(NativeQuizState state, NativeQuizPrompt prompt)
    {
        if (state.AnswerWasCorrect is not { } right)
            return null;
        var (word, meaning) = Sides(state, prompt);
        var chosen = right || state.Mode == "Text" ? null
            : state.Choices.FirstOrDefault(choice => string.Equals(choice.Text, state.SelectedAnswer, StringComparison.OrdinalIgnoreCase))?.Other;
        return _text.Verdict(word, meaning, AsksWord(prompt), right, state.Overridden, chosen, state.Overridden ? null : state.CompleteForm, state.Example);
    }

    // ---- What is asked ------------------------------------------------------------------------

    /// <summary>The question that had a picture before it was answered.</summary>
    private string? _picturedTurn;

    private static bool HasPicture(NativeQuizPrompt prompt) => prompt.Photo is not null && (prompt.PhotoRequested || prompt.ShowPhoto || prompt.CanTogglePhoto);

    /// <summary>The picture came with the answer to a choice: it and its button stand with what is said of the answer, where they move nothing.</summary>
    private bool PictureCame(NativeQuizState state, NativeQuizPrompt prompt) =>
        state.Mode != "Text" && IsAnswered(state) && HasPicture(prompt) && _picturedTurn != state.TurnId;

    private Element? Thumbnail(NativeQuizState state, NativeQuizPrompt prompt, double height)
    {
        if (state.TurnId is not { } turn || prompt is not { PhotoRequested: true, Photo: { Bytes.Length: > 0 } photo })
            return null;
        controller.QuizPhotoShown(turn);
        return new ActionButton("native.quiz.photo.thumbnail")
        {
            Style = "plain",
            IsEnabled = !controller.IsBusy && prompt.ShowPhoto,
            Action = controller.OpenQuizPhoto,
            Children = [new ByteImage("native.quiz.photo.image") { Data = photo.Bytes, ContentMode = "fit", Height = height, Label = Text(prompt.PhotoAccessibilityKey) }],
        };
    }

    private Element PhotoToggle(NativeQuizPrompt prompt) => AnswerParts.Circle("native.quiz.photo.toggle", prompt.ShowPhoto ? "eye.slash" : "photo",
        Text(prompt.ShowPhoto ? "NativeVocabQuiz_HideImage" : "NativeVocabQuiz_ShowImage"), controller.ToggleQuizPhoto, !controller.IsBusy);

    private List<Element> About(NativeQuizState state, NativeQuizPrompt prompt, bool two, bool tight, AppStyle style)
    {
        var lines = new List<Element>();
        var typed = state.Mode == "Text";
        var width = _screen.SubjectWidth(style);
        var came = PictureCame(state, prompt);
        if (!came && !(tight && IsAnswered(state)) && Thumbnail(state, prompt, tight ? 64 : two ? 180 : 120) is { } photo)
            lines.Add(photo);
        var written = state.Asked ?? (prompt.ShowWrittenPrompt ? prompt.PromptText?.Trim() : null);
        var pictured = !came && (prompt.ShowPhoto || prompt.PhotoRequested);
        // Answered with a choice, a word that was heard stands where its button said to play it again.
        var listens = prompt.CanPlayPromptAudio && !pictured && (written is null || !typed && !prompt.ShowWrittenPrompt);
        if (listens)
            lines.Add(new VStack("native.quiz.listen")
            {
                Spacing = 10,
                Children =
                [
                    AnswerParts.Circle("native.quiz.play-prompt", "speaker.wave.2.fill", Text("VocabQuiz_PlayAgain"), controller.PlayQuizPrompt, prominent: two ? 132 : tight ? 64 : 88),
                    .. tight ? [] : new Element[]
                    {
                        // The word is in another font than the label, and its line is taller.
                        style.Sized("native.quiz.play-prompt.label", written ?? _text["VocabQuiz_PlayAgain"], 20 * style.TextScale, 600,
                            speechLanguage: written is not null && !AsksWord(prompt) ? Speech : string.Empty).Frame(minHeight: 30 * style.TextScale),
                    },
                ],
            }.Frame(maxWidth: double.PositiveInfinity));
        else if (written is { Length: > 0 })
            lines.Add(Asked(written, prompt, typed, two, tight, width, style));
        else if (pictured && !typed)
            // A word that is only seen has its place under the picture before it comes.
            lines.Add(ActivityScreen.Kept(Asked("가", prompt, typed, two, tight, width, style)));
        // Over the keyboard the picture is small, beside the word.
        if (tight && lines.Count == 2)
            lines = [new HStack("native.quiz.photo.row") { Spacing = LayoutMetrics.ItemGap, Children = [.. lines] }];
        if (typed && !IsAnswered(state))
            lines.Add(style.Sized("native.quiz.instruction", Instruction(state, prompt), (two ? 22 : 18) * (tight ? Math.Min(style.TextScale, 1.3) : style.TextScale)));
        if (tight && IsAnswered(state))
            return lines;
        var tools = Tools(state, prompt, listens, style);
        // In one column the height is the answer's: the buttons stand beside the word once there are few of them.
        if (!two && !ActivityScreen.Stacks(style) && lines.Count > 0 && tools.Count is > 0 and < 3)
            lines[0] = new HStack("native.quiz.prompt.row")
            {
                Spacing = LayoutMetrics.ItemGap,
                Children = [lines[0].Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading), .. tools],
            };
        else if (tools.Count > 0)
            lines.Add(new HStack("native.quiz.prompt.actions") { Spacing = 10, Children = [.. tools] });
        return lines;
    }

    private Element Asked(string asked, NativeQuizPrompt prompt, bool typed, bool two, bool tight, double width, AppStyle style)
    {
        if (!AsksWord(prompt))
            return Parts(style).Word(NativeAccess.QuizQuestion, asked, tight ? 48 : two ? 76 : 60, width, SquareTone.Plain, asked);
        var longest = asked.Split(' ').Max(word => word.Length);
        double size = tight ? 24 : two ? longest > 9 || asked.Length > 24 ? 34 : 46 : asked.Length > 24 ? 24 : 32;
        // A word is never broken: at a large text size the longest one decides.
        var points = Math.Min(size * (tight ? Math.Min(style.TextScale, 1.3) : style.TextScale), width / (Math.Max(longest, 4) * 0.62));
        return style.Sized(NativeAccess.QuizQuestion, asked, points, 700);
    }

    /// <summary>The round buttons under the word: its sound, a sentence with it, its picture, and how well it is known.</summary>
    private List<Element> Tools(NativeQuizState state, NativeQuizPrompt prompt, bool listens, AppStyle style)
    {
        var tools = new List<Element>();
        var open = state.Phase is NativePhase.Ready or NativePhase.Feedback;
        var busy = controller.IsBusy;
        if (prompt.CanPlayPromptAudio && !listens)
            tools.Add(AnswerParts.Circle("native.quiz.play-prompt", "speaker.wave.2.fill", Text("VocabWordEdit_PlayAudio"), controller.PlayQuizPrompt));
        if (prompt.IsTargetLanguagePrompt && state.CanShowSentenceHints && (state.Phase == NativePhase.Ready || state.Mode != "Text"))
            tools.Add(AnswerParts.Circle("native.quiz.hints.toggle", "text.alignleft", Text(state.SentenceHintWriting ? "VocabQuiz_SampleSentenceWriting"
                : state.SentenceHintsExpanded ? "VocabQuiz_HideSampleSentences" : "VocabQuiz_ShowSampleSentences"), controller.ToggleQuizSentenceHints, !busy && !state.SentenceHintWriting && state.Phase == NativePhase.Ready));
        if (HasPicture(prompt) && !PictureCame(state, prompt))
            tools.Add(PhotoToggle(prompt));
        if (open)
            tools.Add(AnswerParts.Circle(NativeAccess.QuizDetails, "info.circle", _text["VocabQuiz_HowWell"], controller.OpenQuizDetails, !busy));
        return tools;
    }

    /// <summary>A sentence with the word, asked for before the answer or shown after a right one: the same piece in the same place.</summary>
    private List<Element> InASentence(IEnumerable<string> sentences, bool two, AppStyle style) =>
    [
        Parts(style).Small(NativeAccess.QuizFeedback + ".caption", _text["VocabQuiz_InASentence"]),
        .. sentences.Select((sentence, at) => style.Sized($"{NativeAccess.QuizFeedback}.detail{(at == 0 ? string.Empty : $".{at}")}", sentence, (two ? 24 : 20) * style.TextScale, 600, speechLanguage: Speech).FixedSize(false, true)),
    ];

    private List<Element> SampleSentences(NativeQuizState state, bool two, AppStyle style)
    {
        if (state.SentenceHintWriting)
            return [new HStack("native.quiz.hints.writing")
            {
                Spacing = LayoutMetrics.ItemGap,
                Children =
                [
                    new Progress("native.quiz.hints.writing.spinner") { Title = string.Empty, AccessibilityText = Text("VocabQuiz_SampleSentenceWriting") },
                    style.Sized("native.quiz.hints.writing.text", Text("VocabQuiz_SampleSentenceWriting"), LabelSize * style.TextScale, color: AppColors.Secondary),
                ],
            }];
        if (state.SentenceHintFailed)
            return [style.InlineMessage("native.quiz.hints.failed", Text("VocabQuiz_SampleSentenceFailed"), NativeMessageKind.Warning, Text, compact: true)];
        return state.SentenceHintsExpanded && !state.SentenceHints.IsDefaultOrEmpty
            ? InASentence(state.SentenceHints.Select(hint => hint.TargetSentence), two, style) : [];
    }

    // ---- The answer ---------------------------------------------------------------------------

    private List<Element> Choices(NativeQuizState state, NativeQuizPrompt prompt, bool two, AppStyle style)
    {
        var hidden = state is { ChoicesHidden: true, Phase: NativePhase.Ready };
        var answered = IsAnswered(state);
        var lettered = AsksWord(prompt) && state.CanPlayAnswerAudio;
        var enabled = state.Phase == NativePhase.Ready && !controller.IsBusy && (hidden || state.CanSubmit);
        var rows = new List<Element>();
        for (var index = 0; index < (state.Choices.IsDefault ? 0 : state.Choices.Length); index++)
        {
            var (at, choice) = (index, state.Choices[index]);
            var right = answered && string.Equals(choice.Text, state.CorrectAnswerAfterGrading, StringComparison.OrdinalIgnoreCase);
            var chosen = string.Equals(choice.Text, state.SelectedAnswer, StringComparison.OrdinalIgnoreCase);
            var letter = ((char)('A' + index)).ToString();
            var said = lettered && !answered ? letter : choice.Text.Trim();
            var row = Parts(style).Listed($"{NativeAccess.QuizChoice}.{index}", said, right, answered && chosen && !right, hidden,
                lettered && !answered ? string.Format(AppController.Text("NativeVocabQuiz_ChooseChoice"), letter) : said, enabled, two,
                hidden ? controller.RevealQuizChoices : () => controller.SelectQuizChoice(choice.Text));
            rows.Add(!lettered || hidden ? row : new HStack($"{NativeAccess.QuizChoice}.{index}.option")
            {
                Spacing = 10,
                Children = [AnswerParts.Circle($"native.quiz.choice.audio.{index}", "speaker.wave.2.fill", string.Format(AppController.Text("NativeVocabQuiz_PlayChoice"), letter),
                    () => controller.PlayQuizChoiceAudio(at), !controller.IsBusy), row],
            });
        }
        return rows;
    }

    private List<Element> Typed(NativeQuizState state, NativeQuizPrompt prompt, bool two, AppStyle style)
    {
        const string id = NativeAccess.QuizAnswer;
        var width = _screen.AnswerWidth(style);
        var asksWord = AsksWord(prompt);
        var speech = asksWord ? Speech : string.Empty;
        // The line stays enabled while a check runs: a disabled field gives up the keyboard.
        Element Line(double size, double room) => _line.Draw(_text.Answers.Format("DailyReview_YourAnswer", asksWord ? LanguageName : NativeName),
            speech, wraps: false, enabled: state.Phase == NativePhase.Ready && state.CanSubmit || state.RequiresCorrection, size, room, style);
        var wanted = two ? 76 : style.ViewportWidth >= NativeAdaptiveLayout.ActivityColumnWidth ? 104 : 58;
        if (state.AnswerWasCorrect is not { } right)
            return [Line(asksWord ? 56 : 40, width)];
        var (input, correct) = (state.SelectedAnswer?.Trim() ?? string.Empty, state.CorrectAnswerAfterGrading?.Trim() ?? string.Empty);
        return right ? [Parts(style).Right(id, input, wanted * 1.4, width)]
            : Parts(style).Missed(id, new(input, correct, VocabQuizText.Compare(input, correct, asksWord)), wanted, width, _screen.AnswerHeight(style), two, state.RequiresCorrection ? Line : null);
    }

    // ---- What follows from it -----------------------------------------------------------------

    private List<Element> Explained(NativeQuizState state, NativeQuizPrompt prompt, VocabQuizVerdict? verdict, bool two, bool tight, AppStyle style)
    {
        if (verdict is null)
            return state.Phase == NativePhase.Ready && prompt.IsTargetLanguagePrompt ? SampleSentences(state, two, style) : [];
        var lines = new List<Element>();
        var size = (two ? 20 : 18) * style.TextScale;
        if (state.Mode == "Text" && !verdict.IsRight)
        {
            var (input, correct) = (state.SelectedAnswer ?? string.Empty, state.CorrectAnswerAfterGrading ?? string.Empty);
            // What was typed again is not it either.
            var again = state.ErrorKey == NativeText.CorrectionRequired;
            if (!(again && tight) && AsksWord(prompt) && _text.Answers.Difference(AnswerComparison.Of(input, correct)) is { } difference)
                lines.Add(style.Sized(NativeAccess.QuizFeedback, difference, size, 600));
            if ((!tight || again) && state.RequiresCorrection)
                lines.Add(style.Sized(NativeAccess.QuizFeedback + ".go-on", _text["VocabQuiz_TypeToGoOn"], LabelSize * style.TextScale, again ? 600 : 400, again ? AppColors.Danger : AppColors.Secondary));
            return lines;
        }
        List<Element> said = [];
        // Only the word that was mixed up with this one is named: the others may still be asked.
        // What was opened before the answer stays as it is.
        if (verdict.IsRight && state is { SentenceHintsExpanded: true, SentenceHints.IsDefaultOrEmpty: false })
            said.AddRange(InASentence(state.SentenceHints.Select(hint => hint.TargetSentence), two, style));
        else if (verdict is { Caption: { } caption, Detail: { } detail })
            said.AddRange([Parts(style).Small(NativeAccess.QuizFeedback + ".caption", caption), style.Sized(NativeAccess.QuizFeedback + ".detail", detail, (two ? 24 : 20) * style.TextScale, 600, speechLanguage: Speech)]);
        if (PictureCame(state, prompt))
        {
            var photo = Thumbnail(state, prompt, two ? 140 : 56);
            if (two)
                lines.Add(new HStack("native.quiz.photo.came") { Spacing = LayoutMetrics.ItemGap, Children = photo is null ? [PhotoToggle(prompt)] : [photo, PhotoToggle(prompt)] });
            else
                // Over the choices there is little height: small, beside what is said. It opens large.
                said = [new HStack("native.quiz.photo.came")
                {
                    Spacing = LayoutMetrics.ItemGap,
                    Children =
                    [
                        new VStack("native.quiz.photo.said") { Spacing = 2, Alignment = HorizontalAlignment.Leading, Children = [.. said] }.Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading),
                        photo?.Frame(maxWidth: 96) ?? PhotoToggle(prompt),
                    ],
                }];
        }
        if (state.FeedbackMnemonicText is { Length: > 0 } mnemonic)
            lines.AddRange([Parts(style).Small("native.quiz.feedback.mnemonic.label", Text(NativeText.QuizMnemonic)), style.Sized("native.quiz.feedback.mnemonic.text", mnemonic, size)]);
        // Beside the choices this ends at the foot of its pane, and under the word it begins there: the rest goes where it moves less.
        return two ? [.. lines, .. said] : [.. said, .. lines];
    }

    private Element[] Buttons(NativeQuizState state, NativeQuizPrompt prompt, VocabQuizVerdict? verdict, AppStyle style)
    {
        var announcement = Announcement(state, prompt, verdict);
        if (state.Phase == NativePhase.Error)
            return CanRetry(state) ? [Primary("native.quiz.retry", Text(NativeText.Retry), controller.RetryQuiz, style)] : [];
        if (state.RequiresCorrection)
            return [_screen.Pair(style, Secondary("native.quiz.override", Text(NativeText.QuizOverride), controller.OverrideQuizAsCorrect, style),
                Primary("native.quiz.correction", _text["DailyReview_Check"], controller.SubmitQuizCorrection, style, !string.IsNullOrWhiteSpace(controller.QuizAnswer), announcement))];
        if (state.Phase == NativePhase.Feedback)
            return [Next(state, announcement, style)];
        if (state.Mode == "Text")
            return [Primary("native.quiz.submit", _text["DailyReview_Check"], controller.SubmitQuizText, style, state.CanSubmit && !string.IsNullOrWhiteSpace(controller.QuizAnswer))];
        return [state.ChoicesHidden ? Primary("native.quiz.choices.reveal", Text("NativeVocabQuiz_ShowChoices"), controller.RevealQuizChoices, style)
            : ActivityScreen.Kept(Primary("native.quiz.next.place", _text["DailyReview_Next"], static () => { }, style))];
    }

    /// <summary>Right or wrong, what was answered and what is correct: VoiceOver reads it once.</summary>
    private string Announcement(NativeQuizState state, NativeQuizPrompt prompt, VocabQuizVerdict? verdict)
    {
        if (verdict is null)
            return string.Empty;
        if (verdict.IsRight || state.Mode != "Text")
            return $"{verdict.Title}. {(verdict.IsRight ? null : $"{verdict.Caption} {verdict.Detail}")}".Trim();
        var (input, correct) = (state.SelectedAnswer ?? string.Empty, state.CorrectAnswerAfterGrading ?? string.Empty);
        return $"{_text.Answers.Format("DailyReview_YouWroteSpoken", input)} {_text.Answers.Format("DailyReview_CorrectAnswerSpoken", correct)} {(AsksWord(prompt) ? _text.Answers.Difference(AnswerComparison.Of(input, correct)) : null)}".Trim();
    }

    // ---- How well the word is known -----------------------------------------------------------

    /// <summary>Over the question, which stays where it was; the answer is not shown.</summary>
    private Element FactsLayout(NativeQuizState state, NativeQuizPrompt prompt, VocabQuizWordFacts facts, AppStyle style)
    {
        const string id = NativeAccess.QuizDetails;
        var two = _screen.TwoPanes(style);
        List<Element> top = [Progress(state, bare: false, style)];
        List<Element> about = [];
        // The word stays at the height it has in its question.
        _screen.Steady = two && state.Mode != "Text";
        if (two)
        {
            top.Add(_screen.Steady ? ActivityScreen.Title("native.quiz.instruction", Instruction(state, prompt), two, style)
                : style.Sized("native.quiz.instruction", Instruction(state, prompt), 26 * style.TextScale, 600));
            if (prompt is { ShowWrittenPrompt: true, PromptText: { Length: > 0 } written })
                about.Add(Asked(written.Trim(), prompt, false, true, false, _screen.SubjectWidth(style), style));
        }
        List<Element> rows =
        [
            style.Sized(id + ".heading", _text["VocabQuiz_HowWell"], (two ? 26 : 22) * style.TextScale, 600),
            style.Sized(id + ".status", _text.Status(facts.Status), 20 * style.TextScale, 600, facts.Status == SentenceStudio.Shared.Models.LearningStatus.Known ? AppColors.Success : AppColors.PrimaryText),
        ];
        foreach (var fact in _text.Facts(facts, DateTime.UtcNow))
        {
            List<Element> said = [style.Sized($"{id}.{fact.Id}.label", fact.Label, 20 * style.TextScale, 600)];
            if (fact.Note is { } note)
                said.Add(style.Sized($"{id}.{fact.Id}.note", note, LabelSize * style.TextScale, color: AppColors.Secondary).FixedSize(false, true));
            Element name = new VStack($"{id}.{fact.Id}.said") { Spacing = 2, Alignment = HorizontalAlignment.Leading, Children = [.. said] }.Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading);
            Element row = (fact.Value.Length == 0 ? name : new HStack($"{id}.{fact.Id}")
            {
                Spacing = LayoutMetrics.ItemGap,
                Children = [name, style.Sized($"{id}.{fact.Id}.value", fact.Value, 22 * style.TextScale, 600)],
            }).AccessibilityElement(AccessibilityChildBehavior.Combine);
            rows.AddRange([row, new Divider($"{id}.{fact.Id}.line")]);
        }
        rows.Add(Parts(style).Small(id + ".schedule", _text.Schedule(facts)));
        return _screen.Practice(top, about, rows, [], [Primary(id + ".back", _text["VocabQuiz_BackToQuestion"], controller.CloseQuizOverlay, style)], style);
    }
}
