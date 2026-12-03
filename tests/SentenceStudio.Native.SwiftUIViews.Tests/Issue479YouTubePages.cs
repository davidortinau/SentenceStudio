using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.SwiftUI;
using SentenceStudio.Native.Features.Import;
using SentenceStudio.Native.iOS.Features.Import;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

// Issue 479: the two YouTube pages read their coordinator's State, and a coordinator fills it
// only through OpenAsync and the calls after it, from an INativeYouTubeImport and for the owner
// a DeviceUserScopeProvider names. With null for both, the whole pages could be built only as
// they are before they open, and their loaded sections only by calling the views' private
// builders with a state. Here both coordinators are the app's own, opened for an owner over an
// import service that answers from memory: two channels, three imports (a failed one of no
// channel, a completed one of the first channel, one of a channel no longer listed that has
// been running for an hour), a video link with two caption tracks and its transcript, and the
// first channel's four videos (failed, imported, in progress, new). Nothing reaches the
// network, the API or a database.
sealed class Issue479YouTubePages : IDisposable
{
    public const string Owner = "view-test-owner";
    public const string ChannelId = "c-1";
    public static readonly DateTime Created = new(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);

    private Issue479YouTubePages(YouTubeImportCoordinator import, YouTubeChannelCoordinator channel) =>
        (Import, Channel) = (import, channel);

    public YouTubeImportCoordinator Import { get; }

    public YouTubeChannelCoordinator Channel { get; }

    // As the app passes them (ApplicationController.YouTube.cs): a resource, Add Channel and a
    // channel's page all open, so the toolbar has Add Channel and a channel's row opens.
    public YouTubeImportActions Actions { get; } = new(_ => { }, () => { }, _ => { });

    public static Issue479YouTubePages Open()
    {
        var userScope = new DeviceUserScopeProvider();
        userScope.SetActiveUser(Owner);
        var service = new LoadedImport();
        // The clock is an hour after the imports were made, so the one still running is stuck
        // (it shows Retry); the polling of running imports never comes round in a case.
        var import = new YouTubeImportCoordinator(service, userScope,
            NullLogger<YouTubeImportCoordinator>.Instance, () => Created.AddHours(1), TimeSpan.FromDays(1));
        var channel = new YouTubeChannelCoordinator(service, userScope,
            NullLogger<YouTubeChannelCoordinator>.Instance, TimeSpan.Zero);
        try
        {
            if (!Issue356Scratch.Wait(() => import.OpenAsync(Owner)))
                throw new Exception("The YouTube import page did not open for the view tests' owner.");
            import.SetVideoUrl("https://youtu.be/a");
            Issue356Scratch.Wait(import.FetchTranscriptsAsync);
            if (!Issue356Scratch.Wait(() => channel.OpenAsync(Owner, ChannelId)))
                throw new Exception("The YouTube channel page did not open for the view tests' owner.");
            Issue356Scratch.Wait(channel.CheckForNewVideosAsync);
            // What the pages are built from, so that a page with nothing loaded is said here
            // and not walked as an empty page.
            var loaded = import.State;
            if (loaded is not { Open: true, Blocked: false, IsLoadingChannels: false, IsLoadingImports: false,
                    Channels.Length: 2, DisplayedImports.Length: 3, Tracks.Length: 2, HasTranscript: true, Error: null }
                || !loaded.Messages.IsEmpty)
                throw new Exception($"The YouTube import page is not loaded as the cases need it: {loaded.Channels.Length} channels, "
                    + $"{loaded.DisplayedImports.Length} imports, {loaded.Tracks.Length} caption tracks, a transcript: {loaded.HasTranscript}, "
                    + $"error: {loaded.Error?.Key}, messages: {loaded.Messages.Length}.");
            var videos = channel.State;
            if (videos is not { Open: true, Blocked: false, IsLoading: false, ShowsDiscovery: true,
                    HasCheckedVideos: true, Videos.Length: 4, Error: null, DiscoveryError: null })
                throw new Exception($"The YouTube channel page is not loaded as the cases need it: {videos.Videos.Length} videos, "
                    + $"its discovery shows: {videos.ShowsDiscovery}, checked: {videos.HasCheckedVideos}, "
                    + $"error: {videos.Error?.Key ?? videos.DiscoveryError?.Key}.");
            return new Issue479YouTubePages(import, channel);
        }
        catch
        {
            import.Dispose();
            channel.Dispose();
            throw;
        }
    }

    // The whole import page on one of its tabs, as the app builds it.
    public SwiftView ImportPage(YouTubeImportTab tab, SourceUiStyle style, Func<string, string> text)
    {
        Import.SwitchTab(tab);
        return YouTubeImportView.Page(Import, style, text, Actions);
    }

    // The whole channel page: the first channel's form and its checked videos.
    public SwiftView ChannelPage(SourceUiStyle style, Func<string, string> text) =>
        YouTubeChannelView.Page(Channel, style, text);

    public void Dispose()
    {
        Import.Dispose();
        Channel.Dispose();
    }

