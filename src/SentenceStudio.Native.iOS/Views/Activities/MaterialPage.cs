using System.Globalization;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.App;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Native.iOS.Views.Account;
using SentenceStudio.Native.iOS.Views.Library;
using SentenceStudio.Services;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>The empty page of an activity: what it needs is brought in right there, and it goes on with it.</summary>
internal static class MaterialPage
{
    internal const string Prefix = "native.material";

    private static string Text(string key) => AppController.Text(key);

    internal static Element For(AppController controller, string title, MaterialAdding adding)
    {
        var style = controller.PageStyle;
        var (name, body) = adding.Material switch
        {
            ActivityMaterial.Text => ("Material_TextTitle", "Material_TextBody"),
            ActivityMaterial.Video => ("Material_VideoTitle", "Material_VideoBody"),
            _ => ("Material_WordsTitle", "Material_WordsBody"),
        };
        List<Element> items =
        [
            new Text(Prefix + ".title") { Value = Text(name) }.Font(style.SizedFont(32 * Math.Min(style.TextScale, 1.35), 800, heading: true))
                .ForegroundStyle(AppColors.Text.ToColor()).FixedSize(horizontal: false, vertical: true).AccessibilityAddTraits(AccessibilityTraits.IsHeader),
            ((Element)style.Text(Prefix + ".body", Text(body), TextRole.Body1, AppTextTone.Secondary)).FixedSize(horizontal: false, vertical: true),
        ];
        if (adding.ErrorKey is { } error)
            items.Add(style.Alert(Prefix + ".error", Text(error), NativeMessageKind.Error, compact: true));
        switch (adding.Material)
        {
            case ActivityMaterial.Text:
                items.AddRange([Written("Material_TextField", 7), Leads(".add", "Material_TextAdd", (made, token) => made.AddTextAsync(token)), Or("Material_OrCaptions"), Link()]);
                items.Add(Second(".captions", "Material_CaptionsAdd", (made, token) => made.AddVideoAsync(token)));
                break;
            case ActivityMaterial.Video:
                items.AddRange([Link(), Leads(".watch", "Material_VideoAdd", (made, token) => made.AddVideoAsync(token))]);
                break;
            default:
                if (adding.Levels is { } levels)
                {
                    items.AddRange(Enumerable.Range(1, levels.Levels).Select(level => (Element)LevelWordsPage.Choice(controller, style, Prefix, level, levels.Count(level), levels.Level == level,
                        levels.IsAdded(level) || controller.IsAddingMaterial ? null : () => Pick(level), isSmall: true)));
                    items.Add(Leads(".levels", string.Format(CultureInfo.CurrentCulture, Text("Levels_Add"), levels.Count(levels.Level).ToString("N0", CultureInfo.CurrentCulture)),
                        (made, token) => made.AddLevelsAsync(token), named: true));
                    items.Add(((Element)style.Text(Prefix + ".source", Text(SentenceStudio.Services.Starting.LevelWords.SourceTextKey), TextRole.Body2, AppTextTone.Secondary))
                        .FixedSize(horizontal: false, vertical: true));
                    items.AddRange([Or("Material_OwnWords"), Written("Material_WordsField", 4), Second(".words", "Material_WordsAdd", (made, token) => made.AddWordsAsync(token))]);
                }
                else if (adding.OffersStarter)
                    items.AddRange([Leads(".starter", "Material_Starter", (made, token) => made.AddStarterAsync(token)), Or("Material_OwnWords"), Written("Material_WordsField", 4),
                        Second(".words", "Material_WordsAdd", (made, token) => made.AddWordsAsync(token))]);
                else
                    items.AddRange([Written("Material_WordsField", 6), Leads(".words", "Material_WordsAdd", (made, token) => made.AddWordsAsync(token))]);
                break;
        }
        return new Scroll(Prefix)
        {
            Title = title,
            TitleDisplayMode = "inline",
            TabBarHidden = true,
            Padding = 0,
            ScrollDismissesKeyboard = "interactively",
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children =
            [
                new VStack(Prefix + ".content") { Spacing = 14, Alignment = HorizontalAlignment.Leading, Children = [.. items] }
                    .Padding(new EdgeInsets(20, 20, 28, 20)).Frame(maxWidth: 560).Frame(maxWidth: double.PositiveInfinity),
            ],
        };

        void Pick(int level)
        {
            adding.Levels?.Pick(level);
            controller.Redraw();
        }

        // A field redraws the page only when it gets its first letter or loses its last: the button follows that.
        void Typed(string before, string after)
        {
            if (string.IsNullOrWhiteSpace(before) != string.IsNullOrWhiteSpace(after))
                controller.Redraw();
        }

        Element Written(string label, int rows) => style.InputBox(Prefix + ".written.box", style.Editor(Prefix + ".written", Text(label), adding.Written, value =>
        {
            var before = adding.Written;
            adding.Written = value;
            Typed(before, value);
        }, !controller.IsAddingMaterial, rows, Text(label)));

        Element Link() => style.InputBox(Prefix + ".link.box", new TextField(Prefix + ".link")
        {
            Placeholder = "https://www.youtube.com/watch?v=...",
            AccessibilityText = Text("Material_Link"),
            Value = adding.Link,
            IsEnabled = !controller.IsAddingMaterial,
            PlaceholderColorLight = AppColors.Tertiary.Light,
            PlaceholderColorDark = AppColors.Tertiary.Dark,
            Changed = value =>
            {
                var before = adding.Link;
                adding.Link = value;
                Typed(before, value);
            },
            Submitted = _ => controller.AddMaterial((made, token) => made.AddVideoAsync(token)),
        });

        Element Or(string key) => ((Element)style.Text(Prefix + ".or", Text(key), TextRole.Body1Strong)).Padding(new EdgeInsets(14, 0, 0, 0));

        // The button that leads on gives its place to the spinner while something is added.
        Element Leads(string id, string key, Func<MaterialAdding, CancellationToken, Task<IReadOnlyList<string>?>> add, bool named = false) => controller.IsAddingMaterial
            ? new HStack(Prefix + ".adding")
            {
                Spacing = 10,
                Children = [new Progress(Prefix + ".progress") { Title = string.Empty, AccessibilityText = Text("Material_Adding") }, style.Text(Prefix + ".adding.text", Text("Material_Adding"), TextRole.Body1Strong)],
            }.Frame(maxWidth: double.PositiveInfinity, minHeight: 56)
            : StartButtons.Leading(style, Prefix + id, named ? key : Text(key), () => controller.AddMaterial(add), named || HasInput(id));

        Element Second(string id, string key, Func<MaterialAdding, CancellationToken, Task<IReadOnlyList<string>?>> add) =>
            style.Button(Prefix + id, Text(key), () => controller.AddMaterial(add), AppButtonRole.Secondary, !controller.IsAddingMaterial && HasInput(id), fullWidth: true, customAvailability: true);

        bool HasInput(string id) => id == ".starter" || !string.IsNullOrWhiteSpace(id is ".watch" or ".captions" ? adding.Link : adding.Written);
    }
}
