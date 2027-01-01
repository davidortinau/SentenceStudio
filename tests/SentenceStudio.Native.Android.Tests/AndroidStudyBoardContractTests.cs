using System.Reflection;
using System.Text.RegularExpressions;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// The Study page redesign on Android (docs/parity-plan-2026-12.md, step 5; iOS
/// StudyBoardComponent): the header, the Guided and Self study focus cards, Recent, the resource
/// Watching picker and one Activities card. The Compose code needs the Android workload, so the
/// shell's drawing and wiring are read from source; the shared rules it uses are run as code.
/// </summary>
public sealed class AndroidStudyBoardContractTests
{
    private const string Board = "AndroidSliceShell.StudyBoard.Compose.cs";
    private const string Commands = "AndroidSliceShell.StudyBoard.cs";

    [Fact]
    public void TheShellAsksThePresenterForBothFocuses()
    {
        var shell = Source("AndroidSliceShell.cs");
        // The signed-in presenter and the Debug preview's.
        Assert.Equal(2, Regex.Matches(shell, @"_dashboard\.ShowsBothFocuses = true;").Count);
        var dashboard = SourceSlice.Between(Source("AndroidSliceShell.Compose.cs"),
            "private ComposableNode RenderDashboard(", "private ComposableNode RenderNewLearner(");
        Assert.Contains("AddStudyBoard(viewport, top, palette);", dashboard);
        // The start view and the welcome stay ahead of the board.
        Assert.True(dashboard.IndexOf("viewport.Add(RenderNewLearner(palette));", StringComparison.Ordinal)
            < dashboard.IndexOf("AddStudyBoard(viewport, top, palette);", StringComparison.Ordinal));
    }

    [Fact]
    public void EachDayStartsGuided_SelfStudyIsKeptOnlyForTheDay()
    {
        var today = new DateOnly(2026, 12, 18);
        var chosen = NativeStudyBoard.FocusValue(NativeDashboardMode.ChooseOwn, today);
        Assert.Equal(NativeDashboardMode.ChooseOwn, NativeStudyBoard.FocusOnOpen(chosen, today));
        Assert.Equal(NativeDashboardMode.TodaysPlan, NativeStudyBoard.FocusOnOpen(chosen, today.AddDays(1)));
        // The old two-mode dashboard's value opens on Guided.
        Assert.Equal(NativeDashboardMode.TodaysPlan, NativeStudyBoard.FocusOnOpen("ChooseOwn", today));
        Assert.Equal(NativeDashboardMode.TodaysPlan, NativeStudyBoard.FocusOnOpen(null, today));

        // The collapsed card is the only switch; it goes through the presenter, which stores the day.
        var commands = Source(Commands);
        var select = SourceSlice.Between(commands, "private void SelectStudyFocus(", "private void SelectRecentSelfStudy(");
        Assert.Contains("dashboard.SetMode(focus);", select);
        Assert.Contains("_studyFilter = NativeStudyBoard.Effective(_studyFilter, focus);", select);
        Assert.Contains("!HasDashboardOwner(Auth.UserId)", select);
        var board = Source(Board);
        Assert.Contains("modifier.Clickable(() => SelectStudyFocus(focus))", board);
        Assert.Contains("NativeDashboardMode.TodaysPlan, palette);", board);
        Assert.Contains("null, NativeDashboardMode.ChooseOwn, palette);", board);
        Assert.DoesNotContain("SelectDashboardMode", string.Concat(Directory.GetFiles(Root, "*.cs").Select(File.ReadAllText)));
    }

