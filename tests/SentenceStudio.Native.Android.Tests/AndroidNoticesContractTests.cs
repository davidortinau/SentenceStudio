using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// Sam's system notices on Android follow the iOS head (AppController.Notices, NoticesComponent):
/// the shared notice center and sync rule, the shared decisions, the iOS automation IDs, a badge
/// on every Sam entry, and nothing of one owner's notices left for the next. This reads the
/// source; the drawing is checked on an emulator.
/// </summary>
public sealed class AndroidNoticesContractTests
{
    private static readonly string[] NoticeFiles =
    [
        "AndroidSliceShell.Notices.cs",
        "AndroidSliceShell.Notices.Compose.cs",
    ];

    [Fact]
    public void TheShellStartsTheSharedCenterAndSyncRuleBeforeTheSessionIsRestored()
    {
        var start = Between(Code("AndroidSliceShell.cs"), "private async Task InitializeNormalAsync(", "\n    }");
        Assert.True(start.IndexOf("StartNotices(_scope.ServiceProvider);", StringComparison.Ordinal)
            < start.IndexOf("_auth.RestoreAsync(", StringComparison.Ordinal));
        var notices = Between(Code("AndroidSliceShell.Notices.cs"), "private void StartNotices(", "\n    }");
        Assert.Contains("GetRequiredService<NativeNoticeCenter>()", notices);
        Assert.Contains("GetRequiredService<NativeSyncNotices>()", notices);
        Assert.Contains("center.Changed += OnNoticesChanged;", notices);
        Assert.Contains("center.Announced += OnNoticeAnnounced;", notices);
        // The preview switch and dispose let go of the center their host owns.
        var shell = Code("AndroidSliceShell.cs");
        Assert.Equal(2, Regex.Matches(shell, @"StopNotices\(\);").Count);
    }

    /// <summary>The decisions are the shared ones the iOS head uses, not a copy.</summary>
    [Fact]
    public void TheDecisionsAreTheSharedNoticeRules()
    {
        var code = string.Concat(NoticeFiles.Select(Code));
        Assert.Contains("NoticeRules.OpenOnSamOpen(", code);
        Assert.Contains("NoticeRules.SyncResultKey(outcome)", code);
        Assert.Contains("NoticeRules.BellLabel(", code);
        Assert.Contains("NativeNoticeFormat.When(", code);
        Assert.DoesNotContain("OnSamOpenWindow", code);
        Assert.False(File.Exists(Path.Combine(Root, "..", "SentenceStudio.Native.iOS", "App", "NoticeRules.cs")));
    }

    [Theory]
    [InlineData("native.sam.notifications")]
    [InlineData("native.notices.list")]
    [InlineData("native.notices.toast")]
    [InlineData("native.notices.empty")]
    [InlineData("native.notices.attention")]
    [InlineData("native.notices.earlier")]
    [InlineData("native.notices.sam-unavailable")]
    [InlineData("native.notices.close")]
    [InlineData("native.notice.")]
    public void EveryNoticeSurfaceHasTheIosId(string id)
    {
        Assert.Contains($"\"{id}", string.Concat(NoticeFiles.Select(Code)));
        var ios = File.ReadAllText(Path.Combine(Root, "..", "SentenceStudio.Native.iOS", "Views", "Sam",
            "NoticesComponent.cs")) + File.ReadAllText(Path.Combine(Root, "..", "SentenceStudio.Native.iOS",
            "App", "AppRootComponent.cs"));
        Assert.Contains($"\"{id}", ios);
    }

    /// <summary>The card's parts carry the iOS suffixes after "native.notice.{key}".</summary>
    [Theory]
    [InlineData(".symbol")]
    [InlineData(".title")]
    [InlineData(".when")]
    [InlineData(".body")]
    [InlineData(".sync")]
    [InlineData(".sync.result")]
    public void EveryCardPartHasTheIosSuffix(string suffix) =>
        Assert.Contains($"id + \"{suffix}\"", Code("AndroidSliceShell.Notices.Compose.cs"));

    /// <summary>The count is on Sam's tab slot, on his top bar entry and on the bell, and said by TalkBack.</summary>
    [Fact]
    public void EverySamEntryCarriesTheUnreadBadge()
    {
        var slot = Between(Code("AndroidSliceShell.Tabs.Compose.cs"), "private ComposableNode SamTabSlot(", "\n    }");
        Assert.Contains("WithNoticeBadge(", slot);
        Assert.Contains("semantics.StateDescription(count)", slot);
        var topBar = Between(Code("AndroidSliceShell.Sam.Compose.cs"), "private void AddSamTopBarAction(", "\n    }");
        Assert.Contains("WithNoticeBadge(", topBar);
        Assert.Contains("semantics.StateDescription(count)", topBar);
        var header = Between(Code("AndroidSliceShell.Sam.Compose.cs"), "private ComposableNode SamHeader(", "\n    }");
        Assert.Contains("row.Add(NoticesBell(palette));", header);
        var badge = Between(Code("AndroidSliceShell.Notices.Compose.cs"), "private static ComposableNode WithNoticeBadge(", "\n    }");
        Assert.Contains("if (unread <= 0)", badge);
        Assert.Contains("new BadgedBox", badge);
    }

