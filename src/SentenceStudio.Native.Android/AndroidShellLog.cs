using Microsoft.Extensions.Logging;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The shell's failure lines (to logcat and the on-phone file, <c>AndroidAppLog</c>), as
/// iOS logs them. Only the exception's type: a provider's message can carry request details, and
/// the file keeps a logged exception in full.
/// </summary>
internal static class AndroidShellLog
{
    public static void ActivityOpenFailed(ILogger log, Exception ex) =>
        log.LogError("Android activity open failed ({FailureType}).", ex.GetType().Name);

    public static void ReleasedActivityOpenEnded(ILogger log, Exception ex) =>
        log.LogInformation("A released activity's open ended with {FailureType}.", ex.GetType().Name);

    public static void ActivityExitFailed(ILogger log, Exception ex) =>
        log.LogError("Android activity exit failed ({FailureType}).", ex.GetType().Name);

    public static void NoticeSyncFailed(ILogger log, Exception ex) =>
        log.LogWarning("Sync now from a notice failed ({FailureType}).", ex.GetType().Name);

    public static void NoticeSyncAfterwardFailed(ILogger log, Exception ex) =>
        log.LogError("Sync now from a notice failed after the sync ({FailureType}).", ex.GetType().Name);
}
