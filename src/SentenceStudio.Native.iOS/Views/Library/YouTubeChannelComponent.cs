using System.Globalization;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Common;
using SentenceStudio.Native.Features.Import;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Views.Library;

/// <summary>
/// The YouTube channel add and edit page (source Features/Import/YouTubeChannelView) on the
/// shared <see cref="YouTubeChannelCoordinator"/>: the channel form, then (for a saved channel)
/// the video discovery section, with Save in the toolbar.
/// </summary>
internal sealed class YouTubeChannelComponent(AppController controller) : Component
{
    private const string Prefix = "native.import.youtube.channel";
    private const string NoLanguage = "native.no-language";
    private static readonly ColorPair WarningText = new("#664D03", "#FFDA6A");

    private double _typeScale = 1;

    protected override Element Body()
    {
        _typeScale = ScaledMetric(1, TextStyle.Body);
        var text = AppController.Text;
        var channel = controller.YouTubeChannel;
        var sections = new List<Element>();
        var showSave = false;
        if (channel is null || channel.State is { IsLoading: true } && !channel.State.Blocked)
            sections.Add(new Section(Prefix + ".loading.section")
            {
                Children = [new Progress(Prefix + ".loading") { Title = string.Empty, AccessibilityText = text("Common_Loading") }],
            });
        else
        {
            var state = channel.State;
            if (YouTubeImportComponent.MessageBanners(controller, YouTubeImportComponent.Prefix, channel.Messages, () =>
                {
                    channel.DismissMessages();
                    controller.RefreshYouTube();
                }, text) is { } banners)
                sections.Add(banners);
            if (state.Blocked)
                sections.Add(new Section(Prefix + ".blocked.section")
                {
                    Children = [controller.PageStyle.Alert(Prefix + ".blocked", text("Import_ProfileNotFound"),
                        NativeMessageKind.Error, compact: true)],
                });
            else
            {
                showSave = true;
                sections.Add(FormSection(channel, state, text));
                if (state.ShowsDiscovery)
                    sections.Add(Discovery(channel, state, text));
            }
        }
        var page = new Form(Prefix + ".screen")
        {
            ScrollDismissesKeyboard = "interactively",
            Title = controller.YouTubeChannelTitle,
            TitleDisplayMode = "inline",
            TabBarHidden = true, TabBarHiddenOnlyInCompactWidth = NativeDeviceIdiom.IsPhone,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            RowBackgroundLight = AppColors.Card.Light,
            RowBackgroundDark = AppColors.Card.Dark,
            Children = [.. sections],
        };
        var toolbar = new List<Element> { page };
        if (showSave && channel is not null)
        {
            var state = channel.State;
            toolbar.Add(new ToolbarItem(Prefix + ".save.item")
            {
                Placement = "primaryAction",
                Children = [new ActionButton(Prefix + ".save")
                {
                    Title = text(state.IsSaving ? "Import_Saving" : "ChannelDetail_SaveChannel"),
                    // Source: a plain toolbar button draws in the text ink, not the accent.
                    TintLight = AppColors.Text.Light,
                    TintDark = AppColors.Text.Dark,
                    IsEnabled = state.CanSave,
                    Action = () => controller.RunYouTubeChannel(coordinator => coordinator.SaveAsync()),
                }],
            });
        }
        return controller.PageStyle.MessageToast(Prefix + ".toast", controller.YouTubeChannelToast,
            controller.CloseYouTubeChannelToast, new Toolbar(Prefix + ".toolbar") { Children = [.. toolbar] });
    }