    [Fact]
    public void TheHeaderIsTheLanguage_TheSummary_AndTodaysPill()
    {
        var header = SourceSlice.Between(Source(Board), "private ComposableNode StudyHeader(",
            "// ---- Focus column");
        Assert.Contains("StudyLanguageHeading(palette, 28) }", header);
        // The shared texts and count: a ring for the words met, a dot for the known ones, one sentence for TalkBack.
        Assert.Contains("StudySummaryText.From(vocab, Localize)", header);
        Assert.Contains("semantics.ContentDescription(summary.Spoken)", header);
        Assert.Contains("Count(\".met\", summary.Met, known: false), Count(\".known\", summary.Known, known: true)", header);
        // Beside the language on a wide row, under it on a narrow one.
        Assert.Contains("if (NativeAdaptiveLayout.StudyHeaderStacked(width ?? WindowWidthDp, WindowFontScale))", header);
        foreach (var key in new[] { "Study_Today", "Study_KnownToday", "Study_MovedUp", "Study_PreviewCounts", "Dashboard_DayStreak" })
            Assert.Contains($"\"{key}\"", header);
        Assert.Contains("state.StudyToday is { HasStudied: true } today", header);
        // The streak badge's colours are the theme's warning roles.
        Assert.Contains("palette.Theme.WarningAlert", header);
    }

    [Fact]
    public void TheGuidedCardShowsThePlanInEveryPhase()
    {
        var guided = SourceSlice.Between(Source(Board), "private ComposableNode GuidedExpanded(",
            "private ComposableNode GuidedCollapsed(");
        Assert.Contains("NativeStudyBoard.GuidedContent(state.Cards)", guided);
        Assert.Contains("\"Study_ResourceStats\"", guided);
        Assert.Contains("StudyBoardRules.GuidedWords(Localize, ", guided);
        Assert.Contains("GuidedSkillRow(key + \".skill\"", guided);
        Assert.Contains("Localize(\"Study_Skill\")", SourceSlice.Between(Source(Board), "private ComposableNode GuidedSkillRow(", "private ComposableNode SkillDetailsDialog("));
        Assert.Contains("OpenFlashcardPreview", guided);
        foreach (var phase in new[] { "case NativePhase.Ready:", "case NativePhase.Idle or NativePhase.Loading:",
                     "case NativePhase.Empty:", "case NativePhase.PendingSync:", "default:" })
            Assert.Contains(phase, guided);
        Assert.Contains("key + \".generate\", GeneratePlan", guided);
        Assert.Contains("\"native.dashboard.sync.retry\", RefreshPlan", guided);
        Assert.Contains("StatusAlert(DashboardErrorText(state.ErrorKey), palette, error: true", guided);
        var collapsed = SourceSlice.Between(Source(Board), "private ComposableNode GuidedCollapsed(",
            "private ComposableNode SelfStudyExpanded(");
        Assert.Contains("NativeStudyBoard.StepCount(state.Cards)", collapsed);
        Assert.Contains("\"Study_PlanSteps\"", collapsed);
    }

    [Fact]
    public void TheSelfStudyCardOpensTheChoosersAndShowsTheCounts()
    {
        var self = SourceSlice.Between(Source(Board), "private ComposableNode SelfStudyExpanded(",
            "// ---- Recent");
        Assert.Contains("state.ResourceStats.TryGetValue(resource.Id, out var stats)", self);
        Assert.Contains("\"Study_CombinedStats\"", self);
        Assert.Contains("state.ResourceStatsErrorKey is { } countsError", self);
        Assert.Contains("\"Study_ChooseResources\"", self);
        Assert.Contains("\"Study_ChooseSkill\"", self);
        Assert.Contains("\"Study_ChooseWhatToStudy\"", self);
        Assert.Contains("ChooseSelector.Resources, palette)", self);
        Assert.Contains("ChooseSelector.Skills, palette)", self);
    }

