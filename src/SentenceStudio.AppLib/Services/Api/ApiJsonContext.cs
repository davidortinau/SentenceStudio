#nullable enable
using System.Text.Json;
using System.Text.Json.Serialization;
using SentenceStudio.Contracts.Ai;
using SentenceStudio.Contracts.Speech;

namespace SentenceStudio.Services.Api;

/// <summary>
/// Source-generated metadata for the AI and speech API calls. Web defaults are the options the
/// parameterless <c>System.Net.Http.Json</c> overloads used before, so the wire format is the same.
/// </summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(ChatRequest))]
[JsonSerializable(typeof(ChatMessagesRequest))]
[JsonSerializable(typeof(AnalyzeImageRequest))]
[JsonSerializable(typeof(ChatResponse))]
[JsonSerializable(typeof(SynthesizeRequest))]
[JsonSerializable(typeof(SynthesizeResponse))]
[JsonSerializable(typeof(SpeechVoicesApiClient.VoiceListBody))]
[JsonSerializable(typeof(SynthesizeTimestampedRequest))]
[JsonSerializable(typeof(SynthesizeTimestampedResponse))]
internal sealed partial class ApiJsonContext : JsonSerializerContext
{
}
