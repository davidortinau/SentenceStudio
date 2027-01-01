using AndroidX.Compose;
using AndroidX.Compose.Runtime;
using AndroidX.Compose.UI.Text.Input;
using SentenceStudio.Common;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Native;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using ComposeScrollState = AndroidX.Compose.ScrollState;
namespace SentenceStudio.Native.Android;

internal sealed partial class AndroidSliceShell
{
    public ComposableNode Build(IComposer composer)
    {
        _ = _revision.Value;
        _dashboardScroll = composer.Remember(() => new ComposeScrollState());
        _planExplanationScroll = composer.Remember(() => new ComposeScrollState());
        _quizScroll = composer.Remember(() => new ComposeScrollState());
        _detailsScroll = composer.Remember(() => new ComposeScrollState());
        RememberSam(composer);
        CollectWindowFold(composer);
        RememberQuizEffects(composer);
        RememberConversationEffects(composer);
        _photoFocus = composer.Remember(() => new FocusRequester());
        var restoreVersion = _photoFocusRestoreVersion;
        composer.Effect(restoreVersion, _ =>
        {
            if (restoreVersion > 0 && restoreVersion == _photoFocusRestoreVersion
                && Destination == NativeDestination.VocabularyQuiz
                && HasDashboardOwner(Auth.UserId)
                && AndroidQuizPhotoPolicy.CanOpenFullScreen(Quiz))
                RequestFocusQuietly(_photoFocus);
            return Task.CompletedTask;
        });
        var photoViewer = Destination == NativeDestination.VocabularyQuiz
            && _photoDialog is { } viewer
            && HasDashboardOwner(Auth.UserId)
            && AndroidQuizPhotoPresentationPolicy.CanPresent(
                Quiz, Auth.UserId, viewer.OwnerId, viewer.TurnId,
                viewer.PhotoUri, viewer.OpenedPhase)
            ? viewer : null;
        composer.Effect(AndroidEffectKey.Of(photoViewer), _ =>
        {
            if (photoViewer is not null
                && ReferenceEquals(_photoDialog, photoViewer)
                && AndroidQuizPhotoPresentationPolicy.CanPresent(
                    Quiz, Auth.UserId, photoViewer.OwnerId,
                    photoViewer.TurnId, photoViewer.PhotoUri,
                    photoViewer.OpenedPhase))
                photoViewer.FocusClose();
            return Task.CompletedTask;
        });
        var systemIsDark = MaterialTheme.IsSystemInDarkTheme(composer);
        var dark = CurrentAppearance.Mode.ResolveEffective(systemIsDark)
            == ThemeMode.Dark;
        var themeId = CurrentAppearance.ThemeId;
        var palette = AndroidVisualTheme.For(dark, themeId);
        _shownPalette = palette;
        var underClock = IsStartColourOnTop || IsLevelsShown && !IsLibrarySplitShown;
        FollowThemeSystemBars(composer, underClock ? AndroidVisualTheme.IsDarkUnder(palette) : AndroidVisualTheme.UsesDarkScheme(dark, themeId));
        var theme = new MaterialTheme
        {
            Dark = AndroidVisualTheme.UsesDarkScheme(dark, themeId),
            ColorScheme = AndroidVisualTheme.ColorScheme(dark, themeId),
            Typography = AndroidThemeFonts.Typography(themeId),
            UseDynamicColor = false,
        };
        if (photoViewer is not null)
        {
            theme.Add(photoViewer.Render());
            return theme;
        }
        if (_launching)
        {
            theme.Add(RenderLaunch());
            return theme;
        }
        var content = new Column
        {
            (underClock ? Modifier.FillMaxSize().NavigationBarsPadding() : IsStartMountainOnEdge ? Modifier.FillMaxSize().StatusBarsPadding()
                : Modifier.FillMaxSize().SystemBarsPadding()).ImePadding()
                .Semantics(semantics => semantics.TestTagsAsResourceId(true)),
        };
#if DEBUG
        if (_preview && Destination is not (NativeDestination.Dashboard
            or NativeDestination.TodaysPlan))
            content.Add(StatusAlert("Debug preview - isolated sample; not signed in.",
                palette, automationId: "native.debug.preview.banner"));
#endif
        _screenHeaderBar = null;
        ReconcileNotices();
        // Study, the Library and what opens above them have no small text; the other screens keep their sizes.
        var page = IsReadablePage ? AndroidVisualTheme.Readable(palette) : palette;
        var screen = Destination switch
        {
            _ when IsLibrarySplitShown => RenderLibrarySplit(composer, page),
            _ when IsLevelsShown => WithMoreToast(composer, LevelsPage(_levels!, page)),
            _ when IsNewWordShown => WithMoreToast(composer, VocabularyWordPage(NewWord!, page)),
            NativeDestination.Dashboard or NativeDestination.TodaysPlan
                when IsMoreScreenOpen => WithMoreToast(composer, RenderMoreScreen(page)),
            // A word Sam listed, opened above a running quiz or activity (IsRunOpen).
            NativeDestination.VocabularyQuiz or NativeDestination.QuizSummary or NativeDestination.Activity
                when IsMoreScreenOpen => WithMoreToast(composer, RenderMoreScreen(page)),
            NativeDestination.Dashboard or NativeDestination.TodaysPlan => _tab switch
            {
                ShellTab.Library => WithMoreToast(composer, RenderLibrary(page)),
                ShellTab.Settings => WithSettingsToast(composer, RenderSettings(palette)),
                _ => WithDashboardToast(composer, RenderDashboard(page)),
            },
            NativeDestination.Resources => RenderResources(page),
            NativeDestination.VocabularyQuiz or NativeDestination.QuizSummary => RenderQuiz(palette),
            NativeDestination.Activity => WithActivityToast(composer, RenderActivity(page)),
            _ => RenderStart(composer, page),
        };
        if (IsReadablePage)
        {
            var readable = new MaterialTheme
            {
                Dark = theme.Dark,
                ColorScheme = theme.ColorScheme,
                Typography = AndroidThemeFonts.Readable(themeId, AndroidVisualTheme.ReadableText),
                UseDynamicColor = false,
            };
            readable.Add(screen);
            screen = readable;
        }
        // Sam and his notice snackbar on every signed-in screen (source MainLayout), hosted once here.
        if (AndroidSamProjection.IsShellDestination(Destination))
            screen = WithNoticeToast(composer, WithSam(screen, palette));
        if (ShowsBottomTabs)
        {
            content.Add(new Box { Modifier.FillMaxWidth().Weight(1f), screen });
            content.Add(NavigationTabs(palette));
        }
        else
            content.Add(screen);
        if (SamSlotDialog(palette) is { } samSlot)
            content.Add(samSlot);
        if (StudyTimeDialog() is { } studyTime)
            content.Add(studyTime);
        if (!string.IsNullOrWhiteSpace(Error.Value) && !IsStartShown
            && Destination is not (NativeDestination.Dashboard
                or NativeDestination.TodaysPlan or NativeDestination.Resources))
            content.Add(StatusAlert(Error.Value, palette, error: true,
                automationId: "native.shell.error"));
        var surface = new Surface
        {
            Modifier = Modifier.FillMaxSize(),
            Color = palette.Background,
            ContentColor = palette.Text,
        };
        surface.Add(content);
        theme.Add(surface);
        return theme;
    }

