using System.Collections.Immutable;
using System.Globalization;
using Microsoft.SwiftUI;
using SentenceStudio.Native.Features.Import;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Shared.Models;
using Views = Microsoft.SwiftUI.SwiftUI;

namespace SentenceStudio.Native.iOS.Features.Import;

/// <summary>
/// What the page opens: the saved or imported resource (source /resources/edit/{id}) and the
/// channel page (source /media-import/channel and /media-import/channel/{id}).
/// </summary>
internal sealed record YouTubeImportActions(
    Action<string> ViewResource, Action? AddChannel, Action<string>? EditChannel);

/// <summary>
/// The source Media Import page (src/SentenceStudio.UI/Pages/MediaImport.razor) in SwiftUI, as
/// one grouped Form (Captain 2026-11-13): Refresh and Add Channel in the toolbar, the tabs as a
/// segmented control, and the My Channels, Single Video and Import History Sections. Typing the link or the transcript updates the
/// coordinator without drawing the page again; the Fetch button's availability follows the link
/// in place.
/// </summary>
internal static class YouTubeImportView
{
    internal const string ScrollId = "native.import.youtube.scroll";
    internal const string ContentId = "native.import.youtube.scroll.content";
    internal const string TranscriptId = "native.import.youtube.transcript";
    private const int TranscriptRows = 12;

    private static readonly SourceColorPair InfoBadge = new("#0DCAF0", "#0DCAF0");
    private static readonly SourceColorPair DarkBadgeText = new("#000000", "#000000");
    private static readonly SourceColorPair LightBadgeText = new("#FFFFFF", "#FFFFFF");
    private static readonly SourceColorPair YouTubeRed = new("#DC3545", "#EA868F");
    private static readonly SourceColorPair WarningOutline = new("#997404", "#FFDA6A");

    internal static SwiftView Page(YouTubeImportCoordinator import, SourceUiStyle style,
        Func<string, string> text, YouTubeImportActions actions)
    {
        var state = import.State;
        // Captain 2026-11-13 (the native form pattern): one grouped Form, the tabs as the
        // system segmented control in its first Section.
        var items = new List<SwiftView> { Views.Section(string.Empty, Tabs(import, state, style, text)) };
        if (state.Blocked)
            items.Add(Views.Section(string.Empty, NativeForm.Notice(style, text("Import_ProfileNotFound"),
                "native.import.youtube.blocked", error: true)));
        else
            items.AddRange(state.Tab switch
            {
                YouTubeImportTab.Channels => Channels(import, state, style, text, actions),
                YouTubeImportTab.SingleVideo => SingleVideo(import, state, style, text, actions),
                _ => History(import, state, style, text, actions),
            });
        var page = NativeForm.Page(style, items, ContentId, ScrollId);
        return Views.Toolbar(page, Toolbar(import, state, style, text, actions));
    }

    /// <summary>
    /// Source PageHeader: Add Channel and Refresh, as titled toolbar icons at every width (the
    /// browse pages' Add, departure 69).
    /// </summary>
    private static SwiftView[] Toolbar(YouTubeImportCoordinator import, YouTubeImportState state,
        SourceUiStyle style, Func<string, string> text, YouTubeImportActions actions)
    {
        var enabled = !state.Blocked;
        var items = new List<SwiftView>();
        var refresh = Views.Button(Views.Label(text("Import_Refresh"), "arrow.triangle.2.circlepath"),
                () => _ = import.RefreshImportsAsync())
            .WithAccessibilityIdentifier("native.import.youtube.menu.refresh");
        refresh.IsEnabled = enabled;
        items.Add(refresh);
        if (actions.AddChannel is { } addChannel)
        {
            var add = Views.Button(Views.Label(text("Import_AddChannel"), "plus"), addChannel)
                .WithAccessibilityIdentifier("native.import.youtube.add-channel");
            add.IsEnabled = enabled;
            items.Add(add);
        }
        return items.ToArray();
    }