    private Section FormSection(YouTubeChannelCoordinator channel, YouTubeChannelState state, Func<string, string> text)
    {
        var editable = !state.IsSaving && !state.IsResolving;
        var label = $"{text("ChannelDetail_ChannelURL")} *";
        var rows = new List<Element>
        {
            new LabeledContent(Prefix + ".url.row")
            {
                Title = label,
                Children = [new TextField(Prefix + ".url")
                {
                    Placeholder = text("ChannelDetail_URLPlaceholder"),
                    Value = state.ChannelUrl,
                    AccessibilityText = label,
                    IsEnabled = editable,
                    PlaceholderColorLight = AppColors.Tertiary.Light,
                    PlaceholderColorDark = AppColors.Tertiary.Dark,
                    Changed = value =>
                    {
                        var could = channel.CanSave;
                        channel.SetChannelUrl(value);
                        if (could != channel.CanSave)
                            controller.RefreshYouTube();
                    },
                }],
            },
            Caption(Prefix + ".url.hint", text("ChannelDetail_EnterFullURL")),
        };
        // Source select: "-- Select Language --" (no language) and Constants.Languages; a stored
        // language outside the list is offered too, so it stays selected.
        var names = Constants.Languages.ToList();
        if (!string.IsNullOrWhiteSpace(state.Language) && !names.Contains(state.Language))
            names.Insert(0, state.Language);
        var languages = new List<PickerOption> { new() { Value = NoLanguage, Title = text("ChannelDetail_SelectLanguage") } };
        languages.AddRange(names.Select(name => new PickerOption { Value = name, Title = name }));
        rows.Add(new Picker(Prefix + ".language")
        {
            SystemFont = true,
            TintLight = AppColors.PrimaryText.Light,
            TintDark = AppColors.PrimaryText.Dark,
            Title = $"{text("ChannelDetail_Language")} *",
            Style = "menu",
            IsEnabled = editable,
            Options = [.. languages],
            Selection = string.IsNullOrWhiteSpace(state.Language) ? NoLanguage : state.Language,
            Changed = value => channel.SetLanguage(value == NoLanguage ? string.Empty : value),
        });
        rows.Add(new Picker(Prefix + ".interval")
        {
            SystemFont = true,
            TintLight = AppColors.PrimaryText.Light,
            TintDark = AppColors.PrimaryText.Dark,
            Title = text("ChannelDetail_CheckInterval"),
            Style = "menu",
            IsEnabled = editable,
            Options = [.. YouTubeChannelCoordinator.CheckIntervals.Select(hours => new PickerOption
            {
                Value = hours.ToString(CultureInfo.InvariantCulture),
                Title = text($"ChannelDetail_Every{hours}Hours"),
            })],
            Selection = state.CheckIntervalHours.ToString(CultureInfo.InvariantCulture),
            Changed = value => channel.SetCheckIntervalHours(int.Parse(value, CultureInfo.InvariantCulture)),
        });
        rows.Add(new Toggle(Prefix + ".active")
        {
            SystemFont = true,
            TintLight = AppColors.SwitchTrack.Light,
            TintDark = AppColors.SwitchTrack.Dark,
            Title = text("ChannelDetail_MonitorChannel"),
            IsOn = state.IsActive,
            IsEnabled = editable,
            Changed = channel.SetIsActive,
        });
        if (state.Error is { } error)
            rows.Add(controller.PageStyle.Alert(Prefix + ".error", error.Format(text), NativeMessageKind.Error, compact: true));
        if (state.IsResolving)
            rows.Add(new Progress(Prefix + ".resolving") { Title = text("ChannelDetail_ResolvingChannel") });
        if (state.IsSaving)
            rows.Add(new Progress(Prefix + ".saving") { Title = string.Empty, AccessibilityText = text("Import_Saving") });
        return new Section(Prefix + ".form") { Children = [.. rows] };
    }

