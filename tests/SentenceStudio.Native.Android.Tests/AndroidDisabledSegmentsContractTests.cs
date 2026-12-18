using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// The Compose binding's SegmentedButton takes no enabled state and its SemanticsScope has no
/// disabled marker (docs/native-review-backlog.md, "Settings by language on Android"), so a
/// segment row that takes no tap is one TalkBack node in the head: the chosen value and
/// "Unavailable", with the segments' actions cleared. This reads the source; the emulator check
/// reads the accessibility tree.
/// </summary>
public sealed class AndroidDisabledSegmentsContractTests
{
    [Fact]
    public void ADisabledSegmentRowIsOneUnavailableNodeWithNoAction()
    {
        var segments = Between(Code("AndroidSliceShell.Settings.Compose.cs"),
            "private static ComposableNode MoreSegments(", "\n    }\n");
        Assert.Contains("Modifier = enabled ? Modifier.FillMaxWidth().TestTag(tag) : Modifier.FillMaxWidth().Alpha(0.38f),",
            segments);
        var disabled = segments[segments.IndexOf("if (enabled)\n            return row;", StringComparison.Ordinal)..];
        Assert.Contains("Modifier.FillMaxWidth().TestTag(tag).ClearAndSetSemantics(semantics =>", disabled);
        Assert.Contains("semantics.ContentDescription(chosen);", disabled);
        Assert.Contains("semantics.StateDescription(unavailable);", disabled);
        Assert.Contains("Localize(\"NativeCommon_Unavailable\")", disabled);
        // A tap on a dimmed segment still does nothing.
        Assert.Contains("if (enabled && (allowReselect || !isSelected))", segments);
    }

    private static string Between(string text, string start, string end)
    {
        var from = text.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, $"'{start}' not found.");
        var to = text.IndexOf(end, from, StringComparison.Ordinal);
        Assert.True(to >= 0, $"'{end}' not found after '{start}'.");
        return text[from..(to + end.Length)];
    }

    private static string Code(string name) => File.ReadAllText(Path.Combine(Root, name));

    private static string Root => typeof(AndroidDisabledSegmentsContractTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;
}
