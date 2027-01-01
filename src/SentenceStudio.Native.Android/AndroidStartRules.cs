using SentenceStudio.Native;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.Native.Android;

/// <summary>What the start shows while the sign-in has something to say, without a screen.</summary>
internal static class AndroidStartRules
{
    /// <param name="sessionHeld"><see cref="HoldsSession"/>.</param>
    /// <param name="waits">Nothing is missing, and the account could not be confirmed just now: the learner tries again or signs out.</param>
    internal static StartState Shown(StartState state, NativeAuthState auth, bool sessionHeld = false, bool waits = false)
    {
        if (auth.UserId is not null)
            return auth.Phase == NativePhase.Ready && state.SignedIn && !waits ? state : state with
            {
                Step = StartStep.Checking, SignedIn = true, CanGoBack = false,
                Problem = waits || auth.Phase == NativePhase.PendingSync ? StartProblem.Offline : StartProblem.None,
            };
        // A session that ended while the start was open has nobody's words to ask about.
        if (sessionHeld || auth.Phase == NativePhase.Error && state.Step == StartStep.Loading)
            return state with { Step = StartStep.Account, CanGoBack = false, SignedIn = false, Problem = StartProblem.None };
        return state;
    }

    /// <summary>
    /// A session is on this device that could not be confirmed: the sign-in with its Retry, and no other step. It stays so while
    /// that is tried and after a refused sign-in, whose reason would not be seen anywhere else.
    /// </summary>
    internal static bool HoldsSession(bool before, NativeAuthState auth) => auth.UserId is null && auth.Phase switch
    {
        NativePhase.PendingSync or NativePhase.Blocked => true,
        NativePhase.Loading or NativePhase.Error => before,
        _ => false,
    };

    /// <summary>The launch look ends for it; until then it covers what mostly needs nobody.</summary>
    internal static bool NeedsSomebody(StartState state) => state.Problem != StartProblem.None
        || state.Step is not (StartStep.Loading or StartStep.Checking or StartStep.Saving or StartStep.Done);
}
