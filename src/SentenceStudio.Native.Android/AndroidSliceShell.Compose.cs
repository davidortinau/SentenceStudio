using System.Globalization;
using AndroidX.Compose;
using AndroidX.Compose.Runtime;
using AndroidX.Compose.UI.Graphics;
using AndroidX.Compose.UI.Graphics.Painter;
using AndroidX.Compose.UI.Text.Input;
using SentenceStudio.Common;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Native;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;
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
        _quizScroll = composer.Remember(() => new ComposeScrollState());
        _detailsScroll = composer.Remember(() => new ComposeScrollState());
        RememberSam(composer);
        var onboardingKey = Destination == NativeDestination.Onboarding
            ? _onboardingStep + 1 : 0;
        composer.Effect(onboardingKey, async cancellationToken =>
        {
            if (onboardingKey > 0)
                await _onboardingScroll.ScrollToAsync(0, cancellationToken);
        });
        var detailsKey = Quiz.Overlay == NativeQuizOverlay.LearningDetails
            ? Quiz.TurnId : null;
        composer.Effect(detailsKey, async cancellationToken =>
        {
            if (detailsKey is not null)
                await _detailsScroll.ScrollToAsync(0, cancellationToken);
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
        FollowThemeSystemBars(composer, AndroidVisualTheme.UsesDarkScheme(dark, themeId));
        var theme = new MaterialTheme
        {
            Dark = AndroidVisualTheme.UsesDarkScheme(dark, themeId),
            ColorScheme = AndroidVisualTheme.ColorScheme(dark, themeId),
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
        var screen = Destination switch
        {
            NativeDestination.Dashboard or NativeDestination.TodaysPlan
                when IsMoreScreenOpen => WithMoreToast(composer, RenderMoreScreen(palette)),
            // A word Sam listed, opened above a running quiz or activity (IsRunOpen).
            NativeDestination.VocabularyQuiz or NativeDestination.QuizSummary or NativeDestination.Activity
                when IsMoreScreenOpen => WithMoreToast(composer, RenderMoreScreen(palette)),
            NativeDestination.Dashboard or NativeDestination.TodaysPlan => _tab switch
            {
                ShellTab.Library => RenderLibrary(palette),
                ShellTab.Settings => WithSettingsToast(composer, RenderSettings(palette)),
                _ => WithDashboardToast(composer, RenderDashboard(palette)),
            },
            NativeDestination.Resources => RenderResources(palette),
            NativeDestination.VocabularyQuiz or NativeDestination.QuizSummary => RenderQuiz(composer, palette),
            NativeDestination.Activity => WithActivityToast(composer, RenderActivity(palette)),
            NativeDestination.Onboarding => RenderOnboarding(palette),
            _ => RenderAuthentication(palette),
        };
        // Sam on every signed-in screen (source MainLayout), hosted once here.
        if (AndroidSamProjection.IsShellDestination(Destination))
            screen = WithSam(screen, palette);
        if (ShowsBottomTabs)
        {
            content.Add(new Box { Modifier.FillMaxWidth().Weight(1f), screen });
            content.Add(NavigationTabs(palette));
        }
        else
            content.Add(screen);
        if (SamSlotDialog(palette) is { } samSlot)
            content.Add(samSlot);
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
        brand.Color = palette.Primary;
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
        var cards = state.Cards.IsDefault ? [] : state.Cards;
        var viewport = new Column(Arrangement.SpacedBy(8))
        {
            // The last card scrolls clear of a floating Sam button (docs/sam-entry.md); the tab shell has none.
            Modifier = Modifier.FillMaxWidth().Weight(1f)
                .VerticalScroll(_dashboardScroll)
                .Padding(start: AndroidVisualTheme.PagePadding, top: 16,
                    end: AndroidVisualTheme.PagePadding, bottom: SamFloatingBottomRoom(16))
                .TestTag(NativeAccess.Plan),
        };
#if DEBUG
        if (_preview)
            viewport.Add(StatusAlert("Debug preview - isolated sample; not signed in.",
                palette, automationId: "native.debug.preview.banner"));
#endif
        if (!string.IsNullOrWhiteSpace(Error.Value))
            viewport.Add(StatusAlert(Error.Value, palette, error: true,
                automationId: "native.shell.error"));
        if (!_preview && state.IsNewUser)
        {
            viewport.Add(RenderNewLearner(palette));
            return new Column
            {
                Modifier.FillMaxSize().TestTag("native.dashboard.screen"),
                DashboardAppBar(palette),
                viewport,
            };
        }
        viewport.Add(SelectedPlanMode());
        var chooseMode = !_preview
            && state.Mode == NativeDashboardMode.ChooseOwn
            && NativeDashboardPresenter.ShowsChooseOwn(state)
            && HasDashboardOwner(Auth.UserId);
        // Same honest text as the iOS Dashboard and its PendingSync phase.
        if (state.HasPendingSync
            && state.Phase is NativePhase.Ready or NativePhase.Empty)
            viewport.Add(StatusAlert(Localize("Native_SyncPending"), palette,
                automationId: "native.dashboard.sync.caption"));
        if (chooseMode)
            viewport.Add(RenderChooseOwn(palette));
        else
        {
            if (state.CurrentStreak > 0)
            {
                var streak = string.Format(CultureInfo.CurrentCulture,
                    Localize("Dashboard_DayStreak"), state.CurrentStreak);
                if (state.LongestStreak > state.CurrentStreak)
                    streak += "  " + string.Format(CultureInfo.CurrentCulture,
                        Localize("Dashboard_BestStreak"), state.LongestStreak);
                viewport.Add(Card(palette, null, Body(streak, palette)));
            }

            if (state.Phase == NativePhase.Ready)
            {
                var counts = Body(string.Format(CultureInfo.CurrentCulture,
                    Localize("Dashboard_ProgressCounts"),
                    state.CompletedCount, state.TotalCount,
                    state.MinutesSpent, state.EstimatedTotalMinutes), palette, secondary: true);
                counts.FontSize = new Sp(14);
                viewport.Add(Card(palette, "native.plan.progress",
                    Heading(Localize("Dashboard_TodaysProgress"), palette, 17),
                    counts,
                    ProgressBar((float)(state.CompletionPercentage / 100),
                        palette, completed: true)));
                if (state.Narrative is not null)
                    viewport.Add(StudyInsight(state, palette));
                else if (!string.IsNullOrWhiteSpace(state.Rationale))
                {
                    var rationale = new List<ComposableNode>();
                    var resourceNames = cards.Select(card => card.ResourceTitle)
                        .Where(name => !string.IsNullOrWhiteSpace(name))
                        .Distinct(StringComparer.Ordinal).ToArray();
                    if (resourceNames.Length > 0)
                        rationale.Add(Body(string.Join(", ", resourceNames),
                            palette, secondary: true));
                    rationale.Add(Body(state.Rationale, palette, secondary: true));
                    viewport.Add(Card(palette, "native.plan.rationale",
                        rationale.ToArray()));
                }
                // A plan card that was refused: the plan was read again and the card is named
                // (iOS StudyBoardComponent, NativeDashboardPresenter.ReloadAfterRefusedCardAsync).
                if (state.RefusedCard is { } refused)
                    viewport.Add(StatusAlert(string.Format(CultureInfo.CurrentCulture,
                            Localize(NativeText.CardRefused),
                            refused.TitleKey is { } refusedKey ? Localize(refusedKey) : refused.Title),
                        palette, automationId: "native.plan.refused"));
                foreach (var card in cards)
                    viewport.Add(RenderPlanCard(card, palette));
            }
            else if (state.Phase == NativePhase.Empty)
            {
                viewport.Add(Card(palette, "native.dashboard.status",
                    Body(Localize(state.ErrorKey ?? NativeText.NoPlan), palette),
                    Action(Localize("Dashboard_GeneratePlan"),
                        "native.dashboard.generate", GeneratePlan, !Busy.Value)));
            }
            else if (state.Phase == NativePhase.PendingSync)
            {
                viewport.Add(Card(palette, "native.dashboard.status",
                    StatusAlert(Localize(NativeText.ConnectionError),
                        palette, error: true),
                    Action(Localize(NativeText.Retry),
                        "native.dashboard.sync.retry",
                        RefreshPlan, !Busy.Value)));
            }
            else if (state.Phase is NativePhase.Error or NativePhase.Blocked)
                viewport.Add(StatusAlert(DashboardErrorText(state.ErrorKey),
                    palette, error: true, automationId: "native.dashboard.status"));
            else
            {
                viewport.Add(new CircularProgressIndicator
                {
                    Modifier = Modifier.Size(28).TestTag("native.dashboard.loading.progress")
                });
                viewport.Add(Body(Localize("Common_Loading"), palette, secondary: true,
                    modifier: Modifier.TestTag("native.dashboard.status")));
            }
        }

        AddLearningProgress(viewport, state, palette);

        var page = new Column
        {
            Modifier.FillMaxSize().TestTag("native.dashboard.screen"),
            DashboardAppBar(palette),
            viewport,
        };
        if (_chooseSelector.Value != (int)ChooseSelector.None && chooseMode)
            page.Add(RenderChooseSelector(palette));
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

    private ComposableNode SelectedPlanMode()
    {
        var hasOwner = !_preview && HasDashboardOwner(Auth.UserId);
        var choose = hasOwner
            && Dashboard.Mode == NativeDashboardMode.ChooseOwn;
        var row = new Row(Arrangement.SpacedBy(8))
        {
            Modifier.FillMaxWidth().Padding(bottom: 12),
        };
        row.Add(PlanModeOption(Localize(NativeText.Today),
            "native.dashboard.mode.today", !choose,
            () => SelectDashboardMode(false), hasOwner));
        row.Add(PlanModeOption(Localize("Dashboard_ChooseMyOwn"),
            "native.dashboard.mode.choose", choose,
            () => SelectDashboardMode(true), hasOwner));
        return row;
    }

    private ComposableNode PlanModeOption(
        string label, string tag, bool selected,
        Action change, bool enabled)
    {
        var modifier = Modifier.Weight(1f)
            .HeightIn(min: AndroidVisualTheme.ControlHeight)
            .TestTag(tag)
            .Semantics(semantics =>
            {
                semantics.ContentDescription(label);
                semantics.Selected(selected);
            });
        if (selected)
        {
            var button = new AndroidX.Compose.Button(
                change, enabled: enabled && !Busy.Value)
            {
                Modifier = modifier,
            };
            button.Add(new Text(label));
            return button;
        }
        var outlined = new OutlinedButton(change,
            enabled: enabled && !Busy.Value)
        {
            Modifier = modifier
        };
        outlined.Add(new Text(label));
        return outlined;
    }

    private ComposableNode StudyInsight(
        NativeDashboardState state, AndroidVisualPalette palette)
    {
        var narrative = state.Narrative
            ?? throw new InvalidOperationException("Study insight requires a loaded narrative.");
        var expanded = _insightExpanded;
        var label = Localize("Dashboard_TodaysInsight");
        var header = new Row(Arrangement.SpaceBetween,
            Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth().HeightIn(min: AndroidVisualTheme.ControlHeight)
                .TestTag("native.plan.insight.toggle")
                .Clickable(() => Publish(() => _insightExpanded = !_insightExpanded))
                .Padding(horizontal: AndroidVisualTheme.CardPadding,
                    vertical: AndroidVisualTheme.CardPadding / 2)
                .Semantics(semantics =>
                {
                    semantics.ContentDescription(label);
                    semantics.StateDescription(Localize(expanded
                        ? "Dashboard_InsightExpanded" : "Dashboard_InsightCollapsed"));
                    semantics.Role(SemanticsRole.Button);
                }),
            new Row(Arrangement.SpacedBy(10),
                Alignment.Vertical.CenterVertically)
            {
                new Icon(Icons.Default.Info, label)
                {
                    Modifier = Modifier.Size(20),
                    Tint = palette.Primary,
                },
                Body(label, palette),
            },
            new Icon(expanded
                    ? Icons.Default.KeyboardArrowUp : Icons.Default.KeyboardArrowDown,
                Localize(expanded
                    ? "Dashboard_InsightExpanded" : "Dashboard_InsightCollapsed"))
            {
                Modifier = Modifier.Size(20).TestTag("native.plan.insight.chevron"),
                Tint = palette.Text,
            },
        };
        var content = new List<ComposableNode> { header };
        if (expanded)
        {
            if (!string.IsNullOrWhiteSpace(narrative.Story))
                content.Add(Body(narrative.Story, palette,
                    modifier: Modifier.TestTag("native.plan.insight.story")));
            foreach (var resource in narrative.Resources)
            {
                if (string.IsNullOrWhiteSpace(resource.Title))
                    continue;
                var resourceHeading = new Row(Arrangement.SpacedBy(8),
                    Alignment.Vertical.CenterVertically)
                {
                    Modifier.FillMaxWidth(),
                    new Icon(ResourceMediaIcon(resource.MediaType),
                        resource.MediaType)
                    {
                        Modifier = Modifier.Size(20),
                        Tint = palette.Primary,
                    },
                    Heading(resource.Title, palette, 16),
                };
                var resourceId = resource.Id;
                var linkLabel = resource.Title;
                var canOpenResource = !_preview && !Busy.Value
                    && !string.IsNullOrWhiteSpace(resourceId)
                    && HasDashboardOwner(Auth.UserId);
                var linkModifier = Modifier.FillMaxWidth()
                    .HeightIn(min: AndroidVisualTheme.ControlHeight)
                    .TestTag($"native.plan.insight.resource.{Uri.EscapeDataString(resourceId ?? string.Empty)}");
                linkModifier = canOpenResource
                    ? linkModifier.Clickable(() => OpenResourceFromDashboard(resourceId!))
                        .Semantics(semantics =>
                        {
                            semantics.ContentDescription(linkLabel);
                            semantics.Role(SemanticsRole.Button);
                        })
                    : linkModifier.Semantics(semantics =>
                        semantics.ContentDescription(linkLabel));
                content.Add(new Box { linkModifier, resourceHeading });
                if (!string.IsNullOrWhiteSpace(resource.SelectionReason))
                    content.Add(Body(resource.SelectionReason, palette, secondary: true));
            }
            if (narrative.VocabInsight is { } vocab)
            {
                content.Add(Body(string.Join("    ",
                [
                    $"{vocab.NewCount} {Localize("Dashboard_InsightNew")}",
                    $"{vocab.ReviewCount} {Localize("Dashboard_InsightReview")}",
                    $"{vocab.TotalDue} {Localize("Dashboard_InsightTotalDue")}",
                ]), palette, modifier: Modifier.TestTag("native.plan.insight.vocab")));
                if (vocab.AverageMastery > 0)
                    content.Add(Body(string.Format(CultureInfo.CurrentCulture,
                        Localize("Dashboard_InsightMastery"),
                        (vocab.AverageMastery * 100).ToString("F0",
                            CultureInfo.CurrentCulture)), palette));
                // Source OpenFlashcardActivity: Flashcard Preview for the plan date.
                if (vocab.PreviewWords.Count > 0)
                    content.Add(Action(Localize("Dashboard_PreviewPlanVocabulary"),
                        "native.plan.insight.preview", OpenFlashcardPreview,
                        !_preview && !Busy.Value && HasDashboardOwner(Auth.UserId),
                        primary: false));
                if (!state.StrugglingCategories.IsDefaultOrEmpty)
                    content.Add(CategoryTier(
                        Localize("Dashboard_StrugglingWith"), Icons.Default.Warning,
                        state.StrugglingCategories.Select(tag =>
                            $"{tag.Tag} ({tag.AverageAccuracy:P0})"),
                        palette.WarningText, palette, "struggling"));
                if (!state.NewCategories.IsDefaultOrEmpty)
                    content.Add(CategoryTier(Localize("Dashboard_NewToYou"),
                        Icons.Default.Star, state.NewCategories.Select(tag => tag.Tag),
                        palette.SecondaryText, palette, "new"));
                if (!state.DoingWellCategories.IsDefaultOrEmpty)
                    content.Add(CategoryTier(
                        Localize("Dashboard_DoingWellWith"), Icons.Default.CheckCircle,
                        state.DoingWellCategories.Select(tag =>
                            $"{tag.Tag} ({tag.AverageAccuracy:P0})"),
                        palette.KnownText, palette, "doing-well"));
                if (!string.IsNullOrWhiteSpace(vocab.PatternInsight))
                    content.Add(StatusAlert(vocab.PatternInsight, palette));
                // Each is a stored term: shown without the white space it was stored with,
                // which Compose would draw in the middle of the list (issue 481).
                var sampleTerms = NativeShownTerm.Listed(vocab.SampleStrugglingWords);
                if (sampleTerms.Count > 0)
                    content.Add(Body(string.Format(CultureInfo.CurrentCulture,
                        Localize(!state.StrugglingCategories.IsDefaultOrEmpty
                            ? "Dashboard_WordsToReview" : "Dashboard_WordsToDiscover"),
                        string.Join(", ", sampleTerms)),
                        palette, secondary: true));
            }
            if (narrative.FocusAreas.Count > 0)
            {
                content.Add(Heading(Localize("Dashboard_FocusAreas"), palette, 16));
                foreach (var focus in narrative.FocusAreas)
                    content.Add(Body($"\u2022 {focus}", palette));
            }
        }
        var surface = new Surface
        {
            Modifier = Modifier.FillMaxWidth().Padding(bottom: 12)
                .TestTag("native.plan.insight"),
            Shape = Shape.RoundedCorners(AndroidVisualTheme.CardRadius),
            Color = palette.Card
        };
        var cardContents = new Column(Arrangement.SpacedBy(8))
        {
            Modifier.FillMaxWidth()
        };
        cardContents.Add(header);
        if (expanded)
        {
            var detail = new Column(Arrangement.SpacedBy(8))
            {
                Modifier.FillMaxWidth()
                    .Padding(horizontal: AndroidVisualTheme.CardPadding,
                        vertical: AndroidVisualTheme.CardPadding / 2)
            };
            foreach (var child in content.Skip(1))
                detail.Add(child);
            cardContents.Add(detail);
        }
        surface.Add(cardContents);
        return surface;
    }

    private ComposableNode RenderPlanCard(
        NativePlanCard card, AndroidVisualPalette palette)
    {
        var title = card.TitleKey is null ? card.Title : Localize(card.TitleKey);
        var minutes = card.MinutesSpent > 0
            ? string.Format(CultureInfo.CurrentCulture, Localize("Dashboard_SpentOfEstimate"),
                card.MinutesSpent, card.EstimatedMinutes)
            : string.Format(CultureInfo.CurrentCulture, Localize("Dashboard_EstimateMinutes"),
                card.EstimatedMinutes);
        var metadata = card.ResourceTitle is { Length: > 0 }
            ? $"{card.ResourceTitle} \u00b7 {minutes}" : minutes;
        if (card.VocabDueCount > 0)
            metadata += " \u00b7 " + string.Format(CultureInfo.CurrentCulture,
                Localize("Dashboard_VocabDueCount"), card.VocabDueCount.Value);
        var label = card.IsCompleted
            ? $"{title}. {Localize("PlanSummary_Completed")}. {metadata}"
            : $"{title}. {metadata}";
        // A completed card opens too (source LaunchPlanItem); a completed
        // Vocabulary Review opens as re-practice (SelectAssignedQuizAsync).
        var canOpen = card.Activity == PlanActivityType.VocabularyReview
            || NativeActivityCatalog.IsImplemented(card.Activity);
        if (!canOpen)
            label += $". {Localize("NativeResources_Unavailable")}";
        var modifier = Modifier.FillMaxWidth().Padding(bottom: 8)
            .TestTag($"{card.AccessibilityId}.{card.Id}");
        if (canOpen && !Busy.Value)
            modifier = modifier.Clickable(() => OpenPlanCard(card.Id))
                .Semantics(semantics =>
                {
                    semantics.ContentDescription(label);
                    semantics.Role(SemanticsRole.Button);
                });
        else
            modifier = modifier.Semantics(semantics => semantics.ContentDescription(label));

        var icon = card.IsCompleted ? Icons.Default.CheckCircle
            : card.Activity switch
            {
                PlanActivityType.VocabularyReview => Icons.Default.Check,
                PlanActivityType.Listening or PlanActivityType.Shadowing
                    or PlanActivityType.VideoWatching => Icons.Default.PlayArrow,
                PlanActivityType.Writing or PlanActivityType.Translation => Icons.Default.Edit,
                PlanActivityType.Reading => Icons.Default.Info,
                _ => Icons.Default.DateRange,
            };
        var details = new Column(Arrangement.SpacedBy(3))
        {
            Modifier.Weight(1f),
            Heading(title, palette, 17),
            Body(metadata, palette, secondary: true),
        };
        if (card.IsCompleted)
            details.Add(Body(Localize("PlanSummary_Completed"), palette));
        else if (card.MinutesSpent > 0 && card.EstimatedMinutes > 0)
            details.Add(ProgressBar(
                (float)card.MinutesSpent / card.EstimatedMinutes, palette));
        if (!canOpen)
            details.Add(Body(Localize("NativeResources_Unavailable"), palette,
                secondary: true,
                modifier: Modifier.TestTag(
                    $"{card.AccessibilityId}.{card.Id}.unavailable")));
        var content = new Row(Arrangement.SpacedBy(12),
            Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth().HeightIn(min: 76)
                .Padding(AndroidVisualTheme.CardPadding)
                .Alpha(card.IsCompleted ? 0.75f : 1f),
            new Icon(icon, title)
            {
                Modifier = Modifier.Size(24),
                Tint = card.IsCompleted ? palette.Success : palette.Primary,
            },
            details,
        };
        if (canOpen)
            content.Add(new Icon(Icons.AutoMirrored.Default.KeyboardArrowRight, title)
            {
                Modifier = Modifier.Size(20),
                Tint = palette.SecondaryText,
            });
        var surface = new Surface
        {
            Modifier = modifier,
            Shape = Shape.RoundedCorners(AndroidVisualTheme.CardRadius),
            Color = palette.Card,
        };
        surface.Add(content);
        return surface;
    }

    private ComposableNode RenderQuiz(IComposer composer, AndroidVisualPalette palette)
    {
        var state = Quiz;
        // Issue 810 (iOS a045ed7a): the quiz is a centered column, 500 dp at a phone width and
        // 640 dp from 768 effective dp, so a tablet does not stretch it edge to edge.
        var viewport = new Column(Arrangement.SpacedBy(14))
        {
            Modifier = Modifier.WidthIn(max: (int)NativeAdaptiveLayout.QuizColumnWidth(
                    WindowWidthDp, WindowFontScale))
                .FillMaxWidth().TestTag("native.quiz.column"),
        };
        var scroller = new Column(Arrangement.Top, Alignment.Horizontal.CenterHorizontally)
        {
            Modifier = Modifier.FillMaxWidth().Weight(1f)
                .VerticalScroll(_quizScroll)
                .Padding(horizontal: AndroidVisualTheme.PagePadding, vertical: 16)
                .TestTag("native.quiz.screen"),
        };
        scroller.Add(viewport);
        if (state.Phase == NativePhase.ResumeChoice)
        {
            var resume = new List<ComposableNode>
            {
                Heading(Localize("VocabQuiz_ResumePrompt"), palette, 22),
            };
            if (state.ErrorKey is not null)
                resume.Add(StatusAlert(Localize(state.ErrorKey), palette, error: true));
            else
                resume.Add(Action(Localize(NativeText.Resume),
                    "native.quiz.resume.continue", ResumeQuiz, !Busy.Value));
            resume.Add(Action(Localize(NativeText.StartFresh),
                "native.quiz.resume.fresh", StartFreshQuiz, !Busy.Value,
                primary: false));
            viewport.Add(Card(palette, NativeAccess.QuizResume, resume.ToArray()));
        }
        else if (state.Destination == NativeDestination.QuizSummary
            || state.Phase == NativePhase.Summary)
        {
            var stats = new Row(Arrangement.SpaceBetween)
            {
                Modifier.FillMaxWidth(),
                SummaryStatistic(state.CorrectCount,
                    Localize(NativeText.QuizCorrect), palette),
                SummaryStatistic(state.TotalTurns,
                    Localize("VocabQuiz_Total"), palette),
                SummaryStatistic(state.WordsMastered,
                    Localize("VocabQuiz_Mastered"), palette),
                SummaryStatistic(state.RoundsCompleted,
                    Localize("VocabQuiz_Rounds"), palette),
            };
            // Issue 235: a quiz that opens with every word Known has nothing to count, so it
            // says why (the source's toast) instead of four zeros.
            ComposableNode counts = state.AllWordsKnown
                ? Body(Localize(NativeText.QuizAllKnown), palette,
                    modifier: Modifier.TestTag("native.quiz.summary.all-known"))
                : stats;
            // Issue 530 (as issue 432 on iOS): a round that left no word says so, because
            // Continue would only finish the quiz.
            // The notice stays on the summary returned with its save error (Phase Error); only
            // the actions below are gated on the phase their presenter commands accept.
            var noWordsLeft = state.NoWordsLeft;
            var inSummary = state.Phase == NativePhase.Summary;
            var summaryCard = new List<ComposableNode>
            {
                Heading(Localize(NativeText.QuizSummary), palette, 24),
                counts,
            };
            if (noWordsLeft)
                summaryCard.Add(Body(Localize(NativeText.QuizNoWordsLeft), palette,
                    modifier: Modifier.TestTag("native.quiz.summary.no-words-left")));
            viewport.Add(Card(palette, NativeAccess.QuizSummary, summaryCard.ToArray()));
            var results = state.Results.IsDefault ? [] : state.Results;
            for (var index = 0; index < results.Length; index++)
            {
                var result = results[index];
                var id = $"{NativeAccess.QuizSummaryResult}.{index}";
                // Issue 245: a word the learner marked Known is not a wrong answer.
                var statusKey = result.MarkedKnown ? "Vocabulary_Known"
                    : result.WasCorrect
                        ? result.ReadyToRotateOut
                            ? "VocabQuiz_Mastered" : NativeText.QuizCorrect
                        : NativeText.QuizIncorrect;
                // Issue 485: the row draws the word and its meaning without the white space
                // they were stored with, as the iOS summary does (issue 328).
                viewport.Add(Card(palette, id,
                    Heading(NativeShownTerm.Of(result.TargetLanguageTerm), palette, 20,
                        Modifier.TestTag($"{id}.word")),
                    Body(NativeShownTerm.Of(result.NativeLanguageTerm), palette,
                        modifier: Modifier.TestTag($"{id}.meaning")),
                    Body(Localize(statusKey),
                        palette, modifier: Modifier.TestTag($"{id}.status"))));
            }
            if (state.ErrorKey is not null)
                viewport.Add(StatusAlert(Localize(state.ErrorKey), palette, error: true));
            if (noWordsLeft)
            {
                if (inSummary)
                    viewport.Add(Action(Localize(NativeText.QuizFreshWords),
                        "native.quiz.summary.fresh-words", FreshWordsQuiz, !Busy.Value));
            }
            else if (inSummary)
                viewport.Add(Action(Localize("VocabQuiz_ContinueQuiz"),
                    "native.quiz.summary.continue", ContinueRound, !Busy.Value));
            viewport.Add(Action(Localize(NativeText.Done), "native.quiz.summary.done",
                DoneQuiz, !Busy.Value, primary: false));
            if (QuizRetryAction() is { } retry)
                viewport.Add(retry);
        }
        else if (state.Sentence is not null)
            RenderQuizSentence(viewport, state, palette);
        else if (state.Prompt is { } prompt)
            RenderQuestion(composer, viewport, state, prompt, palette);
        else
        {
            if (state.Phase == NativePhase.Loading)
                viewport.Add(new CircularProgressIndicator
                {
                    Modifier = Modifier.Size(28).TestTag("native.quiz.loading.progress")
                });
            viewport.Add(StatusAlert(state.Phase == NativePhase.Loading
                ? Localize("Common_Loading")
                : Localize(state.ErrorKey ?? NativeText.QuizUnavailable),
                palette, error: state.Phase is NativePhase.Error or NativePhase.Blocked,
                automationId: state.Phase == NativePhase.Empty
                    && state.ErrorKey == NativeText.QuizNoFreshWords
                    ? "native.quiz.no-fresh-words" : "native.quiz.status"));
            if (QuizRetryAction() is { } retry)
                viewport.Add(retry);
        }

        var page = new Column
        {
            Modifier.FillMaxSize().TestTag("native.quiz.page"),
            QuizHeader(state, palette),
            scroller,
        };
        if (state.Prompt is not null && state.Sentence is null
            && state.Destination != NativeDestination.QuizSummary)
            page.Add(RenderQuizFooter(state, palette));
        if (state.Overlay == NativeQuizOverlay.LearningDetails
            && state.Details is { } details)
            page.Add(RenderLearningDetails(details, palette));
        return page;
    }

    /// <summary>Retry for the current error, routed to the command whose save failed.</summary>
    private ComposableNode? QuizRetryAction() =>
        AndroidQuizTurnPolicy.Route(Quiz, _quizFailedCommand, _quizLaunch is not null)
            is AndroidQuizRetry.None or AndroidQuizRetry.Sentence
            ? null
            : Action(Localize(NativeText.Retry), "native.quiz.retry",
                RetryQuiz, !Busy.Value);

    private void RenderQuestion(IComposer composer, Column viewport,
        NativeQuizState state, NativeQuizPrompt prompt, AndroidVisualPalette palette)
    {
        var isQuestion = state.Phase == NativePhase.Ready;
        // Issue 485 (as issue 328 on iOS): a term can be stored with white space around it
        // (a line break after it, a space before it). The prompt and the answer line draw it
        // without; the turn is still graded and saved by the stored term.
        var written = NativeShownTerm.Of(prompt.PromptText);
        var question = prompt.ShowWrittenPrompt && written.Length > 0
            ? written
            : prompt.ShowPhoto && prompt.CanPlayPromptAudio
                ? Localize("VocabQuiz_ListenLookAnswer")
                : prompt.ShowPhoto
                    ? Localize("VocabQuiz_LookAndAnswer")
                    : Localize("VocabQuiz_ListenAndAnswer");
        viewport.Add(QuizPromptHeading(question, palette));
        if (RenderQuizPromptActions(state, prompt, palette) is { } actions)
            viewport.Add(actions);
        if (RenderQuizThumbnail(state, prompt, palette) is { } photo)
            viewport.Add(photo);
        if (state.Phase == NativePhase.Feedback && state.AnswerWasCorrect == true
            && !string.IsNullOrWhiteSpace(state.FeedbackMnemonicText))
            viewport.Add(StatusAlert(
                $"{Localize("NativeVocabQuiz_Mnemonic")}: " +
                state.FeedbackMnemonicText, palette,
                automationId: "native.quiz.feedback.mnemonic"));
        if (RenderSentenceHints(state, prompt, palette) is { } hints)
            viewport.Add(hints);

        var answerSlot = new Column
        {
            Modifier.FillMaxWidth().HeightIn(min: 42)
                .TestTag("native.quiz.answer.reveal")
        };
        if (state.Phase == NativePhase.Feedback)
        {
            if (!string.IsNullOrWhiteSpace(state.CorrectAnswerAfterGrading))
                answerSlot.Add(Heading(
                    NativeShownTerm.Of(state.CorrectAnswerAfterGrading), palette, 22));
        }
        viewport.Add(answerSlot);
        if (state.Phase == NativePhase.Feedback)
        {
            var feedback = Localize(state.FeedbackKey ?? NativeText.QuizIncorrect);
            // The full form is the stored answer (FuzzyMatcher), so it is trimmed as shown.
            var fullForm = NativeShownTerm.Of(state.CompleteForm);
            if (state.AnswerWasCorrect == true && fullForm.Length > 0)
                feedback += " " + string.Format(CultureInfo.CurrentCulture,
                    Localize("NativeVocabQuiz_FullForm"), fullForm);
            viewport.Add(StatusAlert(feedback, palette,
                error: state.AnswerWasCorrect == false,
                success: state.AnswerWasCorrect == true,
                automationId: NativeAccess.QuizFeedback));
        }
        else
            viewport.Add(new Box
            {
                Modifier.FillMaxWidth().HeightIn(min: 56)
                    .TestTag("native.quiz.feedback.slot")
            });
        if (state.ErrorKey is not null)
            viewport.Add(StatusAlert(Localize(state.ErrorKey), palette,
                error: true, automationId: "native.quiz.error"));

        if (state.Mode == "MultipleChoice")
            viewport.Add(RenderQuizChoices(composer, state, palette));
        else if (state.Mode == "Text")
        {
            var needsCorrection = state.RequiresCorrection
                && state.Phase == NativePhase.Feedback;
            var text = needsCorrection ? Correction : Answer;
            var label = Localize(needsCorrection
                ? NativeText.CorrectionRequired : NativeText.AnswerRequired);
            var keyboard = KeyboardOptionsCompanion.Default;
            var fieldModifier = Modifier.FillMaxWidth();
            if (needsCorrection && _correctionFocus is not null)
                fieldModifier = fieldModifier.FocusRequester(_correctionFocus);
            viewport.Add(new OutlinedTextField(
                text, enabled: (isQuestion || needsCorrection) && !Busy.Value,
                singleLine: true)
            {
                Modifier = fieldModifier
                    .TestTag(needsCorrection ? "native.quiz.correction"
                        : NativeAccess.QuizAnswer)
                    .Semantics(semantics => semantics.ContentDescription(label)),
                Label = new Text(label),
                KeyboardOptions = keyboard.Copy(
                    keyboard.Capitalization, keyboard.AutoCorrectEnabled,
                    AndroidX.Compose.KeyboardType.Text,
                    AndroidX.Compose.ImeAction.Done,
                    keyboard.PlatformImeOptions, keyboard.ShowKeyboardOnFocus,
                    keyboard.HintLocales),
                KeyboardActions = KeyboardActionsHelper.Create(onDone: () =>
                {
                    if (Busy.Value)
                        return;
                    if (needsCorrection
                        && !string.IsNullOrWhiteSpace(Correction.Value.Text))
                        SubmitCorrection();
                    else if (isQuestion && state.CanSubmit
                        && !string.IsNullOrWhiteSpace(Answer.Value.Text))
                        SubmitTextAnswer();
                })
            });
            if (isQuestion || needsCorrection)
                viewport.Add(Action(Localize("VocabQuiz_SubmitAnswer"),
                    needsCorrection ? "native.quiz.correction.submit"
                        : "native.quiz.answer.submit",
                    needsCorrection ? SubmitCorrection : SubmitTextAnswer,
                    !Busy.Value
                        && (needsCorrection
                            ? !string.IsNullOrWhiteSpace(Correction.Value.Text)
                            : state.CanSubmit
                                && !string.IsNullOrWhiteSpace(Answer.Value.Text))));
        }
        if (state.RequiresCorrection && state.Phase == NativePhase.Feedback)
        {
            viewport.Add(Action(Localize(NativeText.QuizOverride),
                "native.quiz.override", OverrideQuiz, !Busy.Value,
                primary: false));
        }
        else if (state.Phase == NativePhase.Feedback)
            viewport.Add(Action(Localize(NativeText.QuizNext), "native.quiz.next",
                NextQuestion, !Busy.Value));
        if (QuizRetryAction() is { } retry)
            viewport.Add(retry);
    }

    private ComposableNode RenderQuizFooter(
        NativeQuizState state, AndroidVisualPalette palette)
    {
        var footer = new Column(Arrangement.SpacedBy(8))
        {
            Modifier = Modifier.FillMaxWidth().Background(palette.Background)
                .Border(1, palette.Border)
                .Padding(horizontal: AndroidVisualTheme.PagePadding, vertical: 12)
                .TestTag("native.quiz.footer"),
        };
        var row = new Row(Arrangement.SpaceBetween)
        {
            Modifier = Modifier.FillMaxWidth(),
        };
        row.Add(Body($"{state.CurrentTurn} / {state.TurnsInRound}", palette,
            secondary: true, modifier: Modifier.TestTag("native.quiz.progress")));
        row.Add(Body(string.Format(CultureInfo.CurrentCulture,
            Localize("VocabQuiz_CorrectCount"), state.CorrectCount),
            palette, modifier: Modifier.TestTag("native.quiz.correct-count")));
        footer.Add(row);
        footer.Add(ProgressBar(state.TurnsInRound == 0 ? 0f
            : (float)state.CurrentTurn / state.TurnsInRound, palette));
        return footer;
    }

    private ComposableNode RenderLearningDetails(
        NativeQuizLearningDetails details, AndroidVisualPalette palette)
    {
        var metrics = activity.Resources?.DisplayMetrics
            ?? throw new InvalidOperationException("Display metrics are unavailable.");
        var maxHeight = (int)Math.Round(
            metrics.HeightPixels / metrics.Density * 0.7f);
        var statusKey = details.Status switch
        {
            LearningStatus.Known => "VocabWordEdit_StatusKnown",
            LearningStatus.Learning => "VocabWordEdit_StatusLearning",
            _ => "StatusUnknown"
        };
        var sheet = new ModalBottomSheet(onDismissRequest: DismissOverlay)
        {
            Modifier = PopupWindowSemantics(Modifier.TestTag(NativeAccess.QuizDetails))
        };
        var content = new Column(Arrangement.SpacedBy(9))
        {
            Modifier = Modifier.FillMaxWidth().HeightIn(max: maxHeight)
                .VerticalScroll(_detailsScroll)
                .Padding(horizontal: AndroidVisualTheme.PagePadding,
                    vertical: AndroidVisualTheme.CardPadding)
        };
        content.Add(Heading(Localize("VocabQuiz_LearningDetails"), palette, 20));
        content.Add(DetailField(Localize("Status"), Localize(statusKey),
            palette, "status"));
        content.Add(DetailField(Localize("NativeVocabQuiz_Details_TotalAttempts"),
            details.TotalAttempts.ToString(CultureInfo.CurrentCulture),
            palette, "attempts"));
        content.Add(DetailField(Localize("NativeVocabQuiz_Details_CorrectAttempts"),
            details.CorrectAttempts.ToString(CultureInfo.CurrentCulture),
            palette, "correct"));
        content.Add(DetailField(Localize("Common_Accuracy"),
            details.Accuracy.ToString("P0", CultureInfo.CurrentCulture),
            palette, "accuracy"));
        content.Add(DetailField(Localize("NativeVocabQuiz_Details_CurrentStreak"),
            details.CurrentStreak.ToString("F1", CultureInfo.CurrentCulture),
            palette, "streak"));
        content.Add(DetailField(Localize("NativeVocabQuiz_Details_ProductionInStreak"),
            $"{details.ProductionInStreak.ToString(CultureInfo.CurrentCulture)} / 2",
            palette, "production"));
        content.Add(DetailField(Localize("NativeVocabQuiz_Details_EffectiveStreak"),
            details.EffectiveStreak.ToString("F1", CultureInfo.CurrentCulture),
            palette, "effective-streak"));
        content.Add(DetailField(Localize("NativeVocabQuiz_Details_MasteryScore"),
            details.MasteryScore.ToString("P0", CultureInfo.CurrentCulture),
            palette, "mastery"));
        content.Add(Heading(Localize("NativeVocabQuiz_Details_SrsSchedule"), palette, 16));
        content.Add(DetailField(Localize("VocabWordEdit_NextReviewLabel"),
            details.NextReviewDate?.ToLocalTime().ToString("MMM d, yyyy",
                CultureInfo.CurrentCulture) ?? Localize("NotScheduled"),
            palette, "next-review"));
        content.Add(DetailField(Localize("NativeVocabQuiz_Details_ReviewInterval"),
            string.Format(CultureInfo.CurrentCulture,
                Localize("NativeVocabQuiz_Details_Days"), details.ReviewInterval),
            palette, "review-interval"));
        content.Add(DetailField(Localize("NativeVocabQuiz_Details_EaseFactor"),
            details.EaseFactor.ToString("F2", CultureInfo.CurrentCulture),
            palette, "ease"));
        content.Add(DetailField(Localize("NativeVocabQuiz_Details_IsDueForReview"),
            Localize(details.IsDueForReview ? "VocabQuiz_Yes" : "VocabQuiz_No"),
            palette, "due"));
        content.Add(Heading(Localize("NativeVocabQuiz_Details_QuizContext"),
            palette, 16));
        content.Add(DetailField(Localize("NativeVocabQuiz_Details_QuizMode"),
            Localize(details.Mode == "Text"
                ? "NativeVocabQuiz_Details_TextMode"
                : "NativeVocabQuiz_Details_MultipleChoiceMode"),
            palette, "mode"));
        content.Add(DetailField(Localize("NativeVocabQuiz_Details_DueOnly"),
            Localize(details.DueOnly ? "VocabQuiz_Yes" : "VocabQuiz_No"),
            palette, "due-only"));
        content.Add(DetailField(Localize("NativeVocabQuiz_Details_WhyMode"),
            Localize(details.WhyModeKey), palette, "why-mode"));
        if (details.WhyModeKey == "NativeVocabQuiz_ModeFocusRecognition")
            content.Add(DetailField(Localize(
                    "NativeVocabQuiz_Details_RecognitionDemonstrations"),
                $"{details.RecognitionDemonstrations}/3", palette,
                "recognitions"));
        content.Add(Action(Localize("Common_Close"), "native.quiz.details.close",
            DismissOverlay, !Busy.Value, primary: false));
        sheet.Add(content);
        return sheet;
    }

    private static ComposableNode DetailField(
        string label, string value, AndroidVisualPalette palette, string tag) =>
        new Column(Arrangement.SpacedBy(2))
        {
            Modifier.FillMaxWidth().TestTag($"native.quiz.details.{tag}"),
            Body(label, palette, secondary: true),
            Body(value, palette)
        };

    private void HandleBackAction() => HandleBack();

    private static string Localize(string key) =>
        LocalizationManager.Instance.GetString(key);
}
