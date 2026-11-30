using System.Collections.Concurrent;
using System.Reflection;
using CoreFoundation;
using Foundation;
using SystemLog = CoreFoundation.OSLog;
using Microsoft.Extensions.Logging;
using SentenceStudio.Native.Diagnostics;

namespace SentenceStudio.Native.iOS.Platform;

/// <summary>
/// Where the iOS app's log goes besides the console, which a phone discards (Captain,
/// 2026-11-30): a file in the app's own Library folder and the system log.
/// </summary>
/// <remarks>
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

    /// <summary>The line that opens the file each run: which build, on which system.</summary>
    internal static string Header()
    {
        var bundle = NSBundle.MainBundle;
        var build = typeof(NativeAppLog).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return $"Log opened by {bundle.BundleIdentifier} "
            + $"{bundle.ObjectForInfoDictionary("CFBundleShortVersionString")} "
            + $"({bundle.ObjectForInfoDictionary("CFBundleVersion")}), build {build ?? "unknown"}, "
            + NSProcessInfo.ProcessInfo.OperatingSystemVersionString + ".";
    }

    internal static void AddTo(ILoggingBuilder logging)
    {
        logging.AddProvider(new NativeFileLogProvider(Folder(), Header()));
        logging.AddProvider(new SystemLogProvider(
            NSBundle.MainBundle.BundleIdentifier ?? "SentenceStudio.Native.iOS"));
    }

    /// <summary>
    /// What no code caught reaches the log before the process ends, and a failed background
    /// task nobody awaited is not lost.
    /// </summary>
    internal static void WatchUnhandled(ILogger logger)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            logger.LogCritical(args.ExceptionObject as Exception,
                "An unhandled exception is ending the app (terminating: {Terminating}).",
                args.IsTerminating);
        TaskScheduler.UnobservedTaskException += (_, args) =>
            logger.LogError(args.Exception, "A background task failed and nothing observed it.");
    }

    /// <summary>
    /// The same lines in the system log, so a log collected from the phone shows the app's own
    /// messages between the system's (its network and lifecycle events). An exception is
    /// only named here, by its types: the system log can leave the device in a diagnostic
    /// report and cuts a long line short. Its message and stack are in the file.
    /// </summary>
    private sealed class SystemLogProvider(string subsystem) : ILoggerProvider
    {
        private readonly ConcurrentDictionary<string, SystemLog> _logs = new(StringComparer.Ordinal);

        public ILogger CreateLogger(string categoryName) =>
            new SystemLogger(_logs.GetOrAdd(categoryName, name => new SystemLog(subsystem, name)),
                categoryName);

        public void Dispose()
        {
            foreach (var log in _logs.Values)
                log.Dispose();
            _logs.Clear();
        }
    }

    private sealed class SystemLogger(SystemLog log, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => NativeFileLogProvider.Accepts(category, logLevel);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;
            var message = formatter(state, exception);
            if (exception is not null)
                message = $"{message} ({NativeConnectionFailure.Describe(exception)})";
            // Default and Error are both kept on disk by the system; Info is not.
            log.Log(logLevel >= LogLevel.Warning ? OSLogLevel.Error : OSLogLevel.Default, message);
        }
    }
}
