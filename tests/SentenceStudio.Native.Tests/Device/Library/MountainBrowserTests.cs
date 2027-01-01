using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Library;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Native.Features.Vocabulary;
using SentenceStudio.Native.Features.WordMountain;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.Tests.Device.Library;

/// <summary>The Library's mountain without a screen, on real device databases.</summary>
public sealed class MountainBrowserTests : IDisposable
{
    private const string A = DeviceTestDatabase.OwnerA;
    private const string B = DeviceTestDatabase.OwnerB;
    private readonly DeviceTestDatabase _db = new();
    private readonly DeviceUserScopeProvider _scope = new();
    private readonly NativePendingWrites _pending = new NativePendingWrites().UsePersistentStore(new NativeSliceFixture.ScratchPreferences());
    private readonly SwitchedStore _words;
    private readonly DeviceResourceStore _store;
    private readonly ServiceProvider _services;
    private readonly MountainBrowser _mountain;

    public MountainBrowserTests()
    {
        _store = new(_db.Databases, _db.Scope, NullLogger<DeviceResourceStore>.Instance);
        _words = new(new DeviceMountainWordStore(_db.Databases, _db.Scope, NullLogger<DeviceMountainWordStore>.Instance));
        _services = new ServiceCollection().AddSingleton<IMountainWordStore>(_words)
            .AddTransient<IMountainHistoryStore>(_ => _words.Fails ? throw new IOException("no disk")
                : new DeviceMountainWordStore(_db.Databases, _db.Scope, NullLogger<DeviceMountainWordStore>.Instance))
            .AddTransient<IPlanDateContext>(_ => new PlanDateContext(TimeZoneInfo.Utc)).BuildServiceProvider();
        _mountain = new(_services.GetRequiredService<IServiceScopeFactory>(), _store, _scope, _pending, NullLogger<MountainBrowser>.Instance);
        SignIn(A);
    }

    public void Dispose()
    {
        _mountain.Dispose();
        _services.Dispose();
        _db.Dispose();
    }

    private void SignIn(string owner)
    {
        _db.Scope.Owner = owner;
        _scope.SetActiveUser(owner);
    }

    private sealed class SwitchedStore(IMountainWordStore inner) : IMountainWordStore
    {
        public bool Fails { get; set; }

        /// <summary>A read waits for it before it starts.</summary>
        public Task Held { get; set; } = Task.CompletedTask;

        public int Waiting;

        public async Task<IReadOnlyList<MountainWord>> GetMountainWordsAsync(string userProfileId, CancellationToken cancellationToken = default)
        {
            var held = Held;
            Interlocked.Increment(ref Waiting);
            await held;
            return Fails ? throw new IOException("no disk") : await inner.GetMountainWordsAsync(userProfileId, cancellationToken);
        }
    }

    private Task ResourceAsync(string id, string type, string language = "Korean") => _db.ExecAsync(A,
        """
        INSERT INTO "LearningResource" ("Id", "IsSmartResource", "CreatedAt", "UpdatedAt", "UserProfileId", "Title", "Language", "MediaType")
        VALUES (@id, 0, @now, @now, @owner, @id, @language, @type)
        """, ("@id", id), ("@now", DateTime.UtcNow), ("@owner", A), ("@language", language), ("@type", type));

    private async Task WordsAsync(string? resource, params string[] words)
    {
        foreach (var word in words)
        {
            await _db.ExecAsync(A,
                """
                INSERT INTO "VocabularyWord" ("Id", "CreatedAt", "UpdatedAt", "TargetLanguageTerm", "NativeLanguageTerm", "Language", "UserProfileId")
                VALUES (@id, @now, @now, @id, @id, 'Korean', @owner)
                """, ("@id", word), ("@now", DateTime.UtcNow), ("@owner", A));
            if (resource is not null)
                await _db.ExecAsync(A, """INSERT INTO "ResourceVocabularyMapping" ("Id", "ResourceId", "VocabularyWordId") VALUES (@id, @r, @w)""",
                    ("@id", resource + ":" + word), ("@r", resource), ("@w", word));
        }
    }

