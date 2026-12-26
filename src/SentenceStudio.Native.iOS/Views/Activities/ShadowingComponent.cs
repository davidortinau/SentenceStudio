using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using CoreGraphics;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Controls;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.iOS.Views.Activities;

// The Shadowing page. Texts and automation IDs match the old head's ShadowingScreen: a scroll of
// cards on the page colour, the bar waveform, and the footer pinned above the bottom safe area.
internal sealed class ShadowingComponent : Component, IActivityPage
{
    private readonly ActivityHost _host;
    private readonly NativeShadowingPresenter _presenter;
    private NativeShadowingState _state = new(NativePhase.Loading);

    internal ShadowingComponent(ActivityHost host)
    {
        _host = host;
        _presenter = host.Services.GetRequiredService<NativeShadowingPresenter>();
        _presenter.StateChanged += OnStateChanged;
    }

    public string TitleKey => NativeShadowingText.Title;

    Component IActivityPage.Component => this;

    public async Task OpenAsync(NativeActivityLaunch launch, CancellationToken cancellationToken) =>
        _state = await _presenter.OpenAsync(launch, cancellationToken);

    public async Task ExitAsync(CancellationToken cancellationToken) =>
        _state = await _presenter.ExitAsync(cancellationToken);

    private static string Text(string key) => AppController.Text(key);

    private void OnStateChanged(NativeShadowingState state)
    {
        _state = state;
        _host.Publish();
    }

    private void Fire(Func<CancellationToken, Task<NativeShadowingState>> action) => _ = FireAsync(action);

    private async Task FireAsync(Func<CancellationToken, Task<NativeShadowingState>> action)
    {
        try
        {
            _state = await action(_host.Lifetime);
        }
        catch (OperationCanceledException) when (_host.Lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            _host.Logger?.LogError(ex, "Next Shadowing action failed.");
            _state = _state with { ErrorKey = NativeText.UnexpectedError };
        }
        _host.Publish();
    }

    protected override Element Body()
    {
        var state = _state;
        var style = _host.Style();
        var items = new List<Element>();
        var ready = state.Phase == NativePhase.Ready && state.Current is not null;
        switch (state.Phase)
        {
            case NativePhase.Idle:
            case NativePhase.Loading:
                // The text below is the visible label; a Title would show it a second time.
                items.Add(new Progress(NativeShadowingAccess.Loading) { Title = string.Empty,
                    AccessibilityText = Text(NativeShadowingText.Generating) });
                items.Add(style.Text("native.shadowing.loading.text", Text(NativeShadowingText.Generating),
                    TextRole.Body1, AppTextTone.Secondary));
                break;
            case NativePhase.Ready when state.Current is { } sentence:
                if (state.ErrorKey is { } error)
                    items.Add(style.Alert(NativeShadowingAccess.Error, Text(error), NativeMessageKind.Error,
                        compact: true, textRole: TextRole.Body2));
                items.Add(Card(state, sentence, style));
                if (state.ShowsWaveform)
                    items.Add(Waveform(state, style));
                if (state.AudioIssue != NativeShadowingAudioIssue.None)
                    items.Add(style.Alert(NativeShadowingAccess.AudioStatus, Text(
                            state.AudioIssue == NativeShadowingAudioIssue.Offline
                                ? NativeShadowingText.AudioOffline
                                : NativeShadowingText.AudioFailed),
                        NativeMessageKind.Error, compact: true, textRole: TextRole.Body2));
                break;
            default:
                // Empty, Blocked and Error offer only Go Back (source empty state).
                var empty = state.Phase == NativePhase.Empty;
                items.Add(style.Text(empty ? NativeShadowingAccess.Empty : NativeShadowingAccess.Error,
                    Text(state.ErrorKey ?? NativeShadowingText.NoSentences), TextRole.Body1,
                    AppTextTone.Secondary));
                items.Add(style.Button(NativeShadowingAccess.EmptyBack, Text(NativeShadowingText.GoBack),
                    _host.Exit, AppButtonRole.Secondary));
                break;
        }
        var content = new Surface("native.shadowing.content")
        {
            Spacing = LayoutMetrics.PageGap,
            FlexibleWidth = true,
            FrameAlignment = ready ? "leading" : "center",
            // Source: the empty stack is centred in the frame, but its items stay leading-aligned.
            Alignment = "leading",
            PaddingTop = 16,
                PaddingLeading = LayoutMetrics.PhoneGutter,
                PaddingTrailing = LayoutMetrics.PhoneGutter,
            PaddingBottom = 16,
            Children = [.. items],
        };
        var scroll = new Scroll(NativeShadowingAccess.Screen)
        {
            TitleDisplayMode = "inline",
            TabBarHidden = true,
            Title = Text(NativeShadowingText.Title),
            Padding = 0,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children = [content],
        };
        // Source: Views.BottomInset(page(scroll), Footer) when a sentence is shown. The root
        // stays the same BottomInset on every path; only Ready adds the pinned footer.
        return new AppBottomInset("native.shadowing.inset")
        {
            Spacing = 0,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children = ready ? [scroll, Footer(state, style)] : [scroll],
        };
    }

