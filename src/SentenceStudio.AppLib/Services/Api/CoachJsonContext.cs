#nullable enable
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using SentenceStudio.Contracts.Coach;
using SentenceStudio.Contracts.Wire;

namespace SentenceStudio.Services.Api;

/// <summary>
/// Source-generated JSON metadata for coach reads on the NativeAOT heads, where reflection-based
/// JSON is not available. The options keep the tolerant wire enum converters of
/// <see cref="WireJson.Client"/>.
/// </summary>
[JsonSerializable(typeof(CoachAvailabilityResponse))]
internal sealed partial class CoachJsonContext : JsonSerializerContext
{
    // Lazy: a static field initializer can run before the generated Default is set, and the
    // context's type initializer then throws.
    private static JsonSerializerOptions? _clientOptions;

    internal static JsonSerializerOptions ClientOptions => _clientOptions ??= CreateClientOptions();

    /// <summary>Metadata bound to <see cref="ClientOptions"/>, so the tolerant converters apply.</summary>
    internal static JsonTypeInfo<CoachAvailabilityResponse> AvailabilityResponse =>
        (JsonTypeInfo<CoachAvailabilityResponse>)ClientOptions.GetTypeInfo(typeof(CoachAvailabilityResponse));

    private static JsonSerializerOptions CreateClientOptions()
    {
        var options = WireJson.CreateClientOptions();
        options.TypeInfoResolverChain.Insert(0, Default);
        options.MakeReadOnly();
        return options;
    }
}
