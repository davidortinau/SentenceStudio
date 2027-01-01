using System.Collections.Immutable;
using System.Globalization;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services;

namespace SentenceStudio.Native.iOS.Views.Library;

/// <summary>
/// The Resources list (source Features/LearningResources/LearningResourcesView) on the shared
/// NativeResourcePresenter through <see cref="AppResourcesBrowser"/>.
/// </summary>
/// <remarks>
/// The toolbar holds the grid/list switch, the filter menu (sort, type, language, Clear All)
/// and Add, as on a phone in the source. The system search field carries the type and
/// language filters as tokens. A list row swipes left for Delete, which asks first.
/// </remarks>
internal sealed class ResourcesListComponent(AppController controller) : Component
{
    private const string Prefix = "native.resources";

    protected override Element Body()
    {
        var text = AppController.Text;
        var resources = controller.Resources;
        if (resources is null)
            return SkillsListComponent.Confirmation(Prefix + ".delete", null, () => { }, () => { },
                new Toolbar(Prefix + ".toolbar")
                {
                    Children = [new Form(Prefix + ".screen") { TitleDisplayMode = "inline", BackgroundLight = AppColors.Page.Light, BackgroundDark = AppColors.Page.Dark, RowBackgroundLight = AppColors.Page.Light, RowBackgroundDark = AppColors.Page.Dark, Title = text("Resources_Title") }],
                });
        var state = resources.ListState;
        var ready = state.Phase is NativeResourceListPhase.Populated or NativeResourceListPhase.Empty
            or NativeResourceListPhase.NoMatches;
        var rows = Sections(state, resources, text).SelectMany(section => section.Children).ToArray();
        var asList = state.ViewMode == NativeResourceViewMode.List;
        Element page = asList ? new Microsoft.SwiftUI.Elements.List(Prefix + ".screen")
        {
            TitleDisplayMode = "inline",
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            RowBackgroundLight = AppColors.Page.Light,
            RowBackgroundDark = AppColors.Page.Dark,
            NavigationSubtitle = resources.CountText,
            // Source BrowserPage.PageSearch: no search while the owner is unknown.
            SearchEnabled = state.Phase != NativeResourceListPhase.Blocked,
            // Source BrowserPage.SingleColumn: a plain native List, its search in the bottom
            // bar with the toolbar kept usable while searching.
            SearchPlacement = controller.LibrarySearchPlacement,
            SearchKeepsToolbar = true,
            SearchText = state.SearchText,
            SearchPrompt = text("Resources_SearchPlaceholder"),
            SearchTokens = [.. SearchTokens(state)],
            SearchChanged = resources.Search,
            SearchTokensChanged = ids => resources.KeepFilterTokens(ids.Length == 0 ? [] : ids.Split(';')),
            Children = rows,
        }.ListStyle(Microsoft.SwiftUI.Elements.ListStyle.Plain)
        : new Scroll(Prefix + ".screen")
        {
            Title = text("Resources_Title"),
            TitleDisplayMode = "inline",
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            NavigationSubtitle = resources.CountText,
            Padding = LayoutMetrics.PageGutter(SplitLayout.PlacePageWidth(controller.IsRegularWidth,
                controller.PageStyle.ViewportWidth)),
            Spacing = LayoutMetrics.PageGap,
            ScrollDismissesKeyboard = "interactively",
            SearchEnabled = state.Phase != NativeResourceListPhase.Blocked,
            SearchPlacement = controller.LibrarySearchPlacement,
            SearchKeepsToolbar = true,
            SearchText = state.SearchText,
            SearchPrompt = text("Resources_SearchPlaceholder"),
            SearchTokens = [.. SearchTokens(state)],
            SearchChanged = resources.Search,
            SearchTokensChanged = ids => resources.KeepFilterTokens(ids.Length == 0 ? [] : ids.Split(';')),
            Children = rows,
        };
        page = page.NavigationTitle(text("Resources_Title"));
        var enabled = ready && !state.StarterBusy;
        var actions = new Element[]
        {
            new ActionButton(Prefix + ".view.toggle")
            {
                Title = text(state.ViewMode == NativeResourceViewMode.List ? "Resources_GridView" : "Resources_ListView"),
                Symbol = state.ViewMode == NativeResourceViewMode.List ? "square.grid.3x3" : "list.bullet",
                IsEnabled = enabled,
                Action = resources.ToggleViewMode,
            },
            FilterMenu(state, resources, text),
            new ActionButton(Prefix + ".add")
            {
                Title = text("Resources_AddResource"),
                Symbol = "plus",
                IsEnabled = state.Phase != NativeResourceListPhase.Blocked && !state.StarterBusy,
                Action = controller.AddResource,
            },
        };
        var toolbar = new List<Element> { page };
        toolbar.AddRange(actions.Select((action, index) => new ToolbarItem($"{Prefix}.toolbar.action.{index}")
        {
            Placement = "primaryAction",
            Children = [action],
        }));
        return SkillsListComponent.Confirmation(Prefix + ".delete", resources.ListDeleteMessage,
            () => controller.RunResources(resources.ConfirmListDeleteAsync), resources.CancelListDelete,
            new Toolbar(Prefix + ".toolbar") { Children = [.. toolbar] });
    }

