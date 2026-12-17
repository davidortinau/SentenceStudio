using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts.Ai;
using SentenceStudio.Services.Api;
using SentenceStudio.Services.DTOs;

namespace SentenceStudio.AppLib.Tests.Services;

/// <summary>
/// Issue 876: Populate Lemmas asked the gateway for a type the AI response serializer did not
/// list, so every batch failed. The reply is read through the real gateway client and its
/// source-generated context.
/// </summary>
public sealed class AiGatewayClientLemmaTests
{
    [Fact]
    public async Task APopulateLemmasReply_IsReadThroughTheGatewaysSerializer()
    {
        var reply = "```json\n{\"lemmas\": [{\"id\": 1, \"lemma\": \"먹다\"}, {\"id\": 2, \"lemma\": \"가다\"}]}\n```";
        var client = new AiGatewayClient(new Reply(reply), NullLogger<AiGatewayClient>.Instance);

        var lemmas = await client.SendPromptAsync<LemmaPopulationResponse>("Give the dictionary forms.");

        Assert.NotNull(lemmas);
        Assert.Equal([(1, "먹다"), (2, "가다")], lemmas.Lemmas.Select(l => (l.Id, l.Lemma)));
    }

    private sealed class Reply(string text) : IAiApiClient
    {
        public Task<ChatResponse> SendChatAsync(ChatRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse { Response = text });

        public Task<ChatResponse> SendChatMessagesAsync(ChatMessagesRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ChatResponse> AnalyzeImageAsync(AnalyzeImageRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