    // Source SentenceCard: the sentence in Display, the translation and notes in secondary, and
    // a plain Small secondary "Show/Hide translation" link, padded 24 in a card, centred.
    private Surface Card(NativeShadowingState state, NativeShadowingSentence sentence, AppStyle style)
    {
        var lines = new List<Element> { Sentence(state, sentence, style) };
        if (state.ShowTranslation && sentence.NativeText is { } translation)
            lines.Add(style.Text(NativeShadowingAccess.Translation, translation, TextRole.Body1,
                AppTextTone.Secondary));
        if (!string.IsNullOrWhiteSpace(sentence.PronunciationNotes))
            lines.Add(style.Text(NativeShadowingAccess.Pronunciation, sentence.PronunciationNotes,
                TextRole.Small, AppTextTone.Secondary));
        if (sentence.HasTranslation)
        {
            var label = $"{Text(state.ShowTranslation ? NativeShadowingText.Hide : NativeShadowingText.Show)} {Text(NativeShadowingText.Translation)}";
            lines.Add(new ActionButton(NativeShadowingAccess.TranslationToggle)
            {
                Style = "plain",
                MinHeight = LayoutMetrics.MinimumTouchHeight,
                Action = () => Fire(_presenter.ToggleTranslationAsync),
                Children = [style.Text(NativeShadowingAccess.TranslationToggle + ".label", label,
                    TextRole.Small, AppTextTone.Secondary)],
            });
        }
        var card = style.Card(NativeShadowingAccess.Card, [.. lines], padding: 24);
        return new Surface("native.shadowing.card.frame")
        {
            FlexibleWidth = true,
            FrameAlignment = "center",
            Children = [card],
        };
    }

    // With timings the sentence is its words, each a plain button: a tap seeks to it or picks the
    // section (TapWordAsync). Inside the section words are underlined and the rest dimmed, still
    // readable (the tertiary text tone); the word being spoken takes the accent color. Without timings it is one text.
    private Element Sentence(NativeShadowingState state, NativeShadowingSentence sentence, AppStyle style)
    {
        if (!state.HasWords || state.Words.Length == 0)
            return style.Text(NativeShadowingAccess.Target, sentence.TargetText, TextRole.Display);
        var spoken = state.SpokenWordIndex;
        var words = new Element[state.Words.Length];
        for (var index = 0; index < words.Length; index++)
        {
            var word = index;
            var inSection = state.IsWordInSection(index);
            var label = style.Text(NativeShadowingAccess.Word(index) + ".label", state.Words[index].Text,
                TextRole.Display, state.SectionOn && !inSection ? AppTextTone.Tertiary : AppTextTone.Body,
                underline: inSection, color: index == spoken ? style.Appearance.Accent : null);
            words[index] = new ActionButton(NativeShadowingAccess.Word(index))
            {
                Style = "plain",
                MinHeight = LayoutMetrics.MinimumTouchHeight,
                Action = () => Fire(token => _presenter.TapWordAsync(word, token)),
                // A plain button takes taps only on its glyphs; the whole word box is the target.
                Children = [((Element)label).ContentShape(Shape.Rectangle)],
            };
        }
        return AppFlowLayout.Make(NativeShadowingAccess.Target, WordSpacing, 0, words);
    }

