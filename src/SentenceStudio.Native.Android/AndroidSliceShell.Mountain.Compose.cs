using System.Globalization;
using AndroidX.Compose;
using SentenceStudio.Native;
using SentenceStudio.Native.Features.Vocabulary;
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

    private static int MountainSourceColumns(double width, float scale) => Math.Clamp((int)(width / (150 * scale)), 1, 3);

    // ---- The card in the list, on a phone -----------------------------------------------------

    private ComposableNode MountainCardRow(AndroidVisualPalette palette, double width)
    {
        var mountain = IsMountainCurrent ? _mountain.BySource : null;
        var title = Localize("Mountain_Title");
        var counts = mountain is null ? null
            : $"{StudyFormat("Study_Met", Number(mountain.Met))}, {StudyFormat("Study_Known", Number(mountain.Known))}";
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

    private ComposableNode MountainPage(AndroidVisualPalette palette) => IsSortingShown ? SortingPage(_sorting!, palette) : new Column
    {
        Modifier.FillMaxSize().TestTag(MountainKey + ".page"),
        ScreenHeader(Localize("Mountain_Title"), palette, back: true, backAutomationId: MountainKey + ".back"),
        new Box { Modifier.FillMaxWidth().Weight(1f), MountainContent(palette) },
    };

    private ComposableNode MountainPane(AndroidVisualPalette palette) =>
        IsSortingShown ? SortingPage(_sorting!, palette) : MountainContent(palette);

    private ComposableNode MountainContent(AndroidVisualPalette palette)
    {
        // The Debug preview has no signed-in learner to read for.
        if (_preview)
            return MountainEmpty(palette);
        if (ShownMountain is not { } mountain)
            return new Box
            {
                Modifier.FillMaxSize().Padding(AndroidVisualTheme.PagePadding).TestTag(MountainKey),
                _mountain.Failed ? MountainFailed(palette) : StudyLoading(MountainKey + ".loading", palette),
            };
        if (mountain.Met == 0)
            return MountainEmpty(palette);
        return new BoxWithConstraints(room => new Composed(composer =>
        {
            var scroll = composer.Remember(() => new AndroidX.Compose.ScrollState());
            return MountainColumn(mountain, scroll, room.MaxWidth.Value, room.MaxHeight.Value, palette);
        }))
        {
            Modifier = Modifier.FillMaxSize().TestTag(MountainKey),
        };
    }

    private ComposableNode MountainColumn(Mountain mountain, AndroidX.Compose.ScrollState scroll, float paneWidth,
        float paneHeight, AndroidVisualPalette palette)
    {
        var scale = Math.Max(1, WindowFontScale);
        var width = Math.Floor(paneWidth - 2 * AndroidVisualTheme.PagePadding);
        // The counts stand in the mountain's empty corner where the slope leaves them room.
        var corner = width / 2 > 158 * scale;
        // The same for both views and with a word picked, so that the picture keeps its size.
        var sourceRows = Math.Ceiling((double)mountain.Sources.Count / MountainSourceColumns(width, scale));
        var foot = Math.Max(MountainCardRoom * scale, sourceRows * 56 * scale + 52 * scale);
        var height = Math.Floor(Math.Clamp(paneHeight - 104 - foot - (corner ? 0 : 60 * scale),
            Math.Min(260, width * 0.9), width * 0.9));
        var picture = MountainPicture(mountain, scroll, width, height, palette);
        var column = new Column(Arrangement.SpacedBy(12))
        {
            Modifier.FillMaxSize().VerticalScroll(scroll).Padding(AndroidVisualTheme.PagePadding),
            MoreSegments(MountainKey + ".view",
                [
                    ("source", MountainWordsText.BySource),
                    ("practice", MountainWordsText.ByPractice),
                ], _mountain.View == AndroidMountainView.Source ? "source" : "practice",
                value => ChangeMountain(own => own.Show(value == "source" ? AndroidMountainView.Source : AndroidMountainView.Practice)), true),
        };
        if (_mountain.Failed)
            column.Add(MountainFailed(palette));
        if (!corner)
            column.Add(MountainCounts(mountain, palette, large: false));
        column.Add(new Box
        {
            Modifier.Size(new Dp((float)width), new Dp((float)height)),
            picture,
            corner ? MountainCounts(mountain, palette, large: true) : null,
        });
        if (_mountainErrorKey is { } error)
            column.Add(StatusAlert(Localize(error), palette, error: true, automationId: MountainKey + ".error"));
        // Only this part is drawn again for a pick, and it is never shorter: a scrolled page stays where it is.
        column.Add(new Box
        {
            Modifier.FillMaxWidth().HeightIn(min: (int)foot),
            new Composed(composer =>
            {
                _ = _mountainPicks.Value;
                return _mountain.Picked is >= 0 and var at && at < mountain.Words.Count ? MountainWordCard(mountain.Words[at], width, palette)
                    : _mountain.View == AndroidMountainView.Source ? MountainSources(mountain, width, palette)
                    : MountainByPractice(mountain, width, palette);
            }),
        });
        return column;
    }

    // "1,284", "words met" and "376 known": one sentence to TalkBack, which the picture already says.
    private ComposableNode MountainCounts(Mountain mountain, AndroidVisualPalette palette, bool large)
    {
        var number = Heading(Number(mountain.Met), palette, large ? 36 : 28, Modifier.TestTag(MountainKey + ".met"));
        number.LineHeight = new Sp(large ? 42 : 34);
        var met = StudyStrong(Localize(mountain.Met == 1 ? "Mountain_MetLabelOne" : "Mountain_MetLabel"), palette, MountainKey + ".met.label");
        var known = StudyCaption(StudyFormat("Study_Known", Number(mountain.Known)), palette, MountainKey + ".known");
        var hidden = Modifier.TestTag(MountainKey + ".counts").ClearAndSetSemantics(_ => { });
        if (large)
            return new Column { hidden, number, met, known };
        var flow = new FlowRow { hidden };
        foreach (var part in new[] { number, met, known })
            flow.Add(new Box { Modifier.Padding(end: 12).Align(Alignment.Vertical.CenterVertically), part });
        return flow;
    }

    /// <summary>
    /// The picture, in a layer of its own so that a pick draws only what is over it. TalkBack has one
    /// element, whose value goes from word to word.
    /// </summary>
    private ComposableNode MountainPicture(Mountain mountain, AndroidX.Compose.ScrollState scroll, double width, double height,
        AndroidVisualPalette palette)
    {
        _mountainPicture.Set(mountain, _mountain.Light, width, height, palette, WindowDensity);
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
                var picked = _mountain.Picked;
                return new Box
                {
                    Modifier.Size(size, tall).TestTag(MountainKey + ".picture")
                        .Semantics(semantics => MountainSemantics(semantics, mountain, picked))
                        .DetectTapGestures(onTap: at => TapOnMountain(at.X, at.Y))
                        .PointerInput(scrolls ? drag : freely, key: scrolls)
                        .GraphicsLayer()
                        .DrawBehind(scope => _mountainPicture.DrawPicked(scope, picked, palette)),
                };
            }),
        };
    }

    private void MountainSemantics(SemanticsScope semantics, Mountain mountain, int picked)
    {
        semantics.ContentDescription(MountainWordsText.Summary(mountain));
        semantics.StateDescription(picked >= 0 && picked < mountain.Words.Count ? MountainCardOf(mountain.Words[picked]).Spoken : string.Empty);
        // One step of the value is one word.
        if (mountain.Met > 1)
            semantics.Progress(Math.Max(0, picked), new FloatRange(0, mountain.Met - 1), to =>
            {
                PickOnMountain(() => picked < 0 && to <= 1 ? _mountain.Step(1) : _mountain.Adjust(to));
                return true;
            }, steps: mountain.Met - 2);
        else
            semantics.OnClick(MountainWordsText.NextWord, () => StepOnMountain(1));
    }

    private void TapOnMountain(float x, float y) =>
        PickOnMountain(() => _mountain.Pick(_mountainPicture.Pick(x, y, _mountain.Picked, tap: true)));

    // Off the mountain a drag keeps the last word, so the lens does not blink at the edge.
    private void DragOnMountain(float x, float y) => PickOnMountain(() =>
        _mountainPicture.Pick(x, y, _mountain.Picked, tap: false) is >= 0 and var at && _mountain.Pick(at));

    // ---- Under the picture --------------------------------------------------------------------

    private ComposableNode MountainSources(Mountain mountain, double width, AndroidVisualPalette palette)
    {
        var scale = Math.Max(1, WindowFontScale);
        var columns = MountainSourceColumns(width, scale);
        var part = new Column(Arrangement.SpacedBy(8)) { Modifier.FillMaxWidth() };
        for (var start = 0; start < mountain.Sources.Count; start += columns)
        {
            var row = new Row(Arrangement.SpacedBy(8)) { Modifier.FillMaxWidth() };
            for (var at = start; at < start + columns; at++)
                row.Add(at < mountain.Sources.Count ? MountainSourceButton(mountain.Sources[at], palette) : new Box { Modifier.Weight(1f) });
            part.Add(row);
        }
        if (_mountain.Lit is not { } lit || mountain.Sources.FirstOrDefault(source => (source.Source ?? WordSources.Unsorted) == lit) is not { } chosen)
        {
            part.Add(new FlowRow
            {
                Modifier.FillMaxWidth().TestTag(MountainKey + ".hint"),
                new Box { Modifier.Padding(end: 16, top: 4), StudyCaption(Localize("Mountain_TapHint"), palette, MountainKey + ".hint.text") },
                MountainLegend("Mountain_LegendMet", known: false, palette),
                MountainLegend("Mountain_LegendKnown", known: true, palette),
            });
            return part;
        }
        var counts = StudyCaption(MountainWordsText.Spoken(chosen), palette, MountainKey + ".lit");
        var actions = new Row(Arrangement.SpacedBy(0))
        {
            chosen.Source is null ? MountainTextButton(Localize("Mountain_Sort"), MountainKey + ".sort", OpenSorting) : null,
            MountainTextButton(MountainWordsText.SeeList, MountainKey + ".see-list", () => OpenMountainList(lit)),
        };
        if (width < 440 * scale)
        {
            part.Add(counts);
            part.Add(actions);
            return part;
        }
        counts.Modifier = Modifier.Weight(1f).TestTag(MountainKey + ".lit");
        part.Add(new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically) { Modifier.FillMaxWidth(), counts, actions });
        return part;
    }

    private ComposableNode MountainLegend(string key, bool known, AndroidVisualPalette palette) =>
        new Row(Arrangement.SpacedBy(6), Alignment.Vertical.CenterVertically)
        {
            Modifier.Padding(end: 16, top: 4),
            WordMark(palette.Text, known),
            StudyCaption(Localize(key), palette, MountainKey + (known ? ".legend.known" : ".legend.met")),
        };

    private static ComposableNode MountainTextButton(string label, string tag, Action action)
    {
        var button = new TextButton(action, enabled: true) { Modifier = Modifier.HeightIn(min: AndroidVisualTheme.ControlHeight).TestTag(tag) };
        button.Add(new Text(label));
        return button;
    }

    // A source: its colour, its name and its words. The lit one is filled, so that it is not colour alone.
    private ComposableNode MountainSourceButton(MountainSource source, AndroidVisualPalette palette)
    {
        var id = source.Source ?? WordSources.Unsorted;
        var name = Localize(WordSources.ShortTextKey(source.Source) ?? WordSources.TextKey(source.Source));
        return MountainToggle(name, Number(source.Met), MountainWordsText.Spoken(source), $"{MountainKey}.source.{id}", id,
            Color.FromHex(palette.Sources.Of(source.Source)), palette, Modifier.Weight(1f));
    }

    private ComposableNode MountainToggle(string name, string count, string spoken, string tag, string light, Color? dot,
        AndroidVisualPalette palette, Modifier modifier)
    {
        var lit = _mountain.Lit == light;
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
            modifier.TestTag(tag).Clickable(() => ChangeMountain(own => own.Toggle(light)))
                .ClearAndSetSemantics(semantics =>
                {
                    semantics.ContentDescription(spoken);
                    semantics.Role(SemanticsRole.Button);
                    semantics.Selected(lit);
                    semantics.OnClick(() => ChangeMountain(own => own.Toggle(light)));
                })
                .Padding(horizontal: 10, vertical: 8),
            dot is { } color ? WordMark(color, known: true) : null,
            title,
            number,
        };
    }

    private ComposableNode MountainByPractice(Mountain mountain, double width, AndroidVisualPalette palette)
    {
        var part = new Column(Arrangement.SpacedBy(12))
        {
            Modifier.FillMaxWidth(),
            StudyCaption(Localize("Mountain_PracticeHint"), palette, MountainKey + ".practice.hint"),
        };
        var old = _mountain.OldOnes;
        var notKnown = mountain.Met - mountain.Known;
        var beside = width >= 420 * Math.Max(1, WindowFontScale);
        ComposableNode? bring = old.Count == 0 ? null
            : Action(MountainWordsText.BringBack(old.Count), MountainKey + ".bring-back", () => PracticeFromMountain(old), !Busy.Value, primary: false);
        ComposableNode? toggle = notKnown == 0 ? null : MountainToggle(MountainWordsText.NotKnown, Number(notKnown),
            $"{MountainWordsText.NotKnown}, {Number(notKnown)}", MountainKey + ".not-known", AndroidMountain.NotKnown, null, palette,
            beside ? Modifier.Weight(1f) : Modifier.FillMaxWidth());
        if (beside)
        {
            part.Add(new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth(),
                bring is null ? null : new Box { Modifier.Weight(1.4f), bring },
                toggle,
            });
            return part;
        }
        part.Add(bring);
        part.Add(toggle);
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
            MountainIconButton(Localize("Common_Close"), key + ".close", () => PickOnMountain(() => _mountain.Pick(-1)),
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
        var text = Body(Localize("Mountain_Empty"), palette, secondary: true);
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
        StatusAlert(Localize("Mountain_ReadFailed"), palette, error: true, automationId: MountainKey + ".failed"),
        Action(Localize("Common_Retry"), MountainKey + ".retry", RetryMountain, !_mountain.IsReading, primary: false, fillWidth: false),
    };

    // ---- Not sorted ---------------------------------------------------------------------------

    /// <summary>The resources behind the words that are not sorted, each with the six choices, and the words of no resource.</summary>
    private ComposableNode SortingPage(AndroidMountainSort sorting, AndroidVisualPalette palette)
    {
        const string key = MountainKey + ".sorting";
        var rows = new List<VocabularyRow>();
        void Add(string id, Func<ComposableNode> content) => rows.Add(new(id, content));
        if (sorting.IsLoading)
            Add("loading", () => StudyLoading(key + ".loading", palette));
        if (sorting.Resources.Count > 0)
        {
            Add("resources", () => SortingHeading("Library_Resources", "Mountain_SortResources", key + ".resources", palette));
            foreach (var item in sorting.Resources)
                Add("resource." + item.Resource.Id, () => SortingResource(sorting, item, palette));
        }
        if (sorting.Words.Count > 0)
        {
            Add("words", () => SortingHeading("Mountain_SortWords", "Mountain_SortWordsBody", key + ".words", palette));
            foreach (var word in sorting.Words)
                Add("word." + word.Id, () => SortingWord(sorting, word, palette));
        }
        if (!sorting.IsLoading && sorting.ErrorKey is null && rows.Count == 0)
            Add("done", () => Body(Localize("Mountain_SortDone"), palette, secondary: true, modifier: Modifier.Padding(vertical: 24).TestTag(key + ".done")));
        return new Column
        {
            Modifier.FillMaxSize().TestTag(key),
            ScreenHeader(Localize("WordSource_Unsorted"), palette, back: true, backAutomationId: key + ".back"),
            // Always there, so that nothing moves when a choice is saved.
            new Box
            {
                Modifier.FillMaxWidth().Height(4),
                sorting.IsSaving ? new LinearProgressIndicator { TrackColor = palette.Track, Modifier = Modifier.FillMaxWidth().TestTag(key + ".saving") } : null,
            },
            sorting.ErrorKey is not { } error ? null : new Box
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
            // Under the list, in reach of each word that is chosen in it.
            sorting.Words.Count == 0 ? null : new Box
            {
                Modifier.FillMaxWidth().Background(palette.Card).Padding(horizontal: AndroidVisualTheme.PagePadding, vertical: 8),
                SortingPutIn(sorting, palette),
            },
        };
    }

    private static ComposableNode SortingHeading(string titleKey, string bodyKey, string tag, AndroidVisualPalette palette) =>
        new Column(Arrangement.SpacedBy(4))
        {
            Modifier.FillMaxWidth().Padding(top: 12).TestTag(tag),
            Heading(Localize(titleKey), palette, 20, Modifier.Semantics(semantics => semantics.Heading())),
            Body(Localize(bodyKey), palette, secondary: true),
        };

    private ComposableNode SortingResource(AndroidMountainSort sorting, AndroidUnsortedResource item, AndroidVisualPalette palette)
    {
        var tag = $"{MountainKey}.sorting.resource.{item.Resource.Id}";
        var title = StudyStrong(item.Resource.Title, palette, tag + ".title");
        var choices = new FlowRow { Modifier.FillMaxWidth() };
        foreach (var source in WordSources.All)
        {
            var name = Localize(WordSources.TextKey(source));
            var choice = new OutlinedButton(() => SortResource(sorting, item.Resource, source), enabled: !sorting.IsSaving)
            {
                Modifier = Modifier.HeightIn(min: AndroidVisualTheme.ControlHeight).TestTag($"{tag}.{source}")
                    .Semantics(semantics => semantics.ContentDescription($"{item.Resource.Title}: {name}")),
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
        return Card(palette, tag, title,
            StudyCaption(StudyFormat(item.Words == 1 ? "Mountain_WordCountOne" : "Mountain_WordCount", Number(item.Words)), palette, tag + ".words"), choices);
    }

    private ComposableNode SortingPutIn(AndroidMountainSort sorting, AndroidVisualPalette palette)
    {
        const string key = MountainKey + ".sorting.put-in";
        if (sorting.Targets.Count == 0)
            return StudyCaption(Localize("Mountain_NoSortedResource"), palette, key + ".none");
        var all = new TextButton(() => sorting.ChooseAll(!sorting.AllChosen), enabled: !sorting.IsSaving)
        {
            Modifier = Modifier.HeightIn(min: AndroidVisualTheme.ControlHeight).TestTag(key + ".all"),
        };
        all.Add(new Text(Localize(sorting.AllChosen ? "Mountain_ChooseNone" : "Vocabulary_SelectAll")));
        var anchor = new OutlinedButton(() => ToggleMoreMenu(key), enabled: sorting.ChosenCount > 0 && !sorting.IsSaving)
        {
            Modifier = Modifier.HeightIn(min: AndroidVisualTheme.ControlHeight).TestTag(key),
            Shape = Shape.RoundedCorners(AndroidVisualTheme.ControlRadius),
        };
        anchor.Add(new Text(sorting.ChosenCount == 0 ? Localize("Mountain_PutIn") : $"{Localize("Mountain_PutIn")} ({Number(sorting.ChosenCount)})"));
        var menu = PopupMenu(expanded: _moreMenu == key, onDismissRequest: CloseMoreMenu);
        foreach (var target in sorting.Targets)
            menu.Add(VocabularyMenuItem(target.Title, $"{key}.{target.Id}", !sorting.IsSaving, () => PutWordsIn(sorting, target)));
        return new FlowRow { Modifier.FillMaxWidth(), new Box { Modifier.Padding(end: 8), anchor, menu }, all };
    }

    private ComposableNode SortingWord(AndroidMountainSort sorting, NativeVocabularyEntry word, AndroidVisualPalette palette)
    {
        var tag = $"{MountainKey}.sorting.word.{word.Id}";
        var chosen = sorting.IsChosen(word.Id);
        return new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth().HeightIn(min: AndroidVisualTheme.ControlHeight).TestTag(tag)
                .Clickable(() => sorting.Choose(word.Id, !chosen))
                .ClearAndSetSemantics(semantics =>
                {
                    semantics.ContentDescription($"{word.TargetTerm}, {word.NativeTerm}");
                    semantics.Role(SemanticsRole.Checkbox);
                    semantics.ToggleableState(chosen);
                    semantics.OnClick(() => sorting.Choose(word.Id, !chosen));
                }),
            new Checkbox(@checked: chosen, onCheckedChange: value => sorting.Choose(word.Id, value), enabled: !sorting.IsSaving),
            new Column
            {
                Modifier.Weight(1f),
                StudyStrong(word.TargetTerm, palette, tag + ".term"),
                StudyCaption(word.NativeTerm, palette, tag + ".meaning"),
            },
        };
    }
}
