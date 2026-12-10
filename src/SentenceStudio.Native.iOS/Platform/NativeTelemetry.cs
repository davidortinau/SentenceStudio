using System.Reflection;
using Foundation;
using Microsoft.Extensions.Logging;
using SentenceStudio.Native.Diagnostics;

namespace SentenceStudio.Native.iOS.Platform;

/// <summary>
/// The app's warnings and errors, sent to Application Insights beside the file log
/// (issue 545; <c>docs/native-app-log.md</c>).
/// </summary>
/// <remarks>
/// Only a Release build made against the production API sends anything: the project file
/// writes the connection string into the assembly for that build alone
/// (<c>SentenceStudio.Native.iOS.csproj</c>, from <c>SentenceStudio.AppLib/appsettings.Production.json</c>),
/// and a Debug build does not compile the registration at all. What is sent, and what is
/// withheld from it, is <see cref="NativeTelemetryLogProvider"/>'s.
/// </remarks>
internal static class NativeTelemetry
{
    internal const string RoleName = "SentenceStudio.Native.iOS";
    internal const string MetadataKey = "SentenceStudio.Native.TelemetryConnectionString";
    internal const string FolderInCaches = "SentenceStudio/Telemetry";

    /// <summary>
    /// How long a flush may take when the app leaves the foreground. It runs off the main
    /// thread, inside the time the system grants an expiring activity (about 30 seconds).
    /// </summary>
    private static readonly TimeSpan LeavingLimit = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long the handler of an unhandled exception waits for the last lines to go. That
    /// handler can be on the main thread; two seconds is well inside the watchdog's patience
    /// and the process is ending either way. A line not sent in that time is in the file log.
    /// </summary>
    internal static readonly TimeSpan EndingLimit = TimeSpan.FromSeconds(2);

    private static NativeTelemetryLogProvider? _export;

    internal static void AddTo(ILoggingBuilder logging)
    {
#if !DEBUG
        var export = NativeTelemetryLogProvider.TryCreate(Options());
        if (export is null)
            return;
        _export = export;
        logging.AddProvider(export);
#endif
    }

    /// <summary>The connection string this build was given, or null: then nothing is sent.</summary>
    internal static string? ConnectionString()
    {
        var value = typeof(NativeTelemetry).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == MetadataKey)?.Value;
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static NativeTelemetryOptions? Options()
    {
        if (ConnectionString() is not { } connection)
            return null;
        var (version, build, commit, system) = NativeAppLog.BuildFacts();
        return new NativeTelemetryOptions(connection, RoleName, version, build, commit, system, Folder());
    }

    /// <summary>
    /// Where lines that could not be sent wait for the network. Under Caches: kept between
    /// runs, never in a backup, and the system may clear it when the phone is short of space
    /// (the lines are then only in the file log). The exporter's own default is the temporary
    /// folder, which the system empties far more readily.
    /// </summary>
    internal static string Folder()
    {
        var caches = NSSearchPath.GetDirectories(
            NSSearchPathDirectory.CachesDirectory, NSSearchPathDomain.User).FirstOrDefault()
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Caches");
        return Path.Combine(caches, FolderInCaches);
    }

    /// <summary>
    /// The exporter batches, and a suspended app sends nothing: what is waiting goes now.
    /// Never on the caller's thread (the main thread): the system runs the block on a queue
    /// of its own and keeps the app running until it returns.
    /// </summary>
    internal static void FlushOnLeavingForeground()
    {
        if (_export is not { } export)
            return;
#if MACOS
        // macOS has no expiring activity; a background activity keeps App Nap off during the flush.
        // The flush never throws; a fault is still observed so it is reported, not left unobserved.
        Task.Run(() => NSProcessInfo.ProcessInfo.PerformActivity(NSActivityOptions.Background,
                "Send the app's warnings and errors", () => export.Flush(LeavingLimit)))
            .ContinueWith(task => Console.Error.WriteLine(
                    $"Telemetry flush on leaving the foreground failed: {task.Exception?.GetBaseException()}"),
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
#elif IOS
        NSProcessInfo.ProcessInfo.PerformExpiringActivity(
            "Send the app's warnings and errors", expired =>
            {
                // Called a second time with true when the time has run out: nothing to do
                // then, the flush gives up by itself at its limit.
                if (!expired)
                    export.Flush(LeavingLimit);
            });
#endif
    }

    /// <summary>Waits, no longer than <paramref name="limit"/>, for what is batched to go. Never throws.</summary>
    internal static void Flush(TimeSpan limit) => _export?.Flush(limit);
}
