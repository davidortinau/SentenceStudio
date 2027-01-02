using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Api.Tests.Infrastructure;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Tests.Auth;

/// <summary>
/// Which logins name a profile that is no longer there (issue 928). The web sign-in and the API
/// login both mend such a login with this answer.
/// </summary>
public sealed class UserProfileLinkTests
{
    [Fact]
    public async Task OnlyALoginNamingAMissingProfileRowIsStale()
    {
        using var factory = new JwtBearerApiFactory();
        _ = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var profileId = Guid.NewGuid().ToString();
        db.UserProfiles.Add(new UserProfile { Id = profileId, Name = "Learner", CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        (await UserProfileLink.IsStaleAsync(db, new ApplicationUser { UserProfileId = profileId })).Should().BeFalse("the row exists");
        (await UserProfileLink.IsStaleAsync(db, new ApplicationUser { UserProfileId = Guid.NewGuid().ToString() })).Should().BeTrue("the row is gone");
        (await UserProfileLink.IsStaleAsync(db, new ApplicationUser { UserProfileId = null })).Should().BeFalse("nothing is named, so it is missing rather than stale");
    }
}
