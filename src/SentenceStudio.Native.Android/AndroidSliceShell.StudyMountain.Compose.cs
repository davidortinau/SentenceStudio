using AndroidX.Compose;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Native;
using SentenceStudio.Native.Features.WordMountain;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Today's mountain on Study (<see cref="StudyMountain"/>): under the cards where they stand in a column, beside the header's text
/// where they are stacked, and only in the room those leave, so nothing moves for it. A tap opens the Library's
/// with these words lit.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private const string StudyMountainKey = StudyPrefix + ".mountain";

    /// <summary>The line "152 of 808" under it.</summary>
    private const int StudyMountainPartHeight = 26;

    private readonly AndroidMountainPicture _studyPicture = new();
    private readonly Dictionary<string, (double Width, double Height)> _studySizes = [];
    private StudyMountain? _studyMountain;

    /// <summary>
    /// How far which words have been marked and filled in. Kept here and not in the composition, which starts again when a notice over the
    /// header goes or a sync brings a new mountain of the same words.
    /// </summary>
    private (string Words, TimeSpan Elapsed) _studyFill = (string.Empty, TimeSpan.Zero);

    /// <summary>Moves when a measured part of Study has another size; only the mountain's place reads it.</summary>
    private readonly MutableState<int> _studyMeasured = new(0);

    /// <summary>The words follow Study's state: the focus, the plan, the language, and what a session changed.</summary>
    private void FollowStudyMountain()
    {
        if (_scope is null || _preview)
            return;
        if (_studyMountain is null)
        {
            var provider = _scope.ServiceProvider;
            _studyMountain = new StudyMountain(provider.GetRequiredService<IServiceScopeFactory>(), provider.GetRequiredService<DeviceUserScopeProvider>(),
                provider.GetRequiredService<IPreferencesService>(), provider.GetRequiredService<ILogger<StudyMountain>>());
            _studyMountain.Changed += OnMoreChanged;
        }
        var (mountain, state, owner) = (_studyMountain, Dashboard, HasDashboardOwner(Auth.UserId) ? Auth.UserId : null);
        RunMoreOnUi(() => mountain.FollowAsync(owner, state));
    }

    private void ResetStudyMountain()
    {
        _studyFill = (string.Empty, TimeSpan.Zero);
        _studyMountain?.Dispose();
        _studyMountain = null;
    }

    // ---- What its room depends on -------------------------------------------------------------

    /// <summary>
    /// Notes a part's size as it is drawn, as the facade has no <c>onSizeChanged</c>. The mountain then stands a
    /// frame later than the part; nothing else depends on it.
    /// </summary>
    private Modifier StudyMeasured(Modifier modifier, string part) => modifier.DrawBehind(scope =>
    {
        var size = (Math.Round(scope.Size.Width / WindowDensity, 1), Math.Round(scope.Size.Height / WindowDensity, 1));
        if (_studySizes.TryGetValue(part, out var last) && last == size)
            return;
        _studySizes[part] = size;
        activity.Window?.DecorView.Post(() => _studyMeasured.Value++);
    });

    private double StudyHeightOf(string part) => _studySizes.TryGetValue(part, out var size) ? size.Height : 0;

    /// <summary>The height from the cards' top to the end of the page as it stands unscrolled; 0 while it is not measured.</summary>
    private double StudyColumnHeight()
    {
        _ = _studyMeasured.Value;
        var (page, top) = (StudyHeightOf("page"), StudyHeightOf("top"));
        return page <= 0 || top <= 0 ? 0 : Math.Floor(page - 16 - SamFloatingBottomRoom(16) - top - 8);
    }

    // ---- Under the cards ----------------------------------------------------------------------

    /// <summary>
    /// The focus column with the mountain in what its cards leave. The column is as high as the page, and the
    /// mountain gets the rest in the same layout, so a card that opens takes its room back at once.
    /// </summary>
    /// <param name="besideActivities">The Activities card is beside it: the mountain stands level with its end.</param>
    private ComposableNode StudyFocusWithMountain(double width, bool besideActivities, AndroidVisualPalette palette) => new Composed(composer =>
    {
        var shows = _studyMountain is { HasWords: true };
        var height = shows ? StudyColumnHeight() : 0;
        var modifier = Modifier.Width((int)width).TestTag(StudyPrefix + ".focus");
        var column = new Column(Arrangement.SpacedBy(12)) { height > 0 ? modifier.HeightIn(min: (int)height) : modifier };
        foreach (var part in StudyFocusColumn(palette))
            column.Add(part);
        if (height <= 0)
            return column;
        var activities = besideActivities ? StudyHeightOf("activities") : height;
        column.Add(new BoxWithConstraints(room =>
        {
            // The cards end 12 over this room, and no lower than the activities or than the largest mountain it goes.
            var used = height - room.MaxHeight.Value - 12;
            var end = Math.Min(height, Math.Max(activities, used + NativeAdaptiveLayout.StudyMountainGap + width * 0.866));
            return NativeAdaptiveLayout.StudyMountainUnderCards(width, end, used) is { } place
                ? StudyMountainAt(place.Width, place.Height, end - used - 12 - place.Height, null, seenTo: 0, palette)
                : new Box();
        })
        {
            Modifier = Modifier.FillMaxWidth().Weight(1f),
        });
        return column;
    });

    // ---- Beside the header --------------------------------------------------------------------

    /// <summary>The header's text with the mountain at the other end of its row, over the page's empty side.</summary>
    private ComposableNode StudyHeaderWithMountain(ComposableNode text, double rowWidth, AndroidVisualPalette palette) => new Box
    {
        Modifier.FillMaxWidth(),
        text,
        new Composed(composer =>
        {
            _ = _studyMeasured.Value;
            if (_studyMountain is not { HasWords: true })
                return new Box();
            var lines = new List<StudyMountainRoom.Line>();
            var top = 0.0;
            foreach (var part in new[] { "language", "counts", "accuracy" })
            {
                if (!_studySizes.TryGetValue(part, out var size) || part != "language" && Dashboard.VocabSummary is null
                    || part == "accuracy" && !_studyAccuracyShown)
                    continue;
                // The counts keep 16 after each of them, which is the mountain's own gap.
                lines.Add(new(size.Width - (part == "counts" ? 16 : 0), top, top + size.Height));
                top += size.Height + 2;
            }
            if (StudyMountainRoom.BesideHeader(rowWidth, top - 2, WindowFontScale, lines) is not { } place)
                return new Box();
            // "808개 중 152개" can be wider than the mountain; beside the last line there is more room.
            var end = place.Top + place.Height;
            var beside = lines.Where(line => line.Bottom > end - StudyMountainPartHeight && line.Top < end).Select(line => line.Right).DefaultIfEmpty(0).Max();
            return StudyMountainAt(place.Width, place.Height, place.Top, place, seenTo: place.Top, palette, partWidth: rowWidth - beside - 8);
        }),
    };

    private bool _studyAccuracyShown;

    // ---- The mountain -------------------------------------------------------------------------

    /// <param name="beside">Its room beside the header, where a low one has no line under it; null under the cards.</param>
    /// <param name="partWidth">How wide the line under it can be, when that is more than its own width.</param>
    /// <param name="seenTo">It is on the screen while the page is scrolled no further than this.</param>
    private ComposableNode StudyMountainAt(double width, double height, double top, StudyMountainRoom.Beside? beside, double seenTo,
        AndroidVisualPalette palette, double partWidth = 0)
    {
        if (_studyMountain is not { } study || study.In(width, height) is not { } today)
            return new Box();
        var scale = Math.Max(1, WindowFontScale);
        var (isLow, tall) = (beside is { IsLow: true }, height);
        if (today.IsPart && !isLow)
        {
            tall = height - StudyMountainPartHeight * scale;
            if (study.In(width, tall) is not { } smaller)
                return new Box();
            today = smaller;
        }
        var said = !isLow || beside!.Free >= width + 110 * scale ? MountainWordsText.Part(today) : null;
        var picture = StudyMountainPicture(study, today, width, tall, seenTo, palette);
        ComposableNode? part = null;
        if (said is not null)
        {
            var line = StudyCaption(said, palette, StudyMountainKey + ".part");
            (line.MaxLines, line.Align) = (1, TextAlign.Center);
            line.Modifier = isLow ? Modifier.Padding(end: 8).TestTag(StudyMountainKey + ".part") : Modifier
                .WidthIn(min: (int)width, max: (int)Math.Max(width, partWidth)).TestTag(StudyMountainKey + ".part");
            part = line;
        }
        var spoken = MountainWordsText.SpokenToday(today);
        var place = (beside is null ? Modifier.Companion : Modifier.Align(Alignment.TopEnd)).Offset(new Dp(0), new Dp((float)top))
            .TestTag(StudyMountainKey).Clickable(OpenTodayOnMountain)
            .ClearAndSetSemantics(semantics =>
            {
                semantics.ContentDescription(spoken);
                semantics.Role(SemanticsRole.Button);
                semantics.OnClick(OpenTodayOnMountain);
            });
        return isLow ? new Row(Arrangement.SpacedBy(0), Alignment.Vertical.Bottom) { place, part, picture }
            : new Column(Arrangement.Top, Alignment.Horizontal.End) { place, picture, part };
    }

    /// <summary>
    /// The picture. What is new since this device last showed it comes in one after another, once, when the page is there to be
    /// seen: the marks of words practiced today, then the words that became known. With animations removed all is there at once.
    /// </summary>
    private ComposableNode StudyMountainPicture(StudyMountain study, TodaysMountain today, double width, double height, double seenTo,
        AndroidVisualPalette palette)
    {
        var steps = today.Steps(palette.Theme.IsDarkSurface);
        var moves = steps.Count > 0 && global::Android.Animation.ValueAnimator.AreAnimatorsEnabled();
        _studyPicture.Set(moves ? today.At(0, 0) : today.Mountain, MountainLight.All, width, height, palette, WindowDensity, today.Layout);
        var (size, tall) = (new Dp((float)width), new Dp((float)height));
        var still = new Box { Modifier.Size(size, tall).GraphicsLayer().DrawBehind(scope => _studyPicture.Draw(scope)) };
        if (steps.Count == 0)
            return still;
        return new Box
        {
            Modifier.Size(size, tall),
            still,
            new Composed(composer =>
            {
                var pace = new MountainFillPace(steps.Count);
                var words = $"{string.Join(',', today.Marking)}|{string.Join(',', today.Filling)}";
                var key = AndroidEffectKey.Of(words);
                if (_studyFill.Words != words)
                    _studyFill = (words, TimeSpan.Zero);
                var frames = composer.Remember(() => new MutableState<int>(0), key);
                composer.Effect(key, async cancellationToken =>
                {
                    TimeSpan? last = null;
                    while (moves && _studyFill.Elapsed < pace.Duration)
                    {
                        var now = await AndroidFrames.NextAsync(cancellationToken);
                        // It waits for the learner to look: in another app, under Sam, or further down on the page.
                        var isSeen = _inForeground && !IsSamPresented && _dashboardScroll.Value <= (seenTo + 24) * WindowDensity;
                        if (isSeen && last is { } before && now > before)
                            _studyFill.Elapsed += now - before;
                        last = isSeen ? now : null;
                        frames.Value++;
                    }
                    study.KeepFilled(today);
                    _studyFill = (string.Empty, TimeSpan.Zero);
                });
                return new Box
                {
                    Modifier.Size(size, tall).GraphicsLayer().DrawBehind(scope =>
                    {
                        _ = frames.Value;
                        var at = _studyFill.Elapsed;
                        if (moves)
                            _studyPicture.DrawSteps(scope, steps, step => pace.Size(step, at), pace.Begun(at), palette);
                    }),
                };
            }),
        };
    }
}
