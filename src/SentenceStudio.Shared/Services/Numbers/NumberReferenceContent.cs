using System.Collections.Concurrent;
using System.Text.Json;
using SentenceStudio.Shared.Models.Numbers;

namespace SentenceStudio.Services.Numbers;

public sealed record NumberContextInfo(
    string Code, string DisplayName, string Icon, NumberSystem DefaultSystem, int SortOrder, bool IsActive);

public sealed record NumberSubModeInfo(string Code, string DisplayName, int Phase, bool IsActive);

public sealed record NumberCounterInfo(string Counter, NumberSystem System);

/// <summary>
/// The Number Drill's reference content (contexts, sub-modes, counters) read straight from the
/// embedded seed that <see cref="NumberContentSeeder"/> copies into a database, for a device whose
/// database does not hold these rows (they are the app's content, not the learner's data).
/// </summary>
public sealed class NumberReferenceContent
{
    private static readonly ConcurrentDictionary<string, NumberReferenceContent> Cache =
        new(StringComparer.OrdinalIgnoreCase);

    private NumberReferenceContent(
        IReadOnlyList<NumberContextInfo> contexts, IReadOnlyList<NumberSubModeInfo> subModes,
        IReadOnlyList<NumberCounterInfo> counters)
    {
        Contexts = contexts;
        SubModes = subModes;
        Counters = counters;
    }

    public IReadOnlyList<NumberContextInfo> Contexts { get; }

    public IReadOnlyList<NumberSubModeInfo> SubModes { get; }

    public IReadOnlyList<NumberCounterInfo> Counters { get; }

    /// <summary>The language's content; an empty one, not an error, when the seed is not embedded.</summary>
    public static NumberReferenceContent Load(string languageCode) =>
        Cache.GetOrAdd(languageCode, ReadSeed);

    private static NumberReferenceContent ReadSeed(string languageCode)
    {
        var assembly = typeof(NumberReferenceContent).Assembly;
        var suffix = $".Numbers.{languageCode}.json";
        var resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(name => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            ?? $"Numbers.{languageCode}.json";
        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
            return new([], [], []);
        using var reader = new StreamReader(stream);
        var seed = JsonSerializer.Deserialize(reader.ReadToEnd(), NumberContentSeedJsonContext.Default.NumberContentSeed)
            ?? throw new InvalidOperationException($"The number content for {languageCode} is empty.");
        return new(
            [.. seed.Contexts.Select(c => new NumberContextInfo(
                c.Code, c.DisplayName, c.Icon, Enum.Parse<NumberSystem>(c.DefaultSystem), c.SortOrder, c.IsActive))],
            [.. seed.SubModes.Select(m => new NumberSubModeInfo(m.Code, m.DisplayName, m.Phase, m.IsActive))],
            [.. seed.Counters.Select(c => new NumberCounterInfo(c.Counter, Enum.Parse<NumberSystem>(c.System)))]);
    }
}
