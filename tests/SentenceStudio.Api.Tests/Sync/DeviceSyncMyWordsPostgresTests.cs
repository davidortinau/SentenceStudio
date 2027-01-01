using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Api.Sync.V2;
using SentenceStudio.Api.Tests.AppOperations;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Tests.Sync;

/// <summary>
/// The server puts a word that a push leaves in no resource into My Words (docs/sync-contract.md,
/// "My Words"): pushes as a device from before the rule sends them, on PostgreSQL.
/// </summary>
public sealed class DeviceSyncMyWordsPostgresTests
{
    private static readonly DateTime Monday = new(2026, 11, 9, 8, 0, 0, DateTimeKind.Utc);
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [ApplicationOperationPostgresFact]
    public async Task A_word_an_older_app_adds_without_a_resource_goes_into_My_Words_and_one_it_links_next_does_not()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("mywords_create");
        var (a, resource) = await SeedAsync(harness);
        var (homeless, german, linked) = (Id(), Id(), Id());

        var push = new[]
        {
            Create(homeless, "사과", null),
            Create(german, "Brot", "German"),
            Create(linked, "배", "Korean"),
            Change(SyncChangeKinds.ResourceLink, new SyncResourceLinks(resource, [linked])),
        };
        var response = await PushAsync(harness, a, push);
        // The answer was lost and the push comes again.
        await PushAsync(harness, a, push);

