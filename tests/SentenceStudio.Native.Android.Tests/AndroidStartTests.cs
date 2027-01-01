using System.Reflection;
using SentenceStudio.Native;
using SentenceStudio.Native.iOS.Tests;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>The start on Android without a screen: what is shown over the shared state, how a word falls, and where the shell asks.</summary>
public sealed class AndroidStartTests
{
    private static readonly StartState Words = new(StartStep.Words, "Korean", "English", null, [], CanGoBack: true);

    [Fact]
    public void UntilTheAccountIsRead_TheStartReadsIt_AndOfflineOffersToTryAgain()
    {
        var reading = AndroidStartRules.Shown(Words, new(NativePhase.Loading, NativeDestination.Dashboard, "a"));
        Assert.Equal((StartStep.Checking, StartProblem.None, false), (reading.Step, reading.Problem, reading.CanGoBack));
        Assert.Equal(StartProblem.Offline, AndroidStartRules.Shown(Words,
            new(NativePhase.PendingSync, NativeDestination.SignIn, "a", NativeText.ConnectionError)).Problem);
        // Signed in, and the start has not taken it up yet: no form flashes.
        var ready = new NativeAuthState(NativePhase.Ready, NativeDestination.Dashboard, "a");
        Assert.Equal(StartStep.Checking, AndroidStartRules.Shown(Words, ready).Step);
        var question = Words with { Step = StartStep.Question, SignedIn = true };
        Assert.Same(question, AndroidStartRules.Shown(question, ready));
    }

    [Theory]
    [InlineData(NativePhase.PendingSync)]
    [InlineData(NativePhase.Blocked)]
    public void AKeptSessionThatCannotBeConfirmed_ShowsTheSignInAndNoOtherStep(NativePhase phase)
    {
        var auth = new NativeAuthState(phase, NativeDestination.SignIn, ErrorKey: NativeText.ConnectionError);
        var held = AndroidStartRules.HoldsSession(false, auth);
        // Retry, or a sign-in that is refused: the same page, where its reason is.
        foreach (var next in new[] { auth, new(NativePhase.Loading, NativeDestination.SignIn),
            new(NativePhase.Error, NativeDestination.SignIn, ErrorKey: NativeText.InvalidCredentials), new(NativePhase.Loading, NativeDestination.SignIn) })
        {
            held = AndroidStartRules.HoldsSession(held, next);
            Assert.True(held);
            var shown = AndroidStartRules.Shown(Words with { Step = StartStep.Open }, next, held);
            Assert.Equal((StartStep.Account, false), (shown.Step, shown.CanGoBack));
        }
        // Somebody is signed in, or the session is over.
        Assert.False(AndroidStartRules.HoldsSession(held, new(NativePhase.Ready, NativeDestination.Dashboard, "a")));
        Assert.False(AndroidStartRules.HoldsSession(held, new(NativePhase.Ready, NativeDestination.SignIn)));
        Assert.False(AndroidStartRules.HoldsSession(false, new(NativePhase.Error, NativeDestination.SignIn)));
    }

    [Fact]
    public void AnAccountThatCannotBeConfirmed_WaitsForTheLearner_AndNotByItself()
    {
        var ready = new NativeAuthState(NativePhase.Ready, NativeDestination.Dashboard, "a");
        var waits = AndroidStartRules.Shown(Words with { Step = StartStep.Done, SignedIn = true }, ready, waits: true);
        Assert.Equal((StartStep.Checking, StartProblem.Offline, true), (waits.Step, waits.Problem, waits.SignedIn));
        var follow = SourceSlice.Between(Source("AndroidSliceShell.Start.cs"), "private async Task FollowStartAsync(", "private void OnStart(");
        Assert.True(follow.IndexOf("_doesStudyWait = true;", StringComparison.Ordinal) is > 0 and var stops
            && stops < follow.IndexOf("HandleAuthAsync(auth.State", StringComparison.Ordinal));
    }

    [Fact]
    public void TheSignIn_SaysWhatWentWrong_AndOffersNoOtherAccountWhileASessionWaits()
    {
        var form = SourceSlice.Between(Source("AndroidSliceShell.Auth.cs"), "private List<ComposableNode> SignInForm(", "private static Text AccountFormTitle(");
        Assert.Contains("fields.Add(StatusAlert(Error.Value, palette, error: true", form);
        Assert.Contains("if (!_isSessionHeld)\n            fields.Add(Action($\"{Localize(\"Login_NoAccountCreateOne\")} \"", form);
        // Every state goes through the one place that remembers the session.
        Assert.DoesNotContain(" Auth = state;", Source("AndroidSliceShell.cs"));
    }

    [Fact]
    public void WithNobodySignedIn_TheStepIsTheStarts_AlsoAfterAWrongPassword()
    {
        Assert.Same(Words, AndroidStartRules.Shown(Words, new(NativePhase.Ready, NativeDestination.SignIn)));
        var account = Words with { Step = StartStep.Account };
        Assert.Same(account, AndroidStartRules.Shown(account, new(NativePhase.Error, NativeDestination.SignIn, ErrorKey: NativeText.InvalidCredentials)));
    }

    [Fact]
    public void TheLaunchLook_CoversOnlyWhatNeedsNobody()
    {
        Assert.Equal([StartStep.Open, StartStep.Words, StartStep.Account, StartStep.Question],
            Enum.GetValues<StartStep>().Where(step => AndroidStartRules.NeedsSomebody(Words with { Step = step })));
        Assert.True(AndroidStartRules.NeedsSomebody(Words with { Step = StartStep.Checking, Problem = StartProblem.Offline }));
    }

