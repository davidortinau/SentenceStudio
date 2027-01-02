using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SentenceStudio.Api.Coach.Persistence.Deletion;
using SentenceStudio.Api.Coach.Persistence.History;
using SentenceStudio.Api.Feedback.Persistence;
using SentenceStudio.Api.Auth;
using SentenceStudio.Api.Tests.Infrastructure;
using SentenceStudio.Contracts.Auth;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Tests.Coach;

/// <summary>
/// What DELETE /api/auth/account answers when the profile or the login cannot be deleted after
/// the coach and feedback erasures ran (issue 925). The real ASP.NET Identity and EF adapters
/// run on the API factory's SQLite database; a trigger makes the delete fail inside the store, so
/// the exception is the adapter's own, not a stand-in's.
/// </summary>
public sealed class AccountDeletionLateFailureTests
{
    private const string Password = "Test1234!";

    [Fact]
    public async Task ALoginStoreThatThrows_AfterTheProfileWasDeleted_SaysPartOfItIsGone()
    {
        var (problem, profileSurvives, loginSurvives) = await DeleteWithTriggerAsync("AspNetUsers");

        problem.Should().Be(AccountDeletionProblem.PartlyRemoved, "the profile row was committed before the login failed");
        profileSurvives.Should().BeFalse();
        loginSurvives.Should().BeTrue("the login is what the retry signs in with");
    }

    [Fact]
    public async Task AProfileThatCannotBeDeleted_BeforeAnythingWasRemoved_SaysNothingWasRemoved()
    {
        var (problem, profileSurvives, loginSurvives) = await DeleteWithTriggerAsync("UserProfile");

        problem.Should().Be(AccountDeletionProblem.NothingRemoved);
        profileSurvives.Should().BeTrue();
        loginSurvives.Should().BeTrue();
    }

