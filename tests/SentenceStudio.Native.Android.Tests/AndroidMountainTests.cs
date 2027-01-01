using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>The mountain's state on Android, and its sorting, run as code; the order, the layers and the lens have tests of their own.</summary>
public sealed class AndroidMountainTests
{
    private static MountainWord Word(string id, string? source, bool known = false, int attempts = 0) =>
        new(id, "단어" + id, "word " + id, source, known, new DateTime(2026, 1, 1), attempts > 0 ? new DateTime(2026, 2, 1) : null, attempts);

    private static AndroidMountain Read(params MountainWord[] words)
    {
        var mountain = new AndroidMountain();
        Assert.True(mountain.Took(mountain.StartRead(), ("a", "Korean"), words));
        return mountain;
    }

    [Fact]
    public void ARefreshKeepsWhatIsLitAndPicked_AndDropsWhatIsGone()
    {
        var mountain = Read(Word("1", "drama"), Word("2", "drama"), Word("3", null));
        mountain.Toggle(WordSources.Unsorted);
        mountain.Pick(mountain.Shown!.IndexOf("3"));
        mountain.Took(mountain.StartRead(), ("a", "Korean"), [Word("0", "drama"), Word("1", "drama"), Word("2", "drama"), Word("3", null)]);
        Assert.Equal((WordSources.Unsorted, "3"), (mountain.Lit, mountain.PickedId));
        Assert.Equal("3", mountain.Shown!.Words[mountain.Picked].Id);

        mountain.Took(mountain.StartRead(), ("a", "Korean"), [Word("1", "drama")]);
        Assert.Equal((null, null, -1), (mountain.Lit, mountain.PickedId, mountain.Picked));
    }

    [Fact]
    public void AFailedRead_KeepsThePicture_AndAnOlderReadChangesNothing()
    {
        var mountain = Read(Word("1", "drama"));
        var shown = mountain.Shown;
        mountain.Took(mountain.StartRead(), mountain.Of, null);
        Assert.True(mountain.Failed);
        Assert.Same(shown, mountain.Shown);

        var older = mountain.StartRead();
        var newer = mountain.StartRead();
        Assert.True(mountain.Took(newer, ("a", "Korean"), [Word("1", "drama"), Word("2", "app")]));
        Assert.False(mountain.Took(older, ("a", "Korean"), []));
        Assert.Equal(2, mountain.Shown!.Met);
        Assert.False(mountain.Failed);
    }

    [Fact]
    public void TheSameWordsAgain_AreTheSamePicture()
    {
        var mountain = Read(Word("1", "drama"), Word("2", "app"));
        var shown = mountain.Shown;
        mountain.Took(mountain.StartRead(), ("a", "Korean"), [Word("1", "drama"), Word("2", "app")]);
        Assert.Same(shown, mountain.Shown);
        Assert.Same(mountain.Light, mountain.Light);
    }

    [Fact]
    public void AnotherLanguageOrView_StartsWithNothingLit()
    {
        var mountain = Read(Word("1", "drama"), Word("2", "drama"));
        mountain.Toggle("drama");
        mountain.Took(mountain.StartRead(), ("a", "German"), [Word("9", "drama")]);
        Assert.Null(mountain.Lit);
        mountain.Toggle("drama");
        mountain.Show(AndroidMountainView.Practice);
        Assert.Null(mountain.Lit);
        mountain.Forget();
        Assert.Null(mountain.Shown);
    }

    [Fact]
    public void AScreenReader_GoesFromLitWordToLitWord_AndStopsAtTheEnds()
    {
        // By source: 1 and 2 are dramas (1 known, so first), 3 to 5 not sorted.
        var mountain = Read(Word("1", "drama", known: true), Word("2", "drama"), Word("3", null), Word("4", null), Word("5", null));
        mountain.Toggle("drama");
        Assert.True(mountain.Step(1));
        Assert.Equal("1", mountain.PickedId);
        Assert.True(mountain.Adjust(1));
        Assert.Equal("2", mountain.PickedId);
        // The words above are dimmed: nothing to go to.
        Assert.False(mountain.Adjust(2));
        Assert.False(mountain.Adjust(4));
        Assert.Equal("2", mountain.PickedId);
        Assert.True(mountain.Adjust(0));
        Assert.Equal("1", mountain.PickedId);
        mountain.Toggle("drama");
        Assert.True(mountain.Adjust(4));
        Assert.Equal("5", mountain.PickedId);
    }

