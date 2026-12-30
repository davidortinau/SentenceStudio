using Android.Util;
using AndroidX.Compose;
using AndroidX.Compose.Runtime;
using SentenceStudio.Native;
using SentenceStudio.Services.DailyReview;
using ComposeButton = AndroidX.Compose.Button;
using ComposeScrollState = AndroidX.Compose.ScrollState;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Where a Daily Review or Conjugation screen puts its parts (iOS DailyReviewComponent). Every step is
/// two groups, what is asked (the subject) and what is done about it (the action, with its buttons at
/// the bottom); only where they go changes with the window
/// (<see cref="NativeAdaptiveLayout.DailyReviewLayout"/>).
/// </summary>
internal sealed partial class AndroidSliceShell
{
    /// <summary>What is asked takes this share of two panes; a screen between the steps, and a fold, has halves.</summary>
    private const float DailyReviewSubjectShare = 0.39f;
    private const int DailyReviewLabelSize = 17;

    /// <summary>The room a pane's content has, in dp: its width inside the edges, and its height above the buttons and the keyboard.</summary>
    private sealed record DailyReviewRoom(double Width, double Height);

    /// <summary>What stands at the top of a pane, in its middle and at its bottom.</summary>
    private sealed record DailyReviewGroups(List<ComposableNode> Top, List<ComposableNode> Middle, List<ComposableNode> Bottom);

    /// <summary>
    /// A screen: its groups are made for the room they get. Without <see cref="Action"/> the subject holds
    /// everything, in one column. <see cref="Chapter"/>: the subject is on the theme's own colour.
    /// <see cref="Flat"/>: every dp of the height is needed.
    /// </summary>
    private sealed record DailyReviewPage(Func<DailyReviewRoom, DailyReviewGroups> Subject,
        Func<DailyReviewRoom, DailyReviewGroups>? Action, List<ComposableNode> Buttons, bool Chapter = false,
        bool Flat = false);

