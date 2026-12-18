using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SentenceStudio.Contracts.Coach;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// Source contracts for the Compose Sam head: Compose-only presentation, the
/// shared presenter (no forked business logic), iOS-matching native.sam ids,
/// en/ko resources for every key it resolves, and owner-boundary clearing.
/// </summary>
public sealed class AndroidSamContractTests
{
    private static readonly string[] SamFiles =
    [
        "AndroidSliceShell.Sam.cs",
        "AndroidSliceShell.Sam.Compose.cs",
        "AndroidSliceShell.Sam.Entry.cs",
        "AndroidSliceShell.Sam.Cards.Compose.cs",
        "AndroidSliceShell.Sam.Settings.Compose.cs",
        "AndroidSamProjection.cs",
        "AndroidSamCards.cs",
    ];

    /// <summary>Copy uses the reviewed non-UI Essentials Clipboard, isolated in one file.</summary>
    [Fact]
    public void CopyUsesTheEssentialsClipboardAndNeverLogsTheText()
    {
        var clipboard = Code("AndroidSamClipboard.cs");
        Assert.Contains("using Microsoft.Maui.ApplicationModel.DataTransfer;", clipboard);
        Assert.Contains("Clipboard.Default.SetTextAsync(text)", clipboard);
        Assert.DoesNotMatch(@"Android\.Widget|AndroidX\.AppCompat|Microsoft\.Maui\.Controls", clipboard);
        var copy = Between(Code("AndroidSliceShell.Sam.cs"), "private void CopySamMessage(", "\n    });");
        Assert.Contains("sam.ReportCopyResult(messageId, copied);", copy);
        Assert.DoesNotMatch(@"Log\.\w+\([^)]*\btext\b", copy);
        var project = File.ReadAllText(Path.Combine(Root, "SentenceStudio.Native.Android.csproj"));
        Assert.Contains("<PackageReference Include=\"Microsoft.Maui.Essentials\" />", project);
        Assert.DoesNotContain("Microsoft.Maui.Controls", project);
    }

    /// <summary>The hard-write confirm passes no value from the head: the presenter holds it.</summary>
    [Fact]
    public void HardWriteConfirmCarriesNoValueThroughTheHead()
    {
        var shell = Code("AndroidSliceShell.Sam.cs");
        Assert.Contains("sam.ConfirmWriteAsync(_lifetime.Token)", shell);
        Assert.DoesNotMatch(@"CoachWriteConfirmation|ConfirmationToken|ConfirmationValue",
            string.Concat(SamFiles.Select(Code)));
    }

    /// <summary>Settings shows the Learning Coach and memory cards and loads them on open.</summary>
    [Fact]
    public void SettingsHostsTheSamSectionsAndLoadsThemOnOpen()
    {
        Assert.Contains("RenderSamSettings(palette)", Code("AndroidSliceShell.SettingsPages.Compose.cs"));
        Assert.Contains("OpenSamSettings();",
            Between(Code("AndroidSliceShell.Tabs.cs"), "private void OpenSettingsTab()", "\n    }"));
        var open = Between(Code("AndroidSliceShell.Sam.cs"), "private void OpenSamSettings()", "\n    }");
        Assert.Contains("RefreshAvailabilityAsync", open);
        Assert.Contains("LoadMemoryAsync", open);
    }

    [Fact]
    public void SendPushesTheLatestTypedTextAndAccountChangeClearsTheDraft()
    {
        var shell = File.ReadAllText(Path.Combine(Root, "AndroidSliceShell.Sam.cs"));
        var send = Between(shell, "private void SendSam()", "\n    }");
        Assert.True(send.IndexOf("_sam?.SetDraft(typed)", StringComparison.Ordinal)
            < send.IndexOf("SamState.CanSend", StringComparison.Ordinal));
        var clear = Between(shell, "private void ClearSamForAccountBoundary()", "\n    }");
        Assert.Contains("_samDraftSynced = string.Empty;", clear);
        Assert.Contains("NewTextFieldValue(string.Empty)", clear);
    }

