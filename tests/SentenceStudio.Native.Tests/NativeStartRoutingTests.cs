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

    [Fact]
    public async Task An_account_confirmed_later_gets_the_start_also_after_a_restart_without_a_connection()
    {
        using var fixture = new NativeSliceFixture(knowsTheStart: true);
        await fixture.SeedProfileAsync(A);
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

    [Fact]
    public async Task Nobody_signed_in_completes_no_start()
    {
        using var fixture = new NativeSliceFixture(knowsTheStart: true);
        Assert.False(await fixture.Auth.CompleteStartAsync());
    }
}