    private const double WordSpacing = 10;

    // Source WaveformDisplay: 80 bars 60 high (Accent played, TertiaryText unplayed, spacing 2,
    // radius 1, at least 0.04), tap-to-seek, one adjustable element moved a tenth of the clip,
    // and the elapsed and total times in Caption2 under it, on a rounded SecondarySurface. The bars
    // are the clip's own heights once measured. With a section, bars outside A..B are dimmed and
    // the A and B markers drag; the Section, Loop and pause controls sit with the times.
    private Surface Waveform(NativeShadowingState state, AppStyle style) => new(NativeShadowingAccess.Waveform)
    {
        Spacing = 4,
        FlexibleWidth = true,
        Alignment = "leading",
        PaddingTop = 12,
        PaddingBottom = 12,
        PaddingLeading = 12,
        PaddingTrailing = 12,
        CornerRadius = 8,
        FillLight = AppColors.Track.Light,
        FillDark = AppColors.Track.Dark,
        Children =
        [
            new AppWaveform(NativeShadowingAccess.Seek)
            {
                Bars = [.. state.WaveformBars.Select(bar => (double)bar)],
                Position = state.Position,
                PlayedFrom = state.PlayedFrom,
                SectionStart = state.SectionOn ? state.SectionStart : null,
                SectionEnd = state.SectionOn ? state.SectionEnd : null,
                PlayedLight = AppColors.Accent.Light,
                PlayedDark = AppColors.Accent.Dark,
                UnplayedLight = AppColors.Tertiary.Light,
                UnplayedDark = AppColors.Tertiary.Dark,
                Height = 60,
                Spacing = 2,
                BarRadius = 1,
                MinimumBar = 0.04,
                Label = Text(NativeShadowingText.Position),
                ValueText = NativeShadowingWaveform.PositionValue(state),
                Seeked = fraction => Fire(token => _presenter.TapWaveformAsync(fraction, token)),
                WidthChanged = width => _waveformWidth = width,
                Start = Marker(state, start: true),
                End = Marker(state, start: false),
            },
            new CustomLayout("native.shadowing.waveform.times")
            {
                Layout = new ShadowingTimesLayout(8),
                Children =
                [
                    style.Text(NativeShadowingAccess.Elapsed,
                        NativeShadowingWaveform.FormatTime(state.Position * state.DurationSeconds),
                        TextRole.Caption2),
                    Controls(state, style),
                    style.Text(NativeShadowingAccess.Duration,
                        NativeShadowingWaveform.FormatTime(state.DurationSeconds), TextRole.Caption2),
                ],
            },
        ],
    };

