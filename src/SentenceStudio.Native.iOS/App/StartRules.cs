using SentenceStudio.Native;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.Native.iOS.App;

/// <summary>What the start shows while the sign-in has something to say of its own.</summary>
internal static class StartRules
{
    /// <summary>
    /// A session is kept on this device that could not be confirmed: there is a connection to wait for. It is still kept while that
    /// is tried, and after somebody signed in with a wrong password instead.
    /// </summary>
    internal static bool HoldsSession(bool before, NativeAuthState auth) => auth is { UserId: null } && auth.Phase switch
    {
        NativePhase.PendingSync => true,
        NativePhase.Loading or NativePhase.Error => before,
        _ => false,
    };

    /// <summary>An action ended with nobody signed in and a reason: it is said where one signs in.</summary>
    internal static bool HasSignInError(NativeAuthState auth) =>
        auth is { UserId: null, ErrorKey: not null, Phase: NativePhase.Error or NativePhase.Blocked };

    /// <param name="isHeld"><see cref="HoldsSession"/>.</param>
    /// <param name="showsForm">The account's form, over the step the start is at.</param>
    /// <param name="isTrying">"Try again" was tapped and runs.</param>
    /// <param name="couldNotOpen">The start is done and the session could not be confirmed just now.</param>
    /// <param name="isBegun">The start has been told who is signed in.</param>
    internal static StartState Shown(StartState state, NativeAuthState auth, bool isHeld, bool showsForm, bool isTrying, bool couldNotOpen, bool isBegun)
    {
        if (auth is not { UserId.Length: > 0 })
            // The form stays while it signs in, and the wait while it is tried again.
            return showsForm ? state with { Step = StartStep.Account, SignedIn = false, CanGoBack = true, Problem = StartProblem.None }
                : isHeld || isTrying ? state with
                {
                    Step = StartStep.Checking, SignedIn = false, CanGoBack = false, Problem = isTrying ? StartProblem.None : StartProblem.Offline,
                } : state;
        return auth.Phase == NativePhase.Ready && isBegun && !couldNotOpen ? state : state with
        {
            Step = StartStep.Checking, SignedIn = true, CanGoBack = false,
            Problem = isTrying ? StartProblem.None : couldNotOpen || auth.Phase == NativePhase.PendingSync ? StartProblem.Offline
                : auth.Phase == NativePhase.Error ? StartProblem.NotSaved : StartProblem.None,
        };
    }
}
