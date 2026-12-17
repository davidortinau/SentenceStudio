using System.Reflection;
using SentenceStudio.Native.Features.Settings;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// Settings by language on the Compose head (docs/settings-by-language.md): the cards at the top
/// of the Settings list draw the shared LanguageSettingsView and save through the shared
/// LanguageSettingsCoordinator, as iOS does. The Compose code needs the Android workload to run,
/// so these read the head's source the way its other contract tests do; what the coordinator and
/// the view decide is tested in NativeLanguageSettingsTests.
/// </summary>
public sealed class AndroidLanguageSettingsContractTests
{
    private const string Wiring = "AndroidSliceShell.LanguageSettings.cs";
    private const string Cards = "AndroidSliceShell.LanguageSettings.Compose.cs";

    [Fact]
    public void TheSettingsListOpensWithSettingsByLanguageAboveTheProfileRow()
    {
        var list = SourceSlice.FromTo(Source("AndroidSliceShell.SettingsPages.Compose.cs"),
            "private ComposableNode SettingsList(", "private static ComposableNode SettingsGroup(");
        var cards = list.IndexOf("foreach (var card in LanguageSettingsCards(palette))", StringComparison.Ordinal);
        var profile = list.IndexOf("SettingsProfileRow(palette,", StringComparison.Ordinal);
        Assert.True(cards >= 0 && profile > cards);
        // What the cards hold is the shared view, in the app's language now.
        Assert.Contains("LanguageSettingsView.From(overview, state.Scope, Localize)", Source(Cards));
    }

    [Fact]
    public void EveryControlCarriesItsSharedAutomationId()
    {
        var cards = Source(Cards);
        var ids = typeof(NativeLanguageSettingsAccess)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => field.Name)
            .ToArray();
        Assert.Contains(nameof(NativeLanguageSettingsAccess.Scope), ids);
        // The whole name: AppLanguage is not found in AppLanguageFixed.
        foreach (var id in ids)
            Assert.Matches($@"NativeLanguageSettingsAccess\.{id}\b", cards);
        foreach (var built in new[] { "LanguageRow(language)", "Own(id)", "Reset(id)", "Note(id)" })
            Assert.Contains($"NativeLanguageSettingsAccess.{built}", cards);
        // The picker is a Material segmented row whose segments are named by what they choose.
        Assert.Contains("MoreSegments(NativeLanguageSettingsAccess.Scope,", cards);
        Assert.Contains("segmentTag: LanguageScopeTag", cards);
        Assert.Contains("(scope.Length == 0 ? \"all\"", cards);
    }

    // "All lang..." at 150% text: a row that would cut a label is a menu, which shows it whole.
    [Fact]
    public void TheScopeRowIsAMenuWhenItWouldCutALabel()
    {
        var picker = SourceSlice.FromTo(Source(Cards),
            "private ComposableNode LanguageScopePicker(", "private static string LanguageScopeTag(");
        Assert.Contains("SettingsListWidthDp - 2 * (AndroidVisualTheme.PagePadding + AndroidVisualTheme.CardPadding)",
            picker);
        Assert.Contains("!NativeAdaptiveLayout.SegmentLabelsFit(rowWidth, WindowFontScale,", picker);
        var menu = picker.IndexOf("return MoreDropdown(\"settings.language.scope\", NativeLanguageSettingsAccess.Scope,",
            StringComparison.Ordinal);
        var segments = picker.IndexOf("MoreSegments(NativeLanguageSettingsAccess.Scope,", StringComparison.Ordinal);
        Assert.True(menu >= 0 && segments > menu);
        // The list is as wide as the window, or the pane it has beside an open page.
        Assert.Contains("private int SettingsListWidthDp => IsSettingsTwoPane ? SettingsListPaneWidth : WindowWidthDp;",
            Source("AndroidSliceShell.SettingsPages.Compose.cs"));
    }

    [Fact]
    public void EveryChangeGoesThroughTheSharedCoordinator()
    {
        var wiring = Source(Wiring);
        foreach (var call in new[]
                 {
                     "new LanguageSettingsCoordinator(", "settings.OpenAsync(owner, _lifetime.Token)",
                     "_languageSettings?.SelectScope(language)",
                     "settings.SetLevelAsync(name, stored, _lifetime.Token)",
                     "settings.SetSessionMinutesAsync(minutes, _lifetime.Token)",
                     "settings.SetAppLanguageAsync(choice, _lifetime.Token)",
                     "settings.ResetAsync(name, _lifetime.Token)",
                 })
            Assert.Contains(call, wiring);
        // No copy of the rules or of the store on this head.
        foreach (var file in new[] { Wiring, Cards })
        {
            var source = Source(file);
            Assert.DoesNotContain("SetLanguageSettingAsync(", source);
            Assert.DoesNotContain("SavePreferredSessionMinutesAsync(", source);
            Assert.DoesNotContain("SaveDisplayLanguageAsync(", source);
            Assert.DoesNotContain("WritesOwn(", source);
        }
    }

    [Fact]
    public void TheSettingsBelongToTheTrustedOwnerAndGoWithThem()
    {
        var wiring = Source(Wiring);
        var open = SourceSlice.FromTo(wiring, "private void OpenLanguageSettings()",
            "private void SelectLanguageSettingsScope(");
        // An absent or untrusted owner reads nothing, and what was shown closes.
        Assert.Contains("if (MoreOwner() is not { } owner)\n        {\n            _languageSettings?.Close();\n            return;",
            open);
        // Each Settings visit reads them again, also when the quiz settings stay open.
        var visit = SourceSlice.FromTo(Source("AndroidSliceShell.Tabs.cs"),
            "private void OpenSettingsTab()", "private void OpenLearningMode(");
        Assert.True(visit.IndexOf("OpenLanguageSettings();", StringComparison.Ordinal)
            < visit.IndexOf("if (_settings is { } current)", StringComparison.Ordinal));
        Assert.Contains("OpenLanguageSettings();", visit);
        // Sign-out and every owner change drop them with the other Settings state.
        var release = SourceSlice.FromTo(Source("AndroidSliceShell.More.cs"),
            "private void ReleaseMoreCoordinators()", "private void ReleaseMorePage(");
        Assert.Contains("ReleaseLanguageSettings();", release);
        Assert.Contains("settings.Dispose();", SourceSlice.From(wiring, "private void ReleaseLanguageSettings()"));
    }

    [Fact]
    public void ControlsWaitWhileAChangeOrAProfileSaveRuns()
    {
        var wiring = Source(Wiring);
        Assert.Contains("!Busy.Value && !IsSettingsPageBlocked && !IsLanguageSettingSaving;", wiring);
        Assert.Contains(
            "if (_disposed || Busy.Value || IsSettingsPageBlocked || _languageSettings is not { } settings)",
            wiring);
        var cards = Source(Cards);
        Assert.Contains("var enabled = LanguageSettingsEnabled;", cards);
        // A change at the server and a change that was not stored are said under the control.
        Assert.Contains("state.SavingAtServer == setting", cards);
        Assert.Contains("state.ErrorKey is { } key && state.ErrorSetting == setting", cards);
    }

    private static string Source(string name)
    {
        var root = typeof(AndroidLanguageSettingsContractTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;
        return File.ReadAllText(Path.Combine(root, name));
    }
}
