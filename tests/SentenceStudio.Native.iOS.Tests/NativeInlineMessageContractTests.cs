using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// Source contracts for messages that stay on a screen and for the app's log (Captain,
/// 2026-11-30: "I want a better looking design for any inline messages ... surely it's not
/// just red text", and "make sure you have appropriate logging for this error that we
/// missed").
/// </summary>
public sealed class NativeInlineMessageContractTests
{
    /// <summary>
    /// The only places that still draw red text, and why each is not a message block: a count
    /// or a mark beside its number, the line under one password field, one row's own reason,
    /// and Sam's cards (which have their own failure presentation, issue 249).
    /// </summary>
    private static readonly string[] RedTextAllowed =
    [
        "Styling/SourceUiStyle.cs",
        "Features/Authentication/AccountViews.cs",
        "Features/Import/ImportContentView.cs",
        "Features/Sam/SamView.cs",
        "Features/Activities/VocabularyMatchingCompleteView.cs",
        "Features/Activities/MinimalPairsScreen.cs",
        "Features/Activities/FlashcardScreen.cs",
        "Features/Activities/ConversationScreen.cs",
        "Features/Activities/ClozeScreen.cs",
    ];

    [Fact]
    public void AFailureOnAScreenIsTheMessageBlockAndNeverPlainRedText()
    {
        var offenders = Directory.EnumerateFiles(HeadPath, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains("/obj/", StringComparison.Ordinal)
                && !path.Contains("/bin/", StringComparison.Ordinal))
            .Where(path => File.ReadAllText(path).Contains("SourceTextTone.Danger", StringComparison.Ordinal))
            .Select(path => Path.GetRelativePath(HeadPath, path).Replace('\\', '/'))
            .Except(RedTextAllowed)
            .Order()
            .ToArray();
        Assert.True(offenders.Length == 0,
            "Draw a failure with style.InlineMessage (or EmptyOrError), not red text: "
            + string.Join(", ", offenders));
    }

    [Theory]
    [InlineData("Features/Dashboard/TodaysPlanView.cs", "native.dashboard.status")]
    [InlineData("Features/Dashboard/DashboardLearningProgressView.cs", "native.dashboard.vocab.error")]
    [InlineData("Features/Dashboard/DashboardLearningProgressView.cs", "native.dashboard.numbers.error")]
    [InlineData("Features/Dashboard/ChooseOwnView.cs", "native.dashboard.chooseown.error")]
    [InlineData("Features/Activities/ActivityScreens.cs", "native.activity.open-failed.message")]
    [InlineData("Features/LearningResources/LearningResourcesView.cs", "native.resources.status")]
    [InlineData("App/ApplicationScene.Library.cs", "native.library.error")]
    public void AFailedLoadKeepsItsIdOnTheBlock(string file, string id)
    {
        // An id can name several states of one place (loading, empty, failed): one of them
        // is the block.
        var source = Source(file).Replace("_style.", "style.");
        var quoted = $"\"{id}\"";
        var found = false;
        for (var at = source.IndexOf(quoted, StringComparison.Ordinal); at >= 0 && !found;
             at = source.IndexOf(quoted, at + 1, StringComparison.Ordinal))
            found = source[Math.Max(0, at - 320)..at]
                .Contains("style.InlineMessage(NativeMessageKind.Error,", StringComparison.Ordinal);
        Assert.True(found, $"{id} in {file} is not drawn with style.InlineMessage.");
    }

    [Fact]
    public void AFormsErrorRowIsTheSameBlockWithNoRowSurfaceBehindIt()
    {
        var form = Source("Styling/NativeForm.cs");
        Assert.Contains("? style.InlineMessage(NativeMessageKind.Error, message,", form);
        Assert.Contains(".WithListRowBackgroundHidden()", form);
        Assert.DoesNotContain("exclamationmark.triangle.fill", form);
    }

