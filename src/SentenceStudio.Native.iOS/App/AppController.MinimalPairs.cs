using CoreFoundation;
using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace SentenceStudio.Native.iOS.App;

/// <summary>
/// The Library's Minimal Pairs page (source ApplicationController.Library OpenLibraryPairs): the
/// pair list on the Library stack, with the create page or the listening session pushed over it,
/// all on the shared NativeMinimalPairsPresenter.
/// </summary>
internal sealed partial class AppController
{
    private IServiceScope? _pairsScope;
    private NativeMinimalPairsPresenter? _pairsPresenter;

    /// <summary>The open list while it has no pair, which is where words to make one from can be missing.</summary>
    internal object? EmptyPairs => PairsState is { Phase: NativePhase.Ready, List.IsEmpty: true } ? _pairsPresenter : null;
    private NativeMinimalPairsState _pairsState = new(NativePhase.Loading);
    // System Back popped the child page; it stays off the path until the list shows again.
    private bool _pairsChildDismissed;

    // Choose My Own opened Minimal Pairs on the Study stack (source StartActivity), not the Library.
    private bool _pairsOnStudy;

    internal bool IsPairsOpen => _pairsPresenter is not null;

    /// <summary>Grows with each open, so the list starts with an empty search each time.</summary>
    internal int PairsSession { get; private set; }

    internal bool IsStudyPairsOpen => IsPairsOpen && _pairsOnStudy;

    internal bool IsLibraryPairsOpen => IsPairsOpen && !_pairsOnStudy;

    internal NativeMinimalPairsState PairsState => _pairsState;

    // NativeMessage ids only grow, so a toast the learner closed or that timed out never returns.
    private long _pairsToastClosedId;

    /// <summary>
    /// Source scene toast (MinimalPairsScreen.Toast): the newest success or info notice, until
    /// its timer (the runtime Toast Duration, 3 s as ToastService) or a tap closes it.
    /// </summary>
    internal NativeMessage? PairsToast =>
        NativeMessages.LatestToast(_pairsState.Notices) is { } toast && toast.Id > _pairsToastClosedId
            ? toast : null;

    internal void ClosePairsToast(long id)
    {
        if (id <= _pairsToastClosedId)
            return;
        _pairsToastClosedId = id;
        Publish();
    }

    /// <summary>The create page or a session is pushed over the list.</summary>
    internal bool HasPairsChild => IsPairsOpen && !_pairsChildDismissed
        && _pairsState is { Phase: NativePhase.Ready, Destination: not NativeDestination.TodaysPlan }
        && _pairsState.Page != NativeMinimalPairsPage.List;

    /// <summary>
    /// The Library's Minimal Pairs row. The launch is the Choose My Own route, as in the old head.
    /// <paramref name="create"/> (the Create Pair quick add) opens the create page over the list.
    /// </summary>
    internal void OpenMinimalPairs(bool create = false)
    {
        if (_disposed || IsBusy || _services is null || IsLibraryPageOpen || IsPairsOpen)
            return;
        if (LibraryOwner() is not { } owner)
        {
            _logger?.LogWarning("Minimal Pairs navigation refused an absent or untrusted owner.");
            return;
        }
        var presenter = BeginPairs(onStudy: false);
        Publish();
        OpenPairsAsync(presenter, owner, create).Observe(error =>
        {
            _logger?.LogError(error, "Minimal Pairs could not open.");
            PairsOpenFailed(presenter);
        });
    }

    /// <summary>
    /// Choose My Own's Minimal Pairs tile (source StartActivity on the Study stack): the pair list
    /// on the Study stack for the launch the shared launch service made for the trusted owner.
    /// </summary>
    private void OpenStudyPairs(NativeActivityLaunch launch)
    {
        if (_disposed || _services is null || IsStudyPairsOpen)
            return;
        // One presenter at a time: the Library's pair list saves and closes first.
        if (IsLibraryPairsOpen)
            CloseMinimalPairs();
        var presenter = BeginPairs(onStudy: true);
        _logger?.LogInformation("NEXT_ACTIVITY {Route} opening.", launch.Route);
        Publish();
        OpenStudyPairsAsync(presenter, launch).Observe(error =>
        {
            _logger?.LogError(error, "Minimal Pairs could not open.");
            PairsOpenFailed(presenter);
        });
    }