    private async Task SeedAsync()
    {
        await _db.SeedLearnerAsync(A);
        await ResourceAsync("film", "Video");
        await ResourceAsync("other", "Other");
        await ResourceAsync("picture", "Image");
        await WordsAsync("film", "f1", "f2", "f3");
        await WordsAsync("other", "o1", "o2");
        await WordsAsync("picture", "p1");
        await WordsAsync(null, "alone");
    }

    [Fact]
    public async Task Opening_ReadsOnce_AndAnotherLearnerSeesNothingOfIt()
    {
        await SeedAsync();
        await _db.SeedLearnerAsync(B, "LearnerLed", "b1");

        await _mountain.OpenAsync(A);
        Assert.Equal(7, _mountain.Mountain!.Met);
        _words.Fails = true;
        await _mountain.OpenAsync(A);
        Assert.False(_mountain.HasFailed);
        await _mountain.OpenAsync(B);
        Assert.Equal(7, _mountain.Mountain!.Met);

        _words.Fails = false;
        SignIn(B);
        await _mountain.OpenAsync(B);
        Assert.Equal(["b1"], _mountain.Mountain!.Words.Select(word => word.Id));
    }

    [Fact]
    public async Task ReadingAgain_KeepsThePictureThePickedWordAndWhatIsLit()
    {
        await SeedAsync();
        await _mountain.OpenAsync(A);
        _mountain.LightSource(WordSources.Drama);
        _mountain.Pick(_mountain.Mountain!.IndexOf("f2"));
        var picture = _mountain.Mountain;

        await _mountain.RefreshAsync(A);
        Assert.Same(picture, _mountain.Mountain);
        _words.Fails = true;
        await _mountain.RefreshAsync(A);
        Assert.Same(picture, _mountain.Mountain);
        Assert.False(_mountain.HasFailed);

        _words.Fails = false;
        await WordsAsync("film", "a0");
        await _mountain.RefreshAsync(A);
        Assert.Equal(8, _mountain.Mountain!.Met);
        Assert.Equal("f2", _mountain.PickedWord!.Id);
        Assert.Equal((MountainChoice.Source, WordSources.Drama), (_mountain.Choice, _mountain.Source));
    }

    [Fact]
    public async Task AFailedFirstRead_SaysSo_AndTryingAgainShowsTheWords()
    {
        await SeedAsync();
        _words.Fails = true;
        await _mountain.OpenAsync(A);
        Assert.True(_mountain.HasFailed);
        Assert.Null(_mountain.Mountain);

        _words.Fails = false;
        await _mountain.RefreshAsync(A);
        Assert.False(_mountain.HasFailed);
        Assert.NotNull(_mountain.Mountain);
    }

    [Fact]
    public async Task ASourcesButton_LightsAndPutsOut_AndStepsStayInTheLight()
    {
        await SeedAsync();
        await _mountain.OpenAsync(A);
        _mountain.Pick(_mountain.Mountain!.IndexOf("f1"));
        _mountain.LightSource(null);
        Assert.Null(_mountain.PickedWord);

        _mountain.Step(1);
        Assert.Null(_mountain.PickedWord!.Source);
        _mountain.LightSource(null);
        Assert.Equal(MountainChoice.All, _mountain.Choice);
        _mountain.Show(MountainView.ByPractice);
        _mountain.LightNotKnown();
        Assert.Equal(MountainChoice.NotKnown, _mountain.Choice);
        _mountain.ClosePicked();
        Assert.Null(_mountain.PickedWord);
    }

