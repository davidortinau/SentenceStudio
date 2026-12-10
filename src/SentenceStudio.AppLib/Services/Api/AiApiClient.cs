using System.Net.Http;
using System.Net.Http.Json;
using SentenceStudio.Contracts.Ai;

namespace SentenceStudio.Services.Api;

public sealed class AiApiClient(HttpClient httpClient) : IAiApiClient
{
    private readonly HttpClient _httpClient = httpClient;

    public async Task<ChatResponse> SendChatAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        var response = await _httpClient.PostAsJsonAsync("/api/v1/ai/chat", request, ApiJsonContext.Default.ChatRequest, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync(ApiJsonContext.Default.ChatResponse, cancellationToken)
            ?? new ChatResponse();
    }

    public async Task<ChatResponse> SendChatMessagesAsync(ChatMessagesRequest request, CancellationToken cancellationToken = default)
    {
        var response = await _httpClient.PostAsJsonAsync("/api/v1/ai/chat-messages", request, ApiJsonContext.Default.ChatMessagesRequest, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync(ApiJsonContext.Default.ChatResponse, cancellationToken)
            ?? new ChatResponse();
    }

    public async Task<ChatResponse> AnalyzeImageAsync(AnalyzeImageRequest request, CancellationToken cancellationToken = default)
    {
        var response = await _httpClient.PostAsJsonAsync("/api/v1/ai/analyze-image", request, ApiJsonContext.Default.AnalyzeImageRequest, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync(ApiJsonContext.Default.ChatResponse, cancellationToken)
            ?? new ChatResponse();
    }
}
