using SentenceStudio.Native.iOS.Views.Activities;
using CoreFoundation;
using System.Globalization;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Services.Progress;
using SentenceStudio.Services.Starting;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.App;

internal sealed class AppRootComponent : Component, IDisposable
{
    private readonly AppController _controller;
    private readonly StartComponent _start;
    private readonly ProfileComponent _profile;
    private readonly LearningModeComponent _learningMode;
    private readonly AboutComponent _about;
    private readonly LanguagesComponent _languages;
    private readonly QuizSettingsComponent _quiz;
    private readonly AppearanceComponent _appearance;
    private readonly QuizComponent _vocabQuiz;
    private readonly SkillsListComponent _skillsList;
    private readonly SkillFormComponent _skillAdd;
    private readonly SkillFormComponent _skillEdit;
    private readonly VocabularyListComponent _vocabularyList;
    private readonly VocabularyWordComponent _wordAdd;
    private readonly VocabularyWordComponent _wordEdit;
    private readonly VocabularyWordComponent _wordQuickAdd;
    private readonly VocabularyDuplicatesComponent _duplicates;
    private readonly MountainComponent _mountain;
    private readonly StudyMountainComponent _studyMountain;
    private readonly MinimalPairsListComponent _pairsList;
    private readonly MinimalPairsCreateComponent _pairCreate;
    private readonly MinimalPairsSessionComponent _pairSession;
    private readonly ResourcesListComponent _resourcesList;
    private readonly ResourceFormComponent _resourceAdd;
    private readonly ResourceFormComponent _resourceEdit;
    private readonly ImportContentComponent _importContent;
    private readonly YouTubeImportComponent _youTubeImport;
    private readonly YouTubeChannelComponent _youTubeChannel;
    private readonly SamComponent _sam;
    private readonly NoticesAloneComponent _noticesAlone;
    private readonly SamSettingsComponent _samSettings;
    private readonly ActivityLogComponent _activityLog;
    private readonly RecentLookupsComponent _recentLookups;
    private bool _libraryPinRestored;
    private string? _libraryReportedVisibility;
    private string? _libraryReportedCompactColumn;
    private bool _libraryFullScreen;
    // The columns SwiftUI showed when the person left full screen (the sidebar button), kept
    // until the open levels change, as the source does not set the columns again until then.
    private (int Levels, string Visibility)? _libraryShownColumns;

    internal AppRootComponent(AppController controller)
    {
        _controller = controller;
        _start = new StartComponent(controller);
        _profile = new ProfileComponent(controller);
        _learningMode = new LearningModeComponent(controller);
        _about = new AboutComponent(controller);
        _languages = new LanguagesComponent(controller);
        _quiz = new QuizSettingsComponent(() => controller.Style, () => controller.Settings, AppController.Text,
            () => controller.QuizSettingsEnabled, controller.SelectLanguageSettingsScope,
            controller.EditQuiz, controller.ResetQuizSetting,
            controller.RetryLanguageSettings, controller.SaveQuiz, controller.DismissSettingsNotice);
        _appearance = new AppearanceComponent(() => controller.Style, () => controller.Settings,
            AppController.Text, controller.SelectTheme, controller.SelectMode,
            controller.SetFontScale);
        _vocabQuiz = new QuizComponent(controller);
        _skillsList = new SkillsListComponent(controller);
        _skillAdd = new SkillFormComponent(controller, creating: true);
        _skillEdit = new SkillFormComponent(controller, creating: false);
        _vocabularyList = new VocabularyListComponent(controller);
        _wordAdd = new VocabularyWordComponent(controller, creating: true);
        _wordEdit = new VocabularyWordComponent(controller, creating: false);
        _wordQuickAdd = new VocabularyWordComponent(controller, creating: true, quickAdd: true);
        _mountain = new MountainComponent(controller);
        _studyMountain = new StudyMountainComponent(controller);
        _duplicates = new VocabularyDuplicatesComponent(controller);
        _pairsList = new MinimalPairsListComponent(controller);
        _pairCreate = new MinimalPairsCreateComponent(controller);
        _pairSession = new MinimalPairsSessionComponent(controller);
        _resourcesList = new ResourcesListComponent(controller);
        _resourceAdd = new ResourceFormComponent(controller, creating: true);
        _resourceEdit = new ResourceFormComponent(controller, creating: false);
        _importContent = new ImportContentComponent(controller);
        _youTubeImport = new YouTubeImportComponent(controller);
        _youTubeChannel = new YouTubeChannelComponent(controller);
        _sam = new SamComponent(controller);
        _noticesAlone = new NoticesAloneComponent(controller);
        _samSettings = new SamSettingsComponent(controller);
        _activityLog = new ActivityLogComponent(controller);
        _recentLookups = new RecentLookupsComponent(controller);
        controller.Changed += OnChanged;
        controller.MountainChanged += OnMountainChanged;
        controller.StudyMountainChanged += _studyMountain.Update;
        controller.LeftForeground += _mountain.StandStill;
    }

    // Source ApplicationScene: the theme's tint, text, page colours and mode around the whole app.
    // A system text size change re-renders this component through the environment read; the
    // controller takes the size before the style is built, then OnChanged restyles each child.
    protected override Element Body()
    {
        _controller.ChangeDynamicType(DynamicTypeName(EnvironmentValue(EnvironmentValues.DynamicTypeSize)));
        _controller.ChangeScheme(EnvironmentValue(EnvironmentValues.ColorScheme));
        return _controller.Style.Root(Content(), _controller.ChangeViewportSize)
            .OnHingeChange(_controller.ChangeHinge);
    }

    private static string DynamicTypeName(DynamicTypeSize size) => size switch
    {
        DynamicTypeSize.XSmall => "xSmall",
        DynamicTypeSize.Small => "small",
        DynamicTypeSize.Medium => "medium",
        DynamicTypeSize.XLarge => "xLarge",
        DynamicTypeSize.XxLarge => "xxLarge",
        DynamicTypeSize.XxxLarge => "xxxLarge",
        DynamicTypeSize.Accessibility1 => "accessibility1",
        DynamicTypeSize.Accessibility2 => "accessibility2",
        DynamicTypeSize.Accessibility3 => "accessibility3",
        DynamicTypeSize.Accessibility4 => "accessibility4",
        DynamicTypeSize.Accessibility5 => "accessibility5",
        _ => "large",
    };

    private VStack Content() => new("native.app.root")
    {
        Children = _controller.IsLaunching
            ? [LaunchSurface()]
            : _controller.HasAuthenticatedShell ? [Shell()]
            : [new ComponentHost("native.start.host", _start)]
    };

    // Source ApplicationScene.LaunchSurface: the Info.plist launch look (LaunchBackground and
    // LaunchLogo) while a remembered session is restored, so the system launch screen hands over
    // without a flash. The fill reaches every edge; the logo is centred in the safe area.
    private static Surface LaunchSurface() => new("native.launch")
    {
        Alignment = "center",
        FlexibleWidth = true,
        FlexibleHeight = true,
        FrameAlignment = "center",
        FillLight = LaunchBackgroundHex,
        FillDark = LaunchBackgroundHex,
        Children = [new ByteImage("native.launch.logo")
        {
            Data = LaunchLogo.Value,
            Width = LaunchLogoSize,
            Height = LaunchLogoSize,
            PlaceholderSymbol = string.Empty,
            AccessibilityHidden = true,
        }],
    };

    /// <summary>The LaunchBackground color asset that Info.plist's UILaunchScreen names.</summary>
    internal const string LaunchBackgroundHex = "#1F0B04";

    // LaunchLogo.png is 400 x 400 at 1x, so the launch screen draws it 400 points square.
    private const double LaunchLogoSize = 400;

    // The asset catalog is compiled, so the csproj also bundles the @3x file for the Next image.
    private static readonly Lazy<byte[]> LaunchLogo = new(() =>
    {
        var path = Path.Combine(AppContext.BaseDirectory, "AppLaunchLogo.png");
        return File.Exists(path) ? File.ReadAllBytes(path) : [];
    });

    /// <summary>
    /// A split view in a tab. On a wide iPad window the bar is over the tabs, and a split view keeps no room for it
    /// once another tab hid the bar (an activity on Study) and showed it again; one in a navigation stack does. Plain
    /// SwiftUI has it too: TabSplitProbe in the package's SwiftUIPlainProbe.
    /// </summary>
    private Element UnderTabBar(string tab, Element split) => NativeDeviceIdiom.IsPhone || !_controller.IsRegularWidth ? split
        : new NavigationStack($"native.tab.{tab}.room")
        {
            Children = [split.ToolbarVisibility(Visibility.Hidden, ToolbarPlacement.NavigationBar).Background(AppColors.Page.ToColor())],
        };

