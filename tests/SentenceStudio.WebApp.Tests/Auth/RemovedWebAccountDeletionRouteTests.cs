using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebApp.Tests.Infrastructure;

namespace SentenceStudio.WebApp.Tests.Auth;

/// <summary>
/// The web app has no address of its own that deletes an account or a profile (issue 925): the
/// account page deletes through the API's <c>DELETE /api/auth/account</c>, as every app does.
/// The old <c>/account-action/DeleteAccount</c> was open to anyone and, with nobody signed in,
/// deleted whichever profile its query named.
/// </summary>
public sealed class RemovedWebAccountDeletionRouteTests : IAsyncLifetime
{
    private const string Password = "IntegrationTest1!";

    private readonly OperatorWebAppFactory _factory = new(nameof(RemovedWebAccountDeletionRouteTests));

    public Task InitializeAsync() => _factory.InitializeAsync();

    public Task DisposeAsync() => _factory.DisposeAsync();

    [WebAppPostgresFact]
    public async Task TheOldAddress_SignedOutOrSignedIn_LeavesEveryProfileAndAccount()
    {
        var learner = await _factory.SeedLearnerAsync("removed-route-owner@sentencestudio.test", Password);
        var other = await _factory.SeedLearnerAsync("removed-route-other@sentencestudio.test", Password);

        var anonymous = _factory.CreateBrowserClient();
        await anonymous.GetAsync($"/account-action/DeleteAccount?profileId={Uri.EscapeDataString(other.UserProfileId)}");

        var signedIn = _factory.CreateBrowserClient();
        await _factory.SignInAsync(signedIn, learner);
        await signedIn.GetAsync($"/account-action/DeleteAccount?profileId={Uri.EscapeDataString(learner.UserProfileId)}");
        await signedIn.GetAsync("/account-action/DeleteAccount");

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        (await db.UserProfiles.AsNoTracking().Select(p => p.Id).ToListAsync())
            .Should().Contain([learner.UserProfileId, other.UserProfileId]);
        (await users.FindByIdAsync(learner.UserId)).Should().NotBeNull("only the API deletes an account");
        (await users.FindByIdAsync(other.UserId)).Should().NotBeNull();
    }
}
