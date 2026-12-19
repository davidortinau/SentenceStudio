#if DEBUG
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Plans;
using SentenceStudio.Native.Device.Quiz;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;
using SentenceStudio.Contracts.Plans;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Native;

namespace SentenceStudio.Native.iOS.Platform;

public sealed record NativePreviewFixture(
    string Surface, string Owner, string Email, string? AppearanceToken = null)
{
    public static async Task<NativePreviewFixture?> ForAuthenticatedOwnerAsync(
        IServiceProvider provider, string? owner, CancellationToken cancellationToken)
    {
        var attributes = typeof(NativePreviewFixture).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .ToDictionary(attribute => attribute.Key, attribute => attribute.Value);
        if (!attributes.TryGetValue("SentenceStudio.Native.AuthenticatedSampleOwnerId",
                out var expectedOwner))
            return null;

        var surface = attributes.GetValueOrDefault(
            "SentenceStudio.Native.AuthenticatedSampleSurface") ?? "dashboard";
        if (surface is not ("dashboard" or "quiz" or "question" or "feedback"
                or "summary" or "complete" or "resume" or "back")
            || string.IsNullOrWhiteSpace(owner)
            || !string.Equals(owner, expectedOwner, StringComparison.Ordinal)
            || attributes.GetValueOrDefault("SentenceStudio.Native.PreviewSchema") != "true"
            || NativeApiEndpoint.FromAssembly() is not { IsLoopback: true })
            throw new InvalidOperationException(
                "An authenticated Debug sample needs the matching owner, isolated schema, and loopback API.");

        using var scope = provider.CreateScope();
        // The device data layer has no EF context: its profile store reads the owner's device database.
        var profile = provider.GetService<DeviceDatabases>() is not null
            ? await provider.GetRequiredService<IUserProfileStore>().GetByIdAsync(owner, cancellationToken)
            : await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().UserProfiles.AsNoTracking()
                .SingleOrDefaultAsync(value => value.Id == owner, cancellationToken);
        if (string.IsNullOrWhiteSpace(profile?.Email))
            throw new InvalidOperationException(
                "An authenticated Debug sample needs an existing profile for the signed-in owner.");

        return new NativePreviewFixture(surface, owner, profile.Email);
    }

    public static NativePreviewFixture? FromAssembly() =>
        FromAttributes(
            typeof(NativePreviewFixture).Assembly
                .GetCustomAttributes<AssemblyMetadataAttribute>(),
            NativeApiEndpoint.FromAssembly());

    internal static NativePreviewFixture? FromAttributes(
        IEnumerable<AssemblyMetadataAttribute> metadata, Uri? endpoint)
    {
        var attributes = metadata
            .ToDictionary(attribute => attribute.Key, attribute => attribute.Value);
        if (!attributes.TryGetValue("SentenceStudio.Native.PreviewSurface", out var surface))
            return null;
        if (surface is not ("dashboard" or "onboarding" or "onboarding-preferences"
                or "starter-loading"
                or "signin-loading"
                or "signin-error" or "question" or "mc" or "mc-feedback"
                or "mc-style-feedback-correct" or "mc-style-feedback-wrong" or "mc-back"
                or "mc-resume" or "feedback" or "summary" or "complete"
                or "back" or "resume")
            || !attributes.TryGetValue("SentenceStudio.Native.PreviewSchema", out var schema)
            || schema != "true"
            || !attributes.TryGetValue("SentenceStudio.Native.PreviewOwnerId", out var owner)
            || string.IsNullOrWhiteSpace(owner)
            || !attributes.TryGetValue("SentenceStudio.Native.PreviewEmail", out var email)
            || string.IsNullOrWhiteSpace(email)
            || endpoint is not { IsLoopback: true })
            throw new InvalidOperationException(
                "A native Debug preview needs an isolated local API, profile owner, and preview-only schema.");

        var appearance = attributes.GetValueOrDefault(
            "SentenceStudio.Native.PreviewAppearance");
        if (appearance is not null
            && !AppearanceSelection.TryParse(appearance, out _))
            throw new InvalidOperationException(
                "The isolated Debug preview appearance token is invalid.");

        return new NativePreviewFixture(surface, owner, email, appearance);
    }

    internal NativePlanCard? SelectAssignedQuizCard(NativeDashboardState dashboard)
    {
        if (Surface == "dashboard")
            return null;

        var card = dashboard.Cards.FirstOrDefault(item =>
            item.Activity == PlanActivityType.VocabularyReview && !item.IsCompleted);
        if (card is not null)
            return card;
        if (dashboard.Cards.Any(item =>
                item.Activity == PlanActivityType.VocabularyReview && item.IsCompleted))
            return null;
        throw new InvalidOperationException("The preview plan has no assigned quiz card.");
    }

    internal bool ShouldShowRestoredSummary(NativeQuizState quiz) =>
        Surface is not ("complete" or "back" or "mc-back")
        && quiz is { Phase: NativePhase.Summary,
            Destination: NativeDestination.QuizSummary };

    public async Task SeedAsync(IServiceProvider provider)
    {
        if (provider.GetService<DeviceDatabases>() is { } deviceDatabases)
        {
            await SeedDeviceAsync(provider, deviceDatabases);
            return;
        }
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var fixtureNow = scope.ServiceProvider.GetRequiredService<IPlanDateContext>().UtcNow;
        if (await db.UserProfiles.AnyAsync(profile => profile.Id != Owner))
            throw new InvalidOperationException(
                "The isolated Debug fixture refuses a database containing another owner.");

        if (!await db.UserProfiles.AnyAsync(profile => profile.Id == Owner))
        {
            db.UserProfiles.Add(new UserProfile
            {
                Id = Owner,
                Email = Email,
                Name = "Preview fixture",
                NativeLanguage = "English",
                TargetLanguage = "Korean",
                DisplayLanguage = "English",
                CreatedAt = fixtureNow
            });
        }

        var resourceId = $"ios-native-preview-{Owner}";
        if (!await db.LearningResources.AnyAsync(resource => resource.Id == resourceId))
        {
            db.LearningResources.Add(new LearningResource
            {
                Id = resourceId,
                UserProfileId = Owner,
                Title = "Preview vocabulary",
                MediaType = "Vocabulary List",
                Language = "Korean",
                CreatedAt = fixtureNow
            });

            var vocabulary = new (string Target, string Meaning)[]
            {
                ("안녕하세요", "hello"), ("감사합니다", "thank you"),
                ("물", "water"), ("책", "book"), ("사람", "person"),
                ("학교", "school"), ("음식", "food"), ("집", "home"),
                ("친구", "friend"), ("시간", "time"), ("오늘", "today"),
                ("내일", "tomorrow"), ("사과", "apple"), ("나무", "tree"),
                ("도시", "city"), ("바다", "sea"), ("하늘", "sky"),
                ("아침", "morning"), ("저녁", "evening"), ("길", "street")
            };
            var multipleChoiceFixture = Surface.StartsWith("mc", StringComparison.Ordinal);
            for (var index = 0; index < vocabulary.Length; index++)
            {
                var wordId = $"ios-native-preview-word-{Owner}-{index}";
                db.VocabularyWords.Add(new VocabularyWord
                {
                    Id = wordId,
                    // The fixture learner creates these words (a word is recorded to its creator).
                    UserProfileId = Owner,
                    TargetLanguageTerm = vocabulary[index].Target,
                    NativeLanguageTerm = vocabulary[index].Meaning,
                    Language = "Korean"
                });
                db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping
                {
                    Id = $"ios-native-preview-map-{Owner}-{index}",
                    ResourceId = resourceId,
                    VocabularyWordId = wordId
                });
                db.VocabularyProgresses.Add(new VocabularyProgress
                {
                    Id = $"ios-native-preview-progress-{Owner}-{index}",
                    UserId = Owner,
                    VocabularyWordId = wordId,
                    MasteryScore = multipleChoiceFixture ? 0f : 0.45f,
                    CurrentStreak = multipleChoiceFixture ? 0f : 3f,
                    TotalAttempts = multipleChoiceFixture ? 0 : 3,
                    QuizRecognitionDemonstrations = multipleChoiceFixture ? 0 : 3,
                    NextReviewDate = fixtureNow.AddDays(-3)
                });
            }
            await db.SaveChangesAsync();
        }

        provider.GetRequiredService<IPreferencesService>()
            .Set(ActiveProfile.PreferenceKey, Owner);
        provider.GetRequiredService<DeviceUserScopeProvider>().SetActiveUser(Owner);
        var plans = new PlanService(
            db,
            provider.GetRequiredService<IUserScopeProvider>(),
            scope.ServiceProvider.GetRequiredService<IPlanDateContext>(),
            provider.GetRequiredService<IDeterministicPlanGenerator>(),
            scope.ServiceProvider.GetRequiredService<IPlanCopyProvider>(),
            provider.GetRequiredService<ILogger<PlanService>>());
        if (await plans.GetTodayAsync() is null)
        {
            var generated = await plans.GenerateTodayAsync(
                new GenerateTodaysPlanRequest { Strategy = "deterministic" });
            if (!generated.Items.Any(item =>
                    item.ActivityType == nameof(PlanActivityType.VocabularyReview)))
                throw new InvalidOperationException(
                    "The real plan service did not produce an assigned vocabulary activity.");
        }
    }

    private static readonly (string Target, string Meaning)[] PreviewVocabulary =
    [
        ("안녕하세요", "hello"), ("감사합니다", "thank you"),
        ("물", "water"), ("책", "book"), ("사람", "person"),
        ("학교", "school"), ("음식", "food"), ("집", "home"),
        ("친구", "friend"), ("시간", "time"), ("오늘", "today"),
        ("내일", "tomorrow"), ("사과", "apple"), ("나무", "tree"),
        ("도시", "city"), ("바다", "sea"), ("하늘", "sky"),
        ("아침", "morning"), ("저녁", "evening"), ("길", "street")
    ];

    /// <summary>
    /// The same fixture on the device data layer: plain SQL on the owner's device database (one
    /// database per owner, so another owner cannot be in it), then today's plan through the device
    /// plan service. The rows are the fixture's own, not calculated copies, so none is provisional.
    /// </summary>
    private async Task SeedDeviceAsync(IServiceProvider provider, DeviceDatabases deviceDatabases)
    {
        using var scope = provider.CreateScope();
        var dateContext = scope.ServiceProvider.GetRequiredService<IPlanDateContext>();
        var fixtureNow = dateContext.UtcNow;
        var database = await deviceDatabases.ForOwnerAsync(Owner, default);
        await database.WriteAsync(async (connection, transaction) =>
        {
            if (await connection.ExistsAsync(transaction,
                    "SELECT 1 FROM \"UserProfile\" WHERE \"Id\" <> @owner", default, ("@owner", Owner)))
                throw new InvalidOperationException(
                    "The isolated Debug fixture refuses a database containing another owner.");
            if (!await connection.ExistsAsync(transaction,
                    "SELECT 1 FROM \"UserProfile\" WHERE \"Id\" = @owner", default, ("@owner", Owner)))
            {
                await connection.ExecuteAsync(transaction,
                    """
                    INSERT INTO "UserProfile" ("Id", "Email", "Name", "NativeLanguage", "TargetLanguage", "DisplayLanguage",
                        "PreferredSessionMinutes", "CreatedAt")
                    VALUES (@owner, @email, 'Preview fixture', 'English', 'Korean', 'English', 20, @now)
                    """, default, ("@owner", Owner), ("@email", Email), ("@now", fixtureNow));
            }

            var resourceId = $"ios-native-preview-{Owner}";
            if (await connection.ExistsAsync(transaction,
                    "SELECT 1 FROM \"LearningResource\" WHERE \"Id\" = @id", default, ("@id", resourceId)))
                return;
            await connection.ExecuteAsync(transaction,
                """
                INSERT INTO "LearningResource" ("Id", "UserProfileId", "Title", "MediaType", "Language", "IsSmartResource",
                    "CreatedAt", "UpdatedAt")
                VALUES (@id, @owner, 'Preview vocabulary', 'Vocabulary List', 'Korean', 0, @now, @now)
                """, default, ("@id", resourceId), ("@owner", Owner), ("@now", fixtureNow));
            var multipleChoiceFixture = Surface.StartsWith("mc", StringComparison.Ordinal);
            for (var index = 0; index < PreviewVocabulary.Length; index++)
            {
                var wordId = $"ios-native-preview-word-{Owner}-{index}";
                // The fixture learner creates these words (a word is recorded to its creator).
                await connection.ExecuteAsync(transaction,
                    """
                    INSERT INTO "VocabularyWord" ("Id", "CreatedAt", "UpdatedAt", "NativeLanguageTerm", "TargetLanguageTerm",
                        "Language", "UserProfileId")
                    VALUES (@id, @now, @now, @meaning, @target, 'Korean', @owner)
                    """, default, ("@id", wordId), ("@now", fixtureNow), ("@meaning", PreviewVocabulary[index].Meaning),
                    ("@target", PreviewVocabulary[index].Target), ("@owner", Owner));
                await connection.ExecuteAsync(transaction,
                    "INSERT INTO \"ResourceVocabularyMapping\" (\"Id\", \"ResourceId\", \"VocabularyWordId\") VALUES (@id, @resource, @word)",
                    default, ("@id", $"ios-native-preview-map-{Owner}-{index}"), ("@resource", resourceId), ("@word", wordId));
                await DeviceQuizRows.SaveProgressAsync(connection, transaction, new VocabularyProgress
                {
                    Id = $"ios-native-preview-progress-{Owner}-{index}",
                    UserId = Owner,
                    VocabularyWordId = wordId,
                    MasteryScore = multipleChoiceFixture ? 0f : 0.45f,
                    CurrentStreak = multipleChoiceFixture ? 0f : 3f,
                    TotalAttempts = multipleChoiceFixture ? 0 : 3,
                    QuizRecognitionDemonstrations = multipleChoiceFixture ? 0 : 3,
                    NextReviewDate = fixtureNow.AddDays(-3),
                    CreatedAt = fixtureNow,
                    UpdatedAt = fixtureNow,
                    FirstSeenAt = fixtureNow,
                    LastPracticedAt = fixtureNow,
                }, exists: false, default);
            }
            // SaveProgressAsync marks a row as the device's calculated copy; the fixture's are its own.
            await connection.ExecuteAsync(transaction,
                "DELETE FROM \"_sync_provisional\" WHERE \"TableName\" = 'VocabularyProgress'", default);
        }, default);

        provider.GetRequiredService<IPreferencesService>().Set(ActiveProfile.PreferenceKey, Owner);
        provider.GetRequiredService<DeviceUserScopeProvider>().SetActiveUser(Owner);
        var plans = scope.ServiceProvider.GetRequiredService<DevicePlanServiceFactory>()
            .Create(provider.GetRequiredService<IUserScopeProvider>(), dateContext);
        if (await plans.GetTodayAsync() is null)
        {
            var generated = await plans.GenerateTodayAsync(
                new GenerateTodaysPlanRequest { Strategy = "deterministic" });
            if (!generated.Items.Any(item =>
                    item.ActivityType == nameof(PlanActivityType.VocabularyReview)))
                throw new InvalidOperationException(
                    "The device plan service did not produce an assigned vocabulary activity.");
        }
    }
}
#endif
