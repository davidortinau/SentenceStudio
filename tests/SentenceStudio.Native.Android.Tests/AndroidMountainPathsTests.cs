using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.Android.Tests;

public sealed class AndroidMountainPathsTests
{
    private static readonly Mountain Words = Mountain.BySource([.. Enumerable.Range(0, 6).Select(at => new MountainWord("w" + at, "w", "w", "drama", false, null, null, 0))]);
    private static readonly MountainLayout Layout = MountainLayout.For(6, 300, 200, 44);

    [Fact]
    public void AsManyLitWordsAsDimmedOnes_OfOneSource_KeepTheirOwnPaths()
    {
        var made = 0;
        int Make(MountainLayer layer) => ++made;
        var lit = Layers(MountainLight.These(["w0", "w1", "w2"]));
        Assert.Equal(2, lit.Count(layer => layer.Count == 3));
        var first = AndroidMountainPaths.Keep([], lit, Make);

        // "Show all", then the other three: as many as before, in other places.
        var all = AndroidMountainPaths.Keep(first, Layers(MountainLight.All), Make);
        Assert.DoesNotContain(all[0].Path, first.Select(item => item.Path));
        var others = AndroidMountainPaths.Keep(first, Layers(MountainLight.These(["w0", "w1", "w3"])), Make);
        Assert.Empty(others.Select(item => item.Path).Intersect(first.Select(item => item.Path)));
        var before = made;
        Assert.Equal(first.Select(item => item.Path), AndroidMountainPaths.Keep(first, Layers(MountainLight.These(["w0", "w1", "w2"])), Make).Select(item => item.Path));
        Assert.Equal(before, made);
    }

    private static IReadOnlyList<MountainLayer> Layers(MountainLight light) => MountainDrawing.For(Words, Layout, dark: true, light).Layers;
}