    private bool IsReadablePage => IsMoreScreenOpen || IsNewWordShown || IsLevelsShown || IsStartShown || Destination switch
    {
        NativeDestination.Dashboard or NativeDestination.TodaysPlan => _tab != ShellTab.Settings,
        NativeDestination.Resources => true,
        NativeDestination.Activity => _tab == ShellTab.Library && _activityRoute == NativeActivityCatalog.MinimalPairs,
        _ => false,
    };

    private ComposableNode RenderDashboard(AndroidVisualPalette palette)
    {
        var state = Dashboard;
        var viewport = new Column(Arrangement.SpacedBy(8))
        {
            // The last card scrolls clear of a floating Sam button (docs/sam-entry.md); the tab shell has none.
            Modifier = StudyMeasured(Modifier.FillMaxWidth().Weight(1f), "page")
                .VerticalScroll(_dashboardScroll)
                .Padding(start: AndroidVisualTheme.PagePadding, top: 16,
                    end: AndroidVisualTheme.PagePadding, bottom: SamFloatingBottomRoom(16))
                .TestTag(NativeAccess.Plan),
        };
        var top = new Column(Arrangement.SpacedBy(8)) { Modifier = StudyMeasured(Modifier.FillMaxWidth(), "top") };
#if DEBUG
        if (_preview)
            top.Add(StatusAlert("Debug preview - isolated sample; not signed in.",
                palette, automationId: "native.debug.preview.banner"));
#endif
        if (!string.IsNullOrWhiteSpace(Error.Value))
            top.Add(StatusAlert(Error.Value, palette, error: true,
                automationId: "native.shell.error"));
        if (!_preview && state.IsNewUser)
        {
            if (!string.IsNullOrWhiteSpace(Error.Value))
                viewport.Add(top);
            viewport.Add(RenderNewLearner(palette));
            return new Column
            {
                Modifier.FillMaxSize().TestTag("native.dashboard.screen"),
                DashboardAppBar(palette),
                viewport,
            };
        }
        // Same honest text as the iOS Dashboard and its PendingSync phase.
        if (state.HasPendingSync && !IsFirstSyncOnItsWay
            && state.Phase is NativePhase.Ready or NativePhase.Empty)
            top.Add(StatusAlert(Localize("Native_SyncPending"), palette,
                automationId: "native.dashboard.sync.caption"));
        // The Study board (iOS StudyBoardComponent): header, focus column and the Activities
        // card. A plan that is loading, empty or failed shows in the Guided card.
        // A foldable partly folded draws the board in two halves, the app bar in the first (StudyHalves).
        var appBar = DashboardAppBar(palette);
        var halves = StudyHalves(appBar, viewport, top, palette);
        if (halves is null)
            AddStudyBoard(viewport, top, palette);

        var page = new Column
        {
            Modifier.FillMaxSize().TestTag("native.dashboard.screen"),
        };
        if (halves is null)
        {
            page.Add(appBar);
            page.Add(viewport);
        }
        else
            page.Add(halves);
        if (_chooseSelector.Value != (int)ChooseSelector.None && CanChooseSelfStudy)
            page.Add(RenderChooseSelector(palette));
        if (_resourcePicker is { } picker && !_preview && HasDashboardOwner(Auth.UserId))
            page.Add(MaterialFor(picker) is { } material ? MaterialSheet(material, palette) : RenderResourcePicker(picker, palette));
        return page;
    }