    // Section, Loop and (while Loop is on) the pause between repeats, drawn like the speed buttons:
    // primary while on.
    private Element Controls(NativeShadowingState state, AppStyle style)
    {
        var range = $"{NativeShadowingWaveform.FormatTime(state.SectionStart * state.DurationSeconds)} \u2013 "
            + NativeShadowingWaveform.FormatTime(state.SectionEnd * state.DurationSeconds);
        var sectionLabel = state.SectionOn
            ? $"{Text(NativeShadowingText.Section)}, " + string.Format(CultureInfo.CurrentCulture,
                Text(NativeShadowingText.SectionRange),
                NativeShadowingWaveform.FormatTime(state.SectionStart * state.DurationSeconds),
                NativeShadowingWaveform.FormatTime(state.SectionEnd * state.DurationSeconds))
            : Text(NativeShadowingText.Section);
        var buttons = new List<Element>
        {
            style.Button(NativeShadowingAccess.Section, state.SectionOn ? range : Text(NativeShadowingText.Section),
                () => Fire(_presenter.ToggleSectionAsync),
                state.SectionOn ? AppButtonRole.Primary : AppButtonRole.Secondary,
                state.CanUseSection && !state.IsBuffering, compact: true, lineLimit: 1, customAvailability: true,
                symbol: state.SectionOn ? "xmark" : string.Empty, accessibilityText: sectionLabel,
                selected: state.SectionOn, textRole: TextRole.Caption1),
            style.Button(NativeShadowingAccess.Loop, Text(NativeShadowingText.Loop),
                () => Fire(_presenter.ToggleLoopAsync),
                state.LoopOn ? AppButtonRole.Primary : AppButtonRole.Secondary,
                !state.IsBuffering, compact: true, lineLimit: 1, customAvailability: true, symbol: "repeat",
                selected: state.LoopOn, textRole: TextRole.Caption1),
        };
        if (state.LoopOn)
            buttons.Add(style.Button(NativeShadowingAccess.LoopPause,
                string.Format(CultureInfo.CurrentCulture, Text(NativeShadowingText.SecondsShort),
                    FormatSeconds(state.LoopPauseSeconds)),
                () => Fire(_presenter.CycleLoopPauseAsync), AppButtonRole.Secondary, compact: true,
                lineLimit: 1, customAvailability: true,
                accessibilityText: $"{Text(NativeShadowingText.LoopPause)}, {SpokenSeconds(state.LoopPauseSeconds)}",
                textRole: TextRole.Caption1));
        // The times layout proposes the row its measured ideal width; fixed, no label is cut short of it.
        return new HStack(NativeShadowingAccess.Controls) { Spacing = 8, Children = [.. buttons] }.FixedSize();
    }

    private AppWaveformMarker Marker(NativeShadowingState state, bool start)
    {
        var fraction = start ? state.SectionStart : state.SectionEnd;
        return new AppWaveformMarker(
            start ? NativeShadowingAccess.SectionStart : NativeShadowingAccess.SectionEnd,
            start ? "A" : "B",
            Text(start ? NativeShadowingText.SectionStart : NativeShadowingText.SectionEnd),
            SpokenSeconds(fraction * state.DurationSeconds))
        {
            Dragged = points => DragMarker(start, fraction, points),
            DragEnded = () => _drag = null,
            // A screen-reader step goes to the next word edge with timings, else a tenth of a second.
            Adjusted = later => MoveMarker(start, (state.HasWords
                    ? ShadowingSectionRules.StepToWord(fraction, state.Words, start, later, state.DurationSeconds)
                    : null)
                ?? fraction + (later ? 1 : -1) * MarkerStepSeconds / Math.Max(state.DurationSeconds, MarkerStepSeconds)),
        };
    }

    private const double MarkerStepSeconds = 0.1;

    private double _waveformWidth;
    // The marker being dragged, its fraction when the drag began, and when the drag last moved.
    private (bool Start, double Origin, long At)? _drag;
    // A drag SwiftUI cancels never reports its end; a move after this long starts a new drag.
    private static readonly long DragIdleTicks = TimeSpan.FromMilliseconds(250).Ticks;
    private readonly object _dragGate = new();
    private (bool Start, double Fraction)? _dragTarget;
    private bool _dragging;

    private void DragMarker(bool start, double fraction, double points)
    {
        if (_waveformWidth <= 0)
            return;
        // The drag reports its distance from where it began, so keep the marker's fraction then.
        var now = DateTime.UtcNow.Ticks;
        var origin = _drag is { } drag && drag.Start == start && now - drag.At < DragIdleTicks
            ? drag.Origin : fraction;
        _drag = (start, origin, now);
        MoveMarker(start, origin + points / _waveformWidth);
    }

