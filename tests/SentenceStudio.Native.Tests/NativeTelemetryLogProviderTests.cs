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

    private static Exception ThrownByTheFramework()
    {
        try
        {
            return new InvalidOperationException(Array.Empty<int>().First().ToString());
        }
        catch (InvalidOperationException ex)
        {
            return ex;
        }
    }

    private static Exception Caught(Action act)
    {
        try
        {
            act();
        }
        catch (Exception ex)
        {
            return ex;
        }
        throw new InvalidOperationException("The action was expected to throw.");
    }

    [Fact]
    public void AWarningWithItsException_GoesOutWithTheRoleTheBuildAndTheStack()
    {
        var sent = new Recorder();
        using var provider = NativeTelemetryLogProvider.TryCreate(Options(sent))!;
        var logger = provider.CreateLogger("SentenceStudio.Native.Dashboard");

        // Thrown by the framework, whose message quotes nothing: only such a message goes
        // out (issue 629). One the app wrote does not; see the tests further down.
        logger.LogWarning(ThrownByTheFramework(),
            "Native dashboard load was interrupted at {Destination} after {Attempt} tries.", "Dashboard", 2);
        Assert.True(provider.Flush(TimeSpan.FromSeconds(10)));

        var payload = sent.Payload();
        Assert.Contains("\"ai.cloud.role\":\"" + Role + "\"", payload);
        Assert.Contains("Native dashboard load was interrupted at Dashboard after 2 tries.", payload);
        Assert.Contains("System.InvalidOperationException", payload);
        Assert.Contains("Sequence contains no elements", payload);
        // As an exception record, not as text.
        Assert.Contains("\"baseType\":\"ExceptionData\"", payload);
        // The stack: the method it was thrown under.
        Assert.Contains(nameof(ThrownByTheFramework), payload);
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
        // The app wrote that exception's message, so none of it goes (issue 629): its type does.
        Assert.Contains("System.InvalidOperationException: [withheld]", payload);
        Assert.DoesNotContain("No profile for", payload);
        Assert.DoesNotContain("learner@example.com", payload);
        Assert.DoesNotContain("example.com", payload);
        Assert.DoesNotContain(profile, payload);
        Assert.DoesNotContain("Zebedee", payload);
        Assert.DoesNotContain("UserProfile (", payload);
        Assert.DoesNotContain("row 3 says hello", payload);
    }

    // Issue 629. A learner's sentence, with a part in plain letters: the payload is JSON and
    // may write Hangul as escapes, which a search for the Hangul alone would not find.
    private const string Sentence = "My grandmother lives in Busan 할머니는 부산에 살아요";

    [Fact]
    public void AnExceptionTheAppThrew_GoesOutWithItsTypeAndItsStack_WithoutItsMessage()
    {
        var sent = new Recorder();
        using var provider = NativeTelemetryLogProvider.TryCreate(Options(sent))!;
        var logger = provider.CreateLogger("SentenceStudio.Native.Activities.Writing");

        logger.LogError(Thrown($"The AI could not grade '{Sentence}' for the resource Family Letters."),
            "Native writing grade failed after {Attempt} tries.", 2);
        Assert.True(provider.Flush(TimeSpan.FromSeconds(10)));

        var payload = sent.Payload();
        Assert.DoesNotContain("grandmother", payload);
        Assert.DoesNotContain("Busan", payload);
        Assert.DoesNotContain("할머니", payload);
        Assert.DoesNotContain("Family Letters", payload);
        Assert.DoesNotContain("could not grade", payload);
        // What still goes: the line, the exception's type and where it was thrown.
        Assert.Contains("Native writing grade failed after 2 tries.", payload);
        Assert.Contains("System.InvalidOperationException: [withheld]", payload);
        Assert.Contains(nameof(Thrown), payload);
    }

    [Fact]
    public void AnExceptionTheAppWrappedAroundTheFrameworks_KeepsOnlyTheFrameworksMessage()
    {
        var sent = new Recorder();
        using var provider = NativeTelemetryLogProvider.TryCreate(Options(sent))!;
        var logger = provider.CreateLogger("SentenceStudio.Shared.Services.TranscriptFormattingService");

        var wrapped = Caught(() =>
        {
            try
            {
                Array.Empty<int>().First();
            }
            catch (InvalidOperationException ex)
            {
                throw new Exception($"Failed to polish '{Sentence}': {ex.Message}", ex);
            }
        });
        logger.LogError(wrapped, "Transcript polish failed.");
        Assert.True(provider.Flush(TimeSpan.FromSeconds(10)));

        var payload = sent.Payload();
        Assert.Contains("System.Exception: [withheld]", payload);
        Assert.Contains("System.InvalidOperationException: Sequence contains no elements", payload);
        Assert.DoesNotContain("grandmother", payload);
        Assert.DoesNotContain("Failed to polish", payload);
    }

    /// <summary>
    /// The framework's own messages that quote the value they failed on: a missing key, a
    /// key added twice, text that is not a number, a value no enum has.
    /// </summary>
    [Fact]
    public void AFrameworkMessageThatQuotesAValue_DoesNotGoOut()
    {
        var sent = new Recorder();
        using var provider = NativeTelemetryLogProvider.TryCreate(Options(sent))!;
        var logger = provider.CreateLogger("SentenceStudio.Native.Vocabulary");
        const string term = "grandmother-term";
        var byTerm = new Dictionary<string, int> { [term + "-held"] = 1 };

        logger.LogError(Caught(() => _ = byTerm[term + "-missing"]), "A lookup failed.");
        logger.LogError(Caught(() => byTerm.Add(term + "-held", 2)), "An add failed.");
        logger.LogError(Caught(() => int.Parse(term + "-number")), "A parse failed.");
        logger.LogError(Caught(() => Enum.Parse<LogLevel>(term + "-enum")), "An enum parse failed.");
        Assert.True(provider.Flush(TimeSpan.FromSeconds(10)));

        var payload = sent.Payload();
        Assert.DoesNotContain(term, payload);
        Assert.Contains("A lookup failed.", payload);
        Assert.Contains("System.Collections.Generic.KeyNotFoundException: [withheld]", payload);
        Assert.Contains("System.ArgumentException: [withheld]", payload);
        Assert.Contains("System.FormatException: [withheld]", payload);
    }

    [Fact]
    public async Task AnExceptionThatWasMadeAndNeverThrownWhereItWasMade_DoesNotSendItsMessage()
    {
        var sent = new Recorder();
        using var provider = NativeTelemetryLogProvider.TryCreate(Options(sent))!;
        var logger = provider.CreateLogger("SentenceStudio.Native.Vocabulary");

        // Never thrown: no stack says who wrote the message.
        logger.LogError(new InvalidOperationException($"Made, not thrown: {Sentence}"), "The first line.");
        // Thrown only by the task that carried it: the stack starts in the framework.
        Exception? awaited = null;
        try
        {
            await Task.FromException(new InvalidOperationException($"Carried by a task: {Sentence}"));
        }
        catch (InvalidOperationException ex)
        {
            awaited = ex;
        }
        logger.LogError(awaited, "The second line.");
        // One of several in a background task nobody observed.
        logger.LogError(new AggregateException(Thrown($"In a task: {Sentence}"), ThrownByTheFramework()),
            "A background task failed and nothing observed it.");
        Assert.True(provider.Flush(TimeSpan.FromSeconds(10)));

        var payload = sent.Payload();
        Assert.Contains("The first line.", payload);
        Assert.Contains("The second line.", payload);
        Assert.Contains("System.AggregateException: [withheld]", payload);
        Assert.Contains("System.InvalidOperationException: Sequence contains no elements", payload);
        Assert.DoesNotContain("grandmother", payload);
    }

    [Fact]
    public void AFrameworkMessageWithAnIdInIt_GoesOutAsTextWithoutTheId()
    {
        var sent = new Recorder();
        using var provider = NativeTelemetryLogProvider.TryCreate(Options(sent))!;
        var logger = provider.CreateLogger("SentenceStudio.Native.Dashboard");
        const string id = "7f1c1d0e5b7a4a529d0c2f6f3b1a9e11";

        logger.LogError(
            Caught(() => Type.GetType($"No.Such.Type_{id}, System.Private.CoreLib", throwOnError: true)),
            "A type could not be loaded.");
        Assert.True(provider.Flush(TimeSpan.FromSeconds(10)));

        var payload = sent.Payload();
        Assert.Contains("System.TypeLoadException: Could not", payload);
        Assert.Contains("No.Such.Type_[id]", payload);
        Assert.DoesNotContain(id, payload);
    }

    [Fact]
    public void AMessageMayLeave_OnlyFromAListedTypeTheFrameworkThrew()
    {
        // Whole, as an exception: nothing to send as text.
        Assert.Null(TelemetryScrub.ExceptionAsText(ThrownByTheFramework()));
        // The app threw it.
        Assert.StartsWith("System.InvalidOperationException: [withheld]",
            TelemetryScrub.ExceptionAsText(Thrown("The app's own words.")));
        // Never thrown.
        Assert.Equal("System.InvalidOperationException: [withheld]",
            TelemetryScrub.ExceptionAsText(new InvalidOperationException("Made, not thrown.")));
        // The framework threw it, and its type quotes the value it failed on.
        Assert.StartsWith("System.FormatException: [withheld]",
            TelemetryScrub.ExceptionAsText(Caught(() => int.Parse("not a number"))));
        // A type of the app's own, whatever it says.
        Assert.Contains("AppOwnException: [withheld]",
            TelemetryScrub.ExceptionAsText(Caught(() => throw new AppOwnException("A title."))));
    }

    private sealed class AppOwnException(string message) : Exception(message);

    /// <summary>
    /// The cause is what a chain is read for. Ten exceptions deep it was once cut off: the
    /// text stopped one above it, and its type and stack went nowhere (pull request 691).
    /// </summary>
    [Fact]
    public void ACauseUnderNineWrappers_GoesOutWithItsTypeAndItsStack_WithoutItsMessage()
    {
        var sent = new Recorder();
        using var provider = NativeTelemetryLogProvider.TryCreate(Options(sent))!;
        var logger = provider.CreateLogger("SentenceStudio.Native.Activities.Writing");

        var chain = Caught(ThrowTheDeepestCause);
        for (var layer = 1; layer <= 9; layer++)
        {
            var inner = chain;
            var words = $"Layer {layer} failed on '{Sentence}'.";
            chain = Caught(() => throw new InvalidOperationException(words, inner));
        }
        logger.LogError(chain, "Native writing grade failed under nine layers.");
        Assert.True(provider.Flush(TimeSpan.FromSeconds(10)));

        var payload = sent.Payload();
        Assert.Contains("Native writing grade failed under nine layers.", payload);
        // The cause: its type and the method that threw it.
        Assert.Contains(nameof(DeepestCauseException) + ": [withheld]", payload);
        Assert.Contains(nameof(ThrowTheDeepestCause), payload);
        // All ten, each without its message.
        Assert.Equal(10, payload.Split("[withheld]").Length - 1);
        Assert.DoesNotContain("grandmother", payload);
        Assert.DoesNotContain("The cause quoted", payload);
        Assert.DoesNotContain("failed on", payload);
    }

    [Fact]
    public void AnExceptionMetTwiceInOneChain_IsDescribedOnce()
    {
        var twice = Thrown("The app's own words.");

        var text = TelemetryScrub.ExceptionAsText(new AggregateException(twice, twice))!;

        Assert.Equal(2, text.Split("System.InvalidOperationException: ").Length - 1);
        Assert.Equal(1, text.Split(nameof(Thrown)).Length - 1);
        Assert.EndsWith("System.InvalidOperationException: [shown above]", text);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void ThrowTheDeepestCause() =>
        throw new DeepestCauseException($"The cause quoted '{Sentence}'.");

    private sealed class DeepestCauseException(string message) : Exception(message);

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

        // The flush can return once the exporter has taken the batch, before it has failed to send it and
        // kept it (the SDK looks once a second whether its queue is empty), so wait for the file.
        string[] Kept() => Directory.Exists(_storage)
            ? [.. Directory.GetFiles(_storage, "*", SearchOption.AllDirectories).Where(file => !file.EndsWith(".tmp", StringComparison.Ordinal))]
            : [];
        SpinWait.SpinUntil(() => Kept().Length > 0, TimeSpan.FromSeconds(20));
        var kept = Kept();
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
