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
        added.Set.Should().Be("basic");
        added.Parts.Should().ContainSingle();
        added.Parts[0].Words.Should().HaveCount(10);
        added.Parts[0].Answers.Should().Be(6);
        (await CountsAsync(host.Services, profileId)).Should().Be((1, 1, 10, 6));

        var second = await client.PostAsync(DevSampleDataEndpoints.Route, content: null);

        second.StatusCode.Should().Be(HttpStatusCode.OK);
        (await second.Content.ReadFromJsonAsync<DevSampleDataResult>())!.AlreadyPresent.Should().BeTrue();
        (await CountsAsync(host.Services, profileId)).Should().Be((1, 1, 10, 6));
        (await CountsAsync(host.Services, otherProfileId)).Should().Be((0, 0, 0, 0),
            "another account's data is untouched");
        otherUserId.Should().NotBe(userId);
    }

    [Fact]
    public async Task AnUnknownSet_IsRefusedAndAddsNothing()
    {
        await using var factory = new JwtBearerApiFactory();
        var host = Enabled(factory);
        var (userId, profileId) = await CreateAccountAsync(host.Services, "e2e@test.local");

        var response = await Client(host, userId, profileId)
            .PostAsync(DevSampleDataEndpoints.Route + "?set=everything", content: null);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CountsAsync(host.Services, profileId)).Should().Be((0, 0, 0, 0));
    }

    [Fact]
    public async Task TheLanguagesSet_AddsSpanishBesideKorean_OnlyForTheOwner_AndOnce()
    {
        await using var factory = new JwtBearerApiFactory();
        var host = Enabled(factory);
        var (userId, profileId) = await CreateAccountAsync(host.Services, "e2e@test.local");
        var (_, otherProfileId) = await CreateAccountAsync(host.Services, "testsailor@test.local");
        var client = Client(host, userId, profileId);

        var first = await client.PostAsync(DevSampleDataEndpoints.Route + "?set=languages", content: null);

        first.StatusCode.Should().Be(HttpStatusCode.OK);
        var added = await first.Content.ReadFromJsonAsync<DevSampleDataResult>();
        added!.AlreadyPresent.Should().BeFalse();
        added.Parts.Select(part => part.Name).Should().Equal("basic", "spanish", "study-languages");
        (await CountsAsync(host.Services, profileId)).Should().Be((2, 2, 20, 10));
        (await ResourceLanguagesAsync(host.Services, profileId)).Should().BeEquivalentTo(["Korean", "Spanish"]);
        var languages = await StudyLanguagesAsync(host.Services, profileId);
        languages.TargetLanguage.Should().Be("Korean", "the current study language stays first");
        languages.List.Should().Equal("Korean", "Spanish");

        var second = await client.PostAsync(DevSampleDataEndpoints.Route + "?set=languages", content: null);

        second.StatusCode.Should().Be(HttpStatusCode.OK);
        (await second.Content.ReadFromJsonAsync<DevSampleDataResult>())!.AlreadyPresent.Should().BeTrue();
        (await CountsAsync(host.Services, profileId)).Should().Be((2, 2, 20, 10));
        (await StudyLanguagesAsync(host.Services, profileId)).List.Should().Equal("Korean", "Spanish");
        (await CountsAsync(host.Services, otherProfileId)).Should().Be((0, 0, 0, 0),
            "another account's data is untouched");
        (await StudyLanguagesAsync(host.Services, otherProfileId)).List.Should().NotContain("Spanish");
    }

    [Fact]
    public async Task TheManySet_AddsThreeThousandDistinctWords_Once()
    {
        await using var factory = new JwtBearerApiFactory();
        var host = Enabled(factory);
        var (userId, profileId) = await CreateAccountAsync(host.Services, "e2e@test.local");
        var client = Client(host, userId, profileId);
        const int lists = DevSampleDataEndpoints.ManyLists;
        const int words = lists * DevSampleDataEndpoints.ManyWordsPerList;
        const int answers = lists * DevSampleDataEndpoints.ManyAnswersPerList;

        var first = await client.PostAsync(DevSampleDataEndpoints.Route + "?set=many", content: null);

        first.StatusCode.Should().Be(HttpStatusCode.OK);
        (await CountsAsync(host.Services, profileId)).Should().Be((2, 1 + lists, 10 + words, 6 + answers));
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            (await db.VocabularyWords.Where(row => row.UserProfileId == profileId)
                    .Select(row => row.TargetLanguageTerm).Distinct().CountAsync())
                .Should().Be(10 + words, "every word is a different word");
        }

        var second = await client.PostAsync(DevSampleDataEndpoints.Route + "?set=many", content: null);

        (await second.Content.ReadFromJsonAsync<DevSampleDataResult>())!.AlreadyPresent.Should().BeTrue();
        (await CountsAsync(host.Services, profileId)).Should().Be((2, 1 + lists, 10 + words, 6 + answers));
    }

    [Fact]
    public async Task TheReadingSet_AddsThreeTextsOfDifferentShapes_Once()
    {
        await using var factory = new JwtBearerApiFactory();
        var host = Enabled(factory);
        var (userId, profileId) = await CreateAccountAsync(host.Services, "e2e@test.local");
        var client = Client(host, userId, profileId);

        var first = await client.PostAsync(DevSampleDataEndpoints.Route + "?set=reading", content: null);

        first.StatusCode.Should().Be(HttpStatusCode.OK);
        (await CountsAsync(host.Services, profileId)).Should().Be((2, 4, 26, 15));
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var texts = await db.LearningResources
                .Where(row => row.UserProfileId == profileId && row.Tags!.Contains(DevSampleDataEndpoints.ReadingTag))
                .ToDictionaryAsync(row => row.Title!, row => (row.MediaType, row.Transcript));
            texts.Keys.Should().BeEquivalentTo(DevSampleDataEndpoints.StoryTitle,
                DevSampleDataEndpoints.TalkTitle, DevSampleDataEndpoints.RunTitle);
            texts[DevSampleDataEndpoints.StoryTitle].Transcript.Should().StartWith("##Scene 1")
                .And.Contain("\n민지: ").And.Contain("\n\n##Scene 2");
            texts[DevSampleDataEndpoints.TalkTitle].MediaType.Should().Be("Podcast");
            texts[DevSampleDataEndpoints.TalkTitle].Transcript.Should().Contain("\n\n“")
                .And.Contain("벌써\n귀찮아지더라고요", "a sentence is broken across two lines");
            texts[DevSampleDataEndpoints.RunTitle].Transcript.Should().NotContain("\n");
        }

        var second = await client.PostAsync(DevSampleDataEndpoints.Route + "?set=reading", content: null);

        (await second.Content.ReadFromJsonAsync<DevSampleDataResult>())!.AlreadyPresent.Should().BeTrue();
        (await CountsAsync(host.Services, profileId)).Should().Be((2, 4, 26, 15));
    }

    private static WebApplicationFactory<Program> Enabled(WebApplicationFactory<Program> factory) =>
        factory.WithWebHostBuilder(builder => builder.UseSetting(DevSampleDataEndpoints.SettingKey, "true"));

    private WebApplicationFactory<Program> Enabled() => Enabled(_factory);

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

    private static async Task<string[]> ResourceLanguagesAsync(IServiceProvider services, string profileId)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.LearningResources.Where(row => row.UserProfileId == profileId)
            .Select(row => row.Language!).Distinct().ToArrayAsync();
    }

    private static async Task<(string TargetLanguage, string[] List)> StudyLanguagesAsync(
        IServiceProvider services, string profileId)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var profile = await db.UserProfiles.AsNoTracking().SingleAsync(row => row.Id == profileId);
        return (profile.TargetLanguage, profile.TargetLanguagesList);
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
