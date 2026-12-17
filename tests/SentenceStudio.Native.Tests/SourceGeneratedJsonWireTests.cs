using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using ElevenLabs;
using SentenceStudio.Contracts.Wire;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Native.Features.Import;
using SentenceStudio.Services;
using SentenceStudio.Services.Speech;
using SentenceStudio.Shared.Models;
using SentenceStudio.Tests.Shared;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Proves the source-generated JSON contexts write byte-identical JSON to the reflection-based
/// serializer they replaced, under the options each call site used before.
/// </summary>
public sealed class SourceGeneratedJsonWireTests
{
    private static readonly Assembly Shared = typeof(SentenceStudio.Shared.Models.Question).Assembly;
    private static readonly Assembly AppLib = typeof(SentenceStudio.Services.Api.AiApiClient).Assembly;

    private static Type Find(Assembly assembly, string name) =>
        assembly.GetType(name, throwOnError: true)!;

    private static T Static<T>(Type type, string name) =>
        (T)(type.GetField(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static)?.GetValue(null)
            ?? type.GetProperty(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static)!
                .GetValue(null)!);

    private static void AssertContext(Type context, JsonSerializerOptions oldOptions, JsonSerializerOptions current)
    {
        var listed = JsonWireSample.Listed(context).ToArray();
        Assert.NotEmpty(listed);
        foreach (var type in listed)
            JsonWireSample.AssertSameWire(type, oldOptions, current.GetTypeInfo(type));
    }

    private static JsonSerializerOptions With(JsonSerializerOptions options, IJsonTypeInfoResolver resolver) =>
        new(options) { TypeInfoResolver = resolver };

    [Fact]
    public void Native_context_matches_reflection_for_web_and_default_options()
    {
        AssertContext(typeof(NativeJsonContext), JsonSerializerOptions.Web, NativeJson.Web);
        AssertContext(typeof(NativeJsonContext), JsonSerializerOptions.Default, NativeJson.Default);
    }

    [Fact]
    public void YouTube_options_match_the_old_non_generic_enum_converter()
    {
        var old = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
        foreach (var type in new[]
                 {
                     typeof(MonitoredChannel), typeof(List<MonitoredChannel>), typeof(NativeYouTubeImportRecord),
                     typeof(List<NativeYouTubeImportRecord>), typeof(NativeYouTubeImportRequest)
                 })
            JsonWireSample.AssertSameWire(type, old, NativeYouTubeImport.Json.GetTypeInfo(type));
    }

    [Fact]
    public void Profile_write_records_match_the_anonymous_bodies_they_replaced()
    {
        var onboarding = new NativeApiProfileRemoteStore.OnboardingProfileWrite(
            "Name", null, "English", "Korean", "English", "A2", 15, "k1", null);
        var anonymous = new
        {
            DisplayName = "Name", Email = (string?)null, NativeLanguage = "English", TargetLanguage = "Korean",
            DisplayLanguage = "English", TargetCefrLevel = "A2", PreferredSessionMinutes = 15,
            OpenAiApiKey = (string?)"k1", ElevenLabsApiKey = (string?)null
        };
        Assert.Equal(JsonWireSample.Reflection(anonymous, anonymous.GetType(), JsonSerializerOptions.Web),
            JsonSerializer.Serialize(onboarding, NativeJson.Info<NativeApiProfileRemoteStore.OnboardingProfileWrite>(NativeJson.Web)));

        var mode = new { LearningMode = "Guided" };
        Assert.Equal(JsonWireSample.Reflection(mode, mode.GetType(), JsonSerializerOptions.Web),
            JsonSerializer.Serialize(new NativeApiProfileRemoteStore.LearningModeWrite("Guided"),
                NativeJson.Info<NativeApiProfileRemoteStore.LearningModeWrite>(NativeJson.Web)));

        var profile = new
        {
            DisplayName = "Name", NativeLanguage = "English", TargetLanguage = "Korean",
            DisplayLanguage = "English", PreferredSessionMinutes = 20, TargetCefrLevel = "B1"
        };
        Assert.Equal(JsonWireSample.Reflection(profile, profile.GetType(), JsonSerializerOptions.Web),
            JsonSerializer.Serialize(new NativeApiProfileRemoteStore.ProfileWrite("Name", "English", "Korean", "English", 20, "B1"),
                NativeJson.Info<NativeApiProfileRemoteStore.ProfileWrite>(NativeJson.Web)));
    }

    [Fact]
    public void Server_camel_case_responses_still_read_with_web_options()
    {
        var saved = JsonSerializer.Deserialize("""{"id":"o1","displayName":"N","preferredSessionMinutes":5}""",
            NativeJson.Info<NativeApiProfileRemoteStore.SavedProfile>(NativeJson.Web))!;
        Assert.Equal("o1", saved.Id);
        Assert.Equal("N", saved.DisplayName);
        Assert.Equal(5, saved.PreferredSessionMinutes);
    }