        response.Results.Should().OnlyContain(result => result.Status == SyncPushStatus.Applied);
        (await ResourcesOfAsync(harness, homeless)).Should().Equal(SyncIds.MyWords(a, "Korean"));
        (await ResourcesOfAsync(harness, german)).Should().Equal(SyncIds.MyWords(a, "German"));
        (await ResourcesOfAsync(harness, linked)).Should().Equal(resource);
    }

    [ApplicationOperationPostgresFact]
    public async Task An_older_apps_unlink_and_resource_delete_leave_no_word_without_a_resource()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("mywords_unlink");
        var (a, resource) = await SeedAsync(harness);
        var (unlinked, moved, left) = (Id(), Id(), Id());
        var other = Id();
        await PushAsync(harness, a,
            Change(SyncChangeKinds.ResourceCreate, new SyncResourceCreate(other, Fields(new { Title = "Other", Language = "Korean" }))),
            Create(unlinked, "사과", "Korean", resource), Create(moved, "배", "Korean", resource), Create(left, "감", "Korean", resource));

        // An older editor removes the old link before it adds the new one.
        await PushAsync(harness, a,
            Change(SyncChangeKinds.ResourceUnlink, new SyncResourceLinks(resource, [unlinked, moved]), Monday.AddHours(1)),
            Change(SyncChangeKinds.ResourceLink, new SyncResourceLinks(other, [moved]), Monday.AddHours(1)));
        var deleted = await PushAsync(harness, a,
            Change(SyncChangeKinds.ResourceDelete, new SyncResourceDelete(resource), Monday.AddHours(2)));

        deleted.Results.Single().Status.Should().Be(SyncPushStatus.Applied);
        var list = SyncIds.MyWords(a, "Korean");
        (await ResourcesOfAsync(harness, unlinked)).Should().Equal(list);
        (await ResourcesOfAsync(harness, moved)).Should().Equal(other);
        (await ResourcesOfAsync(harness, left)).Should().Equal(list);
    }

    [ApplicationOperationPostgresFact]
    public async Task An_older_app_cannot_delete_My_Words_or_empty_it_of_a_word_in_no_other_resource()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("mywords_keep");
        var (a, resource) = await SeedAsync(harness);
        var word = Id();
        var list = SyncIds.MyWords(a, "Korean");
        await PushAsync(harness, a, Create(word, "사과", "Korean"));

        var later = DateTime.UtcNow.AddMinutes(1);
        var refused = await PushAsync(harness, a,
            Change(SyncChangeKinds.ResourceDelete, new SyncResourceDelete(list), later),
            Change(SyncChangeKinds.RowDelete, new SyncRowDelete("LearningResource", list), later));
        refused.Results.Should().OnlyContain(result => result.Status == SyncPushStatus.Refused);
        // The device takes the list and its links back.
        refused.Results[0].Rows.Should().Contain(row => row.Table == "LearningResource" && row.Id == list && row.Row != null)
            .And.Contain(row => row.Table == "ResourceVocabularyMapping" && row.Id == SyncIds.ResourceLink(list, word));

        await PushAsync(harness, a, Change(SyncChangeKinds.ResourceUnlink, new SyncResourceLinks(list, [word]), later));
        (await ResourcesOfAsync(harness, word)).Should().Equal(list);

        var allowed = await PushAsync(harness, a,
            Change(SyncChangeKinds.ResourceLink, new SyncResourceLinks(resource, [word]), later),
            Change(SyncChangeKinds.ResourceDelete, new SyncResourceDelete(list), later));
        allowed.Results.Should().OnlyContain(result => result.Status == SyncPushStatus.Applied);
        (await ResourcesOfAsync(harness, word)).Should().Equal(resource);

        // Made again after its deletion, by a device that did not know.
        var second = Id();
        await PushAsync(harness, a, Create(second, "배", "Korean"),
            Change(SyncChangeKinds.ResourceCreate, new SyncResourceCreate(list, Fields(new { Title = "My Words", Language = "Korean" }),
                null, [second])));
        (await ResourcesOfAsync(harness, second)).Should().Equal(list);
    }

    [ApplicationOperationPostgresFact]
    public async Task A_word_added_offline_to_a_resource_deleted_elsewhere_is_kept_in_My_Words()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("mywords_gone");
        var (a, resource) = await SeedAsync(harness);
        await PushAsync(harness, a, Change(SyncChangeKinds.ResourceDelete, new SyncResourceDelete(resource), Monday.AddHours(1)));
        var word = Id();

        var response = await PushAsync(harness, a, Create(word, "사과", "Korean", resource));

        var result = response.Results.Single();
        result.Status.Should().Be(SyncPushStatus.Refused);
        result.Rows.Should().Contain(row => row.Table == "VocabularyWord" && row.Id == word && row.Row != null)
            .And.Contain(row => row.Id == SyncIds.ResourceLink(resource, word) && row.Row == null);
        (await ResourcesOfAsync(harness, word)).Should().Equal(SyncIds.MyWords(a, "Korean"));
    }
    [ApplicationOperationPostgresFact]
    public async Task A_link_that_comes_with_the_next_push_takes_the_word_out_of_the_list_the_server_put_it_in()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("mywords_batches");
        var (a, resource) = await SeedAsync(harness);
        var list = SyncIds.MyWords(a, "Korean");
        var (split, later, mine) = (Id(), Id(), Id());

        // An older app's outbox was cut between the words and their links.
        await PushAsync(harness, a, Create(split, "사과", "Korean"), Create(later, "배", "Korean"), Create(mine, "감", "Korean"));
        // A newer app's own choice of My Words, cut the same way.
        await PushAsync(harness, a, Change(SyncChangeKinds.ResourceCreate,
            new SyncResourceCreate(list, Fields(new { Title = "My Words", Language = "Korean" }), null, [mine])));
        foreach (var word in new[] { split, later, mine })
            (await ResourcesOfAsync(harness, word)).Should().Equal(list);
        await PushAsync(harness, a,
            Change(SyncChangeKinds.ResourceLink, new SyncResourceLinks(resource, [split, mine]), Monday.AddSeconds(5)),
            Change(SyncChangeKinds.ResourceLink, new SyncResourceLinks(resource, [later]), Monday.AddHours(3)));

        (await ResourcesOfAsync(harness, split)).Should().Equal(resource);
        (await ResourcesOfAsync(harness, later)).Should().BeEquivalentTo([list, resource], "that link is another action");
        (await ResourcesOfAsync(harness, mine)).Should().BeEquivalentTo([list, resource], "the learner chose the list");
    }

    [ApplicationOperationPostgresFact]
    public async Task A_lists_language_is_fixed_and_the_rest_of_an_older_apps_edit_is_kept()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("mywords_fixed");
        var (a, _) = await SeedAsync(harness);
        var (list, word) = (SyncIds.MyWords(a, "Korean"), Id());
        await PushAsync(harness, a, Create(word, "사과", "korean"));
        var at = DateTime.UtcNow.AddMinutes(1);

        var changed = (await PushAsync(harness, a, Change(SyncChangeKinds.RowUpsert, new SyncRowUpsert("LearningResource", list,
            Fields(new { Title = "Mine", Language = "German", UpdatedAt = at })), at))).Results.Single();
        // The device takes the list as it stands.
        changed.Status.Should().Be(SyncPushStatus.Refused);
        changed.Current!.Row!.Value.GetProperty("Language").GetString().Should().Be("Korean");
        changed.Current.Row.Value.GetProperty("Title").GetString().Should().Be("Mine");
        var same = (await PushAsync(harness, a, Change(SyncChangeKinds.RowUpsert, new SyncRowUpsert("LearningResource", list,
            Fields(new { Title = "My own", Language = "Korean", UpdatedAt = at.AddMinutes(1) })), at.AddMinutes(1)))).Results.Single();
        same.Status.Should().Be(SyncPushStatus.Applied);

        await using var check = harness.NewContext();
        var stored = await check.LearningResources.AsNoTracking().SingleAsync(row => row.Id == list);
        (stored.Title, stored.Language).Should().Be(("My own", "Korean"));
        (await ResourcesOfAsync(harness, word)).Should().Equal(list);
    }

    [ApplicationOperationPostgresFact]
    public async Task A_word_given_another_language_meanwhile_does_not_stay_in_the_list_an_offline_device_makes()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("mywords_relanguaged");
        var (a, resource) = await SeedAsync(harness);
        var word = Id();
        await PushAsync(harness, a, Create(word, "Gift", "German", resource));

        var korean = SyncIds.MyWords(a, "Korean");
        await PushAsync(harness, a,
            Change(SyncChangeKinds.ResourceDelete, new SyncResourceDelete(resource), DateTime.UtcNow.AddMinutes(1)),
            Change(SyncChangeKinds.ResourceCreate, new SyncResourceCreate(korean, Fields(new { Title = "My Words (Korean)", Language = "Korean" }),
                null, [word]), DateTime.UtcNow.AddMinutes(1)));

        (await ResourcesOfAsync(harness, word)).Should().Equal(SyncIds.MyWords(a, "German"));
    }

    [ApplicationOperationPostgresFact]
    public async Task Another_learners_word_named_in_a_push_is_not_touched()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("mywords_owner");
        var (a, _) = await SeedAsync(harness);
        var b = Id();
        var theirs = Id();
        await using (var db = harness.NewContext())
        {
            db.UserProfiles.Add(new UserProfile { Id = b, Name = "B", TargetLanguage = "Korean", NativeLanguage = "English", CreatedAt = Monday });
            db.VocabularyWords.Add(new VocabularyWord { Id = theirs, UserProfileId = b, TargetLanguageTerm = "감", CreatedAt = Monday, UpdatedAt = Monday });
            await db.SaveChangesAsync();
        }

        await PushAsync(harness, a, Create(theirs, "감", "Korean"),
            Change(SyncChangeKinds.VocabularyUpdate, new SyncFieldsUpdate(theirs, Fields(new { Language = "German" }))));

        (await ResourcesOfAsync(harness, theirs)).Should().BeEmpty();
    }

    [ApplicationOperationPostgresFact]
    public async Task Two_removals_at_once_do_not_leave_the_word_without_a_resource()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("mywords_race");
        var (a, one) = await SeedAsync(harness);
        var two = Id();
        var words = Enumerable.Range(0, 20).Select(_ => Id()).ToList();
        await PushAsync(harness, a, [
            Change(SyncChangeKinds.ResourceCreate, new SyncResourceCreate(two, Fields(new { Title = "Two", Language = "Korean" }))),
            .. words.Select(word => Create(word, "단어" + word, "Korean", one, two))]);
        var services = new ServiceCollection();
        services.AddDbContext<ApplicationDbContext>(options => options.UseNpgsql(harness.ConnectionString)
            .ConfigureWarnings(ApplicationOperationPostgresHarness.IgnoreKnownLegacyTimestampDrift));
        await using var provider = services.BuildServiceProvider();
        var web = new LearningResourceRepository(provider, NullLogger<LearningResourceRepository>.Instance, null!);

        await Task.WhenAll(words.SelectMany(word => new[] { one, two }.Select(resource =>
            web.RemoveVocabularyFromResourceAsync(resource, word, a))));

        foreach (var word in words)
            (await ResourcesOfAsync(harness, word)).Should().Equal(SyncIds.MyWords(a, "Korean"));
    }

    private static string Id() => Guid.NewGuid().ToString();

    private static async Task<(string Owner, string Resource)> SeedAsync(ApplicationOperationPostgresHarness harness)
    {
        var (owner, resource) = (Id(), Id());
        await using var db = harness.NewContext();
        db.UserProfiles.Add(new UserProfile { Id = owner, Name = "A", TargetLanguage = "Korean", NativeLanguage = "English", CreatedAt = Monday });
        db.LearningResources.Add(new LearningResource { Id = resource, UserProfileId = owner, Title = "One", Language = "Korean", CreatedAt = Monday, UpdatedAt = Monday });
        await db.SaveChangesAsync();
        return (owner, resource);
    }

    private static async Task<List<string>> ResourcesOfAsync(ApplicationOperationPostgresHarness harness, string word)
    {
        await using var db = harness.NewContext();
        return await db.ResourceVocabularyMappings.Where(link => link.VocabularyWordId == word)
            .Select(link => link.ResourceId).ToListAsync();
    }

    private static async Task<SyncPushResponse> PushAsync(ApplicationOperationPostgresHarness harness, string owner,
        params SyncPushedChange[] changes)
    {
        await using var db = harness.NewContext();
        return await DeviceSyncEndpoints.PushAsync(db, owner, new SyncPushRequest(TestDeviceIds.A, changes),
            NullLogger.Instance, CancellationToken.None,
            new LearningResourceRepository(null!, NullLogger<LearningResourceRepository>.Instance, null!));
    }

    private static SyncPushedChange Create(string word, string term, string? language, params string[] resources) =>
        Change(SyncChangeKinds.VocabularyCreate, new SyncVocabularyCreate(word,
            Fields(new { TargetLanguageTerm = term, NativeLanguageTerm = "meaning", Language = language }), resources));

    private static JsonElement Fields(object fields) => JsonSerializer.SerializeToElement(fields);

    private static SyncPushedChange Change<T>(string kind, T data, DateTime? at = null) =>
        new($"change-{Guid.NewGuid():N}", kind, JsonSerializer.SerializeToElement(data, Web), at ?? Monday);
}
