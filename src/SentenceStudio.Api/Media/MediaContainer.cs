using Azure.Identity;
using Azure.Storage.Blobs;
using SentenceStudio.Api.Security.DataProtection;

namespace SentenceStudio.Api.Media;

/// <summary>
/// The <c>media</c> blob container the speech clip cache and the scene photos share.
/// </summary>
/// <remarks>
/// Aspire injects <c>ConnectionStrings:media-container</c>: the Azurite connection string locally,
/// and <c>Endpoint=https://...;ContainerName=media</c> in Azure, where the managed identity
/// (DefaultAzureCredential, as for Foundry) authenticates.
/// </remarks>
public static class MediaContainer
{
    public const string ConnectionName = "media-container";
    public const string DefaultContainerName = "media";

    private const string EndpointSegment = "Endpoint=";

    /// <summary>
    /// Builds a client for the container, or explains why there is none. Never throws, and never
    /// repeats the connection string (it can carry an account key).
    /// </summary>
    public static (BlobContainerClient? Container, string Description) Create(
        IConfiguration configuration,
        IHostEnvironment environment,
        BlobClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        // Tests boot the real Program; never let one reach an Azure endpoint with the machine's
        // credential. Same rule as the coach key ring.
        if (environment.IsEnvironment(CoachDataProtectionServiceCollectionExtensions.TestingEnvironmentName))
        {
            return (null, "Reason=TestingEnvironment");
        }

        var connectionString = configuration.GetConnectionString(ConnectionName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return (null, "Reason=NoConnectionString");
        }

        var (target, containerName) = CoachKeyRingPlanner.SplitConnectionString(connectionString, DefaultContainerName);

        try
        {
            var useIdentity = target.StartsWith(EndpointSegment, StringComparison.OrdinalIgnoreCase);
            var container = useIdentity
                ? new BlobContainerClient(ContainerUri(target, containerName), new DefaultAzureCredential(), options)
                : new BlobContainerClient(target, containerName, options);
            var mode = useIdentity ? "ManagedIdentity" : "ConnectionString";
            return (container, $"Mode={mode} Container={containerName}");
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or UriFormatException)
        {
            return (null, $"Reason=InvalidConnectionString ExceptionType={ex.GetType().Name}");
        }
    }

    private static Uri ContainerUri(string target, string containerName)
    {
        var endpoint = target[EndpointSegment.Length..].Split(';')[0].Trim().TrimEnd('/');
        return new Uri($"{new Uri(endpoint, UriKind.Absolute).AbsoluteUri.TrimEnd('/')}/{containerName}");
    }
}
