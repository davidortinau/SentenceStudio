using System.Reflection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Native.Diagnostics;
using AndroidContext = global::Android.Content.Context;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The app's warnings and errors, sent to Application Insights beside logcat
/// (issue 630, as the iOS head does since issue 545; <c>docs/native-app-log.md</c>).
/// </summary>
/// <remarks>
/// Only a Release build made against the production API sends anything: the project file
/// writes the connection string into the assembly for that build alone
/// (<c>SentenceStudio.Native.Android.csproj</c>, from <c>SentenceStudio.AppLib/appsettings.Production.json</c>),
/// and a Debug build does not compile the registration at all. What is sent, and what is
/// withheld from it, is <see cref="NativeTelemetryLogProvider"/>'s.
/// </remarks>
internal static class AndroidTelemetry
{
    internal const string RoleName = "SentenceStudio.Native.Android";
    internal const string MetadataKey = "SentenceStudio.Native.TelemetryConnectionString";
    internal const string FolderInCache = "SentenceStudio/Telemetry";

    /// <summary>
    /// How long a flush may take when the activity stops. It runs off the main thread. A
    /// stopped app's process keeps running for a while before the system freezes it, and a
    /// batch not sent in that time is in the exporter's folder or goes with the next one.
    /// </summary>
    private static readonly TimeSpan LeavingLimit = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long the handler of an unhandled exception waits for the last lines to go. That
    /// handler can be on the main thread; two seconds is inside the system's patience for it
    /// and the process is ending either way. A line not sent in that time is in logcat only.
    /// </summary>
    internal static readonly TimeSpan EndingLimit = TimeSpan.FromSeconds(2);

    private static readonly object Gate = new();
    private static NativeTelemetryLogProvider? _export;
    private static ILogger? _logger;
    private static bool _watching;
    private static object? _lastUnhandled;

    /// <summary>
    /// Adds the export to a service host's logging. One export for the process: the activity
    /// can be made again in the same process, each time with a service host of its own, and
    /// every host is handed the same provider (a host does not dispose a provider it was
    /// handed, so the next one can use it).
    /// </summary>
    internal static void AddTo(ILoggingBuilder logging, AndroidContext context)
    {
#if !DEBUG
        NativeTelemetryLogProvider? export;
        lock (Gate)
            export = _export ??= NativeTelemetryLogProvider.TryCreate(Options(context));
        if (export is null)
            return;
        logging.AddProvider(export);
#endif
    }

    /// <summary>The connection string this build was given, or null: then nothing is sent.</summary>
    internal static string? ConnectionString()
    {
        var value = typeof(AndroidTelemetry).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == MetadataKey)?.Value;
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static NativeTelemetryOptions? Options(AndroidContext context)
    {
        if (ConnectionString() is not { } connection)
            return null;
        var (version, build) = PackageFacts(context);
        var commit = typeof(AndroidTelemetry).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var release = global::Android.OS.Build.VERSION.Release;
        var api = (int)global::Android.OS.Build.VERSION.SdkInt;
        var system = $"Android {release} (API {api})";
        return new NativeTelemetryOptions(
            connection, RoleName, version, build, commit ?? "unknown", system, Folder(context));
    }

    /// <summary>The version and build the package was installed with, as Settings shows the first.</summary>
    internal static (string Version, string Build) PackageFacts(AndroidContext context)
    {
        try
        {
            long noFlags = 0;
            var package = context.PackageManager?.GetPackageInfo(context.PackageName!,
                global::Android.Content.PM.PackageManager.PackageInfoFlags.Of(noFlags));
            return (package?.VersionName ?? "unknown",
                package is null ? "unknown" : $"{package.LongVersionCode}");
        }
        catch (global::Android.Content.PM.PackageManager.NameNotFoundException)
        {
            return ("unknown", "unknown");
        }
    }

    /// <summary>
    /// Where lines that could not be sent wait for the network. Under the app's cache
    /// directory: kept between runs, never in a backup, and the system may clear it when the
    /// device is short of space (the lines are then only in logcat). The exporter's own
    /// default is the temporary folder.
    /// </summary>
    internal static string Folder(AndroidContext context)
    {
        var cache = context.CacheDir?.AbsolutePath
            ?? throw new DirectoryNotFoundException("Android app cache storage is unavailable.");
        return Path.Combine(cache, FolderInCache);
    }

    /// <summary>
    /// The exporter batches, and a stopped app may not run again: what is waiting goes now.
    /// Never on the caller's thread (the main thread, in <c>MainActivity.OnStop</c>). The
    /// flush never throws and gives up by itself at its limit.
    /// </summary>
    internal static void FlushOnLeavingForeground()
    {
        if (_export is not { } export)
            return;
        _ = Task.Run(() => export.Flush(LeavingLimit));
    }

    /// <summary>Waits, no longer than <paramref name="limit"/>, for what is batched to go. Never throws.</summary>
    internal static void Flush(TimeSpan limit) => _export?.Flush(limit);

    /// <summary>
    /// What no code caught is logged (to logcat, and to the export when this build has one)
    /// and sent before the process ends, and a failed background task nobody awaited is not
    /// lost. Subscribed once for the process; the logger is the newest service host's.
    /// </summary>
    internal static void WatchUnhandled(ILogger logger)
    {
        lock (Gate)
        {
            _logger = logger;
            if (_watching)
                return;
            _watching = true;
        }
        // An exception thrown under a call from Java (most of the app: a tap, a lifecycle
        // callback) is raised here first; one on a thread of .NET's own only below.
        global::Android.Runtime.AndroidEnvironment.UnhandledExceptionRaiser += (_, args) =>
            Ending(args.Exception, terminating: true);
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Ending(args.ExceptionObject, args.IsTerminating);
        TaskScheduler.UnobservedTaskException += (_, args) =>
            _logger?.LogError(args.Exception, "A background task failed and nothing observed it.");
    }

    private static void Ending(object? exception, bool terminating)
    {
        // Both events can report the same exception on its way out: one line for it.
        if (exception is not null && ReferenceEquals(Interlocked.Exchange(ref _lastUnhandled, exception), exception))
            return;
        _logger?.LogCritical(exception as Exception,
            "An unhandled exception is ending the app (terminating: {Terminating}).", terminating);
        // logcat has the line already; the export batches, and the process is ending.
        Flush(EndingLimit);
    }
}
