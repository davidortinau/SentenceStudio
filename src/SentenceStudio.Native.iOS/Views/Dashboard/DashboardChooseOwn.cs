using System.Collections.Immutable;
using System.Globalization;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Contracts.Plans;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.iOS.Views.Dashboard;

// Source DashboardView (mode switch), ChooseOwnView, ChooseOwnSelectorView and PlanInsightView.
// Texts and IDs match the old head.
internal static class DashboardChooseOwn
{
    private static string Text(string key) => AppController.Text(key);

    private static string Format(string key, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, Text(key), values);

    internal static string ChooseOwnSymbol(string route) => route switch
    {
        "conversation" => "bubble.left.and.bubble.right",
        "scene" => "photo",
        "translation" => "character.book.closed",
        "cloze" => "puzzlepiece",
        "writing" => "square.and.pencil",
        "diary" => "book.pages",
        "reading" => "book",
        "vocab-quiz" => "checklist",
        "vocab-matching" => "square.grid.3x3",
        "shadowing" => "waveform",
        "how-do-you-say" => "bubble.left",
        "minimal-pairs" => "ear",
        "word-association" => "lightbulb",
        "numberdrill" => "number",
        _ => "questionmark",
    };

    /// <summary>
    /// A tile opens when the source can open it and Next draws its page; the source enables
    /// every implemented route.
    /// </summary>
    internal static bool CanLaunch(string route) =>
        route == "vocab-quiz"
        || NativeActivityCatalog.IsImplemented(route) && ActivityPages.SupportsRoute(route);

    /// <summary>
    /// Source ChooseOwnSelectorView: the resource switches or the skill choices, searchable.
    /// <paramref name="donePlacement"/> is the toolbar placement of Done; the default is the iOS
    /// placement, and the macOS sheet passes its own.
    /// </summary>
    internal static Element SelectorPage(AppController controller, string donePlacement = "primaryAction")
    {
        var style = controller.Style;
        if (controller.ChooseOwnSelector is not { } kind || controller.Dashboard.ChooseOwn is not { } selection)
            return style.Text("native.dashboard.chooseown.selector.loading", Text("Common_Loading"),
                TextRole.Body1);
        var isResource = kind == "resources";
        var prefix = isResource ? "native.dashboard.chooseown.resource" : "native.dashboard.chooseown.skill";
        var options = isResource ? controller.ChooseOwnResourceOrder() : selection.Skills;
        var search = controller.ChooseOwnSearch;
        var visible = (options.IsDefault ? [] : options)
            .Where(option => option.Title.Contains(search, StringComparison.CurrentCultureIgnoreCase));
        var rows = new List<Element>();
        if (!isResource)
            rows.Add(new ActionButton($"{prefix}.clear")
            {
                Title = Text("Common_Clear"),
                Action = () => controller.SelectChooseOwn(null),
            });
        foreach (var option in visible)
        {
            var id = option.Id;
            var key = $"{prefix}.{Uri.EscapeDataString(id)}";
            if (isResource)
            {
                // Issue 244: several can be chosen, so each row is a system switch.
                var chosen = !selection.SelectedResourceIds.IsDefault && selection.SelectedResourceIds.Contains(id);
                rows.Add(new Toggle(key)
                {
                    Title = option.Title,
                    TintLight = AppColors.SwitchTrack.Light,
                    TintDark = AppColors.SwitchTrack.Dark,
                    IsOn = chosen,
                    AccessibilityText = option.Title,
                    Changed = isOn =>
                    {
                        if (isOn != chosen)
                            controller.SelectChooseOwn(id);
                    },
                });
                continue;
            }
            rows.Add(new Surface(key + ".row")
            {
                Axis = "horizontal",
                FlexibleWidth = true,
                Children =
                [
                    new ActionButton(key) { Title = option.Title, Action = () => controller.SelectChooseOwn(id) },
                    new Spacer(key + ".spacer"),
                    AppStyle.Glyph(key + ".mark", selection.SelectedSkillId == id ? "checkmark" : "circle", imageScale: AppStyle.SourceImageScale),
                ],
            });
        }
        var list = new Form(prefix + ".screen")
        {
            Title = Text(isResource ? "Dashboard_LearningResourcesLabel" : "Dashboard_SkillProfileLabel"),
            TitleDisplayMode = "inline",
            SearchEnabled = true,
            SearchText = search,
            SearchPrompt = Text("Resources_SearchPlaceholder"),
            SearchChanged = controller.FilterChooseOwn,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            RowBackgroundLight = AppColors.Page.Light,
            RowBackgroundDark = AppColors.Page.Dark,
            Children = [new Section(prefix + ".rows") { Children = [.. rows] }],
        };
        return new Toolbar(prefix + ".toolbar")
        {
            Children =
            [
                list,
                new ToolbarItem(prefix + ".done.item")
                {
                    Placement = donePlacement,
                    Children =
                    [
                        new ActionButton(prefix + ".done")
                        {
                            Title = Text("Common_Done"),
                            Action = controller.DismissChooseOwnSelector,
                        },
                    ],
                },
            ],
        };
    }
}