    private Section Discovery(YouTubeChannelCoordinator channel, YouTubeChannelState state, Func<string, string> text)
    {
        var style = controller.PageStyle;
        var rows = new List<Element>
        {
            new ActionButton(Prefix + ".check")
            {
                Title = text(state.IsCheckingVideos ? "ChannelDetail_Checking" : "ChannelDetail_CheckForNewVideos"),
                Symbol = "arrow.triangle.2.circlepath",
                IsEnabled = !state.IsCheckingVideos && state.HasYouTubeChannelId,
                Action = () => controller.RunYouTubeChannel(coordinator => coordinator.CheckForNewVideosAsync()),
            },
        };
        if (state.IsCheckingVideos)
            rows.Add(new Progress(Prefix + ".checking") { Title = string.Empty, AccessibilityText = text("ChannelDetail_Checking") });
        if (!state.Videos.IsDefaultOrEmpty)
        {
            rows.Add(new ActionButton(Prefix + ".import")
            {
                Title = state.IsImportingVideos ? text("ChannelDetail_Importing")
                    : string.Format(CultureInfo.CurrentCulture, text("ChannelDetail_ImportSelected"),
                        state.SelectedVideoIds.Count),
                Symbol = "arrow.down.circle",
                IsEnabled = !state.IsImportingVideos && state.SelectedVideoIds.Count > 0,
                Action = () => controller.RunYouTubeChannel(coordinator => coordinator.ImportSelectedAsync()),
            });
            if (state.IsImportingVideos)
                rows.Add(new Progress(Prefix + ".importing") { Title = string.Empty, AccessibilityText = text("ChannelDetail_Importing") });
        }

        if (!state.HasYouTubeChannelId)
        {
            var unresolved = new List<Element>
            {
                new Surface(Prefix + ".unresolved.label")
                {
                    Axis = "horizontal",
                    Spacing = 6,
                    Children =
                    [
                        new Symbol(Prefix + ".unresolved.symbol")
                        {
                            Name = "exclamationmark.triangle",
                            ColorLight = WarningText.Light,
                            ColorDark = WarningText.Dark,
                        },
                        style.Text(Prefix + ".unresolved.text", text("ChannelDetail_ChannelIDNotResolved"),
                            TextRole.Body1Strong, color: WarningText),
                    ],
                },
            };
            if (!string.IsNullOrEmpty(state.ResolutionError))
                unresolved.Add(Caption(Prefix + ".unresolved.error", string.Format(CultureInfo.CurrentCulture,
                    text("YouTubeChannel_ErrorLabel"), state.ResolutionError)));
            rows.Add(new Surface(Prefix + ".unresolved")
            {
                Spacing = 4,
                Alignment = "leading",
                FlexibleWidth = true,
                FrameAlignment = "leading",
                Children = [.. unresolved],
            });
            rows.Add(new ActionButton(Prefix + ".retry-resolve")
            {
                Title = text(state.IsRetryingResolve ? "ChannelDetail_Resolving" : "ChannelDetail_RetryResolve"),
                Symbol = "arrow.clockwise",
                IsEnabled = !state.IsRetryingResolve,
                Action = () => controller.RunYouTubeChannel(coordinator => coordinator.RetryResolveAsync()),
            });
        }
        else if (!state.Videos.IsDefaultOrEmpty)
        {
            rows.Add(new Surface(Prefix + ".videos.header")
            {
                Axis = "horizontal",
                Spacing = 8,
                FlexibleWidth = true,
                Children =
                [
                    Caption(Prefix + ".videos.count", string.Format(CultureInfo.CurrentCulture,
                        text("ChannelDetail_VideosFound"), state.Videos.Length)),
                    new Spacer(Prefix + ".videos.spacer"),
                    // Source NativeForm.Bordered: the system bordered style with the accent tint. The label and
                    // border are text on the card, so the readable primary: the fill primary of dark Sketchy and
                    // Flatly is nearly the card.
                    new ActionButton(Prefix + ".select-all")
                    {
                        Title = text(state.AllNewSelected ? "ChannelDetail_SelectNone" : "ChannelDetail_SelectAllNew"),
                        Style = "bordered",
                        FixedWidth = true,
                        TintLight = AppColors.PrimaryText.Light,
                        TintDark = AppColors.PrimaryText.Dark,
                        IsEnabled = !state.IsImportingVideos,
                        Action = () => channel.ToggleSelectAll(),
                    },
                ],
            });
            for (var index = 0; index < state.Videos.Length; index++)
                rows.Add(VideoRow(channel, state, state.Videos[index], index, text));
        }
        else if (state.HasCheckedVideos)
            rows.Add(Caption(Prefix + ".no-videos", text("ChannelDetail_NoVideosFound")));

        if (state.DiscoveryError is { } discovery)
            rows.Add(style.Alert(Prefix + ".discovery-error", discovery.Format(text), NativeMessageKind.Error, compact: true));
        return new Section(Prefix + ".discovery") { HeaderColorLight = AppColors.Text.Light, HeaderColorDark = AppColors.Text.Dark, Title = text("ChannelDetail_DiscoverVideos"), Children = [.. rows] };
    }