    [Fact]
    public void AWordFallsInOnce_AndNoOtherMoves()
    {
        var fall = new AndroidStartFall();
        fall.Show(["a"], moves: true);
        Assert.Equal(("a", (1.0, 0.0)), (fall.Falling, fall.Of("a")));
        fall.Advance(TimeSpan.FromSeconds(1));
        fall.Advance(TimeSpan.FromSeconds(1.2));
        Assert.InRange(fall.Of("a").Above, 0.01, 0.99);

        // Another one tapped meanwhile, and the page drawn again.
        fall.Show(["a", "b"], moves: true);
        fall.Advance(TimeSpan.FromSeconds(1.43));
        Assert.Equal(("b", (0.0, 1.0)), (fall.Falling, fall.Of("a")));
        fall.Advance(TimeSpan.FromSeconds(1.9));
        fall.Show(["a", "b"], moves: true);
        Assert.Equal(string.Empty, fall.Falling);

        // Taken back and tapped again.
        fall.Show(["b"], moves: true);
        fall.Show(["a", "b"], moves: true);
        Assert.Equal("a", fall.Falling);
    }

    [Fact]
    public void WithAnimationsRemoved_AWordIsThereAtOnce()
    {
        var fall = new AndroidStartFall();
        fall.Show(["a"], moves: false);
        Assert.Equal((string.Empty, (0.0, 1.0)), (fall.Falling, fall.Of("a")));
        // Removed while one is on its way.
        fall.Show(["a", "b"], moves: true);
        fall.Show(["a", "b"], moves: false);
        Assert.Equal(string.Empty, fall.Falling);
        Assert.Equal((0.0, 1.0), fall.Of("b"));
        Assert.Contains("ValueAnimator.AreAnimatorsEnabled()", Source("AndroidSliceShell.Start.Compose.cs"));
    }

    [Fact]
    public void TheHalvesMeetAtTheHinge_AlsoWhenTheFoldableIsFlat()
    {
        var flat = new NativeWindowPosture(852, 883, 852, NativeFoldState.Flat, NativeHingeOrientation.Vertical, new(426, 0, 426, 883));
        Assert.Equal(new NativeFoldSplit(NativeHingeOrientation.Vertical, 426, 0), AndroidStartRules.Halves(flat, 0, 852));
        // On its side the hinge runs across, and the panes stand beside each other as on a tablet.
        Assert.Null(AndroidStartRules.Halves(flat with { Hinge = NativeHingeOrientation.Horizontal }, 0, 852));
        Assert.Null(AndroidStartRules.Halves(new(1200, 800, 800), 0, 1200));
    }

    [Theory]
    [InlineData("The drama counts.", 92, 1, 370, 88)]
    [InlineData("The drama counts.", 40, 1, 370, 40)]
    [InlineData("The drama counts.", 40, 2, 370, 54)]
    [InlineData("괜찮아요", 92, 1, 300, 75)]
    public void ALargeTextKeepsItsLongestWordWhole(string value, double size, double scale, double width, double expected) =>
        Assert.Equal(expected, AndroidStartRules.LargeSize(value, size, scale, width), 1.0);

    [Fact]
    public void WordsByLevel_AreOfferedWhereTheLanguageHasThem_AndCountWithTheTapped()
    {
        Assert.Contains("LibraryQuickAddItems => OffersLevels\n", Source("AndroidSliceShell.Tabs.cs"));
        var levels = Source("AndroidSliceShell.Levels.cs");
        Assert.Contains("LevelWords.For(Dashboard.TargetLanguage, profile.NativeLanguage) is not null", levels);
        Assert.Contains("await Task.Run(() => page.AddAsync(", levels);
        // Another learner, and a page opened from the list beside it, leave none of it.
        Assert.Contains("ResetLevels();", SourceSlice.From(Source("AndroidSliceShell.Library.cs"), "private void ResetLibrary()"));
        Assert.Contains("if (!LeaveLevels())", SourceSlice.Between(Source("AndroidSliceShell.Library.cs"), "private bool LeaveNewWord()", "private void UnderNewWord("));
        var pages = Source("AndroidSliceShell.Start.Compose.cs");
        Assert.Contains("state.Levels is { } levels", pages);
        Assert.DoesNotContain("Tapped.Count", pages);
    }

    [Fact]
    public void EachTabHasItsCardInItsPagesFlow()
    {
        Assert.Contains("IntroducedTab.Study, palette)", Source("AndroidSliceShell.StudyBoard.Compose.cs"));
        Assert.Contains("IntroducedTab.Library, palette, MountainBySource)", Source("AndroidSliceShell.Tabs.Compose.cs"));
        Assert.Contains("IntroducedTab.Settings, palette)", Source("AndroidSliceShell.SettingsPages.Compose.cs"));
        Assert.Contains("IntroducedTab.Sam, ", Source("AndroidSliceShell.Sam.Compose.cs"));
        // Another learner gets their own.
        Assert.Contains("ResetIntroductions();", Source("AndroidSliceShell.Tabs.cs"));
    }

    private static string Source(string name) => File.ReadAllText(Path.Combine(typeof(AndroidStartTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!, name)).Replace("\r\n", "\n");
}
