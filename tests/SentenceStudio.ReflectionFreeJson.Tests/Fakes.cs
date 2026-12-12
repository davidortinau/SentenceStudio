using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts;

namespace SentenceStudio.ReflectionFreeJson.Tests;

/// <summary>
/// Test doubles that never use reflection-based JSON, so only the production code under test can
/// trip the disabled-reflection switch.
/// </summary>
internal static class Fakes
{
    /// <summary>Writes a JSON object with <see cref="Utf8JsonWriter"/>, not the serializer.</summary>
    public static string Json(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>An unsigned JWT that names <paramref name="owner"/>; clients only read claims.</summary>
    public static string Jwt(string owner, DateTimeOffset expires)
    {
        static string Segment(string json) => Convert.ToBase64String(Encoding.UTF8.GetBytes(json))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var header = Json(w => { w.WriteString("alg", "none"); w.WriteString("typ", "JWT"); });
        var payload = Json(w =>
        {
            w.WriteString(AuthClaimTypes.UserProfileId, owner);
            w.WriteNumber("exp", expires.ToUnixTimeSeconds());
        });
        return $"{Segment(header)}.{Segment(payload)}.";
    }

    /// <summary>A fresh non-identifying value for each run.</summary>
    public static string Value(string prefix) => $"{prefix}-{Guid.NewGuid():N}";
}

internal sealed class CapturingHandler(Func<string, HttpResponseMessage> reply) : HttpMessageHandler
{
    public ConcurrentDictionary<string, JsonElement> Bodies { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (request.Content is not null)
        {
            using var document = JsonDocument.Parse(
                await request.Content.ReadAsStringAsync(cancellationToken));
            Bodies[path] = document.RootElement.Clone();
        }
        return reply(path);
    }

    public static HttpResponseMessage JsonReply(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };
}

internal sealed class MemorySecureStorage : ISecureStorageService
{
    private readonly ConcurrentDictionary<string, string> _values = new();

    public Task<string?> GetAsync(string key) =>
        Task.FromResult(_values.TryGetValue(key, out var value) ? value : null);

    public Task SetAsync(string key, string value)
    {
        _values[key] = value;
        return Task.CompletedTask;
    }

    public bool Remove(string key) => _values.TryRemove(key, out _);

    public void RemoveAll() => _values.Clear();
}

internal sealed class MemoryPreferences : IPreferencesService
{
    private readonly ConcurrentDictionary<string, object?> _values = new();

    public T Get<T>(string key, T defaultValue) =>
        _values.TryGetValue(key, out var value) && value is T typed ? typed : defaultValue;

    public void Set<T>(string key, T value) => _values[key] = value;

    public void Remove(string key) => _values.TryRemove(key, out _);

    public void Clear() => _values.Clear();
}