    // Source ApplicationScene.InstallTabs: Study, Library and Settings in a tab bar, each with its
    // own navigation path, and Sam's slot (search role, trailing on iOS 26). A tap on Sam's slot
    // opens his panel over the current tab, which stays selected. The slot's alert gives the
    // answer when Sam does not open, and the busy overlay covers the app while the slot check is
    // slow or a starter is created. The keys stay the same on every render.
    private Element Shell()
    {
        var text = AppController.Text;
        _controller.ReconcileNotices();
        var state = _controller.SamState;
        var tabs = new Tabs("native.shell")
        {
            Selection = _controller.SelectedTab,
            Style = "tabBarOnly",
            // Source ApplicationScene.cs:319-322: the tab bar shrinks on scroll down on iPhone only.
            MinimizeBehavior = NativeDeviceIdiom.IsPhone ? "onScrollDown" : SwiftUIDefaults.TabsMinimizeBehavior,
            Changed = SelectTab,
            Children =
            [
                new Tab(AppController.StudyTab)
                {
                    Title = text("Nav_Study"), Image = "TabStudy", Children = [StudyStack()]
                },
                new Tab(AppController.LibraryTab)
                {
                    Title = text("Nav_Library"), Image = "TabLibrary", Children = [UnderTabBar("library", LibrarySplit())]
                },
                new Tab(AppController.SettingsTab)
                {
                    Title = text("Settings_Title"), Image = "TabSettings", Children = [UnderTabBar("settings", SettingsSplit())]
                },
                // Source ApplicationScene.Sam: the unread notices on Sam's slot (0 hides it).
                new Tab(AppController.SamTab)
                {
                    Title = _controller.SamPersona,
                    BadgeCount = _controller.NoticeUnread,
                    Image = "TabSam",
                    Role = "search",
                    Hidden = !_controller.IsSamSlotShown,
                    Children = [new VStack("native.tab.sam.content")],
                },
            ],
        };
        // Source UpdateNoticeToast: the toast for a notice that just began, over the tab shell.
        // A tap on the message reports "tapped" and opens the notifications, as source
        // OpenNoticesFromToast does. It has no top offset: source puts it 8 below the top on a
        // phone and 72 on iPad (under the floating tab bar).
        // What Quick add's Add Word saved is over the tab shell too: on iPad a page's top can be under the tab bar.
        var saved = _controller.Style.MessageToast("native.library.toast", _controller.NewWordToast,
            _controller.CloseNewWordToast, tabs);
        var noticeToast = _controller.Style.MessageToast("native.notices.toast", _controller.NoticeToast,
            _controller.DismissNoticeToast, saved, reason =>
            {
                if (reason == "tapped")
                    _controller.OpenNoticesFromToast();
            });
        var sheet = new Sheet("native.sam.sheet")
        {
            // Source UpdateNoticesAlone: when Sam cannot be reached, his panel holds the
            // notifications alone.
            Destination = _controller.IsSamPresented ? new ComponentHost("native.sam.host", _sam)
                : _controller.IsNoticesAlonePresented ? new ComponentHost("native.notices.alone.host", _noticesAlone)
                : null,
            // Source SamDetent: a compact panel is a part-height sheet; expanded is full height.
            Detents = state.Size == NativeSamPanelSize.Compact ? "fraction:0.6" : "large",
            Dismissed = reason =>
            {
                if (DismissReason.ByApp(reason))
                    return;
                if (_controller.SamState.IsOpen)
                    _controller.CloseSam();
                else if (_controller.IsNoticesAlonePresented)
                    _controller.CloseNotices();
            },
            Children = [noticeToast],
        };
        // Source ApplicationScene: the slot's answer when it cannot open Sam (not offered,
        // offline or not reachable). It presents once, with the answer; checking is the overlay.
        var notice = new Alert("native.tab.sam.unavailable")
        {
            Title = _controller.SamSlotNoticeText,
            IsPresented = _controller.IsSamSlotNoticePresented,
            Actions = [new DialogAction { Identifier = "close", Title = text("Common_Close") }],
            Selected = _ => _controller.DismissSamSlotNotice(),
            Dismissed = reason =>
            {
                if (!DismissReason.ByApp(reason))
                    _controller.DismissSamSlotNotice();
            },
            Children = [StudyTimeOffer(sheet)],
        };
        // Source StarterBlockingOverlay: starter creation or the slow slot check. Cancel shows
        // only for Sam's check (starter creation cannot be cancelled).
        return new AppBlockingOverlay("native.starter.blocking-overlay")
        {
            IsPresented = _controller.IsBlockingOverlayPresented,
            Status = _controller.BlockingOverlayTitle,
            CancelTitle = _controller.IsBlockingOverlayCancellable ? text("Common_Cancel") : string.Empty,
            CancelIdentifier = "native.tab.sam.checking.cancel",
            Cancelled = _ => _controller.CancelSamSlotCheck(),
            Children = [notice],
        };
    }

    // The system alert that offers a longer study time after extra practice, over the round's
    // summary or over Study. It is always there, so the pages under it stay the same elements.
    private Alert StudyTimeOffer(Element page)
    {
        var text = AppController.Text;
        string Format(string key, params object[] args) => string.Format(CultureInfo.CurrentCulture, text(key), args);
        var offer = _controller.StudyTimeOffer;
        return new Alert("native.study.time-offer")
        {
            Title = offer is null ? string.Empty : Format("Study_TimeOfferTitle", offer.Card.TitleKey is { } key ? text(key) : offer.Card.Title),
            Message = offer is null ? string.Empty : Format("Study_TimeOfferBody", offer.Minutes, offer.Card.EstimatedMinutes, offer.LongerMinutes),
            IsPresented = offer is not null,
            Actions = offer is null ? [] :
            [
                new DialogAction { Identifier = "keep", Title = Format("Study_TimeOfferKeep", offer.Minutes), Role = "cancel" },
                new DialogAction { Identifier = "longer", Title = Format("Study_TimeOfferAccept", offer.LongerMinutes) },
            ],
            Selected = id =>
            {
                if (id == "longer")
                    _controller.AcceptStudyTime();
                else
                    _controller.KeepStudyTime();
            },
            Dismissed = reason =>
            {
                if (!DismissReason.ByApp(reason))
                    _controller.KeepStudyTime();
            },
            Children = [page],
        };
    }

    private NavigationStack StudyStack()
    {
        var text = AppController.Text;
        var title = text(NativeStudyStart.PageTitleKey(_controller.Dashboard));
        Element? page = _controller.IsActivityOpen
            ? _controller.IsActivityPopPending ? null : WithSamEntry("native.activity.sam", ActivityPage())
            : _controller.IsQuizOpen ? WithSamEntry("native.quiz.sam", (_controller is { Quiz.Phase: NativePhase.Empty, QuizLaunch: { } quiz } ? Material(quiz, NativeStudyBoard.QuizRoute, text("Activity_VocabQuiz")) : null)
                ?? new ComponentHost("native.quiz.host", _vocabQuiz))
            : null;
        Element? child = page is not null && !_controller.HasActivityOpenFailed
            && _controller.Activity is IActivityWithChildPage parent
                && parent.ChildPage(_controller.ActivityHostId + ".child") is { } childPage
                    ? WithSamEntry("native.activity.child.sam", childPage) : null;
        // Choose My Own's Minimal Pairs: the shared pair list, its create page or session over it.
        var pairsOpen = page is null && _controller.IsStudyPairsOpen;
        var pairsChild = pairsOpen && _controller.HasPairsChild;
        if (pairsOpen)
        {
            // Source: Study's Minimal Pairs is an activity page, so it and its child carry Sam's
            // entry (ApplicationScene.Activities.cs:91,217).
            page = WithSamEntry("native.study.minimalpairs.sam",
                PairsList("native.study.minimalpairs.host"));
            if (pairsChild)
                child = WithSamEntry("native.study.minimalpairs.child.sam",
                    _controller.PairsState.Page == NativeMinimalPairsPage.Create
                        ? new ComponentHost("native.study.minimalpairs.create.host", _pairCreate)
                        : new ComponentHost("native.study.minimalpairs.session.host", _pairSession));
        }
        var logOpen = page is null && _controller.ActivityLog is not null;
        if (logOpen)
            page = new ComponentHost("native.activity-log.host", _activityLog);
        var shown = page is null ? 0 : child is null ? 1 : 2;
        return new NavigationStack("native.study.stack")
        {
            Children = [ResourceSheet(ChooseOwnSheet(_controller.Style.MessageToast("native.dashboard.toast",
                _controller.DashboardPlanToast, _controller.CloseDashboardPlanToast,
                StudyToolbar(DashboardSections.Page(_controller, title, _studyMountain)))))],
            Path = page is null ? [] : child is null ? [page] : [page, child],
            // A refused pop (a save failure keeps the quiz open) keeps the page in the path,
            // and the next render shows it again.
            PathChanged = count =>
            {
                if (pairsOpen)
                {
                    if (count == 0)
                        _controller.CloseMinimalPairs();
                    else if (count < shown && pairsChild)
                        _controller.ClosePairsChild();
                    return;
                }
                if (logOpen)
                {
                    if (count == 0)
                        _controller.CloseActivityLog();
                    return;
                }
                if (count == 1 && _controller.Activity is IActivityWithChildPage owner)
                    owner.OnChildPopped();
                if (count > 0)
                    return;
                if (_controller.IsActivityOpen)
                    _controller.LeaveActivity();
                else if (_controller.IsQuizOpen)
                    _controller.LeaveQuiz();
            },
        };
    }

