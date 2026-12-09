using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Next;

// The Reading page. Texts and automation IDs match the old head's ReadingScreen.
// The passage wraps in one Flow on a Scroll and the transport footer is pinned in a BottomInset,
// as in the source. Waits for Next runtime (each part has an interim form here):
// - the viewport width for the wide-screen font size slider (not shown, as on a phone).
internal sealed class ReadingComponent : Component, INextActivity
{
    private static readonly char[] Whitespace = [' ', '\t', '\n', '\r', '\u00A0', '\u3000'];
    private readonly NextActivityHost _host;
    private readonly NativeReadingPresenter _presenter;
    private NativeReadingState _state = new(NativePhase.Loading);
    private long _toastClosedId;

    internal ReadingComponent(NextActivityHost host)
    {
        _host = host;
        _presenter = host.Services.GetRequiredService<NativeReadingPresenter>();
        _presenter.StateChanged += OnStateChanged;
    }

    public string TitleKey => NativeReadingText.Title;

    Component INextActivity.Component => this;

    public async Task OpenAsync(NativeActivityLaunch launch, CancellationToken cancellationToken) =>
        _state = await _presenter.OpenAsync(launch, cancellationToken);

    public async Task ExitAsync(CancellationToken cancellationToken) =>
        _state = await _presenter.ExitAsync(cancellationToken);

    private static string Text(string key) => NextApplicationController.Text(key);

    private void OnStateChanged(NativeReadingState state)
    {
        _state = state;
        _host.Publish();
    }

    // Commands do not take the controller's busy gate: a word lookup must not disable Back.
    private void Fire(Func<CancellationToken, Task<NativeReadingState>> action) => _ = FireAsync(action);