    private ComposableNode RenderDailyReview(AndroidVisualPalette palette)
    {
        var state = DailyReview;
        var title = Localize(ActivityTitleKey(_activityRoute));
        var header = ScreenHeader(title, palette, back: true, backAutomationId: NativeDailyReviewAccess.Back);
        if (header is TopAppBar bar)
            bar.Title = Heading(title, palette, 22,
                Modifier.TestTag(NativeDailyReviewAccess.Title).Semantics(semantics => semantics.Heading()));
        var window = WindowPosture;
        var layout = NativeAdaptiveLayout.DailyReviewLayout(window, WindowFontScale);
        var split = layout == NativeDailyReviewLayout.Halves ? ContentFoldSplit() : null;
        // A session left at a typed step says so already on its start screen.
        var types = state is { Types: true, IsStarting: false } && !_dailyReviewSwapping;
        // A step typed on a tabletop is one column in the half that stands up.
        var two = (layout == NativeDailyReviewLayout.SideBySide || split is not null)
            && !NativeAdaptiveLayout.DailyReviewTypesAboveHinge(window, types);
        var page = DailyReviewContent(state, two, palette);
        // Each step, and its answer, starts at the top of its own scroll.
        var scrollKey = $"{state.Phase}:{state.IsStarting}:{state.Step?.Id}:{state.Answer.Verdict}:{_dailyReviewSwapping}";

        return new Composed(composer =>
        {
            var subjectScroll = composer.Remember(() => new ComposeScrollState(), scrollKey);
            var actionScroll = composer.Remember(() => new ComposeScrollState(), scrollKey);

            ComposableNode OneColumn(Modifier place) => page.Chapter
                ? DailyReviewChapterColumn(page, place, subjectScroll, palette)
                : DailyReviewPane(NativeDailyReviewAccess.Subject, page.Subject, page.Buttons, place, subjectScroll,
                    (int)NativeAdaptiveLayout.DailyReviewColumnWidth);
            ComposableNode Subject(Modifier place) => DailyReviewPane(NativeDailyReviewAccess.Subject, page.Subject, [],
                page.Chapter ? place.Background(palette.Primary) : place, subjectScroll, vertical: page.Flat ? 2 : 8);
            ComposableNode ActionSide(Modifier place) =>
                DailyReviewPane(NativeDailyReviewAccess.Action, page.Action!, page.Buttons, place, actionScroll,
                    vertical: page.Flat ? 2 : 8);

            if (split is { } fold)
            {
                var book = fold.Axis == NativeHingeOrientation.Vertical;
                var alone = page.Action is null || !two;
                var first = new Column
                {
                    book ? Modifier.Width((int)Math.Round(fold.FirstDp)).FillMaxHeight()
                        : Modifier.FillMaxWidth().Height((int)Math.Round(fold.FirstDp)),
                    header,
                    alone ? OneColumn(Modifier.FillMaxWidth().Weight(1f)) : Subject(Modifier.FillMaxWidth().Weight(1f)),
                };
                var gap = (int)Math.Round(fold.GapDp);
                if (book)
                    return new Row
                    {
                        Modifier.FillMaxSize().TestTag(NativeDailyReviewAccess.Screen),
                        first,
                        gap >= 1 ? new Spacer(Modifier.Width(gap).FillMaxHeight()) : new VerticalDivider { Color = palette.Border },
                        alone ? new Spacer(Modifier.Weight(1f)) : ActionSide(Modifier.Weight(1f).FillMaxHeight()),
                    };
                return new Column
                {
                    Modifier.FillMaxSize().TestTag(NativeDailyReviewAccess.Screen),
                    first,
                    gap >= 1 ? new Spacer(Modifier.Height(gap).FillMaxWidth()) : new HorizontalDivider { Color = palette.Border },
                    alone ? new Spacer(Modifier.Weight(1f)) : ActionSide(Modifier.Weight(1f).FillMaxWidth()),
                };
            }
            var share = page.Chapter ? 0.5f : DailyReviewSubjectShare;
            var wide = Modifier.FillMaxWidth().Weight(1f).TestTag(NativeDailyReviewAccess.Screen + ".columns");
            var body = two && page.Action is not null
                ? new Row
                {
                    // The colour of a chapter goes to the edge of a wide window.
                    page.Chapter ? wide : Modifier.WidthIn(max: (int)NativeAdaptiveLayout.DailyReviewMaxWidth).FillMaxWidth()
                        .Weight(1f).TestTag(NativeDailyReviewAccess.Screen + ".columns"),
                    Subject(Modifier.Weight(share).FillMaxHeight()),
                    ActionSide(Modifier.Weight(1f - share).FillMaxHeight()),
                }
                : OneColumn(Modifier.FillMaxWidth().Weight(1f));
            // Over the keyboard of a phone on its side the bar gives its room to the field; the box in
            // its place keeps the field the same one, so it does not lose the keyboard.
            return new BoxWithConstraints(room => new Column(Arrangement.Top, Alignment.Horizontal.CenterHorizontally)
            {
                Modifier.FillMaxSize(),
                new Box
                {
                    Modifier.FillMaxWidth(),
                    NativeAdaptiveLayout.DailyReviewHidesBar(room.MaxHeight.Value, types) ? new Box() : header,
                },
                body,
            })
            {
                Modifier = Modifier.FillMaxSize().TestTag(NativeDailyReviewAccess.Screen),
            };
        });
    }

    /// <summary>
    /// A pane with something at its top, in its middle and at its bottom, and its buttons under it, over
    /// the keyboard when that is up. With more than fits, as at a large text size, it scrolls. The groups
    /// are always there, so the field stays the same element whatever is around it.
    /// </summary>
    private static ComposableNode DailyReviewPane(string key, Func<DailyReviewRoom, DailyReviewGroups> content,
        List<ComposableNode> buttons, Modifier place, ComposeScrollState scroll, int? maxWidth = null, int vertical = 8)
    {
        var pane = new Column(Arrangement.Top, Alignment.Horizontal.CenterHorizontally)
        {
            place,
            new BoxWithConstraints(room =>
            {
                var groups = content(DailyReviewRoomOf(room, maxWidth));
                return new Column(Arrangement.Top, Alignment.Horizontal.CenterHorizontally)
                {
                    Modifier.FillMaxSize().VerticalScroll(scroll),
                    new Column(Arrangement.SpaceBetween)
                    {
                        DailyReviewWidth(maxWidth).HeightIn(min: room.MaxHeight)
                            .Padding(horizontal: AndroidVisualTheme.PagePadding, vertical: vertical).TestTag(key),
                        DailyReviewGroup(groups.Top),
                        DailyReviewGroup(groups.Middle, vertical),
                        DailyReviewGroup(groups.Bottom),
                    },
                };
            })
            {
                Modifier = Modifier.FillMaxWidth().Weight(1f),
            },
        };
        if (buttons.Count > 0)
            pane.Add(DailyReviewButtonBar(key, buttons, maxWidth));
        return pane;
    }

