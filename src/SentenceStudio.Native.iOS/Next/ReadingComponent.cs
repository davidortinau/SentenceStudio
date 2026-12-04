using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next.Elements;

namespace SentenceStudio.Native.iOS.Next;

// The Reading page. Texts and automation IDs match the old head's ReadingScreen.
// Waits for Next runtime (each part has an interim form here):
// - a wrapping flow layout for the passage (rows of words split by a character budget);
// - BottomInset for the transport footer (a Section above the passage);
// - a sheet for the word panel (an inline Section);
// - scroll-to an anchor for the current sentence;
// - typography, color, underline and a selected-sentence tint (the current sentence has a symbol);
// - determinate progress for audio generation (a caption with the percent);
// - a toast for success notices (an inline caption; Toast is in .8 but not adopted here yet);
// - speech language (in .8, not adopted here yet) and the double-tap "play from sentence"
//   accessibility action;
// - the viewport width for the wide-screen font size slider (not shown, as on a phone).
internal sealed class ReadingComponent : Component, INextActivity
{
    private static readonly char[] Whitespace = [' ', '\t', '\n', '\r', '\u00A0', '\u3000'];
    private readonly NextActivityHost _host;
    private readonly NativeReadingPresenter _presenter;
    private NativeReadingState _state = new(NativePhase.Loading);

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
        var sections = new List<Element>();
        switch (state.Phase)
        {
            case NativePhase.Idle:
            case NativePhase.Loading:
                sections.Add(new Section("native.reading.status")
                {
                    Children = [new Progress(NativeReadingAccess.Loading)
                    {
                        Title = Text(NativeReadingText.LoadingPassage)
                    }]
                });
                break;
            case NativePhase.Ready:
                sections.Add(Header(state));
                if (state.SentenceCount > 0)
                    sections.Add(Controls(state));
                if (state.WordPanel is { } panel)
                    sections.Add(WordPanel(panel));
                sections.AddRange(Passage(state));
                break;
            default:
                // Error, Empty and Blocked offer only Go Back.
                var empty = state.Phase == NativePhase.Empty;
                sections.Add(new Section("native.reading.failure")
                {
                    Children =
                    [
                        new Text(empty ? NativeReadingAccess.Empty : NativeReadingAccess.Error)
                        {
                            Value = Text(state.ErrorKey ?? NativeReadingText.NoContent)
                        },
                        new ActionButton(NativeReadingAccess.GoBack)
                        {
                            Title = Text(NativeReadingText.GoBack),
                            Symbol = "chevron.backward",
                            Action = _host.Exit,
                        },
                    ],
                });
                break;
        }
        return new Form(NativeReadingAccess.Screen)
        {
            TabBarHidden = true,
            BackgroundLight = NextRoles.Page,
            BackgroundDark = NextRoles.Page,
            RowBackgroundLight = NextRoles.Card,
            RowBackgroundDark = NextRoles.Card,
            Title = Text(NativeReadingText.Title),
            Children = [.. sections],
        };
    }

    private Section Header(NativeReadingState state)
    {
        var children = new List<Element>();
        if (state.ResourceTitle is { Length: > 0 } title)
            children.Add(new Text(NativeReadingAccess.Title) { Value = title });
        if (state.Notice is { } notice)
            children.Add(new Caption(NativeReadingAccess.Notice) { Value = notice.Format(Text) });
        if (state.AudioStatusKey is { } key)
        {
            var message = state.AudioStatusDetail is { } detail
                ? string.Format(CultureInfo.CurrentCulture, Text(key), detail) : Text(key);
            if (state.IsGeneratingAudio)
            {
                if (state.AudioProgress > 0)
                    message += $" ({state.AudioProgress.ToString("P0", CultureInfo.CurrentCulture)})";
                children.Add(new Progress(NativeReadingAccess.AudioBanner) { Title = message });
            }
            else
                children.Add(new Caption(NativeReadingAccess.AudioStatus) { Value = message });
        }
        return new Section("native.reading.header") { Children = [.. children] };
    }

    // Source footer: Previous, Play/Pause, Next, the counter and time, and the speed menu.
    private Section Controls(NativeReadingState state) => new(NativeReadingAccess.Footer)
    {
        Children =
        [
            new ActionButton(NativeReadingAccess.PlayPause)
            {
                Title = Text(state.IsPlaying ? NativeReadingText.Pause : NativeReadingText.Play),
                Symbol = state.IsPlaying ? "pause.fill" : "play.fill",
                IsEnabled = state.CanTogglePlayback,
                Action = () => Fire(_presenter.TogglePlaybackAsync),
            },
            new ActionButton(NativeReadingAccess.Previous)
            {
                Title = Text(NativeReadingText.PreviousSentence),
                Symbol = "backward.fill",
                IsEnabled = state.CanNavigate,
                Action = () => Fire(_presenter.PreviousSentenceAsync),
            },
            new ActionButton(NativeReadingAccess.Next)
            {
                Title = Text(NativeReadingText.NextSentence),
                Symbol = "forward.fill",
                IsEnabled = state.CanNavigate,
                Action = () => Fire(_presenter.NextSentenceAsync),
            },
            new Caption(NativeReadingAccess.SentenceCounter)
            {
                Value = $"{state.SentenceCounter} \u00b7 {state.TimeDisplay}"
            },
            new Picker(NativeReadingAccess.Speed)
            {
                Title = Text(NativeReadingText.PlaybackSpeed),
                Options = [.. NativeReadingPresenter.PlaybackSpeeds.Select(speed => new PickerOption
                {
                    Value = SpeedValue(speed),
                    Title = speed.ToString("0.0#", CultureInfo.CurrentCulture) + "\u00d7",
                })],
                Selection = SpeedValue(state.PlaybackSpeed),
                Changed = value =>
                {
                    if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var speed)
                        && speed != _state.PlaybackSpeed)
                        Fire(token => _presenter.SetPlaybackSpeedAsync(speed, token));
                },
            },
        ],
    };

    private static string SpeedValue(float speed) => speed.ToString("0.0#", CultureInfo.InvariantCulture);

    // Source word sheet, inline until Next has a sheet.
    private Section WordPanel(NativeReadingWordPanel panel)
    {
        var children = new List<Element>
        {
            new Text(NativeReadingAccess.WordPanelWord) { Value = panel.Word },
        };
        if (panel.IsTranslating)
            children.Add(new Progress(NativeReadingAccess.WordPanelLookingUp)
            {
                Title = Text(NativeReadingText.LookingUp)
            });
        else
            children.Add(new Caption(NativeReadingAccess.WordPanelDefinition)
            {
                Value = panel.Definition == NativeReadingPresenter.TranslationUnavailableMarker
                    ? Text(NativeReadingText.TranslationUnavailable) : panel.Definition
            });
        if (panel.IsInVocabulary)
            children.Add(new Caption(NativeReadingAccess.WordPanelInVocabulary)
            {
                Value = Text(NativeReadingText.InYourVocab)
            });
        else if (panel.IsSaving)
            children.Add(new Progress(NativeReadingAccess.WordPanelSaving) { Title = Text(NativeReadingText.Saving) });
        else if (!panel.IsTranslating)
            children.Add(new ActionButton(NativeReadingAccess.WordPanelSave)
            {
                Title = Text(NativeReadingText.RememberThisWord),
                Symbol = "plus.circle",
                IsEnabled = panel.CanSave,
                Action = () => Fire(_presenter.SaveWordAsync),
            });
        children.Add(new ActionButton(NativeReadingAccess.WordPanelClose)
        {
            Title = Text(NativeReadingText.Close),
            Symbol = "xmark",
            Action = () => Fire(_presenter.CloseWordPanelAsync),
        });
        return new Section(NativeReadingAccess.WordPanel) { Children = [.. children] };
    }

    // InteractiveText: one Section per sentence, rows of word buttons. Each word carries the
    // punctuation after it; punctuation before a word (an opening quote) leads it.
    private IEnumerable<Section> Passage(NativeReadingState state)
    {
        var budget = Math.Max(10, 560 / Math.Max(1, state.FontSize));
        var pendingLead = string.Empty;
        foreach (var sentence in state.Sentences)
        {
            var chunks = new List<(NativeReadingToken? Word, string Text)>();
            foreach (var token in sentence.Tokens)
            {
                if (token.IsWord)
                {
                    chunks.Add((token, pendingLead + token.Text));
                    pendingLead = string.Empty;
                    continue;
                }
                var rest = token.Text;
                if (rest.Length > 0 && chunks.Count > 0 && pendingLead.Length == 0
                    && !char.IsWhiteSpace(rest[0]))
                {
                    var split = rest.IndexOfAny(Whitespace);
                    var attached = split < 0 ? rest : rest[..split];
                    chunks[^1] = (chunks[^1].Word, chunks[^1].Text + attached);
                    rest = split < 0 ? string.Empty : rest[split..];
                }
                pendingLead += string.Concat(rest.Where(character => !char.IsWhiteSpace(character)));
            }
            if (pendingLead.Length > 0 && sentence.Index == state.SentenceCount - 1)
            {
                chunks.Add((null, pendingLead));
                pendingLead = string.Empty;
            }
            var current = sentence.Index == state.CurrentSentenceIndex;
            var rows = new List<Element>();
            var row = new List<Element>();
            var length = 0;
            if (current)
            {
                row.Add(new Symbol($"native.reading.sentence.{sentence.Index}.current") { Name = "speaker.wave.2.fill" });
                length += 2;
            }
            foreach (var (word, label) in chunks)
            {
                if (row.Count > 0 && length + label.Length > budget)
                {
                    rows.Add(Row(sentence.Index, rows.Count, row));
                    row = [];
                    length = 0;
                }
                row.Add(word is null
                    ? new Text($"native.reading.sentence.{sentence.Index}.trail") { Value = label }
                    : WordButton(word, label));
                length += label.Length + 1;
            }
            if (row.Count > 0)
                rows.Add(Row(sentence.Index, rows.Count, row));
            yield return new Section($"{NativeReadingAccess.Passage}.{sentence.Index}") { Children = [.. rows] };
        }
    }

    private static HStack Row(int sentence, int index, List<Element> children) =>
        new($"native.reading.sentence.{sentence}.row.{index}")
        {
            Children = [.. children, new Spacer($"native.reading.sentence.{sentence}.row.{index}.end")]
        };

    private Button WordButton(NativeReadingToken word, string label)
    {
        var tokenId = word.Id;
        return new Button(word.AccessibilityId)
        {
            Action = () => Fire(token => _presenter.TapWordAsync(tokenId, token)),
            Children = [new Text(word.AccessibilityId + ".label") { Value = label }],
        };
    }

    public void Dispose()
    {
        _presenter.StateChanged -= OnStateChanged;
        _presenter.Dispose();
    }
}
