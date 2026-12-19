using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;

namespace SentenceStudio.Native.iOS.App;

// Source ApplicationController (RouteAfterAuthAsync, RenderOnboarding, FinishOnboardingAsync)
// and ApplicationController.Onboarding: the first-run steps on the shared NativeAuthPresenter.
internal sealed partial class AppController
{
    internal const int OnboardingSteps = 6;
    private const int OnboardingNameStep = 3;

    private string? _onboardingOwner;
    private CancellationTokenSource? _onboardingNamesLoad;

    internal NativeOnboardingDraft OnboardingDraft { get; private set; } = new("", "English", "Korean");
    internal int OnboardingStep { get; private set; }
    internal int OnboardingStepsDone { get; private set; }
    internal bool OnboardingCreatingStarter { get; private set; }
    internal string? OnboardingErrorKey { get; private set; }
    internal bool OnboardingNamesLoading { get; private set; }
    internal ImmutableArray<string> OnboardingNames { get; private set; } = [];

    internal bool IsOnboardingRoute => Auth is
        { Phase: NativePhase.Ready, Destination: NativeDestination.Onboarding, UserId: { Length: > 0 } };

    /// <summary>The onboarding draft is read for this owner, so the steps can show.</summary>
    internal bool IsOnboardingShown => IsOnboardingRoute && _onboardingOwner == Auth.UserId;

    internal bool CanGoNextOnboarding =>
        NativeOnboardingOptions.CanGoNext(OnboardingStep, OnboardingDraft, IsBusy);

    /// <summary>Source RouteAfterAuthAsync (Onboarding): the draft is read once per owner.</summary>
    private async Task EnterOnboardingIfNeededAsync()
    {
        if (_disposed || Auth.Destination != NativeDestination.Onboarding || Auth.Phase != NativePhase.Ready)
            return;
        if (_services is null || Auth.UserId is not { Length: > 0 } owner)
        {
            Auth = Auth with { Phase = NativePhase.Blocked, ErrorKey = NativeText.InvalidCredentials };
            return;
        }
        if (_onboardingOwner == owner)
            return;
        var profile = await _services.Provider.GetRequiredService<SentenceStudio.Data.Stores.IUserProfileWriteStore>()
            .GetByIdAsync(owner, _lifetime.Token);
        if (_auth?.State is not
            {
                Phase: NativePhase.Ready, Destination: NativeDestination.Onboarding, UserId: { } current
            } || current != owner)
        {
            Auth = _auth?.State ?? Auth;
            return;
        }
        _onboardingOwner = owner;
        OnboardingDraft = new NativeOnboardingDraft(
            profile?.Name ?? string.Empty,
            string.IsNullOrWhiteSpace(profile?.NativeLanguage) ? "English" : profile.NativeLanguage,
            string.IsNullOrWhiteSpace(profile?.TargetLanguage) ? "Korean" : profile.TargetLanguage);
        OnboardingStep = 0;
        OnboardingErrorKey = null;
        OnboardingStepsDone = 0;
        ResetOnboardingNames();
    }

    private void StartOnboardingIfNeeded()
    {
        if (IsOnboardingRoute && _onboardingOwner != Auth.UserId && !IsBusy)
            Run(EnterOnboardingIfNeededAsync);
    }

    /// <summary>Leaving onboarding (finished, signed out, another owner) drops its draft.</summary>
    private void LeaveOnboardingIfDone()
    {
        if (IsOnboardingRoute && _onboardingOwner == Auth.UserId)
            return;
        if (_onboardingOwner is null && _onboardingNamesLoad is null)
            return;
        _onboardingOwner = null;
        OnboardingCreatingStarter = false;
        ResetOnboardingNames();
    }

    internal void ChangeOnboardingDraft(NativeOnboardingDraft draft)
    {
        if (IsBusy || !IsOnboardingShown || draft == OnboardingDraft)
            return;
        OnboardingDraft = draft;
        Publish();
    }

    /// <summary>A language row is chosen and the step moves on (source Choice then next()).</summary>
    internal void ChooseOnboardingLanguage(bool native, string language)
    {
        if (IsBusy || !IsOnboardingShown)
            return;
        OnboardingDraft = native
            ? OnboardingDraft with { NativeLanguage = language }
            : OnboardingDraft with { TargetLanguage = language };
        NextOnboardingStep();
    }

    internal void ChooseOnboardingName(string name)
    {
        if (IsBusy || !IsOnboardingShown || OnboardingStep != OnboardingNameStep)
            return;
        OnboardingDraft = OnboardingDraft with { Name = name };
        Publish();
    }

