using System.Collections.Immutable;
using System.Globalization;
using Android.Util;
using AndroidX.Compose;
using AndroidX.Compose.Runtime;
using SentenceStudio.Native;
using ComposeButton = AndroidX.Compose.Button;
using ComposeScrollState = AndroidX.Compose.ScrollState;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The screen the activities share (iOS ActivityScreen): where the parts of a step go, the screens that
/// start or finish something, and text that is sized to its room. What the parts say is the activity's.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    /// <summary>What is asked takes this share of two panes; a screen between the steps, and a fold, has halves.</summary>
    private const float ActivitySubjectShare = 0.39f;
    private const int ActivityLabelSize = 17;

    /// <summary>The share of its pane that the progress and the title of a steady question have.</summary>
    private const float SteadyTitleShare = 0.3f;

    /// <summary>A page with less of the window's height than this is over the keyboard.</summary>
    private const double KeyboardLeaves = 0.8;

    /// <summary>Under this height one column gives the room around its groups to them, too.</summary>
    private const float TightPane = 280;

    /// <summary>The room a pane's content has, in dp: its width inside the edges, and its height above the buttons and the keyboard.</summary>
    private sealed record ActivityRoom(double Width, double Height);

    /// <summary>The automation IDs one activity gives the parts of its screen.</summary>
    private sealed record ActivityScreenIds(string Screen, string Subject, string Action);

    /// <summary>What stands at the top of a pane, in its middle and at its bottom.</summary>
    private sealed record ActivityGroups(List<ComposableNode> Top, List<ComposableNode> Middle, List<ComposableNode> Bottom);

    /// <summary>
    /// A screen: its groups are made for the room they get. Without <see cref="Action"/> the subject holds
    /// everything, in one column. <see cref="Chapter"/>: the subject is on the theme's own colour.
    /// <see cref="Flat"/>: every dp of the height is needed, in one column only where there is little of it. <see cref="Halves"/>: both sides are as wide, as
    /// for a picture. <see cref="Whole"/>: one thing has all the width there is. <see cref="Main"/>: the one
    /// button that stays under a line that is typed at a large text size, where two would leave it no room.
    /// <see cref="Steady"/>: a question with choices, in which nothing moves when it is answered: beside the
    /// answer, what is asked begins at one height however long the title over it is.
    /// </summary>
    private sealed record ActivityPage(Func<ActivityRoom, ActivityGroups> Subject,
        Func<ActivityRoom, ActivityGroups>? Action, List<ComposableNode> Buttons, bool Chapter = false,
        bool Flat = false, bool Halves = false, bool Whole = false, List<ComposableNode>? Main = null, bool Steady = false);

    /// <summary>
    /// The screen of an activity under its app bar. Every step is two groups, what to look at (the subject)
    /// and what to do about it (the action, with its buttons at the bottom); only where they go changes with
    /// the window (<see cref="NativeAdaptiveLayout.ActivityLayout"/>).
    /// </summary>
    /// <param name="content">The page, for two groups beside each other or for one column.</param>
    /// <param name="types">A field is on screen and takes text.</param>
    /// <param name="scrollKey">Another key starts at the top of its own scroll, as each step and its answer do.</param>
    private ComposableNode RenderActivityScreen(ActivityScreenIds ids, ComposableNode header, Func<bool, ActivityPage> content, bool types,
        string scrollKey, AndroidVisualPalette palette)
    {
        var window = WindowPosture;
        var layout = NativeAdaptiveLayout.ActivityLayout(window, WindowFontScale);
        var split = layout == NativeActivityLayout.Halves ? ContentFoldSplit() : null;
        // A step typed on a tabletop is one column in the half that stands up.
        var two = (layout == NativeActivityLayout.SideBySide || split is not null)
            && !NativeAdaptiveLayout.ActivityTypesAboveHinge(window, types);
        var page = content(two);

        return new Composed(composer =>
        {
            var subjectScroll = composer.Remember(() => new ComposeScrollState(), scrollKey);
            var actionScroll = composer.Remember(() => new ComposeScrollState(), scrollKey);

            ComposableNode OneColumn(Modifier place, List<ComposableNode> buttons) => page.Chapter
                ? ActivityChapterColumn(ids, page, place, subjectScroll, palette)
                : ActivityPane(ids.Subject, page.Subject, buttons, place, subjectScroll,
                    page.Whole ? null : (int)NativeAdaptiveLayout.ActivityColumnWidth, tightens: page.Flat);
            ComposableNode Subject(Modifier place) => ActivityPane(ids.Subject, page.Subject, [],
                page.Chapter ? place.Background(palette.Primary) : place, subjectScroll, vertical: page.Flat ? 2 : 8,
                held: page.Steady);
            ComposableNode ActionSide(Modifier place) =>
                ActivityPane(ids.Action, page.Action!, page.Buttons, place, actionScroll,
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
                    alone ? OneColumn(Modifier.FillMaxWidth().Weight(1f), page.Buttons) : Subject(Modifier.FillMaxWidth().Weight(1f)),
                };
                var gap = (int)Math.Round(fold.GapDp);
                if (book)
                    return new Row
                    {
                        Modifier.FillMaxSize().TestTag(ids.Screen),
                        first,
                        gap >= 1 ? new Spacer(Modifier.Width(gap).FillMaxHeight()) : new VerticalDivider { Color = palette.Border },
                        alone ? new Spacer(Modifier.Weight(1f)) : ActionSide(Modifier.Weight(1f).FillMaxHeight()),
                    };
                return new Column
                {
                    Modifier.FillMaxSize().TestTag(ids.Screen),
                    first,
                    gap >= 1 ? new Spacer(Modifier.Height(gap).FillMaxWidth()) : new HorizontalDivider { Color = palette.Border },
                    alone ? new Spacer(Modifier.Weight(1f)) : ActionSide(Modifier.Weight(1f).FillMaxWidth()),
                };
            }
            var share = page.Chapter || page.Halves ? 0.5f : ActivitySubjectShare;
            var wide = Modifier.FillMaxWidth().Weight(1f).TestTag(ids.Screen + ".columns");
            ComposableNode Body(float height) => two && page.Action is not null
                ? new Row
                {
                    // The colour of a chapter goes to the edge of a wide window.
                    page.Chapter ? wide : Modifier.WidthIn(max: (int)NativeAdaptiveLayout.ActivityMaxWidth).FillMaxWidth()
                        .Weight(1f).TestTag(ids.Screen + ".columns"),
                    Subject(Modifier.Weight(share).FillMaxHeight()),
                    ActionSide(Modifier.Weight(1f - share).FillMaxHeight()),
                }
                : OneColumn(Modifier.FillMaxWidth().Weight(1f),
                    page.Main is { } main && ActivityStacks && height < WindowHeightDp * KeyboardLeaves ? main : page.Buttons);
            // Over the keyboard of a phone on its side the bar gives its room to the field; the box in
            // its place keeps the field the same one, so it does not lose the keyboard.
            return new BoxWithConstraints(room => new Column(Arrangement.Top, Alignment.Horizontal.CenterHorizontally)
            {
                Modifier.FillMaxSize(),
                new Box
                {
                    Modifier.FillMaxWidth(),
                    NativeAdaptiveLayout.ActivityHidesBar(room.MaxHeight.Value, types) ? new Box() : header,
                },
                Body(room.MaxHeight.Value),
            })
            {
                Modifier = Modifier.FillMaxSize().TestTag(ids.Screen),
            };
        });
    }

    /// <summary>
    /// A pane with something at its top, in its middle and at its bottom, and its buttons under it, over
    /// the keyboard when that is up. With more than fits, as at a large text size, it scrolls. The groups
    /// are always there, so the field stays the same element whatever is around it.
    /// </summary>
    private static ComposableNode ActivityPane(string key, Func<ActivityRoom, ActivityGroups> content,
        List<ComposableNode> buttons, Modifier place, ComposeScrollState scroll, int? maxWidth = null, int vertical = 8, bool tightens = false, bool held = false)
    {
        var pane = new Column(Arrangement.Top, Alignment.Horizontal.CenterHorizontally)
        {
            place,
            new BoxWithConstraints(room =>
            {
                var inset = tightens && room.MaxHeight.Value < TightPane ? 2 : vertical;
                var groups = content(ActivityRoomOf(room, maxWidth));
                return new Column(Arrangement.Top, Alignment.Horizontal.CenterHorizontally)
                {
                    Modifier.FillMaxSize().VerticalScroll(scroll),
                    new Column(Arrangement.SpaceBetween)
                    {
                        ActivityWidth(maxWidth).HeightIn(min: room.MaxHeight)
                            .Padding(horizontal: AndroidVisualTheme.PagePadding, vertical: inset).TestTag(key),
                        held ? new Column
                        {
                            Modifier.FillMaxWidth(),
                            new Box { Modifier.FillMaxWidth().HeightIn(min: room.MaxHeight.Value * SteadyTitleShare), ActivityGroup(groups.Top) },
                            ActivityGroup(groups.Middle, inset),
                        } : ActivityGroup(groups.Top),
                        held ? new Box() : ActivityGroup(groups.Middle, inset),
                        ActivityGroup(groups.Bottom),
                    },
                };
            })
            {
                Modifier = Modifier.FillMaxWidth().Weight(1f),
            },
        };
        if (buttons.Count > 0)
            pane.Add(ActivityButtonBar(key, buttons, maxWidth));
        return pane;
    }

    private static Modifier ActivityWidth(int? maxWidth) =>
        maxWidth is { } max ? Modifier.WidthIn(max: max).FillMaxWidth() : Modifier.FillMaxWidth();

    private static ActivityRoom ActivityRoomOf(BoxConstraints room, int? maxWidth) =>
        new(Math.Min(room.MaxWidth.Value, maxWidth ?? float.MaxValue) - 2 * AndroidVisualTheme.PagePadding, room.MaxHeight.Value);

    private static Column ActivityGroup(List<ComposableNode> items, int vertical = 0)
    {
        var group = new Column(Arrangement.SpacedBy(12)) { Modifier.FillMaxWidth().Padding(vertical: vertical) };
        foreach (var item in items)
            group.Add(item);
        return group;
    }

    private static Column ActivityButtonBar(string key, List<ComposableNode> buttons, int? maxWidth)
    {
        var bar = new Column(Arrangement.SpacedBy(8))
        {
            ActivityWidth(maxWidth).Padding(horizontal: AndroidVisualTheme.PagePadding, vertical: 8).TestTag(key + ".buttons"),
        };
        foreach (var button in buttons)
            bar.Add(button);
        return bar;
    }

    /// <summary>Two buttons side by side, or one above the other when the text is too large for that.</summary>
    /// <param name="name">Tells two pairs on one screen apart.</param>
    private List<ComposableNode> ActivityPair(ActivityScreenIds ids, ComposableNode first, ComposableNode second, string name = ".pair") =>
        WindowFontScale > NativeAdaptiveLayout.ActivitySideBySideMaxTextScale ? [first, second]
        :
        [
            new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().TestTag(ids.Action + name),
                new Box { Modifier.Weight(1f), first },
                new Box { Modifier.Weight(1f), second },
            },
        ];

    /// <summary>Buttons that follow what is typed: only they are drawn again for a letter.</summary>
    private static List<ComposableNode> FollowingButtons(Func<List<ComposableNode>> buttons) =>
    [
        new Composed(_ =>
        {
            var stack = new Column(Arrangement.SpacedBy(8)) { Modifier.FillMaxWidth() };
            foreach (var button in buttons())
                stack.Add(button);
            return stack;
        }),
    ];

    /// <summary>
    /// The place of a button that is not there yet, so nothing moves when it comes. Neither seen nor said.
    /// </summary>
    private static ComposableNode KeptPlace(ComposableNode button) => new Box { Modifier.Alpha(0f).ClearAndSetSemantics(string.Empty), button };

    /// <summary>The button of something that is being done: it cannot be tapped again, and shows that it goes on.</summary>
    private static ComposableNode BusyAction(string id, string title)
    {
        var button = new ComposeButton(() => { }, enabled: false)
        {
            Modifier = Modifier.FillMaxWidth().HeightIn(min: AndroidVisualTheme.ControlHeight).TestTag(id)
                .Semantics(semantics => semantics.ContentDescription(title)),
            Shape = Shape.RoundedCorners(AndroidVisualTheme.ControlRadius),
        };
        button.Add(new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
        {
            new CircularProgressIndicator { Modifier = Modifier.Size(18) },
            new Text(title),
        });
        return Filled(button);
    }

    /// <summary>Something that can be done but is not the point of the screen: text alone.</summary>
    private ComposableNode QuietAction(string id, string title, Action command, bool enabled, AndroidVisualPalette palette)
    {
        var button = new TextButton(command, enabled: enabled)
        {
            Modifier = Modifier.HeightIn(min: AndroidVisualTheme.ControlHeight).TestTag(id).Semantics(semantics => semantics.ContentDescription(title)),
            ContentPadding = new PaddingValues(4, 4),
        };
        button.Add(ActivitySized(id + ".title", title, ActivityLabelSize, enabled ? palette.PrimaryText : palette.SecondaryText, FontWeight.SemiBold));
        return button;
    }

    /// <summary>Something is being fetched, and there is nothing else to look at: in the middle of the screen.</summary>
    private ActivityPage ActivityLoading(string id, string said, AndroidVisualPalette palette)
    {
        var text = ActivitySmall(id + ".text", said, palette);
        text.Align = TextAlign.Center;
        return new(_ => new([],
        [
            new Column(Arrangement.SpacedBy(12), Alignment.Horizontal.CenterHorizontally)
            {
                Modifier.FillMaxWidth().TestTag(id).ClearAndSetSemantics(said),
                new CircularProgressIndicator { Modifier = Modifier.Size(32) },
                text,
            },
        ], []), null, []);
    }

    /// <summary>Over a list: a band with its name, so it is not read as one of the words or meanings under it.</summary>
    private ComposableNode ActivityGroupTitle(string id, string title, AndroidVisualPalette palette)
    {
        var text = ActivitySized(id, title, ActivityLabelSize, palette.Text, FontWeight.Bold);
        text.Modifier = Modifier.TestTag(id).Semantics(semantics => semantics.Heading());
        return new Box
        {
            Modifier.FillMaxWidth().Padding(start: 0, top: 4, end: 0, bottom: 2).Background(palette.Elevated, Shape.RoundedCorners(6)).Padding(horizontal: 12, vertical: 6),
            text,
        };
    }

    /// <summary>Nothing to practice, or no owner: only going back is left.</summary>
    /// <param name="id">The empty or the error text, by <paramref name="empty"/>.</param>
    private ActivityPage ActivityStopped(string id, bool empty, string said, List<ComposableNode> notices, List<ComposableNode> buttons, AndroidVisualPalette palette) =>
        ActivityPlain([.. notices, empty ? ActivityTitle(id, said, 22, palette.Text) : MessageBlock(said, NativeMessageKind.Error, palette, id, compact: true)], buttons);

    /// <summary>Errors and warnings, over whatever is on screen: "{id}.{index}". Success and info are the shell's toast.</summary>
    private static List<ComposableNode> ActivityNotices(string id, ImmutableArray<NativeMessage> notices, AndroidVisualPalette palette, bool all = false) =>
        MessageBanners(notices, palette, index => $"{id}.{index}", all: all) is { } banners ? [banners] : [];

    /// <summary>
    /// Runs a command of an activity outside the shell's busy gate: grading takes seconds and must not
    /// disable Back. The presenter serializes its commands.
    /// </summary>
    private async Task RunActivityAsync(Func<CancellationToken, Task> command, Action show)
    {
        try
        {
            await command(_lifetime.Token);
            Publish(show);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            ShowFailure(ex);
        }
    }

    // ---- Chapters: the screens that start or finish something ---------------------------------

    /// <summary>
    /// In one column the coloured part takes the upper half and grows with what it says; the rest is
    /// under it. Both scroll together.
    /// </summary>
    private static ComposableNode ActivityChapterColumn(ActivityScreenIds ids, ActivityPage page, Modifier place, ComposeScrollState scroll, AndroidVisualPalette palette)
    {
        const int widest = (int)NativeAdaptiveLayout.ActivityColumnWidth;
        ComposableNode Part(string key, ActivityGroups groups, double height, int top, int bottom, Color fill) =>
            new Column(Arrangement.Top, Alignment.Horizontal.CenterHorizontally)
            {
                Modifier.FillMaxWidth().Background(fill),
                new Column(Arrangement.SpaceBetween)
                {
                    ActivityWidth(widest).HeightIn(min: (float)height)
                        .Padding(start: AndroidVisualTheme.PagePadding, top: top, end: AndroidVisualTheme.PagePadding, bottom: bottom).TestTag(key),
                    ActivityGroup(groups.Top),
                    ActivityGroup(groups.Middle, 12),
                    ActivityGroup(groups.Bottom),
                },
            };
        var pane = new Column(Arrangement.Top, Alignment.Horizontal.CenterHorizontally)
        {
            place,
            new BoxWithConstraints(room =>
            {
                var inside = ActivityRoomOf(room, widest);
                return new Column
                {
                    Modifier.FillMaxSize().VerticalScroll(scroll),
                    Part(ids.Subject, page.Subject(inside), inside.Height * 0.55, 12, 20, palette.Primary),
                    Part(ids.Action, page.Action!(inside), inside.Height * 0.45, 8, 12, palette.Background),
                };
            })
            {
                Modifier = Modifier.FillMaxWidth().Weight(1f),
            },
        };
        if (page.Buttons.Count > 0)
            pane.Add(ActivityButtonBar(ids.Subject, page.Buttons, widest));
        return pane;
    }

    /// <summary>The one thing to do on the coloured pane: a button in the page's colours, so it stands out from it in every theme.</summary>
    private ComposableNode ActivityChapterButton(string key, string title, Action action, AndroidVisualPalette palette) => new Composed(composer =>
        {
            var button = new ComposeButton(action, enabled: true)
            {
                Modifier = Modifier.FillMaxWidth().HeightIn(min: 54).TestTag(key).Semantics(semantics => semantics.ContentDescription(title)),
                Shape = Shape.RoundedCorners(AndroidVisualTheme.ControlRadius),
                Colors = composer.ButtonColors(containerColor: palette.Background, contentColor: palette.Text,
                    disabledContainerColor: palette.Background, disabledContentColor: palette.Text),
            };
            var label = ActivitySized(key + ".title", title, 18, palette.Text, FontWeight.SemiBold);
            label.Align = TextAlign.Center;
            button.Add(label);
            return button;
        });

    /// <summary>The message: large, and smaller for a longer one, so it does not push the button out.</summary>
    private ComposableNode ActivityMessage(string key, string value, bool two, AndroidVisualPalette palette)
    {
        var text = ActivitySized(key, WholeWords(value), two ? value.Length > 34 ? 42 : 52 : value.Length > 34 ? 30 : 36, palette.OnPrimary, palette.HeadingFont is null ? FontWeight.Bold : FontWeight.ExtraBold);
        text.FontFamily = palette.HeadingFont;
        text.Modifier = Modifier.TestTag(key).ClearAndSetSemantics(semantics => semantics.Heading().ContentDescription(value));
        return text;
    }

    /// <summary>Android breaks a line inside a Korean word; joined, its words stay whole. The text then needs a spoken name of its own.</summary>
    private static string WholeWords(string value) => string.Concat(StringInfo.ParseCombiningCharacters(value).Select(at =>
        (at > 0 && !char.IsWhiteSpace(value[at]) && !char.IsWhiteSpace(value[at - 1]) ? "\u2060" : string.Empty) + StringInfo.GetNextTextElement(value, at)));

    /// <summary>Text in the language that is learned, with its words whole.</summary>
    private Text ActivityWords(string key, string value, double sp, Color color, FontWeight? weight = null)
    {
        var text = ActivitySized(key, WholeWords(value), sp, color, weight);
        text.Modifier = Modifier.TestTag(key).ClearAndSetSemantics(value);
        return text;
    }

    private Text ActivityUnder(string key, string value, bool two, AndroidVisualPalette palette) =>
        ActivitySized(key, value, two ? 20 : 18, palette.OnPrimary);

    // ---- Text ---------------------------------------------------------------------------------

    /// <summary>
    /// A size in sp as the dp it is drawn at. Android makes large text grow less than small text, so a
    /// size that is computed to fit goes through here and <see cref="ActivityFixed"/>.
    /// </summary>
    private double ActivityDp(double sp) => activity.Resources?.DisplayMetrics is { } metrics
        ? TypedValue.ApplyDimension(ComplexUnitType.Sp, (float)sp, metrics) / WindowDensity : sp;

    private Sp ActivitySp(double dp) => new(ActivitySpOf(dp));

    private float ActivitySpOf(double dp) => activity.Resources?.DisplayMetrics is { } metrics
        ? TypedValue.DeriveDimension(ComplexUnitType.Sp, (float)dp * WindowDensity, metrics) : (float)dp;

    /// <summary>
    /// Text of its own size, which grows with the learner's text size. The theme's line height is
    /// shorter than a large size, so wrapped lines would overlap without one of its own.
    /// </summary>
    private Text ActivitySized(string tag, string value, double sp, Color color, FontWeight? weight = null) =>
        ActivityFixed(tag, value, ActivityDp(sp), color, weight);

    /// <summary>
    /// Text drawn at exactly this many dp: its room was measured with the learner's text size in it. The
    /// theme spaces letters out for small text, which would pull a large word apart.
    /// </summary>
    private Text ActivityFixed(string tag, string value, double dp, Color color, FontWeight? weight = null) => new(value)
    {
        Modifier = Modifier.TestTag(tag),
        Color = color,
        FontSize = ActivitySp(dp),
        LineHeight = ActivitySp(dp * 1.25),
        LetterSpacing = new Sp(0),
        FontWeight = weight ?? FontWeight.Normal,
    };

    private Text ActivitySmall(string tag, string value, AndroidVisualPalette palette) =>
        ActivitySized(tag, value, ActivityLabelSize, palette.SecondaryText);

    /// <summary>From this text size a word and what is said of it go over each other, not beside.</summary>
    private bool ActivityStacks => WindowFontScale > 1.3f;

    private ComposableNode ActivityBeside(Modifier place, int spacing, params ComposableNode[] parts)
    {
        ComposableContainer said = ActivityStacks ? new Column(Arrangement.SpacedBy(4)) { place }
            : new Row(Arrangement.SpacedBy(spacing), Alignment.Vertical.CenterVertically) { place };
        foreach (var part in parts)
            said.Add(part);
        return said;
    }
}