    /// <summary>
    /// The start view (source DashboardWelcomeView, iOS DashboardSections.Welcome): for a new
    /// learner, and for a language the learner has nothing in yet, which the text then names
    /// (NativeStudyStart). The language switch stays in reach, so a language chosen by mistake
    /// can be left and another added.
    /// </summary>
    private ComposableNode RenderNewLearner(AndroidVisualPalette palette)
    {
        var state = Dashboard;
        var available = !Busy.Value && !_dashboardStarterBusy
            && HasDashboardOwner(Auth.UserId);
        var column = new Column(Arrangement.SpacedBy(12))
        {
            Modifier.FillMaxWidth().TestTag("native.dashboard.new-user"),
        };
        if (OffersStudyLanguageSwitch)
            column.Add(new Box
            {
                Modifier.FillMaxWidth().TestTag("native.dashboard.newuser.language"),
                StudyLanguageHeading(palette, 24),
            });
        column.Add(Heading(NativeStudyStart.Title(state, Localize), palette, 24,
            Modifier.TestTag("native.dashboard.newuser.title").Semantics(semantics => semantics.Heading())));
        column.Add(Body(NativeStudyStart.Description(state, Localize), palette, secondary: true,
            modifier: Modifier.TestTag("native.dashboard.newuser.description")));
        if (_dashboardStarterErrorKey is { } starterError)
            column.Add(StatusAlert(Localize(starterError), palette, error: true,
                automationId: "native.dashboard.newuser.error"));
        column.Add(Card(palette, "native.dashboard.new-user.quick-start",
            Heading(Localize("Dashboard_QuickStart"), palette, 18),
            Body(Localize("NativeDashboard_QuickStartDescription"), palette,
                secondary: true),
            Action(Localize(_dashboardStarterBusy
                    ? "Dashboard_SettingUp" : "Dashboard_CreateStarterResource"),
                "native.dashboard.newuser.starter", CreateDashboardStarter, available)));
        column.Add(Card(palette, "native.dashboard.new-user.create-own",
            Heading(Localize("Dashboard_CreateYourOwn"), palette, 18),
            Body(Localize("Dashboard_CreateYourOwnDescription"), palette,
                secondary: true),
            Action(Localize("Dashboard_AddAResource"), "native.dashboard.newuser.add",
                OpenResourceAddFromDashboard, available, primary: false)));
        return column;
    }

    private void HandleBackAction() => HandleBack();

    private static string Localize(string key) =>
        LocalizationManager.Instance.GetString(key);
}