    [Fact]
    public void RecentIsReadAndWrittenThroughTheSharedCode()
    {
        var recent = SourceSlice.Between(Source(Board), "private ComposableNode? StudyRecent(",
            "// When a Recent combination was last used");
        Assert.Contains("state.RecentSelfStudy", recent);
        Assert.Contains("NativeDashboardPresenter.RecentShown", recent);
        // The current choice is left out.
        Assert.Contains("if (isCurrent)\n                continue;", recent);
        Assert.Contains("SelectRecentSelfStudy(recentId)", recent);
        var select = SourceSlice.Between(Source(Commands), "private void SelectRecentSelfStudy(",
            "private void SetStudyFilter(");
        Assert.Contains("dashboard.SelectRecent(recentId);", select);
        Assert.Contains("await dashboard.RefreshResourceStatsAsync(cancellationToken);", select);

        // Every Self study start writes it (StudyDayData, so it reaches iOS and the web), before
        // the activity or quiz opens.
        var quiz = SourceSlice.Between(Source("AndroidSliceShell.cs"), "public void OpenChooseOwnQuiz()",
            "private async Task StartQuizAsync(");
        Assert.True(quiz.IndexOf("await _dashboard.RecordSelfStudyAsync(selection, cancellationToken);", StringComparison.Ordinal)
            is > 0 and var record && record < quiz.IndexOf("await StartQuizAsync(launch, cancellationToken);", StringComparison.Ordinal));
        var activity = SourceSlice.Between(Source("AndroidSliceShell.Activities.cs"),
            "private void OpenChooseOwnActivity(", "private IServiceProvider? ActivityServices");
        Assert.True(activity.IndexOf("await _dashboard.RecordSelfStudyAsync(selection, cancellationToken);", StringComparison.Ordinal)
            is > 0 and var written && written < activity.IndexOf("await StartActivityAsync(launch, cancellationToken);", StringComparison.Ordinal));
    }

