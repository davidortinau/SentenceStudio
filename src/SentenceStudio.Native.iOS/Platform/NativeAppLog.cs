using System.Reflection;
using Foundation;
using Microsoft.Extensions.Logging;
using SentenceStudio.Native.Diagnostics;

namespace SentenceStudio.Native.iOS.Platform;

/// <summary>
/// Where the iOS app's log goes besides the console, which a phone discards (Captain,
/// 2026-11-30): a file in the app's own Library folder.
/// </summary>
/// <remarks>
/// Not the system log: some lines carry the learner's own data (a sync conflict prints the
/// row, the profile's email with it), which belongs in the app's container beside the
/// database that holds the same rows, and not in a log the system can put in a diagnostic
/// report. A line's time, to the millisecond with its offset, is enough to set it beside a
/// system log collected from the phone.
/// <para/>
/// The file is read from a Mac with no cable:
/// <c>xcrun devicectl device copy from --device &lt;udid&gt; --domain-type appDataContainer
/// --domain-identifier &lt;bundle id&gt; --source Library/Logs/SentenceStudio --destination &lt;folder&gt;</c>
/// (see <c>docs/native-app-log.md</c>).
/// </remarks>
internal static class NativeAppLog
{
    internal const string FolderInLibrary = "Logs/SentenceStudio";

    internal static string Folder()
    {
        var library = NSSearchPath.GetDirectories(
            NSSearchPathDirectory.LibraryDirectory, NSSearchPathDomain.User).FirstOrDefault()
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library");
        return Path.Combine(library, FolderInLibrary);
    }

    /// <summary>
    /// Which build, on which system: the app's version, its build number, the commit it was
    /// built from and the system's version. The file's first line and every line sent to
    /// Application Insights (<see cref="NativeTelemetry"/>) say the same.
    /// </summary>
    internal static (string Version, string Build, string Commit, string System) BuildFacts()
    {
        var bundle = NSBundle.MainBundle;
        var build = typeof(NativeAppLog).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return ($"{bundle.ObjectForInfoDictionary("CFBundleShortVersionString")}",
            $"{bundle.ObjectForInfoDictionary("CFBundleVersion")}",
            build ?? "unknown",
            NSProcessInfo.ProcessInfo.OperatingSystemVersionString);
    }

    /// <summary>The line that opens the file each run: which build, on which system.</summary>
    internal static string Header()
    {
        var (version, build, commit, system) = BuildFacts();
        return $"Log opened by {NSBundle.MainBundle.BundleIdentifier} "
            + $"{version} ({build}), build {commit}, {system}.";
    }

    internal static void AddTo(ILoggingBuilder logging)
    {
        var folder = Folder();
        KeepOutOfBackups(folder);
        logging.AddProvider(new NativeFileLogProvider(folder, Header()));
        // Beside the file, never in place of it: Warning and above, from a production
        // Release build only, without the learner's data (issue 545).
        NativeTelemetry.AddTo(logging);
    }

    /// <summary>
    /// Everything under Library except Caches goes into a device backup (iCloud or a Mac)
    /// unless it is marked. The log holds exception messages and some of the learner's
    /// rows, and a backup is no place for it. Marked every launch: the mark belongs to the
    /// folder and costs nothing to set again.
    /// </summary>
    private static void KeepOutOfBackups(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            using var url = NSUrl.FromFilename(folder);
            if (!url.SetResource(NSUrl.IsExcludedFromBackupKey, NSNumber.FromBoolean(true), out var error))
                Console.Error.WriteLine(
                    $"The log folder could not be kept out of backups ({error?.LocalizedDescription}).");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The file provider meets the same folder next and reports in its own way.
            Console.Error.WriteLine($"The log folder could not be prepared ({ex.GetType().Name}).");
        }
    }

    /// <summary>
    /// What no code caught reaches the log before the process ends, and a failed background
    /// task nobody awaited is not lost.
    /// </summary>
    internal static void WatchUnhandled(ILogger logger)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            logger.LogCritical(args.ExceptionObject as Exception,
                "An unhandled exception is ending the app (terminating: {Terminating}).",
                args.IsTerminating);
            // The file has the line already; the export batches, and the process is ending.
            NativeTelemetry.Flush(NativeTelemetry.EndingLimit);
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
            logger.LogError(args.Exception, "A background task failed and nothing observed it.");
    }
}
