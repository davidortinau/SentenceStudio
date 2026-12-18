using System.Collections.Immutable;
using AndroidX.Compose;
using AndroidX.Compose.Runtime;
using SentenceStudio.Native;
using SentenceStudio.Native.Features.Settings;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Activity messages ("split by kind"): errors and warnings
/// are inline banners that stay until the learner's next action; success and
/// info are a Material 3 Snackbar over the activity that the shared
/// <see cref="NativeToastScheduler"/> removes after about 3 s (source toasts).
/// The Material SnackbarHost is a polite live region, so TalkBack reads it.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private NativeToastScheduler? _activityToasts;

    /// <summary>The newest success or info message in the open activity's state.</summary>
    private NativeMessage? ActivityToastCandidate() => _activityRoute switch
    {
        NativeActivityCatalog.Cloze => NativeMessages.LatestToast(Cloze.Notice),
        NativeActivityCatalog.Translation => Translation.Phase == NativePhase.Blocked ? null
            : NativeMessages.LatestToast(Translation.Notice),
        NativeActivityCatalog.Writing => NativeMessages.LatestToast(Writing.Notices),
        NativeActivityCatalog.Reading => NativeMessages.LatestToast(Reading.Notice),
        NativeActivityCatalog.HowDoYouSay => NativeMessages.LatestToast(HowDoYouSay.Notice),
        NativeActivityCatalog.WordAssociation => NativeMessages.LatestToast(WordAssociation.Notices),
        NativeActivityCatalog.Conversation => NativeMessages.LatestToast(Conversation.Notices),
        NativeActivityCatalog.Diary => NativeMessages.LatestToast(Diary.Notices),
        NativeActivityCatalog.Scene => NativeMessages.LatestToast(Scene.Notices),
        NativeActivityCatalog.MinimalPairs => NativeMessages.LatestToast(MinimalPairs.Notices),
        _ => null
    };

    private NativeToastScheduler ActivityToasts
    {
        get
        {
            if (_activityToasts is null)
            {
                _activityToasts = new NativeToastScheduler();
                _activityToasts.Changed += () => Publish(() => { });
            }
            return _activityToasts;
        }
    }

    /// <summary>The activity page with its toast host.</summary>
    private ComposableNode WithActivityToast(IComposer composer, ComposableNode screen) =>
        WithToast(composer, screen, ActivityToasts, ActivityToastCandidate());

    /// <summary>A More screen with its toast host (Import Content's success messages).</summary>
    private ComposableNode WithMoreToast(IComposer composer, ComposableNode screen) =>
        WithToast(composer, screen, MoreToasts, ImportToastCandidate());

    private NativeToastScheduler? _dashboardToasts;

    /// <summary>
    /// Regenerate Plan says whether the plan stayed the same or changed (iOS DashboardPlanToast,
    /// NativeDashboardState.PlanNotice); a notice already shown never comes back.
    /// </summary>
    private ComposableNode WithDashboardToast(IComposer composer, ComposableNode screen)
    {
        if (_dashboardToasts is null)
        {
            _dashboardToasts = new NativeToastScheduler();
            _dashboardToasts.Changed += () => Publish(() => { });
        }
        return WithToast(composer, screen, _dashboardToasts, NativeMessages.LatestToast(Dashboard.PlanNotice));
    }

    private NativeToastScheduler? _settingsToasts;

    /// <summary>
    /// Voice &amp; Quiz says a store that did not take over the top as well as beside the control,
    /// whose row can be below the screen's edge at large text sizes (issue 615). The Snackbar
    /// draws no kind and the scheduler times only toast kinds, so it is offered as one, same id.
    /// </summary>
    private ComposableNode WithSettingsToast(IComposer composer, ComposableNode screen)
    {
        if (_settingsToasts is null)
        {
            _settingsToasts = new NativeToastScheduler();
            _settingsToasts.Changed += () => Publish(() => { });
        }
        var notice = _settingsPage == NativeSettingsPage.VoiceQuiz ? _settings?.State.Notice : null;
        // Follow, not Offer: a successful retry, leaving the page or losing the owner ends the
        // notice, and its toast must go with it rather than stay over the result.
        _settingsToasts.Follow(notice is null ? null : NativeMessage.Info(notice.Key!) with { Id = notice.Id });
        return WithToast(composer, screen, _settingsToasts, null);
    }

    /// <summary>The screen with a toast host layered over the top edge, clear of input bars.</summary>
    private ComposableNode WithToast(IComposer composer, ComposableNode screen,
        NativeToastScheduler toasts, NativeMessage? candidate)
    {
        toasts.Offer(candidate);
        var host = composer.Remember(() => new SnackbarHostState());
        var toast = toasts.Current;
        var text = toast?.Format(Localize);
        // Keyed by the toast: a new toast, its expiry (key 0) or leaving the
        // activity cancels the previous effect, which removes its snackbar.
        composer.Effect(toast?.Id ?? 0L, async token =>
        {
            if (toast is null || text is null)
                return;
            try
            {
                var result = await host.ShowSnackbarAsync(text, withDismissAction: true,
                    duration: SnackbarDuration.Indefinite, cancellationToken: token);
                if (result == SnackbarResult.Dismissed && ReferenceEquals(toasts.Current, toast)
                    && toasts.Dismiss())
                    Publish(() => { });
            }
            catch (OperationCanceledException)
            {
            }
        });
        return new Box
        {
            Modifier.FillMaxSize(),
            screen,
            new SnackbarHost(host)
            {
                // Below the 64 dp Material top app bar, clear of the bottom input bars.
                Modifier = Modifier.Align(Alignment.TopCenter)
                    .Padding(start: AndroidVisualTheme.PagePadding, top: 64,
                        end: AndroidVisualTheme.PagePadding)
                    .TestTag(NativeMessageAccess.Toast),
            },
        };
    }

    private void ResetActivityToast() => _activityToasts?.Reset();

    private static string MessageKindLabel(NativeMessageKind kind) => Localize(kind switch
    {
        NativeMessageKind.Success => "Common_Success",
        NativeMessageKind.Info => "NativeMessage_Information",
        NativeMessageKind.Warning => "NativeMessage_Warning",
        _ => "Common_Error"
    });

    /// <summary>
    /// The themed message block (iOS AppStyle.InlineMessage): the kind's icon and the text on the
    /// theme's alert fill, in its alert text colour, with its alert border. Full: 16 padding and
    /// 12 between icon and text; compact (banners, notices): 8 for both, and smaller text.
    /// TalkBack reads it as one line, "{kind}: {text}".
    /// </summary>
    private static ComposableNode MessageBlock(string text, NativeMessageKind kind,
        AndroidVisualPalette palette, string? automationId, bool compact = false,
        Modifier? modifier = null)
    {
        var colors = palette.Alert(kind);
        var label = MessageKindLabel(kind);
        var outer = modifier ?? Modifier.FillMaxWidth();
        if (automationId is not null)
            outer = outer.TestTag(automationId);
        var surface = new Surface
        {
            Modifier = outer.Border(1, colors.Border, AndroidVisualTheme.ControlRadius)
                .ClearAndSetSemantics(semantics => semantics.ContentDescription($"{label}: {text}")),
            Shape = Shape.RoundedCorners(AndroidVisualTheme.ControlRadius),
            Color = colors.Fill,
            ContentColor = colors.Text,
        };
        var icon = kind switch
        {
            NativeMessageKind.Success => new Icon(Icons.Default.CheckCircle, null),
            NativeMessageKind.Info => new Icon(Icons.Default.Info, null),
            NativeMessageKind.Warning => new Icon(Icons.Default.Warning, null),
            _ => new Icon(Resource.Drawable.ic_error, null),
        };
        icon.Modifier = Modifier.Size(20);
        icon.Tint = colors.Text;
        surface.Add(new Row(Arrangement.SpacedBy(compact ? 8 : 12), Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth().Padding(horizontal: 16, vertical: compact ? 8 : 16),
            icon,
            new Text(text)
            {
                Modifier = Modifier.Weight(1f),
                Color = colors.Text,
                FontSize = new Sp(compact ? 14 : 15),
            },
        });
        return surface;
    }

    /// <summary>One banner: kind icon (named for TalkBack) and text; danger border for an error.</summary>
    private static ComposableNode MessageBanner(NativeMessage message, AndroidVisualPalette palette,
        string automationId)
    {
        var kind = MessageKindLabel(message.Kind);
        var text = message.Format(Localize);
        var surface = new Surface
        {
            Modifier = Modifier.FillMaxWidth().TestTag(automationId)
                .Border(1, message.IsError ? palette.Danger : palette.Border,
                    AndroidVisualTheme.ControlRadius)
                .Semantics(semantics => semantics.ContentDescription($"{kind}: {text}")),
            Shape = Shape.RoundedCorners(AndroidVisualTheme.ControlRadius),
            Color = message.IsError ? palette.DangerSurface : palette.Elevated,
        };
        surface.Add(new Row(Arrangement.SpacedBy(8))
        {
            Modifier.FillMaxWidth().Padding(12),
            new Icon(message.IsError || message.Kind == NativeMessageKind.Warning
                ? Icons.Default.Warning : Icons.Default.Info, kind)
            {
                Modifier = Modifier.Size(20),
                Tint = message.IsError ? palette.Danger : palette.Text,
            },
            Body(text, palette, modifier: Modifier.Weight(1f)),
        });
        return surface;
    }

    /// <summary>
    /// The banners among the messages in a "native.message.banner" group, each
    /// row keeping the activity's own tag, with an optional dismiss button. Null
    /// when there is nothing to show; toasts are never drawn inline.
    /// </summary>
    private static ComposableNode? MessageBanners(ImmutableArray<NativeMessage> messages,
        AndroidVisualPalette palette, Func<int, string> rowTag, Action? dismiss = null,
        string? dismissTag = null, string? dismissLabel = null)
    {
        var banners = NativeMessages.Banners(messages);
        if (banners.IsEmpty)
            return null;
        var list = new Column(Arrangement.SpacedBy(6))
        {
            dismiss is null ? Modifier.FillMaxWidth() : Modifier.Weight(1f),
        };
        for (var index = 0; index < banners.Length; index++)
            list.Add(MessageBanner(banners[index], palette, rowTag(index)));
        if (dismiss is null)
            return new Column
            {
                Modifier.FillMaxWidth().Padding(bottom: 12).TestTag(NativeMessageAccess.Banner),
                list,
            };
        var label = dismissLabel ?? Localize("Common_Close");
        var close = new IconButton(dismiss)
        {
            Modifier = Modifier.TestTag(dismissTag ?? $"{NativeMessageAccess.Banner}.dismiss")
                .Semantics(semantics => semantics.ContentDescription(label)),
        };
        close.Add(new Icon(Icons.Default.Close, label)
        {
            Modifier = Modifier.Size(20),
            Tint = palette.Text,
        });
        return new Row(Arrangement.SpacedBy(8))
        {
            Modifier.FillMaxWidth().Padding(bottom: 12).TestTag(NativeMessageAccess.Banner),
            list,
            close,
        };
    }

    private static ComposableNode? MessageBanners(NativeMessage? message, AndroidVisualPalette palette,
        string rowTag) =>
        MessageBanners(NativeMessages.Banners(message), palette, _ => rowTag);
}