    [Fact]
    public async Task GivenWords_AreLitBySource_AlsoBeforeTheFirstRead_UntilAllAreShownOrNoneIsLeft()
    {
        await SeedAsync();
        _mountain.Show(MountainView.ByPractice);
        _mountain.LightWords(["f2", "o1", "gone"]);
        await _mountain.OpenAsync(A);
        Assert.Equal((MountainView.BySource, MountainChoice.Words), (_mountain.View, _mountain.Choice));
        Assert.Equal((2, 0), _mountain.Mountain!.Count(_mountain.Light));
        _mountain.Step(1);
        _mountain.Step(1);
        Assert.Contains(_mountain.PickedWord!.Id, new[] { "f2", "o1" });

        // The same words stay lit when a sync brings others.
        await WordsAsync("film", "f9");
        await _mountain.RefreshAsync(A);
        Assert.Equal((2, 0), _mountain.Mountain!.Count(_mountain.Light));
        _mountain.ShowAll();
        Assert.Equal(MountainChoice.All, _mountain.Choice);

        // Again from Study, over another view and a picked word.
        _mountain.Show(MountainView.ByPractice);
        _mountain.Pick(0);
        _mountain.LightWords(["p1"]);
        Assert.Equal((MountainView.BySource, (string?)null), (_mountain.View, _mountain.PickedWord?.Id));
        await _db.ExecAsync(A, "DELETE FROM \"VocabularyWord\" WHERE \"Id\" = 'p1'");
        await _mountain.RefreshAsync(A);
        Assert.Equal(MountainChoice.All, _mountain.Choice);

        _mountain.LightWords(["f1"]);
        _mountain.Reset();
        Assert.Equal(MountainChoice.All, _mountain.Choice);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task GivenWordsTheOlderPictureLacks_WaitForTheReadOnItsWay(bool arrive, bool fails)
    {
        await SeedAsync();
        await _mountain.OpenAsync(A);
        var held = new TaskCompletionSource();
        _words.Held = held.Task;
        var reading = _mountain.RefreshAsync(A);
        _mountain.LightWords(["today"]);
        Assert.Equal(MountainChoice.Words, _mountain.Choice);

        if (arrive)
            await WordsAsync("film", "today");
        _words.Fails = fails;
        held.SetResult();
        await reading;
        Assert.Equal(arrive ? MountainChoice.Words : MountainChoice.All, _mountain.Choice);
        Assert.Equal(arrive ? 1 : _mountain.Mountain!.Met, _mountain.Mountain!.Count(_mountain.Light).Met);
    }

    [Fact]
    public async Task GivenWordsNobodyHas_WithNoReadOnItsWay_LeaveEveryWordLit()
    {
        await SeedAsync();
        await _mountain.OpenAsync(A);
        _mountain.LightWords(["gone"]);
        Assert.Equal(MountainChoice.All, _mountain.Choice);

        // An overtaken read decides nothing; the last one does.
        var held = new TaskCompletionSource();
        _words.Held = held.Task;
        var before = _words.Waiting;
        var first = _mountain.RefreshAsync(A);
        Assert.True(SpinWait.SpinUntil(() => _words.Waiting > before, TimeSpan.FromSeconds(10)));
        _mountain.LightWords(["today"]);
        var next = new TaskCompletionSource();
        _words.Held = next.Task;
        var second = _mountain.RefreshAsync(A);
        held.SetResult();
        await first;
        Assert.Equal(MountainChoice.Words, _mountain.Choice);
        await WordsAsync("film", "today");
        next.SetResult();
        await second;
        Assert.Equal((1, 0), _mountain.Mountain!.Count(_mountain.Light));
    }

    [Fact]
    public async Task OverTime_IsReadOnceForItsWords_AndLeavesTheViewBeforeAsItWas()
    {
        await SeedAsync();
        await _mountain.OpenAsync(A);
        _mountain.LightSource(WordSources.Drama);

        // Every word is of today: not offered yet, with the day it is.
        await _mountain.ShowOverTimeAsync(A);
        Assert.Equal((true, true, false), (_mountain.IsOverTime, _mountain.IsOverTimeLater, _mountain.Player is not null));
        Assert.Equal(DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7), _mountain.OverTimeFrom);

        // A word of an earlier week comes with a sync: the page that is open gets its player.
        await WordsAsync("film", "early");
        await _db.ExecAsync(A, "UPDATE \"VocabularyWord\" SET \"CreatedAt\" = @then WHERE \"Id\" = 'early'", ("@then", DateTime.UtcNow.AddDays(-30)));
        await _mountain.RefreshAsync(A);
        var player = _mountain.Player!;
        Assert.False(_mountain.IsOverTimeLater);
        Assert.Equal((4, 8, _mountain.Mountain!.Known), (player.Week, player.Timeline.Weeks[^1].Met, player.Timeline.Weeks[^1].Known));

        player.Go(1);
        player.Play();
        _mountain.Show(MountainView.BySource);
        Assert.Equal((false, false, MountainChoice.Source), (_mountain.IsOverTime, player.IsPlaying, _mountain.Choice));
        _words.Fails = true;
        await _mountain.ShowOverTimeAsync(A);
        Assert.Same(player, _mountain.Player);
        Assert.False(_mountain.OverTimeFailed);

        // Another language or learner: nothing of the last one.
        _mountain.Reset();
        Assert.Null(_mountain.Player);
        _words.Fails = false;
        await _mountain.RefreshAsync(A);
        Assert.NotNull(_mountain.Player);
        _mountain.LightWords(["f1"]);
        Assert.False(_mountain.IsOverTime);
    }

