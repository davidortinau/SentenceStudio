using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// Issue 857: the onboarding language steps ended the app on Android. Composing the
/// unselected option, an OutlinedButton left on the binding's default shape, threw
/// "ComposableLambdaImpl cannot be cast to Function1" at ButtonKt.OutlinedButton, so a learner
/// never reached the language choice. With an explicit Shape the steps composed and the
/// learner chose both languages on the emulator. This test project has no Compose runtime,
/// so it pins that construction in the source.
/// </summary>
public sealed class AndroidOnboardingOptionContractTests
{
    [Fact]
    public void UnselectedOnboardingOption_SetsAnExplicitShape()
    {
        var onboarding = Source("AndroidSliceShell.Onboarding.cs");
        var option = SourceSlice.From(onboarding, "private ComposableNode OnboardingOption(");
        option = SourceSlice.Until(option, "\n    }\n");

        // The selected option is a filled Button; everything after it is the unselected one.
        var unselected = SourceSlice.From(option, "new OutlinedButton(");
        unselected = SourceSlice.Until(unselected, "};");

        Assert.Contains("Shape = Shape.RoundedCorners(AndroidVisualTheme.ControlRadius)",
            unselected);
        Assert.Contains("return outlined;", option);
    }

    private static string Source(string name)
    {
        var root = typeof(AndroidOnboardingOptionContractTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;
        return File.ReadAllText(Path.Combine(root, name));
    }
}
