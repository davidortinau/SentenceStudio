namespace SentenceStudio.DeviceData.Sync;

/// <summary>
/// Which side of a sync failed, carried on the exception itself so callers that catch by type
/// (a network failure, a refused token) keep working: a failure marked here came while bringing
/// the server's changes down, after the server had answered this sync's upload. The sync notice
/// then says the latest changes did not arrive, not that the server isn't answering.
/// </summary>
public static class DeviceSyncFailure
{
    private const string StageKey = "SentenceStudio.DeviceSync.Stage";
    private const string Download = "download";

    /// <summary>Marks a failure of the download; returns false, for use as an exception filter.</summary>
    internal static bool MarkDownload(Exception exception)
    {
        if (exception is not OperationCanceledException && !exception.Data.IsReadOnly)
            exception.Data[StageKey] = Download;
        return false;
    }

    /// <summary>True when the sync failed bringing changes down after its upload was answered.</summary>
    public static bool IsDownload(Exception exception) =>
        exception.Data.Contains(StageKey) && Equals(exception.Data[StageKey], Download);
}