    [Fact]
    public async Task ALoginDeleteThatReturnsAFailedResult_AfterTheProfileWasDeleted_SaysPartOfItIsGone()
    {
        // Nothing throws here: the login's concurrency stamp changes after the API read it, so
        // Identity's DeleteAsync returns a failed IdentityResult (ConcurrencyFailure).
        var (problem, profileSurvives, loginSurvives) = await DeleteWithTriggerAsync(table: null);

        problem.Should().Be(AccountDeletionProblem.PartlyRemoved, "the profile row was committed before the login delete failed");
        profileSurvives.Should().BeFalse();
        loginSurvives.Should().BeTrue("the login is what the retry signs in with");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AfterPartlyRemoved_DeletingAgainFinishesFromTheLoginAlone(bool signInAgainFirst)
    {
        // The state #926 left: the profile row is gone, the login stays, and the learner holds a
        // token for it (or signs in again). Either way the next delete has to end the account.
        using var baseFactory = new JwtBearerApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<ICoachDataDeletionService>();
            services.AddSingleton<ICoachDataDeletionService>(new NothingToErase());
            services.RemoveAll<IFeedbackDataDeletionService>();
            services.AddSingleton<IFeedbackDataDeletionService>(new NothingToErase());
        }));
        using var client = factory.CreateClient();
        var email = $"retry-{Guid.NewGuid():N}@test.local";
        (await client.PostAsJsonAsync("/api/auth/register", new { Email = email, Password })).EnsureSuccessStatusCode();

        string userId, profileId = Guid.NewGuid().ToString();
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var user = (await users.FindByEmailAsync(email))!;
            (await users.ConfirmEmailAsync(user, await users.GenerateEmailConfirmationTokenAsync(user))).Succeeded.Should().BeTrue();
            db.UserProfiles.Add(new UserProfile { Id = profileId, Name = "Learner", CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
            user.UserProfileId = profileId;
            (await users.UpdateAsync(user)).Succeeded.Should().BeTrue();
            userId = user.Id;
            await db.Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER refuse_delete BEFORE DELETE ON \"AspNetUsers\" BEGIN SELECT RAISE(ABORT, 'delete refused'); END;");
        }

        async Task<string> SignInAsync()
        {
            var login = await client.PostAsJsonAsync("/api/auth/login", new { Email = email, Password });
            login.EnsureSuccessStatusCode();
            return (await login.Content.ReadFromJsonAsync<AuthResponse>())!.Token;
        }

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await SignInAsync());
        var first = await client.DeleteAsync("/api/auth/account");
        first.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        (await first.Content.ReadFromJsonAsync<Problem>())!.Detail.Should().Be(AccountDeletionProblem.PartlyRemoved);

        using (var scope = factory.Services.CreateScope())
        {
            // What the learner's next attempt meets once the store accepts the delete.
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                .Database.ExecuteSqlRawAsync("DROP TRIGGER refuse_delete");
        }

        if (signInAgainFirst)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await SignInAsync());

        var second = await client.DeleteAsync("/api/auth/account");

        second.StatusCode.Should().Be(HttpStatusCode.OK, "the delete needs the login, not the profile row");
        using var check = factory.Services.CreateScope();
        var after = check.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        (await after.Users.AsNoTracking().AnyAsync(u => u.Id == userId)).Should().BeFalse();
        (await after.UserProfiles.AsNoTracking().AnyAsync(p => p.Id == profileId)).Should().BeFalse();
        // A third press, from a page that never heard the answer, is told the account is gone.
        (await client.DeleteAsync("/api/auth/account")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private static async Task<(string? Detail, bool ProfileSurvives, bool LoginSurvives)> DeleteWithTriggerAsync(string? table)
    {
        using var baseFactory = new JwtBearerApiFactory();
        IServiceProvider? apiServices = null;
        // The coach erasure is PostgreSQL's; here it succeeds with nothing to erase, so the
        // answer under test comes from the profile and login steps that follow them (feedback's too).
        using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<ICoachDataDeletionService>();
            services.AddSingleton<ICoachDataDeletionService>(new NothingToErase());
            services.RemoveAll<IFeedbackDataDeletionService>();
            services.AddSingleton<IFeedbackDataDeletionService>(table is null
                ? new NothingToErase(async () =>
                {
                    // Runs between the API's read of the login and its delete.
                    using var other = apiServices!.CreateScope();
                    var otherDb = other.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                    await otherDb.Database.ExecuteSqlRawAsync("UPDATE \"AspNetUsers\" SET \"ConcurrencyStamp\" = 'changed-by-another-request'");
                })
                : new NothingToErase());
        }));
        apiServices = factory.Services;
        using var client = factory.CreateClient();
        var email = $"late-failure-{Guid.NewGuid():N}@test.local";
        (await client.PostAsJsonAsync("/api/auth/register", new { Email = email, Password })).EnsureSuccessStatusCode();

        string userId, profileId = Guid.NewGuid().ToString();
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var user = (await users.FindByEmailAsync(email))!;
            (await users.ConfirmEmailAsync(user, await users.GenerateEmailConfirmationTokenAsync(user))).Succeeded.Should().BeTrue();
            db.UserProfiles.Add(new UserProfile { Id = profileId, Name = "Learner", CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
            user.UserProfileId = profileId;
            (await users.UpdateAsync(user)).Succeeded.Should().BeTrue();
            userId = user.Id;
            if (table is not null)
                await db.Database.ExecuteSqlRawAsync(table == "AspNetUsers"
                    ? "CREATE TRIGGER refuse_delete BEFORE DELETE ON \"AspNetUsers\" BEGIN SELECT RAISE(ABORT, 'delete refused'); END;"
                    : "CREATE TRIGGER refuse_delete BEFORE DELETE ON \"UserProfile\" BEGIN SELECT RAISE(ABORT, 'delete refused'); END;");
        }

        var login = await client.PostAsJsonAsync("/api/auth/login", new { Email = email, Password });
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", (await login.Content.ReadFromJsonAsync<AuthResponse>())!.Token);

        var response = await client.DeleteAsync("/api/auth/account");

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var detail = (await response.Content.ReadFromJsonAsync<Problem>())?.Detail;
        using var check = factory.Services.CreateScope();
        var after = check.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return (detail,
            await after.UserProfiles.AsNoTracking().AnyAsync(p => p.Id == profileId),
            await after.Users.AsNoTracking().AnyAsync(u => u.Id == userId));
    }

    private sealed record Problem(string? Detail);

    private sealed class NothingToErase(Func<Task>? whileErasingFeedback = null) : ICoachDataDeletionService, IFeedbackDataDeletionService
    {
        async Task<FeedbackDeletionReport> IFeedbackDataDeletionService.DeleteAllForOwnerAsync(string userProfileId, CancellationToken cancellationToken)
        {
            if (whileErasingFeedback is not null) await whileErasingFeedback();
            return new FeedbackDeletionReport(true, 0, null);
        }

        public Task<CoachDeletionReport> DeleteAllForOwnerAsync(CoachOwner owner, CancellationToken cancellationToken = default) =>
            Task.FromResult(new CoachDeletionReport(true, 0, new Dictionary<string, int>(), null, false));
    }
}
