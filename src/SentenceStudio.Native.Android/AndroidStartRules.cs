using SentenceStudio.Native;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.Native.Android;

/// <summary>What the start shows while the sign-in has something to say, without a screen.</summary>
internal static class AndroidStartRules
{
    internal static StartState Shown(StartState state, NativeAuthState auth)
    {
        if (auth.UserId is not null)
            return auth.Phase == NativePhase.Ready && state.SignedIn ? state : state with
            {
                Step = StartStep.Checking, SignedIn = true, CanGoBack = false,
                Problem = auth.Phase == NativePhase.PendingSync ? StartProblem.Offline : StartProblem.None,
            };
        // A session that ended while the start was open has nobody's words to ask about.
        if (IsSessionHeld(auth) || auth.Phase == NativePhase.Error && state.Step == StartStep.Loading)
            return state with { Step = StartStep.Account, CanGoBack = false, SignedIn = false, Problem = StartProblem.None };
        return state;
    }

    /// <summary>A session is on this device that could not be confirmed: the sign-in with its Retry, and no other step.</summary>
    internal static bool IsSessionHeld(NativeAuthState auth) => auth is { UserId: null, Phase: NativePhase.PendingSync or NativePhase.Blocked };

    /// <summary>The launch look ends for it; until then it covers what mostly needs nobody.</summary>
    internal static bool NeedsSomebody(StartState state) => state.Problem != StartProblem.None
        || state.Step is not (StartStep.Loading or StartStep.Checking or StartStep.Saving or StartStep.Done);
}
