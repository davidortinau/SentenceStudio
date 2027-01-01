using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Api.Sync.V2;
using SentenceStudio.Api.Tests.AppOperations;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Models.Numbers;

namespace SentenceStudio.Api.Tests.Sync;

/// <summary>
/// The device sync change kinds that touch words, resources, phrase parts, history and the
/// profile (docs/sync-contract.md, "Change kinds"), on PostgreSQL with the sync migrations
/// applied. Skips without a scratch server (<c>APP_OPERATION_PG_TEST_CONNECTION</c>).
/// </summary>
public sealed class DeviceSyncKindsPostgresTests
{
    private static readonly DateTime Monday = new(2026, 11, 9, 8, 0, 0, DateTimeKind.Utc);
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [ApplicationOperationPostgresFact]
    public async Task A_new_word_and_its_link_arrive_together_and_never_on_another_learners_resource()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_wordcreate");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedProfilesAsync(harness, a, b);
        var (resourceA, resourceB, smartA) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await using (var db = harness.NewContext())
        {
            db.LearningResources.AddRange(
                new LearningResource { Id = resourceA, UserProfileId = a, Title = "A", CreatedAt = Monday, UpdatedAt = Monday },
                new LearningResource { Id = resourceB, UserProfileId = b, Title = "B", CreatedAt = Monday, UpdatedAt = Monday },
                new LearningResource { Id = smartA, UserProfileId = a, Title = "Daily", IsSmartResource = true, SmartResourceType = "DailyReview", CreatedAt = Monday, UpdatedAt = Monday });
            await db.SaveChangesAsync();
        }
        var (word, other, smart) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), Guid.NewGuid().ToString());

        var response = await PushAsync(harness, a,
            Change("1", SyncChangeKinds.VocabularyCreate, new SyncVocabularyCreate(word, Fields(new { TargetLanguageTerm = "사과", NativeLanguageTerm = "apple", LexicalUnitType = 1 }), [resourceA])),
            Change("2", SyncChangeKinds.VocabularyCreate, new SyncVocabularyCreate(other, Fields(new { TargetLanguageTerm = "배" }), [resourceB])),
            Change("3", SyncChangeKinds.VocabularyCreate, new SyncVocabularyCreate(smart, Fields(new { TargetLanguageTerm = "감" }), [smartA])),
            Change("4", SyncChangeKinds.VocabularyCreate, new SyncVocabularyCreate(Guid.NewGuid().ToString(), Fields(new { UserProfileId = b }))));

        response.Results.Select(result => result.Status).Should().Equal(
            SyncPushStatus.Applied, SyncPushStatus.Refused, SyncPushStatus.Refused, SyncPushStatus.Refused);
        // The refused word never reached the server: the device is told to drop it and its link.
        response.Results[1].Rows.Should().BeEquivalentTo(new[]
        {
            new SyncPulledRow("VocabularyWord", other, null),
            new SyncPulledRow("ResourceVocabularyMapping", SyncIds.ResourceLink(resourceB, other), null),
        });

        await using var check = harness.NewContext();
        var stored = await check.VocabularyWords.AsNoTracking().SingleAsync(w => w.Id == word);
        stored.UserProfileId.Should().Be(a);
        stored.TargetLanguageTerm.Should().Be("사과");
        stored.CreatedAt.ToUniversalTime().Should().Be(Monday);
        (await check.ResourceVocabularyMappings.SingleAsync(m => m.VocabularyWordId == word))
            .Should().Match<ResourceVocabularyMapping>(m => m.ResourceId == resourceA && m.Id == SyncIds.ResourceLink(resourceA, word));
        (await check.VocabularyWords.AnyAsync(w => w.Id == other || w.Id == smart)).Should().BeFalse();
        (await check.ResourceVocabularyMappings.AnyAsync(m => m.ResourceId == resourceB || m.ResourceId == smartA)).Should().BeFalse();
    }

    [ApplicationOperationPostgresFact]
    public async Task Two_devices_edits_of_different_fields_both_stand_and_the_later_edit_of_one_field_wins()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_wordmerge");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedProfilesAsync(harness, a, b);
        var word = await SeedWordAsync(harness, a, "사과", "apple");
        var wordB = await SeedWordAsync(harness, b, "배", "pear");

        // Device 1 changed the meaning at 10:00, device 2 the tags at 9:00 and the meaning at 9:30; 2 sends last.
        var first = await PushAsync(harness, a, Change("1", SyncChangeKinds.VocabularyUpdate,
            new SyncFieldsUpdate(word, Fields(new { NativeLanguageTerm = "an apple" }), Fields(new { NativeLanguageTerm = "apple" })),
            Monday.AddHours(2)));
        var second = await PushAsync(harness, a,
            Change("2", SyncChangeKinds.VocabularyUpdate,
                new SyncFieldsUpdate(word, Fields(new { Tags = "fruit" }), Fields(new { Tags = (string?)null })), Monday.AddHours(1)),
            Change("3", SyncChangeKinds.VocabularyUpdate,
                new SyncFieldsUpdate(word, Fields(new { NativeLanguageTerm = "apples" }), Fields(new { NativeLanguageTerm = "apple" })),
                Monday.AddHours(1.5)),
            Change("4", SyncChangeKinds.VocabularyUpdate, new SyncFieldsUpdate(wordB, Fields(new { Tags = "taken" }))),
            Change("5", SyncChangeKinds.VocabularyUpdate, new SyncFieldsUpdate(word, Fields(new { UserProfileId = b }))));

        first.Results.Single().Status.Should().Be(SyncPushStatus.Applied);
        second.Results.Select(result => result.Status).Should().Equal(
            SyncPushStatus.Applied, SyncPushStatus.Refused, SyncPushStatus.Refused, SyncPushStatus.Refused);
        // The older edit of the meaning lost: the device gets the server's word back.
        second.Results[1].Rows!.Single().Row!.Value.GetProperty("NativeLanguageTerm").GetString().Should().Be("an apple");

        await using var check = harness.NewContext();
        var stored = await check.VocabularyWords.AsNoTracking().SingleAsync(w => w.Id == word);
        stored.NativeLanguageTerm.Should().Be("an apple");
        stored.Tags.Should().Be("fruit");
        stored.UserProfileId.Should().Be(a);
        stored.UpdatedAt.ToUniversalTime().Should().Be(Monday.AddHours(2));
        (await check.VocabularyWords.AsNoTracking().SingleAsync(w => w.Id == wordB)).Tags.Should().BeNull();
    }

    [ApplicationOperationPostgresFact]
    public async Task A_deleted_word_is_hidden_with_its_pairs_and_keeps_its_answers()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_worddelete");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedProfilesAsync(harness, a, b);
        var (word, partner, phrase) = (await SeedWordAsync(harness, a, "사과", "apple"),
            await SeedWordAsync(harness, a, "사고", "accident"), await SeedWordAsync(harness, a, "사과를", "apple (object)"));
        var wordB = await SeedWordAsync(harness, b, "배", "pear");
        var resource = Guid.NewGuid().ToString();
        var pair = SyncIds.MinimalPair(a, word, partner);
        await using (var db = harness.NewContext())
        {
            db.LearningResources.Add(new LearningResource { Id = resource, UserProfileId = a, Title = "A", CreatedAt = Monday, UpdatedAt = Monday });
            db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping { Id = Guid.NewGuid().ToString(), ResourceId = resource, VocabularyWordId = word });
            db.PhraseConstituents.Add(new PhraseConstituent { Id = Guid.NewGuid().ToString(), PhraseWordId = phrase, ConstituentWordId = word, CreatedAt = Monday });
            db.MinimalPairs.Add(new MinimalPair { Id = pair, UserId = a, VocabularyWordAId = word, VocabularyWordBId = partner, CreatedAt = Monday, UpdatedAt = Monday });
            await db.SaveChangesAsync();
        }
        (await PushAsync(harness, a, Attempt("0", word))).Results.Single().Status.Should().Be(SyncPushStatus.Applied);
        var position = (await PullAllAsync(harness, a, 0)).Position;

        var response = await PushAsync(harness, a,
            Change("1", SyncChangeKinds.VocabularyDelete, new SyncVocabularyDelete(word), Monday.AddHours(1)),
            Change("2", SyncChangeKinds.VocabularyDelete, new SyncVocabularyDelete(wordB), Monday.AddHours(1)),
            // A later edit of a deleted word does not bring it back.
            Change("3", SyncChangeKinds.VocabularyUpdate, new SyncFieldsUpdate(word, Fields(new { Tags = "x" })), Monday.AddHours(2)),
            Change("4", SyncChangeKinds.ResourceLink, new SyncResourceLinks(resource, [word]), Monday.AddHours(2)));

        response.Results.Select(result => result.Status).Should().Equal(
            SyncPushStatus.Applied, SyncPushStatus.Refused, SyncPushStatus.Refused, SyncPushStatus.Refused);

        await using (var check = harness.NewContext())
        {
            var all = new[] { HiddenRows.Filter };
            (await check.VocabularyWords.IgnoreQueryFilters(all).AnyAsync(w => w.Id == word)).Should().BeTrue("the word is hidden, not erased");
            (await check.VocabularyWords.AnyAsync(w => w.Id == word)).Should().BeFalse("a hidden word shows nowhere");
            (await check.VocabularyWords.AnyAsync(w => w.Id == wordB)).Should().BeTrue();
            (await check.VocabularyProgresses.IgnoreQueryFilters(all).CountAsync(p => p.VocabularyWordId == word)).Should().Be(1);
            (await check.VocabularyProgresses.AnyAsync(p => p.VocabularyWordId == word)).Should().BeFalse();
            var progressId = await check.VocabularyProgresses.IgnoreQueryFilters(all).Where(p => p.VocabularyWordId == word).Select(p => p.Id).SingleAsync();
            (await check.VocabularyLearningContexts.CountAsync(c => c.VocabularyProgressId == progressId)).Should().Be(1);
            (await check.ResourceVocabularyMappings.AnyAsync(m => m.VocabularyWordId == word)).Should().BeFalse();
            (await check.PhraseConstituents.AnyAsync(p => p.ConstituentWordId == word)).Should().BeFalse();
            (await check.MinimalPairs.IgnoreQueryFilters(all).AnyAsync(p => p.Id == pair)).Should().BeTrue();
            (await check.MinimalPairs.AnyAsync(p => p.Id == pair)).Should().BeFalse();
        }

        // Devices hear of the word, its pair and its progress as removed, and a full copy leaves
        // them out: they stay on the server only.
        var next = await PullAllAsync(harness, a, position);
        next.Rows.Should().ContainEquivalentOf(new SyncPulledRow("VocabularyWord", word, null));
        next.Rows.Should().ContainEquivalentOf(new SyncPulledRow("MinimalPair", pair, null));
        next.Rows.Should().Contain(row => row.Table == "VocabularyProgress" && row.Row == null);
        var full = await PullAllAsync(harness, a, 0);
        full.Rows.Should().NotContain(row => row.Id == word || row.Id == pair);
        full.Rows.Should().NotContain(row => row.Table == "VocabularyProgress"
            && row.Row!.Value.GetProperty("VocabularyWordId").GetString() == word);
    }

    [ApplicationOperationPostgresFact]
    public async Task A_merge_runs_the_webs_merge_and_a_mark_sets_progress_as_the_web_does()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_wordmerge2");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedProfilesAsync(harness, a, b);
        var (keeper, copy) = (await SeedWordAsync(harness, a, "사과", "apple"), await SeedWordAsync(harness, a, "사과", "apple"));
        var wordB = await SeedWordAsync(harness, b, "배", "pear");
        (await PushAsync(harness, a, Attempt("0", copy))).Results.Single().Status.Should().Be(SyncPushStatus.Applied);

        var response = await PushAsync(harness, a,
            Change("1", SyncChangeKinds.VocabularyMerge, new SyncVocabularyMerge(keeper, [copy])),
            Change("2", SyncChangeKinds.VocabularyMerge, new SyncVocabularyMerge(keeper, [wordB])),
            Change("3", SyncChangeKinds.VocabularyMark, new SyncVocabularyMark([keeper], SyncVocabularyMarks.Known)),
            Change("4", SyncChangeKinds.VocabularyMark, new SyncVocabularyMark([wordB], SyncVocabularyMarks.Known)),
            Change("5", SyncChangeKinds.VocabularyMark, new SyncVocabularyMark([keeper], "forget")));

        response.Results.Select(result => result.Status).Should().Equal(
            SyncPushStatus.Applied, SyncPushStatus.Refused, SyncPushStatus.Applied, SyncPushStatus.Refused,
            SyncPushStatus.Refused);
        response.Results[1].Rows.Should().Contain(row => row.Id == keeper && row.Row != null);
        response.Results[1].Rows.Should().ContainEquivalentOf(new SyncPulledRow("VocabularyWord", wordB, null));

        await using var check = harness.NewContext();
        (await check.VocabularyWords.AnyAsync(w => w.Id == copy)).Should().BeFalse();
        var progress = await check.VocabularyProgresses.AsNoTracking().SingleAsync(p => p.VocabularyWordId == keeper);
        progress.UserId.Should().Be(a);
        progress.TotalAttempts.Should().Be(1, "the copy's answer moved to the keeper");
        VocabularyKnownRule.IsKnown(progress, LearningMode.LearnerLed).Should().BeTrue();
        (await check.VocabularyProgresses.AnyAsync(p => p.VocabularyWordId == wordB)).Should().BeFalse();
    }

    [ApplicationOperationPostgresFact]
    public async Task Copies_kept_apart_on_a_device_are_recorded_for_their_owner_only()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_keepapart");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedProfilesAsync(harness, a, b);
        var (pear, ship) = (await SeedWordAsync(harness, a, "배", "pear"), await SeedWordAsync(harness, a, "배", "ship"));
        var (hiddenCopy, wordB) = (await SeedWordAsync(harness, a, "배", "belly"), await SeedWordAsync(harness, b, "배", "pear"));
        (await PushAsync(harness, a, Change("0", SyncChangeKinds.VocabularyDelete, new SyncVocabularyDelete(hiddenCopy))))
            .Results.Single().Status.Should().Be(SyncPushStatus.Applied);
        var position = (await PullAllAsync(harness, a, 0)).Position;
        var keepApart = new SyncVocabularyKeepApart(
            [new SyncDuplicateCopy(pear, "pear (fruit)"), new SyncDuplicateCopy(ship)], "Learner", "two words", "배");

        var others = await PushAsync(harness, b, Change("1", SyncChangeKinds.VocabularyKeepApart, keepApart));
        var response = await PushAsync(harness, a,
            Change("2", SyncChangeKinds.VocabularyKeepApart, keepApart),
            Change("3", SyncChangeKinds.VocabularyKeepApart, keepApart with
            {
                Copies = [new SyncDuplicateCopy(pear), new SyncDuplicateCopy(wordB)],
            }),
            Change("4", SyncChangeKinds.VocabularyKeepApart, keepApart with
            {
                Copies = [new SyncDuplicateCopy(pear), new SyncDuplicateCopy(hiddenCopy)],
            }),
            Change("5", SyncChangeKinds.VocabularyKeepApart, keepApart with { DecidedBy = "Robot" }),
            Change("5b", SyncChangeKinds.VocabularyKeepApart, keepApart with { TermKey = "사과" }));

        others.Results.Single().Status.Should().Be(SyncPushStatus.Refused, "the copies are another learner's");
        others.Results.Single().Rows.Should().ContainEquivalentOf(new SyncPulledRow("VocabularyWord", pear, null));
        response.Results.Select(result => result.Status).Should().Equal(SyncPushStatus.Applied,
            SyncPushStatus.Refused, SyncPushStatus.Refused, SyncPushStatus.Refused, SyncPushStatus.Refused);
        // A refused Keep Apart gives the device back its copies and, as removed, the decision it made.
        response.Results[1].Rows.Should().ContainEquivalentOf(new SyncPulledRow("VocabularyDuplicateDecision",
            SyncIds.VocabularyDuplicateDecision(a, VocabularyDuplicateDecisionKind.KeptApart, "배", [pear, wordB]), null));
        response.Results[1].Rows.Should().Contain(row => row.Id == pear && row.Row != null);
        var id = SyncIds.VocabularyDuplicateDecision(a, VocabularyDuplicateDecisionKind.KeptApart, "배", [pear, ship]);
        await using (var check = harness.NewContext())
        {
            var decision = await check.VocabularyDuplicateDecisions.AsNoTracking().SingleAsync();
            (decision.Id, decision.UserProfileId, decision.DecidedBy, decision.Reason)
                .Should().Be((id, a, VocabularyDuplicateDecider.Learner, "two words"));
            (await check.VocabularyWords.SingleAsync(word => word.Id == pear)).NativeLanguageTerm
                .Should().Be("pear (fruit)");
        }
        (await PullAllAsync(harness, a, position)).Rows.Should()
            .Contain(row => row.Table == "VocabularyDuplicateDecision" && row.Id == id && row.Row != null);
        (await PullAllAsync(harness, b, 0)).Rows.Should().NotContain(row => row.Table == "VocabularyDuplicateDecision");

        (await PushAsync(harness, b, Change("6", SyncChangeKinds.VocabularyUndoDecision, new SyncVocabularyUndoDecision(id))))
            .Results.Single().Status.Should().Be(SyncPushStatus.Refused, "the decision is another learner's");
        var undo = await PushAsync(harness, a,
            Change("7", SyncChangeKinds.VocabularyUndoDecision, new SyncVocabularyUndoDecision(id)),
            Change("8", SyncChangeKinds.VocabularyUndoDecision, new SyncVocabularyUndoDecision(id, [pear])));
        undo.Results.Select(result => result.Status).Should().Equal(SyncPushStatus.Applied, SyncPushStatus.Refused);
        undo.Results[1].Rows.Should().Contain(row => row.Table == "VocabularyDuplicateDecision" && row.Id == id
            && row.Row != null);
        undo.Results[1].Rows.Should().Contain(row => row.Table == "VocabularyWord" && row.Id == pear);
        await using var after = harness.NewContext();
        (await after.VocabularyDuplicateDecisions.SingleAsync()).UndoneAt.Should().NotBeNull();
        (await after.VocabularyWords.SingleAsync(word => word.Id == pear)).NativeLanguageTerm.Should().Be("pear");
    }

    [ApplicationOperationPostgresFact]
    public async Task An_AI_merge_from_a_device_is_recorded_and_its_undo_brings_the_copy_back_under_the_devices_id()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_aimerge");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedProfilesAsync(harness, a, b);
        var (keeper, copy) = (await SeedWordAsync(harness, a, "배", "pear"), await SeedWordAsync(harness, a, "배", "a pear"));
        var decision = new SyncDuplicateRecord("배", "Ai", "both the fruit", "pear (fruit)");

        var response = await PushAsync(harness, a,
            Change("1", SyncChangeKinds.VocabularyMerge, new SyncVocabularyMerge(keeper, [copy],
                decision with { TermKey = "사과" })),
            Change("2", SyncChangeKinds.VocabularyMerge, new SyncVocabularyMerge(keeper, [copy],
                decision with { DecidedBy = "Robot" })),
            Change("3", SyncChangeKinds.VocabularyMerge, new SyncVocabularyMerge(keeper, [copy], decision)));

        response.Results.Select(result => result.Status).Should().Equal(SyncPushStatus.Refused,
            SyncPushStatus.Refused, SyncPushStatus.Applied);
        var id = SyncIds.VocabularyDuplicateDecision(a, VocabularyDuplicateDecisionKind.Merged, "배", [keeper, copy]);
        await using (var check = harness.NewContext())
        {
            var recorded = await check.VocabularyDuplicateDecisions.AsNoTracking().SingleAsync();
            (recorded.Id, recorded.KeeperId, recorded.DecidedBy).Should().Be((id, keeper, VocabularyDuplicateDecider.Ai));
            VocabularyDuplicateUndoRecord.FromJson(recorded.Before)!.Words.Should().HaveCount(2);
            (await check.VocabularyWords.SingleAsync(word => word.Id == keeper)).NativeLanguageTerm
                .Should().Be("pear (fruit)");
            (await check.VocabularyWords.AnyAsync(word => word.Id == copy)).Should().BeFalse();
        }

        (await PushAsync(harness, a, Change("4", SyncChangeKinds.VocabularyUndoDecision, new SyncVocabularyUndoDecision(id))))
            .Results.Single().Status.Should().Be(SyncPushStatus.Applied);
        await using var after = harness.NewContext();
        var restored = await after.VocabularyWords.AsNoTracking()
            .SingleAsync(word => word.Id == SyncIds.RestoredDuplicateCopy(id, copy));
        (restored.UserProfileId, restored.NativeLanguageTerm).Should().Be((a, "a pear"));
        (await after.VocabularyWords.SingleAsync(word => word.Id == keeper)).NativeLanguageTerm.Should().Be("pear");
    }

    [ApplicationOperationPostgresFact]
    public async Task A_resource_arrives_with_its_words_smart_resources_stay_the_servers_and_a_delete_keeps_the_words()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_resource");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedProfilesAsync(harness, a, b);
        var existing = await SeedWordAsync(harness, a, "물", "water");
        var smart = Guid.NewGuid().ToString();
        await using (var db = harness.NewContext())
        {
            db.LearningResources.Add(new LearningResource { Id = smart, UserProfileId = a, Title = "Daily", IsSmartResource = true, SmartResourceType = "DailyReview", CreatedAt = Monday, UpdatedAt = Monday });
            await db.SaveChangesAsync();
        }
        var (resource, newWord) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());

        var created = await PushAsync(harness, a,
            Change("1", SyncChangeKinds.ResourceCreate, new SyncResourceCreate(resource, Fields(new { Title = "Fruit", Language = "Korean" }),
                [new SyncVocabularyCreate(newWord, Fields(new { TargetLanguageTerm = "사과", NativeLanguageTerm = "apple" }))], [existing])),
            Change("2", SyncChangeKinds.ResourceCreate, new SyncResourceCreate(Guid.NewGuid().ToString(), Fields(new { Title = "Mine", IsSmartResource = true }))),
            Change("3", SyncChangeKinds.ResourceLink, new SyncResourceLinks(smart, [existing])),
            Change("4", SyncChangeKinds.RowUpsert, new SyncRowUpsert("LearningResource", smart, Fields(new { Title = "Renamed" }))),
            Change("5", SyncChangeKinds.ResourceDelete, new SyncResourceDelete(smart)));

        created.Results.Select(result => result.Status).Should().Equal(
            SyncPushStatus.Applied, SyncPushStatus.Refused, SyncPushStatus.Refused, SyncPushStatus.Refused,
            SyncPushStatus.Refused);

        await using (var check = harness.NewContext())
        {
            (await check.LearningResources.AsNoTracking().SingleAsync(r => r.Id == resource))
                .Should().Match<LearningResource>(r => r.UserProfileId == a && r.Title == "Fruit" && !r.IsSmartResource);
            (await check.ResourceVocabularyMappings.Where(m => m.ResourceId == resource).Select(m => m.VocabularyWordId).ToListAsync())
                .Should().BeEquivalentTo(newWord, existing);
            (await check.LearningResources.AsNoTracking().SingleAsync(r => r.Id == smart)).Title.Should().Be("Daily");
            (await check.ResourceVocabularyMappings.AnyAsync(m => m.ResourceId == smart)).Should().BeFalse();
        }

        // Unlink, then delete: the words and the resource's history stay, the resource and links go.
        var removed = await PushAsync(harness, a,
            Change("6", SyncChangeKinds.ResourceUnlink, new SyncResourceLinks(resource, [existing]), Monday.AddHours(1)),
            Change("7", SyncChangeKinds.ResourceDelete, new SyncResourceDelete(resource), DateTime.UtcNow.AddMinutes(1)));
        removed.Results.Select(result => result.Status).Should().Equal(SyncPushStatus.Applied, SyncPushStatus.Applied);
        await using (var check = harness.NewContext())
        {
            (await check.LearningResources.AnyAsync(r => r.Id == resource)).Should().BeFalse();
            (await check.ResourceVocabularyMappings.AnyAsync(m => m.ResourceId == resource)).Should().BeFalse();
            (await check.VocabularyWords.CountAsync(w => w.Id == newWord || w.Id == existing)).Should().Be(2);
        }
    }

    [ApplicationOperationPostgresFact]
    public async Task A_phrases_parts_are_replaced_with_the_learners_own_words_only()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_phrase");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedProfilesAsync(harness, a, b);
        var (phrase, i, topic, wordB) = (await SeedWordAsync(harness, a, "나는", "I (topic)"), await SeedWordAsync(harness, a, "나", "I"),
            await SeedWordAsync(harness, a, "는", "topic"), await SeedWordAsync(harness, b, "너", "you"));
        await using (var db = harness.NewContext())
        {
            db.PhraseConstituents.Add(new PhraseConstituent { Id = Guid.NewGuid().ToString(), PhraseWordId = phrase, ConstituentWordId = topic, CreatedAt = Monday });
            await db.SaveChangesAsync();
        }

        var response = await PushAsync(harness, a,
            Change("1", SyncChangeKinds.PhraseSetParts, new SyncPhraseParts(phrase, [i])),
            Change("2", SyncChangeKinds.PhraseSetParts, new SyncPhraseParts(phrase, [i, wordB])));

        response.Results.Select(result => result.Status).Should().Equal(SyncPushStatus.Applied, SyncPushStatus.Refused);
        response.Results[1].Rows!.Select(row => row.Id).Should().Contain(SyncIds.PhrasePart(phrase, i));
        await using var check = harness.NewContext();
        (await check.PhraseConstituents.Where(p => p.PhraseWordId == phrase).Select(p => p.Id + "|" + p.ConstituentWordId).ToListAsync())
            .Should().Equal($"{SyncIds.PhrasePart(phrase, i)}|{i}");
    }

    [ApplicationOperationPostgresFact]
    public async Task History_is_kept_once_a_number_answer_moves_mastery_and_a_pair_answer_needs_the_learners_pair()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_history");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedProfilesAsync(harness, a, b);
        var (wordA, wordA2, wordB, wordB2) = (await SeedWordAsync(harness, a, "발", "foot"), await SeedWordAsync(harness, a, "팔", "arm"),
            await SeedWordAsync(harness, b, "발", "foot"), await SeedWordAsync(harness, b, "팔", "arm"));
        var (pairA, pairB) = (SyncIds.MinimalPair(a, wordA, wordA2), SyncIds.MinimalPair(b, wordB, wordB2));
        var (sessionA, attempt) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await using (var db = harness.NewContext())
        {
            db.MinimalPairs.AddRange(
                new MinimalPair { Id = pairA, UserId = a, VocabularyWordAId = wordA, VocabularyWordBId = wordA2, CreatedAt = Monday, UpdatedAt = Monday },
                new MinimalPair { Id = pairB, UserId = b, VocabularyWordAId = wordB, VocabularyWordBId = wordB2, CreatedAt = Monday, UpdatedAt = Monday });
            await db.SaveChangesAsync();
        }
        var number = new
        {
            LanguageCode = "ko", ContextCode = "age", SubModeCode = "Listen", System = nameof(NumberSystem.Native), Bucket = "1-10",
            PromptValue = "3", ExpectedAnswer = "셋", UserAnswer = "셋", IsCorrect = true, LatencyMs = 2000, AttemptedAt = Monday,
        };
        PairAnswer pairAnswer(string session, string pair, string prompt) =>
            new(session, pair, prompt, prompt, true, 1, Monday);

        var request = new[]
        {
            Change("1", SyncChangeKinds.HistoryAdd, new SyncHistoryAdd("NumberAttempt", attempt, Fields(number))),
            Change("2", SyncChangeKinds.HistoryAdd, new SyncHistoryAdd("NumberAttempt", attempt, Fields(number))),
            Change("3", SyncChangeKinds.RowUpsert, new SyncRowUpsert("MinimalPairSession", sessionA,
                Fields(new { Mode = "Listen", StartedAt = Monday, CreatedAt = Monday, UpdatedAt = Monday }))),
            Change("4", SyncChangeKinds.HistoryAdd, new SyncHistoryAdd("MinimalPairAttempt", Guid.NewGuid().ToString(),
                Fields(pairAnswer(sessionA, pairA, wordA)))),
            Change("5", SyncChangeKinds.HistoryAdd, new SyncHistoryAdd("MinimalPairAttempt", Guid.NewGuid().ToString(),
                Fields(pairAnswer(sessionA, pairB, wordB)))),
            Change("6", SyncChangeKinds.HistoryAdd, new SyncHistoryAdd("NumberMasteryProgress", Guid.NewGuid().ToString(), Fields(new { }))),
        };
        var response = await PushAsync(harness, a, request);

        response.Results.Select(result => result.Status).Should().Equal(
            SyncPushStatus.Applied, SyncPushStatus.Applied, SyncPushStatus.Applied, SyncPushStatus.Applied,
            SyncPushStatus.Refused, SyncPushStatus.Refused);

        await using var check = harness.NewContext();
        (await check.NumberAttempts.CountAsync(row => row.Id == attempt && row.UserProfileId == a)).Should().Be(1);
        var mastery = await check.NumberMasteryProgresses.AsNoTracking().SingleAsync(row => row.UserProfileId == a);
        mastery.Should().Match<NumberMasteryProgress>(row => row.TotalCount == 1 && row.CorrectCount == 1
            && row.LastReviewed == Monday && row.Interval == 6);
        (await check.MinimalPairAttempts.CountAsync(row => row.UserId == a)).Should().Be(1);
    }

    [ApplicationOperationPostgresFact]
    public async Task A_profile_edit_merges_field_by_field_and_never_touches_the_sign_in_email()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_profile");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedProfilesAsync(harness, a, b);

        var response = await PushAsync(harness, a,
            Change("1", SyncChangeKinds.ProfileUpdate, new SyncFieldsUpdate(a, Fields(new { VocabQuizShowTextWithPhoto = true })), Monday.AddHours(2)),
            Change("2", SyncChangeKinds.ProfileUpdate, new SyncFieldsUpdate(a, Fields(new { VocabQuizShowTextWithPhoto = false, Name = "Ann" })), Monday.AddHours(1)),
            Change("3", SyncChangeKinds.ProfileUpdate, new SyncFieldsUpdate(a, Fields(new { Email = "x@example.invalid" }))),
            Change("4", SyncChangeKinds.ProfileUpdate, new SyncFieldsUpdate(b, Fields(new { Name = "taken" }))));

        response.Results.Select(result => result.Status).Should().Equal(
            SyncPushStatus.Applied, SyncPushStatus.Applied, SyncPushStatus.Refused, SyncPushStatus.Refused);
        await using var check = harness.NewContext();
        var profile = await check.UserProfiles.AsNoTracking().SingleAsync(p => p.Id == a);
        profile.VocabQuizShowTextWithPhoto.Should().BeTrue("the older edit of that field lost");
        profile.Name.Should().Be("Ann");
        profile.Email.Should().BeNull();
        (await check.UserProfiles.AsNoTracking().SingleAsync(p => p.Id == b)).Name.Should().Be("B");
    }

    [ApplicationOperationPostgresFact]
    public async Task A_deleted_minimal_pair_is_hidden_and_its_answers_stay()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_pairdelete");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedProfilesAsync(harness, a, b);
        var (wordA, wordA2) = (await SeedWordAsync(harness, a, "발", "foot"), await SeedWordAsync(harness, a, "팔", "arm"));
        var pair = SyncIds.MinimalPair(a, wordA, wordA2);

        var made = await PushAsync(harness, a,
            Change("1", SyncChangeKinds.RowUpsert, new SyncRowUpsert("MinimalPair", pair,
                Fields(new { VocabularyWordAId = wordA, VocabularyWordBId = wordA2, CreatedAt = Monday, UpdatedAt = Monday }))),
            Change("2", SyncChangeKinds.RowDelete, new SyncRowDelete("MinimalPair", pair), Monday.AddHours(1)),
            Change("3", SyncChangeKinds.RowUpsert, new SyncRowUpsert("MinimalPair", pair,
                Fields(new { ContrastLabel = "ㅂ/ㅍ", UpdatedAt = Monday.AddHours(2) }))));

        made.Results.Select(result => result.Status).Should().Equal(
            SyncPushStatus.Applied, SyncPushStatus.Applied, SyncPushStatus.Refused);
        made.Results[2].Current.Should().BeEquivalentTo(new SyncPulledRow("MinimalPair", pair, null));
        await using var check = harness.NewContext();
        (await check.MinimalPairs.IgnoreQueryFilters([HiddenRows.Filter]).AsNoTracking().SingleAsync(p => p.Id == pair))
            .ContrastLabel.Should().BeNull();
        (await check.MinimalPairs.AnyAsync(p => p.Id == pair)).Should().BeFalse("a hidden pair shows nowhere");
        (await PullAllAsync(harness, a, 0)).Rows.Should().NotContain(row => row.Id == pair);
    }

    [ApplicationOperationPostgresFact]
    public async Task A_deleted_minimal_pair_made_again_comes_back_with_its_answers()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_pairagain");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedProfilesAsync(harness, a, b);
        var (wordA, wordA2) = (await SeedWordAsync(harness, a, "발", "foot"), await SeedWordAsync(harness, a, "팔", "arm"));
        var pair = SyncIds.MinimalPair(a, wordA, wordA2);
        object Made(DateTime at) => new { VocabularyWordAId = wordA, VocabularyWordBId = wordA2, CreatedAt = at, UpdatedAt = at };

        var response = await PushAsync(harness, a,
            Change("1", SyncChangeKinds.RowUpsert, new SyncRowUpsert("MinimalPair", pair, Fields(Made(Monday)))),
            Change("2", SyncChangeKinds.RowDelete, new SyncRowDelete("MinimalPair", pair), Monday.AddHours(1)),
            // A copy made before the delete, arriving late, does not bring it back.
            Change("3", SyncChangeKinds.RowUpsert, new SyncRowUpsert("MinimalPair", pair, Fields(Made(Monday.AddMinutes(30))))),
            // The learner making the pair again afterwards does.
            Change("4", SyncChangeKinds.RowUpsert, new SyncRowUpsert("MinimalPair", pair, Fields(Made(Monday.AddHours(2))))));

        response.Results.Select(result => result.Status).Should().Equal(
            SyncPushStatus.Applied, SyncPushStatus.Applied, SyncPushStatus.Refused, SyncPushStatus.Applied);
        (await PullAllAsync(harness, a, 0)).Rows.Should().Contain(row => row.Id == pair && row.Row != null);
    }

    [ApplicationOperationPostgresFact]
    public async Task A_number_answer_corrected_after_it_was_sent_moves_the_servers_mastery_once()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_numbercorrect");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedProfilesAsync(harness, a, b);
        var (first, second) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        object Number(bool correct, DateTime at) => new
        {
            LanguageCode = "ko", ContextCode = "age", SubModeCode = "Listen", System = nameof(NumberSystem.Native), Bucket = "1-10",
            PromptValue = "3", ExpectedAnswer = "셋", UserAnswer = "섯", IsCorrect = correct, LatencyMs = 2000, AttemptedAt = at,
        };
        // Sent in the reverse of the order they were made: the mastery is the same.
        (await PushAsync(harness, a,
            Change("1", SyncChangeKinds.HistoryAdd, new SyncHistoryAdd("NumberAttempt", second, Fields(Number(true, Monday.AddMinutes(1))))),
            Change("2", SyncChangeKinds.HistoryAdd, new SyncHistoryAdd("NumberAttempt", first, Fields(Number(false, Monday))))))
            .Results.Should().OnlyContain(result => result.Status == SyncPushStatus.Applied);

        var correction = Change("3", SyncChangeKinds.HistoryCorrect, new SyncHistoryCorrect("NumberAttempt", first));
        var response = await PushAsync(harness, a, correction,
            Change("4", SyncChangeKinds.HistoryCorrect, new SyncHistoryCorrect("NumberAttempt", first)),
            Change("5", SyncChangeKinds.HistoryCorrect, new SyncHistoryCorrect("NumberAttempt", Guid.NewGuid().ToString())));
        var otherLearner = await PushAsync(harness, b,
            Change("6", SyncChangeKinds.HistoryCorrect, new SyncHistoryCorrect("NumberAttempt", first)));

        response.Results.Select(result => result.Status).Should().Equal(
            SyncPushStatus.Applied, SyncPushStatus.Applied, SyncPushStatus.Refused);
        otherLearner.Results.Single().Status.Should().Be(SyncPushStatus.Refused);
        await using var check = harness.NewContext();
        (await check.NumberAttempts.AsNoTracking().SingleAsync(row => row.Id == first)).IsCorrect.Should().BeTrue();
        var mastery = await check.NumberMasteryProgresses.AsNoTracking().SingleAsync(row => row.UserProfileId == a);
        var expected = SentenceStudio.Services.Numbers.NumberMasteryFold.NewProgress(a, "ko", "age", null,
            NumberSystem.Native, "1-10", Monday);
        SentenceStudio.Services.Numbers.NumberMasteryFold.Apply(expected, true, 2000, Monday);
        SentenceStudio.Services.Numbers.NumberMasteryFold.Apply(expected, true, 2000, Monday.AddMinutes(1));
        mastery.Should().Match<NumberMasteryProgress>(row => row.TotalCount == 2 && row.CorrectCount == 2
            && row.Interval == expected.Interval && row.Repetitions == expected.Repetitions);
    }

    [ApplicationOperationPostgresFact]
    public async Task Daily_Review_rows_follow_a_merged_word_leave_with_a_deleted_one_and_never_cross_learners()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_dailyreview");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedProfilesAsync(harness, a, b);
        var (keeper, copy, gone) = (await SeedWordAsync(harness, a, "사과", "apple"), await SeedWordAsync(harness, a, "사과", "apple"),
            await SeedWordAsync(harness, a, "컵", "cup"));
        var wordB = await SeedWordAsync(harness, b, "배", "pear");
        SyncPushedChange Pick(string id, string word, string owner, int visits = 0, DateTime? at = null) => Change(id, SyncChangeKinds.RowUpsert,
            new SyncRowUpsert("DailyReviewWord", SyncIds.DailyReviewWord(owner, word, "2026-11-09"), Fields(new
            {
                VocabularyWordId = word, Language = "Korean", SourceDay = "2026-11-08", PickedOn = "2026-11-09", VisitsDone = visits,
                NextVisitOn = "2026-11-10", CreatedAt = Monday, UpdatedAt = at ?? Monday,
            })), at);
        SyncPushedChange Answered(string id, string row, string word) => Change(id, SyncChangeKinds.HistoryAdd,
            new SyncHistoryAdd("DailyReviewAnswer", row, Fields(new
            {
                VocabularyWordId = word, DailyReviewWordId = "not here yet", SessionDay = "2026-11-09", Kind = "new", Step = "Recall", Prompt = "apple",
                ExpectedAnswer = "사과", UserInput = (string?)null, WasCorrect = (bool?)null, ResponseTimeMs = 900, AnsweredAt = Monday,
            })));

        var made = await PushAsync(harness, a, Pick("1", copy, a), Pick("2", gone, a), Answered("3", "answer-copy", copy),
            Answered("4", "answer-copy", copy), Answered("5", "answer-gone", gone), Pick("6", wordB, a), Answered("7", "answer-b", wordB));
        made.Results.Select(result => result.Status).Should().Equal(SyncPushStatus.Applied, SyncPushStatus.Applied, SyncPushStatus.Applied,
            SyncPushStatus.Applied, SyncPushStatus.Applied, SyncPushStatus.Refused, SyncPushStatus.Refused);
        (await PushAsync(harness, a, Pick("8", copy, a, visits: 2, at: Monday.AddHours(2)), Pick("9", copy, a, visits: 1, at: Monday.AddHours(1))))
            .Results.Select(result => result.Status).Should().Equal(SyncPushStatus.Applied, SyncPushStatus.Refused);
        var before = (await PullAllAsync(harness, a, 0)).Position;

        (await PushAsync(harness, a, Change("10", SyncChangeKinds.VocabularyMerge, new SyncVocabularyMerge(keeper, [copy])),
            Change("11", SyncChangeKinds.VocabularyDelete, new SyncVocabularyDelete(gone)), Answered("12", "answer-late", copy),
            Pick("13", copy, a, visits: 3, at: Monday.AddHours(3))))
            .Results.Should().OnlyContain(result => result.Status == SyncPushStatus.Applied);

        await using var check = harness.NewContext();
        var row = await check.DailyReviewWords.AsNoTracking().SingleAsync(review => review.VocabularyWordId == keeper);
        (row.UserProfileId, row.VisitsDone).Should().Be((a, 3), "a visit made offline before the merge arrived still counts");
        (await check.DailyReviewAnswers.AsNoTracking().Where(answer => answer.VocabularyWordId == keeper).Select(answer => answer.Id).ToListAsync())
            .Should().BeEquivalentTo("answer-copy", "answer-late");
        (await check.DailyReviewWords.CountAsync(review => review.VocabularyWordId == gone)).Should().Be(1, "a deleted word's rows stay on the server");
        (await check.VocabularyProgresses.CountAsync()).Should().Be(0, "nothing here scores");
        var changes = await PullAllAsync(harness, a, before);
        changes.Rows.Should().ContainEquivalentOf(new SyncPulledRow("DailyReviewWord", SyncIds.DailyReviewWord(a, gone, "2026-11-09"), null));
        changes.Rows.Should().ContainEquivalentOf(new SyncPulledRow("DailyReviewAnswer", "answer-gone", null));
        (await PullAllAsync(harness, b, 0)).Rows.Should().NotContain(pulled => pulled.Table.StartsWith("DailyReview"));

        // A deleted row reaches the learner's other devices: the table has the deletion triggers.
        await check.DailyReviewAnswers.Where(answer => answer.Id == "answer-late").ExecuteDeleteAsync();
        (await PullAllAsync(harness, a, changes.Position)).Rows.Should()
            .ContainEquivalentOf(new SyncPulledRow("DailyReviewAnswer", "answer-late", null));
    }

    [ApplicationOperationPostgresFact]
    public async Task The_further_save_of_a_Daily_Review_session_is_kept_even_when_it_is_the_older_one()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_dailysession");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedProfilesAsync(harness, a, b);
        var begun = new DailyReviewState { UserId = a, Day = "2026-11-09", Language = "Korean", Started = true, Steps = [new() { Id = "1" }, new() { Id = "2" }] };
        SyncPushedChange Save(string id, DailyReviewState state, DateTime at)
        {
            var row = DailyReviewSessionRows.Row(state, Monday, at);
            return Change(id, SyncChangeKinds.RowUpsert, new SyncRowUpsert("ActivitySession", row.Id, Fields(new
            {
                row.ActivityType, row.LaunchContextKey, row.StateJson, row.Status, row.StartedAt, row.UpdatedAt, row.CompletedAt,
            })), at);
        }

        // One device goes on writing in its open page; the other had finished before that, and syncs later.
        var results = (await PushAsync(harness, a, Save("1", begun with { Index = 1 }, Monday.AddMinutes(5)),
            Save("2", begun with { Index = 2, Finished = true }, Monday.AddMinutes(1)),
            Save("3", begun with { Index = 1 }, Monday.AddMinutes(9)))).Results;

        results.Select(result => result.Status).Should().Equal(SyncPushStatus.Applied, SyncPushStatus.Applied, SyncPushStatus.Refused);
        await using var check = harness.NewContext();
        DailyReviewState.Read((await check.ActivitySessions.AsNoTracking().SingleAsync()).StateJson, a, "2026-11-09")!.Finished.Should().BeTrue();
    }

    [ApplicationOperationPostgresFact]
    public async Task An_answer_made_offline_on_a_word_merged_away_counts_for_the_word_kept()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_mergedanswer");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedProfilesAsync(harness, a, b);
        var (keeper, copy, later) = (await SeedWordAsync(harness, a, "사과", "apple"), await SeedWordAsync(harness, a, "사과", "apple"),
            await SeedWordAsync(harness, a, "사과", "an apple"));
        (await PushAsync(harness, a, Change("1", SyncChangeKinds.VocabularyMerge, new SyncVocabularyMerge(copy, [later]))))
            .Results.Single().Status.Should().Be(SyncPushStatus.Applied);
        // Then the word the first merge kept is merged too: answers on either copy reach the last keeper.
        (await PushAsync(harness, a, Change("2", SyncChangeKinds.VocabularyMerge, new SyncVocabularyMerge(keeper, [copy]))))
            .Results.Single().Status.Should().Be(SyncPushStatus.Applied);

        var response = await PushAsync(harness, a, Attempt("3", copy), Attempt("4", later));
        var otherLearner = await PushAsync(harness, b, Attempt("5", copy));

        response.Results.Should().OnlyContain(result => result.Status == SyncPushStatus.Applied);
        otherLearner.Results.Single().Status.Should().Be(SyncPushStatus.Refused);
        await using var check = harness.NewContext();
        (await check.VocabularyProgresses.AsNoTracking().SingleAsync(p => p.VocabularyWordId == keeper && p.UserId == a))
            .TotalAttempts.Should().Be(2);
    }

    [ApplicationOperationPostgresFact]
    public async Task A_refused_word_delete_gives_the_device_back_its_links_and_pairs()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_deleterefused");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedProfilesAsync(harness, a, b);
        var (word, partner) = (await SeedWordAsync(harness, a, "발", "foot"), await SeedWordAsync(harness, a, "팔", "arm"));
        var resource = Guid.NewGuid().ToString();
        var pair = SyncIds.MinimalPair(a, word, partner);
        await using (var db = harness.NewContext())
        {
            db.LearningResources.Add(new LearningResource { Id = resource, UserProfileId = a, Title = "A", CreatedAt = Monday, UpdatedAt = Monday });
            db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping { Id = SyncIds.ResourceLink(resource, word), ResourceId = resource, VocabularyWordId = word });
            db.MinimalPairs.Add(new MinimalPair { Id = pair, UserId = a, VocabularyWordAId = word, VocabularyWordBId = partner, CreatedAt = Monday, UpdatedAt = Monday });
            await db.SaveChangesAsync();
        }

        var response = await PushAsync(harness, a,
            Change("1", SyncChangeKinds.VocabularyUpdate, new SyncFieldsUpdate(word, Fields(new { Tags = "body" })), Monday.AddHours(2)),
            Change("2", SyncChangeKinds.VocabularyDelete, new SyncVocabularyDelete(word), Monday.AddHours(1)));

        response.Results.Select(result => result.Status).Should().Equal(SyncPushStatus.Applied, SyncPushStatus.Refused);
        var rows = response.Results[1].Rows!;
        rows.Should().Contain(row => row.Table == "VocabularyWord" && row.Id == word && row.Row != null);
        rows.Should().Contain(row => row.Table == "ResourceVocabularyMapping" && row.Id == SyncIds.ResourceLink(resource, word));
        rows.Should().Contain(row => row.Table == "MinimalPair" && row.Id == pair && row.Row != null);
    }

    [ApplicationOperationPostgresFact]
    public async Task An_older_lookup_is_refused_but_its_earlier_first_time_is_kept()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_lookupfirst");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedProfilesAsync(harness, a, b);
        var id = "lk:" + Guid.NewGuid().ToString("N");
        await using (var db = harness.NewContext())
        {
            db.VocabularyLookups.Add(new VocabularyLookup
            {
                Id = id, UserProfileId = a, Text = "사과", Translation = "apple", Language = "Korean", Activity = "Reading",
                FirstLookedUpAt = Monday.AddDays(1), LastLookedUpAt = Monday.AddDays(2),
            });
            await db.SaveChangesAsync();
        }

        var response = await PushAsync(harness, a, Change("1", SyncChangeKinds.RowUpsert, new SyncRowUpsert("VocabularyLookup", id,
            Fields(new { Translation = "an apple", FirstLookedUpAt = Monday, LastLookedUpAt = Monday }))));

        response.Results.Single().Status.Should().Be(SyncPushStatus.Refused);
        response.Results.Single().Current!.Row!.Value.GetProperty("FirstLookedUpAt").GetDateTime().ToUniversalTime()
            .Should().Be(Monday);
        await using var check = harness.NewContext();
        var stored = await check.VocabularyLookups.AsNoTracking().SingleAsync(row => row.Id == id);
        stored.FirstLookedUpAt.ToUniversalTime().Should().Be(Monday);
        stored.LastLookedUpAt.ToUniversalTime().Should().Be(Monday.AddDays(2));
        stored.Translation.Should().Be("apple");
    }

    [ApplicationOperationPostgresFact]
    public async Task A_stage_change_has_the_time_of_the_answer_or_mark_in_order_and_never_a_later_one_than_the_servers()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_stagetimes");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedProfilesAsync(harness, a, b);
        var (word, ahead, other) = (await SeedWordAsync(harness, a, "사과", "apple"), await SeedWordAsync(harness, a, "배", "pear"),
            await SeedWordAsync(harness, b, "감", "persimmon"));
        SyncPushedChange Mark(string id, string mark, DateTime at, params string[] words) =>
            Change(id, SyncChangeKinds.VocabularyMark, new SyncVocabularyMark(words, mark), at);

        // A tick PostgreSQL does not keep must not put the next change at the same time as this one.
        var known = Monday.AddDays(1).AddTicks(7);
        var before = DateTime.UtcNow;
        (await PushAsync(harness, a, Attempt("1", word), Mark("2", SyncVocabularyMarks.Known, known, word),
            Mark("3", SyncVocabularyMarks.StartOver, known, word), Mark("4", SyncVocabularyMarks.Known, before.AddYears(1), ahead)))
            .Results.Should().OnlyContain(result => result.Status == SyncPushStatus.Applied);
        await PushAsync(harness, b, Mark("5", SyncVocabularyMarks.Known, Monday, other));
        // The word became known on the web meanwhile.
        await using (var db = harness.NewContext())
        {
            (await VocabularyProgressRepository.ApplyLearnerActionAsync(db, [word], VocabularyLearnerAction.MarkKnown, a, NullLogger.Instance))
                .Changed.Should().Be(1);
            await db.SaveChangesAsync();
        }

        await using var check = harness.NewContext();
        var changes = await check.VocabularyStageChanges.AsNoTracking().Where(change => change.VocabularyWordId == word)
            .OrderBy(change => change.ChangedAt).ToListAsync();
        changes.Select(change => (change.FromStage, change.ToStage)).Should().Equal((VocabularyStage.New, VocabularyStage.Learning),
            (VocabularyStage.Learning, VocabularyStage.Known), (VocabularyStage.Known, VocabularyStage.Learning), (VocabularyStage.Learning, VocabularyStage.Known));
        changes.Take(3).Select(change => change.ChangedAt).Should().Equal(Monday, Monday.AddDays(1), Monday.AddDays(1).AddMicroseconds(1));
        changes[3].ChangedAt.Should().BeOnOrAfter(before.AddSeconds(-1), "the web's own save is timed as it is made");
        (await check.VocabularyStageChanges.SingleAsync(change => change.VocabularyWordId == ahead)).ChangedAt
            .Should().BeOnOrAfter(before.AddSeconds(-1)).And.BeOnOrBefore(DateTime.UtcNow);
        (await check.VocabularyStageChanges.SingleAsync(change => change.VocabularyWordId == other)).ChangedAt.Should().Be(Monday);
    }

    private sealed record PairAnswer(string SessionId, string PairId, string PromptWordId, string SelectedWordId,
        bool IsCorrect, int SequenceNumber, DateTime CreatedAt);

    private static async Task SeedProfilesAsync(ApplicationOperationPostgresHarness harness, string a, string b)
    {
        await using var db = harness.NewContext();
        db.UserProfiles.Add(new UserProfile { Id = a, Name = "A", TargetLanguage = "Korean", NativeLanguage = "English", CreatedAt = Monday });
        db.UserProfiles.Add(new UserProfile { Id = b, Name = "B", TargetLanguage = "Korean", NativeLanguage = "English", CreatedAt = Monday });
        await db.SaveChangesAsync();
    }

    private static async Task<string> SeedWordAsync(ApplicationOperationPostgresHarness harness, string owner,
        string target, string native)
    {
        await using var db = harness.NewContext();
        var word = new VocabularyWord
        {
            Id = Guid.NewGuid().ToString(), UserProfileId = owner, TargetLanguageTerm = target,
            NativeLanguageTerm = native, CreatedAt = Monday, UpdatedAt = Monday,
        };
        db.VocabularyWords.Add(word);
        await db.SaveChangesAsync();
        return word.Id;
    }

    private static async Task<SyncPushResponse> PushAsync(ApplicationOperationPostgresHarness harness, string owner,
        params SyncPushedChange[] changes)
    {
        await using var db = harness.NewContext();
        var resources = new LearningResourceRepository(null!, NullLogger<LearningResourceRepository>.Instance, null!);
        return await DeviceSyncEndpoints.PushAsync(db, owner, new SyncPushRequest(SentenceStudio.Api.Tests.Sync.TestDeviceIds.A, changes),
            NullLogger.Instance, CancellationToken.None, resources);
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

    private static JsonElement Fields(object fields) => JsonSerializer.SerializeToElement(fields);

    private static SyncPushedChange Change<T>(string id, string kind, T data, DateTime? at = null) =>
        new($"change-{id}-{Guid.NewGuid():N}", kind, JsonSerializer.SerializeToElement(data, Web), at ?? Monday);

    private static SyncPushedChange Attempt(string id, string word) =>
        Change(id, SyncChangeKinds.VocabularyAttempt, new SyncVocabularyAttempt(Guid.NewGuid().ToString(), word,
            "VocabularyQuiz", "Text", true, 1f, null, null, "t", "t", 1200, null, null, Monday));
}
