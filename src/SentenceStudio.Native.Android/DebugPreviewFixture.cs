#if DEBUG
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Plans;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Plans;
using SentenceStudio.Native.Device.Quiz;
using SentenceStudio.Services;
using SentenceStudio.Services.PlanGeneration;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Models.DailyPlanGeneration;

namespace SentenceStudio.Native.Android;

internal sealed class DebugPreviewPlanGenerator : IDeterministicPlanGenerator
{
    public IReadOnlyList<string>? FocusWordIds { get; set; }

    public Task<PlanSkeleton?> GenerateAsync(
        string? userProfileId = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (userProfileId != DebugPreviewFixture.OwnerId || FocusWordIds is null)
            throw new UnauthorizedAccessException("Preview plan needs its isolated owner and seeded words.");

        return Task.FromResult<PlanSkeleton?>(new PlanSkeleton
        {
            Activities =
            [
                new PlannedActivity
                {
                    ActivityType = nameof(PlanActivityType.VocabularyReview),
                    ResourceId = DebugPreviewFixture.ResourceId,
                    FocusVocabularyIds = FocusWordIds.ToList(),
                    EstimatedMinutes = 6,
                    Priority = 1,
                    Rationale = "Isolated Debug preview fixture",
                },
                new PlannedActivity
                {
                    ActivityType = nameof(PlanActivityType.Cloze),
                    ResourceId = DebugPreviewFixture.ResourceId,
                    EstimatedMinutes = 10,
                    Priority = 2,
                    Rationale = "Isolated Debug preview fixture",
                },
                new PlannedActivity
                {
                    ActivityType = nameof(PlanActivityType.Writing),
                    ResourceId = DebugPreviewFixture.ResourceId,
                    EstimatedMinutes = 10,
                    Priority = 3,
                    Rationale = "Isolated Debug preview fixture",
                },
            ],
            FocusVocabularyIds = FocusWordIds.ToList(),
            TotalMinutes = 26,
            ResourceSelectionReason = "Isolated Debug preview fixture",
            Narrative = new PlanNarrative(
                [new PlanResourceSummary(
                    DebugPreviewFixture.ResourceId,
                    DebugPreviewFixture.ResourceTitle,
                    "Vocabulary List",
                    "The saved vocabulary list supplies this preview plan.")],
                null,
                $"This preview plan uses {FocusWordIds.Count} saved words for review, cloze, and writing.",
                ["Practice words from the saved vocabulary list"]),
        });
    }
}

internal static class DebugPreviewFixture
{
    internal const string OwnerId = "native-android-dashboard-20260929";
    internal const string ResourceId = "native-dashboard-preview-vocabulary";
    internal const string ResourceTitle = "Debug preview vocabulary";
    private static readonly (string Target, string Native)[] Words =
    [
        ("안녕하세요", "hello"),
        ("감사합니다", "thank you"),
        ("사과", "apple"),
        ("물", "water"),
    ];