    private static IEnumerable<SearchToken> SearchTokens(NativeResourceListState state)
    {
        if (!string.IsNullOrWhiteSpace(state.MediaType))
            yield return new SearchToken { Identifier = "type", Title = state.MediaType };
        if (!string.IsNullOrWhiteSpace(state.Language))
            yield return new SearchToken { Identifier = "language", Title = state.Language };
    }

    /// <summary>Source FilterMenuItems: Sort, Type, Language, and Clear All Filters after a divider.</summary>
    private static Menu FilterMenu(NativeResourceListState state, AppResourcesBrowser resources,
        Func<string, string> text)
    {
        var children = new List<Element>
        {
            new Section(Prefix + ".sort")
            {
                Title = text("Vocabulary_SortLabel"),
                Children =
                [
                    SortButton("added", "Vocabulary_SortAdded", state, resources, text),
                    SortButton("updated", "Vocabulary_SortUpdated", state, resources, text),
                ],
            },
            FilterPicker("type", text("NativeResources_TypeFilter"), text("Resources_AllTypes"),
                state.Types, state.MediaType, resources.FilterType),
            FilterPicker("language", text("NativeResources_LanguageFilter"), text("Resources_AllLanguages"),
                state.Languages, state.Language, resources.FilterLanguage),
            new Section(Prefix + ".filters.clear.section")
            {
                Children = [new ActionButton(Prefix + ".filters.clear")
                {
                    Title = text("Vocabulary_ClearFilters"),
                    IsEnabled = state.HasActiveFilters,
                    Action = resources.ClearFilters,
                }],
            },
        };
        return new Menu(Prefix + ".filters.open")
        {
            Title = text("Vocabulary_Filters"),
            Symbol = state.HasActiveFilters
                ? "line.3.horizontal.decrease.circle.fill" : "line.3.horizontal.decrease.circle",
            IconOnly = true,
            IsEnabled = !state.StarterBusy && state.Phase != NativeResourceListPhase.Blocked,
            Children = [.. children],
        };
    }

    private static Picker FilterPicker(string type, string title, string allTitle,
        ImmutableArray<string> values, string? current, Action<string?> changed)
    {
        var known = values.IsDefault ? [] : values;
        var options = new List<PickerOption> { new() { Value = string.Empty, Title = allTitle } };
        options.AddRange(known.Select(value => new PickerOption { Value = value, Title = value }));
        var selected = known.FirstOrDefault(value =>
            value.Equals(current, StringComparison.OrdinalIgnoreCase)) ?? string.Empty;
        return new Picker($"{Prefix}.filter.{type}")
        {
            SystemFont = true,
            Title = title,
            Style = "menu",
            Options = [.. options],
            Selection = selected,
            Changed = value => changed(string.IsNullOrEmpty(value) ? null : value),
        };
    }

    private static ActionButton SortButton(string sort, string labelKey, NativeResourceListState state,
        AppResourcesBrowser resources, Func<string, string> text) => new($"{Prefix}.sort.{sort}")
    {
        Title = state.SortField == sort
            ? $"{text(labelKey)} {(state.SortDescending ? "↓" : "↑")}" : text(labelKey),
        AccessibilitySelected = state.SortField == sort,
        Action = () => resources.SetSort(sort),
    };

    // ------------------------------------------------------------------ results

