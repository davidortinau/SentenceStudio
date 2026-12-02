using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// Issue 431 (Captain, 2026-11-29): "Something is causing the keyboard to reopen when it's
/// already open." Every update of the scene mounted a new quiz page, so the answer field the
/// learner was typing in was taken away and a new one took its focus: the keyboard closed and
/// opened again (the prompt's autoplay ending is one such update). The scene is not built
/// outside the iOS head, so this reads its source; what decides it,
/// <c>QuizPageSource.KeepsMounted</c>, runs in the view tests ("Quiz typed answer: an update
/// that draws the same page keeps the field the learner is in").
/// </summary>
public sealed class NativeQuizMountedPageContractTests
{
    [Fact]
    public void AnUpdateOfTheOpenQuiz_DrawsANewPageOnlyWhenTheMountedOneIsNotKept()
    {
        var scene = ReadHead("App/ApplicationScene.cs");
        var start = scene.IndexOf("private void UpdateQuiz()", StringComparison.Ordinal);
        var end = scene.IndexOf("private void StartQuizProgressIfGraded()", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        var update = scene[start..end];

        var replace = update.IndexOf("Replace(_quizSlot,", StringComparison.Ordinal);
        Assert.True(replace >= 0);
        // The mounted quiz page is replaced in one place, and only past the check.
        Assert.Equal(replace, update.LastIndexOf("Replace(_quizSlot,", StringComparison.Ordinal));
        var kept = update.IndexOf("if (!QuizPageSource.KeepsMounted(_quizPageSource, source,",
            StringComparison.Ordinal);
        Assert.True(kept >= 0 && kept < replace,
            "UpdateQuiz replaces the mounted quiz page without asking whether the next page "
            + "would draw the same: the answer field under the learner's typing is remounted "
            + "and the keyboard closes and opens again.");
        // The check reads the mounted field (its text and focus), not what it was built with.
        Assert.Contains("Find(_quizSlot, NativeAccess.QuizAnswer)", update[kept..replace]);
        // What the mounted page was drawn from is recorded when it is pushed and when it is replaced.
        Assert.Equal(2, update.Split("_quizPageSource = ").Length - 1);

        // The controller answers from the same inputs the page is built from.
        var controller = ReadHead("App/ApplicationController.Quiz.cs");
        Assert.Contains("QuizViewState, QuizInputs());", controller);
        Assert.Contains("var inputs = QuizInputs();", controller);
        Assert.Contains("return QuizView.Page(style, QuizViewState, inputs,", controller);

        // The check sets the state's elapsed time aside because no quiz view draws it. One
        // that starts to must take it out of what KeepsMounted sets aside.
        var views = Path.GetDirectoryName(Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(CurrentFile())!,
            "../../src/SentenceStudio.Native.iOS/Features/Quiz/QuizView.cs")))!;
        foreach (var file in Directory.GetFiles(views, "*.cs"))
            if (Path.GetFileName(file) != "QuizPageSource.cs")
                Assert.DoesNotContain(".Elapsed", File.ReadAllText(file));
    }

    /// <summary>
    /// Issue 443: Submit or Play on a typed turn starts a busy action, and the page drawn for
    /// it had a disabled answer field, so the keyboard closed (and opened again for a
    /// correction). A busy action now leaves the mounted page, and the scene shows it on that
    /// page. What the page then shows runs in the view tests ("Quiz typed answer: a busy
    /// action keeps the field the learner is in and dims Submit in place").
    /// </summary>
    [Fact]
    public void ABusyAction_LeavesTheMountedQuizPageAndIsShownOnIt()
    {
        // Whether an action runs is set aside when the mounted page is compared with the next.
        var source = ReadHead("Features/Quiz/QuizPageSource.cs");
        var compared = source[source.IndexOf("mounted.Inputs with", StringComparison.Ordinal)..];
        compared = compared[..compared.IndexOf("== next.Inputs", StringComparison.Ordinal)];
        Assert.True(compared.Contains("Busy = next.Inputs.Busy", StringComparison.Ordinal),
            "A busy action (Submit being graded, the prompt playing) draws a new quiz page "
            + "with a disabled answer field under the learner's typing: the keyboard closes.");

        // The scene shows the action on the kept page, in the branch that does not replace it.
        var scene = ReadHead("App/ApplicationScene.cs");
        var start = scene.IndexOf("private void UpdateQuiz()", StringComparison.Ordinal);
        var end = scene.IndexOf("private void StartQuizProgressIfGraded()", StringComparison.Ordinal);
        var update = scene[start..end];
        var replace = update.IndexOf("Replace(_quizSlot,", StringComparison.Ordinal);
        var shown = update.IndexOf("QuizQuestionView.ShowBusy(", StringComparison.Ordinal);
        Assert.True(shown > replace && replace >= 0,
            "The kept quiz page does not show that an action runs: Submit looks available.");
        Assert.Contains("_quizSlot, _style, source.State, source.Inputs.Busy);", update[shown..]);

        // What is typed while the action runs asks the controller, not the page's first state.
        Assert.Contains("IsBusy = () => _busy,", ReadHead("App/ApplicationController.Quiz.cs"));
        Assert.Contains("CanSubmitNow(state, busyNow?.Invoke() ?? busy, value)",
            ReadHead("Features/Quiz/QuizQuestionView.cs"));
        Assert.Equal(2, ReadHead("Features/Quiz/QuizView.cs")
            .Split("actions.IsBusy").Length - 1);
    }

    /// <summary>
    /// Issue 443, from the review of its pull request: the kept page is inside the tab view,
    /// and the scene disabled the whole tab view while an action ran. The bridge draws every
    /// node with <c>.disabled(!node.isEnabled)</c>, so the kept field was disabled through
    /// its ancestor whatever it said itself, and the keyboard still closed. The shell now
    /// stays enabled around a kept field, and what the disabled shell used to refuse is
    /// refused where it is asked for.
    /// </summary>
    [Fact]
    public void ABusyAction_LeavesTheShellAroundTheKeptQuizFieldEnabled()
    {
        var scene = ReadHead("App/ApplicationScene.cs");
        Assert.True(scene.Contains(
                "_tabs.IsEnabled = !_app.NavigationBlocked || KeepsQuizFieldThroughAction();",
                StringComparison.Ordinal),
            "A busy action disables the tab view the quiz page is in, and the answer field "
            + "with it: the kept field gives up the keyboard.");
        var keeps = scene[scene.IndexOf(
            "private bool KeepsQuizFieldThroughAction()", StringComparison.Ordinal)..];
        keeps = keeps[..keeps.IndexOf("private void UpdateQuiz()", StringComparison.Ordinal)];
        Assert.Contains("_app.IsQuizActionAloneBlocking", keeps);
        Assert.Contains("QuizPageSource.KeepsMounted(_quizPageSource,", keeps);
        // Back is still held by the stack while the action runs.
        Assert.Contains("!_app.NavigationBlocked || _app.CanNavigateBackDuringQuizAudio", scene);

        // Only a running action: any other block still disables the shell.
        var app = ReadHead("App/ApplicationController.cs");
        Assert.Contains(
            "IsQuizActionAloneBlocking => _busy && IsQuizOpen && !_nativePopPending",
            app);
        Assert.Contains("&& !IsNavigationBlockedOffAction;", app);

        // What had no guard but the disabled shell has one of its own.
        var quiz = ReadHead("App/ApplicationController.Quiz.cs");
        var details = quiz[quiz.IndexOf("private void OpenQuizDetails()", StringComparison.Ordinal)..];
        Assert.Contains("if (_quiz is null || _busy || !IsQuizOpen",
            details[..details.IndexOf("_quiz.OpenDetails()", StringComparison.Ordinal)]);
        Assert.Contains("if (_quiz is null || _busy || !_quizState.CanShowSentenceHints)", quiz);
        Assert.Contains("IsSamEntryEnabled => IsSamEntryVisible && !IsQuizActionAloneBlocking;",
            ReadHead("App/ApplicationController.Sam.cs"));
        var sam = ReadHead("App/ApplicationScene.Sam.cs");
        Assert.Equal(2, sam.Split("_app.IsSamEntryEnabled").Length - 1);
        Assert.DoesNotContain("IsEnabled = _app.IsSamEntryVisible", sam);
        Assert.DoesNotContain("enabled = _app.IsSamEntryVisible", sam);
    }

    /// <summary>
    /// Issue 443, from the second review of its pull request: with the shell enabled around a
    /// kept field, the quiz's More menu can be opened while the prompt plays or an answer is
    /// graded, and "Use in a sentence" had no guard of its own. It changed the presenter to
    /// the sentence card at once; the playback's end then drew the question again and the
    /// card was gone. Every action of the menu now refuses while an action runs, before it
    /// changes anything, so the question and the field stay through the playback and the
    /// shortcut works after it.
    /// </summary>
    [Fact]
    public void ABusyAction_IsNotCutAcrossByTheQuizMenu()
    {
        var quiz = ReadHead("App/ApplicationController.Quiz.cs");
        // The three actions the toolbar's menu is given.
        Assert.Contains(
            "OpenQuizSentence, ToggleQuizPhotoText, DismissQuizPhoto,", quiz);
        Assert.Contains("OnQuizPhotoFailed, out photoCover, MarkQuizWordKnown);", quiz);

        var sentence = Body(quiz, "internal void OpenQuizSentence()");
        var opens = sentence.IndexOf("_quiz.OpenSentenceShortcut()", StringComparison.Ordinal);
        var guard = sentence.IndexOf(
            "if (_quiz is null || _busy || !CanOpenQuizSentence)", StringComparison.Ordinal);
        Assert.True(guard >= 0 && opens > guard,
            "Use in a sentence, chosen while the prompt plays, puts the sentence card over "
            + "the question; the playback's end draws the question again and the card is gone.");
        // Nothing of the turn is cancelled or changed before the refusal.
        Assert.True(sentence.IndexOf("CancelQuizAutoPlay()", StringComparison.Ordinal) > guard
            && sentence.IndexOf("CancelAutoAdvance()", StringComparison.Ordinal) > guard);

        var known = Body(quiz, "private void MarkQuizWordKnown()");
        var knownGuard = known.IndexOf(
            "if (_quiz is not { } quiz || _busy || !IsQuizOpen", StringComparison.Ordinal);
        Assert.True(knownGuard >= 0
            && known.IndexOf("CancelQuizAutoPlay()", StringComparison.Ordinal) > knownGuard);

        // The photo's text toggle changes nothing itself: it runs as an action, and an action
        // is refused while one runs.
        var photoText = Body(quiz, "internal void ToggleQuizPhotoText()");
        Assert.Contains("Run(async () => _quizState = await _quiz.SetPhotoTextVisibleAsync(",
            photoText);
        Assert.DoesNotContain("Publish()", photoText);
        var run = Body(ReadHead("App/ApplicationController.cs"), "private void Run(Func<Task> action)");
        Assert.Contains("if (_disposed || _busy)", run);
    }

    /// <summary>
    /// Issue 443, the reported case: after a wrong typed answer the scene mounted a new page
    /// for the correction, so the focused field left and a new one asked for the focus, and
    /// the keyboard closed and opened again. The correction is now drawn into the mounted
    /// page around the field the learner is in. What that page then shows runs in the view
    /// tests ("Quiz typed answer: a busy action keeps the field the learner is in and dims
    /// Submit in place").
    /// </summary>
    [Fact]
    public void AWrongTypedAnswer_TurnsTheMountedFieldIntoTheCorrectionField()
    {
        var scene = ReadHead("App/ApplicationScene.cs");
        var start = scene.IndexOf("private void UpdateQuiz()", StringComparison.Ordinal);
        var end = scene.IndexOf("private void StartQuizProgressIfGraded()", StringComparison.Ordinal);
        var update = scene[start..end];
        var replace = update.IndexOf("Replace(_quizSlot,", StringComparison.Ordinal);
        var asks = update.IndexOf(
            "QuizPageSource.AsksForCorrectionInPlace(_quizPageSource, source,",
            StringComparison.Ordinal);
        var inPlace = update.IndexOf(
            "QuizView.CorrectInPlace(_quizSlot.Children[0], next)", StringComparison.Ordinal);
        Assert.True(asks >= 0 && inPlace > asks && replace > inPlace,
            "A wrong typed answer mounts a new quiz page for the correction: the field the "
            + "learner is in is taken away, a new one asks for the focus, and the keyboard "
            + "closes and opens again.");
        // The mounted page is replaced only when the correction could not be drawn into it,
        // and the mounted photo cover is given up only with the page.
        Assert.Contains("if (!(QuizPageSource.AsksForCorrectionInPlace(", update);
        Assert.Contains("Replace(_quizSlot, next);", update);
        Assert.DoesNotContain("out _quizPhotoCover", update[asks..]);
        Assert.True(update.IndexOf("_quizPhotoCover = nextPhotoCover;", StringComparison.Ordinal) > replace);

        // The page keeps the field and everything above it, and takes the rest.
        var page = ReadHead("Features/Quiz/QuizView.cs");
        var correct = Body(page, "internal static bool CorrectInPlace(SwiftView mounted, SwiftView next)");
        Assert.Contains("QuizQuestionView.TurnIntoCorrection(mountedPath[^1], nextPath[^1])", correct);
        var question = ReadHead("Features/Quiz/QuizQuestionView.cs");
        var turn = Body(question,
            "internal static bool TurnIntoCorrection(SwiftView mountedContent, SwiftView nextContent)");
        Assert.Contains("field.Placeholder = nextField.Placeholder;", turn);
        Assert.Contains("handlers.Submit = nextHandlers.Submit;", turn);
        Assert.Contains("if (ReferenceEquals(row, field))", turn);

        // The mounted scroll cannot take the bottom anchor in place (the bridge would build it
        // and the field again), so the typed turn's page has it from the start, as the
        // correction's own page does: the banner that comes in above the field leaves the
        // field and its buttons above the keyboard on a short screen (issue 254).
        Assert.Contains(
            "Phase: NativePhase.Feedback, Mode: \"Text\", RequiresCorrection: true }\n"
            + "                or { Phase: NativePhase.Ready, Mode: \"Text\", Sentence: null },",
            page.ReplaceLineEndings("\n"));
        Assert.Contains(".WithScrollAnchoredToBottom(keepEndVisible)", page);
        Assert.DoesNotContain("WithScrollAnchoredToBottom", correct);

        // The controller still empties the answer and keeps the focus for the correction.
        var quiz = ReadHead("App/ApplicationController.Quiz.cs");
        Assert.Contains(
            "_answer = string.Empty;\n                        _quizInputFocused = true;",
            quiz.ReplaceLineEndings("\n"));
    }

    /// <summary>The member that starts with <paramref name="signature"/>, to the next member.</summary>
    private static string Body(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"{signature} is not in the source.");
        var end = source.IndexOf("\n    }\n", start, StringComparison.Ordinal);
        return end < 0 ? source[start..] : source[start..end];
    }

    private static string ReadHead(string file) => File.ReadAllText(
        Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(CurrentFile())!,
            "../../src/SentenceStudio.Native.iOS", file)));

    private static string CurrentFile([CallerFilePath] string file = "") => file;
}
