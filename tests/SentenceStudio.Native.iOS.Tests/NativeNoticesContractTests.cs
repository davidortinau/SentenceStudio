using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// Source contracts for the notifications in Sam (Captain, 2026-11-30): a bell first in Sam's
/// header, the system's badge on every entry, the page alone when Sam cannot be reached,
/// SwiftUI only, stable ids, and English and Korean text for every key.
/// </summary>
public sealed class NativeNoticesContractTests
{
    private static readonly string[] Files =
    [
        "Features/Sam/NoticesView.cs",
        "App/ApplicationController.Notices.cs",
        "App/ApplicationScene.Sam.cs",
    ];

    [Fact]
    public void NoticesAreDrawnWithTheSwiftUIFacadeOnly()
    {
        foreach (var file in Files)
        {
            var source = string.Join('\n', Source(file).Split('\n')
                .Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
            Assert.DoesNotMatch(@"\bUIKit\b|\bUIView\b|\bUIViewController\b|\bUILabel\b", source);
            Assert.DoesNotContain("Microsoft.Maui", source);
        }
    }

    [Theory]
    [InlineData("native.sam.notifications")]
    [InlineData("native.notices.list")]
    [InlineData("native.notices.close")]
    [InlineData("native.notices.empty")]
    [InlineData("native.notices.sam-unavailable")]
    [InlineData("native.notices.attention")]
    [InlineData("native.notices.earlier")]
    [InlineData("\"native.notice.\" + notice.Key")]
    [InlineData("id + \".sync\"")]
    [InlineData("id + \".sync.result\"")]
    public void EveryNoticeSurfaceHasAStableAccessibilityId(string id)
    {
        var all = string.Concat(Files.Select(Source));
        Assert.Contains(id, all);
    }

    [Fact]
    public void TheBellIsFirstInSamsHeader_AndEveryEntryCarriesTheSystemBadge()
    {
        var scene = Source("App/ApplicationScene.Sam.cs");
        // First, so it is the last button to move into the bar's More menu.
        Assert.Contains("_samHeader = [_samBell, .. SamView.HeaderActions(", scene);
        var view = Source("Features/Sam/NoticesView.cs");
        Assert.Contains(".WithBadge(unread)", view);
        // Sam's tab slot and his toolbar entry on screens without the tab bar.
        Assert.Contains("_samTab.WithBadge(unread)", scene);
        Assert.Contains("button.WithBadge(unread)", scene);
        // The system's badge only: nothing draws a count of its own.
        Assert.DoesNotMatch(@"Views\.Text\([^)]*[Uu]nread", view + scene);
    }

    [Fact]
    public void WhenSamCannotBeReached_TheTabOpensTheNotificationsAlone_OtherwiseTheAnswerStays()
    {
        var library = Source("App/ApplicationController.Library.cs");
        var branch = SourceSlice.From(library, "var reason = SamSlotText(")[..700];
        Assert.Contains("if (!TryOpenNoticesAlone(reason))", branch);
        Assert.Contains("_samSlotPhase = SamSlotPhase.Answered;", branch);
        var notices = Source("App/ApplicationController.Notices.cs");
        var alone = SourceSlice.Between(notices, "private bool TryOpenNoticesAlone(", "private void ToggleNotices()");
        // Nothing to show: the caller's alert answers, as before.
        Assert.Contains("if (state.NeedsAttention.IsEmpty && state.Earlier.IsEmpty)\n            return false;", alone);
        Assert.Contains("_noticesAloneReason = reason;", alone);
        var scene = Source("App/ApplicationScene.Sam.cs");
        Assert.Contains("var presented = _app.IsSamPresented || alone;", scene);
        Assert.Contains("native.notices.close", scene);
    }

    [Fact]
    public void ANoticeIsAnnouncedOverTheTabShell_AndItsToastOpensTheNotifications()
    {
        var shell = Source("App/ApplicationScene.cs");
        Assert.Contains("WrapWithSam(Views.Overlay(_tabs, noticeToasts, SwiftOverlayEdge.Top))", shell);
        var scene = Source("App/ApplicationScene.Sam.cs");
        Assert.Contains("_app.DismissNoticeToast, _app.OpenNoticesFromToast", scene);
    }

    [Theory]
    [InlineData("AppResources.resx")]
    [InlineData("AppResources.ko.resx")]
    public void EveryNoticeKeyExistsInEnglishAndKorean(string file)
    {
        var names = XDocument.Load(Path.Combine(ResourcesPath, file)).Descendants("data")
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Element("value")?.Value))
            .Select(entry => entry.Attribute("name")!.Value)
            .ToHashSet(StringComparer.Ordinal);
        var source = string.Concat(Files.Select(Source))
            + File.ReadAllText(Path.Combine(HeadPath, "../SentenceStudio.Native/Notices/NativeSyncNotices.cs"));
        var keys = Regex.Matches(source, "\"(NativeNotice_[A-Za-z]+)\"")
            .Select(match => match.Groups[1].Value).Distinct().ToArray();
        Assert.True(keys.Length >= 12, $"Expected the notice keys, found {keys.Length}.");
        Assert.All(keys, key => Assert.Contains(key, names));
    }

    private static string Source(string relative) => File.ReadAllText(Path.Combine(HeadPath, relative));

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string ResourcesPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Shared/Resources/Strings"));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