    private async Task OpenStudyPairsAsync(NativeMinimalPairsPresenter presenter, NativeActivityLaunch launch) =>
        ApplyPairs(presenter, await presenter.OpenAsync(launch, _lifetime.Token));

    private NativeMinimalPairsPresenter BeginPairs(bool onStudy)
    {
        var scope = _services!.Provider.CreateScope();
        var presenter = scope.ServiceProvider.GetRequiredService<NativeMinimalPairsPresenter>();
        presenter.StateChanged += OnPairsStateChanged;
        _pairsScope = scope;
        _pairsPresenter = presenter;
        _pairsOnStudy = onStudy;
        PairsSession++;
        _pairsState = new(NativePhase.Loading);
        _pairsChildDismissed = false;
        return presenter;
    }

    private async Task OpenPairsAsync(NativeMinimalPairsPresenter presenter, string owner, bool create)
    {
        var selection = _dashboard?.SelectNavigationEntry();
        if (selection is null || selection.UserId != owner)
        {
            _logger?.LogWarning("Minimal Pairs refused an absent owner.");
            PairsOpenFailed(presenter);
            return;
        }
        var launch = await _services!.Provider.GetRequiredService<NativeActivityLaunchService>()
            .FromChooseOwnAsync(selection, NativeActivityCatalog.MinimalPairs, _lifetime.Token);
        if (launch is null || !ReferenceEquals(presenter, _pairsPresenter))
        {
            if (launch is null)
                _logger?.LogWarning("Minimal Pairs launch was refused.");
            PairsOpenFailed(presenter);
            return;
        }
        var opened = await presenter.OpenAsync(launch, _lifetime.Token);
        ApplyPairs(presenter, opened);
        if (create && ReferenceEquals(presenter, _pairsPresenter) && opened.Page == NativeMinimalPairsPage.List)
            ApplyPairs(presenter, await presenter.OpenCreateAsync(_lifetime.Token));
    }

    /// <summary>The open failed: the list shows its error with Go Back (never a spinner).</summary>
    private void PairsOpenFailed(NativeMinimalPairsPresenter presenter)
    {
        OnMain(() =>
        {
            if (!ReferenceEquals(presenter, _pairsPresenter)
                || _pairsState.Phase is not (NativePhase.Idle or NativePhase.Loading))
                return;
            _pairsState = _pairsState with
            {
                Phase = NativePhase.Error, ErrorKey = NativeMinimalPairsText.Unavailable
            };
            Publish();
        });
    }

    /// <summary>
    /// A Minimal Pairs command. It does not wait on the busy flag (speech never disables Back);
    /// the presenter serializes its commands.
    /// </summary>
    internal void RunPairs(Func<NativeMinimalPairsPresenter, CancellationToken, Task<NativeMinimalPairsState>> action)
    {
        if (_disposed || _pairsPresenter is not { } presenter)
            return;
        RunPairsAsync(presenter, action).Observe(error =>
        {
            _logger?.LogError(error, "Native iOS Minimal Pairs action failed.");
            OnMain(() =>
            {
                if (!ReferenceEquals(presenter, _pairsPresenter))
                    return;
                _pairsState = _pairsState with
                {
                    Notices = [new(NativeMessageKind.Error, NativeText.UnexpectedError)]
                };
                Publish();
            });
        });
    }