    /// <summary>
    /// Seeds the fixture into the preview owner's device database with plain SQL (one database per
    /// owner, so no other learner is in it), then makes today's plan through the device plan service.
    /// The rows are the fixture's own, not calculated copies, so none is provisional.
    /// </summary>
    public static async Task PrepareAsync(
        AndroidServiceHost host, IServiceScope scope, CancellationToken cancellationToken)
    {
        var services = scope.ServiceProvider;
        var wordIds = Enumerable.Range(0, Words.Length)
            .Select(index => $"native-dashboard-preview-word-{index}")
            .ToList();
        var now = DateTime.UtcNow;
        var database = await services.GetRequiredService<DeviceDatabases>()
            .ForOwnerAsync(OwnerId, cancellationToken);
        await database.WriteAsync(async (connection, transaction) =>
        {
            if (!await connection.ExistsAsync(transaction,
                    "SELECT 1 FROM \"UserProfile\" WHERE \"Id\" = @owner", cancellationToken, ("@owner", OwnerId)))
            {
                await connection.ExecuteAsync(transaction,
                    """
                    INSERT INTO "UserProfile" ("Id", "Email", "Name", "NativeLanguage", "TargetLanguage", "DisplayLanguage",
                        "PreferredSessionMinutes", "CreatedAt")
                    VALUES (@owner, 'native-preview@example.invalid', 'Isolated Android Debug Preview', 'English', 'Korean',
                        'English', 20, @now)
                    """, cancellationToken, ("@owner", OwnerId), ("@now", now));
                await connection.ExecuteAsync(transaction,
                    """
                    INSERT INTO "LearningResource" ("Id", "UserProfileId", "Title", "MediaType", "Language", "IsSmartResource",
                        "CreatedAt", "UpdatedAt")
                    VALUES (@id, @owner, @title, 'Vocabulary List', 'Korean', 0, @now, @now)
                    """, cancellationToken, ("@id", ResourceId), ("@owner", OwnerId), ("@title", ResourceTitle), ("@now", now));
                for (var index = 0; index < Words.Length; index++)
                {
                    // The fixture learner creates these words (a word is recorded to its creator).
                    await connection.ExecuteAsync(transaction,
                        """
                        INSERT INTO "VocabularyWord" ("Id", "CreatedAt", "UpdatedAt", "NativeLanguageTerm", "TargetLanguageTerm",
                            "Language", "UserProfileId")
                        VALUES (@id, @now, @now, @meaning, @target, 'Korean', @owner)
                        """, cancellationToken, ("@id", wordIds[index]), ("@now", now), ("@meaning", Words[index].Native),
                        ("@target", Words[index].Target), ("@owner", OwnerId));
                    await connection.ExecuteAsync(transaction,
                        "INSERT INTO \"ResourceVocabularyMapping\" (\"Id\", \"ResourceId\", \"VocabularyWordId\") VALUES (@id, @resource, @word)",
                        cancellationToken, ("@id", $"native-dashboard-preview-mapping-{index}"), ("@resource", ResourceId),
                        ("@word", wordIds[index]));
                    await DeviceQuizRows.SaveProgressAsync(connection, transaction, new VocabularyProgress
                    {
                        Id = $"native-dashboard-preview-progress-{index}",
                        UserId = OwnerId,
                        VocabularyWordId = wordIds[index],
                        MasteryScore = 0.9f,
                        ProductionInStreak = 3,
                        TotalAttempts = 8,
                        CurrentStreak = 6,
                        CreatedAt = now,
                        UpdatedAt = now,
                        FirstSeenAt = now,
                        LastPracticedAt = now,
                    }, exists: false, cancellationToken);
                }
                // SaveProgressAsync marks a row as the device's calculated copy; the fixture's are its own.
                await connection.ExecuteAsync(transaction,
                    "DELETE FROM \"_sync_provisional\" WHERE \"TableName\" = 'VocabularyProgress'", cancellationToken);
            }
            else if (await connection.CountAsync(transaction,
                    "SELECT COUNT(*) FROM \"VocabularyWord\" WHERE \"Id\" LIKE 'native-dashboard-preview-word-%'",
                    cancellationToken) != Words.Length)
            {
                throw new InvalidOperationException(
                    "Existing preview data is incomplete; it was not replaced or reset.");
            }
        }, cancellationToken);

        services.GetRequiredService<DebugPreviewPlanGenerator>().FocusWordIds = wordIds;
        services.GetRequiredService<IPreferencesService>().Set(ActiveProfile.PreferenceKey, OwnerId);
        services.GetRequiredService<DeviceUserScopeProvider>().SetActiveUser(OwnerId);
        // The preview's quiz asks in writing, target language first. The quiz reads the device's
        // preferences, which only DeviceStudySettings writes: they are its owner's rows.
        var study = services.GetRequiredService<DeviceStudySettings>();
        foreach (var (name, value) in new[]
                 {
                     (LearnerSettings.QuizDirection, "TargetToNative"),
                     (LearnerSettings.QuizPromptText, LearnerSettings.Yes),
                     (LearnerSettings.QuizPromptAudio, LearnerSettings.No),
                     (LearnerSettings.QuizPromptPhoto, LearnerSettings.No),
                 })
        {
            if (!await study.SetAsync(OwnerId, scope: null, name, value, cancellationToken))
                throw new InvalidOperationException("The preview's quiz settings could not be stored.");
        }

        using var planScope = host.CreateScope();
        var plan = planScope.ServiceProvider.GetRequiredService<DevicePlanServiceFactory>().Create(
            planScope.ServiceProvider.GetRequiredService<IUserScopeProvider>(),
            planScope.ServiceProvider.GetRequiredService<IPlanDateContext>());
        if (await plan.GetTodayAsync(cancellationToken) is null)
            await plan.GenerateTodayAsync(
                new GenerateTodaysPlanRequest { Strategy = "deterministic" },
                cancellationToken);
    }
}
#endif
