using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Tests;

public sealed class ThemeAppearanceTests
{
    [Fact]
    public void DestructiveButtonTokens_MeetWcagAaInBothThemes()
    {
        var appearance = ThemeAppearance.FromSelection(AppearanceSelection.Default.WithTheme("seoul-pop"));
        var fill = appearance.DangerButtonFill;
        var text = appearance.DangerButtonText;
        Assert.True(Contrast(fill.Light, text.Light) >= 4.5);
        Assert.True(Contrast(fill.Dark, text.Dark) >= 4.5);
        // The brand danger red with white (previous button pair) is below AA.
        Assert.True(Contrast(appearance.Danger.Light, "#FFFFFF") < 4.5);
    }

    [Theory]
    [InlineData("sketchy", "#858585")]
    [InlineData("flatly", "#808B96")]
    public void PrimaryText_IsTheThemesTextEmphasisNotTheDarkFillPrimary(string themeId, string emphasis)
    {
        // Sketchy's (#333333) and Flatly's (#2C3E50) primary nearly vanish on their dark surfaces;
        // their stylesheets' --bs-primary-text-emphasis is the colour for primary text there.
        var appearance = ThemeAppearance.FromSelection(new AppearanceSelection(themeId, ThemeMode.Dark, 1));
        Assert.Equal(emphasis, appearance.PrimaryText.Dark);
        Assert.NotEqual(appearance.Primary.Dark, appearance.PrimaryText.Dark);
        Assert.NotEqual(appearance.Text.Dark, appearance.PrimaryText.Dark);
    }

