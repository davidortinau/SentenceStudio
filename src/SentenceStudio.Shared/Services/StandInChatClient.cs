using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;

namespace SentenceStudio.Services;

/// <summary>
/// A chat client that calls no model and answers every request the same way, so a stack with no
/// AI sign-in (scripts/session-stack.sh) can still reach the screens around an AI reply. Selected
/// only by <see cref="AiClientRegistration.UseStandIn"/>, which refuses outside Development.
/// </summary>
/// <remarks>
/// A plain request gets <see cref="ReplyText"/>. A structured request (<c>GetResponseAsync&lt;T&gt;</c>,
/// an agent's typed run) gets an instance of the JSON schema MEAI generated for the type: required
/// and optional properties filled, the first value of each enum, null where null is allowed, empty
/// arrays, and every string <see cref="StringValue"/>. Nothing is written per type, so a new
/// structured call works the day it is added, with one exception: Translate's sentence request
/// gets a sentence for each of the first two "- term = meaning" lines of its prompt, so the
/// feedback card around a graded answer can be reached (<see cref="WithTranslateSentences"/>).
/// It never calls a tool.
/// </remarks>
public sealed class StandInChatClient : IChatClient
{
    /// <summary>Starts every text this client writes, so nobody takes it for a model's answer.</summary>
    public const string Marker = "Stand-in reply";

    public const string ReplyText =
        Marker + ": this session stack has no AI model, so every AI answer is this fixed text.";

    /// <summary>The value of every string in a structured reply.</summary>
    public const string StringValue = Marker;

