using System.IO.Compression;
using System.Net;
using System.Text;
using Azure.Core.Pipeline;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Native.Diagnostics;
using SentenceStudio.Telemetry;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Issue 545: the native app's warnings and errors go to Application Insights. Every test
/// here runs the real exporter and its serializer; only the network is replaced, by a
/// transport that records what would have been sent.
/// </summary>
public sealed class NativeTelemetryLogProviderTests : IDisposable
{
    private const string Role = "SentenceStudio.Native.iOS";
    // A key of its own for each test: the exporter keeps one sender per connection string
    // for the life of the process, and each test needs its own transport.
    private readonly string _connection =
        $"InstrumentationKey={Guid.NewGuid():D};IngestionEndpoint=https://ingest.invalid/";

    private readonly string _storage = Path.Combine(Path.GetTempPath(), "ss-telemetry-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_storage))
            Directory.Delete(_storage, recursive: true);
    }

    private NativeTelemetryOptions Options(HttpMessageHandler handler) =>
        new(_connection, Role, "1.2.3", "45", "abc1234", "Version 26.1 (Build 23B85)", _storage)
        {
            Transport = new HttpClientTransport(handler),
        };

    private static Exception Thrown(string message)
    {
        try
        {
            throw new InvalidOperationException(message);
        }
        catch (InvalidOperationException ex)
        {
            return ex;
        }
    }

    [Fact]
    public void AWarningWithItsException_GoesOutWithTheRoleTheBuildAndTheStack()
    {
        var sent = new Recorder();
        using var provider = NativeTelemetryLogProvider.TryCreate(Options(sent))!;
        var logger = provider.CreateLogger("SentenceStudio.Native.Dashboard");

        logger.LogWarning(Thrown("The connection was lost."),
            "Native dashboard load was interrupted at {Destination} after {Attempt} tries.", "Dashboard", 2);
        Assert.True(provider.Flush(TimeSpan.FromSeconds(10)));

        var payload = sent.Payload();
        Assert.Contains("\"ai.cloud.role\":\"" + Role + "\"", payload);
        Assert.Contains("Native dashboard load was interrupted at Dashboard after 2 tries.", payload);
        Assert.Contains("System.InvalidOperationException", payload);
        Assert.Contains("The connection was lost.", payload);
        // The stack: the method that threw.
        Assert.Contains(nameof(Thrown), payload);
        Assert.Contains("\"app.version\":\"1.2.3\"", payload);
        Assert.Contains("\"app.build\":\"45\"", payload);
        Assert.Contains("\"app.commit\":\"abc1234\"", payload);
        Assert.Contains("\"os.version\":\"Version 26.1 (Build 23B85)\"", payload);
        Assert.Contains("\"ai.application.ver\":\"1.2.3\"", payload);
    }

    [Fact]
    public void AnInformationLine_DoesNotGoOut()
    {
        var sent = new Recorder();
        using var provider = NativeTelemetryLogProvider.TryCreate(Options(sent))!;
        var logger = provider.CreateLogger("SentenceStudio.Native.Dashboard");

        Assert.False(logger.IsEnabled(LogLevel.Information));
        logger.LogInformation("The app left the foreground at {Destination}.", "Dashboard");
        logger.LogError("The marker line of this test.");
        Assert.True(provider.Flush(TimeSpan.FromSeconds(10)));

        var payload = sent.Payload();
        Assert.Contains("The marker line of this test.", payload);
        Assert.DoesNotContain("left the foreground", payload);
    }

    [Fact]
    public void TheSyncConflictLine_GoesOutWithoutItsRow_AndNoEmailOrIdLeaves()
    {
        var sent = new Recorder();
        using var provider = NativeTelemetryLogProvider.TryCreate(Options(sent))!;
        var logger = provider.CreateLogger("SentenceStudio.Native.Adapters.NativeOwnerStores");
        const string profile = "7f1c1d0e-5b7a-4a52-9d0c-2f6f3b1a9e11";

        // As the sync library writes it, through the app's "Sync: {Message}" template.
        logger.LogWarning("Sync: {Message}",
            $"[store] Skip conflict for Insert on UserProfile (Id={profile}, Email=learner@example.com, Name=Zebedee)");
        logger.LogWarning("Profile {ProfileId} of {Email} could not be read: {Error}",
            profile, "learner@example.com", "row 3 says hello");
        logger.LogError(Thrown($"No profile for learner@example.com ({profile})."),
            "A background task failed and nothing observed it.");
        Assert.True(provider.Flush(TimeSpan.FromSeconds(10)));

        var payload = sent.Payload();
        Assert.Contains("Sync: Skip conflict [withheld]", payload);
        Assert.Contains("A background task failed and nothing observed it.", payload);
        Assert.Contains("No profile for [email] ([id]).", payload);
        Assert.DoesNotContain("learner@example.com", payload);
        Assert.DoesNotContain("example.com", payload);
        Assert.DoesNotContain(profile, payload);
        Assert.DoesNotContain("Zebedee", payload);
        Assert.DoesNotContain("UserProfile (", payload);
        Assert.DoesNotContain("row 3 says hello", payload);
    }

    [Fact]
    public void WithNoConnectionString_NothingIsRegistered()
    {
        Assert.Null(NativeTelemetryLogProvider.TryCreate(null));
        Assert.Null(NativeTelemetryLogProvider.TryCreate(Options(new Recorder()) with { ConnectionString = " " }));
    }