    // Source ApplicationScene.WithSamToolbar: the activity, its child page, the quiz, and the
    // resource, skill, word, imported-word and YouTube-channel pages carry
    // Sam's entry in the navigation bar ("Ask {coach}"), disabled while his panel is open. The
    // wrapper stays on every render so the page is not remounted when Sam's availability loads.
    // Source WithBadge(unread) (ApplicationScene.Sam.cs:115). The source hosts the entry in a top
    // overlay, so it follows the page's own items; ItemsFollowContent gives the same order.
    private Toolbar WithSamEntry(string id, Element page)
    {
        var children = new List<Element> { page };
        if (_controller.IsSamAvailable)
            children.Add(new ToolbarItem("native.sam.toolbar.item")
            {
                Placement = "primaryAction",
                Children =
                [
                    new ActionButton("native.sam.toolbar")
                    {
                        Title = _controller.SamEntryLabel,
                        Symbol = "bubble.left.and.bubble.right.fill",
                        IsEnabled = !_controller.SamState.IsOpen,
                        BadgeCount = _controller.NoticeUnread,
                        Action = _controller.OpenSamFromEntry,
                    },
                ],
            });
        return new Toolbar(id) { ItemsFollowContent = true, Children = [.. children] };
    }

    // Source ApplicationScene _selectorSheet: the Choose My Own resource or skill selector
    // in its own navigation stack, over the Study page.
    private Sheet ChooseOwnSheet(Element dashboard) => new("native.dashboard.chooseown.sheet")
    {
        Destination = _controller.ChooseOwnSelector is null ? null
            : new NavigationStack("native.dashboard.chooseown.sheet.stack")
            {
                Children = [DashboardChooseOwn.SelectorPage(_controller)],
            },
        Detents = "large",
        Dismissed = reason =>
        {
            if (!DismissReason.ByApp(reason))
                _controller.DismissChooseOwnSelector();
        },
        Children = [dashboard],
    };

    // What to read or watch, when nothing that was chosen works for it.
    private Sheet ResourceSheet(Element dashboard) => new("native.study.resource.sheet")
    {
        Destination = _controller.ResourcePicker is not { } picker ? null
            : new NavigationStack("native.study.resource.sheet.stack")
            {
                Children = [StudyBoardComponent.ResourcePickerPage(_controller, picker)],
            },
        Detents = "large",
        Dismissed = reason =>
        {
            if (!DismissReason.ByApp(reason))
                _controller.DismissResourcePicker();
        },
        Children = [dashboard],
    };

    // Source DashboardView.WithToolbar: History always; Regenerate (Today's Plan, ready) for a
    // returning learner. Every item is disabled while the shell is busy. A forced sync is
    // Settings' Sync now (the Captain removed Refresh from Study).
    private Toolbar StudyToolbar(Element page)
    {
        var text = AppController.Text;
        var busy = _controller.IsBusy;
        var items = new List<Element>
        {
            page,
            StudyToolbarItem("native.study.history", text("Nav_History"), "calendar", !busy,
                _controller.OpenActivityLog),
        };
        if (!_controller.Dashboard.IsNewUser && _controller.CanRegeneratePlan)
            items.Add(StudyToolbarItem("native.dashboard.regenerate", text(NativeText.Regenerate),
                "wand.and.stars", !busy, _controller.RegeneratePlan));
        return new Toolbar("native.study.toolbar") { Children = [.. items] };
    }

    private static ToolbarItem StudyToolbarItem(string id, string title, string symbol, bool enabled,
        Action action) => new(id + ".item")
    {
        Placement = "primaryAction",
        Children =
        [
            new ActionButton(id)
            {
                Title = title,
                Symbol = symbol,
                TintLight = AppColors.PrimaryText.Light,
                TintDark = AppColors.PrimaryText.Dark,
                IsEnabled = enabled,
                Action = action,
            },
        ],
    };

    // Source ApplicationScene.Library BuildLibrarySplit and SceneNavigation.LibrarySplitNavigation:
    // a three-column split view. The sidebar lists the places with their counts, then the Quick
    // Add tiles. The open place is in the content column, its next page is the detail column's
    // root, and deeper pages are pushed on the detail column's stack. A page that does not start
    // at a place (Import Content, YouTube Import) starts in the detail column. In a compact width
    // (a phone) SwiftUI collapses the columns to one stack with the deepest open page on top.
    // The keys stay the same on every render.
    private double _sidebarWidth;
    private string _listBesidePage = SplitLayout.All;
    private (bool Wide, bool OnItsSide, LibraryPlace? Place, int Pages)? _listFor;
    private bool _isListAway;
    private CoreGraphics.CGRect _libraryWindow, _libraryRoom;

