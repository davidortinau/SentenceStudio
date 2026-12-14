using System.IO.Compression;
using System.Net;
using System.Text;
using Azure.Core.Pipeline;
using Azure.Monitor.OpenTelemetry.Exporter;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Logs;
using SentenceStudio.Contracts.Ai;
using SentenceStudio.Services.Api;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.AppLib.Tests.Services;

/// <summary>
/// Issue 631: every sender exports its Error lines to Application Insights, and an AI reply
/// is the learner's content. The line that reports a reply that could not be read must say
/// that it happened without carrying the reply, in its text, its values or an exception.
/// </summary>
public sealed class AiGatewayClientLogTests : IDisposable
{
    /// <summary>A reply whose value cannot be read, with the learner's text in the value.</summary>
    private const string ValueReply = "{\"accuracy_score\": \"The learner wrote 사과를 먹었어요 to learner@example.com\"}";

    /// <summary>A reply that is not JSON at all, with the learner's text in a property name.</summary>
    private const string NameReply = "{\"private practice sentence\": invalid}";

    private readonly string _storage = Path.Combine(Path.GetTempPath(), "ss-ai-log-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_storage))
            Directory.Delete(_storage, recursive: true);
    }

    [Fact]
    public async Task AReplyThatCannotBeRead_IsLoggedWithoutItsText()
    {
        var log = new Lines();
        var client = new AiGatewayClient(new Replies(ValueReply), log);

        var grade = await client.SendPromptAsync<GradeResponse>("Grade this sentence.");

        Assert.Null(grade);
        var line = Assert.Single(log.Written);
        Assert.Equal(LogLevel.Error, line.Level);
        Assert.Contains("Failed to deserialize AI gateway response", line.Message);
        Assert.Contains(typeof(GradeResponse).FullName!, line.Message);
        // Neither in the text nor in a placeholder's value, which an exporter sends too.
        Assert.DoesNotContain("사과", line.Message);
        Assert.DoesNotContain("learner@example.com", line.Message);
        Assert.DoesNotContain(line.Values, value => value.Contains("사과") || value.Contains("learner@example.com"));
    }

    /// <summary>
    /// The whole payload the server's exporter would send (the logger built as
    /// SentenceStudio.ServiceDefaults builds it: formatted message and scopes on, the Azure
    /// Monitor log exporter with nothing in front), exception included.
    /// </summary>
    [Theory]
    [InlineData(ValueReply, "사과")]
    [InlineData(ValueReply, "learner@example.com")]
    [InlineData(NameReply, "private practice sentence")]
    public async Task AReplyThatCannotBeRead_LeavesNoneOfItsTextInWhatTheServerExports(string reply, string learnerText)
    {
        var payload = await Sent(async loggers =>
        {
            var client = new AiGatewayClient(new Replies(reply), loggers.CreateLogger<AiGatewayClient>());
            Assert.Null(await client.SendPromptAsync<GradeResponse>("Grade this sentence."));
        });

        Assert.Contains("Failed to deserialize AI gateway response", payload);
        Assert.Contains("JsonException", payload);
        Assert.DoesNotContain(learnerText, payload);
        Assert.DoesNotContain(Escaped(learnerText), payload, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The control: the exception the reply raises, logged through the same exporter, carries
    /// the learner's text, and so do Korean and an address in a value. Without this the test above could pass because the exporter sent
    /// no exceptions at all.
    /// </summary>
    [Fact]
    public async Task TheReadersException_CarriesTheReplysTextThroughTheSameExporter()
    {
        var payload = await Sent(loggers =>
        {
            try
            {
                System.Text.Json.JsonSerializer.Deserialize<GradeResponse>(NameReply);
            }
            catch (System.Text.Json.JsonException ex)
            {
                loggers.CreateLogger<AiGatewayClient>().LogError(ex, "Control: {Reply}", "사과 learner@example.com");
            }
            return Task.CompletedTask;
        });

        Assert.Contains("private practice sentence", payload);
        // The exporter escapes Korean, so the test above looks for it in both forms.
        Assert.Contains(Escaped("사과"), payload, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("learner@example.com", payload);
    }

    /// <summary>The text as a JSON writer escapes it: every non-ASCII character as \\uXXXX.</summary>
    private static string Escaped(string text) =>
        string.Concat(text.Select(c => c < 128 ? c.ToString() : $"\\u{(int)c:x4}"));

    private async Task<string> Sent(Func<ILoggerFactory, Task> write)
    {
        Environment.SetEnvironmentVariable("APPLICATIONINSIGHTS_STATSBEAT_DISABLED", "true");
        Environment.SetEnvironmentVariable("APPLICATIONINSIGHTS_SDKSTATS_DISABLED", "true");
        var sent = new Recorder();
        var services = new ServiceCollection();
        services.AddLogging(logging =>
        {
            logging.AddOpenTelemetry(telemetry =>
            {
                telemetry.IncludeFormattedMessage = true;
                telemetry.IncludeScopes = true;
            });
            logging.AddOpenTelemetry(telemetry => telemetry.AddAzureMonitorLogExporter(exporter =>
            {
                // A key of its own: the exporter keeps one sender per connection string.
                exporter.ConnectionString =
                    $"InstrumentationKey={Guid.NewGuid():D};IngestionEndpoint=https://ingest.invalid/";
                exporter.StorageDirectory = _storage;
                exporter.EnableLiveMetrics = false;
                exporter.Transport = new HttpClientTransport(sent);
            }));
        });
        using (var provider = services.BuildServiceProvider())
        {
            await write(provider.GetRequiredService<ILoggerFactory>());
            Assert.True(provider.GetRequiredService<LoggerProvider>().ForceFlush(10_000));
        }
        var payload = sent.Payload();
        Assert.Contains("\"time\":", payload);
        return payload;
    }

    private sealed class Replies(string reply) : IAiApiClient
    {
        public Task<ChatResponse> SendChatAsync(ChatRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse { Response = reply });

        public Task<ChatResponse> SendChatMessagesAsync(ChatMessagesRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse { Response = reply });

        public Task<ChatResponse> AnalyzeImageAsync(AnalyzeImageRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse { Response = reply });
    }

    private sealed class Lines : ILogger<AiGatewayClient>
    {
        internal List<(LogLevel Level, string Message, string[] Values)> Written { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var values = state is IEnumerable<KeyValuePair<string, object?>> pairs
                ? pairs.Select(pair => pair.Value?.ToString() ?? string.Empty).ToArray()
                : [];
            Written.Add((logLevel, formatter(state, exception), values));
        }
    }

    /// <summary>Records what the exporter would have sent, unzipped.</summary>
    private sealed class Recorder : HttpMessageHandler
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
}
