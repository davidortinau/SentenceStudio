using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SentenceStudio.Abstractions;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;
using SentenceStudio.Services.Starting;
using SentenceStudio.WebUI.Services;
using YoutubeExplode.Common;
using YoutubeExplode.Videos;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>What the activity pages need to offer something to add, as AddBlazorUIServices registers it, over the fixture's stores.</summary>
internal static class ActivityMaterialServices
{
    public static IServiceCollection AddActivityMaterial(this IServiceCollection services)
    {
        services.AddHttpClient();
        services.TryAddSingleton<FakeYouTube>();
        services.TryAddSingleton<IYouTubeImportService>(sp => sp.GetRequiredService<FakeYouTube>());
        services.TryAddSingleton<SentenceStudio.Data.LearningResourceRepository>();
        services.TryAddSingleton<AiService>();
        services.TryAddSingleton<TranscriptFormattingService>();
        services.TryAddSingleton<ProgressCacheService>();
        services.TryAddSingleton<IStarterWordWriter, StarterWordWriter>();
        services.TryAddScoped<IActivityMaterialSource, ActivityMaterialSource>();
        services.TryAddScoped<ActivityMaterialOffers>();
        return services;
    }
}

/// <summary>YouTube as a test sets it up; it keeps the links it was asked for.</summary>
internal sealed class FakeYouTube : IYouTubeImportService
{
    public List<string> Asked { get; } = [];
    public List<TranscriptTrack> Tracks { get; set; } = [];
    public string Captions { get; set; } = "안녕하세요. 오늘은 날씨가 좋아요.";
    public Exception? Fails { get; set; }

    /// <summary>Holds the next answers back until it is set.</summary>
    public TaskCompletionSource? Hold { get; set; }

    public async Task<Video> GetVideoMetadataAsync(string videoUrl, CancellationToken cancellationToken = default)
    {
        Asked.Add(videoUrl);
        if (Hold is { } hold)
            await hold.Task;
        return Fails is { } error ? throw error
            : new(VideoId.Parse(videoUrl), "A video", new Author("UCuAXFkgsw1L7xaCfnd5JJOw", "A channel"), DateTimeOffset.UnixEpoch, string.Empty, null, [], [], new Engagement(0, 0, 0));
    }

    public Task<List<TranscriptTrack>> GetAvailableTranscriptsAsync(string videoUrl, CancellationToken cancellationToken = default)
    {
        Asked.Add(videoUrl);
        return Task.FromResult(Tracks);
    }

    public Task<string> DownloadTranscriptTextAsync(TranscriptTrack track, CancellationToken cancellationToken = default) => Task.FromResult(Captions);

    public Task<SentenceStudio.Shared.Models.StreamHistory> ExtractAudioClipAsync(string videoUrl, double startTime, double duration) => throw new NotSupportedException();
}
