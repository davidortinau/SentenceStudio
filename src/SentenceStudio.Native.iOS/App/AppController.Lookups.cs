using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Native.Features.Lookups;
using SentenceStudio.Services;

namespace SentenceStudio.Native.iOS.App;

/// <summary>
/// Source ApplicationController.Lookups (decision 4 B): Recent lookups pushed from the Vocabulary
/// list onto the Library stack, on the shared owner-gated <see cref="RecentLookupsCoordinator"/>.
/// </summary>
internal sealed partial class AppController
{
    private RecentLookupsCoordinator? _recentLookups;
    private bool _lookupsBusy;

    internal RecentLookupsCoordinator? RecentLookups =>
        _recentLookups is { IsOpen: true } lookups ? lookups : null;

    internal void OpenRecentLookups()
    {
        if (_disposed || _services is null || RecentLookups is not null
            || Vocabulary is not { IsFormOpen: false, DuplicatePanel: null, IsNavigationBlocked: false })
            return;
        if (!LeaveNewWord())
            return;
        var provider = _services.Provider;
        var scope = provider.GetRequiredService<DeviceUserScopeProvider>();
        if (!scope.TryGetUserProfileId(out var owner) || string.IsNullOrWhiteSpace(owner))
        {
            _logger?.LogWarning("Recent lookups navigation refused an absent owner.");
            return;
        }
        _recentLookups ??= new RecentLookupsCoordinator(
            provider.GetRequiredService<INativeLookupStore>(), scope,
            provider.GetRequiredService<NativePendingWrites>(),
            provider.GetRequiredService<ILogger<RecentLookupsCoordinator>>());
        _recentLookups.Changed -= OnRecentLookupsChanged;
        _recentLookups.Changed += OnRecentLookupsChanged;
        var lookups = _recentLookups;
        RunLookups(async () => await lookups.OpenAsync(owner, _lifetime.Token));
    }

    internal void ReloadRecentLookups()
    {
        if (RecentLookups is { } lookups)
            RunLookups(() => lookups.ReloadAsync(_lifetime.Token));
    }

    internal void AddRecentLookup(string lookupId, string resourceId)
    {
        if (RecentLookups is { } lookups)
            RunLookups(() => lookups.AddAsync(lookupId, resourceId, _lifetime.Token));
    }

    internal void DismissRecentLookupsNotice(long id)
    {
        if (RecentLookups is { State.Notice.Id: var shown } lookups && shown == id)
            lookups.DismissNotice();
    }

    /// <summary>The stack popped Recent lookups (Back or the swipe).</summary>
    internal void CloseRecentLookups()
    {
        _recentLookups?.Close();
        Publish();
    }

    /// <summary>Source RunWithFailure: one lookups action at a time, its failure shown where it happened.</summary>
    private void RunLookups(Func<Task> action)
    {
        if (_disposed || _lookupsBusy)
            return;
        RunLookupsAsync(action).Observe(OnRecentLookupsFailed);
    }

    private async Task RunLookupsAsync(Func<Task> action)
    {
        _lookupsBusy = true;
        try
        {
            await action();
        }
        finally
        {
            _lookupsBusy = false;
            Publish();
        }
    }

    private void OnRecentLookupsFailed(Exception error)
    {
        if (_disposed)
            return;
        _logger?.LogError(error, "Recent lookups action failed.");
        OnMain(() =>
        {
            if (_recentLookups is { IsOpen: true } lookups)
                lookups.ReportUnexpectedFailure();
            else
            {
                // Source ShowShellNotice: Sam's slot shows the notice over the Vocabulary page.
                _samSlotAnswerText = Text("Lookups_LoadFailed");
                _samSlotPhase = SamSlotPhase.Answered;
            }
            Publish();
        });
    }

    private void OnRecentLookupsChanged() => OnMain(Publish);

    private void ReleaseRecentLookups()
    {
        if (_recentLookups is not { } lookups)
            return;
        _recentLookups = null;
        lookups.Changed -= OnRecentLookupsChanged;
        lookups.Dispose();
    }
}