    /// <summary>
    /// Issue 393: Copy and the report link are in a row that wraps (a FlowRow), so the report link
    /// goes under Copy where the two do not fit. In a Row the second child got only what the first
    /// left, and its title wrapped. This reads the source; it does not draw the row.
    /// </summary>
    [Fact]
    public void CopyAndReportShareARowThatWrapsInsteadOfSqueezingTheSecondTitle()
    {
        var actions = Between(Code("AndroidSliceShell.Sam.Cards.Compose.cs"),
            "private IEnumerable<ComposableNode> SamMessageActions(", "\n    }");
        Assert.Contains("var row = new FlowRow { Modifier.FillMaxWidth() };", actions);
        Assert.DoesNotContain("new Row(", actions);
        Assert.Contains("row.Add(SamReportedCaption(", actions);
    }

    /// <summary>
    /// Issue 465: a vocabulary set's Approve and Decline, and a suggestion's two buttons, are each
    /// as wide as their titles in a row that wraps (SamButtonRow, a FlowRow). They were two halves
    /// of a Row, and a half is narrower than "Approve complete set" on a phone at the default text
    /// size. This reads the source; it does not draw the row.
    /// </summary>
    [Theory]
    [InlineData("private ComposableNode SamVocabularySet(", "native.sam.vocabset.approve", "native.sam.vocabset.decline")]
    [InlineData("private ComposableNode SamSuggestion(", "native.sam.suggestion.accept", "native.sam.suggestion.reject")]
    public void APairOfSamButtonsWrapsInsteadOfSharingTheRowInHalves(string card, string first, string second)
    {
        var compose = Code("AndroidSliceShell.Sam.Compose.cs");
        var body = Between(compose, card, "\n    }");
        Assert.Contains("rows.Add(SamButtonPair(", body);
        Assert.Contains($"\"{first}\"", body);
        Assert.Contains($"\"{second}\"", body);
        var pair = Between(compose, "private static ComposableNode SamButtonPair(", ";\n");
        Assert.Contains("SamButtonRow([", pair);
        Assert.Contains("SamButton(primary, primaryTag, primaryAction, enabled, AndroidSamButtonStyle.Primary", pair);
        Assert.Contains("SamButton(secondary, secondaryTag, secondaryAction, enabled, AndroidSamButtonStyle.Secondary", pair);
        Assert.DoesNotContain("new Row(", pair);
        Assert.DoesNotContain("Weight(", pair);
    }

    /// <summary>
    /// Issues 465 and 473: under a turn's status, Reload plan and Keep chatting (and any other two
    /// or three actions) are in a row that wraps, each as wide as its title. They were equal parts
    /// of a Row. One action alone keeps the row's whole width. This reads the source.
    /// </summary>
    [Fact]
    public void TheStatusActionsWrapInsteadOfSharingTheRowInEqualParts()
    {
        var status = Between(Code("AndroidSliceShell.Sam.Compose.cs"),
            "private ComposableNode SamStatus(", "\n    }");
        Assert.Contains("\"native.sam.reloadplan\"", status);
        Assert.Contains("\"native.sam.keepchatting\"", status);
        Assert.Contains("rows.Add(SamButtonRow(buttons));", status);
        Assert.Contains("? Action(label, tag, command, true, primary)", status);
        Assert.Contains(": SamButton(label, tag, command, true,", status);
        Assert.DoesNotContain("Weight(", status);
        Assert.DoesNotContain("new Row(Arrangement.SpacedBy(8)", status);
    }

    /// <summary>
    /// Issue 465: the report panel's Submit and Cancel and a conversation dialog's Cancel and
    /// confirm were already in a row that wraps before that issue; this keeps them there.
    /// </summary>
    [Theory]
    [InlineData("private ComposableNode SamReportPanel(", "native.sam.report.submit", "native.sam.report.cancel")]
    [InlineData("private ComposableNode SamConversationDialog(", "native.sam.conversations.dialog.cancel",
        "native.sam.conversations.dialog.confirm")]
    public void TheReportPanelsAndAConversationDialogsButtonsWrap(string card, string first, string second)
    {
        var cards = Code("AndroidSliceShell.Sam.Cards.Compose.cs");
        var body = Between(cards, card, "\n    }");
        var row = body[body.IndexOf("SamButtonRow([", StringComparison.Ordinal)..];
        Assert.Contains($"SamButton(Localize(", row);
        Assert.Contains($"\"{first}\"", row);
        Assert.Contains($"\"{second}\"", row);
        Assert.DoesNotContain("Weight(", body);
        Assert.Contains("var row = new FlowRow { Modifier.FillMaxWidth() };",
            Between(cards, "private static ComposableNode SamButtonRow(", "\n    }"));
    }

