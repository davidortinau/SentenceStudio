using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Next;

// The Shadowing page. Texts and automation IDs match the old head's ShadowingScreen.
// Waits for Next runtime (each part has an interim form here):
// - the bar waveform with tap-to-seek (a 0..1 Slider);
// - BottomInset for the pinned footer (a Section after the card);
// - an icon-only ActionButton (source Play is icon-only; here Play keeps its title and carries
//   the source accessibility label);
// - an accessibility adjustable action and value on the play head.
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
            // The source page has no notice area; the failure stays in the log, as in the old head.
            _host.Logger?.LogError(ex, "Next Shadowing action failed.");
        }
        _host.Publish();
    }

    protected override Element Body()
    {
        var state = _state;
        Element[] sections = state.Phase switch
        {
            NativePhase.Idle or NativePhase.Loading =>
            [
                new Section("native.shadowing.status")
                {
                    Children = [new Progress(NativeShadowingAccess.Loading) { Title = Text(NativeShadowingText.Generating) }]
                },
            ],
            NativePhase.Ready when state.Current is { } sentence => [Card(state, sentence), Footer(state)],
            NativePhase.Empty or NativePhase.Ready =>
            [
                Failure(NativeShadowingAccess.Empty, NativeShadowingText.NoSentences, NativeShadowingAccess.EmptyBack),
            ],
            _ =>
            [
                Failure(NativeShadowingAccess.Error, state.ErrorKey ?? NativeShadowingText.LoadFailed,
                    NativeShadowingAccess.Back),
            ],
        };
        return new Form(NativeShadowingAccess.Screen)
        {
            TabBarHidden = true,
            BackgroundLight = NextRoles.Page,
            BackgroundDark = NextRoles.Page,
            RowBackgroundLight = NextRoles.Card,
            RowBackgroundDark = NextRoles.Card,
            Title = Text(NativeShadowingText.Title),
            Children = sections,
        };
    }

    private Section Failure(string id, string key, string backId) => new($"{id}.section")
    {
        Children =
        [
            new Text(id) { Value = Text(key) },
            new ActionButton(backId)
            {
                Title = Text(NativeShadowingText.GoBack),
                Symbol = "chevron.backward",
                Action = _host.Exit,
            },
        ],
    };

    private Section Card(NativeShadowingState state, NativeShadowingSentence sentence)
    {
        var style = _host.Style();
        // Source SentenceCard: the sentence in Display, the translation and notes in secondary.
        var children = new List<Element>
        {
            style.Text(NativeShadowingAccess.Target, sentence.TargetText, SourceTextRole.Display),
        };
        if (state.ShowTranslation && sentence.NativeText is { } translation)
            children.Add(style.Text(NativeShadowingAccess.Translation, translation, SourceTextRole.Body1,
                NextTextTone.Secondary));
        if (!string.IsNullOrWhiteSpace(sentence.PronunciationNotes))
            children.Add(style.Text(NativeShadowingAccess.Pronunciation, sentence.PronunciationNotes,
                SourceTextRole.Small, NextTextTone.Secondary));
        if (sentence.HasTranslation)
            children.Add(new ActionButton(NativeShadowingAccess.TranslationToggle)
            {
                Title = $"{Text(state.ShowTranslation ? NativeShadowingText.Hide : NativeShadowingText.Show)} {Text(NativeShadowingText.Translation)}",
                Symbol = state.ShowTranslation ? "eye.slash" : "eye",
                Action = () => Fire(_presenter.ToggleTranslationAsync),
            });
        if (state.ShowsWaveform)
        {
            children.Add(new Slider(NativeShadowingAccess.Seek)
            {
                Title = Text(NativeShadowingText.Position),
                Value = state.Position,
                Minimum = 0,
                Maximum = 1,
                Step = 0.01,
                Changed = fraction => Fire(token => _presenter.SeekAsync(fraction, token)),
            });
            children.Add(new Caption(NativeShadowingAccess.Elapsed) { Value = NativeShadowingWaveform.PositionValue(state) });
        }
        var issue = state.AudioIssue switch
        {
            NativeShadowingAudioIssue.Offline => NativeShadowingText.AudioOffline,
            NativeShadowingAudioIssue.Failed => NativeShadowingText.AudioFailed,
            _ => null,
        };
        if (issue is not null)
            children.Add(new Caption(NativeShadowingAccess.AudioStatus) { Value = Text(issue) });
        return new Section(NativeShadowingAccess.Card) { Children = [.. children] };
    }

    // Source footer: secondary Prev and Next, the selected speed primary, Play primary, and
    // "n / total" in Caption1 secondary, on the page.
    private Section Footer(NativeShadowingState state)
    {
        var style = _host.Style();
        var play = Text(state.IsPlaying ? NativeShadowingText.Pause : NativeShadowingText.Play);
        Element playButton = state.IsBuffering
            ? new Progress(NativeShadowingAccess.Play) { Title = play }
            // Source Play is icon-only (play.fill/pause.fill); ActionButton has no icon-only form
            // and a title plus symbol does not fit the row, so the titled button carries the label.
            : style.Button(NativeShadowingAccess.Play, play, () => Fire(_presenter.TogglePlaybackAsync),
                compact: true, accessibilityText: play);
        var previous = style.Button(NativeShadowingAccess.Previous, Text(NativeShadowingText.Previous),
            () => Fire(_presenter.PreviousAsync), NextButtonRole.Secondary, state.CanGoPrevious, compact: true);
        var next = style.Button(NativeShadowingAccess.Next, Text(NativeShadowingText.Next),
            () => Fire(_presenter.NextAsync), NextButtonRole.Secondary, state.CanGoNext, compact: true);
        var center = new Element[]
        {
            Speed(state, NativeShadowingSpeed.Slow, NativeShadowingText.Slow, NativeShadowingAccess.Slow),
            playButton,
            Speed(state, NativeShadowingSpeed.Normal, NativeShadowingText.Normal, NativeShadowingAccess.Normal),
        };
        // Source WithStackingWhenTooWide (issue 463): one row where Previous, the speeds around
        // Play, and Next fit at their own widths, one under another where they do not.
        var rows = new List<Element>
        {
            new Surface("native.shadowing.footer.center")
            {
                FlexibleWidth = true,
                FrameAlignment = "center",
                Children = [new FitStack("native.shadowing.footer.row")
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
        };
        rows.Add(new Surface("native.shadowing.footer.counter")
        {
            FlexibleWidth = true,
            FrameAlignment = "center",
            Children = [style.Text(NativeShadowingAccess.Counter, $"{state.Index + 1} / {state.Count}",
                SourceTextRole.Caption1, NextTextTone.Secondary)],
        });
        return new Section("native.shadowing.footer")
        {
            RowBackgroundLight = NextRoles.Page,
            RowBackgroundDark = NextRoles.Page,
            RowSeparator = "hidden",
            Children = [new Surface("native.shadowing.footer.stack") { Spacing = 8, FlexibleWidth = true, Children = [.. rows] }],
        };
    }

    private ActionButton Speed(NativeShadowingState state, float speed, string key, string id) =>
        _host.Style().Button(id, Text(key), () => Fire(token => _presenter.SetSpeedAsync(speed, token)),
            state.Speed == speed ? NextButtonRole.Primary : NextButtonRole.Secondary, !state.IsBuffering, compact: true);

    public void Dispose()
    {
        _presenter.StateChanged -= OnStateChanged;
        _presenter.Dispose();
    }
}
