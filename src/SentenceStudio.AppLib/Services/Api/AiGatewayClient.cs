#nullable enable
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts.Ai;

namespace SentenceStudio.Services.Api;

public sealed class AiGatewayClient(IAiApiClient aiApiClient, ILogger<AiGatewayClient> logger) : IAiGatewayClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        TypeInfoResolver = AiResponseJson.Resolver
    };

    private readonly IAiApiClient _aiApiClient = aiApiClient;
    private readonly ILogger<AiGatewayClient> _logger = logger;

    public async Task<T?> SendPromptAsync<T>(string prompt, AiTier tier = AiTier.Fast, string? reasoningEffort = null, CancellationToken cancellationToken = default)
    {
        var request = new ChatRequest
        {
            Message = prompt,
            ResponseType = typeof(T).AssemblyQualifiedName,
            Tier = tier.ToString(),
            ReasoningEffort = reasoningEffort
        };

        var response = await _aiApiClient.SendChatAsync(request, cancellationToken);
        return DeserializeResponse<T>(response);
    }

    public async Task<T?> SendMessagesAsync<T>(List<(string role, string content)> messages, string? instructions = null, CancellationToken cancellationToken = default)
    {
        var request = new ChatMessagesRequest
        {
            Messages = messages.Select(m => new ChatMessageDto { Role = m.role, Content = m.content }).ToList(),
            Instructions = instructions,
            ResponseType = typeof(T) == typeof(string) ? null : typeof(T).AssemblyQualifiedName
        };

        var response = await _aiApiClient.SendChatMessagesAsync(request, cancellationToken);
        return DeserializeResponse<T>(response);
    }

    public async Task<string> AnalyzeImageAsync(string prompt, string imageBase64, string mediaType = "image/jpeg", CancellationToken cancellationToken = default)
    {
        var request = new AnalyzeImageRequest
        {
            Prompt = prompt,
            ImageBase64 = imageBase64,
            MediaType = mediaType
        };

        var response = await _aiApiClient.AnalyzeImageAsync(request, cancellationToken);
        return response.Response ?? string.Empty;
    }

    private T? DeserializeResponse<T>(ChatResponse response)
    {
        if (typeof(T) == typeof(string))
        {
            return (T)(object)(response.Response ?? string.Empty);
        }

        if (string.IsNullOrWhiteSpace(response.Response))
        {
            return default;
        }

        var json = CleanJsonResponse(response.Response);

        try
        {
            return JsonSerializer.Deserialize(json, (JsonTypeInfo<T>)JsonOptions.GetTypeInfo(typeof(T)));
        }
        catch (JsonException ex)
        {
            // The reply is the learner's content (their sentence, graded), and this line is
            // exported to Application Insights (issue 631). The exception is not logged: its
            // message and Path carry the reply's property names. Only the reply's size and where
            // reading stopped are, which say nothing of what it held.
            _logger.LogError(
                "Failed to deserialize AI gateway response to {ResponseType}. Response length: {ResponseLength}. {ErrorType} at line {ErrorLine}, byte {ErrorBytePosition}",
                typeof(T).FullName, json.Length, ex.GetType().Name, ex.LineNumber, ex.BytePositionInLine);
            return default;
        }
    }

    /// <summary>
    /// Strips markdown code fences and leading/trailing non-JSON text from AI responses.
    /// </summary>
    private static string CleanJsonResponse(string response)
    {
        var trimmed = response.Trim();

        // Strip ```json ... ``` or ``` ... ``` wrappers
        if (trimmed.StartsWith("```"))
        {
            var firstNewline = trimmed.IndexOf('\n');
            if (firstNewline > 0)
                trimmed = trimmed[(firstNewline + 1)..];
            if (trimmed.EndsWith("```"))
                trimmed = trimmed[..^3];
            return trimmed.Trim();
        }

        // Try to extract JSON array or object if surrounded by text
        var jsonStart = trimmed.IndexOfAny(['[', '{']);
        var jsonEnd = Math.Max(trimmed.LastIndexOf(']'), trimmed.LastIndexOf('}'));
        if (jsonStart >= 0 && jsonEnd > jsonStart)
        {
            return trimmed[jsonStart..(jsonEnd + 1)];
        }

        return trimmed;
    }
}
