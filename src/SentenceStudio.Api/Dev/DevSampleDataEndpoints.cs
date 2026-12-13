using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using SentenceStudio.Api.Auth;
using SentenceStudio.Contracts;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Dev;

/// <summary>
/// <c>POST /api/v1/dev/sample-data</c>: gives the signed-in local test account a small Korean
/// data set (a skill, a resource of ten words, and some quiz answers) so a session stack can reach
/// the screens that need vocabulary and history. <c>scripts/session-stack.sh seed</c> calls it.
/// </summary>
/// <remarks>
/// Mapped only in Development with <c>DevSampleData:Enabled</c> on, which only the session stack
/// sets, and it serves only the fixture accounts in <see cref="DevTestAccountSeeder.Accounts"/>.
/// The owner is the signed-in profile; every write goes through the repositories with it.
/// Running it twice adds nothing the second time.
/// </remarks>
public static class DevSampleDataEndpoints
{
    public const string SettingKey = "DevSampleData:Enabled";
    public const string Route = "/api/v1/dev/sample-data";

    /// <summary>Tags the resource, so a second run finds it.</summary>
    public const string ResourceTag = "session-stack-sample";

    internal static readonly (string Korean, string English)[] Words =
    [
        ("커피", "coffee"),
        ("물", "water"),
        ("우유", "milk"),
        ("빵", "bread"),
        ("케이크", "cake"),
        ("주문하다", "to order"),
        ("마시다", "to drink"),
        ("맛있다", "to be delicious"),
        ("따뜻하다", "to be warm"),
        ("얼마예요", "how much is it")
    ];

    private const string Transcript =
        "손님: 안녕하세요. 따뜻한 커피 한 잔 주세요.\n" +
        "직원: 네. 빵이나 케이크도 주문하시겠어요?\n" +
        "손님: 케이크 하나 주세요. 얼마예요?\n" +
        "직원: 만 원이에요. 맛있게 드세요.";

    private const string Translation =
        "Customer: Hello. One warm coffee, please.\n" +
        "Staff: Sure. Would you also like to order bread or cake?\n" +
        "Customer: One cake, please. How much is it?\n" +
        "Staff: It's ten thousand won. Enjoy.";

    public static bool IsEnabled(IConfiguration configuration, IHostEnvironment environment) =>
        environment.IsDevelopment()
        && string.Equals(configuration[SettingKey]?.Trim(), "true", StringComparison.OrdinalIgnoreCase);

    public static WebApplication MapDevSampleDataEndpoints(this WebApplication app)
    {
        if (IsEnabled(app.Configuration, app.Environment))
        {
            app.MapPost(Route, SeedAsync).RequireAuthorization();
        }
        return app;
    }

    private static async Task<IResult> SeedAsync(
        ClaimsPrincipal user,
        UserManager<ApplicationUser> userManager,
        SkillProfileRepository skills,
        LearningResourceRepository resources,
        VocabularyProgressService progress,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger(typeof(DevSampleDataEndpoints));
        var ownerId = user.FindFirstValue(AuthClaimTypes.UserProfileId);
        var account = user.FindFirstValue(ClaimTypes.NameIdentifier) is { } userId
            ? await userManager.FindByIdAsync(userId)
            : null;
        if (string.IsNullOrWhiteSpace(ownerId) || account is null || account.UserProfileId != ownerId)
        {
            logger.LogWarning("Sample data refused: the request has no profile of its own.");
            return Results.Unauthorized();
        }

        if (!DevTestAccountSeeder.Accounts.Any(fixture =>
                string.Equals(fixture.Email, account.Email, StringComparison.OrdinalIgnoreCase)))
        {
            return Results.Problem("Sample data is only for the local test accounts.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        var existing = (await resources.GetAllResourcesLightweightAsync(userProfileId: ownerId))
            .FirstOrDefault(resource => resource.Tags?.Contains(ResourceTag, StringComparison.Ordinal) == true);
        if (existing is not null)
        {
            return Results.Ok(new DevSampleDataResult(
                AlreadyPresent: true, SkillId: existing.SkillID, SkillTitle: null,
                ResourceId: existing.Id, ResourceTitle: existing.Title, Words: [], Answers: 0));
        }

        var skill = new SkillProfile
        {
            Title = "Ordering at a café",
            Description = "Ask for drinks and food, and ask what it costs.",
            Language = "Korean"
        };
        var skillId = await skills.SaveAsync(skill, ownerId, triggerSync: false);
        if (string.IsNullOrEmpty(skillId))
        {
            return Results.Problem("The sample skill could not be saved.", statusCode: StatusCodes.Status500InternalServerError);
        }

        var resource = new LearningResource
        {
            Title = "At the café",
            Description = "A short café dialogue and its words (session stack sample data).",
            MediaType = "Vocabulary List",
            Language = "Korean",
            Transcript = Transcript,
            Translation = Translation,
            SkillID = skillId,
            Tags = $"vocabulary,{ResourceTag}"
        };
        var words = Words.Select(word => new VocabularyWord
        {
            TargetLanguageTerm = word.Korean,
            NativeLanguageTerm = word.English
        }).ToList();
        var created = await resources.CreateOwnedResourceWithVocabularyAsync(resource, words, ownerId, cancellationToken);
        if (created.Status != ResourceCreationStatus.Success)
        {
            return Results.Problem($"The sample resource was not created ({created.Status}).",
                statusCode: StatusCodes.Status500InternalServerError);
        }

        // History: the first six words answered in a quiz, two of them wrong, so the progress
        // screens have something to show and the plan has words that are due.
        var answers = 0;
        for (var index = 0; index < 6; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await progress.RecordAttemptAsync(new VocabularyAttempt
            {
                VocabularyWordId = words[index].Id,
                UserId = ownerId,
                Activity = "VocabularyQuiz",
                InputMode = (index % 2 == 0 ? InputMode.MultipleChoice : InputMode.Text).ToString(),
                WasCorrect = index is not (2 or 5),
                LearningResourceId = resource.Id,
                UserInput = index is 2 or 5 ? "?" : words[index].TargetLanguageTerm,
                ExpectedAnswer = words[index].TargetLanguageTerm,
                ResponseTimeMs = 4000
            });
            answers++;
        }

        logger.LogInformation("Sample data added: 1 skill, 1 resource, {WordCount} words, {AnswerCount} answers.",
            words.Count, answers);
        return Results.Ok(new DevSampleDataResult(
            AlreadyPresent: false, SkillId: skillId, SkillTitle: skill.Title,
            ResourceId: resource.Id, ResourceTitle: resource.Title,
            Words: words.Select(word => $"{word.TargetLanguageTerm} = {word.NativeLanguageTerm}").ToList(),
            Answers: answers));
    }
}

public sealed record DevSampleDataResult(
    bool AlreadyPresent,
    string? SkillId,
    string? SkillTitle,
    string ResourceId,
    string? ResourceTitle,
    IReadOnlyList<string> Words,
    int Answers);
