using System.Globalization;
using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Next;

// The Video Watching page (source VideoWatchingScreen): the title with "Open in YouTube", the
// inline YouTube embed at 16:9 and the transcript card with Show/Hide.
internal sealed class VideoWatchingComponent : Component, INextActivity
{
    // Source YouTubePlayer: the privacy-enhanced embed, inline playback and no related videos
    // from other channels; the main frame stays on the embed, its frames on the YouTube hosts.
    private const string EmbedHosts = "youtube-nocookie.com;youtube.com;google.com";
    private readonly NextActivityHost _host;
    private readonly NativeVideoWatchingPresenter _presenter;
    private NativeVideoWatchingState _state = new(NativePhase.Loading);

    internal VideoWatchingComponent(NextActivityHost host)
    {
        _host = host;
        _presenter = host.Services.GetRequiredService<NativeVideoWatchingPresenter>();
        _presenter.StateChanged += OnStateChanged;
    }

    public string TitleKey => NativeVideoWatchingText.Title;

    Component INextActivity.Component => this;

    public async Task OpenAsync(NativeActivityLaunch launch, CancellationToken cancellationToken) =>
        _state = await _presenter.OpenAsync(launch, cancellationToken);

    public async Task ExitAsync(CancellationToken cancellationToken) =>
        _state = await _presenter.ExitAsync(cancellationToken);

    private static string Text(string key) => NextApplicationController.Text(key);

    private void OnStateChanged(NativeVideoWatchingState state)
    {
        _state = state;
        _host.Publish();
    }

    private void ToggleTranscript() => _ = FireAsync(_presenter.ToggleTranscriptAsync);