    private Surface VideoRow(YouTubeChannelCoordinator channel, YouTubeChannelState state, YouTubeDiscoveredVideo video,
        int index, Func<string, string> text)
    {
        var style = controller.PageStyle;
        var appearance = controller.Appearance;
        var id = $"{Prefix}.video.{index}";
        // Source (Features/Import/YouTubeChannelView.cs:252-345): a switch with its label hidden,
        // then the one-line title; the badge, or Failed and Retry, follow. On an iPhone a failed
        // video's badge and Retry go on a second line at the trailing edge.
        var cells = new List<Element>
        {
            new Toggle(id + ".select")
            {
                SystemFont = true,
                TintLight = AppColors.SwitchTrack.Light,
                TintDark = AppColors.SwitchTrack.Dark,
                Title = video.Title,
                LabelsHidden = true,
                FixedWidth = true,
                IsOn = state.SelectedVideoIds.Contains(video.VideoId),
                IsEnabled = video.CanSelect && !state.IsImportingVideos,
                Changed = _ => channel.ToggleVideo(video.VideoId),
            },
            new Surface(id + ".title.box")
            {
                FlexibleWidth = true,
                FrameAlignment = "leading",
                Alignment = "leading",
                Children = [style.Text(id + ".title", video.Title, TextRole.Body2, lineLimit: 1)],
            },
        };
        var second = video.IsFailed && style.ViewportWidth < 768 ? new List<Element>() : null;
        var trailing = second ?? cells;
        if (video.IsCompleted)
            cells.Add(YouTubeImportComponent.Badge(controller, "checkmark.circle", text("ChannelDetail_Imported"),
                appearance.Success, appearance.OnSuccess, id + ".badge"));
        else if (video.IsFailed)
        {
            trailing.Add(YouTubeImportComponent.Badge(controller, "xmark.circle", text("Import_Failed"),
                appearance.Danger, appearance.OnDanger, id + ".badge"));
            if (state.RetryingVideoId == video.VideoId)
                trailing.Add(new Progress(id + ".retrying") { Title = string.Empty, AccessibilityText = text("Common_Loading") });
            trailing.Add(YouTubeImportComponent.WarningButton(controller, _typeScale, id + ".retry", text("Import_Retry"),
                !state.IsRetryingImport,
                () => controller.RunYouTubeChannel(coordinator => coordinator.RetryFailedVideoAsync(video.VideoId))));
        }
        else if (video.IsInProgress)
            cells.Add(YouTubeImportComponent.Badge(controller, "hourglass", text("ChannelDetail_Importing"),
                YouTubeImportComponent.InfoBadge, YouTubeImportComponent.DarkBadgeText, id + ".badge"));
        var line = new Surface(id + ".line")
        {
            Axis = "horizontal",
            Spacing = LayoutMetrics.ItemGap + 4,
            FlexibleWidth = true,
            Children = [.. cells],
        };
        var lines = new List<Element> { line };
        if (second is { Count: > 0 })
            lines.Add(new Surface(id + ".under")
            {
                Axis = "horizontal",
                Spacing = LayoutMetrics.ItemGap + 4,
                FlexibleWidth = true,
                FrameAlignment = "trailing",
                Children = [.. second],
            });
        // Source: an imported video's row is dimmed (opacity-50).
        return new Surface(id)
        {
            Spacing = LayoutMetrics.ItemGap,
            FlexibleWidth = true,
            Opacity = video.IsCompleted ? 0.5 : 1,
            Children = [.. lines],
        };
    }

    private StyledText Caption(string id, string value) =>
        controller.PageStyle.Text(id, value, TextRole.Caption1, AppTextTone.Secondary);
}