    [Fact]
    public void TheActivitiesCardHasTheSeventeenTilesInTheirFixedOrder()
    {
        Assert.Equal(17, NativeStudyBoard.Tiles.Length);
        var card = SourceSlice.Between(Source(Board), "private ComposableNode StudyActivitiesCard(",
            "private static string FilterTitle(");
        Assert.Contains("NativeStudyBoard.Visible(_studyFilter, focus, marks, state.TargetLanguage)", card);
        Assert.Contains("NativeStudyBoard.Marks(state.Cards)", card);
        Assert.Contains("NativeStudyBoard.RemainingMinutes(state.Cards)", card);
        Assert.Contains("\"Study_PlanComplete\"", card);
        Assert.Contains("\"Study_MinutesToGo\"", card);
        Assert.Contains("NativeAdaptiveLayout.StudyTileColumns(WindowWidthDp, WindowFontScale)", card);
        Assert.Contains("_studyLaunchErrorKey is { } launchError", card);

        // Every tile has its own icon.
        var icons = SourceSlice.Between(Source(Board), "private static Icon StudyTileIcon(string route)",
            "private ComposableNode StudyTile(");
        var names = typeof(NativeActivityCatalog).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral)
            .ToDictionary(field => (string)field.GetRawConstantValue()!, field => field.Name);
        foreach (var tile in NativeStudyBoard.Tiles)
            Assert.Contains(tile.Route == NativeStudyBoard.QuizRoute
                ? "NativeStudyBoard.QuizRoute =>" : $"NativeActivityCatalog.{names[tile.Route]} =>", icons);
    }

    [Fact]
    public void APlanStepsTileCarriesANumberedRing_AndSaysNextResumeOrDone()
    {
        var tile = SourceSlice.Between(Source(Board), "private ComposableNode StudyTile(",
            "// ---- What to read or watch");
        Assert.Contains("mark.Step.ToString(CultureInfo.CurrentCulture)", tile);
        Assert.Contains("if (mark is { IsDone: false })", tile);
        Assert.Contains("\"Study_Minutes\"", tile);
        Assert.Contains("\"Study_StepState\"", tile);
        Assert.Contains("mark.IsResume ? \"Study_Resume\" : \"Study_Next\"", tile);
        Assert.Contains("\"Study_Done\"", tile);
        Assert.Contains("\"Study_Unavailable\"", tile);
        Assert.Contains("NativeStudyBoard.IsAvailable(tile, state.Mode, state.ChooseOwn, marks, guidedContent)", tile);
        Assert.Contains("modifier.Clickable(() => LaunchStudyTile(route))", tile);
        Assert.Contains("semantics.Role(SemanticsRole.Button);", tile);
        // Filled from the bottom by what is done of it, solid when it is done.
        Assert.Contains("scope.Size.Height * (1 - fraction)", tile);
    }

    [Fact]
    public void ATileStartsThePlanStep_ThePlansContent_OrTheSelfStudyChoice()
    {
        var launch = SourceSlice.Between(Source(Commands), "private void LaunchStudyTile(string route)",
            "private static bool CanLaunchOutsidePlan(");
        var marks = new[]
        {
            "NativeStudyBoard.Marks(Dashboard.Cards).TryGetValue(route, out var mark)", "{ UsesFocusContent: false }",
            "ActivityResources.Asks(route)", "if (!guided)", "Execute(OpenGuidedQuizAsync);",
        }.Select(mark => launch.IndexOf(mark, StringComparison.Ordinal)).ToArray();
        Assert.All(marks, position => Assert.True(position >= 0));
        Assert.Equal(marks.Order().ToArray(), marks);
        Assert.Contains("OpenPlanCard(mark.Card.Id);", launch);
        Assert.Contains("OpenChooseOwnQuiz();", launch);
        Assert.Contains("OpenChooseOwnActivity(route);", launch);
        var commands = Source(Commands);
        Assert.Contains("_dashboard.SelectGuidedLaunchAsync(cancellationToken)", commands);
        Assert.Contains("_dashboard.SelectOpenPracticeLaunch()", commands);
        Assert.Contains("\"Study_GuidedUnavailable\"", commands);
        Assert.Contains("route is NativeStudyBoard.QuizRoute or NativeActivityCatalog.VideoWatching", commands);
    }

    [Fact]
    public void DailyReviewIsOnTheGuidedCard_ItsTileAndTheQuickPass()
    {
        var focus = SourceSlice.Between(Source(Board), "private List<ComposableNode> StudyFocusColumn(", "private bool StudyCommandsEnabled");
        var order = new[] { "GuidedExpanded(state, palette)", "DailyReview.OffersQuickPass: true", "SelfStudyCollapsed(state, palette)",
            "StudyRecent(state, palette)" }
            .Select(part => focus.IndexOf(part, StringComparison.Ordinal)).ToArray();
        Assert.All(order, position => Assert.True(position >= 0));
        Assert.Equal(order.Order().ToArray(), order);
        // A plan change that failed is said on the page: the snackbar shows only good news.
        Assert.Contains("MessageBanners(state.PlanNotice, palette,", focus);
        foreach (var command in new[] { "NativeDailyReviewAccess.QuickStart, StartQuickPass", "NativeDailyReviewAccess.QuickNotToday, DeclineQuickPass" })
            Assert.Contains(command, focus);
        Assert.Contains("DailyReviewWords.Guided(state.DailyReview)", Source(Board));
        var tile = SourceSlice.Between(Source(Board), "private ComposableNode StudyTile(", "// ---- What to read or watch");
        Assert.Contains("DailyReviewWords.Tile(state.DailyReview)", tile);
        Assert.Contains("spoken.Add(line);", tile);
        Assert.Contains("if (mark.IsExtra && !done)", tile);
        Assert.Contains("\"Study_ExtraStepSpoken\"", tile);
        Assert.Contains("NativeStudyBoard.StepCount(state.Cards).Total", tile);
        var commands = Source(Commands);
        Assert.Contains("GetRequiredService<NativeActivityLaunchService>().QuickPass()", commands);
        Assert.Contains("_dashboard.DeclineQuickPassAsync(cancellationToken)", commands);
    }

    [Fact]
    public void ALongerStudyTimeIsOfferedAfterTheExtraPractice_NeverOnTheBoard()
    {
        Assert.DoesNotContain("Upgrade", Source(Board));
        const string studyTime = "AndroidSliceShell.StudyTime.cs";
        var rules = Source(studyTime);
        // Only a card past the study time leads to an offer; a visit starts with it, in the activity and in the quiz.
        Assert.Contains("(card is null ? null : NativeStudyBoard.Upgrade(Dashboard, card), false, null)", rules);
        Assert.Contains("BeginVisit(planCard);", Source("AndroidSliceShell.Activities.cs"));
        var shell = Source("AndroidSliceShell.cs");
        Assert.Contains("Publish(() => BeginVisit(card));", shell);
        Assert.Contains("NoteQuiz(state);", SourceSlice.Between(shell, "private void UpdateQuizState(", "private void Execute("));
        Assert.Contains("NoteActivityPractice();", SourceSlice.Between(shell, "private void ApplyPublishedState()", "private void Post("));
        // Never without an answer, and once for a visit.
        var show = SourceSlice.Between(rules, "private void ShowStudyTimeOffer()", "private void KeepStudyTime()");
        Assert.Contains("if (!_hasPracticed || _extraPractice is not { } opened", show);
        Assert.True(show.IndexOf("_extraPractice = null;", StringComparison.Ordinal) is > 0 and var once
            && once < show.IndexOf("_dashboard.OfferStudyTime(opened)", StringComparison.Ordinal));
        // Saved at once; the plan is made again on the way back, which every exit takes.
        var accept = SourceSlice.Between(rules, "private void AcceptStudyTime()", "private async Task StudyLongerIfAcceptedAsync(");
        Assert.Contains("dashboard.SaveStudyTimeAsync(offer.LongerMinutes, _lifetime.Token)", accept);
        Assert.Contains("dashboard.StudyLongerAsync(minutes, cancellationToken)", rules);
        foreach (var exit in new[] { "AndroidSliceShell.cs", "AndroidSliceShell.Quiz.cs", "AndroidSliceShell.Activities.cs" })
        {
            Assert.Contains("await ReturnToStudyAsync(cancellationToken);", Source(exit));
            Assert.DoesNotContain("_dashboard.ReturnAsync(", Source(exit));
        }
        // Another account sees no offer, and closing the dialog any other way keeps the time.
        Assert.Contains("ResetStudyTime();", SourceSlice.Between(Source(Commands), "private void ResetStudyBoard()", "private void SelectStudyFocus("));
        Assert.Contains("new AndroidX.Compose.AlertDialog(KeepStudyTime)", rules);
        foreach (var key in new[] { "Title", "Body", "Accept", "Keep" })
            Assert.Contains($"\"Study_TimeOffer{key}\"", rules);
        Assert.Contains("StudyTimeDialog() is { } studyTime", Source("AndroidSliceShell.Compose.cs"));
    }

    [Fact]
    public void ReadingAndVideoWatchingOpenWhatWasChosenOrAPickerOfWhatWorks()
    {
        var commands = Source(Commands);
        var open = SourceSlice.Between(commands, "private async Task<bool> ChooseResourceAsync(", "private void PickResource(");
        Assert.Contains("GetRequiredService<NativeResourceChooser>()", open);
        Assert.Contains(".ChooseAsync(owner, route,", open);
        Assert.Contains("_resourcePicker = new(route, choice.Offered)", open);
        var pick = SourceSlice.Between(commands, "private void PickResource(", "private void DismissResourcePicker(");
        Assert.Contains(".FromPickAsync(owner, route, resourceId, cancellationToken)", pick);
        Assert.Contains("_studyLaunchErrorKey = \"Study_LaunchUnavailable\"", pick);
        var sheet = SourceSlice.Between(Source(Board), "private ComposableNode RenderResourcePicker(",
            "// ---- Shared pieces");
        Assert.Contains("new ModalBottomSheet(DismissResourcePicker,", sheet);
        Assert.Contains("ActivityResources.Keys(picker.Route)", sheet);
        Assert.Contains("picker.Offered.Length >= ActivityResources.SearchFrom", sheet);
        Assert.Contains("ActivityResources.Found(picker.Offered, picker.Search.Value.Text)", sheet);
        Assert.Contains("picker.Offered.IsEmpty ? none : \"Study_NoneFound\"", sheet);
        // The whole row is the button: its width and height come before the touch, the room inside after it.
        Assert.Matches(@"Modifier\.FillMaxWidth\(\)\.HeightIn\(min: AndroidVisualTheme\.ControlHeight\)\.TestTag\(id\)\s+\.Clickable\(\(\) => PickResource\(resourceId\)\)", sheet);
        Assert.Contains("PickResource(resourceId)", sheet);
        Assert.Contains("RenderResourcePicker(picker, palette)", Source("AndroidSliceShell.Compose.cs"));
    }

    [Fact]
    public void TheFilterIsAMenuOfTheFiltersOffered_WithTheOneInEffectChecked()
    {
        var menu = SourceSlice.Between(Source(Board), "private ComposableNode StudyFilterMenu(",
            "private static Icon StudyTileIcon(");
        Assert.Contains("NativeStudyBoard.Effective(_studyFilter, focus)", menu);
        Assert.Contains("foreach (var filter in NativeStudyBoard.Filters(focus))", menu);
        Assert.Contains("semantics.Selected(chosen);", menu);
        Assert.Contains("SetStudyFilter(value);", menu);
        // Today's plan is offered only under Guided.
        Assert.Contains(NativeStudyFilter.TodaysPlan, NativeStudyBoard.Filters(NativeDashboardMode.TodaysPlan));
        Assert.DoesNotContain(NativeStudyFilter.TodaysPlan, NativeStudyBoard.Filters(NativeDashboardMode.ChooseOwn));
    }

    [Fact]
    public void TheFocusColumnSitsBesideTheActivitiesOnAWideWindow()
    {
        var board = SourceSlice.Between(Source(Board), "private void AddStudyBoard(", "// ---- Header");
        Assert.Contains("if (NativeAdaptiveLayout.StudyBoardSideBySide(WindowWidthDp, WindowFontScale))", board);
        Assert.Contains("StudyFocusWithMountain(NativeAdaptiveLayout.StudyFocusColumnWidth, besideActivities: true, palette)", board);
        Assert.Contains("StudyActivitiesCard(palette, StudyMeasured(Modifier.Weight(1f), \"activities\"))", board);
        Assert.Contains("StudyActivitiesCard(palette, Modifier.FillMaxWidth())", board);
        Assert.Contains("Alignment.Vertical.Top", board);
    }

    [Fact]
    public void EveryPartHasItsStableTag()
    {
        var board = Source(Board);
        Assert.Contains("private const string StudyPrefix = \"native.study\";", board);
        foreach (var tag in new[]
                 {
                     "StudyPrefix + \".header\"", "StudyPrefix + \".summary\"", "StudyPrefix + \".streak\"",
                     "StudyPrefix + \".focus\"", "StudyPrefix + \".columns\"", "StudyPrefix + \".guided\"",
                     "StudyPrefix + \".guided.collapsed\"", "StudyPrefix + \".self\"", "StudyPrefix + \".self.collapsed\"",
                     "StudyPrefix + \".recent\"", "StudyPrefix + \".activities\"", "StudyPrefix + \".activities.filter\"",
                     "$\"{StudyPrefix}.tile.{tile.Route}\"", "StudyPrefix + \".resource\"",
                     "$\"{key}.option.{filter.ToString().ToLowerInvariant()}\"",
                 })
            Assert.Contains(tag, board);
    }

    [Fact]
    public void InLargeText_TheNameOfTheActivitiesHasTheRow_AndTheTimeAndTheFilterGoUnderIt()
    {
        var card = SourceSlice.Until(SourceSlice.From(Source(Board), "private ComposableNode StudyActivitiesCard("), "\n    }\n");
        Assert.Contains("var isStacked = WindowFontScale > 1 && NativeAdaptiveLayout.EffectiveWidth(width, WindowFontScale) < 350;", card);
        Assert.Contains("isStacked ? new Column { Modifier.FillMaxWidth(), name, header } : header,", card);
    }

    private static string Root => typeof(AndroidStudyBoardContractTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;

    private static string Source(string name) => File.ReadAllText(Path.Combine(Root, name));
}
