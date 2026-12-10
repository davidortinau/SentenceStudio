using System.Globalization;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Native.Features.Import;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.iOS.Next;

/// <summary>
/// The Library's YouTube Import page (source Features/Import/YouTubeImportView) on the shared
/// <see cref="YouTubeImportCoordinator"/>: My Channels, Single Video and Import History as the
/// system segmented control in one grouped Form, Refresh and Add Channel in the toolbar.
/// </summary>
internal sealed class YouTubeImportComponent(NextApplicationController controller) : Component
{
    internal const string Prefix = "native.import.youtube";
    internal static readonly SourceColorPair YouTubeRed = new("#FF0000", "#FF0000");
    internal static readonly SourceColorPair InfoBadge = new("#0DCAF0", "#0DCAF0");
    internal static readonly SourceColorPair DarkBadgeText = new("#000000", "#000000");
    internal static readonly SourceColorPair LightBadgeText = new("#FFFFFF", "#FFFFFF");
    private static readonly SourceColorPair WarningOutline = new("#997404", "#FFDA6A");
    // Source: the URL field loses focus on Fetch, so the keyboard closes.
    private bool _urlFocused;

    // The released fixed font sizes follow Dynamic Type as @ScaledMetric(relativeTo: .body).
    private double _typeScale = 1;

    protected override Element Body()
    {
        _typeScale = ScaledMetric(1, TextStyle.Body);
        var text = NextApplicationController.Text;
        var import = controller.YouTubeImport;
        var sections = new List<Element>();
        var enabled = false;
        if (import is null)
            sections.Add(new Section(Prefix + ".loading.section")
            {
                Children = [new Progress(Prefix + ".loading") { Title = string.Empty, AccessibilityText = text("Common_Loading") }],
            });
        else
        {
            var state = import.State;
            enabled = !state.Blocked;
            if (Banners(import, text) is { } banners)
                sections.Add(banners);
            sections.Add(new Section(Prefix + ".tabs.section") { Children = [Tabs(import, state, text)] });
            if (state.Blocked)
                sections.Add(new Section(Prefix + ".blocked.section")
                {
                    Children = [controller.Style.Alert(Prefix + ".blocked", text("Import_ProfileNotFound"),
                        NativeMessageKind.Error, compact: true)],
                });
            else
                sections.AddRange(state.Tab switch
                {
                    YouTubeImportTab.Channels => Channels(import, state, text),
                    YouTubeImportTab.SingleVideo => SingleVideo(import, state, text),
                    _ => History(import, state, text),
                });
        }
        var page = new Form(Prefix + ".screen")
        {
            ScrollDismissesKeyboard = "interactively",
            Title = text("Import_YouTubeImport"),
            TitleDisplayMode = "inline",
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            RowBackgroundLight = AppColors.Card.Light,
            RowBackgroundDark = AppColors.Card.Dark,
            Children = [.. sections],
        };
        // Source PageHeader: Refresh and Add Channel as titled toolbar icons.
        var refresh = new ToolbarItem(Prefix + ".menu.refresh.item")
        {
            Placement = "primaryAction",
            Children = [new ActionButton(Prefix + ".menu.refresh")
            {
                Title = text("Import_Refresh"),
                Symbol = "arrow.triangle.2.circlepath",
                IsEnabled = enabled,
                Action = () => controller.RunYouTube(coordinator => coordinator.RefreshImportsAsync()),
            }],
        };
        var add = new ToolbarItem(Prefix + ".add-channel.item")
        {
            Placement = "primaryAction",
            Children = [new ActionButton(Prefix + ".add-channel")
            {
                Title = text("Import_AddChannel"),
                Symbol = "plus",
                IsEnabled = enabled,
                Action = () => controller.OpenYouTubeChannel(null),
            }],
        };
        return controller.Style.MessageToast(Prefix + ".toast", controller.YouTubeToast, controller.CloseYouTubeToast,
            new Toolbar(Prefix + ".toolbar") { Children = [page, refresh, add] });
    }