    /// <summary>Source: the tab group (selected filled); the system segmented control.</summary>
    private static SwiftView Tabs(YouTubeImportCoordinator import, YouTubeImportState state,
        SourceUiStyle style, Func<string, string> text) =>
        Views.Picker(text("Import_MyChannels"),
                [
                    new SwiftPickerOption(nameof(YouTubeImportTab.Channels), text("Import_MyChannels")),
                    new SwiftPickerOption(nameof(YouTubeImportTab.SingleVideo), text("Import_SingleVideo")),
                    new SwiftPickerOption(nameof(YouTubeImportTab.History), text("Import_History")),
                ],
                state.Tab.ToString(),
                value => import.SwitchTab(Enum.Parse<YouTubeImportTab>(value)))
            .WithPickerStyle(SwiftPickerStyle.Segmented)
            .WithAccessibilityIdentifier("native.import.youtube.tabs");

    // ---- My Channels (source MediaImport.razor:40-100) ----

    private static IEnumerable<SwiftView> Channels(YouTubeImportCoordinator import,
        YouTubeImportState state, SourceUiStyle style, Func<string, string> text,
        YouTubeImportActions actions)
    {
        if (state.IsLoadingChannels)
        {
            yield return Views.Section(string.Empty, Spinner(style, text, "native.import.youtube.channels.loading"));
            yield break;
        }
        if (state.Channels.IsDefaultOrEmpty)
        {
            var rows = new List<SwiftView> { Empty(style, "play.rectangle", text("Import_NoChannelsYet"),
                "native.import.youtube.channels.empty") };
            if (actions.AddChannel is { } addChannel)
                rows.Add(NativeForm.Action(style, text("Import_AddFirstChannel"), "plus.circle",
                    addChannel, "native.import.youtube.channels.add-first"));
            yield return Views.Section(string.Empty, rows.ToArray());
            yield break;
        }
        yield return Views.Section(text("Import_MyChannels"),
            state.Channels.Select(channel => ChannelRow(import, channel, style, text, actions)).ToArray());
    }

