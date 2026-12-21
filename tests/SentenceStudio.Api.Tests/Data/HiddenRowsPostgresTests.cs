using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Api.Sync.V2;
using SentenceStudio.Api.Tests.AppOperations;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Data;
using SentenceStudio.Repositories;
using SentenceStudio.Services;
using SentenceStudio.Services.PlanGeneration;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Tests.Data;

/// <summary>
/// A word or minimal pair a learner deleted is hidden, not erased (docs/sync-contract.md), and
/// shows nowhere on the server: the web's lists and word page, plan building, Sam's progress
/// reads and the device pull. The web's own delete hides as a device's does. Two learners on
/// PostgreSQL with the migrations applied; skips without a scratch server
/// (<c>APP_OPERATION_PG_TEST_CONNECTION</c>).
/// </summary>
public sealed class HiddenRowsPostgresTests
{
    private static readonly DateTime Monday = new(2026, 11, 9, 8, 0, 0, DateTimeKind.Utc);
    private static readonly string[] All = [HiddenRows.Filter];

    [ApplicationOperationPostgresFact]
    public async Task A_word_the_web_deletes_is_hidden_everywhere_for_its_owner_only_and_keeps_its_history()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("hidden_webdelete");
        using var services = Services(harness);
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        var seed = await SeedAsync(harness, a, b);
        var position = (await PullAllAsync(harness, a, 0)).Position;
        var resources = new LearningResourceRepository(services, NullLogger<LearningResourceRepository>.Instance, null!);

        (await resources.DeleteVocabularyWordAsync(seed.Deleted, a)).Should().Be(VocabularyWordDeleteResult.Deleted);
        // Another learner cannot hide it, and cannot hide their own word through it.
        (await resources.DeleteVocabularyWordAsync(seed.WordB, a)).Should().Be(VocabularyWordDeleteResult.NotFound);

        await using (var db = harness.NewContext())
        {
            // Kept: the word, its progress, its answers, its sentence and its pair.
            (await db.VocabularyWords.IgnoreQueryFilters(All).AnyAsync(w => w.Id == seed.Deleted)).Should().BeTrue();
            (await db.VocabularyProgresses.IgnoreQueryFilters(All).CountAsync(p => p.VocabularyWordId == seed.Deleted)).Should().Be(1);
            (await db.VocabularyLearningContexts.CountAsync(c => c.VocabularyProgressId == seed.DeletedProgress)).Should().Be(1);
            (await db.ExampleSentences.IgnoreQueryFilters(All).CountAsync(s => s.VocabularyWordId == seed.Deleted)).Should().Be(1);
            (await db.MinimalPairs.IgnoreQueryFilters(All).AnyAsync(p => p.Id == seed.Pair)).Should().BeTrue();
            // Shown nowhere: every read of the owner's rows leaves them out.
            (await db.VocabularyWords.AnyAsync(w => w.Id == seed.Deleted)).Should().BeFalse();
            (await db.VocabularyProgresses.AnyAsync(p => p.VocabularyWordId == seed.Deleted)).Should().BeFalse();
            (await db.ExampleSentences.AnyAsync(s => s.VocabularyWordId == seed.Deleted)).Should().BeFalse();
            (await db.MinimalPairs.AnyAsync(p => p.Id == seed.Pair)).Should().BeFalse();
            (await db.ResourceVocabularyMappings.AnyAsync(m => m.VocabularyWordId == seed.Deleted)).Should().BeFalse();
            (await db.PhraseConstituents.AnyAsync(p => p.ConstituentWordId == seed.Deleted)).Should().BeFalse();
            // A progress row reached through its word's navigation is left out too.
            (await db.VocabularyProgresses.Include(p => p.VocabularyWord).Where(p => p.UserId == a)
                .Select(p => p.VocabularyWordId).ToListAsync()).Should().Equal(seed.Kept);
            // The other learner's rows are untouched, even one the owner's hidden row names.
            (await db.VocabularyWords.Where(w => w.UserProfileId == b).Select(w => w.Id).ToListAsync())
                .Should().BeEquivalentTo(seed.WordB, seed.NamedByOwnersHiddenRow);
            (await db.VocabularyProgresses.CountAsync(p => p.UserId == b)).Should().Be(1);
        }

