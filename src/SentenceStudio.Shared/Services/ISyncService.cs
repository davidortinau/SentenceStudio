using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;

namespace SentenceStudio.Services;

public interface ISyncService
{
    Task InitializeDatabaseAsync();
    Task TriggerSyncAsync();
    bool IsInitialSyncInProgress { get; }
    event Action? InitialSyncCompleted;

    /// <summary>
    /// Synchronously marks an initial sync as in progress so consumers (e.g. MainLayout,
    /// Index dashboard) can render the sync overlay before <see cref="TriggerSyncAsync"/>
    /// has actually started running on a background task. Cleared by TriggerSyncAsync
    /// on completion or failure.
    /// </summary>
    void BeginInitialSync();
}

/// <summary>
/// Unlike the best-effort <see cref="ISyncService.TriggerSyncAsync"/>, this operation
/// waits for its own CoreSync run and propagates failures. It is only the sync half
/// of readiness: callers must separately verify the authenticated remote owner.
/// </summary>
public interface IRemoteSyncCompletion
{
    Task SynchronizeForReadinessAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Implemented by a local provider whose download can leave a local row that only an
/// upload sends to the server (for example a merge of two devices' concurrent progress).
/// <see cref="SyncService"/> then runs at most one follow-up pass in the same sync.
/// </summary>
public interface ISyncFollowUpSource
{
    /// <summary>Returns and clears whether the last download asked for a follow-up upload.</summary>
    bool TakeFollowUpRequest();
}

public class NoOpSyncService : ISyncService
{
    public Task InitializeDatabaseAsync() => Task.CompletedTask;
    public Task TriggerSyncAsync() => Task.CompletedTask;
    public bool IsInitialSyncInProgress => false;
    public event Action? InitialSyncCompleted;
    public void BeginInitialSync() { /* intentionally empty — no sync occurs in webapp */ }
}