    private static SwiftView ChannelRow(YouTubeImportCoordinator import, YouTubeChannelRow channel,
        SourceUiStyle style, Func<string, string> text, YouTubeImportActions actions)
    {
        var id = $"native.import.youtube.channel.{channel.Id}";
        var title = channel.ChannelName ?? channel.ChannelHandle ?? text("YouTubeImport_UnnamedChannel");
        var details = new List<string>();
        if (!string.IsNullOrEmpty(channel.ChannelHandle))
            details.Add(channel.ChannelHandle);
        if (!string.IsNullOrEmpty(channel.Language))
            details.Add(channel.Language);
        var checkedAt = channel.LastCheckedAt is { } last
            ? last.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)
            : text("Import_Never");
        details.Add($"{text("Import_LastChecked")} {checkedAt}");
        var column = Views.VStack(
                style.Text(Views.Text(title), SourceTextRole.Body1Strong).WithLineLimit(1),
                Caption(style, string.Join(" • ", details)))
            .WithFlexibleWidth();
        column.Spacing = 2;
        var icon = Views.Image("play.rectangle.fill").WithFixedSymbolSize(24)
            .WithForegroundColor(YouTubeRed.Light, YouTubeRed.Dark);
        var label = Views.HStack(icon, column).WithFlexibleWidth();
        label.Spacing = SourceUiLayout.ItemGap + 4;
        // Plain style: the channel opens from its text, the switch stays its own target.
        var open = Views.Button(label, () => actions.EditChannel?.Invoke(channel.Id))
            .WithButtonStyle(SwiftButtonStyle.Plain)
            .WithFlexibleWidth()
            .WithAccessibilityLabel(title)
            .WithAccessibilityIdentifier($"{id}.open");
        // Source: a bare switch whose title says what it does next (its accessible name here).
        var monitor = Views.Toggle(text(channel.IsActive
                    ? "Import_PauseMonitoring" : "Import_ResumeMonitoring"), channel.IsActive,
                isOn => _ = import.ToggleChannelActiveAsync(channel.Id))
            .WithLabelsHidden()
            .WithTintColor(style.Appearance.Primary.Light, style.Appearance.Primary.Dark)
            .WithAccessibilityIdentifier($"{id}.active");
        // The switch waits while its change is saved.
        monitor.IsEnabled = !channel.IsSaving;
        var row = Views.HStack(open, monitor).WithFlexibleWidth();
        row.Spacing = SourceUiLayout.ItemGap;
        return row.WithAccessibilityIdentifier(id);
    }

    // ---- Single Video (source MediaImport.razor:103-206) ----

    private static IEnumerable<SwiftView> SingleVideo(YouTubeImportCoordinator import,
        YouTubeImportState state, SourceUiStyle style, Func<string, string> text,
        YouTubeImportActions actions)
    {
        // Step 1: the link and Fetch.
        SwiftView? fetch = null;
        var url = (Views.TextField("https://www.youtube.com/watch?v=...", state.VideoUrl,
                    value =>
                    {
                        import.SetVideoUrl(value);
                        if (fetch is not null)
                            SetAvailability(fetch, style, import.CanFetch);
                    })
                .OnSubmit(() => _ = import.FetchTranscriptsAsync()))
            .WithAccessibilityLabel(text("Import_YouTubeURL"))
            .WithAccessibilityIdentifier("native.import.youtube.url");
        var fetchRow = new List<SwiftView> { url };
        fetch = NativeForm.Action(style, text("Import_Fetch"), "arrow.down.circle",
            () => _ = import.FetchTranscriptsAsync(), "native.import.youtube.fetch");
        SetAvailability(fetch, style, state.CanFetch);
        fetchRow.Add(fetch);
        if (state.IsLoadingTranscripts)
            fetchRow.Add(Views.IndeterminateProgress(text("Import_Fetching")));
        yield return Views.Section(text("Import_YouTubeURL"), fetchRow.ToArray());

        // Step 2: the transcript.
        if (state.HasTracks)
        {
            var children = new List<SwiftView>();
            if (state.Tracks.Length > 1)
            {
                var options = state.Tracks.Select(track => new SwiftPickerOption(
                    track.Index.ToString(CultureInfo.InvariantCulture),
                    track.IsAutoGenerated
                        ? $"{track.LanguageName} {text("YouTubeImport_AutoShort")}"
                        : track.LanguageName)).ToArray();
                children.Add(NativeForm.Choice(style, text("Import_TranscriptLanguage"), options,
                    Math.Max(state.SelectedTrack, 0).ToString(CultureInfo.InvariantCulture),
                    "native.import.youtube.track", value =>
                    {
                        _ = import.SelectTrackAsync(int.Parse(value, CultureInfo.InvariantCulture));
                        return true;
                    }));
            }
            else
            {
                var only = state.Tracks[0];
                children.Add(NativeForm.Value(text("YouTubeImport_LanguageLabel").TrimEnd(':', ' '),
                    only.IsAutoGenerated
                        ? $"{only.LanguageName} {text("YouTubeImport_AutoGenerated")}"
                        : only.LanguageName,
                    "native.import.youtube.track.single"));
            }

            if (state.HasTranscript)
            {
                children.Add(NativeForm.Editor(style, text("Import_Transcript"), state.TranscriptText,
                    TranscriptId, import.SetTranscriptText, rows: TranscriptRows));
                var polishLabel = state.IsPolishing
                    ? Views.HStack(Views.IndeterminateProgress(text("Common_Loading")),
                        Views.Text(text("Import_PolishWithAI")))
                    : Views.Label(text("Import_PolishWithAI"), "sparkles");
                if (state.IsPolishing)
                    polishLabel.Spacing = SourceUiLayout.ItemGap;
                var polish = NativeForm.Action(style, Views.Button(polishLabel, () => _ = import.PolishAsync())
                    .WithAccessibilityLabel(text("Import_PolishWithAI"))
                    .WithAccessibilityIdentifier("native.import.youtube.polish"));
                polish.IsEnabled = !state.IsPolishing && !state.IsSaving;
                children.Add(polish);
                var saveLabel = state.IsSaving
                    ? Views.HStack(Views.IndeterminateProgress(text("Import_Saving")),
                        Views.Text(text("Import_SaveAsResource")))
                    : Views.Label(text("Import_SaveAsResource"), "square.and.arrow.down");
                if (state.IsSaving)
                    saveLabel.Spacing = SourceUiLayout.ItemGap;
                var save = NativeForm.Action(style, Views.Button(saveLabel, () => _ = import.SaveAsResourceAsync())
                    .WithAccessibilityLabel(text("Import_SaveAsResource"))
                    .WithAccessibilityIdentifier("native.import.youtube.save"));
                SetAvailability(save, style, !state.IsSaving);
                children.Add(save);
            }
            else if (state.IsLoadingTranscript)
                children.Add(Views.IndeterminateProgress(text("Import_DownloadingTranscript"))
                    .WithAccessibilityIdentifier("native.import.youtube.downloading"));
            yield return Views.Section(text("Import_Transcript"), children.ToArray());
        }

        // Success result.
        if (state.SavedResourceId is { } saved)
            yield return Views.Section(string.Empty,
                Views.Label(text("Import_ResourceSaved"), "checkmark.circle.fill")
                    .WithForegroundColor(style.Appearance.Success.Light, style.Appearance.Success.Dark)
                    .WithAccessibilityIdentifier("native.import.youtube.saved"),
                NativeForm.Action(style, text("Import_ViewResource"), "book",
                    () => actions.ViewResource(saved), "native.import.youtube.saved.view"),
                NativeForm.Action(style, text("Import_ImportAnother"), "arrow.clockwise",
                    import.Reset, "native.import.youtube.saved.another"));

        // Error.
        if (state.Error is { } error)
            yield return Views.Section(string.Empty, NativeForm.Notice(style, error.Format(text),
                "native.import.youtube.error", error: true));
    }

    // ---- Import History (source MediaImport.razor:209-272) ----

    private static IEnumerable<SwiftView> History(YouTubeImportCoordinator import,
        YouTubeImportState state, SourceUiStyle style, Func<string, string> text,
        YouTubeImportActions actions)
    {
        if (state.IsLoadingImports)
        {
            yield return Views.Section(string.Empty, Spinner(style, text, "native.import.youtube.history.loading"));
            yield break;
        }
        if (state.ImportCount == 0)
        {
            yield return Views.Section(string.Empty, Empty(style, "clock.arrow.circlepath",
                text("Import_NoHistoryYet"), "native.import.youtube.history.empty"));
            yield break;
        }
        // Each import is a Form row (the Form draws only the rows on screen).
        var rows = new List<SwiftView>
        {
            Caption(style, Format(text("Import_ShowingCount"),
                    state.DisplayedImports.Length, state.ImportCount))
                .WithAccessibilityIdentifier("native.import.youtube.history.count")
        };
        rows.AddRange(state.DisplayedImports.Select(row => ImportRow(import, state, row, style, text, actions)));
        if (state.HasMoreImports)
            rows.Add(NativeForm.Action(style, text("Import_ShowMore"), "chevron.down",
                import.ShowMoreImports, "native.import.youtube.history.more"));
        yield return Views.Section(text("Import_History"), rows.ToArray());
    }

    private static string ImportRowId(string importId) => $"native.import.youtube.import.{importId}";

    /// <summary>
    /// Source md breakpoint: from 768 points a row has its channel beside the title, and a row
    /// with Retry is one line; under it there is no channel and Retry is on a second line.
    /// </summary>
    private static bool ShowsChannel(SourceUiStyle style) => style.ViewportWidth >= 768;

    /// <summary>
    /// The page's width changed with the page open. The transcript editor's least height is
    /// in lines of the input font, which has another size above 768 points; the fonts follow
    /// the width in place (SourceUiStyle.RefreshTypography), and this height is no font, so the
    /// mounted editor under <paramref name="mounted"/> is given this width's here (issue 430:
    /// a width change no longer draws the page again). With the import rows (ViewportChanged)
    /// this is all of the page that the width shapes.
    /// </summary>
    internal static void WidthChanged(SwiftView mounted, SourceUiStyle style)
    {
        if (mounted.AccessibilityIdentifier == TranscriptId)
        {
            var height = NativeForm.EditorMinimumHeight(style, TranscriptRows);
            if (mounted.MinimumHeight is not { } current || Math.Abs(current - height) >= 0.01)
                mounted.WithMinimumHeight(height);
            return;
        }
        foreach (var child in mounted.Children)
            WidthChanged(child, style);
    }

    /// <summary>
    /// The page's width crossed 768 points with the page open (an iPhone turned, an iPad's window
    /// resized): each import's row under <paramref name="mounted"/> that has the other width's
    /// shape is replaced, at its place in its Section, by one built for this width from
    /// <paramref name="state"/> (so a running retry and what a tap opens are as a fresh draw
    /// would have them). Every row changes at that width, not only one with Retry: the channel
    /// is in each row from 768 points and in none under it, which is also how a mounted row's
    /// shape is told. Nothing else on the page is drawn again, so the Form keeps its scroll
    /// position (issue 352: the shape was chosen only when the row was built; the channel page's
    /// rows do the same since issue 308, YouTubeChannelView.ViewportChanged).
    /// </summary>
    internal static void ViewportChanged(SwiftView mounted, YouTubeImportCoordinator import,
        YouTubeImportState state, SourceUiStyle style, Func<string, string> text,
        YouTubeImportActions actions)
    {
        // Any other tab has no import rows; rows still mounted from an earlier state are
        // replaced by the redraw that state change asked for.
        if (state.Blocked || state.Tab != YouTubeImportTab.History || state.IsLoadingImports
            || state.DisplayedImports.IsDefaultOrEmpty)
            return;
        var imports = new Dictionary<string, YouTubeImportRow>(StringComparer.Ordinal);
        foreach (var row in state.DisplayedImports)
            imports[ImportRowId(row.Id)] = row;
        var showsChannel = ShowsChannel(style);
        Reshape(mounted);

        void Reshape(SwiftView view)
        {
            for (var index = 0; index < view.Children.Count; index++)
            {
                var child = view.Children[index];
                if (child.AccessibilityIdentifier is not { } id || !imports.TryGetValue(id, out var row))
                {
                    Reshape(child);
                    continue;
                }
                if (Has(child, $"{id}.channel") == showsChannel)
                    continue;
                view.RemoveAt(index);
                child.Dispose();
                view.Insert(index, ImportRow(import, state, row, style, text, actions));
            }
        }

        static bool Has(SwiftView view, string id)
        {
            if (view.AccessibilityIdentifier == id)
                return true;
            foreach (var child in view.Children)
                if (Has(child, id))
                    return true;
            return false;
        }
    }

    private static SwiftView ImportRow(YouTubeImportCoordinator import, YouTubeImportState state,
        YouTubeImportRow row, SourceUiStyle style, Func<string, string> text,
        YouTubeImportActions actions)
    {
        var id = ImportRowId(row.Id);
        var title = row.VideoTitle ?? text("YouTubeImport_Untitled");
        var titleText = style.Text(Views.Text(title), SourceTextRole.Body1Strong).WithLineLimit(1);
        var open = Views.Button(titleText, () =>
            {
                if (import.OpenImport(row.Id) is { } resource)
                    actions.ViewResource(resource);
            })
            .WithButtonStyle(SwiftButtonStyle.Plain)
            .WithFlexibleWidth()
            .WithAccessibilityLabel(title)
            .WithAccessibilityIdentifier($"{id}.open");
        // Source title attribute: the failure's message, or the stuck hint.
        if (row.IsFailed && !string.IsNullOrEmpty(row.ErrorMessage))
            open.WithAccessibilityLabel($"{title}. {row.ErrorMessage}");
        else if (row.IsStuck)
            open.WithAccessibilityLabel($"{title}. {text("YouTubeImport_StuckHint")}");

        var cells = new List<SwiftView> { StatusBadge(row.Status, style, text, $"{id}.status"), open };
        // The badge, the date and Retry keep their own width, so only the title can give way.
        // On an iPhone a row with Retry has no room for all four: drawn at 330 points (a
        // 402-point page's row), a stuck import's title had 4 points at the default text size,
        // and at the largest the row was 356 points wide, past its edges (issue 292). There the
        // date and Retry go on a second line, at the trailing edge, and the title has the first
        // line beside the badge.
        var second = row.CanRetry && !ShowsChannel(style) ? new List<SwiftView>() : null;
        var trailing = second ?? cells;
        // Source: the channel column shows from the md breakpoint up (d-none d-md-inline).
        if (ShowsChannel(style))
            cells.Add(Caption(style, row.IsManual ? text("Import_ManualImport")
                    : row.ChannelName ?? text("YouTubeImport_ChannelFallback"))
                .WithLineLimit(1)
                .WithAccessibilityIdentifier($"{id}.channel"));
        if (row.CreatedAt is { } created)
            // Its own width, like the badge (StatusBadge): at the largest app text size the date
            // is wider than its share of an iPhone's row and broke after the month. The issue 277
            // view case fails without this: a running import's row on one line (badge, title,
            // date) is 44 points high instead of 40 at the largest text size, 330 and 303 points
            // wide, in English and Korean, and a completed one's 44 instead of 27 at 303 (5 of
            // the case's 100 drawings with a date, issue 413).
            trailing.Add(Caption(style, created.ToLocalTime().ToString("d", CultureInfo.CurrentCulture))
                .WithFixedSize()
                .WithAccessibilityIdentifier($"{id}.date"));
        if (row.CanRetry)
        {
            var retrying = state.RetryingImportId == row.Id;
            var label = Views.HStack();
            if (retrying)
                label.Add(Views.IndeterminateProgress(text("Common_Loading")));
            label.Add(Views.Image("arrow.clockwise"));
            label.Add(Views.Text(text("Import_Retry")));
            label.Spacing = 4;
            var retry = OutlineWarningButton(label, () => _ = import.RetryImportAsync(row.Id), style)
                .WithAccessibilityLabel(text("Import_Retry"))
                .WithAccessibilityIdentifier($"{id}.retry");
            retry.IsEnabled = state.RetryingImportId is null;
            trailing.Add(retry);
        }
        var line = Views.HStack(cells.ToArray()).WithFlexibleWidth();
        line.Spacing = SourceUiLayout.ItemGap + 4;
        if (second is null)
            return line.WithAccessibilityIdentifier(id);
        var under = Views.HStack(second.ToArray())
            .WithFlexibleWidth(alignment: SwiftHorizontalAlignment.Trailing);
        under.Spacing = SourceUiLayout.ItemGap + 4;
        var lines = Views.VStack(line, under).WithFlexibleWidth();
        lines.Spacing = SourceUiLayout.ItemGap;
        return lines.WithAccessibilityIdentifier(id);
    }

    /// <summary>
    /// Source btn btn-sm btn-outline-warning: no fill, a warning border and text. The fill stays
    /// unset (the bridge's surface colors are opaque #RRGGBB only). Fixed-size, like the badge
    /// beside it (StatusBadge says why). No drawn row needs that (issue 413): with the fixed
    /// size off, none of the issue 277 view case's 80 drawings of a row with Retry wraps (40 of
    /// the import row, 40 of the channel's video row: English and Korean, the default and the
    /// largest text size, rows of 303, 330 and 402 points on a phone, where Retry is on the
    /// second line, and of 696 and 951 from 768 points, where it is one of five cells; the
    /// channel's also in the room an iPhone's switch leaves). It is kept for the widths not
    /// drawn, as the source .btn does not wrap. Its text is the source .btn's: 14px times the app's text
    /// size (app.css:569). The role is on the whole label, as on the app's other small buttons
    /// (SourceUiStyle.SourceButton), so the icon follows the text size with the words. Without it
    /// the label drew in the system font, the same at every app text size: 70 by 28 points at
    /// the default and at the largest (issue 354, drawn in the native view tests).
    /// Its side padding and its height follow the page's width, as the source's phone rules do
    /// (app.css, up to 767.98px: .btn has 16px each side, .btn-sm a minimum height of 36px): at
    /// 8 points each side and no minimum at every width it was 75 by 31 points on an iPhone at
    /// the default text size (issue 421). Both pages build the row again when the width
    /// crosses 768 points (ViewportChanged), so an open row's Retry follows.
    /// </summary>
    internal static SwiftView OutlineWarningButton(SwiftView label, Action action, SourceUiStyle style)
    {
        var side = style.Appearance.BootstrapSmallButtonHorizontalPadding(style.ViewportWidth);
        style.Text(label, SourceTextRole.Button)
            .WithForegroundColor(WarningOutline.Light, WarningOutline.Dark)
            .WithPadding(4, side, 4, side);
        var button = Views.Button(label, action)
            .WithButtonStyle(SwiftButtonStyle.Plain)
            .WithButtonAppearance(null, null,
                style.Appearance.Warning.Light, style.Appearance.Warning.Dark, 6);
        if (SourceUiAppearance.BootstrapSmallButtonMinimumHeight(style.ViewportWidth) is { } minimum)
        {
            label.WithMinimumHeight(minimum);
            button.WithMinimumHeight(minimum);
        }
        return button.WithFixedSize();
    }

    /// <summary>Source RenderStatusBadge: the status's color, icon and text, with a spinner while it runs.</summary>
    private static SwiftView StatusBadge(VideoImportStatus status, SourceUiStyle style,
        Func<string, string> text, string id)
    {
        var (fill, foreground, symbol, label) = status switch
        {
            VideoImportStatus.Pending => (style.Appearance.Warning, DarkBadgeText, "hourglass", text("Import_Pending")),
            VideoImportStatus.FetchingTranscript => (InfoBadge, DarkBadgeText, "arrow.down.circle", text("Import_Fetching")),
            VideoImportStatus.CleaningTranscript => (InfoBadge, DarkBadgeText, "sparkles", text("Import_Cleaning")),
            VideoImportStatus.GeneratingVocabulary => (InfoBadge, DarkBadgeText, "doc.text", text("Import_Generating")),
            VideoImportStatus.SavingResource => (InfoBadge, DarkBadgeText, "square.and.arrow.down", text("Import_Saving")),
            VideoImportStatus.Completed => (style.Appearance.Success, LightBadgeText, "checkmark.circle", text("Import_Completed")),
            VideoImportStatus.Failed => (style.Appearance.Danger, LightBadgeText, "xmark.circle", text("Import_Failed")),
            _ => (style.Appearance.BootstrapSecondary, LightBadgeText, "questionmark.circle", text("Unknown"))
        };
        // The badge's text colour goes on the words themselves and on the badge: style.Text gives
        // a text its own colour (the page's), and the colour nearest a text is the one drawn, so
        // set on the badge alone it reached only the icon (issue 420).
        var content = Views.HStack(Views.Image(symbol),
            style.Text(Views.Text(label), SourceTextRole.BadgeSmall)
                .WithForegroundColor(foreground.Light, foreground.Dark));
        content.Spacing = 3;
        if (status >= VideoImportStatus.FetchingTranscript && status < VideoImportStatus.Completed)
            content.Add(Views.IndeterminateProgress(label).WithTintColor(foreground.Light, foreground.Dark));
        // Source .badge is white-space: nowrap, so the badge is fixed-size and the title, limited
        // to one line, truncates. A row offers each item an equal share of its width first (73
        // points of an iPhone's row of four), and an item that can wrap takes no more: "Failed"
        // fits in that, "Generating..." with its spinner does not and broke at every letter
        // (issue 277, drawn in the native view tests). Since issue 292 a row with Retry keeps
        // only the badge and the title on its first line, so that row no longer shows it. The
        // rows that do are the one-line ones (badge, title, date): without this, 5 of the issue
        // 277 view case's 100 import rows wrap (issue 413), a running import's at the default
        // text size in a 303-point row (44 points high instead of 40) and at the largest in 303
        // and 330 (up to 68), and a completed one's at the largest in 303 (32 instead of 27).
        return content
            .WithPadding(4, 8, 4, 8)
            .WithRoundedSurface(fill.Light, fill.Dark, 6)
            .WithForegroundColor(foreground.Light, foreground.Dark)
            .WithFixedSize()
            .WithAccessibilityLabel(label)
            .WithAccessibilityIdentifier(id);
    }

    // ---- Messages ----

    /// <summary>
    /// The page's messages, pinned over its top (source toasts are fixed over the page): errors
    /// stay until dismissed or the next action, success and info toasts expire.
    /// </summary>
    internal static SwiftView? Messages(ImmutableArray<NativeMessage> messages, NativeMessage? toast,
        SourceUiStyle style, Func<string, string> text, Action dismissBanners, Action dismissToast)
    {
        var items = new List<SwiftView>();
        if (style.MessageBanners(messages, text,
                index => $"native.import.youtube.message.{index}", dismissBanners,
                "native.import.youtube.message.dismiss") is { } banners)
            items.Add(style.Card(banners.WithPadding(8), elevated: true, radius: 8));
        if (toast is not null)
            items.Add(style.MessageToast(toast, text, dismissToast));
        if (items.Count == 0)
            return null;
        var stack = Views.VStack(items.ToArray()).WithFlexibleWidth();
        stack.Spacing = SourceUiLayout.ItemGap;
        return stack;
    }

    // ---- Helpers ----

    /// <summary>A Form action row's availability (system rows dim by themselves).</summary>
    internal static void SetAvailability(SwiftView button, SourceUiStyle style, bool enabled)
    {
        if (button.IsEnabled != enabled)
            button.IsEnabled = enabled;
    }

    private static SwiftView Spinner(SourceUiStyle style, Func<string, string> text, string id) =>
        Views.IndeterminateProgress(text("Common_Loading"))
            .WithAccessibilityIdentifier(id);

    /// <summary>An empty tab: its symbol and message, centered in the row.</summary>
    private static SwiftView Empty(SourceUiStyle style, string symbol, string message, string id)
    {
        var color = style.Appearance.SecondaryText;
        var column = Views.VStack(
                Views.Image(symbol).WithFixedSymbolSize(40).WithForegroundColor(color.Light, color.Dark)
                    .WithFlexibleWidth(alignment: SwiftHorizontalAlignment.Center),
                style.Text(Views.Text(message), SourceTextRole.Body1, SourceTextTone.Secondary)
                    .WithFlexibleWidth(alignment: SwiftHorizontalAlignment.Center))
            .WithFlexibleWidth(alignment: SwiftHorizontalAlignment.Center)
            .WithPadding(24);
        column.Spacing = 12;
        return column.WithAccessibilityIdentifier(id);
    }

    private static SwiftView Caption(SourceUiStyle style, string value) =>
        style.Text(Views.Text(value), SourceTextRole.Caption1, SourceTextTone.Secondary);

    private static string Format(string template, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, template, values);
}