    // Drags send many moves; only the newest waits while one is applied, so moves stay in order.
    private void MoveMarker(bool start, double fraction)
    {
        lock (_dragGate)
        {
            _dragTarget = (start, fraction);
            if (_dragging)
                return;
            _dragging = true;
        }
        _ = ApplyMarkerMovesAsync();
    }

    private async Task ApplyMarkerMovesAsync()
    {
        while (true)
        {
            (bool Start, double Fraction) move;
            lock (_dragGate)
            {
                if (_dragTarget is not { } next)
                {
                    _dragging = false;
                    return;
                }
                move = next;
                _dragTarget = null;
            }
            await FireAsync(token => move.Start
                ? _presenter.SetSectionStartAsync(move.Fraction, token)
                : _presenter.SetSectionEndAsync(move.Fraction, token));
        }
    }

    private static string FormatSeconds(double seconds) =>
        seconds.ToString("0.#", CultureInfo.CurrentCulture);

    // Tenths cut, not rounded, as FormatTime shows them, so VoiceOver says what the button reads.
    private static string SpokenSeconds(double seconds)
    {
        var tenths = Math.Floor(Math.Max(seconds, 0) * 10 + 1e-9) / 10;
        return tenths == 1
            ? Text(NativeShadowingText.OneSecond)
            : string.Format(CultureInfo.CurrentCulture, Text(NativeShadowingText.Seconds), FormatSeconds(tenths));
    }

    // Source footer: secondary Prev and Next, the selected speed primary, an icon-only Play
    // (play.fill/pause.fill) on the primary fill, and "n / total" in Caption1 secondary, padded
    // 12 and the gutter on the page colour.
    private Surface Footer(NativeShadowingState state, AppStyle style)
    {
        var play = Text(state.IsPlaying ? NativeShadowingText.Pause : NativeShadowingText.Play);
        Element playButton = state.IsBuffering
            ? new Progress(NativeShadowingAccess.Play) { Title = string.Empty, AccessibilityText = Text(NativeShadowingText.Generating) }
            : style.Button(NativeShadowingAccess.Play, string.Empty, () => Fire(_presenter.TogglePlaybackAsync),
                compact: true, symbol: state.IsPlaying ? "pause.fill" : "play.fill", accessibilityText: play,
                imageScale: AppStyle.SourceImageScale, verticalPadding: 10, horizontalPadding: 18);
        // Source ShadowingScreen.Compact (:340): the text labels keep to one line.
        var previous = style.Button(NativeShadowingAccess.Previous, Text(NativeShadowingText.Previous),
            () => Fire(_presenter.PreviousAsync), AppButtonRole.Secondary, state.CanGoPrevious, compact: true,
            lineLimit: 1, customAvailability: true);
        var next = style.Button(NativeShadowingAccess.Next, Text(NativeShadowingText.Next),
            () => Fire(_presenter.NextAsync), AppButtonRole.Secondary, state.CanGoNext, compact: true,
            lineLimit: 1, customAvailability: true);
        var center = new Element[]
        {
            Speed(state, NativeShadowingSpeed.Slow, NativeShadowingText.Slow, NativeShadowingAccess.Slow),
            playButton,
            Speed(state, NativeShadowingSpeed.Normal, NativeShadowingText.Normal, NativeShadowingAccess.Normal),
        };
        // Source WithStackingWhenTooWide (issue 463): one row where Previous, the speeds around
        // Play, and Next fit at their own widths, one under another where they do not.
        return new Surface("native.shadowing.footer")
        {
            Spacing = 8,
            FlexibleWidth = true,
            FrameAlignment = "center",
            PaddingTop = 12,
            PaddingBottom = 12,
            PaddingLeading = LayoutMetrics.PhoneGutter,
            PaddingTrailing = LayoutMetrics.PhoneGutter,
            FillLight = AppColors.Page.Light,
            FillDark = AppColors.Page.Dark,
            Children =
            [
                new Surface("native.shadowing.footer.center")
                {
                    FlexibleWidth = true,
                    FrameAlignment = "center",
                    Children = [new AppFitStack("native.shadowing.footer.row")
                    {
                        Spacing = 8,
                        Children =
                        [
                            previous,
                            new Surface("native.shadowing.footer.speeds") { Axis = "horizontal", Spacing = 8, Children = center },
                            next,
                        ],
                    }],
                },
                new Surface("native.shadowing.footer.counter")
                {
                    FlexibleWidth = true,
                    FrameAlignment = "center",
                    Children = [style.Text(NativeShadowingAccess.Counter, $"{state.Index + 1} / {state.Count}",
                        TextRole.Caption1, AppTextTone.Secondary)],
                },
            ],
        };
    }

