using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// The Writing shuffle button ("Shuffle vocabulary") draws a shuffle icon on Android, as the
/// iOS screen (the "shuffle" symbol) and the web page (bi-shuffle) do. It drew the refresh
/// icon, which reads as reload (issue 492). The core Material icon set the head references
/// has no shuffle icon, so the icon is one of the head's own vector resources.
/// </summary>
public sealed class AndroidWritingShuffleIconContractTests
{
    [Fact]
    public void ShuffleButtonDrawsAShuffleIconAndKeepsItsTagAndDescription()
    {
        var blocks = SourceSlice.From(Text("AndroidSliceShell.Writing.Compose.cs"),
            "private ComposableNode WritingBlocks(");
        var button = SourceSlice.Between(blocks, "var shuffle = new IconButton(", "cells.Add(shuffle);");

        Assert.Contains("new Icon(Resource.Drawable.ic_shuffle, shuffleLabel)", button);
        Assert.DoesNotContain("Icons.Default.Refresh", button);
        // What the button had before stays: its test tag, its accessible name, size and tint.
        Assert.Contains("Modifier.TestTag(NativeWritingAccess.Shuffle)", button);
        Assert.Contains("semantics.ContentDescription(shuffleLabel)", button);
        Assert.Contains("Modifier = Modifier.Size(24)", button);
        Assert.Contains("Tint = palette.Text", button);

        var icon = Text("Resources/drawable/ic_shuffle.xml");
        Assert.Contains("android:viewportWidth=\"24\"", icon);
        Assert.Contains("android:viewportHeight=\"24\"", icon);
        Assert.Contains("android:pathData=\"M10.59 9.17L5.41 4 4 5.41", icon);
    }

    private static string Text(string name) => File.ReadAllText(Path.Combine(Root, name)).Replace("\r\n", "\n");

    private static string Root => typeof(AndroidWritingShuffleIconContractTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;
}