    [Fact]
    public async Task OverTime_ThatCannotBeRead_SaysSo_AndIsReadOnTryingAgain()
    {
        await SeedAsync();
        await _mountain.OpenAsync(A);
        _words.Fails = true;
        await _mountain.ShowOverTimeAsync(A);
        Assert.True(_mountain.OverTimeFailed);
        Assert.False(_mountain.IsOverTimeLater);
        _words.Fails = false;
        await _mountain.ShowOverTimeAsync(A);
        Assert.Equal((false, true), (_mountain.OverTimeFailed, _mountain.IsOverTimeLater));
    }

    [Fact]
    public async Task Sorting_ListsWhatIsBehindTheWordsNotSorted_AndEachChoiceTakesEffect()
    {
        await SeedAsync();
        await _mountain.OpenAsync(A);
        await _mountain.OpenSortingAsync(A);
        Assert.Equal([("other", 2), ("picture", 1)], _mountain.Unsorted!.Resources.Select(resource => (resource.Id, resource.Words)));
        Assert.Equal(["alone"], _mountain.Unsorted.WithoutResource);
        Assert.Equal(["film", "other", "picture"], _mountain.Targets.Select(target => target.Id));

        await _mountain.SetSourceAsync(A, "other", WordSources.Class);
        Assert.Equal(["picture"], _mountain.Unsorted!.Resources.Select(resource => resource.Id));
        Assert.Equal(2, _mountain.Mountain!.Sources.Single(source => source.Source == WordSources.Class).Met);
        Assert.True(_pending.IsPending(A));
        Assert.Contains(await _db.OutboxAsync(A), change => change.Row == "other" && change.Data.Contains("\"SourceKind\":\"class\"", StringComparison.Ordinal));

        await _mountain.PutInAsync(A, "film");
        Assert.Equal((1, "film"), _mountain.Put);
        Assert.Empty(_mountain.Unsorted!.WithoutResource);
        Assert.Equal(4, _mountain.Mountain!.Sources.Single(source => source.Source == WordSources.Drama).Met);

        await _mountain.SetSourceAsync(A, "gone", WordSources.App);
        Assert.Equal("Mountain_ChangeFailed", _mountain.NoticeKey);
        _mountain.CloseSorting();
        Assert.Null(_mountain.Unsorted);
    }