    private static string Between(string text, string start, string end)
    {
        var from = text.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, start);
        var to = text.IndexOf(end, from, StringComparison.Ordinal);
        return text[from..to];
    }

    [Fact]
    public void SamIsComposeOnlyAndBindsTheSharedPresenter()
    {
        foreach (var file in SamFiles)
        {
            var source = Code(file);
            Assert.DoesNotMatch(@"Android\.Widget|AndroidX\.AppCompat|\bAndroidView\b|Android\.App\.Dialog|Microsoft\.Maui", source);
        }
        var compose = Code("AndroidSliceShell.Sam.Compose.cs");
        Assert.Contains("new ModalBottomSheet(onDismissRequest: CloseSam", compose);
        Assert.Contains("new LazyColumn<AndroidSamRow>", compose);
        Assert.Contains("new FloatingActionButton(OpenSam)", compose);
        Assert.Contains("new BackHandler(ToggleSamConversations", compose);
        var wiring = Code("AndroidSliceShell.Sam.cs");
        Assert.Contains("GetRequiredService<NativeSamPresenter>()", wiring);
        Assert.DoesNotContain("ICoachApiClient", wiring + compose);
        Assert.Contains("services.AddOwnerBoundNativeSam(apiUri);", Code("AndroidServiceHost.cs"));
    }

    /// <summary>
    /// Captain 2026-11-04: the floating entry is round and shows only Sam's icon, like
    /// every other icon entry; its accessible name stays "Ask {coach}" (docs/sam-entry.md).
    /// </summary>
    [Fact]
    public void FloatingEntryIsARoundIconOnlyButtonNamedForTheCoach()
    {
        var compose = Code("AndroidSliceShell.Sam.Compose.cs");
        Assert.DoesNotContain("ExtendedFloatingActionButton", compose);
        var fab = Between(compose, "private ComposableNode RenderSamFab(", "\n    }\n");
        Assert.Contains("new FloatingActionButton(OpenSam)", fab);
        Assert.Contains("new Icon(Icons.Default.Face, null)", fab);
        Assert.DoesNotContain("new Text(", fab);
        Assert.Contains("Shape = Shape.Circle(),", fab);
        Assert.Contains("AndroidSamProjection.EntryLabel(", fab);
        Assert.Contains("semantics.ContentDescription(label);", fab);
        Assert.Contains("semantics.Role(SemanticsRole.Button);", fab);
        Assert.Contains(".TestTag(\"native.sam.fab\")", fab);
        Assert.Contains("ContainerColor = palette.Primary,", fab);
        Assert.Contains("ContentColor = palette.OnPrimary,", fab);
    }

    /// <summary>
    /// The floating button never covers content: it rides the shared rule (scroll,
    /// keyboard, TalkBack), leaves composition when hidden, and slides and fades.
    /// </summary>
    [Fact]
    public void FloatingEntryFollowsTheSharedHideOnScrollRule()
    {
        var compose = Code("AndroidSliceShell.Sam.Compose.cs");
        var fab = Between(compose, "private ComposableNode RenderSamFab(", "\n    }\n");
        Assert.Contains("new AnimatedVisibility(entry.IsShown, enter, exit) { fab }", fab);
        Assert.Contains("var keyboardUp = composer.ImeInsets().AsPaddingValues(composer).Bottom.Value > 0f;", fab);
        // The rule changes only after the pass commits (Compose: no side effects in composition).
        var effect = Between(fab, "composer.SideEffect(() =>", "});");
        Assert.Contains("entry.SetKeyboardVisible(keyboardUp) | entry.OnScroll(0, atStart, atEnd)", effect);
        Assert.Contains("MoveSamEntry();", effect);
        Assert.DoesNotContain("entry.SetKeyboardVisible(keyboardUp)",
            fab.Replace(effect, string.Empty, StringComparison.Ordinal));
        Assert.Contains("_ = _samEntryMotion.Value;", fab);
        Assert.Contains(".ClipToBounds()", fab);
        var withSam = Between(compose, "private ComposableNode WithSam(", "\n    }\n");
        Assert.Contains("Modifier.FillMaxSize().NestedScroll(observer)", withSam);
        Assert.Contains("RenderSamFab(floating, palette)", withSam);

        var entry = Code("AndroidSliceShell.Sam.Entry.cs");
        // One shared rule per floating screen: Dashboard (with Today's Plan) and Resources.
        Assert.Equal(2, Regex.Matches(entry, @"readonly NativeSamEntryAutoHide _sam\w+Entry = new\(\);").Count);
        // C# cannot implement NestedScrollConnection (Kotlin-mangled names, XA4217):
        // the pinned top app bar behavior observes the scroll and consumes nothing.
        Assert.DoesNotMatch(@"\b(class|record)\s+\w+[^{;]*INestedScrollConnection", entry);
        Assert.Contains("composer.PinnedScrollBehavior(offsets)", entry);
        Assert.Contains("ComposeExtensions.SnapshotFlow(() => offsets.ContentOffset)", entry);
        Assert.Contains("AndroidSamProjection.ScrollDeltaDp(last, offset, density)", entry);
        Assert.Contains("SamEntry(floating).Reset();", entry);
        Assert.Contains("manager.AddTouchExplorationStateChangeListener(listener);", entry);
        Assert.Contains("manager.RemoveTouchExplorationStateChangeListener(listener);", entry);
        Assert.Contains("SetSamScreenReader(manager.IsTouchExplorationEnabled);", entry);
        Assert.Contains("Transitions.SlideOutVertically(height => height,", entry);
        Assert.Contains("Transitions.FadeOut(0f,", entry);
        Assert.Contains("Transitions.SlideInVertically(height => height,", entry);
        Assert.Contains("Transitions.FadeIn(0f,", entry);
    }

    /// <summary>The Dashboard (with Today's Plan) and Resources leave room after their last item.</summary>
    [Fact]
    public void FloatingScreensLeaveRoomForTheButtonAfterTheirLastItem()
    {
        var dashboard = Between(Code("AndroidSliceShell.Compose.cs"),
            "private ComposableNode RenderDashboard(", "\n    }\n");
        Assert.Contains(".VerticalScroll(_dashboardScroll)", dashboard);
        Assert.Contains("bottom: SamFloatingBottomRoom(16))", dashboard);

        var resources = Between(Code("AndroidSliceShell.Resources.Compose.cs"),
            "private ComposableNode RenderResourcesPage(", "\n    }\n");
        Assert.Contains("var room = SamFloatingContentPadding();", resources);
        Assert.Equal(2, Regex.Matches(resources, @"ContentPadding = room,").Count);
        Assert.Contains("composer.RememberLazyGridState()", resources);
        Assert.Contains("composer.RememberLazyListState()", resources);
        Assert.Equal(2, Regex.Matches(resources, @"State = scroll,").Count);
        Assert.True(resources.IndexOf("_resourcesListScroll = null;", StringComparison.Ordinal)
            < resources.IndexOf("EnsureResources()", StringComparison.Ordinal));
    }

    /// <summary>
    /// Snackbars never sit under or over the floating button: the snackbar hosts are the screen
    /// toast (top) and Sam's notice snackbar (bottom, over the shell), and no screen places the
    /// floating button while the tab shell trial runs (the top-bar entry or the tab slot instead).
    /// </summary>
    [Fact]
    public void NoSnackbarSharesAScreenWithTheFloatingButton()
    {
        var hosts = Directory.GetFiles(Root, "*.cs")
            .Where(path => File.ReadAllText(path).Contains("new SnackbarHost(", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(["AndroidSliceShell.Messages.Compose.cs", "AndroidSliceShell.Notices.Compose.cs"], hosts);
        var shell = Code("AndroidSliceShell.Compose.cs");
        Assert.Single(Regex.Matches(shell, @"WithActivityToast\("));
        Assert.Contains("NativeDestination.Activity => WithActivityToast(composer, RenderActivity(palette)),", shell);
        foreach (var destination in Enum.GetValues<NativeDestination>())
            foreach (var tabBarShown in new[] { false, true })
                Assert.NotEqual(AndroidSamEntryPlacement.Floating, AndroidSamProjection.EntryPlacement(
                    destination, preview: false, tabBarShown, new NativeSamState(IsVisible: true)));
    }

    [Theory]
    [InlineData("native.sam.fab")]
    [InlineData("native.sam.panel")]
    [InlineData("native.sam.stream")]
    [InlineData("native.sam.composer")]
    [InlineData("native.sam.send")]
    [InlineData("native.sam.counter")]
    [InlineData("native.sam.close")]
    [InlineData("native.sam.size")]
    [InlineData("native.sam.conversations.toggle")]
    [InlineData("native.sam.conversations.new")]
    [InlineData("native.sam.conversation.")]
    [InlineData("native.sam.new")]
    [InlineData("native.sam.suggestion.accept")]
    [InlineData("native.sam.suggestion.reject")]
    [InlineData("native.sam.receipt.undo")]
    [InlineData("native.sam.vocabset.approve")]
    [InlineData("native.sam.vocabset.decline")]
    [InlineData("native.sam.vocabset.start")]
    [InlineData("native.sam.chip.")]
    [InlineData("native.sam.status")]
    [InlineData("native.sam.retry")]
    [InlineData("native.sam.stop")]
    [InlineData("native.sam.reloadplan")]
    [InlineData("native.sam.startnew")]
    [InlineData("native.sam.repair.")]
    [InlineData("native.sam.write.")]
    [InlineData("native.sam.copy.")]
    [InlineData("native.sam.report.")]
    [InlineData("native.sam.reported.")]
    [InlineData("native.sam.report.panel")]
    [InlineData("native.sam.report.reason.")]
    [InlineData("native.sam.report.submit")]
    [InlineData("native.sam.report.cancel")]
    [InlineData("native.sam.memory.candidate")]
    [InlineData("native.sam.memory.save")]
    [InlineData("native.sam.memory.edit")]
    [InlineData("native.sam.memory.onlythischat")]
    [InlineData("native.sam.memory.notnow")]
    [InlineData("native.sam.memory.editfield")]
    [InlineData("native.sam.memory.saveedited")]
    [InlineData("native.sam.memory.notice")]
    [InlineData("native.sam.dispute")]
    [InlineData("native.sam.dispute.state")]
    [InlineData("native.sam.conversations.outcome")]
    [InlineData("native.sam.conversations.dialog")]
    [InlineData("native.sam.conversations.dialog.confirm")]
    [InlineData("native.sam.conversations.dialog.cancel")]
    [InlineData("native.sam.conversations.rename.field")]
    [InlineData("native.sam.settings.coach")]
    [InlineData("native.sam.settings.description")]
    [InlineData("native.sam.settings.delete")]
    [InlineData("native.sam.settings.delete.caption")]
    [InlineData("native.sam.settings.delete.confirm")]
    [InlineData("native.sam.settings.notice")]
    [InlineData("native.sam.memory\"")]
    [InlineData("native.sam.memory.explainer.body")]
    [InlineData("native.sam.memory.explainer.settings")]
    [InlineData("native.sam.memory.tabs")]
    [InlineData("native.sam.memory.forgetall.caption")]
    [InlineData("native.sam.memory.forgetall")]
    [InlineData("native.sam.memory.paused")]
    public void EverySamSurfaceHasTheIosTestTag(string id) =>
        Assert.Contains($"\"{id}", string.Concat(SamFiles.Select(Code)));

    /// <summary>
    /// The Sam settings IDs iOS dropped with its Form Sections (a wrapper, the memory panel and the
    /// per-tab IDs, now one segmented control) are gone here too; the Settings sections carry the
    /// iOS names.
    /// </summary>
    [Theory]
    [InlineData("native.sam.settings")]
    [InlineData("native.sam.memory.panel")]
    [InlineData("native.sam.memory.tab.active")]
    [InlineData("native.sam.memory.tab.candidates")]
    public void TheSamSettingsIdsIosDroppedAreGone(string id)
    {
        Assert.DoesNotContain($"\"{id}\"", string.Concat(SamFiles.Select(Code)));
        var ios = File.ReadAllText(Path.Combine(Root, "..", "SentenceStudio.Native.iOS", "Views", "Settings",
            "SamSettingsComponent.cs"));
        Assert.DoesNotContain($"\"{id}\"", ios);
    }

    [Theory]
    [InlineData("native.sam.settings.coach")]
    [InlineData("native.sam.memory")]
    [InlineData("native.sam.memory.tabs")]
    public void TheSamSettingsSectionsHaveTheIosIds(string id)
    {
        Assert.Contains($"\"{id}\"", Code("AndroidSliceShell.Sam.Settings.Compose.cs"));
        var ios = File.ReadAllText(Path.Combine(Root, "..", "SentenceStudio.Native.iOS", "Views", "Settings",
            "SamSettingsComponent.cs"));
        Assert.Contains($"\"{id}\"", ios);
    }

    [Theory]
    [InlineData("AppResources.resx")]
    [InlineData("AppResources.ko.resx")]
    public void EveryResourceKeyTheComposeSamResolvesExistsInEnglishAndKorean(string file)
    {
        var names = XDocument.Load(Path.Combine(Root, "..", "SentenceStudio.Shared", "Resources",
                "Strings", file)).Descendants("data")
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Element("value")?.Value))
            .Select(entry => entry.Attribute("name")!.Value)
            .ToHashSet(StringComparer.Ordinal);
        var literal = Regex.Matches(string.Concat(SamFiles.Select(Code)),
                "\"((?:Coach|NativeSam|Common)_[A-Za-z_]+)\"")
            .Select(match => match.Groups[1].Value)
            .Where(key => !key.EndsWith('_'))
            .Distinct()
            .ToArray();
        Assert.NotEmpty(literal);
        var composed = Enum.GetNames<CoachAnswerBlockKind>().Where(kind => kind != "Answer")
            .Select(kind => "Coach_AnswerBlock_" + kind);
        Assert.Empty(literal.Concat(composed).Where(key => !names.Contains(key)));
    }

    /// <summary>Every owner change and sign-out drops the previous owner's Sam state.</summary>
    [Fact]
    public void AccountBoundariesClearSam()
    {
        var shell = Code("AndroidSliceShell.cs");
        Assert.Equal(3, Regex.Matches(shell, @"ClearSamForAccountBoundary\(\);").Count);
        Assert.Contains("DetachSam();", shell);
        Assert.Contains("Post(DetachSam);", shell);
        Assert.Contains("Post(RefreshSamAvailability);", shell);
    }

    /// <summary>
    /// Issue 755 (review of pull request 764): a word row Sam offers during a quiz or activity opens
    /// the word's Vocabulary page above it. The handler does not refuse a running quiz or activity
    /// and does not leave it; the page is drawn over the run's destination, Back closes the page
    /// first, and a hidden-answer row says that opening it shows the answer. This reads the source;
    /// the shell needs a device to run.
    /// </summary>
    [Fact]
    public void ASamWordRowOpensTheEditorAboveARunningQuizOrActivityAndKeepsIt()
    {
        var sam = Code("AndroidSliceShell.Sam.cs");
        var handler = Between(sam, "private void OnSamWordRequested(", "\n    }");
        Assert.Contains("IsRunOpen", handler);
        Assert.Contains("OpenMoreScreen(MoreScreen.Vocabulary, openWordId: wordId)", handler);
        Assert.DoesNotContain("LeaveQuiz", handler);
        Assert.DoesNotContain("LeaveActivity", handler);
        Assert.DoesNotContain("Destination =", handler);

        var more = Code("AndroidSliceShell.More.cs");
        var open = Between(more, "private void OpenMoreScreen(", "_moreMenu = null;");
        Assert.Contains("screen == MoreScreen.Vocabulary && openWordId is not null && IsRunOpen", open);
        var run = Between(more, "private bool IsRunOpen", ";");
        Assert.Contains("NativeDestination.VocabularyQuiz", run);
        Assert.Contains("NativeDestination.Activity", run);

        var compose = Code("AndroidSliceShell.Compose.cs");
        Assert.Matches(new Regex(@"NativeDestination\.VocabularyQuiz or NativeDestination\.QuizSummary or NativeDestination\.Activity\s+when IsMoreScreenOpen => WithMoreToast\(composer, RenderMoreScreen\(palette\)\)"), compose);

        var back = Between(Code("AndroidSliceShell.cs"), "public bool HandleBack()", "HandleSettingsBack()");
        Assert.Contains("HandleMoreBack()", back);

        var row = Between(Code("AndroidSliceShell.Sam.Compose.cs"), "private ComposableNode SamWordList(", "\n    }");
        Assert.Contains("Localize(\"Coach_WordList_AnswerHidden\")", row);
        Assert.Contains("Localize(\"Coach_WordList_Word\")", row);
        Assert.Contains("Body(native, palette, secondary: true)", row);
    }

    private static string Code(string name) => string.Join('\n', File.ReadAllText(Path.Combine(Root, name))
        .Split('\n').Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)
            && !line.TrimStart().StartsWith("///", StringComparison.Ordinal)));

    private static string Root => typeof(AndroidSamContractTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;
}