    private static Modifier DailyReviewWidth(int? maxWidth) =>
        maxWidth is { } max ? Modifier.WidthIn(max: max).FillMaxWidth() : Modifier.FillMaxWidth();

    private static DailyReviewRoom DailyReviewRoomOf(BoxConstraints room, int? maxWidth) =>
        new(Math.Min(room.MaxWidth.Value, maxWidth ?? float.MaxValue) - 2 * AndroidVisualTheme.PagePadding, room.MaxHeight.Value);

    private static Column DailyReviewGroup(List<ComposableNode> items, int vertical = 0)
    {
        var group = new Column(Arrangement.SpacedBy(12)) { Modifier.FillMaxWidth().Padding(vertical: vertical) };
        foreach (var item in items)
            group.Add(item);
        return group;
    }

    private static Column DailyReviewButtonBar(string key, List<ComposableNode> buttons, int? maxWidth)
    {
        var bar = new Column(Arrangement.SpacedBy(8))
        {
            DailyReviewWidth(maxWidth).Padding(horizontal: AndroidVisualTheme.PagePadding, vertical: 8).TestTag(key + ".buttons"),
        };
        foreach (var button in buttons)
            bar.Add(button);
        return bar;
    }

    // ---- Content ------------------------------------------------------------------------------

    private DailyReviewPage DailyReviewContent(NativeDailyReviewState state, bool two, AndroidVisualPalette palette)
    {
        static DailyReviewPage Plain(List<ComposableNode> items, List<ComposableNode> buttons) => new(_ => new(items, [], []), null, buttons);
        switch (state.Phase)
        {
            case NativePhase.Idle or NativePhase.Loading:
                return Plain([StudyLoading(NativeDailyReviewAccess.Loading, palette)], []);
            case NativePhase.Empty:
                var key = state.Mode == DailyReviewMode.Conjugation ? "Conjugation_Empty" : "DailyReview_Empty";
                var title = DailyReviewSized(NativeDailyReviewAccess.Empty, DailyReviewWords[key + "Title"], 22, palette.Text, FontWeight.SemiBold);
                title.Modifier = Modifier.TestTag(NativeDailyReviewAccess.Empty).Semantics(semantics => semantics.Heading());
                return Plain([title, DailyReviewSmall(NativeDailyReviewAccess.Empty + ".why", DailyReviewWords[key + "Body"], palette)],
                    [DailyReviewBackToStudy()]);
            case NativePhase.Ready when state.Review is { } review:
                if (state.Start is { } start)
                    return DailyReviewStartPage(state, start, two, palette);
                if (review.Finished)
                    return DailyReviewFinishPage(state, two, palette);
                return _dailyReviewSwapping ? DailyReviewShownPage(state, state.Step!, two, palette) : state.Step!.Kind switch
                {
                    DailyReviewStepKind.Recall or DailyReviewStepKind.TypeForm or DailyReviewStepKind.Sentence =>
                        DailyReviewTypedPage(state, state.Step, two, palette),
                    DailyReviewStepKind.Offer => DailyReviewOfferPage(state, state.Step, two, palette),
                    _ => DailyReviewShownPage(state, state.Step, two, palette),
                };
            default:
                return Plain([MessageBlock(Localize(state.ErrorKey ?? NativeText.UnexpectedError),
                    NativeMessageKind.Error, palette, NativeDailyReviewAccess.Error)], state.Phase == NativePhase.Error
                    ? [
                        Action(Localize(NativeText.Retry), NativeDailyReviewAccess.Next,
                            () => DailyReviewCommand((presenter, token) => presenter.RetryAsync(token)), true),
                        DailyReviewBackToStudy(primary: false),
                    ]
                    : [DailyReviewBackToStudy()]);
        }
    }

    /// <summary>What went wrong with saving or sound, over whatever is on screen.</summary>
    private static List<ComposableNode> DailyReviewNotices(NativeDailyReviewState state, AndroidVisualPalette palette)
    {
        var notices = new List<ComposableNode>();
        if (state.SaveFailed)
            notices.Add(MessageBlock(DailyReviewWords["DailyReview_SaveFailed"], NativeMessageKind.Warning,
                palette, NativeDailyReviewAccess.Notice + ".save", compact: true));
        if (state.Notice is { } notice)
            notices.Add(MessageBlock(notice.Format(Localize), notice.Kind, palette, NativeDailyReviewAccess.Notice, compact: true));
        return notices;
    }

