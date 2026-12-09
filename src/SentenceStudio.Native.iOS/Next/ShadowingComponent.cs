using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Next;

// The Shadowing page. Texts and automation IDs match the old head's ShadowingScreen: a scroll of
// cards on the page colour, the bar waveform, and the footer pinned above the bottom safe area.
internal sealed class ShadowingComponent : Component, INextActivity
{
    private readonly NextActivityHost _host;
    private readonly NativeShadowingPresenter _presenter;
    private NativeShadowingState _state = new(NativePhase.Loading);

    internal ShadowingComponent(NextActivityHost host)
    {
        _host = host;
        _presenter = host.Services.GetRequiredService<NativeShadowingPresenter>();
        _presenter.StateChanged += OnStateChanged;
    }

    public string TitleKey => NativeShadowingText.Title;

    Component INextActivity.Component => this;

    public async Task OpenAsync(NativeActivityLaunch launch, CancellationToken cancellationToken) =>
        _state = await _presenter.OpenAsync(launch, cancellationToken);

    public async Task ExitAsync(CancellationToken cancellationToken) =>
        _state = await _presenter.ExitAsync(cancellationToken);

    private static string Text(string key) => NextApplicationController.Text(key);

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
                    SourceTextRole.Body1, NextTextTone.Secondary));
                break;
            case NativePhase.Ready when state.Current is { } sentence:
                if (state.ErrorKey is { } error)
                    items.Add(style.Alert(NativeShadowingAccess.Error, Text(error), NativeMessageKind.Error,
                        compact: true, textRole: SourceTextRole.Body2));
                items.Add(Card(state, sentence, style));
                if (state.ShowsWaveform)
                    items.Add(Waveform(state, style));
                if (state.AudioIssue != NativeShadowingAudioIssue.None)
                    items.Add(style.Alert(NativeShadowingAccess.AudioStatus, Text(
                            state.AudioIssue == NativeShadowingAudioIssue.Offline
                                ? NativeShadowingText.AudioOffline
                                : NativeShadowingText.AudioFailed),
                        NativeMessageKind.Error, compact: true, textRole: SourceTextRole.Body2));
                break;
            default:
                // Empty, Blocked and Error offer only Go Back (source empty state).
                var empty = state.Phase == NativePhase.Empty;
                items.Add(style.Text(empty ? NativeShadowingAccess.Empty : NativeShadowingAccess.Error,
                    Text(state.ErrorKey ?? NativeShadowingText.NoSentences), SourceTextRole.Body1,
                    NextTextTone.Secondary));
                items.Add(style.Button(NativeShadowingAccess.EmptyBack, Text(NativeShadowingText.GoBack),
                    _host.Exit, NextButtonRole.Secondary));
                break;
        }
        var content = new Surface("native.shadowing.content")
        {
            Spacing = SourceUiLayout.PageGap,
            FlexibleWidth = true,
            FrameAlignment = ready ? "leading" : "center",
            // Source: the empty stack is centred in the frame, but its items stay leading-aligned.
            Alignment = "leading",
            PaddingTop = 16,
                PaddingLeading = SourceUiLayout.PhoneGutter,
                PaddingTrailing = SourceUiLayout.PhoneGutter,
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
    private Surface Card(NativeShadowingState state, NativeShadowingSentence sentence, NextStyle style)
    {
        var lines = new List<Element>
        {
            style.Text(NativeShadowingAccess.Target, sentence.TargetText, SourceTextRole.Display),
        };
        if (state.ShowTranslation && sentence.NativeText is { } translation)
            lines.Add(style.Text(NativeShadowingAccess.Translation, translation, SourceTextRole.Body1,
                NextTextTone.Secondary));
        if (!string.IsNullOrWhiteSpace(sentence.PronunciationNotes))
            lines.Add(style.Text(NativeShadowingAccess.Pronunciation, sentence.PronunciationNotes,
                SourceTextRole.Small, NextTextTone.Secondary));
        if (sentence.HasTranslation)
        {
            var label = $"{Text(state.ShowTranslation ? NativeShadowingText.Hide : NativeShadowingText.Show)} {Text(NativeShadowingText.Translation)}";
            lines.Add(new ActionButton(NativeShadowingAccess.TranslationToggle)
            {
                Style = "plain",
                MinHeight = SourceUiLayout.MinimumTouchHeight,
                Action = () => Fire(_presenter.ToggleTranslationAsync),
                Children = [style.Text(NativeShadowingAccess.TranslationToggle + ".label", label,
                    SourceTextRole.Small, NextTextTone.Secondary)],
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

    // Source WaveformDisplay: 80 bars 60 high (Accent played, TertiaryText unplayed, spacing 2,
    // radius 1, at least 0.04), tap-to-seek, one adjustable element moved a tenth of the clip,
    // and the elapsed and total times in Caption2 under it, on a rounded SecondarySurface.
    private static readonly double[] Bars = [.. NativeShadowingWaveform.Bars];

    private Surface Waveform(NativeShadowingState state, NextStyle style) => new(NativeShadowingAccess.Waveform)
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
                Bars = Bars,
                Position = state.Position,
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
                Seeked = fraction => Fire(token => _presenter.SeekAsync(fraction, token)),
            },
            new HStack("native.shadowing.waveform.times")
            {
                Children =
                [
                    style.Text(NativeShadowingAccess.Elapsed,
                        NativeShadowingWaveform.FormatTime(state.Position * state.DurationSeconds),
                        SourceTextRole.Caption2),
                    new Spacer("native.shadowing.waveform.gap"),
                    style.Text(NativeShadowingAccess.Duration,
                        NativeShadowingWaveform.FormatTime(state.DurationSeconds), SourceTextRole.Caption2),
                ],
            },
        ],
    };

    // Source footer: secondary Prev and Next, the selected speed primary, an icon-only Play
    // (play.fill/pause.fill) on the primary fill, and "n / total" in Caption1 secondary, padded
    // 12 and the gutter on the page colour.
    private Surface Footer(NativeShadowingState state, NextStyle style)
    {
        var play = Text(state.IsPlaying ? NativeShadowingText.Pause : NativeShadowingText.Play);
        Element playButton = state.IsBuffering
            ? new Progress(NativeShadowingAccess.Play) { Title = string.Empty, AccessibilityText = Text(NativeShadowingText.Generating) }
            : style.Button(NativeShadowingAccess.Play, string.Empty, () => Fire(_presenter.TogglePlaybackAsync),
                compact: true, symbol: state.IsPlaying ? "pause.fill" : "play.fill", accessibilityText: play,
                imageScale: NextStyle.SourceImageScale, verticalPadding: 10, horizontalPadding: 18);
        // Source ShadowingScreen.Compact (:340): the text labels keep to one line.
        var previous = style.Button(NativeShadowingAccess.Previous, Text(NativeShadowingText.Previous),
            () => Fire(_presenter.PreviousAsync), NextButtonRole.Secondary, state.CanGoPrevious, compact: true,
            lineLimit: 1, customAvailability: true);
        var next = style.Button(NativeShadowingAccess.Next, Text(NativeShadowingText.Next),
            () => Fire(_presenter.NextAsync), NextButtonRole.Secondary, state.CanGoNext, compact: true,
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
            PaddingLeading = SourceUiLayout.PhoneGutter,
            PaddingTrailing = SourceUiLayout.PhoneGutter,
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
                        SourceTextRole.Caption1, NextTextTone.Secondary)],
                },
            ],
        };
    }

    private ActionButton Speed(NativeShadowingState state, float speed, string key, string id) =>
        _host.Style().Button(id, Text(key), () => Fire(token => _presenter.SetSpeedAsync(speed, token)),
            state.Speed == speed ? NextButtonRole.Primary : NextButtonRole.Secondary, !state.IsBuffering, compact: true,
            lineLimit: 1, customAvailability: true);

    public void Dispose()
    {
        _presenter.StateChanged -= OnStateChanged;
        _presenter.Dispose();
    }
}
