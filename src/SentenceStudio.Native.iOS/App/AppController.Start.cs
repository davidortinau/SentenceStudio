using System.Globalization;
using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Services;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.Native.iOS.App;

/// <summary>
/// The start (docs/moeum.md, "Milestone 7"): what the shared <see cref="StartPresenter"/> shows to somebody who is not
/// signed in, and after every sign-in until it is done. The tabs open only then.
/// </summary>
internal sealed partial class AppController
{
    private StartPresenter? _start;
    // Whom it was begun for: null for nobody yet, empty for somebody who is not signed in.
    private string? _startOf;
    private string? _startDoneFor;
    // The account's form over the step the start is at: after "Sign in" without a connection, and for a reason to show.
    private bool _showsForm;
    private bool _isRestoring;
    // The start is done and the session could not be confirmed: the tabs stay closed until "Try again".
    private bool _couldNotOpen;

    /// <summary>The stored session could not be restored: there is a connection to wait for, or another sign-in.</summary>
    private bool IsRestoreWaiting => Auth is { Phase: NativePhase.PendingSync, UserId: null };

    /// <summary>What the start shows now, with the wait for the account's first sync in it.</summary>
    internal StartState StartShown
    {
        get
        {
            var state = _start?.State ?? new(StartStep.Loading, "Korean", "English", null, []);
            if (Auth is not { UserId: { Length: > 0 } owner })
                // The form stays while it signs in, and the wait while it is tried again.
                return _showsForm ? state with { Step = StartStep.Account, CanGoBack = true, Problem = StartProblem.None }
                    : IsRestoreWaiting || _isRestoring ? state with
                    {
                        Step = StartStep.Checking, CanGoBack = false, Problem = _isRestoring ? StartProblem.None : StartProblem.Offline,
                    } : state;
            return Auth.Phase != NativePhase.Ready || _startOf != owner || _couldNotOpen ? state with
            {
                Step = StartStep.Checking, SignedIn = true, CanGoBack = false,
                Problem = _isRestoring ? StartProblem.None : _couldNotOpen || Auth.Phase == NativePhase.PendingSync ? StartProblem.Offline
                    : Auth.Phase == NativePhase.Error ? StartProblem.NotSaved : StartProblem.None,
            } : state;
        }
    }

    /// <summary>The form of the account step can be reached beside "Try again", as no account is known.</summary>
    internal bool OffersSignInOffline => IsRestoreWaiting && !_isRestoring && !_showsForm;

    private static string DeviceLanguage => NSLocale.PreferredLanguages is [var first, ..] ? first : "en";

    /// <summary>After every action: begins the start for who is signed in now, and opens the tabs when it is done.</summary>
    private async Task FollowStartAsync()
    {
        if (_disposed || _services is null)
            return;
        if (_start is null)
        {
            _start = _services.Provider.GetRequiredService<StartPresenter>();
            _start.Changed += OnStartChanged;
        }
        if (Auth is { Phase: NativePhase.Ready, UserId: { Length: > 0 } owner })
        {
            if (_startDoneFor == owner || _auth is null || _couldNotOpen)
                return;
            if (_startOf != owner)
            {
                _startOf = owner;
                ClearAccountEntry(AccountEntryPage.Register);
                await _start.EnterAsync(owner, _services.Provider.GetRequiredService<IAuthService>().UserName, _auth.AccountConfirmed, _lifetime.Token);
            }
            if (_start.State is not { Step: StartStep.Done, Owner: { } done } || done != owner)
                return;
            if (await _auth.CompleteStartAsync(_lifetime.Token))
            {
                Auth = _auth.State;
                // The tabs open in this learner's language, whoever was signed in before.
                await RefreshProfileSummaryAsync();
                _startDoneFor = owner;
            }
            else
            {
                Auth = _auth.State;
                _couldNotOpen = Auth.UserId == owner;
                if (_couldNotOpen)
                    return;
                // No longer this session: to the sign-in, with the reason.
                _startOf = null;
                await FollowStartAsync();
            }
        }
        else if (Auth is { UserId: null, Phase: not NativePhase.Loading } && _startOf is null)
        {
            _startOf = string.Empty;
            await _start.LoadAsync(_lifetime.Token);
            if (Auth is { ErrorKey: not null, Phase: not NativePhase.PendingSync })
                ShowSignInError();
        }
    }