    // The selected tab's sections without the Form, tabs and toolbar, for a host page that draws them.
    internal IEnumerable<Section> TabSections(YouTubeImportCoordinator import)
    {
        var text = NextApplicationController.Text;
        var state = import.State;
        return state.Tab switch
        {
            YouTubeImportTab.Channels => Channels(import, state, text),
            YouTubeImportTab.SingleVideo => SingleVideo(import, state, text),
            _ => History(import, state, text),
        };
    }

    internal Section? MessageSection(YouTubeImportCoordinator import) =>
        Banners(import, NextApplicationController.Text);

    // Source Messages: errors and warnings on their alert surfaces with one Dismiss.
    private Section? Banners(YouTubeImportCoordinator import, Func<string, string> text) =>
        MessageBanners(controller, Prefix, import.Messages, () =>
        {
            import.DismissMessages();
            controller.RefreshYouTube();
        }, text);

    internal static Section? MessageBanners(NextApplicationController controller, string prefix,
        System.Collections.Immutable.ImmutableArray<NativeMessage> messages, Action dismiss, Func<string, string> text)
    {
        // Source SourceUiMessages.MessageBanners: kind icon, compact text, one xmark dismiss.
        return NextActivityParts.Banners(prefix + ".message.banners", prefix + ".message",
                NativeMessages.Banners(messages), controller.Style, dismiss, prefix + ".message.dismiss",
                text("Common_Close")) is { } banners
            ? new Section(prefix + ".messages") { Children = [banners] }
            : null;
    }

    // Source: the tab group (selected filled); the system segmented control.
    private static Picker Tabs(YouTubeImportCoordinator import, YouTubeImportState state, Func<string, string> text) =>
        new(Prefix + ".tabs")
        {
            SystemFont = true,
            Title = text("Import_MyChannels"),
            Style = "segmented",
            Options =
            [
                new PickerOption { Value = nameof(YouTubeImportTab.Channels), Title = text("Import_MyChannels") },
                new PickerOption { Value = nameof(YouTubeImportTab.SingleVideo), Title = text("Import_SingleVideo") },
                new PickerOption { Value = nameof(YouTubeImportTab.History), Title = text("Import_History") },
            ],
            Selection = state.Tab.ToString(),
            Changed = value => import.SwitchTab(Enum.Parse<YouTubeImportTab>(value)),
        };

    // ---------------------------------------------------------------- My Channels (MediaImport.razor:40-100)

    private IEnumerable<Section> Channels(YouTubeImportCoordinator import, YouTubeImportState state,
        Func<string, string> text)
    {
        if (state.IsLoadingChannels)
        {
            yield return new Section(Prefix + ".channels.loading.section")
            {
                Children = [new Progress(Prefix + ".channels.loading") { Title = string.Empty, AccessibilityText = text("Common_Loading") }],
            };
            yield break;
        }
        if (state.Channels.IsDefaultOrEmpty)
        {
            yield return new Section(Prefix + ".channels.empty.section")
            {
                Children =
                [
                    Empty("play.rectangle", text("Import_NoChannelsYet"), Prefix + ".channels.empty"),
                    new ActionButton(Prefix + ".channels.add-first")
                    {
                        Title = text("Import_AddFirstChannel"),
                        Symbol = "plus.circle",
                        Action = () => controller.OpenYouTubeChannel(null),
                    },
                ],
            };
            yield break;
        }
        yield return new Section(Prefix + ".channels")
        {
            HeaderColorLight = AppColors.Text.Light,
            HeaderColorDark = AppColors.Text.Dark,
            Title = text("Import_MyChannels"),
            Children = [.. state.Channels.Select(channel => ChannelRow(import, channel, text))],
        };
    }

