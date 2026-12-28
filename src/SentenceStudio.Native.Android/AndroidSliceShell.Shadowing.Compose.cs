using AndroidX.Compose;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Native;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Compose Shadowing (source Shadowing.razor; also plan type Listening): the
/// sentence card (its words can be tapped) with the translation link and
/// pronunciation notes, the clip's waveform with elapsed/total time, the A and B
/// markers and the Section, Loop and pause controls, and the footer (Prev, Slow,
/// Play/Pause, Normal, Next, n / total). The rules are docs/shadowing-section-loop.md.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private NativeShadowingPresenter? _shadowing;

    internal NativeShadowingState Shadowing { get; private set; } = new(NativePhase.Loading);

    private async Task OpenShadowingAsync(NativeActivityLaunch launch, CancellationToken cancellationToken)
    {
        if (ActivityServices is not { } services)
            return;
        var presenter = services.GetRequiredService<NativeShadowingPresenter>();
        presenter.StateChanged += OnShadowingChanged;
        _shadowing = presenter;
        Publish(() => Shadowing = new(NativePhase.Loading));
        await presenter.OpenAsync(launch, cancellationToken);
        // Audio preparation continues in the background: show the latest state, not the returned snapshot.
        Publish(() =>
        {
            if (ReferenceEquals(_shadowing, presenter))
                Shadowing = presenter.State;
        });
    }

    private async Task ExitShadowingAsync(CancellationToken cancellationToken)
    {
        if (_shadowing is { } presenter)
            await presenter.ExitAsync(cancellationToken);
    }

    private void ReleaseShadowing()
    {
        if (_shadowing is { } presenter)
        {
            presenter.StateChanged -= OnShadowingChanged;
            presenter.Dispose();
        }
        _shadowing = null;
    }

    private void OnShadowingChanged(NativeShadowingState state) =>
        Publish(() => Shadowing = state);

    /// <summary>Playback commands bypass the shell's busy gate so Back stays available while audio buffers.</summary>
    private void ShadowingCommand(
        Func<NativeShadowingPresenter, CancellationToken, Task<NativeShadowingState>> command)
    {
        if (_shadowing is not { } presenter)
            return;
        _ = RunShadowingAsync(presenter, command);
    }

    private async Task RunShadowingAsync(NativeShadowingPresenter presenter,
        Func<NativeShadowingPresenter, CancellationToken, Task<NativeShadowingState>> command)
    {
        try
        {
            await command(presenter, _lifetime.Token);
            Publish(() =>
            {
                if (ReferenceEquals(_shadowing, presenter))
                    Shadowing = presenter.State;
            });
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            ShowFailure(ex);
        }
    }

    private ComposableNode RenderShadowing(AndroidVisualPalette palette)
    {
        var state = Shadowing;
        var viewport = new Column(Arrangement.SpacedBy(12))
        {
            Modifier = Modifier.FillMaxWidth().Weight(1f)
                .VerticalScroll(_quizScroll)
                .Padding(horizontal: AndroidVisualTheme.PagePadding, vertical: 16)
                .TestTag(NativeShadowingAccess.Screen),
        };
        var ready = state.Phase == NativePhase.Ready && state.Current is not null;
        switch (state.Phase)
        {
            case NativePhase.Idle:
            case NativePhase.Loading:
                viewport.Add(new CircularProgressIndicator
                {
                    Modifier = Modifier.Size(28).TestTag(NativeShadowingAccess.Loading)
                });
                viewport.Add(Body(Localize(NativeShadowingText.Generating), palette, secondary: true));
                break;
            case NativePhase.Ready when state.Current is { } sentence:
                if (state.ErrorKey is { } error)
                    viewport.Add(StatusAlert(Localize(error), palette, error: true,
                        automationId: NativeShadowingAccess.Error));
                viewport.Add(ShadowingCard(sentence, state, palette));
                if (state.ShowsWaveform)
                    viewport.Add(ShadowingWaveform(state, palette));
                if (state.AudioIssue != NativeShadowingAudioIssue.None)
                    viewport.Add(StatusAlert(Localize(
                            state.AudioIssue == NativeShadowingAudioIssue.Offline
                                ? NativeShadowingText.AudioOffline : NativeShadowingText.AudioFailed),
                        palette, error: true, automationId: NativeShadowingAccess.AudioStatus));
                break;
            default:
                var empty = state.Phase == NativePhase.Empty;
                viewport.Add(StatusAlert(
                    Localize(state.ErrorKey ?? NativeShadowingText.NoSentences), palette,
                    error: !empty,
                    automationId: empty ? NativeShadowingAccess.Empty : NativeShadowingAccess.Error));
                viewport.Add(Action(Localize(NativeShadowingText.GoBack),
                    NativeShadowingAccess.EmptyBack, ExitActivity, !Busy.Value, primary: false));
                break;
        }

        var page = new Column
        {
            Modifier.FillMaxSize().TestTag("native.shadowing.page"),
            ScreenHeader(Localize(NativeShadowingText.Title), palette,
                back: true, backAutomationId: NativeShadowingAccess.Back),
            viewport,
        };
        if (ready)
            page.Add(ShadowingFooter(state, palette));
        return page;
    }

    private ComposableNode ShadowingCard(NativeShadowingSentence sentence,
        NativeShadowingState state, AndroidVisualPalette palette)
    {
        var children = new List<ComposableNode>
        {
            ShadowingSentence(sentence, state, palette),
        };
        if (state.ShowTranslation && sentence.NativeText is { } translation)
            children.Add(new Text(translation)
            {
                Modifier = Modifier.FillMaxWidth().TestTag(NativeShadowingAccess.Translation),
                Color = palette.SecondaryText,
                FontSize = new Sp(16),
                Align = TextAlign.Center,
            });
        if (!string.IsNullOrWhiteSpace(sentence.PronunciationNotes))
            children.Add(new Text(sentence.PronunciationNotes)
            {
                Modifier = Modifier.FillMaxWidth().TestTag(NativeShadowingAccess.Pronunciation),
                Color = palette.SecondaryText,
                FontSize = new Sp(13),
                Align = TextAlign.Center,
            });
        if (sentence.HasTranslation)
        {
            var label = $"{Localize(state.ShowTranslation ? NativeShadowingText.Hide : NativeShadowingText.Show)} {Localize(NativeShadowingText.Translation)}";
            var link = new TextButton(() => ShadowingCommand(
                (presenter, token) => presenter.ToggleTranslationAsync(token)))
            {
                Modifier = Modifier.TestTag(NativeShadowingAccess.TranslationToggle)
                    .Semantics(semantics => semantics.ContentDescription(label)),
            };
            link.Add(new Text(label) { Color = palette.SecondaryText, FontSize = new Sp(13) });
            // Centered without a scope-specific align modifier (no new R8 keep rule).
            children.Add(new Row(Arrangement.Center) { Modifier.FillMaxWidth(), link });
        }
        return Card(palette, NativeShadowingAccess.Card, [.. children]);
    }

    /// <summary>
    /// The sentence as its words, wrapped between words and centered as a block. With timings each
    /// word is a button (a tap seeks to it or picks the section): underlined in the section, dimmed
    /// but readable outside it, accent while spoken. Without timings it is one text to a screen
    /// reader, laid out the same, so nothing moves when the clip arrives.
    /// </summary>
    private ComposableNode ShadowingSentence(NativeShadowingSentence sentence,
        NativeShadowingState state, AndroidVisualPalette palette)
    {
        var tappable = state.HasWords;
        var words = tappable
            ? [.. state.Words.Select(word => word.Text)]
            : sentence.TargetText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var spoken = state.SpokenWordIndex;
        var sectionOn = state.SectionOn;
        var flow = new FlowRow
        {
            Modifier = tappable
                ? Modifier.TestTag(NativeShadowingAccess.Target)
                : Modifier.TestTag(NativeShadowingAccess.Target)
                    .ClearAndSetSemantics(sentence.TargetText),
        };
        for (var i = 0; i < words.Length; i++)
        {
            var index = i;
            var inSection = state.IsWordInSection(index);
            var modifier = Modifier.Companion;
            if (tappable)
            {
                var label = words[index];
                modifier = modifier.TestTag(NativeShadowingAccess.Word(index))
                    .Clickable(() => ShadowingCommand((presenter, token) => presenter.TapWordAsync(index, token)))
                    .Semantics(semantics =>
                    {
                        semantics.ContentDescription(label);
                        semantics.Role(SemanticsRole.Button);
                        // Without a section a word is a plain button, not an unselected one.
                        if (sectionOn)
                            semantics.Selected(inSection);
                    });
            }
            flow.Add(new Text(words[index])
            {
                Modifier = modifier.Padding(horizontal: 4),
                Color = index == spoken ? palette.Accent
                    : state.SectionOn && tappable && !inSection ? palette.TertiaryText : palette.Text,
                FontSize = new Sp(30),
                // The theme's body line height is shorter than this size: wrapped lines overlapped.
                // 48 also makes each word a full touch target.
                LineHeight = new Sp(48),
                FontWeight = FontWeight.SemiBold,
                Decoration = inSection ? TextDecoration.Underline : null,
                // Text without spaces is one piece that wraps inside itself.
                Align = TextAlign.Center,
            });
        }
        return new Column(Arrangement.Center, Alignment.Horizontal.CenterHorizontally)
        {
            Modifier.FillMaxWidth(),
            flow,
        };
    }

    /// <summary>Width of the waveform in pixels, written by the layout and read by the touch handlers (they are keyed once).</summary>
    private float _shadowingSeekWidthPixels;
    private float _shadowingDensity = 1f;

    // The bars start this far (dp) inside the waveform on each side.
    private const float ShadowingBarsInset = 4;
    private const float ShadowingMarkerWidth = 48;

    private float ShadowingBarsWidthPixels =>
        _shadowingSeekWidthPixels - 2 * ShadowingBarsInset * _shadowingDensity;

    /// <summary>
    /// Source WaveformDisplay: a touch anywhere on the bars moves the play head there, playing
    /// or paused; with a section, a touch outside it moves the nearer marker. The tap's x offset
    /// (pixels) over the bars' width (pixels) is the fraction of the clip.
    /// </summary>
    private void SeekShadowing(float x)
    {
        var fraction = NativeShadowingWaveform.FractionAt(
            x - ShadowingBarsInset * _shadowingDensity, ShadowingBarsWidthPixels);
        if (fraction is { } at)
            ShadowingCommand((presenter, token) => presenter.TapWaveformAsync(at, token));
    }

    /// <summary>
    /// A screen reader's adjustment of the bars (TalkBack's increase and decrease, or a set
    /// value): moves the play head to the value it names, a fraction of the clip.
    /// </summary>
    private bool AdjustShadowingPosition(float value)
    {
        if (!float.IsFinite(value))
            return false;
        ShadowingCommand((presenter, token) => presenter.SeekAsync(Math.Clamp(value, 0f, 1f), token));
        return true;
    }

    private NativeShadowingMarkerMoves? _shadowingMarkerMoves;

    private NativeShadowingMarkerMoves ShadowingMarkerMoves => _shadowingMarkerMoves ??= new((start, fraction) =>
        _shadowing is { } presenter
            ? RunShadowingAsync(presenter, (p, token) => start
                ? p.SetSectionStartAsync(fraction, token)
                : p.SetSectionEndAsync(fraction, token))
            : Task.CompletedTask);

    /// <summary>How far (pixels) the finger is from where each marker's drag began.</summary>
    private float _shadowingStartDragPixels;
    private float _shadowingEndDragPixels;

    private DraggableState? _shadowingStartDrag;
    private DraggableState? _shadowingEndDrag;

    private DraggableState ShadowingStartDrag =>
        _shadowingStartDrag ??= new(pixels => DragShadowingMarker(start: true, pixels));

    private DraggableState ShadowingEndDrag =>
        _shadowingEndDrag ??= new(pixels => DragShadowingMarker(start: false, pixels));

    private void DragShadowingMarker(bool start, float pixels)
    {
        ref var distance = ref start ? ref _shadowingStartDragPixels : ref _shadowingEndDragPixels;
        distance += pixels;
        if (ShadowingBarsWidthPixels > 0)
            ShadowingMarkerMoves.Drag(start, NativeShadowingControls.Marker(Shadowing, start),
                distance / ShadowingBarsWidthPixels);
    }

    /// <summary>The marker's next move begins a new drag from where the marker is.</summary>
    private void EndShadowingMarkerDrag(bool start)
    {
        (start ? ref _shadowingStartDragPixels : ref _shadowingEndDragPixels) = 0;
        ShadowingMarkerMoves.End(start);
    }

    /// <summary>TalkBack's increase or decrease names a value; the marker steps that way, by words when it can.</summary>
    private bool AdjustShadowingMarker(bool start, float value)
    {
        var state = Shadowing;
        var current = NativeShadowingControls.Marker(state, start);
        if (!state.SectionOn || !float.IsFinite(value) || Math.Abs(value - current) < 1e-4)
            return false;
        ShadowingMarkerMoves.Move(start, NativeShadowingControls.StepMarker(state, start, later: value > current));
        return true;
    }

    /// <summary>
    /// A or B: its letter over a line through the bars, in a 48 dp wide area that drags and that a
    /// screen reader adjusts. The two areas meet halfway when the markers are close, so each keeps its own side.
    /// </summary>
    private ComposableNode ShadowingMarker(NativeShadowingState state, bool start, float barsWidth,
        AndroidVisualPalette palette)
    {
        var (left, width, line) = NativeShadowingWaveform.MarkerArea(
            state.SectionStart, state.SectionEnd, start, barsWidth, ShadowingBarsInset, ShadowingMarkerWidth);
        var label = NativeShadowingControls.MarkerLabel(start, Localize);
        var value = NativeShadowingControls.MarkerValue(state, start, Localize);
        return new Box
        {
            Modifier.Offset(x: left).Width(width).Height(ShadowingWaveformHeight)
                // Sideways only, so a vertical swipe that begins on a marker still scrolls the page.
                // Draggable does not say when a drag begins; the press before it does.
                .Draggable(start ? ShadowingStartDrag : ShadowingEndDrag, AndroidX.Compose.Orientation.Horizontal)
                .DetectTapGestures(onPress: _ => EndShadowingMarkerDrag(start),
                    key: start ? "shadowing-marker-start" : "shadowing-marker-end")
                .TestTag(start ? NativeShadowingAccess.SectionStart : NativeShadowingAccess.SectionEnd)
                // Replaces the letter's own semantics: one adjustable control with the name on it.
                .ClearAndSetSemantics(semantics =>
                {
                    semantics.ContentDescription(label);
                    semantics.StateDescription(value);
                    semantics.Progress((float)Math.Clamp(NativeShadowingControls.Marker(state, start), 0, 1),
                        new FloatRange(0f, 1f), at => AdjustShadowingMarker(start, at),
                        NativeShadowingWaveform.AdjustStepCount);
                }),
            new Box
            {
                Modifier = Modifier.Offset(x: line - 1).Padding(top: 14).Width(2)
                    .Height(ShadowingWaveformHeight - 14).Background(palette.Accent),
            },
            new Text(start ? "A" : "B")
            {
                Modifier = Modifier.Offset(x: line - 4),
                Color = palette.Accent,
                FontSize = new Sp(11),
                LineHeight = new Sp(13),
            },
        };
    }

    private const int ShadowingWaveformHeight = 60;

    private ComposableNode ShadowingWaveform(NativeShadowingState state,
        AndroidVisualPalette palette)
    {
        var elapsed = NativeShadowingWaveform.FormatTime(state.Position * state.DurationSeconds);
        var total = NativeShadowingWaveform.FormatTime(state.DurationSeconds);
        var seekLabel = Localize(NativeShadowingText.Position);
        var seekValue = NativeShadowingWaveform.PositionValue(state);
        var bars = new BoxWithConstraints(layout =>
        {
            var density = activity.Resources?.DisplayMetrics?.Density ?? 1f;
            if (!float.IsFinite(density) || density <= 0)
                density = 1f;
            _shadowingDensity = density;
            _shadowingSeekWidthPixels = layout.MaxWidth.Value * density;
            var heights = state.WaveformBars;
            var row = new Row(Arrangement.SpacedBy(2), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxSize().Padding(horizontal: ShadowingBarsInset),
            };
            for (var i = 0; i < heights.Length; i++)
            {
                var outside = state.SectionOn && !ShadowingSectionRules.IsBarInSection(
                    i, heights.Length, state.SectionStart, state.SectionEnd);
                row.Add(new Box
                {
                    Modifier = Modifier.Weight(1f)
                        .Height((int)Math.Max(2, heights[i] * ShadowingWaveformHeight))
                        .Alpha(outside ? 0.35f : 1f)
                        .Clip(1)
                        .Background(ShadowingSectionRules.IsBarPlayed(i, heights.Length, state.PlayedFrom, state.Position)
                            ? palette.Accent : palette.TertiaryText)
                });
            }
            if (!state.SectionOn)
                return row;
            var barsWidth = layout.MaxWidth.Value - 2 * ShadowingBarsInset;
            return new Box
            {
                Modifier.FillMaxSize(),
                row,
                ShadowingMarker(state, start: true, barsWidth, palette),
                ShadowingMarker(state, start: false, barsWidth, palette),
            };
        })
        {
            Modifier = Modifier.FillMaxWidth().Height(ShadowingWaveformHeight)
                .DetectTapGestures(onTap: location => SeekShadowing(location.X), key: "shadowing-seek")
                .TestTag(NativeShadowingAccess.Seek)
                .Semantics(semantics =>
                {
                    // One adjustable control to a screen reader: name, current value, range and
                    // the set-progress action (the facade keeps these members for R8).
                    semantics.ContentDescription(seekLabel);
                    semantics.StateDescription(seekValue);
                    semantics.Progress((float)Math.Clamp(state.Position, 0, 1), new FloatRange(0f, 1f),
                        AdjustShadowingPosition, NativeShadowingWaveform.AdjustStepCount);
                }),
        };
        var surface = new Surface
        {
            Modifier = Modifier.FillMaxWidth().TestTag(NativeShadowingAccess.Waveform)
                .Semantics(semantics => semantics.ContentDescription($"{elapsed} / {total}")),
            Shape = Shape.RoundedCorners(AndroidVisualTheme.ControlRadius),
            Color = palette.Elevated,
        };
        surface.Add(new Column(Arrangement.SpacedBy(4))
        {
            Modifier.FillMaxWidth().Padding(12),
            bars,
            new Row(Arrangement.SpaceBetween, Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth(),
                new Text(elapsed)
                {
                    Modifier = Modifier.TestTag(NativeShadowingAccess.Elapsed),
                    Color = palette.SecondaryText,
                    FontSize = new Sp(AndroidVisualTheme.CaptionSize),
                },
                new Text(total)
                {
                    Modifier = Modifier.TestTag(NativeShadowingAccess.Duration),
                    Color = palette.SecondaryText,
                    FontSize = new Sp(AndroidVisualTheme.CaptionSize),
                },
            },
            ShadowingControls(state, palette),
        });
        return surface;
    }

    /// <summary>Section, Loop and, while Loop is on, the pause between repeats; primary while on.</summary>
    private ComposableNode ShadowingControls(NativeShadowingState state, AndroidVisualPalette palette)
    {
        ComposableNode Control(string label, string spoken, string tag, bool on, bool enabled, Action command,
            Icon? icon = null, bool selectable = true)
        {
            var color = on ? palette.OnPrimary : palette.Text;
            var content = new Row(Arrangement.SpacedBy(6), Alignment.Vertical.CenterVertically)
            {
                Modifier.Align(Alignment.Center),
            };
            if (icon is not null)
            {
                icon.Modifier = Modifier.Size(16);
                icon.Tint = color;
                content.Add(icon);
            }
            content.Add(new Text(label) { Color = color, FontSize = new Sp(13), MaxLines = 1 });
            return ShadowingTile(content, tag, spoken, on, enabled, command, selectable, palette);
        }

        var flow = new FlowRow
        {
            Modifier = Modifier.TestTag(NativeShadowingAccess.Controls),
        };
        flow.Add(Control(
            state.SectionOn ? NativeShadowingControls.SectionRange(state) : Localize(NativeShadowingText.Section),
            NativeShadowingControls.SectionLabel(state, Localize), NativeShadowingAccess.Section,
            state.SectionOn, state.CanUseSection && !state.IsBuffering,
            () => ShadowingCommand((p, t) => p.ToggleSectionAsync(t)),
            state.SectionOn ? new Icon(Icons.Default.Close, null) : null));
        var loop = Localize(NativeShadowingText.Loop);
        flow.Add(Control(loop, loop, NativeShadowingAccess.Loop, state.LoopOn, !state.IsBuffering,
            () => ShadowingCommand((p, t) => p.ToggleLoopAsync(t)), new Icon(Resource.Drawable.ic_repeat, null)));
        if (state.LoopOn)
            flow.Add(Control(NativeShadowingControls.PauseChip(state, Localize),
                NativeShadowingControls.PauseLabel(state, Localize), NativeShadowingAccess.LoopPause,
                false, true, () => ShadowingCommand((p, t) => p.CycleLoopPauseAsync(t)), selectable: false));
        return new Column(Arrangement.Center, Alignment.Horizontal.CenterHorizontally)
        {
            Modifier.FillMaxWidth(),
            flow,
        };
    }

    // Source .btn-sm: compact tiles built from the same kept members as the
    // Matching tiles (Surface, Border, Clickable, Semantics), because the
    // Material Button's 24 dp content padding clips five labels on a phone.
    private static ComposableNode ShadowingTile(ComposableNode content, string tag, string label, bool primary,
        bool enabled, Action command, bool selectable, AndroidVisualPalette palette)
    {
        var modifier = Modifier.Padding(horizontal: 3, vertical: 3).HeightIn(min: AndroidVisualTheme.ControlHeight)
            .Alpha(enabled ? 1f : 0.38f)
            .Border(1, primary ? palette.Primary : palette.Border, AndroidVisualTheme.ControlRadius)
            .TestTag(tag);
        modifier = enabled
            ? modifier.Clickable(command).Semantics(semantics =>
            {
                semantics.ContentDescription(label);
                semantics.Role(SemanticsRole.Button);
                if (selectable)
                    semantics.Selected(primary);
            })
            : modifier.Semantics(semantics =>
            {
                semantics.ContentDescription(label);
                if (selectable)
                    semantics.Selected(primary);
            });
        var surface = new Surface
        {
            Modifier = modifier,
            Shape = Shape.RoundedCorners(AndroidVisualTheme.ControlRadius),
            Color = primary ? palette.Primary : palette.Background,
        };
        surface.Add(new Box { Modifier.HeightIn(min: AndroidVisualTheme.ControlHeight).Padding(horizontal: 12), content });
        return surface;
    }

    private ComposableNode ShadowingFooter(NativeShadowingState state, AndroidVisualPalette palette)
    {
        ComposableNode Tile(ComposableNode content, string tag, string label, bool primary,
            bool enabled, Action command, bool selectable) =>
            ShadowingTile(content, tag, label, primary, enabled, command, selectable, palette);

        ComposableNode Small(string label, string tag, bool primary, bool enabled, Action command,
            bool selectable = false) =>
            Tile(new Text(label)
            {
                Modifier = Modifier.Align(Alignment.Center),
                Color = primary ? palette.OnPrimary : palette.Text,
                FontSize = new Sp(14),
                MaxLines = 1,
            }, tag, label, primary, enabled, command, selectable);

        var playLabel = Localize(state.IsPlaying ? NativeShadowingText.Pause : NativeShadowingText.Play);
        ComposableNode playContent = state.IsBuffering
            ? new CircularProgressIndicator { Modifier = Modifier.Size(20).Align(Alignment.Center) }
            : state.IsPlaying
                // Material core icons have no Pause glyph: two bars.
                ? new Row(Arrangement.SpacedBy(4), Alignment.Vertical.CenterVertically)
                {
                    Modifier.Align(Alignment.Center),
                    new Box { Modifier = Modifier.Width(5).Height(18).Background(palette.OnPrimary) },
                    new Box { Modifier = Modifier.Width(5).Height(18).Background(palette.OnPrimary) },
                }
                : new Icon(Icons.Default.PlayArrow, null)
                {
                    Modifier = Modifier.Size(24).Align(Alignment.Center),
                    Tint = palette.OnPrimary,
                };
        var play = Tile(playContent, NativeShadowingAccess.Play, playLabel, true,
            !state.IsBuffering,
            () => ShadowingCommand((presenter, token) => presenter.TogglePlaybackAsync(token)),
            selectable: false);

        // Wraps at large text sizes, where one row cut Next off.
        var row = new FlowRow
        {
            Small(Localize(NativeShadowingText.Previous), NativeShadowingAccess.Previous, false,
                state.CanGoPrevious, () => ShadowingCommand((p, t) => p.PreviousAsync(t))),
            Small(Localize(NativeShadowingText.Slow), NativeShadowingAccess.Slow,
                state.Speed == NativeShadowingSpeed.Slow, !state.IsBuffering,
                () => ShadowingCommand((p, t) => p.SetSpeedAsync(NativeShadowingSpeed.Slow, t)), true),
            play,
            Small(Localize(NativeShadowingText.Normal), NativeShadowingAccess.Normal,
                state.Speed == NativeShadowingSpeed.Normal, !state.IsBuffering,
                () => ShadowingCommand((p, t) => p.SetSpeedAsync(NativeShadowingSpeed.Normal, t)), true),
            Small(Localize(NativeShadowingText.Next), NativeShadowingAccess.Next, false,
                state.CanGoNext, () => ShadowingCommand((p, t) => p.NextAsync(t))),
        };
        return new Column(Arrangement.SpacedBy(6), Alignment.Horizontal.CenterHorizontally)
        {
            Modifier.FillMaxWidth().Background(palette.Background)
                .Padding(horizontal: AndroidVisualTheme.PagePadding, vertical: 10),
            row,
            new Text($"{state.Index + 1} / {state.Count}")
            {
                Modifier = Modifier.TestTag(NativeShadowingAccess.Counter),
                Color = palette.SecondaryText,
                FontSize = new Sp(AndroidVisualTheme.CaptionSize),
            },
        };
    }
}
