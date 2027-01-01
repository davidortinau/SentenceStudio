using AndroidX.Compose;
using AndroidX.Compose.Runtime;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Native;
using SentenceStudio.Services.Starting;
using ComposeButton = AndroidX.Compose.Button;
using ComposeScrollState = AndroidX.Compose.ScrollState;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The start's pages in Compose. What a page says and asks is the shared presenter's; here is where it goes: what it is about in one
/// pane and what is done about it in the other where the window has room for two, else one under the other.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private const string StartKey = "native.start";

    /// <summary>The space between a pane's edge and what is in it.</summary>
    private const int StartPadding = 24;

    /// <summary>With less height the buttons under the words scroll with them, or there is no room left for the words.</summary>
    private const int StartButtonsStayHeight = 560;

    private readonly AndroidStartPicture _startPicture = new();
    private ComposeScrollState _startScroll = null!;

    /// <summary>The first screen on a phone: its colour goes up behind the clock.</summary>
    private bool IsStartColourOnTop => IsStartShown && !_launching && ShownStart.Step is StartStep.Open or StartStep.Loading
        && StartLayout(ShownStart.Step) == NativeActivityLayout.Column;

    // On a tabletop a form is whole in the half that stands up, as the keyboard covers the other.
    private NativeActivityLayout StartLayout(StartStep step)
    {
        var window = WindowPosture;
        return NativeAdaptiveLayout.ActivityTypesAboveHinge(window, step == StartStep.Account) ? NativeActivityLayout.Column
            : NativeAdaptiveLayout.ActivityLayout(window, WindowFontScale);
    }

    private ComposableNode RenderStart(IComposer composer, AndroidVisualPalette palette)
    {
        var state = ShownStart;
        _startScroll = composer.Remember(() => new ComposeScrollState(), $"{state.Step}.{ShownAccountEntry}");
        var page = new Column { Modifier.FillMaxWidth().Weight(1f).TestTag($"{StartKey}.{state.Step.ToString().ToLowerInvariant()}") };
        page.Add(new BoxWithConstraints(room => StartPage(state, room.MaxWidth.Value, room.MaxHeight.Value, palette)) { Modifier = Modifier.FillMaxSize() });
        return page;
    }

    private ComposableNode StartPage(StartState state, double width, double height, AndroidVisualPalette palette)
    {
        var layout = StartLayout(state.Step);
        var said = StartText.Screen(state, Localize);
        if (state.Step is StartStep.Open or StartStep.Loading)
            return StartOpen(state, said, layout, width, height, palette);
        var about = new List<ComposableNode>
        {
            StartTitle(said.Title, palette),
        };
        if (said.Body is { } body)
            about.Add(StartWords(body, 19, palette.SecondaryText, null, FontWeight.Normal, StartKey + ".body"));
        var mountain = state is { Words: not null, Step: StartStep.Words or StartStep.Account or StartStep.Question }
            && (state.Tapped.Count > 0 || state.Step == StartStep.Words) ? state.Words : null;
        var asks = StartAsks(state, said, palette);
        var buttons = StartButtons(state, said, palette);
        if (layout == NativeActivityLayout.Column)
            return StartColumn(state, about, mountain, asks, buttons, width, height, palette);
        return StartPanes(layout, width,
            new BoxWithConstraints(room =>
            {
                var pane = new Column(Arrangement.SpacedBy(12)) { Modifier.FillMaxSize().Padding(StartPadding) };
                foreach (var part in about)
                    pane.Add(part);
                pane.Add(new Box { Modifier.Weight(1f) });
                // The keyboard, a low window or long text leaves it no room.
                var wide = Math.Min(Math.Min(room.MaxWidth.Value - 2 * StartPadding, 420),
                    (room.MaxHeight.Value - 280 * Math.Max(1, WindowFontScale)) * AndroidStartMountain.Width / AndroidStartMountain.Height);
                if (mountain is not null && wide >= 120)
                    pane.Add(new Box { Modifier.FillMaxWidth(), StartMountainAt(mountain, state, wide, palette, Modifier.Align(Alignment.Center)) });
                if (mountain is not null)
                    pane.Add(StartCount(state, palette));
                return pane;
            }) { Modifier = Modifier.FillMaxSize() },
            StartAsksPane(StartBack(state, palette), asks, buttons,
                state.Step is StartStep.Checking or StartStep.Saving or StartStep.Done, state.Step == StartStep.Words && !StartButtonsStay(height)));
    }

    // ---- Where it goes ------------------------------------------------------------------------

    private ComposableNode StartPanes(NativeActivityLayout layout, double width, ComposableNode about, ComposableNode asks)
    {
        if (layout == NativeActivityLayout.Halves && ContentFoldSplit() is { } split)
        {
            var (first, gap) = ((int)Math.Round(split.FirstDp), (int)Math.Round(split.GapDp));
            return split.Axis == NativeHingeOrientation.Vertical
                ? new Row
                {
                    Modifier.FillMaxSize().TestTag(StartKey + ".panes"),
                    new Box { Modifier.Width(first).FillMaxHeight(), about },
                    new Spacer(Modifier.Width(gap)),
                    new Box { Modifier.Weight(1f).FillMaxHeight(), asks },
                }
                : new Column
                {
                    Modifier.FillMaxSize().TestTag(StartKey + ".panes"),
                    new Box { Modifier.FillMaxWidth().Height(first), about },
                    new Spacer(Modifier.Height(gap)),
                    new Box { Modifier.FillMaxWidth().Weight(1f), asks },
                };
        }
        return new Row
        {
            Modifier.FillMaxSize().TestTag(StartKey + ".panes"),
            new Box { Modifier.Width((int)Math.Round(width * 0.46)).FillMaxHeight(), about },
            new Box { Modifier.Weight(1f).FillMaxHeight(), asks },
        };
    }

    private ComposableNode StartColumn(StartState state, List<ComposableNode> about, StartWordList? mountain, List<ComposableNode> asks,
        List<ComposableNode> buttons, double width, double height, AndroidVisualPalette palette)
    {
        var scrolled = new List<ComposableNode?> { StartBack(state, palette) };
        scrolled.AddRange(about);
        var waits = state.Step is StartStep.Checking or StartStep.Saving or StartStep.Done;
        // Under the words it stays in sight while they scroll.
        var stays = state.Step != StartStep.Words || StartButtonsStay(height);
        var foot = new List<ComposableNode?>();
        if (mountain is not null)
            (state.Step == StartStep.Words ? foot : scrolled).Add(new Row(Arrangement.SpacedBy(16), Alignment.Vertical.Bottom)
            {
                Modifier.FillMaxWidth().Padding(top: 8),
                StartMountainAt(mountain, state, state.Step == StartStep.Words ? 160 : Math.Min(200, width * 0.5), palette, Modifier.Companion),
                new Box { Modifier.Weight(1f), StartCount(state, palette) },
            });
        scrolled.AddRange(asks);
        foot.AddRange(buttons);
        if (!stays)
            scrolled.AddRange(foot);
        var page = new Column
        {
            Modifier.FillMaxSize(),
            StartScrolled(Modifier.FillMaxWidth().Weight(1f), scrolled, waits, StartPadding),
        };
        if (stays && foot.Count > 0)
            page.Add(new Box { Modifier.FillMaxWidth().Padding(start: StartPadding, top: 8, end: StartPadding, bottom: 16), StartGroup(foot) });
        return WindowPosture.IsTabletop && ContentFoldSplit() is { Axis: NativeHingeOrientation.Horizontal } split
            ? new Column { Modifier.FillMaxSize(), new Box { Modifier.FillMaxWidth().HeightIn(max: (int)split.FirstDp), page } } : page;
    }

    private bool StartButtonsStay(double height) => height >= StartButtonsStayHeight * Math.Max(1, WindowFontScale);

    private ComposableNode StartAsksPane(ComposableNode? back, List<ComposableNode> asks, List<ComposableNode> buttons, bool waits, bool scrollsAll) =>
        new Column(Arrangement.SpacedBy(8))
        {
            Modifier.FillMaxSize().Padding(StartPadding),
            back,
            StartScrolled(Modifier.FillMaxWidth().Weight(1f), scrollsAll ? [.. asks, StartGroup(buttons)] : asks, waits),
            scrollsAll ? null : StartGroup(buttons),
        };

    private ComposableNode StartScrolled(Modifier place, IEnumerable<ComposableNode?> parts, bool waits, int padding = 0)
    {
        var column = new Column(Arrangement.SpacedBy(12))
        {
            padding > 0 ? place.VerticalScroll(_startScroll).Padding(horizontal: padding, vertical: 16) : place.VerticalScroll(_startScroll),
        };
        foreach (var part in parts)
            column.Add(part);
        if (waits && ShownStart.Problem == StartProblem.None)
            column.Add(new Box
            {
                Modifier.FillMaxWidth().Padding(vertical: 48),
                new CircularProgressIndicator
                {
                    Modifier = Modifier.Size(40).Align(Alignment.Center).TestTag(StartKey + ".progress")
                        .Semantics(semantics => semantics.ContentDescription(Localize("Common_Loading"))),
                },
            });
        return column;
    }

    private static ComposableNode StartGroup(IEnumerable<ComposableNode?> parts)
    {
        var column = new Column(Arrangement.SpacedBy(8)) { Modifier.FillMaxWidth() };
        foreach (var part in parts)
            column.Add(part);
        return column;
    }

    // ---- The first screen ---------------------------------------------------------------------

    private ComposableNode StartOpen(StartState state, StartScreenText said, NativeActivityLayout layout, double width, double height,
        AndroidVisualPalette palette)
    {
        var welcome = StartText.Welcome(Localize);
        var isColumn = layout == NativeActivityLayout.Column;
        var texts = new Column(Arrangement.SpacedBy(12))
        {
            (isColumn ? StudyMeasured(Modifier.FillMaxWidth(), StartKey + ".texts").StatusBarsPadding() : StudyMeasured(Modifier.FillMaxWidth(), StartKey + ".texts")).Padding(start: StartPadding, top: isColumn ? 12 : StartPadding, end: StartPadding, bottom: 12),
            StartWords("SentenceStudio", 22, palette.OnPrimary, null, FontWeight.Bold),
            StartWords(welcome.Headline, isColumn ? Math.Clamp(width * 0.11, 34, 52) : Math.Clamp(WindowWidthDp * 0.052, 34, 72), palette.OnPrimary,
                palette.HeadingFont, FontWeight.ExtraBold, StartKey + ".headline", heading: true),
            StartWords(welcome.Tagline, 19, palette.OnPrimary, null, FontWeight.Normal),
        };
        var asks = new List<ComposableNode>();
        var buttons = StartButtons(state, said, palette);
        if (state.Step == StartStep.Open)
        {
            asks.Add(StartWords(said.Title, 24, palette.Text, palette.HeadingFont, FontWeight.ExtraBold, StartKey + ".title", heading: true));
            var names = StartText.Languages(Localize);
            if (state.AsksLearning)
                asks.Add(StartChoice("learning", names.Learning, state.Learning,
                    LearnerProfileOptions.TargetLanguages.Where(language => state.AsksExplainIn || language != state.ExplainIn),
                    language => ChooseOnStart((start, token) => start.ChooseLearningAsync(language, token)), palette));
            if (state.AsksExplainIn)
                asks.Add(StartChoice("explain-in", names.ExplainIn, state.ExplainIn,
                    LearnerProfileOptions.Languages.Where(language => state.AsksLearning || language != state.Learning),
                    language => ChooseOnStart((start, token) => start.ChooseExplainInAsync(language, token)), palette));
        }
        if (!isColumn)
            return StartPanes(layout, width, StartWelcomePane(texts, palette),
                StartAsksPane(null, asks, buttons, waits: false, !StartButtonsStay(height)));
        // The picture has what the texts and the questions leave of the screen, and the page scrolls when that is too little.
        return new Composed(composer =>
        {
            _ = _studyMeasured.Value;
            var (above, under) = (StudyHeightOf(StartKey + ".texts"), StudyHeightOf(StartKey + ".asks"));
            var high = above <= 0 || under <= 0 ? 150 : Math.Max(110, height - above - under);
            var picture = Math.Min(high, width * 0.52);
            var page = new Column { Modifier.FillMaxSize().VerticalScroll(_startScroll) };
            page.Add(new Column
            {
                Modifier.FillMaxWidth().Background(palette.Primary),
                texts,
                StartPictureAt(width, picture, high, palette),
            });
            page.Add(new Column(Arrangement.SpacedBy(8))
            {
                StudyMeasured(Modifier.FillMaxWidth(), StartKey + ".asks").Padding(start: StartPadding, top: 20, end: StartPadding, bottom: 16),
                StartGroup(asks),
                new Spacer(Modifier.Height(8)),
                StartGroup(buttons),
            });
            return page;
        });
    }

    private ComposableNode StartWelcomePane(ComposableNode texts, AndroidVisualPalette palette) => new BoxWithConstraints(room => new Composed(composer =>
    {
        _ = _studyMeasured.Value;
        var above = StudyHeightOf(StartKey + ".texts");
        double width = room.MaxWidth.Value, high = above <= 0 ? 0 : Math.Min(room.MaxHeight.Value - above, width * 0.75);
        return new Column
        {
            Modifier.FillMaxSize().Background(palette.Primary),
            texts,
            new Box { Modifier.Weight(1f) },
            high < 60 ? null : StartPictureAt(width, high, high, palette),
        };
    })) { Modifier = Modifier.FillMaxSize() };

    private ComposableNode StartPictureAt(double width, double picture, double room, AndroidVisualPalette palette)
    {
        _startPicture.Set(Math.Floor(width), Math.Floor(picture), palette, WindowDensity);
        return new Column(Arrangement.Bottom)
        {
            Modifier.FillMaxWidth().Height((int)room),
            new Box { Modifier.FillMaxWidth().Height((int)picture).GraphicsLayer().DrawBehind(scope => _startPicture.Draw(scope)) },
        };
    }

    private ComposableNode StartChoice(string id, string name, string chosen, IEnumerable<string> offered, Action<string> choose,
        AndroidVisualPalette palette)
    {
        var (key, tag) = ("start." + id, $"{StartKey}.{id}");
        var shown = LanguageName(chosen);
        var value = StartWords(shown, 28, palette.Text, palette.HeadingFont, FontWeight.Bold);
        value.Modifier = Modifier.Weight(1f).ClearAndSetSemantics(_ => { });
        var label = StartWords(name, 17, palette.SecondaryText, null, FontWeight.Normal);
        label.Modifier = Modifier.ClearAndSetSemantics(_ => { });
        var menu = PopupMenu(_moreMenu == key, CloseMoreMenu);
        foreach (var language in offered)
        {
            var isChosen = language == chosen;
            menu.Add(new DropdownMenuItem(text: new Text(LanguageName(language)) { FontSize = new Sp(19) }, onClick: () =>
            {
                CloseMoreMenu();
                choose(language);
            })
            {
                Modifier = Modifier.TestTag($"{tag}.{language.ToLowerInvariant()}").Semantics(semantics => semantics.Selected(isChosen)),
                TrailingIcon = isChosen ? new Icon(Icons.Default.Check, null) { Modifier = Modifier.Size(20), Tint = palette.Text } : null,
            });
        }
        return new Column(Arrangement.SpacedBy(4))
        {
            Modifier.FillMaxWidth(),
            new Box
            {
                Modifier.FillMaxWidth(),
                new Column
                {
                    Modifier.FillMaxWidth().TestTag(tag).Clickable(() => ToggleMoreMenu(key)).Semantics(semantics =>
                    {
                        semantics.ContentDescription(name);
                        semantics.StateDescription(shown);
                        semantics.Role(SemanticsRole.DropdownList);
                    }).Padding(vertical: 8),
                    label,
                    new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
                    {
                        Modifier.FillMaxWidth().HeightIn(min: 40),
                        value,
                        new Icon(Icons.Default.KeyboardArrowDown, null) { Modifier = Modifier.Size(28), Tint = palette.Text },
                    },
                },
                menu,
            },
            new HorizontalDivider { Color = palette.Border },
        };
    }

    // ---- What a step asks ---------------------------------------------------------------------

    private List<ComposableNode> StartAsks(StartState state, StartScreenText said, AndroidVisualPalette palette)
    {
        var parts = new List<ComposableNode>();
        switch (state.Step)
        {
            case StartStep.Words when state.Words is { } words:
                foreach (var group in words.Groups)
                    parts.Add(StartWordGroup(group, state, palette));
                break;
            case StartStep.Account:
                parts.AddRange(ShownAccountEntry switch
                {
                    AccountEntry.Register => RegistrationForm(palette),
                    AccountEntry.Recovery => RecoveryForm(palette),
                    _ => SignInForm(palette),
                });
                if (said.Note is { } note)
                    parts.Add(StartWords(note, 17, palette.SecondaryText, null, FontWeight.Normal, StartKey + ".note"));
                break;
        }
        return parts;
    }

    private ComposableNode StartWordGroup(StartWordGroup group, StartState state, AndroidVisualPalette palette)
    {
        var flow = new FlowRow { Modifier.FillMaxWidth() };
        foreach (var word in group.Words)
            flow.Add(StartWordChip(word, state.IsTapped(word.Term), palette));
        return new Column(Arrangement.SpacedBy(10))
        {
            Modifier.FillMaxWidth().Padding(bottom: 8),
            StartWords(Localize(group.TitleKey), 17, palette.SecondaryText, null, FontWeight.Normal, $"{StartKey}.group.{group.Source}", heading: true),
            flow,
        };
    }

    // The ring's room is there before the word is tapped, so no word moves another.
    private ComposableNode StartWordChip(StartWord word, bool isTapped, AndroidVisualPalette palette)
    {
        var source = Color.FromHex(palette.Sources.Of(word.Source));
        var spoken = StartText.Spoken(word, Localize);
        void Toggle() => ChooseOnStart((start, token) => start.ToggleAsync(word.Term, token));
        var place = Modifier.Padding(end: 10, bottom: 10).Clip(26).Border(2, isTapped ? source : palette.Border, 26);
        if (isTapped)
            place = place.Background(palette.Card);
        var name = StartWords(word.Term, 19, palette.Text, null, FontWeight.Bold);
        name.Modifier = Modifier.ClearAndSetSemantics(_ => { });
        return new Row(Arrangement.Center, Alignment.Vertical.CenterVertically)
        {
            place.HeightIn(min: AndroidVisualTheme.ControlHeight).TestTag($"{StartKey}.word.{word.Term}")
                .Toggleable(isTapped, _ => Toggle())
                .Semantics(semantics =>
                {
                    semantics.ContentDescription(spoken);
                    semantics.Role(SemanticsRole.Button);
                })
                .Padding(start: 12, top: 6, end: 30, bottom: 6),
            new Box
            {
                isTapped ? Modifier.Size(14).Border(new Dp(3.5f), source, new Dp(7)) : Modifier.Size(14),
            },
            new Spacer(Modifier.Width(4)),
            name,
        };
    }

    private List<ComposableNode> StartButtons(StartState state, StartScreenText said, AndroidVisualPalette palette)
    {
        var parts = new List<ComposableNode>();
        if (!string.IsNullOrWhiteSpace(Error.Value) && state.Step != StartStep.Account)
            parts.Add(StatusAlert(Error.Value, palette, error: true, automationId: "native.shell.error"));
        if (_accountDeletedNotice && state.Step == StartStep.Open)
            parts.Add(StatusAlert(Localize("Profile_AccountDeleted"), palette, success: true, automationId: "native.auth.account.deleted"));
        (string Tag, Action Do)? main = null, second = null;
        switch (state.Step)
        {
            case StartStep.Open:
                main = ("begin", () => OnStart((start, token) => start.StartAsync(token)));
                second = ("account", ShowAccountFromStart);
                break;
            case StartStep.Words:
                main = ("enough", () => OnStart((start, token) => start.FinishWordsAsync(token)));
                second = ("skip", () => OnStart((start, token) => start.SkipWordsAsync(token)));
                break;
            case StartStep.Question:
                main = ("add", () => OnStart((start, token) => start.AnswerAsync(true, token)));
                second = ("do-not-add", () => OnStart((start, token) => start.AnswerAsync(false, token)));
                break;
            case StartStep.Checking or StartStep.Saving when state.Problem != StartProblem.None:
                main = ("retry", RetryStart);
                second = ("continue", () => OnStart((start, token) => start.ContinueWithoutWordsAsync(token)));
                break;
        }
        if (main is { } first && said.Main is { } label)
        {
            var button = new ComposeButton(onClick: first.Do, enabled: !Busy.Value)
            {
                Modifier = Modifier.FillMaxWidth().HeightIn(min: 56).TestTag($"{StartKey}.{first.Tag}"),
                Shape = Shape.RoundedCorners(28),
            };
            var text = StartWords(label, 17, palette.OnPrimary, null, FontWeight.Bold);
            text.Align = TextAlign.Center;
            button.Add(text);
            parts.Add(Filled(button));
        }
        if (second is { } quiet && said.Second is { } other)
            parts.Add(StartQuiet(other, $"{StartKey}.{quiet.Tag}", quiet.Do, palette.Text));
        if (state.SignedIn && state.Step is not (StartStep.Saving or StartStep.Done or StartStep.Loading) || state.Problem != StartProblem.None)
            parts.Add(StartQuiet(Localize("Nav_Logout"), StartKey + ".sign-out", SignOut, palette.SecondaryText));
        return parts;
    }

    private ComposableNode StartQuiet(string label, string tag, Action action, Color color)
    {
        var button = new TextButton(action, enabled: !Busy.Value)
        {
            Modifier = Modifier.FillMaxWidth().HeightIn(min: AndroidVisualTheme.ControlHeight).TestTag(tag),
        };
        var text = StartWords(label, 17, color, null, FontWeight.SemiBold);
        text.Align = TextAlign.Center;
        button.Add(text);
        return button;
    }

    private ComposableNode? StartBack(StartState state, AndroidVisualPalette palette)
    {
        if (!HandlesStartBack)
            return null;
        var back = new IconButton(() => HandleStartBack(), enabled: !Busy.Value)
        {
            Modifier = Modifier.Size(AndroidVisualTheme.ControlHeight).Clip(24).Background(palette.Card).TestTag(StartKey + ".back")
                .Semantics(semantics => semantics.ContentDescription(Localize("Common_Back"))),
        };
        back.Add(new Icon(Icons.AutoMirrored.Default.ArrowBack, null) { Modifier = Modifier.Size(24), Tint = palette.Text });
        return back;
    }

    // ---- The small mountain -------------------------------------------------------------------

    private ComposableNode StartMountainAt(StartWordList words, StartState state, double width, AndroidVisualPalette palette, Modifier place)
    {
        var mountain = _startMountain;
        mountain.Show(words, state.Tapped, global::Android.Animation.ValueAnimator.AreAnimatorsEnabled());
        var (size, tall) = (new Dp((float)width), new Dp((float)(width * AndroidStartMountain.Height / AndroidStartMountain.Width)));
        return new Composed(composer =>
        {
            var frames = composer.Remember(() => new MutableState<int>(0));
            composer.Effect(mountain.Fall.Falling, async cancellationToken =>
            {
                while (mountain.Fall.Falling.Length > 0)
                {
                    mountain.Fall.Advance(await AndroidFrames.NextAsync(cancellationToken));
                    frames.Value++;
                }
            });
            return new Box
            {
                place.Size(size, tall).TestTag(StartKey + ".mountain").GraphicsLayer().DrawBehind(scope =>
                {
                    _ = frames.Value;
                    mountain.Draw(scope, palette);
                }),
            };
        });
    }

    private Text StartCount(StartState state, AndroidVisualPalette palette) =>
        StartWords(StartText.Count(state.Tapped.Count, Localize), 22, palette.Text, null, FontWeight.Bold, StartKey + ".count");

    private Text StartTitle(string title, AndroidVisualPalette palette) =>
        StartWords(title, Math.Clamp(WindowWidthDp * 0.04, 30, 44), palette.Text, palette.HeadingFont, FontWeight.ExtraBold, StartKey + ".title", heading: true);

    /// <summary>
    /// A text of the start and the introductions: its words stay whole, and a large one grows at most by half, so that a word of it still
    /// has room in very large text.
    /// </summary>
    private Text StartWords(string value, double size, Color color, FontFamily? face, FontWeight weight, string? tag = null, bool heading = false)
    {
        var dp = size > 24 ? Math.Min(ActivityDp(size), size * 1.5) : ActivityDp(size);
        var sp = ActivitySpOf(dp);
        return new(WholeWords(value))
        {
            Modifier = (tag is null ? Modifier.Companion : Modifier.TestTag(tag)).ClearAndSetSemantics(semantics =>
            {
                semantics.ContentDescription(value);
                if (heading)
                    semantics.Heading();
            }),
            Color = color,
            FontSize = new Sp(sp),
            // Compose takes it as a share of the size.
            LineHeight = new Sp(sp * (size > 24 ? 1.1f : 1.35f)),
            LetterSpacing = new Sp(0),
            FontFamily = face,
            FontWeight = weight,
        };
    }
}