    private Surface ChannelRow(YouTubeImportCoordinator import, YouTubeChannelRow channel, Func<string, string> text)
    {
        var style = controller.Style;
        var id = $"{Prefix}.channel.{channel.Id}";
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
        var open = new ActionButton(id + ".open")
        {
            Style = "plain",
            AccessibilityText = title,
            FlexibleWidth = true,
            FrameAlignment = "leading",
            Action = () => controller.OpenYouTubeChannel(channel.Id),
            Children = [new Surface(id + ".label")
            {
                Axis = "horizontal",
                Spacing = SourceUiLayout.ItemGap + 4,
                FlexibleWidth = true,
                FrameAlignment = "leading",
                Children =
                [
                    new Symbol(id + ".icon")
                    {
                        Name = "play.rectangle.fill",
                        Size = 24,
                        ColorLight = YouTubeRed.Light,
                        ColorDark = YouTubeRed.Dark,
                    },
                    new Surface(id + ".text")
                    {
                        Spacing = 2,
                        Alignment = "leading",
                        FlexibleWidth = true,
                        FrameAlignment = "leading",
                        Children =
                        [
                            style.Text(id + ".title", title, SourceTextRole.Body1Strong, lineLimit: 1),
                            Caption(id + ".details", string.Join(" • ", details)),
                        ],
                    },
                ],
            }],
        };
        // Source: a bare switch whose title says what it does next (its accessible name).
        var monitor = new Toggle(id + ".active")
        {
            SystemFont = true,
            TintLight = AppColors.Primary.Light,
            TintDark = AppColors.Primary.Dark,
            Title = text(channel.IsActive ? "Import_PauseMonitoring" : "Import_ResumeMonitoring"),
            LabelsHidden = true,
            IsOn = channel.IsActive,
            IsEnabled = !channel.IsSaving,
            FixedWidth = true,
            Changed = _ => controller.RunYouTube(coordinator => coordinator.ToggleChannelActiveAsync(channel.Id)),
        };
        return new Surface(id)
        {
            Axis = "horizontal",
            Spacing = SourceUiLayout.ItemGap,
            FlexibleWidth = true,
            Children = [open, monitor],
        };
    }

    // ---------------------------------------------------------------- Single Video (MediaImport.razor:103-206)

    private void Fetch()
    {
        _urlFocused = false;
        controller.RunYouTube(coordinator => coordinator.FetchTranscriptsAsync());
    }

