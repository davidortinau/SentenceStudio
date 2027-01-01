using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.Android;

/// <summary>The path of each drawn layer, kept while only what is lit changes.</summary>
internal static class AndroidMountainPaths
{
    /// <summary>
    /// The layers with the paths there are already. A path is known by its circles: two layers of one source, one lit and one
    /// dimmed, can be as large as each other, and other words can be lit that are as many as the last.
    /// </summary>
    internal static List<(MountainLayer Layer, TPath Path)> Keep<TPath>(
        IReadOnlyList<(MountainLayer Layer, TPath Path)> before, IEnumerable<MountainLayer> layers, Func<MountainLayer, TPath> make)
    {
        var made = new List<(MountainLayer, TPath)>();
        foreach (var layer in layers)
        {
            var at = before.Count - 1;
            while (at >= 0 && !before[at].Layer.Circles.AsSpan().SequenceEqual(layer.Circles))
                at--;
            made.Add((layer, at >= 0 ? before[at].Path : make(layer)));
        }
        return made;
    }
}