    private IEnumerable<Section> Sections(NativeResourceListState state, AppResourcesBrowser resources,
        Func<string, string> text)
    {
        var style = controller.PageStyle;
        var rows = new List<Element>();
        if (state.Phase is NativeResourceListPhase.Loading or NativeResourceListPhase.Idle)
        {
            rows.Add(new Progress(Prefix + ".status") { Title = string.Empty, AccessibilityText = text("Common_Loading") });
            yield return new Section(Prefix + ".results") { Children = [.. rows] };
            yield break;
        }
        var sync = NativeResourceSyncStatus.Describe(state.Sync, state.SyncErrorKey, text);
        if (!string.IsNullOrEmpty(sync))
            rows.Add(style.Text(Prefix + ".sync.status", sync, TextRole.Caption1, AppTextTone.Secondary));
        if (!string.IsNullOrWhiteSpace(resources.ListFeedback))
            rows.Add(style.Text(Prefix + ".feedback", resources.ListFeedback, TextRole.Body2, AppTextTone.Secondary));
        if (state.ErrorKey == "NativeResources_LoadError"
            || state.Phase is NativeResourceListPhase.LoadError or NativeResourceListPhase.Blocked)
        {
            rows.Add(style.Alert(Prefix + ".status", text(state.ErrorKey ?? "NativeResources_LoadError"),
                NativeMessageKind.Error));
            if (state.Phase != NativeResourceListPhase.Blocked)
                rows.Add(new ActionButton(Prefix + ".retry")
                {
                    Title = text(NativeText.Retry),
                    Action = () => controller.RunResources(resources.LoadListAsync),
                });
        }
        if (state.Phase is NativeResourceListPhase.Empty or NativeResourceListPhase.NoMatches)
            rows.Add(Empty(state, resources, text));
        else if (state.Phase == NativeResourceListPhase.Populated && state.ViewMode == NativeResourceViewMode.Grid)
            rows.Add(new VGrid(Prefix + ".grid")
            {
                // Source BrowserPage.EffectiveWidth: the page's own width. Beside the Library
                // sidebar (a regular size class) it is the content column (at most 560), so the iPad
                // grid has the source's one column; a compact width uses the window width.
                Columns = LayoutMetrics.ResourceColumns(
                    SplitLayout.PlacePageWidth(controller.IsRegularWidth, style.ViewportWidth)),
                Spacing = LayoutMetrics.ItemGap,
                RowSpacing = LayoutMetrics.ItemGap,
                Children = [.. Items(state).Select(item => Row(item, resources, text, list: false))],
            });
        else if (state.Phase == NativeResourceListPhase.Populated)
            rows.AddRange(Items(state).Select(item => Row(item, resources, text, list: true)));
        if (state.StarterBusy)
            rows.Add(style.Text(Prefix + ".starter.progress", text("Resources_CreatingStarter"),
                TextRole.Body2, AppTextTone.Secondary));
        yield return new Section(Prefix + ".results") { Children = [.. rows] };
    }