    private static double Luminance(string hex)
    {
        double Channel(int offset)
        {
            var c = Convert.ToInt32(hex.Substring(offset, 2), 16) / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(1) + 0.7152 * Channel(3) + 0.0722 * Channel(5);
    }

    private static double Contrast(string a, string b)
    {
        var (hi, lo) = (Luminance(a), Luminance(b));
        if (hi < lo) (hi, lo) = (lo, hi);
        return (hi + 0.05) / (lo + 0.05);
    }

    [Fact]
    public void NoAppearancePreference_UsesMoeumDarkWithoutWriting()
    {
        var preferences = new MemoryPreferences();

        var appearance = ThemeAppearance.Load(preferences);

        Assert.Equal("moeum", appearance.Selection.ThemeId);
        Assert.Equal(ThemeMode.Dark, appearance.Selection.Mode);
        Assert.Equal(1, appearance.Selection.FontScale);
        Assert.Equal("#FFF9F3", appearance.BodyBackground.Light);
        Assert.Equal("#1F0B04", appearance.BodyBackground.Dark);
        Assert.Equal("#2A0F05", appearance.Text.Light);
        Assert.Equal("#FFF3E8", appearance.Text.Dark);
        Assert.Equal("#FF7F4D", appearance.Primary.Light);
        Assert.Equal("#FF7F4D", appearance.Primary.Dark);
        Assert.Equal("#FFEADB", appearance.CardSurface.Light);
        Assert.Equal("#34170B", appearance.CardSurface.Dark);
        Assert.Equal("#D9B39D", appearance.Border.Light);
        Assert.Equal("#6B4130", appearance.Border.Dark);
        Assert.Equal(6, appearance.BootstrapRadius);
        Assert.Equal("InstrumentSans-Regular", appearance.FontPostScriptName(400));
        Assert.Equal(0, preferences.Writes);
    }

    [Fact]
    public void ValidAppearanceToken_WinsOverLegacyAndKeepsSelectedThemePalette()
    {
        var preferences = new MemoryPreferences();
        preferences.Seed("AppAppearance", "v1.forest.light.125");
        preferences.Seed("AppTheme", "seoul-pop");
        preferences.Seed("AppThemeMode", "dark");

        var appearance = ThemeAppearance.Load(preferences);

        Assert.Equal("forest", appearance.Selection.ThemeId);
        Assert.Equal(ThemeMode.Light, appearance.Selection.Mode);
        Assert.Equal(1.25, appearance.Selection.FontScale);
        Assert.Equal("#F0FDF4", appearance.BodyBackground.Light);
        Assert.Equal("#0F1C13", appearance.BodyBackground.Dark);
        Assert.Equal("#DCFCE7", appearance.CardSurface.Light);
        Assert.Equal("#166534", appearance.CardSurface.Dark);
        Assert.Equal("#059669", appearance.Primary.Light);
        Assert.Equal("#34D399", appearance.Primary.Dark);
        Assert.Equal(0, preferences.Writes);
    }

    [Fact]
    public void SystemChoice_PreservesBothSourceColorPairsAcrossSaveAndReload()
    {
        var preferences = new MemoryPreferences();
        var system = ThemeAppearance.Save(preferences,
            new AppearanceSelection("forest", ThemeMode.System, 1.25));

        Assert.Equal("v1.forest.system.125",
            preferences.Get("AppAppearance", string.Empty));
        Assert.Equal(ThemeMode.System,
            ThemeAppearance.Load(preferences).Selection.Mode);
        Assert.Equal("#F0FDF4", system.BodyBackground.Light);
        Assert.Equal("#0F1C13", system.BodyBackground.Dark);
        Assert.Equal("#059669", system.Primary.Light);
        Assert.Equal("#34D399", system.Primary.Dark);
    }

    [Fact]
    public void ExistingLightOverride_SwitchingToSystemFollowsBothOsModesAfterRestart()
    {
        var preferences = new MemoryPreferences();
        preferences.Seed("AppAppearance", "v1.ocean.light.125");
        var previous = ThemeAppearance.Load(preferences).Selection;

        Assert.Equal(previous.Theme.Light, previous.PaletteFor(systemIsDark: true));

        ThemeAppearance.Save(preferences, previous.WithMode(ThemeMode.System));
        var restarted = ThemeAppearance.Load(preferences);

        Assert.Equal("v1.ocean.system.125",
            preferences.Get("AppAppearance", string.Empty));
        Assert.Equal(previous.ThemeId, restarted.Selection.ThemeId);
        Assert.Equal(previous.FontScale, restarted.Selection.FontScale);
        Assert.Equal(previous.Theme.Light, restarted.Selection.PaletteFor(systemIsDark: false));
        Assert.Equal(previous.Theme.Dark, restarted.Selection.PaletteFor(systemIsDark: true));
        Assert.NotEqual(restarted.BodyBackground.Light, restarted.BodyBackground.Dark);
        Assert.Equal(1, preferences.Writes);
    }

    [Fact]
    public void NormalSettingsSelection_RoundTripsLightDarkThemeAndScaleWithoutChangingOtherChoices()
    {
        var preferences = new MemoryPreferences();
        var initial = ThemeAppearance.Load(preferences);

        var light = ThemeAppearance.Save(preferences,
            initial.Selection.WithTheme("seoul-pop").WithMode(ThemeMode.Light));
        Assert.Equal(ThemeMode.Light, light.Selection.Mode);
        Assert.Equal(light.Selection, ThemeAppearance.Load(preferences).Selection);
        Assert.Equal("#F7F8FF", light.BodyBackground.Light);
        Assert.Equal(1, preferences.Writes);

        var resized = ThemeAppearance.Save(preferences,
            light.Selection.WithFontScale(1.25));
        Assert.Equal(ThemeMode.Light, resized.Selection.Mode);
        Assert.Equal("seoul-pop", resized.Selection.ThemeId);
        var changedTheme = ThemeAppearance.Save(preferences,
            resized.Selection.WithTheme("forest"));
        Assert.Equal(ThemeMode.Light, changedTheme.Selection.Mode);
        Assert.Equal(1.25, changedTheme.Selection.FontScale);
        Assert.Equal("#F0FDF4", changedTheme.BodyBackground.Light);

        var dark = ThemeAppearance.Save(preferences,
            changedTheme.Selection.WithMode(ThemeMode.Dark));
        Assert.Equal("#0F1C13", dark.BodyBackground.Dark);
        Assert.Equal(dark.Selection, ThemeAppearance.Load(preferences).Selection);
        Assert.Equal(4, preferences.Writes);
    }

    [Fact]
    public void LegacyKeys_NormalizeInvalidPartsWithoutResettingOrSaving()
    {
        var preferences = new MemoryPreferences();
        preferences.Seed("AppAppearance", "invalid");
        preferences.Seed("AppTheme", "ocean");
        preferences.Seed("AppThemeMode", "LIGHT");
        preferences.Seed("AppFontScale", 1.5);

        var appearance = ThemeAppearance.Load(preferences);

        Assert.Equal("ocean", appearance.Selection.ThemeId);
        Assert.Equal(ThemeMode.Light, appearance.Selection.Mode);
        Assert.Equal(1.5, appearance.Selection.FontScale);
        Assert.Equal("#E0F2FE", appearance.CardSurface.Light);
        Assert.Equal("#155E75", appearance.CardSurface.Dark);
        Assert.Equal(0, preferences.Writes);

        preferences.Seed("AppTheme", "unknown");
        preferences.Seed("AppThemeMode", "invalid");
        preferences.Seed("AppFontScale", 4.0);
        var fallback = ThemeAppearance.Load(preferences);
        Assert.Equal(AppearanceSelection.Default, fallback.Selection);
        Assert.Equal(0, preferences.Writes);
    }

    [Fact]
    public void IsolatedPreviewAppearance_OverridesStoredSelectionWithoutChangingPreferences()
    {
        var preferences = new MemoryPreferences();
        preferences.Seed("AppAppearance", "v1.seoul-pop.dark.100");

        var appearance = ThemeAppearance.Load(preferences, "v1.flatly.light.150");

        Assert.Equal("flatly", appearance.Selection.ThemeId);
        Assert.Equal(ThemeMode.Light, appearance.Selection.Mode);
        Assert.Equal(1.5, appearance.Selection.FontScale);
        Assert.Equal("Lato-Regular", appearance.FontPostScriptName(400));
        Assert.Equal("v1.seoul-pop.dark.100",
            preferences.Get("AppAppearance", string.Empty));
        Assert.Equal(0, preferences.Writes);
        Assert.Throws<ArgumentException>(() =>
            ThemeAppearance.Load(preferences, "v1.nonexistent.light.150"));
        var compact = ThemeAppearance.Load(preferences, "v1.sketchy.light.85");
        Assert.Equal(0.85, compact.Selection.FontScale);
        Assert.Equal("Neucha", compact.FontPostScriptName(700));
        Assert.Equal(14.45, Typography.For(
            TextRole.Body1, 402, compact.Selection.FontScale,
            compact.Selection.ThemeId).Size, 2);
        Assert.Equal(0, preferences.Writes);

        var fixtureRestart = ThemeAppearance.Load(preferences,
            "v1.flatly.light.150", preferStoredPreviewAppearance: true);
        Assert.Equal("v1.seoul-pop.dark.100",
            fixtureRestart.Selection.ToToken());
        Assert.Equal(0, preferences.Writes);
    }

    [Fact]
    public void EveryExistingTheme_HasItsOwnPairedColors_AndActualSourceFontRoles()
    {
        foreach (var theme in ThemeCatalog.All)
        {
            var appearance = ThemeAppearance.FromSelection(
                new AppearanceSelection(theme.Id, ThemeMode.Dark, 1));
            Assert.Equal(theme.Light.Primary.Hex, appearance.Primary.Light);
            Assert.Equal(theme.Dark.Primary.Hex, appearance.Primary.Dark);
            Assert.Equal(theme.Light.Surface.Hex, appearance.BodyBackground.Light);
            Assert.Equal(theme.Dark.Surface.Hex, appearance.BodyBackground.Dark);
            Assert.StartsWith("#", appearance.CardSurface.Light);
            Assert.StartsWith("#", appearance.CardSurface.Dark);
        }

        var slate = ThemeAppearance.FromSelection(
            new AppearanceSelection("slate", ThemeMode.Light, 1));
        Assert.Equal("#272B30", slate.BodyBackground.Light);
        Assert.Equal("#31353A", slate.CardSurface.Dark);
        Assert.Equal("#32383E", slate.PlainCardSurface.Light);
        Assert.Equal("#32383E", slate.PlainCardSurface.Dark);
        Assert.Null(slate.FontPostScriptName(400));
        var sketchy = ThemeAppearance.FromSelection(
            new AppearanceSelection("sketchy", ThemeMode.Dark, 1));
        Assert.Equal("Neucha", sketchy.FontPostScriptName(700));
        Assert.Equal("CabinSketch-Regular",
            sketchy.FontPostScriptName(500, sourceHeading: true));
        Assert.Equal("CabinSketch-Bold",
            sketchy.FontPostScriptName(700, strongElement: true));
        var flatly = ThemeAppearance.FromSelection(
            new AppearanceSelection("flatly", ThemeMode.Dark, 1));
        Assert.Equal("Lato-Regular", flatly.FontPostScriptName(400));
        Assert.Equal("Lato-Bold", flatly.FontPostScriptName(600));
        var vapor = ThemeAppearance.FromSelection(
            new AppearanceSelection("vapor", ThemeMode.Light, 1));
        Assert.Equal("#FFFFFF", vapor.PlainCardText.Light);
        Assert.Equal("#FFFFFF", vapor.PlainCardText.Dark);
        Assert.Equal(vapor.BodyBackground, vapor.PlainCardSurface);
        Assert.Equal(2.4, vapor.BootstrapRadius);
        Assert.Equal(25, sketchy.BootstrapRadius);
        Assert.Equal(6, flatly.BootstrapRadius);
    }

    [Theory]
    [InlineData("seoul-pop", "#12B886", "#21D6A4")]
    [InlineData("ocean", "#06B6D4", "#2DD4BF")]
    [InlineData("forest", "#F59E0B", "#FBBF24")]
    [InlineData("sunset", "#DB2777", "#F472B6")]
    [InlineData("monochrome", "#6B7280", "#9CA3AF")]
    [InlineData("moeum", "#8F5F49", "#A06F57")]
    [InlineData("flatly", "#95A5A6", "#95A5A6")]
    [InlineData("vapor", "#EA39B8", "#EA39B8")]
    public void ResourceRowSeparatorsFollowSourceBorderSecondaryForEachTheme(
        string theme, string light, string dark)
    {
        var appearance = ThemeAppearance.FromSelection(
            new AppearanceSelection(theme, ThemeMode.System, 1));

        Assert.Equal(new ColorPair(light, dark), appearance.BorderSecondary);
    }

    [Fact]
    public void Moeum_HasDarkTextOnItsOrange_ADarkerOrangeForText_AndItsOwnFaces()
    {
        var moeum = ThemeAppearance.FromSelection(AppearanceSelection.Default.WithTheme("moeum"));
        var orange = new ColorPair("#FF7F4D", "#FF7F4D");
        var ink = new ColorPair("#2A0F05", "#2A0F05");
        Assert.Equal((orange, ink), (moeum.Primary, moeum.OnPrimary));
        Assert.Equal((orange, ink), (moeum.BootstrapPrimaryFill, moeum.BootstrapPrimaryForeground));
        Assert.Equal(new ColorPair("#B23A0A", "#FF7F4D"), moeum.PrimaryText);
        Assert.Equal(new ColorPair("#0B6B43", "#6FDDA6"), moeum.Success);
        Assert.Equal(moeum.Success, moeum.BootstrapSuccessOutlineBorder);
        // Red is too close to this orange for a wrong answer.
        Assert.Equal(moeum.Text, moeum.Wrong);
        Assert.Equal(new ColorPair("#FFF9F3", "#43200F"), moeum.TileSurface);
        Assert.Equal(new ColorPair("#FFFFFF", "#2A0F05"), moeum.ProminentDangerText);
        Assert.Equal(new ColorPair("#B23A0A", "#B23A0A"), moeum.SwipeFill);

        Assert.Equal("InstrumentSans-Regular", moeum.FontPostScriptName(400));
        Assert.Equal("InstrumentSans-Medium", moeum.FontPostScriptName(500));
        Assert.Equal("InstrumentSans-SemiBold", moeum.FontPostScriptName(600));
        Assert.Equal("InstrumentSans-Bold", moeum.FontPostScriptName(700));
        Assert.Equal("BricolageGrotesque-ExtraBold", moeum.FontPostScriptName(500, sourceHeading: true));
        Assert.Equal(800, moeum.FontWeight(500, sourceHeading: true));
        Assert.True(moeum.TakesHeadingFace(TextRole.LargeTitle, heading: true));
        Assert.True(moeum.TakesHeadingFace(TextRole.StatNumber, heading: false));
        Assert.False(moeum.TakesHeadingFace(TextRole.Title3, heading: true));
        Assert.False(moeum.TakesHeadingFace(TextRole.LargeTitle, heading: false));

        var seoul = ThemeAppearance.FromSelection(AppearanceSelection.Default.WithTheme("seoul-pop"));
        Assert.Equal(new ColorPair("#12B886", "#12B886"), seoul.Success);
        Assert.Equal(new ColorPair("#E13B30", "#E13B30"), seoul.Danger);
        Assert.Equal(new ColorPair("#FFC233", "#FFC233"), seoul.Warning);
        Assert.Equal(seoul.ElevatedSurface, seoul.TileSurface);
        Assert.Equal(seoul.OnPrimary, seoul.ProminentDangerText);
        Assert.Equal((seoul.Primary, seoul.Accent), (seoul.SwipeFill, seoul.SwipeAccentFill));
        Assert.True(seoul.TakesHeadingFace(TextRole.Caption1, heading: true));
    }

    [Fact]
    public void PlainCards_ListRows_AndAlertsFollowTheirOwnSourceCssRules()
    {
        var seoul = ThemeAppearance.FromSelection(AppearanceSelection.Default.WithTheme("seoul-pop"));
        Assert.Equal(seoul.BodyBackground, seoul.PlainCardSurface);
        Assert.Equal(seoul.BodyBackground, seoul.ListRowSurface);
        Assert.NotEqual(seoul.CardSurface, seoul.PlainCardSurface);
        Assert.Equal(new ColorPair("#F8D7DA", "#2C0B0E"),
            seoul.DangerAlertFill);
        Assert.Equal(new ColorPair("#58151C", "#EA868F"),
            seoul.DangerAlertText);
        Assert.Equal(new ColorPair("#D1E7DD", "#051B11"),
            seoul.SuccessAlertFill);
        Assert.Equal(new ColorPair("#A3CFBB", "#0F5132"),
            seoul.SuccessAlertBorder);

        var flatly = ThemeAppearance.FromSelection(
            AppearanceSelection.Default.WithTheme("flatly"));
        Assert.Equal(new ColorPair("#D1F2EB", "#05261F"),
            flatly.SuccessAlertFill);
        Assert.Equal(new ColorPair("#FADBD8", "#2E0F0C"),
            flatly.DangerAlertFill);
    }

    // Pinned iOS host selects Bootstrap 5.3.3 or themes/*.min.css. Their
    // .alert-info rules use the three --bs-info-*-subtle/emphasis variables.
    [Theory]
    [InlineData("seoul-pop", "#CFF4FC", "#032830",
        "#055160", "#6EDFF6", "#9EEAF9", "#087990")]
    [InlineData("ocean", "#CFF4FC", "#032830",
        "#055160", "#6EDFF6", "#9EEAF9", "#087990")]
    [InlineData("forest", "#CFF4FC", "#032830",
        "#055160", "#6EDFF6", "#9EEAF9", "#087990")]
    [InlineData("sunset", "#CFF4FC", "#032830",
        "#055160", "#6EDFF6", "#9EEAF9", "#087990")]
    [InlineData("monochrome", "#CFF4FC", "#032830",
        "#055160", "#6EDFF6", "#9EEAF9", "#087990")]
    [InlineData("flatly", "#D6EAF8", "#0A1E2C",
        "#153D58", "#85C1E9", "#AED6F1", "#1F5B83")]
    [InlineData("sketchy", "#D1ECF1", "#052025",
        "#09414A", "#74C7D4", "#A2DAE3", "#0E616E")]
    [InlineData("slate", "#DEF2F8", "#12262C",
        "#244D59", "#9DD9EB", "#BDE6F2", "#377385")]
    [InlineData("vapor", "#D1ECFD", "#052031",
        "#0B4162", "#76C7FA", "#A4DAFB", "#106194")]
    [InlineData("brite", "#D3F6FB", "#072A2F",
        "#0E545F", "#7AE4F4", "#A7EDF8", "#147E8E")]
    public void InfoAlerts_UseExactPinnedIosStylesheetTokens(
        string theme, string lightFill, string darkFill,
        string lightText, string darkText,
        string lightBorder, string darkBorder)
    {
        var appearance = ThemeAppearance.FromSelection(
            AppearanceSelection.Default.WithTheme(theme));
        Assert.Equal(new ColorPair(lightFill, darkFill),
            appearance.InfoAlertFill);
        Assert.Equal(new ColorPair(lightText, darkText),
            appearance.InfoAlertText);
        Assert.Equal(new ColorPair(lightBorder, darkBorder),
            appearance.InfoAlertBorder);
    }

    // Pinned bootstrap.css .btn-primary/.btn-outline-success, themes/*.min.css,
    // and app.css:722-725 (dark outline) / :1054-1063 (phone small padding).
    [Theory]
    [InlineData("seoul-pop", "#0D6EFD", "#0D6EFD", "#FFFFFF",
        "#0D6EFD", "#FFFFFF", "#198754", "#198754", 4)]
    [InlineData("ocean", "#0D6EFD", "#0D6EFD", "#FFFFFF",
        "#0D6EFD", "#FFFFFF", "#198754", "#198754", 4)]
    [InlineData("forest", "#0D6EFD", "#0D6EFD", "#FFFFFF",
        "#0D6EFD", "#FFFFFF", "#198754", "#198754", 4)]
    [InlineData("sunset", "#0D6EFD", "#0D6EFD", "#FFFFFF",
        "#0D6EFD", "#FFFFFF", "#198754", "#198754", 4)]
    [InlineData("monochrome", "#0D6EFD", "#0D6EFD", "#FFFFFF",
        "#0D6EFD", "#FFFFFF", "#198754", "#198754", 4)]
    [InlineData("flatly", "#2C3E50", "#2C3E50", "#FFFFFF",
        "#2C3E50", "#FFFFFF", "#18BC9C", "#18BC9C", 4)]
    [InlineData("sketchy", "#333333", "#F8F9FA", "#FFFFFF",
        "#333333", "#000000", "#28A745", "#28A745", 15)]
    [InlineData("vapor", "#6F42C1", "#6F42C1", "#FFFFFF",
        "#6F42C1", "#FFFFFF", "#3CF281", "#FFFFFF", 0.8)]
    [InlineData("slate", "#3A3F44", "#3A3F44", "#FFFFFF",
        "#3A3F44", "#FFFFFF", "#62C462", "#62C462", 4)]
    [InlineData("brite", "#A2E436", "#A2E436", "#000000",
        "#000000", "#000000", "#000000", "#000000", 4)]
    public void SourceBootstrapButtonClasses_UseSelectedStylesheetNotThemeRoot(
        string theme, string primaryLight, string primaryDark,
        string foregroundLight, string borderDark, string foregroundDark,
        string successLight, string successForegroundLight, double smallRadius)
    {
        var appearance = ThemeAppearance.FromSelection(
            AppearanceSelection.Default.WithTheme(theme));

        Assert.Equal(new ColorPair(primaryLight, primaryDark),
            appearance.BootstrapPrimaryFill);
        Assert.Equal(new ColorPair(
                theme == "brite" ? "#000000" : primaryLight, borderDark),
            appearance.BootstrapPrimaryBorder);
        Assert.Equal(theme == "brite"
                ? appearance.BootstrapPrimaryFill : appearance.BootstrapPrimaryBorder,
            appearance.BootstrapPrimaryDisabledBorder);
        Assert.Equal(theme is "brite" or "sketchy" ? 2 : 1,
            appearance.BootstrapPrimaryBorderWidth);
        Assert.Equal(theme is "brite" or "sketchy" ? 2 : 1,
            appearance.BootstrapBaseButtonBorderWidth);
        Assert.Equal(theme == "brite"
                ? new ColorPair("#000000", "#000000") : appearance.Border,
            appearance.BootstrapButtonBorder);
        Assert.Equal(theme == "brite"
                ? new ColorPair("#FFFFFF", "#FFFFFF") : null,
            appearance.BootstrapOutlineSecondaryFill);
        Assert.Equal(new ColorPair(foregroundLight, foregroundDark),
            appearance.BootstrapPrimaryForeground);
        Assert.Equal(new ColorPair(successLight, "#12B886"),
            appearance.BootstrapSuccessOutlineBorder);
        Assert.Equal(new ColorPair(successForegroundLight, "#12B886"),
            appearance.BootstrapSuccessOutlineForeground);
        Assert.Equal(theme == "brite"
                ? new ColorPair("#68D391", "#68D391") : null,
            appearance.BootstrapSuccessOutlineFill);
        Assert.Equal(smallRadius, appearance.BootstrapSmallButtonRadius);
        Assert.Equal(16, appearance.BootstrapSmallButtonHorizontalPadding(402));
        Assert.Equal(theme == "brite" ? 12 : 8,
            appearance.BootstrapSmallButtonHorizontalPadding(834));
    }

    [Fact]
    public void SeoulPopSignInAndQuizOutline_AreNotGenericSourceButtonColors()
    {
        var appearance = ThemeAppearance.FromSelection(AppearanceSelection.Default.WithTheme("seoul-pop"));
        Assert.Equal("#6B8CFF", appearance.Primary.Dark);
        Assert.Equal("#081022", appearance.OnPrimary.Dark);
        Assert.Equal("#0D6EFD", appearance.BootstrapPrimaryFill.Dark);
        Assert.Equal("#FFFFFF", appearance.BootstrapPrimaryForeground.Dark);
        Assert.Equal("#12B886", appearance.BootstrapSuccessOutlineBorder.Dark);
        Assert.Null(appearance.BootstrapSuccessOutlineFill);
    }

    [Fact]
    public void SuccessOutlineStroke_UsesSelectedCssWidthWithoutScreenScale()
    {
        foreach (var theme in ThemeCatalog.All)
        {
            var light = ThemeAppearance.FromSelection(
                new AppearanceSelection(theme.Id, ThemeMode.Light, 1));
            var dark = ThemeAppearance.FromSelection(
                new AppearanceSelection(theme.Id, ThemeMode.Dark, 1));
            var expected = theme.Id is "vapor" or "brite" or "sketchy" ? 2d : 1d;

            Assert.Equal(expected, light.BootstrapSuccessOutlineBorderWidth);
            Assert.Equal(expected, dark.BootstrapSuccessOutlineBorderWidth);
        }
    }

    [Fact]
    public void SketchySuccessOutlineKeepsSourceColorsAndTwoPointStroke()
    {
        var appearance = ThemeAppearance.FromSelection(
            new AppearanceSelection("sketchy", ThemeMode.Light, 1));

        Assert.Equal(new ColorPair("#28A745", "#12B886"),
            appearance.BootstrapSuccessOutlineBorder);
        Assert.Equal(appearance.BootstrapSuccessOutlineBorder,
            appearance.BootstrapSuccessOutlineForeground);
        Assert.Null(appearance.BootstrapSuccessOutlineFill);
        Assert.Equal(2, appearance.BootstrapSuccessOutlineBorderWidth);
        Assert.Equal(2, appearance.BootstrapPrimaryBorderWidth);
        Assert.Equal(appearance.Border, appearance.BootstrapButtonBorder);
        Assert.Null(appearance.BootstrapOutlineSecondaryFill);
        Assert.Equal(15, appearance.BootstrapSmallButtonRadius);
    }

    [Fact]
    public void BriteDisabledSignInRetainsItsClassBorderInsteadOfLateEnabledOverride()
    {
        var appearance = ThemeAppearance.FromSelection(
            new AppearanceSelection("brite", ThemeMode.Light, 1));

        Assert.Equal(new ColorPair("#000000", "#000000"),
            appearance.BootstrapPrimaryBorder);
        Assert.Equal(new ColorPair("#A2E436", "#A2E436"),
            appearance.BootstrapPrimaryDisabledBorder);
        Assert.Equal(2, appearance.BootstrapPrimaryBorderWidth);
        Assert.Equal(new ColorPair("#000000", "#12B886"),
            appearance.BootstrapSuccessOutlineBorder);
        Assert.Equal(new ColorPair("#68D391", "#68D391"),
            appearance.BootstrapSuccessOutlineFill);
        Assert.Equal(new ColorPair("#000000", "#12B886"),
            appearance.BootstrapSuccessOutlineForeground);
        Assert.Equal(2, appearance.BootstrapSuccessOutlineBorderWidth);
        Assert.Equal(new ColorPair("#000000", "#000000"),
            appearance.BootstrapButtonBorder);
        Assert.Equal(new ColorPair("#FFFFFF", "#FFFFFF"),
            appearance.BootstrapOutlineSecondaryFill);
    }

    [Fact]
    public void DisabledCustomButtons_UseTheWebKitComputedInheritedInkAndClearFill()
    {
        foreach (var theme in new[] { "brite", "sketchy" })
        {
            var appearance = ThemeAppearance.FromSelection(
                new AppearanceSelection(theme, ThemeMode.Light, 1));
            Assert.Equal(new ColorPair("#212529", "#DEE2E6"),
                appearance.Text);
            Assert.NotEqual(appearance.Primary, appearance.Text);
        }
        Assert.Equal(new ColorPair("#FFFFFF", "#FFFFFF"),
            ThemeAppearance.FromSelection(
                AppearanceSelection.Default.WithTheme("brite"))
                .BootstrapNeutralDisabledBorder);
        Assert.Equal(new ColorPair("#555555", "#555555"),
            ThemeAppearance.FromSelection(
                AppearanceSelection.Default.WithTheme("sketchy"))
                .BootstrapNeutralDisabledBorder);
    }

    [Fact]
    public void SketchyDarkLogin_ChangesOnlyItsDisabledFillToken()
    {
        var sketchy = ThemeAppearance.FromSelection(
            AppearanceSelection.Default.WithTheme("sketchy"));
        Assert.Equal(new ColorPair("#333333", "#F8F9FA"),
            sketchy.BootstrapPrimaryFill);
        Assert.Equal(new ColorPair("#333333", "#AAAAAA"),
            sketchy.BootstrapPrimaryDisabledFill);
        Assert.Equal(new ColorPair("#333333", "#333333"),
            sketchy.BootstrapPrimaryDisabledBorder);
        var brite = ThemeAppearance.FromSelection(
            AppearanceSelection.Default.WithTheme("brite"));
        Assert.Equal(brite.BootstrapPrimaryFill, brite.BootstrapPrimaryDisabledFill);
    }

    [Theory]
    [InlineData(402, 16)]
    [InlineData(767.98, 16)]
    [InlineData(768, 14)]
    [InlineData(1024, 14)]
    public void CustomButtonPadding_FollowsTheSourceMobileCascade(
        double viewportWidth, double expected) =>
        Assert.Equal(expected,
            ThemeAppearance.BootstrapCustomButtonHorizontalPadding(viewportWidth));

    [Fact]
    public void GroupCorners_RetainOnlyRealExteriorAxesForEachSourceClass()
    {
        var brite = ThemeAppearance.FromSelection(
            AppearanceSelection.Default.WithTheme("brite"));
        Assert.Equal(new ButtonCornerRadii(6, 6, 0, 0, 0, 0, 6, 6),
            brite.GroupCorners(ButtonGroupClass.Custom,
                ButtonGroupPosition.First));
        Assert.Equal(new ButtonCornerRadii(0, 0, 4, 4, 4, 4, 0, 0),
            brite.GroupCorners(ButtonGroupClass.Small,
                ButtonGroupPosition.Last));
        var sketchy = ThemeAppearance.FromSelection(
            AppearanceSelection.Default.WithTheme("sketchy"));
        Assert.Equal(new ButtonCornerRadii(25, 25, 0, 0, 0, 0, 25, 25),
            sketchy.GroupCorners(ButtonGroupClass.Custom,
                ButtonGroupPosition.First));
        Assert.Equal(new ButtonCornerRadii(0, 0, 25, 225, 225, 25, 0, 0),
            sketchy.GroupCorners(ButtonGroupClass.Outline,
                ButtonGroupPosition.Last));
        Assert.Equal(new ButtonCornerRadii(255, 25, 0, 0, 0, 0, 25, 255),
            sketchy.GroupCorners(ButtonGroupClass.Small,
                ButtonGroupPosition.First));
        Assert.Equal(default(ButtonCornerRadii),
            sketchy.GroupCorners(ButtonGroupClass.Custom,
                ButtonGroupPosition.Middle));
    }

    [Fact]
    public void InputAtTextScaleAppliesTheAppTextSizeOneTime()
    {
        // 16 pt mobile Input; the app text size 1.25 and Large (17 pt) system text: 20 pt, not 25.
        Assert.Equal(new TextMetrics(20, 400, 1.5),
            Typography.InputAtTextScale(402, 1.25, 3));
        // Accessibility5 (53 pt) multiplies the same 20 pt by 53/17.
        Assert.Equal(20 * 53 / 17.0, Typography.InputAtTextScale(402, 1.25, 11).Size, 6);
    }

    [Fact]
    public void SketchyInheritsNeuchaBodyWeightButKeepsSourceButtonAndHeadingWeights()
    {
        Assert.Equal(new TextMetrics(17, 700, 1.29),
            Typography.For(TextRole.Body1, 402, 1, "sketchy"));
        Assert.Equal(new TextMetrics(16, 700, 1.5),
            Typography.For(TextRole.Input, 402, 1, "sketchy"));
        Assert.Equal(new TextMetrics(14, 400, 1.5),
            Typography.For(TextRole.Button, 402, 1, "sketchy"));
        Assert.Equal(new TextMetrics(22, 600, 1.27),
            Typography.For(TextRole.Title2, 402, 1, "sketchy"));
        Assert.Equal(new TextMetrics(16, 600, 1.5),
            Typography.For(TextRole.ListTitle, 402, 1, "sketchy"));
    }

    [Fact]
    public void Typography_UsesTheLaterUnscaledPhoneDisplayWinner_AndScalesOtherRulesOnce()
    {
        Assert.Equal(new TextMetrics(24, 700, 1.17),
            Typography.For(TextRole.Display, 402, 1.5));
        Assert.Equal(new TextMetrics(63, 700, 1.17),
            Typography.For(TextRole.Display, 768, 1.5));
        Assert.Equal(new TextMetrics(90, 700, 1.17),
            Typography.For(TextRole.Display, 820, 1.5));
        Assert.Equal(new TextMetrics(36, 500, 1.21),
            Typography.For(TextRole.Title1, 402, 1.5));
        Assert.Equal(new TextMetrics(25.5, 400, 1.29),
            Typography.For(TextRole.Body1, 402, 1.5));
        Assert.Equal(new TextMetrics(24, 400, 1.5),
            Typography.For(TextRole.Input, 402, 1.5));
        Assert.Equal(new TextMetrics(23.212, 700, 1.2),
            Typography.For(TextRole.Brand, 402, 1.5));
        Assert.Equal(new TextMetrics(23.212, 700, 1.5),
            Typography.For(TextRole.StatNumber, 402, 1.5));
    }

    [Theory]
    [InlineData(402, 0.85, 23.212)]
    [InlineData(402, 1, 23.212)]
    [InlineData(402, 1.5, 23.212)]
    [InlineData(834, 1.5, 25.804)]
    [InlineData(1200, 1, 28)]
    [InlineData(1376, 1.5, 28)]
    public void BootstrapFluidFs3_DoesNotInheritTheAppFontScale(
        double width, double scale, double expected)
    {
        Assert.Equal(expected, Typography.For(
            TextRole.Brand, width, scale).Size, 3);
        Assert.Equal(expected, Typography.For(
            TextRole.StatNumber, width, scale).Size, 3);
        Assert.Equal(1.5, Typography.For(
            TextRole.StatNumber, width, scale).LineHeight);
    }

    [Theory]
    [InlineData(0.85)]
    [InlineData(1)]
    [InlineData(1.5)]
    public void BootstrapButtonAndInputKeepTheirEffectiveLineHeight(double scale)
    {
        Assert.Equal(new TextMetrics(14 * scale, 400, 1.5),
            Typography.For(TextRole.Button, 402, scale));
        Assert.Equal(new TextMetrics(16 * scale, 400, 1.5),
            Typography.For(TextRole.Input, 402, scale));
        Assert.Equal(1.2, Typography.For(
            TextRole.Badge, 402, scale).LineHeight);
        Assert.Equal(1, Typography.For(
            TextRole.BadgeSmall, 402, scale).LineHeight);
        Assert.Equal(24, Typography.For(
            TextRole.Display, 402, scale).Size);
    }

    [Theory]
    [InlineData(402, 1, 2)]
    [InlineData(767, 1, 2)]
    [InlineData(768, 2, 3)]
    [InlineData(820, 2, 3)]
    [InlineData(992, 3, 4)]
    public void Breakpoints_MatchOriginalResourceAndActivityGrid(
        double width, int resources, int activities)
    {
        Assert.Equal(resources, LayoutMetrics.ResourceColumns(width));
        Assert.Equal(activities, LayoutMetrics.ActivityColumns(width));
    }

    [Theory]
    // SwiftDynamicTypeSize: XSmall 0, Large 3, XXXLarge 6, Accessibility1 7, Accessibility5 11.
    [InlineData(0, 14.0 / 17)]
    [InlineData(3, 1.0)]
    [InlineData(6, 23.0 / 17)]
    [InlineData(7, 28.0 / 17)]
    [InlineData(11, 53.0 / 17)]
    [InlineData(-1, 1.0)]
    [InlineData(12, 1.0)]
    public void DynamicTypeScale_UsesAppleBodySizes(int size, double scale) =>
        Assert.Equal(scale, LayoutMetrics.DynamicTypeScale(size), 6);

    [Theory]
    // AF-D11 follow-up: "SS Agent ipad2" at 1032 pt portrait showed 4 columns with
    // labels broken mid-word at the largest accessibility size.
    [InlineData(1032, 3, 1.0, 4)]
    [InlineData(1032, 11, 1.0, 2)]
    [InlineData(1032, 7, 1.0, 2)]
    [InlineData(1032, 3, 1.5, 2)]
    [InlineData(1366, 3, 1.5, 3)]
    [InlineData(402, 3, 1.0, 2)]
    [InlineData(402, 11, 1.0, 1)]
    public void ActivityGrid_DropsColumnsAsTextGrows(
        double width, int dynamicType, double fontScale, int columns) =>
        Assert.Equal(columns, LayoutMetrics.ActivityColumns(width,
            LayoutMetrics.DynamicTypeScale(dynamicType) * fontScale));

    [Theory]
    [InlineData(402, false)]
    [InlineData(767, false)]
    [InlineData(768, true)]
    [InlineData(820, true)]
    [InlineData(992, true)]
    public void ListRows_HideMetadataOnPhonesAndShowItAtSourceMediumBreakpoint(
        double width, bool expected)
    {
        Assert.Equal(expected, LayoutMetrics.ShowResourceListMetadata(width));
    }

    private sealed class MemoryPreferences : IPreferencesService
    {
        private readonly Dictionary<string, object> _values =
            new(StringComparer.Ordinal);
        internal int Writes { get; private set; }

        internal void Seed<T>(string key, T value) where T : notnull =>
            _values[key] = value;

        public T Get<T>(string key, T defaultValue) =>
            _values.TryGetValue(key, out var value) && value is T typed
                ? typed : defaultValue;

        public void Set<T>(string key, T value)
        {
            Writes++;
            _values[key] = value!;
        }

        public void Remove(string key)
        {
            Writes++;
            _values.Remove(key);
        }

        public void Clear() => throw new NotSupportedException();
    }
}