    private Sheet LibrarySplit()
    {
        var text = AppController.Text;
        var skills = _controller.Skills;
        var vocabulary = _controller.Vocabulary;
        var path = new List<Element>();
        var vocabularyFormOpen = false;
        var duplicatesShown = false;
        var lookupsOpen = false;
        var pairsOpen = _controller.IsLibraryPairsOpen;
        var pairsChild = pairsOpen && _controller.HasPairsChild;
        var resources = _controller.Resources;
        var resourceFormOpen = false;
        var importOpen = _controller.ImportContent is not null;
        var youTubeOpen = _controller.YouTubeImport is not null;
        var channelOpen = false;
        LibraryPlace? place = null;
        // The mountain is a page on a phone, under what it opens. On a wide window it is what the Library shows
        // when nothing is open, in place of the two empty columns.
        var wide = _controller.IsRegularWidth;
        var mountainPage = !wide && _controller.IsMountainOpen;
        var mountainWord = _controller.IsWordFromMountain;
        if (mountainPage)
            path.Add(new ComponentHost("native.mountain.host", _mountain));
        var mountainLevels = path.Count;
        if (importOpen)
        {
            path.Add(new ComponentHost("native.import.content.host", _importContent));
            // Source OpenImportedWord: a created or updated word opens its edit page over the
            // results; its Find Duplicates opens the duplicate page there too.
            if (vocabulary is not null)
            {
                vocabularyFormOpen = vocabulary.IsFormOpen;
                duplicatesShown = vocabulary.DuplicatePanel is not null
                    && (!vocabularyFormOpen || vocabulary.WordFromDuplicates);
                if (duplicatesShown)
                    path.Add(new ComponentHost("native.vocabulary.duplicates.host", _duplicates));
                if (vocabularyFormOpen)
                    path.Add(WithSamEntry("native.import.word.sam",
                        new ComponentHost("native.vocabulary.edit.host", _wordEdit)));
            }
        }
        else if (youTubeOpen)
        {
            path.Add(new ComponentHost("native.import.youtube.host", _youTubeImport));
            channelOpen = _controller.YouTubeChannel is not null;
            if (channelOpen)
                path.Add(WithSamEntry("native.import.youtube.channel.sam",
                    new ComponentHost("native.import.youtube.channel.host", _youTubeChannel)));
        }
        else if (resources is not null)
        {
            place = LibraryPlace.Resources;
            path.Add(new ComponentHost("native.resources.host", _resourcesList));
            resourceFormOpen = resources.IsFormOpen;
            if (resourceFormOpen)
                path.Add(WithSamEntry("native.resources.form.sam", resources.IsCreating
                    ? new ComponentHost("native.resources.add.host", _resourceAdd)
                    : new ComponentHost("native.resources.edit.host", _resourceEdit)));
        }
        else if (pairsOpen)
        {
            place = LibraryPlace.Pairs;
            path.Add(PairsList("native.minimalpairs.host"));
            // Source ApplicationScene.Library.cs:433: the pairs child page carries Sam's entry.
            if (pairsChild)
                path.Add(WithSamEntry("native.minimalpairs.child.sam",
                    _controller.PairsState.Page == NativeMinimalPairsPage.Create
                        ? new ComponentHost("native.minimalpairs.create.host", _pairCreate)
                        : new ComponentHost("native.minimalpairs.session.host", _pairSession)));
        }
        else if (mountainWord && vocabulary is not null)
        {
            // The word alone: the list it is read from does not show.
            vocabularyFormOpen = vocabulary.IsFormOpen;
            duplicatesShown = vocabulary.DuplicatePanel is not null && (!vocabularyFormOpen || vocabulary.WordFromDuplicates);
            if (duplicatesShown)
                path.Add(new ComponentHost("native.vocabulary.duplicates.host", _duplicates));
            if (vocabularyFormOpen)
                path.Add(WithSamEntry("native.mountain.word.sam", new ComponentHost("native.vocabulary.edit.host", _wordEdit)));
        }
        else if (vocabulary is not null)
        {
            place = LibraryPlace.Vocabulary;
            path.Add(new ComponentHost("native.vocabulary.host", _vocabularyList));
            lookupsOpen = _controller.RecentLookups is not null;
            if (lookupsOpen)
                path.Add(new ComponentHost("native.lookups.host", _recentLookups));
            vocabularyFormOpen = vocabulary.IsFormOpen;
            // A copy opened from Clean Up Duplicates returns to it; a word from the list closes it.
            duplicatesShown = vocabulary.DuplicatePanel is not null
                && (!vocabularyFormOpen || vocabulary.WordFromDuplicates);
            if (duplicatesShown)
                path.Add(new ComponentHost("native.vocabulary.duplicates.host", _duplicates));
            if (vocabularyFormOpen)
                path.Add(WithSamEntry("native.vocabulary.form.sam", vocabulary.IsCreatingWord
                    ? new ComponentHost("native.vocabulary.add.host", _wordAdd)
                    : new ComponentHost("native.vocabulary.edit.host", _wordEdit)));
        }
        else if (skills is not null)
        {
            place = LibraryPlace.Skills;
            path.Add(new ComponentHost("native.skills.host", _skillsList));
            if (skills.IsFormOpen)
                path.Add(WithSamEntry("native.skills.form.sam", skills.FormState.Creating
                    ? new ComponentHost("native.skills.add.host", _skillAdd)
                    : new ComponentHost("native.skills.edit.host", _skillEdit)));
        }
        // Source OpenResourceFromDashboard: the resource Study opened goes above the open page, or
        // starts in the detail column when no page is open (SceneNavigation.Push:108-131).
        var placeLevels = path.Count;
        var studyResourceOpen = resources is null && _controller.IsResourceFormFromStudy;
        if (studyResourceOpen)
            path.Add(WithSamEntry("native.resources.form.sam",
                new ComponentHost("native.resources.edit.host", _resourceEdit)));
        // Quick add's new word goes above whatever is open, or starts in the detail column.
        var levelsUnderNewWord = path.Count;
        var newWordOpen = _controller.NewWord is not null;
        if (newWordOpen)
            path.Add(WithSamEntry("native.library.word.sam",
                new ComponentHost("native.library.word.host", _wordQuickAdd)));
        var shown = path.Count;
        // The opened Duo has room for two columns, the list and what is open, and folds to one. An iPad has three.
        var twoColumns = NativeDeviceIdiom.IsPhone;
        var startsInDetail = twoColumns || importOpen || youTubeOpen || mountainPage || mountainWord || studyResourceOpen && placeLevels == 0
            || newWordOpen && levelsUnderNewWord == 0;
        var detailRoot = SplitLayout.DetailRootIndex(startsInDetail);
        if (shown > 0)
            _libraryPinRestored = false;

        if (twoColumns)
            PlaceList((wide, _controller.Style.IsPhoneOnItsSide, place, shown));

        // Close the open pages above the first `count` levels, as Back from the top would.
        void CloseTo(int count)
        {
            if (newWordOpen && count < shown)
            {
                _controller.CloseNewWord();
                if (count >= levelsUnderNewWord || _controller.NewWord is not null)
                    return;
            }
            if (studyResourceOpen && count < levelsUnderNewWord)
            {
                _controller.CloseResourceForm();
                if (count >= placeLevels)
                    return;
            }
            if (placeLevels > mountainLevels && count < placeLevels)
                CloseOpenPageTo(Math.Max(0, count - mountainLevels));
            // Back from the mountain's own page, unless what was over it would not close.
            if (mountainPage && count == 0 && !HasLibraryPage)
                _controller.CloseMountain();
        }

        void CloseOpenPageTo(int count)
        {
            var shown = placeLevels - mountainLevels;
            if (importOpen)
            {
                if (count < shown && vocabularyFormOpen)
                {
                    _controller.CloseVocabularyWord();
                    if (duplicatesShown && count <= 1)
                        _controller.CloseVocabularyDuplicates();
                }
                else if (count < shown && duplicatesShown)
                    _controller.CloseVocabularyDuplicates();
                if (count == 0)
                    _controller.CloseImportContent();
                return;
            }
            if (youTubeOpen)
            {
                if (count < shown && channelOpen)
                    _controller.CloseYouTubeChannel();
                if (count == 0)
                    _controller.CloseYouTubeImport();
                return;
            }
            if (resources is not null)
            {
                if (count == 0)
                    _controller.CloseResources();
                else if (count < shown && resourceFormOpen)
                    _controller.CloseResourceForm();
                return;
            }
            if (pairsOpen)
            {
                if (count == 0)
                    _controller.CloseMinimalPairs();
                else if (count < shown && pairsChild)
                    _controller.ClosePairsChild();
                return;
            }
            if (mountainWord && vocabulary is not null)
            {
                if (vocabularyFormOpen)
                    _controller.CloseVocabularyWord();
                if (duplicatesShown && count == 0)
                    _controller.CloseVocabularyDuplicates();
                if (count == 0)
                    _controller.CloseVocabulary();
                return;
            }
            if (vocabulary is not null)
            {
                if (lookupsOpen && count <= 1)
                    _controller.CloseRecentLookups();
                if (count == 0)
                    _controller.CloseVocabulary();
                else if (count < shown && vocabularyFormOpen)
                {
                    _controller.CloseVocabularyWord();
                    if (duplicatesShown && count == 1)
                        _controller.CloseVocabularyDuplicates();
                }
                else if (count < shown && duplicatesShown)
                    _controller.CloseVocabularyDuplicates();
                return;
            }
            if (skills is null)
                return;
            if (count == 0)
                _controller.CloseSkills();
            else if (count == 1 && skills is { IsFormOpen: true })
                _controller.CloseSkillForm();
        }

        // A Back that keeps a page open (refused, or SwiftUI reports a column that leaves an open
        // page) must bring the compact column back. The element first holds the column SwiftUI
        // reports; otherwise an unchanged target is not sent and the phone stays on a placeholder.
        void Close(string? reportedColumn, int keep)
        {
            if (keep < shown)
                CloseTo(keep);
            if (reportedColumn is null)
            {
                Render("library-split");
                return;
            }
            _libraryReportedCompactColumn = reportedColumn;
            Render("library-split");
            CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(() =>
            {
                _libraryReportedCompactColumn = null;
                Render("library-split");
            });
        }

        // Source SelectLibrarySection: the sidebar stays in view, so choosing another place first
        // leaves the open one (nothing happens while its Back is refused).
        void Select(LibraryPlace target, Action open)
        {
            // The list's row of the page under Add Word takes the form away; what is in it is asked about first.
            if (!_controller.LeaveNewWord())
                return;
            if (place == target || shown == 0 && target == LibraryPlace.Mountain)
            {
                // Over the page, the list goes back also when its page is there already.
                if (twoColumns && wide)
                    ShowList(SplitLayout.ListBesidePage(_controller.Style.IsPhoneOnItsSide));
                return;
            }
            if (shown > 0)
            {
                CloseTo(0);
                // Closing a form Study opened returns to the Study tab, so the source
                // OpenLibraryPage then refuses (ApplicationController.Library.cs:140).
                if (HasLibraryPage || studyResourceOpen)
                {
                    Render("library-split");
                    return;
                }
            }
            open();
        }

        var mountainBeside = wide && shown == 0;
        Element content = !startsInDetail && shown > 0
            ? path[0]
            : ColumnPlaceholder("native.library.content.placeholder", mountainBeside ? string.Empty : text("Library_ChooseSection"));
        // Source SceneNavigation.RemoveLast: closing the detail column's root ends full screen.
        var detailOpen = !startsInDetail && shown > detailRoot;
        if (!detailOpen)
            _libraryFullScreen = false;
        if (_libraryShownColumns is { } kept && (kept.Levels != shown || _libraryFullScreen))
            _libraryShownColumns = null;
        if (mountainWord && !mountainPage && shown > 0)
            path[0] = WithWayBackToMountain(path[0]);
        Element detail = twoColumns && mountainBeside ? new ComponentHost("native.mountain.host", _mountain)
            : shown > detailRoot
            ? detailOpen ? WithFullScreenButton(path[detailRoot]) : path[detailRoot]
            : ColumnPlaceholder("native.library.detail.placeholder", mountainBeside ? string.Empty : text("Library_ChooseItem"));
        var contentWidth = SplitLayout.ContentColumnWidth(shown);
        Element split = new SplitView("native.library.split")
        {
            Style = twoColumns ? "balanced" : "automatic",
            ColumnVisibility = twoColumns ? _listBesidePage : _libraryReportedVisibility
                ?? _libraryShownColumns?.Visibility
                ?? SplitLayout.Visibility(shown, startsInDetail, _libraryFullScreen),
            PreferredCompactColumn = _libraryReportedCompactColumn
                ?? SplitLayout.CompactColumn(shown, startsInDetail),
            // On the Duo the list can always be put away and brought back by the system's own button.
            SidebarToggleHidden = !twoColumns && shown == 0 && !_isListAway,
            // Very large text takes the list's greatest width.
            SidebarMinWidth = _controller.LibraryRowsStack ? SplitLayout.SidebarMaxWidth : SplitLayout.SidebarMinWidth,
            SidebarIdealWidth = _controller.LibraryRowsStack ? SplitLayout.SidebarMaxWidth : SplitLayout.SidebarIdealWidth,
            SidebarMaxWidth = ListMaxWidth,
            // Source SceneNavigation.ShowColumns:295-297.
            ContentMinWidth = contentWidth.Min,
            ContentIdealWidth = contentWidth.Ideal,
            ContentMaxWidth = contentWidth.Max,
            HorizontalSizeClassChanged = _controller.ChangeHorizontalSizeClass,
            // Source SplitView.swift SplitColumnView (msuInSplitColumn): a page in a column hides
            // the tab bar only in a compact width. A page pushed on the detail stack (the import
            // word, a word opened from Duplicates, Add Channel) does not get the column value and
            // hides it in every width, in the released build and on Next .20 alike (source
            // ApplicationScene.Vocabulary.cs:217-233 pushes that word above Duplicates).
            TabBarHiddenOnlyInCompactWidth = true,
            // Source OnVisibilityChanged: with nothing open the sidebar has no button, so when the
            // system tucks it away it comes straight back (once), after SwiftUI's own update.
            // Leaving the detail-only view (the sidebar button) ends full screen.
            VisibilityChanged = visibility =>
            {
                if (twoColumns)
                {
                    _listBesidePage = visibility;
                    Render("library-split");
                    return;
                }
                if (SplitLayout.EndsFullScreen(_libraryFullScreen, visibility))
                {
                    _libraryFullScreen = false;
                    _libraryShownColumns = (shown, visibility);
                    Render("library-split");
                    return;
                }
                var isAway = shown == 0 && visibility != SplitLayout.All && _libraryPinRestored;
                if (isAway != _isListAway)
                {
                    _isListAway = isAway;
                    Render("library-split");
                }
                if (shown == 0 && visibility != SplitLayout.All && !_libraryPinRestored)
                {
                    _libraryPinRestored = true;
                    // The element must first hold the value SwiftUI reports. Otherwise "all" is
                    // unchanged, the reconciler sends nothing, and the sidebar stays tucked away.
                    _libraryReportedVisibility = visibility;
                    Render("library-split");
                    CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(() =>
                    {
                        _libraryReportedVisibility = null;
                        Render("library-split");
                    });
                }
            },
            CompactColumnChanged = column =>
                Close(column, SplitLayout.LevelsKeptForCompactColumn(column, shown, startsInDetail)),
            Children =
            [
                OnSplitPage(new Form("native.library.list")
                {
                    TitleDisplayMode = "inline",
                    BackgroundLight = AppColors.Page.Light,
                    BackgroundDark = AppColors.Page.Dark,
                    RowBackgroundLight = AppColors.Card.Light,
                    RowBackgroundDark = AppColors.Card.Dark,
                    Title = text("Nav_Library"),
                    SectionSpacing = LayoutMetrics.PageGap,
                    Children = [.. wide ? [] : AppIntroduction.Row(_controller, IntroducedTab.Library, _controller.PageStyle), .. MountainCard(wide), new Section("native.library.rows")
                    {
                        Children =
                        [
                            .. wide ? [NavRow("native.library.row.mountain", MountainSign, text("Mountain_Title"),
                                // The count would cut the name in the narrowest list (Vocabulary's row has the same one); a stacked row has room.
                                () => Select(LibraryPlace.Mountain, _controller.OpenMountain),
                                _controller.LibraryRowsStack ? _controller.LibraryVocabularyCount?.ToString("N0", CultureInfo.CurrentCulture) : null,
                                selected: mountainBeside,
                                symbolSize: 15, symbolColor: mountainBeside ? AppColors.PrimaryText : AppColors.Text)] : Array.Empty<Element>(),
                            LibraryRow("native.library.row.resources", "book.closed", "Library_Resources",
                                _controller.LibraryResourceCount, place == LibraryPlace.Resources,
                                () => Select(LibraryPlace.Resources, _controller.OpenResources)),
                            LibraryRow("native.library.row.vocabulary", "character.book.closed", "Nav_Vocabulary",
                                _controller.LibraryVocabularyCount, place == LibraryPlace.Vocabulary,
                                () => Select(LibraryPlace.Vocabulary, _controller.OpenVocabulary)),
                            LibraryRow("native.library.row.skills", "target", "Nav_Skills",
                                _controller.LibrarySkillCount, place == LibraryPlace.Skills,
                                () => Select(LibraryPlace.Skills, () => _controller.OpenSkills())),
                            LibraryRow("native.library.row.minimal-pairs", "waveform", "Nav_MinimalPairs",
                                _controller.LibraryPairCount, place == LibraryPlace.Pairs,
                                () => Select(LibraryPlace.Pairs, OpenMinimalPairs)),
                        ],
                    }, QuickAdd()],
                }).OnGeometryChange(size =>
                {
                    if (!wide || Math.Abs(size.Width - _sidebarWidth) < 0.5)
                        return;
                    _sidebarWidth = size.Width;
                    Render("library-split");
                }),
                .. twoColumns ? Array.Empty<Element>() : [content],
                new NavigationStack("native.library.detail.stack")
                {
                    Children = [detail],
                    Path = [.. path.Skip(detailRoot + 1)],
                    PathChanged = count =>
                        Close(null, SplitLayout.LevelsForDetailPath((int)count, shown, startsInDetail)),
                },
            ],
        };
        // On an iPad it lies over the two empty columns, beside the list: SwiftUI gives three columns no way to join two of
        // them. Where the system has put the list away it has the whole window.
        var layers = new CustomLayout("native.library.layers")
        {
            Layout = AppOverlayLayout.Instance,
            Children = !twoColumns && mountainBeside && _sidebarWidth > 0
                ? [split, new ComponentHost("native.mountain.host", _mountain).Padding(new EdgeInsets(0, _isListAway ? 0 : _sidebarWidth, 0, 0))]
                : NativeDeviceIdiom.IsPhone ? [Measured("window", frame => _libraryWindow = frame).IgnoresSafeArea(), Measured("room", frame => _libraryRoom = frame), split]
                : [split],
        };
        return new Sheet("native.levels.sheet")
        {
            Destination = LevelWordsPage.For(_controller),
            Detents = "large",
            Dismissed = reason =>
            {
                if (!DismissReason.ByApp(reason))
                    _controller.CloseLevels();
            },
            Children = [layers],
        };
    }