    private ActionButton Speed(NativeShadowingState state, float speed, string key, string id) =>
        _host.Style().Button(id, Text(key), () => Fire(token => _presenter.SetSpeedAsync(speed, token)),
            state.Speed == speed ? AppButtonRole.Primary : AppButtonRole.Secondary, !state.IsBuffering, compact: true,
            lineLimit: 1, customAvailability: true);

    public void Dispose()
    {
        _presenter.StateChanged -= OnStateChanged;
        _presenter.Dispose();
    }
}

/// <summary>
/// The elapsed time, the Shadowing controls and the total time on one row (controls centred) where
/// they fit, else the two times on a row and the controls centred under them.
/// </summary>
internal sealed record ShadowingTimesLayout(double Spacing) : Layout
{
    private static CGSize[] Ideal(LayoutSubviews subviews)
    {
        var sizes = new CGSize[subviews.Count];
        for (var index = 0; index < sizes.Length; index++)
            sizes[index] = subviews[index].SizeThatFits(ProposedViewSize.Unspecified);
        return sizes;
    }

    private bool FitsRow(double? width, CGSize[] sizes) =>
        width is not { } available
        || (double)sizes[0].Width + (double)sizes[1].Width + (double)sizes[2].Width + Spacing * 4 <= available;

    public override CGSize SizeThatFits(ProposedViewSize proposal, LayoutSubviews subviews)
    {
        var sizes = Ideal(subviews);
        var times = Math.Max((double)sizes[0].Height, (double)sizes[2].Height);
        var width = proposal.Width ?? (double)sizes[0].Width + (double)sizes[1].Width + (double)sizes[2].Width + Spacing * 4;
        return FitsRow(proposal.Width, sizes)
            ? new CGSize(width, Math.Max(times, (double)sizes[1].Height))
            : new CGSize(width, times + Spacing + (double)sizes[1].Height);
    }

    public override void PlaceSubviews(CGRect bounds, ProposedViewSize proposal, LayoutSubviews subviews)
    {
        var sizes = Ideal(subviews);
        double left = (double)bounds.X, top = (double)bounds.Y, width = (double)bounds.Width;
        var times = Math.Max((double)sizes[0].Height, (double)sizes[2].Height);
        if (FitsRow(width, sizes))
        {
            var height = Math.Max(times, (double)sizes[1].Height);
            var middle = top + height / 2;
            subviews[0].Place(new CGPoint(left, middle), UnitPoint.Leading, new ProposedViewSize(sizes[0]));
            subviews[1].Place(new CGPoint(left + width / 2, middle), UnitPoint.Center, new ProposedViewSize(sizes[1]));
            subviews[2].Place(new CGPoint(left + width, middle), UnitPoint.Trailing, new ProposedViewSize(sizes[2]));
            return;
        }
        subviews[0].Place(new CGPoint(left, top), UnitPoint.TopLeading, new ProposedViewSize(sizes[0]));
        subviews[2].Place(new CGPoint(left + width, top), UnitPoint.TopTrailing, new ProposedViewSize(sizes[2]));
        subviews[1].Place(new CGPoint(left + width / 2, top + times + Spacing), UnitPoint.Top,
            new ProposedViewSize(sizes[1]));
    }
}