    /// <summary>What went wrong without an account is said where one signs in.</summary>
    private void ShowSignInError()
    {
        if (StartShown.Step == StartStep.Account)
            return;
        AccountEntry = AccountEntryPage.SignIn;
        _showsForm = true;
    }

    private void OnStartChanged()
    {
        if (_disposed || _start?.State is not { } state)
            return;
        // Who came by the words is new; who asks for an account on the first screen mostly has one.
        if (state.Step is StartStep.Open or StartStep.Words)
            ClearAccountEntry(AccountEntryPage.Register);
        // Before the words are saved with titles in the language shown.
        if (state.FollowsChoice && state.Step is not (StartStep.Loading or StartStep.Done))
        {
            var culture = StartDefaults.InterfaceCulture(state.ExplainIn, DeviceLanguage);
            if (CultureInfo.CurrentUICulture.Name != culture)
                LocalizationManager.Instance.SetCulture(new CultureInfo(culture));
        }
        // Mostly there is nothing to decide, and the launch picture stays until the tabs are there.
        if (state.Problem != StartProblem.None || state.Step is not (StartStep.Loading or StartStep.Checking or StartStep.Done))
            IsLaunching = false;
        Publish();
    }

    /// <summary>A tap in the start. It never waits for another action: the presenter takes one after the other.</summary>
    internal void UseStart(Func<StartPresenter, CancellationToken, Task> action)
    {
        if (_disposed || _start is not { } start)
            return;
        UseAsync().Observe(ReportFailure);

        async Task UseAsync()
        {
            try
            {
                await action(start, _lifetime.Token);
            }
            catch (OperationCanceledException) when (_disposed)
            {
                return;
            }
            OpenTabsIfStarted();
        }
    }

    // The words' last tap can end while another action runs: that one's end opens them then.
    private void OpenTabsIfStarted()
    {
        if (!IsBusy && !_couldNotOpen && Auth is { Phase: NativePhase.Ready, UserId: { Length: > 0 } owner } && _startOf == owner && _startDoneFor != owner
            && _start?.State.Step == StartStep.Done)
            Run(() => Task.CompletedTask);
    }

    internal void ShowStartAccount()
    {
        if (IsBusy)
            return;
        ClearAccountEntry(AccountEntryPage.SignIn);
        ClearSignInError();
        if (IsRestoreWaiting)
        {
            _showsForm = true;
            Publish();
        }
        else
            UseStart((start, token) => start.ShowAccountAsync(token));
    }

    internal void BackInStart()
    {
        if (IsBusy)
            return;
        if (_showsForm)
        {
            _showsForm = false;
            Publish();
        }
        else
            UseStart((start, token) => start.BackAsync(token));
    }

    internal void RetryStart()
    {
        // The learner asks: the server is asked, not what is remembered of the last try.
        _services?.Provider.GetService<Adapters.NativeServerReachability>()?.Forget();
        if (_couldNotOpen || Auth.Phase is NativePhase.PendingSync or NativePhase.Error)
            RetryReadiness();
        else
            UseStart((start, token) => start.RetryAsync(token));
    }

    /// <summary>Somebody else is signed in, or nobody: the start begins again at the end of the action.</summary>
    private void ForgetStartOfOwner()
    {
        if (Auth.UserId is not null)
            _showsForm = false;
        if (_startOf is not { Length: > 0 } || Auth.UserId == _startOf)
            return;
        (_startOf, _startDoneFor, _wasLibraryIntroduced, _couldNotOpen) = (null, null, false, false);
        if (!IsBusy)
            Run(() => Task.CompletedTask);
    }

    /// <summary>A learner whose profile has no language to learn is asked for it. False when it has one.</summary>
    private async Task<bool> AskForMissingTargetLanguageAsync()
    {
        if (_auth is null || !await _auth.BeginOnboardingForMissingTargetLanguageAsync(_lifetime.Token))
            return false;
        (_startOf, _startDoneFor) = (null, null);
        Auth = _auth.State;
        CloseSettings();
        CloseLibrary();
        CloseStudy();
        return true;
    }
}
