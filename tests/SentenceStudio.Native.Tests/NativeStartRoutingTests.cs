using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Where a sign-in leads an account that only looks set up, since registering gives every profile English and Korean
/// (docs/moeum.md, "Milestone 7").
/// </summary>
public sealed class NativeStartRoutingTests
{
    private const string A = NativeSliceFixture.UserA;

    private static async Task NewAsync(NativeSliceFixture fixture)
    {
        await fixture.SeedProfileAsync(A);
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.UserProfiles.Single(row => row.Id == A).CreatedAt = SentenceStudio.Services.Starting.StartDefaults.NewAccountsFrom.AddDays(1);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task An_account_confirmed_later_gets_the_start_also_after_a_restart_without_a_connection()
    {
        using var fixture = new NativeSliceFixture(knowsTheStart: true);
        await NewAsync(fixture);
        var auth = fixture.Auth;
        Assert.Equal(NativeDestination.Onboarding, (await auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password")).Destination);
        Assert.True(auth.AccountConfirmed);

        fixture.Restart();
        fixture.Sync.Outcome = NativeSyncOutcome.Offline;
        auth = fixture.Auth;
        Assert.Equal(NativeDestination.Onboarding, (await auth.RestoreAsync()).Destination);
        Assert.False(auth.AccountConfirmed);

        Assert.True(await auth.CompleteStartAsync());
        Assert.Equal((NativePhase.Ready, NativeDestination.Dashboard), (auth.State.Phase, auth.State.Destination));
        fixture.Restart();
        fixture.Sync.Outcome = NativeSyncOutcome.Offline;
        Assert.Equal(NativeDestination.Dashboard, (await fixture.Auth.RestoreAsync()).Destination);
    }

    [Theory]
    [InlineData("A2", NativeSyncOutcome.Confirmed)]
    [InlineData(null, NativeSyncOutcome.Offline)]
    public async Task An_account_somebody_set_up_or_one_not_confirmed_opens_Study(string? level, NativeSyncOutcome outcome)
    {
        using var fixture = new NativeSliceFixture(knowsTheStart: true);
        await fixture.SeedProfileAsync(A);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.UserProfiles.Single(profile => profile.Id == A).TargetCEFRLevel = level;
            await db.SaveChangesAsync();
        }
        fixture.Sync.Outcome = outcome;
        Assert.Equal(NativeDestination.Dashboard, (await fixture.Auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password")).Destination);
    }

    /// <summary>Begun here, finished on another device: neither the route nor the old steps may undo that.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_was_chosen_elsewhere_stands(bool whileOpen)
    {
        using var fixture = new NativeSliceFixture(knowsTheStart: true);
        await NewAsync(fixture);
        var auth = fixture.Auth;
        Assert.Equal(NativeDestination.Onboarding, (await auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password")).Destination);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var profile = db.UserProfiles.Single(row => row.Id == A);
            (profile.Name, profile.TargetLanguage, profile.TargetCEFRLevel) = ("Elsewhere", "German", "B2");
            await db.SaveChangesAsync();
        }
        if (whileOpen)
        {
            Assert.Equal(NativeOnboardingOutcome.Success,
                (await auth.SaveOnboardingProfileAsync(new NativeOnboardingDraft("Here", "English", "Korean"))).Outcome);
            Assert.Equal(NativeOnboardingOutcome.Success, (await auth.FinishOnboardingAsync(createStarter: true)).Outcome);
            Assert.Equal(NativeDestination.Dashboard, auth.State.Destination);
        }
        fixture.Restart();
        Assert.Equal(NativeDestination.Dashboard, (await fixture.Auth.RestoreAsync()).Destination);
        fixture.Restart();
        fixture.Sync.Outcome = NativeSyncOutcome.Offline;
        Assert.Equal(NativeDestination.Dashboard, (await fixture.Auth.RestoreAsync()).Destination);
        using var check = fixture.Scope();
        var stored = check.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(("Elsewhere", "German", "B2", 0), (stored.UserProfiles.Single(row => row.Id == A).Name, stored.UserProfiles.Single(row => row.Id == A).TargetLanguage,
            stored.UserProfiles.Single(row => row.Id == A).TargetCEFRLevel, stored.LearningResources.Count()));
    }

    [Fact]
    public async Task Nobody_signed_in_completes_no_start()
    {
        using var fixture = new NativeSliceFixture(knowsTheStart: true);
        Assert.False(await fixture.Auth.CompleteStartAsync());
    }
}