        (await resources.GetAllVocabularyWordsWithResourcesAsync(a)).Select(w => w.Id)
            .Should().HaveCount(2).And.Contain(seed.Kept).And.NotContain(seed.Deleted);
        (await resources.GetVocabularyWordForLearnerAsync(seed.Deleted, a)).Should().BeNull();
        (await resources.GetAllVocabularyWordsWithResourcesAsync(b)).Select(w => w.Id)
            .Should().BeEquivalentTo(seed.WordB, seed.NamedByOwnersHiddenRow);

        // Plans and Sam read through the same model.
        (await new EfPlanBuildQueries(services).GetOwnedWordIdsAsync(a, null, [seed.Deleted, seed.Kept], default))
            .Should().Equal(seed.Kept);
        var progress = new VocabularyProgressRepository(services, NullLogger<VocabularyProgressRepository>.Instance);
        (await progress.GetProgressFactsAsync(a)).Should().ContainSingle("only the kept word's progress is read");
        (await progress.GetProgressFactsAsync(b)).Should().ContainSingle();
        (await progress.GetVocabularyCountsAsync(a)).AllOwned.Should().Be(2, "the kept word and the phrase");
        var pairs = new MinimalPairRepository(services.GetRequiredService<ApplicationDbContext>(),
            NullLogger<MinimalPairRepository>.Instance);
        (await pairs.GetUserPairsAsync(a)).Should().BeEmpty();

