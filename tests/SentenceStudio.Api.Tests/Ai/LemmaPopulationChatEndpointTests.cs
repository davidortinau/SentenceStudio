using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Api.Tests.Coach;
using SentenceStudio.Api.Tests.Infrastructure;

namespace SentenceStudio.Api.Tests.Ai;

/// <summary>
/// Populate Lemmas (issue 876) through the real <c>/api/v1/ai/chat</c> route: the request the
/// web client sends for its reply type must be answered as that structured reply, which the
/// client then reads with its source-generated serializer. A type the route's allow-list does
/// not hold is asked for as plain text, and the reply is prose the client cannot read.
/// </summary>
public class LemmaPopulationChatEndpointTests
{
    /// <summary>
    /// What <c>AiGatewayClient</c> sends as the response type: the assembly-qualified name of
    /// <c>SentenceStudio.Services.DTOs.LemmaPopulationResponse</c>. Written out, so that this
    /// test also runs against an API that does not know the type.
    /// </summary>
    private const string ResponseType =
        "SentenceStudio.Services.DTOs.LemmaPopulationResponse, SentenceStudio.Shared, "
        + "Version=1.0.0.0, Culture=neutral, PublicKeyToken=null";

    [Fact]
    public async Task Chat_APopulateLemmasRequest_IsAnsweredAsTheStructuredReplyTheClientReads()
    {
        var model = new AnswersAsAskedChatClient();
        await using var host = new CoachApiFactory();
        await using var factory = host.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton<IChatClient>(model)));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestJwtGenerator.GenerateToken());

        using var response = await client.PostAsJsonAsync("/api/v1/ai/chat", new
        {
            message = "Give the dictionary form of each numbered word.",
            responseType = ResponseType,
            tier = "Fast"
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        model.CallCount.Should().Be(1);
        model.LastSchema.Should().NotBeNull(
            "the route must ask the model for the lemma list's structured reply; without the "
            + "type on the allow-list it asks for plain text and the client gets prose");
        model.LastSchema.Should().ContainEquivalentOf("lemmas")
            .And.ContainEquivalentOf("lemma").And.ContainEquivalentOf("id");

        using var envelope = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var payload = envelope.RootElement.GetProperty("response").GetString();
        payload.Should().StartWith("{", "the client deserializes this string as the reply type");
        // The inner payload as AiGatewayClient reads it: property names without regard to case.
        using var reply = JsonDocument.Parse(payload!);
        var fields = reply.RootElement.EnumerateObject().ToDictionary(
            property => property.Name, property => property.Value, StringComparer.OrdinalIgnoreCase);
        var items = fields["Lemmas"].EnumerateArray().Select(item =>
        {
            var entry = item.EnumerateObject().ToDictionary(
                property => property.Name, property => property.Value, StringComparer.OrdinalIgnoreCase);
            return (entry["Id"].GetInt32(), entry["Lemma"].GetString());
        }).ToList();
        items.Should().Equal((1, "먹다"), (2, "가다"));
    }

    /// <summary>
    /// Answers as a model does: the structured reply only when the request carries its JSON
    /// schema, prose otherwise. No network.
    /// </summary>
    private sealed class AnswersAsAskedChatClient : IChatClient
    {
        public int CallCount { get; private set; }

        public string? LastSchema { get; private set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CallCount++;
            LastSchema = options?.ResponseFormat is ChatResponseFormatJson { Schema: { } schema }
                ? schema.GetRawText() : null;
            var text = LastSchema is null
                ? "1 먹다, 2 가다."
                : JsonSerializer.Serialize(new
                {
                    lemmas = new[]
                    {
                        new { id = 1, lemma = "먹다" },
                        new { id = 2, lemma = "가다" }
                    }
                });
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, text)));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("The chat route does not stream.");

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
