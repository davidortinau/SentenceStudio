using System.Collections.Immutable;
using SentenceStudio.Native;

namespace SentenceStudio.Native.Android;

internal static class AndroidRoutePolicy
{
    // Add a bottom tab only when its top-level destination has a working native screen.
    // Resources joined Dashboard once its native Compose browser and form shipped (AF-A01).
    public static ImmutableArray<NativeDestination> TopLevelDestinations { get; } =
        [NativeDestination.Dashboard, NativeDestination.Resources];

    public static bool UsesBottomTabs => TopLevelDestinations.Length > 1;

    /// <summary>Today's Plan is the Dashboard tab's content, so it shares the Dashboard tab.</summary>
    public static bool IsTopLevel(NativeDestination destination) =>
        destination == NativeDestination.TodaysPlan
        || TopLevelDestinations.Contains(destination);

    /// <summary>Somebody signed in goes through the start, which opens Study when nothing is missing.</summary>
    public static NativeDestination AfterAuth(NativeAuthState state) =>
        state is { Phase: NativePhase.Ready, UserId: not null, Destination: NativeDestination.Dashboard or NativeDestination.Onboarding }
            ? NativeDestination.Onboarding : NativeDestination.SignIn;

    public static NativeDestination AfterQuiz(NativeQuizState state) =>
        state.Destination == NativeDestination.TodaysPlan
            && state.Phase == NativePhase.Ready
            ? NativeDestination.Dashboard
            : state.Destination == NativeDestination.QuizSummary
                ? NativeDestination.QuizSummary : NativeDestination.VocabularyQuiz;

    public static NativeDestination AfterQuizBack(NativeQuizState state) =>
        state.Phase == NativePhase.Blocked
            && state.Destination == NativeDestination.VocabularyQuiz
            ? NativeDestination.Dashboard : AfterQuiz(state);

    public static bool HandlesBack(NativeDestination destination) =>
        destination is NativeDestination.VocabularyQuiz or NativeDestination.QuizSummary;
}
