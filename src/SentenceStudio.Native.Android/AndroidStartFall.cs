namespace SentenceStudio.Native.Android;

/// <summary>Each tapped word falls onto the small mountain once, the first time it is drawn; with animations removed it is there at once.</summary>
internal sealed class AndroidStartFall
{
    internal static readonly TimeSpan Time = TimeSpan.FromMilliseconds(420);

    private readonly Dictionary<string, TimeSpan?> _falling = new(StringComparer.Ordinal);
    private readonly HashSet<string> _landed = new(StringComparer.Ordinal);
    private TimeSpan _now;

    /// <summary>The words on their way, which need frames; empty while nothing moves.</summary>
    internal string Falling => string.Join('|', _falling.Keys.Order(StringComparer.Ordinal));

    internal void Show(IEnumerable<string> words, bool moves)
    {
        var shown = words.ToHashSet(StringComparer.Ordinal);
        // One that was taken back falls again when it is tapped again.
        _landed.IntersectWith(shown);
        foreach (var gone in _falling.Keys.Where(word => !moves || !shown.Contains(word)).ToArray())
            _falling.Remove(gone);
        foreach (var word in shown.Where(word => !_landed.Contains(word)))
            if (moves)
                _falling.TryAdd(word, null);
            else
                _landed.Add(word);
    }

    internal void Advance(TimeSpan now)
    {
        _now = now;
        foreach (var (word, began) in _falling.ToArray())
            if (began is not { } from)
                _falling[word] = now;
            else if (now - from >= Time)
            {
                _falling.Remove(word);
                _landed.Add(word);
            }
    }

    /// <returns>How much of its way it still has, and how strong it is drawn.</returns>
    internal (double Above, double Opacity) Of(string word)
    {
        if (!_falling.TryGetValue(word, out var began))
            return (0, 1);
        var part = began is { } from ? Math.Clamp((_now - from) / Time, 0, 1) : 0;
        return (1 - part * part, Math.Min(1, part / 0.7));
    }
}
