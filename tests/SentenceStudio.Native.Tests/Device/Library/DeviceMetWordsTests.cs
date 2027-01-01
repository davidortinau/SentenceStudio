using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Library;
using SentenceStudio.Native.Device.Profile;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Native.Features.Vocabulary;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device.Library;

/// <summary>
/// "Met" is one number: Study's header, the Library's Vocabulary row and the Vocabulary list as it
/// opens count the same words, on real device databases.
/// </summary>
public sealed class DeviceMetWordsTests : IDisposable
{
    private const string A = DeviceTestDatabase.OwnerA;
    private const string B = DeviceTestDatabase.OwnerB;
    private readonly DeviceTestDatabase _db = new();

    public void Dispose() => _db.Dispose();

    private Task ResourceAsync(string owner, string id, string language, bool smart = false) => _db.ExecAsync(owner,
        """
        INSERT INTO "LearningResource" ("Id", "IsSmartResource", "CreatedAt", "UpdatedAt", "UserProfileId", "Title", "Language")
        VALUES (@id, @smart, @now, @now, @owner, @id, @language)
        """, ("@id", id), ("@smart", smart), ("@now", DateTime.UtcNow), ("@owner", owner), ("@language", language));

    private async Task WordAsync(string file, string id, string? owner, string? language, string? resource = null)
    {
        await _db.ExecAsync(file,
            """
            INSERT INTO "VocabularyWord" ("Id", "CreatedAt", "UpdatedAt", "TargetLanguageTerm", "NativeLanguageTerm", "Language", "UserProfileId")
            VALUES (@id, @now, @now, @id, @id, @language, @owner)
            """, ("@id", id), ("@now", DateTime.UtcNow), ("@language", language), ("@owner", owner));
        if (resource is not null)
            await _db.ExecAsync(file,
                """INSERT INTO "ResourceVocabularyMapping" ("Id", "ResourceId", "VocabularyWordId") VALUES (@id, @resource, @word)""",
                ("@id", resource + ":" + id), ("@resource", resource), ("@word", id));
    }

    // Practised once and long overdue.
    private Task ProgressAsync(string file, string owner, string word, bool known = false) => _db.ExecAsync(file,
        """
        INSERT INTO "VocabularyProgress" ("Id", "UserId", "VocabularyWordId", "CreatedAt", "UpdatedAt", "FirstSeenAt", "LastPracticedAt",
            "NextReviewDate", "MasteryScore", "TotalAttempts", "CorrectAttempts", "VerificationState", "IsUserDeclared",
            "ApplicationAttempts", "ApplicationCorrect", "CurrentPhase", "CurrentStreak", "EaseFactor", "ExposureCount", "IsCompleted",
            "IsPromoted", "MultipleChoiceCorrect", "ProductionAttempts", "ProductionCorrect", "ProductionInStreak",
            "RecognitionAttempts", "RecognitionCorrect", "ReviewInterval", "TextEntryCorrect")
        VALUES (@id, @owner, @word, @due, @due, @due, @due, @due, 0.4, 1, 1, @mark, @known, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)
        """, ("@id", "p-" + word), ("@owner", owner), ("@word", word), ("@known", known),
        ("@mark", (int)(known ? VerificationStatus.Confirmed : VerificationStatus.None)),
        ("@due", DateTime.UtcNow.AddDays(-30)));

    private async Task<(int Header, int Known, int Row, int List)> CountAsync(string owner, string language)
    {
        _db.Scope.Owner = owner;
        await _db.ExecAsync(owner, "UPDATE \"UserProfile\" SET \"TargetLanguage\" = @language", ("@language", language));
        var progress = new DeviceVocabularyProgressStore(_db.Databases, _db.Scope, () => new PlanDateContext(TimeZoneInfo.Utc),
            NullLogger<DeviceVocabularyProgressStore>.Instance);
        var (fresh, learning, familiar, review, known) = await progress.GetVocabSummaryCountsAsync(owner);
        var row = (await new DeviceProfileReads(_db.Databases, _db.Scope, NullLogger<DeviceProfileReads>.Instance)
            .CountAsync(owner, default)).Words;
        var catalog = await new DeviceResourceStore(_db.Databases, _db.Scope, NullLogger<DeviceResourceStore>.Instance)
            .ListOwnedVocabularyAsync(owner, default);
        var filters = new VocabularyFilterState(null, _ => { });
        filters.ChangeFilter("language", language, live: true);
        return (new VocabProgressSummary(fresh, learning, familiar, review, known, 0).Met, known, row,
            filters.Filter(catalog.Words, "added", true).Count);
    }

    [Fact]
    public async Task The_header_the_librarys_row_and_the_list_count_the_same_words_in_every_language()
    {
        await _db.SeedLearnerAsync(A, "LearnerLed", "ko1", "ko2");
        await ResourceAsync(A, "german", "German");
        await ResourceAsync(A, "daily", "Korean", smart: true);
        await WordAsync(A, "ko-alone", A, "Korean");
        await WordAsync(A, "ko-smart", A, "korean ", "daily");
        // No language of its own: in a real resource it takes that one's; a smart list gives none.
        await WordAsync(A, "by-resource", A, null, "german");
        await WordAsync(A, "by-smart-list", A, null, "daily");
        await WordAsync(A, "de1", A, "German", "german");
        await WordAsync(A, "de-alone", A, "German");
        // No one's word and another learner's, both in this learner's own resource.
        await WordAsync(A, "hidden", null, "Korean", "resource-" + A[..8]);
        await WordAsync(A, "theirs", B, "Korean", "resource-" + A[..8]);
        foreach (var word in new[] { "ko1", "hidden", "theirs", "de1", "by-smart-list" })
            await ProgressAsync(A, A, word);
        await ProgressAsync(A, A, "ko-alone", known: true);
        await ProgressAsync(A, A, "de-alone", known: true);

        Assert.Equal((4, 1, 4, 4), await CountAsync(A, "Korean"));
        Assert.Equal((3, 1, 3, 3), await CountAsync(A, "German"));
        Assert.Equal((0, 0, 0, 0), await CountAsync(A, "French"));

        await _db.SeedLearnerAsync(B, "LearnerLed", "b1");
        Assert.Equal((1, 0, 1, 1), await CountAsync(B, "Korean"));
        Assert.Equal((0, 0, 0, 0), await CountAsync(B, "German"));
    }

    [Fact]
    public async Task A_word_in_no_resource_is_met_but_never_due()
    {
        await _db.SeedLearnerAsync(A, "LearnerLed", "ko1");
        await WordAsync(A, "ko-alone", A, "Korean");
        await ProgressAsync(A, A, "ko1");
        await ProgressAsync(A, A, "ko-alone");

        Assert.Equal((2, 0, 2, 2), await CountAsync(A, "Korean"));
        var progress = new DeviceVocabularyProgressStore(_db.Databases, _db.Scope, () => new PlanDateContext(TimeZoneInfo.Utc),
            NullLogger<DeviceVocabularyProgressStore>.Instance);
        Assert.Equal(["ko1"], (await progress.GetDueVocabularyAsync(DateTime.UtcNow, A)).Select(row => row.VocabularyWordId));
    }
}
