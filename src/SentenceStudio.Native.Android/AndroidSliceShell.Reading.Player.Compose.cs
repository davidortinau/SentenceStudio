using System.Globalization;
using AndroidX.Compose;
using SentenceStudio.Native;

namespace SentenceStudio.Native.Android;

// The player (iOS ReadingComponent.Player): one rounded bar over the bottom of the text with
// previous line, play or pause, next line, the position as a count and a track, the mode and the
// speed. While the audio is prepared the count and track give way to a message. Scrolling on
// through the text folds it to its play button at the leading edge.
internal sealed partial class AndroidSliceShell
{
    private ComposableNode ReadingPlayer(NativeReadingState state, AndroidVisualPalette palette, bool wide,
        bool collapsed, int gutter)
    {
        var playLabel = Localize(state.IsPlaying ? NativeReadingText.Pause : NativeReadingText.Play);
        var play = new FilledIconButton(
            () => ReadingCommand((presenter, token) => presenter.TogglePlaybackAsync(token)),
            enabled: state.IsAudioLoaded)
        {
            Modifier = Modifier.Size(AndroidReadingLayout.MinimumTouchDp).TestTag(NativeReadingAccess.PlayPause)
                .Semantics(semantics => semantics.ContentDescription(playLabel)),
        };
        var glyph = state.IsPlaying ? new Icon(Resource.Drawable.ic_pause, null) : new Icon(Icons.Default.PlayArrow, null);
        glyph.Modifier = Modifier.Size(24);
        glyph.Tint = palette.OnPrimary;
        play.Add(glyph);
        var place = Modifier.Align(Alignment.BottomStart).Padding(start: gutter, end: gutter, bottom: 12);
        if (!collapsed)
            place = place.WidthIn(max: AndroidReadingLayout.TextMaxWidthDp - 2 * gutter).FillMaxWidth();
        var surface = new Surface
        {
            Shape = Shape.RoundedCorners(28),
            Color = palette.Elevated,
            Modifier = place.Border(1, palette.Border, 28).TestTag(NativeReadingAccess.Player),
        };
        if (collapsed)
        {
            surface.Add(new Box { Modifier.Padding(6), play });
            return surface;
        }
        var row = new Row(Arrangement.SpacedBy(wide ? 4 : 0), Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth().Padding(horizontal: wide ? 8 : 4, vertical: 6),
            ReadingIconButton(NativeReadingAccess.Previous, Localize(NativeReadingText.PreviousLine),
                new Icon(Resource.Drawable.ic_skip_previous, null),
                () => ReadingCommand((presenter, token) => presenter.PreviousSentenceAsync(token)),
                state.CanNavigate, palette.Text, palette),
            play,
            ReadingIconButton(NativeReadingAccess.Next, Localize(NativeReadingText.NextLine),
                new Icon(Resource.Drawable.ic_skip_next, null),
                () => ReadingCommand((presenter, token) => presenter.NextSentenceAsync(token)),
                state.CanNavigate, palette.Text, palette),
            ReadingPosition(state, palette),
            ReadingModeMenu(state, palette, compact: !wide),
            ReadingSpeedMenu(state, palette, compact: !wide),
        };
        surface.Add(row);
        return surface;
    }

    private ComposableNode ReadingPosition(NativeReadingState state, AndroidVisualPalette palette)
    {
        if (!state.IsAudioLoaded)
        {
            // Preparing, or the reason there is no audio; Play is off in both.
            var message = state.IsGeneratingAudio ? Localize(NativeReadingText.AudioPreparing)
                : state.AudioStatusKey is { } key
                    ? state.AudioStatusDetail is { } detail
                        ? string.Format(CultureInfo.CurrentCulture, Localize(key), detail) : Localize(key)
                    : string.Empty;
            var status = Body(message, palette, secondary: true,
                Modifier.Weight(1f).Padding(horizontal: 4).TestTag(state.IsGeneratingAudio
                    ? NativeReadingAccess.AudioPreparing : NativeReadingAccess.AudioStatus));
            status.FontSize = new Sp(AndroidVisualTheme.CaptionSize);
            status.MaxLines = 3;
            return status;
        }
        var spoken = state.PositionUnitIndex >= 0
            ? string.Format(CultureInfo.CurrentCulture, Localize(NativeReadingText.UnitPosition),
                state.PositionUnitIndex + 1, state.UnitCount)
            : state.UnitCounter;
        var counter = Body(state.UnitCounter, palette, secondary: true,
            Modifier.Padding(horizontal: 4).TestTag(NativeReadingAccess.UnitCounter)
                .Semantics(semantics => semantics.ContentDescription(spoken)));
        counter.FontSize = new Sp(AndroidVisualTheme.CaptionSize);
        counter.MaxLines = 1;
        var progress = Math.Max(state.PositionUnitIndex + 1, 0) / (float)Math.Max(state.UnitCount, 1);
        return new Row(Arrangement.SpacedBy(0), Alignment.Vertical.CenterVertically)
        {
            Modifier.Weight(1f),
            counter,
            new LinearProgressIndicator
            {
                Progress = progress,
                Color = palette.Primary,
                TrackColor = palette.Border,
                Modifier = Modifier.Weight(1f).WidthIn(min: 16).Height(4).Clip(2)
                    .TestTag(NativeReadingAccess.Progress)
                    .Semantics(semantics => semantics.ContentDescription(spoken)),
            },
        };
    }

