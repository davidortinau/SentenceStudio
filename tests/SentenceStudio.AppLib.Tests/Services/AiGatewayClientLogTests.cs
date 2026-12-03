using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts.Ai;
using SentenceStudio.Services.Api;

namespace SentenceStudio.AppLib.Tests.Services;

/// <summary>
/// Issue 631: every sender exports its Error lines to Application Insights, and an AI reply
/// is the learner's content. The line that reports a reply that could not be read must say
/// that it happened without carrying the reply.
/// </summary>
public sealed class AiGatewayClientLogTests
{
    private sealed record Grade(int Score);

    [Fact]
    public async Task AReplyThatCannotBeRead_IsLoggedWithoutItsText()
    {
        const string reply = "{\"score\": \"The learner wrote 사과를 먹었어요 to learner@example.com\"}";
        var log = new Lines();
        var client = new AiGatewayClient(new Replies(reply), log);

        var grade = await client.SendPromptAsync<Grade>("Grade this sentence.");

        Assert.Null(grade);
        var line = Assert.Single(log.Written);
        Assert.Equal(LogLevel.Error, line.Level);
        Assert.Contains("Failed to deserialize AI gateway response", line.Message);
        Assert.Contains(typeof(Grade).FullName!, line.Message);
        // Neither in the text nor in a placeholder's value, which an exporter sends too.
        Assert.DoesNotContain("사과", line.Message);
        Assert.DoesNotContain("learner@example.com", line.Message);
        Assert.DoesNotContain(line.Values, value => value.Contains("사과") || value.Contains("learner@example.com"));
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
}
