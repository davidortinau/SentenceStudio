using System.Reflection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Native.Diagnostics;
using AndroidContext = global::Android.Content.Context;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Where the Android app's log goes besides logcat, which the device keeps only briefly: a
/// file in the app's own storage, as the iOS head keeps one (<c>docs/native-app-log.md</c>). The
/// shared <see cref="NativeFileLogProvider"/> decides what is kept and turns the file over.
/// </summary>
/// <remarks>
/// Under the app's no-backup folder (<c>Context.NoBackupFilesDir</c>): private to the app,
/// beside its database, and never in an Auto Backup, as iOS marks its folder out of backups.
/// Some lines carry the learner's own data, so the file never leaves the device by itself.
/// It is read from a Debug build with
/// <c>adb shell run-as &lt;package&gt; cat no_backup/Logs/SentenceStudio/app.log</c>.
/// </remarks>
internal static class AndroidAppLog
{
    internal const string FolderInNoBackup = "Logs/SentenceStudio";

    private static readonly object Gate = new();
    private static NativeFileLogProvider? _file;

    /// <summary>The folder that holds <c>app.log</c> and <c>app.previous.log</c>; null without app storage.</summary>
    internal static string? Folder(AndroidContext context) =>
        context.NoBackupFilesDir?.AbsolutePath is { Length: > 0 } root
            ? Path.Combine(root, FolderInNoBackup)
            : null;

    /// <summary>The line that opens the file each run: which package and build, on which system.</summary>
    internal static string Header(AndroidContext context)
    {
        var (version, build) = AndroidTelemetry.PackageFacts(context);
        var commit = typeof(AndroidAppLog).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        var release = global::Android.OS.Build.VERSION.Release;
        var api = (int)global::Android.OS.Build.VERSION.SdkInt;
        return $"Log opened by {context.PackageName} {version} ({build}), build {commit}, "
            + $"Android {release} (API {api}).";
    }

    /// <summary>
    /// Adds the file to a service host's logging. One file writer for the process: the activity
    /// can be made again in the same process, each time with a service host of its own, and two
    /// writers must never share the file. A host does not dispose a provider it was handed.
    /// </summary>
    internal static void AddTo(ILoggingBuilder logging, AndroidContext context)
    {
        NativeFileLogProvider? file;
        lock (Gate)
        {
            if (_file is null && Folder(context) is { } folder)
                _file = new NativeFileLogProvider(folder, Header(context));
            file = _file;
        }
        if (file is null)
        {
            global::Android.Util.Log.Warn("SentenceStudio.Native",
                "The app's storage is unavailable, so the log is in logcat only.");
            return;
        }
        logging.AddProvider(file);
    }
}
