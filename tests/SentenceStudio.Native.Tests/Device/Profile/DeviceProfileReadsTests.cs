using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device;
using SentenceStudio.Native.Device.Profile;
using SentenceStudio.Native.Features.ActivityLog;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native.Tests.Device.Profile;

/// <summary>The Library counts and the Activity Log read from real device databases, and how the device build wires them.</summary>
public sealed class DeviceProfileReadsTests
{
    private const string A = DeviceTestDatabase.OwnerA;
    private const string B = DeviceTestDatabase.OwnerB;

    private static DeviceProfileReads Reads(DeviceTestDatabase db) =>
        new(db.Databases, db.Scope, NullLogger<DeviceProfileReads>.Instance);

    private static Task AddCompletionAsync(DeviceTestDatabase db, string id, string owner, DateTime date,
        string type, string? resource = null, string? skill = null, DateTime? created = null) =>
        db.ExecAsync(A,
            """
            INSERT INTO "DailyPlanCompletion" ("Id", "UserProfileId", "Date", "PlanItemId", "ActivityType", "ResourceId", "SkillId",
                "IsCompleted", "MinutesSpent", "EstimatedMinutes", "Priority", "TitleKey", "DescriptionKey", "Rationale", "CreatedAt", "UpdatedAt")
            VALUES (@id, @owner, @date, @id, @type, @resource, @skill, 0, 5, 10, 0, 't', 'd', '', @created, @created)
            """, ("@id", id), ("@owner", owner), ("@date", date), ("@type", type), ("@resource", resource),
            ("@skill", skill), ("@created", created ?? date));

    [Fact]
    public async Task The_library_counts_cover_the_owners_words_active_skills_and_complete_pairs_only()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(A, "LearnerLed", "w1", "w2", "w3");
        await db.ExecAsync(A,
            "INSERT INTO \"VocabularyWord\" (\"Id\", \"CreatedAt\", \"UpdatedAt\", \"UserProfileId\") VALUES ('theirs', @t, @t, @b)",
            ("@t", DateTime.UtcNow), ("@b", B));
        await db.ExecAsync(A,
            """
            INSERT INTO "SkillProfile" ("Id", "Language", "UserProfileId", "CreatedAt", "UpdatedAt", "IsArchived") VALUES
              ('s1', 'Korean', @a, @t, @t, 0), ('s2', 'Korean', @a, @t, @t, 1), ('s3', 'Korean', @b, @t, @t, 0)
            """, ("@a", A), ("@b", B), ("@t", DateTime.UtcNow));
        await db.ExecAsync(A,
            """
            INSERT INTO "MinimalPair" ("Id", "UserId", "VocabularyWordAId", "VocabularyWordBId", "CreatedAt", "UpdatedAt") VALUES
              ('p1', @a, 'w1', 'w2', @t, @t), ('p2', @a, 'w1', 'theirs', @t, @t), ('p3', @b, 'w2', 'w3', @t, @t)
            """, ("@a", A), ("@b", B), ("@t", DateTime.UtcNow));

        var counts = await Reads(db).CountAsync(A, default);

        Assert.Equal(new NativeLibraryCountSet(3, 1, 1), counts);
        Assert.Equal(new NativeLibraryCountSet(0, 0, 0), await Reads(db).CountAsync("", default));
        Assert.Equal(new NativeLibraryCountSet(0, 0, 0), await Reads(db).CountAsync("not-a-guid", default));
    }

    [Fact]
    public async Task The_activity_log_reads_the_owners_days_in_order_with_titles_and_whether_older_ones_exist()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(A, "LearnerLed", "w1");
        var today = DateTime.UtcNow.Date;
        await db.ExecAsync(A,
            "INSERT INTO \"SkillProfile\" (\"Id\", \"Title\", \"Language\", \"UserProfileId\", \"CreatedAt\", \"UpdatedAt\", \"IsArchived\") VALUES ('sk', 'Cafe', 'Korean', @a, @t, @t, 0), ('old', 'Gone', 'Korean', @a, @t, @t, 1)",
            ("@a", A), ("@t", today));
        await AddCompletionAsync(db, "c2", A, today, "Cloze", "resource-" + A[..8], "sk", today.AddHours(2));
        await AddCompletionAsync(db, "c1", A, today.AddDays(-1), "Reading", null, "old");
        await AddCompletionAsync(db, "c0", A, today.AddDays(-30), "Reading");
        await AddCompletionAsync(db, "other", B, today, "Cloze");

        var rows = await Reads(db).ReadAsync(A, today.AddDays(-7), today, ["Cloze", "Reading"], default);

        Assert.Equal(["c1", "c2"], rows.Completions.Select(row => row.Id));
        Assert.True(rows.HasMore);
        Assert.Equal("Words", rows.ResourceNames["resource-" + A[..8]]);
        Assert.Equal("Cafe", rows.SkillNames["sk"]);
        Assert.DoesNotContain("old", rows.SkillNames.Keys); // an archived skill is not named

        var onlyCloze = await Reads(db).ReadAsync(A, today.AddDays(-7), today, ["Cloze"], default);
        Assert.False(onlyCloze.HasMore); // the older row is Reading
        var none = await Reads(db).ReadAsync("", today.AddDays(-7), today, ["Cloze"], default);
        Assert.Empty(none.Completions);
    }

    [Fact]
    public async Task The_reader_uses_the_device_source_when_one_is_registered_and_the_device_build_resolves_every_batch_A_type()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(A, "LearnerLed", "w1");
        var today = DateTime.UtcNow.Date;
        await AddCompletionAsync(db, "c1", A, today, "Cloze");

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(db.Databases);
        services.AddSingleton<IUserScopeProvider>(db.Scope);
        services.AddDeviceSliceStores();
        services.AddDeviceProfileStores();
        // No ApplicationDbContext is registered: any EF fallback would throw here.
        using var provider = services.BuildServiceProvider();

        var reader = new ActivityLogReader(
            provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<ActivityLogReader>.Instance);
        var log = await reader.ReadAsync(A, DateTime.UtcNow, 8, null);
        Assert.Single(log.Weeks.SelectMany(week => week.Days).SelectMany(day => day.Plans));

        var counts = await new NativeLibraryCounts(provider.GetRequiredService<IServiceScopeFactory>()).CountAsync(A, default);
        Assert.Equal(1, counts!.Words);

        Assert.NotNull(provider.GetRequiredService<IUserProfileWriteStore>());
        Assert.NotNull(provider.GetRequiredService<ISkillProfileEditStore>());
        Assert.NotNull(provider.GetRequiredService<IVocabularyProgressStore>());
        var write = provider.GetRequiredService<IUserProfileWriteStore>();
        Assert.True(await write.SavePreferredSessionMinutesAsync(A, 33));
        Assert.Equal(33, (await write.GetByIdAsync(A))!.PreferredSessionMinutes);
        Assert.Equal(SentenceStudio.Shared.Models.LearningMode.LearnerLed,
            await provider.GetRequiredService<IVocabularyProgressStore>().GetLearningModeAsync(A));
    }
}
