using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Views.Activities;

// The How Do You Say page (source HowDoYouSayScreen): the input card (label, phrase field that
// speaks on Return, voice menu, Speak), the notice and the owner's History list.
internal sealed class HowDoYouSayComponent : Component, IActivityPage
{
    private readonly ActivityHost _host;
    private readonly ActivityWait _wait;
    private readonly NativeHowDoYouSayPresenter _presenter;
    private NativeHowDoYouSayState _state = new(NativePhase.Loading);
    private long _toastClosedId;
    private bool _inputFocused;

    internal HowDoYouSayComponent(ActivityHost host)
    {
        _host = host;
        _wait = new(host.Publish);
        _presenter = host.Services.GetRequiredService<NativeHowDoYouSayPresenter>();
        _presenter.StateChanged += OnStateChanged;
    }

    public string TitleKey => NativeHowDoYouSayText.Title;

    Component IActivityPage.Component => this;

    public async Task OpenAsync(NativeActivityLaunch launch, CancellationToken cancellationToken) =>
        _state = await _presenter.OpenAsync(launch, cancellationToken);

    public async Task ExitAsync(CancellationToken cancellationToken) =>
        _state = await _presenter.ExitAsync(cancellationToken);

    private static string Text(string key) => AppController.Text(key);

    private void OnStateChanged(NativeHowDoYouSayState state)
    {
        _state = state;
        _host.Publish();
    }

    private void Fire(Func<CancellationToken, Task<NativeHowDoYouSayState>> action) => _ = FireAsync(action);

