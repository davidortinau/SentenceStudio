using System.Globalization;
using AndroidX.Compose;
using SentenceStudio.Native;
using SentenceStudio.Native.Features.WordMountain;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Your mountain in Compose: beside the Library's list on a wide window; on a phone a card that opens it as
/// a page. The picture keeps its size whatever is chosen under it, so no dot moves under a finger.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private const string MountainKey = "native.library.mountain";

    /// <summary>The room a picked word's card needs at least, in the place of the sources.</summary>
    private const int MountainCardRoom = 204;

    /// <summary>The number of words in one row with what it counts, where large text leaves it no corner.</summary>
    private const int CountInRow = 28;

    private static int MountainSourceColumns(double width, float scale) => Math.Clamp((int)(width / (150 * scale)), 1, 3);

    // ---- The card in the list, on a phone -----------------------------------------------------

    private ComposableNode MountainCardRow(AndroidVisualPalette palette, double width)
    {
        var mountain = MountainBySource;
        var title = MountainWordsText.Title;
        var counts = mountain is null ? null : $"{MountainWordsText.MetCount(mountain.Met)}, {MountainWordsText.Known(mountain.Known)}";
        var name = Body(title, palette);
        name.FontWeight = FontWeight.Bold;
        var texts = new Column(Arrangement.SpacedBy(2)) { Modifier.Weight(1f), name };
        if (counts is not null)
            texts.Add(Body(counts, palette, secondary: true, modifier: Modifier.TestTag("native.library.row.mountain.count")));
        var row = new Row(Arrangement.SpacedBy(16), Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth().TestTag("native.library.row.mountain")
                .Clickable(OpenMountainPage)
                .Semantics(semantics =>
                {
                    semantics.ContentDescription(mountain is null ? title : MountainWordsText.Summary(mountain));
                    semantics.Role(SemanticsRole.Button);
                })
                .Padding(AndroidVisualTheme.CardPadding),
        };
        // In very large text the picture gives its room to the words.
        if (width >= 260 * Math.Max(1, WindowFontScale))
            row.Add(MountainSmallPicture(mountain, palette));
        row.Add(texts);
        row.Add(new Icon(Icons.AutoMirrored.Default.KeyboardArrowRight, null) { Modifier = Modifier.Size(20), Tint = palette.SecondaryText });
        var card = new Surface
        {
            Modifier = Modifier.FillMaxWidth(),
            Shape = Shape.RoundedCorners(AndroidVisualTheme.CardRadius),
            Color = palette.Card,
        };
        card.Add(row);
        return card;
    }

    private ComposableNode MountainSmallPicture(Mountain? mountain, AndroidVisualPalette palette)
    {
        const int width = 108, height = 92;
        if (mountain is { Met: > 0 })
            _mountainSmallPicture.Set(mountain, MountainLight.All, width, height, palette, WindowDensity);
        else if (mountain is not null)
            return new Box
            {
                Modifier.Size(width, height),
                new Icon(Resource.Drawable.ic_mountain, null) { Modifier = Modifier.Size(48).Align(Alignment.Center), Tint = palette.SecondaryText },
            };
        // Not read yet: its room, so that nothing moves when it comes.
        return new Box
        {
            mountain is null ? Modifier.Size(width, height)
                : Modifier.Size(width, height).GraphicsLayer().DrawBehind(scope => _mountainSmallPicture.Draw(scope)),
        };
    }

    private static string Number(int value) => value.ToString("N0", CultureInfo.CurrentCulture);

    // ---- The page and the pane ----------------------------------------------------------------

    private ComposableNode MountainPage(AndroidVisualPalette palette) => IsSortingShown ? SortingPage(_mountain!, palette) : new Column
    {
        Modifier.FillMaxSize().TestTag(MountainKey + ".page"),
        ScreenHeader(MountainWordsText.Title, palette, back: true, backAutomationId: MountainKey + ".back"),
        new Box { Modifier.FillMaxWidth().Weight(1f), MountainContent(palette) },
    };

    private ComposableNode MountainPane(AndroidVisualPalette palette) =>
        IsSortingShown ? SortingPage(_mountain!, palette) : MountainContent(palette);

    private ComposableNode MountainContent(AndroidVisualPalette palette)
    {
        // The Debug preview has no signed-in learner to read for.
        if (_preview)
            return MountainEmpty(palette);
        if (_mountain is not { Mountain: { } mountain } browser)
            return new Box
            {
                Modifier.FillMaxSize().Padding(AndroidVisualTheme.PagePadding).TestTag(MountainKey),
                _mountain is { HasFailed: true } ? MountainFailed(palette) : StudyLoading(MountainKey + ".loading", palette),
            };
        if (mountain.Met == 0)
            return MountainEmpty(palette);
        return new BoxWithConstraints(room => new Composed(composer =>
        {
            var scroll = composer.Remember(() => new AndroidX.Compose.ScrollState());
            return MountainColumn(browser, mountain, scroll, room.MaxWidth.Value, room.MaxHeight.Value, palette);
        }))
        {
            Modifier = Modifier.FillMaxSize().TestTag(MountainKey),
        };
    }

    private ComposableNode MountainColumn(MountainBrowser browser, Mountain mountain, AndroidX.Compose.ScrollState scroll, float paneWidth,
        float paneHeight, AndroidVisualPalette palette)
    {
        var scale = Math.Max(1, WindowFontScale);
        var width = Math.Floor(paneWidth - 2 * AndroidVisualTheme.PagePadding);
        // The counts stand in the mountain's empty corner where the slope leaves them room.
        var corner = width / 2 > 158 * scale;
        var inCorner = width / 2 > 210 * scale ? 54 : 40;
        // The same for both views and with a word picked, so that the picture keeps its size.
        var sourceRows = Math.Ceiling((double)mountain.Sources.Count / MountainSourceColumns(width, scale));
        var foot = Math.Max(MountainCardRoom * scale, sourceRows * 56 * scale + 52 * scale);
        var height = Math.Floor(Math.Clamp(paneHeight - 104 - foot - (corner ? 0 : 60 * scale),
            Math.Min(260, width * 0.9), width * 0.9));
        var player = browser.IsOverTime ? browser.Player : null;
        var picture = player is null ? MountainPicture(browser, mountain, scroll, width, height, palette)
            : OverTimePicture(player, width, height, palette);
        var column = new Column(Arrangement.SpacedBy(12))
        {
            Modifier.FillMaxSize().VerticalScroll(scroll).Padding(AndroidVisualTheme.PagePadding),
            // On a phone the list has it, unless Study opened this page past the list.
            IsLibrarySplitShown || !_isLibraryIntroductionSeen
                ? IntroductionCard(Services.Starting.IntroducedTab.Library, palette, MountainBySource) : null,
            MoreSegments(MountainKey + ".view",
                [
                    ("source", MountainWordsText.BySource),
                    ("practice", MountainWordsText.ByPractice),
                    ("time", MountainWordsText.OverTime),
                ], browser.IsOverTime ? "time" : browser.View == MountainView.BySource ? "source" : "practice", ShowMountainView, true,
                // Three names beside each other: in very large text they grow a third, and stay whole.
                size: WindowFontScale > 1.35f ? new Sp(14 * 1.35f / WindowFontScale) : null),
        };
        // Over time its own counts stand over today's, which keep their room: the picture stays where it is.
        if (!corner)
            column.Add(player is null ? MountainCounts(mountain, palette, CountInRow) : new Box
            {
                Modifier.FillMaxWidth(),
                new Box { Modifier.Alpha(0), MountainCounts(mountain.Met, mountain.Known, null, palette, CountInRow, tag: MountainKey + ".room") },
                OverTimeCounts(player, width, palette, CountInRow),
            });
        column.Add(new Box
        {
            Modifier.Size(new Dp((float)width), new Dp((float)height)),
            picture,
            !corner ? null : player is null ? MountainCounts(mountain, palette, inCorner) : OverTimeCounts(player, width, palette, inCorner),
        });
        if (browser.NoticeKey is { } error)
            column.Add(StatusAlert(Localize(error), palette, error: true, automationId: MountainKey + ".error"));
        // Only this part is drawn again for a pick, and it is never shorter: a scrolled page stays where it is.
        column.Add(new Box
        {
            // Over time has as much under it in each week, and less than many sources in large text.
            player is null ? Modifier.FillMaxWidth().HeightIn(min: (int)foot) : Modifier.FillMaxWidth(),
            new Composed(composer =>
            {
                _ = _mountainPicks.Value;
                if (player is not null)
                    return OverTimeControls(player, scroll, width, palette);
                if (OverTimeInstead(browser, palette) is { } instead)
                    return instead;
                return browser.PickedWord is { } word ? MountainWordCard(word, width, palette)
                    : browser.View == MountainView.BySource ? MountainSources(browser, mountain, width, palette)
                    : MountainByPractice(browser, mountain, width, palette);
            }),
        });
        return column;
    }

    // "1,284", "words met" and "376 known": one sentence to TalkBack, which the picture already says.
    private ComposableNode MountainCounts(Mountain mountain, AndroidVisualPalette palette, int size) =>
        MountainCounts(mountain.Met, mountain.Known, null, palette, size, MountainKey);

    private ComposableNode MountainCounts(int words, int knownWords, string? month, AndroidVisualPalette palette, int size, string tag)
    {
        var (count, label) = MountainWordsText.Met(words);
        var number = Heading(count, palette, size, Modifier.TestTag(tag + ".met"));
        number.LineHeight = new Sp(size * (size > 28 ? 1.05f : 1.2f));
        var met = StudyStrong(label, palette, tag + ".met.label");
        var known = StudyCaption(MountainWordsText.Known(knownWords), palette, tag + ".known");
        var hidden = Modifier.TestTag(tag + ".counts").ClearAndSetSemantics(_ => { });
        if (size > 28)
            return new Column
            {
                hidden,
                month is null ? null : StudyStrong(month, palette, tag + ".month", palette.PrimaryText),
                number, met, known,
            };
        var flow = new FlowRow { hidden };
        foreach (var part in new[] { number, met, known })
            flow.Add(new Box { Modifier.Padding(end: 12).Align(Alignment.Vertical.CenterVertically), part });
        return flow;
    }

    /// <summary>
    /// The picture, in a layer of its own so that a pick draws only what is over it. TalkBack has one
    /// element, whose value goes from word to word.
    /// </summary>
    private ComposableNode MountainPicture(MountainBrowser browser, Mountain mountain, AndroidX.Compose.ScrollState scroll, double width, double height,
        AndroidVisualPalette palette)
    {
        _mountainPicture.Set(mountain, browser.Light, width, height, palette, WindowDensity);
        var size = new Dp((float)width);
        var tall = new Dp((float)height);
        return new Box
        {
            Modifier.Size(size, tall),
            new Box { Modifier.Size(size, tall).GraphicsLayer().DrawBehind(scope => _mountainPicture.Draw(scope)) },
            new Composed(composer =>
            {
                _ = _mountainPicks.Value;
                // A page that scrolls keeps the drags that go up and down.
                var scrolls = scroll.MaxValue > 0;
                var drag = composer.Remember(() => new AndroidPositionDrag(acrossOnly: true, (x, y) => DragOnMountain(x, y)));
                var freely = composer.Remember(() => new AndroidPositionDrag(acrossOnly: false, (x, y) => DragOnMountain(x, y)));
                var picked = browser.Picked;
                return new Box
                {
                    Modifier.Size(size, tall).TestTag(MountainKey + ".picture")
                        .Semantics(semantics => MountainSemantics(semantics, browser, mountain, picked))
                        .DetectTapGestures(onTap: at => TapOnMountain(at.X, at.Y))
                        .PointerInput(scrolls ? drag : freely, key: scrolls)
                        .GraphicsLayer()
                        .DrawBehind(scope => _mountainPicture.DrawPicked(scope, picked, palette)),
                };
            }),
        };
    }

    private void MountainSemantics(SemanticsScope semantics, MountainBrowser browser, Mountain mountain, int picked)
    {
        semantics.ContentDescription(MountainWordsText.Summary(mountain));
        semantics.StateDescription(picked >= 0 && picked < mountain.Words.Count ? MountainCardOf(mountain.Words[picked]).Spoken : string.Empty);
        // One step of the value is one word.
        if (mountain.Met > 1)
            semantics.Progress(Math.Max(0, picked), new FloatRange(0, mountain.Met - 1), to =>
            {
                UseMountain(own => own.Pick(AndroidMountainWay.Target(mountain, own.Light, picked, to)));
                return true;
            }, steps: mountain.Met - 2);
        else
            semantics.OnClick(MountainWordsText.NextWord, () => StepOnMountain(1));
    }

    private void StepOnMountain(int by) => UseMountain(browser => browser.Step(by));

    private void TapOnMountain(float x, float y) => UseMountain(browser => browser.Pick(_mountainPicture.Pick(x, y, browser.Picked, tap: true)));

    private void DragOnMountain(float x, float y) => UseMountain(browser => browser.Pick(_mountainPicture.Pick(x, y, browser.Picked, tap: false)));

    // ---- Under the picture --------------------------------------------------------------------

    private ComposableNode MountainSources(MountainBrowser browser, Mountain mountain, double width, AndroidVisualPalette palette)
    {
        var scale = Math.Max(1, WindowFontScale);
        var columns = MountainSourceColumns(width, scale);
        var part = new Column(Arrangement.SpacedBy(8)) { Modifier.FillMaxWidth() };
        for (var start = 0; start < mountain.Sources.Count; start += columns)
        {
            var row = new Row(Arrangement.SpacedBy(8)) { Modifier.FillMaxWidth() };
            for (var at = start; at < start + columns; at++)
                row.Add(at < mountain.Sources.Count ? MountainSourceButton(browser, mountain.Sources[at], palette) : new Box { Modifier.Weight(1f) });
            part.Add(row);
        }
        if (browser.Choice == MountainChoice.Words)
        {
            part.Add(MountainLit(MountainWordsText.TodayLit(mountain, browser.Light), width, palette,
                MountainTextButton(MountainWordsText.ShowAll, MountainKey + ".show-all", () => UseMountain(own => own.ShowAll())),
                MountainTextButton(MountainWordsText.SeeList, MountainKey + ".see-list", OpenMountainList)));
            return part;
        }
        if (browser.Choice != MountainChoice.Source || mountain.Sources.FirstOrDefault(source => source.Source == browser.Source) is not { } chosen)
        {
            part.Add(new FlowRow
            {
                Modifier.FillMaxWidth().TestTag(MountainKey + ".hint"),
                new Box { Modifier.Padding(end: 16, top: 4), StudyCaption(MountainWordsText.Hint, palette, MountainKey + ".hint.text") },
                MountainLegend(MountainWordsText.Legend.Met, known: false, palette),
                MountainLegend(MountainWordsText.Legend.Known, known: true, palette),
            });
            return part;
        }
        part.Add(MountainLit(MountainWordsText.Spoken(chosen), width, palette,
            chosen.Source is null ? MountainTextButton(MountainWordsText.Sort, MountainKey + ".sort", OpenSorting) : null,
            MountainTextButton(MountainWordsText.SeeList, MountainKey + ".see-list", OpenMountainList)));
        return part;
    }

    /// <summary>What is lit, in words, and what can be done with it: in one row, or two where the text is large.</summary>
    private ComposableNode MountainLit(string said, double width, AndroidVisualPalette palette, params ComposableNode?[] buttons)
    {
        var counts = StudyCaption(said, palette, MountainKey + ".lit");
        var actions = new Row(Arrangement.SpacedBy(0));
        foreach (var button in buttons)
            actions.Add(button);
        if (width < 440 * Math.Max(1, WindowFontScale))
            return new Column(Arrangement.SpacedBy(8)) { Modifier.FillMaxWidth(), counts, actions };
        counts.Modifier = Modifier.Weight(1f).TestTag(MountainKey + ".lit");
        return new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically) { Modifier.FillMaxWidth(), counts, actions };
    }

    private ComposableNode MountainLegend(string name, bool known, AndroidVisualPalette palette) =>
        new Row(Arrangement.SpacedBy(6), Alignment.Vertical.CenterVertically)
        {
            Modifier.Padding(end: 16, top: 4),
            WordMark(palette.Text, known),
            StudyCaption(name, palette, MountainKey + (known ? ".legend.known" : ".legend.met")),
        };

    private static ComposableNode MountainTextButton(string label, string tag, Action action)
    {
        var button = new TextButton(action, enabled: true) { Modifier = Modifier.HeightIn(min: AndroidVisualTheme.ControlHeight).TestTag(tag) };
        button.Add(new Text(label));
        return button;
    }

    // A source: its colour, its name and its words. The lit one is filled, so that it is not colour alone.
    private ComposableNode MountainSourceButton(MountainBrowser browser, MountainSource source, AndroidVisualPalette palette)
    {
        var id = source.Source ?? WordSources.Unsorted;
        var name = Localize(WordSources.ShortTextKey(source.Source) ?? WordSources.TextKey(source.Source));
        return MountainToggle(name, Number(source.Met), MountainWordsText.Spoken(source), $"{MountainKey}.source.{id}",
            browser.Choice == MountainChoice.Source && browser.Source == source.Source, own => own.LightSource(source.Source),
            Color.FromHex(palette.Sources.Of(source.Source)), palette, Modifier.Weight(1f));
    }

    private ComposableNode MountainToggle(string name, string count, string spoken, string tag, bool lit, Action<MountainBrowser> light, Color? dot,
        AndroidVisualPalette palette, Modifier modifier)
    {
        var title = StudyStrong(name, palette, tag + ".name", lit ? palette.Background : palette.Text);
        title.Modifier = Modifier.Weight(1f);
        (title.MaxLines, title.Overflow) = (2, TextOverflow.Ellipsis);
        var number = StudyCaption(count, palette, tag + ".count");
        if (lit)
            number.Color = palette.Background;
        modifier = modifier.HeightIn(min: AndroidVisualTheme.ControlHeight).Clip(AndroidVisualTheme.CardRadius);
        modifier = lit ? modifier.Background(palette.Text) : modifier.Border(new Dp(1.5f), palette.Border, new Dp(AndroidVisualTheme.CardRadius));
        return new Row(Arrangement.SpacedBy(6), Alignment.Vertical.CenterVertically)
        {
            modifier.TestTag(tag).Clickable(() => UseMountain(light))
                .ClearAndSetSemantics(semantics =>
                {
                    semantics.ContentDescription(spoken);
                    semantics.Role(SemanticsRole.Button);
                    semantics.Selected(lit);
                    semantics.OnClick(() => UseMountain(light));
                })
                .Padding(horizontal: 10, vertical: 8),
            dot is { } color ? WordMark(color, known: true) : null,
            title,
            number,
        };
    }

    private ComposableNode MountainByPractice(MountainBrowser browser, Mountain mountain, double width, AndroidVisualPalette palette)
    {
        var part = new Column(Arrangement.SpacedBy(12))
        {
            Modifier.FillMaxWidth(),
            StudyCaption(MountainWordsText.PracticeExplained, palette, MountainKey + ".practice.hint"),
        };
        var old = browser.OldOnes;
        var notKnown = mountain.Met - mountain.Known;
        var beside = width >= 420 * Math.Max(1, WindowFontScale);
        ComposableNode? bring = old.Count == 0 ? null
            : Action(MountainWordsText.BringBack(old.Count), MountainKey + ".bring-back", () => PracticeFromMountain(old), !Busy.Value, primary: false);
        ComposableNode? toggle = notKnown == 0 ? null : MountainToggle(MountainWordsText.NotKnown, Number(notKnown),
            MountainWordsText.NotKnownCount(notKnown), MountainKey + ".not-known", browser.Choice == MountainChoice.NotKnown,
            own => own.LightNotKnown(), null, palette,
            beside ? Modifier.Weight(1f) : Modifier.FillMaxWidth());
        if (beside)
        {
            part.Add(new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth(),
                bring is null ? null : new Box { Modifier.Weight(1.4f), bring },
                toggle,
            });
        }
        else
        {
            part.Add(bring);
            part.Add(toggle);
        }
        if (browser.Choice == MountainChoice.NotKnown)
            part.Add(MountainTextButton(MountainWordsText.SeeList, MountainKey + ".see-list", OpenMountainList));
        return part;
    }

    /// <summary>The picked word: what it means, whether it is known, where it came from and when it was practiced.</summary>
    private ComposableNode MountainWordCard(MountainWord word, double width, AndroidVisualPalette palette)
    {
        const string key = MountainKey + ".card";
        var card = MountainCardOf(word);
        var beside = width >= 460 * Math.Max(1, WindowFontScale);
        var term = Heading(card.Term, palette, 24, Modifier.TestTag(key + ".term"));
        (term.MaxLines, term.Overflow) = (2, TextOverflow.Ellipsis);
        var meaning = Body(card.Meaning, palette, modifier: Modifier.TestTag(key + ".meaning"));
        (meaning.MaxLines, meaning.Overflow) = (2, TextOverflow.Ellipsis);
        var top = new Row(Arrangement.SpacedBy(0), Alignment.Vertical.Top)
        {
            Modifier.FillMaxWidth(),
            new Column(Arrangement.SpacedBy(2)) { Modifier.Weight(1f).Padding(top: 6), term, meaning },
            MountainIconButton(MountainWordsText.PreviousWord, key + ".previous", () => StepOnMountain(-1),
                new Icon(Icons.AutoMirrored.Default.KeyboardArrowLeft, null), palette),
            MountainIconButton(MountainWordsText.NextWord, key + ".next", () => StepOnMountain(1),
                new Icon(Icons.AutoMirrored.Default.KeyboardArrowRight, null), palette),
            MountainIconButton(Localize("Common_Close"), key + ".close", () => _mountain?.ClosePicked(),
                new Icon(Icons.Default.Close, null), palette),
        };
        var facts = new Column(Arrangement.SpacedBy(2))
        {
            beside ? Modifier.Weight(1f) : Modifier.FillMaxWidth(),
            new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
            {
                SourceMark(word.Source, word.IsKnown, palette),
                StudyStrong(card.State, palette, key + ".state"),
            },
            StudyCaption(card.Source, palette, key + ".source"),
            StudyCaption(card.Practiced, palette, key + ".practiced"),
        };
        var buttons = new FlowRow { beside ? Modifier.Padding(start: 12) : Modifier.FillMaxWidth() };
        void Button(ComposableNode button) => buttons.Add(new Box { Modifier.Padding(end: 8, top: 4), button });
        if (MountainPractice.CanPractice(word))
            Button(Action(MountainWordsText.PracticeIt, key + ".practice", () => PracticeFromMountain([word.Id]), !Busy.Value, fillWidth: false));
        Button(Action(MountainWordsText.OpenWord, key + ".open", () => OpenWordFromMountain(word.Id), !Busy.Value, primary: false, fillWidth: false));
        var content = new Column(Arrangement.SpacedBy(4))
        {
            Modifier.FillMaxWidth().Padding(start: 16, top: 6, end: 4, bottom: 14),
            top,
        };
        if (beside)
            content.Add(new Row(Arrangement.SpacedBy(0), Alignment.Vertical.Bottom) { Modifier.FillMaxWidth(), facts, buttons });
        else
        {
            content.Add(facts);
            content.Add(buttons);
        }
        var surface = new Surface
        {
            Modifier = Modifier.FillMaxWidth().TestTag(key),
            Shape = Shape.RoundedCorners(AndroidVisualTheme.CardRadius),
            Color = palette.Card,
        };
        surface.Add(content);
        return surface;
    }

    private static ComposableNode MountainIconButton(string label, string tag, Action action, Icon icon, AndroidVisualPalette palette)
    {
        var button = new IconButton(action, enabled: true)
        {
            Modifier = Modifier.TestTag(tag).Semantics(semantics => semantics.ContentDescription(label)),
        };
        (icon.Modifier, icon.Tint) = (Modifier.Size(26), palette.Text);
        button.Add(icon);
        return button;
    }

    // ---- No words, and a read that failed -----------------------------------------------------

    private ComposableNode MountainEmpty(AndroidVisualPalette palette)
    {
        var text = Body(Localize("Vocabulary_NoWordsYet"), palette, secondary: true);
        text.Align = TextAlign.Center;
        return new Column(Arrangement.Center, Alignment.Horizontal.CenterHorizontally)
        {
            Modifier.FillMaxSize().Padding(32).TestTag(MountainKey),
            new Icon(Resource.Drawable.ic_mountain, null) { Modifier = Modifier.Size(56), Tint = palette.SecondaryText },
            new Spacer(Modifier.Height(16)),
            text,
            new Spacer(Modifier.Height(16)),
            Action(Localize("Library_AddWord"), MountainKey + ".add-word", OpenNewWord, !Busy.Value, fillWidth: false),
        };
    }

    private ComposableNode MountainFailed(AndroidVisualPalette palette) => new Column
    {
        Modifier.FillMaxWidth(),
        StatusAlert(Localize("NativeVocabulary_LoadFailed"), palette, error: true, automationId: MountainKey + ".failed"),
        Action(Localize("Common_Retry"), MountainKey + ".retry", RetryMountain, _mountain is not { IsLoading: true }, primary: false, fillWidth: false),
    };

    // ---- Not sorted ---------------------------------------------------------------------------

    /// <summary>The resources behind the words that are not sorted, each with the six choices, and the words of no resource.</summary>
    private ComposableNode SortingPage(MountainBrowser browser, AndroidVisualPalette palette)
    {
        const string key = MountainKey + ".sorting";
        var rows = new List<VocabularyRow>();
        if (browser.Unsorted is { } unsorted)
        {
            // What can be done at once for many words is first.
            if (unsorted.WithoutResource.Count > 0)
                rows.Add(new("without", () => SortingWithoutResource(browser, unsorted.WithoutResource.Count, palette)));
            rows.Add(new("hint", () => Body(unsorted.Resources.Count > 0 ? MountainWordsText.SortHint : MountainWordsText.SortDone, palette,
                secondary: true, modifier: Modifier.Padding(vertical: 8).TestTag(key + ".hint"))));
            foreach (var resource in unsorted.Resources)
                rows.Add(new("resource." + resource.Id, () => SortingResource(browser, resource, palette)));
        }
        else if (browser.NoticeKey is null)
            rows.Add(new("loading", () => StudyLoading(key + ".loading", palette)));
        return new Column
        {
            Modifier.FillMaxSize().TestTag(key),
            ScreenHeader(Localize(WordSources.TextKey(null)), palette, back: true, backAutomationId: key + ".back"),
            // Always there, so that nothing moves when a choice is saved.
            new Box
            {
                Modifier.FillMaxWidth().Height(4),
                browser.IsSaving ? new LinearProgressIndicator { TrackColor = palette.Track, Modifier = Modifier.FillMaxWidth().TestTag(key + ".saving") } : null,
            },
            browser.NoticeKey is not { } error ? null : new Box
            {
                Modifier.Padding(horizontal: AndroidVisualTheme.PagePadding),
                StatusAlert(Localize(error), palette, error: true, automationId: key + ".error"),
            },
            new LazyColumn<VocabularyRow>(rows, row => row.Content())
            {
                Key = row => row.Key,
                Modifier = Modifier.FillMaxWidth().Weight(1f).Padding(horizontal: AndroidVisualTheme.PagePadding).TestTag(key + ".list"),
                VerticalArrangement = Arrangement.SpacedBy(8),
            },
        };
    }

    private ComposableNode SortingResource(MountainBrowser browser, UnsortedResource resource, AndroidVisualPalette palette)
    {
        var tag = $"{MountainKey}.sorting.resource.{resource.Id}";
        var choices = new FlowRow { Modifier.FillMaxWidth() };
        foreach (var source in WordSources.All)
        {
            var name = Localize(WordSources.TextKey(source));
            var choice = new OutlinedButton(() => SortResource(resource, source), enabled: !browser.IsSaving)
            {
                Modifier = Modifier.HeightIn(min: AndroidVisualTheme.ControlHeight).TestTag($"{tag}.{source}")
                    .Semantics(semantics => semantics.ContentDescription($"{resource.Title}: {name}")),
                Shape = Shape.RoundedCorners(AndroidVisualTheme.CardRadius),
                ContentPadding = new PaddingValues(12, 8),
            };
            choice.Add(new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
            {
                SourceMark(source, known: true, palette),
                new Text(name) { Color = palette.Text },
            });
            choices.Add(new Box { Modifier.Padding(end: 8, top: 8), choice });
        }
        return Card(palette, tag, StudyStrong(resource.Title, palette, tag + ".title"),
            StudyCaption(StudyFormat("Vocabulary_WordCount", Number(resource.Words)), palette, tag + ".words"), choices);
    }

    private ComposableNode SortingWithoutResource(MountainBrowser browser, int words, AndroidVisualPalette palette)
    {
        const string key = MountainKey + ".sorting.put-in";
        var text = Body(MountainWordsText.WithoutResource(words), palette, modifier: Modifier.TestTag(key + ".text"));
        if (browser.Targets.Count == 0)
            return Card(palette, key + ".card", text);
        var anchor = new OutlinedButton(() => ToggleMoreMenu(key), enabled: !browser.IsSaving)
        {
            Modifier = Modifier.HeightIn(min: AndroidVisualTheme.ControlHeight).TestTag(key),
            Shape = Shape.RoundedCorners(AndroidVisualTheme.ControlRadius),
        };
        anchor.Add(new Text(MountainWordsText.PutInResource));
        var menu = PopupMenu(expanded: _moreMenu == key, onDismissRequest: CloseMoreMenu);
        foreach (var target in browser.Targets)
            menu.Add(VocabularyMenuItem(target.Title, $"{key}.{target.Id}", !browser.IsSaving, () => PutWordsIn(target)));
        return Card(palette, key + ".card", text, new Box { anchor, menu });
    }
}
