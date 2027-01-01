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
        _signInScroll = composer.Remember(() => new ComposeScrollState());
        _onboardingScroll = composer.Remember(() => new ComposeScrollState());
        _dashboardScroll = composer.Remember(() => new ComposeScrollState());
        _planExplanationScroll = composer.Remember(() => new ComposeScrollState());
        _quizScroll = composer.Remember(() => new ComposeScrollState());
        _detailsScroll = composer.Remember(() => new ComposeScrollState());
        RememberSam(composer);
        CollectWindowFold(composer);
        var onboardingKey = Destination == NativeDestination.Onboarding
            ? _onboardingStep + 1 : 0;
        composer.Effect(onboardingKey, async cancellationToken =>
        {
            if (onboardingKey > 0)
                await _onboardingScroll.ScrollToAsync(0, cancellationToken);
        });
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
        FollowThemeSystemBars(composer, AndroidVisualTheme.UsesDarkScheme(dark, themeId));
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
            Modifier.FillMaxSize().SystemBarsPadding().ImePadding()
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
            NativeDestination.Onboarding => RenderOnboarding(palette),
            _ => RenderAuthentication(palette),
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
        if (!string.IsNullOrWhiteSpace(Error.Value)
            && _accountEntry == AccountEntry.SignIn
            && Destination is not (NativeDestination.Dashboard
                or NativeDestination.TodaysPlan or NativeDestination.Onboarding
                or NativeDestination.Resources))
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

    private bool IsReadablePage => IsMoreScreenOpen || IsNewWordShown || Destination switch
    {
        NativeDestination.Dashboard or NativeDestination.TodaysPlan => _tab != ShellTab.Settings,
        NativeDestination.Resources => true,
        NativeDestination.Activity => _tab == ShellTab.Library && _activityRoute == NativeActivityCatalog.MinimalPairs,
        _ => false,
    };

    private ComposableNode RenderSignIn(AndroidVisualPalette palette)
    {
        var state = Auth;
        var keyboard = KeyboardOptionsCompanion.Default;
        var emailKeyboard = keyboard.Copy(
            keyboard.Capitalization, keyboard.AutoCorrectEnabled,
            AndroidX.Compose.KeyboardType.Email,
            AndroidX.Compose.ImeAction.Next, keyboard.PlatformImeOptions,
            keyboard.ShowKeyboardOnFocus, keyboard.HintLocales);
        var passwordKeyboard = keyboard.Copy(
            keyboard.Capitalization, keyboard.AutoCorrectEnabled,
            AndroidX.Compose.KeyboardType.Password,
            AndroidX.Compose.ImeAction.Done, keyboard.PlatformImeOptions,
            keyboard.ShowKeyboardOnFocus, keyboard.HintLocales);

        var signInHeading = Heading(Localize(NativeText.SignIn), palette, 22,
            Modifier.FillMaxWidth());
        signInHeading.Align = TextAlign.Center;
        var fields = new List<ComposableNode> { signInHeading };
        if (_accountDeletedNotice)
            fields.Add(StatusAlert(Localize("Profile_AccountDeleted"), palette, success: true,
                automationId: "native.auth.account.deleted"));
        if (state.Phase is NativePhase.PendingSync or NativePhase.Error or NativePhase.Blocked)
            fields.Add(StatusAlert(Localize(state.ErrorKey ?? NativeText.UnexpectedError),
                palette, error: true, automationId: NativeAccess.AuthError));
        if (state.Phase == NativePhase.Loading)
        {
            fields.Add(new CircularProgressIndicator
            {
                Modifier = Modifier.Size(28).TestTag("native.auth.signin.progress")
            });
            fields.Add(Body(Localize("Common_Loading"), palette, secondary: true));
        }
        fields.AddRange(
        [
            new OutlinedTextField(
                Email, enabled: !Busy.Value
                    && state.Phase is not (NativePhase.Loading or NativePhase.Blocked),
                singleLine: true)
            {
                Modifier = Modifier.FillMaxWidth().TestTag(NativeAccess.Email)
                    .Semantics(semantics => semantics.ContentDescription(Localize(NativeText.Email))),
                Label = new Text(Localize(NativeText.Email)),
                Placeholder = new Text(Localize("Common_EmailPlaceholder")),
                KeyboardOptions = emailKeyboard,
            },
            new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth(),
                new OutlinedTextField(
                    Password,
                    enabled: !Busy.Value
                        && state.Phase is not (NativePhase.Loading or NativePhase.Blocked),
                    singleLine: true)
                {
                    Modifier = Modifier.Weight(1f).TestTag(NativeAccess.Password)
                        .Semantics(semantics => semantics.ContentDescription(
                            Localize(NativeText.Password))),
                    Label = new Text(Localize(NativeText.Password)),
                    Placeholder = new Text(Localize("Common_PasswordPlaceholder")),
                    VisualTransformation = ShowPassword.Value
                        ? AndroidX.Compose.UI.Text.Input.VisualTransformation.Companion.None
                        : new PasswordVisualTransformation('\u2022'),
                    KeyboardOptions = passwordKeyboard,
                    KeyboardActions = KeyboardActionsHelper.Create(
                        onDone: () =>
                        {
                            if (_auth is not null && !Busy.Value)
                                SignIn();
                        }),
                },
                new TextButton(
                    onClick: () => ShowPassword.Value = !ShowPassword.Value,
                    enabled: !Busy.Value)
                {
                    Modifier.HeightIn(min: AndroidVisualTheme.ControlHeight)
                        .WidthIn(min: 72)
                        .TestTag(NativeAccess.PasswordVisibility)
                        .Semantics(semantics => semantics.ContentDescription(
                            Localize(ShowPassword.Value
                                ? NativeText.HidePassword : NativeText.ShowPassword))),
                    new Text(Localize(ShowPassword.Value
                        ? NativeText.HidePasswordShort : NativeText.ShowPasswordShort)),
                },
            },
            new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth(),
                new Checkbox(@checked: Remember.Value,
                    onCheckedChange: value => Remember.Value = value,
                    enabled: !Busy.Value)
                {
                    Modifier = Modifier.TestTag(NativeAccess.RememberMe)
                        .Semantics(semantics => semantics.ContentDescription(
                            Localize(NativeText.RememberMe))),
                },
                Body(Localize(NativeText.RememberMe), palette),
            },
            Action(Localize(NativeText.SignIn), NativeAccess.SignIn,
                SignIn, !Busy.Value
                    && state.Phase is not (NativePhase.Loading or NativePhase.Blocked)
                    && _auth is not null
                    && !string.IsNullOrWhiteSpace(Email.Value)
                    && !string.IsNullOrWhiteSpace(Password.Value)),
        ]);
        if (state.Phase == NativePhase.PendingSync)
            fields.Add(Action(Localize(NativeText.Retry), "native.auth.retry",
                RetryAuth, !Busy.Value, primary: false));
        fields.Add(Action(Localize("Login_ForgotPassword"),
            "native.auth.forgot.open", OpenRecovery,
            !Busy.Value && state.Phase != NativePhase.Blocked,
            primary: false));
        fields.Add(Action($"{Localize("Login_NoAccountCreateOne")} " +
            Localize("Login_CreateOne"), "native.auth.register.open",
            OpenRegistration, !Busy.Value && state.Phase != NativePhase.Blocked,
            primary: false));
        var viewport = new Column(Arrangement.SpacedBy(18))
        {
            Modifier = Modifier.FillMaxWidth()
                .VerticalScroll(_signInScroll)
                .Padding(horizontal: AndroidVisualTheme.PagePadding, vertical: 24)
        };
        var brand = Heading("SentenceStudio", palette, 28,
            Modifier.FillMaxWidth().Padding(bottom: 8));
        brand.Color = palette.PrimaryText;
        brand.Align = TextAlign.Center;
        viewport.Add(brand);
        viewport.Add(Card(palette, null, fields.ToArray()));
#if DEBUG
        viewport.Add(Action("Debug preview (isolated sample, no API)",
            "native.debug.preview", OpenDebugPreview, !Busy.Value,
            primary: false));
#endif
        return new Column(Arrangement.Center)
        {
            Modifier.FillMaxWidth().Weight(1f).TestTag("native.auth.screen"),
            viewport,
        };
    }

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
        if (state.HasPendingSync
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
        if (_videoPicker is { } videos && !_preview && HasDashboardOwner(Auth.UserId))
            page.Add(RenderStudyVideoPicker(videos, palette));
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