    private IEnumerable<Section> SingleVideo(YouTubeImportCoordinator import, YouTubeImportState state,
        Func<string, string> text)
    {
        var style = controller.Style;
        var fetchRows = new List<Element>
        {
            new TextField(Prefix + ".url")
            {
                Placeholder = "https://www.youtube.com/watch?v=...",
                Value = state.VideoUrl,
                AccessibilityText = text("Import_YouTubeURL"),
                PlaceholderColorLight = AppColors.Tertiary.Light,
                PlaceholderColorDark = AppColors.Tertiary.Dark,
                Focused = _urlFocused,
                FocusChanged = focused =>
                {
                    if (_urlFocused == focused)
                        return;
                    _urlFocused = focused;
                    controller.RefreshYouTube();
                },
                Changed = value =>
                {
                    var could = import.CanFetch;
                    import.SetVideoUrl(value);
                    if (could != import.CanFetch)
                        controller.RefreshYouTube();
                },
                Submitted = _ => Fetch(),
            },
            new ActionButton(Prefix + ".fetch")
            {
                Title = text("Import_Fetch"),
                Symbol = "arrow.down.circle",
                IsEnabled = state.CanFetch,
                Action = Fetch,
            },
        };
        if (state.IsLoadingTranscripts)
            fetchRows.Add(new Progress(Prefix + ".fetching") { Title = string.Empty, AccessibilityText = text("Import_Fetching") });
        yield return new Section(Prefix + ".url.section") { HeaderColorLight = AppColors.Text.Light, HeaderColorDark = AppColors.Text.Dark, Title = text("Import_YouTubeURL"), Children = [.. fetchRows] };

        if (state.HasTracks)
        {
            var children = new List<Element>();
            if (state.Tracks.Length > 1)
                children.Add(new Picker(Prefix + ".track")
                {
                    SystemFont = true,
                    TintLight = AppColors.PrimaryText.Light,
                    TintDark = AppColors.PrimaryText.Dark,
                    Title = text("Import_TranscriptLanguage"),
                    Style = "menu",
                    IsEnabled = !state.IsLoadingTranscript && !state.IsSaving,
                    Options = [.. state.Tracks.Select(track => new PickerOption
                    {
                        Value = track.Index.ToString(CultureInfo.InvariantCulture),
                        Title = track.IsAutoGenerated
                            ? $"{track.LanguageName} {text("YouTubeImport_AutoShort")}"
                            : track.LanguageName,
                    })],
                    Selection = Math.Max(state.SelectedTrack, 0).ToString(CultureInfo.InvariantCulture),
                    Changed = value => controller.RunYouTube(coordinator =>
                        coordinator.SelectTrackAsync(int.Parse(value, CultureInfo.InvariantCulture))),
                });
            else
            {
                var only = state.Tracks[0];
                var language = only.IsAutoGenerated
                    ? $"{only.LanguageName} {text("YouTubeImport_AutoGenerated")}"
                    : only.LanguageName;
                children.Add(new LabeledContent(Prefix + ".track.single")
                {
                    Title = text("YouTubeImport_LanguageLabel").TrimEnd(':', ' '),
                    Children = [style.Text(Prefix + ".track.single.value", language, SourceTextRole.Body1,
                        NextTextTone.Secondary)],
                });
            }

            if (state.HasTranscript)
            {
                children.Add(style.Editor(Prefix + ".transcript", text("Import_Transcript"), state.TranscriptText,
                    import.SetTranscriptText, !state.IsPolishing && !state.IsSaving, 10));
                children.Add(new ActionButton(Prefix + ".polish")
                {
                    Title = text("Import_PolishWithAI"),
                    Symbol = "sparkles",
                    IsEnabled = !state.IsPolishing && !state.IsSaving,
                    Action = () => controller.RunYouTube(coordinator => coordinator.PolishAsync()),
                });
                if (state.IsPolishing)
                    children.Add(new Progress(Prefix + ".polishing") { Title = string.Empty, AccessibilityText = text("Common_Loading") });
                children.Add(new ActionButton(Prefix + ".save")
                {
                    Title = text("Import_SaveAsResource"),
                    Symbol = "square.and.arrow.down",
                    IsEnabled = !state.IsSaving && !state.IsPolishing,
                    Action = () => controller.RunYouTube(coordinator => coordinator.SaveAsResourceAsync()),
                });
                if (state.IsSaving)
                    children.Add(new Progress(Prefix + ".saving") { Title = string.Empty, AccessibilityText = text("Import_Saving") });
            }
            else if (state.IsLoadingTranscript)
                children.Add(new Progress(Prefix + ".downloading") { Title = text("Import_DownloadingTranscript") });
            yield return new Section(Prefix + ".transcript.section")
            {
                HeaderColorLight = AppColors.Text.Light,
                HeaderColorDark = AppColors.Text.Dark,
                Title = text("Import_Transcript"),
                Children = [.. children],
            };
        }

        if (state.SavedResourceId is { } saved)
            yield return new Section(Prefix + ".saved.section")
            {
                Children =
                [
                    new Surface(Prefix + ".saved")
                    {
                        Axis = "horizontal",
                        Spacing = 6,
                        Children =
                        [
                            new Symbol(Prefix + ".saved.symbol")
                            {
                                Name = "checkmark.circle.fill",
                                ColorLight = controller.Appearance.Success.Light,
                                ColorDark = controller.Appearance.Success.Dark,
                            },
                            style.Text(Prefix + ".saved.text", text("Import_ResourceSaved"), SourceTextRole.Body1,
                                color: controller.Appearance.Success),
                        ],
                    },
                    new ActionButton(Prefix + ".saved.view")
                    {
                        Title = text("Import_ViewResource"),
                        Symbol = "book",
                        Action = () => controller.ViewYouTubeResource(saved),
                    },
                    new ActionButton(Prefix + ".saved.another")
                    {
                        Title = text("Import_ImportAnother"),
                        Symbol = "arrow.clockwise",
                        Action = () =>
                        {
                            import.Reset();
                            controller.RefreshYouTube();
                        },
                    },
                ],
            };

        if (state.Error is { } error)
            yield return new Section(Prefix + ".error.section")
            {
                Children = [style.InlineMessage(Prefix + ".error", error.Format(text), NativeMessageKind.Error, text,
                    compact: true)],
            };
    }

    // ---------------------------------------------------------------- Import History (MediaImport.razor:209-272)