    internal void BackOnboardingStep()
    {
        if (IsBusy || !IsOnboardingShown)
            return;
        OnboardingStep = Math.Max(0, OnboardingStep - 1);
        Publish();
    }

    internal void NextOnboardingStep()
    {
        if (!IsOnboardingShown || !CanGoNextOnboarding)
            return;
        // Source Onboarding.razor NextStep: leaving the target language step loads names.
        if (OnboardingStep == 2)
            LoadOnboardingNames(OnboardingDraft.TargetLanguage);
        OnboardingStep = Math.Min(OnboardingSteps - 1, OnboardingStep + 1);
        Publish();
    }

    internal void FinishOnboarding(bool createStarter)
    {
        if (IsBusy || !IsOnboardingShown || OnboardingStep != OnboardingSteps - 1)
            return;
        OnboardingCreatingStarter = createStarter;
        Run(() => FinishOnboardingAsync(createStarter));
    }

    private async Task FinishOnboardingAsync(bool createStarter)
    {
        if (_auth is null)
            return;
        OnboardingErrorKey = null;
        OnboardingStepsDone = 0;
        var saved = await _auth.SaveOnboardingProfileAsync(OnboardingDraft, _lifetime.Token);
        OnboardingStepsDone = saved.ContentStepsDone;
        if (saved.Outcome != NativeOnboardingOutcome.Success)
        {
            SetOnboardingFailure(saved);
            return;
        }
        Publish();
        var completed = await _auth.FinishOnboardingAsync(createStarter, _lifetime.Token);
        OnboardingStepsDone = completed.ContentStepsDone;
        if (completed.Outcome != NativeOnboardingOutcome.Success)
        {
            SetOnboardingFailure(completed);
            return;
        }
        Auth = _auth.State;
        if (Auth is not { Phase: NativePhase.Ready, Destination: NativeDestination.Dashboard })
            OnboardingErrorKey = "NativeOnboarding_SaveFailed";
        else
            LeaveOnboardingIfDone();
    }

    private void SetOnboardingFailure(NativeOnboardingResult result)
    {
        if (result.Outcome == NativeOnboardingOutcome.Blocked)
        {
            Auth = new(NativePhase.Blocked, NativeDestination.SignIn,
                ErrorKey: result.ErrorKey ?? NativeText.InvalidCredentials);
            LeaveOnboardingIfDone();
            return;
        }
        OnboardingErrorKey = result.ErrorKey is "Resources_StarterFailed"
            ? "NativeOnboarding_StarterFailed"
            : result.ErrorKey ?? "NativeOnboarding_SaveFailed";
    }

    private void ResetOnboardingNames()
    {
        _onboardingNamesLoad?.Cancel();
        _onboardingNamesLoad?.Dispose();
        _onboardingNamesLoad = null;
        OnboardingNames = [];
        OnboardingNamesLoading = false;
    }

    /// <summary>
    /// Source LoadOnboardingNames: beside the steps, never through the busy gate, so the
    /// learner can type a name or go on while the names load. A newer request, or leaving
    /// onboarding, drops an older result.
    /// </summary>
    private void LoadOnboardingNames(string targetLanguage)
    {
        if (_auth is not { } auth || _disposed)
            return;
        ResetOnboardingNames();
        var load = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _onboardingNamesLoad = load;
        OnboardingNamesLoading = true;
        LoadOnboardingNamesAsync(auth, targetLanguage, load).Observe(ReportFailure);
    }

    private async Task LoadOnboardingNamesAsync(
        NativeAuthPresenter auth, string targetLanguage, CancellationTokenSource load)
    {
        var names = ImmutableArray<string>.Empty;
        try
        {
            names = await auth.SuggestOnboardingNamesAsync(targetLanguage, load.Token);
        }
        catch (OperationCanceledException) when (load.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Onboarding name suggestions could not be loaded.");
        }
        if (!ReferenceEquals(_onboardingNamesLoad, load) || _disposed)
            return;
        OnboardingNamesLoading = false;
        OnboardingNames = IsOnboardingShown ? names : [];
        Publish();
    }

    /// <summary>
    /// Source RouteToOnboardingForMissingTargetLanguageAsync: the shared presenter moves a
    /// Dashboard learner whose profile has no target language to onboarding.
    /// </summary>
    private async Task<bool> RouteToOnboardingForMissingTargetLanguageAsync()
    {
        if (_auth is null || !await _auth.BeginOnboardingForMissingTargetLanguageAsync(_lifetime.Token))
            return false;
        _onboardingOwner = null;
        Auth = _auth.State;
        if (!HasAuthenticatedShell)
        {
            CloseSettings();
            CloseLibrary();
            CloseStudy();
        }
        await EnterOnboardingIfNeededAsync();
        return IsOnboardingShown;
    }
}