    /// <summary>
    /// Sam's slot opens on the notifications with something unread; when Sam cannot be reached
    /// they open alone with the reason, and the answer dialog shows only when there are none.
    /// </summary>
    [Fact]
    public void TheSlotOpensOnTheNotificationsOrShowsThemAlone()
    {
        var tabs = Code("AndroidSliceShell.Tabs.cs");
        var open = Between(tabs, "private void OpenSamFromTab()", "\n    }");
        Assert.True(open.IndexOf("WantNoticesWhenSamOpens(always: false);", StringComparison.Ordinal)
            < open.IndexOf("OpenSamPanel();", StringComparison.Ordinal));
        var check = Between(tabs, "private async Task CheckSamForSlotAsync(", "\n    }");
        Assert.Contains("WantNoticesWhenSamOpens(always: false);", check);
        Assert.Contains("if (!TryOpenNoticesAlone(reason))", check);
        var sam = Code("AndroidSliceShell.Sam.Compose.cs");
        Assert.Contains("host.Add(RenderNoticesAlone(palette));", sam);
        Assert.Contains("new BackHandler(CloseNotices, enabled: notices)", sam);
        Assert.Contains("panel.Add(NoticesPage(palette, Modifier.FillMaxWidth().Weight(1f)));", sam);
        Assert.Contains("ReconcileNotices();", Code("AndroidSliceShell.Compose.cs"));
    }

    /// <summary>The snackbar's View opens the notifications; a dismissal ends the scheduled toast.</summary>
    [Fact]
    public void TheSnackbarOpensTheNotifications()
    {
        var toast = Between(Code("AndroidSliceShell.Notices.Compose.cs"), "private ComposableNode WithNoticeToast(", "\n    }");
        Assert.Contains("actionLabel: view", toast);
        Assert.Contains("SnackbarResult.ActionPerformed", toast);
        Assert.Contains("Publish(OpenNoticesFromToast)", toast);
        Assert.Contains("DismissNoticeToast(toast.Id)", toast);
        Assert.Contains("screen = WithNoticeToast(composer, WithSam(screen, palette));", Code("AndroidSliceShell.Compose.cs"));
    }

    /// <summary>A sign-out or owner switch leaves nothing of the last owner's notices or sync result.</summary>
    [Fact]
    public void AnAccountBoundaryResetsTheNotices()
    {
        var clear = Between(Code("AndroidSliceShell.Sam.cs"), "private void ClearSamForAccountBoundary()", "\n    }");
        Assert.Contains("ResetNoticesForAccountBoundary();", clear);
        var reset = Between(Code("AndroidSliceShell.Notices.cs"), "private void ResetNoticesForAccountBoundary()", "\n    }");
        foreach (var field in new[] { "_noticesOpen = false;", "_noticeSyncResultKey = null;",
                     "_noticeSyncBusy = false;", "_noticeAnnouncement = null;", "_noticeBoundary++;",
                     "_noticeToasts = null;" })
            Assert.Contains(field, reset);
        var sync = Between(Code("AndroidSliceShell.Notices.cs"), "private async Task RunNoticeSyncAsync(", "\n    }");
        Assert.Contains("if (boundary != _noticeBoundary)", sync);
        // Never the message: a provider's text can carry request details.
        Assert.DoesNotContain("ex.Message", sync);
    }

    [Theory]
    [InlineData("AppResources.resx")]
    [InlineData("AppResources.ko.resx")]
    public void EveryResourceKeyTheNoticesResolveExistsInEnglishAndKorean(string file)
    {
        var names = XDocument.Load(Path.Combine(Root, "..", "SentenceStudio.Shared", "Resources",
                "Strings", file)).Descendants("data")
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Element("value")?.Value))
            .Select(entry => entry.Attribute("name")!.Value)
            .ToHashSet(StringComparer.Ordinal);
        var keys = Regex.Matches(string.Concat(NoticeFiles.Select(Code)),
                "\"((?:NativeNotice|Coach|Common)_[A-Za-z_]+)\"")
            .Select(match => match.Groups[1].Value)
            .Distinct()
            .ToArray();
        Assert.Contains("NativeNotice_View", keys);
        Assert.Empty(keys.Where(key => !names.Contains(key)));
    }

    private static string Between(string text, string start, string end)
    {
        var from = text.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, $"'{start}' not found.");
        var to = text.IndexOf(end, from + start.Length, StringComparison.Ordinal);
        Assert.True(to >= 0, $"'{end}' not found after '{start}'.");
        return text[from..to];
    }

    private static string Code(string name) => string.Join('\n', File.ReadAllText(Path.Combine(Root, name))
        .Split('\n').Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));

    private static string Root => typeof(AndroidNoticesContractTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;
}