        // Devices hear of it as removed, with its pair and progress, and a full copy leaves them out.
        var next = await PullAllAsync(harness, a, position);
        next.Rows.Should().ContainEquivalentOf(new SyncPulledRow("VocabularyWord", seed.Deleted, null));
        next.Rows.Should().ContainEquivalentOf(new SyncPulledRow("MinimalPair", seed.Pair, null));
        next.Rows.Should().ContainEquivalentOf(new SyncPulledRow("VocabularyProgress", seed.DeletedProgress, null));
        next.Rows.Should().ContainEquivalentOf(new SyncPulledRow("ExampleSentence", seed.DeletedSentence, null));
        var full = await PullAllAsync(harness, a, 0);
        full.Rows.Should().NotContain(row => row.Id == seed.Deleted || row.Id == seed.Pair
            || row.Id == seed.DeletedProgress || row.Id == seed.DeletedSentence);
        (await PullAllAsync(harness, b, 0)).Rows.Should().Contain(row => row.Id == seed.NamedByOwnersHiddenRow && row.Row != null);
    }

    [ApplicationOperationPostgresFact]
    public async Task An_answer_made_offline_on_a_hidden_word_still_counts_as_its_history()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("hidden_lateanswer");
        using var services = Services(harness);
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        var seed = await SeedAsync(harness, a, b);
        var resources = new LearningResourceRepository(services, NullLogger<LearningResourceRepository>.Instance, null!);
        (await resources.DeleteVocabularyWordAsync(seed.Deleted, a)).Should().Be(VocabularyWordDeleteResult.Deleted);

        static SyncPushedChange Answer(string word) => new(Guid.NewGuid().ToString(), SyncChangeKinds.VocabularyAttempt,
            JsonSerializer.SerializeToElement(new SyncVocabularyAttempt(Guid.NewGuid().ToString(), word,
                "VocabularyQuiz", "Text", true, 1f, null, null, "t", "t", 1200, null, null, Monday),
                new JsonSerializerOptions(JsonSerializerDefaults.Web)), Monday);
        var response = await PushAsync(harness, a, Answer(seed.Deleted));
        var otherLearner = await PushAsync(harness, b, Answer(seed.Deleted));

        response.Results.Single().Status.Should().Be(SyncPushStatus.Applied);
        otherLearner.Results.Single().Status.Should().Be(SyncPushStatus.Refused);
        await using var db = harness.NewContext();
        (await db.VocabularyProgresses.IgnoreQueryFilters(All).AsNoTracking()
            .SingleAsync(p => p.VocabularyWordId == seed.Deleted)).TotalAttempts.Should().Be(2);
        (await db.VocabularyProgresses.AnyAsync(p => p.VocabularyWordId == seed.Deleted)).Should().BeFalse();
    }

    [ApplicationOperationPostgresFact]
    public async Task A_pair_the_web_deletes_is_hidden_and_making_it_again_brings_back_its_answers()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("hidden_webpair");
        using var services = Services(harness);
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        var seed = await SeedAsync(harness, a, b);
        var (first, second) = (await SeedWordAsync(harness, a, "발", "foot"), await SeedWordAsync(harness, a, "팔", "arm"));
        var position = (await PullAllAsync(harness, a, 0)).Position;
        var pairs = new MinimalPairRepository(services.GetRequiredService<ApplicationDbContext>(),
            NullLogger<MinimalPairRepository>.Instance);
        var pair = (await pairs.CreatePairAsync(a, first, second, "ㅂ/ㅍ"))!;
        var session = Guid.NewGuid().ToString();
        await using (var db = harness.NewContext())
        {
            db.MinimalPairSessions.Add(new MinimalPairSession { Id = session, UserId = a, Mode = "Listen", StartedAt = Monday, CreatedAt = Monday, UpdatedAt = Monday });
            db.MinimalPairAttempts.Add(new MinimalPairAttempt
            {
                Id = Guid.NewGuid().ToString(), UserId = a, SessionId = session, PairId = pair.Id, PromptWordId = first,
                SelectedWordId = first, IsCorrect = true, SequenceNumber = 1, CreatedAt = Monday,
            });
            await db.SaveChangesAsync();
        }

        (await pairs.DeletePairAsync(b, pair.Id)).Should().BeFalse("another learner's pair is not theirs to delete");
        (await pairs.DeletePairAsync(a, pair.Id)).Should().BeTrue();
        (await pairs.GetUserPairsAsync(a)).Should().NotContain(p => p.Id == pair.Id);
        (await PullAllAsync(harness, a, position)).Rows.Should().ContainEquivalentOf(new SyncPulledRow("MinimalPair", pair.Id, null));
        await using (var db = harness.NewContext())
            (await db.MinimalPairAttempts.CountAsync(row => row.PairId == pair.Id)).Should().Be(1, "its answers stay");

        var again = await pairs.CreatePairAsync(a, second, first, "again");
        again.Should().NotBeNull();
        again!.Id.Should().Be(pair.Id);
        (await pairs.GetUserPairsAsync(a)).Single(p => p.Id == pair.Id).ContrastLabel.Should().Be("again");
        await using (var db = harness.NewContext())
            (await db.MinimalPairAttempts.CountAsync(row => row.PairId == pair.Id)).Should().Be(1);
    }

    private sealed record Seeded(string Deleted, string DeletedProgress, string DeletedSentence, string Kept,
        string Pair, string WordB, string NamedByOwnersHiddenRow);

    /// <summary>
    /// Learner A: the word to delete (linked, a phrase part, practised once, a sentence, a pair) and
    /// one kept. Learner B: a practised word, and a word that a hidden row recorded to A names
    /// (a hidden row hides only its own owner's row).
    /// </summary>
    private static async Task<Seeded> SeedAsync(ApplicationOperationPostgresHarness harness, string a, string b)
    {
        await using (var db = harness.NewContext())
        {
            db.UserProfiles.Add(new UserProfile { Id = a, Name = "A", TargetLanguage = "Korean", NativeLanguage = "English", CreatedAt = Monday });
            db.UserProfiles.Add(new UserProfile { Id = b, Name = "B", TargetLanguage = "Korean", NativeLanguage = "English", CreatedAt = Monday });
            await db.SaveChangesAsync();
        }
        var (deleted, kept, phrase) = (await SeedWordAsync(harness, a, "사과", "apple"), await SeedWordAsync(harness, a, "사고", "accident"),
            await SeedWordAsync(harness, a, "사과를", "apple (object)"));
        var (wordB, named) = (await SeedWordAsync(harness, b, "배", "pear"), await SeedWordAsync(harness, b, "감", "persimmon"));
        var resource = Guid.NewGuid().ToString();
        var pair = SyncIds.MinimalPair(a, deleted, kept);
        var (deletedProgress, sentence) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await using (var db = harness.NewContext())
        {
            db.LearningResources.Add(new LearningResource { Id = resource, UserProfileId = a, Title = "A", CreatedAt = Monday, UpdatedAt = Monday });
            db.ResourceVocabularyMappings.AddRange(
                new ResourceVocabularyMapping { Id = Guid.NewGuid().ToString(), ResourceId = resource, VocabularyWordId = deleted },
                new ResourceVocabularyMapping { Id = Guid.NewGuid().ToString(), ResourceId = resource, VocabularyWordId = kept });
            db.PhraseConstituents.Add(new PhraseConstituent { Id = Guid.NewGuid().ToString(), PhraseWordId = phrase, ConstituentWordId = deleted, CreatedAt = Monday });
            db.MinimalPairs.Add(new MinimalPair { Id = pair, UserId = a, VocabularyWordAId = deleted, VocabularyWordBId = kept, CreatedAt = Monday, UpdatedAt = Monday });
            db.ExampleSentences.Add(new ExampleSentence
            {
                Id = sentence, UserProfileId = a, VocabularyWordId = deleted, TargetSentence = "사과를 먹어요", NativeSentence = "I eat an apple",
                CreatedAt = Monday, UpdatedAt = Monday,
            });
            db.VocabularyProgresses.AddRange(Progress(deletedProgress, a, deleted), Progress(Guid.NewGuid().ToString(), a, kept),
                Progress(Guid.NewGuid().ToString(), b, wordB));
            db.VocabularyLearningContexts.Add(new VocabularyLearningContext
            {
                Id = Guid.NewGuid().ToString(), VocabularyProgressId = deletedProgress, Activity = "VocabularyQuiz",
                InputMode = "Text", WasCorrect = true, LearnedAt = Monday, CreatedAt = Monday, UpdatedAt = Monday,
            });
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "SyncHiddenRow" ("TableName", "RowId", "OwnerId", "HiddenAt")
                VALUES ('VocabularyWord', {named}, {a}, {Monday})
                """);
        }
        // The phrase word itself stays: only its part goes.
        return new Seeded(deleted, deletedProgress, sentence, kept, pair, wordB, named);

        static VocabularyProgress Progress(string id, string owner, string word) => new()
        {
            Id = id, UserId = owner, VocabularyWordId = word, TotalAttempts = 1, CorrectAttempts = 1,
            FirstSeenAt = Monday, LastPracticedAt = Monday, CreatedAt = Monday, UpdatedAt = Monday,
        };
    }

    private static async Task<string> SeedWordAsync(ApplicationOperationPostgresHarness harness, string owner,
        string target, string native)
    {
        await using var db = harness.NewContext();
        var word = new VocabularyWord
        {
            Id = Guid.NewGuid().ToString(), UserProfileId = owner, TargetLanguageTerm = target,
            NativeLanguageTerm = native, Language = "Korean", CreatedAt = Monday, UpdatedAt = Monday,
        };
        db.VocabularyWords.Add(word);
        await db.SaveChangesAsync();
        return word.Id;
    }

    private static ServiceProvider Services(ApplicationOperationPostgresHarness harness)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<SentenceStudio.Services.Plans.IPlanDateContext>(
            new SentenceStudio.Services.Plans.PlanDateContext(TimeZoneInfo.Utc));
        services.AddDbContext<ApplicationDbContext>(options => options.UseNpgsql(harness.ConnectionString)
            .ConfigureWarnings(ApplicationOperationPostgresHarness.IgnoreKnownLegacyTimestampDrift));
        return services.BuildServiceProvider();
    }

    private static async Task<SyncPushResponse> PushAsync(ApplicationOperationPostgresHarness harness, string owner,
        params SyncPushedChange[] changes)
    {
        await using var db = harness.NewContext();
        return await DeviceSyncEndpoints.PushAsync(db, owner, new SyncPushRequest(SentenceStudio.Api.Tests.Sync.TestDeviceIds.A, changes),
            NullLogger.Instance, CancellationToken.None);
    }

    private static async Task<SyncPullResponse> PullAllAsync(ApplicationOperationPostgresHarness harness, string owner, long position)
    {
        var rows = new List<SyncPulledRow>();
        string? cursor = null;
        while (true)
        {
            await using var db = harness.NewContext();
            var page = await DeviceSyncEndpoints.PullAsync(db, owner, new SyncPullRequest(position, cursor, 500),
                CancellationToken.None);
            rows.AddRange(page.Rows);
            position = page.Position;
            cursor = page.Cursor;
            if (!page.More)
                return page with { Rows = rows };
        }
    }
}