    private IEnumerable<Section> History(YouTubeImportCoordinator import, YouTubeImportState state,
        Func<string, string> text)
    {
        if (state.IsLoadingImports)
        {
            yield return new Section(Prefix + ".history.loading.section")
            {
                Children = [new Progress(Prefix + ".history.loading") { Title = string.Empty, AccessibilityText = text("Common_Loading") }],
            };
            yield break;
        }
        if (state.ImportCount == 0)
        {
            yield return new Section(Prefix + ".history.empty.section")
            {
                Children = [Empty("clock.arrow.circlepath", text("Import_NoHistoryYet"), Prefix + ".history.empty")],
            };
            yield break;
        }
        var rows = new List<Element>
        {
            Caption(Prefix + ".history.count", string.Format(CultureInfo.CurrentCulture, text("Import_ShowingCount"),
                state.DisplayedImports.Length, state.ImportCount)),
        };
        rows.AddRange(state.DisplayedImports.Select(Element (row) => ImportRow(import, state, row, text)));
        if (state.HasMoreImports)
            rows.Add(new ActionButton(Prefix + ".history.more")
            {
                Title = text("Import_ShowMore"),
                Symbol = "chevron.down",
                Action = () =>
                {
                    import.ShowMoreImports();
                    controller.RefreshYouTube();
                },
            });
        yield return new Section(Prefix + ".history") { HeaderColorLight = AppColors.Text.Light, HeaderColorDark = AppColors.Text.Dark, Title = text("Import_History"), Children = [.. rows] };
    }

    private Surface ImportRow(YouTubeImportCoordinator import, YouTubeImportState state, YouTubeImportRow row,
        Func<string, string> text)
    {
        var style = controller.Style;
        var id = $"{Prefix}.import.{row.Id}";
        var title = row.VideoTitle ?? text("YouTubeImport_Untitled");
        var accessible = row.IsFailed && !string.IsNullOrEmpty(row.ErrorMessage) ? $"{title}. {row.ErrorMessage}"
            : row.IsStuck ? $"{title}. {text("YouTubeImport_StuckHint")}" : title;
        var open = new ActionButton(id + ".open")
        {
            Style = "plain",
            AccessibilityText = accessible,
            FlexibleWidth = true,
            FrameAlignment = "leading",
            Action = () =>
            {
                if (import.OpenImport(row.Id) is { } resource)
                    controller.ViewYouTubeResource(resource);
            },
            Children = [style.Text(id + ".title", title, SourceTextRole.Body1Strong, lineLimit: 1)],
        };
        var first = new List<Element> { StatusBadge(row.Status, text, id + ".status"), open };
        // Source: on an iPhone a row with Retry puts the date and Retry on a second line.
        var second = new List<Element>();
        var trailing = row.CanRetry ? second : first;
        if (row.CreatedAt is { } created)
            trailing.Add(new Surface(id + ".date.box")
            {
                FixedWidth = true,
                Children = [Caption(id + ".date", created.ToLocalTime().ToString("d", CultureInfo.CurrentCulture))],
            });
        if (row.CanRetry)
        {
            var retrying = state.RetryingImportId == row.Id;
            if (retrying)
                second.Add(new Progress(id + ".retrying") { Title = string.Empty, AccessibilityText = text("Common_Loading") });
            second.Add(WarningButton(controller, _typeScale, id + ".retry", text("Import_Retry"), state.RetryingImportId is null,
                () => controller.RunYouTube(coordinator => coordinator.RetryImportAsync(row.Id))));
        }
        var line = new Surface(id + ".line")
        {
            Axis = "horizontal",
            Spacing = SourceUiLayout.ItemGap + 4,
            FlexibleWidth = true,
            Children = [.. first],
        };
        var lines = new List<Element> { line };
        if (second.Count > 0)
            lines.Add(new Surface(id + ".under")
            {
                Axis = "horizontal",
                Spacing = SourceUiLayout.ItemGap + 4,
                FlexibleWidth = true,
                FrameAlignment = "trailing",
                Children = [.. second],
            });
        return new Surface(id)
        {
            Spacing = SourceUiLayout.ItemGap,
            FlexibleWidth = true,
            Children = [.. lines],
        };
    }

