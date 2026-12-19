using System.Reflection;
using System.Xml.Linq;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Abstractions;
using SentenceStudio.Native;

namespace SentenceStudio.Native.Android.Tests;

public sealed class AndroidAuthCompositionTests
{
    [Fact]
    public void NormalHeadUsesOwnerBoundCoreSyncAndProductionPlanAndQuiz()
    {
        var root = Path.GetFullPath(typeof(AndroidAuthCompositionTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!);
        var source = File.ReadAllText(Path.Combine(root, "AndroidServiceHost.cs"));

        Assert.Contains("services.AddHttpClient(\"AuthClient\"", source);
        Assert.Contains("services.AddSyncServices(databasePath, apiUri, downloadOnlyProfile: true);", source);
        Assert.DoesNotContain("services.AddApiClients(apiUri);", source);
        var normalOnly = source.IndexOf(
            "if (!preview)\n        {\n#if !DEVICE_ONLY\n            if (!deviceData)\n            {\n                services.AddSyncServices(databasePath, apiUri, downloadOnlyProfile: true);",
            StringComparison.Ordinal);
        Assert.True(normalOnly >= 0,
            "Owner-bound CoreSync must be normal-only, and never on the device data layer.");
        var normalEnd = source.IndexOf("services.AddTransient<IPlanDateContext>",
            normalOnly, StringComparison.Ordinal);
        Assert.True(normalEnd > normalOnly);
        Assert.DoesNotContain("IAiGatewayClient", source[normalOnly..normalEnd]);
        Assert.DoesNotContain("AuthenticatedHttpMessageHandler", source);
        Assert.Contains("services.AddOwnerBoundNativeAiGateway(apiUri);",
            source[normalOnly..normalEnd]);
        Assert.Contains("services.AddSingleton<ISyncService, SyncService>();", source);
        Assert.Contains("services.AddSentenceStudioNativeSlice();", source);
        Assert.Contains("services.AddSentenceStudioNativeIdentityAuth();", source);
        Assert.Contains("services.AddOwnerBoundNativeSyncReadiness();", source);
        Assert.Contains("services.AddSentenceStudioNativeProductionAdapters();", source);
        Assert.True(source.IndexOf("services.AddSentenceStudioNativeSlice();", StringComparison.Ordinal)
            < source.IndexOf("services.AddSentenceStudioNativeProductionAdapters();",
                StringComparison.Ordinal));
        Assert.Contains("AndroidPlanServiceRegistrations.AddProduction(services);", source);
        Assert.Contains("AndroidPlanServiceRegistrations.AddCommon(services, efStores: !deviceData);", source);
        Assert.Contains("services.Replace(ServiceDescriptor.Singleton<INativeQuizMedia>(sp =>",
            source);
        Assert.Contains("sp.GetRequiredService<AndroidQuizMedia>()", source);
        Assert.Contains("if (!preview)\n        {\n#if DEVICE_ONLY\n            services.AddSentenceStudioNativeQuizAdapters();\n#else\n            services.AddSentenceStudioNativeProductionAdapters();",
            source);
        // The Release device build compiles no EF slice data (NativeAOT keeps none of EF).
        Assert.Contains("#if DEVICE_ONLY\n        services.AddSentenceStudioNativeSliceCore();\n#else\n        services.AddSentenceStudioNativeSlice();", source);
    }

    [Fact]
    public async Task NativeSliceOnlineWithoutExplicitSyncOptIn_RemainsUnconfirmed()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConnectivityService>(new OnlineConnectivity());
        services.AddSentenceStudioNativeSlice();
        using var provider = services.BuildServiceProvider(validateScopes: true);

        var readiness = provider.GetRequiredService<INativeSyncReadiness>();
        Assert.Equal(NativeSyncOutcome.Unconfirmed,
            await readiness.SynchronizeAsync("native-owner-a", CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            readiness.SynchronizeAsync("", CancellationToken.None));
    }

    [Fact]
    public void OwnerSwitchClearsCachedDashboardAndQuizBeforeRendering()
    {
        var root = Path.GetFullPath(typeof(AndroidAuthCompositionTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!);
        var shell = File.ReadAllText(Path.Combine(root, "AndroidSliceShell.cs"));

        Assert.Contains("if (Auth.UserId != state.UserId)", shell);
        Assert.Contains("Dashboard = new(NativePhase.Loading)", shell);
        Assert.Contains("Quiz = new(NativePhase.Idle, NativeDestination.VocabularyQuiz)", shell);
        Assert.Contains("HasDashboardOwner(Auth.UserId)", shell);
        Assert.Contains("_dashboard?.State ?? state", shell);
        Assert.Contains("_quiz?.State ?? state", shell);
    }

    [Fact]
    public void RegistrationAndRecoveryUseTypedSharedOutcomesWithoutRawHttp()
    {
        var root = Path.GetFullPath(typeof(AndroidAuthCompositionTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!);
        var source = File.ReadAllText(Path.Combine(root, "AndroidSliceShell.Auth.cs"));

        Assert.Contains("_auth.RegisterAsync(", source);
        Assert.Contains("_auth.RequestPasswordRecoveryAsync(", source);
        Assert.Contains("NativeRegistrationOutcome.SignedIn", source);
        Assert.Contains("NativeRegistrationOutcome.ConfirmationRequired", source);
        Assert.Contains("Register_CheckYourEmail", source);
        Assert.Contains("Register_VerificationSent", source);
        Assert.Contains("NativePasswordRecoveryOutcome.Accepted", source);
        Assert.Contains("ForgotPassword_ResetSent", source);
        Assert.Contains("Localize(result.ErrorKey ?? NativeText.UnexpectedError)",
            source);
        Assert.DoesNotContain("PostAsJsonAsync", source);
        Assert.DoesNotContain("HasIssuedTokensAsync", source);
        Assert.DoesNotContain("ReadFromJsonAsync", source);
        Assert.DoesNotContain("userId", source);
    }

    [Fact]
    public void NativeRegistrationAndRecoverySuccessRequireTypedAcceptedOutcomes()
    {
        var root = Path.GetFullPath(typeof(AndroidAuthCompositionTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!);
        var source = File.ReadAllText(Path.Combine(root, "AndroidSliceShell.Auth.cs"));
        var register = SourceSlice.Between(source,
            "private void SubmitRegistration()", "private void SendResetLink()");
        var recovery = SourceSlice.Between(source,
            "private void SendResetLink()", "private ComposableNode RenderAuthentication(");

        Assert.Contains("await HandleAuthAsync(signedIn, cancellationToken)",
            register);
        var registrationOutcome = register.IndexOf(
            "result.Outcome == NativeRegistrationOutcome.ConfirmationRequired",
            StringComparison.Ordinal);
        Assert.True(registrationOutcome >= 0
            && register.IndexOf("_registrationComplete = true",
                StringComparison.Ordinal) > registrationOutcome);
        Assert.Equal(1, register.Split("_registrationComplete = true").Length - 1);
        var recoveryOutcome = recovery.IndexOf(
            "result.Outcome == NativePasswordRecoveryOutcome.Accepted",
            StringComparison.Ordinal);
        Assert.True(recoveryOutcome >= 0
            && recovery.IndexOf("_resetSent = true",
                StringComparison.Ordinal) > recoveryOutcome);
        Assert.Equal(1, recovery.Split("_resetSent = true").Length - 1);
        Assert.Contains("ShowError(Localize(result.ErrorKey", register);
        Assert.Contains("ShowError(Localize(result.ErrorKey", recovery);
    }

    [Theory]
    [InlineData("AppResources.resx")]
    [InlineData("AppResources.ko.resx")]
    public void TypedAuthFeedbackHasLocalizedCopy(string culture)
    {
        var root = Path.GetFullPath(typeof(AndroidAuthCompositionTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!);
        var resources = XDocument.Load(Path.Combine(root, "..",
            "SentenceStudio.Shared", "Resources", "Strings", culture));
        var keys = resources.Descendants("data")
            .Select(entry => (string?)entry.Attribute("name") ?? string.Empty)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var key in new[]
        {
            "Register_CheckYourEmail", "Register_VerificationSent",
            "NativeAuth_PasswordRuleMet", "NativeAuth_PasswordRuleNotMet",
            "NativeAuth_RecoveryUnavailable",
            "NativeAuth_RecoveryFailed", "ForgotPassword_ResetSent",
            "Register_Failed", "Register_NotAvailable",
            "NativeOnboarding_StepDone", "NativeOnboarding_StepInProgress",
            "NativeOnboarding_StepWaiting", "NativeSam_VocabularyReviewLeaveScreen"
        })
            Assert.Contains(key, keys);
    }

    [Fact]
    public void OnboardingWritesOnlyThroughTheSharedOwnerCheckedPresenter()
    {
        var root = Path.GetFullPath(typeof(AndroidAuthCompositionTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!);
        var onboarding = File.ReadAllText(Path.Combine(
            root, "AndroidSliceShell.Onboarding.cs"));
        var services = File.ReadAllText(Path.Combine(
            root, "AndroidServiceHost.cs"));

        // The shared presenter saves on the server first, then locally, for its owner only.
        Assert.Contains("auth.SaveOnboardingProfileAsync(draft, cancellationToken)", onboarding);
        Assert.Contains("auth.FinishOnboardingAsync(createStarter, cancellationToken)", onboarding);
        Assert.Contains("auth.SuggestOnboardingNamesAsync(targetLanguage, load.Token)", onboarding);
        Assert.Contains("auth.BeginOnboardingForMissingTargetLanguageAsync(cancellationToken)",
            onboarding);
        Assert.DoesNotContain("SaveOnboardingProfileForOwnerAsync", onboarding);
        Assert.DoesNotContain("UserProfileRepository>().Save", onboarding);
        Assert.DoesNotContain("native.auth.onboarding.unavailable", onboarding);
        Assert.DoesNotContain("AndroidOnboardingGateway", onboarding);
        Assert.DoesNotContain("AndroidOnboardingGateway", services);
    }

    [Fact]
    public void ApiPhotosWaitForSharedOwnerTokenVerification()
    {
        var root = Path.GetFullPath(typeof(AndroidAuthCompositionTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!);
        var media = File.ReadAllText(Path.Combine(root, "AndroidQuizMedia.cs"));

        Assert.Contains("CanRequestWithoutOwnerToken(uri, apiRoot)", media);
        Assert.DoesNotContain("GetAccessTokenAsync", media);
        Assert.DoesNotContain("AuthenticationHeaderValue", media);
        Assert.False(File.Exists(Path.Combine(root, "AndroidOwnerTokenPolicy.cs")));
    }

    private sealed class OnlineConnectivity : IConnectivityService
    {
        public bool IsInternetAvailable => true;
    }
}