    [Fact]
    public async Task AChangeThatWasNotSaved_IsStillSaidAfterTheWordsAreReadAgain()
    {
        await SeedAsync();
        await _mountain.OpenAsync(A);
        await _mountain.OpenSortingAsync(A);
        // The only target left does not take the word: it is deleted elsewhere.
        await _db.ExecAsync(A, "DELETE FROM \"VocabularyWord\" WHERE \"Id\" = 'alone'");
        await _mountain.PutInAsync(A, "film");
        Assert.Equal("Mountain_ChangeFailed", _mountain.NoticeKey);
        Assert.Null(_mountain.Put);
        await _mountain.RefreshAsync(A);
        Assert.Equal("Mountain_ChangeFailed", _mountain.NoticeKey);
        Assert.Equal(6, _mountain.Mountain!.Met);
    }

    [Fact]
    public async Task ASave_SaysWhetherItWasSaved_AlsoWhenReadingAgainFails_AndASecondOneMeanwhileIsNone()
    {
        await SeedAsync();
        await _mountain.OpenAsync(A);
        await _mountain.OpenSortingAsync(A);
        Task<bool>? second = null;
        void Twice() => second ??= _mountain.IsSaving ? _mountain.SetSourceAsync(A, "picture", WordSources.App) : null;
        _mountain.Changed += Twice;
        Assert.True(await _mountain.SetSourceAsync(A, "other", WordSources.Class));
        _mountain.Changed -= Twice;
        Assert.False(await second!);
        Assert.Equal(["picture"], _mountain.Unsorted!.Resources.Select(resource => resource.Id));

        _words.Fails = true;
        Assert.True(await _mountain.PutInAsync(A, "film"));
        Assert.Equal((1, "film"), _mountain.Put);
        Assert.False(await _mountain.SetSourceAsync(A, "gone", WordSources.App));
    }

    [Fact]
    public async Task AWordThatDidNotOpen_IsGoneOnlyWhenTheListSaysSo()
    {
        await SeedAsync();
        var preferences = new NativeSliceFixture.ScratchPreferences();
        preferences.Set(ActiveProfile.PreferenceKey, A);
        VocabularyBrowser Vocabulary() => new(_store, _scope, preferences, new ScratchQuizMedia(),
            NullLogger<VocabularyBrowser>.Instance, key => key);
        using var vocabulary = Vocabulary();
        Assert.Null(MountainBrowser.WhyNotOpened(vocabulary, "f1"));
        Assert.True(await vocabulary.OpenAsync(A));
        Assert.False(await vocabulary.OpenWordAsync("gone"));
        Assert.Equal("VocabWordEdit_NotFound", MountainBrowser.WhyNotOpened(vocabulary, "gone"));
        Assert.True(await vocabulary.OpenWordAsync("f1"));
        Assert.Null(MountainBrowser.WhyNotOpened(vocabulary, "f1"));
        // Another word took its place beside the list.
        Assert.Null(MountainBrowser.WhyNotOpened(vocabulary, "gone"));

        // Deleted elsewhere since the list was read.
        vocabulary.CloseWord();
        await _db.ExecAsync(A, "DELETE FROM \"VocabularyWord\" WHERE \"Id\" = 'f2'");
        await vocabulary.OpenWordAsync("f2");
        Assert.Equal("VocabWordEdit_NotFound", MountainBrowser.WhyNotOpened(vocabulary, "f2"));

        using var failing = Vocabulary();
        await _db.ExecAsync(A, "ALTER TABLE \"VocabularyWord\" RENAME TO \"Away\"");
        await failing.OpenAsync(A);
        Assert.False(await failing.OpenWordAsync("f1"));
        Assert.Equal("NativeVocabulary_LoadFailed", MountainBrowser.WhyNotOpened(failing, "f1"));
    }