    // A half folded Duo widens the list to its hinge, which a greatest width would keep the system from.
    private static double ListMaxWidth => NativeDeviceIdiom.IsPhone ? 0 : SplitLayout.SidebarMaxWidth;

    private VStack Measured(string name, Action<CoreGraphics.CGRect> measured) =>
        new VStack("native.library." + name).Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity)
            .OnGeometryChange(CoordinateSpace.Global, frame =>
            {
                measured(frame);
                if (_libraryWindow.Width > 0 && _libraryRoom.Width > 0)
                    _controller.ChangeControlsRoom(_libraryWindow, _libraryRoom);
            });

    // The opened Duo on its side has the list beside the page. Upright the system puts it over the page, so it waits behind its
    // button and goes back once something was chosen. Folded, turned or opened again, the phone starts from there: what the
    // system reports of the list while it has one column is not the learner's choice.
    private void PlaceList((bool Wide, bool OnItsSide, LibraryPlace? Place, int Pages) now)
    {
        var before = _listFor;
        _listFor = now;
        if (!now.Wide || before == now)
            return;
        var list = SplitLayout.ListBesidePage(now.OnItsSide);
        if (before is null)
            _listBesidePage = list;
        else if (before.Value.Wide != now.Wide || before.Value.OnItsSide != now.OnItsSide || !now.OnItsSide)
            ShowList(list);
    }

    // After SwiftUI's own update: the element has to hold what SwiftUI reported last, or an unchanged value is not sent.
    private void ShowList(string list) => CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(() =>
    {
        if (_listBesidePage == list)
            return;
        _listBesidePage = list;
        Render("library-split");
    });

    // The page's colour behind the columns: on iPad a strip over them, behind the tab bar, shows the
    // split view's own background, which is the system's black or white.
    private static Element OnSplitPage(Element column) =>
        column.ContainerBackground(AppColors.Page.ToColor(), ContainerBackgroundPlacement.NavigationSplitView);

    private enum LibraryPlace { Mountain, Resources, Vocabulary, Skills, Pairs }

    // Source SceneNavigation.WithFullScreenButton:140-170: the detail column's root page gets a
    // Full Screen button, left out in a compact width, that hides the sidebar and the content
    // column so the item fills the window, and brings them back. It shows the state it would
    // change. The keys stay the same on every render.
    private Toolbar WithFullScreenButton(Element page)
    {
        var text = AppController.Text;
        return new Toolbar("native.library.fullscreen.toolbar")
        {
            Children =
            [
                page,
                new ToolbarItem("native.library.fullscreen.item")
                {
                    Placement = "primaryAction",
                    HiddenInCompactWidth = true,
                    Children =
                    [
                        new ActionButton("native.library.fullscreen")
                        {
                            Title = text(_libraryFullScreen ? "Library_ExitFullScreen" : "Library_FullScreen"),
                            Symbol = _libraryFullScreen
                                ? "arrow.down.right.and.arrow.up.left" : "arrow.up.left.and.arrow.down.right",
                            TintLight = AppColors.PrimaryText.Light,
                            TintDark = AppColors.PrimaryText.Dark,
                            Action = () =>
                            {
                                _libraryFullScreen = !_libraryFullScreen;
                                Render("library-fullscreen");
                            },
                        },
                    ],
                },
            ],
        };
    }

    // Beside the list a word has no Back of its own; this one leads to the mountain it was opened from.
    private Toolbar WithWayBackToMountain(Element page) => new("native.mountain.word.toolbar")
    {
        Children =
        [
            page,
            new ToolbarItem("native.mountain.word.back.item")
            {
                Placement = "cancellationAction",
                Children = [new ActionButton("native.mountain.word.back")
                {
                    Title = AppController.Text("Mountain_Title"),
                    Symbol = "chevron.backward",
                    Action = () =>
                    {
                        _controller.CloseVocabularyWord();
                        _controller.CloseVocabulary();
                    },
                }],
            },
        ],
    };

    // On a phone the mountain is a card over the list, with a small picture of it.
    private Section[] MountainCard(bool wide)
    {
        if (wide || _controller.Mountain is not { } browser)
            return [];
        const string key = "native.library.row.mountain";
        var style = _controller.PageStyle;
        var say = new MountainText(AppController.Text, CultureInfo.CurrentUICulture);
        var counts = browser.Mountain is { } mountain ? $"{say.MetCount(mountain.Met)}, {say.Known(mountain.Known)}" : string.Empty;
        var stack = _controller.LibraryRowsStack;
        return [new Section("native.library.mountain")
        {
            Children = [new ActionButton(key)
            {
                AccessibilityText = browser.Mountain is { } words ? say.Summary(words) : say.Title,
                Action = _controller.OpenMountain,
                Children = [new HStack(key + ".label")
                {
                    Spacing = LayoutMetrics.CardInset,
                    Children =
                    [
                        .. stack ? Array.Empty<Element>() : [_mountain.Miniature(key + ".picture", 92, 80)],
                        new Surface(key + ".lines")
                        {
                            Spacing = 2,
                            FlexibleWidth = true,
                            FrameAlignment = "leading",
                            Children =
                            [
                                style.Text(key + ".title", say.Title, TextRole.Body1Bold),
                                style.Text(key + ".counts", counts, TextRole.Body1, AppTextTone.Secondary),
                            ],
                        },
                        AppStyle.Glyph(key + ".chevron", "chevron.right", AppColors.Secondary, 13),
                    ],
                }],
            }],
        }];
    }

    // Source sidebar selection: true while any Library page is open.
    private bool HasLibraryPage => _controller.ImportContent is not null || _controller.YouTubeImport is not null
        || _controller.ResourceForm is not null || _controller.IsLibraryPairsOpen
        || _controller.Vocabulary is not null || _controller.Skills is not null || _controller.NewWord is not null;

    // Source ApplicationScene.Library ColumnPlaceholder: an empty split view column says what to
    // choose, in centered secondary text on the page background.
    private Surface ColumnPlaceholder(string id, string value) => new(id)
    {
        FlexibleWidth = true,
        FlexibleHeight = true,
        FrameAlignment = "center",
        FillLight = AppColors.Page.Light,
        FillDark = AppColors.Page.Dark,
        Children = [_controller.PageStyle.Text(id + ".text", value, TextRole.Body1, AppTextTone.Secondary)],
    };

    // Quick add: its heading, then outlined icon-and-label tiles on the page itself, a new word first.
    private Section QuickAdd()
    {
        var style = _controller.PageStyle;
        const string key = "native.library.quickadd";
        (string Id, string Symbol, string Key, Action Open)[] items =
        [
            ("word", "character.cursor.ibeam", "Library_AddWord", OpenNewWord),
            ("resource", "doc.badge.plus", "Resources_AddResource", _controller.OpenResourceCreate),
            ("skill", "target", "Skills_AddSkillProfile", () => _controller.OpenSkills(create: true)),
            ("minimal-pair", "waveform.badge.plus", NativeMinimalPairsText.CreatePair, () => OpenMinimalPairs(create: true)),
            ("import-content", "square.and.arrow.down", "Nav_ImportContent", _controller.OpenImportContent),
            ("youtube-import", "play.rectangle", "Import_YouTubeImport", _controller.OpenYouTubeImport),
            .. _controller.OffersLevels ? [("levels", "chart.bar", "Levels_Tile", _controller.OpenLevels)] : Array.Empty<(string, string, string, Action)>(),
        ];
        // The list beside an open place is at least the sidebar's least width, inside its margins.
        var width = (!_controller.IsRegularWidth ? style.ViewportWidth
            : _controller.LibraryRowsStack ? SplitLayout.SidebarMaxWidth : SplitLayout.SidebarMinWidth) - 2 * LayoutMetrics.CardInset;
        var scale = style.TextScale;
        var lines = NativeAdaptiveLayout.QuickAddLabelsWrap(width, scale) ? 2 : 1;
        return new Section(key + ".section")
        {
            RowSeparator = "hidden",
            RowInsetTop = 0,
            RowInsetLeading = 0,
            RowInsetBottom = 0,
            RowInsetTrailing = 0,
            Children = [new Surface(key + ".page")
            {
                Spacing = LayoutMetrics.PageGap,
                FlexibleWidth = true,
                RowBackgroundHidden = true,
                // The list rounds the corners of a section, also of one with no card: kept clear of them.
                PaddingTop = 18,
                PaddingBottom = 26,
                Children =
                [
                    ((Element)style.Text(key + ".title", AppController.Text("Library_QuickAdd"), TextRole.Body1Bold))
                        .AccessibilityAddTraits(AccessibilityTraits.IsHeader),
                    new VGrid(key)
                    {
                        Columns = NativeAdaptiveLayout.QuickAddColumns(width, scale),
                        Spacing = LayoutMetrics.ItemGap,
                        RowSpacing = LayoutMetrics.ItemGap,
                        Children = [.. items.Select(item => QuickAddTile(style, $"{key}.{item.Id}", item.Symbol,
                            AppController.Text(item.Key), item.Open, lines))],
                    },
                ],
            }],
        };
    }

    // Beside an open place the list is a drawer over the page. The new word's form is on that page, so
    // the drawer goes back. The element first holds the value SwiftUI reports; an unchanged one is not sent.
    private void OpenNewWord()
    {
        var overPlace = !NativeDeviceIdiom.IsPhone && _controller.IsRegularWidth && HasLibraryPage;
        _controller.OpenNewWord();
        if (!overPlace || _controller.NewWord is null)
            return;
        _libraryReportedVisibility = SplitLayout.All;
        Render("library-split");
        CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            _libraryReportedVisibility = null;
            Render("library-split");
        });
    }

    private ActionButton QuickAddTile(AppStyle style, string id, string symbol, string title, Action open, int lines) => new(id)
    {
        Style = "plain",
        AccessibilityText = title,
        IsEnabled = !_controller.IsBusy,
        Action = open,
        Children = [((Element)new Surface(id + ".tile")
        {
            Alignment = "center",
            Spacing = 6,
            FlexibleWidth = true,
            FrameAlignment = "center",
            // The icon, and the lines a label may take, so that the tiles of a row are as tall.
            MinHeight = Math.Ceiling(58 + 22 * lines * Math.Max(1, style.TextScale)),
            PaddingTop = 10,
            PaddingBottom = 10,
            PaddingLeading = 8,
            PaddingTrailing = 8,
            CornerRadius = 12,
            BorderLight = AppColors.Border.Light,
            BorderDark = AppColors.Border.Dark,
            BorderWidth = 1,
            Children =
            [
                ((Element)AppStyle.Glyph(id + ".icon", symbol, AppColors.Text, size: 22)).Frame(minHeight: 28),
                ((Element)style.Text(id + ".title", title, TextRole.Body1)).MultilineTextAlignment(TextAlignment.Center),
            ],
        }).ContentShape(Shape.Rectangle)],
    };

    private void OpenMinimalPairs() => OpenMinimalPairs(create: false);

    private void OpenMinimalPairs(bool create)
    {
        _pairsList.Reset();
        _controller.OpenMinimalPairs(create);
    }

    private Element LibraryRow(string id, string symbol, string titleKey, int? count, bool selected,
        Action open) =>
        NavRow(id, symbol, AppController.Text(titleKey), open,
            count?.ToString("N0", CultureInfo.CurrentCulture), selected: selected,
            // Source ApplicationScene.Library.cs:221-223: a fixed 20-point symbol.
            symbolSize: 20, symbolColor: selected ? AppColors.PrimaryText : AppColors.Text);

    // Source SourceUiStyle.NavigationRowLabel: a primary-tinted leading glyph, body title, optional
    // secondary count and a secondary chevron. Source LibrarySidebarRow: the open place's row has
    // a bold primary title and a checkmark in place of the chevron, and is selected. Source
    // ApplicationScene.Library.cs:238-240 and SettingsView.cs:150-161: 12-point gaps and a
    // flexible title, so a narrow sidebar truncates the title ("Vocabu…").
    private const string MountainSign = "mountain";

    // The Study tab's mountain (TabStudy.svg), as a line: a symbol of the system's has another shape.
    private static Element Mountain(string id, ColorPair color)
    {
        float[] points = [1.6f, 20.2f, 0, 10, 4.2f, 0, 15, 12.4f, 0, 17.6f, 8.3f, 0, 22.4f, 20.2f, 0, 1.6f, 20.2f, 0, 10, 4.2f, 0];
        return new Canvas(id)
        {
            Circles = System.Runtime.InteropServices.MemoryMarshal.AsBytes<float>(points).ToArray(),
            Layers = $"{points.Length / 3}|{color.Light}|{color.Dark}|1|1.9|line",
        }.Frame(width: 24, height: 24).WithAccessibilityHidden(true);
    }

    private ActionButton NavRow(string id, string symbol, string title, Action open, string? count = null,
        bool enabled = true, bool selected = false, double symbolSize = 0, ColorPair? symbolColor = null)
    {
        var style = _controller.Style;
        // In very large text the count goes under the title, which has the whole row: no word is cut.
        var stack = count is not null && _controller.LibraryRowsStack;
        var children = new List<Element>
        {
            new Surface(id + ".titlebox")
            {
                Alignment = "leading",
                FlexibleWidth = true,
                FrameAlignment = "leading",
                LayoutPriority = 1,
                Children = [style.Text(id + ".title", title, TextRole.Body1,
                    selected ? AppTextTone.Primary : AppTextTone.Body, strong: selected, lineLimit: stack ? 0 : 1),
                    .. stack ? [style.Text(id + ".count", count!, TextRole.Body1, AppTextTone.Secondary)] : Array.Empty<Element>()],
            },
        };
        if (!stack && !string.IsNullOrEmpty(count))
            // Source: in a narrow sidebar the title truncates ("Vocabu...") and the count stays whole.
            children.Add(new Surface(id + ".countbox")
            {
                LayoutPriority = 2,
                Children = [style.Text(id + ".count", count, TextRole.Body1, AppTextTone.Secondary,
                    lineLimit: 1)],
            });
        if (!stack)
        {
            children.Insert(0, symbol == MountainSign ? Mountain(id + ".icon", symbolColor ?? AppColors.PrimaryText)
                : AppStyle.Glyph(id + ".icon", symbol, symbolColor, symbolSize));
            children.Add(selected
                ? AppStyle.Glyph(id + ".chevron", "checkmark", AppColors.PrimaryText, 15)
                : AppStyle.Glyph(id + ".chevron", "chevron.right", AppColors.Secondary, 13));
        }
        return new ActionButton(id)
        {
            IsEnabled = enabled,
            AccessibilitySelected = selected,
            // Without it, VoiceOver reads the glyph names ("Closed Book, Forward") and drops the title.
            AccessibilityText = string.IsNullOrEmpty(count) ? title : $"{title}, {count}",
            Action = open,
            Children = [new Surface(id + ".label")
            {
                Axis = "horizontal",
                Spacing = 12,
                Alignment = "center",
                Children = [.. children],
            }],
        };
    }

    // Source SettingsView.Sidebar: the Learning Coach row between Learning mode and About.
    private Section[] CoachSection() => _controller.IsSamSlotShown
        ? [new Section("native.settings.coach.section")
        {
            Children = [NavRow("native.settings.row.coach", "bubble.left.and.bubble.right",
                AppController.Text("Coach_SettingsSection"), _controller.OpenSamSettings,
                symbolSize: 20, selected: SettingsSelected(NativeSettingsPage.Coach))],
        }]
        : [];

    // Source ApplicationScene.Settings BuildSettingsSplit: a two-column split view, the list
    // beside the open page, the list always in view (no sidebar toggle). In a compact width (a
    // phone) SwiftUI collapses it to one stack: the list, and the open page pushed over it.
    private SplitView SettingsSplit()
    {
        var text = AppController.Text;
        Element detail = _controller.SettingsPage switch
        {
            NativeSettingsPage.Profile => new ComponentHost("native.settings.profile.host", _profile),
            NativeSettingsPage.Appearance => new ComponentHost("native.settings.appearance.host", _appearance),
            NativeSettingsPage.Languages => new ComponentHost("native.settings.languages.host", _languages),
            NativeSettingsPage.VoiceQuiz => new ComponentHost("native.settings.host", _quiz),
            NativeSettingsPage.LearningMode => new ComponentHost("native.settings.learning-mode.host", _learningMode),
            NativeSettingsPage.Coach => new ComponentHost("native.settings.coach.host", _samSettings),
            NativeSettingsPage.About => new ComponentHost("native.settings.about.host", _about),
            // Source SettingsDetailPlaceholder: the empty column on the page background.
            _ => new Surface("native.settings.detail.placeholder")
            {
                FlexibleWidth = true,
                FlexibleHeight = true,
                FillLight = AppColors.Page.Light,
                FillDark = AppColors.Page.Dark,
            },
        };
        return new SplitView("native.settings.split")
        {
            Style = "balanced",
            SidebarToggleHidden = true,
            ColumnVisibility = SplitLayout.All,
            PreferredCompactColumn = _controller.SettingsPage is null ? SplitLayout.Sidebar : SplitLayout.Detail,
            SidebarMinWidth = SplitLayout.SidebarMinWidth,
            SidebarIdealWidth = SplitLayout.SidebarIdealWidth,
            SidebarMaxWidth = ListMaxWidth,
            HorizontalSizeClassChanged = _controller.ChangeHorizontalSizeClass,
            // Source SplitView.swift SplitColumnView: every split column keeps the tab bar in a
            // regular width.
            TabBarHiddenOnlyInCompactWidth = true,
            // Source OnSettingsCompactColumnChanged: back to the list closes the page.
            CompactColumnChanged = column =>
            {
                if (column == SplitLayout.Sidebar && _controller.SettingsPage is not null)
                    _controller.CloseSettingsPage();
                Render("settings-split");
            },
            Children =
            [
                // Source SettingsView.cs:58-59: the sidebar form inside the native.settings.sidebar page.
                OnSplitPage(AppFormPage.Screen(new Form("native.settings.sidebar.form")
                {
                    TitleDisplayMode = "inline",
                    BackgroundLight = AppColors.Page.Light,
                    BackgroundDark = AppColors.Page.Dark,
                    RowBackgroundLight = AppColors.Card.Light,
                    RowBackgroundDark = AppColors.Card.Dark,
                    Title = text("Settings_Title"),
                    Children =
                    [
                        .. AppIntroduction.Row(_controller, IntroducedTab.Settings, _controller.PageStyle),
                        new Section("native.settings.profile.section")
                        {
                            Children = [ProfileRow()],
                        },
                        new Section("native.shell.settings")
                        {
                            Children =
                            [
                                NavRow("native.settings.row.appearance", "paintbrush", text("Settings_AppearanceSection"), _controller.OpenAppearance, symbolSize: 20, selected: SettingsSelected(NativeSettingsPage.Appearance)),
                                NavRow("native.settings.row.languages", "globe", text(LanguageSettingsView.PageTitleKey), _controller.OpenLanguages, symbolSize: 20, selected: SettingsSelected(NativeSettingsPage.Languages)),
                                // The row keeps the ID it had as Voice and Quiz: automation opens the page by it.
                                NavRow("native.settings.row.voice-quiz", "checklist", text(QuizSettingsView.PageTitleKey), _controller.OpenQuizSettings, symbolSize: 20, selected: SettingsSelected(NativeSettingsPage.VoiceQuiz)),
                                NavRow("native.settings.row.learning-mode", "slider.horizontal.3", text("LearningMode_Title"), _controller.OpenLearningMode, symbolSize: 20, selected: SettingsSelected(NativeSettingsPage.LearningMode)),
                            ],
                        },
                        .. CoachSection(),
                        new Section("native.settings.sync.section")
                        {
                            Children = [SyncNowRow()],
                        },
                        new Section("native.settings.about.section")
                        {
                            Children = [NavRow("native.settings.row.about", "info.circle", text("Settings_AboutSection"), _controller.OpenAbout, symbolSize: 20, selected: SettingsSelected(NativeSettingsPage.About))],
                        },
                    ],
                }, "native.settings.sidebar")),
                detail,
            ],
        };
    }

    // Source SettingsDetailPlaceholder.OnAppear: with the page column beside the list (a regular
    // size class), Settings opens on Profile. Waits for Next runtime: an appear event (SwiftUI
    // onAppear); the tab change is the moment the empty column comes into view.
    private void SelectTab(string tab)
    {
        _controller.SelectTab(tab);
        _controller.KeepLibraryListSeen();
        if (_controller.SelectedTab == AppController.SettingsTab && _controller.SettingsPage is null
            && _controller.IsRegularWidth)
            _controller.OpenProfile();
    }

    // Sync now: an action, not a page, so no chevron. The line under it says it is syncing, why the
    // last try failed, or when the server last confirmed this device's data.
    private ActionButton SyncNowRow()
    {
        const string id = "native.settings.sync-now";
        var style = _controller.Style;
        var title = AppController.Text(NativeSyncNowText.SyncNow);
        var busy = _controller.IsSettingsSyncBusy;
        var caption = _controller.SettingsSyncCaption;
        var lines = new List<Element> { style.Text(id + ".title", title, TextRole.Body1, lineLimit: 1) };
        if (caption is not null)
            lines.Add(style.Text(id + ".caption", caption, TextRole.Body2, AppTextTone.Secondary));
        var children = new List<Element>
        {
            AppStyle.Glyph(id + ".icon", "arrow.triangle.2.circlepath", size: 20),
            new Surface(id + ".textbox")
            {
                Alignment = "leading",
                FlexibleWidth = true,
                FrameAlignment = "leading",
                LayoutPriority = 1,
                Spacing = 2,
                Children = [.. lines],
            },
        };
        if (busy)
            children.Add(new Progress(id + ".progress") { Title = string.Empty });
        // Never disabled: a tap while it runs is ignored by the controller, and the row says
        // "Syncing". On the simulator a row disabled and then enabled again kept reporting
        // disabled to accessibility.
        return new ActionButton(id)
        {
            AccessibilityText = caption is null ? title : $"{title}, {caption}",
            Action = _controller.SyncNowFromSettings,
            Children = [new Surface(id + ".label")
            {
                Axis = "horizontal",
                Spacing = 12,
                Alignment = "center",
                Children = [.. children],
            }],
        };
    }

    // Source SettingsView.Sidebar: the open page's row is marked.
    private bool SettingsSelected(NativeSettingsPage page) => _controller.SettingsPage == page;

    // Source SettingsView ProfileRow: the learner's name and language pair, opening Profile.
    private Button ProfileRow()
    {
        var text = AppController.Text;
        const string id = "native.settings.profile";
        var summary = _controller.ProfileSummary;
        var name = string.IsNullOrWhiteSpace(summary?.Name) ? text("Nav_Profile") : summary.Value.Name;
        var pair = summary is { } value
            ? NativeProfileSummaryText.LanguagePair(value.Native, value.Target, text) : null;
        var style = _controller.Style;
        // Source SettingsView.ProfileRow: the open Profile's row has a bold primary name and a checkmark.
        var selected = SettingsSelected(NativeSettingsPage.Profile);
        var lines = new List<Element> { style.Text(id + ".name", name, TextRole.Title3,
            selected ? AppTextTone.Primary : AppTextTone.Body, heading: true, strong: selected) };
        if (pair is not null)
            lines.Add(style.Text(id + ".languages", pair, TextRole.Body2, AppTextTone.Secondary));
        return new Button(id)
        {
            AccessibilitySelected = selected,
            AccessibilityText = ProfileRowName(name, pair, text("Nav_Profile")),
            Action = _controller.OpenProfile,
            // Source SettingsView.cs:203,211,218: labels Spacing 2, row Spacing 12, person.crop.circle.fill.
            Children = [new HStack(id + ".label")
            {
                Spacing = 12,
                Children =
                [
                    AppStyle.Glyph(id + ".icon", "person.crop.circle.fill", AppColors.PrimaryText, 40),
                    new Surface(id + ".textbox")
                    {
                        Alignment = "leading",
                        LayoutPriority = 1,
                        Spacing = 2,
                        Children = [.. lines],
                    },
                    new Spacer(id + ".spacer"),
                    selected
                        ? AppStyle.Glyph(id + ".chevron", "checkmark", AppColors.PrimaryText, 15)
                        : AppStyle.Glyph(id + ".chevron", "chevron.right", AppColors.Secondary, 13),
                ],
            }],
        };
    }

    // Source SettingsView.cs:205-209: the name, the language pair, then "Profile" unless the name
    // already is "Profile".
    internal static string ProfileRowName(string name, string? pair, string profile)
    {
        var parts = new List<string> { name };
        if (pair is not null)
            parts.Add(pair);
        if (name != profile)
            parts.Add(profile);
        return string.Join(", ", parts);
    }

    private Element PairsList(string id) =>
        (_controller.EmptyPairs is { } empty ? Material(empty, NativeActivityCatalog.MinimalPairs, AppController.Text("Activity_MinimalPairs")) : null)
            ?? new ComponentHost(id, _pairsList);

    // In the place of an empty page, when what it lacks can be brought in there; null when it is empty for another reason.
    private Element? Material(object shown, string route, string title) => _controller.MaterialFor(shown, route) switch
    {
        (true, { } adding) => MaterialPage.For(_controller, title, adding),
        (true, null) => null,
        _ => new Scroll(MaterialPage.Prefix + ".reading") { Title = title, TitleDisplayMode = "inline", TabBarHidden = true, BackgroundLight = AppColors.Page.Light, BackgroundDark = AppColors.Page.Dark, Children = [] },
    };

    // Source ActivityOpenFailureView: the shared error with Go Back when the open threw.
    private Element ActivityPage()
    {
        var activity = _controller.Activity!;
        var text = AppController.Text;
        if (!_controller.HasActivityOpenFailed)
            return (activity.IsEmpty ? Material(activity, _controller.ActivityRoute, text(activity.TitleKey)) : null)
                ?? new ComponentHost(_controller.ActivityHostId, activity.Component);
        return new Form(_controller.ActivityHostId + ".failed")
        {
            TitleDisplayMode = "inline",
            TabBarHidden = true,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            RowBackgroundLight = AppColors.Card.Light,
            RowBackgroundDark = AppColors.Card.Dark,
            Title = text(activity.TitleKey),
            Children = [new Section("native.activity.open-failed")
            {
                Children =
                [
                    new Text("native.activity.open-failed.message") { Value = text(NativeText.UnexpectedError) },
                    new ActionButton("native.activity.open-failed.back")
                    {
                        Title = text("Common_GoBack"),
                        Symbol = "chevron.backward",
                        IsEnabled = !_controller.IsBusy,
                        Action = _controller.ExitActivity,
                    },
                ],
            }],
        };
    }

    private void OnChanged()
    {
        // An event re-renders only the component that owns the node, so state from the
        // controller must render each mounted child component as well.
        if (_controller.IsLaunching) { }
        else if (_controller.HasAuthenticatedShell)
        {
            _controller.ReconcileNotices();
            // Each tab keeps its own page, so both can be mounted at once.
            if (_controller.IsActivityOpen && !_controller.HasActivityOpenFailed)
            {
                _controller.Activity!.Component.Render("activity");
                if (_controller.Activity is IActivityWithChildPage childOwner)
                    childOwner.RenderChildPage("activity");
            }
            else if (_controller.IsQuizOpen)
                _vocabQuiz.Render("quiz");
            switch (_controller.SettingsPage)
            {
                case NativeSettingsPage.Appearance: _appearance.Render("appearance"); break;
                case NativeSettingsPage.Languages: _languages.Render("languages"); break;
                case NativeSettingsPage.VoiceQuiz: _quiz.Render("settings"); break;
                case NativeSettingsPage.Profile: _profile.Render("profile"); break;
                case NativeSettingsPage.LearningMode: _learningMode.Render("learning-mode"); break;
                case NativeSettingsPage.Coach: _samSettings.Render("coach"); break;
                case NativeSettingsPage.About: _about.Render("about"); break;
            }
            if (_controller.IsSamPresented)
                _sam.Render("sam");
            else
                _sam.Dismissed();
            if (_controller.IsNoticesAlonePresented)
                _noticesAlone.Render("notices-alone");
            if (_controller.Skills is { } skills)
            {
                _skillsList.Render("skills");
                if (skills.IsFormOpen)
                    (skills.FormState.Creating ? _skillAdd : _skillEdit).Render("skill-form");
            }
            if (_controller.IsPairsOpen)
            {
                _pairsList.Render("minimal-pairs");
                if (_controller.HasPairsChild)
                    (_controller.PairsState.Page == NativeMinimalPairsPage.Create ? (Component)_pairCreate
                        : _pairSession).Render("minimal-pairs-child");
            }
            if (_controller.ActivityLog is not null)
                _activityLog.Render("activity-log");
            if (_controller.RecentLookups is not null)
                _recentLookups.Render("recent-lookups");
            if (_controller.Vocabulary is { } vocabulary)
            {
                _vocabularyList.Render("vocabulary");
                if (vocabulary.DuplicatePanel is not null
                    && (!vocabulary.IsFormOpen || vocabulary.WordFromDuplicates))
                    _duplicates.Render("vocabulary-duplicates");
                if (vocabulary.IsFormOpen)
                    (vocabulary.IsCreatingWord ? _wordAdd : _wordEdit).Render("vocabulary-word");
            }
            _mountain.Update();
            if (_controller.NewWord is not null)
                _wordQuickAdd.Render("new-word");
            if (_controller.Resources is { } resources)
            {
                _resourcesList.Render("resources");
                if (resources.IsFormOpen)
                    (resources.IsCreating ? _resourceAdd : _resourceEdit).Render("resource-form");
            }
            else if (_controller.IsResourceFormFromStudy)
                _resourceEdit.Render("resource-form");
            if (_controller.ImportContent is not null)
                _importContent.Render("import-content");
            if (_controller.YouTubeImport is not null)
            {
                _youTubeImport.Render("youtube-import");
                if (_controller.YouTubeChannel is not null)
                    _youTubeChannel.Render("youtube-channel");
            }
        }
        else
            _start.Update();
        Render("application");
        if (_controller.HasAuthenticatedShell && !_controller.Dashboard.IsNewUser)
            _studyMountain.Update();
    }

    // A pick or a drag draws the mountain's page alone; only other words, for the card in the list, draw the rest.
    private void OnMountainChanged()
    {
        _mountain.Update();
        if (ReferenceEquals(_mountainInList, _controller.Mountain?.Mountain))
            return;
        _mountainInList = _controller.Mountain?.Mountain;
        Render("library-split");
    }

    private Mountain? _mountainInList;

    public void Dispose()
    {
        _controller.Changed -= OnChanged;
        _controller.MountainChanged -= OnMountainChanged;
        _controller.StudyMountainChanged -= _studyMountain.Update;
        _controller.LeftForeground -= _mountain.StandStill;
        _start.Dispose();
        _studyMountain.Dispose();
        _mountain.Dispose();
    }
}
