using Microsoft.EntityFrameworkCore;
using Npgsql;
using SentenceStudio.Api.Admin;
using SentenceStudio.Api.Tests.AppOperations;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Tests.Admin;

/// <summary>
/// The sync health reads on PostgreSQL, the provider they run on: the owner counts translate.
/// Skips without a scratch server (<c>APP_OPERATION_PG_TEST_CONNECTION</c>).
/// </summary>
public sealed class AdminSyncHealthPostgresTests
{
    private static readonly DateTime Monday = new(2026, 11, 9, 8, 0, 0, DateTimeKind.Utc);

    [ApplicationOperationPostgresFact]
    public async Task Counts_read_correctly_on_PostgreSQL()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("synchealth");
        var learner = Guid.NewGuid().ToString();
        var other = Guid.NewGuid().ToString();

        await using (var seed = harness.NewContext())
        {
            seed.UserProfiles.Add(new UserProfile { Id = learner, Name = "One" });
            seed.UserProfiles.Add(new UserProfile { Id = other, Name = "Two" });
            var resource = new LearningResource { Id = Guid.NewGuid().ToString(), Title = "r", UserProfileId = learner, CreatedAt = Monday, UpdatedAt = Monday.AddHours(2) };
            var word = new VocabularyWord { Id = Guid.NewGuid().ToString(), UserProfileId = learner, TargetLanguageTerm = "t", NativeLanguageTerm = "n", CreatedAt = Monday, UpdatedAt = Monday.AddDays(1) };
            var otherWord = new VocabularyWord { Id = Guid.NewGuid().ToString(), UserProfileId = other, TargetLanguageTerm = "t2", NativeLanguageTerm = "n2", CreatedAt = Monday, UpdatedAt = Monday.AddDays(4) };
            seed.LearningResources.Add(resource);
            seed.VocabularyWords.AddRange(word, otherWord);
            await seed.SaveChangesAsync();
            seed.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping
            {
                Id = Guid.NewGuid().ToString(), ResourceId = resource.Id, VocabularyWordId = word.Id
            });
            var progress = new VocabularyProgress { Id = Guid.NewGuid().ToString(), VocabularyWordId = word.Id, UserId = learner, UpdatedAt = Monday };
            seed.VocabularyProgresses.Add(progress);
            await seed.SaveChangesAsync();
            seed.VocabularyLearningContexts.Add(new VocabularyLearningContext
            {
                Id = Guid.NewGuid().ToString(), VocabularyProgressId = progress.Id, UpdatedAt = Monday.AddDays(2)
            });
            await seed.SaveChangesAsync();
        }

        await using var db = harness.NewContext();
        var tables = await AdminSyncHealthReader.ReadTablesAsync(db, learner, CancellationToken.None);
        long Count(string t) => tables.Single(x => x.Table == t).RowCount!.Value;
        Count("LearningResource").Should().Be(1);
        Count("VocabularyWord").Should().Be(1);
        Count("ResourceVocabularyMapping").Should().Be(1);
        Count("VocabularyProgress").Should().Be(1);
        Count("VocabularyLearningContext").Should().Be(1);
        tables.Single(x => x.Table == "VocabularyWord").NewestChangeUtc.Should().Be(Monday.AddDays(1));
        tables.Single(x => x.Table == "VocabularyLearningContext").NewestChangeUtc.Should().Be(Monday.AddDays(2));
    }

    [ApplicationOperationPostgresFact]
    public async Task A_hidden_words_answers_are_still_counted_as_the_learners_history()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("synchealth_hidden");
        var learner = Guid.NewGuid().ToString();
        var word = Guid.NewGuid().ToString();
        await using (var seed = harness.NewContext())
        {
            seed.UserProfiles.Add(new UserProfile { Id = learner, Name = "One" });
            seed.VocabularyWords.Add(new VocabularyWord { Id = word, UserProfileId = learner, TargetLanguageTerm = "t", NativeLanguageTerm = "n", CreatedAt = Monday, UpdatedAt = Monday });
            await seed.SaveChangesAsync();
            var progress = new VocabularyProgress { Id = Guid.NewGuid().ToString(), VocabularyWordId = word, UserId = learner, UpdatedAt = Monday };
            seed.VocabularyProgresses.Add(progress);
            await seed.SaveChangesAsync();
            seed.VocabularyLearningContexts.AddRange(
                new VocabularyLearningContext { Id = Guid.NewGuid().ToString(), VocabularyProgressId = progress.Id, UpdatedAt = Monday },
                new VocabularyLearningContext { Id = Guid.NewGuid().ToString(), VocabularyProgressId = progress.Id, UpdatedAt = Monday.AddHours(1) });
            await seed.SaveChangesAsync();
        }
        await using (var hide = harness.NewContext())
        {
            await using var transaction = await hide.Database.BeginTransactionAsync();
            await SentenceStudio.Data.HiddenRows.HideWordAsync(hide, learner, word, Monday.AddDays(1), CancellationToken.None);
            await transaction.CommitAsync();
        }

        await using var db = harness.NewContext();
        var tables = await AdminSyncHealthReader.ReadTablesAsync(db, learner, CancellationToken.None);
        long Count(string t) => tables.Single(x => x.Table == t).RowCount!.Value;
        Count("VocabularyWord").Should().Be(0);
        Count("VocabularyProgress").Should().Be(0);
        Count("VocabularyLearningContext").Should().Be(2);
        tables.Single(x => x.Table == "VocabularyLearningContext").NewestChangeUtc.Should().Be(Monday.AddHours(1));
    }

    [ApplicationOperationPostgresFact]
    public async Task The_device_sync_records_are_read_for_the_learner_only()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("syncrecords");
        var learner = Guid.NewGuid().ToString();
        var other = Guid.NewGuid().ToString();
        var word = Guid.NewGuid().ToString();
        await using (var seed = harness.NewContext())
        {
            seed.UserProfiles.Add(new UserProfile { Id = learner, Name = "One" });
            seed.UserProfiles.Add(new UserProfile { Id = other, Name = "Two" });
            seed.VocabularyWords.Add(new VocabularyWord { Id = word, UserProfileId = learner, TargetLanguageTerm = "t", NativeLanguageTerm = "n", CreatedAt = Monday, UpdatedAt = Monday });
            seed.VocabularyWords.Add(new VocabularyWord { Id = Guid.NewGuid().ToString(), UserProfileId = other, TargetLanguageTerm = "t", NativeLanguageTerm = "n", CreatedAt = Monday, UpdatedAt = Monday });
            await seed.SaveChangesAsync();
        }
        await using (var connection = new NpgsqlConnection(harness.ConnectionString))
        {
            await connection.OpenAsync();
            await using var insert = new NpgsqlCommand("""
                INSERT INTO "SyncAppliedChange" ("ChangeId", "OwnerId", "DeviceId", "Kind", "AppliedAt") VALUES
                  ('c1', @learner, 'phone', 'vocabulary.attempt', @t0),
                  ('c2', @learner, 'phone', 'row.upsert', @t2),
                  ('c3', @learner, 'tablet', 'vocabulary.mark', @t1),
                  ('c4', @other, 'other-phone', 'vocabulary.attempt', @t3)
                """, connection);
            insert.Parameters.AddWithValue("learner", learner);
            insert.Parameters.AddWithValue("other", other);
            insert.Parameters.AddWithValue("t0", Monday);
            insert.Parameters.AddWithValue("t1", Monday.AddHours(1));
            insert.Parameters.AddWithValue("t2", Monday.AddHours(2));
            insert.Parameters.AddWithValue("t3", Monday.AddHours(3));
            await insert.ExecuteNonQueryAsync();
        }

        await using var db = harness.NewContext();
        var records = await AdminSyncRecordsReader.ReadLearnerAsync(db, learner, CancellationToken.None);

        records.Devices.Should().Equal(
            new AdminSyncDevice("phone", Monday, Monday.AddHours(2), 2),
            new AdminSyncDevice("tablet", Monday.AddHours(1), Monday.AddHours(1), 1));
        records.RecentPushes.Select(p => (p.Kind, p.DeviceId)).Should().Equal(
            ("row.upsert", "phone"), ("vocabulary.mark", "tablet"), ("vocabulary.attempt", "phone"));
        records.RecentPushes[0].AppliedAtUtc.Kind.Should().Be(DateTimeKind.Utc);
        // The change-log triggers recorded the seeded rows for their owners.
        records.RecentChanges.Should().Contain(c => c.Table == "VocabularyWord" && c.RowId == word && !c.Deleted);
        records.RecentChanges.Should().Contain(c => c.Table == "UserProfile" && c.RowId == learner);
        records.RecentChanges.Should().NotContain(c => c.RowId == other);
        records.RecentChanges.Select(c => c.Version).Should().BeInDescendingOrder();
        records.ChangeCounter.Should().Be(records.RecentChanges.Max(c => c.Version));

        var app = await AdminSyncRecordsReader.ReadAppAsync(db, CancellationToken.None);
        app.DevicesSeen.Should().Be(3);
        app.LearnersSyncing.Should().Be(2);
        app.LastPushUtc.Should().Be(Monday.AddHours(3));

        var nobody = await AdminSyncRecordsReader.ReadLearnerAsync(db, Guid.NewGuid().ToString(), CancellationToken.None);
        nobody.Devices.Should().BeEmpty();
        nobody.RecentChanges.Should().BeEmpty();
        nobody.ChangeCounter.Should().BeNull();
    }
}
