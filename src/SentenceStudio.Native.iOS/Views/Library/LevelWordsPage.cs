using System.Globalization;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Native.iOS.Views.Account;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.Native.iOS.Views.Library;

/// <summary>"Korean words by level" from the Library's Quick add, and the choice the start has of the same words.</summary>
internal static class LevelWordsPage
{
    private const string Prefix = "native.levels";

    internal static Element? For(AppController controller)
    {
        if (controller.Levels is not { } page)
            return null;
        var style = controller.PageStyle;
        var text = AppController.Text;
        var adds = page.Level == 0 ? 0 : page.Count(page.Level);
        return new VStack(Prefix)
        {
            Spacing = 0,
            Children =
            [
                new VStack(Prefix + ".says")
                {
                    Spacing = 14,
                    Alignment = HorizontalAlignment.Leading,
                    Children =
                    [
                        new Text(Prefix + ".title") { Value = text(LevelWords.TitleTextKey) }.Font(style.SizedFont(44 * Math.Min(style.TextScale, 1.35), 800, heading: true))
                            .Tracking(-0.9).LineHeight(LineHeight.Multiple(1.02)).ForegroundStyle(AppColors.OnPrimary.ToColor())
                            .FixedSize(horizontal: false, vertical: true).AccessibilityAddTraits(AccessibilityTraits.IsHeader),
                        ((Element)style.Text(Prefix + ".body", text("Levels_Body"), TextRole.Title3, color: AppColors.OnPrimary, weight: 400)).FixedSize(horizontal: false, vertical: true),
                    ],
                }.Padding(new EdgeInsets(36, 24, 24, 24)).Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading).Background(AppColors.Primary.ToColor()),
                new Scroll(Prefix + ".page")
                {
                    Padding = 24,
                    Spacing = 12,
                    BackgroundLight = AppColors.Page.Light,
                    BackgroundDark = AppColors.Page.Dark,
                    Children =
                    [
                        .. Enumerable.Range(1, page.Levels).Select(level => Choice(controller, style, Prefix, level, page.Count(level), page.Level == level,
                            page.IsAdded(level) ? null : () => controller.PickLevel(level))),
                        ((Element)style.Text(Prefix + ".pick", text("Levels_Pick"), TextRole.Body1, AppTextTone.Secondary)).FixedSize(horizontal: false, vertical: true),
                        ((Element)style.Text(Prefix + ".source", text(LevelWords.SourceTextKey), TextRole.Body1, AppTextTone.Secondary)).FixedSize(horizontal: false, vertical: true)
                            .Padding(new EdgeInsets(12, 0, 0, 0)),
                    ],
                },
                new VStack(Prefix + ".buttons")
                {
                    Spacing = 4,
                    Children =
                    [
                        .. controller.HasLevelsFailed ? [style.Alert(Prefix + ".failed", text("Levels_Failed"), NativeMessageKind.Error, compact: true)] : Array.Empty<Element>(),
                        controller.IsAddingLevels
                            ? new Progress(Prefix + ".adding") { Title = string.Empty, AccessibilityText = text("Common_Loading") }.Frame(minHeight: 56)
                            : StartButtons.Leading(style, Prefix + ".add", string.Format(CultureInfo.CurrentCulture, text("Levels_Add"), Number(adds)), controller.AddLevels, adds > 0),
                        StartButtons.Quiet(style, Prefix + ".not-now", text("Levels_NotNow"), controller.CloseLevels),
                    ],
                }.Padding(new EdgeInsets(10, 24, 12, 24)).Background(AppColors.Page.ToColor()),
            ],
        }.Background(AppColors.Page.ToColor());
    }

    /// <summary>A level as the design has it: its name, and its words as a large number. Without an action it is there already.</summary>
    internal static ActionButton Choice(AppController controller, AppStyle style, string prefix, int level, int words, bool isPicked, Action? pick, bool isSmall = false)
    {
        var id = $"{prefix}.level-{level}";
        var name = LevelWords.Name(level, AppController.Text);
        var count = pick is null ? AppController.Text("Levels_Added") : Number(words);
        var blue = controller.Appearance.Source(SentenceStudio.Services.WordSources.List);
        var scale = Math.Min(style.TextScale, 1.6);
        return new ActionButton(id)
        {
            Style = "plain",
            IsEnabled = pick is not null,
            AccessibilityText = $"{name}, {(pick is null ? count : StartText.Count(words, AppController.Text))}",
            AccessibilitySelected = isPicked,
            Action = pick ?? (() => { }),
            Children =
            [
                new HStack(id + ".row")
                {
                    Spacing = 12,
                    Children =
                    [
                        new Text(id + ".name") { Value = name }.Font(style.SizedFont((isSmall ? 19 : 22) * scale, 700)).ForegroundStyle(AppColors.Text.ToColor()),
                        new Spacer(id + ".space"),
                        new Text(id + ".count") { Value = count }.Font(style.SizedFont((isSmall ? 22 : 28) * scale, 800, heading: pick is not null))
                            .ForegroundStyle((pick is null ? AppColors.Secondary : AppColors.Text).ToColor()),
                    ],
                }.Padding(new EdgeInsets(6, 20, 6, 20)).Frame(maxWidth: double.PositiveInfinity, minHeight: isSmall ? 60 : 88)
                .Background(isPicked ? AppColors.Card.ToColor() : Color.Clear, Shape.RoundedRectangle(22))
                .Overlay(Shape.RoundedRectangle(22).Stroke((isPicked ? blue : AppColors.Border).ToColor(), 2)).ContentShape(Shape.RoundedRectangle(22)),
            ],
        };
    }

    private static string Number(int words) => words.ToString("N0", CultureInfo.CurrentCulture);
}