    private async Task RunPairsAsync(NativeMinimalPairsPresenter presenter,
        Func<NativeMinimalPairsPresenter, CancellationToken, Task<NativeMinimalPairsState>> action)
    {
        try
        {
            ApplyPairs(presenter, await action(presenter, _lifetime.Token));
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
    }

    /// <summary>
    /// A list command that opens another page while a child page shows: back to the list first
    /// (the answered trials stay recorded), as the old head's FireFromList did.
    /// </summary>
    internal void RunPairsFromList(
        Func<NativeMinimalPairsPresenter, CancellationToken, Task<NativeMinimalPairsState>> action)
    {
        if (IsLibraryPairsOpen && !LeaveNewWord())
            return;
        if (_pairsState.Page == NativeMinimalPairsPage.List)
        {
            RunPairs(action);
            return;
        }
        RunPairs(async (presenter, token) =>
        {
            var back = await presenter.BackToListAsync(token);
            return back.Page == NativeMinimalPairsPage.List ? await action(presenter, token) : back;
        });
    }

    /// <summary>Typing in a create search refills its word rows; the presenter does not publish it.</summary>
    internal void SetPairSearch(char slot, string value)
    {
        if (_pairsPresenter?.SetSearch(slot, value) is not { } create)
            return;
        _pairsState = _pairsState with { Create = create };
        Publish();
    }

    internal void SetPairContrast(string value)
    {
        if (_pairsPresenter?.SetContrastLabel(value) is { } create)
            _pairsState = _pairsState with { Create = create };
    }

    /// <summary>The stack popped the create page or the session (system Back).</summary>
    internal void ClosePairsChild()
    {
        if (!IsPairsOpen)
            return;
        _pairsChildDismissed = true;
        Publish();
        RunPairs((presenter, token) => presenter.BackToListAsync(token));
    }

    /// <summary>The stack popped the list (Back) or Go Back: the presenter exits and its scope ends.</summary>
    internal void CloseMinimalPairs()
    {
        if (_pairsPresenter is not { } presenter)
            return;
        var scope = _pairsScope;
        var study = _pairsOnStudy;
        _pairsPresenter = null;
        _pairsScope = null;
        _pairsOnStudy = false;
        _pairsState = new(NativePhase.Loading);
        _pairsChildDismissed = false;
        Publish();
        ReleasePairsAsync(presenter, scope, study).Observe(error =>
            _logger?.LogWarning(error, "Minimal Pairs could not exit cleanly."));
    }

    /// <summary>
    /// The presenter saves and exits first. From Study, the Study page then refreshes, as the
    /// source ExitActivityAsync returns to a refreshed dashboard.
    /// </summary>
    private async Task ReleasePairsAsync(NativeMinimalPairsPresenter presenter, IServiceScope? scope,
        bool study)
    {
        presenter.StateChanged -= OnPairsStateChanged;
        try
        {
            if (!_disposed)
                await presenter.ExitAsync(_lifetime.Token);
        }
        finally
        {
            presenter.Dispose();
            scope?.Dispose();
            OnMain(() =>
            {
                RefreshLibraryCounts();
                Publish();
            });
        }
        if (study && !_disposed && _dashboard is { } dashboard)
        {
            var refreshed = await dashboard.RefreshAsync(_lifetime.Token);
            OnMain(() =>
            {
                if (!_disposed && _dashboardOwner is not null)
                    Dashboard = refreshed;
            });
        }
    }

    /// <summary>Sign-out saves Minimal Pairs opened from Study while the owner is still active.</summary>
    private async Task SaveStudyPairsAsync()
    {
        if (!IsStudyPairsOpen || _pairsPresenter is not { } presenter)
            return;
        try
        {
            await presenter.ExitAsync(_lifetime.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !_lifetime.IsCancellationRequested)
        {
            _logger?.LogError(ex, "Minimal Pairs save before sign-out failed.");
        }
        finally
        {
            ReleaseMinimalPairs();
        }
    }

    private void OnPairsStateChanged(NativeMinimalPairsState state)
    {
        if (_pairsPresenter is { } presenter)
            ApplyPairs(presenter, state);
    }

    private void ApplyPairs(NativeMinimalPairsPresenter presenter, NativeMinimalPairsState state)
    {
        OnMain(() =>
        {
            if (_disposed || !ReferenceEquals(presenter, _pairsPresenter))
                return;
            _pairsState = state;
            if (state.Page == NativeMinimalPairsPage.List)
                _pairsChildDismissed = false;
            Publish();
        });
    }

    private void OnMain(Action action)
    {
        if (NSThread.IsMain)
            action();
        else
            DispatchQueue.MainQueue.DispatchAsync(action);
    }

    /// <summary>Signing out or leaving the Library releases the page without waiting.</summary>
    private void ReleaseMinimalPairs()
    {
        if (_pairsPresenter is not { } presenter)
            return;
        var scope = _pairsScope;
        _pairsPresenter = null;
        _pairsScope = null;
        _pairsOnStudy = false;
        _pairsState = new(NativePhase.Loading);
        _pairsChildDismissed = false;
        presenter.StateChanged -= OnPairsStateChanged;
        presenter.Dispose();
        scope?.Dispose();
    }
}
