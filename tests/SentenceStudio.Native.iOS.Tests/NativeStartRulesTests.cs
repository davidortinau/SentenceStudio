using SentenceStudio.Native.iOS.App;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.Native.iOS.Tests;

public sealed class NativeStartRulesTests
{
    private static readonly StartState Open = new(StartStep.Open, "Korean", "English", null, []);

    private static NativeAuthState Auth(NativePhase phase, string? owner = null, string? error = null) => new(phase, NativeDestination.SignIn, owner, error);

    private static StartState Shown(NativeAuthState auth, bool isHeld = false, bool showsForm = false, bool isTrying = false, bool couldNotOpen = false, bool isBegun = true) =>
        StartRules.Shown(Open, auth, isHeld, showsForm, isTrying, couldNotOpen, isBegun);

    [Fact]
    public void AKeptSession_IsStillKeptAfterAWrongPassword_AndBackLeadsToTheWait()
    {
        var held = false;
        // Launched without a connection, then a sign-in on the form, with a wrong password.
        foreach (var phase in new[] { NativePhase.Loading, NativePhase.PendingSync, NativePhase.Loading, NativePhase.Error })
            held = StartRules.HoldsSession(held, Auth(phase, error: phase == NativePhase.Error ? "wrong" : null));
        Assert.True(held);
        Assert.Equal((StartStep.Account, true), (Shown(Auth(NativePhase.Error, error: "wrong"), held, showsForm: true).Step, Shown(Auth(NativePhase.Error), held, showsForm: true).CanGoBack));
        var back = Shown(Auth(NativePhase.Error, error: "wrong"), held);
        Assert.Equal((StartStep.Checking, StartProblem.Offline), (back.Step, back.Problem));
        Assert.Equal(StartProblem.None, Shown(Auth(NativePhase.Loading), held, isTrying: true).Problem);

        // Somebody got in, or nobody was ever there.
        Assert.False(StartRules.HoldsSession(held, Auth(NativePhase.Loading, "me")));
        Assert.False(StartRules.HoldsSession(held, Auth(NativePhase.Ready)));
        Assert.False(StartRules.HoldsSession(false, Auth(NativePhase.Error)));
    }

    [Theory]
    [InlineData(NativePhase.Blocked, true)]
    [InlineData(NativePhase.Error, true)]
    [InlineData(NativePhase.PendingSync, false)]
    [InlineData(NativePhase.Loading, false)]
    public void AReasonWithoutAUser_IsSaidOnTheForm(NativePhase phase, bool isSaid)
    {
        Assert.Equal(isSaid, StartRules.HasSignInError(Auth(phase, error: "why")));
        Assert.False(StartRules.HasSignInError(Auth(phase)));
        Assert.False(StartRules.HasSignInError(Auth(phase, "me", "why")));
    }

    [Fact]
    public void SomebodySignedIn_SeesTheStartOnlyOnceItKnowsThem()
    {
        Assert.Same(Open, Shown(Auth(NativePhase.Ready, "me")));
        Assert.Equal((StartStep.Checking, StartProblem.None), Step(Shown(Auth(NativePhase.Ready, "me"), isBegun: false)));
        Assert.Equal((StartStep.Checking, StartProblem.Offline), Step(Shown(Auth(NativePhase.PendingSync, "me"))));
        Assert.Equal((StartStep.Checking, StartProblem.Offline), Step(Shown(Auth(NativePhase.Ready, "me"), couldNotOpen: true)));
        Assert.Equal((StartStep.Checking, StartProblem.NotSaved), Step(Shown(Auth(NativePhase.Error, "me"))));
        Assert.True(Shown(Auth(NativePhase.PendingSync, "me")).SignedIn);
        static (StartStep, StartProblem) Step(StartState state) => (state.Step, state.Problem);
    }
}