    /// <summary>Source Empty: No resources found, then Add your first resource and Create a starter resource.</summary>
    private Element Empty(NativeResourceListState state, AppResourcesBrowser resources, Func<string, string> text)
    {
        var style = controller.PageStyle;
        return new Surface(Prefix + ".empty")
        {
            Spacing = LayoutMetrics.LargeCardInset,
            PaddingTop = 48,
            PaddingBottom = 48,
            FlexibleWidth = true,
            Alignment = "center",
            FrameAlignment = "center",
            Children =
            [
                style.Text(Prefix + ".empty.message", text("Resources_NoResourcesFound"), TextRole.Body1,
                    AppTextTone.Secondary),
                // Issue 363: the two buttons stack when they do not fit one row on a phone. The
                // released app shows them at the row's leading edge (measured).
                ((Element)new AppFitStack(Prefix + ".empty.actions")
                {
                    Spacing = LayoutMetrics.ItemGap,
                    Children =
                    [
                        style.Button(Prefix + ".empty.add", text("Resources_AddFirstResource"), controller.AddResource,
                            enabled: !state.StarterBusy),
                        style.Button(Prefix + ".empty.starter", text("Resources_CreateStarter"),
                            () => controller.RunResources(resources.CreateStarterAsync), AppButtonRole.Secondary,
                            enabled: !state.StarterBusy),
                    ],
                }).Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading),
            ],
        };
    }

    private static ImmutableArray<NativeResourceItem> Items(NativeResourceListState state) =>
        state.Items.IsDefault ? [] : state.Items;

    /// <summary>Source LearningResourceRowView.Row: the type icon, title, type and language, and date.</summary>
    private Element Row(NativeResourceItem resource, AppResourcesBrowser resources,
        Func<string, string> text, bool list)
    {
        var style = controller.PageStyle;
        var id = $"{NativeAccess.ResourceRow}.{resource.Id}";
        var title = string.IsNullOrWhiteSpace(resource.Title) ? text("NativeResources_Untitled") : resource.Title;
        var media = string.Join(" · ", new[] { resource.MediaType, resource.Language }
            .Where(value => !string.IsNullOrWhiteSpace(value)));
        var date = NativeResourceDateFormatter.ListDate(resource.CreatedAt, resource.IsSmartResource);
        var source = resource.HasSource ? text(WordSources.TextKey(resource.Source)) : null;
        var metadata = string.Join(" · ", new[] { media, source, date }.Where(value => !string.IsNullOrWhiteSpace(value)));
        var label = new HStack(id + ".label")
        {
            Children =
            [
                .. controller.LibraryRowsStack ? Array.Empty<Element>()
                    : [AppStyle.Glyph(id + ".icon", Icon(resource.MediaType), imageScale: AppStyle.SourceImageScale)],
                new Surface(id + ".terms")
                {
                    Alignment = "leading",
                    Spacing = LayoutMetrics.ItemGap,
                    LayoutPriority = 1,
                    Children =
                    [
                        style.Text(id + ".title", title, list ? TextRole.ListTitle : TextRole.Title3, heading: !list,
                            lineLimit: controller.LibraryRowsStack ? 0 : 1),
                        // The date beside the kind where both fit, else under it, so the title keeps the row.
                        new AppFitStack(id + ".facts")
                        {
                            Spacing = LayoutMetrics.ItemGap,
                            Children =
                            [
                                style.Text(id + ".media", media, TextRole.Small, AppTextTone.Secondary),
                                style.Text(id + ".date", date, TextRole.Small, AppTextTone.Secondary),
                            ],
                        },
                        .. source is null ? Array.Empty<Element>() : [SourceLine(id + ".source", resource.Source, source)],
                    ],
                },
                new Spacer(id + ".spacer"),
            ],
        };
        if (!list)
            return new ActionButton(id)
            {
                Style = "plain",
                AccessibilityText = $"{title}, {metadata}",
                Action = () => controller.OpenResource(resource.Id),
                Children = [style.Card(id + ".card", [label], bordered: false)],
            };
        var appearance = controller.Appearance;
        // Source ListRow: Delete is red but asks first, so no full swipe; smart resources have none.
        // Swipe right for Study This: Choose My Own with this resource selected.
        Element row = new Button(id)
        {
            AccessibilityText = $"{title}, {metadata}",
            Action = () => controller.OpenResource(resource.Id),
            Children = [label.Frame(maxWidth: double.PositiveInfinity,
                minHeight: LayoutMetrics.MinimumTouchHeight, alignment: Alignment.Leading)
                .ContentShape(Shape.Rectangle)],
        }
        .ButtonStyle(PrimitiveButtonStyle.Plain)
        .SwipeActions(HorizontalEdge.Leading, false,
            AppSwipe.Action(id + ".study", text("Library_StudyThis"), "graduationcap",
                appearance.SwipeFill.Light, appearance.SwipeFill.Dark,
                () => controller.StudyResources([resource.Id])));
        if (!resource.IsSmartResource)
            row = row.SwipeActions(HorizontalEdge.Trailing, false,
                AppSwipe.Action(id + ".delete", text("Common_Delete"), "trash",
                    appearance.DangerButtonFill.Light, appearance.DangerButtonFill.Dark,
                    () => resources.RequestListDelete(resource.Id)));
        return row;
    }

    private Element SourceLine(string id, string? source, string name) => new HStack(id)
    {
        Spacing = LayoutMetrics.ItemGap,
        Children =
        [
            AppSourceMark.Resource(id + ".mark", source, controller.Appearance, controller.PageStyle.TextScale),
            controller.PageStyle.Text(id + ".name", name, TextRole.Body1, AppTextTone.Secondary),
        ],
    };

    internal static string Icon(string? mediaType) => mediaType switch
    {
        "Video" => "video",
        "Podcast" => "mic",
        "Image" => "photo",
        "Vocabulary List" => "rectangle.stack",
        "Article" => "doc.text",
        _ => "folder",
    };
}
