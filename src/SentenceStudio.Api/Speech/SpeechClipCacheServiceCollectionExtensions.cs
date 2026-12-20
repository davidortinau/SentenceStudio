using Azure.Storage.Blobs;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SentenceStudio.Api.Media;

namespace SentenceStudio.Api.Speech;

/// <summary>Wires the speech clip cache to the <c>media</c> blob container (<see cref="MediaContainer"/>).</summary>
/// <remarks>
/// With no connection string, the cache is off and every request goes to the provider, exactly as
/// before.
/// </remarks>
public static class SpeechClipCacheServiceCollectionExtensions
{
    public const string SectionName = "SpeechCache";
    public const string ConnectionName = MediaContainer.ConnectionName;
    public const string DefaultContainerName = MediaContainer.DefaultContainerName;

    public static IServiceCollection AddSpeechClipCache(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var (store, description) = CreateStore(configuration, environment);
        if (store is not null)
        {
            services.TryAddSingleton<ISpeechClipStore>(store);
        }

        // A test host can register its own ISpeechClipStore before or after this; the cache
        // resolves whichever is in the container when it is first used.
        services.TryAddSingleton(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<SpeechClipCache>>();
            var resolved = sp.GetService<ISpeechClipStore>();
            logger.LogInformation(
                "Speech cache {State}. {Configuration}",
                resolved is null ? "disabled" : "enabled",
                resolved is null || ReferenceEquals(resolved, store) ? description : "Store=Substituted");
            return new SpeechClipCache(logger, resolved);
        });

        return services;
    }

    /// <summary>Builds the blob store, or explains why there is none. Never throws: the cache is optional.</summary>
    internal static (ISpeechClipStore? Store, string Description) CreateStore(
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        if (!configuration.GetValue($"{SectionName}:Enabled", true))
        {
            return (null, "Reason=TurnedOff");
        }

        var (read, description) = MediaContainer.Create(configuration, environment, ReadOptions());
        if (read is null)
        {
            return (null, description);
        }

        var (write, _) = MediaContainer.Create(configuration, environment, WriteOptions());
        return (new AzureBlobSpeechClipStore(read, write), $"{description} Prefix={SpeechClipCacheKey.Prefix}");
    }

    /// <summary>
    /// Reads never retry either: <see cref="SpeechClipCacheTimeouts"/> cancels a plain read after
    /// 2 s, before a second attempt could start, and a read that fails is simply generated.
    /// </summary>
    private static BlobClientOptions ReadOptions()
    {
        var options = new BlobClientOptions();
        options.Retry.MaxRetries = 0;
        options.Retry.NetworkTimeout = TimeSpan.FromSeconds(10);
        return options;
    }

    /// <summary>
    /// Writes never retry: the response waits on the write, and a clip that misses its one attempt
    /// is simply generated again next time.
    /// </summary>
    private static BlobClientOptions WriteOptions()
    {
        var options = new BlobClientOptions();
        options.Retry.MaxRetries = 0;
        options.Retry.NetworkTimeout = TimeSpan.FromSeconds(10);
        return options;
    }
}
