using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AppKit;
using CoreGraphics;
using CoreText;
using Foundation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Data;
using SentenceStudio.Native;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Native.Features.Import;
using SentenceStudio.Native.Features.Lookups;
using SentenceStudio.Native.iOS.Features.Activities;
using SentenceStudio.Contracts.Plans;
using SentenceStudio.Native.iOS.Features.Browse;
using SentenceStudio.Native.iOS.Features.Dashboard;
using SentenceStudio.Native.iOS.Features.Import;
using SentenceStudio.Native.iOS.Features.LearningResources;
using SentenceStudio.Native.iOS.Features.Lookups;
using SentenceStudio.Native.iOS.Features.Onboarding;
using SentenceStudio.Native.iOS.Features.Quiz;
using SentenceStudio.Native.iOS.Features.Sam;
using SentenceStudio.Native.iOS.Features.Vocabulary;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;
using Views = Microsoft.SwiftUI.SwiftUI;

// Real Microsoft.SwiftUI facade nodes need the native bridge and the main thread.
NSApplication.Init();

// The app's own fonts: the files its Info.plist lists under UIAppFonts, and no other, because
// that list is all the iOS app gets (issue 400). Without them every flatly, vapor and sketchy
// text here was drawn in a fallback font, and SwiftUI logged "Unable to update Font
// Descriptor's weight" for each draw (issue 337). What is wrong with the list is said by the
// fonts case below, so that the other cases still run.
// The fonts case can be run by itself against another folder, which is how the case after it
// leaves a file out of the list without touching the app's Info.plist: FontsFromVariable names
// a folder laid out as this program's resources (AppInfo.plist and Fonts), and
// OutsideFontVariable a font file registered before the list is read, as a font installed on
// the Mac is there whatever the list says.
const string FontsCase = "Fonts: a themed text is drawn in the font its theme names, without SwiftUI's weight warning (issue 337)";
// The case after it, named here so that the case of the one-case switch can run it alone.
const string FontsLeftOutCase = "Fonts: a face whose file UIAppFonts leaves out fails the fonts case, with a copy of it elsewhere on this Mac too (issue 400)";
const string FontsFromVariable = "VIEW_TESTS_FONTS_FROM";
const string OutsideFontVariable = "VIEW_TESTS_OUTSIDE_FONT";
var fontsFrom = Environment.GetEnvironmentVariable(FontsFromVariable) is { Length: > 0 } folder ? folder : null;
if (Environment.GetEnvironmentVariable(OutsideFontVariable) is { Length: > 0 } outsideFont
    && CTFontManager.RegisterFontsForUrl(NSUrl.FromFilename(outsideFont), CTFontManagerScope.Process) is { } notRegistered)
    throw new Exception($"{outsideFont} was not registered: {notRegistered.LocalizedDescription}");
var (appFontFaults, unlistedFontFiles, listedFontFaces) = RegisterAppFonts(fontsFrom
    ?? NSBundle.MainBundle.ResourcePath ?? throw new Exception("This program's bundle has no resources folder."));

var style = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), 402);
var wideStyle = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), 1000);
var sidebarStyle = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), 1210);
static string Text(string key) => key == "Lookups_AddToVocabularyFor" ? "Add {0} to vocabulary" : key;
var actions = new RecentLookupsActions(Reload: () => { }, Add: (_, _) => { }, DismissNotice: () => { });

var resourceA = new VocabularyLookupDestination("res-a", "Story", "Korean");
var resourceB = new VocabularyLookupDestination("res-b", "Daily words", "Korean");
var withDestinations = Row("lk:1", [resourceA, resourceB]);
var withoutDestinations = Row("lk:2", []);
RecentLookupsState Ready(params RecentLookupRow[] rows) =>
    new(RecentLookupsPhase.Ready, rows, null, null);

(string Name, Action Test)[] cases =
[
    // Seen on the simulator 2026-11-04: a heading Text among the menu actions made the facade
    // throw "A menu needs one or more Button actions" and the page stayed on Loading.
    ("Recent lookups: a row with destinations builds, its menu holds only resource Buttons", () =>
    {
        using var page = RecentLookupsView.Page(Ready(withDestinations, withoutDestinations), style, Text, actions);
        Assert(page.AccessibilityIdentifier == RecentLookupsAccess.Page);
        Assert(Find(page, RecentLookupsAccess.List) is not null);
        var menu = Find(page, RecentLookupsAccess.Add(withDestinations))
            ?? throw new Exception("The add menu is missing.");
        Assert(menu.Kind == "menu");
        var buttons = menu.Children.Skip(1).ToArray();
        Assert(buttons.Length == 2 && buttons.All(button => button.Kind == "button"));
        Assert(buttons[0].AccessibilityIdentifier == RecentLookupsAccess.Destination(withDestinations, resourceA));
        Assert(buttons[1].AccessibilityIdentifier == RecentLookupsAccess.Destination(withDestinations, resourceB));
        // A row with no resource in its language shows text instead of a menu.
        var none = Find(page, RecentLookupsAccess.Add(withoutDestinations))
            ?? throw new Exception("The no-resource text is missing.");
        Assert(none.Kind != "menu");
        Assert(Find(page, $"{RecentLookupsAccess.Row(withDestinations)}.text") is not null);
        Assert(Find(page, $"{RecentLookupsAccess.Row(withDestinations)}.source") is not null);
    }),
    ("Recent lookups: the destination Buttons alone satisfy the facade Menu", () =>
    {
        var buttons = RecentLookupsView.DestinationButtons(withDestinations, (_, _) => { });
        using var menu = Views.Menu(Views.Text("Add"), buttons);
        Assert(menu.Children.Count == 3);
    }),
    ("Recent lookups: a row being added still builds, with its menu disabled", () =>
    {
        using var page = RecentLookupsView.Page(
            new RecentLookupsState(RecentLookupsPhase.Ready, [withDestinations], withDestinations.Id, null),
            style, Text, actions);
        var menu = Find(page, RecentLookupsAccess.Add(withDestinations))!;
        Assert(menu.Kind == "menu" && !menu.IsEnabled);
    }),
    ("Recent lookups: every other phase and notice builds", () =>
    {
        foreach (var phase in new[] { RecentLookupsPhase.Closed, RecentLookupsPhase.Loading,
                     RecentLookupsPhase.Empty, RecentLookupsPhase.LoadError, RecentLookupsPhase.Blocked })
        {
            using var page = RecentLookupsView.Page(new RecentLookupsState(phase, [], null, null),
                style, Text, actions);
            Assert(Find(page, RecentLookupsAccess.Status) is not null);
            Assert((Find(page, RecentLookupsAccess.Retry) is not null) == (phase == RecentLookupsPhase.LoadError));
        }
        foreach (var notice in new[]
                 {
                     NativeMessage.Success("Lookups_Added", "Story"),
                     NativeMessage.Info("Lookups_AlreadyPresent", "Story"),
                     new NativeMessage(NativeMessageKind.Error, "Lookups_AddFailed")
                 })
        {
            using var page = RecentLookupsView.Page(
                new RecentLookupsState(RecentLookupsPhase.Ready, [withDestinations], null, notice),
                style, Text, actions);
            Assert(Find(page, RecentLookupsAccess.Notice) is not null);
        }
    }),
    // docs/sam-entry.md, driven through the facade's SwiftUI report hooks.
    ("Sam entry: scrolling down 24 points hides it, up 24 brings it back, the ends show it", () =>
    {
        var floating = new SamFloatingEntry();
        using var inset = FloatingPage(out var scroll, out var entry);
        floating.Bind(inset);
        Assert(!entry.IsHidden && entry.HideTransition == SwiftHideTransition.SlideDown);
        scroll.InvokeScrollGeometryChanged(Geometry(-100));
        Assert(!entry.IsHidden);
        scroll.InvokeScrollGeometryChanged(Geometry(-80));
        Assert(!entry.IsHidden);
        scroll.InvokeScrollGeometryChanged(Geometry(-70));
        Assert(entry.IsHidden && !floating.IsShown);
        scroll.InvokeScrollGeometryChanged(Geometry(400));
        Assert(entry.IsHidden);
        scroll.InvokeScrollGeometryChanged(Geometry(380));
        Assert(entry.IsHidden);
        scroll.InvokeScrollGeometryChanged(Geometry(370));
        Assert(!entry.IsHidden);
        scroll.InvokeScrollGeometryChanged(Geometry(600));
        Assert(entry.IsHidden);
        // The end (content 2000 - container 800 - top inset 100 = 1100) always shows it.
        scroll.InvokeScrollGeometryChanged(Geometry(1100));
        Assert(!entry.IsHidden);
        scroll.InvokeScrollGeometryChanged(Geometry(800));
        scroll.InvokeScrollGeometryChanged(Geometry(900));
        Assert(entry.IsHidden);
        scroll.InvokeScrollGeometryChanged(Geometry(-100));
        Assert(!entry.IsHidden);
        // A page that cannot scroll is at both ends.
        scroll.InvokeScrollGeometryChanged(new SwiftScrollGeometry(-100, 300, 800, 100, 80));
        Assert(!entry.IsHidden);
    }),
    ("Sam entry: hidden while the keyboard is up, kept while VoiceOver runs", () =>
    {
        var floating = new SamFloatingEntry();
        using var inset = FloatingPage(out var scroll, out var entry);
        floating.Bind(inset);
        inset.InvokeKeyboardOverlapChanged(0);
        Assert(!entry.IsHidden);
        inset.InvokeKeyboardOverlapChanged(291);
        Assert(entry.IsHidden);
        scroll.InvokeScrollGeometryChanged(Geometry(-100));
        Assert(entry.IsHidden);
        inset.InvokeKeyboardOverlapChanged(0);
        Assert(!entry.IsHidden);

        inset.InvokeAccessibilitySettingsChanged(SwiftAccessibilitySettings.VoiceOver);
        scroll.InvokeScrollGeometryChanged(Geometry(200));
        scroll.InvokeScrollGeometryChanged(Geometry(300));
        Assert(!entry.IsHidden);
        inset.InvokeKeyboardOverlapChanged(291);
        Assert(entry.IsHidden);
        inset.InvokeKeyboardOverlapChanged(0);
        // Reduce Motion alone does not keep it: it changes the motion, not the rule.
        inset.InvokeAccessibilitySettingsChanged(SwiftAccessibilitySettings.ReduceMotion);
        scroll.InvokeScrollGeometryChanged(Geometry(330));
        Assert(entry.IsHidden);
    }),
    ("Quiz typed answer: the field's hint is its only instruction (issue 261)", () =>
    {
        var items = new List<SwiftView>();
        QuizQuestionView.Add(items,
            new NativeQuizState(NativePhase.Ready, NativeDestination.VocabularyQuiz,
                Prompt: new NativeQuizPrompt("w-1", "Prompt", "Korean", null, null,
                    IsTargetLanguagePrompt: true, ShowWrittenPrompt: true,
                    CanPlayPromptAudio: false, ShowPhoto: false, TargetLanguageEngaged: true),
                Mode: "Text", CanSubmit: true, TurnId: "t-1"),
            answer: string.Empty, correctionCompleted: false, busy: false, style, Text,
            answerChanged: _ => { }, answerFocusChanged: _ => { }, answerShouldFocus: false,
            selectChoice: _ => { }, playPrompt: () => { }, playChoiceAudio: _ => { },
            submitText: () => { }, submitCorrection: () => { }, openDetails: () => { },
            toggleSentenceHints: () => { }, photoRendered: _ => { },
            photoFailed: (_, _) => { }, openPhoto: () => { }, togglePhotoVisible: () => { });
        using var page = Views.VStack(items.ToArray());
        // The field says what to do; nothing above it says so a second time.
        Assert(!AllText(page).Contains("VocabQuiz_TypeTranslation"));
        var answerIndex = items.FindIndex(item => Find(item, NativeAccess.QuizAnswer) is not null);
        Assert(answerIndex > 0 && items[answerIndex].Kind == "textField");
        // What sits right above the field is the prompt's controls, not a line of text.
        Assert(items[answerIndex - 1].AccessibilityIdentifier == "native.quiz.prompt.actions");
        Assert(Find(page, "native.quiz.submit") is not null);
    }),
    ("Quiz typed answer: an update that draws the same page keeps the field the learner is in (issue 431)", () =>
    {
        var question = new NativeQuizState(NativePhase.Ready, NativeDestination.VocabularyQuiz,
            Prompt: new NativeQuizPrompt("w-1", "Prompt", "Korean", null, null,
                IsTargetLanguagePrompt: true, ShowWrittenPrompt: true,
                CanPlayPromptAudio: true, ShowPhoto: false, TargetLanguageEngaged: true),
            Mode: "Text", CanSubmit: true, TurnId: "t-1") { AutoPlayPending = true };
        // The page as the turn opened: nothing typed, the field not asked to focus, the footer on.
        var opened = new QuizViewInputs(string.Empty, CorrectionCompleted: false, Busy: false,
            CanRetry: false, AnswerShouldFocus: false, SentenceInput: string.Empty);
        QuizPageSource Source(NativeQuizState state, QuizViewInputs inputs) =>
            new(style, style.ViewportWidth, style.DynamicType, "en-US", state, inputs);
        using var page = QuizView.Page(style, question, opened, Text, QuizActionsThatDoNothing());
        var field = Find(page, NativeAccess.QuizAnswer)!;
        var mounted = Source(question, opened);
        // What the controller has once the learner tapped the field and typed.
        var typing = opened with { Answer = "four", AnswerShouldFocus = true, KeyboardVisible = true };

        // Nobody is in the field: every update draws the page again, as before.
        Assert(!QuizPageSource.KeepsMounted(mounted, Source(question, opened), field));

        // The learner tapped it and typed; the bridge writes both back to the mounted field.
        field.FocusRequested = true;
        field.Text = "four";
        // A publish from elsewhere, then the prompt's autoplay ending: the same page.
        Assert(QuizPageSource.KeepsMounted(mounted, Source(question, typing), field));
        // (Every state the presenter sets carries a later elapsed time; the page does not draw it.)
        Assert(QuizPageSource.KeepsMounted(mounted, Source(question with {
            AutoPlayPending = false, Elapsed = TimeSpan.FromSeconds(3) }, typing), field));

        // Each of these draws something else, so the page is drawn again.
        Assert(!QuizPageSource.KeepsMounted(null, Source(question, typing), field));
        Assert(!QuizPageSource.KeepsMounted(mounted,
            Source(question with { TurnId = "t-2" }, typing), field));
        Assert(!QuizPageSource.KeepsMounted(mounted,
            Source(question with { ErrorKey = NativeText.ConnectionError }, typing), field));
        Assert(!QuizPageSource.KeepsMounted(mounted,
            Source(question, typing with { Busy = true }), field));
        // The controller cleared the answer (a correction is asked for): the field must show it.
        Assert(!QuizPageSource.KeepsMounted(mounted,
            Source(question, typing with { Answer = string.Empty }), field));
        // Sam took the keyboard (issue 262): the next page's field must not hold it.
        Assert(!QuizPageSource.KeepsMounted(mounted,
            Source(question, typing with { AnswerShouldFocus = false }), field));
        // A turn of the device, a text size, a theme (a new style) or a language.
        Assert(!QuizPageSource.KeepsMounted(mounted,
            Source(question, typing) with { ViewportWidth = 874 }, field));
        Assert(!QuizPageSource.KeepsMounted(mounted,
            Source(question, typing) with { DynamicType = SwiftDynamicTypeSize.Accessibility5 }, field));
        Assert(!QuizPageSource.KeepsMounted(mounted, Source(question, typing) with {
            Style = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), 402) },
            field));
        Assert(!QuizPageSource.KeepsMounted(mounted,
            Source(question, typing) with { Culture = "ko-KR" }, field));
        // An autoplay that is newly asked for needs the new page's appearance to start it.
        Assert(!QuizPageSource.KeepsMounted(Source(question with { AutoPlayPending = false }, opened),
            Source(question, typing), field));
        // The field lost its focus (the learner put the keyboard away).
        field.FocusRequested = false;
        Assert(!QuizPageSource.KeepsMounted(mounted, Source(question, typing), field));
    }),
    // Issue 466: Submit chooses its padding by the system's text size when it is built (issue
    // 365), so a correction that is open when the learner raises the size keeps the 48 points
    // each side it was built with, and on a phone the label wraps inside the word. The scene
    // (ApplicationScene.ViewportChanged; it is not built outside the iOS head, and
    // NativeQuizSystemTextSizeContractTests reads it) tells the style the size and then
    // reaches UpdateQuiz. This holds what that does to a correction the learner is typing:
    // the page is not kept, and the page drawn in its place has Submit on one line in the
    // row of a 375-point phone, the typed answer in its field and the field asking for the
    // focus. It also holds that the page as it was built would have wrapped, so the case is
    // one the new page mends.
    ("Quiz correction: the page drawn when the system's text size is raised has Submit on one line, the typed answer and the focus (issue 466)", () =>
    {
        const double screen = 375, row = 343, room = 1600;
        const string typed = "sounds similar";
        var size = SwiftDynamicTypeSize.Accessibility5;
        var look = new SourceUiStyle(SourceUiAppearance.FromSelection(
            AppearanceSelection.Default.WithFontScale(AppearanceSelection.MaxFontScale)), screen);
        var correction = QuizCorrection();
        // What the controller has while the learner types the correction.
        var typing = new QuizViewInputs(typed, CorrectionCompleted: false, Busy: false,
            CanRetry: false, AnswerShouldFocus: true, SentenceInput: string.Empty,
            KeyboardVisible: true);
        QuizPageSource Source() =>
            new(look, look.ViewportWidth, look.DynamicType, "en-US", correction, typing);
        SwiftView Page() =>
            QuizView.Page(look, correction, typing, QuizEnglish, QuizActionsThatDoNothing());
        // Submit's row as the page builds it (QuizView.Page adds the question through
        // QuizQuestionView.Add; the bridge hosts a root only, so the row is built by itself,
        // as the issue 365 case builds it). A view is drawn once: each measure builds its
        // own. The drawing is made at the size the system now has, whatever the style was
        // told when the row was built.
        double SubmitHeight(double offered)
        {
            var items = new List<SwiftView>();
            QuizQuestionView.Add(items, correction, typed, false, false, look, QuizEnglish,
                _ => { }, _ => { }, true, _ => { }, () => { }, _ => { }, () => { }, () => { },
                () => { }, () => { }, _ => { }, (_, _) => { }, () => { }, () => { }, null, null);
            using var submitRow = items.Single(item => Find(item, "native.quiz.correction") is not null)
                .WithDynamicTypeSize(size);
            return PaintedHeight(submitRow, offered, 1400);
        }

        // The page as it is mounted at the default size, the learner in its field.
        using var mountedPage = Page();
        var field = Find(mountedPage, NativeAccess.QuizAnswer)!;
        Assert(field is { Kind: "textField", IsEnabled: true, FocusRequested: true } && field.Text == typed);
        Assert(Find(mountedPage, "native.quiz.correction") is not null);
        var mounted = Source();
        // A publish at the same size keeps it, which is why it waited for the scene.
        Assert(QuizPageSource.KeepsMounted(mounted, Source(), field));
        // Drawn at the raised size it is the fault: Submit keeps 48 points each side and wraps.
        var (keptHere, keptOneLine) = (SubmitHeight(row), SubmitHeight(room));
        if (keptHere - keptOneLine <= 2)
            throw new Exception($"The page built at the default size should wrap Submit in {row} points at {size} ({keptHere:0.#} high, {keptOneLine:0.#} on one line): the case no longer shows the fault.");

        // What the scene does when the size changes: the style is told, the quiz is updated.
        look.DynamicType = size;
        var next = Source();
        Assert(!QuizPageSource.KeepsMounted(mounted, next, field));
        using var drawnAgain = Page();
        var newField = Find(drawnAgain, NativeAccess.QuizAnswer)!;
        Assert(!ReferenceEquals(newField, field));
        Assert(newField is { Kind: "textField", IsEnabled: true, FocusRequested: true });
        Assert(newField.Text == typed);
        Assert(Find(drawnAgain, "native.quiz.correction") is not null);
        var (here, oneLine) = (SubmitHeight(row), SubmitHeight(room));
        if (here - oneLine > 2)
            throw new Exception($"The page drawn again at {size} wraps Submit in {row} points ({here:0.#} high, {oneLine:0.#} on one line).");
        // The new page is the mounted one from here: a publish at this size keeps it.
        Assert(QuizPageSource.KeepsMounted(next, Source(), newField));
        // A width alone is not what the scene updates the quiz for; the next publish draws it.
        look.ViewportWidth = 402;
        Assert(!QuizPageSource.KeepsMounted(next, Source(), newField));
    }),
    // Issue 466, the review of pull request #641: the scene's update on a size change drew a
    // new page under a learner typing sentences too, and a sentence page's new editor never
    // asks for the keyboard (issue 444), so the draft stayed and the keyboard left. The
    // scene now asks QuizPageSource.KeptThroughSystemTextSize first. This holds what the
    // learner is left with: the same editor, its draft and its focus, on a page that later
    // updates keep; and that an editor nobody is in, and a question's page, are drawn again.
    ("Quiz sentence: a change of the system's text size keeps the editor the learner is in, with the draft and the focus (issue 466)", () =>
    {
        const string draft = "A sentence\nAnother sentence";
        var size = SwiftDynamicTypeSize.Accessibility5;
        var look = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), 375);
        var turn = new NativeQuizState(NativePhase.Ready, NativeDestination.VocabularyQuiz,
            Prompt: new NativeQuizPrompt("w-1", "Prompt", "Korean", null, null,
                IsTargetLanguagePrompt: true, ShowWrittenPrompt: true,
                CanPlayPromptAudio: false, ShowPhoto: false, TargetLanguageEngaged: true),
            Mode: "Sentence", CurrentTurn: 1, TurnsInRound: 10,
            Sentence: new NativeQuizSentencePrompt("w-1", "Word", "Korean"), TurnId: "t-1");
        // What the controller has while the learner types in the editor.
        var typing = new QuizViewInputs(string.Empty, CorrectionCompleted: false, Busy: false,
            CanRetry: false, AnswerShouldFocus: true, SentenceInput: draft, KeyboardVisible: true);
        QuizPageSource Source(NativeQuizState state, QuizViewInputs inputs) =>
            new(look, look.ViewportWidth, look.DynamicType, "en-US", state, inputs);
        SwiftView Page(NativeQuizState state, QuizViewInputs inputs) =>
            QuizView.Page(look, state, inputs, QuizEnglish, QuizActionsThatDoNothing());

        // The page as it is mounted at the default size. Its editor does not ask for the
        // keyboard by itself, whatever the controller holds: the focus is the learner's tap,
        // which the bridge writes back to the mounted editor.
        using var page = Page(turn, typing);
        var editor = Find(page, "native.quiz.sentence.input")!;
        Assert(editor is { Kind: "textEditor", IsEnabled: true, FocusRequested: false });
        Assert(editor.Text == draft);
        editor.FocusRequested = true;
        var mounted = Source(turn, typing);
        Assert(QuizPageSource.KeepsMounted(mounted, Source(turn, typing), editor));

        // The size changes: the scene tells the style. An update from here would draw a new
        // page (the source has the other size), and that page's editor has the draft and
        // does not ask for the keyboard: what the learner was left with.
        look.DynamicType = size;
        Assert(!QuizPageSource.KeepsMounted(mounted, Source(turn, typing), editor));
        using (var drawnAgain = Page(turn, typing))
        {
            var newEditor = Find(drawnAgain, "native.quiz.sentence.input")!;
            Assert(newEditor.Text == draft && !newEditor.FocusRequested);
        }

        // What the scene does in its place: the page is kept, and its source takes the size.
        var kept = QuizPageSource.KeptThroughSystemTextSize(mounted, editor, size);
        Assert(kept is not null && kept.DynamicType == size);
        Assert(kept == Source(turn, typing));
        // The editor the learner is left with is the one they were in, with what they typed
        // and the focus.
        var resulting = Find(page, "native.quiz.sentence.input")!;
        Assert(ReferenceEquals(resulting, editor));
        Assert(resulting is { Kind: "textEditor", IsEnabled: true, FocusRequested: true });
        Assert(resulting.Text == draft);
        // The updates that follow at this size keep it too, also while the learner types on.
        Assert(QuizPageSource.KeepsMounted(kept, Source(turn, typing), editor));
        editor.Text = draft + "\nA third";
        Assert(QuizPageSource.KeepsMounted(kept,
            Source(turn, typing with { SentenceInput = editor.Text }), editor));
        editor.Text = draft;
        // And what would draw another page still does: Sam taking the keyboard (issue 262).
        Assert(!QuizPageSource.KeepsMounted(kept,
            Source(turn, typing with { AnswerShouldFocus = false }), editor));

        // Nobody is in the editor (the learner put the keyboard away, or the page was drawn
        // under an open Sam, whose editor never had it): the page is drawn again, and the
        // new editor does not open the keyboard.
        editor.FocusRequested = false;
        Assert(QuizPageSource.KeptThroughSystemTextSize(mounted, editor, size) is null);
        editor.FocusRequested = true;
        // The sentences are being graded: the editor takes no typing.
        editor.IsEnabled = false;
        Assert(QuizPageSource.KeptThroughSystemTextSize(mounted, editor, size) is null);
        editor.IsEnabled = true;
        // No page is mounted, or the mounted page has no editor.
        Assert(QuizPageSource.KeptThroughSystemTextSize(null, editor, size) is null);
        Assert(QuizPageSource.KeptThroughSystemTextSize(mounted, null, size) is null);

        // A correction's page is not kept: Submit needs the padding of the new size, and the
        // new field asks for the focus (the case above).
        look.DynamicType = SwiftDynamicTypeSize.Large;
        var correction = QuizCorrection();
        var correcting = new QuizViewInputs("sounds similar", CorrectionCompleted: false,
            Busy: false, CanRetry: false, AnswerShouldFocus: true, SentenceInput: string.Empty,
            KeyboardVisible: true);
        using var correctionPage = Page(correction, correcting);
        var field = Find(correctionPage, NativeAccess.QuizAnswer)!;
        Assert(field is { Kind: "textField", IsEnabled: true, FocusRequested: true });
        Assert(Find(correctionPage, "native.quiz.sentence.input") is null);
        Assert(QuizPageSource.KeptThroughSystemTextSize(
            Source(correction, correcting), field, size) is null);
    }),
    ("Onboarding name step: suggested names arriving keep the field the learner is typing in (issue 446)", () =>
    {
        var draft = new NativeOnboardingDraft(string.Empty, "English", "Korean");
        OnboardingPageSource Source(string name, bool loading, params string[] names) =>
            new(style, style.ViewportWidth, style.DynamicType, "en-US", OnboardingView.NameStep,
                draft with { Name = name }, ErrorKey: null, PendingSync: false, Busy: false,
                ContentStepsDone: 0, CreatingStarter: false, loading, [.. names]);
        // The name step as it opens: nothing typed, the names still loading.
        SwiftView? nextButton = null;
        using var page = OnboardingView.Page(style, OnboardingView.NameStep, draft,
            errorKey: null, pendingSync: false, busy: false, contentStepsDone: 0,
            creatingStarter: false, Text, changed: _ => { }, back: () => { }, next: () => { },
            finish: _ => { }, signOut: () => { }, registerNext: button => nextButton = button,
            suggestions: new(true, [], _ => { }));
        SwiftView? Form(SwiftView node) => node.Kind == "form"
            ? node : node.Children.Select(Form).FirstOrDefault(found => found is not null);
        var form = Form(page)!;
        int SectionOf(string id) => form.Children.ToList().FindIndex(
            section => Find(section, id) is not null);
        var field = Find(page, OnboardingView.NameFieldId)!;
        var mounted = Source(string.Empty, loading: true);
        Assert(Find(page, "native.onboarding.names.loading") is not null);

        // Nobody is in the field: every update draws the page again, as before.
        Assert(OnboardingPageSource.UpdateFor(mounted, Source(string.Empty, loading: true), null)
            == OnboardingPageUpdate.Replace);
        Assert(OnboardingPageSource.UpdateFor(mounted, Source(string.Empty, loading: true), field)
            == OnboardingPageUpdate.Replace);

        // The learner tapped it and typed; the bridge writes both back to the mounted field
        // and the controller's draft has the name (typing on this step draws nothing).
        field.FocusRequested = true;
        field.Text = "Dav";
        // A publish from elsewhere in the app: the same page.
        Assert(OnboardingPageSource.UpdateFor(mounted, Source("Dav", loading: true), field)
            == OnboardingPageUpdate.Keep);

        // The names arrive: only their rows differ.
        var arrived = Source("Dav", loading: false, "Minjun", "Seoyeon");
        Assert(OnboardingPageSource.UpdateFor(mounted, arrived, field)
            == OnboardingPageUpdate.Suggestions);
        var sections = form.Children.Count;
        var chosen = string.Empty;
        Assert(OnboardingView.ReplaceSuggestions(page, style,
            new(false, ["Minjun", "Seoyeon"], name => chosen = name), busy: false, Text));
        // The field the learner is in is the one still mounted, with its focus and its text,
        // and so is the Next button the controller enables as the learner types.
        Assert(ReferenceEquals(Find(page, OnboardingView.NameFieldId), field));
        Assert(field.FocusRequested && field.Text == "Dav");
        Assert(ReferenceEquals(Find(page, "native.onboarding.next"), nextButton));
        // The spinner's Section gave its place, right under the field's, to the names.
        Assert(Find(page, "native.onboarding.names.loading") is null);
        Assert(form.Children.Count == sections);
        Assert(SectionOf("native.onboarding.names.0") == SectionOf(OnboardingView.NameFieldId) + 1);
        Assert(SectionOf("native.onboarding.names.1") == SectionOf("native.onboarding.names.0"));
        Assert(SectionOf("native.onboarding.back") == SectionOf("native.onboarding.names.0") + 1);
        Assert(AllText(form.Children[SectionOf("native.onboarding.names.0")]).Contains("Seoyeon"));

        // The learner taps a suggested name with the keyboard up: the row's own action reports
        // it, and the controller puts it in the draft and publishes. The page was built before
        // anything was typed, so its Next button is still as it was drawn (the controller
        // enables it as the learner types, outside this page).
        Find(page, "native.onboarding.names.1")!.InvokeAction();
        Assert(chosen == "Seoyeon");
        var picked = Source("Seoyeon", loading: false, "Minjun", "Seoyeon");
        Assert(OnboardingPageSource.UpdateFor(arrived, picked, field) == OnboardingPageUpdate.Name);
        Assert(!nextButton!.IsEnabled);
        Assert(OnboardingView.ShowChosenName(page, draft with { Name = "Seoyeon" }, busy: false));
        // The mounted field shows the name and keeps its focus, Next follows the name, and
        // the names stay where they were: nothing was mounted anew.
        Assert(ReferenceEquals(Find(page, OnboardingView.NameFieldId), field));
        Assert(field.FocusRequested && field.Text == "Seoyeon");
        Assert(ReferenceEquals(Find(page, OnboardingView.NextButtonId), nextButton));
        Assert(nextButton.IsEnabled);
        Assert(form.Children.Count == sections);
        Assert(SectionOf("native.onboarding.names.1") == SectionOf(OnboardingView.NameFieldId) + 1);
        // The update after it would draw the same page.
        Assert(OnboardingPageSource.UpdateFor(arrived, picked, field) == OnboardingPageUpdate.Keep);
        // A busy action leaves Next off whatever the name.
        Assert(OnboardingView.ShowChosenName(page, draft with { Name = "Seoyeon" }, busy: true));
        Assert(!nextButton.IsEnabled);
        // The learner clears the name and types their own again.
        field.Text = "Dav";

        // The same names again (another publish): nothing to change.
        Assert(OnboardingPageSource.UpdateFor(
            arrived, Source("Dav", loading: false, "Minjun", "Seoyeon"), field)
            == OnboardingPageUpdate.Keep);
        // No names (the load failed, source: the step falls back to none): their Section goes
        // and nothing else does.
        Assert(OnboardingPageSource.UpdateFor(arrived, Source("Dav", loading: false), field)
            == OnboardingPageUpdate.Suggestions);
        Assert(OnboardingView.ReplaceSuggestions(page, style, new(false, [], _ => { }),
            busy: false, Text));
        Assert(form.Children.Count == sections - 1);
        Assert(Find(page, "native.onboarding.names.0") is null);
        Assert(SectionOf("native.onboarding.back") == SectionOf(OnboardingView.NameFieldId) + 1);
        Assert(ReferenceEquals(Find(page, OnboardingView.NameFieldId), field));
        // And a second time with none: still nothing else is taken out.
        Assert(OnboardingView.ReplaceSuggestions(page, style, null, busy: false, Text));
        Assert(form.Children.Count == sections - 1);

        // Each of these draws something else, so the page is drawn again.
        var typing = Source("Dav", loading: true);
        Assert(OnboardingPageSource.UpdateFor(null, typing, field) == OnboardingPageUpdate.Replace);
        Assert(OnboardingPageSource.UpdateFor(mounted, typing with { Step = 4 }, field)
            == OnboardingPageUpdate.Replace);
        Assert(OnboardingPageSource.UpdateFor(mounted, typing with { Busy = true }, field)
            == OnboardingPageUpdate.Replace);
        Assert(OnboardingPageSource.UpdateFor(mounted,
            typing with { ErrorKey = "NativeOnboarding_SaveFailed" }, field)
            == OnboardingPageUpdate.Replace);
        Assert(OnboardingPageSource.UpdateFor(mounted, typing with { PendingSync = true }, field)
            == OnboardingPageUpdate.Replace);
        // The name and the names differ at once (no caller does both in one update).
        Assert(OnboardingPageSource.UpdateFor(mounted,
            Source("Minjun", loading: false, "Minjun", "Seoyeon"), field)
            == OnboardingPageUpdate.Replace);
        // A turn of the device, a text size, a theme (a new style) or a language.
        Assert(OnboardingPageSource.UpdateFor(mounted, typing with { ViewportWidth = 874 }, field)
            == OnboardingPageUpdate.Replace);
        Assert(OnboardingPageSource.UpdateFor(mounted,
            typing with { DynamicType = SwiftDynamicTypeSize.Accessibility5 }, field)
            == OnboardingPageUpdate.Replace);
        Assert(OnboardingPageSource.UpdateFor(mounted, typing with {
            Style = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), 402) },
            field) == OnboardingPageUpdate.Replace);
        Assert(OnboardingPageSource.UpdateFor(mounted, typing with { Culture = "ko-KR" }, field)
            == OnboardingPageUpdate.Replace);
        // The field lost its focus (the learner put the keyboard away).
        field.FocusRequested = false;
        Assert(OnboardingPageSource.UpdateFor(mounted, typing, field) == OnboardingPageUpdate.Replace);
        // A name chosen with the keyboard down draws a new page, as before.
        Assert(OnboardingPageSource.UpdateFor(arrived, picked, field) == OnboardingPageUpdate.Replace);

        // A page of another step has no name field: nothing is changed in it.
        using var welcome = OnboardingView.Page(style, 0, draft, errorKey: null,
            pendingSync: false, busy: false, contentStepsDone: 0, creatingStarter: false, Text,
            changed: _ => { }, back: () => { }, next: () => { }, finish: _ => { },
            signOut: () => { }, registerNext: _ => { });
        Assert(!OnboardingView.ReplaceSuggestions(welcome, style,
            new(false, ["Minjun"], _ => { }), busy: false, Text));
        Assert(Find(welcome, "native.onboarding.names.0") is null);
        Assert(!OnboardingView.ShowChosenName(welcome, draft with { Name = "Minjun" }, busy: false));
    }),
    ("Quiz sentence: an update that draws the same page keeps the editor the learner is in (issue 444)", () =>
    {
        var turn = new NativeQuizState(NativePhase.Ready, NativeDestination.VocabularyQuiz,
            Prompt: new NativeQuizPrompt("w-1", "Prompt", "Korean", null, null,
                IsTargetLanguagePrompt: true, ShowWrittenPrompt: true,
                CanPlayPromptAudio: false, ShowPhoto: false, TargetLanguageEngaged: true),
            Mode: "Sentence", CurrentTurn: 1, TurnsInRound: 10,
            Sentence: new NativeQuizSentencePrompt("w-1", "Word", "Korean"), TurnId: "t-1");
        // The page as the sentence turn opened: nothing typed, nobody in the editor.
        var opened = new QuizViewInputs(string.Empty, CorrectionCompleted: false, Busy: false,
            CanRetry: false, AnswerShouldFocus: false, SentenceInput: string.Empty);
        QuizPageSource Source(NativeQuizState state, QuizViewInputs inputs) =>
            new(style, style.ViewportWidth, style.DynamicType, "en-US", state, inputs);
        using var page = QuizView.Page(style, turn, opened, Text, QuizActionsThatDoNothing());
        var editor = Find(page, "native.quiz.sentence.input")!;
        Assert(editor.Kind == "textEditor");
        var mounted = Source(turn, opened);
        // What the controller has once the learner tapped the editor and typed.
        var typing = opened with {
            SentenceInput = "A sentence", AnswerShouldFocus = true, KeyboardVisible = true };

        // Nobody is in the editor: every update draws the page again, as before.
        Assert(!QuizPageSource.KeepsMounted(mounted, Source(turn, opened), editor));

        // The learner tapped it and typed; the bridge writes both back to the mounted editor.
        editor.FocusRequested = true;
        editor.Text = "A sentence";
        // A publish from elsewhere in the app (Sam, the dashboard, a sync): the same page.
        Assert(QuizPageSource.KeepsMounted(mounted, Source(turn, typing), editor));
        // (Every state the presenter sets carries a later elapsed time; the page does not draw it.)
        Assert(QuizPageSource.KeepsMounted(mounted,
            Source(turn with { Elapsed = TimeSpan.FromSeconds(3) }, typing), editor));

        // Each of these draws something else, so the page is drawn again.
        Assert(!QuizPageSource.KeepsMounted(null, Source(turn, typing), editor));
        Assert(!QuizPageSource.KeepsMounted(mounted,
            Source(turn with { TurnId = "t-2" }, typing), editor));
        // The sentences were sent for grading, and then graded.
        Assert(!QuizPageSource.KeepsMounted(mounted,
            Source(turn with { IsSentenceSubmitting = true }, typing), editor));
        Assert(!QuizPageSource.KeepsMounted(mounted, Source(turn with {
            SentenceResults = [new SentenceStudio.Shared.Models.VocabQuizSentenceGrade(
                "A sentence", true, "", null, null, "", "", "", "")],
            SentenceSuccessCount = 1 }, typing), editor));
        Assert(!QuizPageSource.KeepsMounted(mounted,
            Source(turn with { ErrorKey = NativeText.SaveFailed }, typing), editor));
        Assert(!QuizPageSource.KeepsMounted(mounted,
            Source(turn, typing with { Busy = true }), editor));
        // The controller changed what the editor holds (Cancel clears it, a draft is restored).
        Assert(!QuizPageSource.KeepsMounted(mounted,
            Source(turn, typing with { SentenceInput = string.Empty }), editor));
        // The turn went back to its question: the typed answer field is another page.
        Assert(!QuizPageSource.KeepsMounted(mounted,
            Source(turn with { Sentence = null }, typing), editor));
        // Sam took the keyboard (issue 262): the next page's editor must not hold it.
        Assert(!QuizPageSource.KeepsMounted(mounted,
            Source(turn, typing with { AnswerShouldFocus = false }), editor));
        // A turn of the device, a text size, a theme (a new style) or a language.
        Assert(!QuizPageSource.KeepsMounted(mounted,
            Source(turn, typing) with { ViewportWidth = 874 }, editor));
        Assert(!QuizPageSource.KeepsMounted(mounted,
            Source(turn, typing) with { DynamicType = SwiftDynamicTypeSize.Accessibility5 }, editor));
        Assert(!QuizPageSource.KeepsMounted(mounted, Source(turn, typing) with {
            Style = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), 402) },
            editor));
        Assert(!QuizPageSource.KeepsMounted(mounted,
            Source(turn, typing) with { Culture = "ko-KR" }, editor));
        // The editor lost its focus (the learner put the keyboard away).
        editor.FocusRequested = false;
        Assert(!QuizPageSource.KeepsMounted(mounted, Source(turn, typing), editor));
    }),
    ("Quiz footer: its rows leave while the keyboard is up and return after (issue 254)", () =>
    {
        var footer = Views.VStack(Views.Divider(), Views.Text("1 / 10"));
        using var inset = Views.BottomInset(
            Views.Scroll(Views.VStack(Views.Text("Question"))), footer);
        bool? reported = null;
        QuizKeyboardFooter.Bind(inset, keyboardVisible: false, visible => reported = visible);
        Assert(footer.Children.Count == 2);
        inset.InvokeKeyboardOverlapChanged(291);
        Assert(reported == true);
        Assert(footer.Children.Count == 0);
        inset.InvokeKeyboardOverlapChanged(240);
        Assert(footer.Children.Count == 0);
        inset.InvokeKeyboardOverlapChanged(0);
        Assert(reported == false);
        Assert(footer.Children.Count == 2);
        Assert(footer.Children[0].Kind == "divider" && footer.Children[1].Text == "1 / 10");
    }),
    ("Quiz footer: a page built while the keyboard is up opens without its rows", () =>
    {
        var footer = Views.VStack(Views.Divider(), Views.Text("1 / 10"));
        using var inset = Views.BottomInset(
            Views.Scroll(Views.VStack(Views.Text("Question"))), footer);
        QuizKeyboardFooter.Bind(inset, keyboardVisible: true, _ => { });
        Assert(footer.Children.Count == 0);
        inset.InvokeKeyboardOverlapChanged(0);
        Assert(footer.Children.Count == 2);
        Throws<ArgumentException>(() => QuizKeyboardFooter.Bind(
            Views.BottomInset(Views.Scroll(Views.Text("Question")), Views.Text("1 / 10")),
            false, _ => { }));
    }),
    ("Sam entry: a page built and discarded leaves the mounted page's button alone", () =>
    {
        var floating = new SamFloatingEntry();
        using var mounted = FloatingPage(out var scroll, out var entry);
        floating.Bind(mounted);
        scroll.InvokeScrollGeometryChanged(Geometry(200));
        scroll.InvokeScrollGeometryChanged(Geometry(260));
        Assert(entry.IsHidden);
        // The Resources incremental update builds a whole page, then disposes it.
        var discarded = FloatingPage(out _, out var discardedEntry);
        floating.Bind(discarded);
        Assert(discardedEntry.IsHidden);
        discarded.Dispose();
        Assert(entry.IsHidden && !floating.IsShown);
        scroll.InvokeScrollGeometryChanged(Geometry(220));
        Assert(!entry.IsHidden);
    }),
    ("Sam entry: only a bottom inset around a scroll can be bound", () =>
    {
        var floating = new SamFloatingEntry();
        using var page = Views.VStack(Views.Text("Page"));
        Throws<ArgumentException>(() => floating.Bind(page));
    }),
    // Review 2026-11-05: a Card overload taking a header action first bound the Progress card's
    // Status row (and the empty History text) as a header action beside the title.
    // Captain 2026-11-13 (the native form pattern): each card is a Form Section headed with its
    // title; Find Duplicates is the terms Section's last row, and every other row sits in its own
    // Section, not in a header.
    ("Word editor: each card is a titled Section; Find Duplicates is the terms' last row", () =>
    {
        using var page = VocabularyWordEditView.Page(WordState(history: false), style, key => key, WordActions());
        var terms = Parent(page, "native.vocabulary.edit.duplicates")
            ?? throw new Exception("Find Duplicates is missing.");
        Assert(terms.Kind == "section" && terms.Text == "VocabWordEdit_VocabularyTerms");
        Assert(terms.Children[^1].AccessibilityIdentifier == "native.vocabulary.edit.duplicates");
        foreach (var (row, title) in new[] {
                     ("native.vocabulary.edit.progress.status.row", "VocabWordEdit_LearningProgress"),
                     ("native.vocabulary.edit.progress.review.row", "VocabWordEdit_LearningProgress"),
                     ("native.vocabulary.edit.history.empty", "VocabWordEdit_HistoryTitle"),
                     ("native.vocabulary.edit.lemma", "VocabWordEdit_EncodingMemoryAids"),
                     ("native.vocabulary.edit.resources.count", "VocabWordEdit_ResourceAssociations") })
        {
            var parent = Parent(page, row) ?? throw new Exception($"{row} is missing.");
            // A text field's ID is on its input, the content of its labeled row (NativeForm.Field,
            // the native form pattern); every other row here is the Section's own child.
            var holder = row == "native.vocabulary.edit.lemma" ? "labeledContent" : "section";
            if (parent.Kind != holder)
                throw new Exception($"{row} is in a {parent.Kind}, not a {holder}.");
            var section = SectionOf(page, row);
            if (section?.Text != title)
                throw new Exception($"{row} is in the Section '{section?.Text}', not '{title}'.");
        }
        using var withHistory = VocabularyWordEditView.Page(WordState(history: true), style, key => key, WordActions());
        Assert(Parent(withHistory, "native.vocabulary.edit.history.count")?.Text == "VocabWordEdit_HistoryTitle");
    }),
    // Captain 2026-11-14: one Merge for every safe group; only the groups that would lose
    // something are listed (with Merge and Skip), and the ones that cannot merge say why.
    ("Duplicate page: Merge all, review groups with Merge and Skip, blocked groups with the reason", () =>
    {
        var panel = DuplicatePanel();
        using var page = VocabularyDuplicatesView.Page(panel, style, key => key,
            new VocabularyDuplicateActions(() => { }, () => { }, _ => { }, _ => { }));
        // The scene swaps the Sections of this Form in place (TrySwapFormSections finds it by ID).
        Assert(page is { Kind: "form", AccessibilityIdentifier: VocabularyDuplicatesView.FormId });
        Assert(Find(page, "native.vocabulary.duplicates.mergeall")?.Text == "Vocabulary_DuplicatesMergeAll");
        Assert(Find(page, "native.vocabulary.duplicates.summary")?.Text == "Vocabulary_DuplicatesSafeSummary");
        var review = VocabularyDuplicatesView.GroupId(panel.Groups[0]);
        // The group is a Section titled by its term; the Section has no ID (SwiftUI would give it
        // to every row in it), so its rows keep their own.
        var section = SectionTitled(page, "병")!;
        Assert(string.IsNullOrEmpty(section.AccessibilityIdentifier));
        Assert(Find(section, $"{review}.differences")?.Text == "Vocabulary_DuplicateDifferenceMeaning");
        Assert(Find(page, $"{review}.merge") is { IsEnabled: true });
        Assert(Find(page, $"{review}.skip") is { IsEnabled: true });
        // The keeper is listed first and marked in words, not color alone.
        var copies = section.Children
            .Where(child => child.AccessibilityIdentifier?.StartsWith("native.vocabulary.duplicates.word.") == true)
            .Select(child => child.AccessibilityIdentifier).ToArray();
        Assert(copies.SequenceEqual(new[] {
            "native.vocabulary.duplicates.word.w-good", "native.vocabulary.duplicates.word.w-strong" }));
        Assert(AllText(Find(page, "native.vocabulary.duplicates.word.w-good.keeper")!).Contains("Vocabulary_DuplicatesKeep"));
        Assert(Find(page, "native.vocabulary.duplicates.word.w-strong.keeper") is null);
        var blocked = VocabularyDuplicatesView.GroupId(panel.Groups[1]);
        Assert(Find(page, $"{blocked}.reason")?.Text == "Vocabulary_DuplicatesOthersShared");
        // With a copy to keep, Merge still moves the learner's history; with none it is not offered.
        Assert(Find(page, $"{blocked}.merge") is { IsEnabled: true });
        using var noKeeper = VocabularyDuplicatesView.Page(panel with { Groups = [panel.Groups[1] with {
                RecommendedKeeperId = "", MergeBlockedReason = "Vocabulary_DuplicatesAllShared" }] },
            style, key => key, new VocabularyDuplicateActions(() => { }, () => { }, _ => { }, _ => { }));
        Assert(Find(noKeeper, $"{blocked}.reason")?.Text == "Vocabulary_DuplicatesAllShared");
        Assert(Find(noKeeper, $"{blocked}.merge") is null);
        // A safe group loaded with the others is merged by Merge all, not listed.
        Assert(SectionTitled(page, "물") is null);
        Assert(Find(page, $"{VocabularyDuplicatesView.GroupId(panel.Groups[2])}.term") is null);
    }),
    // Captain 2026-11-14: "merge some matching duplicates but not all" and "go directly to a
    // vocabulary word so that I can modify the entry".
    ("Duplicate page: three copies are each a choice, the keeper follows it, and Edit opens a copy", () =>
    {
        static NativeVocabularyDuplicateWord Copy(string id, string meaning) =>
            new(id, "약", meaning, "Korean", LexicalUnitType.Word, 1, 1, "Basic", null, false, false);
        var group = new NativeVocabularyDuplicateGroup("약", "약",
            [Copy("y-1", "approximately"), Copy("y-2", "medicine"), Copy("y-3", "drug")],
            false, null, "y-1", VocabularyDuplicateRisk.Review, [VocabularyDuplicateDifference.Meaning]);
        var edited = new List<string>();
        var toggled = new List<(string, string)>();
        var kept = new List<(string, string)>();
        var actions = new VocabularyDuplicateActions(() => { }, () => { }, _ => { }, _ => { },
            (term, id) => toggled.Add((term, id)), id => edited.Add(id), (term, id) => kept.Add((term, id)));
        var panel = new VocabularyDuplicatePanel(false, "Duplicates", "Found", null, null, null,
            [group], 1, 2, [], ReviewGroupCount: 1);
        var id = VocabularyDuplicatesView.GroupId(group);
        using var page = VocabularyDuplicatesView.Page(panel, style, key => key, actions);
        Assert(Find(page, $"{id}.hint")?.Text == "Vocabulary_DuplicatesChooseHint");
        var choose = Find(page, "native.vocabulary.duplicates.word.y-3.choose")!;
        Assert(choose.AccessibilitySelected && choose.Kind == "button");
        // Identical copies read the same, so the label also says which one.
        Assert(choose.AccessibilityLabel!.Contains("Vocabulary_DuplicatesCopyPosition"));
        Assert(Find(page, "native.vocabulary.duplicates.word.y-2.edit")!.AccessibilityLabel!
            .Contains("Vocabulary_DuplicatesCopyPosition"));
        choose.InvokeAction();
        Assert(toggled.SequenceEqual(new[] { ("약", "y-3") }));
        Find(page, "native.vocabulary.duplicates.word.y-2.edit")!.InvokeAction();
        Assert(edited.SequenceEqual(new[] { "y-2" }));
        Assert(Find(page, "native.vocabulary.duplicates.word.y-1.keeper") is not null);
        // Keep This on every copy but the keeper (Captain 2026-11-14, 빠르다).
        Assert(Find(page, "native.vocabulary.duplicates.word.y-1.makekeeper") is null);
        Find(page, "native.vocabulary.duplicates.word.y-3.makekeeper")!.InvokeAction();
        Assert(kept.SequenceEqual(new[] { ("약", "y-3") }));
        using var chosen = VocabularyDuplicatesView.Page(panel with {
                ChosenKeepers = new Dictionary<string, string> { ["약"] = "y-3" } },
            style, key => key, actions);
        Assert(Find(chosen, "native.vocabulary.duplicates.word.y-3.keeper") is not null);
        Assert(Find(chosen, "native.vocabulary.duplicates.word.y-1.makekeeper") is not null);

        // The keeper left out: the first chosen copy keeps; one copy chosen cannot merge.
        using var without = VocabularyDuplicatesView.Page(panel with { Excluded = new HashSet<string> { "y-1" } },
            style, key => key, actions);
        Assert(!Find(without, "native.vocabulary.duplicates.word.y-1.choose")!.AccessibilitySelected);
        Assert(Find(without, "native.vocabulary.duplicates.word.y-2.keeper") is not null);
        Assert(Find(without, "native.vocabulary.duplicates.word.y-1.keeper") is null);
        Assert(Find(without, $"{id}.merge") is { IsEnabled: true });
        using var single = VocabularyDuplicatesView.Page(panel with { Excluded = new HashSet<string> { "y-1", "y-3" } },
            style, key => key, actions);
        Assert(Find(single, $"{id}.merge") is { IsEnabled: false });

        // Two copies offer no choice, but each can still be edited.
        using var pair = VocabularyDuplicatesView.Page(DuplicatePanel(), style, key => key, actions);
        Assert(Find(pair, "native.vocabulary.duplicates.word.w-good.choose") is null);
        Assert(Find(pair, "native.vocabulary.duplicates.word.w-good.edit") is not null);
    }),
    // docs/duplicate-merge-ai-plan.md: Resolve with AI, its report with Undo, the AI's suggestion
    // on a group left for the learner, and Keep Apart.
    ("Duplicate page: Resolve with AI, the AI report with Undo, a suggestion and Keep Apart", () =>
    {
        var resolved = 0;
        var undone = new List<string>();
        var apart = new List<string>();
        var actions = new VocabularyDuplicateActions(() => { }, () => { }, _ => { }, _ => { },
            ResolveWithAi: () => resolved++, UndoDecision: undone.Add, KeepApart: apart.Add);
        var panel = DuplicatePanel();
        using var page = VocabularyDuplicatesView.Page(panel, style, key => key, actions);
        // Merge all is the prominent button, so Resolve with AI is bordered beside it.
        Assert(Find(page, "native.vocabulary.duplicates.resolveai")?.Text == "Vocabulary_DuplicatesResolveWithAi");
        Find(page, "native.vocabulary.duplicates.resolveai")!.InvokeAction();
        Assert(resolved == 1);
        var review = VocabularyDuplicatesView.GroupId(panel.Groups[0]);
        Find(page, $"{review}.keepapart")!.InvokeAction();
        Assert(apart.SequenceEqual(new[] { "병" }));
        Assert(SectionTitled(page, "Vocabulary_DuplicatesAiReport") is null);

        var merged = new NativeVocabularyDuplicateDecision("dd:1", VocabularyDuplicateDecisionKind.Merged, "소리",
            ["sound; noise"], VocabularyDuplicateDecider.Ai, "same meaning");
        var apartDecision = new NativeVocabularyDuplicateDecision("dd:2", VocabularyDuplicateDecisionKind.KeptApart, "달",
            ["month", "moon (in the sky)"], VocabularyDuplicateDecider.Learner, null);
        using var report = VocabularyDuplicatesView.Page(panel with {
                Decisions = [merged, apartDecision],
                AiSuggestions = new Dictionary<string, NativeVocabularyDuplicateAiSuggestion> {
                    ["병"] = new("병", true, SentenceStudio.Services.VocabularyDuplicateAiVerdict.SameWord, ["bottle"], "same") } },
            style, key => key, actions);
        Assert(SectionTitled(report, "Vocabulary_DuplicatesAiReport") is not null);
        var first = VocabularyDuplicatesView.DecisionId(merged);
        Assert(first == "native.vocabulary.duplicates.decision.dd%3A1");
        Assert(Find(report, $"{first}.text")?.Text == "Vocabulary_DuplicatesAiMerged");
        Assert(Find(report, $"{first}.reason")?.Text == "same meaning");
        var undo = Find(report, $"{first}.undo")!;
        Assert(undo.Kind == "button" && undo.AccessibilityLabel!.Contains("소리"));
        undo.InvokeAction();
        Assert(undone.SequenceEqual(new[] { "dd:1" }));
        // The learner's own Keep Apart is listed with its Undo, and has no reason.
        var second = VocabularyDuplicatesView.DecisionId(apartDecision);
        Assert(Find(report, $"{second}.text")?.Text == "Vocabulary_DuplicatesAiKeptApart");
        Assert(Find(report, $"{second}.reason") is null);
        Assert(Find(report, $"{second}.undo") is not null);
        Assert(AllText(Find(report, $"{review}.suggestion")!).Contains("Vocabulary_DuplicatesAiSuggestsMerge"));

        // A copy left out of a three-copy group: Keep Apart waits until every copy is back in.
        static NativeVocabularyDuplicateWord Yak(string id, string meaning) =>
            new(id, "약", meaning, "Korean", LexicalUnitType.Word, 1, 1, "Basic", null, false, false);
        var three = new NativeVocabularyDuplicateGroup("약", "약", [Yak("y-1", "approximately"), Yak("y-2", "medicine"),
            Yak("y-3", "drug")], false, null, "y-1", VocabularyDuplicateRisk.Review, [VocabularyDuplicateDifference.Meaning]);
        var threePanel = new VocabularyDuplicatePanel(false, "Duplicates", "Found", null, null, null, [three], 1, 2, [],
            ReviewGroupCount: 1);
        var threeId = VocabularyDuplicatesView.GroupId(three);
        using var allIn = VocabularyDuplicatesView.Page(threePanel, style, key => key, actions);
        Assert(Find(allIn, $"{threeId}.keepapart") is { IsEnabled: true });
        using var oneOut = VocabularyDuplicatesView.Page(threePanel with { Excluded = new HashSet<string> { "y-3" } },
            style, key => key, actions);
        Assert(Find(oneOut, $"{threeId}.keepapart") is { IsEnabled: false });

        // Nothing to review, or a page focused on one word: no Resolve with AI.
        using var focused = VocabularyDuplicatesView.Page(panel with { FocusLabel = "병" }, style, key => key, actions);
        Assert(Find(focused, "native.vocabulary.duplicates.resolveai") is null);
        using var running = VocabularyDuplicatesView.Page(panel with { Running = true }, style, key => key, actions);
        Assert(Find(running, "native.vocabulary.duplicates.resolveai") is null);
        Assert(Find(running, $"{review}.keepapart") is { IsEnabled: false });
    }),
    ("Duplicate page: while a merge runs it shows progress and its buttons wait", () =>
    {
        var running = DuplicatePanel() with { Running = true, Status = "Vocabulary_DuplicatesMerging" };
        using var page = VocabularyDuplicatesView.Page(running, style, key => key,
            new VocabularyDuplicateActions(() => { }, () => { }, _ => { }, _ => { }));
        Assert(Find(page, "native.vocabulary.duplicates.mergeall") is null);
        var review = VocabularyDuplicatesView.GroupId(running.Groups[0]);
        Assert(Find(page, $"{review}.merge") is { IsEnabled: false });
        Assert(Find(page, $"{review}.skip") is { IsEnabled: false });
        // Skipped, the group leaves the page.
        using var skipped = VocabularyDuplicatesView.Page(DuplicatePanel() with
            { Skipped = new HashSet<string> { "병" } }, style, key => key,
            new VocabularyDuplicateActions(() => { }, () => { }, _ => { }, _ => { }));
        Assert(Find(skipped, $"{review}.skip") is null);
        Assert(Find(skipped, "native.vocabulary.duplicates.review.note") is null);
    }),
    // Review 2026-11-05 (third pass): Delete is not offered for a word the server would keep,
    // and the editor says why; an editable word with nothing blocking shows no note.
    ("Word editor: a word the server would keep has Delete disabled and a note saying why", () =>
    {
        var open = WordState(history: false);
        using var free = VocabularyWordEditView.Page(open, style, key => key, WordActions());
        Assert(Find(free, "native.vocabulary.edit.delete.request")?.IsEnabled == true);
        Assert(Find(free, "native.vocabulary.edit.delete.blocked") is null);

        var answered = open with { Detail = open.Detail! with {
            DeleteBlock = NativeVocabularyDeleteBlock.UsedByAnswers } };
        using var blockedPage = VocabularyWordEditView.Page(answered, style, key => key, WordActions());
        Assert(Find(blockedPage, "native.vocabulary.edit.delete.request")?.IsEnabled == false);
        Assert(Find(blockedPage, "native.vocabulary.edit.delete.blocked")?.Text
            == "NativeVocabulary_DeleteUsedByAnswers");
        Assert(Find(blockedPage, "native.vocabulary.edit.readonly") is null);
    }),
    // Captain 2026-11-10 (Duotopia): one Save, the toolbar's primary action, as plain text at
    // every width; no Cancel/Save under the last card. Captain 2026-11-13: Delete is a trash
    // icon beside Save and Find Duplicates a row, so there is no More menu.
    ("Word editor: one plain toolbar Save at every width, beside the Delete icon", () =>
    {
        foreach (var width in new[] { style, wideStyle })
        {
            using var page = VocabularyWordEditView.Page(WordState(history: false), width, key => key, WordActions());
            Assert(page.Kind == "toolbar");
            Assert(page.Children.Skip(1).Select(action => action.AccessibilityIdentifier)
                .SequenceEqual(["native.vocabulary.edit.delete.request", "native.vocabulary.edit.save"]));
            var save = Find(page, "native.vocabulary.edit.save")!;
            // A plain toolbar Button with its title, not a source-styled (filled) button.
            Assert(save.Kind == "button" && save.Text == "Common_Save" && save.Children.Count == 0);
            Assert(save.IsEnabled);
            var delete = Find(page, "native.vocabulary.edit.delete.request")!;
            Assert(delete.Children[0].Text == "Common_Delete" && delete.Children[0].SystemImageName == "trash");
            Assert(Find(page, "native.vocabulary.edit.duplicates") is not null);
            foreach (var gone in new[] { "native.vocabulary.edit.actions", "native.vocabulary.edit.cancel",
                         "native.vocabulary.edit.more", "native.vocabulary.edit.save.menu",
                         "native.vocabulary.edit.save.toolbar" })
                Assert(Find(page, gone) is null);
        }
        var blank = WordState(history: false);
        using var invalid = VocabularyWordEditView.Page(blank with { Draft = blank.Draft! with { NativeTerm = " " } },
            style, key => key, WordActions());
        Assert(Find(invalid, "native.vocabulary.edit.save")?.IsEnabled == false);
    }),
    // Captain 2026-11-10: the resource list was long. Only the word's resources show, each with
    // Remove; Add to Resource lists the others. A smart resource is shown, never removed or offered.
    ("Word editor: resources show only the word's own, each removable, and Add to Resource offers the rest", () =>
    {
        var open = WordState(history: false);
        var detail = open.Detail! with { AvailableResources = [
            new NativeVocabularyResource("res-a", "Story", "Korean", false),
            new NativeVocabularyResource("res-b", "Daily words", "Korean", false),
            new NativeVocabularyResource("res-s", "Struggling", "Korean", true),
            new NativeVocabularyResource("res-t", "Phrases", "Korean", true)] };
        var state = open with { Detail = detail, Draft = open.Draft! with { ResourceIds = ["res-a", "res-s"] } };
        var toggled = new List<(string, bool)>();
        using var page = VocabularyWordEditView.Page(state, style, key => key,
            WordActions(toggleResource: (id, on) => toggled.Add((id, on))));
        Assert(Find(page, "native.vocabulary.edit.resources.count")?.Text == "VocabWordEdit_SelectedCount");
        Assert(Find(page, "native.vocabulary.edit.resource.res-a") is not null);
        Assert(Find(page, "native.vocabulary.edit.resource.res-s") is not null);
        Assert(Find(page, "native.vocabulary.edit.resource.res-b") is null);
        Assert(Find(page, "native.vocabulary.edit.resource.res-s.remove") is null);
        // Captain 2026-11-13 (the native pattern): Remove is the row's swipe action, a Button
        // named by its own Label, not an icon button with an accessibility label.
        var remove = Find(page, "native.vocabulary.edit.resource.res-a.remove")!;
        Assert(Parent(page, "native.vocabulary.edit.resource.res-a.remove") is {
            Kind: "swipeRow", AccessibilityIdentifier: "native.vocabulary.edit.resource.res-a" });
        Assert(remove.Kind == "button" && remove.Children[0].Text == "VocabWordEdit_RemoveFromResource"
            && remove.Children[0].SystemImageName == "minus.circle");
        remove.InvokeAction();
        var add = Find(page, "native.vocabulary.edit.resources.add")!;
        Assert(add.Kind == "menu");
        Assert(add.Children.Skip(1).Select(item => item.AccessibilityIdentifier)
            .SequenceEqual(["native.vocabulary.edit.resources.add.res-b"]));
        Find(page, "native.vocabulary.edit.resources.add.res-b")!.InvokeAction();
        Assert(toggled.SequenceEqual([("res-a", false), ("res-b", true)]));

        using var none = VocabularyWordEditView.Page(open with { Draft = open.Draft! with { ResourceIds = [] } },
            style, key => key, WordActions());
        Assert(Find(none, "native.vocabulary.edit.resources.empty") is not null);
        Assert(Find(none, "native.vocabulary.edit.resource.res-a") is null);
        Assert(Find(none, "native.vocabulary.edit.resources.add.res-a") is not null);
        // Everything already added: no empty menu (a Menu needs a Button).
        using var all = VocabularyWordEditView.Page(open, style, key => key, WordActions());
        Assert(Find(all, "native.vocabulary.edit.resources.add") is null);
    }),
    // Issue 495: Check Translation on a vocabulary entry.
    ("Word editor: Check Translation follows Find Duplicates, with its result and the suggestion to use", () =>
    {
        var open = WordState(history: false);
        var used = 0;
        var checkedNow = 0;
        SwiftView? registered = null;
        var actions = WordActions() with
        {
            CheckTranslation = () => checkedNow++, UseSuggestedTranslation = () => used++,
            RegisterCheckTranslation = view => registered = view
        };
        using (var idle = VocabularyWordEditView.Page(open, style, key => key, actions))
        {
            var terms = Parent(idle, "native.vocabulary.edit.duplicates")
                ?? throw new Exception("Find Duplicates is missing.");
            var ids = terms.Children.Select(row => row.AccessibilityIdentifier).ToArray();
            Assert(ids[^2] == "native.vocabulary.edit.duplicates"
                && ids[^1] == "native.vocabulary.edit.translation.check");
            var check = terms.Children[^1];
            Assert(check.IsEnabled && ReferenceEquals(check, registered));
            Assert(EveryText(check).Contains("VocabWordEdit_CheckTranslation"));
            Assert(Find(idle, "native.vocabulary.edit.translation.result") is null);
            Assert(Find(idle, "native.vocabulary.edit.translation.use") is null);
        }
        var suggestion = new VocabularyTranslationCheckState(false,
            VocabularyTranslationCheckOutcome.Suggestion, "따라 말하다", "do",
            "to repeat (after someone)", "It means saying something after another person.",
            VocabularyTranslationCheckState.LanguageOf(open.Draft!));
        string Words(string key) => key == "VocabWordEdit_TranslationSuggestion"
            ? "{0} is not {1}: {2}" : key;
        // The editor shows the term that was checked.
        var checkedWord = open with
        {
            Draft = open.Draft! with { TargetTerm = "따라 말하다" }, TranslationCheck = suggestion
        };
        using (var suggested = VocabularyWordEditView.Page(checkedWord, style, Words, actions))
        {
            var result = Find(suggested, "native.vocabulary.edit.translation.result")
                ?? throw new Exception("The check's result is missing.");
            // The result names what it checked and the suggestion, in words.
            Assert(EveryText(result).Contains("do is not 따라 말하다: to repeat (after someone)"));
            var reason = Find(suggested, "native.vocabulary.edit.translation.explanation")
                ?? throw new Exception("The check's reason is missing.");
            Assert(EveryText(reason).Contains("It means saying something after another person."));
            var use = Find(suggested, "native.vocabulary.edit.translation.use")
                ?? throw new Exception("Use Suggested Translation is missing.");
            Assert(use.IsEnabled && EveryText(use).Contains("VocabWordEdit_UseSuggestedTranslation"));
            var terms = Parent(suggested, "native.vocabulary.edit.translation.use")!;
            Assert(terms.Kind == "section" && terms.Text == "VocabWordEdit_VocabularyTerms");
        }
        // Another target term in the field: the result stays to read, and Use waits.
        using (var other = VocabularyWordEditView.Page(
                   checkedWord with { Draft = checkedWord.Draft! with { TargetTerm = "물" } },
                   style, Words, actions))
        {
            Assert(Find(other, "native.vocabulary.edit.translation.result") is not null);
            Assert(!Find(other, "native.vocabulary.edit.translation.use")!.IsEnabled);
        }
        // Checking: the button waits and says so; a right translation offers nothing to use.
        using (var checking = VocabularyWordEditView.Page(open with
               {
                   TranslationCheck = VocabularyTranslationCheckState.Empty with { Checking = true }
               }, style, key => key, actions))
        {
            var check = Find(checking, "native.vocabulary.edit.translation.check")!;
            Assert(!check.IsEnabled && EveryText(check).Contains("VocabWordEdit_CheckingTranslation"));
        }
        using (var right = VocabularyWordEditView.Page(open with
               {
                   TranslationCheck = suggestion with
                   {
                       Outcome = VocabularyTranslationCheckOutcome.Accurate, Suggestion = null
                   }
               }, style, key => key, actions))
        {
            Assert(Find(right, "native.vocabulary.edit.translation.result") is not null);
            Assert(Find(right, "native.vocabulary.edit.translation.use") is null);
        }
        // A new word has no Find Duplicates and no check (source add mode).
        using var creating = VocabularyWordEditView.Page(open with { Creating = true }, style, key => key, actions);
        Assert(Find(creating, "native.vocabulary.edit.translation.check") is null);
        Assert(used == 0 && checkedNow == 0);
    }),
    // Issue 511: a check's result refills the terms card; the two term fields stay the same
    // views, since a replaced field is a new SwiftUI view and loses the keyboard.
    ("Word editor: a translation check's result refills the terms card without replacing its term fields (issue 511)", () =>
    {
        var open = WordState(history: false);
        SwiftView? slot = null;
        var actions = WordActions(registerSection: (section, view) =>
        {
            if (section == VocabularyEditSection.Terms)
                slot = view;
        }) with { CheckTranslation = () => { }, UseSuggestedTranslation = () => { } };
        using var page = VocabularyWordEditView.Page(open, style, key => key, actions);
        var terms = slot ?? throw new Exception("The terms card was not registered.");
        var fields = new[] { terms.Children[0], terms.Children[1] };
        var fieldIds = fields.Select(field => field.AccessibilityIdentifier).ToArray();
        var suggestion = new VocabularyTranslationCheckState(false,
            VocabularyTranslationCheckOutcome.Suggestion, "따라 말하다", "do",
            "to repeat (after someone)", "It means saying something after another person.",
            VocabularyTranslationCheckState.LanguageOf(open.Draft!));
        var checkedWord = open with
        {
            Draft = open.Draft! with { TargetTerm = "따라 말하다" }, TranslationCheck = suggestion
        };
        VocabularyWordEditView.RefillTermsActions(terms, checkedWord, style, key => key, actions);
        Assert(terms.Children.Count > 2 && ReferenceEquals(terms.Children[0], fields[0])
            && ReferenceEquals(terms.Children[1], fields[1]));
        Assert(Find(terms, "native.vocabulary.edit.translation.result") is not null);
        Assert(Find(terms, "native.vocabulary.edit.translation.use") is not null);
        Assert(terms.Children.Count(row => row.AccessibilityIdentifier == "native.vocabulary.edit.duplicates") == 1);
        // A second result replaces the first one's rows, not adds to them.
        VocabularyWordEditView.RefillTermsActions(terms, open, style, key => key, actions);
        Assert(ReferenceEquals(terms.Children[0], fields[0]) && ReferenceEquals(terms.Children[1], fields[1]));
        Assert(Find(terms, "native.vocabulary.edit.translation.result") is null);
        Assert(terms.Children.Count(row => row.AccessibilityIdentifier == "native.vocabulary.edit.translation.check") == 1);
    }),
    // Review of #730: the kept fields must show a draft the browser changed (Use Suggested
    // Translation), and must not be written when only a result arrives.
    ("Word editor: Use Suggested Translation shows the suggestion in the kept native term field, and a result alone leaves typed text (issue 511)", () =>
    {
        var open = WordState(history: false);
        SwiftView? slot = null;
        var actions = WordActions(registerSection: (section, view) =>
        {
            if (section == VocabularyEditSection.Terms)
                slot = view;
        }) with { CheckTranslation = () => { }, UseSuggestedTranslation = () => { } };
        using var page = VocabularyWordEditView.Page(open, style, key => key, actions);
        var terms = slot ?? throw new Exception("The terms card was not registered.");
        var native = Find(terms, "native.vocabulary.edit.native") ?? throw new Exception("The native term field is missing.");
        var target = Find(terms, "native.vocabulary.edit.target") ?? throw new Exception("The target term field is missing.");
        // The learner types; the draft follows, as the browser does.
        native.Text = "do it";
        var typed = open with { Draft = open.Draft! with { NativeTerm = "do it" } };
        var suggestion = new VocabularyTranslationCheckState(false,
            VocabularyTranslationCheckOutcome.Suggestion, typed.Draft!.TargetTerm, "do it",
            "to repeat (after someone)", "It means saying something after another person.",
            VocabularyTranslationCheckState.LanguageOf(typed.Draft!));
        var withResult = typed with { TranslationCheck = suggestion };
        VocabularyWordEditView.RefillTermsActions(terms, withResult, style, key => key, actions);
        Assert(ReferenceEquals(Find(terms, "native.vocabulary.edit.native"), native) && native.Text == "do it");
        Assert(Find(terms, "native.vocabulary.edit.translation.use") is not null);
        // Use Suggested Translation: the draft (what Save stores) holds the suggestion.
        var applied = withResult with
        {
            Draft = withResult.Draft! with { NativeTerm = "to repeat (after someone)" },
            TranslationCheck = VocabularyTranslationCheckState.Empty
        };
        var targetText = target.Text;
        VocabularyWordEditView.RefillTermsActions(terms, applied, style, key => key, actions);
        Assert(ReferenceEquals(Find(terms, "native.vocabulary.edit.native"), native)
            && ReferenceEquals(Find(terms, "native.vocabulary.edit.target"), target));
        Assert(native.Text == applied.Draft!.NativeTerm && native.Text == "to repeat (after someone)");
        Assert(target.Text == targetText);
        Assert(Find(terms, "native.vocabulary.edit.translation.result") is null);
    }),
    // Captain 2026-11-10: the source's Reference Sentences were missing from the editor.
    ("Word editor: Reference Sentences have Generate, the add row, suggestions and sentences core first", () =>
    {
        var open = WordState(history: false);
        var sentences = new[] {
            new NativeVocabularyExample("s1", "병을 열어요.", "I open the bottle.", IsCore: true,
                Source: ExampleSentenceSource.UserAuthored, Register: SpeechRegister.InformalPolite,
                DifficultyLevel: 2),
            new NativeVocabularyExample("s2", "병이 깨졌다.", null, IsFlagged: true,
                Source: ExampleSentenceSource.AiGenerated) };
        var examples = new VocabularyExamplesState(sentences,
            [new VocabularyExampleSuggestion("k1", "물 한 병 주세요.", "A bottle of water, please.",
                SpeechRegister.InformalPolite, 1)],
            string.Empty, string.Empty, SpeechRegister.Unspecified, null, string.Empty, string.Empty,
            SpeechRegister.Unspecified, false, false, "RefSentences_Kept", false);
        var state = open with { Detail = open.Detail! with { Examples = sentences }, Examples = examples };
        var sections = new Dictionary<VocabularyEditSection, SwiftView>();
        using var page = VocabularyWordEditView.Page(state, style, key => key,
            WordActions(registerSection: (section, view) => sections[section] = view));
        // Progress since 2026-11-14: a status action refills its Section in place, so the editor
        // keeps its place.
        Assert(sections.Keys.OrderBy(key => key).SequenceEqual(
            [VocabularyEditSection.Examples, VocabularyEditSection.Resources,
                VocabularyEditSection.EncodingLabel, VocabularyEditSection.Progress,
                // Issue 495: the terms card shows the translation check, so it refills too.
                VocabularyEditSection.Terms]));
        Assert(Parent(page, "native.vocabulary.edit.examples.generate")?.Text == "RefSentences_Title");
        Assert(Find(page, "native.vocabulary.edit.examples.generate")?.IsEnabled == true);
        // Add needs a sentence (source); the empty text is not shown beside sentences.
        Assert(Find(page, "native.vocabulary.edit.examples.add")?.IsEnabled == false);
        Assert(Find(page, "native.vocabulary.edit.examples.empty") is null);
        Assert(Find(page, "native.vocabulary.edit.examples.message")?.AccessibilityAnnouncement == "RefSentences_Kept");
        Assert(Find(page, "native.vocabulary.edit.examples.suggestion.k1.keep")?.IsEnabled == true);
        Assert(Find(page, "native.vocabulary.edit.examples.suggestion.k1.badges.level")?.Text == "RefSentences_Level");
        Assert(Find(page, "native.vocabulary.edit.example.s1.badges.core") is not null);
        Assert(Find(page, "native.vocabulary.edit.example.s1.badges.source")?.Text == "RefSentences_SourceUser");
        Assert(Find(page, "native.vocabulary.edit.example.s1.badges.register")?.Text == "Register_InformalPolite");
        Assert(Find(page, "native.vocabulary.edit.example.s2.badges.flagged") is not null);
        Assert(Find(page, "native.vocabulary.edit.example.s2.native") is null);
        var menu = Find(page, "native.vocabulary.edit.example.s1.actions")!;
        Assert(menu.Kind == "menu" && menu.AccessibilityLabel == "RefSentences_Actions");
        Assert(Find(menu, "native.vocabulary.edit.example.s1.core")?.Text == "RefSentences_UnsetCore");
        Assert(Find(page, "native.vocabulary.edit.example.s2.core")?.Text == "RefSentences_SetCore");
        Assert(Find(page, "native.vocabulary.edit.example.s2.flag")?.Text == "RefSentences_Unflag");

        // Editing one sentence shows its fields in place; Save needs a sentence.
        using var editing = VocabularyWordEditView.Page(state with { Examples = examples with {
                EditingId = "s2", EditTarget = " ", EditNative = string.Empty } },
            style, key => key, WordActions());
        Assert(Find(editing, "native.vocabulary.edit.example.s2.editor.save")?.IsEnabled == false);
        Assert(Find(editing, "native.vocabulary.edit.example.s2.actions") is null);
        Assert(Find(editing, "native.vocabulary.edit.example.s1.actions") is not null);

        // The word's Save holds the sentences too; no sentences and no suggestions say so.
        using var empty = VocabularyWordEditView.Page(open with { Saving = true }, style, key => key, WordActions());
        Assert(Find(empty, "native.vocabulary.edit.examples.empty") is not null);
        Assert(Find(empty, "native.vocabulary.edit.examples.generate")?.IsEnabled == false);
        Assert(Find(empty, "native.vocabulary.edit.examples.new.target")?.IsEnabled == false);
    }),
    // Issue 287: the actions menu was fixed at 44 points because a menu's label filled the width
    // it was offered. Since bridge 0.1.0-preview.68 the menu asks for its label's own width; the
    // label is the symbol, and the padding around it is what makes the target.
    ("Word editor: a sentence's actions menu keeps its label's own width, not a fixed one", () =>
    {
        var open = WordState(history: false);
        var sentences = new[] { new NativeVocabularyExample("s1", "병을 열어요.", "I open the bottle.") };
        var examples = new VocabularyExamplesState(sentences, [],
            string.Empty, string.Empty, SpeechRegister.Unspecified, null, string.Empty, string.Empty,
            SpeechRegister.Unspecified, false, false, null, false);
        using var page = VocabularyWordEditView.Page(
            open with { Detail = open.Detail! with { Examples = sentences }, Examples = examples },
            style, key => key, WordActions());
        var menu = Find(page, "native.vocabulary.edit.example.s1.actions")!;
        Assert(menu.Kind == "menu" && menu.AccessibilityLabel == "RefSentences_Actions");
        Assert(menu.MenuLabelFitsContent);
        Assert(menu.FixedWidth is null);
        var label = menu.Children[0];
        Assert(label.Kind == "image" && label.SystemImageName == "ellipsis.circle");
        // The label sets no width of its own either: it is as wide as the symbol and its padding.
        Assert(label.FixedWidth is null);
        // The menu's actions are still there after the label, the destructive one last.
        Assert(menu.Children.Skip(1).Where(action => action.Kind == "button")
            .Select(action => action.AccessibilityIdentifier).SequenceEqual([
                "native.vocabulary.edit.example.s1.core", "native.vocabulary.edit.example.s1.edit",
                "native.vocabulary.edit.example.s1.flag", "native.vocabulary.edit.example.s1.delete"]));
    }),
    // Captain 2026-11-09 (Duotopia, wide): the filters sit in a fixed left column, the counts in
    // one row, the results in their own scroll; Filters and the grid/list switch are toolbar
    // buttons, and sorting is one of the filter options.
    ("Vocabulary wide: a fixed filter column, sort first, beside the results", () =>
    {
        using var page = VocabularyListView.Page(ListState(), wideStyle, key => key, ListActions());
        Assert(page.Kind == "toolbar");
        Assert(page.Children.Skip(1).Select(action => action.AccessibilityIdentifier)
            .SequenceEqual(["native.vocabulary.view.toggle", "native.vocabulary.filters.open"]));
        var filters = Find(page, "native.vocabulary.filters.open")!;
        Assert(filters.AccessibilitySelected && filters.Children[0].Text == "Vocabulary_Filters");
        Assert(filters.Children[0].SystemImageName == "line.3.horizontal.decrease.circle");
        var toggle = Find(page, "native.vocabulary.view.toggle")!;
        Assert(toggle.Children[0].Text == "Vocabulary_ListView"
            && toggle.Children[0].SystemImageName == "list.bullet");
        var layout = Find(page, "native.vocabulary.wide.layout")!;
        Assert(layout.Kind == "hstack" && layout.Children.Count == 3);
        var panel = layout.Children[0];
        Assert(panel.AccessibilityIdentifier == "native.vocabulary.filters.panel" && panel.Kind == "scroll");
        Assert(panel.FixedWidth == 333 && panel.FixedWidth == VocabularyListView.FilterColumnWidth(1000));
        var panelContent = Find(panel, "native.vocabulary.filters.panel.content")!;
        Assert(panelContent.Children[0].AccessibilityIdentifier == "native.vocabulary.filter.field.sort");
        Assert(Find(panelContent, "native.vocabulary.filter.status") is not null);
        Assert(Find(panelContent, "native.vocabulary.filters.panel.clear") is null);
        Assert(layout.Children[1].Kind == "divider");
        var results = layout.Children[2];
        // Only the search stays put; the counts scroll with the cards (review 2026-11-10: a short
        // wide window with the keyboard up still shows results).
        Assert(results.Children.Select(child => child.AccessibilityIdentifier).SequenceEqual([
            "native.vocabulary.search.row", "native.vocabulary.results.scroll"]));
        var resultsContent = Find(results, "native.vocabulary.results.content")!;
        Assert(resultsContent.Children[0].AccessibilityIdentifier == "native.vocabulary.results.header");
        var stats = Find(results, "native.vocabulary.stats")!;
        // The total and the three statuses a word has since the Known marks (2026-11-14), which
        // took the Familiar count out.
        Assert(stats.Kind == "horizontalGrid" && stats.Children.Count == 1);
        Assert(stats.Children[0].Children.Select(badge => badge.AccessibilityIdentifier).SequenceEqual([
            "native.vocabulary.stats.total", "native.vocabulary.stats.unknown",
            "native.vocabulary.stats.learning", "native.vocabulary.stats.known"]));
        Assert(Find(results, "native.vocabulary.chips") is null);
        var cards = Find(Find(results, "native.vocabulary.results.scroll")!, "native.vocabulary.cards")!;
        Assert(cards.GridColumns == 2 && cards.Children.Count == 3);
    }),
    ("Vocabulary wide: a hidden filter column gives the results its width; chips stay in one row", () =>
    {
        using var page = VocabularyListView.Page(ListState(panelHidden: true), wideStyle, key => key, ListActions());
        Assert(Find(page, "native.vocabulary.filters.panel") is null);
        Assert(!Find(page, "native.vocabulary.filters.open")!.AccessibilitySelected);
        Assert(Find(page, "native.vocabulary.cards")!.GridColumns == 3);
        using var listPage = VocabularyListView.Page(ListState(listMode: true), wideStyle, key => key, ListActions());
        // List mode is a native List of rows (Captain 2026-11-12), the header its first row.
        Assert(Find(listPage, "native.vocabulary.results.content")!.Kind == "list");
        Assert(Find(listPage, "native.vocabulary.cards") is null);
        var toggle = Find(listPage, "native.vocabulary.view.toggle")!;
        Assert(toggle.Children[0].Text == "Vocabulary_GridView"
            && toggle.Children[0].SystemImageName == "square.grid.3x3");
        using var filtered = VocabularyListView.Page(ListState(query: "status:learning"), wideStyle,
            key => key, ListActions());
        var chips = Find(filtered, "native.vocabulary.chips")!;
        Assert(chips.Kind == "horizontalGrid" && Find(chips, "native.vocabulary.chip.status") is not null);
        Assert(Find(filtered, "native.vocabulary.filters.panel.clear") is not null);
        Assert(Find(filtered, "native.vocabulary.filters.open")!.Children[0].SystemImageName
            == "line.3.horizontal.decrease.circle.fill");
    }),
    ("Vocabulary: the filter column is a third of the window and cards fit the results", () =>
    {
        Assert(VocabularyListView.FilterColumnWidth(768) == 280);
        Assert(VocabularyListView.FilterColumnWidth(1000) == 333);
        Assert(VocabularyListView.FilterColumnWidth(1366) == 400);
        Assert(VocabularyListView.CardColumns(402, 1, false, true, wide: false) == 1);
        Assert(VocabularyListView.CardColumns(768, 1, false, true, wide: true) == 2);
        Assert(VocabularyListView.CardColumns(1000, 1, false, true, wide: true) == 2);
        Assert(VocabularyListView.CardColumns(1000, 1, false, false, wide: true) == 3);
        Assert(VocabularyListView.CardColumns(1000, 1.5, false, true, wide: true) == 1);
        Assert(VocabularyListView.CardColumns(1366, 1, true, true, wide: true) == 1);
        // A page narrowed by an iPad sidebar: one column of cards at 740 points, two at 940.
        Assert(VocabularyListView.CardColumns(740, 1, false, true, wide: true) == 1);
        Assert(VocabularyListView.CardColumns(940, 1, false, true, wide: true) == 2);
        // Larger text widens the column, up to half the window.
        Assert(VocabularyListView.FilterColumnWidth(1000, 1.5) == 500);
        Assert(VocabularyListView.FilterColumnWidth(768, 2) == 384);
        Assert(VocabularyListView.FilterColumnWidth(1366, 1.2) == 480);
        Assert(VocabularyListView.FilterColumnWidth(1000, 0.8) == 333);
    }),
    ("Vocabulary wide: while the list loads, the column switch and Filters wait for the words", () =>
    {
        using var page = VocabularyListView.Page(ListState() with { Loading = true }, wideStyle,
            key => key, ListActions());
        Assert(Find(page, "native.vocabulary.wide.layout") is null);
        Assert(Find(page, "native.vocabulary.status") is not null);
        var filters = Find(page, "native.vocabulary.filters.open")!;
        Assert(!filters.IsEnabled && !filters.AccessibilitySelected);
        Assert(!Find(page, "native.vocabulary.view.toggle")!.IsEnabled);
        // A phone's Filters still opens the sheet while loading.
        using var phone = VocabularyListView.Page(ListState() with { Loading = true }, style,
            key => key, ListActions());
        Assert(Find(phone, "native.vocabulary.filters.open")!.IsEnabled);
    }),
    // Seen on the iPad simulator 2026-11-10: with the sidebar open the page is 940 of 1210
    // points, and sizing from the window squeezed three cards beside a 400-point column.
    ("Vocabulary wide: the column and cards follow the page's own width; it changes in place", () =>
    {
        var actions = ListActions() with { PageWidthChanged = _ => { } };
        using var page = VocabularyListView.Page(ListState(), sidebarStyle, key => key, actions);
        // Before the page has reported its width, the window decides.
        Assert(Find(page, "native.vocabulary.filters.panel")!.FixedWidth == 400);
        Assert(Find(page, "native.vocabulary.cards")!.GridColumns == 3);
        var next = VocabularyListView.Page(ListState(), sidebarStyle, key => key, actions, pageWidth: 940);
        Assert(BrowserPageUpdate.Vocabulary.TryUpdateInPlace(page, next));
        next.Dispose();
        Assert(Find(page, "native.vocabulary.filters.panel")!.FixedWidth == 313);
        Assert(Find(page, "native.vocabulary.cards")!.GridColumns == 2);
        // A page the sidebar leaves under 768 points takes the phone layout and its sheet.
        using var narrow = VocabularyListView.Page(ListState(), sidebarStyle, key => key, actions, pageWidth: 514);
        Assert(Find(narrow, "native.vocabulary.wide.layout") is null);
        Assert(Find(narrow, "native.vocabulary.scroll.content") is not null);
        Assert(narrow.Children.Skip(1).Select(action => action.AccessibilityIdentifier)
            .SequenceEqual(["native.vocabulary.filters.open"]));
    }),
    ("Vocabulary phone: one column, Filters opens the sheet, and the sheet starts with sort", () =>
    {
        using var page = VocabularyListView.Page(ListState(), style, key => key, ListActions());
        Assert(page.Children.Skip(1).Select(action => action.AccessibilityIdentifier)
            .SequenceEqual(["native.vocabulary.filters.open"]));
        // Filters is a native menu on a phone; search is the system field in the bottom bar.
        Assert(Find(page, "native.vocabulary.filters.open")!.Kind == "menu");
        Assert(Find(page, "native.vocabulary.wide.layout") is null);
        Assert(Find(page, "native.vocabulary.stats") is null);
        Assert(Find(page, "native.vocabulary.search")!.Kind == "searchable");
        var content = Find(page, "native.vocabulary.scroll.content")!;
        Assert(content.Kind == "list" && content.Children.Count == 3);
        var state = ListState() with { SheetSortField = "updated", SheetSortDescending = false };
        using var sheet = VocabularyListView.PhoneFilterSheet(state, style, key => key,
            new VocabularyFilterActions((_, _) => { }, _ => { }, () => { }, () => { }, () => { }));
        var panel = Find(sheet, "native.vocabulary.filters.sheet.content")!;
        Assert(panel.Children[0].AccessibilityIdentifier == "native.vocabulary.filters.heading");
        Assert(panel.Children[1].AccessibilityIdentifier == "native.vocabulary.filter.field.sort");
        Assert(Find(panel, "native.vocabulary.sort.updated") is not null);
    }),
    ("Vocabulary: typing updates the page in place and keeps the search field", () =>
    {
        using var page = VocabularyListView.Page(ListState(), wideStyle, Counts, ListActions());
        var search = Find(page, BrowserPageUpdate.Vocabulary.SearchId)!;
        var panelContent = Find(page, "native.vocabulary.filters.panel.content")!;
        var stats = Find(page, "native.vocabulary.stats")!;
        var header = Find(page, "native.vocabulary.results.header")!;
        var total = Find(page, "native.vocabulary.stats.total")!;
        Assert(total.Text == "3 of 3");
        var next = VocabularyListView.Page(ListState(query: "바다"), wideStyle, Counts, ListActions());
        Assert(BrowserPageUpdate.Vocabulary.TryUpdateInPlace(page, next));
        next.Dispose();
        Assert(ReferenceEquals(Find(page, BrowserPageUpdate.Vocabulary.SearchId), search));
        Assert(ReferenceEquals(Find(page, "native.vocabulary.filters.panel.content"), panelContent));
        // The counts row stays mounted (its sideways scroll stays) and shows the new counts.
        Assert(ReferenceEquals(Find(page, "native.vocabulary.stats"), stats));
        Assert(ReferenceEquals(Find(page, "native.vocabulary.results.header"), header));
        Assert(ReferenceEquals(Find(page, "native.vocabulary.stats.total"), total));
        Assert(total.Text == "1 of 3");
        Assert(Find(page, "native.vocabulary.search.clear") is not null);
        Assert(Find(page, "native.vocabulary.cards")!.Children.Count == 1);
        Assert(Find(page, "native.vocabulary.filters.panel.clear") is not null);
        Assert(Find(page, "native.vocabulary.filters.open")!.Children[0].SystemImageName
            == "line.3.horizontal.decrease.circle.fill");

        using var phone = VocabularyListView.Page(ListState(), style, key => key, ListActions());
        var phoneSearch = Find(phone, BrowserPageUpdate.Vocabulary.SearchId)!;
        var phoneNext = VocabularyListView.Page(ListState(query: "바다"), style, key => key, ListActions());
        Assert(BrowserPageUpdate.Vocabulary.TryUpdateInPlace(phone, phoneNext));
        phoneNext.Dispose();
        Assert(ReferenceEquals(Find(phone, BrowserPageUpdate.Vocabulary.SearchId), phoneSearch));
        Assert(Find(phone, "native.vocabulary.scroll.content")!.Children.Count == 1);
    }),
    // Duotopia 2026-11-13: one Korean jamo matches no words; the List gave way to a plain
    // column, the page under the field was mounted anew and the keyboard closed on every key.
    ("Vocabulary: a search that matches no words keeps the List and updates in place", () =>
    {
        using var phone = VocabularyListView.Page(ListState(), style, key => key, ListActions());
        var search = Find(phone, BrowserPageUpdate.Vocabulary.SearchId)!;
        var none = VocabularyListView.Page(ListState(query: "ㅂ"), style, key => key, ListActions());
        Assert(BrowserPageUpdate.Vocabulary.TryUpdateInPlace(phone, none));
        none.Dispose();
        Assert(ReferenceEquals(Find(phone, BrowserPageUpdate.Vocabulary.SearchId), search));
        Assert(Find(phone, "native.vocabulary.status") is not null);
        var back = VocabularyListView.Page(ListState(query: "바다"), style, key => key, ListActions());
        Assert(BrowserPageUpdate.Vocabulary.TryUpdateInPlace(phone, back));
        back.Dispose();
        Assert(ReferenceEquals(Find(phone, BrowserPageUpdate.Vocabulary.SearchId), search));
        Assert(Find(phone, "native.vocabulary.status") is null);

        // A reload while typing (a sync, the word editor saving) keeps the List too.
        var loading = VocabularyListView.Page(ListState(query: "바다") with { Loading = true }, style,
            key => key, ListActions());
        Assert(BrowserPageUpdate.Vocabulary.TryUpdateInPlace(phone, loading));
        loading.Dispose();
        Assert(ReferenceEquals(Find(phone, BrowserPageUpdate.Vocabulary.SearchId), search));
        Assert(Find(phone, "native.vocabulary.status") is not null);

        using var wide = VocabularyListView.Page(ListState(listMode: true), wideStyle, key => key, ListActions());
        var wideSearch = Find(wide, BrowserPageUpdate.Vocabulary.SearchId)!;
        var wideNone = VocabularyListView.Page(ListState(query: "ㅂ", listMode: true), wideStyle,
            key => key, ListActions());
        Assert(BrowserPageUpdate.Vocabulary.TryUpdateInPlace(wide, wideNone));
        wideNone.Dispose();
        Assert(ReferenceEquals(Find(wide, BrowserPageUpdate.Vocabulary.SearchId), wideSearch));
        Assert(Find(wide, "native.vocabulary.status") is not null);
    }),
    ("Vocabulary: another layout is mounted anew, as is the switch between the grid and the List", () =>
    {
        using var page = VocabularyListView.Page(ListState(), wideStyle, key => key, ListActions());
        var shape = BrowserPageUpdate.Vocabulary.Outline(page).Shape;
        var hidden = VocabularyListView.Page(ListState(panelHidden: true), wideStyle, key => key, ListActions());
        Assert(!BrowserPageUpdate.Vocabulary.TryUpdateInPlace(page, hidden));
        hidden.Dispose();
        var phone = VocabularyListView.Page(ListState(), style, key => key, ListActions());
        Assert(!BrowserPageUpdate.Vocabulary.TryUpdateInPlace(page, phone));
        phone.Dispose();
        Assert(BrowserPageUpdate.Vocabulary.Outline(page).Shape == shape);
        // The grid and the native List (Captain 2026-11-12) are different outlines.
        using var list = VocabularyListView.Page(ListState(listMode: true), wideStyle, key => key, ListActions());
        Assert(!BrowserPageUpdate.Vocabulary.TryUpdateInPlace(page, list));
        var toggle = Find(list, "native.vocabulary.view.toggle")!;
        Assert(toggle.Children[0].Text == "Vocabulary_GridView"
            && toggle.Children[0].SystemImageName == "square.grid.3x3");
    }),
    // Captain 2026-11-10: every Library browse page has the same plain Add (+), last in its
    // toolbar; the Vocabulary one opens the source's add-word form.
    ("Vocabulary: the toolbar ends with the plain Add (+); an empty page offers its first word", () =>
    {
        var added = 0;
        var actions = ListActions() with { AddWord = () => added++ };
        using var wide = VocabularyListView.Page(ListState(), wideStyle, key => key, actions);
        Assert(wide.Children.Skip(1).Select(action => action.AccessibilityIdentifier).SequenceEqual([
            "native.vocabulary.view.toggle", "native.vocabulary.filters.open", "native.vocabulary.add"]));
        var add = Find(wide, "native.vocabulary.add")!;
        Assert(add.Kind == "button" && add.IsEnabled && add.Children[0].Text == "Vocabulary_Add"
            && add.Children[0].SystemImageName == "plus");
        using var phone = VocabularyListView.Page(ListState(), style, key => key, actions);
        Assert(phone.Children.Skip(1).Select(action => action.AccessibilityIdentifier).SequenceEqual([
            "native.vocabulary.filters.open", "native.vocabulary.add"]));
        var none = ListState() with { Catalog = new NativeVocabularyCatalog(true, [], []), FilteredWords = [] };
        using var empty = VocabularyListView.Page(none, style, key => key, actions);
        Assert(Find(empty, "native.vocabulary.empty.add") is not null);
        using var blocked = VocabularyListView.Page(ListState() with { Blocked = true }, style, key => key, actions);
        Assert(!Find(blocked, "native.vocabulary.add")!.IsEnabled);
    }),
    ("Vocabulary new word: one Add, no More menu, sentences, progress or history; every resource to tick", () =>
    {
        var open = WordState(history: true);
        var created = new DateTime(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc);
        var story = new NativeVocabularyResource("res-a", "Story", "Korean", false);
        var smart = new NativeVocabularyResource("res-s", "Struggling", "Korean", true);
        var draft = new NativeVocabularyEditDraft(string.Empty, created, string.Empty, string.Empty, null,
            "Korean", null, null, null, LexicalUnitType.Word, []);
        var state = open with { Creating = true, Draft = draft,
            Detail = open.Detail! with { Word = open.Detail.Word with { Id = string.Empty },
                AvailableResources = [story, smart], Progress = null, History = [] } };
        var toggled = new List<(string, bool)>();
        using var page = VocabularyWordEditView.Page(state, style, key => key,
            WordActions(toggleResource: (id, on) => toggled.Add((id, on))));
        Assert(page.Children.Skip(1).Select(action => action.AccessibilityIdentifier)
            .SequenceEqual(["native.vocabulary.edit.save"]));
        var save = Find(page, "native.vocabulary.edit.save")!;
        Assert(save.Text == "Common_Add" && !save.IsEnabled);
        foreach (var id in new[] { "native.vocabulary.edit.more", "native.vocabulary.edit.duplicates",
                     "native.vocabulary.edit.encoding", "native.vocabulary.edit.slot.Examples",
                     "native.vocabulary.edit.progress.status.row",
                     "native.vocabulary.edit.history.empty", "native.vocabulary.edit.delete.request",
                     "native.vocabulary.edit.resources.add" })
            Assert(Find(page, id) is null);
        var row = Find(page, "native.vocabulary.edit.resource.res-a")!;
        Assert(row.Kind == "toggle" && row.IsEnabled);
        Assert(!Find(page, "native.vocabulary.edit.resource.res-s")!.IsEnabled);
    }),
    ("Resources phone: one column, the shared toolbar icons and no button group", () =>
    {
        using var page = LearningResourcesView.Page(Resources(), null, style, key => key, ResourceActions());
        Assert(page.Kind == "toolbar");
        Assert(page.Children.Skip(1).Select(action => action.AccessibilityIdentifier).SequenceEqual([
            "native.resources.view.toggle", "native.resources.filters.open", "native.resources.add"]));
        var add = Find(page, "native.resources.add")!;
        Assert(add.Children[0].Text == "Resources_AddResource" && add.Children[0].SystemImageName == "plus");
        Assert(Find(page, "native.resources.view.toggle")!.Children[0].SystemImageName == "list.bullet");
        // The system search field wraps the page (bottom toolbar); the count is the title's
        // subtitle, not a row.
        Assert(Find(page, "native.resources.search")!.Kind == "searchable");
        Assert(Find(page, "native.resources.count") is null);
        Assert(Find(page, "native.resources.grid")!.GridColumns == 1);
        Assert(Find(page, "native.resources.view.mode") is null);
        Assert(Find(page, "native.resources.filters.panel") is null);
        using var list = LearningResourcesView.Page(Resources() with { ViewMode = NativeResourceViewMode.List },
            null, style, key => key, ResourceActions());
        // List mode is a native List of swipe rows.
        var listContent = Find(list, "native.resources.scroll.content")!;
        Assert(listContent.Kind == "list" && listContent.Children.Any(row => row.Kind == "swipeRow"));
        Assert(Find(list, "native.resources.view.toggle")!.Children[0].SystemImageName == "square.grid.3x3");
    }),
    ("Resources wide: the Vocabulary filter column, sort first, beside the results", () =>
    {
        using var page = LearningResourcesView.Page(Resources(), null, wideStyle, key => key, ResourceActions());
        var layout = Find(page, "native.resources.wide.layout")!;
        Assert(layout.Kind == "hstack" && layout.Children.Count == 3);
        var panel = layout.Children[0];
        Assert(panel.AccessibilityIdentifier == "native.resources.filters.panel" && panel.FixedWidth == 333);
        var fields = Find(panel, "native.resources.filters.panel.content")!.Children
            .Select(child => child.AccessibilityIdentifier).ToArray();
        Assert(fields.SequenceEqual(["native.resources.filter.field.sort",
            "native.resources.filter.field.type", "native.resources.filter.field.language"]));
        Assert(Find(panel, NativeAccess.ResourceType) is not null && Find(panel, NativeAccess.ResourceLanguage) is not null);
        Assert(AllText(Find(panel, "native.resources.sort.updated")!).Contains('↓'));
        Assert(Find(page, "native.resources.filters.open")!.AccessibilitySelected);
        var results = layout.Children[2];
        Assert(results.Children.Select(child => child.AccessibilityIdentifier).SequenceEqual([
            "native.resources.search.row", "native.resources.results.scroll"]));
        Assert(Find(results, "native.resources.results.header") is null);
        Assert(Find(results, "native.resources.grid")!.GridColumns == 2);
        using var filtered = LearningResourcesView.Page(Resources() with { MediaType = "Video", FilterPanelHidden = true },
            null, wideStyle, key => key, ResourceActions());
        Assert(Find(filtered, "native.resources.filters.panel") is null);
        // Resource cards keep their titles: two across in 1000 points, three from about 1030.
        Assert(Find(filtered, "native.resources.grid")!.GridColumns == 2);
        Assert(LearningResourcesView.GridColumns(1210, 1, filterPanelShown: false) == 3);
        Assert(LearningResourcesView.GridColumns(1210, 1, filterPanelShown: true) == 2);
        Assert(LearningResourcesView.GridColumns(820, 1, filterPanelShown: true) == 1);
        Assert(LearningResourcesView.GridColumns(402, 1, filterPanelShown: true) == 1);
        Assert(Find(filtered, "native.resources.search.clear") is not null);
        Assert(Find(filtered, "native.resources.filters.open")!.Children[0].SystemImageName
            == "line.3.horizontal.decrease.circle.fill");
    }),
    ("Resources: typing and filtering update the mounted page; the sheet holds sort, type and language", () =>
    {
        using var page = LearningResourcesView.Page(Resources(), null, style, key => key, ResourceActions());
        var search = Find(page, BrowserPageUpdate.Resources.SearchId)!;
        var next = LearningResourcesView.Page(Resources(searchText: "lesson"), null, style, key => key, ResourceActions());
        Assert(BrowserPageUpdate.Resources.TryUpdateInPlace(page, next));
        next.Dispose();
        Assert(ReferenceEquals(Find(page, BrowserPageUpdate.Resources.SearchId), search));
        Assert(search.Kind == "searchable");
        // No matches: the count leaves and the empty page shows, still in place.
        var none = LearningResourcesView.Page(Resources() with { Phase = NativeResourceListPhase.NoMatches, Items = [] },
            null, style, key => key, ResourceActions());
        Assert(BrowserPageUpdate.Resources.TryUpdateInPlace(page, none));
        none.Dispose();
        Assert(ReferenceEquals(Find(page, BrowserPageUpdate.Resources.SearchId), search));
        Assert(Find(page, "native.resources.count") is null && Find(page, "native.resources.empty.add") is not null);
        // List mode keeps its List with no matches, the source's empty page one row; wide too,
        // whatever its first row was (an unconfirmed sync shows no status row above the results).
        foreach (var (pageStyle, sync) in new[] { (style, NativeResourceSyncPhase.Confirmed),
                     (wideStyle, NativeResourceSyncPhase.Confirmed), (wideStyle, NativeResourceSyncPhase.Unconfirmed) })
        {
            var listMode = Resources() with { ViewMode = NativeResourceViewMode.List, Sync = sync };
            using var list = LearningResourcesView.Page(listMode, null, pageStyle, key => key, ResourceActions());
            var listSearch = Find(list, BrowserPageUpdate.Resources.SearchId)!;
            var listNone = LearningResourcesView.Page(
                listMode with { Phase = NativeResourceListPhase.NoMatches, Items = [] },
                null, pageStyle, key => key, ResourceActions());
            Assert(BrowserPageUpdate.Resources.TryUpdateInPlace(list, listNone));
            listNone.Dispose();
            Assert(ReferenceEquals(Find(list, BrowserPageUpdate.Resources.SearchId), listSearch));
            Assert(Find(list, "native.resources.empty.actions") is not null);
            Assert(Find(list, "native.resources.row.r1.swipe") is null);
            var back = LearningResourcesView.Page(listMode, null, pageStyle, key => key, ResourceActions());
            Assert(BrowserPageUpdate.Resources.TryUpdateInPlace(list, back));
            back.Dispose();
            Assert(Find(list, "native.resources.empty") is null);
            Assert(Find(list, "native.resources.row.r1.swipe") is not null
                && Find(list, "native.resources.row.r2.swipe") is not null);
        }
        // A starter resource in progress holds the page and its toolbar still, in place.
        var busy = LearningResourcesView.Page(Resources() with { StarterBusy = true }, null, style, key => key, ResourceActions());
        Assert(BrowserPageUpdate.Resources.TryUpdateInPlace(page, busy));
        busy.Dispose();
        // The page's root (the system search field over the list) is disabled, so all of it is.
        Assert(!search.IsEnabled);
        Assert(!Find(page, "native.resources.add")!.IsEnabled && !Find(page, "native.resources.filters.open")!.IsEnabled);

        var sheetState = Resources() with { Sheet = new NativeResourceFilterDraft("Video", null, NativeResourceSort.Added, false) };
        using var sheet = LearningResourcesView.FilterSheet(sheetState, style, key => key,
            new LearningResourceFilterActions(_ => { }, _ => { }, _ => { }, () => { }, () => { }, () => { }));
        Assert(AllText(Find(sheet, "native.resources.sort.added")!).Contains('↑'));
        Assert(Find(sheet, NativeAccess.ResourceType) is not null);
        foreach (var id in new[] { "native.resources.filters.clear", "native.resources.filters.cancel",
                     "native.resources.filters.apply", "native.resources.filters.close" })
            Assert(Find(sheet, id) is not null);
    }),
    // Issue #234 (Duotopia, 951 points wide): only the stats card was centered; the heading,
    // the line under it and Play Again sat at the page's leading edge. The tree read as
    // centered (a centered frame on the stack), so this one is drawn in a real SwiftUI host.
    // The Captain then asked (pull request 238) for the heading to stay at the leading edge,
    // with only the content under it centered, and for its trophy to go: it read as an emoji.
    ("Vocabulary Matching: the completion line, stats and Play Again are centered under a leading heading with no symbol", () =>
    {
        static string English(string key) => key switch
        {
            NativeMatchingText.Congratulations => "Congratulations!",
            NativeMatchingText.AllPairsMatched => "All pairs matched!",
            NativeMatchingText.Matched => "Matched",
            NativeMatchingText.Misses => "Misses",
            NativeMatchingText.PlayAgain => "Play Again",
            _ => key
        };
        foreach (var width in new[] { 402d, 951d })
        {
            using var view = VocabularyMatchingCompleteView.Render(
                new NativeMatchingState(NativePhase.Summary, MatchedPairs: 6, TotalPairs: 6),
                new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), width),
                English, () => { });
            Assert(Find(view, NativeMatchingAccess.PlayAgain) is { Kind: "button" });
            Assert(view.Children[0] is { Kind: "text", Text: "Congratulations!" });
            var rows = PaintedRows(view, width, 400);
            var drawn = $"At {width} points the rows are painted at {string.Join(", ", rows.Select(row => $"{row.Left:0.#}-{row.Right:0.#}"))}.";
            if (rows.Count != 4)
                throw new Exception($"Expected the heading, the line, the card and the button. {drawn}");
            if (rows[0].Left > 4 || (rows[0].Left + rows[0].Right) / 2 > width / 2 - 4)
                throw new Exception($"The heading is not at the leading edge. {drawn}");
            if (rows.Skip(1).Any(row => Math.Abs((row.Left + row.Right) / 2 - width / 2) > 4))
                throw new Exception($"A row under the heading is off the center ({width / 2:0.#}). {drawn}");
        }
    }),
    // Issue 260 (Duotopia, 951 points wide): beside "I was correct", Submit was drawn narrower
    // than its label and checkmark need, so the label wrapped a letter or two to a line, and its
    // checkmark trailed while its neighbour's led. The tree cannot show a squeezed button, so
    // the row is drawn in a real SwiftUI host. The squeeze was the bridge's (an empty frame
    // around every node, mended in 0.1.0-preview.67), so the row keeps the two widths by
    // itself: neither button is fixed-size, and both can wrap again at very large text.
    ("Quiz correction: Submit keeps its own width beside I was correct, and both checkmarks lead (issue 260)", () =>
    {
        foreach (var width in new[] { 402d, 951d })
        {
            var quizStyle = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), width);
            SwiftView SubmitRow(NativeQuizState state, string submitId, SwiftView? beside)
            {
                var items = new List<SwiftView>();
                QuizQuestionView.Add(items, state, "", false, false, quizStyle, QuizEnglish,
                    _ => { }, _ => { }, false, _ => { }, () => { }, _ => { }, () => { }, () => { },
                    () => { }, () => { }, _ => { }, (_, _) => { }, () => { }, () => { }, null, beside);
                return items.Single(item => Find(item, submitId) is not null);
            }
            double PaintedWidth(SwiftView view)
            {
                var rows = PaintedRows(view, width, 300);
                if (rows.Count != 1)
                    throw new Exception($"Expected one painted row, found {rows.Count}.");
                return rows[0].Right - rows[0].Left;
            }
            // Submit as it is before an answer, with its row to itself.
            using var alone = SubmitRow(QuizCorrection() with
            {
                Phase = NativePhase.Ready, RequiresCorrection = false, CanSubmit = true,
                AnswerWasCorrect = null, SelectedAnswer = null, CorrectAnswerAfterGrading = null
            }, "native.quiz.submit", null);
            using var wasCorrect = QuizFeedbackView.Override(quizStyle, QuizEnglish, () => { });
            using var pair = SubmitRow(QuizCorrection(), "native.quiz.correction",
                QuizFeedbackView.Override(quizStyle, QuizEnglish, () => { }));
            Assert(Find(pair, "native.quiz.override") is { Kind: "button" });
            foreach (var id in new[] { "native.quiz.correction", "native.quiz.override" })
                if (Find(pair, id)!.FixedHorizontalSize)
                    throw new Exception($"{id} is fixed-size, so it cannot wrap at very large text; the row keeps its width without that.");
            var apart = PaintedWidth(alone) + SourceUiLayout.ItemGap + PaintedWidth(wasCorrect);
            var together = PaintedWidth(pair);
            if (Math.Abs(together - apart) > 2)
                throw new Exception($"At {width} points Submit and I was correct are painted {together:0.#} points wide together; each at its own width, with the gap, they take {apart:0.#}.");
            foreach (var (view, id) in new[] { (alone, "native.quiz.submit"),
                         (pair, "native.quiz.correction"), (pair, "native.quiz.override") })
            {
                var label = Find(view, id)!.Children[0];
                if (label.Children.Count != 2 || label.Children[0].Kind != "image" || label.Children[1].Kind != "text")
                    throw new Exception($"{id}: the checkmark does not lead the title ({string.Join(", ", label.Children.Select(child => child.Kind))}).");
            }
        }
    }),
    // Issue 279: the correction row at the app's largest text size, at a phone's widths, in
    // English and in Korean (the app's own strings). Each button is first drawn with room for
    // everything, which gives the width and height it needs. Where the two and the gap fit the
    // width, they are painted in one row at those widths; where they do not, "I was correct" is
    // painted under Submit, each as wide and as high as it is by itself, so neither label wraps.
    // (Squeezed into one row at 330 points, the row was one block of paint with wrapped labels.)
    // The quiz page keeps 16 points each side of its content (QuizPage), so on a phone the row is
    // offered the screen's width less 32: the last two drawings are that row on a 375-point and
    // on a 402-point phone, with the style the page builds for that screen.
    // Issue 335: under a reply the two links shared the row in halves, each title centred in
    // its half, and "Report this response" wrapped to two lines on every phone in English
    // (the bubble at a 402-point screen was 122 points high with both links and 112 with Copy
    // alone). Each link is now as wide as its glyph and title, at the leading edge, 12 apart,
    // and the report link goes under Copy where the two do not fit one row. Drawn through
    // SamView.Stream, so the row has the width a reply's bubble gives it: the screen less the
    // stream's 16 points and the bubble's 12 on each side. A bubble paints its whole card, so
    // its painted height is the reply's height; three bubbles are compared, with both links,
    // with Copy alone (reporting unavailable) and with no row (a reply not yet settled).
    ("Sam reply: Copy and Report this response keep one line each under a reply, side by side where they fit and stacked where they do not, in English and Korean (issue 335)", () =>
    {
        const double gap = 12, inset = 2 * (16 + 12), partSpacing = 4;
        var wrong = new List<string>();
        var (sideBySide, stacked) = (0, 0);
        // Issue 401: flatly and vapor too, at the largest text size, in their own font (Lato).
        // Not sketchy: there a link is 47.5 points high by itself, two of them one under the
        // other come out a whole point over the sum this case judges by (198 against 197), and
        // half a point is all it allows, so it cannot tell stacked links from a wrapped title.
        // The issue 392 case below judges the row by its lines of ink, which does not depend
        // on that sum: sketchy belongs there (issue 471).
        var inThemes = new List<(string Look, bool OneRow, bool TwoRows, double High)>();
        foreach (var theme in new[] { AppearanceSelection.Default.ThemeId, "brite", "flatly", "vapor" })
        foreach (var language in new[] { "en", "ko" })
        foreach (var scale in new[] { AppearanceSelection.DefaultFontScale, AppearanceSelection.MaxFontScale })
        foreach (var screen in new[] { 402d, 375d, 330d })
        {
            if (theme is "flatly" or "vapor" && scale != AppearanceSelection.MaxFontScale)
                continue;
            var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
            string Words(string key) => SentenceStudio.LocalizationManager.Instance.GetString(key, culture);
            var (copyTitle, reportTitle) = (Words("Coach_Copy"), Words("Coach_ReportResponse"));
            if (copyTitle == "Coach_Copy" || reportTitle == "Coach_ReportResponse"
                || (language == "ko") != reportTitle.Any(letter => letter >= '가'))
                throw new Exception($"The app's {language} strings were not read: the links are \"{copyTitle}\" and \"{reportTitle}\".");
            var look = new SourceUiStyle(SourceUiAppearance.FromSelection(
                new AppearanceSelection(theme, AppearanceSelection.Default.Mode, scale)), screen);
            double Bubble(bool settled, bool reporting)
            {
                using var stream = SamView.Stream(look, new NativeSamState(PersonaCulture: language,
                    Entries: [SamReply(settled)], ReportingAvailable: reporting), Words, NoSamActions());
                if ((Find(stream, "native.sam.copy.0") is not null) != settled
                    || (Find(stream, "native.sam.report.0") is not null) != (settled && reporting))
                    throw new Exception($"The reply's links are not the ones asked for (settled {settled}, reporting {reporting}).");
                return PaintedHeight(stream, screen, 800);
            }
            var (both, copyAlone, noRow) = (Bubble(true, true), Bubble(true, false), Bubble(false, false));
            // One link's own height, with room: what it adds to a card under a line of text.
            // (Until issue 394 the two differed at the largest text: Copy's glyph was the taller.)
            double InCard(params SwiftView[] parts)
            {
                var stack = Views.VStack(parts).WithFlexibleWidth();
                stack.Spacing = 0;
                using var card = look.Card(stack, radius: 12);
                return PaintedHeight(card, 1200, 400);
            }
            double LinkHeight(string title, string symbol) =>
                InCard(look.Text(Views.Text("A reply."), SourceTextRole.Body1),
                    look.TextLinkButton(title, symbol, () => { }, "link"))
                - InCard(look.Text(Views.Text("A reply."), SourceTextRole.Body1));
            var (copyLink, reportLink) = (LinkHeight(copyTitle, "doc.on.doc"), LinkHeight(reportTitle, "flag"));
            var inOneRow = noRow + partSpacing + Math.Max(copyLink, reportLink);
            var inTwoRows = noRow + partSpacing + copyLink + gap + reportLink;
            var at = $"{theme}, {language}, text size {scale:0.##}, {screen} points";
            var drawn = $"the bubble is {both:0.#} high with both links, {copyAlone:0.#} with Copy alone, {noRow:0.#} with no row; the links are {copyLink:0.#} and {reportLink:0.#} high, so one row is {inOneRow:0.#} and two are {inTwoRows:0.#}";
            if (copyLink < 20 || reportLink < 20 || Math.Abs(copyAlone - (noRow + partSpacing + copyLink)) > 0.5)
                throw new Exception($"{at}: the links' own heights do not account for the row of Copy alone, so the row cannot be judged ({drawn}).");
            // Heights come out in whole points; a title on one more line adds ten or more,
            // except that three lines side by side come within a point of two rows.
            var oneRow = Math.Abs(both - inOneRow) <= 0.5;
            var twoRows = Math.Abs(both - inTwoRows) <= 0.5;
            if (Environment.GetEnvironmentVariable("ISSUE_335_DRAWN") is not null)
                Console.WriteLine($"{at}: {(oneRow ? "one row" : twoRows ? "two rows" : "a title wraps")}; {drawn}");
            inThemes.Add(($"{theme} at text size {scale:0.##}", oneRow, twoRows, both));
            if (!oneRow && !twoRows)
            {
                wrong.Add($"{at}: a title wraps ({drawn})");
                continue;
            }
            sideBySide += oneRow ? 1 : 0;
            stacked += twoRows ? 1 : 0;
            if (theme != AppearanceSelection.Default.ThemeId)
                continue;
            // Outside the themes that draw a border around a link, each link is as wide as its
            // glyph and title: what the link paints by itself with room.
            double Own(string title, string symbol)
            {
                using var alone = look.TextLinkButton(title, symbol, () => { }, "link");
                var rows = PaintedRows(alone, 1200, 400);
                return rows.Max(row => row.Right) - rows.Min(row => row.Left);
            }
            var needed = Own(copyTitle, "doc.on.doc") + gap + Own(reportTitle, "flag");
            var room = screen - inset;
            // Within two points of the room either is right: the paint is not the measure.
            if (needed <= room - 2 && !oneRow)
                wrong.Add($"{at}: the two need {needed:0.#} of {room:0.#} points and are not side by side ({drawn})");
            if (needed >= room + 2 && !twoRows)
                wrong.Add($"{at}: the two need {needed:0.#} of {room:0.#} points and are not stacked ({drawn})");
        }
        foreach (var look in inThemes.GroupBy(bubble => bubble.Look))
            Console.WriteLine($"     {look.Key}: {look.Count()} bubbles, the links in one row in {look.Count(bubble => bubble.OneRow)} and in two in {look.Count(bubble => bubble.TwoRows)}, a title wrapped in {look.Count(bubble => !bubble.OneRow && !bubble.TwoRows)}; the bubble is {look.Min(bubble => bubble.High):0.#} to {look.Max(bubble => bubble.High):0.#} points high.");
        if (wrong.Count > 0)
            throw new Exception(string.Join("; ", wrong) + ".");
        // Both arrangements must have been met, or the widths above no longer cover the fix.
        if (sideBySide == 0 || stacked == 0)
            throw new Exception($"{sideBySide} side by side and {stacked} stacked: both were to be drawn.");
    }),
    // Issue 394: a link's glyph was drawn at the title's font size in the large image scale,
    // and a tall glyph (doc.on.doc, Sam's Copy link) was then higher than the title's line:
    // at text size 1.5 that link was 50 points high and the flag link 44, so a row of the two
    // was 6 points higher than its text needs. A link is as high as its title's line and
    // padding, whatever its glyph: every glyph the app gives a link is drawn here, under a
    // line of text in a card, and the card's growth is the link's height.
    ("Link button: a link is as high with one glyph as with another, at text sizes 1 and 1.5, in the default theme, brite and sketchy (issue 394)", () =>
    {
        var glyphs = new[] { "flag", "doc.on.doc", "checkmark", "chevron.up", "chevron.down" };
        var wrong = new List<string>();
        foreach (var theme in new[] { AppearanceSelection.Default.ThemeId, "brite", "sketchy" })
        foreach (var scale in new[] { AppearanceSelection.DefaultFontScale, AppearanceSelection.MaxFontScale })
        foreach (var fills in new[] { true, false })
        {
            var look = new SourceUiStyle(SourceUiAppearance.FromSelection(
                new AppearanceSelection(theme, AppearanceSelection.Default.Mode, scale)), 402);
            double InCard(params SwiftView[] parts)
            {
                var stack = Views.VStack(parts).WithFlexibleWidth();
                stack.Spacing = 0;
                using var card = look.Card(stack, radius: 12);
                return PaintedHeight(card, 1200, 400);
            }
            var alone = InCard(look.Text(Views.Text("A reply."), SourceTextRole.Body1));
            var heights = glyphs.Select(glyph => InCard(
                look.Text(Views.Text("A reply."), SourceTextRole.Body1),
                look.TextLinkButton("Copy message", glyph, () => { }, "link", fills)) - alone).ToArray();
            var drawn = string.Join(", ", glyphs.Zip(heights, (glyph, height) => $"{glyph} {height:0.#}"));
            var at = $"{theme}, text size {scale:0.##}, {(fills ? "filling its row" : "at its own width")}";
            if (Environment.GetEnvironmentVariable("ISSUE_394_DRAWN") is not null)
                Console.WriteLine($"{at}: {drawn}");
            if (heights.Min() < SourceUiLayout.MinimumTouchHeight - 0.5)
                wrong.Add($"{at}: a link is lower than the touch height ({drawn})");
            else if (heights.Max() - heights.Min() > 0.5)
                wrong.Add($"{at}: the links are not one height ({drawn})");
        }
        if (wrong.Count > 0)
            throw new Exception(string.Join("; ", wrong) + ".");
    }),
    // Issue 392: where the row's two parts are painted, which the heights above cannot say.
    // After a report the caption "Reported for review" takes the report link's place beside
    // Copy, and that row had never been drawn. Both rows are drawn here through SamView.Stream,
    // at a phone's widths, in English and Korean, at text sizes 1 and 1.5, and the bubble's ink
    // is read (InkRows): where Copy and the second part fit one row they are one line of ink
    // from the reply's leading edge, each at its own width, 12 apart; where they do not, the
    // second part is a line of its own under Copy and both start at the leading edge. A row
    // that stacks (the bridge's FittingStackLayout) offers each child the whole width and
    // centres it. Drawn, a link takes that width and keeps its glyph and title at its leading
    // edge; the caption is only as wide as its words unless it is given a leading flexible
    // width, which SamView.MessageActions gives it. Without that it is painted in the middle
    // of the bubble (in English at text size 1.5 on a 402-point screen, from 118 to 286
    // instead of from 29 to 197), and this case fails.
    ("Sam reply: Reported for review, like Report this response, is beside Copy where the two fit and under it where they do not, both at the leading edge, in English and Korean (issue 392)", () =>
    {
        // A glyph's ink starts up to 4 points inside its own box at the largest text (the flag's
        // does), and a part that is centred is tens of points off: 6 points tells them apart.
        const double gap = 12, lead = 16 + 12, slack = 6;
        var wrong = new List<string>();
        var arrangements = new Dictionary<(bool Reported, bool Stacked), int>();
        foreach (var reported in new[] { true, false })
        foreach (var language in new[] { "en", "ko" })
        foreach (var scale in new[] { AppearanceSelection.DefaultFontScale, AppearanceSelection.MaxFontScale })
        foreach (var screen in new[] { 402d, 375d, 330d })
        {
            var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
            string Words(string key) => SentenceStudio.LocalizationManager.Instance.GetString(key, culture);
            var (copyTitle, secondTitle) = (Words("Coach_Copy"), Words(reported ? "Coach_ReportDone" : "Coach_ReportResponse"));
            if (copyTitle == "Coach_Copy" || secondTitle is "Coach_ReportDone" or "Coach_ReportResponse"
                || (language == "ko") != secondTitle.Any(letter => letter >= '가'))
                throw new Exception($"The app's {language} strings were not read: the row holds \"{copyTitle}\" and \"{secondTitle}\".");
            var look = new SourceUiStyle(SourceUiAppearance.FromSelection(
                new AppearanceSelection(AppearanceSelection.Default.ThemeId, AppearanceSelection.Default.Mode, scale)), screen);
            // What each part paints by itself with room: its own width, on one line.
            double Own(SwiftView part)
            {
                using var alone = part;
                var rows = PaintedRows(alone, 1200, 400);
                if (rows.Count != 1)
                    throw new Exception($"\"{copyTitle}\" or \"{secondTitle}\" alone, with room, is not one line of paint but {rows.Count}.");
                return rows[0].Right - rows[0].Left;
            }
            var copyWidth = Own(look.TextLinkButton(copyTitle, "doc.on.doc", () => { }, "link", fillsWidth: false));
            var secondWidth = Own(reported
                ? look.Text(Views.Text(secondTitle), SourceTextRole.Caption1, SourceTextTone.Secondary)
                : look.TextLinkButton(secondTitle, "flag", () => { }, "link", fillsWidth: false));
            List<(double Left, double Right)> ink;
            using (var stream = SamView.Stream(look, new NativeSamState(PersonaCulture: language,
                       Entries: [SamReply()], ReportingAvailable: true,
                       Reported: reported ? System.Collections.Immutable.ImmutableHashSet.Create("m-1") : null),
                       Words, NoSamActions()))
            {
                if (Find(stream, "native.sam.copy.0") is null
                    || (Find(stream, "native.sam.reported.0") is not null) != reported
                    || (Find(stream, "native.sam.report.0") is not null) == reported)
                    throw new Exception($"The reply's row is not the one asked for (reported {reported}).");
                ink = InkRows(stream, screen, 800);
            }
            var at = $"{(reported ? "reported" : "not reported")}, {language}, text size {scale:0.##}, {screen} points";
            var drawn = $"\"{copyTitle}\" is {copyWidth:0.#} wide and \"{secondTitle}\" {secondWidth:0.#}; the bubble's lines of ink are at {string.Join(", ", ink.Select(row => $"{row.Left:0.#}-{row.Right:0.#}"))}";
            if (Environment.GetEnvironmentVariable("ISSUE_392_DRAWN") is not null)
                Console.WriteLine($"     {at}: {drawn}");
            // The first two lines are who spoke and the reply, both at the leading edge.
            if (ink.Count < 3 || ink.Take(2).Any(row => Math.Abs(row.Left - lead) > slack))
                throw new Exception($"{at}: the bubble's first two lines are not at the leading edge ({lead}), so its row cannot be judged ({drawn}).");
            var row = ink.Skip(2).ToList();
            var (needed, room) = (copyWidth + gap + secondWidth, screen - 2 * lead);
            bool Is((double Left, double Right) line, double width) =>
                Math.Abs(line.Left - lead) <= slack && Math.Abs(line.Right - line.Left - width) <= slack;
            var oneRow = row.Count == 1 && Is(row[0], needed);
            var twoRows = row.Count == 2 && Is(row[0], copyWidth) && Is(row[1], secondWidth);
            if (!oneRow && !twoRows)
            {
                wrong.Add($"{at}: the row is neither the two side by side from the leading edge ({lead}), {needed:0.#} wide, nor one under the other, each from the leading edge at its own width ({drawn})");
                continue;
            }
            arrangements[(reported, twoRows)] = arrangements.GetValueOrDefault((reported, twoRows)) + 1;
            // Within two points of the room either is right: the paint is not the measure.
            if (needed <= room - 2 && !oneRow)
                wrong.Add($"{at}: the two need {needed:0.#} of {room:0.#} points and are not side by side ({drawn})");
            if (needed >= room + 2 && !twoRows)
                wrong.Add($"{at}: the two need {needed:0.#} of {room:0.#} points and are not stacked ({drawn})");
        }
        if (wrong.Count > 0)
            throw new Exception(string.Join("; ", wrong) + ".");
        // Both rows must have been met in both arrangements, or the widths no longer cover them.
        foreach (var reported in new[] { true, false })
        foreach (var stacked in new[] { true, false })
            if (arrangements.GetValueOrDefault((reported, stacked)) == 0)
                throw new Exception($"The row {(reported ? "after a report" : "before a report")} was never drawn {(stacked ? "stacked" : "side by side")}.");
    }),
    // Issue 472: how wide a link under a reply is to a tap where the row has stacked, which the
    // ink above cannot say (a link's ink is its glyph and title wherever its bounds end). The
    // column offers each link the whole width (the bridge's FittingStackLayout). Read in the
    // bridge's source at 0.1.0-preview.76, what takes that width is the frame the link's
    // button node is given (SourceUiStyle.TextLinkButton: button.WithFlexibleWidth(), or in
    // brite and sketchy the row around the button), which is drawn around the Button, and the
    // Button takes a tap on its label's bounds (buttonLabel: contentShape(Rectangle()) on the
    // label). So this case paints those two boxes and reads them: each link's label is given
    // one background colour and its button node another, in the reply SamView.Stream builds.
    // The label's box is the link's own width (what it is alone, with room) at the leading
    // edge, never the bubble's width, and at least the touch height high; in the default
    // theme the button node's box is the whole row, which is why the link is at the leading
    // edge and not in the middle. It is paint, not a touch: this program has no way to tap.
    ("Sam reply: where Copy and the report link stack, each link's own box (what takes a tap) is as wide as its glyph and title at the leading edge, not as wide as the bubble, in English and Korean (issue 472)", () =>
    {
        const double gap = 12;
        var wrong = new List<string>();
        var (stackedDrawn, sideBySideDrawn, narrowerThanRoom) = (0, 0, 0);
        foreach (var theme in new[] { AppearanceSelection.Default.ThemeId, "brite", "sketchy" })
        foreach (var language in new[] { "en", "ko" })
        foreach (var scale in new[] { AppearanceSelection.DefaultFontScale, AppearanceSelection.MaxFontScale })
        foreach (var screen in new[] { 402d, 375d, 330d })
        {
            var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
            string Words(string key) => SentenceStudio.LocalizationManager.Instance.GetString(key, culture);
            var (copyTitle, reportTitle) = (Words("Coach_Copy"), Words("Coach_ReportResponse"));
            if (copyTitle == "Coach_Copy" || reportTitle == "Coach_ReportResponse"
                || (language == "ko") != reportTitle.Any(letter => letter >= '가'))
                throw new Exception($"The app's {language} strings were not read: the links are \"{copyTitle}\" and \"{reportTitle}\".");
            var look = new SourceUiStyle(SourceUiAppearance.FromSelection(
                new AppearanceSelection(theme, AppearanceSelection.Default.Mode, scale)), screen);
            // The box of every pixel that is mostly one colour (a background shows through
            // around the glyph and the letters drawn over it), in points.
            (double Left, double Right, double Top, double Bottom)? Box(
                (byte R, byte G, byte B, byte A)[][] pixels, double width, Func<(byte R, byte G, byte B, byte A), bool> isColour)
            {
                var perPoint = pixels[0].Length / width;
                (int Left, int Right, int Top, int Bottom)? box = null;
                for (var y = 0; y < pixels.Length; y++)
                for (var x = 0; x < pixels[y].Length; x++)
                    if (isColour(pixels[y][x]))
                        box = box is { } b
                            ? (Math.Min(b.Left, x), Math.Max(b.Right, x), Math.Min(b.Top, y), Math.Max(b.Bottom, y))
                            : (x, x, y, y);
                return box is { } found
                    ? (found.Left / perPoint, (found.Right + 1) / perPoint, found.Top / perPoint, (found.Bottom + 1) / perPoint)
                    : null;
            }
            static bool Red((byte R, byte G, byte B, byte A) p) => p.A == 255 && p.R > 200 && p.G < 60 && p.B < 60;
            static bool Blue((byte R, byte G, byte B, byte A) p) => p.A == 255 && p.B > 200 && p.R < 60 && p.G < 60;
            static bool Green((byte R, byte G, byte B, byte A) p) => p.A == 255 && p.G > 200 && p.R < 60 && p.B < 60;
            // A link's label is its button's only child (SourceUiStyle.TextLinkButton).
            SwiftView Label(SwiftView link, string id)
            {
                var button = Find(link, id) ?? throw new Exception($"The link {id} is not in what was built.");
                if (button.Kind != "button" || button.Children.Count != 1)
                    throw new Exception($"The link {id} is no longer a button around one label: paint its label where it is now.");
                return button.Children[0];
            }
            // The link's own width: its label's box when it is drawn by itself, with room.
            double Own(string title, string symbol)
            {
                using var alone = look.TextLinkButton(title, symbol, () => { }, "link", fillsWidth: false);
                Label(alone, "link").WithBackgroundColor("#FF0000");
                var box = Box(Issue420BadgeCases.Colors(alone, 1200, 400, dark: false), 1200, Red)
                    ?? throw new Exception($"\"{title}\" alone was not painted.");
                return box.Right - box.Left;
            }
            var (copyOwn, reportOwn) = (Own(copyTitle, "doc.on.doc"), Own(reportTitle, "flag"));
            (double Left, double Right, double Top, double Bottom) copy, report;
            (double Left, double Right, double Top, double Bottom)? copyFrame;
            using (var stream = SamView.Stream(look, new NativeSamState(PersonaCulture: language,
                       Entries: [SamReply()], ReportingAvailable: true), Words, NoSamActions()))
            {
                Label(stream, "native.sam.copy.0").WithBackgroundColor("#FF0000");
                Label(stream, "native.sam.report.0").WithBackgroundColor("#0000FF");
                // The button node's own box: behind its label, so the red covers part of it.
                Find(stream, "native.sam.copy.0")!.WithBackgroundColor("#00FF00");
                var pixels = Issue420BadgeCases.Colors(stream, screen, 800, dark: false);
                copy = Box(pixels, screen, Red) ?? throw new Exception("Copy's label was not painted.");
                report = Box(pixels, screen, Blue) ?? throw new Exception("The report link's label was not painted.");
                copyFrame = Box(pixels, screen, Green);
            }
            var at = $"{theme}, {language}, text size {scale:0.##}, {screen} points";
            var drawn = $"\"{copyTitle}\" is {copyOwn:0.#} wide alone and its box is {copy.Left:0.#}-{copy.Right:0.#} by {copy.Top:0.#}-{copy.Bottom:0.#}; \"{reportTitle}\" is {reportOwn:0.#} wide alone and its box is {report.Left:0.#}-{report.Right:0.#} by {report.Top:0.#}-{report.Bottom:0.#}; Copy's button node is painted {(copyFrame is { } f ? $"{f.Left:0.#}-{f.Right:0.#}" : "nowhere outside its label")}";
            if (Environment.GetEnvironmentVariable("ISSUE_472_DRAWN") is not null)
                Console.WriteLine($"     {at}: {drawn}");
            var stacked = report.Top >= copy.Bottom - 0.5;
            var sideBySide = report.Left >= copy.Right - 0.5 && Math.Abs(report.Top - copy.Top) <= 1;
            if (stacked == sideBySide)
            {
                wrong.Add($"{at}: the two links are neither side by side nor one under the other ({drawn})");
                continue;
            }
            stackedDrawn += stacked ? 1 : 0;
            sideBySideDrawn += sideBySide ? 1 : 0;
            // Either way a link's box is its own width, to a point, and the touch height high.
            if (Math.Abs(copy.Right - copy.Left - copyOwn) > 1 || Math.Abs(report.Right - report.Left - reportOwn) > 1)
                wrong.Add($"{at}: a link's box is not as wide as the link is alone ({drawn})");
            if (copy.Bottom - copy.Top < SourceUiLayout.MinimumTouchHeight - 0.5
                || report.Bottom - report.Top < SourceUiLayout.MinimumTouchHeight - 0.5)
                wrong.Add($"{at}: a link's box is lower than the touch height ({drawn})");
            // Side by side the two are 12 apart; where a theme draws a border around a link
            // (sketchy's is 2 points, outside the label), the labels' boxes are that much more.
            var apart = report.Left - copy.Right - gap;
            if (sideBySide && (apart < -1 || apart > (theme == AppearanceSelection.Default.ThemeId ? 1 : 5)))
                wrong.Add($"{at}: side by side, the two boxes are not {gap} apart ({drawn})");
            if (!stacked)
                continue;
            // Stacked, both start at one leading edge.
            if (Math.Abs(report.Left - copy.Left) > 1)
                wrong.Add($"{at}: stacked, the two boxes do not start at one leading edge ({drawn})");
            // What takes the column's width, in the themes that draw no border around a link, is
            // the button node's frame: it reaches past the label's box by all the room there is.
            if (theme == AppearanceSelection.Default.ThemeId)
            {
                // The label's red covers the frame's green from the leading edge, so the green
                // that shows starts where the label ends and runs to the frame's trailing edge.
                if (copyFrame is not { } frame || Math.Abs(frame.Left - copy.Right) > 1
                    || frame.Right < report.Right - 1)
                    wrong.Add($"{at}: stacked, Copy's button node is not a frame that runs on from its label at least as far as the wider link ({drawn})");
                else if (frame.Right - copy.Right > 40)
                    narrowerThanRoom++;
            }
        }
        if (wrong.Count > 0)
            throw new Exception(string.Join("; ", wrong) + ".");
        Console.WriteLine($"     {stackedDrawn} rows stacked and {sideBySideDrawn} side by side; in {narrowerThanRoom} stacked rows of the default theme Copy's box ends 40 points or more before its frame does.");
        // Both arrangements must have been met, and a stacked link with room beside it.
        if (stackedDrawn == 0 || sideBySideDrawn == 0 || narrowerThanRoom == 0)
            throw new Exception($"{stackedDrawn} stacked, {sideBySideDrawn} side by side, {narrowerThanRoom} stacked with room beside Copy: each was to be drawn.");
    }),
    ("Quiz correction: at the largest text size Submit and I was correct stack on a phone when they do not fit one row, in English and Korean (issue 279)", () =>
    {
        const double room = 1200;
        var wrong = new List<string>();
        var (stacked, sideBySide) = (0, 0);
        // Issue 401: flatly, vapor and sketchy too, at the largest text size, in their own fonts.
        var inThemes = new List<(string Look, double Submit, double Beside, bool Stacked)>();
        foreach (var language in new[] { "en", "ko" })
        foreach (var (theme, scale) in RowLooks())
        foreach (var (page, width) in new[] { (330d, 330d), (402d, 402d), (951d, 951d), (375d, 343d), (402d, 370d) })
        {
            var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
            string Words(string key) => SentenceStudio.LocalizationManager.Instance.GetString(key, culture);
            var title = Words(NativeText.QuizOverride);
            if (title == NativeText.QuizOverride || (language == "ko") != title.Any(letter => letter >= '가'))
                throw new Exception($"The app's {language} strings were not read: the button beside Submit is \"{title}\".");
            var look = new SourceUiStyle(SourceUiAppearance.FromSelection(
                RowSelection(theme, scale)), page);
            SwiftView SubmitRow(SwiftView? besideSubmit)
            {
                var items = new List<SwiftView>();
                QuizQuestionView.Add(items, QuizCorrection(), "", false, false, look, Words,
                    _ => { }, _ => { }, false, _ => { }, () => { }, _ => { }, () => { }, () => { },
                    () => { }, () => { }, _ => { }, (_, _) => { }, () => { }, () => { }, null, besideSubmit);
                return items.Single(item => Find(item, "native.quiz.correction") is not null);
            }
            double OwnWidth(SwiftView view)
            {
                var blocks = PaintedRows(view, room, 400);
                if (blocks.Count != 1)
                    throw new Exception($"A button drawn by itself with room is painted in {blocks.Count} blocks.");
                return blocks[0].Right - blocks[0].Left;
            }
            using var submitAlone = SubmitRow(null);
            using var submitAgain = SubmitRow(null);
            using var overrideAlone = QuizFeedbackView.Override(look, Words, () => { });
            using var overrideAgain = QuizFeedbackView.Override(look, Words, () => { });
            // A view is drawn once: the height comes from a second copy.
            var submit = (Width: OwnWidth(submitAlone), Height: PaintedHeight(submitAgain, room, 400));
            var beside = (Width: OwnWidth(overrideAlone), Height: PaintedHeight(overrideAgain, room, 400));
            var oneRow = submit.Width + SourceUiLayout.ItemGap + beside.Width;
            using var pair = SubmitRow(QuizFeedbackView.Override(look, Words, () => { }));
            using var pairAgain = SubmitRow(QuizFeedbackView.Override(look, Words, () => { }));
            var rows = PaintedRows(pair, width, 600);
            var high = PaintedHeight(pairAgain, width, 600);
            var at = $"{theme}, {language}, text size {scale:0.##}, {width} points{(page == width ? "" : $" on a {page}-point screen")}";
            inThemes.Add(($"{theme} at text size {scale:0.##}, {language}", submit.Width, beside.Width, oneRow > width));
            var drawn = $"painted {string.Join(" and ", rows.Select(row => $"{row.Right - row.Left:0.#} wide"))}, {high:0.#} high; Submit needs {submit.Width:0.#} by {submit.Height:0.#}, \"{title}\" {beside.Width:0.#} by {beside.Height:0.#}, one row {oneRow:0.#}";
            if (oneRow <= width)
            {
                sideBySide++;
                if (rows.Count != 1 || Math.Abs(rows[0].Right - rows[0].Left - oneRow) > 2
                    || high - Math.Max(submit.Height, beside.Height) > 2)
                    wrong.Add($"{at}: the two fit one row and are not in it ({drawn})");
                continue;
            }
            stacked++;
            if (submit.Width > width || beside.Width > width)
                throw new Exception($"{at}: a button does not fit the width by itself ({drawn}); this case does not cover that.");
            if (rows.Count != 2
                || Math.Abs(rows[0].Right - rows[0].Left - submit.Width) > 2
                || Math.Abs(rows[1].Right - rows[1].Left - beside.Width) > 2
                || Math.Abs(high - (submit.Height + SourceUiLayout.ItemGap + beside.Height)) > 2)
                wrong.Add($"{at}: the two do not fit one row and are not one under the other at their own sizes ({drawn})");
            else if (rows.Any(row => Math.Abs((row.Left + row.Right) / 2 - width / 2) > 2))
                wrong.Add($"{at}: a stacked button is off the center ({drawn})");
        }
        foreach (var look in inThemes.GroupBy(pair => pair.Look))
            Console.WriteLine($"     {look.Key}: Submit is {look.Min(pair => pair.Submit):0.#} to {look.Max(pair => pair.Submit):0.#} points wide by itself and the button beside it {look.Min(pair => pair.Beside):0.#} to {look.Max(pair => pair.Beside):0.#}; stacked at {look.Count(pair => pair.Stacked)} of {look.Count()} widths.");
        if (wrong.Count > 0)
            throw new Exception($"{wrong.Count} drawings are wrong: {string.Join("; ", wrong)}.");
        if (stacked == 0 || sideBySide == 0)
            throw new Exception($"The case must draw both: {stacked} drawings stacked and {sideBySide} side by side.");
    }),
    // Issue 365: the same row at the system's accessibility text sizes (the case above draws
    // the app's own largest size only). The style is told the size, as the scene tells it on
    // a phone (ApplicationScene.ViewportChanged), and the drawing is made at that size
    // (WithDynamicTypeSize: on this macOS host the bridge multiplies the text by Apple's Body
    // size over 17, which is what the app's fonts get on iOS). At these sizes a button can be
    // wider than the phone by itself. Submit's label has 48 points beside it at the ordinary
    // sizes (SourceUiStyle.QuizPrimaryButton): its width less that padding, drawn through a
    // style that is not told the size, is what the label itself needs. Held here: Submit's
    // label stays on one line wherever it fits the width with the 16 points an ordinary
    // button keeps on a phone, the two buttons are stacked at the heights each has by itself
    // at that width, and each is centered. Where a label does not fit even so it wraps, and
    // the drawing says so (ISSUE_365_DRAWN prints every drawing).
    ("Quiz correction: at the system's accessibility text sizes Submit keeps its label on one line on a phone wherever it fits with an ordinary button's padding, in English and Korean (issue 365)", () =>
    {
        const double room = 1600, ordinaryPadding = 16, ownPadding = 48;
        var wrong = new List<string>();
        var (savedByPadding, wrapsAnyway, stacked) = (0, 0, 0);
        foreach (var language in new[] { "en", "ko" })
        foreach (var scale in new[] { AppearanceSelection.DefaultFontScale, AppearanceSelection.MaxFontScale })
        foreach (var size in new[] { SwiftDynamicTypeSize.Accessibility1, SwiftDynamicTypeSize.Accessibility3, SwiftDynamicTypeSize.Accessibility5 })
        // The row's width: 330 and 402 points, and the row of a 375-point and of a 402-point
        // phone, which is the screen less the 16 points the quiz page keeps each side.
        foreach (var (page, width) in new[] { (330d, 330d), (402d, 402d), (375d, 343d), (402d, 370d) })
        {
            var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
            string Words(string key) => SentenceStudio.LocalizationManager.Instance.GetString(key, culture);
            var title = Words(NativeText.QuizOverride);
            if (title == NativeText.QuizOverride || (language == "ko") != title.Any(letter => letter >= '가'))
                throw new Exception($"The app's {language} strings were not read: the button beside Submit is \"{title}\".");
            SourceUiStyle Look(bool toldTheSize) => new(SourceUiAppearance.FromSelection(
                AppearanceSelection.Default.WithFontScale(scale)), page)
                { DynamicType = toldTheSize ? size : SwiftDynamicTypeSize.Large };
            SwiftView SubmitRow(SourceUiStyle look, SwiftView? besideSubmit)
            {
                var items = new List<SwiftView>();
                QuizQuestionView.Add(items, QuizCorrection(), "", false, false, look, Words,
                    _ => { }, _ => { }, false, _ => { }, () => { }, _ => { }, () => { }, () => { },
                    () => { }, () => { }, _ => { }, (_, _) => { }, () => { }, () => { }, null, besideSubmit);
                return items.Single(item => Find(item, "native.quiz.correction") is not null)
                    .WithDynamicTypeSize(size);
            }
            SwiftView Beside(SourceUiStyle look) =>
                QuizFeedbackView.Override(look, Words, () => { }).WithDynamicTypeSize(size);
            // A view is drawn once: each measure takes a copy of its own.
            double OwnWidth(Func<SwiftView> make)
            {
                using var view = make();
                var blocks = PaintedRows(view, room, 600);
                if (blocks.Count != 1)
                    throw new Exception($"A button drawn by itself with room is painted in {blocks.Count} blocks.");
                return blocks[0].Right - blocks[0].Left;
            }
            double Height(Func<SwiftView> make, double offered)
            {
                using var view = make();
                return PaintedHeight(view, offered, 1400);
            }
            var (plain, look) = (Look(false), Look(true));
            var submitLabel = OwnWidth(() => SubmitRow(plain, null)) - 2 * ownPadding;
            var submitOneLine = Height(() => SubmitRow(look, null), room);
            var submitHere = Height(() => SubmitRow(look, null), width);
            var besideOwn = OwnWidth(() => Beside(look));
            var besideOneLine = Height(() => Beside(look), room);
            var besideHere = Height(() => Beside(look), width);
            using var pair = SubmitRow(look, Beside(look));
            var rows = PaintedRows(pair, width, 1400);
            var high = Height(() => SubmitRow(look, Beside(look)), width);
            var at = $"{language}, text size {scale:0.##}, {size}, {width} points{(page == width ? "" : $" on a {page}-point screen")}";
            var drawn = $"painted {string.Join(" and ", rows.Select(row => $"{row.Right - row.Left:0.#} wide"))}, {high:0.#} high; Submit's label needs {submitLabel:0.#} and Submit is {submitHere:0.#} high here, {submitOneLine:0.#} on one line; \"{title}\" needs {besideOwn:0.#} and is {besideHere:0.#} high here, {besideOneLine:0.#} on one line";
            var submitFits = submitLabel + 2 * ordinaryPadding <= width;
            var submitWraps = submitHere - submitOneLine > 2;
            if (Environment.GetEnvironmentVariable("ISSUE_365_DRAWN") is not null)
                Console.WriteLine($"{at}: Submit {(submitWraps ? "wraps" : "on one line")}, \"{title}\" {(besideHere - besideOneLine > 2 ? "wraps" : "on one line")}; {drawn}");
            if (submitFits && submitWraps)
                wrong.Add($"{at}: Submit's label fits the width with {ordinaryPadding} points each side and is wrapped ({drawn})");
            if (submitFits && submitLabel + 2 * ownPadding > width)
                savedByPadding++;
            if (!submitFits)
                wrapsAnyway++;
            if (besideOwn <= width && besideHere - besideOneLine > 2)
                wrong.Add($"{at}: \"{title}\" fits the width and is wrapped ({drawn})");
            if (rows.Count == 1)
                continue;
            stacked++;
            if (rows.Count != 2 || Math.Abs(high - (submitHere + SourceUiLayout.ItemGap + besideHere)) > 2)
                wrong.Add($"{at}: the two are not one under the other at the heights each has by itself at this width ({drawn})");
            else if (rows.Any(row => Math.Abs((row.Left + row.Right) / 2 - width / 2) > 2))
                wrong.Add($"{at}: a stacked button is off the center ({drawn})");
        }
        if (wrong.Count > 0)
            throw new Exception($"{wrong.Count} drawings are wrong: {string.Join("; ", wrong)}.");
        // The widths and sizes above must meet what the case is for: a Submit that fits only
        // with the smaller padding, and the two stacked.
        if (savedByPadding == 0 || stacked == 0)
            throw new Exception($"The case must draw both: {savedByPadding} drawings where Submit fits only with the smaller padding and {stacked} stacked ({wrapsAnyway} where its label fits with neither).");
    }),
    // Issue 328 (Captain, 2026-11-27): one answer of four was a text line taller than the
    // others, and another began a space to the right. SwiftUI draws the white space a term
    // was stored with (a line break after it is an empty second line), where the web page
    // collapses it. The options are drawn in a real SwiftUI host: each is as tall as the
    // others, shows its words alone, and still answers with the term as it is stored, which
    // is what the turn is graded and saved by.
    ("Quiz choices: an answer stored with a line break or a space around it is drawn like the others (issue 328)", () =>
    {
        foreach (var width in new[] { 402d, 951d })
        {
            var quizStyle = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), width);
            var stored = new[] { "to die\n", " kitchen", "rainy season", "many\r\n" };
            var picked = new List<string>();
            var items = new List<SwiftView>();
            QuizQuestionView.Add(items,
                new NativeQuizState(NativePhase.Ready, NativeDestination.VocabularyQuiz,
                    Prompt: new NativeQuizPrompt("w-1", "맑아요", "Korean", null, null,
                        IsTargetLanguagePrompt: true, ShowWrittenPrompt: true, CanPlayPromptAudio: false,
                        ShowPhoto: false, TargetLanguageEngaged: true),
                    Choices: [.. stored.Select(term => new NativeQuizChoice(term))],
                    Mode: "MultipleChoice", CanSubmit: true, CurrentTurn: 1, TurnsInRound: 10, TurnId: "t-1"),
                "", false, false, quizStyle, QuizEnglish,
                _ => { }, _ => { }, false, picked.Add, () => { }, _ => { }, () => { }, () => { },
                () => { }, () => { }, _ => { }, (_, _) => { }, () => { }, () => { });
            try
            {
                var heights = new List<double>();
                var shown = new List<string>();
                for (var index = 0; index < stored.Length; index++)
                {
                    var id = $"{NativeAccess.QuizChoice}.{index}";
                    var option = items.Single(item => Find(item, id) is not null);
                    shown.Add(AllText(option));
                    // Before it is drawn: a view taken out of its host cannot act again.
                    Find(option, id)!.InvokeAction();
                    heights.Add(PaintedHeight(option, width, 300));
                }
                if (heights.Max() - heights.Min() > 1)
                    throw new Exception($"At {width} points the one-line options are {string.Join(", ", heights.Select(height => height.ToString("0.#")))} points high: they are not one height.");
                for (var index = 0; index < stored.Length; index++)
                    if (shown[index] != stored[index].Trim())
                        throw new Exception($"Option {index} shows {shown[index].Length} characters where its words are {stored[index].Trim().Length}: the white space it was stored with is drawn.");
                if (!picked.SequenceEqual(stored))
                    throw new Exception("An option did not answer with the term as it is stored, so the turn could not be graded or saved by it.");
            }
            finally
            {
                foreach (var item in items)
                    item.Dispose();
            }
        }
    }),
    // Issue 481: the dashboard's plan insight lists the plan's sample words in one text, joined
    // by a comma. Each is a stored term, so one stored with a line break after it broke the
    // line in the middle of the list. The insight is drawn in a real SwiftUI host with such
    // words and with the same words clean: it is as high either way and shows the same list,
    // a word that is only white space leaves no empty place in it, and a list of nothing but
    // such words is not shown at all.
    ("Plan insight: a word to review stored with a line break or a space around it is listed like the others (issue 481)", () =>
    {
        const string sampleWords = "native.plan.insight.sample-words";
        foreach (var language in new[] { "en", "ko" })
        foreach (var struggling in new[] { true, false })
        foreach (var width in new[] { 402d, 951d })
        {
            var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
            string Words(string key) => SentenceStudio.LocalizationManager.Instance.GetString(key, culture);
            var insightStyle = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), width);
            // The panel, expanded, as TodaysPlanView adds it to the dashboard.
            SwiftView Insight(params string[] stored)
            {
                var items = new List<SwiftView>();
                PlanInsightView.Add(items,
                    new NativeDashboardState(NativePhase.Ready, Narrative: new PlanNarrativeDto
                    {
                        Story = "Today is a review day.",
                        FocusAreas = [],
                        Resources = [],
                        VocabInsight = new VocabInsightDto
                        {
                            TotalDue = 12, ReviewCount = 9, NewCount = 3, AverageMastery = 0.4f,
                            StrugglingCategories = struggling
                                ? [new TagInsightDto { Tag = "weather", WordCount = 4, AverageAccuracy = 0.3f, TotalAttempts = 8 }]
                                : [],
                            SampleStrugglingWords = [.. stored],
                        },
                    }),
                    insightExpanded: true, () => { }, insightStyle, Words);
                return items.Single();
            }
            var at = $"({language}, {(struggling ? "words to review" : "words to discover")}, {width} points)";
            var clean = new[] { "죽다", "kitchen", "rainy season" };
            var asStored = new[] { "죽다\n", " kitchen", "   ", "rainy season\r\n" };
            string cleanText, storedText;
            using (var view = Insight(clean))
                cleanText = AllText(Find(view, sampleWords) ?? throw new Exception($"The insight has no list of sample words {at}."));
            using (var view = Insight(asStored))
                storedText = AllText(Find(view, sampleWords) ?? throw new Exception($"The insight has no list of sample words {at}."));
            var expected = string.Format(culture,
                Words(struggling ? "Dashboard_WordsToReview" : "Dashboard_WordsToDiscover"), string.Join(", ", clean));
            if (cleanText != expected)
                throw new Exception($"The list of clean words is not the app's sentence with the words in it {at}: {cleanText.Length} characters where {expected.Length} were expected.");
            if (storedText != cleanText)
                throw new Exception($"The list shows {storedText.Length} characters where its words and separators are {cleanText.Length} {at}: the white space the words were stored with is drawn.");
            double cleanHeight, storedHeight;
            using (var view = Insight(clean))
                cleanHeight = PaintedHeight(view, width, 900);
            using (var view = Insight(asStored))
                storedHeight = PaintedHeight(view, width, 900);
            if (Math.Abs(storedHeight - cleanHeight) > 1)
                throw new Exception($"The insight is {storedHeight:0.#} points high with words stored with white space and {cleanHeight:0.#} with the same words clean {at}.");
            using (var view = Insight("\n", "  "))
                if (Find(view, sampleWords) is not null)
                    throw new Exception($"The insight lists sample words when every one of them is only white space {at}.");
        }
    }),
    // Issue 328, the follow-up: the same words come back on the quiz's summary, one row each,
    // both terms as stored. Seen in the app on 2026-11-27: the rows of the words stored with
    // white space were 44 points high beside 22. The summary is drawn in a real SwiftUI host
    // with the terms as stored and again with the same terms stored clean: it is the same
    // height, and each row shows its words alone.
    ("Quiz summary: a word stored with a line break or a space around it is drawn like the others (issue 328)", () =>
    {
        foreach (var width in new[] { 402d, 951d })
        {
            var quizStyle = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), width);
            (string Target, string Native)[] stored =
                [("죽다\n", "to die\n"), (" 부엌", " kitchen"), ("장마", "rainy season"), ("많이\r\n", "many\r\n")];
            double Draw((string Target, string Native)[] words, bool checkText)
            {
                var items = new List<SwiftView>();
                using var footer = QuizSummaryView.Add(items,
                    new NativeQuizState(NativePhase.Summary, NativeDestination.VocabularyQuiz,
                        TotalTurns: words.Length, CorrectCount: words.Length, RoundsCompleted: 1,
                        Results: [.. words.Select((word, index) =>
                            new NativeQuizResult($"w-{index}", word.Target, word.Native, WasCorrect: true))]),
                    false, quizStyle, QuizEnglish, () => { }, () => { }, () => { });
                try
                {
                    var card = items.Single(item => Find(item, NativeAccess.QuizSummary) is not null);
                    var height = PaintedHeight(card, width, 600);
                    for (var index = 0; checkText && index < words.Length; index++)
                    {
                        var id = $"{NativeAccess.QuizSummaryResult}.{index}";
                        var word = AllText(Find(card, $"{id}.word") ?? throw new Exception($"No {id}.word in the summary."));
                        var meaning = AllText(Find(card, $"{id}.meaning") ?? throw new Exception($"No {id}.meaning in the summary."));
                        if (word != words[index].Target.Trim() || meaning != words[index].Native.Trim())
                            throw new Exception($"Row {index} shows {word.Length} and {meaning.Length} characters where its words are {words[index].Target.Trim().Length} and {words[index].Native.Trim().Length}: the white space they were stored with is drawn.");
                    }
                    return height;
                }
                finally
                {
                    foreach (var item in items)
                        item.Dispose();
                }
            }
            var clean = Draw([.. stored.Select(word => (word.Target.Trim(), word.Native.Trim()))], checkText: false);
            var asStored = Draw(stored, checkText: false);
            if (Math.Abs(asStored - clean) > 1)
                throw new Exception($"At {width} points the summary is {asStored:0.#} points high with the words as stored and {clean:0.#} with the same words stored clean.");
            Draw(stored, checkText: true);
        }
    }),
    // Issue 432: a round can end with no word left to ask. Continue then only finished the
    // quiz, and on the iPad it drew a page with no question. The summary of such a round says
    // there is nothing left (in words that claim no saved completion, before Done and when the
    // save failed) and offers fresh words or Done; any other summary keeps Continue. The nodes
    // are built through the real facade and read; the card is then painted in a host with the
    // notice and without it, in English and in Korean, and the notice must take height.
    ("Quiz summary: a round that left no word says so and offers fresh words or Done (issue 432)", () =>
    {
        static string NoticeEnglish(string key) =>
            key == NativeText.QuizNoWordsLeft ? "No words are left to practice in this quiz." : QuizEnglish(key);
        static string NoticeKorean(string key) =>
            key == NativeText.QuizNoWordsLeft ? "이 퀴즈에서 연습할 단어가 더 없어요." : QuizEnglish(key);
        foreach (var width in new[] { 402d, 951d })
        {
            var quizStyle = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), width);
            (bool Continue, bool Done, bool FreshWords, string? Message, double Height) Build(
                bool noWordsLeft, NativePhase phase = NativePhase.Summary, bool offerFreshWords = true,
                Func<string, string>? text = null)
            {
                var items = new List<SwiftView>();
                using var footer = QuizSummaryView.Add(items,
                    new NativeQuizState(phase, NativeDestination.QuizSummary,
                        TotalTurns: 2, CorrectCount: 2, RoundsCompleted: 1, WordsMastered: 2,
                        ErrorKey: phase == NativePhase.Error ? NativeText.SaveFailed : null,
                        Results: [new NativeQuizResult("w-0", "장마", "rainy season", WasCorrect: true, ReadyToRotateOut: true),
                            new NativeQuizResult("w-1", "부엌", "kitchen", WasCorrect: true, ReadyToRotateOut: true)])
                    { NoWordsLeft = noWordsLeft },
                    false, quizStyle, text ?? QuizEnglish, () => { }, () => { }, () => { },
                    offerFreshWords ? () => { } : null);
                try
                {
                    if (footer is null && phase == NativePhase.Summary)
                        throw new Exception("The summary has no footer.");
                    var card = items.Single(item => Find(item, NativeAccess.QuizSummary) is not null);
                    var message = Find(card, "native.quiz.summary.no-words-left");
                    return (footer is not null && Find(footer, "native.quiz.continue") is not null,
                        footer is not null && Find(footer, "native.quiz.done") is not null,
                        footer is not null && Find(footer, "native.quiz.fresh-words") is not null,
                        message is null ? null : AllText(message),
                        PaintedHeight(card, width, 600));
                }
                finally
                {
                    foreach (var item in items)
                        item.Dispose();
                }
            }
            var last = Build(noWordsLeft: true);
            if (last.Continue)
                throw new Exception($"At {width} points the summary of a round that left no word still offers Continue.");
            if (!last.Done)
                throw new Exception($"At {width} points the summary of a round that left no word has no Done.");
            if (!last.FreshWords)
                throw new Exception($"At {width} points the summary of a round that left no word does not offer fresh words.");
            if (last.Message != NativeText.QuizNoWordsLeft)
                throw new Exception($"At {width} points the summary of a round that left no word does not say so.");
            var failed = Build(noWordsLeft: true, phase: NativePhase.Error);
            if (failed.Message != NativeText.QuizNoWordsLeft)
                throw new Exception($"At {width} points the summary returned after a save that failed shows '{failed.Message}' where it must still say only that no word is left.");
            if (Build(noWordsLeft: true, offerFreshWords: false).FreshWords)
                throw new Exception($"At {width} points a summary given no fresh-words action shows the button.");
            var more = Build(noWordsLeft: false);
            if (!more.Continue || !more.Done || more.FreshWords || more.Message is not null)
                throw new Exception($"At {width} points a summary with words left shows Continue {more.Continue}, Done {more.Done}, fresh words {more.FreshWords}, the no-words message {more.Message is not null}.");
            foreach (var (language, text) in new (string, Func<string, string>)[] { ("English", NoticeEnglish), ("Korean", NoticeKorean) })
            {
                var with = Build(noWordsLeft: true, text: text).Height;
                var without = Build(noWordsLeft: false, text: text).Height;
                if (with < without + 10)
                    throw new Exception($"At {width} points the {language} notice is not painted: the card is {with:0.#} points high with it and {without:0.#} without.");
            }
        }
    }),
    // Issue 432, the second review: Get fresh words with no other word to ask opens the quiz
    // page with one line that says so, in the app's own English and Korean, drawn as a notice
    // (not under the error's id) and painted. The key is written out so that this builds
    // without the fix.
    ("Quiz page: fresh words with no other word to ask says so (issue 432)", () =>
    {
        const string key = "VocabQuiz_NoFreshWords";
        foreach (var language in new[] { "en", "ko" })
        foreach (var width in new[] { 402d, 951d })
        {
            var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
            string Words(string name) => SentenceStudio.LocalizationManager.Instance.GetString(name, culture);
            var where = $"At {width} points in {language}";
            var quizStyle = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), width);
            using var page = QuizView.Page(quizStyle,
                new NativeQuizState(NativePhase.Empty, NativeDestination.VocabularyQuiz, ErrorKey: key),
                new QuizViewInputs("", false, false, CanRetry: false, false, ""),
                Words,
                new QuizActions(_ => { }, _ => { }, _ => { }, () => { }, _ => { }, () => { }, () => { },
                    () => { }, () => { }, () => { }, () => { }, () => { }, () => { },
                    Retry: () => { }, () => { }, () => { }, _ => { }, (_, _) => { }, () => { },
                    () => { }, _ => { }, () => { }, () => { }, () => { }, _ => { }, _ => { }));
            var notice = Find(page, "native.quiz.no-fresh-words")
                ?? throw new Exception($"{where} the page does not draw the no-fresh-words notice.");
            var said = AllText(notice);
            if (said == key || string.IsNullOrWhiteSpace(said) || said != Words(key))
                throw new Exception($"{where} the notice reads '{said}'.");
            if (language == "ko" && said == SentenceStudio.LocalizationManager.Instance.GetString(
                    key, System.Globalization.CultureInfo.GetCultureInfo("en")))
                throw new Exception($"{where} the notice is not translated.");
            if (Find(page, "native.quiz.error") is not null)
                throw new Exception($"{where} the notice is drawn as an error.");
            if (Find(page, "native.quiz.retry") is not null)
                throw new Exception($"{where} the notice offers Retry.");
            // The page holds nothing else in this state, so what is painted is the notice.
            var height = PaintedHeight(page, width, 300);
            if (height < 10)
                throw new Exception($"{where} the notice is not painted: the page is {height:0.#} points high.");
        }
    }),
    // Issue 356: the screens outside the quiz draw a state the shared native code makes from the
    // stored word, and that state is now made without the white space a term was stored with.
    // These cases do not hand the views clean words: the words are written to a scratch SQLite
    // database as stored ("죽다\n", " to die\n", " 부엌"), read back through the real
    // NativeResourceStore (ReadStoredVocabulary below), and the real views are drawn from what
    // it returns, beside the same words stored clean.
    ("Vocabulary list: a word stored with a line break or a space around it shows its words alone (issue 356)", () =>
    {
        var (stored, clean) = (ReadStoredVocabulary(padded: true), ReadStoredVocabulary(padded: false));
        foreach (var width in new[] { 402d, 951d })
        {
            var look = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), width);
            void Draw(NativeVocabularyCatalog catalog)
            {
                var filters = new VocabularyFilterState("", _ => { });
                var state = new VocabularyBrowserList(false, false, null, catalog,
                    filters.Filter(catalog.Words, "added", true), filters, "added", true, false, null, false);
                using var page = VocabularyListView.Page(state, look, key => key, ListActions());
                if (catalog.Words.Count < 4)
                    throw new Exception($"The list has {catalog.Words.Count} words, not the ones this case stores.");
                foreach (var word in catalog.Words)
                {
                    var id = $"native.vocabulary.card.{word.Id}";
                    var card = Find(page, id) ?? throw new Exception($"No {id} in the list.");
                    var (target, native) = (AllText(Find(card, $"{id}.target")!), AllText(Find(card, $"{id}.native")!));
                    if (target != target.Trim() || native != native.Trim() || target.Contains('\n') || native.Contains('\n'))
                        throw new Exception($"The card {word.Id} shows {target.Length} and {native.Length} characters: the white space its terms were stored with is drawn.");
                    var same = clean.Catalog.Words.Single(item => item.Id == word.Id);
                    if (target != same.TargetTerm || native != same.NativeTerm)
                        throw new Exception($"The card {word.Id} does not show the same texts as the same word stored clean.");
                }
            }
            // The painted height is not compared here. A card inside the page cannot be hosted
            // by itself (the bridge hosts a root only: "Detach a SwiftUI node before hosting it
            // as a root"), and the whole list paints nothing but its canvas in this program's
            // host (its rows are lazy). Each card's two texts are the same as the clean word's,
            // so the card is built from the same texts either way.
            Draw(stored.Catalog);
            Draw(clean.Catalog);
        }
    }),
    // The list's card, drawn by itself for each word the store returned: as high with the word
    // stored with white space as with the same word stored clean. (The case above reads the
    // cards' texts inside the page; a card inside a page cannot be hosted, so each is built
    // again here as a root, by the same builder the page uses.)
    ("Vocabulary list: a card is as high for a word stored with white space as for the same word stored clean (issue 356)", () =>
    {
        var (stored, clean) = (ReadStoredVocabulary(padded: true), ReadStoredVocabulary(padded: false));
        foreach (var width in new[] { 402d, 951d })
        {
            var look = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), width);
            double Draw(NativeVocabularyEntry word)
            {
                using var card = VocabularyListView.Card(word, look, key => key, _ => { });
                return PaintedHeight(card, Math.Min(width, 402), 600);
            }
            if (stored.Catalog.Words.Count < 4)
                throw new Exception($"The list has {stored.Catalog.Words.Count} words, not the ones this case stores.");
            foreach (var word in stored.Catalog.Words)
            {
                var same = clean.Catalog.Words.Single(item => item.Id == word.Id);
                var (asStored, asClean) = (Draw(word), Draw(same));
                if (Math.Abs(asStored - asClean) > 1)
                    throw new Exception($"At {width} points the card {word.Id} is {asStored:0.#} points high with the word as stored and {asClean:0.#} with the same word stored clean.");
            }
        }
    }),
    // A resource's own page: each of its words is a Form row, the term and its meaning side by
    // side, and the sheet that adds a word lists what the search found, the term over its
    // meaning. Both come from the store (GetAsync, SearchVocabularyAsync) and are mapped to the
    // form's word as LearningResourcesCoordinator.AsFormWord does, field for field, nothing
    // trimmed here. Each row is as high and shows the same texts as with the word stored clean.
    ("Resource words: a word row and a found word are drawn for a word stored with white space as for a clean one (issue 356)", () =>
    {
        var (stored, clean) = (ReadStoredVocabulary(padded: true), ReadStoredVocabulary(padded: false));
        static LearningResourceWord FormWord(NativeResourceVocabularyRow word) =>
            new(word.Id, word.TargetTerm, word.NativeTerm, word.Tags, word.LexicalUnitType);
        if (stored.ResourceWords.Count != 6 || stored.Found.Count != 1 || clean.Found.Count != 1)
            throw new Exception($"The resource has {stored.ResourceWords.Count} words and the search found {stored.Found.Count} ({clean.Found.Count} stored clean), not the six and the one this case stores.");
        foreach (var width in new[] { 402d, 951d })
        {
            var look = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), width);
            (double Height, string Text) Row(NativeResourceVocabularyRow word)
            {
                // Busy: the row without its swipe action, which is the row's content itself.
                using var row = LearningResourceVocabularyView.EditVocabularyRow(
                    FormWord(word), isSmartResource: false, busy: true, _ => { }, look, key => key);
                return (PaintedHeight(row, width, 600), string.Join("|", EveryText(row)));
            }
            (double Height, string Text)[] FoundRows(IReadOnlyList<NativeResourceVocabularyRow> found)
            {
                var state = new LearningResourceViewState
                {
                    QuickAddResults = found.Select(FormWord).ToArray(), QuickAddResultsAvailable = true
                };
                return LearningResourceQuickAddView.SheetRows(state, "죽", busy: false, createExpanded: false,
                        string.Empty, _ => { }, _ => { }, () => { }, () => { }, look, key => key)
                    .Select(row =>
                    {
                        using (row)
                            return (PaintedHeight(row, width, 600), string.Join("|", EveryText(row)));
                    }).ToArray();
            }
            foreach (var word in stored.ResourceWords)
            {
                var (asStored, asClean) = (Row(word), Row(clean.ResourceWords.Single(item => item.Id == word.Id)));
                if (asStored.Text != asClean.Text)
                    throw new Exception($"The row of {word.Id} shows {asStored.Text.Length} characters where the same word stored clean shows {asClean.Text.Length}: the white space it was stored with is drawn.");
                if (Math.Abs(asStored.Height - asClean.Height) > 1)
                    throw new Exception($"At {width} points the row of {word.Id} is {asStored.Height:0.#} points high with the word as stored and {asClean.Height:0.#} with the same word stored clean.");
            }
            var (foundStored, foundClean) = (FoundRows(stored.Found), FoundRows(clean.Found));
            for (var index = 0; index < foundStored.Length; index++)
            {
                if (foundStored[index].Text != foundClean[index].Text)
                    throw new Exception($"Found word {index} shows {foundStored[index].Text.Length} characters where the same word stored clean shows {foundClean[index].Text.Length}: the white space it was stored with is drawn.");
                if (Math.Abs(foundStored[index].Height - foundClean[index].Height) > 1)
                    throw new Exception($"At {width} points found word {index} is {foundStored[index].Height:0.#} points high with the word as stored and {foundClean[index].Height:0.#} with the same word stored clean.");
            }
        }
    }),
    // The word page of a phrase: its own two terms in the form, and under them its parts, one
    // line each ("죽다 · to die"). The page is drawn in a host tall enough for all of it and is
    // as high as with the same phrase and parts stored clean; each part's line shows its words
    // alone and no text anywhere on the page keeps a line break.
    ("Word page: a phrase and its parts stored with a line break or a space around them are drawn without it (issue 356)", () =>
    {
        var (stored, clean) = (ReadStoredVocabulary(padded: true), ReadStoredVocabulary(padded: false));
        foreach (var width in new[] { 402d, 951d })
        {
            var look = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), width);
            double Draw(NativeVocabularyDetail detail, bool checkText)
            {
                using var page = VocabularyWordEditView.Page(
                    new VocabularyBrowserEdit(false, false, detail, detail.Draft, null, false, null),
                    look, key => key, WordActions());
                if (checkText && EveryText(page).FirstOrDefault(text => text.Contains('\n') || text.Contains('\r')) is { } broken)
                    throw new Exception($"A text of {broken.Length} characters on the word page keeps a line break it was stored with.");
                if (detail.Constituents.Count != 2)
                    throw new Exception($"The phrase has {detail.Constituents.Count} parts, not its two.");
                foreach (var part in detail.Constituents)
                {
                    var id = $"native.vocabulary.edit.constituent.{part.Id}";
                    var line = Find(page, id) ?? throw new Exception($"No {id} on the word page.");
                    var shown = AllText(line);
                    if (checkText && shown != $"{part.TargetTerm.Trim()} · {part.NativeTerm.Trim()}")
                        throw new Exception($"The part {part.Id} shows {shown.Length} characters where its words and the dot between them are {part.TargetTerm.Trim().Length + part.NativeTerm.Trim().Length + 3}: the white space they were stored with is drawn.");
                }
                return HeightOffCanvas(page, width, 3000);
            }
            if (stored.Phrase.Draft.TargetTerm != clean.Phrase.Draft.TargetTerm
                || stored.Phrase.Draft.NativeTerm != clean.Phrase.Draft.NativeTerm)
                throw new Exception("The edit form opens on the phrase's terms with the white space they were stored with.");
            var (asStored, asClean) = (Draw(stored.Phrase, checkText: true), Draw(clean.Phrase, checkText: false));
            if (Math.Abs(asStored - asClean) > 1)
                throw new Exception($"At {width} points the word page is {asStored:0.#} points high with the phrase and its parts as stored and {asClean:0.#} with the same stored clean.");
        }
    }),
    // The duplicate cleanup: two copies of one word, each stored with the line break. The page
    // is a grouped Form, so its height is everything that is not its canvas (HeightOffCanvas),
    // and it is the same as with the copies stored clean.
    ("Duplicate page: copies stored with a line break or a space around them are drawn like clean ones (issue 356)", () =>
    {
        var (stored, clean) = (ReadStoredVocabulary(padded: true), ReadStoredVocabulary(padded: false));
        foreach (var width in new[] { 402d, 951d })
        {
            var look = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), width);
            double Draw(NativeVocabularyDuplicateScan scan, bool checkText)
            {
                if (scan.Groups.Count != 1 || scan.Groups[0].Words.Count != 2)
                    throw new Exception($"The scan found {scan.Groups.Count} groups, not the one group of two copies this case stores.");
                var panel = new VocabularyDuplicatePanel(false, "Duplicates", "Found", null, null, null,
                    scan.Groups, scan.TotalGroupCount, scan.ExtraRecordCount, [],
                    SafeGroupCount: scan.SafeGroupCount, SafeCopyCount: scan.SafeCopyCount,
                    ReviewGroupCount: scan.ReviewGroupCount, BlockedGroupCount: scan.BlockedGroupCount);
                using var page = VocabularyDuplicatesView.Page(panel, look, key => key,
                    new VocabularyDuplicateActions(() => { }, () => { }, _ => { }, _ => { }));
                // A term drawn as stored begins or ends with white space. (A row's detail text
                // has line breaks of its own between its facts, so a line break inside a text
                // is not the sign.)
                if (checkText && EveryText(page).FirstOrDefault(text => text != text.Trim()) is { } padded)
                    throw new Exception($"A text of {padded.Length} characters on the duplicate page keeps the white space it was stored with.");
                return HeightOffCanvas(page, width, 900);
            }
            var (asStored, asClean) = (Draw(stored.Duplicates, checkText: true), Draw(clean.Duplicates, checkText: false));
            if (Math.Abs(asStored - asClean) > 1)
                throw new Exception($"At {width} points the duplicate page is {asStored:0.#} points high with the copies as stored and {asClean:0.#} with the same copies stored clean.");
        }
    }),
    // Issue 328, the follow-up: "Use in a sentence" shows the target word as its heading and
    // inside its instruction. A line break stored after the word would put an empty line under
    // the heading and break the instruction in the middle. The card is built through the real
    // facade and its texts read: the heading is the word alone and the instruction runs on to
    // its full stop. (Its height is not compared: the text editor in it takes all the height
    // a host gives, so the card is as tall as the host either way.)
    ("Quiz sentence: a word stored with a line break after it is shown as its words alone (issue 328)", () =>
    {
        static string SentenceEnglish(string key) =>
            key == "VocabQuiz_WriteOneSentence" ? "Write one or more sentences using {0}." : QuizEnglish(key);
        foreach (var width in new[] { 402d, 951d })
        {
            var quizStyle = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), width);
            const string term = "죽다\n";
            var items = new List<SwiftView>();
            QuizSentenceView.Add(items,
                new NativeQuizState(NativePhase.Ready, NativeDestination.VocabularyQuiz,
                    Sentence: new NativeQuizSentencePrompt("w-1", term, "Korean")),
                "", false, quizStyle, SentenceEnglish, _ => { }, () => { }, () => { }, () => { });
            try
            {
                var card = items.Single(item => Find(item, "native.quiz.sentence.screen") is not null);
                var heading = AllText(Find(card, "native.quiz.sentence.target-term")
                    ?? throw new Exception("No target term in the sentence card."));
                if (heading != term.Trim())
                    throw new Exception($"The heading shows {heading.Length} characters where the word is {term.Trim().Length}: the white space it was stored with is drawn.");
                if (!AllText(card).Contains($"using {term.Trim()}.", StringComparison.Ordinal))
                    throw new Exception("The instruction does not run on from the word to its full stop: the white space the word was stored with is drawn inside it.");
            }
            finally
            {
                foreach (var item in items)
                    item.Dispose();
            }
        }
    }),
    // Issue 359: when no sentence could be graded (no network, the grading service down) the
    // card's header had no button, so the only way off the card left the quiz. The card is built
    // through the real facade from a state whose one result is ungraded, in English and Korean
    // words, at phone and iPad widths: its header has Cancel, enabled, and no Continue, and the
    // grade button says Retry. A card with a graded sentence still has Continue and no Cancel.
    ("Quiz sentence: a card whose sentences could not be graded keeps Cancel in its header (issue 359)", () =>
    {
        foreach (var language in new[] { "en", "ko" })
        foreach (var width in new[] { 402d, 951d })
        {
            var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
            string Words(string key) => SentenceStudio.LocalizationManager.Instance.GetString(key, culture);
            if (Words("Common_Cancel") == "Common_Cancel")
                throw new Exception("The app's strings were not read.");
            var quizStyle = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), width);
            List<SwiftView> Card(bool gradeUnavailable)
            {
                var items = new List<SwiftView>();
                QuizSentenceView.Add(items,
                    new NativeQuizState(NativePhase.Ready, NativeDestination.VocabularyQuiz,
                        Sentence: new NativeQuizSentencePrompt("w-1", "죽다", "Korean"))
                    {
                        SentenceResults = [new SentenceStudio.Shared.Models.VocabQuizSentenceGrade(
                            "죽다 sentence", !gradeUnavailable, "", null, null, "", "", "", "",
                            GradeUnavailable: gradeUnavailable)],
                        SentenceSuccessCount = gradeUnavailable ? 0 : 1
                    },
                    "죽다 sentence", false, quizStyle, Words, _ => { }, () => { }, () => { }, () => { });
                return items;
            }
            var ungraded = Card(gradeUnavailable: true);
            var gradedCard = Card(gradeUnavailable: false);
            try
            {
                var card = ungraded.Single(item => Find(item, "native.quiz.sentence.screen") is not null);
                var cancel = Find(card, "native.quiz.sentence.cancel")
                    ?? throw new Exception($"At {width} points in {language} the ungraded card has no Cancel: the only way off it leaves the quiz.");
                if (!cancel.IsEnabled)
                    throw new Exception($"At {width} points in {language} the ungraded card's Cancel is disabled.");
                if (AllText(cancel) != Words("Common_Cancel"))
                    throw new Exception($"At {width} points in {language} the ungraded card's Cancel reads {AllText(cancel).Length} characters, not the app's Cancel.");
                if (Find(card, "native.quiz.sentence.continue") is not null || AllText(card).Contains(Words("VocabQuiz_ContinueQuiz"), StringComparison.Ordinal))
                    throw new Exception($"At {width} points in {language} the ungraded card offers Continue: an ungraded sentence must not move the quiz on.");
                var grade = Find(card, "native.quiz.sentence.grade") ?? throw new Exception("No grade button in the sentence card.");
                if (AllText(grade) != Words(NativeText.Retry))
                    throw new Exception($"At {width} points in {language} the ungraded card's grade button does not say Retry.");
                PaintedHeight(card, width, 700);
                var other = gradedCard.Single(item => Find(item, "native.quiz.sentence.screen") is not null);
                if (Find(other, "native.quiz.sentence.continue") is null || Find(other, "native.quiz.sentence.cancel") is not null)
                    throw new Exception($"At {width} points in {language} a card with a graded sentence does not show Continue alone.");
            }
            finally
            {
                foreach (var item in ungraded.Concat(gradedCard))
                    item.Dispose();
            }
        }
    }),
    // Review of issue 359: when the way back from an ungraded card cannot be saved, the
    // presenter's state is an error that holds both the card and its question (pinned by
    // UngradedSentence_CancelThatCannotBeSavedKeepsTheCardAndRetryGoesBack in Native.Tests).
    // The page drew the question from it, with no answer controls, the card gone. Built here
    // through the page's own dispatcher, QuizView.Page: the card, its result, the save error
    // and the card's Retry are there, and Retry is the page's retry action.
    ("Quiz page: a sentence card whose save failed stays, with its result and Retry (issue 359)", () =>
    {
        foreach (var language in new[] { "en", "ko" })
        foreach (var width in new[] { 402d, 951d })
        {
            var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
            string Words(string key) => SentenceStudio.LocalizationManager.Instance.GetString(key, culture);
            if (Words(NativeText.SaveFailed) == NativeText.SaveFailed)
                throw new Exception("The app's strings were not read.");
            var quizStyle = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), width);
            var retried = 0;
            using var page = QuizView.Page(quizStyle,
                new NativeQuizState(NativePhase.Error, NativeDestination.VocabularyQuiz,
                    Prompt: new NativeQuizPrompt("w-1", "죽다", "Korean", null, null,
                        IsTargetLanguagePrompt: true, ShowWrittenPrompt: true, CanPlayPromptAudio: false,
                        ShowPhoto: false, TargetLanguageEngaged: true),
                    Mode: "Sentence", ErrorKey: NativeText.SaveFailed, CurrentTurn: 1, TurnsInRound: 10,
                    Sentence: new NativeQuizSentencePrompt("w-1", "죽다", "Korean"), TurnId: "t-1")
                {
                    SentenceResults = [new SentenceStudio.Shared.Models.VocabQuizSentenceGrade(
                        "죽다 sentence", false, "", null, null, "", "", "", "", GradeUnavailable: true)]
                },
                new QuizViewInputs("", false, false, CanRetry: true, false, "죽다 sentence"),
                Words,
                new QuizActions(_ => { }, _ => { }, _ => { }, () => { }, _ => { }, () => { }, () => { },
                    () => { }, () => { }, () => { }, () => { }, () => { }, () => { },
                    Retry: () => retried++, () => { }, () => { }, _ => { }, (_, _) => { }, () => { },
                    () => { }, _ => { }, () => { }, () => { }, () => { }, _ => { }, _ => { }));
            var where = $"At {width} points in {language}";
            if (Find(page, "native.quiz.sentence.screen") is null)
                throw new Exception($"{where} the sentence card is gone after its save failed: the question is drawn in its place.");
            if (Find(page, "native.quiz.sentence.result.0") is null)
                throw new Exception($"{where} the card whose save failed lost its result.");
            if (Find(page, "native.quiz.sentence.input") is null || Find(page, "native.quiz.sentence.cancel") is null)
                throw new Exception($"{where} the card whose save failed lost its editor or its header button.");
            if (!AllText(page).Contains(Words(NativeText.SaveFailed), StringComparison.Ordinal))
                throw new Exception($"{where} the page does not say the save failed.");
            if (Find(page, "native.quiz.retry") is not null || Find(page, "native.quiz.footer") is not null)
                throw new Exception($"{where} the question's own Retry or footer is drawn with the sentence card.");
            var retry = Find(page, "native.quiz.sentence.retry")
                ?? throw new Exception($"{where} the card whose save failed has no Retry.");
            if (!retry.IsEnabled || AllText(retry) != Words(NativeText.Retry))
                throw new Exception($"{where} the card's Retry is disabled or does not read as the app's Retry.");
            retry.InvokeAction();
            if (retried != 1)
                throw new Exception($"{where} the card's Retry did not call the page's retry action.");
        }
    }),
    // Issue 260, the Captain's follow-up: the YouTube pages' badges, Retry and Select All New
    // keep one line beside a title that truncates. The rows are the pages' own (issue 345):
    // YouTubeImportView.ImportRow and YouTubeChannelView.VideoRow, called as the issue 277 case
    // below calls them, from a state made here, built for a 402-point page and drawn 330 points
    // wide (that page's Form row), in English at the default text size. Each row is drawn with a
    // short title and with one too long for it: a row whose title wrapped, or pushed what is
    // beside it onto another line, would be taller. Since issues 292 and 308 a row with Retry
    // has two lines on a page under 768 points (the badge or the switch beside the title, then
    // the date or the badge beside Retry), with a short title and a long one alike.
    // What this comparison cannot show is a badge that wraps by itself: the title's button fills
    // the width whatever its length, so the badge is offered the same share of the row either
    // way. The next case shows that one, against the same row drawn with room (issue 277).
    // ISSUE_345_DRAWN prints every row's measurements. Select All New is not fixed-size.
    ("YouTube rows: the badges, Retry and Select All New keep one line beside a long title (issue 260)", () =>
    {
        const double width = 330;
        const string longTitle = "A very long video title that cannot fit on one line of an iPhone, so it has to truncate somewhere on the way to its end";
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var phone = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), 402);
        var english = System.Globalization.CultureInfo.GetCultureInfo("en");
        string Words(string key) => SentenceStudio.LocalizationManager.Instance.GetString(key, english);
        if (Words("Import_Retry") == "Import_Retry")
            throw new Exception("The app's English strings were not read.");
        var created = new DateTime(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);
        // The rows take their coordinator only for what a tap does; nothing is tapped here.
        using var import = new YouTubeImportCoordinator(null!, null!,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<YouTubeImportCoordinator>.Instance);
        using var channel = new YouTubeChannelCoordinator(null!, null!,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<YouTubeChannelCoordinator>.Instance);
        var opens = new YouTubeImportActions(_ => { }, null, null);
        // A failed import: its badge, its title, its date and Retry.
        SwiftView ImportRow(string title)
        {
            var history = new YouTubeImportState(true, false, YouTubeImportTab.History, "",
                false, false, false, false, [], 0, "", null, null, false, [], false,
                [new("1", title, true, null, VideoImportStatus.Failed, null, created, null, false)], 1, null, []);
            return (SwiftView)typeof(YouTubeImportView).GetMethod("ImportRow", flags)!
                .Invoke(null, [import, history, history.DisplayedImports[0], phone, (Func<string, string>)Words, opens])!;
        }
        // A failed video: its switch, its title, its badge and Retry.
        SwiftView VideoRow(string title)
        {
            var videos = new YouTubeChannelState(true, false, false, false, false, false, null,
                "https://www.youtube.com/@channel", "Korean", 24, true, true, true, null, false,
                [new("a", title, "https://youtu.be/a", VideoImportStatus.Failed)],
                System.Collections.Immutable.ImmutableHashSet<string>.Empty, false, false, true, null, false, null, []);
            return (SwiftView)typeof(YouTubeChannelView).GetMethod("VideoRow", flags)!
                .Invoke(null, [channel, videos, videos.Videos[0], 0, phone, (Func<string, string>)Words])!;
        }
        SwiftView SelectAll() => NativeForm.Bordered(phone, "Select All New", () => { }, "select-all") is { FixedHorizontalSize: false } button
            ? button : throw new Exception("Select All New is fixed-size; beside one caption it keeps its width without that.");
        SwiftView Caption(string value) => phone.Text(Views.Text(value), SourceTextRole.Caption1, SourceTextTone.Secondary);
        var drawn = new List<string>();
        foreach (var (what, row) in new (string, Func<string, SwiftView>)[] { ("The import's row", ImportRow), ("The channel's video row", VideoRow) })
        {
            using var brief = row("Short");
            using var full = row(longTitle);
            var (one, tall) = (PaintedHeight(brief, width, 200), PaintedHeight(full, width, 200));
            drawn.Add($"{what}: {one:0.#} points high with a short title, {tall:0.#} with a long one");
            if (Math.Abs(tall - one) > 1)
                throw new Exception($"{what} is {tall:0.#} points high with a long title and {one:0.#} with a short one: the title wrapped, or something beside it did.");
        }
        if (Environment.GetEnvironmentVariable("ISSUE_345_DRAWN") is not null)
            Console.WriteLine(string.Join(Environment.NewLine, drawn));
        using var alone = SelectAll();
        var countRow = Views.HStack(Caption("128 videos found").WithFlexibleWidth(), SelectAll());
        countRow.Spacing = SourceUiLayout.ItemGap;
        using (countRow)
        {
            var (button, counted) = (PaintedHeight(alone, width, 120), PaintedHeight(countRow, width, 120));
            if (Math.Abs(counted - button) > 1)
                throw new Exception($"The video count row is {counted:0.#} points high and Select All New alone is {button:0.#}: the button wrapped.");
        }
    }),
    // Issue 278: bridge 0.1.0-preview.67 frames a node only when it sets a frame, but a minimum
    // height is one, and SwiftUI's frame directly around a row can still squeeze it (the quiz's
    // two buttons are painted 294 points wide instead of 312 when their row is given one). The
    // app sets a minimum height on no such row, but it does on buttons whose label is a row that
    // does not fill: the link button in the brite and sketchy themes, the plan's resource link
    // and the number drill's hint toggle. Each has one title beside its images, and is painted
    // as wide with the minimum height as without it, at the largest text on a narrow phone too.
    // "Without" clears the two frames the link button sets, on the button and on its label row,
    // and the brite button, whose border is drawn around both, must come out lower for it: a
    // comparison that left a frame in place fails there.
    // Seen in the sessions for issue 278: SwiftUI logged "Unable to update Font Descriptor's
    // weight" for a descriptor that named Neucha, on every draw of the sketchy link button. The
    // font was not registered in this program (the app registers it), so the name found no
    // font, the text was drawn in a fallback and the weight had nothing to change.
    (FontsCase, () =>
    {
        const double width = 330;
        SourceUiAppearance Themed(string theme) => SourceUiAppearance.FromSelection(
            new AppearanceSelection(theme, AppearanceSelection.Default.Mode, 1));
        // Every face a theme can name: body, source heading and strong, at each weight
        // SourceUiTypography gives a role.
        var named = new HashSet<string>();
        foreach (var id in ThemeCatalog.All.Select(theme => theme.Id))
            foreach (var weight in new[] { 400, 500, 600, 700 })
                foreach (var (heading, strong) in new[] { (false, false), (true, false), (false, true) })
                    if (Themed(id).FontPostScriptName(weight, heading, strong) is { } name)
                        named.Add(name);
        foreach (var expected in new[] { "Neucha", "Lato-Regular", "Lato-Bold", "CabinSketch-Regular", "CabinSketch-Bold" })
            if (!named.Contains(expected))
                throw new Exception($"No theme names {expected} any more: bring this list up to date.");
        // The list the app is given its fonts by names only files that are there (issue 400).
        if (appFontFaults.Count > 0)
            throw new Exception(string.Join(" ", appFontFaults));
        foreach (var name in named)
        {
            using var font = NSFont.FromFontName(name, 14);
            var found = font is not null && font.FontName == name;
            // Asked of the listed files themselves, not of macOS by name: a font installed on
            // this Mac is found by name whatever the list says, and the app does not have it.
            if (!listedFontFaces.Contains(name))
                throw new Exception($"The font {name} is in no file the app's Info.plist lists under UIAppFonts, so the app does not have it and draws a fallback font: the app is given only the files that list names, and this program registers the same ones."
                    + (found ? $" This Mac has the face from outside that list ({FontFile(name) ?? "its file is not known"}), and the app does not." : "")
                    + (unlistedFontFiles.Count == 0 ? " Every bundled font file is listed, so no bundled file has this face: add it to Resources/Fonts and to UIAppFonts."
                        : $" Bundled and not listed there: {string.Join(", ", unlistedFontFiles)}."));
            if (!found)
                throw new Exception($"The font {name} is in a file the app's Info.plist lists under UIAppFonts and is not there to draw with (found {font?.FontName ?? "none"}).");
        }
        // The draws that logged it, and one text in each face, drawn while this program's
        // output is held: SwiftUI writes the warning there.
        var output = OutputWhile(() =>
        {
            foreach (var theme in new[] { "sketchy", "flatly", "vapor" })
            {
                var themed = new SourceUiStyle(Themed(theme), width);
                using var link = themed.TextLinkButton("Report this response", "flag", () => { }, "link");
                using var body = themed.Text(Views.Text("Report this response"), SourceTextRole.Body1);
                using var strong = themed.Text(Views.Text("Report this response"), SourceTextRole.Body1Bold);
                using var heading = themed.Text(Views.Text("Report this response"), SourceTextRole.Title2, sourceHeading: true);
                foreach (var view in new[] { link, body, strong, heading })
                    if (PaintedRows(view, width, 400).Count != 1)
                        throw new Exception($"A {theme} text is not painted as one row.");
            }
        });
        if (output.Contains("Unable to update Font Descriptor"))
            throw new Exception("SwiftUI logged \"Unable to update Font Descriptor's weight\" while themed texts were drawn: a theme names a font this program does not have.");
        // The name reaches the drawing: Neucha is a narrower face than the system's.
        double Painted(string theme)
        {
            using var text = new SourceUiStyle(Themed(theme), width).Text(
                Views.Text("Report this response"), SourceTextRole.Body1);
            var rows = PaintedRows(text, width, 400);
            return rows[0].Right - rows[0].Left;
        }
        var (sketchy, system) = (Painted("sketchy"), Painted("brite"));
        if (sketchy > system - 5)
            throw new Exception($"A sketchy text is painted {sketchy:0.#} points wide and the system font's {system:0.#}: it is not drawn in Neucha.");
        Console.WriteLine($"     {named.Count} faces found in the listed files and by name; a sketchy text is {sketchy:0.#} points wide, the system font's {system:0.#}.");
    }),
    // Issue 400, the omission itself: the fonts case is run by itself, in a process of its
    // own, against folders laid out as this program's resources. Each holds every bundled font
    // file; what differs is the list. With Fonts/Neucha.ttf left out of UIAppFonts the case
    // must fail, and also when a copy of Neucha.ttf from outside the bundle is registered
    // first, as a font installed on the Mac would be: macOS then finds the face by name, and
    // the app still does not have it. A program that registers every font file it finds, as
    // this one did, passes all three and fails here. The app's own Info.plist is only read.
    (FontsLeftOutCase, () =>
    {
        const string left = "Fonts/Neucha.ttf";
        var resources = NSBundle.MainBundle.ResourcePath
            ?? throw new Exception("This program's bundle has no resources folder.");
        var listed = ListedFontPaths(Path.Combine(resources, "AppInfo.plist"));
        if (!listed.Contains(left))
            throw new Exception($"The app's Info.plist no longer lists {left}: leave out another file whose face a theme names.");
        var scratch = Directory.CreateTempSubdirectory("view-tests-fonts-").FullName;
        try
        {
            string Resources(string name, IEnumerable<string> paths)
            {
                var folder = Path.Combine(scratch, name);
                Directory.CreateDirectory(Path.Combine(folder, "Fonts"));
                foreach (var file in Directory.GetFiles(Path.Combine(resources, "Fonts")))
                    File.Copy(file, Path.Combine(folder, "Fonts", Path.GetFileName(file)));
                File.WriteAllText(Path.Combine(folder, "AppInfo.plist"),
                    "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n"
                    + "<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n"
                    + "<plist version=\"1.0\"><dict><key>UIAppFonts</key><array>"
                    + string.Concat(paths.Select(path => $"<string>{System.Security.SecurityElement.Escape(path)}</string>"))
                    + "</array></dict></plist>\n");
                return folder;
            }
            (int Exit, string Output) FontsCaseAlone(string from, string? outside)
            {
                var start = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath
                    ?? throw new Exception("This program's own path is not known."))
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                start.Environment[FontsFromVariable] = from;
                start.Environment[OutsideFontVariable] = outside ?? "";
                using var process = System.Diagnostics.Process.Start(start)
                    ?? throw new Exception("The fonts case did not start in a process of its own.");
                var errors = process.StandardError.ReadToEndAsync();
                var output = process.StandardOutput.ReadToEnd();
                if (!process.WaitForExit(120_000))
                {
                    process.Kill();
                    throw new Exception("The fonts case run by itself did not end in two minutes.");
                }
                return (process.ExitCode, output + errors.Result);
            }
            var complete = Resources("complete", listed);
            var without = Resources("without", listed.Where(path => path != left));
            var elsewhere = Path.Combine(scratch, "elsewhere", Path.GetFileName(left));
            Directory.CreateDirectory(Path.GetDirectoryName(elsewhere)!);
            File.Copy(Path.Combine(resources, left), elsewhere);

            var (exit, output) = FontsCaseAlone(complete, null);
            if (exit != 0 || !output.Contains($"PASS {FontsCase}"))
                throw new Exception($"With every file listed the fonts case does not pass (exit {exit}): {output}");
            (exit, output) = FontsCaseAlone(without, null);
            if (exit == 0 || !output.Contains($"FAIL {FontsCase}")
                || !output.Contains("The font Neucha is in no file") || !output.Contains($"not listed there: {left}"))
                throw new Exception($"With {left} left out of UIAppFonts the fonts case does not fail for Neucha (exit {exit}): {output}");
            (exit, output) = FontsCaseAlone(without, elsewhere);
            if (exit == 0 || !output.Contains($"FAIL {FontsCase}")
                || !output.Contains("The font Neucha is in no file") || !output.Contains($"not listed there: {left}")
                || !output.Contains("This Mac has the face from outside that list") || !output.Contains("elsewhere/Neucha.ttf"))
                throw new Exception($"With {left} left out of UIAppFonts and a copy of it registered from outside the bundle, the fonts case does not fail for Neucha and name the outside file (exit {exit}): {output}");
        }
        finally
        {
            Directory.Delete(scratch, recursive: true);
        }
    }),
    // Issue 399: the app names the face and also passes the role's weight, and the bridge puts
    // that weight on top of the named font. Lato-Regular with weight 500 (Title1, the login
    // heading) came out in Lato-Bold, where the web app draws the regular face: its stylesheet
    // loads Lato 400 and 700 only, and CSS gives 400 for a 500 that is not there. The count of
    // painted pixels tells the two faces apart; the references are each face under its own
    // weight, which no weight on top can change. Seen before the fix, at 24 points: a flatly
    // Title1 painted 10922 pixels, Lato-Regular 9419 and Lato-Bold 10882.
    ("Fonts: a flatly, vapor or sketchy heading at weight 500 is painted in the regular face its name picks, not in bold (issue 399)", () =>
    {
        const double width = 600;
        const string words = "Report this response";
        int Painted(SwiftView view)
        {
            using (view)
                return PaintedMask(view, width, 200).Sum(line => line.Count(pixel => pixel));
        }
        // The sketchy theme names Cabin Sketch for a source heading only, and its weight on top
        // did the same there.
        foreach (var (theme, family, sourceHeading) in new[] { ("flatly", "Lato", false), ("vapor", "Lato", false), ("sketchy", "CabinSketch", true) })
        {
            var appearance = SourceUiAppearance.FromSelection(
                new AppearanceSelection(theme, AppearanceSelection.Default.Mode, 1));
            var themed = new SourceUiStyle(appearance, width);
            foreach (var role in new[] { SourceTextRole.Title1, SourceTextRole.LoginHeading })
            {
                var metrics = SourceUiTypography.For(role, width, 1, theme);
                var named = appearance.FontPostScriptName(metrics.Weight, sourceHeading);
                if (metrics.Weight != 500 || named != $"{family}-Regular")
                    throw new Exception($"A {theme} {role} is no longer weight 500 in {family}-Regular ({metrics.Weight}, {named ?? "no name"}): bring this case up to date.");
                // In the heading's own colour: the count of painted pixels moves with it.
                var colour = appearance.Text;
                var regular = Painted(Views.Text(words).WithTypography(metrics.Size, 400, metrics.LineHeight, $"{family}-Regular")
                    .WithForegroundColor(colour.Light, colour.Dark));
                var bold = Painted(Views.Text(words).WithTypography(metrics.Size, 700, metrics.LineHeight, $"{family}-Bold")
                    .WithForegroundColor(colour.Light, colour.Dark));
                if (bold < regular * 1.05)
                    throw new Exception($"{family}-Bold paints {bold} pixels and {family}-Regular {regular} at {metrics.Size:0.#} points: the count does not tell the faces apart.");
                var heading = Painted(themed.Text(Views.Text(words), role, sourceHeading: sourceHeading));
                if (heading != regular)
                    throw new Exception($"A {theme} {role} (weight 500, named {named}) paints {heading} pixels at {metrics.Size:0.#} points; {family}-Regular paints {regular} and {family}-Bold {bold}: it is not drawn in the regular face.");
                Console.WriteLine($"     {theme} {role}: {heading} pixels, {family}-Regular {regular}, {family}-Bold {bold}.");
            }
        }
    }),
    ("Minimum height: a link button and an image-and-title button are painted as wide with it as without (issue 278)", () =>
    {
        const double width = 330;
        // The two themes in which the link button's label does not fill, at the largest text.
        SourceUiStyle Themed(string theme, double scale) => new(SourceUiAppearance.FromSelection(
            new AppearanceSelection(theme, AppearanceSelection.Default.Mode, scale)), width);
        SourceUiStyle Large(string theme) => Themed(theme, AppearanceSelection.MaxFontScale);
        var (largeBrite, largeSketchy) = (Large("brite"), Large("sketchy"));
        var (plainBrite, plainSketchy) = (Themed("brite", 1), Themed("sketchy", 1));
        double PaintedWidth(SwiftView view)
        {
            var rows = PaintedRows(view, width, 400);
            if (rows.Count != 1)
                throw new Exception($"Expected one painted row, found {rows.Count}.");
            return rows[0].Right - rows[0].Left;
        }
        SwiftView Link(SourceUiStyle large, bool minimum)
        {
            var link = large.TextLinkButton("Report this response", "flag", () => { }, "link");
            if (minimum)
                return link;
            // In these two themes the link button comes inside a row that fills and centres it
            // (SourceUiStyle.TextLinkButton returns Views.HStack(button)). The minimum heights
            // are on the button and on the row that is its label; the wrapper sets none and
            // stays as it is.
            if (link.Kind != "hstack" || link.Children.Count != 1 || link.Children[0].Kind != "button"
                || link.Children[0].Children.Count != 1 || link.Children[0].Children[0].Kind != "hstack")
                throw new Exception("TextLinkButton is no longer a row around a button whose label is a row: clear the minimum heights where it sets them now.");
            var button = link.Children[0];
            button.WithMinimumHeight(0);
            button.Children[0].WithMinimumHeight(0);
            return link;
        }
        // Put together as NumberDrillScreen puts its hint toggle together.
        SwiftView Toggle(bool minimum)
        {
            var label = Views.HStack(Views.Image("chevron.right"), Views.Image("lightbulb"),
                largeBrite.Text(Views.Text("Show a hint for this number"), SourceTextRole.Body2, SourceTextTone.Secondary));
            label.Spacing = 4;
            var toggle = Views.Button(label, () => { }).WithButtonStyle(SwiftButtonStyle.Plain);
            return minimum ? toggle.WithMinimumHeight(SourceUiLayout.MinimumTouchHeight) : toggle;
        }
        foreach (var (what, build) in new (string, Func<bool, SwiftView>)[]
        {
            ("The link button in the brite theme at the largest text", minimum => Link(largeBrite, minimum)),
            ("The link button in the sketchy theme at the largest text", minimum => Link(largeSketchy, minimum)),
            ("The link button in the brite theme", minimum => Link(plainBrite, minimum)),
            ("The link button in the sketchy theme", minimum => Link(plainSketchy, minimum)),
            ("The hint toggle", Toggle),
        })
        {
            using var with = build(true);
            using var without = build(false);
            var (framed, free) = (PaintedWidth(with), PaintedWidth(without));
            if (Math.Abs(framed - free) > 1)
                throw new Exception($"{what} is painted {framed:0.#} points wide with its minimum height and {free:0.#} without: the frame squeezes its label.");
            Console.WriteLine($"     {what}: {framed:0.#} points wide with its minimum height, {free:0.#} without.");
        }
        // That "without" is without: at the default text size the brite link button's border is
        // held 44 points apart by the minimum heights and closes on the label when both are gone.
        using var tall = Link(plainBrite, true);
        using var low = Link(plainBrite, false);
        var (held, natural) = (PaintedHeight(tall, width, 400), PaintedHeight(low, width, 400));
        if (natural > held - 2)
            throw new Exception($"The brite link button is painted {natural:0.#} points high with its minimum heights cleared and {held:0.#} with them: a minimum height frame is still in place, so the widths above compare nothing.");
        Console.WriteLine($"     The brite link button: {held:0.#} points high with its minimum heights, {natural:0.#} without.");
    }),
    // Issue 334: the squeeze the case above works around is gone in bridge 0.1.0-preview.71: a
    // minimum height is no longer SwiftUI's frame(minHeight:), which placed a row in the row's
    // own measured width, where an HStack gives its least flexible child an equal share. The
    // quiz's own Submit and "I was correct" (QuizQuestionView.Add with QuizFeedbackView.Override
    // beside Submit) are drawn in the row the quiz puts them in and in the same row as a plain
    // HStack, which it was until issue 279 and which is what a frame squeezes: with a minimum
    // height on the row they are painted as wide as without, the two widths and the gap (312
    // points at 402). With preview.70 the plain row with a minimum height is 294 wide at 402
    // and 292 at 330, where without one it is 307.
    ("Minimum height: Submit and I was correct are painted as wide with a minimum height on their row as without (issue 334)", () =>
    {
        foreach (var width in new[] { 402d, 330d })
        {
            var quizStyle = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), width);
            SwiftView SubmitRow(NativeQuizState state, string submitId, SwiftView? beside)
            {
                var items = new List<SwiftView>();
                QuizQuestionView.Add(items, state, "", false, false, quizStyle, QuizEnglish,
                    _ => { }, _ => { }, false, _ => { }, () => { }, _ => { }, () => { }, () => { },
                    () => { }, () => { }, _ => { }, (_, _) => { }, () => { }, () => { }, null, beside);
                return items.Single(item => Find(item, submitId) is not null);
            }
            SwiftView Pair(bool plainRow, double minimumHeight)
            {
                var row = SubmitRow(QuizCorrection(), "native.quiz.correction",
                    QuizFeedbackView.Override(quizStyle, QuizEnglish, () => { }));
                if (row.Kind != "hstack" || row.Children.Count != 2)
                    throw new Exception("The quiz no longer puts Submit and I was correct in one row of two: draw the row it puts them in now.");
                if (plainRow)
                    row.WithStackingWhenTooWide(false);
                return minimumHeight > 0 ? row.WithMinimumHeight(minimumHeight) : row;
            }
            double PaintedWidth(SwiftView view)
            {
                var rows = PaintedRows(view, width, 300);
                if (rows.Count != 1)
                    throw new Exception($"Expected one painted row, found {rows.Count}.");
                return rows[0].Right - rows[0].Left;
            }
            using var alone = SubmitRow(QuizCorrection() with
            {
                Phase = NativePhase.Ready, RequiresCorrection = false, CanSubmit = true,
                AnswerWasCorrect = null, SelectedAnswer = null, CorrectAnswerAfterGrading = null
            }, "native.quiz.submit", null);
            using var wasCorrect = QuizFeedbackView.Override(quizStyle, QuizEnglish, () => { });
            var apart = PaintedWidth(alone) + SourceUiLayout.ItemGap + PaintedWidth(wasCorrect);
            if (width == 402 && Math.Abs(apart - 312) > 2)
                throw new Exception($"At 402 points Submit and I was correct take {apart:0.#} points at their own widths, not the 312 issue 334 measured: the buttons changed, so read the widths below against {apart:0.#}.");
            var wrong = new List<string>();
            foreach (var plainRow in new[] { true, false })
            {
                using var free = Pair(plainRow, 0);
                using var raised = Pair(plainRow, 60);
                var (without, with) = (PaintedWidth(free), PaintedWidth(raised));
                var row = plainRow ? "a plain row" : "the quiz's row";
                Console.WriteLine($"     At {width} points in {row}: {with:0.#} points wide with a minimum height of 60, {without:0.#} without, {apart:0.#} at their own widths.");
                // At 330 a plain row is itself five points short of the two widths (an equal
                // share is less than Submit needs; issue 279 gave the quiz a row that stacks),
                // so the comparison is with the same row without the minimum height, and
                // with the two widths where the row has room for them or is the quiz's.
                if (Math.Abs(with - without) > 1
                    || ((width == 402 || !plainRow) && Math.Abs(without - apart) > 2))
                    wrong.Add($"in {row} they are painted {with:0.#} points wide with a minimum height and {without:0.#} without");
            }
            if (wrong.Count > 0)
                throw new Exception($"At {width} points Submit and I was correct take {apart:0.#} points at their own widths with the gap, but {string.Join("; ", wrong)}.");
        }
    }),
    // Issue 389: the same squeeze under the other frame that sets nothing in width. A view that
    // fills the height and not the width (WithFlexibleHeight without WithFlexibleWidth) was
    // wrapped in SwiftUI's frame(maxHeight: .infinity), which also places a row in the row's own
    // measured width; since bridge 0.1.0-preview.72 it is a layout that places the row in the
    // width it was offered. Three rows are drawn filling the height and not: two padded texts,
    // which is the row the frame squeezes (with preview.71 painted 238 points wide filling the
    // height and 257 without, at 402), and the quiz's Submit and "I was correct" as
    // in the case above, in the quiz's row and in a plain HStack, which preview.71 did not
    // squeeze (312 both ways at 402; whether a row is squeezed depends on which child the
    // HStack takes for its least flexible) and which must stay as they are. No view in the app
    // fills the height without the width today.
    ("Fill height: a row is painted as wide filling the height as without (issue 389)", () =>
    {
        foreach (var width in new[] { 402d, 330d })
        {
            var quizStyle = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), width);
            SwiftView Pair(bool plainRow, bool fillsHeight)
            {
                var items = new List<SwiftView>();
                QuizQuestionView.Add(items, QuizCorrection(), "", false, false, quizStyle, QuizEnglish,
                    _ => { }, _ => { }, false, _ => { }, () => { }, _ => { }, () => { }, () => { },
                    () => { }, () => { }, _ => { }, (_, _) => { }, () => { }, () => { }, null,
                    QuizFeedbackView.Override(quizStyle, QuizEnglish, () => { }));
                var row = items.Single(item => Find(item, "native.quiz.correction") is not null);
                if (row.Kind != "hstack" || row.Children.Count != 2)
                    throw new Exception("The quiz no longer puts Submit and I was correct in one row of two: draw the row it puts them in now.");
                if (row.FillsHeight)
                    throw new Exception("The quiz's row of Submit and I was correct fills its height now: this case compares a row that does not with the same row filling it.");
                if (plainRow)
                    row.WithStackingWhenTooWide(false);
                return fillsHeight ? row.WithFlexibleHeight() : row;
            }
            SwiftView Texts(bool fillsHeight)
            {
                var row = Views.HStack(
                    Views.Text("Submit").WithPadding(0, 48, 0, 48).WithBackgroundColor("#3366CC"),
                    Views.Text("I was correct").WithPadding(0, 16, 0, 16).WithBackgroundColor("#3366CC"));
                row.Spacing = SourceUiLayout.ItemGap;
                return fillsHeight ? row.WithFlexibleHeight() : row;
            }
            double PaintedWidth(SwiftView view)
            {
                var rows = PaintedRows(view, width, 300);
                if (rows.Count != 1)
                    throw new Exception($"Expected one painted row, found {rows.Count}.");
                return rows[0].Right - rows[0].Left;
            }
            var wrong = new List<string>();
            foreach (var (row, build) in new (string, Func<bool, SwiftView>)[]
            {
                ("a plain row of the quiz's buttons", fills => Pair(true, fills)),
                ("the quiz's row", fills => Pair(false, fills)),
                ("a row of two padded texts", Texts),
            })
            {
                using var free = build(false);
                using var filling = build(true);
                var (without, with) = (PaintedWidth(free), PaintedWidth(filling));
                Console.WriteLine($"     At {width} points in {row}: {with:0.#} points wide filling the height, {without:0.#} without.");
                if (Math.Abs(with - without) > 1)
                    wrong.Add($"{row} is painted {with:0.#} points wide filling the height and {without:0.#} without");
            }
            if (wrong.Count > 0)
                throw new Exception($"At {width} points, {string.Join("; ", wrong)}.");
        }
    }),
    // Issue 334, the review of pull request 367: the shadowing waveform is the one row in the
    // app that sets a minimum height (ShadowingScreen.Waveform), and its bars are empty stacks
    // that are only as high as their own minimum height. The screen needs generated sentences
    // and audio, so this draws the row as that method builds it (its 80 bars from
    // NativeShadowingWaveform, put together here because the screen is not part of this
    // project) at a width where each bar is four points wide: every bar is painted, as wide as
    // its share, as high as its minimum height, and centred in the row. Run with bridge
    // 0.1.0-preview.71 only: it pins what the waveform needs of a minimum height, not the fault.
    ("Minimum height: the shadowing waveform's bars are as high as their minimum heights and share the row's width (issue 334)", () =>
    {
        var appearance = SourceUiAppearance.FromSelection(AppearanceSelection.Default);
        var color = appearance.TertiaryText;
        var count = NativeShadowingWaveform.BarCount;
        var heights = Enumerable.Range(0, count)
            .Select(i => Math.Max(0.04, NativeShadowingWaveform.Bars[i]) * 60).ToArray();
        var bars = heights.Select(height => Views.VStack()
            .WithMinimumHeight(height)
            .WithFlexibleWidth()
            .WithRoundedSurface(color.Light, color.Dark, 1)).ToArray();
        using var row = Views.HStack(bars).WithMinimumHeight(60).WithFlexibleWidth();
        row.Spacing = 2;
        const double barWidth = 4;
        var width = count * barWidth + (count - 1) * 2;
        var mask = PaintedMask(row, width, 120);
        var scale = mask[0].Length / width;
        // Each run of painted pixel columns is a bar: its width, and the top and bottom of its
        // tallest column.
        var painted = new List<(double Width, double Top, double Bottom)>();
        (int Left, int Top, int Bottom)? run = null;
        for (var x = 0; x <= mask[0].Length; x++)
        {
            int top = -1, bottom = -1;
            if (x < mask[0].Length)
                for (var y = 0; y < mask.Length; y++)
                    if (mask[y][x])
                    {
                        top = top < 0 ? y : top;
                        bottom = y;
                    }
            if (top >= 0)
                run = (run?.Left ?? x, Math.Min(run?.Top ?? top, top), Math.Max(run?.Bottom ?? bottom, bottom));
            else if (run is { } ended)
            {
                painted.Add(((x - ended.Left) / scale, ended.Top / scale, (ended.Bottom + 1) / scale));
                run = null;
            }
        }
        if (painted.Count != count)
            throw new Exception($"The waveform row paints {painted.Count} bars of its {count} at {width} points.");
        var centre = (painted.Min(bar => bar.Top) + painted.Max(bar => bar.Bottom)) / 2;
        var wrong = new List<string>();
        for (var i = 0; i < count; i++)
        {
            var (wide, top, bottom) = painted[i];
            if (Math.Abs(wide - barWidth) > 0.5)
                wrong.Add($"bar {i} is {wide:0.#} points wide, not {barWidth}");
            if (Math.Abs(bottom - top - heights[i]) > 1)
                wrong.Add($"bar {i} is {bottom - top:0.#} points high, not its minimum height of {heights[i]:0.#}");
            if (Math.Abs((top + bottom) / 2 - centre) > 1)
                wrong.Add($"bar {i} is centred at {(top + bottom) / 2:0.#}, not at the row's {centre:0.#}");
        }
        Console.WriteLine($"     {count} bars at {width} points: {painted.Min(bar => bar.Width):0.#} to {painted.Max(bar => bar.Width):0.#} points wide, {painted.Min(bar => bar.Bottom - bar.Top):0.#} to {painted.Max(bar => bar.Bottom - bar.Top):0.#} high (minimum heights {heights.Min():0.#} to {heights.Max():0.#}).");
        if (wrong.Count > 0)
            throw new Exception($"The waveform row is not drawn as built: {string.Join("; ", wrong.Take(6))}{(wrong.Count > 6 ? $" and {wrong.Count - 6} more" : "")}.");
    }),
    // Issue 277: the case above draws rows it puts together itself, 330 points wide, in English,
    // at the default text size, and only "Failed" and "Retry", which fit in an equal share of
    // the row. This one draws the pages' own rows (History's and Discovery's, from a state made
    // here): each row alone, and all of them inside the grouped Form they sit in, at an iPhone's
    // and an iPad's width, in English and in Korean (the app's own strings), at the default and
    // at the largest app text size, with a title too long for any of them. Each is compared
    // with the same row, built for the same page width and drawn 2000 points wide, where every
    // item has room at its own width: a row whose badge, date or button wrapped is taller than
    // that. (Before issue 277's fix, without fixed size, a stuck import's row was 164 points
    // high at 330, where the row with room was 40.)
    // What is compared is a row with itself, not with one line. Since issue 292 an import row
    // with Retry on a page under 768 points has two lines by design (the badge and the title,
    // then the date and Retry), so the failed and the stuck import have two at 330 and 402
    // points here, as drawn and with room alike. The name still says "keep one line", from
    // before that: it is kept because proof files and earlier pull requests cite it.
    // Issue 413: the case did not fail when the import row's badge lost its fixed size, because
    // no row it drew offered the badge less than its own width. It now also draws an import
    // that is running and one that waits, neither stuck (badge, title and date on one line on a
    // phone), a 768-point page's row and a 375-point page's, and the channel's video rows in
    // the room an iPhone's switch leaves; and it says, for each fixed-size item of these rows,
    // in how many drawings the row wraps without it (the comments in the two views give the
    // counts).
    ("YouTube rows: at iPad width, in Korean and at the largest app text size the pages' own rows keep one line, alone and in a Form (issue 277)", () =>
    {
        const double room = 2000;
        const string title = "한국어 브이로그 아이폰 한 줄에는 도저히 들어가지 않는 아주 긴 영상 제목이라서 끝까지 가기 전에 어딘가에서 잘려야 하는데 아이패드에서도 한 줄에 다 들어가지 않을 만큼 길게 이어지는 제목입니다 and it goes on in English as well, far past the end of the row, so that it is cut short even with room for the rest of the row";
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var created = new DateTime(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);
        // The rows take their coordinator only for what a tap does; nothing is tapped here.
        using var import = new YouTubeImportCoordinator(null!, null!,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<YouTubeImportCoordinator>.Instance);
        using var channel = new YouTubeChannelCoordinator(null!, null!,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<YouTubeChannelCoordinator>.Instance);
        var opens = new YouTubeImportActions(_ => { }, null, null);
        // A failed manual import, a completed one from a channel, and one stuck while it runs
        // (its badge has a spinner, and it has Retry).
        var history = new YouTubeImportState(true, false, YouTubeImportTab.History, "",
            false, false, false, false, [], 0, "", null, null, false, [], false,
            [
                new("1", title, true, null, VideoImportStatus.Failed, null, created, null, false),
                new("2", title, false, title, VideoImportStatus.Completed, null, created, "res-1", false),
                new("3", title, false, null, VideoImportStatus.GeneratingVocabulary, null, created, null, true),
                // Issue 413: one being imported from a channel and one waiting, neither stuck, so
                // no Retry: on a phone the badge, the title and the date share one line.
                new("4", title, false, title, VideoImportStatus.GeneratingVocabulary, null, created, null, false),
                new("5", title, false, title, VideoImportStatus.Pending, null, created, null, false),
            ], 5, null, []);
        // A failed video (badge and Retry), an imported one, one being imported and a new one.
        var videos = new YouTubeChannelState(true, false, false, false, false, false, null,
            "https://www.youtube.com/@channel", "Korean", 24, true, true, true, null, false,
            [
                new("a", title, "https://youtu.be/a", VideoImportStatus.Failed),
                new("b", title, "https://youtu.be/b", VideoImportStatus.Completed),
                new("c", title, "https://youtu.be/c", VideoImportStatus.CleaningTranscript),
                new("d", title, "https://youtu.be/d", null),
            ], System.Collections.Immutable.ImmutableHashSet<string>.Empty, false, false, true, null, false, null, []);
        var wrapped = new List<string>();
        // Issue 401: flatly, vapor and sketchy too, at the largest text size, in their own fonts.
        var inThemes = new List<(string Look, double High, double Roomy)>();
        // Issue 413: what each fixed-size item of these rows is for. Every row is also drawn
        // with that one item's fixed size taken off (WithFixedSize(false) on the page's own
        // row leaves the node as the view would build it without the call), and judged as
        // NothingWraps judges: taller at its width than with room. "Needed" counts the drawings
        // where that is so, which are the drawings that fail this case when the view loses the
        // fixed size. ISSUE_413_DRAWN prints each one.
        // The channel's video rows are drawn a second time in the room an iPhone's switch leaves
        // (this host's toggle is a checkbox; the issue 308 case says where 63 was measured).
        const double phoneSwitch = 63;
        double hostToggle;
        using (var alone = Views.HStack(Views.Toggle("Select", false, _ => { }).WithLabelsHidden()))
        {
            var mask = PaintedMask(alone, 200, 80);
            var painted = Enumerable.Range(0, mask[0].Length).Where(x => mask.Any(line => line[x])).ToArray();
            hostToggle = (painted[^1] + 1 - painted[0]) / (mask[0].Length / 200d);
        }
        if (hostToggle is < 8 or > phoneSwitch)
            throw new Exception($"This host's toggle is {hostToggle:0.#} points wide: not the checkbox this case allows for.");
        var needed = new Dictionary<string, int>();
        var loosened = new Dictionary<string, int>();
        var measured = new List<string>();
        foreach (var language in new[] { "en", "ko" })
        foreach (var (theme, scale) in RowLooks())
        // The page's width and its row's. The first three are drawn as before issue 413 (the row
        // as wide as the page it was built for); the last is the narrowest page whose import row
        // has all five cells on one line, with its Form row (768 less the margins and insets).
        // Then the narrowest iPhone page of the issue 292 case with its Form row.
        foreach (var (page, rowWidth) in new[] { (330d, 330d), (402d, 402d), (951d, 951d), (768d, 696d), (375d, 303d) })
        {
            var width = rowWidth;
            var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
            string Words(string key) => SentenceStudio.LocalizationManager.Instance.GetString(key, culture);
            if (Words("Import_Retry") == "Import_Retry" || (language == "ko") != Words("Import_Retry").Any(letter => letter >= '가'))
                throw new Exception($"The app's {language} strings were not read: Retry is \"{Words("Import_Retry")}\".");
            var look = new SourceUiStyle(SourceUiAppearance.FromSelection(
                RowSelection(theme, scale)), page);
            SwiftView ImportRow(int index) =>
                (SwiftView)typeof(YouTubeImportView).GetMethod("ImportRow", flags)!
                    .Invoke(null, [import, history, history.DisplayedImports[index], look, (Func<string, string>)Words, opens])!;
            SwiftView VideoRow(int index) =>
                (SwiftView)typeof(YouTubeChannelView).GetMethod("VideoRow", flags)!
                    .Invoke(null, [channel, videos, videos.Videos[index], index, look, (Func<string, string>)Words])!;
            SwiftView HistoryForm() => NativeForm.Page(look,
                (IEnumerable<SwiftView>)typeof(YouTubeImportView).GetMethod("History", flags)!
                    .Invoke(null, [import, history, look, (Func<string, string>)Words, opens])!, "form", "page");
            SwiftView DiscoveryForm() => NativeForm.Page(look,
                [(SwiftView)typeof(YouTubeChannelView).GetMethod("Discovery", flags)!
                    .Invoke(null, [channel, videos, look, (Func<string, string>)Words])!], "form", "page");
            // The same row or Form twice (the same build, so the same page width and the same
            // lines by design): as drawn, and with room for every item at its own width.
            void NothingWraps(string what, Func<SwiftView> build, Func<SwiftView, double, double> height)
            {
                using var drawn = build();
                using var withRoom = build();
                var (high, roomy) = (height(drawn, width), height(withRoom, room));
                inThemes.Add(($"{theme} at text size {scale:0.##}", high, roomy));
                // Taller only: with room more of the title shows, and its letters can reach lower.
                if (high - roomy > 2)
                    wrapped.Add($"{what} ({theme}, {language}, text size {scale:0.##}, {width} points) is {high:0.#} points high, and {roomy:0.#} when it is drawn {room} points wide, with room for every item at its own width");
            }
            // The row with one item's fixed size off, at its width and with room.
            void Without(string item, string what, Func<SwiftView> build, string id, double? at = null)
            {
                var width = at ?? rowWidth;
                using var drawn = build();
                using var withRoom = build();
                if (Find(drawn, id) is not { FixedHorizontalSize: true } loose || Find(withRoom, id) is not { } roomyItem)
                    return;
                loose.WithFixedSize(false);
                roomyItem.WithFixedSize(false);
                var (high, roomy) = (PaintedHeight(drawn, width, 300), PaintedHeight(withRoom, room, 300));
                loosened[item] = loosened.GetValueOrDefault(item) + 1;
                if (high - roomy > 2)
                    needed[item] = needed.GetValueOrDefault(item) + 1;
                measured.Add($"{item} off, {what} ({theme}, {language}, text size {scale:0.##}, a {page}-point page, a {width}-point row): {high:0.#} points high, {roomy:0.#} with room{(high - roomy > 2 ? ": WRAPS" : "")}");
            }
            for (var index = 0; index < history.DisplayedImports.Length; index++)
            {
                var at = index;
                var imported = history.DisplayedImports[at];
                var what = $"The import row {imported.Status}{(imported.IsStuck ? ", stuck" : "")}";
                NothingWraps(what, () => ImportRow(at), (row, wide) => PaintedHeight(row, wide, 300));
                var id = $"native.import.youtube.import.{imported.Id}";
                Without("The import row's status badge", what, () => ImportRow(at), $"{id}.status");
                Without("The import row's date", what, () => ImportRow(at), $"{id}.date");
                Without("Retry in the import row", what, () => ImportRow(at), $"{id}.retry");
            }
            for (var index = 0; index < videos.Videos.Length; index++)
            {
                var at = index;
                var what = $"The channel's video row {videos.Videos[at].ImportStatus?.ToString() ?? "New"}";
                NothingWraps(what, () => VideoRow(at), (row, wide) => PaintedHeight(row, wide, 300));
                var beside = Math.Floor(width - (phoneSwitch - hostToggle));
                NothingWraps($"{what}, beside an iPhone's switch ({beside} points)", () => VideoRow(at),
                    (row, wide) => PaintedHeight(row, wide == room ? room : beside, 300));
                using var probe = VideoRow(at);
                foreach (var drawnAt in new[] { width, beside })
                {
                    foreach (var part in new[] { "imported", "failed", "importing" })
                        if (FindEndingWith(probe, $".{part}") is { } badge)
                            Without("The channel row's badge", what, () => VideoRow(at), badge, drawnAt);
                    if (FindEndingWith(probe, ".retry") is { } retry)
                        Without("Retry in the channel's video row", what, () => VideoRow(at), retry, drawnAt);
                }
            }
            // The Forms are drawn as wide as the page.
            NothingWraps("The import history in its Form", HistoryForm, (form, wide) => HeightOffCanvas(form, wide == room ? room : page, 700));
            NothingWraps("The channel's videos in their Form", DiscoveryForm, (form, wide) => HeightOffCanvas(form, wide == room ? room : page, 700));
        }
        foreach (var look in inThemes.GroupBy(drawing => drawing.Look))
            Console.WriteLine($"     {look.Key}: {look.Count()} rows and Forms at page widths of 330, 375, 402, 768 and 951 points, at most {look.Max(drawing => drawing.High - drawing.Roomy):0.#} points higher than with room for every item; {look.Count(drawing => drawing.High - drawing.Roomy > 2)} wrapped.");
        static string? FindEndingWith(SwiftView view, string ending)
        {
            if (view.AccessibilityIdentifier is { } id && id.EndsWith(ending, StringComparison.Ordinal))
                return id;
            foreach (var child in view.Children)
                if (FindEndingWith(child, ending) is { } found)
                    return found;
            return null;
        }
        if (Environment.GetEnvironmentVariable("ISSUE_413_DRAWN") is not null)
        {
            Console.WriteLine(string.Join(Environment.NewLine, measured));
            foreach (var (item, count) in loosened)
                Console.WriteLine($"     {item}: {needed.GetValueOrDefault(item)} of {count} drawings wrap without its fixed size.");
        }
        // The two whose comment in the view names a drawn row: were no drawing here to wrap
        // without the fixed size, this case would pass with it taken off the view.
        foreach (var item in new[] { "The import row's status badge", "The import row's date" })
            if (needed.GetValueOrDefault(item) == 0)
                throw new Exception($"{item} wraps in none of its {loosened.GetValueOrDefault(item)} drawings when its fixed size is taken off: this case would no longer fail if the view lost it.");
        if (wrapped.Count > 0)
            throw new Exception($"Something beside the title wrapped in {wrapped.Count} drawings: {string.Join("; ", wrapped)}.");
    }),
    // Issue 292: since issue 277 the import row's badge, date and Retry keep their own width, and
    // an item that keeps its width cannot give way. The cases above measure height only. This
    // one draws the pages' own import rows at the width of an iPhone's Form row (the page less
    // its 16-point margins and the row's 20-point insets: 303 of 375, 330 of 402, 368 of 440),
    // in English and Korean, at the default and the largest app text size, inside a frame of
    // that width in a host with 100 points to spare on each side: paint outside the frame is a
    // row running past its edges. Each row is drawn a second time with a blank title, and the
    // columns that differ are the title's: it has to show.
    ("YouTube import row: on an iPhone at the largest app text size nothing is painted past the row and the title shows (issue 292)", () =>
    {
        const double margin = 100;
        const string title = "A very long video title that cannot fit on one line of an iPhone, so it has to truncate somewhere on the way to its end";
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var created = new DateTime(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);
        using var import = new YouTubeImportCoordinator(null!, null!,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<YouTubeImportCoordinator>.Instance);
        var opens = new YouTubeImportActions(_ => { }, null, null);
        YouTubeImportState History(string name) => new(true, false, YouTubeImportTab.History, "",
            false, false, false, false, [], 0, "", null, null, false, [], false,
            [
                new("1", name, true, null, VideoImportStatus.Failed, null, created, null, false),
                new("2", name, false, name, VideoImportStatus.Completed, null, created, "res-1", false),
                new("3", name, false, null, VideoImportStatus.GeneratingVocabulary, null, created, null, true),
            ], 3, null, []);
        var (titled, blank) = (History(title), History(" "));
        var faults = new List<string>();
        var drawn = new List<string>();
        // Issue 401: flatly, vapor and sketchy too, at the largest text size, in their own fonts.
        var inThemes = new List<(string Look, double Width, double Left, double Right, double Title)>();
        foreach (var language in new[] { "en", "ko" })
        foreach (var (theme, scale) in RowLooks())
        foreach (var page in new[] { 375d, 402d, 440d })
        {
            var width = page - 72;
            var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
            string Words(string key) => SentenceStudio.LocalizationManager.Instance.GetString(key, culture);
            var look = new SourceUiStyle(SourceUiAppearance.FromSelection(
                RowSelection(theme, scale)), page);
            bool[][] Draw(YouTubeImportState state, int index)
            {
                var row = (SwiftView)typeof(YouTubeImportView).GetMethod("ImportRow", flags)!
                    .Invoke(null, [import, state, state.DisplayedImports[index], look, (Func<string, string>)Words, opens])!;
                using var framed = Views.VStack(row).WithFixedWidth(width);
                return PaintedMask(framed, width + 2 * margin, 160);
            }
            for (var index = 0; index < titled.DisplayedImports.Length; index++)
            {
                var (with, without) = (Draw(titled, index), Draw(blank, index));
                var perPoint = with[0].Length / (width + 2 * margin);
                var columns = Enumerable.Range(0, with[0].Length).ToArray();
                var painted = columns.Where(x => with.Any(line => line[x])).ToArray();
                var (left, right) = (painted[0] / perPoint - margin, (painted[^1] + 1) / perPoint - margin);
                var titleWidth = columns.Count(x => Enumerable.Range(0, with.Length).Any(y => with[y][x] != without[y][x])) / perPoint;
                var lines = with.Count(line => line.Any(pixel => pixel)) / perPoint;
                inThemes.Add(($"{theme} at text size {scale:0.##}", width, left, right, titleWidth));
                var what = $"The import row {titled.DisplayedImports[index].Status} ({theme}, {language}, text size {scale:0.##}, a {page}-point page, a {width}-point row)";
                drawn.Add($"{what}: paint {left:0.#} to {right:0.#}, title {titleWidth:0.#}, {lines:0.#} high");
                if (left < -1 || right > width + 1)
                    faults.Add($"{what} is painted from {left:0.#} to {right:0.#}, past its {width} points");
                // Three letters and the ellipsis of the title at this text size.
                else if (titleWidth < 40 * scale)
                    faults.Add($"{what} shows {titleWidth:0.#} points of its title, under {40 * scale:0.#}");
            }
        }
        if (Environment.GetEnvironmentVariable("ISSUE_292_DRAWN") is not null)
            Console.WriteLine(string.Join(Environment.NewLine, drawn));
        SayRowsInThemes(inThemes);
        if (faults.Count > 0)
            throw new Exception($"{faults.Count} of {drawn.Count} rows: {string.Join("; ", faults)}.");
    }),
    // Issue 308: the channel page's video row has the same build as the import row of issue 292
    // (a checkbox, a title that truncates, then a badge and Retry that keep their own width),
    // and only its height was ever measured (the issue 277 case). This draws the page's own
    // video rows the way the case above draws the import rows: a failed video, a failed one
    // whose retry is running (Retry has a spinner too), one being imported, an imported one and
    // a new one. ISSUE_308_DRAWN prints every row's measurements.
    // The row's toggle is not what an iPhone draws: this host is macOS, where a Toggle is a
    // checkbox (measured below), and on an iPhone it is a switch, 63 points wide (phoneSwitch
    // below says where that was measured). So the row is drawn in its width less the
    // difference: the room an iPhone's switch leaves. (At the full width every one-line row
    // passed. With an iPhone's room, a failed video's row whose retry was running showed 13.5
    // to 30.5 points of its title on a 375-point page while it was still one line. This host's
    // spinner is 32 points and an iPhone's 20, so a phone has 12 points more there.)
    ("YouTube channel video row: on an iPhone at the largest app text size nothing is painted past the row and the title shows (issue 308)", () =>
    {
        const double margin = 100;
        const string title = "A very long video title that cannot fit on one line of an iPhone, so it has to truncate somewhere on the way to its end";
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        using var channel = new YouTubeChannelCoordinator(null!, null!,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<YouTubeChannelCoordinator>.Instance);
        (string What, VideoImportStatus? Status, bool Retrying)[] kinds =
        [
            ("Failed", VideoImportStatus.Failed, false),
            ("Failed, its retry running", VideoImportStatus.Failed, true),
            ("being imported", VideoImportStatus.CleaningTranscript, false),
            ("Completed", VideoImportStatus.Completed, false),
            ("New", null, false),
        ];
        YouTubeChannelState Videos(string name, bool retrying) => new(true, false, false, false, false, false, null,
            "https://www.youtube.com/@channel", "Korean", 24, true, true, true, null, false,
            [.. kinds.Select((kind, index) => new YouTubeDiscoveredVideo($"v{index}", name, $"https://youtu.be/v{index}", kind.Status))],
            System.Collections.Immutable.ImmutableHashSet<string>.Empty, false, false, true, null,
            retrying, retrying ? "v1" : null, []);
        // The system switch, measured in the running app (issue 353): the Ailoha tree gave each
        // of the five switches of Settings, Voice & Quiz a frame of 63x28 points, and a
        // screenshot agreed. That was the session simulator, an iPad Pro 11-inch (M5) on iOS
        // 27.2 (build 24B8117), the only iOS that machine has; it was not read on an iPhone.
        // (51, used until then, was never measured.)
        const double phoneSwitch = 63;
        double hostToggle;
        using (var alone = Views.HStack(Views.Toggle("Select", false, _ => { }).WithLabelsHidden()))
        {
            var mask = PaintedMask(alone, 200, 80);
            var painted = Enumerable.Range(0, mask[0].Length).Where(x => mask.Any(line => line[x])).ToArray();
            hostToggle = (painted[^1] + 1 - painted[0]) / (mask[0].Length / 200d);
        }
        if (hostToggle is < 8 or > phoneSwitch)
            throw new Exception($"This host's toggle is {hostToggle:0.#} points wide: not the checkbox this case allows for.");
        var faults = new List<string>();
        var drawn = new List<string> { $"This host's toggle is {hostToggle:0.#} points wide; an iPhone's switch is taken as {phoneSwitch}." };
        // Issue 401: flatly, vapor and sketchy too, at the largest text size, in their own fonts.
        var inThemes = new List<(string Look, double Width, double Left, double Right, double Title)>();
        foreach (var language in new[] { "en", "ko" })
        foreach (var (theme, scale) in RowLooks())
        foreach (var page in new[] { 375d, 402d, 440d })
        {
            var width = Math.Floor(page - 72 - (phoneSwitch - hostToggle));
            var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
            string Words(string key) => SentenceStudio.LocalizationManager.Instance.GetString(key, culture);
            if (Words("Import_Retry") == "Import_Retry" || (language == "ko") != Words("Import_Retry").Any(letter => letter >= '가'))
                throw new Exception($"The app's {language} strings were not read: Retry is \"{Words("Import_Retry")}\".");
            var look = new SourceUiStyle(SourceUiAppearance.FromSelection(
                RowSelection(theme, scale)), page);
            bool[][] Draw(string name, int index)
            {
                var state = Videos(name, kinds[index].Retrying);
                var row = (SwiftView)typeof(YouTubeChannelView).GetMethod("VideoRow", flags)!
                    .Invoke(null, [channel, state, state.Videos[index], index, look, (Func<string, string>)Words])!;
                using var framed = Views.VStack(row).WithFixedWidth(width);
                return PaintedMask(framed, width + 2 * margin, 160);
            }
            for (var index = 0; index < kinds.Length; index++)
            {
                var (with, without) = (Draw(title, index), Draw(" ", index));
                var perPoint = with[0].Length / (width + 2 * margin);
                var columns = Enumerable.Range(0, with[0].Length).ToArray();
                var painted = columns.Where(x => with.Any(line => line[x])).ToArray();
                var (left, right) = (painted[0] / perPoint - margin, (painted[^1] + 1) / perPoint - margin);
                var titleWidth = columns.Count(x => Enumerable.Range(0, with.Length).Any(y => with[y][x] != without[y][x])) / perPoint;
                var lines = with.Count(line => line.Any(pixel => pixel)) / perPoint;
                inThemes.Add(($"{theme} at text size {scale:0.##}", width, left, right, titleWidth));
                var what = $"The channel's video row {kinds[index].What} ({theme}, {language}, text size {scale:0.##}, a {page}-point page, {width} points beside an iPhone's switch)";
                drawn.Add($"{what}: paint {left:0.#} to {right:0.#}, title {titleWidth:0.#}, {lines:0.#} high");
                if (left < -1 || right > width + 1)
                    faults.Add($"{what} is painted from {left:0.#} to {right:0.#}, past its {width} points");
                // Three letters and the ellipsis of the title at this text size.
                else if (titleWidth < 40 * scale)
                    faults.Add($"{what} shows {titleWidth:0.#} points of its title, under {40 * scale:0.#}");
            }
        }
        if (Environment.GetEnvironmentVariable("ISSUE_308_DRAWN") is not null)
            Console.WriteLine(string.Join(Environment.NewLine, drawn));
        SayRowsInThemes(inThemes);
        if (faults.Count > 0)
            throw new Exception($"{faults.Count} of {drawn.Count - 1} rows: {string.Join("; ", faults)}.");
    }),
    // Issue 308, the review of pull request 315: the case above builds a fresh row at each
    // width, and the row chose its shape only when it was built, so a channel page that was open
    // while the phone turned kept the shape of the width it was opened at. This one mounts the
    // page's own video section once, in one host that stays (a failed video whose retry is
    // running: the row with the least room), and then does what ApplicationScene.ViewportChanged
    // does when the width crosses 768 points: the style takes the new width, the fonts are
    // refreshed, and the page is told (YouTubeChannelView.ViewportChanged, which is what
    // ApplicationController.YouTubeChannelViewportChanged calls). It turns an 844-point page to
    // 375 points and a 375-point page to 844, in English and Korean, at the default and the
    // largest app text size. After the turn the mounted section must draw as one built fresh at
    // the new width does (the same title room, the same height), stay inside its row, and on
    // the phone show its title. The section is in a column, not in its Form: a Form paints its
    // own background, and the title is measured by what it paints. The page's method is looked
    // up by name, like the page's other private parts here, so that this case also builds
    // against the code from before the method was there, where nothing reshaped the row, and
    // fails on what is drawn. ISSUE_308_TURNED prints the measurements.
    ("YouTube channel page: turning the phone with the page open gives a failed video's row the new width's shape, both ways (issue 308)", () =>
    {
        const double margin = 100;
        const double high = 400;
        // The system switch, as measured for the case above (issue 353).
        const double phoneSwitch = 63;
        const string title = "A very long video title that cannot fit on one line of an iPhone, so it has to truncate somewhere on the way to its end";
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        using var channel = new YouTubeChannelCoordinator(null!, null!,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<YouTubeChannelCoordinator>.Instance);
        YouTubeChannelState Videos(string name) => new(true, false, false, false, false, false, null,
            "https://www.youtube.com/@channel", "Korean", 24, true, true, true, null, false,
            [new YouTubeDiscoveredVideo("v0", name, "https://youtu.be/v0", VideoImportStatus.Failed)],
            System.Collections.Immutable.ImmutableHashSet<string>.Empty, false, false, true, null,
            true, "v0", []);
        double hostToggle;
        using (var alone = Views.HStack(Views.Toggle("Select", false, _ => { }).WithLabelsHidden()))
        {
            var mask = PaintedMask(alone, 200, 80);
            var painted = Enumerable.Range(0, mask[0].Length).Where(x => mask.Any(line => line[x])).ToArray();
            hostToggle = (painted[^1] + 1 - painted[0]) / (mask[0].Length / 200d);
        }
        if (hostToggle is < 8 or > phoneSwitch)
            throw new Exception($"This host's toggle is {hostToggle:0.#} points wide: not the checkbox this case allows for.");
        // The Form row of a page that wide, less the room an iPhone's switch takes over this host's checkbox.
        double RowWidth(double page) => Math.Floor(page - 72 - (phoneSwitch - hostToggle));
        var turned = typeof(YouTubeChannelView).GetMethod("ViewportChanged", flags);
        var faults = new List<string>();
        var drawn = new List<string>();
        foreach (var language in new[] { "en", "ko" })
        foreach (var scale in new[] { AppearanceSelection.DefaultFontScale, AppearanceSelection.MaxFontScale })
        foreach (var (from, to) in new[] { (844d, 375d), (375d, 844d) })
        {
            var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
            string Words(string key) => SentenceStudio.LocalizationManager.Instance.GetString(key, culture);
            if (Words("Import_Retry") == "Import_Retry" || (language == "ko") != Words("Import_Retry").Any(letter => letter >= '가'))
                throw new Exception($"The app's {language} strings were not read: Retry is \"{Words("Import_Retry")}\".");
            var appearance = SourceUiAppearance.FromSelection(AppearanceSelection.Default.WithFontScale(scale));
            SwiftView Section(string name, SourceUiStyle look, double page) =>
                Views.VStack((SwiftView)typeof(YouTubeChannelView).GetMethod("Discovery", flags)!
                    .Invoke(null, [channel, Videos(name), look, (Func<string, string>)Words])!)
                    .WithFixedWidth(RowWidth(page));
            // What the title paints (the columns that differ from the same section with a blank
            // title), how far the paint reaches past the row on either side, and its height.
            (double Title, double Left, double Right, double High) Measure(bool[][] with, bool[][] without, double page)
            {
                var perPoint = with[0].Length / (RowWidth(page) + 2 * margin);
                var columns = Enumerable.Range(0, with[0].Length).ToArray();
                var painted = columns.Where(x => with.Any(line => line[x])).ToArray();
                return (columns.Count(x => Enumerable.Range(0, with.Length).Any(y => with[y][x] != without[y][x])) / perPoint,
                    painted[0] / perPoint - margin, (painted[^1] + 1) / perPoint - margin,
                    with.Count(line => line.Any(pixel => pixel)) / perPoint);
            }
            var look = new SourceUiStyle(appearance, from);
            using var titled = Section(title, look, from);
            using var blank = Section(" ", look, from);
            var (titledHost, blankHost) = (SwiftUIHost.CreateView(titled), SwiftUIHost.CreateView(blank));
            (double Title, double Left, double Right, double High) before, after, fresh;
            try
            {
                before = Measure(HostMask(titledHost, RowWidth(from) + 2 * margin, high),
                    HostMask(blankHost, RowWidth(from) + 2 * margin, high), from);
                // The turn, as ApplicationScene.ViewportChanged makes it.
                look.ViewportWidth = to;
                foreach (var (mounted, name) in new[] { (titled, title), (blank, " ") })
                {
                    SourceUiStyle.RefreshTypography(mounted, appearance, to);
                    turned?.Invoke(null, [mounted, channel, Videos(name), look, (Func<string, string>)Words]);
                    mounted.WithFixedWidth(RowWidth(to));
                }
                // SwiftUI applies a mounted view's changes on the run loop.
                Foundation.NSRunLoop.Current.RunUntil(Foundation.NSDate.FromTimeIntervalSinceNow(0.05));
                after = Measure(HostMask(titledHost, RowWidth(to) + 2 * margin, high),
                    HostMask(blankHost, RowWidth(to) + 2 * margin, high), to);
            }
            finally
            {
                SwiftUIHost.DetachView(titled, titledHost);
                SwiftUIHost.DetachView(blank, blankHost);
            }
            var freshLook = new SourceUiStyle(appearance, to);
            using (var freshTitled = Section(title, freshLook, to))
            using (var freshBlank = Section(" ", freshLook, to))
                fresh = Measure(PaintedMask(freshTitled, RowWidth(to) + 2 * margin, high),
                    PaintedMask(freshBlank, RowWidth(to) + 2 * margin, high), to);
            var what = $"The open channel page's failed video, its retry running ({language}, text size {scale:0.##}), turned from a {from}-point page to a {to}-point one";
            drawn.Add($"{what}: title {before.Title:0.#} and {before.High:0.#} high before; title {after.Title:0.#}, {after.High:0.#} high, paint {after.Left:0.#} to {after.Right:0.#} after; built fresh at {to}: title {fresh.Title:0.#}, {fresh.High:0.#} high");
            if (after.Left < -1 || after.Right > RowWidth(to) + 1)
                faults.Add($"{what} is painted from {after.Left:0.#} to {after.Right:0.#}, past its {RowWidth(to)} points");
            else if (Math.Abs(after.High - fresh.High) > 1 || Math.Abs(after.Title - fresh.Title) > 1)
                faults.Add($"{what} shows {after.Title:0.#} points of its title and is {after.High:0.#} points high; a page opened at {to} points shows {fresh.Title:0.#} and is {fresh.High:0.#} high");
            // Three letters and the ellipsis of the title at this text size.
            else if (to < 768 && after.Title < 40 * scale)
                faults.Add($"{what} shows {after.Title:0.#} points of its title, under {40 * scale:0.#}");
        }
        if (Environment.GetEnvironmentVariable("ISSUE_308_TURNED") is not null)
            Console.WriteLine(string.Join(Environment.NewLine, drawn));
        if (faults.Count > 0)
            throw new Exception($"{faults.Count} of {drawn.Count} turns: {string.Join("; ", faults)}.");
    }),
    // Issue 352: the import history has the fault the case above found on the channel page. An
    // import's row chooses its shape when it is built (from 768 points the channel is beside the
    // title and a row with Retry is one line; under it there is no channel and the date and
    // Retry are on a second line, issue 292), and nothing told an open page that the width had
    // crossed 768 points. This mounts the page's own history section once, in one host that
    // stays: a failed import whose retry is running, a completed one from a channel and one
    // stuck while it runs. Then it does what ApplicationScene.ViewportChanged does at the
    // breakpoint: the style takes the new width, the fonts are refreshed, and the page is told
    // (YouTubeImportView.ViewportChanged, which ApplicationController.YouTubeImportViewportChanged
    // calls). An 844-point page turns to 375 points and a 375-point page to 844, in English and
    // Korean, at the default and the largest app text size. After the turn the mounted section
    // must draw as one built fresh at the new width does (the same title room, the same height,
    // the channel there or not), stay inside its row, and on the phone show its titles. As in
    // the case above, the section is in a column and not in its Form, and the page's method is
    // looked up by name, so that this case builds against the code from before the method was
    // there and fails on what is drawn. ISSUE_352_TURNED prints the measurements.
    ("YouTube import page: turning the phone with the import history open gives each import's row the new width's shape, both ways (issue 352)", () =>
    {
        const double margin = 100;
        const double high = 900;
        const string title = "A very long video title that cannot fit on one line of an iPhone, so it has to truncate somewhere on the way to its end";
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var created = new DateTime(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);
        using var import = new YouTubeImportCoordinator(null!, null!,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<YouTubeImportCoordinator>.Instance);
        var opens = new YouTubeImportActions(_ => { }, null, null);
        YouTubeImportState History(string name) => new(true, false, YouTubeImportTab.History, "",
            false, false, false, false, [], 0, "", null, null, false, [], false,
            [
                new("1", name, true, null, VideoImportStatus.Failed, null, created, null, false),
                new("2", name, false, "Channel", VideoImportStatus.Completed, null, created, "res-1", false),
                new("3", name, false, null, VideoImportStatus.GeneratingVocabulary, null, created, null, true),
            ], 3, "1", []);
        // The Form row of a page that wide (the page less its margins and the row's insets).
        double RowWidth(double page) => page - 72;
        var turned = typeof(YouTubeImportView).GetMethod("ViewportChanged", flags);
        var faults = new List<string>();
        var drawn = new List<string>();
        foreach (var language in new[] { "en", "ko" })
        foreach (var scale in new[] { AppearanceSelection.DefaultFontScale, AppearanceSelection.MaxFontScale })
        foreach (var (from, to) in new[] { (844d, 375d), (375d, 844d) })
        {
            var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
            string Words(string key) => SentenceStudio.LocalizationManager.Instance.GetString(key, culture);
            if (Words("Import_Retry") == "Import_Retry" || (language == "ko") != Words("Import_Retry").Any(letter => letter >= '가'))
                throw new Exception($"The app's {language} strings were not read: Retry is \"{Words("Import_Retry")}\".");
            var appearance = SourceUiAppearance.FromSelection(AppearanceSelection.Default.WithFontScale(scale));
            SwiftView Section(string name, SourceUiStyle look, double page) =>
                Views.VStack([.. (IEnumerable<SwiftView>)typeof(YouTubeImportView).GetMethod("History", flags)!
                    .Invoke(null, [import, History(name), look, (Func<string, string>)Words, opens])!])
                    .WithFixedWidth(RowWidth(page));
            // What the titles paint (the columns that differ from the same section with blank
            // titles), how far the paint reaches past the row on either side, and its height.
            (double Title, double Left, double Right, double High) Measure(bool[][] with, bool[][] without, double page)
            {
                var perPoint = with[0].Length / (RowWidth(page) + 2 * margin);
                var columns = Enumerable.Range(0, with[0].Length).ToArray();
                var painted = columns.Where(x => with.Any(line => line[x])).ToArray();
                return (columns.Count(x => Enumerable.Range(0, with.Length).Any(y => with[y][x] != without[y][x])) / perPoint,
                    painted[0] / perPoint - margin, (painted[^1] + 1) / perPoint - margin,
                    with.Count(line => line.Any(pixel => pixel)) / perPoint);
            }
            // Which of the three rows show their channel: all of them from 768 points, none under.
            int Channels(SwiftView section) =>
                Enumerable.Range(1, 3).Count(id => Find(section, $"native.import.youtube.import.{id}.channel") is not null);
            var look = new SourceUiStyle(appearance, from);
            using var titled = Section(title, look, from);
            using var blank = Section(" ", look, from);
            var (titledHost, blankHost) = (SwiftUIHost.CreateView(titled), SwiftUIHost.CreateView(blank));
            (double Title, double Left, double Right, double High) before, after, fresh;
            int channels;
            try
            {
                before = Measure(HostMask(titledHost, RowWidth(from) + 2 * margin, high),
                    HostMask(blankHost, RowWidth(from) + 2 * margin, high), from);
                // The turn, as ApplicationScene.ViewportChanged makes it.
                look.ViewportWidth = to;
                foreach (var (mounted, name) in new[] { (titled, title), (blank, " ") })
                {
                    SourceUiStyle.RefreshTypography(mounted, appearance, to);
                    turned?.Invoke(null, [mounted, import, History(name), look, (Func<string, string>)Words, opens]);
                    mounted.WithFixedWidth(RowWidth(to));
                }
                // SwiftUI applies a mounted view's changes on the run loop.
                Foundation.NSRunLoop.Current.RunUntil(Foundation.NSDate.FromTimeIntervalSinceNow(0.05));
                after = Measure(HostMask(titledHost, RowWidth(to) + 2 * margin, high),
                    HostMask(blankHost, RowWidth(to) + 2 * margin, high), to);
                channels = Channels(titled);
            }
            finally
            {
                SwiftUIHost.DetachView(titled, titledHost);
                SwiftUIHost.DetachView(blank, blankHost);
            }
            var freshLook = new SourceUiStyle(appearance, to);
            int freshChannels;
            using (var freshTitled = Section(title, freshLook, to))
            using (var freshBlank = Section(" ", freshLook, to))
            {
                fresh = Measure(PaintedMask(freshTitled, RowWidth(to) + 2 * margin, high),
                    PaintedMask(freshBlank, RowWidth(to) + 2 * margin, high), to);
                freshChannels = Channels(freshTitled);
            }
            var what = $"The open import history ({language}, text size {scale:0.##}), turned from a {from}-point page to a {to}-point one";
            drawn.Add($"{what}: titles {before.Title:0.#} and {before.High:0.#} high before; titles {after.Title:0.#}, {after.High:0.#} high, {channels} channels, paint {after.Left:0.#} to {after.Right:0.#} after; built fresh at {to}: titles {fresh.Title:0.#}, {fresh.High:0.#} high, {freshChannels} channels");
            if (after.Left < -1 || after.Right > RowWidth(to) + 1)
                faults.Add($"{what} is painted from {after.Left:0.#} to {after.Right:0.#}, past its {RowWidth(to)} points");
            else if (Math.Abs(after.High - fresh.High) > 1 || Math.Abs(after.Title - fresh.Title) > 1 || channels != freshChannels)
                faults.Add($"{what} shows {after.Title:0.#} points of its titles, {channels} channels and is {after.High:0.#} points high; a page opened at {to} points shows {fresh.Title:0.#}, {freshChannels} channels and is {fresh.High:0.#} high");
            // Three letters and the ellipsis of a title at this text size.
            else if (to < 768 && after.Title < 40 * scale)
                faults.Add($"{what} shows {after.Title:0.#} points of its titles, under {40 * scale:0.#}");
        }
        if (Environment.GetEnvironmentVariable("ISSUE_352_TURNED") is not null)
            Console.WriteLine(string.Join(Environment.NewLine, drawn));
        if (faults.Count > 0)
            throw new Exception($"{faults.Count} of {drawn.Count} turns: {string.Join("; ", faults)}.");
    }),
    // Issue 430: the scene no longer draws the open import page again for a width, so what the
    // width shapes on it has to follow in place. Besides the history rows (the case above) and
    // the fonts, that is the Single Video tab's transcript editor: its least height is twelve
    // lines of the input font, which is 16 points up to 768 and 14 above. The tab is built at
    // one width, the width changes as ApplicationScene.ViewportChanged makes it, and the
    // mounted editor must then have the least height of one built fresh at the new width.
    // 768 itself is on the list: the font changes above it and the scene's breakpoint is from
    // it. The page's method is looked up by name, so that this case builds against the code
    // from before the method was there and fails on the height.
    ("YouTube import page: a width change gives the open Single Video tab's transcript editor the new width's height, both ways (issue 430)", () =>
    {
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        using var import = new YouTubeImportCoordinator(null!, null!,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<YouTubeImportCoordinator>.Instance);
        var opens = new YouTubeImportActions(_ => { }, null, null);
        var video = new YouTubeImportState(true, false, YouTubeImportTab.SingleVideo, "https://youtu.be/a",
            false, false, false, false, [new(0, "ko", "Korean", false)], 0, "오늘은 날씨가 맑아요.", null, null,
            false, [], false, [], 0, null, []);
        var changed = typeof(YouTubeImportView).GetMethod("WidthChanged", flags);
        var faults = new List<string>();
        var turns = 0;
        foreach (var scale in new[] { AppearanceSelection.DefaultFontScale, AppearanceSelection.MaxFontScale })
        foreach (var (from, to) in new[] { (375d, 844d), (844d, 375d), (768d, 1024d), (1024d, 768d), (375d, 768d) })
        {
            turns++;
            var appearance = SourceUiAppearance.FromSelection(AppearanceSelection.Default.WithFontScale(scale));
            SwiftView Tab(SourceUiStyle look) =>
                Views.VStack([.. (IEnumerable<SwiftView>)typeof(YouTubeImportView).GetMethod("SingleVideo", flags)!
                    .Invoke(null, [import, video, look, (Func<string, string>)(key => key), opens])!]);
            double? Height(SwiftView tab) => (Find(tab, "native.import.youtube.transcript")
                ?? throw new Exception("The Single Video tab has no transcript editor.")).MinimumHeight;
            var look = new SourceUiStyle(appearance, from);
            using var mounted = Tab(look);
            var before = Height(mounted);
            look.ViewportWidth = to;
            SourceUiStyle.RefreshTypography(mounted, appearance, to);
            changed?.Invoke(null, [mounted, look]);
            using var fresh = Tab(new SourceUiStyle(appearance, to));
            if (Height(mounted) is not { } after || Height(fresh) is not { } wanted || Math.Abs(after - wanted) > 0.01)
                faults.Add($"at text size {scale:0.##}, from {from} to {to} points the editor is at least {Height(mounted):0.#} high ({before:0.#} before); one built at {to} is {Height(fresh):0.#}");
        }
        if (faults.Count > 0)
            throw new Exception($"{faults.Count} of {turns} width changes: {string.Join("; ", faults)}.");
    }),
    // Issue 354: Retry's label was a Text with no role, so it drew in the system font at the
    // system's size whatever the app's text size was (the source button is btn-sm, whose text
    // follows the page). This takes Retry out of the pages' own rows (the import row and the
    // channel's video row, on an iPhone and at iPad width, in English and Korean, resting and
    // with its spinner while the retry runs) and draws it alone at the default and the largest
    // app text size. At the largest its text is half as large again, so with its fixed padding
    // (8 points each side, 4 above and below) the resting button must be at least a quarter
    // wider and a quarter higher. With its spinner it must be at least 15 points wider and no
    // lower: the spinner keeps its size (this host's is 32 points, higher than the text at
    // either size), so only the icon and the words grow, and they cannot change the height
    // here. ISSUE_354_DRAWN prints every measurement.
    ("YouTube rows: Retry alone is larger at the largest app text size than at the default (issue 354)", () =>
    {
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var created = new DateTime(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);
        using var import = new YouTubeImportCoordinator(null!, null!,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<YouTubeImportCoordinator>.Instance);
        using var channel = new YouTubeChannelCoordinator(null!, null!,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<YouTubeChannelCoordinator>.Instance);
        var opens = new YouTubeImportActions(_ => { }, null, null);
        YouTubeImportState History(bool retrying) => new(true, false, YouTubeImportTab.History, "",
            false, false, false, false, [], 0, "", null, null, false, [], false,
            [new("1", "A video", true, null, VideoImportStatus.Failed, null, created, null, false)],
            1, retrying ? "1" : null, []);
        YouTubeChannelState Videos(bool retrying) => new(true, false, false, false, false, false, null,
            "https://www.youtube.com/@channel", "Korean", 24, true, true, true, null, false,
            [new YouTubeDiscoveredVideo("v0", "A video", "https://youtu.be/v0", VideoImportStatus.Failed)],
            System.Collections.Immutable.ImmutableHashSet<string>.Empty, false, false, true, null,
            retrying, retrying ? "v0" : null, []);
        static (SwiftView Parent, int Index)? Place(SwiftView node, SwiftView wanted)
        {
            for (var index = 0; index < node.Children.Count; index++)
                if (ReferenceEquals(node.Children[index], wanted))
                    return (node, index);
                else if (Place(node.Children[index], wanted) is { } below)
                    return below;
            return null;
        }
        var faults = new List<string>();
        var drawn = new List<string>();
        foreach (var language in new[] { "en", "ko" })
        foreach (var page in new[] { 402d, 1000d })
        foreach (var retrying in new[] { false, true })
        foreach (var which in new[] { "import row", "channel's video row" })
        {
            var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
            string Words(string key) => SentenceStudio.LocalizationManager.Instance.GetString(key, culture);
            if (Words("Import_Retry") == "Import_Retry" || (language == "ko") != Words("Import_Retry").Any(letter => letter >= '가'))
                throw new Exception($"The app's {language} strings were not read: Retry is \"{Words("Import_Retry")}\".");
            (double Wide, double High) Retry(double scale)
            {
                var look = new SourceUiStyle(SourceUiAppearance.FromSelection(
                    AppearanceSelection.Default.WithFontScale(scale)), page);
                SwiftView row;
                if (which == "import row")
                {
                    var state = History(retrying);
                    row = (SwiftView)typeof(YouTubeImportView).GetMethod("ImportRow", flags)!
                        .Invoke(null, [import, state, state.DisplayedImports[0], look, (Func<string, string>)Words, opens])!;
                }
                else
                {
                    var state = Videos(retrying);
                    row = (SwiftView)typeof(YouTubeChannelView).GetMethod("VideoRow", flags)!
                        .Invoke(null, [channel, state, state.Videos[0], 0, look, (Func<string, string>)Words])!;
                }
                using (row)
                {
                    var id = $"{row.AccessibilityIdentifier}.retry";
                    var retry = Find(row, id) ?? throw new Exception($"The {which} has no Retry ({id}).");
                    var (parent, index) = Place(row, retry) ?? throw new Exception($"The {which}'s Retry has no place in it.");
                    parent.RemoveAt(index);
                    using var alone = Views.HStack(retry);
                    var mask = PaintedMask(alone, 400, 160);
                    var perPoint = mask[0].Length / 400d;
                    var columns = Enumerable.Range(0, mask[0].Length).Where(x => mask.Any(line => line[x])).ToArray();
                    var lines = Enumerable.Range(0, mask.Length).Where(y => mask[y].Any(pixel => pixel)).ToArray();
                    return ((columns[^1] + 1 - columns[0]) / perPoint, (lines[^1] + 1 - lines[0]) / perPoint);
                }
            }
            var (small, large) = (Retry(AppearanceSelection.DefaultFontScale), Retry(AppearanceSelection.MaxFontScale));
            var what = $"Retry of the {which}{(retrying ? ", its retry running" : "")} ({language}, a {page}-point page)";
            drawn.Add($"{what}: {small.Wide:0.#} by {small.High:0.#} at text size {AppearanceSelection.DefaultFontScale:0.##}, {large.Wide:0.#} by {large.High:0.#} at {AppearanceSelection.MaxFontScale:0.##}");
            // Issue 421: on a phone 16 more points of the width are padding, which does not grow,
            // and the height starts from the source's floor of 36 points, which the text at the
            // default size does not reach: there the width less those 16 points must be a
            // quarter larger, and the button higher than the floor.
            var phone = page < 768;
            var grew = retrying
                ? large.Wide >= small.Wide + 15 && large.High >= small.High
                : phone
                    ? large.Wide - 16 >= (small.Wide - 16) * 1.25 && large.High >= small.High + 3
                    : large.Wide >= small.Wide * 1.25 && large.High >= small.High * 1.25;
            if (!grew)
                faults.Add($"{what} is {small.Wide:0.#} by {small.High:0.#} points at the default text size and {large.Wide:0.#} by {large.High:0.#} at the largest: {(retrying ? "not 15 points wider" : phone ? "not a quarter wider without its phone padding, or not 3 points higher" : "not a quarter larger each way")}");
        }
        if (Environment.GetEnvironmentVariable("ISSUE_354_DRAWN") is not null)
            Console.WriteLine(string.Join(Environment.NewLine, drawn));
        if (faults.Count > 0)
            throw new Exception($"{faults.Count} of {drawn.Count} buttons: {string.Join("; ", faults)}.");
    }),
    // Issue 421: the source's phone rules (app.css, up to 767.98px) give every .btn 16px of
    // padding each side and .btn-sm a minimum height of 36px, and Retry had 8 points each side
    // and no minimum at every width: 75 by 31 points on an iPhone at the default text size. This
    // takes Retry out of the pages' own rows as the issue 354 case does (the import row and the
    // channel's video row, in English and Korean, resting and with its spinner) and draws it
    // alone at the default text size for a 402-point page and a 1000-point one. On the phone it
    // must be at least 36 points high and 16 points wider than on the wide page (8 more each
    // side), within a point of drawing. ISSUE_421_DRAWN prints every measurement.
    ("YouTube rows: on a phone Retry has the source's small-button height and side padding (issue 421)", () =>
    {
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var created = new DateTime(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);
        using var import = new YouTubeImportCoordinator(null!, null!,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<YouTubeImportCoordinator>.Instance);
        using var channel = new YouTubeChannelCoordinator(null!, null!,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<YouTubeChannelCoordinator>.Instance);
        var opens = new YouTubeImportActions(_ => { }, null, null);
        YouTubeImportState History(bool retrying) => new(true, false, YouTubeImportTab.History, "",
            false, false, false, false, [], 0, "", null, null, false, [], false,
            [new("1", "A video", true, null, VideoImportStatus.Failed, null, created, null, false)],
            1, retrying ? "1" : null, []);
        YouTubeChannelState Videos(bool retrying) => new(true, false, false, false, false, false, null,
            "https://www.youtube.com/@channel", "Korean", 24, true, true, true, null, false,
            [new YouTubeDiscoveredVideo("v0", "A video", "https://youtu.be/v0", VideoImportStatus.Failed)],
            System.Collections.Immutable.ImmutableHashSet<string>.Empty, false, false, true, null,
            retrying, retrying ? "v0" : null, []);
        static (SwiftView Parent, int Index)? Place(SwiftView node, SwiftView wanted)
        {
            for (var index = 0; index < node.Children.Count; index++)
                if (ReferenceEquals(node.Children[index], wanted))
                    return (node, index);
                else if (Place(node.Children[index], wanted) is { } below)
                    return below;
            return null;
        }
        var faults = new List<string>();
        var drawn = new List<string>();
        foreach (var language in new[] { "en", "ko" })
        foreach (var retrying in new[] { false, true })
        foreach (var which in new[] { "import row", "channel's video row" })
        {
            var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
            string Words(string key) => SentenceStudio.LocalizationManager.Instance.GetString(key, culture);
            if (Words("Import_Retry") == "Import_Retry" || (language == "ko") != Words("Import_Retry").Any(letter => letter >= '가'))
                throw new Exception($"The app's {language} strings were not read: Retry is \"{Words("Import_Retry")}\".");
            (double Wide, double High) Retry(double page)
            {
                var look = new SourceUiStyle(SourceUiAppearance.FromSelection(AppearanceSelection.Default), page);
                SwiftView row;
                if (which == "import row")
                {
                    var state = History(retrying);
                    row = (SwiftView)typeof(YouTubeImportView).GetMethod("ImportRow", flags)!
                        .Invoke(null, [import, state, state.DisplayedImports[0], look, (Func<string, string>)Words, opens])!;
                }
                else
                {
                    var state = Videos(retrying);
                    row = (SwiftView)typeof(YouTubeChannelView).GetMethod("VideoRow", flags)!
                        .Invoke(null, [channel, state, state.Videos[0], 0, look, (Func<string, string>)Words])!;
                }
                using (row)
                {
                    var id = $"{row.AccessibilityIdentifier}.retry";
                    var retry = Find(row, id) ?? throw new Exception($"The {which} has no Retry ({id}).");
                    var (parent, index) = Place(row, retry) ?? throw new Exception($"The {which}'s Retry has no place in it.");
                    parent.RemoveAt(index);
                    using var alone = Views.HStack(retry);
                    var mask = PaintedMask(alone, 400, 160);
                    var perPoint = mask[0].Length / 400d;
                    var columns = Enumerable.Range(0, mask[0].Length).Where(x => mask.Any(line => line[x])).ToArray();
                    var lines = Enumerable.Range(0, mask.Length).Where(y => mask[y].Any(pixel => pixel)).ToArray();
                    return ((columns[^1] + 1 - columns[0]) / perPoint, (lines[^1] + 1 - lines[0]) / perPoint);
                }
            }
            var (phone, wide) = (Retry(402), Retry(1000));
            var what = $"Retry of the {which}{(retrying ? ", its retry running" : "")} ({language}, the default text size)";
            drawn.Add($"{what}: {phone.Wide:0.#} by {phone.High:0.#} on a 402-point page, {wide.Wide:0.#} by {wide.High:0.#} on a 1000-point page");
            if (phone.High < 36 - 1)
                faults.Add($"{what} is {phone.High:0.#} points high on a 402-point page, under the source's 36");
            if (phone.Wide < wide.Wide + 16 - 1)
                faults.Add($"{what} is {phone.Wide:0.#} points wide on a 402-point page and {wide.Wide:0.#} on a 1000-point page: not the 16 points wider that 16 points of padding each side in place of 8 make it");
        }
        if (Environment.GetEnvironmentVariable("ISSUE_421_DRAWN") is not null)
            Console.WriteLine(string.Join(Environment.NewLine, drawn));
        if (faults.Count > 0)
            throw new Exception($"{faults.Count} of {drawn.Count} buttons: {string.Join("; ", faults)}.");
    }),
    // Issue 422: the issue 354 case builds a fresh Retry at each app text size. An open page is not
    // built again by the refresh the app runs on its mounted views: ApplicationScene.UpdateCore
    // (a new text size or theme) and ApplicationScene.ViewportChanged (a new width) call
    // SourceUiStyle.RefreshTypography, which gives every node that SourceUiStyle.Text tagged
    // with a role that role's font at the new size, in place. Retry's label has carried the
    // Button role since issue 354, which was read in the code and never drawn. This mounts the
    // pages' own rows once, in a host that stays (a failed import's row and the channel's
    // failed video's row, on an iPhone and at iPad width, in English and Korean, resting and
    // with the retry running), does that refresh with the other text size, and draws the same
    // host again: from the default to the largest and back. Retry's own paint is what differs
    // between the row and a twin whose Retry has no opacity, so it is measured where the page
    // puts it and not taken out of its row. After the refresh the mounted Retry must be as wide
    // and as high as one built fresh at the new size, the row must be as high and reach as far
    // as a fresh one, and between the two sizes Retry must differ as the issue 354 case asks (a
    // quarter each way resting on wide pages, with the phone padding and minimum height
    // allowed for; 15 points wider and no lower with its spinner, which keeps its size on
    // this host). ISSUE_422_DRAWN prints every measurement.
    ("YouTube rows: a mounted row's Retry takes a new app text size when the fonts are refreshed, as one built fresh (issue 422)", () =>
    {
        const double margin = 100;
        const double high = 240;
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var created = new DateTime(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);
        using var import = new YouTubeImportCoordinator(null!, null!,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<YouTubeImportCoordinator>.Instance);
        using var channel = new YouTubeChannelCoordinator(null!, null!,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<YouTubeChannelCoordinator>.Instance);
        var opens = new YouTubeImportActions(_ => { }, null, null);
        YouTubeImportState History(bool retrying) => new(true, false, YouTubeImportTab.History, "",
            false, false, false, false, [], 0, "", null, null, false, [], false,
            [new("1", "A video", true, null, VideoImportStatus.Failed, null, created, null, false)],
            1, retrying ? "1" : null, []);
        YouTubeChannelState Videos(bool retrying) => new(true, false, false, false, false, false, null,
            "https://www.youtube.com/@channel", "Korean", 24, true, true, true, null, false,
            [new YouTubeDiscoveredVideo("v0", "A video", "https://youtu.be/v0", VideoImportStatus.Failed)],
            System.Collections.Immutable.ImmutableHashSet<string>.Empty, false, false, true, null,
            retrying, retrying ? "v0" : null, []);
        var faults = new List<string>();
        var drawn = new List<string>();
        foreach (var language in new[] { "en", "ko" })
        foreach (var page in new[] { 402d, 1000d })
        foreach (var retrying in new[] { false, true })
        foreach (var which in new[] { "import row", "channel's video row" })
        foreach (var (from, to) in new[] { (AppearanceSelection.DefaultFontScale, AppearanceSelection.MaxFontScale),
            (AppearanceSelection.MaxFontScale, AppearanceSelection.DefaultFontScale) })
        {
            var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
            string Words(string key) => SentenceStudio.LocalizationManager.Instance.GetString(key, culture);
            if (Words("Import_Retry") == "Import_Retry" || (language == "ko") != Words("Import_Retry").Any(letter => letter >= '가'))
                throw new Exception($"The app's {language} strings were not read: Retry is \"{Words("Import_Retry")}\".");
            // The Form row of a page that wide (the page less its margins and the row's insets).
            var rowWidth = page - 72;
            SourceUiAppearance At(double scale) =>
                SourceUiAppearance.FromSelection(AppearanceSelection.Default.WithFontScale(scale));
            // The page's own row at that text size, in a column of the row's width; its twin
            // has a Retry that takes its room and paints nothing.
            SwiftView Row(double scale, bool retryShows)
            {
                var look = new SourceUiStyle(At(scale), page);
                SwiftView row;
                if (which == "import row")
                {
                    var state = History(retrying);
                    row = (SwiftView)typeof(YouTubeImportView).GetMethod("ImportRow", flags)!
                        .Invoke(null, [import, state, state.DisplayedImports[0], look, (Func<string, string>)Words, opens])!;
                }
                else
                {
                    var state = Videos(retrying);
                    row = (SwiftView)typeof(YouTubeChannelView).GetMethod("VideoRow", flags)!
                        .Invoke(null, [channel, state, state.Videos[0], 0, look, (Func<string, string>)Words])!;
                }
                var id = $"{row.AccessibilityIdentifier}.retry";
                var retry = Find(row, id) ?? throw new Exception($"The {which} has no Retry ({id}).");
                if (!retryShows)
                    retry.WithOpacity(0);
                return Views.VStack(row).WithFixedWidth(rowWidth);
            }
            // Retry's paint (what the row paints and its twin does not), how far the row's paint
            // reaches on either side of the row, and how high the row is painted.
            (double Wide, double High, double Left, double Right, double RowHigh) Measure(bool[][] with, bool[][] without)
            {
                var perPoint = with[0].Length / (rowWidth + 2 * margin);
                var columns = Enumerable.Range(0, with[0].Length).ToArray();
                var lines = Enumerable.Range(0, with.Length).ToArray();
                var retryColumns = columns.Where(x => lines.Any(y => with[y][x] != without[y][x])).ToArray();
                var retryLines = lines.Where(y => columns.Any(x => with[y][x] != without[y][x])).ToArray();
                if (retryColumns.Length == 0)
                    throw new Exception($"The {which}'s Retry paints nothing its twin without it does not: this is the measuring, not the row.");
                var painted = columns.Where(x => with.Any(line => line[x])).ToArray();
                var paintedLines = lines.Where(y => with[y].Any(pixel => pixel)).ToArray();
                return ((retryColumns[^1] + 1 - retryColumns[0]) / perPoint, (retryLines[^1] + 1 - retryLines[0]) / perPoint,
                    painted[0] / perPoint - margin, (painted[^1] + 1) / perPoint - margin,
                    (paintedLines[^1] + 1 - paintedLines[0]) / perPoint);
            }
            using var shown = Row(from, true);
            using var twin = Row(from, false);
            var (shownHost, twinHost) = (SwiftUIHost.CreateView(shown), SwiftUIHost.CreateView(twin));
            (double Wide, double High, double Left, double Right, double RowHigh) before, after, fresh;
            try
            {
                before = Measure(HostMask(shownHost, rowWidth + 2 * margin, high),
                    HostMask(twinHost, rowWidth + 2 * margin, high));
                // The new text size, as ApplicationScene.UpdateCore gives it to what is mounted.
                foreach (var mounted in new[] { shown, twin })
                    SourceUiStyle.RefreshTypography(mounted, At(to), page);
                // SwiftUI applies a mounted view's changes on the run loop.
                Foundation.NSRunLoop.Current.RunUntil(Foundation.NSDate.FromTimeIntervalSinceNow(0.05));
                after = Measure(HostMask(shownHost, rowWidth + 2 * margin, high),
                    HostMask(twinHost, rowWidth + 2 * margin, high));
            }
            finally
            {
                SwiftUIHost.DetachView(shown, shownHost);
                SwiftUIHost.DetachView(twin, twinHost);
            }
            using (var freshShown = Row(to, true))
            using (var freshTwin = Row(to, false))
                fresh = Measure(PaintedMask(freshShown, rowWidth + 2 * margin, high),
                    PaintedMask(freshTwin, rowWidth + 2 * margin, high));
            var what = $"Retry in the mounted {which}{(retrying ? ", its retry running" : "")} ({language}, a {page}-point page), text size {from:0.##} refreshed to {to:0.##}";
            drawn.Add($"{what}: {before.Wide:0.#} by {before.High:0.#} before, {after.Wide:0.#} by {after.High:0.#} after, built fresh at {to:0.##} {fresh.Wide:0.#} by {fresh.High:0.#}; the row {before.RowHigh:0.#} high before, {after.RowHigh:0.#} high and painted {after.Left:0.#} to {after.Right:0.#} after, fresh {fresh.RowHigh:0.#} high and {fresh.Left:0.#} to {fresh.Right:0.#}");
            var (small, large) = to > from ? (before, after) : (after, before);
            var phone = page < 768;
            var differs = retrying
                ? large.Wide >= small.Wide + 15 && large.High >= small.High
                : phone
                    ? large.Wide - 16 >= (small.Wide - 16) * 1.25 && large.High >= small.High + 3
                    : large.Wide >= small.Wide * 1.25 && large.High >= small.High * 1.25;
            if (!differs)
                faults.Add($"{what} is {before.Wide:0.#} by {before.High:0.#} points before and {after.Wide:0.#} by {after.High:0.#} after: {(retrying ? "not 15 points apart in width" : phone ? "not a quarter apart in width without its phone padding, or not 3 points apart in height" : "not a quarter apart each way")}");
            else if (Math.Abs(after.Wide - fresh.Wide) > 1 || Math.Abs(after.High - fresh.High) > 1)
                faults.Add($"{what} is {after.Wide:0.#} by {after.High:0.#} points; one built at {to:0.##} is {fresh.Wide:0.#} by {fresh.High:0.#}");
            else if (Math.Abs(after.RowHigh - fresh.RowHigh) > 1 || Math.Abs(after.Left - fresh.Left) > 1 || Math.Abs(after.Right - fresh.Right) > 1)
                faults.Add($"{what}: the row is {after.RowHigh:0.#} points high and painted from {after.Left:0.#} to {after.Right:0.#}; one built at {to:0.##} is {fresh.RowHigh:0.#} high and painted from {fresh.Left:0.#} to {fresh.Right:0.#}");
            else if (after.Left < -1 || after.Right > rowWidth + 1)
                faults.Add($"{what}: the row is painted from {after.Left:0.#} to {after.Right:0.#}, past its {rowWidth} points");
        }
        if (Environment.GetEnvironmentVariable("ISSUE_422_DRAWN") is not null)
            Console.WriteLine(string.Join(Environment.NewLine, drawn));
        if (faults.Count > 0)
            throw new Exception($"{faults.Count} of {drawn.Count} refreshes: {string.Join("; ", faults)}.");
    }),
    // Issue 336 (from issue 278): since bridge 0.1.0-preview.67 a row gives each child its own
    // width unless a frame is put directly around the row, and pull request 284 read and drew
    // only the rows that set a minimum height. This one takes the rows the pages build: on each
    // page the cases here already build, every HStack with two or more children of which none
    // fills the width, one row of each shape, at most eight a page. Each is drawn alone twice:
    // as it is at the page's width, and with every child at its ideal width (fixed size on the
    // children, not on the row: the bridge applies a row's fixed size outside its minimum
    // height frame, and that frame would squeeze both drawings alike). When the row with its
    // children at their ideal widths fits the page, the row as it is must be painted as high
    // and no narrower; if not, a child was given less than it measured. The case first shows
    // that this finds a known squeeze. Until bridge 0.1.0-preview.71 that was the quiz's two
    // buttons with a minimum height on their plain row; the bridge mended that row, so it is
    // now one the comparison must keep, and the known squeeze is the same two buttons in a
    // plain row of their own with a fixed width 40 points less than they need (issue 398;
    // issues 436 and 445 are the old check failing on the mended bridge).
    // Issue 395: a frame that squeezes a row shows most when the row is nearly full, so every
    // page is built and its rows drawn at the default and the largest app text size, in the
    // app's own English and Korean strings, and 330, 402 and 951 points wide (a small iPhone,
    // an iPhone and an iPad, as the issue 277 case), each with a page style of that width and
    // text size. The vocabulary list is drawn 1000 points wide as well, the width this case
    // drew it at before; with its filter panel shown its grid has two columns there at the
    // default text size and one at the largest, as at 951 (BrowserPage.CardColumns), and a
    // row is drawn alone at the page's width whatever the columns. One line is printed for each
    // page in each combination, then how many rows were compared in each combination of text
    // size, language and width, and at each of the three: none compared in one combination
    // fails the case, since it would then say nothing about it. The totals of the three apart
    // would not show that, and the case first checks that its own count does.
    // Issue 397: a row that paints its own surface (the matching summary's two counts in their
    // card, a status badge) is compared by what is painted on the surface, not by the surface,
    // which is as wide as its room whatever is in it. The case first shows that such a row is
    // compared and that a squeeze on a surface is found.
    ("Rows: no row a page builds squeezes a child below its own width (issue 336)", () =>
    {
        SwiftView Quiz(SourceUiStyle look, Func<string, string> words)
        {
            var items = new List<SwiftView>();
            QuizQuestionView.Add(items, QuizCorrection(), "", false, false, look, words,
                _ => { }, _ => { }, false, _ => { }, () => { }, _ => { }, () => { }, () => { },
                () => { }, () => { }, _ => { }, (_, _) => { }, () => { }, () => { }, null,
                QuizFeedbackView.Override(look, words, () => { }));
            return Views.VStack(items.ToArray());
        }
        // The comparison finds a squeeze. First the rows it must keep: the row of Submit and "I
        // was correct" as the quiz builds it, the same with a minimum height on it, and the same
        // as a plain row (not measured, WithStackingWhenTooWide off). Until bridge
        // 0.1.0-preview.71 that last one was the known squeeze (294 points painted instead of
        // 312 at 402: pull request 284); the bridge mended it there (a row that sets a minimum
        // height keeps its children's widths), so on the pinned bridge it is a row to keep, and
        // one found squeezed again is the bridge's fault come back.
        // Then a row that is squeezed on any bridge (issue 398): the same two buttons in a plain
        // row of their own with a fixed width 40 points less than they need. (The quiz's own
        // row fills the width, and the bridge refuses a fixed width on such a row.) That it is
        // squeezed is first shown without the comparison (ButtonRowFit): each button is drawn by
        // itself, the row without the fixed width paints them in one row as wide as they need,
        // and with it does not. Only then must the comparison say squeezed.
        // (Issue 395: when this check of the comparison fails, the pages' rows are still drawn and
        // their lines printed, and the case fails at its end with what the check said: a
        // comparison that misses the known squeeze proves nothing, but what it measured is
        // there to read.)
        string? missesTheKnownSqueeze = null;
        try
        {
            using (var quiz = Quiz(style, QuizEnglish))
            {
                var pair = RowsNoChildFills(quiz).SingleOrDefault(row =>
                        Find(row, "native.quiz.correction") is not null && Find(row, "native.quiz.override") is not null)
                    ?? throw new Exception("The quiz no longer has one row that holds Submit and I was correct and has no child that fills.");
                var asBuilt = RowSqueeze(pair, 402);
                if (asBuilt.Verdict != "kept")
                    throw new Exception($"The quiz's two buttons as built: {asBuilt.Verdict} ({asBuilt.Detail}).");
                pair.WithMinimumHeight(60);
                var measured = RowSqueeze(pair, 402);
                if (measured.Verdict != "kept")
                    throw new Exception($"The quiz's two buttons in their measured row with a minimum height: {measured.Verdict} ({measured.Detail}).");
                pair.WithStackingWhenTooWide(false);
                var plain = RowSqueeze(pair, 402);
                if (plain.Verdict != "kept")
                    throw new Exception($"The quiz's two buttons in a plain row with a minimum height: {plain.Verdict} ({plain.Detail}). The bridge has kept such a row's widths since 0.1.0-preview.71.");
            }
            var submit = style.QuizPrimaryButton(QuizEnglish("VocabQuiz_SubmitAnswer"), "checkmark", () => { }, leadingSymbol: true);
            using (var narrow = Views.HStack(submit, QuizFeedbackView.Override(style, QuizEnglish, () => { })))
            {
                narrow.Spacing = SourceUiLayout.ItemGap;
                var roomy = ButtonRowFit(narrow, 402);
                if (!roomy.OneRow)
                    throw new Exception($"The quiz's two buttons in a plain row of their own should be one row as wide as they need: {roomy.Detail}.");
                var unframed = RowSqueeze(narrow, 402);
                if (unframed.Verdict != "kept")
                    throw new Exception($"The quiz's two buttons in a plain row of their own: {unframed.Verdict} ({unframed.Detail}).");
                var fixedWidth = Math.Floor(roomy.Needed) - 40;
                narrow.WithFixedWidth(fixedWidth);
                var tight = ButtonRowFit(narrow, 402);
                if (tight.OneRow)
                    throw new Exception($"The quiz's two buttons in a row {fixedWidth:0.#} points wide, 40 less than they need, are still drawn at their own sizes ({tight.Detail}): this row is not squeezed, so it cannot show that the comparison finds one.");
                var framed = RowSqueeze(narrow, 402);
                if (framed.Verdict != "squeezed")
                    throw new Exception($"The quiz's two buttons in a row {fixedWidth:0.#} points wide, 40 less than they need ({tight.Detail}), should be found squeezed, and the comparison says {framed.Verdict} ({framed.Detail}): it would miss a squeezed row.");
                Console.WriteLine($"     The known squeeze is found: the quiz's two buttons in a row {fixedWidth:0.#} points wide are {tight.Detail}; the comparison: {framed.Detail}.");
            }
        }
        catch (Exception missed)
        {
            missesTheKnownSqueeze = missed.Message;
        }
        // Checked apart from the known squeeze above, so that one failing does not hide the other.
        string? missesOnASurface = null;
        try
        {
            // Issue 397: a row that paints its own surface is compared by what is on the surface.
            // The matching summary's two counts sit in a card 320 points wide, which was "wide"
            // whatever was in it; they are compared now and kept. And the comparison finds a
            // squeeze on a surface: a card 150 points wide (a fixed width, which RoomInRow does
            // not read) around a line that needs more wraps it, and the line at its own width
            // fits the page.
            using (var summary = VocabularyMatchingCompleteView.Render(
                new NativeMatchingState(NativePhase.Summary, MatchedPairs: 6, TotalPairs: 6), style,
                key => SentenceStudio.LocalizationManager.Instance.GetString(key, System.Globalization.CultureInfo.GetCultureInfo("en")), () => { }))
            {
                var counts = RowsNoChildFills(summary).SingleOrDefault(HasBackground)
                    ?? throw new Exception("The matching summary no longer has one row that paints its own surface and has no child that fills.");
                var onCard = RowSqueeze(counts, 402);
                if (onCard.Verdict != "kept")
                    throw new Exception($"The matching summary's two counts in their card should be compared and kept, and the comparison says {onCard.Verdict} ({onCard.Detail}).");
                Console.WriteLine($"     A row on its own surface is compared: the matching summary's two counts are {onCard.Detail}.");
            }
        }
        catch (Exception missed)
        {
            missesOnASurface = missed.Message;
        }
        try
        {
            using (var narrow = Views.HStack(
                    style.Text(Views.Text("Words enough to need two lines"), SourceTextRole.Body1),
                    style.Text(Views.Text("12"), SourceTextRole.Body1))
                .WithPadding(SourceUiLayout.CardInset).WithRoundedSurface("#FFFFFF", "#1C1C1E", 16).WithFixedWidth(150))
            {
                var wrapped = RowSqueeze(narrow, 402);
                if (wrapped.Verdict != "squeezed")
                    throw new Exception($"A line wrapped by its card's fixed width should be found squeezed, and the comparison says {wrapped.Verdict} ({wrapped.Detail}): it would miss a row squeezed on its own surface.");
                Console.WriteLine($"     A squeeze on a surface is found: a line in a card 150 points wide is {wrapped.Detail}.");
            }
        }
        catch (Exception missed)
        {
            missesOnASurface = missesOnASurface is null ? missed.Message : $"{missesOnASurface} {missed.Message}";
        }
        var created = new DateTime(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);
        using var import = new YouTubeImportCoordinator(null!, null!,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<YouTubeImportCoordinator>.Instance);
        using var channel = new YouTubeChannelCoordinator(null!, null!,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<YouTubeChannelCoordinator>.Instance);
        var opens = new YouTubeImportActions(_ => { }, null, null);
        // Issue 479: the two YouTube pages whole and loaded, from the app's own coordinators
        // opened for an owner over an import service that answers from memory
        // (Issue479YouTubePages.cs): two channels, three imports, a video link with its caption
        // tracks and transcript, and the first channel's four videos. The two coordinators
        // above have not opened: the pages built from them are the pages before they open.
        using var youTube = Issue479YouTubePages.Open();
        var duplicateActions = new VocabularyDuplicateActions(() => { }, () => { }, _ => { }, _ => { });
        // Issue 396: the whole pages the test project compiles and can build from state.
        var quizPrompt = new NativeQuizPrompt("w-1", "맑아요", "Korean", null, null,
            IsTargetLanguagePrompt: true, ShowWrittenPrompt: true, CanPlayPromptAudio: true,
            ShowPhoto: false, TargetLanguageEngaged: true);
        var quizInputs = new QuizViewInputs(string.Empty, CorrectionCompleted: false, Busy: false,
            CanRetry: true, AnswerShouldFocus: false, SentenceInput: "맑아요 sentence");
        SwiftView QuizPage(NativeQuizState state, SourceUiStyle look, Func<string, string> words) =>
            QuizView.Page(look, state, quizInputs, words, QuizActionsThatDoNothing());
        var quizSummary = new NativeQuizState(NativePhase.Summary, NativeDestination.VocabularyQuiz,
            TotalTurns: 3, CorrectCount: 2, RoundsCompleted: 1,
            Results:
            [
                new NativeQuizResult("w-1", "맑아요", "it is clear", WasCorrect: true),
                new NativeQuizResult("w-2", "부엌", "kitchen", WasCorrect: false),
                new NativeQuizResult("w-3", "장마", "rainy season", WasCorrect: true),
            ]);
        var learningDetails = new NativeQuizLearningDetails(LearningStatus.Learning, 8, 6, 0.75f,
            3, 1, 2.5f, 0.4f, created.AddDays(3), 4, 2.5f, true, "Text", false,
            "NativeVocabQuiz_ModeFocusRecognition", 2);
        // Issue 480: what Sam's other pages are built from. An open conversation that can write
        // (a proposal's card is drawn only then), a protected change waiting for its
        // confirmation, a refusal, a goal Sam asks to remember, an activity Sam offers and a
        // plan suggestion.
        var samOpen = new NativeSamState(IsVisible: true, IsOpen: true, Status: NativeSamStatus.Ready,
            PersonaCulture: "en", ConversationId: "c-1", HasLearnerSpoken: true, ReportingAvailable: true,
            IsDurableHistoryAvailable: true, SamWriteAvailable: true);
        var samWrite = new SentenceStudio.Contracts.Coach.CoachWriteOperationDto
        {
            OperationId = "w-1", ConversationId = "c-1",
            ChangeKind = SentenceStudio.Contracts.Coach.CoachWriteChangeKind.VocabularyEdit,
            RiskClass = SentenceStudio.Contracts.Coach.CoachWriteRiskClass.WriteHard,
            Status = SentenceStudio.Contracts.Coach.CoachWriteStatus.Proposed, ApprovalMode = "confirm",
            Summary = "Change the meaning of 맑아요 to \"it is clear\"", Lines = ["맑아요: it is clear"],
            ExpiresAtUtc = new DateTime(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            RequiresConfirmation = true, IsReversible = false,
        };
        var samLimitation = new SentenceStudio.Contracts.Coach.CoachLimitationDto
        {
            AffectedCount = 412,
            Alternatives = [SentenceStudio.Contracts.Coach.CoachAlternativeCode.RemoveOneListAtATime,
                SentenceStudio.Contracts.Coach.CoachAlternativeCode.TakeAShorterSession],
            ShorterSession = new SentenceStudio.Contracts.Coach.CoachShorterSessionOfferDto(5, 10, true),
        };
        var samGoal = new SentenceStudio.Contracts.LearnerMemory.CoachMemoryFactDto("f-1",
            SentenceStudio.Contracts.LearnerMemory.CoachMemoryKind.PersistentStudyGoal,
            SentenceStudio.Contracts.LearnerMemory.CoachMemoryStatus.Candidate,
            SentenceStudio.Contracts.LearnerMemory.CoachMemoryScope.TargetLanguage, "ko",
            new SentenceStudio.Contracts.LearnerMemory.CoachMemoryValueDto(), "Pass TOPIK II",
            SentenceStudio.Contracts.LearnerMemory.CoachMemoryProvenance.UserExplicit,
            1, created, created, null, null, null, null, 1);
        var samActivity = new SentenceStudio.Contracts.Coach.CoachActivityLaunchDto
        {
            Activity = SentenceStudio.Contracts.Coach.CoachActivityKind.Conversation,
            Language = "Korean", ScenarioName = "Asking for Directions",
        };
        var samSuggestion = new SentenceStudio.Contracts.Coach.PendingCoachSuggestionDto
        {
            SuggestionId = "s-1", Delta = new SentenceStudio.Contracts.Coach.CoachConstraintDeltaDto(),
            Rationale = "A shorter plan for today, with more review.",
            Preview = new SentenceStudio.Contracts.Coach.CoachPlanDiffDto
            {
                BeforePlanVersion = "1", AfterPlanVersion = "2", IsPreview = true,
                AddedItemCount = 1, RemovedItemCount = 2, EstimatedMinutesBefore = 30, EstimatedMinutesAfter = 20,
            },
            AcceptLabel = "Accept", RejectLabel = "Reject", CreatedAtUtc = created,
            ExpiresAtUtc = new DateTime(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        };
        // Each page is built for the combination's page style and strings. A page with a width
        // of its own is drawn at that width only, once for each text size and language.
        var pages = new (string Name, double? Only, Func<SourceUiStyle, Func<string, string>, SwiftView> Build)[]
        {
            ("Recent lookups", null, (look, words) => RecentLookupsView.Page(Ready(withDestinations, withoutDestinations), look, words, actions)),
            ("Vocabulary list", null, (look, words) => VocabularyListView.Page(ListState(), look, words, ListActions())),
            ("Vocabulary list as a list", null, (look, words) => VocabularyListView.Page(ListState(listMode: true), look, words, ListActions())),
            ("Vocabulary list at 1000 points", 1000, (look, words) => VocabularyListView.Page(ListState(), look, words, ListActions())),
            ("Vocabulary editor", null, (look, words) => VocabularyWordEditView.Page(WordState(history: true), look, words, WordActions())),
            ("Vocabulary duplicates", null, (look, words) => VocabularyDuplicatesView.Page(DuplicatePanel(), look, words, duplicateActions)),
            ("Resources", null, (look, words) => LearningResourcesView.Page(Resources(), null, look, words, ResourceActions())),
            ("Resources as a list", null, (look, words) => LearningResourcesView.Page(Resources() with { ViewMode = NativeResourceViewMode.List },
                null, look, words, ResourceActions())),
            ("Quiz correction", null, Quiz),
            ("Matching complete", null, (look, words) => VocabularyMatchingCompleteView.Render(
                new NativeMatchingState(NativePhase.Summary, MatchedPairs: 6, TotalPairs: 6), look, words, () => { })),
            // Issue 479: the whole pages, loaded. The import page has its toolbar and its tabs
            // over each tab's rows; the channel page its Save, its form and its videos.
            ("YouTube import page, Import History", null, (look, words) => youTube.ImportPage(YouTubeImportTab.History, look, words)),
            ("YouTube channel page with its videos", null, (look, words) => youTube.ChannelPage(look, words)),
            // Issue 396.
            ("Quiz page, a typed question", null, (look, words) => QuizPage(new NativeQuizState(NativePhase.Ready,
                NativeDestination.VocabularyQuiz, Prompt: quizPrompt, Mode: "Text", CanSubmit: true,
                CurrentTurn: 3, TurnsInRound: 10, TotalTurns: 10, TurnId: "t-1"), look, words)),
            ("Quiz page, four choices", null, (look, words) => QuizPage(new NativeQuizState(NativePhase.Ready,
                NativeDestination.VocabularyQuiz, Prompt: quizPrompt,
                Choices: [new("it is clear"), new("kitchen"), new("rainy season"), new("many")],
                Mode: "MultipleChoice", CanSubmit: true, CurrentTurn: 3, TurnsInRound: 10,
                TotalTurns: 10, TurnId: "t-1"), look, words)),
            ("Quiz page, the correction", null, (look, words) => QuizPage(QuizCorrection(), look, words)),
            ("Quiz page, a sentence that was not graded", null, (look, words) => QuizPage(new NativeQuizState(NativePhase.Error,
                NativeDestination.VocabularyQuiz, Prompt: quizPrompt, Mode: "Sentence",
                ErrorKey: NativeText.SaveFailed, CurrentTurn: 1, TurnsInRound: 10,
                Sentence: new NativeQuizSentencePrompt("w-1", "맑아요", "Korean"), TurnId: "t-1")
            {
                SentenceResults = [new SentenceStudio.Shared.Models.VocabQuizSentenceGrade(
                    "맑아요 sentence", false, "", null, null, "", "", "", "", GradeUnavailable: true)]
            }, look, words)),
            ("Quiz page, the summary", null, (look, words) => QuizPage(quizSummary, look, words)),
            ("Quiz summary", null, (look, words) =>
            {
                var items = new List<SwiftView>();
                if (QuizSummaryView.Add(items, quizSummary, true, look, words, () => { }, () => { }, () => { }) is { } footer)
                    items.Add(footer);
                return Views.VStack(items.ToArray());
            }),
            ("Quiz learning details", null, (look, words) => QuizLearningDetailsView.Page(learningDetails, look, words, () => { })),
            ("Resources filter sheet", null, (look, words) => LearningResourcesView.FilterSheet(
                Resources() with { Sheet = new NativeResourceFilterDraft("Video", null, NativeResourceSort.Added, false) },
                look, words, new LearningResourceFilterActions(_ => { }, _ => { }, _ => { }, () => { }, () => { }, () => { }))),
            ("Vocabulary filter sheet", null, (look, words) => VocabularyListView.PhoneFilterSheet(
                ListState() with { SheetSortField = "updated", SheetSortDescending = false }, look, words,
                new VocabularyFilterActions((_, _) => { }, _ => { }, () => { }, () => { }, () => { }))),
            ("Resources, wide", 1000, (look, words) => LearningResourcesView.Page(Resources(), null, look, words, ResourceActions())),
            ("Vocabulary editor, wide", 1000, (look, words) => VocabularyWordEditView.Page(WordState(history: true), look, words, WordActions())),
            ("YouTube import as it opens", null, (look, words) => YouTubeImportView.Page(import, look, words, opens)),
            ("YouTube import page, My Channels", null, (look, words) => youTube.ImportPage(YouTubeImportTab.Channels, look, words)),
            ("YouTube import page, Single Video", null, (look, words) => youTube.ImportPage(YouTubeImportTab.SingleVideo, look, words)),
            ("YouTube channel as it opens", null, (look, words) => YouTubeChannelView.Page(channel, look, words)),
            // Sam's stream: SamView.cs is compiled in since issue 335.
            ("Sam, a reply", null, (look, words) => SamView.Stream(look, new NativeSamState(PersonaCulture: "en",
                Entries: [SamReply()], ReportingAvailable: true), words, NoSamActions())),
            // Issue 480: the rest of Sam's screen that builds from a state. The header's
            // actions (SamView.HeaderActions) are left out: they are the toolbar's items, which
            // the system lays out, and no row a page builds.
            ("Sam, the composer", null, (look, words) => SamView.Composer(look,
                samOpen with { Draft = "맑아요 is it clear today" }, SamView.Persona(samOpen), words, NoSamActions(),
                out _, out _, out _)),
            ("Sam, two conversations and one being deleted", null, (look, words) => SamView.Conversations(look, samOpen with
            {
                Conversations =
                [
                    new("c-1", "Travel", false, created, 12, IsClosed: false, IsSelected: true),
                    new("c-2", "Ordering at a restaurant", false, created.AddDays(-2), 4, IsClosed: true, IsSelected: false),
                ],
                ConversationDialog = new NativeSamConversationDialog(NativeSamConversationDialogKind.Delete, "c-2", "Ordering at a restaurant"),
            }, words, NoSamActions())),
            ("Sam, a proposal to confirm and a limitation", null, (look, words) => SamView.Stream(look, samOpen with
            {
                Entries =
                [
                    SamReply() with { Write = samWrite },
                    SamReply() with { Id = "m-2", Sequence = 2, Limitation = samLimitation },
                ],
                ActiveWriteId = samWrite.OperationId, ConfirmingWriteId = samWrite.OperationId,
                ConfirmationExpiresAtUtc = created.AddMinutes(5),
            }, words, NoSamActions())),
            ("Sam, a memory card, an activity offer and a suggestion", null, (look, words) => SamView.Stream(look, samOpen with
            {
                Entries = [SamReply()], MemoryCandidate = samGoal, ActivityLaunch = samActivity, Suggestion = samSuggestion,
            }, words, NoSamActions())),
            ("Sam, a memory card being edited", null, (look, words) => SamView.Stream(look, samOpen with
            {
                Entries = [SamReply()], MemoryCandidate = samGoal, MemoryCandidateEdit = "Pass TOPIK II next spring",
            }, words, NoSamActions())),
            // SamSettingsView.cs is compiled in since issue 464.
            ("Sam's settings, what Sam remembers", null, (look, words) => NativeForm.Page(look,
                SamSettingsView.Sections(look, samOpen with
                {
                    Settings = new NativeSamSettingsState(IsAvailable: true),
                    Memory = new NativeSamMemoryState(NativeSamMemoryAvailability.Available, Active: [samGoal], Candidates: [samGoal]),
                }, words, new SamSettingsActions(() => { }, () => { }, () => { }, _ => { }, _ => { }, _ => { },
                    _ => { }, _ => { }, _ => { }, () => { }, () => { }, () => { }, () => { }, () => { })),
                "native.settings.form", "native.settings.screen")),
        };
        // Issue 479: what each loaded YouTube page has to hold every time it is built: what is
        // around its rows (the toolbar's buttons, the tabs) and a row of what was loaded. A
        // page without one was built before it loaded, and walking it would check nothing.
        var loadedPages = new Dictionary<string, string[]>
        {
            ["YouTube import page, My Channels"] = ["native.import.youtube.menu.refresh", "native.import.youtube.add-channel",
                "native.import.youtube.tabs", "native.import.youtube.channel.c-1", "native.import.youtube.channel.c-2"],
            ["YouTube import page, Single Video"] = ["native.import.youtube.menu.refresh", "native.import.youtube.add-channel",
                "native.import.youtube.tabs", "native.import.youtube.url", YouTubeImportView.TranscriptId, "native.import.youtube.save"],
            ["YouTube import page, Import History"] = ["native.import.youtube.menu.refresh", "native.import.youtube.add-channel",
                "native.import.youtube.tabs", "native.import.youtube.import.1", "native.import.youtube.import.2",
                "native.import.youtube.import.3"],
            ["YouTube channel page with its videos"] = ["native.import.youtube.channel.save", "native.import.youtube.channel.language",
                "native.import.youtube.channel.check", "native.import.youtube.channel.video.0", "native.import.youtube.channel.video.3"],
        };
        if (loadedPages.Keys.Except(pages.Select(page => page.Name)).ToArray() is { Length: > 0 } notWalked)
            throw new Exception($"The case no longer walks the loaded YouTube pages: {string.Join(", ", notWalked)}.");
        const int most = 8;
        var scales = new[] { AppearanceSelection.DefaultFontScale, AppearanceSelection.MaxFontScale };
        var languages = new[] { "en", "ko" };
        var widths = new[] { 330d, 402d, 951d };
        var squeezed = new List<string>();
        var (drawnInAll, comparedInAll, pagesInAll) = (0, 0, 0);
        // The rows compared in each combination of text size, language and width a page is
        // built at (a page with a width of its own makes combinations of its own), in the order
        // first met. A combination with none compared says nothing about its rows, and the
        // totals by text size, by language and by width can each be above zero while one is
        // empty: every row at the largest text size in Korean at 330 points could be left out
        // as wider than its room, and the rows compared elsewhere would hide it.
        var comparedAt = new List<(double Scale, string Language, double Width, int Compared)>();
        void Count(double scale, string language, double width, int compared)
        {
            var at = comparedAt.FindIndex(entry => entry.Scale == scale && entry.Language == language && entry.Width == width);
            if (at < 0)
                comparedAt.Add((scale, language, width, compared));
            else
                comparedAt[at] = (scale, language, width, comparedAt[at].Compared + compared);
        }
        static string[] NothingComparedIn(IEnumerable<(double Scale, string Language, double Width, int Compared)> combinations) =>
            combinations.Where(entry => entry.Compared == 0)
                .Select(entry => $"{entry.Language} at text size {entry.Scale:0.##} and {entry.Width} points").ToArray();
        static string Totals<TKey>(IEnumerable<(double Scale, string Language, double Width, int Compared)> combinations,
            string by, Func<(double Scale, string Language, double Width, int Compared), TKey> what) =>
            $"by {by}: {string.Join(", ", combinations.GroupBy(what).Select(group => $"{group.Key}: {group.Sum(entry => entry.Compared)}"))}";
        // The count finds an empty combination: every combination this case draws with three
        // rows compared, but for Korean at the largest text size and 330 points with none.
        // Every text size, language and width then still has rows compared, and that one
        // combination must be named.
        {
            var allWidths = widths.Concat(pages.Where(page => page.Only is not null).Select(page => page.Only!.Value)).Distinct().ToArray();
            var full = (from scale in scales from language in languages from width in allWidths
                select (Scale: scale, Language: language, Width: width, Compared: 3)).ToArray();
            var oneEmpty = full.Select(entry => entry.Scale == AppearanceSelection.MaxFontScale && entry.Language == "ko" && entry.Width == 330
                ? entry with { Compared = 0 } : entry).ToArray();
            if (oneEmpty.GroupBy(entry => entry.Scale).Any(group => group.Sum(entry => entry.Compared) == 0)
                || oneEmpty.GroupBy(entry => entry.Language).Any(group => group.Sum(entry => entry.Compared) == 0)
                || oneEmpty.GroupBy(entry => entry.Width).Any(group => group.Sum(entry => entry.Compared) == 0))
                throw new Exception("The check of the count is wrong: one empty combination left a text size, a language or a width with no row compared.");
            if (NothingComparedIn(full) is { Length: > 0 } wrongly)
                throw new Exception($"The count names combinations with no row compared where every one has three: {string.Join(", ", wrongly)}.");
            if (!NothingComparedIn(oneEmpty).SequenceEqual(["ko at text size 1.5 and 330 points"]))
                throw new Exception($"With no row compared in Korean at the largest text size and 330 points only, the count names \"{string.Join(", ", NothingComparedIn(oneEmpty))}\": it would let an empty combination pass.");
        }
        foreach (var scale in scales)
        foreach (var language in languages)
        foreach (var width in widths)
        {
            var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
            string Words(string key) => SentenceStudio.LocalizationManager.Instance.GetString(key, culture);
            if (Words("Import_Retry") == "Import_Retry" || (language == "ko") != Words("Import_Retry").Any(letter => letter >= '가'))
                throw new Exception($"The app's {language} strings were not read: Retry is \"{Words("Import_Retry")}\".");
            foreach (var (name, only, build) in pages)
            {
                if (only is not null && width != widths[^1])
                    continue;
                var wide = only ?? width;
                var look = new SourceUiStyle(SourceUiAppearance.FromSelection(
                    AppearanceSelection.Default.WithFontScale(scale)), wide);
                var where = $"{name} ({language}, text size {scale:0.##}, {wide} points)";
                using var page = build(look, Words);
                if (loadedPages.TryGetValue(name, out var holds)
                    && holds.Where(id => Find(page, id) is null).ToArray() is { Length: > 0 } absent)
                    throw new Exception($"{where} is not the loaded page: it has no {string.Join(", ", absent)}.");
                var rows = RowsNoChildFills(page);
                var shapes = rows.GroupBy(Shape).Select(shape => shape.First()).ToArray();
                var counts = new Dictionary<string, int>();
                foreach (var row in shapes.Take(most))
                {
                    var (verdict, detail) = RowSqueeze(row, wide);
                    counts[verdict] = counts.GetValueOrDefault(verdict) + 1;
                    var label = AllText(row) is { Length: > 40 } text ? text[..40] : AllText(row);
                    if (verdict == "squeezed")
                        squeezed.Add($"{where}, the row \"{label}\" ({Shape(row)}) is {detail}");
                    if (Environment.GetEnvironmentVariable("ISSUE_336_ROWS") is not null)
                        Console.WriteLine($"     {where}: \"{label}\" {Shape(row)}: {verdict} {detail}");
                }
                var drawn = Math.Min(shapes.Length, most);
                var compared = counts.GetValueOrDefault("kept") + counts.GetValueOrDefault("squeezed");
                pagesInAll++;
                drawnInAll += drawn;
                comparedInAll += compared;
                Count(scale, language, wide, compared);
                Console.WriteLine($"     {where}: {rows.Count} rows with no child that fills, {shapes.Length} shapes, {drawn} drawn; "
                    + $"{compared} compared, {counts.GetValueOrDefault("wide")} wider than their room or painted across it, "
                    + $"{counts.GetValueOrDefault("tall")} taller than the canvas, {counts.GetValueOrDefault("nothing")} paint nothing.");
            }
        }
        Console.WriteLine($"     In all {drawnInAll} rows drawn on {pages.Length} pages built {pagesInAll} times, {comparedInAll} compared, {squeezed.Count} squeezed.");
        Console.WriteLine($"     Rows compared in each combination: {string.Join(", ", comparedAt.Select(entry =>
            $"{entry.Language} {entry.Scale:0.##} {entry.Width}: {entry.Compared}"))}.");
        Console.WriteLine($"     Rows compared {Totals(comparedAt, "text size", entry => $"{entry.Scale:0.##}")}; "
            + $"{Totals(comparedAt, "language", entry => entry.Language)}; {Totals(comparedAt, "width", entry => $"{entry.Width} points")}.");
        var faults = new List<string>();
        if (missesTheKnownSqueeze is not null)
            faults.Add(missesTheKnownSqueeze);
        if (missesOnASurface is not null)
            faults.Add(missesOnASurface);
        if (NothingComparedIn(comparedAt) is { Length: > 0 } unseen)
            faults.Add($"No row was compared in {string.Join("; ", unseen)}, so nothing was checked there.");
        if (squeezed.Count > 0)
            faults.Add($"{squeezed.Count} of {comparedInAll} rows squeeze a child: {string.Join("; ", squeezed)}.");
        if (faults.Count > 0)
            throw new Exception(string.Join(" ", faults));
    }),
    // Issue 363 (from issue 279): the quiz's Submit row was given a row that is measured and
    // stacks; the other rows of buttons were not looked at. Of the rows this program can
    // build, five do not fit one row on a phone, four of Sam's at the largest text size (the
    // report panel's Report response and Cancel, a vocabulary set's Approve and Decline, Reload plan and
    // Keep chatting, a conversation's Cancel and Close conversation) and the empty Resources page's two
    // buttons at every text size. SwiftUI squeezed each into the row and wrapped a label (83
    // points high where a button is 52). Each row is taken from the page the app builds and
    // drawn alone at the width it has there, which is read from its built ancestors (RoomInPage:
    // the screen less every ancestor's side padding; a changed plan's alert has 16 on each
    // side, the empty Resources page the browser's 12-point gutter), not from numbers written
    // here. Where the buttons fit, each at its own width, they are in one row; where they do
    // not, one is under the other, each as wide and as high as it is by itself. No button may
    // be wider than the room by itself: its label would wrap where it stands, as both of the
    // empty Resources page's did on a 330-point phone at the largest text size while that page
    // kept 48 points of its own on each side. That page is also drawn whole (the scroll's
    // content, at the screen's width), and its two buttons must be painted there at the size
    // each has by itself.
    ("Button rows: at the largest text size Sam's report, vocabulary set, plan and conversation buttons and the empty Resources page's two go one under another where they do not fit one row, in English and Korean (issue 363)", () =>
    {
        var wrong = new List<string>();
        var (sideBySide, stacked) = (0, 0);
        foreach (var language in new[] { "en", "ko" })
        foreach (var scale in new[] { AppearanceSelection.DefaultFontScale, AppearanceSelection.MaxFontScale })
        foreach (var screen in new[] { 330d, 402d })
        {
            var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
            string Words(string key) => SentenceStudio.LocalizationManager.Instance.GetString(key, culture);
            var keep = Words("Coach_KeepChatting");
            if (keep == "Coach_KeepChatting" || (language == "ko") != keep.Any(letter => letter >= '가'))
                throw new Exception($"The app's {language} strings were not read: Keep chatting is \"{keep}\".");
            var look = new SourceUiStyle(SourceUiAppearance.FromSelection(
                AppearanceSelection.Default.WithFontScale(scale)), screen);
            var sam = new NativeSamState(PersonaCulture: language, Entries: [SamReply()], ReportingAvailable: true);
            var rows = new (string Name, string Button, Func<SwiftView> Page)[]
            {
                ("Sam's report panel, Report response and Cancel", "native.sam.report.submit",
                    () => SamView.Stream(look, sam with { ReportingMessageId = "m-1" }, Words, NoSamActions())),
                ("Sam's vocabulary set, Approve and Decline", "native.sam.vocabset.approve",
                    () => SamView.Stream(look, sam with
                    {
                        VocabularySet = new SentenceStudio.Contracts.Coach.CoachVocabularySetProposal
                        {
                            ProposalId = "p-1", Topic = "Travel", Title = "Travel", TargetLanguageTag = "ko"
                        }
                    }, Words, NoSamActions())),
                ("Sam's changed plan, Reload plan and Keep chatting", "native.sam.reloadplan",
                    () => SamView.Stream(look, sam with { Status = NativeSamStatus.PlanChangedElsewhere }, Words, NoSamActions())),
                ("Sam's conversation, Cancel and Close conversation", "native.sam.conversations.dialog.cancel",
                    () => SamView.Conversations(look, sam with
                    {
                        ConversationDialog = new NativeSamConversationDialog(NativeSamConversationDialogKind.Close, "c-1", "Travel")
                    }, Words, NoSamActions())),
                ("The empty Resources page, Add and Create a starter", "native.resources.empty.add",
                    () => LearningResourcesView.Page(new NativeResourceListState(NativeResourceListPhase.Empty,
                        Sync: NativeResourceSyncPhase.Confirmed), null, look, Words, ResourceActions())),
            };
            foreach (var (name, button, build) in rows)
            {
                using var page = build();
                var row = Parent(page, button)
                    ?? throw new Exception($"{name}: the page has no button {button}.");
                if (row.Kind != "hstack" || row.Children.Count != 2)
                    throw new Exception($"{name}: {button} is no longer in a row of two; draw the row it is in now.");
                var (room, insets) = RoomInPage(page, row, screen);
                var fit = ButtonRowFit(row, room);
                var at = $"{name} ({language}, text size {scale:0.##}, {screen} points)";
                var detail = $"{fit.Detail}; the room is the screen less {insets}";
                // The empty Resources page whole: what its scroll's content paints at the
                // screen's width ends with the two buttons, each at the size it has by itself
                // (one under the other), or with the one row of them.
                if (button == "native.resources.empty.add")
                {
                    var content = Find(page, "native.resources.scroll.content")
                        ?? throw new Exception($"{name}: the page has no native.resources.scroll.content; draw the page another way.");
                    var blocks = PaintedBlocks(PaintedAlone(content, screen, 900), 900);
                    var own = row.Children.Select(child => PaintedBlocks(PaintedAlone(child, 1200, 400), 400)).ToArray();
                    if (own.Any(painted => painted.Count != 1))
                        throw new Exception($"{name}: a button by itself is not painted as one block.");
                    var last = blocks.Skip(Math.Max(0, blocks.Count - 2)).ToArray();
                    var inPage = string.Join(" and ", last.Select(block => $"{block.Width:0.#} by {block.Height:0.#}"));
                    detail += $"; in the page drawn whole at {screen} points its last blocks are {inPage}";
                    bool Same((double Width, double Height) block, (double Width, double Height) alone) =>
                        Math.Abs(block.Width - alone.Width) <= 2 && Math.Abs(block.Height - alone.Height) <= 2;
                    var eachAlone = last.Length == 2
                        && Same((last[0].Width, last[0].Height), (own[0][0].Width, own[0][0].Height))
                        && Same((last[1].Width, last[1].Height), (own[1][0].Width, own[1][0].Height));
                    var oneRowThere = last.Length > 0 && Math.Abs(last[^1].Width - fit.Needed) <= 2
                        && Math.Abs(last[^1].Height - own.Max(painted => painted[0].Height)) <= 2;
                    if (fit.Stacked && !eachAlone)
                        wrong.Add($"{at}: in the page drawn whole the two buttons are not each at the size it has by itself ({detail})");
                    else if (fit.OneRow && !oneRowThere)
                        wrong.Add($"{at}: in the page drawn whole the two buttons are not the one row they are in its room ({detail})");
                }
                if (Environment.GetEnvironmentVariable("ISSUE_363_DRAWN") is not null)
                    Console.WriteLine($"     {at}: {(fit.OneRow ? "one row" : fit.Stacked ? "stacked" : "neither")}; {detail}");
                // Within two points of the room either is right: the paint is not the measure.
                if (fit.Widest > room)
                    wrong.Add($"{at}: a button by itself is wider than the room, so its label wraps where it stands ({detail})");
                else if (fit.Needed <= room - 2 && !fit.OneRow)
                    wrong.Add($"{at}: the two fit one row and are not in it ({detail})");
                else if (fit.Needed >= room + 2 && !fit.Stacked)
                    wrong.Add($"{at}: the two do not fit one row and are not one under the other, each at its own size ({detail})");
                else if (!fit.OneRow && !fit.Stacked)
                    wrong.Add($"{at}: the two are neither in one row nor one under the other ({detail})");
                sideBySide += fit.OneRow ? 1 : 0;
                stacked += fit.Stacked ? 1 : 0;
            }
        }
        if (wrong.Count > 0)
            throw new Exception($"{wrong.Count} drawings are wrong: {string.Join("; ", wrong)}.");
        if (stacked == 0 || sideBySide == 0)
            throw new Exception($"The case must draw both: {stacked} drawings stacked and {sideBySide} side by side.");
    }),
    // Issue 356, the activity screens: each real screen is opened on its real presenter over a
    // scratch database (Issue356Scratch.cs) with words stored with white space and with the
    // same words stored clean, and what it renders is compared in text and painted height.
    .. Issue356FlashcardCases.Cases(PaintedHeight),
    .. Issue356WritingCases.Cases(PaintedHeight),
    .. Issue356WordAssociationCases.Cases(PaintedHeight),
    .. Issue356ReadingCases.Cases(PaintedHeight),
    .. Issue356TranslationCases.Cases(PaintedHeight),
    .. Issue356MinimalPairsCases.Cases(PaintedHeight),
    // Issue 356, the word page's speaker: the real NativeQuizMedia finds and plays a clip kept
    // under the term as stored (Issue356AudioCases.cs).
    .. Issue356AudioCases.Cases(),
    // Issue 462: the buttons an activity screen shows when a round ends, at a phone's width
    // (330 and 402 points), at the default and the largest app text size, in English and
    // Korean. Only Number Drill has a row of two (Another round, Done), both filling: the
    // real NumberDrillScreen draws its summary here (the screen is given the summary's state
    // without its presenter, which a round's numbers and audio would need), and the row is
    // drawn at the width it has in that page (RoomInPage). Each button by itself with room is
    // one line high; the row has to be one line high too, or one button under the other, each
    // as high as it is by itself. Squeezed side by side, a label wrapped (issue 363's fault).
    // The other five screens (Writing, Word Association, Cloze, Translation, Minimal Pairs)
    // end with one button to a row: each is put together here from the same style call and
    // the app's string, not taken from its screen (a summary there needs a played round), and
    // must be no wider than a phone's page (the screen less its 12-point gutter on each side).
    // ISSUE_462_DRAWN prints every width.
    ("Round end buttons: Number Drill's Another round and Done are each on one line, side by side or one under the other, and the other activities' buttons fit a phone, at the largest text size, in English and Korean (issue 462)", () =>
    {
        var wrong = new List<string>();
        var print = Environment.GetEnvironmentVariable("ISSUE_462_DRAWN") is not null;
        var fields = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        (double Width, double Height, int Blocks) Box(SwiftView view, double width, double height)
        {
            var blocks = PaintedBlocks(PaintedAlone(view, width, height), height);
            return (blocks.Max(block => block.Right) - blocks.Min(block => block.Left),
                blocks[^1].Bottom - blocks[0].Top, blocks.Count);
        }
        foreach (var language in new[] { "en", "ko" })
        foreach (var scale in new[] { AppearanceSelection.DefaultFontScale, AppearanceSelection.MaxFontScale })
        foreach (var screen in new[] { 330d, 402d })
        {
            var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
            string Words(string key) => SentenceStudio.LocalizationManager.Instance.GetString(key, culture);
            var another = Words(NativeNumberDrillText.AnotherRound);
            if (another == NativeNumberDrillText.AnotherRound || (language == "ko") != another.Any(letter => letter >= '가'))
                throw new Exception($"The app's {language} strings were not read: Another round is \"{another}\".");
            var look = new SourceUiStyle(SourceUiAppearance.FromSelection(
                AppearanceSelection.Default.WithFontScale(scale)), screen);
            var at = $"({language}, text size {scale:0.##}, {screen} points)";

            // Number Drill: the real screen's summary.
            var drill = (NumberDrillScreen)RuntimeHelpers.GetUninitializedObject(typeof(NumberDrillScreen));
            typeof(NumberDrillScreen).GetField("_host", fields)!.SetValue(drill,
                new ActivityScreenHost(null!, Words, () => { }, _ => { }, () => { }, null, CancellationToken.None));
            typeof(NumberDrillScreen).GetField("_state", fields)!.SetValue(drill,
                new NativeNumberDrillState(NativePhase.Ready, Stage: NativeNumberDrillStage.Summary,
                    Summary: new NativeNumberDrillSummary(8, 10, 1200,
                        System.Collections.Immutable.ImmutableArray<KeyValuePair<string, int>>.Empty)));
            using (var page = drill.Render(look))
            {
                var row = Parent(page, NativeNumberDrillAccess.AnotherRound)
                    ?? throw new Exception($"Number Drill's summary has no button {NativeNumberDrillAccess.AnotherRound}.");
                if (row.Kind != "hstack" || row.Children.Count != 2
                    || Find(row, NativeNumberDrillAccess.Done) is null)
                    throw new Exception("Number Drill's Another round and Done are no longer a row of two; draw the row they are in now.");
                var (room, insets) = RoomInPage(page, row, screen);
                var own = row.Children.Select(child => Box(child, 1200, 400)).ToArray();
                if (own.Any(button => button.Blocks != 1))
                    throw new Exception($"Number Drill {at}: a button by itself is not painted as one block.");
                // What each label needs: the same button without the filling width.
                using var againAlone = look.PrimaryButton(another, () => { });
                using var doneAlone = look.SecondaryButton(Words(NativeNumberDrillText.Done), () => { });
                var needs = new[] { Box(againAlone, 1200, 400).Width, Box(doneAlone, 1200, 400).Width };
                var drawn = PaintedBlocks(PaintedAlone(row, room, 900), 900);
                var height = drawn[^1].Bottom - drawn[0].Top;
                var oneLine = drawn.Count == 1 && Math.Abs(height - own.Max(button => button.Height)) <= 2;
                var stacked = drawn.Count == 2
                    && Math.Abs(drawn[0].Height - own[0].Height) <= 2 && Math.Abs(drawn[1].Height - own[1].Height) <= 2
                    && Math.Abs(height - (own.Sum(button => button.Height) + row.Spacing)) <= 2;
                var detail = $"painted {drawn.Max(block => block.Right) - drawn.Min(block => block.Left):0.#} wide and {height:0.#} high in {drawn.Count} block(s) in {room:0.#} points (the screen less {insets}); by itself each button is {own[0].Height:0.#} and {own[1].Height:0.#} high, and its label needs {needs[0]:0.#} and {needs[1]:0.#} wide, {needs.Sum() + row.Spacing:0.#} for one row";
                if (print)
                    Console.WriteLine($"     Number Drill, Another round and Done {at}: {(oneLine ? "one row" : stacked ? "stacked" : "squeezed")}; {detail}");
                if (needs.Max() > room + 0.5)
                    wrong.Add($"Number Drill, Another round and Done {at}: a button is wider than the row's room by itself ({detail})");
                else if (!oneLine && !stacked)
                    wrong.Add($"Number Drill, Another round and Done {at}: a label is squeezed onto more than one line ({detail})");
            }

            // The screens that end with one button to a row.
            var page12 = screen - 2 * SourceUiLayout.PageGutter(screen);
            var singles = new (string Name, string Key, bool Primary)[]
            {
                ("Writing, Continue practice", NativeWritingText.ContinuePractice, true),
                ("Writing, Done", NativeWritingText.Done, false),
                ("Word Association, Play again", NativeWordAssociationText.PlayAgain, true),
                ("Word Association, Done", NativeWordAssociationText.Done, false),
                ("Cloze, Continue practice", NativeClozeText.ContinuePractice, true),
                ("Cloze, Done", NativeClozeText.Done, false),
                ("Translation, Continue practice", NativeTranslationText.ContinuePractice, true),
                ("Translation, Done", NativeTranslationText.Done, false),
                ("Minimal Pairs, Done", NativeMinimalPairsText.Done, true),
            };
            foreach (var (name, key, primary) in singles)
            {
                var label = Words(key);
                if (label == key)
                    throw new Exception($"{name}: the app has no {language} string {key}.");
                using var button = primary ? look.PrimaryButton(label, () => { }) : look.SecondaryButton(label, () => { });
                var box = Box(button, 1200, 400);
                if (print)
                    Console.WriteLine($"     {name} {at}: \"{label}\" is {box.Width:0.#} by {box.Height:0.#} by itself; the page has {page12:0.#}");
                if (box.Blocks != 1 || box.Width > page12 + 0.5)
                    wrong.Add($"{name} {at}: the button is {box.Width:0.#} wide by itself and the page has {page12:0.#}");
            }
        }
        if (wrong.Count > 0)
            throw new Exception($"{wrong.Count} of the round end buttons drawn are not as they should be:\n       " + string.Join("\n       ", wrong));
    }),
    // Issue 489, Shadowing: a touch on the waveform seeks (Issue489ShadowingCases.cs).
    .. Issue489ShadowingCases.Cases(),
    // Issue 420, the YouTube rows' badges: the colour their words and icon are painted in, light
    // and dark (Issue420BadgeCases.cs).
    .. Issue420BadgeCases.Cases(),
    // Issue 463, the activity screens: the rows of buttons a round shows, at a phone's widths
    // and the largest app text size (Issue463ActivityRowCases.cs).
    .. Issue463ActivityRowCases.Cases((view, width, height) =>
        Issue463Painted(PaintedAlone(view, width, height), height),
    (root, use) =>
    {
        var host = SwiftUIHost.CreateView(root);
        try
        {
            use((width, height) =>
            {
                // SwiftUI applies a mounted view's changes on the run loop: the size changed
                // above the view, the report of it, and what the report's handler changed.
                Foundation.NSRunLoop.Current.RunUntil(Foundation.NSDate.FromTimeIntervalSinceNow(0.1));
                host.Frame = new CGRect(0, 0, width, height);
                host.LayoutSubtreeIfNeeded();
                Foundation.NSRunLoop.Current.RunUntil(Foundation.NSDate.FromTimeIntervalSinceNow(0.2));
                return Issue463Painted(HostMask(host, width, height), height);
            });
        }
        finally
        {
            SwiftUIHost.DetachView(root, host);
        }
    }),
    // Issue 429, the Import Content page: its type buttons and result filter take the new
    // width's columns when the phone turns (Issue429ImportCases.cs).
    .. Issue429ImportCases.Cases(PaintedMask, HostMask),
    // Issue 464, the rows of buttons in Sam's settings and onboarding: each fits its Form row
    // or goes one under another (Issue464ButtonRowCases.cs).
    .. Issue464ButtonRowCases.Cases(Parent, ButtonRowFit),
    // Issue 467, the quiz: Next on the feedback page and the summary's buttons at the system's
    // accessibility text sizes, which the issue 365 case draws only the correction row at
    // (Issue467QuizButtonCases.cs).
    .. Issue467QuizButtonCases.Cases((view, width, height) =>
        PaintedBlocks(PaintedAlone(view, width, height), height)),
    // Issue 701, the quiz summary's footer: Continue quiz and Done side by side at the system's
    // ordinary text sizes, and painted from the divider down (Issue701QuizSummaryCases.cs).
    .. Issue701QuizSummaryCases.Cases((view, width, height) =>
        PaintedBlocks(PaintedAlone(view, width, height), height)),
    // Issue 478, the buttons with a glyph beside their title: each is as high with any glyph
    // the app gives it as with its title alone (Issue478GlyphButtonCases.cs).
    .. Issue478GlyphButtonCases.Cases(PaintedHeight),
    // Issue 478, the switch below that runs one case alone: it runs the case it names, the
    // font omission case with its three runs too, and fails for a name no case has
    // (Issue478OneCaseAloneCases.cs).
    .. Issue478OneCaseAloneCases.Cases(FontsLeftOutCase),
];

// Run by the font omission case against another folder: the fonts case and no other. That
// run is a process the omission case starts, so it inherits the one-case switch below when the
// omission case was itself run alone; the folder decides, and the switch is not read then.
// (Read after it, the two picked different cases, the run drew nothing and ended with exit 0,
// and the omission case failed for want of the fonts case's PASS line.)
if (fontsFrom is not null)
    cases = [.. cases.Where(one => one.Name == FontsCase)];
// Issue 478: one case by itself, by its exact name, for a session that is working on it. The
// whole program takes minutes. A name no case has is a fault said with an exit code of its
// own: it ran nothing, and "0 passed, 0 failed." with exit 0 read as a green run.
else if (Environment.GetEnvironmentVariable(Issue478OneCaseAloneCases.Variable) is { Length: > 0 } only)
{
    cases = [.. cases.Where(one => one.Name == only)];
    if (cases.Length == 0)
    {
        Console.WriteLine($"{Issue478OneCaseAloneCases.NoCaseNamed} \"{only}\" ({Issue478OneCaseAloneCases.Variable}): nothing was run. A case's name is what this program prints after PASS or FAIL, up to the colon that follows it on a FAIL line.");
        return Issue478OneCaseAloneCases.NoCaseExit;
    }
}

var failures = 0;
foreach (var (name, test) in cases)
{
    // Issue 401: this program has no run loop, so nothing drains what AppKit and SwiftUI
    // autorelease while a case draws, and it all stayed until the program ended. Each case
    // gets a pool of its own, emptied when the case ends (see PaintedMask too).
    using var pool = new NSAutoreleasePool();
    try
    {
        test();
        Console.WriteLine($"PASS {name}");
    }
    catch (Exception ex)
    {
        failures++;
        Console.WriteLine($"FAIL {name}: {ex.GetType().Name}: {ex.Message}");
    }
}
Console.WriteLine($"{cases.Length - failures} passed, {failures} failed.");
return failures == 0 ? 0 : 1;

// Issue 401: the looks a case that measures a row draws it in. The default theme at the default
// and the largest app text size, as before, and at the largest size the three themes whose
// fonts are not the system's: Lato in flatly and vapor, Neucha and Cabin Sketch in sketchy
// (SourceUiAppearance.FontPostScriptName). Before issue 337 these were drawn in a fallback font.
static (string Theme, double Scale)[] RowLooks() =>
[
    (AppearanceSelection.Default.ThemeId, AppearanceSelection.DefaultFontScale),
    (AppearanceSelection.Default.ThemeId, AppearanceSelection.MaxFontScale),
    ("flatly", AppearanceSelection.MaxFontScale),
    ("vapor", AppearanceSelection.MaxFontScale),
    ("sketchy", AppearanceSelection.MaxFontScale),
];

static AppearanceSelection RowSelection(string theme, double scale) =>
    new(theme, AppearanceSelection.Default.Mode, scale);

// Says, for each theme and text size, how far the rows' paint went and how much title showed.
static void SayRowsInThemes(IEnumerable<(string Look, double Width, double Left, double Right, double Title)> rows)
{
    foreach (var look in rows.GroupBy(row => row.Look))
        Console.WriteLine($"     {look.Key}: {look.Count()} rows of {look.Min(row => row.Width):0.#} to {look.Max(row => row.Width):0.#} points, paint at most {look.Max(row => Math.Max(-row.Left, row.Right - row.Width)):0.#} points past an edge, the title {look.Min(row => row.Title):0.#} to {look.Max(row => row.Title):0.#} points wide.");
}

// Registers for this process the font files the iOS app's Info.plist lists under UIAppFonts,
// and only those. The app is given a font only when its file is listed there: a file that is
// in Resources/Fonts and not in the list is bundled and never registered, so a text that names
// its face is drawn in a fallback font, and when this program registered every file it found
// no case could see that (issue 400). The project file bundles the app's Info.plist as
// AppInfo.plist and the app's font files under Fonts, as the app's own project does; resources
// is that folder, or one laid out like it.
// Faults: what is wrong with the list (a file it names is not bundled, or does not register).
// Unlisted: the bundled font files the list does not name, which are not registered here.
// Faces: the faces in the listed files that registered, by PostScript name, read from the
// files themselves. A face macOS finds by name and that is not among these comes from outside
// the list (a font installed on this Mac), and the app does not have it.
static (IReadOnlyList<string> Faults, IReadOnlyList<string> Unlisted, IReadOnlySet<string> Faces) RegisterAppFonts(string resources)
{
    var listed = ListedFontPaths(Path.Combine(resources, "AppInfo.plist"));
    // By the names as they are written: the phone's file system tells Neucha.ttf from
    // neucha.ttf, and this Mac's does not.
    var bundled = Directory.EnumerateFiles(resources, "*", SearchOption.AllDirectories)
        .Select(file => Path.GetRelativePath(resources, file).Replace(Path.DirectorySeparatorChar, '/'))
        .ToHashSet(StringComparer.Ordinal);
    string[] fontFiles = [".ttf", ".otf", ".ttc"];
    var faults = new List<string>();
    var faces = new HashSet<string>(StringComparer.Ordinal);
    if (listed.Length == 0)
        faults.Add("The app's Info.plist lists no file under UIAppFonts, so the app has none of its own fonts.");
    foreach (var path in listed)
    {
        if (!bundled.Contains(path))
        {
            faults.Add($"The app's Info.plist lists {path} under UIAppFonts and no such file is bundled: the app would not have that font.");
            continue;
        }
        var file = NSUrl.FromFilename(Path.Combine(resources, path));
        var error = CTFontManager.RegisterFontsForUrl(file, CTFontManagerScope.Process);
        if (error is not null)
        {
            faults.Add($"{path}, which the app's Info.plist lists under UIAppFonts, was not registered: {error.LocalizedDescription}");
            continue;
        }
        foreach (var descriptor in CTFontManager.GetFonts(file) ?? [])
            if (descriptor.GetAttributes()?.Name is { Length: > 0 } face)
                faces.Add(face);
    }
    var unlisted = bundled
        .Where(path => fontFiles.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
        .Except(listed, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
    return (faults, unlisted, faces);
}

// The paths a property list names under UIAppFonts, as they are written there.
static string[] ListedFontPaths(string manifest)
{
    if (!File.Exists(manifest))
        throw new Exception($"The iOS app's Info.plist is not bundled as {manifest}: this program reads UIAppFonts from it.");
    using var info = NSDictionary.FromUrl(NSUrl.FromFilename(manifest), out var unread);
    if (info is null)
        throw new Exception($"{manifest} was not read as a property list: {unread?.LocalizedDescription}");
    return info[(NSString)"UIAppFonts"] is NSArray array
        ? [.. (NSArray.FromArray<NSObject>(array) ?? []).Select(entry => entry.ToString() ?? "")]
        : [];
}

// The file macOS takes a face from when asked for it by name, if it says.
static string? FontFile(string name)
{
    using var font = new CTFont(name, 14);
    using var descriptor = font.GetFontDescriptor();
    return (descriptor.GetAttribute(CTFontDescriptorAttributeKey.Url) as NSUrl)?.Path;
}

// What the process writes to its standard output and error while the action runs, the native
// side's buffered output included. Both go back to where they were afterwards.
static string OutputWhile(Action action)
{
    [DllImport("libc")] static extern int dup(int descriptor);
    [DllImport("libc")] static extern int dup2(int from, int to);
    [DllImport("libc")] static extern int close(int descriptor);
    [DllImport("libc")] static extern int fflush(IntPtr stream);

    var path = Path.GetTempFileName();
    try
    {
        Console.Out.Flush();
        fflush(IntPtr.Zero);
        var (output, error) = (dup(1), dup(2));
        using (var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
        {
            var descriptor = (int)file.SafeFileHandle.DangerousGetHandle();
            dup2(descriptor, 1);
            dup2(descriptor, 2);
            try
            {
                action();
            }
            finally
            {
                Console.Out.Flush();
                fflush(IntPtr.Zero);
                dup2(output, 1);
                dup2(error, 2);
                close(output);
                close(error);
            }
        }
        return File.ReadAllText(path);
    }
    finally
    {
        File.Delete(path);
    }
}

static RecentLookupRow Row(string id, IReadOnlyList<VocabularyLookupDestination> destinations) =>
    new(id, RecentLookupsAccess.Key(id), "바다", "sea", VocabularyLookupActivity.Reading, "Story",
        new DateTime(2026, 11, 4, 15, 30, 0, DateTimeKind.Utc), destinations);

static VocabularyBrowserList ListState(string query = "", bool listMode = false,
    bool panelHidden = false)
{
    var created = new DateTime(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc);
    var resource = new NativeVocabularyResource("res-a", "Story", "Korean", false);
    NativeVocabularyEntry Word(string id, string target, LearningStatus status, int day) =>
        new(id, target, $"native {id}", LexicalUnitType.Word, null, null, "Korean",
            created.AddDays(day), created.AddDays(day), "Basic", status,
            status == LearningStatus.Known, [resource]);
    NativeVocabularyEntry[] words = [
        Word("w1", "병", LearningStatus.Learning, 0),
        Word("w2", "바다", LearningStatus.Unknown, 1),
        Word("w3", "하늘", LearningStatus.Known, 2)];
    var filters = new VocabularyFilterState(query, _ => { });
    return new VocabularyBrowserList(false, false, null,
        new NativeVocabularyCatalog(true, words, [resource]),
        filters.Filter(words, "added", true), filters, "added", true, listMode, null, false,
        FilterPanelHidden: panelHidden);
}

// The total count's format, so a test can read the counts it shows.
static string Counts(string key) => key == "Vocabulary_StatsTotal" ? "{0} of {1}" : key;

static VocabularyListActions ListActions() => new(
    Search: _ => { }, OpenFilters: () => { }, ToggleFilterPanel: () => { },
    ClearFilters: () => { }, OpenWord: _ => { }, Reload: () => { }, Sort: _ => { },
    ToggleListMode: () => { }, ChangeWideFilter: (_, _) => { });

static NativeResourceListState Resources(string searchText = "")
{
    var day = new DateTime(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc);
    NativeResourceItem Item(string id, string title, string type) =>
        new(id, title, null, null, type, "Korean", false, day, day);
    return new NativeResourceListState(NativeResourceListPhase.Populated,
        [Item("r1", "Lesson one", "Video"), Item("r2", "Story", "Vocabulary List")],
        ["Video", "Vocabulary List"], ["Korean"], SearchText: searchText,
        Sync: NativeResourceSyncPhase.Confirmed);
}

static LearningResourcesActions ResourceActions() => new(
    Search: _ => { }, FilterType: _ => { }, FilterLanguage: _ => { }, ToggleViewMode: () => { },
    Open: _ => { }, Add: () => { }, CreateStarter: () => { }, Reload: () => { }, Sort: _ => { },
    OpenFilters: () => { }, ToggleFilterPanel: () => { }, ClearFilters: () => { },
    ClearSearchAndFilters: () => { });

static VocabularyBrowserEdit WordState(bool history)
{
    var created = new DateTime(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc);
    var resource = new NativeVocabularyResource("res-a", "Story", "Korean", false);
    var draft = new NativeVocabularyEditDraft("word-1", created, "병", "bottle", null, "Korean",
        null, null, null, LexicalUnitType.Word, ["res-a"]);
    var entry = new NativeVocabularyEntry("word-1", "병", "bottle", LexicalUnitType.Word, null, null,
        "Korean", created, created, "Basic", LearningStatus.Learning, false, [resource]);
    var detail = new NativeVocabularyDetail(entry, draft, [resource],
        new NativeVocabularyProgress(LearningStatus.Learning, false, 0.4f, 1.5f, 1, created.AddDays(3), 4),
        history ? [new NativeVocabularyHistory("h-1", "VocabularyQuiz", created, true, false, "Story")] : [],
        [], [], false, NativeVocabularyDeleteBlock.None);
    return new VocabularyBrowserEdit(false, false, detail, draft, null, false, null);
}

static VocabularyEditActions WordActions(
    Action<string, bool>? toggleResource = null,
    Action<VocabularyEditSection, SwiftView>? registerSection = null) => new(
    Change: (_, _) => { }, ToggleResource: toggleResource ?? ((_, _) => { }), Save: () => { },
    Cancel: () => { }, Retry: () => { }, PlayAudio: () => { }, RegisterSave: _ => { },
    FindDuplicates: () => { }, RequestDelete: () => { },
    Examples: new VocabularyExampleActions(
        ChangeNew: (_, _) => { }, SetNewRegister: _ => { }, Add: () => { }, Generate: () => { },
        ChangeSuggestion: (_, _, _) => { }, Keep: _ => { }, Discard: _ => { },
        StartEdit: _ => { }, ChangeEdit: (_, _) => { }, SetEditRegister: _ => { },
        SaveEdit: () => { }, CancelEdit: () => { }, ToggleCore: _ => { }, ToggleFlag: _ => { },
        Delete: _ => { }),
    RegisterSection: registerSection);

static VocabularyDuplicatePanel DuplicatePanel()
{
    static NativeVocabularyDuplicateWord Word(string id, string meaning, string label) =>
        new(id, "병", meaning, "Korean", LexicalUnitType.Word, 1, 1, label, null, false, false);
    var review = new NativeVocabularyDuplicateGroup("병", "병",
        [Word("w-strong", "bottle", "Strong"), Word("w-good", "illness", "Good")],
        false, null, "w-good", VocabularyDuplicateRisk.Review, [VocabularyDuplicateDifference.Meaning]);
    var blocked = new NativeVocabularyDuplicateGroup("사과", "사과",
        [Word("w-a", "apple", "Basic"), Word("w-b", "apple", "Basic")],
        false, "Vocabulary_DuplicatesOthersShared", "w-a", VocabularyDuplicateRisk.Blocked);
    var safe = new NativeVocabularyDuplicateGroup("물", "물",
        [Word("w-c", "water", "Basic"), Word("w-d", "water", "Basic")], true, null, "w-c");
    return new VocabularyDuplicatePanel(false, "Duplicates", "Found", null, null, null,
        [review, blocked, safe], 3, 3, [], SafeGroupCount: 1, SafeCopyCount: 1,
        ReviewGroupCount: 1, BlockedGroupCount: 1);
}

// Every text a view and the views in it show, one entry per view that has one.
static IEnumerable<string> EveryText(SwiftView node) =>
    (string.IsNullOrEmpty(node.Text) ? [] : new[] { node.Text! })
        .Concat(node.Children.SelectMany(EveryText));

// Issue 356: vocabulary as the app reads it. Four words, a second copy of the first and a
// phrase made of the first two are written to a scratch SQLite database, with the white space
// a term can be stored with (padded) or without it, and read back through the real
// NativeResourceStore: the list, the phrase's page, the duplicate scan, the words of the
// resource they belong to and what that resource's search for a word to add finds.
// Nothing here trims: what comes back without white space was trimmed by the store.
static (NativeVocabularyCatalog Catalog, NativeVocabularyDetail Phrase, NativeVocabularyDuplicateScan Duplicates,
    IReadOnlyList<NativeResourceVocabularyRow> ResourceWords, IReadOnlyList<NativeResourceVocabularyRow> Found)
    ReadStoredVocabulary(bool padded)
{
    const string owner = "view-test-owner";
    (string Target, string Native)[] terms =
        [("죽다\n", " to die\n"), (" 부엌", " kitchen"), ("장마", "rainy season"), ("많이\r\n", "many\r\n")];
    var copy = (Target: "죽다\n", Native: "to pass away\n");
    var phrase = (Target: " 부엌에서 죽다\n", Native: " to die in the kitchen\n");
    string Stored(string term) => padded ? term : term.Trim();
    var directory = Path.Combine(Path.GetTempPath(), "sentencestudio-view-tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    var preferences = new ScratchViewPreferences();
    var userScope = new DeviceUserScopeProvider();
    var services = new ServiceCollection();
    services.AddLogging();
    services.AddDbContext<ApplicationDbContext>(options => options
        .UseSqlite($"Data Source={Path.Combine(directory, "words.sqlite")};Pooling=False"));
    services.AddSingleton<IPreferencesService>(preferences);
    services.AddSingleton<IFileSystemService>(new ScratchViewFiles(directory));
    services.AddSingleton(userScope);
    services.AddSingleton<IUserScopeProvider>(userScope);
    services.AddSingleton<LearningResourceRepository>();
    services.AddSingleton<VocabularyProgressRepository>();
    services.AddSingleton<VocabularyLearningContextRepository>();
    services.AddSingleton<VocabularyProgressService>();
    services.AddSingleton<IVocabularyProgressService>(sp =>
        sp.GetRequiredService<VocabularyProgressService>());
    var provider = services.BuildServiceProvider();
    try
    {
        var day = new DateTime(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc);
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Database.EnsureCreated();
            db.UserProfiles.Add(new UserProfile
            {
                Id = owner, Name = owner, Email = "view-test@example.invalid",
                NativeLanguage = "English", TargetLanguage = "Korean", CreatedAt = day
            });
            db.LearningResources.Add(new LearningResource
            {
                Id = "view-test-resource", UserProfileId = owner, Language = "Korean",
                MediaType = "Vocabulary List", Title = "Story", CreatedAt = day
            });
            void Add(string id, (string Target, string Native) term, LexicalUnitType type)
            {
                db.VocabularyWords.Add(new VocabularyWord
                {
                    Id = id, UserProfileId = owner, Language = "Korean", LexicalUnitType = type,
                    TargetLanguageTerm = Stored(term.Target), NativeLanguageTerm = Stored(term.Native),
                    CreatedAt = day, UpdatedAt = day
                });
                db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping
                {
                    Id = $"map-{id}", ResourceId = "view-test-resource", VocabularyWordId = id
                });
            }
            for (var index = 0; index < terms.Length; index++)
                Add($"w-{index}", terms[index], LexicalUnitType.Word);
            Add("w-copy", copy, LexicalUnitType.Word);
            Add("w-phrase", phrase, LexicalUnitType.Phrase);
            // A word of the owner's that is in no resource: what the resource's search for a
            // word to add finds.
            db.VocabularyWords.Add(new VocabularyWord
            {
                Id = "w-loose", UserProfileId = owner, Language = "Korean", LexicalUnitType = LexicalUnitType.Word,
                TargetLanguageTerm = Stored("죽음\n"), NativeLanguageTerm = Stored(" death\n"),
                CreatedAt = day, UpdatedAt = day
            });
            db.PhraseConstituents.Add(new PhraseConstituent { Id = "part-0", PhraseWordId = "w-phrase", ConstituentWordId = "w-0" });
            db.PhraseConstituents.Add(new PhraseConstituent { Id = "part-1", PhraseWordId = "w-phrase", ConstituentWordId = "w-1" });
            Issue356Scratch.SaveAsWritten(db);
        }
        preferences.Set(UserProfileRepository.ActiveProfileIdKey, owner);
        userScope.SetActiveUser(owner);
        var store = new NativeResourceStore(provider.GetRequiredService<IServiceScopeFactory>(),
            userScope, preferences, new NativePendingWrites(),
            provider.GetRequiredService<ILogger<NativeResourceStore>>());
        // Off the main thread: this program's cases run on it, and a read must not wait on it.
        return Task.Run(async () =>
        {
            var catalog = await store.ListOwnedVocabularyAsync(owner, default);
            var detail = await store.GetOwnedVocabularyAsync(owner, "w-phrase", default)
                ?? throw new Exception("The store did not return the phrase to its owner.");
            var duplicates = await store.FindOwnedVocabularyDuplicatesAsync(owner, null, 0, 20, default);
            if (!catalog.OwnerValid || !duplicates.OwnerValid)
                throw new Exception("The store refused the scratch owner, so nothing was read.");
            var resource = await store.GetAsync(owner, "view-test-resource", default)
                ?? throw new Exception("The store did not return the resource to its owner.");
            var found = await store.SearchVocabularyAsync(owner, "view-test-resource", "Korean", "죽", default);
            return (catalog, detail, duplicates,
                (IReadOnlyList<NativeResourceVocabularyRow>)resource.Vocabulary, found);
        }).GetAwaiter().GetResult();
    }
    finally
    {
        provider.Dispose();
        Directory.Delete(directory, recursive: true);
    }
}

static SwiftView? SectionTitled(SwiftView node, string title)
{
    if (node.Kind == "section" && node.Text == title)
        return node;
    foreach (var child in node.Children)
        if (SectionTitled(child, title) is { } match)
            return match;
    return null;
}

static SwiftView? Parent(SwiftView node, string id)
{
    foreach (var child in node.Children)
    {
        if (child.AccessibilityIdentifier == id)
            return node;
        if (Parent(child, id) is { } match)
            return match;
    }
    return null;
}

// The nearest Section around the view with this ID.
static SwiftView? SectionOf(SwiftView node, string id, SwiftView? section = null)
{
    if (node.Kind == "section")
        section = node;
    foreach (var child in node.Children)
    {
        if (child.AccessibilityIdentifier == id)
            return section;
        if (SectionOf(child, id, section) is { } match)
            return match;
    }
    return null;
}

static string AllText(SwiftView node) =>
    (node.Text ?? string.Empty) + string.Concat(node.Children.Select(AllText));

// Every quiz action, doing nothing: for a case that builds the whole page and presses nothing.
static QuizActions QuizActionsThatDoNothing() => new(
    AnswerChanged: _ => { }, AnswerFocusChanged: _ => { }, SelectChoice: _ => { },
    PlayPrompt: () => { }, PlayChoiceAudio: _ => { }, SubmitText: () => { },
    SubmitCorrection: () => { }, OverrideAsCorrect: () => { }, Next: () => { },
    Resume: () => { }, StartFresh: () => { }, ContinueRound: () => { }, Done: () => { },
    Retry: () => { }, OpenDetails: () => { }, ToggleSentenceHints: () => { },
    PhotoRendered: _ => { }, PhotoFailed: (_, _) => { }, OpenPhoto: () => { },
    TogglePhotoVisible: () => { }, SentenceChanged: _ => { }, SubmitSentence: () => { },
    CancelSentence: () => { }, ContinueAfterSentence: () => { }, PromptAppeared: _ => { },
    KeyboardVisibleChanged: _ => { });

static SwiftView? Find(SwiftView node, string id)
{
    if (node.AccessibilityIdentifier == id)
        return node;
    foreach (var child in node.Children)
        if (Find(child, id) is { } match)
            return match;
    return null;
}

// Draws a view in a real SwiftUI host and returns, for each run of pixel rows with anything
// painted on it, the left and right edge of the paint in points. The host has no background
// of its own, so a painted pixel is one that is not transparent.
static List<(double Left, double Right)> PaintedRows(SwiftView root, double width, double height)
{
    var host = SwiftUIHost.CreateView(root);
    try
    {
        host.Frame = new CGRect(0, 0, width, height);
        host.LayoutSubtreeIfNeeded();
        using var bitmap = host.BitmapImageRepForCachingDisplayInRect(host.Bounds)
            ?? throw new Exception("The host has no bitmap to draw in.");
        host.CacheDisplay(host.Bounds, bitmap);
        if (!bitmap.HasAlpha || bitmap.IsPlanar || bitmap.BitsPerSample != 8)
            throw new Exception("The host's bitmap is not 8-bit meshed pixels with alpha, so paint cannot be told from background.");
        // Read once: each of these is a call into the bitmap, and there is one read per pixel
        // (asked for again at every pixel, a 1200 by 400 canvas took minutes: issue 279).
        var (data, stride, wide, high) = (bitmap.BitmapData, (int)bitmap.BytesPerRow, (int)bitmap.PixelsWide, (int)bitmap.PixelsHigh);
        var scale = wide / width;
        var samples = (int)bitmap.BitsPerPixel / 8;
        var alpha = bitmap.BitmapFormat.HasFlag(NSBitmapFormat.AlphaFirst) ? 0 : (int)bitmap.SamplesPerPixel - 1;
        var rows = new List<(double Left, double Right)>();
        (int Left, int Right)? run = null;
        void EndRun()
        {
            if (run is { } ended)
                rows.Add((ended.Left / scale, (ended.Right + 1) / scale));
            run = null;
        }
        for (var y = 0; y < high; y++)
        {
            (int Left, int Right)? painted = null;
            for (var x = 0; x < wide; x++)
                if (Marshal.ReadByte(data, y * stride + x * samples + alpha) != 0)
                    painted = (painted?.Left ?? x, x);
            if (painted is { } row)
                run = (Math.Min(run?.Left ?? row.Left, row.Left), Math.Max(run?.Right ?? row.Right, row.Right));
            else
                EndRun();
        }
        EndRun();
        if (rows.Count == 0)
            throw new Exception("The host painted nothing: this is the drawing, not the layout.");
        return rows;
    }
    finally
    {
        SwiftUIHost.DetachView(root, host);
    }
}

// Issue 463: everything painted in a mask as one box, and how many blocks it is in.
static (double Width, double Height, int Blocks) Issue463Painted(bool[][] mask, double height)
{
    var blocks = PaintedBlocks(mask, height);
    return blocks.Count == 0
        ? (0, 0, 0)
        : (blocks.Max(block => block.Right) - blocks.Min(block => block.Left),
            blocks[^1].Bottom - blocks[0].Top, blocks.Count);
}

// Draws a view in a real SwiftUI host and returns, for each pixel row, which of its pixels
// are painted (not transparent: the host has no background of its own).
// Issue 401: each drawing has a pool of its own and gives its bitmap back when it has been
// read (HostMask). Before, a host's bitmap and what drawing it autoreleased were kept until the
// program ended: a case that draws hundreds of rows grew the program by gigabytes, and with
// the themed rows of issue 401 it aborted partway (see the pull request for the measurements).
static bool[][] PaintedMask(SwiftView root, double width, double height)
{
    using var pool = new NSAutoreleasePool();
    var host = SwiftUIHost.CreateView(root);
    try
    {
        return HostMask(host, width, height);
    }
    finally
    {
        SwiftUIHost.DetachView(root, host);
    }
}

// Issue 336: the rows of a built page that a frame around them could squeeze: every HStack with
// two or more children of which none fills the width (a child that fills takes what is left,
// so the row has the whole width to share out).
static List<SwiftView> RowsNoChildFills(SwiftView page)
{
    var rows = new List<SwiftView>();
    void Walk(SwiftView node)
    {
        if (node.Kind == "hstack" && node.Children.Count >= 2 && !node.Children.Any(child => child.FillsWidth))
            rows.Add(node);
        foreach (var child in node.Children)
            Walk(child);
    }
    Walk(page);
    return rows;
}

// What the row has to share out when it is drawn alone at the page's width: the page's width,
// or the row's own maximum width when it sets a smaller one (a card's), less its own padding.
// The padding is taken off whether or not the row paints it, so a row that only just fits is
// left out and never failed.
// The frame and the padding are read through SwiftView's public getters (Microsoft.SwiftUI
// 0.1.0-preview.75, issue 398), not from the native node the view keeps.
static double RoomInRow(SwiftView row, double width) =>
    Math.Min(row.MaximumWidth ?? width, width) - row.PaddingLeft - row.PaddingRight;

// The bridge has no public background getter; the surface comparison still needs it.
static bool HasBackground(SwiftView node)
{
    const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance
        | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
    var native = typeof(SwiftView).GetField("_native", any)?.GetValue(node)
        ?? throw new Exception("SwiftView no longer keeps its native node in _native: read BackgroundHex where the bridge has it now.");
    var property = native.GetType().GetProperty("BackgroundHex", any)
        ?? throw new Exception("The native node no longer has BackgroundHex: read it where the bridge has it now.");
    return property.GetValue(native) is string { Length: > 0 };
}

// A row's shape: its kinds, without its text, so that a list's rows count once.
static string Shape(SwiftView node) => node.Children.Count == 0
    ? node.Kind
    : $"{node.Kind}({string.Join(",", node.Children.Select(Shape))})";

// Draws one row of a built page alone, twice: as it is at the page's width, and with each
// child at its ideal width (SwiftUI fixedSize on the children; the row keeps its own frames) on
// a canvas twice as wide, so that a row wider than the page shows as one. Says "squeezed" when
// the second drawing fits the page and the first is not as high or is narrower, "kept" when
// they agree, and when they cannot be compared why: "wide" (the row at its children's widths
// does not fit the room it has, RoomInRow, or the row paints across the canvas), "tall" or
// "nothing" (painted).
// Issue 397: a row that paints its own surface (a card: the matching summary's two counts)
// paints across its whole width whatever is in it, so its painted box is its card's and was
// always "wide". Such a row is compared by what is painted on its surface instead
// (PaintedOnSurface): the same two drawings, the same verdicts, with the box of the paint that
// is not the surface's color in place of the box of everything painted. A surface with a
// stroke is still left out as "wide": its stroke is paint that is not its color, all around.
// The row stays in its page: the parent is put aside while the row is drawn (WithoutParent),
// and the children's fixed sizes are put back as they were.
static (string Verdict, string Detail) RowSqueeze(SwiftView row, double width) => WithoutParent(row, () =>
{
    const double canvas = 600;
    var kept = row.Children.Select(child => (child.FixedHorizontalSize, child.FixedVerticalSize)).ToArray();
    try
    {
        // Whole is the height of everything painted, which says whether the canvas cut it off.
        var onSurface = HasBackground(row);
        (double Width, double Height, double Whole)? Box(double wide)
        {
            if (!onSurface)
                return PaintedBox(row, wide, canvas) is { } box ? (box.Width, box.Height, box.Height) : null;
            return PaintedOnSurface(row, wide, canvas) is { OnSurface: { } inner } both
                ? (inner.Width, inner.Height, both.Painted.Height) : null;
        }
        var asItIs = Box(width);
        foreach (var child in row.Children)
            if (child.FixedWidth is null)
                child.WithFixedSize(true, child.FixedVerticalSize);
        var atOwnWidths = Box(width * 2);
        if (asItIs is not { } drawn || atOwnWidths is not { } own)
            return ("nothing", "");
        var detail = $"{drawn.Width:0.#} points wide and {drawn.Height:0.#} high as it is, {own.Width:0.#} wide and {own.Height:0.#} high with each child at its own width"
            + (onSurface ? " (what is painted on its surface)" : "");
        if (own.Width > RoomInRow(row, width) + 0.5)
            return ("wide", detail);
        if (drawn.Whole >= canvas - 1 || own.Whole >= canvas - 1)
            return ("tall", detail);
        return Math.Abs(drawn.Height - own.Height) > 1 || drawn.Width < own.Width - 1 ? ("squeezed", detail) : ("kept", detail);
    }
    finally
    {
        for (var index = 0; index < kept.Length; index++)
            if (row.Children[index].FixedWidth is null)
                row.Children[index].WithFixedSize(kept[index].Item1, kept[index].Item2);
    }
});

// Runs a drawing of one view of a built page with the view's parent put aside, and puts the
// parent back. A host takes only a view without a parent, and a view cannot always be taken
// out of its page and put back (RemoveAt works on containers, not on a button's label). The
// parent is read by reflection on purpose (issue 398): SwiftUIHost.CreateView refuses a view
// that has a parent so that an app cannot host one view in two places, and a public way around
// that for a test would weaken the rule for every caller. A bridge version that renames the
// field fails here, by name.
static T WithoutParent<T>(SwiftView view, Func<T> draw)
{
    var parentField = typeof(SwiftView).GetField("_parent",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
        ?? throw new Exception("SwiftView no longer keeps its parent in _parent: take the view out of its page another way.");
    var parent = parentField.GetValue(view);
    parentField.SetValue(view, null);
    try
    {
        return draw();
    }
    finally
    {
        parentField.SetValue(view, parent);
    }
}

// Issue 363: how a row of buttons is drawn in the room it has. Each child is drawn by itself
// with room (its own width and height; the parent is put aside, WithoutParent), then the
// row as built at the room's width. Needed is the children's own widths and the row's spacing,
// Widest the widest child by itself. OneRow: one block of paint, as high as the tallest child
// and as wide as Needed. Stacked: one block a child, each at its own size: as high as the
// children and the spacing, as wide as the widest. (Until the review of the first pass a row
// with a child wider than the room counted as stacked whatever its size; such a row is now
// neither, and the case fails it by Widest.)
static (double Needed, double Widest, bool OneRow, bool Stacked, string Detail) ButtonRowFit(SwiftView row, double room)
{
    static (double Width, double Height, int Blocks) Box(SwiftView view, double width, double height)
    {
        var blocks = PaintedBlocks(PaintedAlone(view, width, height), height);
        return (blocks.Max(block => block.Right) - blocks.Min(block => block.Left),
            blocks[^1].Bottom - blocks[0].Top, blocks.Count);
    }
    var own = row.Children.Select(child => Box(child, 1200, 400)).ToArray();
    var drawn = Box(row, room, 900);
    var gaps = row.Spacing * (own.Length - 1);
    var needed = own.Sum(button => button.Width) + gaps;
    var detail = $"painted {drawn.Width:0.#} wide and {drawn.Height:0.#} high in {drawn.Blocks} block(s) in {room:0.#} points; its buttons are {string.Join(" and ", own.Select(button => $"{button.Width:0.#} by {button.Height:0.#}"))} by themselves, one row {needed:0.#}";
    var oneRow = drawn.Blocks == 1 && Math.Abs(drawn.Height - own.Max(button => button.Height)) <= 2
        && Math.Abs(drawn.Width - needed) <= 2;
    var stacked = drawn.Blocks == own.Length
        && Math.Abs(drawn.Height - (own.Sum(button => button.Height) + gaps)) <= 2
        && Math.Abs(drawn.Width - own.Max(button => button.Width)) <= 2;
    return (needed, own.Max(button => button.Width), oneRow, stacked, detail);
}

// What a view of a built page paints by itself in a host of the given size. The view stays in
// its page: its parent is put aside while it is drawn (WithoutParent).
static bool[][] PaintedAlone(SwiftView view, double width, double height) =>
    WithoutParent(view, () => PaintedMask(view, width, height));

// The blocks of painted lines in a mask, top to bottom, each with its box in points: lines
// with paint that follow one another are one block (a button, a line of text, a row).
static List<(double Left, double Top, double Right, double Bottom, double Width, double Height)> PaintedBlocks(
    bool[][] mask, double height)
{
    var scale = mask.Length / height;
    var blocks = new List<(double Left, double Top, double Right, double Bottom, double Width, double Height)>();
    int top = -1, left = int.MaxValue, right = -1;
    for (var y = 0; y <= mask.Length; y++)
    {
        var painted = false;
        if (y < mask.Length)
            for (var x = 0; x < mask[y].Length; x++)
                if (mask[y][x])
                {
                    painted = true;
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                }
        if (painted && top < 0)
            top = y;
        if (!painted && top >= 0)
        {
            blocks.Add((left / scale, top / scale, (right + 1) / scale, y / scale,
                (right + 1 - left) / scale, (y - top) / scale));
            (top, left, right) = (-1, int.MaxValue, -1);
        }
    }
    return blocks;
}

// Issue 363 (the review of its first pass): the width a view has in the page that builds it,
// read from its built ancestors and not from numbers a case writes down: the screen's width,
// no more than an ancestor's maximum width, less every ancestor's side padding (the view's own
// too). Insets names each ancestor that took some, with the points on each side. It throws
// where an ancestor gives its width out in a way this cannot read: a fixed width, a row
// shared with a sibling that is not a spacer, a List or Form (their row insets are the
// system's).
static (double Room, string Insets) RoomInPage(SwiftView page, SwiftView view, double screen)
{
    var path = new List<SwiftView>();
    bool Walk(SwiftView node)
    {
        path.Add(node);
        if (ReferenceEquals(node, view) || node.Children.Any(Walk))
            return true;
        path.RemoveAt(path.Count - 1);
        return false;
    }
    if (!Walk(page))
        throw new Exception("The view is not in the page it was taken from.");
    var room = screen;
    var insets = new List<string>();
    for (var index = 0; index < path.Count; index++)
    {
        var ancestor = path[index];
        var name = string.IsNullOrEmpty(ancestor.AccessibilityIdentifier) ? ancestor.Kind : ancestor.AccessibilityIdentifier;
        if (index + 1 < path.Count)
        {
            if (ancestor.Kind is "list" or "form")
                throw new Exception($"{name} is a {ancestor.Kind}: the system sets its rows' insets, so the room in it cannot be read from the page.");
            if (ancestor.Kind == "hstack" && ancestor.Children.Any(child =>
                    !ReferenceEquals(child, path[index + 1]) && child.Kind != "spacer"))
                throw new Exception($"{name} is a row that shares its width between children, so the room in it cannot be read from the page.");
        }
        if (ancestor.FixedWidth is not null)
            throw new Exception($"{name} has a fixed width, so the room in it is not the screen's.");
        if (ancestor.MaximumWidth is { } most && most < room)
        {
            room = most;
            insets.Add($"{name} (at most {most:0.#} wide)");
        }
        var sides = ancestor.PaddingLeft + ancestor.PaddingRight;
        if (sides > 0)
        {
            room -= sides;
            insets.Add($"{name} {sides / 2:0.#}");
        }
    }
    return (room, insets.Count == 0 ? "nothing" : string.Join(", ", insets));
}

// The width and height in points of everything a view paints in a real SwiftUI host of the
// given size, or null when it paints nothing.
static (double Width, double Height)? PaintedBox(SwiftView root, double width, double height)
{
    bool[][] mask;
    try
    {
        mask = PaintedMask(root, width, height);
    }
    catch (Exception nothing) when (nothing.Message.StartsWith("The host painted nothing", StringComparison.Ordinal))
    {
        return null;
    }
    int top = -1, bottom = -1, left = int.MaxValue, right = -1;
    for (var y = 0; y < mask.Length; y++)
        for (var x = 0; x < mask[y].Length; x++)
            if (mask[y][x])
            {
                top = top < 0 ? y : top;
                bottom = y;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
            }
    var scale = mask.Length / height;
    return ((right + 1 - left) / scale, (bottom + 1 - top) / scale);
}

// The same for a host that is already there and stays: a mounted view can be drawn, changed
// and drawn again.
static bool[][] HostMask(NSView host, double width, double height)
{
    host.Frame = new CGRect(0, 0, width, height);
    host.LayoutSubtreeIfNeeded();
    using var bitmap = host.BitmapImageRepForCachingDisplayInRect(host.Bounds)
        ?? throw new Exception("The host has no bitmap to draw in.");
    host.CacheDisplay(host.Bounds, bitmap);
    if (!bitmap.HasAlpha || bitmap.IsPlanar || bitmap.BitsPerSample != 8)
        throw new Exception("The host's bitmap is not 8-bit meshed pixels with alpha, so paint cannot be told from background.");
    var samples = (int)bitmap.BitsPerPixel / 8;
    var alpha = bitmap.BitmapFormat.HasFlag(NSBitmapFormat.AlphaFirst) ? 0 : (int)bitmap.SamplesPerPixel - 1;
    // Read once: each of these is a call into the bitmap, and there is one read per pixel.
    var (data, stride, wide) = (bitmap.BitmapData, (int)bitmap.BytesPerRow, (int)bitmap.PixelsWide);
    var mask = new bool[(int)bitmap.PixelsHigh][];
    for (var y = 0; y < mask.Length; y++)
    {
        mask[y] = new bool[wide];
        for (var x = 0; x < wide; x++)
            mask[y][x] = Marshal.ReadByte(data, y * stride + x * samples + alpha) != 0;
    }
    if (!mask.Any(line => line.Any(pixel => pixel)))
        throw new Exception("The host painted nothing: this is the drawing, not the layout.");
    return mask;
}

// The height in points of everything a view paints in a real SwiftUI host of the given size.
static double PaintedHeight(SwiftView root, double width, double height)
{
    using var pool = new NSAutoreleasePool();
    var host = SwiftUIHost.CreateView(root);
    try
    {
        host.Frame = new CGRect(0, 0, width, height);
        host.LayoutSubtreeIfNeeded();
        using var bitmap = host.BitmapImageRepForCachingDisplayInRect(host.Bounds)
            ?? throw new Exception("The host has no bitmap to draw in.");
        host.CacheDisplay(host.Bounds, bitmap);
        if (!bitmap.HasAlpha || bitmap.IsPlanar || bitmap.BitsPerSample != 8)
            throw new Exception("The host's bitmap is not 8-bit meshed pixels with alpha, so paint cannot be told from background.");
        var (data, stride, wide, high) = (bitmap.BitmapData, (int)bitmap.BytesPerRow, (int)bitmap.PixelsWide, (int)bitmap.PixelsHigh);
        var samples = (int)bitmap.BitsPerPixel / 8;
        var alpha = bitmap.BitmapFormat.HasFlag(NSBitmapFormat.AlphaFirst) ? 0 : (int)bitmap.SamplesPerPixel - 1;
        int top = -1, bottom = -1;
        for (var y = 0; y < high; y++)
            for (var x = 0; x < wide; x++)
                if (Marshal.ReadByte(data, y * stride + x * samples + alpha) != 0)
                {
                    top = top < 0 ? y : top;
                    bottom = y;
                    break;
                }
        if (top < 0)
            throw new Exception("The host painted nothing: this is the drawing, not the layout.");
        return (bottom + 1 - top) / (high / height);
    }
    finally
    {
        SwiftUIHost.DetachView(root, host);
    }
}

// Draws a view that paints its own surface (a reply's bubble) in a real SwiftUI host and
// returns, for each line of ink on that surface, the ink's left and right edge in points. The
// surface is everything painted; its color is read 8 points in from its left and 4 down from
// its top, inside a bubble's padding (12 and 10), and ink is a pixel that differs from it. The
// surface's outer 4 points are not read: its edge and corners are neither. Pixel rows of ink
// less than 3 points apart are one line (an underline under its title).
static List<(double Left, double Right)> InkRows(SwiftView root, double width, double height)
{
    var host = SwiftUIHost.CreateView(root);
    try
    {
        host.Frame = new CGRect(0, 0, width, height);
        host.LayoutSubtreeIfNeeded();
        using var bitmap = host.BitmapImageRepForCachingDisplayInRect(host.Bounds)
            ?? throw new Exception("The host has no bitmap to draw in.");
        host.CacheDisplay(host.Bounds, bitmap);
        if (!bitmap.HasAlpha || bitmap.IsPlanar || bitmap.BitsPerSample != 8)
            throw new Exception("The host's bitmap is not 8-bit meshed pixels with alpha, so ink cannot be told from its surface.");
        var (data, stride, wide, high) = (bitmap.BitmapData, (int)bitmap.BytesPerRow, (int)bitmap.PixelsWide, (int)bitmap.PixelsHigh);
        var scale = wide / width;
        var samples = (int)bitmap.BitsPerPixel / 8;
        var alpha = bitmap.BitmapFormat.HasFlag(NSBitmapFormat.AlphaFirst) ? 0 : (int)bitmap.SamplesPerPixel - 1;
        int top = -1, bottom = -1, left = int.MaxValue, right = -1;
        for (var y = 0; y < high; y++)
            for (var x = 0; x < wide; x++)
                if (Marshal.ReadByte(data, y * stride + x * samples + alpha) != 0)
                {
                    top = top < 0 ? y : top;
                    bottom = y;
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                }
        if (top < 0)
            throw new Exception("The host painted nothing: this is the drawing, not the layout.");
        if (bottom == high - 1)
            throw new Exception($"The surface is taller than the {height} points it was drawn in, so its last lines are not known.");
        var edge = (int)(4 * scale);
        var surface = (top + edge) * stride + (left + 2 * edge) * samples;
        bool Ink(int x, int y)
        {
            for (var sample = 0; sample < samples; sample++)
                if (Math.Abs(Marshal.ReadByte(data, y * stride + x * samples + sample) - Marshal.ReadByte(data, surface + sample)) > 24)
                    return true;
            return false;
        }
        var lines = new List<(int Top, int Bottom, int Left, int Right)>();
        for (var y = top + edge; y <= bottom - edge; y++)
        {
            (int Left, int Right)? inked = null;
            for (var x = left + edge; x <= right - edge; x++)
                if (Ink(x, y))
                    inked = (inked?.Left ?? x, x);
            if (inked is not { } found)
                continue;
            if (lines.Count > 0 && y - lines[^1].Bottom < 3 * scale)
                lines[^1] = (lines[^1].Top, y, Math.Min(lines[^1].Left, found.Left), Math.Max(lines[^1].Right, found.Right));
            else
                lines.Add((y, y, found.Left, found.Right));
        }
        return lines.Select(line => (line.Left / scale, (line.Right + 1) / scale)).ToList();
    }
    finally
    {
        SwiftUIHost.DetachView(root, host);
    }
}

// Issue 397: for a view that paints its own surface (a card), the box in points of everything
// it paints and the box of what is painted on the surface, or null for either when there is
// none. The surface's color is the one most of the opaque pixels have (a card is mostly card),
// and what is on it is every opaque pixel that differs from that color, as HeightOffCanvas
// tells a Form's canvas from what is on it. Only opaque pixels are read: the surface's rounded
// corners and a shadow under it are partly transparent and are neither surface nor on it. A
// child that runs past the surface's edge is opaque where its glyphs are, so it counts.
static ((double Width, double Height) Painted, (double Width, double Height)? OnSurface)? PaintedOnSurface(
    SwiftView root, double width, double height)
{
    var host = SwiftUIHost.CreateView(root);
    try
    {
        host.Frame = new CGRect(0, 0, width, height);
        host.LayoutSubtreeIfNeeded();
        using var bitmap = host.BitmapImageRepForCachingDisplayInRect(host.Bounds)
            ?? throw new Exception("The host has no bitmap to draw in.");
        host.CacheDisplay(host.Bounds, bitmap);
        if (!bitmap.HasAlpha || bitmap.IsPlanar || bitmap.BitsPerSample != 8 || bitmap.BitsPerPixel != 32)
            throw new Exception("The host's bitmap is not 8-bit meshed pixels of four samples with alpha, so a surface cannot be told from what is on it.");
        var (data, stride, wide, high) = (bitmap.BitmapData, (int)bitmap.BytesPerRow, (int)bitmap.PixelsWide, (int)bitmap.PixelsHigh);
        var alpha = 8 * (bitmap.BitmapFormat.HasFlag(NSBitmapFormat.AlphaFirst) ? 0 : (int)bitmap.SamplesPerPixel - 1);
        // One read a pixel: its four samples, the first in the lowest byte.
        var pixels = new int[high * wide];
        var colors = new Dictionary<int, int>();
        int top = -1, bottom = -1, left = int.MaxValue, right = -1;
        for (var y = 0; y < high; y++)
            for (var x = 0; x < wide; x++)
            {
                var pixel = pixels[y * wide + x] = Marshal.ReadInt32(data, y * stride + x * 4);
                if (((pixel >> alpha) & 0xFF) == 0)
                    continue;
                top = top < 0 ? y : top;
                bottom = y;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                if (((pixel >> alpha) & 0xFF) == 0xFF)
                    colors[pixel] = colors.GetValueOrDefault(pixel) + 1;
            }
        if (top < 0)
            return null;
        var scale = wide / width;
        var painted = ((right + 1 - left) / scale, (bottom + 1 - top) / scale);
        if (colors.Count == 0)
            return (painted, null);
        var surface = colors.MaxBy(color => color.Value).Key;
        bool OnIt(int pixel)
        {
            if (((pixel >> alpha) & 0xFF) != 0xFF)
                return false;
            for (var sample = 0; sample < 32; sample += 8)
                if (Math.Abs(((pixel >> sample) & 0xFF) - ((surface >> sample) & 0xFF)) > 24)
                    return true;
            return false;
        }
        (top, bottom, left, right) = (-1, -1, int.MaxValue, -1);
        for (var y = 0; y < high; y++)
            for (var x = 0; x < wide; x++)
                if (OnIt(pixels[y * wide + x]))
                {
                    top = top < 0 ? y : top;
                    bottom = y;
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                }
        return (painted, top < 0 ? null : ((right + 1 - left) / scale, (bottom + 1 - top) / scale));
    }
    finally
    {
        SwiftUIHost.DetachView(root, host);
    }
}

// The height in points of everything in a view that is not its canvas: for a page that paints
// its own background (a grouped Form), where every pixel is painted. The canvas color is the
// top left pixel's.
static double HeightOffCanvas(SwiftView root, double width, double height)
{
    var host = SwiftUIHost.CreateView(root);
    try
    {
        host.Frame = new CGRect(0, 0, width, height);
        host.LayoutSubtreeIfNeeded();
        using var bitmap = host.BitmapImageRepForCachingDisplayInRect(host.Bounds)
            ?? throw new Exception("The host has no bitmap to draw in.");
        host.CacheDisplay(host.Bounds, bitmap);
        if (bitmap.IsPlanar || bitmap.BitsPerSample != 8)
            throw new Exception("The host's bitmap is not 8-bit meshed pixels, so the canvas cannot be told from what is on it.");
        var (data, stride, wide, high) = (bitmap.BitmapData, (int)bitmap.BytesPerRow, (int)bitmap.PixelsWide, (int)bitmap.PixelsHigh);
        var samples = (int)bitmap.BitsPerPixel / 8;
        bool OnCanvas(int x, int y)
        {
            for (var sample = 0; sample < samples; sample++)
                if (Math.Abs(Marshal.ReadByte(data, y * stride + x * samples + sample) - Marshal.ReadByte(data, sample)) > 8)
                    return false;
            return true;
        }
        int top = -1, bottom = -1;
        for (var y = 0; y < high; y++)
            for (var x = 0; x < wide; x++)
                if (!OnCanvas(x, y))
                {
                    top = top < 0 ? y : top;
                    bottom = y;
                    break;
                }
        if (top < 0)
            throw new Exception("The host painted nothing but its canvas: this is the drawing, not the layout.");
        if (bottom == high - 1)
            throw new Exception($"The page is taller than the {height} points it was drawn in, so its height is not known.");
        return (bottom + 1 - top) / (high / height);
    }
    finally
    {
        SwiftUIHost.DetachView(root, host);
    }
}

// A failure names the line and the expression that was false, on one line (issue 295: four
// cases failed from 2026-11-13 with "Assertion failed." and nothing to say which expectation).
static void Assert(bool condition,
    [CallerArgumentExpression(nameof(condition))] string expression = "",
    [CallerLineNumber] int line = 0)
{
    if (!condition)
        throw new Exception($"Assertion failed at line {line}: "
            + string.Join(' ', expression.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
}

static void Throws<T>(Action action) where T : Exception
{
    try
    {
        action();
    }
    catch (T)
    {
        return;
    }
    throw new Exception($"Expected {typeof(T).Name}.");
}

// A Dashboard-shaped page: 2000 points of content, 800 points visible inside 100 points of
// top inset and the floating button's 80-point bottom inset (SwiftUI containerSize).
static SwiftScrollGeometry Geometry(double offset) => new(offset, 2000, 800, 100, 80);

static SwiftView FloatingPage(out SwiftView scroll, out SwiftView entry)
{
    scroll = Views.Scroll(Views.VStack(Views.Text("Card")));
    entry = Views.HStack(Views.Button("Ask", () => { }));
    return Views.BottomInset(scroll, entry);
}

// One settled reply of Sam's, as the stream draws it under the learner's question.
// A reply that is not settled yet (a local echo) has no row of links under it.
static NativeSamEntry SamReply(bool settled = true) =>
    new(settled ? "m-1" : "local:m-1", NativeSamEntryKind.Sam, "A reply.", default, 1, default, default, null, default);

static SamActions NoSamActions() => new(
    Open: () => { }, Close: () => { }, ToggleSize: () => { }, ToggleConversations: () => { },
    NewConversation: () => { }, OpenConversation: _ => { }, DraftChanged: _ => { }, Send: () => { },
    Retry: () => { }, Stop: () => { }, Dismiss: () => { }, ReloadPlan: () => { }, Accept: () => { },
    Reject: () => { }, Undo: () => { }, Starter: (_, _) => { }, ToggleEvidence: _ => { },
    ApproveSet: () => { }, DeclineSet: () => { }, StartReview: () => { }, OpenWord: _ => { },
    StartActivity: () => { }, CancelActivity: () => { }, DismissActivity: () => { },
    Writes: new SamWriteActions(_ => { }, _ => { }, () => { }, () => { }, _ => { }, _ => { }, _ => { }),
    Memory: new SamMemoryActions(() => { }, () => { }, _ => { }, () => { }, () => { }, () => { }),
    Messages: new SamMessageActions(_ => { }, _ => { }, _ => { }, () => { }, () => { }),
    ManageConversations: new SamConversationActions((_, _) => { }, _ => { }, () => { }, () => { }, _ => { }));

static NativeQuizState QuizCorrection() =>
    new(NativePhase.Feedback, NativeDestination.VocabularyQuiz,
        new NativeQuizPrompt("w-1", "오른쪽 하고 비슷하게 들리네요", "Korean", null, null,
            IsTargetLanguagePrompt: true, ShowWrittenPrompt: true, CanPlayPromptAudio: true,
            ShowPhoto: false, TargetLanguageEngaged: true),
        Mode: "Text", CorrectAnswerAfterGrading: "sounds similar to the right side",
        RequiresCorrection: true, CurrentTurn: 3, TurnsInRound: 10, TotalTurns: 10,
        TurnId: "t-1", SelectedAnswer: "sounds right", AnswerWasCorrect: false);

static string QuizEnglish(string key) => key switch
{
    "VocabQuiz_SubmitAnswer" => "Submit",
    NativeText.QuizOverride => "I was correct",
    NativeText.CorrectionRequired => "Type the correct answer to continue",
    "VocabQuiz_TypeTranslation" => "Type the translation",
    "NativeVocabQuiz_IncorrectFeedback" => "The answer is: {0}",
    _ => key
};

// Issue 356, ReadStoredVocabulary: the preferences and files the store's repositories ask for,
// held in memory and in the scratch directory.
sealed class ScratchViewPreferences : IPreferencesService
{
    private readonly Dictionary<string, object> _values = [];
    public T Get<T>(string key, T defaultValue) =>
        _values.TryGetValue(key, out var value) && value is T typed ? typed : defaultValue;
    public void Set<T>(string key, T value) => _values[key] = value!;
    public void Remove(string key) => _values.Remove(key);
    public void Clear() => _values.Clear();
}

sealed class ScratchViewFiles(string directory) : IFileSystemService
{
    public string AppDataDirectory => directory;
    public Task<Stream> OpenAppPackageFileAsync(string filename) =>
        throw new FileNotFoundException("The view tests have no app package.", filename);
}
