#nullable enable
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using SentenceStudio.Contracts.Coach;
using SentenceStudio.Contracts.LearnerMemory;
using SentenceStudio.Contracts.Wire;

namespace SentenceStudio.Services.Api;

/// <summary>
/// Source-generated JSON metadata for every coach request and response on the NativeAOT heads, where reflection-based
/// JSON is not available. The options keep the tolerant wire enum converters of
/// <see cref="WireJson.Client"/>.
/// </summary>
[JsonSerializable(typeof(CoachAvailabilityResponse))]
[JsonSerializable(typeof(StartCoachSessionRequest))]
[JsonSerializable(typeof(CoachSessionResponse))]
[JsonSerializable(typeof(CoachTurnRequest))]
[JsonSerializable(typeof(CoachSuggestionDecisionRequest))]
[JsonSerializable(typeof(CoachUndoRequest))]
[JsonSerializable(typeof(CoachTurnResponse))]
[JsonSerializable(typeof(ApproveCoachVocabularySetRequest))]
[JsonSerializable(typeof(CoachVocabularySetApprovalResponse))]
[JsonSerializable(typeof(StartCoachConversationRequest))]
[JsonSerializable(typeof(CoachConversationDto))]
[JsonSerializable(typeof(CoachConversationPageDto))]
[JsonSerializable(typeof(CoachMessagePageDto))]
[JsonSerializable(typeof(UpdateCoachConversationRequest))]
[JsonSerializable(typeof(CoachConversationTurnRequest))]
[JsonSerializable(typeof(CoachTurnOperationDto))]
[JsonSerializable(typeof(CoachConversationVocabularyStateDto))]
[JsonSerializable(typeof(CoachWriteOperationDto))]
[JsonSerializable(typeof(CoachWriteConfirmation))]
[JsonSerializable(typeof(CoachMemoryPageDto))]
[JsonSerializable(typeof(CoachMemoryApproveRequest))]
[JsonSerializable(typeof(CoachMemoryFactDto))]
[JsonSerializable(typeof(CoachMemoryRejectRequest))]
[JsonSerializable(typeof(CoachMemoryEditRequest))]
[JsonSerializable(typeof(CoachMemoryForgetAllResponse))]
[JsonSerializable(typeof(CoachReportedResponsesDto))]
[JsonSerializable(typeof(CoachResponseReportRequest))]
[JsonSerializable(typeof(CoachResponseReportResponse))]
internal sealed partial class CoachJsonContext : JsonSerializerContext
{
    // Lazy: a static field initializer can run before the generated Default is set, and the
    // context's type initializer then throws.
    private static JsonSerializerOptions? _clientOptions;

    internal static JsonSerializerOptions ClientOptions => _clientOptions ??= CreateClientOptions();

    /// <summary>Metadata bound to <see cref="ClientOptions"/>, so the tolerant converters apply.</summary>
    internal static JsonTypeInfo<CoachAvailabilityResponse> AvailabilityResponse =>
        (JsonTypeInfo<CoachAvailabilityResponse>)ClientOptions.GetTypeInfo(typeof(CoachAvailabilityResponse));

    /// <summary>Metadata for <typeparamref name="T"/> bound to <see cref="ClientOptions"/>.</summary>
    internal static JsonTypeInfo<T> Info<T>() => (JsonTypeInfo<T>)ClientOptions.GetTypeInfo(typeof(T));

    /// <summary><see cref="Info{T}"/> for the declared type of <paramref name="value"/>.</summary>
    internal static JsonTypeInfo<T> InfoFor<T>(T value) => Info<T>();

    private static JsonSerializerOptions CreateClientOptions()
    {
        var options = WireJson.CreateClientOptions();
        options.TypeInfoResolverChain.Insert(0, Default);
        options.MakeReadOnly();
        return options;
    }
}