    // ---- Text ---------------------------------------------------------------------------------

    /// <summary>
    /// A size in sp as the dp it is drawn at. Android makes large text grow less than small text, so a
    /// size that is computed to fit goes through here and <see cref="DailyReviewFixed"/>.
    /// </summary>
    private double DailyReviewDp(double sp) => activity.Resources?.DisplayMetrics is { } metrics
        ? TypedValue.ApplyDimension(ComplexUnitType.Sp, (float)sp, metrics) / WindowDensity : sp;

    private Sp DailyReviewSp(double dp) => new(activity.Resources?.DisplayMetrics is { } metrics
        ? TypedValue.DeriveDimension(ComplexUnitType.Sp, (float)dp * WindowDensity, metrics) : (float)dp);

    /// <summary>
    /// Text of its own size, which grows with the learner's text size. The theme's line height is
    /// shorter than a large size, so wrapped lines would overlap without one of its own.
    /// </summary>
    private Text DailyReviewSized(string tag, string value, double sp, Color color, FontWeight? weight = null) =>
        DailyReviewFixed(tag, value, DailyReviewDp(sp), color, weight);

    /// <summary>
    /// Text drawn at exactly this many dp: its room was measured with the learner's text size in it. The
    /// theme spaces letters out for small text, which would pull a large word apart.
    /// </summary>
    private Text DailyReviewFixed(string tag, string value, double dp, Color color, FontWeight? weight = null) => new(value)
    {
        Modifier = Modifier.TestTag(tag),
        Color = color,
        FontSize = DailyReviewSp(dp),
        LineHeight = DailyReviewSp(dp * 1.25),
        LetterSpacing = new Sp(0),
        FontWeight = weight ?? FontWeight.Normal,
    };

    private Text DailyReviewSmall(string tag, string value, AndroidVisualPalette palette) =>
        DailyReviewSized(tag, value, DailyReviewLabelSize, palette.SecondaryText);

    /// <summary>From this text size a word and what is said of it go over each other, not beside.</summary>
    private bool DailyReviewStacks => WindowFontScale > 1.3f;

    private ComposableNode DailyReviewBeside(Modifier place, int spacing, params ComposableNode[] parts)
    {
        ComposableContainer said = DailyReviewStacks ? new Column(Arrangement.SpacedBy(4)) { place }
            : new Row(Arrangement.SpacedBy(spacing), Alignment.Vertical.CenterVertically) { place };
        foreach (var part in parts)
            said.Add(part);
        return said;
    }

    // ---- Shared by the steps ------------------------------------------------------------------

    private static string DailyReviewJoin(string separator, params string?[] parts) =>
        string.Join(separator, parts.Where(part => !string.IsNullOrWhiteSpace(part)));

    private static Icon DailyReviewMarkIcon(string tag, bool right, Color color, double size) =>
        new(right ? Icons.Default.CheckCircle : Icons.Default.Close, null)
        {
            Modifier = Modifier.Size((int)size).TestTag(tag),
            Tint = color,
        };

    // One bar for each stage, each with its share done; its words are the line under it.
    private ComposableNode DailyReviewProgressBars(NativeDailyReviewState state, bool bare, AndroidVisualPalette palette)
    {
        if (state.Progress is not { } progress)
            return new Box();
        var line = DailyReviewWords.Progress(progress);
        var bars = new Row(Arrangement.SpacedBy(6))
        {
            Modifier.FillMaxWidth(),
        };
        foreach (var (_, fraction) in progress.Stages)
        {
            var track = new Box
            {
                Modifier.Weight(1f).Height(5).Background(palette.Border, Shape.RoundedCorners(3)),
            };
            if (fraction > 0)
                track.Add(new Box
                {
                    Modifier.FillMaxWidth((float)Math.Clamp(fraction, 0, 1)).Height(5)
                        .Background(palette.Primary, Shape.RoundedCorners(3)),
                });
            bars.Add(track);
        }
        var column = new Column(Arrangement.SpacedBy(4))
        {
            Modifier.FillMaxWidth().TestTag(NativeDailyReviewAccess.Progress)
                .ClearAndSetSemantics(semantics => semantics.ContentDescription(line)),
            bars,
        };
        if (!bare)
            column.Add(StudyCaption(line, palette, NativeDailyReviewAccess.Progress + ".line"));
        return column;
    }

