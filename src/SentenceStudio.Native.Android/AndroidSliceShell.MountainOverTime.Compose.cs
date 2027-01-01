using AndroidX.Compose;
using SentenceStudio.Native;
using SentenceStudio.Native.Features.WordMountain;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The mountain over time in Compose, in the place of the other two views and as large: the picture, the counts
/// and the month over it, and under it the caption, the player and the graph, which is the slider.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private const string OverTimeKey = MountainKey + ".time";

    /// <summary>The dates under the graph; all other text is <see cref="AndroidVisualTheme.ReadableText"/> or more.</summary>
    private const int GraphDateSize = 15;

    /// <summary>From here the player stands in one row with the caption, and the month is written out.</summary>
    private bool IsOverTimeWide(double width) => width >= 460 * Math.Max(1, WindowFontScale);

    private ComposableNode OverTimePicture(MountainPlayer player, double width, double height, AndroidVisualPalette palette)
    {
        _mountainFilm.Set(player.Timeline, width, height, palette, WindowDensity);
        var moves = global::Android.Animation.ValueAnimator.AreAnimatorsEnabled();
        var (size, tall) = (new Dp((float)width), new Dp((float)height));
        return new Box
        {
            Modifier.Size(size, tall).TestTag(OverTimeKey + ".picture")
                .Semantics(semantics => semantics.ContentDescription(MountainWordsText.OverTime)),
            new Box
            {
                // Not quite opaque, so that Android keeps what is drawn as a picture of its own and the thousands of
                // dots are not drawn again in each frame in which a few grow. The facade has no compositing strategy.
                Modifier.Size(size, tall).GraphicsLayer(alpha: 0.998f).DrawBehind(scope =>
                {
                    _ = _mountainWeeks.Value;
                    _mountainFilm.Show(player.Week);
                    _mountainFilm.DrawStill(scope.NativeCanvas);
                }),
            },
            new Box
            {
                Modifier.Size(size, tall).GraphicsLayer().DrawBehind(scope =>
                {
                    _ = _mountainFrames.Value;
                    _mountainFilm.Show(player.Week);
                    _mountainFilm.DrawChanged(scope.NativeCanvas, moves ? (float)player.Grown : 1);
                }),
            },
        };
    }

    private ComposableNode OverTimeCounts(MountainPlayer player, double width, AndroidVisualPalette palette, int size) => new Composed(composer =>
    {
        _ = _mountainWeeks.Value;
        var week = player.Timeline.Weeks[player.Week];
        return MountainCounts(week.Met, week.Known, size > CountInRow ? MountainWordsText.Month(player.Timeline, player.Week, isShort: !IsOverTimeWide(width)) : null,
            palette, size, OverTimeKey);
    });

    /// <summary>Under the picture while "Over time" is chosen and there is none: why, or null while it is read.</summary>
    private ComposableNode? OverTimeInstead(MountainBrowser browser, AndroidVisualPalette palette)
    {
        if (!browser.IsOverTime)
            return null;
        if (browser.OverTimeFailed)
            return new Column(Arrangement.SpacedBy(8))
            {
                Modifier.FillMaxWidth(),
                StatusAlert(MountainWordsText.OverTimeFailed, palette, error: true, automationId: OverTimeKey + ".failed"),
                Action(Localize("Common_Retry"), OverTimeKey + ".retry", RetryOverTime, true, primary: false, fillWidth: false),
            };
        return browser.IsOverTimeLater
            ? Body(MountainWordsText.OverTimeLater(browser.OverTimeFrom, new PlanDateContext(TimeZoneInfo.Local).UserLocalDate), palette,
                modifier: Modifier.TestTag(OverTimeKey + ".later")) : null;
    }

    // ---- Under the picture --------------------------------------------------------------------

    private ComposableNode OverTimeControls(MountainPlayer player, AndroidX.Compose.ScrollState scroll, double width, AndroidVisualPalette palette)
    {
        _ = _mountainWeeks.Value;
        var text = MountainWordsText;
        var caption = text.Caption(player.Timeline, player.Week);
        var title = StudyStrong(caption.Title, palette, OverTimeKey + ".caption.title");
        // Room for three lines, so that the graph does not move from week to week.
        var room = (int)(74 * Math.Max(1, WindowFontScale));
        var words = new Column(Arrangement.Center) { title, StudyCaption(caption.Detail, palette, OverTimeKey + ".caption.detail") };
        var glyph = player.IsPlaying ? new Icon(Resource.Drawable.ic_pause, null) : new Icon(Icons.Default.PlayArrow, null);
        (glyph.Modifier, glyph.Tint) = (Modifier.Size(28), palette.OnPrimary);
        var name = player.IsPlaying ? text.Pause : text.Play;
        var play = FilledIcon(() => PlayOverTime(player), true, Modifier.Size(52).TestTag(OverTimeKey + ".play")
            .Semantics(semantics => semantics.ContentDescription(name)), glyph);
        var previous = MountainIconButton(text.PreviousMoment, OverTimeKey + ".previous", () => StepOverTime(player, own => own.ToMoment(-1)),
            new Icon(Resource.Drawable.ic_skip_previous, null), palette);
        var next = MountainIconButton(text.NextMoment, OverTimeKey + ".next", () => StepOverTime(player, own => own.ToMoment(1)),
            new Icon(Resource.Drawable.ic_skip_next, null), palette);
        var speed = new OutlinedButton(() => StepOverTime(player, own => own.ChangeSpeed()), enabled: true)
        {
            Modifier = Modifier.HeightIn(min: AndroidVisualTheme.ControlHeight).TestTag(OverTimeKey + ".speed")
                .Semantics(semantics => semantics.ContentDescription(text.Speed(player.Speed))),
            ContentPadding = new PaddingValues(12, 8),
        };
        speed.Add(new Text($"{player.Speed}\u00d7") { Color = palette.Text });
        var part = new Column(Arrangement.SpacedBy(8)) { Modifier.FillMaxWidth().TestTag(OverTimeKey) };
        if (IsOverTimeWide(width))
        {
            words.Modifier = Modifier.Weight(1f).HeightIn(min: room).TestTag(OverTimeKey + ".caption");
            part.Add(new Row(Arrangement.SpacedBy(4), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth(), play, new Spacer(Modifier.Width(8)), words, previous, next, speed,
            });
            part.Add(OverTimeGraph(player, scroll, width, palette));
            return part;
        }
        var buttons = new Box
        {
            Modifier.FillMaxWidth(),
            new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically) { Modifier.Align(Alignment.Center), previous, play, next },
            new Box { Modifier.Align(Alignment.CenterEnd), speed },
        };
        // In large text the page scrolls: the buttons come first, where the picture is still seen, and the month
        // stands here, as the corner of the picture has no room for it.
        var isLarge = width / 2 <= 158 * Math.Max(1, WindowFontScale);
        if (isLarge)
        {
            part.Add(buttons);
            part.Add(StudyStrong(text.Month(player.Timeline, player.Week), palette, OverTimeKey + ".month", palette.PrimaryText));
        }
        words.Modifier = Modifier.FillMaxWidth().TestTag(OverTimeKey + ".caption");
        part.Add(new Box { Modifier.FillMaxWidth().HeightIn(min: room), words });
        part.Add(OverTimeGraph(player, scroll, width, palette));
        if (!isLarge)
            part.Add(buttons);
        return part;
    }

    /// <summary>
    /// Words met and known, week by week, with the moments on the line: a touch or a drag goes to a week. To
    /// TalkBack it is one slider, whose step is a week.
    /// </summary>
    private ComposableNode OverTimeGraph(MountainPlayer player, AndroidX.Compose.ScrollState scroll, double width, AndroidVisualPalette palette)
    {
        var timeline = player.Timeline;
        var text = MountainWordsText;
        var graph = _mountainGraph.Set(timeline, width, palette, WindowDensity);
        void Go(int week)
        {
            if (week != player.Week || player.IsPlaying)
                StepOverTime(player, own => own.Go(week));
        }
        var dates = new Box { Modifier.FillMaxWidth() };
        var weeks = graph.Dates(GraphDateSize * Math.Max(1, WindowFontScale));
        var between = weeks.Count > 1 ? (int)(width / (weeks.Count - 1)) : (int)width;
        foreach (var week in weeks)
        {
            var date = StudyCaption(text.GraphDate(timeline, week), palette, $"{OverTimeKey}.date.{week}");
            (date.FontSize, date.MaxLines, date.Overflow) = (new Sp(GraphDateSize), 1, TextOverflow.Visible);
            // Under its own week; the ends keep inside.
            var (isFirst, isLast) = (week == 0 && weeks.Count > 1, week == timeline.Last);
            date.Modifier = isFirst ? Modifier.Align(Alignment.TopStart) : isLast ? Modifier.Align(Alignment.TopEnd)
                : Modifier.Offset(new Dp((float)(graph.X(week) - between / 2.0)), new Dp(0)).Width(between);
            if (!isFirst && !isLast)
                date.Align = TextAlign.Center;
            dates.Add(date);
        }
        ComposableNode Name(string name, bool isLine)
        {
            return new Row(Arrangement.SpacedBy(6), Alignment.Vertical.CenterVertically)
            {
                new Box
                {
                    Modifier.Size(16, isLine ? 3 : 12).Background(isLine ? palette.Text : palette.Primary),
                },
                StudyCaption(name, palette, OverTimeKey + (isLine ? ".legend.met" : ".legend.known")),
            };
        }
        var shown = player.Week;
        return new Composed(composer =>
        {
            var scrolls = scroll.MaxValue > 0;
            var across = composer.Remember(() => new AndroidPositionDrag(acrossOnly: true, (x, _) => Go(graph.WeekAt(x / WindowDensity))), timeline.GetHashCode(), width);
            var freely = composer.Remember(() => new AndroidPositionDrag(acrossOnly: false, (x, _) => Go(graph.WeekAt(x / WindowDensity))), timeline.GetHashCode(), width);
            return new Column(Arrangement.SpacedBy(2))
            {
                Modifier.FillMaxWidth().TestTag(OverTimeKey + ".slider")
                    .ClearAndSetSemantics(semantics =>
                    {
                        semantics.ContentDescription(text.OverTime);
                        semantics.StateDescription(text.SpokenWeek(timeline, shown));
                        semantics.Progress(shown, new FloatRange(0, timeline.Last), to =>
                        {
                            Go((int)Math.Round(to));
                            return true;
                        }, steps: Math.Max(0, timeline.Last - 1));
                    })
                    .DetectTapGestures(onTap: at => Go(graph.WeekAt(at.X / WindowDensity)), key: AndroidEffectKey.Of(timeline, width))
                    .PointerInput(scrolls ? across : freely, key: AndroidEffectKey.Of(scrolls, timeline, width)),
                new Row(Arrangement.SpacedBy(16)) { Modifier.Padding(start: 11), Name(text.Legend.Met, true), Name(text.Legend.Known, false) },
                new Box
                {
                    Modifier.FillMaxWidth().Height((int)AndroidMountainGraph.Height).DrawBehind(scope => _mountainGraph.Draw(scope.NativeCanvas, shown)),
                },
                dates,
            };
        });
    }
}