    [Fact]
    public void ATransportThatThrows_DoesNotThrowIntoTheCaller()
    {
        using var provider = NativeTelemetryLogProvider.TryCreate(Options(new Broken()))!;
        var logger = provider.CreateLogger("SentenceStudio.Native.Dashboard");

        logger.LogError(Thrown("The network connection was lost."), "Unable to load plan.");
        // No exception from either; whether the flush "succeeded" is the exporter's to say.
        provider.Flush(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void ALineWrittenWithNoNetwork_IsKeptInTheFolderItWasGiven()
    {
        // The provider's own transport and a real refused connection (a port nothing listens
        // on): the exporter keeps a batch only for a failure that System.Net.Http raised.
        var closed = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        closed.Start();
        var port = ((IPEndPoint)closed.LocalEndpoint).Port;
        closed.Stop();
        using var provider = NativeTelemetryLogProvider.TryCreate(new NativeTelemetryOptions(
            $"InstrumentationKey={Guid.NewGuid():D};IngestionEndpoint=http://127.0.0.1:{port}/",
            Role, "1.2.3", "45", "abc1234", "Version 26.1 (Build 23B85)", _storage))!;
        var logger = provider.CreateLogger("SentenceStudio.Native.Dashboard");

        logger.LogError(Thrown("The network connection was lost."), "Unable to load plan.");
        provider.Flush(TimeSpan.FromSeconds(20));

        var kept = Directory.Exists(_storage)
            ? Directory.GetFiles(_storage, "*", SearchOption.AllDirectories)
            : [];
        Assert.NotEmpty(kept);
        Assert.Contains(kept, file => File.ReadAllText(file).Contains("Unable to load plan."));
    }

    /// <summary>
    /// Issue 630: the Android head makes a service host each time its activity is made, in
    /// one process, and hands every host the one provider. A host must not close a provider
    /// it was handed, or the second activity's warnings would go nowhere.
    /// </summary>
    [Fact]
    public void AProviderHandedToAServiceHost_StillSendsAfterThatHostIsDisposed()
    {
        var sent = new Recorder();
        using var provider = NativeTelemetryLogProvider.TryCreate(Options(sent))!;

        using (var first = Host(provider))
            first.GetRequiredService<ILogger<NativeTelemetryLogProviderTests>>()
                .LogWarning("A line from the first activity.");
        using var second = Host(provider);
        second.GetRequiredService<ILogger<NativeTelemetryLogProviderTests>>()
            .LogWarning("A line from the second activity.");
        Assert.True(provider.Flush(TimeSpan.FromSeconds(10)));

        var payload = sent.Payload();
        Assert.Contains("A line from the first activity.", payload);
        Assert.Contains("A line from the second activity.", payload);

        static ServiceProvider Host(NativeTelemetryLogProvider export) => new ServiceCollection()
            .AddLogging(logging => logging.AddProvider(export))
            .BuildServiceProvider();
    }

    [Fact]
    public void AConnectionStringThatDoesNotParse_TurnsTheExportOff_WithoutThrowing()
    {
        using var provider = NativeTelemetryLogProvider.TryCreate(
            Options(new Recorder()) with { ConnectionString = "not a connection string" })!;
        provider.CreateLogger("SentenceStudio.Native.Dashboard").LogError("A line.");
        Assert.False(provider.Flush(TimeSpan.FromSeconds(1)));
    }

    [Theory]
    [InlineData("Count", 3, "3")]
    [InlineData("Destination", "Dashboard", "Dashboard")]
    [InlineData("Term", "사과", TelemetryScrub.Withheld)]
    [InlineData("Email", "a@b.co", TelemetryScrub.Withheld)]
    [InlineData("Status", "sent to a@b.co", "sent to [email]")]
    public void AValueGoesOutOnlyWhenItCannotBeLearnerContent(string name, object value, string expected) =>
        Assert.Equal(expected, TelemetryScrub.Value(name, value));

    [Fact]
    public void ALineWithNoTemplate_GoesOutWithoutItsText()
    {
        var (message, values) = TelemetryScrub.Line("free text with a row in it");
        Assert.Equal(TelemetryScrub.NoTemplate, message);
        Assert.Empty(values);
    }

    internal sealed class Recorder : HttpMessageHandler
    {
        private readonly List<string> _bodies = [];

        internal string Payload()
        {
            lock (_bodies)
                return string.Join("\n", _bodies);
        }

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) =>
            SendAsync(request, cancellationToken).GetAwaiter().GetResult();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var bytes = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
            if (request.Content?.Headers.ContentEncoding.Contains("gzip") == true)
            {
                using var unzipped = new MemoryStream();
                await using (var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress))
                    await gzip.CopyToAsync(unzipped, cancellationToken);
                bytes = unzipped.ToArray();
            }
            lock (_bodies)
                _bodies.Add(Encoding.UTF8.GetString(bytes));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"itemsReceived\":1,\"itemsAccepted\":1,\"errors\":[]}",
                    Encoding.UTF8, "application/json"),
            };
        }
    }

    private sealed class Broken : HttpMessageHandler
    {
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The transport is broken.");

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The transport is broken.");
    }
}
