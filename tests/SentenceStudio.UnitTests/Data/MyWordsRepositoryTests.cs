using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using Xunit;

namespace SentenceStudio.UnitTests.Data;

/// <summary>
/// Every word is in at least one resource (docs/sync-contract.md, "My Words"), on the repository the
/// web and Sam use. The device's own tests are <c>DeviceMyWordsTests</c>.
/// </summary>
public sealed class MyWordsRepositoryTests : IDisposable
{
    private const string A = "learner-a";
    private const string B = "learner-b";
    private static readonly string Korean = SyncIds.MyWords(A, "Korean");
    private static readonly string German = SyncIds.MyWords(A, "German");

    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly ServiceProvider _services;
    private readonly LearningResourceRepository _resources;
    private readonly VocabularyProgressRepository _progress;

    public MyWordsRepositoryTests()
    {
        _connection.Open();
        var preferences = new Mock<IPreferencesService>();
        preferences.Setup(p => p.Get("active_profile_id", string.Empty)).Returns(A);
        var services = new ServiceCollection();
        services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(_connection));
        services.AddSingleton(preferences.Object);
        services.AddTransient<SentenceStudio.Services.Plans.IPlanDateContext>(_ =>
            new SentenceStudio.Services.Plans.PlanDateContext(TimeZoneInfo.Utc));
        _services = services.BuildServiceProvider();
        _resources = new LearningResourceRepository(_services, NullLogger<LearningResourceRepository>.Instance, null!);
        _progress = new VocabularyProgressRepository(_services, NullLogger<VocabularyProgressRepository>.Instance);
        Write(db =>
        {
            db.Database.EnsureCreated();
            db.UserProfiles.AddRange(new UserProfile { Id = A, TargetLanguage = "Korean", NativeLanguage = "English" },
                new UserProfile { Id = B, TargetLanguage = "Korean", NativeLanguage = "English" });
        });
    }

    public void Dispose()
    {
        _services.Dispose();
        _connection.Dispose();
    }

    private void Write(Action<ApplicationDbContext> write)
    {
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        write(db);
        db.SaveChanges();
    }

    private T Read<T>(Func<ApplicationDbContext, T> read)
    {
        using var scope = _services.CreateScope();
        return read(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    private void Word(string id, string? language, string owner, params string[] resources) => Write(db =>
    {
        db.VocabularyWords.Add(new VocabularyWord
        {
            Id = id, UserProfileId = owner, TargetLanguageTerm = id, NativeLanguageTerm = "meaning", Language = language,
        });
        foreach (var resource in resources)
            db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping
            {
                Id = Guid.NewGuid().ToString(), ResourceId = resource, VocabularyWordId = id,
            });
    });

    private void Resource(string id, string? language = "Korean", string owner = A, bool smart = false) => Write(db =>
        db.LearningResources.Add(new LearningResource
        {
            Id = id, UserProfileId = owner, Title = id, Language = language, IsSmartResource = smart,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        }));

    private List<string> ResourcesOf(string word) => Read(db => db.ResourceVocabularyMappings
        .Where(link => link.VocabularyWordId == word).Select(link => link.ResourceId).OrderBy(id => id).ToList());

    [Fact]
    public async Task WordsWithoutAResource_GoIntoTheirLanguagesList_AndThePlanReachesThem()
    {
        Resource("daily", smart: true);
        Word("사과", "korean", A);
        Word("배", "", A, "daily");
        Word("Brot", "German", A);
        Word("감", "Korean", A);
        Write(db =>
        {
            foreach (var word in new[] { "사과", "배", "Brot" })
                db.VocabularyProgresses.Add(new VocabularyProgress
                {
                    Id = "p-" + word, VocabularyWordId = word, UserId = A, TotalAttempts = 1, MasteryScore = 0.2f,
                    NextReviewDate = DateTime.UtcNow.AddDays(-3),
                });
        });

        (await _resources.EnsureWordsHaveResourceAsync(["사과", "배", "Brot"])).Should().BeTrue();

        ResourcesOf("사과").Should().Equal(Korean);
        ResourcesOf("배").Should().BeEquivalentTo([Korean, "daily"], "a smart list is not a resource of its own");
        ResourcesOf("Brot").Should().Equal(German);
        ResourcesOf("감").Should().BeEmpty("a word the caller did not name is left as it was");
        Read(db => db.LearningResources.Where(resource => resource.Tags == MyWords.Tag).Select(resource => resource.Language).ToList())
            .Should().BeEquivalentTo("Korean", "German");
        (await _progress.GetDueVocabularyAsync(DateTime.UtcNow)).Select(row => row.VocabularyWordId)
            .Should().BeEquivalentTo("사과", "배");
        (await _progress.GetVocabSummaryCountsAsync()).Review.Should().Be(2);
    }

    [Fact]
    public async Task UnlinkingAndDeleting_PutOnlyTheHomelessWordsInMyWords()
    {
        Resource("one");
        Resource("two");
        Resource("deutsch", "German");
        Word("removed", "Korean", A, "one");
        Word("bulk", "Korean", A, "one");
        Word("left", "Korean", A, "one");
        Word("both", "Korean", A, "one", "two");
        Word("Haus", null, A, "deutsch");

        (await _resources.RemoveVocabularyFromResourceAsync("one", "removed")).Should().BeTrue();
        (await _resources.BulkRemoveWordsFromResourceAsync("one", ["bulk"])).Should().BeTrue();
        (await _resources.DeleteResourceAsync(new LearningResource { Id = "one" })).Should().BeGreaterThan(0);
        (await _resources.DeleteResourceAsync(new LearningResource { Id = "deutsch" })).Should().BeGreaterThan(0);

        foreach (var word in new[] { "removed", "bulk", "left" })
            ResourcesOf(word).Should().Equal(Korean);
        ResourcesOf("both").Should().Equal("two");
        ResourcesOf("Haus").Should().Equal([German], "it was studied in a German resource");
    }

    [Fact]
    public async Task ASmartListsRefresh_NeverMovesAWord()
    {
        Resource("daily", smart: true);
        Word("orphan", "Korean", A, "daily");

        (await _resources.BulkRemoveWordsFromResourceAsync("daily", ["orphan"])).Should().BeTrue();

        ResourcesOf("orphan").Should().BeEmpty();
    }

    [Fact]
    public async Task MyWords_StaysWhileItIsAWordsOnlyResource_AndIsMadeAgainAfterwards()
    {
        Resource("one");
        Word("사과", "Korean", A);
        await _resources.EnsureWordsHaveResourceAsync(["사과"]);

        (await _resources.DeleteResourceAsync(new LearningResource { Id = Korean })).Should().Be(0);
        (await _resources.RemoveVocabularyFromResourceAsync(Korean, "사과")).Should().BeFalse();
        (await _resources.RemoveOwnedVocabularyAsync(Korean, "사과", A)).Should().Be(ResourceVocabularyWriteStatus.LastResource);
        (await _resources.CountWordsOnlyInResourceAsync(Korean)).Should().Be(1);
        ResourcesOf("사과").Should().Equal(Korean);

        (await _resources.AddVocabularyToResourceAsync("one", "사과")).Should().BeTrue();
        ResourcesOf("사과").Should().BeEquivalentTo([Korean, "one"], "it is not moved out by itself");
        (await _resources.DeleteResourceAsync(new LearningResource { Id = Korean })).Should().BeGreaterThan(0);
        ResourcesOf("사과").Should().Equal("one");

        (await _resources.RemoveVocabularyFromResourceAsync("one", "사과")).Should().BeTrue();
        ResourcesOf("사과").Should().Equal(Korean);
    }

    [Fact]
    public async Task ADeletedWord_MakesNoList()
    {
        Resource("one");
        Word("사과", "Korean", A, "one");

        (await _resources.DeleteVocabularyWordAsync("사과")).Should().Be(VocabularyWordDeleteResult.Deleted);

        Read(db => db.LearningResources.Select(resource => resource.Id).ToList()).Should().Equal("one");
    }

    [Fact]
    public async Task AChangedLanguage_MovesTheWordToThatLanguagesList()
    {
        Word("Brot", "Korean", A);
        await _resources.EnsureWordsHaveResourceAsync(["Brot"]);

        (await _resources.BulkSetLanguageAsync(["Brot"], "German")).Should().Be(1);

        ResourcesOf("Brot").Should().Equal(German);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AListsLanguage_IsFixed_AndTheRestOfAnEditIsSaved(bool nativeSave)
    {
        Word("사과", "korean", A);
        await _resources.EnsureWordsHaveResourceAsync(["사과"]);
        var list = (await _resources.GetResourceAsync(Korean))!;
        list.Title.Should().Be("My Words (Korean)");

        if (nativeSave)
        {
            var text = Read(db => db.LearningResources.Where(row => row.Id == Korean).Select(row => row.UpdatedAt.ToString()).Single());
            var original = new ResourceContentSnapshot(new ResourceMetadataSnapshot(list.UpdatedAt, list.Title, list.Description,
                list.Tags, text), list.MediaType, list.Language, list.MediaUrl, list.Transcript, list.Translation, list.SourceKind);
            (await _resources.UpdateResourceContentAsync(Korean, A, original, new ResourceContentUpdate("Mine", list.Description,
                list.Tags, list.MediaType, "German", list.MediaUrl, list.Transcript, list.Translation, list.SourceKind)))
                .Should().Be(ResourceMetadataUpdateResult.Success);
        }
        else
        {
            list.Title = "Mine";
            list.Language = "German";
            (await _resources.SaveResourceAsync(list)).Should().Be(Korean);
        }

        var stored = (await _resources.GetResourceAsync(Korean))!;
        (stored.Title, stored.Language).Should().Be(("Mine", "Korean"));
    }

    [Fact]
    public async Task ANewWord_GoesIntoItsResourcesInTheSameWrite_OrIsNotSaved()
    {
        Resource("one");
        Resource("theirs", owner: B);

        (await _resources.SaveWordAsync(new VocabularyWord { Id = "사과", TargetLanguageTerm = "사과", Language = "Korean" }, A, ["one"]))
            .Should().Be(1);
        (await _resources.SaveWordAsync(new VocabularyWord { Id = "배", TargetLanguageTerm = "배", Language = "Korean" }, A, []))
            .Should().Be(1);
        (await _resources.SaveWordAsync(new VocabularyWord { Id = "감", TargetLanguageTerm = "감", Language = "Korean" }, A, ["theirs"]))
            .Should().Be(SentenceStudio.Data.Stores.ILearningResourceAppStore.ResourceGone);
        (await _resources.SaveLearnersVocabularyWordAsync(new VocabularyWord { Id = "감", TargetLanguageTerm = "감" }, A,
            resourceIds: ["deleted"])).Should().Be(VocabularyWordSaveResult.ResourceGone);

        ResourcesOf("사과").Should().Equal("one");
        ResourcesOf("배").Should().Equal(Korean);
        Read(db => db.VocabularyWords.Any(word => word.Id == "감")).Should().BeFalse();
    }

    [Fact]
    public async Task AWordWithoutALanguage_TakesThatOfTheResourceItWasMeantFor()
    {
        Word("Brot", null, A);

        await _resources.EnsureWordsHaveResourceAsync(["Brot"], resourceLanguage: "German");

        ResourcesOf("Brot").Should().Equal(German);
    }

    [Fact]
    public async Task AMerge_LeavesTheKeptWordInAResource()
    {
        Word("keeper", "Korean", A);
        Word("copy", "Korean", A);

        (await _resources.MergeVocabularyWordsWithResultAsync("keeper", ["copy"])).Changed.Should().BeTrue();

        ResourcesOf("keeper").Should().Equal(Korean);
    }

    [Fact]
    public async Task AnotherLearnersWord_IsNeverTouched()
    {
        Word("theirs", "Korean", B);
        Word("nobodys", "Korean", B);
        Write(db => db.VocabularyWords.Where(word => word.Id == "nobodys")
            .ExecuteUpdate(set => set.SetProperty(word => word.UserProfileId, (string?)null)));

        await _resources.EnsureWordsHaveResourceAsync(["theirs", "nobodys"]);

        ResourcesOf("theirs").Should().BeEmpty();
        ResourcesOf("nobodys").Should().BeEmpty();
        Read(db => db.LearningResources.Count()).Should().Be(0);

        await _resources.EnsureWordsHaveResourceAsync(["theirs"], B);
        ResourcesOf("theirs").Should().Equal(SyncIds.MyWords(B, "Korean"));
    }

    [Fact]
    public void AWordFormsNote_NamesTheListTheWordGoesInto()
    {
        MyWords.Choice[] available = [new(Korean, "Mine", "Korean", false), new("deutsch", "Deutsch", "German", false),
            new("new", "New Words", "Korean", true)];

        MyWords.Note(available, ["deutsch"], [], "Korean", "Korean").Should().BeNull();
        MyWords.Note(available, ["new"], [], "korean", "German").Should().Be((false, "Mine"), "a smart list is no choice");
        MyWords.Note(available, [], [], "german", "Korean").Should().Be((false, "My Words (German)"));
        MyWords.Note(available, [], [], "", "Korean").Should().Be((false, "Mine"));
        MyWords.Note(available, [], ["deutsch"], "", "Korean").Should().Be((false, "My Words (German)"), "it leaves a German resource");
        MyWords.Note(available, [], [Korean], "German", "Korean").Should().Be((true, "Mine"));
    }

    [Fact]
    public void TheListsId_IsTheSameOnEveryClient()
    {
        // Written down for the other clients (docs/sync-contract.md): owner U+001F "korean".
        SyncIds.MyWords("learner-a", " Korean ").Should().Be(SyncIds.MyWords("learner-a", "korean"))
            .And.Be("mw:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes("learner-a\u001fkorean")), 0, 16).ToLowerInvariant());
        MyWords.Is(SyncIds.MyWords("learner-a", "Korean")).Should().BeTrue();
        MyWords.Is("sr:abc").Should().BeFalse();
        MyWords.Is(null).Should().BeFalse();
    }
}