    private ComposableNode ReadingModeMenu(NativeReadingState state, AndroidVisualPalette palette, bool compact)
    {
        var title = Localize(NativeReadingText.PlaybackMode);
        var options = new[]
        {
            (NativeReadingPlaybackMode.Continuous, Localize(NativeReadingText.ModeContinuous)),
            (NativeReadingPlaybackMode.LineByLine, Localize(NativeReadingText.ModeLineByLine)),
        };
        var chosen = options.First(option => option.Item1 == state.PlaybackMode).Item2;
        return ReadingMenu(NativeReadingAccess.Mode, title, chosen, _readingModeMenuOpen,
            open => Publish(() => _readingModeMenuOpen = open), palette, compact,
            [.. options.Select(option =>
            {
                var mode = option.Item1;
                return (option.Item2, $"{NativeReadingAccess.Mode}.{mode}", mode == state.PlaybackMode, (Action)(() =>
                {
                    if (mode != Reading.PlaybackMode)
                        ReadingCommand((presenter, token) => presenter.SetPlaybackModeAsync(mode, token));
                }));
            })]);
    }

    private ComposableNode ReadingSpeedMenu(NativeReadingState state, AndroidVisualPalette palette, bool compact)
    {
        var current = NativeReadingPresenter.PlaybackSpeeds.Contains(state.PlaybackSpeed) ? state.PlaybackSpeed : 1.0f;
        return ReadingMenu(NativeReadingAccess.Speed, Localize(NativeReadingText.PlaybackSpeed),
            AndroidReadingLayout.SpeedLabel(current), _readingSpeedMenuOpen,
            open => Publish(() => _readingSpeedMenuOpen = open), palette, compact,
            [.. NativeReadingPresenter.PlaybackSpeeds.Select(speed =>
            {
                var value = speed;
                return (AndroidReadingLayout.SpeedLabel(value), AndroidReadingLayout.SpeedTag(value), value == current,
                    (Action)(() =>
                    {
                        if (value != Reading.PlaybackSpeed)
                            ReadingCommand((presenter, token) => presenter.SetPlaybackSpeedAsync(value, token));
                    }));
            })]);
    }

    /// <summary>A text button showing the choice, with a menu of the choices (the chosen one checked).</summary>
    private static ComposableNode ReadingMenu(string tag, string title, string chosen, bool open,
        Action<bool> setOpen, AndroidVisualPalette palette, bool compact,
        (string Label, string Tag, bool Selected, Action Choose)[] options)
    {
        var button = new TextButton(() => setOpen(true))
        {
            Modifier = Modifier.HeightIn(min: AndroidReadingLayout.MinimumTouchDp).TestTag(tag)
                .Semantics(semantics => semantics.ContentDescription($"{title}, {chosen}")),
        };
        button.Add(new Text(chosen)
        {
            Color = palette.Text,
            FontSize = new Sp(compact ? 13 : 15),
            FontWeight = FontWeight.SemiBold,
            MaxLines = 1,
        });
        var menu = PopupMenu(expanded: open, onDismissRequest: () => setOpen(false));
        foreach (var option in options)
        {
            var choose = option.Choose;
            menu.Add(new DropdownMenuItem(new Text(option.Label), () =>
            {
                setOpen(false);
                choose();
            })
            {
                LeadingIcon = option.Selected
                    ? new Icon(Icons.Default.Check, null) { Modifier = Modifier.Size(20), Tint = palette.PrimaryText }
                    : new Box { Modifier.Size(20) },
                Modifier = Modifier.TestTag(option.Tag)
                    .Semantics(semantics => semantics.Selected(option.Selected)),
            });
        }
        return new Box { button, menu };
    }
}
