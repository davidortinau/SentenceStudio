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
/// Check Translation (issue 495) through the real <c>/api/v1/ai/chat</c> route: the request a
/// native client sends for its reply type must be answered as that structured reply. A type
/// the route's allow-list does not hold is asked for as plain text, and the model then answers
/// in prose, which the client cannot read as a result.
/// </summary>
public class TranslationCheckChatEndpointTests
{
    /// <summary>
    /// What <c>AiGatewayClient</c> sends as the response type: the assembly-qualified name of
    /// <c>SentenceStudio.Services.DTOs.TranslationCheckDto</c>. Written out, so that this test
    /// also runs against an API that does not know the type.
    /// </summary>
    private const string ResponseType =
        "SentenceStudio.Services.DTOs.TranslationCheckDto, SentenceStudio.Shared, "
        + "Version=1.0.0.0, Culture=neutral, PublicKeyToken=null";

    [Fact]
    public async Task Chat_ATranslationCheckRequest_IsAnsweredAsTheStructuredReplyTheClientReads()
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
            message = "A language learner keeps a vocabulary entry. Check its translation.",
            responseType = ResponseType,
            tier = "Fast"
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        model.CallCount.Should().Be(1);
        model.LastSchema.Should().NotBeNull(
            "the route must ask the model for the translation check's structured reply; without "
            + "the type on the allow-list it asks for plain text and gets prose");
        model.LastSchema.Should().ContainEquivalentOf("suggestedTranslation")
            .And.ContainEquivalentOf("isAccurate").And.ContainEquivalentOf("explanation");

        using var envelope = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var payload = envelope.RootElement.GetProperty("response").GetString();
        payload.Should().StartWith("{", "the client deserializes this string as the reply type");
        // The inner payload as AiGatewayClient reads it: property names without regard to case.
        using var reply = JsonDocument.Parse(payload!);
        var fields = reply.RootElement.EnumerateObject().ToDictionary(
            property => property.Name, property => property.Value, StringComparer.OrdinalIgnoreCase);
        fields["IsAccurate"].GetBoolean().Should().BeFalse();
        fields["SuggestedTranslation"].GetString().Should().Be("to repeat (after someone)");
        fields["Explanation"].GetString().Should().Be(AnswersAsAskedChatClient.Reason);
    }

    /// <summary>
    /// Answers as a model does: the structured reply only when the request carries its JSON
    /// schema, prose otherwise. No network.
    /// </summary>
    private sealed class AnswersAsAskedChatClient : IChatClient
    {
        public const string Reason = "The phrase means saying something after another person.";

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
                ? "No, that is not right: it means to repeat after someone."
                : JsonSerializer.Serialize(new
                {
                    isAccurate = false,
                    suggestedTranslation = "to repeat (after someone)",
                    explanation = Reason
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