    private async Task FireAsync(Func<CancellationToken, Task<NativeVideoWatchingState>> action)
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
            _host.Logger?.LogError(ex, "Next Video Watching action failed.");
        }
        _host.Publish();
    }

    // Source target=_blank link: the system opens YouTube or Safari.
    private void OpenInYouTube(Uri uri) => _ = OpenExternalAsync(uri);

    private async Task OpenExternalAsync(Uri uri)
    {
        try
        {
            if (!await NativeExternalLauncher.OpenAsync(uri))
                _host.Logger?.LogWarning("Video Watching could not open the video link.");
        }
        catch (Exception ex)
        {
            _host.Logger?.LogError(ex, "Video Watching could not open the video link.");
        }
    }

    protected override Element Body()
    {
        var state = _state;
        var style = _host.Style();
        var gutter = SourceUiLayout.PageGutter(style.ViewportWidth);
        var items = new List<Element>();
        var centered = false;
        switch (state.Phase)
        {
            case NativePhase.Idle:
            case NativePhase.Loading:
                items.Add(new Progress(NativeVideoWatchingAccess.Loading)
                {
                    Title = string.Empty,
                    AccessibilityText = Text(NativeVideoWatchingText.LoadingVideo),
                });
                items.Add(style.Text("native.video.loading.text", Text(NativeVideoWatchingText.LoadingVideo),
                    SourceTextRole.Body1, NextTextTone.Secondary));
                break;
            case NativePhase.Ready when state.VideoId is { } videoId:
                var title = string.IsNullOrEmpty(state.ResourceTitle)
                    ? Text(NativeVideoWatchingText.DefaultTitle) : state.ResourceTitle;
                items.Add(TitleRow(state, title, style));
                items.Add(Player(videoId, title, style.ViewportWidth - 2 * gutter));
                if (state.HasTranscript)
                    items.Add(TranscriptCard(state, style));
                break;
            default:
                // Error, Empty and Blocked offer only Go Back (source centered danger/secondary text).
                centered = true;
                var empty = state.Phase is NativePhase.Empty or NativePhase.Ready;
                var message = empty ? Text(NativeVideoWatchingText.NoVideo)
                    : state.ErrorArgument is { } argument
                        ? string.Format(CultureInfo.CurrentCulture,
                            Text(state.ErrorKey ?? NativeVideoWatchingText.NoVideo), argument)
                        : Text(state.ErrorKey ?? NativeVideoWatchingText.NoVideo);
                items.Add(empty
                    ? style.Text(NativeVideoWatchingAccess.Empty, message, SourceTextRole.Body1, NextTextTone.Secondary)
                    : style.Alert(NativeVideoWatchingAccess.Error, message, NativeMessageKind.Error));
                items.Add(style.Button(NativeVideoWatchingAccess.GoBack, Text(NativeVideoWatchingText.GoBack),
                    _host.Exit, NextButtonRole.Secondary));
                break;
        }
        // The root is the same Scroll on every path; only its content changes.
        return new Scroll(NativeVideoWatchingAccess.Screen)
        {
            TitleDisplayMode = "inline",
            TabBarHidden = true,
            Title = Text(NativeVideoWatchingText.Title),
            Padding = 0,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children =
            [
                new Surface("native.video.content")
                {
                    Spacing = centered ? 16 : SourceUiLayout.PageGap,
                    FlexibleWidth = true,
                    FrameAlignment = centered ? "center" : "leading",
                    Alignment = centered ? "center" : "leading",
                    PaddingTop = centered ? 48 : 16,
                    PaddingBottom = centered ? 48 : 16,
                    PaddingLeading = gutter,
                    PaddingTrailing = gutter,
                    Children = [.. items],
                },
            ],
        };
    }

    // Source YouTubePlayer: 16:9 at the page width, the referrer is the app's bundle id (the
    // embed refuses playback with error 153 without one).
    private Element Player(string videoId, string title, double width)
    {
        var bundle = NSBundle.MainBundle.BundleIdentifier?.ToLowerInvariant() ?? "sentencestudio";
        return new WebView(NativeVideoWatchingAccess.Player)
        {
            Url = $"https://www.youtube-nocookie.com/embed/{Uri.EscapeDataString(videoId)}?playsinline=1&rel=0",
            Referer = $"https://{bundle}",
            AllowedHosts = EmbedHosts,
            InlineMedia = true,
            Height = Math.Round(Math.Max(1, width) * 9 / 16),
            AccessibilityText = title,
            Loaded = _ => _host.Logger?.LogInformation("Video Watching player loaded."),
            Failed = error => _host.Logger?.LogWarning("Video Watching player failed: {Error}", error),
        };
    }

    // Source title row: h2 title and the small "Open in YouTube" button.
    private Element TitleRow(NativeVideoWatchingState state, string title, NextStyle style)
    {
        var heading = new Surface("native.video.title.frame")
        {
            FlexibleWidth = true,
            FrameAlignment = "leading",
            Alignment = "leading",
            Children = [style.Text(NativeVideoWatchingAccess.Title, title, SourceTextRole.Title2, heading: true)],
        };
        if (state.ExternalUri is not { } uri)
            return heading;
        var label = Text(NativeVideoWatchingText.OpenInYouTube);
        return new Surface("native.video.title.row")
        {
            Axis = "horizontal",
            Spacing = 12,
            FlexibleWidth = true,
            Children =
            [
                heading,
                style.Button(NativeVideoWatchingAccess.OpenInYouTube, label, () => OpenInYouTube(uri),
                    NextButtonRole.Secondary, accessibilityText: NativeVideoWatchingText.Spoken(label)),
            ],
        };
    }

    // Source transcript card: header with Show/Hide, then the pre-wrapped transcript.
    private Surface TranscriptCard(NativeVideoWatchingState state, NextStyle style)
    {
        var toggleLabel = Text(state.ShowTranscript ? NativeVideoWatchingText.Hide : NativeVideoWatchingText.Show);
        var rows = new List<Element>
        {
            // Source: a plain HStack (no container) of the flexible title and the toggle.
            new HStack("native.video.transcript.header")
            {
                Children =
                [
                    ((Element)style.Text("native.video.transcript.title",
                            Text(NativeVideoWatchingText.Transcript), SourceTextRole.Title3, heading: true))
                        .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading),
                    new ActionButton(NativeVideoWatchingAccess.TranscriptToggle)
                    {
                        Style = "plain",
                        AccessibilityText = NativeVideoWatchingText.Spoken(toggleLabel) + ", "
                            + Text(NativeVideoWatchingText.Transcript),
                        Action = ToggleTranscript,
                        // Source: the button itself is 44 pt tall, so the frame goes on the label.
                        Children = [((Element)style.Text("native.video.transcript.toggle.text", toggleLabel,
                                SourceTextRole.Body2, NextTextTone.Secondary))
                            .Frame(minHeight: SourceUiLayout.MinimumTouchHeight)
                            .ContentShape(Shape.Rectangle)],
                    },
                ],
            }.Frame(maxWidth: double.PositiveInfinity),
        };
        if (state.ShowTranscript)
            rows.Add(style.Text(NativeVideoWatchingAccess.TranscriptText, state.Transcript!, SourceTextRole.Body1,
                speechLanguage: state.TranscriptLanguageTag));
        return style.Card(NativeVideoWatchingAccess.Transcript, [.. rows], padding: 16);
    }

    public void Dispose()
    {
        _presenter.StateChanged -= OnStateChanged;
        _presenter.Dispose();
    }
}