    [Fact]
    public async Task ALanguageChangedOnAnotherDevice_ShowsItsWords_AndNeverWaitsForTheOldOne()
    {
        await SeedAsync();
        await _mountain.OpenAsync(A);
        _mountain.LightSource(WordSources.Drama);
        await _db.ExecAsync(A, "UPDATE \"UserProfile\" SET \"TargetLanguage\" = 'German' WHERE \"Id\" = @a", ("@a", A));
        await ResourceAsync("buch", "Article", "German");
        await WordsAsync("buch", "das-meer");
        await _db.ExecAsync(A, "UPDATE \"VocabularyWord\" SET \"Language\" = 'German' WHERE \"Id\" = 'das-meer'");

        await _mountain.RefreshAsync(A);
        Assert.Equal(["das-meer"], _mountain.Mountain!.Words.Select(word => word.Id));
        Assert.Equal(MountainChoice.All, _mountain.Choice);
        Assert.False(_mountain.IsLoading);
    }

    [Fact]
    public async Task ManyWordsGoIntoAResourceInOneSave_OnlyTheLearnersOwnOfItsLanguage()
    {
        await SeedAsync();
        await WordsAsync(null, "theirs");
        await _db.ExecAsync(A, "UPDATE \"VocabularyWord\" SET \"UserProfileId\" = @b WHERE \"Id\" = 'theirs'", ("@b", B));
        await ResourceAsync("german", "Video", "German");

        var result = await _store.AttachVocabularyAsync(A, "film", ["alone", "o1", "f1", "theirs", "gone"], default);
        Assert.Equal((2, 3, NativeResourceMutationResult.Success), (result.Added, result.Skipped, result.Result));
        Assert.Single((await _db.OutboxAsync(A)).Where(change => change.Data.Contains("alone", StringComparison.Ordinal)));
        Assert.Equal(0, (await _store.AttachVocabularyAsync(A, "german", ["alone"], default)).Added);
        Assert.Equal(NativeResourceMutationResult.NotFoundOrForbidden, (await _store.AttachVocabularyAsync(B, "film", ["alone"], default)).Result);
    }

    [Fact]
    public async Task WordsGoIntoAResource_ByTheLanguageRuleThatShowsThem_AndTheLeftOutOnesAreSaid()
    {
        await SeedAsync();
        // Shown as Korean, though written otherwise, or only said by My Words.
        await WordsAsync(null, "spaced", "lost");
        await _db.ExecAsync(A, "UPDATE \"VocabularyWord\" SET \"Language\" = ' korean ' WHERE \"Id\" = 'spaced'");
        await _db.ExecAsync(A, "UPDATE \"LearningResource\" SET \"Language\" = 'korean' WHERE \"Id\" = 'film'");
        await _mountain.OpenAsync(A);
        await _mountain.OpenSortingAsync(A);
        Assert.Equal(3, _mountain.Unsorted!.WithoutResource.Count);
        await _db.ExecAsync(A, "DELETE FROM \"VocabularyWord\" WHERE \"Id\" = 'lost'");
        Assert.True(await _mountain.PutInAsync(A, "film"));
        Assert.Equal(((2, "film"), 1), (_mountain.Put!.Value, _mountain.PutSkipped));
    }

    [Fact]
    public void TheListOfWordsNotKnown_HasEveryWordWithoutTheMark()
    {
        var filters = new VocabularyFilterState(null, _ => { });
        filters.ChangeFilter("status", SearchQueryParser.StatusNotKnown, live: true);
        NativeVocabularyEntry Word(string id, bool known) => new(id, id, id, SentenceStudio.Shared.Models.LexicalUnitType.Word, null, null, "Korean",
            DateTime.UtcNow, DateTime.UtcNow, "Basic", known ? SentenceStudio.Shared.Models.LearningStatus.Known : SentenceStudio.Shared.Models.LearningStatus.Unknown, known, []);
        Assert.Equal(["new"], filters.Filter([Word("new", false), Word("old", true)], "added", true).Select(word => word.Id));
    }
}