    private static readonly ChatClientMetadata Metadata = new("stand-in", defaultModelId: "stand-in");

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var text = options?.ResponseFormat switch
        {
            ChatResponseFormatJson { Schema: { } schema } =>
                WithTranslateSentences(BuildFromSchema(schema), schema, messages)?.ToJsonString() ?? "null",
            ChatResponseFormatJson => new JsonObject { ["message"] = ReplyText }.ToJsonString(),
            _ => ReplyText
        };

        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, text))
        {
            FinishReason = ChatFinishReason.Stop,
            ModelId = Metadata.DefaultModelId,
            Usage = new UsageDetails { InputTokenCount = 0, OutputTokenCount = 0, TotalTokenCount = 0 }
        });
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        foreach (var update in response.ToChatResponseUpdates())
        {
            yield return update;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is not null ? null
        : serviceType == typeof(ChatClientMetadata) ? Metadata
        : serviceType.IsInstanceOfType(this) ? this
        : null;

    public void Dispose()
    {
    }

    /// <summary>
    /// For the Translate sentence schema (a list of sentences with SentenceText,
    /// RecommendedTranslation and TranslationVocabulary), fills the empty list with one sentence for
    /// each of the first two "- term = meaning" lines of the prompt: the term is the sentence and
    /// its only word, the meaning its translation. Any other schema comes back as it is.
    /// </summary>
    internal static JsonNode? WithTranslateSentences(
        JsonNode? built, JsonElement schema, IEnumerable<ChatMessage> messages)
    {
        var raw = schema.GetRawText();
        if (built is not JsonObject root
            || !raw.Contains("TranslationVocabulary", StringComparison.OrdinalIgnoreCase)
            || !raw.Contains("RecommendedTranslation", StringComparison.OrdinalIgnoreCase))
            return built;

        var listKey = root.Select(pair => pair.Key)
            .FirstOrDefault(key => key.Equals("sentences", StringComparison.OrdinalIgnoreCase));
        if (listKey is null || root[listKey] is not JsonArray list)
            return built;

        var terms = messages.SelectMany(message => (message.Text ?? string.Empty).Split('\n'))
            .Select(line => System.Text.RegularExpressions.Regex.Match(line.Trim(), @"^- (.+?) = (.+)$"))
            .Where(match => match.Success)
            .Take(2)
            .ToList();
        foreach (var term in terms)
        {
            list.Add((JsonNode)new JsonObject
            {
                ["SentenceText"] = term.Groups[1].Value,
                ["RecommendedTranslation"] = term.Groups[2].Value,
                ["TranslationVocabulary"] = new JsonArray(JsonValue.Create(term.Groups[1].Value))
            });
        }
        return built;
    }

    /// <summary>An instance of <paramref name="schema"/>; see the class remarks for the values.</summary>
    public static JsonNode? BuildFromSchema(JsonElement schema) => Build(schema, schema, depth: 0);

    private static JsonNode? Build(JsonElement node, JsonElement root, int depth)
    {
        // A schema that refers back to itself would otherwise never end.
        if (depth > 16 || node.ValueKind != JsonValueKind.Object)
            return null;

        if (node.TryGetProperty("$ref", out var reference) && reference.GetString() is { } pointer)
            return Build(Resolve(root, pointer), root, depth + 1);

        if (node.TryGetProperty("const", out var constant))
            return JsonNode.Parse(constant.GetRawText());

        if (node.TryGetProperty("enum", out var values) && values.ValueKind == JsonValueKind.Array)
        {
            var first = values.EnumerateArray().FirstOrDefault(value => value.ValueKind != JsonValueKind.Null);
            return first.ValueKind == JsonValueKind.Undefined ? null : JsonNode.Parse(first.GetRawText());
        }

        foreach (var keyword in new[] { "anyOf", "oneOf" })
        {
            if (node.TryGetProperty(keyword, out var options) && options.ValueKind == JsonValueKind.Array)
            {
                // Null when allowed, so an optional part stays out; otherwise the first branch.
                if (options.EnumerateArray().Any(IsNullSchema))
                    return null;
                return options.EnumerateArray().Select(option => Build(option, root, depth + 1)).FirstOrDefault();
            }
        }

        var types = TypesOf(node);
        if (types.Contains("null"))
            return null;

        switch (types.FirstOrDefault())
        {
            case "object":
                var result = new JsonObject();
                if (node.TryGetProperty("properties", out var properties))
                {
                    foreach (var property in properties.EnumerateObject())
                        result[property.Name] = Build(property.Value, root, depth + 1);
                }
                return result;
            case "array":
                var array = new JsonArray();
                var minimum = node.TryGetProperty("minItems", out var minItems) ? minItems.GetInt32() : 0;
                if (minimum > 0 && node.TryGetProperty("items", out var items))
                {
                    for (var index = 0; index < minimum; index++)
                        array.Add(Build(items, root, depth + 1));
                }
                return array;
            case "string":
                return StringFor(node);
            case "integer":
            case "number":
                return node.TryGetProperty("minimum", out var low) ? JsonNode.Parse(low.GetRawText()) : 0;
            case "boolean":
                return false;
            default:
                // No type: MEAI writes that for object, dictionary and JsonElement properties.
                return node.TryGetProperty("properties", out _)
                    ? Build(WithType(node, "object"), root, depth + 1)
                    : null;
        }
    }

    private static JsonNode StringFor(JsonElement node)
    {
        var format = node.TryGetProperty("format", out var value) ? value.GetString() : null;
        string text = format switch
        {
            "date-time" => "2026-01-01T00:00:00Z",
            "date" => "2026-01-01",
            "time" => "00:00:00",
            "uuid" => Guid.Empty.ToString(),
            "uri" => "https://example.invalid/",
            _ => StringValue
        };
        if (format is null && node.TryGetProperty("maxLength", out var maxLength)
            && maxLength.GetInt32() is var limit && limit < text.Length)
            text = text[..limit];
        return JsonValue.Create(text);
    }

    private static List<string> TypesOf(JsonElement node)
    {
        if (!node.TryGetProperty("type", out var type))
            return [];
        return type.ValueKind == JsonValueKind.Array
            ? type.EnumerateArray().Select(entry => entry.GetString() ?? string.Empty).ToList()
            : [type.GetString() ?? string.Empty];
    }

    private static bool IsNullSchema(JsonElement node) =>
        node.ValueKind == JsonValueKind.Object && TypesOf(node) is ["null"];

    private static JsonElement WithType(JsonElement node, string type)
    {
        var copy = JsonNode.Parse(node.GetRawText())!.AsObject();
        copy["type"] = type;
        // Through text, not JsonSerializer: serializing a JsonNode by type is reflection that NativeAOT warns on.
        using var document = JsonDocument.Parse(copy.ToJsonString());
        return document.RootElement.Clone();
    }

    /// <summary>A local JSON pointer ("#/properties/a/items") into <paramref name="root"/>.</summary>
    private static JsonElement Resolve(JsonElement root, string pointer)
    {
        if (!pointer.StartsWith('#'))
            return default;
        var current = root;
        foreach (var raw in pointer.TrimStart('#').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var segment = raw.Replace("~1", "/").Replace("~0", "~");
            if (current.ValueKind == JsonValueKind.Object && current.TryGetProperty(segment, out var next))
                current = next;
            else if (current.ValueKind == JsonValueKind.Array && int.TryParse(segment, out var index)
                     && index < current.GetArrayLength())
                current = current[index];
            else
                return default;
        }
        return current;
    }
}
