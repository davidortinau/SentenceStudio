using System.Globalization;
using AndroidX.Compose;
using SentenceStudio.Services;
using SentenceStudio.Services.Starting;
using ComposeButton = AndroidX.Compose.Button;
using ComposeScrollState = AndroidX.Compose.ScrollState;

namespace SentenceStudio.Native.Android;

/// <summary>"Korean words by level" in Compose, and the choice the start has of the same words.</summary>
internal sealed partial class AndroidSliceShell
{
    private const string LevelsKey = "native.levels";

    private ComposableNode LevelsPage(LevelAdding page, AndroidVisualPalette palette) => new BoxWithConstraints(room => new Composed(composer =>
    {
        var scroll = composer.Remember(() => new ComposeScrollState());
        var width = room.MaxWidth.Value - 2 * StartPadding;
        var adds = page.Level == 0 ? 0 : page.Count(page.Level);
        var back = new IconButton(() => LeaveLevels(), enabled: !_isAddingLevels)
        {
            Modifier = Modifier.TestTag(LevelsKey + ".back").Semantics(semantics => semantics.ContentDescription(Localize("Common_Back"))),
        };
        back.Add(new Icon(Icons.AutoMirrored.Default.ArrowBack, null) { Modifier = Modifier.Size(24), Tint = palette.OnPrimary });
        var choices = new Column(Arrangement.SpacedBy(12)) { Modifier.FillMaxWidth().Padding(StartPadding) };
        for (var level = 1; level <= page.Levels; level++)
        {
            var own = level;
            choices.Add(LevelChoice(LevelsKey, own, page.Count(own), page.Level == own, page.IsAdded(own) ? null : () => PickLevel(own), isSmall: false, palette));
        }
        choices.Add(StartWords(Localize("Levels_Pick"), 18, palette.SecondaryText, null, FontWeight.Normal, LevelsKey + ".pick"));
        choices.Add(new Spacer(Modifier.Height(0)));
        choices.Add(StartWords(Localize(LevelWords.SourceTextKey), AndroidVisualTheme.ReadableText, palette.SecondaryText, null, FontWeight.Normal, LevelsKey + ".source"));
        return new Column
        {
            Modifier.FillMaxSize().Background(palette.Background).TestTag(LevelsKey),
            new Column
            {
                Modifier.FillMaxWidth().Weight(1f).VerticalScroll(scroll),
                new Column(Arrangement.SpacedBy(12))
                {
                    Modifier.FillMaxWidth().Background(palette.Primary).StatusBarsPadding().Padding(bottom: 20),
                    new Box { Modifier.Padding(start: 4, top: 8), back },
                    new Column(Arrangement.SpacedBy(14))
                    {
                        Modifier.FillMaxWidth().Padding(horizontal: StartPadding),
                        StartLarge(Localize(LevelWords.TitleTextKey), 44, width, palette.OnPrimary, palette, LevelsKey + ".title"),
                        StartWords(Localize("Levels_Body"), 20, palette.OnPrimary, null, FontWeight.Normal, LevelsKey + ".body"),
                    },
                },
                choices,
            },
            new Column(Arrangement.SpacedBy(8))
            {
                Modifier.FillMaxWidth().Padding(start: StartPadding, top: 8, end: StartPadding, bottom: 16),
                _haveLevelsFailed ? StatusAlert(Localize("Levels_Failed"), palette, error: true, automationId: LevelsKey + ".failed") : null,
                _isAddingLevels
                    ? new Box
                    {
                        Modifier.FillMaxWidth().Height(56),
                        new CircularProgressIndicator
                        {
                            Modifier = Modifier.Size(32).Align(Alignment.Center).TestTag(LevelsKey + ".adding")
                                .Semantics(semantics => semantics.ContentDescription(Localize("Common_Loading"))),
                        },
                    }
                    : StartLeading(string.Format(CultureInfo.CurrentCulture, Localize("Levels_Add"), Number(adds)), LevelsKey + ".add", AddLevels, adds > 0, palette),
                StartQuiet(Localize("Levels_NotNow"), LevelsKey + ".not-now", () => LeaveLevels(), palette.Text, enabled: !_isAddingLevels),
            },
        };
    })) { Modifier = Modifier.FillMaxSize() };

    /// <summary>A level: its name, and its words as a large number. Without an action it is there already.</summary>
    private ComposableNode LevelChoice(string prefix, int level, int words, bool isPicked, Action? pick, bool isSmall, AndroidVisualPalette palette)
    {
        var id = $"{prefix}.level-{level}";
        var name = LevelWords.Name(level, Localize);
        var count = pick is null ? Localize("Levels_Added") : Number(words);
        var spoken = $"{name}, {(pick is null ? count : StartText.Count(words, Localize))}";
        var blue = Color.FromHex(palette.Sources.Of(WordSources.List));
        var (title, number) = (StartWords(name, isSmall ? 19 : 22, palette.Text, null, FontWeight.Bold),
            StartWords(count, isSmall ? 22 : 28, pick is null ? palette.SecondaryText : palette.Text, pick is null ? null : palette.HeadingFont, FontWeight.ExtraBold));
        title.Modifier = Modifier.Weight(1f).ClearAndSetSemantics(_ => { });
        number.Modifier = Modifier.ClearAndSetSemantics(_ => { });
        var place = Modifier.FillMaxWidth().Clip(22).Border(2, isPicked ? blue : palette.Border, 22);
        if (isPicked)
            place = place.Background(palette.Card);
        place = place.HeightIn(min: isSmall ? 60 : 88).TestTag(id);
        // What is there already is read, and cannot be picked.
        place = pick is { } toggle
            ? place.Toggleable(isPicked, _ => toggle()).Semantics(semantics =>
            {
                semantics.ContentDescription(spoken);
                semantics.Role(SemanticsRole.Button);
            })
            : place.Semantics(semantics => semantics.ContentDescription(spoken));
        return new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically) { place.Padding(horizontal: 20, vertical: 6), title, number };
    }
}
