using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Native;
using SentenceStudio.Services;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The start (<see cref="StartPresenter"/>, docs/moeum.md "Milestone 7"): what the app shows until somebody is signed in and has
/// something to study. It decides after every sign-in and launch, before Study is shown.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private StartPresenter? _start;
    private StartStep _startStep;
    private AndroidStartMountain _startMountain = new();
    private bool _hasJustSaved;

    /// <inheritdoc cref="AndroidStartRules.HoldsSession"/>
    private bool _isSessionHeld;

    /// <summary>The start is done, and Study waits for the account to be confirmed.</summary>
    private bool _doesStudyWait;

    /// <summary>
    /// What the start or "Got it" saved is on its way for the first time. Nothing has failed, so Study does not ask to check the
    /// connection, and its cards stay where they are.
    /// </summary>
    private bool IsFirstSyncOnItsWay => _hasJustSaved && _syncMonitor?.Status.FailingSince is null;

    /// <summary>There is no way past it into the app without an account.</summary>
    private bool IsStartShown => Destination is NativeDestination.SignIn or NativeDestination.Onboarding;

    private static readonly StartState StartUnknown = new(StartStep.Loading, "Korean", "English", null, []);

    /// <summary>
    /// The presenter's state, and over it what only the sign-in knows: the account is being read, or a kept session needs
    /// the server before anything else can be done.
    /// </summary>
    private StartState ShownStart => AndroidStartRules.Shown(_start?.State ?? StartUnknown, Auth, _isSessionHeld, _doesStudyWait);

    // Another account is made once it is known whose session this is.
    private AccountEntry ShownAccountEntry => _isSessionHeld && _accountEntry == AccountEntry.Register ? AccountEntry.SignIn : _accountEntry;

    /// <summary>Each state of the sign-in goes through here, on the UI thread.</summary>
    private void TakeAuth(NativeAuthState state)
    {
        _isSessionHeld = AndroidStartRules.HoldsSession(_isSessionHeld, state);
        Auth = state;
    }

    private void AttachStart(IServiceProvider provider)
    {
        DetachStart();
        _startStep = StartStep.Loading;
        _start = provider.GetRequiredService<StartPresenter>();
        _start.Changed += OnStartChanged;
    }

    private void DetachStart()
    {
        if (_start is not null)
            _start.Changed -= OnStartChanged;
        _start = null;
    }

    // At once also on the thread that saves: the titles are saved in the language that is shown.
    private void OnStartChanged()
    {
        if (_start is not { } start)
            return;
        var state = start.State;
        FollowStartLanguage(state);
        Publish(() =>
        {
            if (!ReferenceEquals(_start, start))
                return;
            FollowStartLanguage(start.State);
            var from = _startStep;
            _startStep = state.Step;
            if (state.Step != StartStep.Done)
                _hasJustSaved = state.Step == StartStep.Saving;
            if (from == state.Step && state.Problem == StartProblem.None)
                return;
            _moreMenu = null;
            if (state.Step is StartStep.Open or StartStep.Words || from == StartStep.Loading)
                ShowAccountForm(AccountEntry.Register);
            if (state.Step == StartStep.Words)
                _startMountain = new();
            // An account there was before is shown its own language.
            if (state is { SignedIn: true, FollowsChoice: false, Step: StartStep.Question or StartStep.Words or StartStep.Open })
                RefreshProfileSummaryAsync().Observe(error =>
                    ShellLog.LogWarning("The start could not read the profile ({FailureType}).", error.GetType().Name));
            if (AndroidStartRules.NeedsSomebody(state))
                EndLaunch();
        });
    }

    private static void FollowStartLanguage(StartState state)
    {
        if (!state.FollowsChoice || state.Step is StartStep.Loading or StartStep.Done)
            return;
        var culture = StartDefaults.InterfaceCulture(state.ExplainIn, CultureInfo.InstalledUICulture.Name);
        if (CultureInfo.CurrentUICulture.Name != culture || CultureInfo.DefaultThreadCurrentUICulture?.Name != culture)
            LocalizationManager.Instance.SetCulture(new CultureInfo(culture));
    }

    /// <summary>Nobody is signed in: the first screen, or the one the app was closed at. A refused sign-in stays where it is.</summary>
    private async Task ShowStartAsync(CancellationToken cancellationToken)
    {
        if (_start is { } start && (start.State.Step == StartStep.Loading || start.State.SignedIn))
            await start.LoadAsync(cancellationToken);
    }

    /// <summary>Somebody is signed in: the start asks for what is missing, which mostly is nothing.</summary>
    private async Task EnterStartAsync(string owner, CancellationToken cancellationToken)
    {
        if (_start is not { } start || _auth is not { } auth || _scope is null)
            return;
        var email = _scope.ServiceProvider.GetRequiredService<IAuthService>().UserName;
        await Task.Run(() => start.EnterAsync(owner, email, auth.AccountConfirmed, cancellationToken), cancellationToken);
        await FollowStartAsync(cancellationToken);
    }

    /// <summary>At the end of the start Study is shown.</summary>
    private async Task FollowStartAsync(CancellationToken cancellationToken)
    {
        if (_start is not { State.Step: StartStep.Done } || _auth is not { } auth)
            return;
        if (await auth.CompleteStartAsync(cancellationToken))
            await ShowStudyAsync(auth.State, cancellationToken);
        // Still signed in, and the token could not be renewed: the learner tries again. By itself it would do so for ever.
        else if (auth.State is { Phase: NativePhase.Ready, UserId: not null })
            Publish(() =>
            {
                _doesStudyWait = true;
                EndLaunch();
            });
        else
            await HandleAuthAsync(auth.State, cancellationToken);
    }

    /// <summary>What can end the start.</summary>
    private void OnStart(Func<StartPresenter, CancellationToken, Task> action) => Execute(async cancellationToken =>
    {
        if (_start is not { } start)
            return;
        await Task.Run(() => action(start, cancellationToken), cancellationToken);
        await FollowStartAsync(cancellationToken);
    });

    /// <summary>A choice on a screen: nothing waits for it.</summary>
    private void ChooseOnStart(Func<StartPresenter, CancellationToken, Task> action) => RunMoreOnUi(async () =>
    {
        if (_start is { } start && !Busy.Value)
            await action(start, _lifetime.Token);
    });

    private void RetryStart()
    {
        // The sign-in's own sync comes before the start's.
        if (Auth.Phase == NativePhase.PendingSync)
            RetryAuth();
        else if (_doesStudyWait)
            Execute(async cancellationToken =>
            {
                Publish(() => _doesStudyWait = false);
                await FollowStartAsync(cancellationToken);
            });
        else
            OnStart((start, token) => start.RetryAsync(token));
    }

    // Who asks for it on the first screen mostly has an account. Who came by the words is new.
    private void ShowAccountFromStart() => ChooseOnStart(async (start, token) =>
    {
        await start.ShowAccountAsync(token);
        Publish(() => ShowAccountForm(AccountEntry.SignIn));
    });

    private void ShowAccountForm(AccountEntry entry)
    {
        _accountEntry = entry;
        _registrationComplete = false;
        _resetSent = false;
        Password.Value = string.Empty;
        ConfirmPassword.Value = string.Empty;
        ShowPassword.Value = false;
        ShowConfirmPassword.Value = false;
        Error.Value = string.Empty;
    }

    /// <summary>Recovery and "Check your email" go back to the sign-in, not a screen back.</summary>
    private bool IsUnderSignIn => ShownStart.Step == StartStep.Account
        && (ShownAccountEntry == AccountEntry.Recovery || ShownAccountEntry == AccountEntry.Register && _registrationComplete);

    private bool HandlesStartBack => IsStartShown && !_launching && (IsUnderSignIn || ShownStart.CanGoBack);

    private bool HandleStartBack()
    {
        if (!HandlesStartBack)
            return false;
        if (Busy.Value)
            return true;
        if (IsUnderSignIn)
            ReturnToSignIn();
        else
            ChooseOnStart((start, token) => start.BackAsync(token));
        return true;
    }

    /// <summary>Somebody without a target language asked for starter words on Study: the start asks for it.</summary>
    private async Task<bool> RouteToStartForMissingTargetLanguageAsync(CancellationToken cancellationToken)
    {
        if (_auth is not { } auth || !await auth.BeginOnboardingForMissingTargetLanguageAsync(cancellationToken))
            return false;
        Post(CloseSam);
        await HandleAuthAsync(auth.State, cancellationToken);
        return true;
    }
}
