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

    [ApplicationOperationPostgresFact]
    public async Task A_harvested_transcript_keeps_the_old_types_source_only_when_nothing_was_chosen()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("source_harvest");
        var a = await LearnerAsync(harness);
        var (film, chosen, other) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await PushAsync(harness, a, Create(film, new { Title = "Film", MediaType = "Video" }),
            Create(chosen, new { Title = "Lesson", MediaType = "Video" }), Create(other, new { Title = "Other", MediaType = "Other" }));

        // Another device chose while this one harvested offline: what "Harvest transcript" sends, after it.
        await PushAsync(harness, a, Edit(chosen, new { SourceKind = "class", UpdatedAt = Monday.AddHours(1) }, 1));
        var harvests = new[] { film, chosen, other }.Select(id =>
            Edit(id, new { Transcript = "안녕", MediaType = "Transcript", UpdatedAt = Monday.AddHours(2) }, 2)).ToArray();
        (await PushAsync(harness, a, harvests)).Results.Should().OnlyContain(result => result.Status == SyncPushStatus.Applied);

        (await SourceAsync(harness, film)).Should().Be(WordSources.Drama);
        (await SourceAsync(harness, chosen)).Should().Be(WordSources.Class);
        (await SourceAsync(harness, other)).Should().BeNull();
        // A second harvest finds a transcript, which says nothing about before.
        await PushAsync(harness, a, Edit(other, new { Transcript = "또", MediaType = "Transcript", UpdatedAt = Monday.AddHours(3) }, 3));
        (await SourceAsync(harness, other)).Should().BeNull();
    }

    [ApplicationOperationPostgresFact]
    public async Task An_edit_from_a_stale_form_that_names_the_type_is_no_harvest()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("source_stale_edit");
        var a = await LearnerAsync(harness);
        var film = Guid.NewGuid().ToString();
        await PushAsync(harness, a, Create(film, new { Title = "Film", MediaType = "Video" }));

        // What an app's resource form sent before it left out an unchanged type: every field, the title among them.
        await PushAsync(harness, a, Edit(film, new { Title = "Film 2", Transcript = "안녕", MediaType = "Transcript", UpdatedAt = Monday.AddHours(1) }, 1));

        (await SourceAsync(harness, film)).Should().BeNull("nobody chose it");
    }

    [ApplicationOperationPostgresFact]
    public async Task A_form_that_only_changes_the_type_to_a_transcript_is_no_harvest()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("source_form_type");
        var a = await LearnerAsync(harness);
        var film = Guid.NewGuid().ToString();
        await PushAsync(harness, a, Create(film, new { Title = "Film", MediaType = "Video" }));

        var edit = new SyncRowUpsert("LearningResource", film,
            JsonSerializer.SerializeToElement(new { MediaType = "Transcript", UpdatedAt = Monday.AddHours(1) }), Form: true);
        (await PushAsync(harness, a, Change(SyncChangeKinds.RowUpsert, edit, Monday.AddHours(1)))).Results.Single()
            .Status.Should().Be(SyncPushStatus.Applied);

        (await SourceAsync(harness, film)).Should().BeNull("its new type says it: reading");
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