    // The pages' calls, answered from memory for the owner the pages opened for. A call the
    // cases do not make (a save, a retry, an import started) throws: a case that presses one
    // has to say what it should do.
    private sealed class LoadedImport : INativeYouTubeImport
    {
        private readonly MonitoredChannel[] _channels =
        [
            new()
            {
                Id = ChannelId, UserProfileId = Owner, ChannelUrl = "https://www.youtube.com/@channel",
                ChannelName = "Korean vlogs", ChannelHandle = "@koreanvlogs", YouTubeChannelId = "UC-view-test",
                Language = "Korean", CheckIntervalHours = 24, IsActive = true, LastCheckedAt = Created,
            },
            new()
            {
                Id = "c-2", UserProfileId = Owner, ChannelUrl = "https://www.youtube.com/@handleonly",
                ChannelHandle = "@handleonly", Language = "Korean", CheckIntervalHours = 24, IsActive = false,
            },
        ];

        // Each import is also the newest import of one of the channel's videos.
        private readonly NativeYouTubeImportRecord[] _imports =
        [
            new("1", "a", "Vlog one", "https://youtu.be/a", null, VideoImportStatus.Failed, null, null, Created, null),
            new("2", "b", "Vlog two", "https://youtu.be/b", ChannelId, VideoImportStatus.Completed, null, "res-1", Created, Created),
            new("3", "c", "Vlog three", "https://youtu.be/c", "c-gone", VideoImportStatus.GeneratingVocabulary, null, null, Created, null),
        ];

        private readonly NativeYouTubeVideo[] _videos =
        [
            new("a", "Vlog one", "https://youtu.be/a"),
            new("b", "Vlog two", "https://youtu.be/b"),
            new("c", "Vlog three", "https://youtu.be/c"),
            new("d", "Vlog four", "https://youtu.be/d"),
        ];

        private static Task<T> For<T>(string owner, T value) => owner == Owner
            ? Task.FromResult(value)
            : throw new UnauthorizedAccessException("The view tests' import service answers its own owner only.");

        private static NotSupportedException NotInACase(string call) =>
            new($"The view tests' import service does not {call}: a case that needs it has to say what it does.");

        public Task<string?> GetTargetLanguageAsync(string owner, CancellationToken cancellationToken) =>
            For<string?>(owner, "Korean");

        public Task<string?> GetVideoTitleAsync(string owner, string videoUrl, CancellationToken cancellationToken) =>
            For<string?>(owner, "Vlog one");

        public Task<IReadOnlyList<TranscriptTrack>> GetTracksAsync(
            string owner, string videoUrl, CancellationToken cancellationToken) =>
            For<IReadOnlyList<TranscriptTrack>>(owner,
            [
                new() { LanguageCode = "ko", LanguageName = "Korean" },
                new() { LanguageCode = "en", LanguageName = "English", IsAutoGenerated = true },
            ]);

        public Task<string> DownloadTranscriptAsync(
            string owner, TranscriptTrack track, CancellationToken cancellationToken) =>
            For(owner, "오늘은 날씨가 맑아요.");

        public Task<string> PolishAsync(
            string owner, string transcript, string? languageCode, CancellationToken cancellationToken) =>
            throw NotInACase("polish a transcript");

        public Task<NativeYouTubeSaved> SaveResourceAsync(
            string owner, NativeYouTubeResourceDraft draft, CancellationToken cancellationToken) =>
            throw NotInACase("save a resource");

        public Task<IReadOnlyList<MonitoredChannel>> ListChannelsAsync(string owner, CancellationToken cancellationToken) =>
            For<IReadOnlyList<MonitoredChannel>>(owner, _channels);

        public Task UpdateChannelAsync(string owner, MonitoredChannel channel, CancellationToken cancellationToken) =>
            throw NotInACase("update a channel");

        public Task<IReadOnlyList<NativeYouTubeImportRecord>> ListImportsAsync(
            string owner, CancellationToken cancellationToken) =>
            For<IReadOnlyList<NativeYouTubeImportRecord>>(owner, _imports);

        public Task<IReadOnlyList<NativeYouTubeImportRecord>> ListLatestImportsForVideosAsync(
            string owner, IReadOnlyCollection<string> videoIds, CancellationToken cancellationToken) =>
            For<IReadOnlyList<NativeYouTubeImportRecord>>(owner,
                [.. _imports.Where(import => import.VideoId is { } id && videoIds.Contains(id))]);

        public Task RetryImportAsync(string owner, string importId, CancellationToken cancellationToken) =>
            throw NotInACase("retry an import");

        public Task<NativeYouTubeChannelAdded> AddChannelAsync(
            string owner, MonitoredChannel channel, CancellationToken cancellationToken) =>
            throw NotInACase("add a channel");

        public Task<(bool Resolved, string? Error)> ResolveChannelAsync(
            string owner, MonitoredChannel channel, CancellationToken cancellationToken) =>
            throw NotInACase("resolve a channel");

        public Task<IReadOnlyList<NativeYouTubeVideo>> GetRecentVideosAsync(
            string owner, MonitoredChannel channel, int maxResults, CancellationToken cancellationToken) =>
            For<IReadOnlyList<NativeYouTubeVideo>>(owner, [.. _videos.Take(maxResults)]);

        public Task StartImportAsync(
            string owner, NativeYouTubeImportRequest request, CancellationToken cancellationToken) =>
            throw NotInACase("start an import");
    }
}
