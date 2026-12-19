using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace SentenceStudio.Native.iOS.Platform;

/// <summary>
/// Time since Main began, for the start-up lines in the app's log ("Startup: ..."). The time
/// before Main (the runtime's own start-up, where an interpreted CoreCLR build and a NativeAOT
/// build differ most) is measured from outside: the launch command's time against these lines'
/// timestamps (docs/nativeaot-data-plan-2026-12.md, phase 0 measurements). The process's start
/// time is not used: on iOS it came back later than Main.
/// </summary>
internal static class StartupClock
{
    private static readonly Stopwatch SinceMain = new();
    private static int _reported;

    /// <summary>Called first thing in Main.</summary>
    internal static void Begin() => SinceMain.Start();

    internal static void Mark(ILogger? logger, string milestone)
    {
        if (logger is null)
            return;
        logger.LogInformation("Startup: {Milestone} at {Elapsed} ms after Main began",
            milestone, SinceMain.ElapsedMilliseconds);
    }

    /// <summary>Marks a milestone only the first time it is reached in this process.</summary>
    internal static void MarkOnce(ILogger? logger, string milestone, int bit)
    {
        var mask = 1 << bit;
        if ((Interlocked.Or(ref _reported, mask) & mask) != 0)
            return;
        Mark(logger, milestone);
    }
}
