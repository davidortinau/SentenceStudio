using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Api.Sync.V2;
using SentenceStudio.Api.Tests.AppOperations;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Tests.Sync;

/// <summary>Where a resource is from as devices send it (docs/sync-contract.md), on PostgreSQL.</summary>
public sealed class DeviceSyncResourceSourcePostgresTests
{
    private static readonly DateTime Monday = new(2026, 11, 9, 8, 0, 0, DateTimeKind.Utc);
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [ApplicationOperationPostgresFact]
    public async Task The_migration_adds_one_nullable_column_and_is_recorded()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("source_migration");
        await using var db = harness.NewContext();

        (await db.Database.GetAppliedMigrationsAsync()).Should().Contain("20261231230000_AddLearningResourceSourceKind");
        (await db.Database.SqlQuery<string>(
            $"""
            SELECT data_type || ' ' || is_nullable AS "Value" FROM information_schema.columns
            WHERE table_name = 'LearningResource' AND column_name = 'SourceKind'
            """).ToListAsync()).Should().Equal("text YES");
    }

    [ApplicationOperationPostgresFact]
    public async Task A_known_source_is_stored_an_unknown_one_is_left_out_and_the_resource_is_kept_either_way()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("source_values");
        var (a, b) = (await LearnerAsync(harness), await LearnerAsync(harness));
        var (film, newer) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());

        var made = await PushAsync(harness, a, Create(film, new { Title = "Film", MediaType = "Video", SourceKind = "Drama" }),
            Create(newer, new { Title = "Newer", MediaType = "Other", SourceKind = "hologram" }));
        made.Results.Should().OnlyContain(result => result.Status == SyncPushStatus.Applied);
        (await SourceAsync(harness, film)).Should().Be(WordSources.Drama);
        (await SourceAsync(harness, newer)).Should().BeNull();

        // An older app's edit does not name it; a newer app's unknown value does not replace it.
        await PushAsync(harness, a, Edit(film, new { Title = "Film 2", UpdatedAt = Monday.AddHours(1) }, 1),
            Edit(film, new { Title = "Film 3", SourceKind = "hologram", UpdatedAt = Monday.AddHours(2) }, 2));
        (await SourceAsync(harness, film)).Should().Be(WordSources.Drama);

        // Chosen later, then an older offline edit that clears it arrives.
        await PushAsync(harness, a, Edit(film, new { SourceKind = "class", UpdatedAt = Monday.AddHours(4) }, 4));
        var late = (await PushAsync(harness, a, Edit(film, new { SourceKind = (string?)null, UpdatedAt = Monday.AddHours(3) }, 3))).Results.Single();
        late.Status.Should().Be(SyncPushStatus.Refused);
        late.Current!.Row!.Value.GetProperty("SourceKind").GetString().Should().Be(WordSources.Class);
        (await PushAsync(harness, b, Edit(film, new { SourceKind = "app", UpdatedAt = Monday.AddHours(9) }, 9))).Results.Single()
            .Status.Should().Be(SyncPushStatus.Refused, "it is another learner's");
        (await SourceAsync(harness, film)).Should().Be(WordSources.Class);

        await PushAsync(harness, a, Edit(film, new { SourceKind = (string?)null, UpdatedAt = Monday.AddHours(5) }, 5));
        (await SourceAsync(harness, film)).Should().BeNull("the learner's own later choice clears it");
    }

    private static async Task<string> LearnerAsync(ApplicationOperationPostgresHarness harness)
    {
        var id = Guid.NewGuid().ToString();
        await using var db = harness.NewContext();
        db.UserProfiles.Add(new UserProfile { Id = id, Name = "L", NativeLanguage = "English", TargetLanguage = "Korean" });
        await db.SaveChangesAsync();
        return id;
    }

    private static async Task<string?> SourceAsync(ApplicationOperationPostgresHarness harness, string id)
    {
        await using var db = harness.NewContext();
        return await db.LearningResources.AsNoTracking().Where(row => row.Id == id).Select(row => row.SourceKind).SingleAsync();
    }

    private static SyncPushedChange Create(string id, object fields) => Change(SyncChangeKinds.ResourceCreate,
        new SyncResourceCreate(id, JsonSerializer.SerializeToElement(fields)), Monday);

    private static SyncPushedChange Edit(string id, object fields, int hour) => Change(SyncChangeKinds.RowUpsert,
        new SyncRowUpsert("LearningResource", id, JsonSerializer.SerializeToElement(fields)), Monday.AddHours(hour));

    private static SyncPushedChange Change<T>(string kind, T data, DateTime at) =>
        new($"change-{Guid.NewGuid():N}", kind, JsonSerializer.SerializeToElement(data, Web), at);

    private static async Task<SyncPushResponse> PushAsync(ApplicationOperationPostgresHarness harness, string owner,
        params SyncPushedChange[] changes)
    {
        await using var db = harness.NewContext();
        return await DeviceSyncEndpoints.PushAsync(db, owner, new SyncPushRequest(TestDeviceIds.A, changes),
            NullLogger.Instance, CancellationToken.None,
            new LearningResourceRepository(null!, NullLogger<LearningResourceRepository>.Instance, null!));
    }
}