    private async Task FireAsync(Func<CancellationToken, Task<NativeReadingState>> action)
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
            _host.Logger?.LogError(ex, "Next Reading action failed.");
            _state = _state with { Notice = NativeMessage.Error(NativeText.UnexpectedError) };
        }
        _host.Publish();
    }

    protected override Element Body()
    {
        var state = _state;
        var style = _host.Style();
        var items = new List<Element>();
        switch (state.Phase)
        {
            case NativePhase.Idle:
            case NativePhase.Loading:
                items.Add(new Progress(NativeReadingAccess.Loading) { Title = string.Empty,
                    AccessibilityText = Text(NativeReadingText.LoadingPassage) });
                items.Add(style.Text("native.reading.loading.text", Text(NativeReadingText.LoadingPassage),
                    SourceTextRole.Body1, NextTextTone.Secondary));
                break;
            case NativePhase.Ready:
                if (state.ResourceTitle is { Length: > 0 } title)
                    items.Add(style.Text(NativeReadingAccess.Title, title, SourceTextRole.Title2, heading: true));
                // Source: errors and warnings are inline banners; success and info are the toast.
                if (NextActivityParts.Banners("native.message.banner", NativeReadingAccess.Notice,
                        NativeMessages.Banners(state.Notice), style) is { } banner)
                    items.Add(banner);
                if (AudioStatus(state, style) is { } audio)
                    items.Add(audio);
                items.Add(Passage(state, style));
                break;
            default:
                // Error, Empty and Blocked offer only Go Back (source error/empty states).
                var empty = state.Phase == NativePhase.Empty;
                if (!empty)
                    items.Add(NextStyle.Glyph("native.reading.warning", "exclamationmark.triangle", AppColors.Warning, imageScale: NextStyle.SourceImageScale));
                items.Add(style.Text(empty ? NativeReadingAccess.Empty : NativeReadingAccess.Error,
                    Text(state.ErrorKey ?? NativeReadingText.NoContent), SourceTextRole.Body1, NextTextTone.Secondary));
                items.Add(style.Button(NativeReadingAccess.GoBack, Text(NativeReadingText.GoBack), _host.Exit,
                    NextButtonRole.Secondary));
                break;
        }
        var scroll = new Scroll(NativeReadingAccess.Screen)
        {
            TitleDisplayMode = "inline",
            TabBarHidden = true,
            Title = Text(NativeReadingText.Title),
            Padding = 0,
            // Source: the current sentence scrolls into view (block: center), animated.
            ScrollTarget = state.Phase == NativePhase.Ready ? state.CurrentSentenceAnchorId ?? string.Empty : string.Empty,
            ScrollAnchor = "center",
            ScrollAnimated = true,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children = [new Surface("native.reading.content")
            {
                Spacing = SourceUiLayout.PageGap,
                FlexibleWidth = true,
                PaddingTop = 16,
                PaddingLeading = SourceUiLayout.PhoneGutter,
                PaddingTrailing = SourceUiLayout.PhoneGutter,
                PaddingBottom = 16,
                Children = [.. items],
            }],
        };
        // Source: Views.BottomInset(scroll, Footer) once the passage has sentences. The root stays
        // the same BottomInset on every path; only then is the footer pinned.
        var footer = state.Phase == NativePhase.Ready && state.SentenceCount > 0;
        var page = new AppBottomInset("native.reading.inset")
        {
            Spacing = 0,
            // Source returns style.Page(scroll) without the footer, so only the footer path shows Track.
            BackgroundLight = footer ? AppColors.Track.Light : AppColors.Page.Light,
            BackgroundDark = footer ? AppColors.Track.Dark : AppColors.Page.Dark,
            Children = footer ? [scroll, Footer(state)] : [scroll],
        };
        var toast = NativeMessages.LatestToast(state.Notice) is { } latest && latest.Id > _toastClosedId
            ? latest : null;
        // Source offcanvas-bottom: the word sheet at 0.45 of the height; a swipe down closes it.
        // One detent, so the source sheet showed no drag indicator.
        return new Sheet("native.reading.sheet")
        {
            Destination = state.Phase == NativePhase.Ready && state.WordPanel is { } panel
                ? WordPanel(panel, style) : null,
            Detents = "fraction:0.45",
            DragIndicator = "hidden",
            Dismissed = reason =>
            {
                if (!NextPresentation.ByApp(reason) && _state.WordPanel is not null)
                    Fire(_presenter.CloseWordPanelAsync);
            },
            Children = [style.MessageToast("native.reading.toast", toast, id =>
            {
                if (id <= _toastClosedId)
                    return;
                _toastClosedId = id;
                _host.Publish();
            }, page)],
        };
    }

    // Source AudioStatus: Body2 secondary text; while generating, the .audio-gen-banner (spinner,
    // status and a 4-point determinate bar) on a primary tint at the theme radius.
    private static Element? AudioStatus(NativeReadingState state, NextStyle style)
    {
        if (state.AudioStatusKey is not { } key)
            return null;
        var message = state.AudioStatusDetail is { } detail
            ? string.Format(CultureInfo.CurrentCulture, Text(key), detail) : Text(key);
        if (!state.IsGeneratingAudio)
            return style.Text(NativeReadingAccess.AudioStatus, message, SourceTextRole.Body2, NextTextTone.Secondary);
        var appearance = style.Appearance;
        var rows = new List<Element> { style.Text(NativeReadingAccess.AudioStatus, message, SourceTextRole.Body2) };
        if (state.AudioProgress > 0)
            // Source ReadingScreen.cs:209: a 4 pt bar.
            rows.Add(NextStyle.Bar("native.reading.audio.progress", state.AudioProgress, 1, 4,
                completion: false, message));
        var fill = Mix(appearance.Primary, appearance.BodyBackground, 0.1);
        var border = Mix(appearance.Primary, appearance.BodyBackground, 0.3);
        return new Surface(NativeReadingAccess.AudioBanner)
        {
            Axis = "horizontal",
            Spacing = 12,
            FlexibleWidth = true,
            PaddingTop = 12,
            PaddingBottom = 12,
            PaddingLeading = 16,
            PaddingTrailing = 16,
            CornerRadius = appearance.BootstrapRadius,
            FillLight = fill.Light,
            FillDark = fill.Dark,
            BorderLight = border.Light,
            BorderDark = border.Dark,
            BorderWidth = 1,
            Children =
            [
                new Progress("native.reading.audio.spinner") { Title = string.Empty, AccessibilityText = message },
                new Surface("native.reading.audio.rows") { Spacing = 4, FlexibleWidth = true, Children = [.. rows] },
            ],
        };
    }

    // Source footer: icon-only Previous, Play/Pause on the primary fill and Next, the counter,
    // the time (trailing) and the speed menu, padded 8 and the gutter on the secondary surface
    // under a divider.
    private Surface Footer(NativeReadingState state)
    {
        var style = _host.Style();
        var play = Text(state.IsPlaying ? NativeReadingText.Pause : NativeReadingText.Play);
        var row = new List<Element>
        {
            Icon("backward.end.fill", NativeReadingText.PreviousSentence, NativeReadingAccess.Previous,
                () => Fire(_presenter.PreviousSentenceAsync), state.CanNavigate),
            style.Button(NativeReadingAccess.PlayPause, string.Empty, () => Fire(_presenter.TogglePlaybackAsync),
                enabled: state.CanTogglePlayback, symbol: state.IsPlaying ? "pause.fill" : "play.fill",
                compact: true, accessibilityText: play, imageScale: NextStyle.SourceImageScale,
                verticalPadding: 6, minHeight: 0),
            Icon("forward.end.fill", NativeReadingText.NextSentence, NativeReadingAccess.Next,
                () => Fire(_presenter.NextSentenceAsync), state.CanNavigate),
            new Surface("native.reading.counter.frame")
            {
                FixedWidth = true,
                Children = [style.Text(NativeReadingAccess.SentenceCounter, state.SentenceCounter,
                    SourceTextRole.Caption1, NextTextTone.Secondary, lineLimit: 1)],
            },
            new Surface("native.reading.time.frame")
            {
                FlexibleWidth = true,
                FrameAlignment = "trailing",
                Children = state.IsAudioLoaded
                    ? [style.Text(NativeReadingAccess.Time, state.TimeDisplay, SourceTextRole.Caption1,
                        NextTextTone.Secondary, lineLimit: 1)]
                    : [],
            },
            new Picker(NativeReadingAccess.Speed)
            {
                SystemFont = true,
                Style = "menu",
                FixedWidth = true,
                Title = Text(NativeReadingText.PlaybackSpeed),
                Options = [.. NativeReadingPresenter.PlaybackSpeeds.Select(speed => new PickerOption
                {
                    Value = SpeedValue(speed),
                    Title = speed.ToString("0.0#", CultureInfo.CurrentCulture) + "\u00d7",
                })],
                Selection = SpeedValue(NativeReadingPresenter.PlaybackSpeeds.Contains(state.PlaybackSpeed)
                    ? state.PlaybackSpeed : 1.0f),
                Changed = value =>
                {
                    if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var speed)
                        && speed != _state.PlaybackSpeed)
                        Fire(token => _presenter.SetPlaybackSpeedAsync(speed, token));
                },
            },
        };
        return new Surface(NativeReadingAccess.Footer)
        {
            FlexibleWidth = true,
            Children =
            [
                // Source Views.Divider(): the system divider colour.
                new Divider("native.reading.footer.divider"),
                new Surface("native.reading.footer.row")
                {
                    Axis = "horizontal",
                    Spacing = 4,
                    FlexibleWidth = true,
                    PaddingTop = 8,
                    PaddingBottom = 8,
                    PaddingLeading = SourceUiLayout.PhoneGutter,
                    PaddingTrailing = SourceUiLayout.PhoneGutter,
                    Children = [.. row],
                },
            ],
        };
    }

    // Source Icon: a plain button with the symbol padded 6 and the label for VoiceOver.
    private ActionButton Icon(string symbol, string labelKey, string id, Action action, bool enabled) => new(id)
    {
        Style = "plain",
        IsEnabled = enabled,
        AccessibilityText = Text(labelKey),
        Action = action,
        PaddingTop = 6,
        PaddingBottom = 6,
        PaddingLeading = 6,
        PaddingTrailing = 6,
        Children = [new AppSymbol(id + ".symbol") { Name = symbol, ImageScale = NextStyle.SourceImageScale }],
    };

    private static string SpeedValue(float speed) => speed.ToString("0.0#", CultureInfo.InvariantCulture);

    // Source RenderSheet: the word (Title2 heading) and a close icon, the definition (Body1) or
    // "Looking up", then the "In your vocab" badge, "Saving" or "Remember this word".
    private Element WordPanel(NativeReadingWordPanel panel, NextStyle style)
    {
        var appearance = style.Appearance;
        var rows = new List<Element>
        {
            new HStack("native.reading.word.header")
            {
                Children =
                [
                    style.Text(NativeReadingAccess.WordPanelWord, panel.Word, SourceTextRole.Title2, heading: true),
                    new Spacer("native.reading.word.header.gap"),
                    new ActionButton(NativeReadingAccess.WordPanelClose)
                    {
                        Style = "plain",
                        AccessibilityText = Text(NativeReadingText.Close),
                        Action = () => Fire(_presenter.CloseWordPanelAsync),
                        PaddingTop = 8,
                        PaddingBottom = 8,
                        PaddingLeading = 8,
                        PaddingTrailing = 8,
                        Children = [new AppSymbol(NativeReadingAccess.WordPanelClose + ".symbol") { Name = "xmark", ImageScale = NextStyle.SourceImageScale }],
                    },
                ],
            },
        };
        if (panel.IsTranslating)
            rows.Add(new Surface(NativeReadingAccess.WordPanelLookingUp)
            {
                Axis = "horizontal",
                Spacing = 8,
                Children =
                [
                    new Progress("native.reading.word.looking.spinner")
                    {
                        Title = string.Empty,
                        AccessibilityText = Text(NativeReadingText.LookingUp),
                    },
                    style.Text("native.reading.word.looking.text", Text(NativeReadingText.LookingUp),
                        SourceTextRole.Body2, NextTextTone.Secondary),
                ],
            });
        else if (!string.IsNullOrEmpty(panel.Definition))
            rows.Add(style.Text(NativeReadingAccess.WordPanelDefinition,
                panel.Definition == NativeReadingPresenter.TranslationUnavailableMarker
                    ? Text(NativeReadingText.TranslationUnavailable) : panel.Definition,
                SourceTextRole.Body1));
        if (panel.IsInVocabulary)
            rows.Add(new Surface(NativeReadingAccess.WordPanelInVocabulary)
            {
                Axis = "horizontal",
                Spacing = 4,
                PaddingTop = 4,
                PaddingBottom = 4,
                PaddingLeading = 8,
                PaddingTrailing = 8,
                CornerRadius = appearance.BootstrapRadius,
                FillLight = AppColors.Success.Light,
                FillDark = AppColors.Success.Dark,
                AccessibilityText = Text(NativeReadingText.InYourVocab),
                Children =
                [
                    new AppSymbol("native.reading.word.vocab.symbol")
                    {
                        Name = "checkmark.circle",
                        ColorLight = "#FFFFFF",
                        ColorDark = "#FFFFFF",
                        ImageScale = NextStyle.SourceImageScale,
                    },
                    style.Text("native.reading.word.vocab.text", Text(NativeReadingText.InYourVocab),
                        SourceTextRole.Badge, color: new SourceColorPair("#FFFFFF", "#FFFFFF")),
                ],
            });
        else if (panel.IsSaving)
            rows.Add(new Surface(NativeReadingAccess.WordPanelSaving)
            {
                Axis = "horizontal",
                Spacing = 8,
                Children =
                [
                    new Progress("native.reading.word.saving.spinner")
                    {
                        Title = string.Empty,
                        AccessibilityText = Text(NativeReadingText.Saving),
                    },
                    style.Text("native.reading.word.saving.text", Text(NativeReadingText.Saving), SourceTextRole.Body2),
                ],
            });
        else if (panel.CanSave)
            rows.Add(style.Button(NativeReadingAccess.WordPanelSave, Text(NativeReadingText.RememberThisWord),
                () => Fire(_presenter.SaveWordAsync)));
        return new Scroll(NativeReadingAccess.WordPanel)
        {
            Padding = 0,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children = [new Surface("native.reading.word.rows")
            {
                Spacing = 8,
                FlexibleWidth = true,
                PaddingTop = 16,
                PaddingBottom = 16,
                PaddingLeading = SourceUiLayout.PhoneGutter,
                PaddingTrailing = SourceUiLayout.PhoneGutter,
                Children = [.. rows],
            }],
        };
    }

    // Source InteractiveText: every token in reading order in one wrapping group with no gap.
    // Each word button carries the punctuation after it and a trailing gap for a following
    // space; punctuation before a word (an opening quote) leads it.
    private Element Passage(NativeReadingState state, NextStyle style)
    {
        var pendingLead = string.Empty;
        var chunks = new List<(NativeReadingToken? Word, string Text, bool Space)>();
        foreach (var sentence in state.Sentences)
        {
            foreach (var token in sentence.Tokens)
            {
                if (token.IsWord)
                {
                    chunks.Add((token, pendingLead + token.Text, false));
                    pendingLead = string.Empty;
                    continue;
                }
                var rest = token.Text;
                if (rest.Length > 0 && chunks.Count > 0 && !chunks[^1].Space && pendingLead.Length == 0
                    && !char.IsWhiteSpace(rest[0]))
                {
                    var split = rest.IndexOfAny(Whitespace);
                    var attached = split < 0 ? rest : rest[..split];
                    chunks[^1] = (chunks[^1].Word, chunks[^1].Text + attached, false);
                    rest = split < 0 ? string.Empty : rest[split..];
                }
                if (rest.IndexOfAny(Whitespace) >= 0 && chunks.Count > 0 && pendingLead.Length == 0)
                    chunks[^1] = (chunks[^1].Word, chunks[^1].Text, true);
                pendingLead += string.Concat(rest.Where(character => !char.IsWhiteSpace(character)));
            }
            // Source .sentence { margin-right: 0.25em }.
            if (chunks.Count > 0)
                chunks[^1] = (chunks[^1].Word, chunks[^1].Text, true);
        }
        if (pendingLead.Length > 0)
            chunks.Add((null, pendingLead, false));
        if (chunks.Count == 0)
            return style.Text(NativeReadingAccess.Passage, Text(NativeReadingText.NoContent), SourceTextRole.Body1);

        var appearance = style.Appearance;
        var size = (double)state.FontSize;
        var selected = Mix(appearance.Primary, appearance.BodyBackground, 0.1);
        var speech = state.PassageLanguageTag ?? string.Empty;
        var words = new List<Element>(chunks.Count);
        var index = 0;
        foreach (var (word, label, space) in chunks)
        {
            var key = word?.AccessibilityId ?? $"native.reading.trail.{index}";
            index++;
            var vocabulary = word?.IsVocabulary == true;
            var weight = vocabulary ? 600 : 400;
            var color = vocabulary ? appearance.Primary : appearance.Text;
            var current = word is not null && word.SentenceIndex == state.CurrentSentenceIndex;
            // .sentence--selected tints the whole sentence, gaps included.
            var wrapper = new Surface(key + ".wrap")
            {
                PaddingTrailing = space ? size * 0.15 : 0,
                CornerRadius = current ? 3 : 0,
                FillLight = current ? selected.Light : string.Empty,
                FillDark = current ? selected.Dark : string.Empty,
                Children = [new Surface(key + ".pad")
                {
                    PaddingTop = size * 0.25,
                    PaddingBottom = size * 0.25,
                    PaddingLeading = 2,
                    PaddingTrailing = 2,
                    Children = [new StyledText(key + ".label")
                    {
                        Value = label,
                        Size = size,
                        Weight = appearance.FontWeight(weight),
                        LineHeight = 1.0,
                        FontName = appearance.FontPostScriptName(weight) ?? string.Empty,
                        ColorLight = color.Light,
                        ColorDark = color.Dark,
                        Underline = vocabulary,
                        SpeechLanguage = word is null ? string.Empty : speech,
                    }],
                }],
            };
            if (word is null)
            {
                words.Add(new ActionButton(key) { Style = "plain", IsEnabled = false, Children = [wrapper] });
                continue;
            }
            var tokenId = word.Id;
            var sentenceIndex = word.SentenceIndex;
            words.Add(new ActionButton(key)
            {
                Style = "plain",
                AccessibilityText = vocabulary ? $"{word.Text}, {Text(NativeReadingText.InYourVocab)}" : word.Text,
                AccessibilitySelected = current,
                SpeechLanguage = speech,
                Action = () => Fire(token => _presenter.TapWordAsync(tokenId, token)),
                // Source InteractiveText: a double tap plays from the sentence (needs loaded audio).
                DoubleTapEnabled = state.CanNavigate,
                DoubleTapActionName = state.CanNavigate ? Text(NativeReadingText.PlayFromSentence) : string.Empty,
                DoubleTapped = _ => Fire(token => _presenter.JumpToSentenceAsync(sentenceIndex, token)),
                Children = [wrapper],
            });
        }
        return AppFlowLayout.Make(NativeReadingAccess.Passage, 0, 0, [.. words]);
    }

    private static SourceColorPair Mix(SourceColorPair top, SourceColorPair bottom, double alpha) =>
        new(MixHex(top.Light, bottom.Light, alpha), MixHex(top.Dark, bottom.Dark, alpha));

    private static string MixHex(string top, string bottom, double alpha)
    {
        static int Channel(string hex, int index) =>
            int.Parse(hex.AsSpan(1 + index * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var channels = Enumerable.Range(0, 3).Select(index =>
            (int)Math.Round(Channel(top, index) * alpha + Channel(bottom, index) * (1 - alpha)));
        return "#" + string.Concat(channels.Select(value => value.ToString("X2", CultureInfo.InvariantCulture)));
    }

    public void Dispose()
    {
        _presenter.StateChanged -= OnStateChanged;
        _presenter.Dispose();
    }
}
