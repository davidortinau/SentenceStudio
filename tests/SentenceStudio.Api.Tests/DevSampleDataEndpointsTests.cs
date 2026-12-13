using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Api.Dev;
using SentenceStudio.Api.Tests.Infrastructure;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Tests;

/// <summary>
/// The session stack's sample data: only when switched on, only for a local test account, and
/// every row owned by the signed-in learner and nobody else.
/// </summary>
public sealed class DevSampleDataEndpointsTests : IClassFixture<JwtBearerApiFactory>
{
    private readonly JwtBearerApiFactory _factory;

    public DevSampleDataEndpointsTests(JwtBearerApiFactory factory) => _factory = factory;

    [Fact]
    public async Task WithoutTheSetting_TheRouteDoesNotExist()
    {
        var (userId, profileId) = await CreateAccountAsync(_factory.Services, $"off-{Guid.NewGuid():N}@test.local");
        var client = Client(_factory, userId, profileId);

        var response = await client.PostAsync(DevSampleDataEndpoints.Route, content: null);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task AnAccountThatIsNotAFixture_IsRefusedAndGetsNothing()
    {
        var host = Enabled();
        var (userId, profileId) = await CreateAccountAsync(host.Services, $"learner-{Guid.NewGuid():N}@example.invalid");

        var response = await Client(host, userId, profileId).PostAsync(DevSampleDataEndpoints.Route, content: null);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CountsAsync(host.Services, profileId)).Should().Be((0, 0, 0, 0));
    }

    [Fact]
    public async Task TheE2eAccount_GetsOneOwnedSet_AndASecondRunAddsNothing()
    {
        var host = Enabled();
        var (userId, profileId) = await CreateAccountAsync(host.Services, "e2e@test.local");
        var (otherUserId, otherProfileId) = await CreateAccountAsync(host.Services, "testsailor@test.local");
        var client = Client(host, userId, profileId);

        var first = await client.PostAsync(DevSampleDataEndpoints.Route, content: null);

        first.StatusCode.Should().Be(HttpStatusCode.OK);
        var added = await first.Content.ReadFromJsonAsync<DevSampleDataResult>();
        added!.AlreadyPresent.Should().BeFalse();
        added.Words.Should().HaveCount(10);
        added.Answers.Should().Be(6);
        (await CountsAsync(host.Services, profileId)).Should().Be((1, 1, 10, 6));

        var second = await client.PostAsync(DevSampleDataEndpoints.Route, content: null);

        second.StatusCode.Should().Be(HttpStatusCode.OK);
        (await second.Content.ReadFromJsonAsync<DevSampleDataResult>())!.AlreadyPresent.Should().BeTrue();
        (await CountsAsync(host.Services, profileId)).Should().Be((1, 1, 10, 6));
        (await CountsAsync(host.Services, otherProfileId)).Should().Be((0, 0, 0, 0),
            "another account's data is untouched");
        otherUserId.Should().NotBe(userId);
    }

    private WebApplicationFactory<Program> Enabled() =>
        _factory.WithWebHostBuilder(builder => builder.UseSetting(DevSampleDataEndpoints.SettingKey, "true"));

    private static HttpClient Client(WebApplicationFactory<Program> host, string userId, string profileId)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            TestJwtGenerator.GenerateToken(userId: userId, userProfileId: profileId));
        return client;
    }

    private static async Task<(string UserId, string ProfileId)> CreateAccountAsync(IServiceProvider services, string email)
    {
        using var scope = services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var existing = await users.FindByEmailAsync(email);
        if (existing is not null)
            return (existing.Id, existing.UserProfileId!);

        var profile = await ProfileTestSeed.SeedProfileAsync(services, Guid.NewGuid().ToString(), email: email);
        var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, UserProfileId = profile.Id };
        (await users.CreateAsync(user)).Succeeded.Should().BeTrue();
        return (user.Id, profile.Id);
    }

    private static async Task<(int Skills, int Resources, int Words, int Progress)> CountsAsync(
        IServiceProvider services, string profileId)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return (
            await db.SkillProfiles.CountAsync(row => row.UserProfileId == profileId),
            await db.LearningResources.CountAsync(row => row.UserProfileId == profileId),
            await db.VocabularyWords.CountAsync(row => row.UserProfileId == profileId),
            await db.VocabularyProgresses.CountAsync(row => row.UserId == profileId));
    }
}
