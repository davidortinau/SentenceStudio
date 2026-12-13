using Azure.Core.Pipeline;
using Azure.Monitor.OpenTelemetry.Exporter;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Logs;
using SentenceStudio.Telemetry;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Issue 631: the MAUI apps send their log lines to Application Insights through the same
/// scrub as the native apps. The logger here is built as SentenceStudio.MauiServiceDefaults
/// builds it (formatted message and scopes on, Information and above), and every test runs
/// the real exporter and its serializer; only the network is replaced, by a transport that
/// records what would have been sent.
/// </summary>
public sealed class ScrubbedAzureMonitorLogsTests : IDisposable
{
    private const string Profile = "7f1c1d0e-5b7a-4a52-9d0c-2f6f3b1a9e11";
    private const string Row =
        $"[store] Skip conflict for Insert on UserProfile (Id={Profile}, Email=learner@example.com, Name=Zebedee)";

    private readonly string _storage = Path.Combine(Path.GetTempPath(), "ss-telemetry-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_storage))
            Directory.Delete(_storage, recursive: true);
    }

    /// <summary>What the exporter sends for the lines of <see cref="Write"/>.</summary>
    private string Sent(bool scrubbed)
    {
        Environment.SetEnvironmentVariable("APPLICATIONINSIGHTS_STATSBEAT_DISABLED", "true");
        Environment.SetEnvironmentVariable("APPLICATIONINSIGHTS_SDKSTATS_DISABLED", "true");
        var sent = new NativeTelemetryLogProviderTests.Recorder();
        void Exporter(AzureMonitorExporterOptions exporter)
        {
            // A key of its own: the exporter keeps one sender per connection string.
            exporter.ConnectionString =
                $"InstrumentationKey={Guid.NewGuid():D};IngestionEndpoint=https://ingest.invalid/";
            exporter.StorageDirectory = _storage;
            exporter.EnableLiveMetrics = false;
            exporter.Transport = new HttpClientTransport(sent);
        }

        var services = new ServiceCollection();
        services.AddLogging(logging =>
        {
            // Two registrations, in the order SentenceStudio.MauiServiceDefaults makes them:
            // ConfigureOpenTelemetry turns scopes on, then the exporter is added.
            logging.AddOpenTelemetry(telemetry =>
            {
                telemetry.IncludeFormattedMessage = true;
                telemetry.IncludeScopes = true;
            });
            logging.AddOpenTelemetry(telemetry =>
            {
                if (scrubbed)
                    telemetry.AddScrubbedAzureMonitorLogExporter(Exporter);
                else
                    telemetry.AddAzureMonitorLogExporter(Exporter);
            });
        });
        using var provider = services.BuildServiceProvider();
        Write(provider.GetRequiredService<ILoggerFactory>());
        Assert.True(provider.GetRequiredService<LoggerProvider>().ForceFlush(10_000));
        return sent.Payload();
    }

    private static void Write(ILoggerFactory loggers)
    {
        var logger = loggers.CreateLogger("SentenceStudio.SyncLogger");
        // As the sync library writes it, through the MAUI apps' "Sync: {message}" template.
        logger.LogWarning("Sync: {message}", Row);
        // The MAUI apps send Information and above.
        logger.LogInformation("Profile {ProfileId} of {Email} was read after {Attempt} tries: {Note}",
            Profile, "learner@example.com", 2, "row 3 says hello");
        using (logger.BeginScope(new Dictionary<string, object> { ["Uri"] = "https://api.invalid/profiles/scoped@example.org" }))
            logger.LogError(new InvalidOperationException($"No profile for learner@example.com ({Profile})."),
                "A background task failed and nothing observed it.");
    }

    [Fact]
    public void TheSyncConflictLineAndAnEmailAddress_DoNotLeaveAMauiApp()
    {
        var payload = Sent(scrubbed: true);

        Assert.Contains("Sync: Skip conflict [withheld]", payload);
        Assert.Contains("Profile [withheld] of [withheld] was read after 2 tries: [withheld]", payload);
        Assert.Contains("A background task failed and nothing observed it.", payload);
        // The app made this exception, so under issue 629's rule its message is withheld.
        Assert.Contains("System.InvalidOperationException: [withheld]", payload);
        Assert.DoesNotContain("example.com", payload);
        Assert.DoesNotContain("example.org", payload);
        Assert.DoesNotContain(Profile, payload);
        Assert.DoesNotContain("Zebedee", payload);
        Assert.DoesNotContain("UserProfile (", payload);
        Assert.DoesNotContain("row 3 says hello", payload);
    }

    /// <summary>
    /// The control: the same lines through the exporter alone, which is what the MAUI apps
    /// registered before, carry all of it. Without this the test above could pass because
    /// nothing was sent at all.
    /// </summary>
    [Fact]
    public void WithoutTheScrub_TheSameLinesCarryTheRowTheEmailAndTheId()
    {
        var payload = Sent(scrubbed: false);

        Assert.Contains("Zebedee", payload);
        Assert.Contains("learner@example.com", payload);
        Assert.Contains("scoped@example.org", payload);
        Assert.Contains(Profile, payload);
        Assert.Contains("row 3 says hello", payload);
    }
}