    private ComposableNode DailyReviewHear(NativeDailyReviewState state, string audible, AndroidVisualPalette palette)
    {
        var label = DailyReviewWords.Format("DailyReview_Hear", audible);
        var enabled = !state.IsRecording;
        var playing = state.Sound == NativeDailyReviewSound.Example;
        var button = new IconButton(() => DailyReviewCommand((presenter, token) => presenter.HearAsync(token)), enabled: enabled)
        {
            Modifier = Modifier.Size(AndroidVisualTheme.ControlHeight)
                .Border(1, palette.Border, AndroidVisualTheme.ControlHeight / 2)
                .TestTag(NativeDailyReviewAccess.Hear)
                .Semantics(semantics =>
                {
                    semantics.ContentDescription(label);
                    semantics.Selected(playing);
                }),
        };
        button.Add(state.Sound == NativeDailyReviewSound.Loading
            ? new CircularProgressIndicator { Modifier = Modifier.Size(20) }
            : new Icon(playing ? Resource.Drawable.ic_stop : Resource.Drawable.ic_volume_up, null)
            {
                Modifier = Modifier.Size(22),
                Tint = enabled ? palette.Text : palette.SecondaryText.WithOpacity(0.5f),
            });
        return button;
    }

    /// <summary>Lines with the button that plays them at their end.</summary>
    private ComposableNode DailyReviewWithHear(NativeDailyReviewState state, ComposableNode lines, AndroidVisualPalette palette) =>
        state.Audible is not { } audible ? lines : new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth(),
            new Box { Modifier.Weight(1f), lines },
            DailyReviewHear(state, audible, palette),
        };

    /// <summary>Right, wrong or neither, by symbol and words as well as colour, and what follows from it.</summary>
    private List<ComposableNode> DailyReviewVerdictLines(DailyReviewVerdict verdict, DailyReviewFeedback feedback, double size,
        AndroidVisualPalette palette)
    {
        var icon = verdict switch
        {
            DailyReviewVerdict.Right => DailyReviewMarkIcon(NativeDailyReviewAccess.Feedback + ".mark", true, palette.Success, 22),
            DailyReviewVerdict.Wrong => DailyReviewMarkIcon(NativeDailyReviewAccess.Feedback + ".mark", false, palette.Danger, 22),
            _ => new Icon(Icons.Default.Info, null)
            {
                Modifier = Modifier.Size(22).TestTag(NativeDailyReviewAccess.Feedback + ".mark"), Tint = palette.SecondaryText,
            },
        };
        List<ComposableNode> lines =
        [
            new Row(Arrangement.SpacedBy(6), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().TestTag(NativeDailyReviewAccess.Feedback),
                icon,
                DailyReviewSized(NativeDailyReviewAccess.Feedback + ".title", feedback.Title, size, palette.Text, FontWeight.SemiBold),
            },
        ];
        if (feedback.Body is { Length: > 0 } body)
            lines.Add(DailyReviewSized(NativeDailyReviewAccess.Feedback + ".body", body, size * 0.9, palette.Text));
        return lines;
    }

    /// <summary>
    /// A full-width choice. Answered, it is disabled but keeps its colours: that is when the learner
    /// reads it. Its line marks a choice.
    /// </summary>
    private static ComposableNode DailyReviewChoice(string id, List<ComposableNode> row, string spoken, Action action,
        AndroidVisualPalette palette, bool enabled = true, bool? selected = null, double minHeight = 56) =>
        new Composed(composer =>
        {
            var chosen = selected == true;
            var button = new ComposeButton(action, enabled: enabled)
            {
                Modifier = Modifier.FillMaxWidth().HeightIn(min: (float)minHeight)
                    .Border(chosen ? 3 : 1, chosen ? palette.Primary : palette.Border, AndroidVisualTheme.ControlRadius)
                    .TestTag(id)
                    .Semantics(semantics =>
                    {
                        semantics.ContentDescription(spoken);
                        if (selected is { } value)
                            semantics.Selected(value);
                    }),
                Shape = Shape.RoundedCorners(AndroidVisualTheme.ControlRadius),
                Colors = composer.ButtonColors(containerColor: palette.Elevated, contentColor: palette.Text,
                    disabledContainerColor: palette.Elevated, disabledContentColor: palette.Text),
                ContentPadding = new PaddingValues(12, 4),
            };
            var content = new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically) { Modifier.FillMaxWidth() };
            foreach (var part in row)
                content.Add(part);
            button.Add(content);
            return button;
        });

    // ---- Buttons ------------------------------------------------------------------------------

    private ComposableNode DailyReviewBackToStudy(bool primary = true) =>
        Action(DailyReviewWords["DailyReview_BackToStudy"], NativeDailyReviewAccess.Done, ExitActivity, !Busy.Value, primary);

    private List<ComposableNode> DailyReviewButtons(NativeDailyReviewState state, DailyReviewStep step)
    {
        ComposableNode Next(string key, bool enabled = true) => Action(DailyReviewWords[key],
            NativeDailyReviewAccess.Next, () => DailyReviewCommand((presenter, token) => presenter.NextAsync(token)), enabled);
        ComposableNode Secondary(string key, string id, Func<NativeDailyReviewPresenter, CancellationToken, Task<NativeDailyReviewState>> command) =>
            Action(DailyReviewWords[key], id, () => DailyReviewCommand(command), !state.IsGrading, primary: false);
        // Check follows the field on its own, so the other letters redraw nothing.
        ComposableNode CheckTyped() => new Composed(_ => Action(DailyReviewWords["DailyReview_Check"], NativeDailyReviewAccess.Check,
            CheckDailyReview, !string.IsNullOrWhiteSpace(DailyReviewDraft.Value.Text)));
        switch (step.Kind)
        {
            case DailyReviewStepKind.WhatChanged:
                return [Next("DailyReview_Next")];
            // Skip is always there, and goes on as Next does: nothing here is judged.
            case DailyReviewStepKind.Say:
                return state.HasRecording || state.IsRecording
                    ? DailyReviewPair(Secondary("DailyReview_Skip", NativeDailyReviewAccess.Next + ".skip", (presenter, token) => presenter.NextAsync(token)),
                        Next("DailyReview_Next", !state.IsRecording))
                    : [Secondary("DailyReview_Skip", NativeDailyReviewAccess.Next, (presenter, token) => presenter.NextAsync(token))];
        }
        if (state.IsAnswered)
        {
            // Retyping the right answer: Check takes it, and Continue follows.
            var forward = state.Answer.MustRetype ? CheckTyped() : Next("DailyReview_Continue", state.CanGoOn);
            return state.CanOverride
                ? DailyReviewPair(Secondary("VocabQuiz_IWasCorrect", NativeDailyReviewAccess.Override,
                    (presenter, token) => presenter.OverrideAsync(token)), forward)
                : [forward];
        }
        var dontKnow = Secondary("DailyReview_DontKnow", NativeDailyReviewAccess.DontKnow, (presenter, token) => presenter.DontKnowAsync(token));
        if (step.Kind == DailyReviewStepKind.SpotForms)
            return DailyReviewPair(dontKnow, Action(DailyReviewWords["DailyReview_Check"], NativeDailyReviewAccess.Check,
                () => DailyReviewCommand((presenter, token) => presenter.CheckAsync(token)), !state.Answer.Chosen.IsEmpty));
        ComposableNode Different() => Action(DailyReviewWords["DailyReview_DifferentWord"], NativeDailyReviewAccess.Different,
            () => Publish(() => _dailyReviewSwapping = true), !state.IsGrading, primary: false);
        if (!state.Types)
            return state.CanSwap ? DailyReviewPair(Different(), dontKnow) : [dontKnow];
        var typed = DailyReviewPair(dontKnow, state.IsGrading
            ? Action(DailyReviewWords["DailyReview_Grading"], NativeDailyReviewAccess.Check, () => { }, false) : CheckTyped());
        // With too few words to choose from, the new word's first question is a typed one.
        return state.CanSwap ? [.. typed, Different()] : typed;
    }

    // Two buttons side by side, or one above the other when the text is too large for that.
    private List<ComposableNode> DailyReviewPair(ComposableNode first, ComposableNode second) =>
        WindowFontScale > NativeAdaptiveLayout.DailyReviewSideBySideMaxTextScale ? [first, second]
        :
        [
            new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().TestTag(NativeDailyReviewAccess.Action + ".pair"),
                new Box { Modifier.Weight(1f), first },
                new Box { Modifier.Weight(1f), second },
            },
        ];
}
