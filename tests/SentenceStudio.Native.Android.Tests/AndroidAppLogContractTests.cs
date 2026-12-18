using System.Reflection;
using System.Text.RegularExpressions;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// The Android app keeps its log in a file on the device as the iOS head does
/// (docs/native-app-log.md): the shared NativeFileLogProvider (its size and turnover rules),
/// one writer for the process, in the app's no-backup folder, beside logcat. Its failures and
/// statuses use the themed message block (iOS AppStyle.InlineMessage) instead of the old
/// StatusAlert surface. This reads the source; the emulator check reads the file.
/// </summary>
public sealed class AndroidAppLogContractTests
{
    [Fact]
    public void TheServiceHostWritesTheSharedFileLogBesideLogcat()
    {
        var host = Code("AndroidServiceHost.cs");
        var logging = host[host.IndexOf("services.AddLogging(logging =>", StringComparison.Ordinal)..];
        logging = logging[..logging.IndexOf("});", StringComparison.Ordinal)];
        Assert.Contains("logging.AddProvider(new AndroidLogProvider());", logging);
        Assert.Contains("AndroidAppLog.AddTo(logging, context);", logging);

        var log = Code("AndroidAppLog.cs");
        Assert.Contains("new NativeFileLogProvider(folder, Header(context))", log);
        // The shared provider's size limit and two files, not a copy of them.
        Assert.DoesNotMatch(@"\bmaxBytes\b|app\.log""|app\.previous\.log""", log);
        // One writer for the process, under a lock.
        Assert.Matches(new Regex(@"private static NativeFileLogProvider\? _file;"), log);
        Assert.Contains("lock (Gate)", log);
        Assert.Contains("if (_file is null && Folder(context) is { } folder)", log);
    }

    /// <summary>Never in an Auto Backup, as iOS keeps its log folder out of backups.</summary>
    [Fact]
    public void TheFileIsInTheNoBackupFolderAndNamesNoOwner()
    {
        var log = Code("AndroidAppLog.cs");
        Assert.Contains("context.NoBackupFilesDir?.AbsolutePath", log);
        Assert.Contains("internal const string FolderInNoBackup = \"Logs/SentenceStudio\";", log);
        Assert.DoesNotContain("FilesDir?.AbsolutePath", log.Replace("NoBackupFilesDir", string.Empty));
        Assert.DoesNotMatch(@"UserProfileId|ActiveProfileId|DeviceUserScopeProvider", log);
    }

    [Fact]
    public void FailuresAndStatusesUseTheThemedMessageBlock()
    {
        var visual = Code("AndroidSliceShell.Visual.cs");
        var status = visual[visual.IndexOf("private static ComposableNode StatusAlert(", StringComparison.Ordinal)..];
        status = status[..status.IndexOf(";\n", StringComparison.Ordinal)];
        Assert.Contains("MessageBlock(message,", status);
        Assert.DoesNotContain("DangerSurface", status);

        var messages = Code("AndroidSliceShell.Messages.Compose.cs");
        var block = messages[messages.IndexOf("private static ComposableNode MessageBlock(", StringComparison.Ordinal)..];
        block = block[..block.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.Contains("var colors = palette.Alert(kind);", block);
        Assert.Contains("Color = colors.Fill,", block);
        Assert.Contains("Border(1, colors.Border,", block);
        Assert.Contains("ClearAndSetSemantics(semantics => semantics.ContentDescription($\"{label}: {text}\"))", block);
        var banner = messages[messages.IndexOf("private static ComposableNode MessageBanner(", StringComparison.Ordinal)..];
        Assert.Contains("MessageBlock(message.Format(Localize), message.Kind, palette, automationId, compact: true)",
            banner[..banner.IndexOf(";\n", StringComparison.Ordinal)]);

        // The palette's alert colours are the shared theme table's, as on iOS.
        var theme = Code("AndroidVisualTheme.cs");
        foreach (var kind in new[] { "Success", "Info", "Warning", "Danger" })
            Assert.Contains($"{kind}Alert = AndroidAlertColors.From(colors.{kind}Alert),", theme);
    }

    private static string Code(string name) => File.ReadAllText(Path.Combine(Root, name));

    private static string Root => typeof(AndroidAppLogContractTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;
}
