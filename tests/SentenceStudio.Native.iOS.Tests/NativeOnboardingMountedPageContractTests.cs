using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// Issue 446 (a follow-up of issue 431): every update of the scene mounted a new onboarding
/// page, so when the suggested names arrived while the learner typed a name, the field they
/// were in was taken away and a new one took its focus: the keyboard closed and opened again.
/// The scene is not built outside the iOS head, so this reads its source; what decides it,
/// <c>OnboardingPageSource.UpdateFor</c>, and what changes the names in place,
/// <c>OnboardingView.ReplaceSuggestions</c>, run in the view tests ("Onboarding name step:
/// suggested names arriving keep the field the learner is typing in").
/// </summary>
public sealed class NativeOnboardingMountedPageContractTests
{
    [Fact]
    public void AnUpdateOfOnboarding_DrawsANewPageOnlyWhenTheMountedOneCannotStay()
    {
        var scene = ReadHead("App/ApplicationScene.cs");
        var start = scene.IndexOf("if (target == RootKind.Onboarding)", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = scene.IndexOf("if (_tabs is not null", start, StringComparison.Ordinal);
        Assert.True(end > start);
        var update = scene[start..end];

        var replace = update.IndexOf("Replace(_onboardingSlot!,", StringComparison.Ordinal);
        Assert.True(replace >= 0);
        // The mounted onboarding page is replaced in one place, and only past the check.
        Assert.Equal(replace,
            update.LastIndexOf("Replace(_onboardingSlot!,", StringComparison.Ordinal));
        var asked = update.IndexOf(
            "OnboardingPageSource.UpdateFor(_onboardingPageSource, source, focused)",
            StringComparison.Ordinal);
        Assert.True(asked >= 0 && asked < replace,
            "The scene replaces the mounted onboarding page without asking whether the next "
            + "page would draw the same or differ only in its suggested names: the name field "
            + "under the learner's typing is remounted and the keyboard closes and opens again.");
        // The check reads the mounted field (its text and focus), not what it was built with.
        Assert.Contains("var focused = FindFocusedInput(_onboardingSlot!);", update[..asked]);
        var checkedPart = update[asked..replace];
        // A page that would draw the same stays; names alone change in the mounted page.
        Assert.Contains("if (update == OnboardingPageUpdate.Keep)", checkedPart);
        Assert.Contains("update == OnboardingPageUpdate.Suggestions", checkedPart);
        Assert.Contains("_app.UpdateOnboardingSuggestions(_onboardingSlot!, _style)", checkedPart);
        // A name chosen from the suggestions is written into the mounted field.
        Assert.Contains("update == OnboardingPageUpdate.Name", checkedPart);
        Assert.Contains("_app.UpdateOnboardingName(_onboardingSlot!)", checkedPart);

        // What the mounted page was drawn from is recorded when it is installed and whenever
        // it is changed or replaced.
        Assert.Equal(2, scene.Split("_onboardingPageSource = ").Length - 1);

        // The controller answers from the same values the page is built from, and changes the
        // names through the view that drew them.
        var controller = ReadHead("App/ApplicationController.Onboarding.cs");
        Assert.Contains("internal OnboardingPageSource OnboardingPageSourceFor(", controller);
        Assert.Contains(
            "OnboardingView.ReplaceSuggestions(page, style, OnboardingSuggestions, _busy, Text)",
            controller);
        Assert.Contains(
            "OnboardingView.ShowChosenName(page, _onboardingDraft, _busy)", controller);
    }

    private static string ReadHead(string file) => File.ReadAllText(
        Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(CurrentFile())!,
            "../../src/SentenceStudio.Native.iOS", file)));

    private static string CurrentFile([CallerFilePath] string file = "") => file;
}