    [Fact]
    public void Reading_audio_cache_file_keeps_the_old_wire_and_character_values()
    {
        var characters = TimestampedSpeech.ToCharacters([("가", 0.25, 0.5), ("b", 0.5, 0.75)]);
        var oldMeta = new { Characters = characters, Duration = 0.75, Transcript = "가b" };
        var oldJson = JsonWireSample.Reflection(oldMeta, oldMeta.GetType(), JsonSerializerOptions.Default);
        var json = NativeJson.Serialize(new NativeReadingAudioSource.CacheMeta
        {
            Characters = NativeReadingAudioSource.CacheMeta.ToCache(characters),
            Duration = 0.75,
            Transcript = "가b"
        }, NativeJson.Default);
        Assert.Equal(oldJson, json);

        var read = NativeJson.Deserialize<NativeReadingAudioSource.CacheMeta>(oldJson, NativeJson.Default)!;
        var restored = NativeReadingAudioSource.CacheMeta.FromCache(read.Characters);
        Assert.Equal("가", restored[0].Character);
        Assert.Equal(0.25, restored[0].StartTime);
        Assert.Equal(0.5, restored[0].EndTime);
        Assert.Equal(0.75, restored[1].EndTime);
    }

    [Fact]
    public void Transcript_characters_match_the_old_json_round_trip()
    {
        var items = new[] { ("가", 0.25, 0.5), ("b", 0.5, 0.75) };
        var oldJson = JsonSerializer.Serialize(items.Select(item => new Dictionary<string, object>
        {
            ["character"] = item.Item1,
            ["character_start_times_seconds"] = item.Item2,
            ["character_end_times_seconds"] = item.Item3
        }));
        var old = JsonSerializer.Deserialize<TimestampedTranscriptCharacter[]>(oldJson)!;
        var now = TimestampedSpeech.ToCharacters(items);
        Assert.Equal(JsonSerializer.Serialize(old), JsonSerializer.Serialize(now));
    }

    [Fact]
    public void AppLib_contexts_match_reflection()
    {
        var api = Find(AppLib, "SentenceStudio.Services.Api.ApiJsonContext");
        AssertContext(api, JsonSerializerOptions.Web, Static<JsonSerializerContext>(api, "Default").Options);

        var coach = Find(AppLib, "SentenceStudio.Services.Api.CoachJsonContext");
        AssertContext(coach, WireJson.Client, Static<JsonSerializerOptions>(coach, "ClientOptions"));
    }

    [Fact]
    public void Shared_context_matches_reflection_under_each_call_site_options()
    {
        var context = Find(Shared, "SentenceStudio.Services.SharedJsonContext");
        var resolver = Static<JsonSerializerContext>(context, "Default");
        AssertContext(context, JsonSerializerOptions.Default, resolver.Options);

        var callSiteOptions = new[]
        {
            Static<JsonSerializerOptions>(Find(Shared, "SentenceStudio.Services.VocabularyDuplicateResolver"), "PromptJson"),
            Static<JsonSerializerOptions>(Find(Shared, "SentenceStudio.Services.VocabularyDuplicateUndoRecord"), "Json"),
            Static<JsonSerializerOptions>(Find(Shared, "SentenceStudio.Shared.Models.VocabQuizSavedState"), "JsonOptions"),
        };
        foreach (var options in callSiteOptions)
            AssertContext(context, options, options);
    }

    [Fact]
    public void Ai_response_resolver_matches_reflection_with_gateway_options()
    {
        var gateway = Static<JsonSerializerOptions>(
            Find(AppLib, "SentenceStudio.Services.Api.AiGatewayClient"), "JsonOptions");
        var listed = JsonWireSample.Listed(Find(AppLib, "SentenceStudio.Services.Api.AiResponseJsonContext")).ToArray();
        foreach (var type in listed)
        {
            var value = JsonWireSample.Create(type);
            var json = JsonWireSample.Reflection(value, type, gateway);
            var read = JsonSerializer.Deserialize(json, gateway.GetTypeInfo(type));
            Assert.Equal(json, JsonWireSample.Reflection(read, type, gateway));
            JsonWireSample.AssertSameWire(type, gateway, gateway.GetTypeInfo(type), value);
        }
    }

    [Fact]
    public void Ai_response_resolver_lists_every_concrete_response_type_requested_in_source()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src"));
        // Every type name inside the angle brackets counts, so List<VocabularyWord> asks for
        // List and VocabularyWord, and neither is a response type the context can read.
        var call = new Regex(@"\b(?:SendPrompt\w*|SendMessages\w*)<([^()]*?)>\s*\(");
        var typeName = new Regex(@"[\w.]+");
        // Razor pages ask the gateway too (Populate Lemmas did, with a type private to the page).
        var requested = Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".cs") || path.EndsWith(".razor"))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(path => call.Matches(File.ReadAllText(path))
                .SelectMany(match => typeName.Matches(match.Groups[1].Value).Select(name => name.Value)))
            .Select(name => name.Split('.')[^1])
            .Where(name => name is not ("T" or "string" or "TResponse" or "TResult"))
            .ToHashSet();
        Assert.NotEmpty(requested);
        var listed = JsonWireSample.Listed(Find(AppLib, "SentenceStudio.Services.Api.AiResponseJsonContext"))
            .Select(type => type.Name).ToHashSet();
        Assert.Empty(requested.Except(listed));
    }
}