    [Fact]
    public void TheDetectorsTheDragCallsByName_AreKeptInRelease()
    {
        var root = typeof(AndroidMountainTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(item => item.Key == "NativeAndroidHeadRoot").Value!;
        var drag = File.ReadAllText(Path.Combine(root, "AndroidMountainPicture.cs"));
        var rules = File.ReadAllText(Path.Combine(root, "proguard-compose-jni.cfg"));
        foreach (var name in new[] { "detectHorizontalDragGestures", "detectDragGestures" })
        {
            Assert.Contains($"\"{name}\"", drag);
            Assert.Contains($" {name}(androidx.compose.ui.input.pointer.PointerInputScope, ", rules);
        }
    }

    [Fact]
    public async Task Sorting_ListsTheResourcesBehindTheWords_AndTheWordsOfNone()
    {
        var store = new SortStore();
        var sort = Sort(store);
        await sort.LoadAsync([Word("1", null), Word("2", null), Word("3", "reading")], default);
        Assert.Equal(["photos"], sort.Resources.Select(item => item.Resource.Id));
        Assert.Equal(1, sort.Resources[0].Words);
        Assert.Equal(["2"], sort.Words.Select(word => word.Id));
        Assert.Equal(["stories"], sort.Targets.Select(item => item.Id));
        Assert.False(sort.IsLoading);
    }

    [Fact]
    public async Task Sorting_SavesTheKind_AndLeavesTheRestOfTheResource()
    {
        var store = new SortStore();
        var sort = Sort(store);
        await sort.LoadAsync([Word("1", null)], default);
        var saved = 0;
        sort.Saved += () => saved++;
        Assert.True(await sort.SetSourceAsync("photos", "drama", default));
        Assert.Equal(1, saved);
        Assert.Equal(new ResourceContentUpdate("Photos", "Busan", "trip", "Image", "Korean", "https://x", "t", "u", "drama"), store.Saved);
        Assert.False(await sort.SetSourceAsync("photos", "nonsense", default));
        store.Result = ResourceMetadataUpdateResult.Conflict;
        Assert.False(await sort.SetSourceAsync("photos", "drama", default));
        Assert.Equal("NativeResources_SaveError", sort.ErrorKey);
        Assert.Equal(1, saved);
    }

    [Fact]
    public async Task Sorting_PutsTheChosenWordsInAResource_AndOnlyForTheSignedInLearner()
    {
        var store = new SortStore();
        var owner = new Owner("a");
        var sort = Sort(store, owner);
        await sort.LoadAsync([Word("2", null)], default);
        Assert.Equal(0, await sort.PutInAsync("stories", default));
        sort.ChooseAll(true);
        Assert.Equal(1, await sort.PutInAsync("stories", default));
        Assert.Equal([("stories", "2")], store.Attached);
        Assert.Equal(0, sort.ChosenCount);

        owner.Id = "b";
        sort.ChooseAll(true);
        Assert.Equal(0, await sort.PutInAsync("stories", default));
        Assert.False(await sort.SetSourceAsync("photos", "drama", default));
        Assert.Single(store.Attached);
    }

    private static AndroidMountainSort Sort(INativeResourceStore store, Owner? owner = null) =>
        new(store, owner ?? new Owner("a"), _ => { }, "a", NullLogger.Instance);

    private sealed class Owner(string id) : IUserScopeProvider
    {
        public string Id { get; set; } = id;
        public string UserProfileId => Id;
        public bool TryGetUserProfileId(out string userProfileId)
        {
            userProfileId = Id;
            return true;
        }
    }

    private sealed class SortStore : INativeResourceStore
    {
        private static readonly DateTime Day = new(2026, 1, 1);
        public ResourceContentUpdate? Saved { get; private set; }
        public ResourceMetadataUpdateResult Result { get; set; } = ResourceMetadataUpdateResult.Success;
        public List<(string, string)> Attached { get; } = [];

        private static NativeResourceItem Item(string id, string type, bool smart = false) =>
            new(id, id, null, null, type, "Korean", smart, Day, Day);

        private static NativeVocabularyEntry Entry(string id, params NativeVocabularyResource[] resources) => new(id, id, id,
            LexicalUnitType.Word, null, null, "Korean", Day, Day, "Basic", LearningStatus.Unknown, false, resources);

        public Task<IReadOnlyList<NativeResourceItem>> ListAsync(string owner, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<NativeResourceItem>>([Item("photos", "Image"), Item("stories", "Article"), Item("empty", "Image"), Item("smart", "Image", true)]);

        public Task<NativeVocabularyCatalog> ListOwnedVocabularyAsync(string owner, CancellationToken cancellationToken) =>
            Task.FromResult(new NativeVocabularyCatalog(true,
            [
                Entry("1", new NativeVocabularyResource("photos", "photos", "Korean", false) { MediaType = "Image" }),
                Entry("2", new NativeVocabularyResource("smart", "smart", "Korean", true)),
                Entry("3", new NativeVocabularyResource("stories", "stories", "Korean", false) { MediaType = "Article" }),
            ], []));

        public Task<NativeResourceDetail?> GetAsync(string owner, string resourceId, CancellationToken cancellationToken)
        {
            var metadata = new ResourceMetadataSnapshot(Day, "Photos", "Busan", "trip");
            return Task.FromResult<NativeResourceDetail?>(new(resourceId, "Photos", "Busan", "trip", "Image", "Korean", "https://x", false,
                Day, Day, true, null, true, null, 1, metadata)
            {
                OriginalContent = new(metadata, "Image", "Korean", "https://x", "t", "u", null),
            });
        }

        public Task<ResourceMetadataUpdateResult> SaveMetadataAsync(string owner, string resourceId, ResourceMetadataSnapshot original,
            string title, string? description, string? tags, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ResourceMetadataUpdateResult> SaveContentAsync(string owner, string resourceId, ResourceContentSnapshot original,
            ResourceContentUpdate content, CancellationToken cancellationToken)
        {
            Saved = content;
            return Task.FromResult(Result);
        }

        public Task<NativeResourceMutationResult> AttachVocabularyAsync(string owner, string resourceId, string wordId, string language,
            CancellationToken cancellationToken)
        {
            Attached.Add((resourceId, wordId));
            return Task.FromResult(NativeResourceMutationResult.Success);
        }
    }
}