    private async Task FireAsync(Func<CancellationToken, Task<NativeHowDoYouSayState>> action)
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
            _host.Logger?.LogError(ex, "Next How Do You Say action failed.");
            _state = _state with { ErrorKey = NativeText.UnexpectedError };
        }
        _host.Publish();
    }

    // The field reports its focus; a change draws the page again, so a later clear reaches the field.
    private void ChangeFocus(bool focused)
    {
        if (_inputFocused == focused)
            return;
        _inputFocused = focused;
        _host.Publish();
    }

    private void ClearFocus() => ChangeFocus(false);

    protected override Element Body()
    {
        var state = _state;
        var style = _host.Style();
        var items = new List<Element>();
        switch (state.Phase)
        {
            case NativePhase.Idle:
            case NativePhase.Loading:
                var wide = ActivityWait.PageWidth(style);
                items.Add(_wait.Said(NativeHowDoYouSayAccess.Loading, Text(NativeHowDoYouSayText.Loading), style));
                items.Add(_wait.Block(NativeHowDoYouSayAccess.Loading + ".card", wide, 170));
                items.Add(_wait.Bar(NativeHowDoYouSayAccess.Loading + ".history", 0.35, 22, wide));
                items.Add(_wait.Block(NativeHowDoYouSayAccess.Loading + ".row.0", wide, 64));
                items.Add(_wait.Block(NativeHowDoYouSayAccess.Loading + ".row.1", wide, 64));
                break;
            case NativePhase.Ready:
                if (state.ErrorKey is { } error)
                    items.Add(style.Alert(NativeHowDoYouSayAccess.Error, Text(error), NativeMessageKind.Error,
                        compact: true));
                items.Add(InputCard(state, style));
                if (ActivityParts.Banners("native.howdoyousay.notices", NativeHowDoYouSayAccess.Notice,
                        NativeMessages.Banners(state.Notice), style) is { } banner)
                    items.Add(banner);
                if (state.HistoryLoading)
                {
                    items.Add(_wait.Said(NativeHowDoYouSayAccess.HistoryLoading, Text(NativeHowDoYouSayText.Loading), style));
                    items.Add(_wait.Block(NativeHowDoYouSayAccess.HistoryLoading + ".row", ActivityWait.PageWidth(style), 64));
                }
                else if (state.ShowsHistory)
                {
                    items.Add(style.Text(NativeHowDoYouSayAccess.HistoryTitle, Text(NativeHowDoYouSayText.History),
                        TextRole.Title3, heading: true));
                    items.Add(History(state, style));
                }
                break;
            default:
                items.Add(style.InlineMessage(NativeHowDoYouSayAccess.Error,
                    Text(state.ErrorKey ?? NativeHowDoYouSayText.Unavailable), NativeMessageKind.Error, Text));
                items.Add(style.Button(NativeHowDoYouSayAccess.Back, Text(NativeHowDoYouSayText.GoBack), _host.Exit,
                    AppButtonRole.Secondary));
                break;
        }
        var page = ActivityParts.Page(NativeHowDoYouSayAccess.Screen, "native.howdoyousay.content",
            Text(NativeHowDoYouSayText.Title), items, style, centered: state.Phase is not (NativePhase.Ready or NativePhase.Loading or NativePhase.Idle), clearFocus: ClearFocus);
        var toast = NativeMessages.LatestToast(state.Notice) is { } latest && latest.Id > _toastClosedId
            ? latest : null;
        return style.MessageToast("native.howdoyousay.toast", toast, id =>
        {
            if (id <= _toastClosedId)
                return;
            _toastClosedId = id;
            _host.Publish();
        }, page);
    }

    private Surface InputCard(NativeHowDoYouSayState state, AppStyle style)
    {
        var language = NativeHowDoYouSayText.LanguageKey(state.TargetLanguage) is { } key
            ? Text(key) : state.TargetLanguage;
        var label = string.Format(CultureInfo.CurrentCulture, Text(NativeHowDoYouSayText.EnterPhrase), language);
        var field = new TextField(NativeHowDoYouSayAccess.Input)
        {
            LineHeight = AppStyle.InputLineHeight,
            Placeholder = Text(NativeHowDoYouSayText.TypePhrase),
            AccessibilityText = label,
            Value = state.Input,
            PlaceholderColorLight = AppColors.Tertiary.Light,
            PlaceholderColorDark = AppColors.Tertiary.Dark,
            Focused = _inputFocused,
            FocusChanged = ChangeFocus,
            SubmitBehavior = "dismiss",
            Submitted = _ => Speak(),
            Changed = value =>
            {
                // Store only; re-render only when Speak availability changes, so a Hangul
                // composition is not replaced on each key.
                var before = _state.CanSpeak;
                _presenter.SetInput(value);
                _state = _state with { Input = value };
                if (_state.CanSpeak != before)
                    _host.Publish();
            },
        };
        var rows = new List<Element>
        {
            new Surface("native.howdoyousay.input.group")
            {
                Spacing = LayoutMetrics.ItemGap,
                FlexibleWidth = true,
                Alignment = "leading",
                Children =
                [
                    style.Text(NativeHowDoYouSayAccess.InputLabel, label, TextRole.Body2,
                        AppTextTone.Secondary),
                    style.InputBox("native.howdoyousay.input.box", field),
                ],
            },
        };
        if (state.ShowsVoices)
        {
            var voiceLabel = Text(NativeHowDoYouSayText.Voice);
            rows.Add(new Surface("native.howdoyousay.voice.group")
            {
                Spacing = LayoutMetrics.ItemGap,
                FlexibleWidth = true,
                Alignment = "leading",
                Children =
                [
                    style.Text(NativeHowDoYouSayAccess.VoiceLabel, voiceLabel, TextRole.Body2,
                        AppTextTone.Secondary),
                    style.InputBox("native.howdoyousay.voice.box", new Picker(NativeHowDoYouSayAccess.Voice)
                    {
                        Title = string.Empty,
                        Style = "menu",
                        AccessibilityText = voiceLabel,
                        Options = [.. state.Voices.Select(voice =>
                            new PickerOption { Value = voice.Id, Title = voice.Label })],
                        Selection = state.SelectedVoiceId,
                        Changed = value => Fire(token => _presenter.SelectVoiceAsync(value, token)),
                    }),
                ],
            });
        }
        // Waits for Next runtime: a spinner inside a button label (source: Speak is the disabled
        // primary button with a spinner and "Generating", Features/Activities/HowDoYouSayScreen.cs:141-152).
        // The Next ActionButton has no spinner child, so the spinner sits beside the label.
        rows.Add(state.IsBusy
            ? new Surface(NativeHowDoYouSayAccess.Generating)
            {
                Axis = "horizontal",
                Spacing = 4,
                FlexibleWidth = true,
                FrameAlignment = "center",
                Alignment = "center",
                MinHeight = LayoutMetrics.MinimumTouchHeight,
                CornerRadius = style.Appearance.BootstrapRadius,
                BorderLight = style.Appearance.Text.Light,
                BorderDark = style.Appearance.Text.Dark,
                BorderWidth = style.Appearance.BootstrapBaseButtonBorderWidth,
                Opacity = 0.65,
                AccessibilityText = Text(NativeHowDoYouSayText.Generating),
                Children =
                [
                    new Progress(NativeHowDoYouSayAccess.Generating + ".progress"),
                    style.Text(NativeHowDoYouSayAccess.Generating + ".text", Text(NativeHowDoYouSayText.Generating),
                        TextRole.Button),
                ],
            }
            : style.Button(NativeHowDoYouSayAccess.Speak, Text(NativeHowDoYouSayText.Speak), Speak,
                enabled: state.CanSpeak, fullWidth: true, symbol: "speaker.wave.2",
                accessibilityText: Text(NativeHowDoYouSayText.Speak), customAvailability: true));
        return style.Card("native.howdoyousay.input-card", [.. rows], spacing: LayoutMetrics.FormGap);
    }

    private void Speak()
    {
        if (!_state.CanSpeak)
            return;
        _inputFocused = false;
        Fire(_presenter.SpeakAsync);
    }

    private VGrid History(NativeHowDoYouSayState state, AppStyle style)
    {
        var appearance = style.Appearance;
        var rows = state.History.Select(entry =>
        {
            var playing = state.PlayingId == entry.Id;
            var play = style.Button(NativeHowDoYouSayAccess.EntryPlay(entry.Id), string.Empty,
                () => Fire(token => _presenter.TogglePlayAsync(entry.Id, token)),
                playing ? AppButtonRole.Primary : AppButtonRole.Secondary,
                symbol: playing ? "pause.fill" : "play.fill",
                accessibilityText: Text(playing ? NativeHowDoYouSayText.Pause : NativeHowDoYouSayText.Play),
                horizontalPadding: 12, selected: playing);
            var delete = new ActionButton(NativeHowDoYouSayAccess.EntryDelete(entry.Id))
            {
                Style = "plain",
                MinHeight = LayoutMetrics.MinimumTouchHeight,
                PaddingTop = 10,
                PaddingBottom = 10,
                PaddingLeading = 12,
                PaddingTrailing = 12,
                CornerRadius = appearance.BootstrapRadius,
                BorderLight = appearance.Danger.Light,
                BorderDark = appearance.Danger.Dark,
                BorderWidth = 1,
                AccessibilityText = Text(NativeHowDoYouSayText.Delete),
                Action = () => Fire(token => _presenter.DeleteAsync(entry.Id, token)),
                Children = [AppStyle.Glyph(NativeHowDoYouSayAccess.EntryDelete(entry.Id) + ".icon", "trash",
                    AppColors.Danger, imageScale: AppStyle.SourceImageScale)],
            };
            return (Element)style.Card(NativeHowDoYouSayAccess.Entry(entry.Id),
            [
                new Surface(NativeHowDoYouSayAccess.Entry(entry.Id) + ".row")
                {
                    Axis = "horizontal",
                    Spacing = LayoutMetrics.ItemGap,
                    FlexibleWidth = true,
                    Alignment = "center",
                    Children =
                    [
                        new Surface(NativeHowDoYouSayAccess.Entry(entry.Id) + ".details")
                        {
                            Spacing = 2,
                            FlexibleWidth = true,
                            Alignment = "leading",
                            FrameAlignment = "leading",
                            Children =
                            [
                                style.Text(NativeHowDoYouSayAccess.EntryPhrase(entry.Id), entry.Phrase,
                                    TextRole.Body1Bold, strong: true),
                                style.Text(NativeHowDoYouSayAccess.EntryTime(entry.Id),
                                    entry.CreatedAt.ToString("g", CultureInfo.CurrentCulture), TextRole.Small,
                                    AppTextTone.Secondary),
                            ],
                        },
                        new Surface(NativeHowDoYouSayAccess.Entry(entry.Id) + ".buttons")
                        {
                            Axis = "horizontal",
                            Spacing = 8,
                            Children = [play, delete],
                        },
                    ],
                },
            ]);
        }).ToArray();
        // Source LazyVGrid(1): the owner's audio history includes every activity's cached phrases.
        return new VGrid(NativeHowDoYouSayAccess.History)
        {
            Columns = 1,
            Spacing = 8,
            RowSpacing = 8,
            Children = rows,
        };
    }

    public void Dispose()
    {
        _presenter.StateChanged -= OnStateChanged;
        _presenter.Dispose();
    }
}
