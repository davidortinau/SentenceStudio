using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Native;

namespace SentenceStudio.Native.Tests;

/// <summary>A learner on the Dashboard whose profile has no target language is asked for it.</summary>
public sealed class NativeMissingLanguageRouteTests
{
    private static async Task ClearTargetLanguageAsync(NativeSliceFixture fixture, string owner)
    {
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        (await db.UserProfiles.SingleAsync(profile => profile.Id == owner)).TargetLanguage = "";
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task DashboardLearnerWithNoTargetLanguageIsRoutedToOnboardingAndResumesThereAfterRestart()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedProfileAsync(NativeSliceFixture.UserA);
        await fixture.SeedProfileAsync(NativeSliceFixture.UserB);
        var auth = fixture.Auth;
        Assert.Equal(NativeDestination.Dashboard,
            (await auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password")).Destination);

        // A populated profile stays on the Dashboard and nothing is marked.
        Assert.False(await auth.BeginOnboardingForMissingTargetLanguageAsync());
        Assert.Equal(NativeDestination.Dashboard, auth.State.Destination);

        // Another learner's empty profile is never read for this owner.
        await ClearTargetLanguageAsync(fixture, NativeSliceFixture.UserB);
        Assert.False(await auth.BeginOnboardingForMissingTargetLanguageAsync());

        await ClearTargetLanguageAsync(fixture, NativeSliceFixture.UserA);
        Assert.True(await auth.BeginOnboardingForMissingTargetLanguageAsync());
        Assert.Equal(NativePhase.Ready, auth.State.Phase);
        Assert.Equal(NativeDestination.Onboarding, auth.State.Destination);
        Assert.Equal(NativeSliceFixture.UserA, auth.State.UserId);
        // Already in onboarding: the route is not taken twice.
        Assert.False(await auth.BeginOnboardingForMissingTargetLanguageAsync());

        fixture.Restart();
        var restarted = fixture.Auth;
        Assert.Equal(NativeDestination.Onboarding, (await restarted.RestoreAsync()).Destination);
        // The start has asked for it and saved it.
        using (var scope = fixture.Scope())
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<UserProfileRepository>()
                .SaveEditableProfileForOwnerAsync(NativeSliceFixture.UserA, "Chosen", "English", "Korean", null, null, null));
        Assert.True(await restarted.CompleteStartAsync());
        Assert.Equal(NativeDestination.Dashboard, restarted.State.Destination);

        fixture.Restart();
        Assert.Equal(NativeDestination.Dashboard, (await fixture.Auth.RestoreAsync()).Destination);
        using var check = fixture.Scope();
        var db = check.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal("Korean", (await db.UserProfiles.AsNoTracking()
            .SingleAsync(profile => profile.Id == NativeSliceFixture.UserA)).TargetLanguage);
        Assert.Equal("", (await db.UserProfiles.AsNoTracking()
            .SingleAsync(profile => profile.Id == NativeSliceFixture.UserB)).TargetLanguage);
    }

    [Fact]
    public async Task MissingLocalProfileIsNotAMissingTargetLanguage()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedProfileAsync(NativeSliceFixture.UserA);
        var auth = fixture.Auth;
        Assert.Equal(NativeDestination.Dashboard,
            (await auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password")).Destination);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.UserProfiles.Remove(await db.UserProfiles.SingleAsync(profile =>
                profile.Id == NativeSliceFixture.UserA));
            await db.SaveChangesAsync();
        }

        // No profile on the device: no route, no marker, so onboarding can never
        // save over the server's profile from here.
        Assert.False(await auth.BeginOnboardingForMissingTargetLanguageAsync());
        Assert.Equal(NativeDestination.Dashboard, auth.State.Destination);
        Assert.False(fixture.Preferences.Get(
            $"onboarding_pending:{NativeSliceFixture.UserA}", false));
        Assert.Empty(fixture.RemoteProfileWrites);
    }

    [Fact]
    public async Task OnboardingRouteFailsClosedWithoutTheSignedInOwner()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedProfileAsync(NativeSliceFixture.UserA);
        var auth = fixture.Auth;
        Assert.False(await auth.BeginOnboardingForMissingTargetLanguageAsync());
        Assert.Equal(NativeDestination.SignIn, auth.State.Destination);

        await auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password");
        await ClearTargetLanguageAsync(fixture, NativeSliceFixture.UserA);
        fixture.Activate(NativeSliceFixture.UserB);
        Assert.False(await auth.BeginOnboardingForMissingTargetLanguageAsync());
        Assert.NotEqual(NativeDestination.Onboarding, auth.State.Destination);
    }
}
