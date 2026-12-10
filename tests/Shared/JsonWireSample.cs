using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace SentenceStudio.Tests.Shared;

/// <summary>
/// Builds a populated instance of a wire type and compares the JSON that reflection-based
/// System.Text.Json writes (the path used before source generation) with the JSON the
/// source-generated metadata writes under the same options.
/// </summary>
internal static class JsonWireSample
{
    public static object? Create(Type type, int depth = 0)
    {
        var underlying = Nullable.GetUnderlyingType(type);
        if (underlying is not null)
            return Create(underlying, depth);
        if (type == typeof(string)) return "s\u00e9\"<v>";
        if (type == typeof(int)) return 7;
        if (type == typeof(long)) return 7L;
        if (type == typeof(double)) return 1.25;
        if (type == typeof(float)) return 0.5f;
        if (type == typeof(decimal)) return 2.5m;
        if (type == typeof(bool)) return true;
        if (type == typeof(Guid)) return new Guid("0b7f4a52-6c0e-4c55-9f3e-2f4b8c2d1a11");
        if (type == typeof(DateTime)) return new DateTime(2026, 12, 8, 13, 41, 5, DateTimeKind.Utc);
        if (type == typeof(DateTimeOffset)) return new DateTimeOffset(2026, 12, 8, 7, 41, 5, TimeSpan.FromHours(-6));
        if (type == typeof(DateOnly)) return new DateOnly(2026, 12, 8);
        if (type == typeof(TimeSpan)) return TimeSpan.FromSeconds(95);
        if (type == typeof(byte[])) return new byte[] { 1, 2, 3 };
        if (type.IsEnum)
        {
            var values = Enum.GetValues(type);
            return values.Length == 0 ? Activator.CreateInstance(type) : values.GetValue(values.Length - 1);
        }
        if (type == typeof(object) || depth > 3)
            return null;
        if (type.IsArray)
        {
            var element = type.GetElementType()!;
            var array = Array.CreateInstance(element, 1);
            array.SetValue(Create(element, depth + 1), 0);
            return array;
        }
        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            var args = type.GetGenericArguments();
            if (args.Length == 2 && (definition == typeof(Dictionary<,>) || definition == typeof(IDictionary<,>)
                || definition == typeof(IReadOnlyDictionary<,>)))
            {
                var map = (IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(args))!;
                map[Create(args[0], depth + 1)!] = Create(args[1], depth + 1);
                return map;
            }
            if (args.Length == 1 && typeof(IEnumerable).IsAssignableFrom(type))
            {
                var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(args))!;
                list.Add(Create(args[0], depth + 1));
                if (type.IsAssignableFrom(list.GetType()))
                    return list;
                if (definition == typeof(HashSet<>))
                    return Activator.CreateInstance(type, list);
                var array = Array.CreateInstance(args[0], 1);
                list.CopyTo(array, 0);
                if (type.IsAssignableFrom(array.GetType()))
                    return array;
            }
        }
        if (type.IsAbstract || type.IsInterface)
            return null;

        var constructor = type.GetConstructor(BindingFlags.Public | BindingFlags.Instance, Type.EmptyTypes);
        object instance;
        if (constructor is not null)
            instance = constructor.Invoke(null);
        else
        {
            var widest = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance)
                .OrderByDescending(c => c.GetParameters().Length).FirstOrDefault();
            if (widest is null)
                return null;
            instance = widest.Invoke([.. widest.GetParameters().Select(p => Create(p.ParameterType, depth + 1))]);
        }
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var setter = property.GetSetMethod(nonPublic: true);
            if (setter is null || property.GetIndexParameters().Length != 0)
                continue;
            setter.Invoke(instance, [Create(property.PropertyType, depth + 1)]);
        }
        return instance;
    }

    /// <summary>The reflection-written JSON before the change.</summary>
    public static string Reflection(object? value, Type type, JsonSerializerOptions oldOptions) =>
        JsonSerializer.Serialize(value, type, new JsonSerializerOptions(oldOptions)
        {
            TypeInfoResolver = new DefaultJsonTypeInfoResolver()
        });

    /// <summary>
    /// Asserts the source-generated metadata writes the same bytes as reflection did, and that
    /// reading those bytes back writes them again.
    /// </summary>
    public static string AssertSameWire(Type type, JsonSerializerOptions oldOptions, JsonTypeInfo generated,
        object? value = null)
    {
        value ??= Create(type);
        var before = Reflection(value, type, oldOptions);
        var after = JsonSerializer.Serialize(value, generated);
        if (!string.Equals(before, after, StringComparison.Ordinal))
            throw new Xunit.Sdk.XunitException(
                $"{type} wire changed.\nreflection: {before}\ngenerated:  {after}");
        var read = JsonSerializer.Deserialize(after, generated);
        var again = JsonSerializer.Serialize(read, generated);
        if (!string.Equals(after, again, StringComparison.Ordinal))
            throw new Xunit.Sdk.XunitException(
                $"{type} round trip changed.\nfirst:  {after}\nsecond: {again}");
        AssertMissingFieldsReadTheSame(type, oldOptions, generated, after);
        return after;
    }

    /// <summary>
    /// Removes each property of the JSON, one at a time and at every depth, and asserts the
    /// generated metadata reads the shorter JSON as reflection did. The source generator sets
    /// init-only properties through an object initializer, so a missing field can lose its
    /// declared default (for example a list that reflection left as []).
    /// </summary>
    public static void AssertMissingFieldsReadTheSame(Type type, JsonSerializerOptions oldOptions,
        JsonTypeInfo generated, string json)
    {
        var reflection = new JsonSerializerOptions(oldOptions) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
        var root = JsonNode.Parse(json);
        var failures = new List<string>();
        foreach (var (parent, name) in Properties(root).ToList())
        {
            var value = parent[name];
            parent.Remove(name);
            var shorter = root!.ToJsonString();
            parent[name] = value;
            var before = Read(() => JsonSerializer.Deserialize(shorter, type, reflection), type, reflection);
            var beforeAgain = Read(() => JsonSerializer.Deserialize(shorter, type, reflection), type, reflection);
            if (!string.Equals(before, beforeAgain, StringComparison.Ordinal))
                continue; // the declared default is not stable (for example Guid.NewGuid()).
            var after = Read(() => JsonSerializer.Deserialize(shorter, generated), type, reflection);
            if (!string.Equals(before, after, StringComparison.Ordinal))
            {
                var at = 0;
                while (at < before.Length && at < after.Length && before[at] == after[at]) at++;
                var from = Math.Max(0, at - 60);
                failures.Add($"{type} reads JSON without '{name}' differently at {at}.\nreflection: ...{before[from..Math.Min(before.Length, at + 80)]}\ngenerated:  ...{after[from..Math.Min(after.Length, at + 80)]}");
            }
        }
        if (failures.Count > 0)
            throw new Xunit.Sdk.XunitException(string.Join("\n", failures));
    }

    private static string Read(Func<object?> read, Type type, JsonSerializerOptions reflection)
    {
        try
        {
            return JsonSerializer.Serialize(read(), type, reflection);
        }
        catch (JsonException ex)
        {
            return $"JsonException {ex.GetType().Name}";
        }
    }

    private static IEnumerable<(JsonObject Parent, string Name)> Properties(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (name, child) in obj.ToList())
                {
                    yield return (obj, name);
                    foreach (var nested in Properties(child))
                        yield return nested;
                }
                break;
            case JsonArray array:
                foreach (var item in array.Take(1))
                    foreach (var nested in Properties(item))
                        yield return nested;
                break;
        }
    }

    /// <summary>The [JsonSerializable] types of a source-generated context.</summary>
    public static IEnumerable<Type> Listed(Type context) =>
        context.GetCustomAttributesData()
            .Where(data => data.AttributeType == typeof(System.Text.Json.Serialization.JsonSerializableAttribute))
            .Select(data => (Type)data.ConstructorArguments[0].Value!);
}