    // Source btn btn-sm btn-outline-warning: no fill, a warning border and text, at its natural
    // width, with the source label's 4-pt gap between the icon and the title.
    internal static ActionButton WarningButton(NextApplicationController controller, double typeScale, string key, string title, bool enabled, Action action) => new(key)
    {
        Title = title,
        Symbol = "arrow.clockwise",
        Style = "bootstrap",
        FixedWidth = true,
        IconSpacing = 4,
        IsEnabled = enabled,
        Action = action,
        PaddingTop = 4,
        PaddingBottom = 4,
        PaddingLeading = 8,
        PaddingTrailing = 8,
        CornerRadius = controller.Appearance.BootstrapRadius,
        BorderLight = WarningOutline.Light,
        BorderDark = WarningOutline.Dark,
        BorderWidth = 1,
        ForegroundLight = WarningOutline.Light,
        ForegroundDark = WarningOutline.Dark,
        DisabledOpacity = 0.65,
        FontSize = 14 * controller.Appearance.Selection.FontScale * typeScale,
    };

    // Source RenderStatusBadge: the status's color, icon and text, with a spinner while it runs.
    private Surface StatusBadge(VideoImportStatus status, Func<string, string> text, string id)
    {
        var appearance = controller.Appearance;
        var (fill, ink, symbol, label) = status switch
        {
            VideoImportStatus.Pending => (appearance.Warning, DarkBadgeText, "hourglass", text("Import_Pending")),
            VideoImportStatus.FetchingTranscript => (InfoBadge, DarkBadgeText, "arrow.down.circle", text("Import_Fetching")),
            VideoImportStatus.CleaningTranscript => (InfoBadge, DarkBadgeText, "sparkles", text("Import_Cleaning")),
            VideoImportStatus.GeneratingVocabulary => (InfoBadge, DarkBadgeText, "doc.text", text("Import_Generating")),
            VideoImportStatus.SavingResource => (InfoBadge, DarkBadgeText, "square.and.arrow.down", text("Import_Saving")),
            VideoImportStatus.Completed => (appearance.Success, LightBadgeText, "checkmark.circle", text("Import_Completed")),
            VideoImportStatus.Failed => (appearance.Danger, LightBadgeText, "xmark.circle", text("Import_Failed")),
            _ => (appearance.BootstrapSecondary, LightBadgeText, "questionmark.circle", text("Unknown")),
        };
        var running = status >= VideoImportStatus.FetchingTranscript && status < VideoImportStatus.Completed;
        return Badge(controller, symbol, label, fill, ink, id, running);
    }

    internal static Surface Badge(NextApplicationController controller, string symbol, string label,
        SourceColorPair fill, SourceColorPair ink, string id, bool running = false)
    {
        var children = new List<Element>
        {
            new AppSymbol(id + ".symbol")
            {
                Name = symbol,
                ColorLight = ink.Light,
                ColorDark = ink.Dark,
                ImageScale = NextStyle.SourceImageScale,
            },
            controller.Style.Text(id + ".label", label, SourceTextRole.BadgeSmall, color: ink),
        };
        if (running)
            children.Add(new Progress(id + ".spinner")
            {
                Title = string.Empty,
                AccessibilityHidden = true,
                TintLight = ink.Light,
                TintDark = ink.Dark,
            });
        return new Surface(id)
        {
            Axis = "horizontal",
            Spacing = 3,
            FixedWidth = true,
            PaddingTop = 4,
            PaddingBottom = 4,
            PaddingLeading = 8,
            PaddingTrailing = 8,
            CornerRadius = 6,
            FillLight = fill.Light,
            FillDark = fill.Dark,
            AccessibilityText = label,
            Children = [.. children],
        };
    }

    // An empty tab: its symbol and message, centered in the row.
    private Surface Empty(string symbol, string message, string id) => new(id)
    {
        Spacing = 12,
        Alignment = "center",
        FlexibleWidth = true,
        FrameAlignment = "center",
        PaddingTop = 24,
        PaddingBottom = 24,
        PaddingLeading = 24,
        PaddingTrailing = 24,
        Children =
        [
            NextStyle.Glyph(id + ".symbol", symbol, AppColors.Secondary, 40),
            controller.Style.Text(id + ".message", message, SourceTextRole.Body1, NextTextTone.Secondary),
        ],
    };

    private StyledText Caption(string id, string value) =>
        controller.Style.Text(id, value, SourceTextRole.Caption1, NextTextTone.Secondary);
}