    [Fact]
    public void TheBlockNamesItsKindAndUsesTheThemesAlertForThatKind()
    {
        var messages = Source("Styling/SourceUiMessages.cs");
        // The icon's spoken name is the kind, so the kind is never told by colour alone.
        Assert.Contains(".WithAccessibilityLabel(KindLabel(kind, text))", messages);
        Assert.Contains("style.Alert(Row(style, kind, message, text, compact, kind), kind, compact)",
            messages);
        // The text takes the alert's own text colour, as the web's alert does.
        Assert.Contains("var color = style.AlertColors(surface).Text;", messages);
        // An empty screen is not a failure and is not drawn as one.
        Assert.Contains("? style.Text(Views.Text(message), SourceTextRole.Body1, SourceTextTone.Secondary)",
            messages);
        // A block that is a row of a native list has no row surface behind it.
        foreach (var file in new[]
                 {
                     "Features/Activities/MinimalPairsScreen.cs",
                     "Features/LearningResources/LearningResourcesView.cs",
                     "Features/LearningResources/LearningResourceView.cs",
                     "Features/LearningResources/LearningResourceStudyHistoryView.cs",
                     "Features/LearningResources/LearningResourcesCoordinator.cs",
                     "App/ApplicationScene.Library.cs",
                 })
        {
            var source = Source(file);
            var at = source.IndexOf("InlineMessage(NativeMessageKind.Error,", StringComparison.Ordinal);
            Assert.True(at > 0, file);
            Assert.Contains(".WithListRowBackgroundHidden()", source[at..Math.Min(source.Length, at + 420)]);
        }

        var style = Source("Styling/SourceUiStyle.cs");
        foreach (var kind in new[] { "Success", "Info", "Warning" })
            Assert.Contains($"NativeMessageKind.{kind} => (appearance.{kind}AlertFill,", style);
        Assert.Contains("_ => (appearance.DangerAlertFill,", style);
        var appearance = Source("Styling/SourceUiAppearance.cs");
        Assert.Contains("new(LightColors.WarningAlert.Fill, DarkColors.WarningAlert.Fill)", appearance);
    }

    [Fact]
    public void TheAppsLogIsKeptOnThePhoneAndAFailedActionSaysWhereItHappened()
    {
        var services = Source("NativeServices.cs");
        Assert.Contains("NativeAppLog.AddTo(logging);", services);
        Assert.Contains("NativeAppLog.WatchUnhandled(", services);

        var log = Source("Platform/NativeAppLog.cs");
        Assert.Contains("new NativeFileLogProvider(folder, Header())", log);
        Assert.Contains("NSSearchPathDirectory.LibraryDirectory", log);
        // Library is backed up unless marked; the log is not for a backup.
        Assert.Contains("url.SetResource(NSUrl.IsExcludedFromBackupKey, NSNumber.FromBoolean(true)", log);
        Assert.Contains("AppDomain.CurrentDomain.UnhandledException +=", log);
        Assert.Contains("TaskScheduler.UnobservedTaskException +=", log);
        // Some lines carry the learner's own data (a sync conflict prints the row): the log
        // stays in the app's container and is not copied into the system log.
        Assert.DoesNotContain("OSLog", log);
        Assert.DoesNotContain("NSLog", log);
        Assert.DoesNotContain("UIKit", log);

        var controller = Source("App/ApplicationController.cs");
        Assert.Contains(
            "\"Native iOS SwiftUI action failed at {Destination} on tab {Tab} (Study {StudyPhase}, scene {ScenePhase}).\"",
            controller);
        var recovery = Source("App/ApplicationController.Recovery.cs");
        Assert.Contains("\"The app left the foreground at {Destination} on tab {Tab}", recovery);
        Assert.Contains("\"The app returned to the foreground after {AwaySeconds:F0} s", recovery);
        Assert.Contains("\"The failed action ({Failure}) was shown as {Shown} on tab {Tab}", recovery);
    }

    private static string Source(string relative) => File.ReadAllText(Path.Combine(HeadPath, relative));

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
