using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;
using SentenceStudio.Services.Theme;
using SentenceStudio.Shared.Models;
using SentenceStudio.UI.Tests.Activities;
using SentenceStudio.WebUI.Pages;
using SentenceStudio.WebUI.Services;
using SentenceStudio.WebUI.Shared;
using LibraryPage = SentenceStudio.WebUI.Pages.Library;

namespace SentenceStudio.UI.Tests.Library;

/// <summary>The Library page and the mountain on the web and MAUI, over real repositories with two learners.</summary>
public sealed class MountainPageTests
{
    private const string Owner = ActivityPageFixture.OwnerA;
    private const string Other = ActivityPageFixture.OwnerB;

    [Fact]
    public async Task TheLibrary_ListsItsPlacesWithTheirCounts_AndAddWordComesFirst()
    {
        await using var fixture = await FixtureAsync(services => services.AddSingleton(ThrowingStub<IMinimalPairStore>.Create()));
        await fixture.SeedResourceAsync(Owner, ("하나", "one"), ("둘", "two"));
        await fixture.SeedResourceAsync(Other, ("셋", "three"));
        var (id, _) = await fixture.Renderer.RenderAsync<LibraryPage>();

        Text(fixture, id, "library-here").Should().Be("Your mountain2");
        Text(fixture, id, "library-resources").Should().Be("Resources1");
        Text(fixture, id, "library-vocabulary").Should().Be("Vocabulary2");
        Text(fixture, id, "library-skills").Should().Be("Skills0");
        Text(fixture, id, "library-minimal-pairs").Should().Be("Minimal Pairs", "a count that could not be read is left out");
        Links(fixture, id).Where(link => link.EndsWith("returnTo=%2Flibrary", StringComparison.Ordinal) && !link.StartsWith("/minimal-pairs?", StringComparison.Ordinal))
            .Take(6).Should().Equal("/vocabulary/edit/0?returnTo=%2Flibrary", "/resources/add?returnTo=%2Flibrary", "/skills/add?returnTo=%2Flibrary",
                "/minimal-pairs/create?returnTo=%2Flibrary", "/import-content?returnTo=%2Flibrary", "/media-import?returnTo=%2Flibrary");
    }

    [Fact]
    public async Task TheLibrarysIntroduction_StandsOnTheList_AndOnTheMountainOnlyWhenNotSeenThere()
    {
        await using var fixture = await FixtureAsync(services => services.AddSingleton(ThrowingStub<IMinimalPairStore>.Create()));
        await fixture.SeedResourceAsync(Owner, ("하나", "one"), ("둘", "two"));
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            (await db.UserProfiles.SingleAsync(row => row.Id == Owner)).CreatedAt = SentenceStudio.Services.Starting.StartDefaults.NewAccountsFrom.AddDays(1);
            await db.SaveChangesAsync();
        }
        // Study's small mountain leads straight to the page on a phone.
        await RefreshAsync(fixture);
        var (first, _) = await fixture.Renderer.RenderAsync<LibraryMountain>();
        fixture.Renderer.Everything(first).Should().Contain("intro-library");

        var (id, _) = await fixture.Renderer.RenderAsync<LibraryPage>();
        var page = fixture.Renderer.Everything(id);
        var beside = (await MountainAsync(fixture)).Id;
        fixture.Renderer.Everything(beside).Should().NotContain("intro-library", "the mountain beside the list shares the list's card");
        page.Should().Contain("Your first 2 words");
        page.IndexOf("intro-library", StringComparison.Ordinal).Should().BeLessThan(page.IndexOf("library-list", StringComparison.Ordinal));
        var (after, _) = await fixture.Renderer.RenderAsync<LibraryMountain>();
        fixture.Renderer.Everything(after).Should().NotContain("intro-library", "it was seen on the list");

        var card = fixture.Renderer.FindComponent(id, component => component is TabIntro)!;
        await fixture.Renderer.InvokeAsync(card, "GotItAsync");

        fixture.Renderer.Everything((await fixture.Renderer.RenderAsync<LibraryPage>()).Item1).Should().NotContain("intro-library");
    }

    [Fact]
    public async Task APickedWord_HasItsCard_TheButtonsGoToItsNeighbours_AndCloseEndsIt()
    {
        await using var fixture = await FixtureAsync();
        var (_, words) = await fixture.SeedResourceAsync(Owner, ("하나", "one"), ("둘", "two"), ("셋", "three"));
        await PracticeAsync(fixture, words[0].Id, known: true);
        var (id, page) = await MountainAsync(fixture);
        var board = fixture.Services.GetRequiredService<MountainBoard>();

        // The known word is the first at the bottom.
        await page.WordPicked(0);
        Text(fixture, id, "mountain-card").Should().Contain("하나").And.Contain("Known").And.Contain("Word list");
        Has(fixture, id, "mountain-practice").Should().BeFalse("practicing a known word could only unmark it");
        Attribute(fixture, id, "mountain-open", "href").Should().Be($"/vocabulary/edit/{words[0].Id}?returnTo=%2Flibrary");
        Attribute(fixture, id, "mountain-picture", "aria-valuenow").Should().Be("1");
        Attribute(fixture, id, "mountain-picture", "aria-valuetext").Should().StartWith("하나, one. Known.");

        await fixture.Renderer.ClickElementAsync(id, "id", "mountain-next");
        var next = board.PickedId!;
        Attribute(fixture, id, "mountain-practice", "href").Should().Be($"/vocab-quiz?FocusVocabularyIds={next}&returnTo=%2Flibrary",
            "a named word and no plan item is a quiz outside the plan");
        await page.Key("previous");
        board.PickedId.Should().Be(words[0].Id);
        await page.Key("close");
        board.PickedId.Should().BeNull();
        Has(fixture, id, "mountain-card").Should().BeFalse();
    }

    [Fact]
    public async Task TheWordsPlaces_AreSentOnce_AndLightingSendsOnlyTheStyle()
    {
        await using var fixture = await FixtureAsync();
        await fixture.SeedResourceAsync(Owner, ("하나", "one"), ("둘", "two"), ("셋", "three"));
        var (id, _) = await MountainAsync(fixture);
        var browser = (Browser)fixture.Services.GetRequiredService<IJSRuntime>();
        var show = browser.Calls.Where(call => call.Name == "show").Should().ContainSingle().Subject;
        ((byte[])show.Args[0]!).Should().HaveCount(3 * 8, "two 32-bit numbers for each word");
        ((byte[])show.Args[1]!).Should().HaveCount(3);

        await fixture.Renderer.ClickElementAsync(id, "id", "mountain-source-list");

        browser.Calls.Count(call => call.Name == "show").Should().Be(1);
        browser.Calls.Count(call => call.Name == "style").Should().Be(1);
        fixture.Renderer.RenderedText(id).Should().Contain("Word list. 3 words met, 0 known.");
        Uri.UnescapeDataString(Attribute(fixture, id, "mountain-list", "href")!).Should().Be("/vocabulary?q=language:Korean source:list&returnTo=/library");
    }

    [Fact]
    public async Task ByPractice_BringsBackOnlyWordsPracticedAndNotKnown()
    {
        await using var fixture = await FixtureAsync();
        var (_, words) = await fixture.SeedResourceAsync(Owner, ("하나", "one"), ("둘", "two"), ("셋", "three"));
        await PracticeAsync(fixture, words[0].Id, known: true);
        await PracticeAsync(fixture, words[1].Id, known: false);
        var (id, _) = await MountainAsync(fixture);

        await fixture.Renderer.ClickElementAsync(id, "id", "mountain-by-practice");

        Text(fixture, id, "mountain-bring-back").Should().Be("Bring 1 old one back up");
        Attribute(fixture, id, "mountain-bring-back", "href").Should().Be($"/vocab-quiz?FocusVocabularyIds={words[1].Id}&returnTo=%2Flibrary");
        Text(fixture, id, "mountain-not-known").Should().Be("Not known2");
    }

    [Fact]
    public async Task WithoutWords_ItSaysHowItStarts_AndAFailedReadSaysSo_KeepingTheLastPicture()
    {
        var words = new Words();
        await using var fixture = await FixtureAsync(services => services.AddSingleton<IMountainWordStore>(words));
        var (id, _) = await MountainAsync(fixture);
        fixture.Renderer.RenderedText(id).Should().Contain("Your mountain starts with your first word.");

        words.Failing = true;
        await RefreshAsync(fixture);
        fixture.Renderer.RenderedText(id).Should().Contain("Your words could not be read again.");

        (words.Failing, words.All) = (false, [new("w", "말", "word", null, false, null, null, 0)]);
        await RefreshAsync(fixture);
        words.Failing = true;
        await RefreshAsync(fixture);
        Text(fixture, id, "mountain-source-unsorted").Should().Be("Not sorted1", "what was read before stays");
    }

    [Fact]
    public async Task AReadThatFailsLater_SaysSo_AndOffersToTryAgain_WithoutAnotherRender()
    {
        // As a database does it: the page has drawn the waiting before the failure comes.
        var words = new Words { Failing = true, Waits = new TaskCompletionSource() };
        await using var fixture = await FixtureAsync(services => services.AddSingleton<IMountainWordStore>(words));
        var (id, _) = await fixture.Renderer.RenderAsync<YourMountain>();
        var read = RefreshAsync(fixture);
        words.Waits.SetResult();
        await read;

        fixture.Renderer.RenderedText(id).Should().Contain("Your words could not be read.");
        fixture.Renderer.TryGetAttribute(id, "data-testid", "mountain-retry", "class", out _).Should().BeTrue();
    }

    [Fact]
    public async Task WhenTheWordsAreNotToBeShown_TheirPictureIsTakenAway()
    {
        await using var fixture = await FixtureAsync();
        await fixture.SeedResourceAsync(Owner, ("하나", "one"));
        var (id, _) = await MountainAsync(fixture);
        var browser = (Browser)fixture.Services.GetRequiredService<IJSRuntime>();
        browser.Calls.Count(call => call.Name == "show").Should().Be(1);

        fixture.Preferences.ActiveId = Other;
        var board = fixture.Services.GetRequiredService<MountainBoard>();
        await fixture.Renderer.Dispatcher.InvokeAsync(() => board.Show(MountainView.Practice));
        browser.Calls.Count(call => call.Name == "clear").Should().Be(1, "the last learner's dots do not stay while the next one's are read");

        fixture.Preferences.ActiveId = Owner;
        await fixture.Renderer.Dispatcher.InvokeAsync(() => board.Show(MountainView.Source));
        browser.Calls.Count(call => call.Name == "show").Should().Be(2, "the same words are drawn again after that");
    }

    [Fact]
    public async Task ASourceThatCouldNotBeSaved_IsNotLeftInTheList_AndCanBeTriedAgain()
    {
        await using var fixture = await FixtureAsync();
        var (other, _) = await fixture.SeedResourceAsync(Owner, ("하나", "one"));
        await SetTypeAsync(fixture, other.Id, "Other");
        var (id, _) = await fixture.Renderer.RenderAsync<LibraryNotSorted>();
        await WriteAsync(fixture, async db => (await db.LearningResources.SingleAsync(resource => resource.Id == other.Id)).UserProfileId = Other);

        await fixture.Renderer.TypeIntoAsync(id, $"not-sorted-source-{other.Id}", "class", "onchange");

        fixture.Toasts.Should().ContainSingle(toast => toast.Type == ToastType.Error);
        fixture.Renderer.WrittenValues.Should().Contain(string.Empty, "the list shows what is stored, so the same choice is a change again");
    }

    [Fact]
    public async Task AnotherLearner_SeesNothingOfTheLastOnes()
    {
        await using var fixture = await FixtureAsync();
        await fixture.SeedResourceAsync(Owner, ("하나", "one"));
        var (_, theirs) = await fixture.SeedResourceAsync(Other, ("셋", "three"));
        var board = fixture.Services.GetRequiredService<MountainBoard>();
        await board.RefreshAsync();
        board.Pick(0);

        var app = fixture.Services.GetRequiredService<IAppState>();
        app.CurrentUserProfile = new UserProfile { Id = Owner, TargetLanguage = "Korean" };
        await board.RefreshAsync();
        board.Mountain.Should().NotBeNull();
        app.CurrentUserProfile = new UserProfile { Id = Owner, TargetLanguage = "German" };
        board.Mountain.Should().BeNull("another language is studied now, and its words are not read yet");

        fixture.Preferences.ActiveId = Other;
        board.Mountain.Should().BeNull("these are the last learner's words, before the next read too");
        await board.RefreshAsync();
        board.PickedId.Should().BeNull();
        board.Mountain!.Words.Select(word => word.Id).Should().Equal(theirs[0].Id);

        fixture.Preferences.ActiveId = string.Empty;
        await board.RefreshAsync();
        board.Mountain.Should().BeNull();
    }

    [Fact]
    public async Task AResourceThatIsNotSorted_TakesTheChosenSource_AndWordsInNoneArePutInOne()
    {
        await using var fixture = await FixtureAsync();
        var (other, words) = await fixture.SeedResourceAsync(Owner, ("하나", "one"));
        await SetTypeAsync(fixture, other.Id, "Other");
        var loose = await AddLooseAsync(fixture, Owner, "둘", "two");
        var (theirs, _) = await fixture.SeedResourceAsync(Other, ("셋", "three"));
        await SetTypeAsync(fixture, theirs.Id, "Other");
        var board = fixture.Services.GetRequiredService<MountainBoard>();
        var (id, _) = await fixture.Renderer.RenderAsync<LibraryNotSorted>();

        Has(fixture, id, $"not-sorted-source-{theirs.Id}").Should().BeFalse();
        await fixture.Renderer.ChangeElementAsync(id, $"not-sorted-source-{other.Id}", "class");
        board.BySource!.Words.Single(word => word.Id == words[0].Id).Source.Should().Be(WordSources.Class);
        Has(fixture, id, $"not-sorted-source-{other.Id}").Should().BeTrue("a row stays where it was until the page is left");

        await fixture.Renderer.ChangeElementAsync(id, "not-sorted-all", true);
        await fixture.Renderer.ChangeElementAsync(id, "not-sorted-target", other.Id);
        await fixture.Renderer.ClickElementAsync(id, "id", "not-sorted-put");
        board.BySource!.Words.Single(word => word.Id == loose).Source.Should().Be(WordSources.Class);
        fixture.Toasts.Should().ContainSingle().Which.Text.Should().Be("1 word is in Fixture resource now.");
        (await fixture.RowsAsync<LearningResource>()).Single(row => row.Id == theirs.Id).SourceKind.Should().BeNull();
    }

    [Theory]
    [InlineData("/library/mountain", "/library/mountain")]
    [InlineData("/library?a=b", "/library?a=b")]
    [InlineData(null, "/usual")]
    [InlineData("", "/usual")]
    [InlineData("library", "/usual")]
    [InlineData("//evil.example", "/usual")]
    [InlineData("/\\evil.example", "/usual")]
    [InlineData("/\n/evil.example", "/usual")]
    [InlineData("https://evil.example", "/usual")]
    public void APageGoesBack_OnlyToAPageOfThisApp(string? named, string expected) => ReturnTo.Or(named, "/usual").Should().Be(expected);

    [Fact]
    public void ThePlacesOfTheNavigation_HoldTheOldOnes_AndASecondTapGoesToTheRoot()
    {
        var navigation = new Coach.TestNavigationManager();
        using var memory = new NavigationMemoryService(navigation);
        foreach (var (path, section) in new[]
        {
            ("/", "study"), ("/activity-log", "study"), ("/writing", "study"), ("/library", "library"), ("/library/mountain", "library"),
            ("/vocabulary/edit/1", "library"), ("/minimal-pairs", "library"), ("/skills", "library"), ("/import-content", "library"), ("/media-import", "library"),
            ("/resources", "library"), ("/profile", "settings"), ("/feedback", "settings"), ("/settings", "settings"),
        })
        {
            navigation.GoTo(path);
            memory.GetCurrentSection().Should().Be(section, path);
        }
        navigation.GoTo("/resources/edit/7");
        memory.GetSectionRoute("library").Should().Be("/library", "the Library is open already");
        navigation.GoTo("/settings");
        memory.GetSectionRoute("library").Should().Be("/resources/edit/7", "coming back goes where it was left");

        navigation.GoTo("/reading?resourceId=1");
        navigation.GoTo("/vocab-quiz?FocusVocabularyIds=w&returnTo=%2Flibrary");
        navigation.GoTo("/library");
        memory.GetSectionRoute("study").Should().Be("/reading?resourceId=1", "a page that was a visit from elsewhere is not where Study was left");
        foreach (var page in new[] { "/minimal-pairs?returnTo=%2Flibrary", "/vocabulary?q=source%3Adrama&returnTo=%2Flibrary%2Fmountain" })
        {
            navigation.GoTo(page);
            navigation.GoTo("/settings");
            memory.GetSectionRoute("library").Should().Be(page, "opened from the Library, it is where the Library was left");
        }
    }

    [Fact]
    public async Task ANewWord_FromTheLibrary_ComesBackToIt()
    {
        await using var fixture = await FixtureAsync(services => services.AddSingleton<StreamHistoryRepository>());
        var (_, page) = await fixture.Renderer.RenderAsync<VocabularyWordEdit>(ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(VocabularyWordEdit.Id)] = "0",
        }));
        Members.Set(page, nameof(VocabularyWordEdit.ReturnToUrl), ReturnTo.Library);
        Members.Set(page, "targetLanguageTerm", "새");
        Members.Set(page, "nativeLanguageTerm", "bird");
        await fixture.Renderer.InvokeAsync(page, "SaveWord");

        fixture.Navigation.Visited.Should().Equal("/library");
        (await fixture.RowsAsync<VocabularyWord>()).Should().ContainSingle(word => word.UserProfileId == Owner);
    }

    [Fact]
    public async Task WordsByLevel_AreOfferedWhereThereIsAList_AddedOnce_AndThenSaidToBeThere()
    {
        await using var fixture = await FixtureAsync(services =>
        {
            services.AddSingleton(ThrowingStub<IMinimalPairStore>.Create());
            services.AddSingleton<SentenceStudio.Services.Starting.IStartStore, StartRepository>();
        });
        await fixture.SeedResourceAsync(Owner, ("가게", "my corner shop"));
        await SetLanguagesAsync(fixture, "German");
        var (without, _) = await fixture.Renderer.RenderAsync<LibraryPage>();
        fixture.Renderer.Everything(without).Should().NotContain("library-levels");

        await SetLanguagesAsync(fixture, "English");
        var (library, _) = await fixture.Renderer.RenderAsync<LibraryPage>();
        Links(fixture, library).Should().Contain("/library/levels?returnTo=%2Flibrary");

        var (id, page) = await fixture.Renderer.RenderAsync<LibraryLevels>();
        fixture.Renderer.Everything(id).Should().Contain("Add 881 words").And.Contain("CC BY-SA 2.0 KR");
        await fixture.Renderer.InvokeAsync(page, "AddAsync");
        fixture.Navigation.Visited.Should().Equal("/library");
        var words = await fixture.RowsAsync<VocabularyWord>();
        words.Should().HaveCount(881).And.OnlyContain(word => word.UserProfileId == Owner);
        words.Should().ContainSingle(word => word.NativeLanguageTerm == "my corner shop");

        var (again, _) = await fixture.Renderer.RenderAsync<LibraryLevels>();
        fixture.Renderer.Everything(again).Should().Contain("Level 1, Added").And.Contain("Add 1,928 words");
    }

    [Fact]
    public async Task WordsByLevel_ThatCouldNotBeSaved_SayThat_AndCanBeTriedAgain()
    {
        var store = new LevelsStore { IsAway = true };
        await using var fixture = await FixtureAsync(services => services.AddSingleton<SentenceStudio.Services.Starting.IStartStore>(store));
        await SetLanguagesAsync(fixture, "English");
        var (id, _) = await fixture.Renderer.RenderAsync<LibraryLevels>();
        fixture.Renderer.Everything(id).Should().Contain("levels-failed").And.NotContain("levels-add");

        store.IsAway = false;
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "levels-retry");
        fixture.Renderer.Everything(id).Should().Contain("levels-add").And.NotContain("levels-failed");
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "levels-add");
        fixture.Renderer.Everything(id).Should().Contain("The words weren\u2019t added. Try again.").And.Contain("levels-add");
        fixture.Navigation.Visited.Should().BeEmpty();
    }

    /// <summary>Nothing is added yet, and a save fails.</summary>
    private sealed class LevelsStore : SentenceStudio.Services.Starting.IStartStore
    {
        public bool IsAway { get; set; }

        public Task<SentenceStudio.Services.Starting.StartAccount?> LookAsync(string owner, IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Not asked on this page.");

        public Task<IReadOnlySet<int>> AddedLevelsAsync(string owner, string language, CancellationToken cancellationToken = default) =>
            IsAway ? throw new InvalidOperationException("The database is away.") : Task.FromResult<IReadOnlySet<int>>(new HashSet<int>());

        public Task SaveAsync(SentenceStudio.Services.Starting.StartSave save, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("The database is away.");
    }

    private static async Task SetLanguagesAsync(ActivityPageFixture fixture, string native)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var profile = await db.UserProfiles.SingleAsync(row => row.Id == Owner);
        (profile.NativeLanguage, profile.TargetLanguage) = (native, "Korean");
        await db.SaveChangesAsync();
    }

    // ---- Fixture ----

    private static async Task<ActivityPageFixture> FixtureAsync(Action<IServiceCollection>? more = null)
    {
        var fixture = await ActivityPageFixture.CreateAsync(services =>
        {
            ActivityPageFixture.WithLearnerScope(services);
            services.AddSingleton<IThemePreferenceStore, Settings.SettingsPageFixture.NothingStored>();
            services.AddSingleton<ThemeService>();
            services.AddSingleton<IJSRuntime>(new Browser());
            more?.Invoke(services);
        });
        fixture.Services.GetRequiredService<BlazorLocalizationService>().SetCulture("en");
        return fixture;
    }

    private static async Task<(int Id, MountainPicture Picture)> MountainAsync(ActivityPageFixture fixture)
    {
        await RefreshAsync(fixture);
        var (id, _) = await fixture.Renderer.RenderAsync<YourMountain>();
        var picture = fixture.Renderer.FindComponent(id, component => component is MountainPicture) as MountainPicture;
        if (picture is not null)
            await picture.Resized(400, 300);
        fixture.Renderer.Unhandled.Should().BeEmpty();
        return (id, picture!);
    }

    private static Task RefreshAsync(ActivityPageFixture fixture) =>
        fixture.Renderer.Dispatcher.InvokeAsync(() => fixture.Services.GetRequiredService<MountainBoard>().RefreshAsync());

    private static async Task PracticeAsync(ActivityPageFixture fixture, string wordId, bool known) => await WriteAsync(fixture, db =>
    {
        db.VocabularyProgresses.Add(new VocabularyProgress
        {
            Id = Guid.NewGuid().ToString(), VocabularyWordId = wordId, UserId = Owner, TotalAttempts = 2, LastPracticedAt = DateTime.UtcNow.AddDays(-3),
            VerificationState = known ? VerificationStatus.Confirmed : VerificationStatus.None,
        });
        return Task.CompletedTask;
    });

    private static Task SetTypeAsync(ActivityPageFixture fixture, string resourceId, string type) => WriteAsync(fixture, async db =>
        (await db.LearningResources.SingleAsync(resource => resource.Id == resourceId)).MediaType = type);

    private static async Task<string> AddLooseAsync(ActivityPageFixture fixture, string owner, string term, string meaning)
    {
        var word = new VocabularyWord { Id = Guid.NewGuid().ToString(), TargetLanguageTerm = term, NativeLanguageTerm = meaning, Language = "Korean", UserProfileId = owner };
        await WriteAsync(fixture, db =>
        {
            db.VocabularyWords.Add(word);
            return Task.CompletedTask;
        });
        return word.Id;
    }

    private static async Task WriteAsync(ActivityPageFixture fixture, Func<ApplicationDbContext, Task> write)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await write(db);
        await db.SaveChangesAsync();
    }

    private static bool Has(ActivityPageFixture fixture, int id, string element) => fixture.Renderer.TryGetAttribute(id, "id", element, "id", out _);

    private static string? Attribute(ActivityPageFixture fixture, int id, string element, string attribute) =>
        fixture.Renderer.TryGetAttribute(id, "id", element, attribute, out var found) ? found : null;

    private static string Text(ActivityPageFixture fixture, int id, string element) => string.Join(' ',
        new[] { "a", "span", "button", "div" }.SelectMany(name => fixture.Renderer.ElementTexts(id, name, "id", value => value == element)).First()
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static List<string> Links(ActivityPageFixture fixture, int id)
    {
        var links = new List<string>();
        fixture.Renderer.ElementTexts(id, "a", "href", link =>
        {
            links.Add(link);
            return false;
        });
        return links;
    }

    private sealed class Words : IMountainWordStore
    {
        public bool Failing { get; set; }
        public TaskCompletionSource? Waits { get; set; }
        public IReadOnlyList<MountainWord> All { get; set; } = [];

        public async Task<IReadOnlyList<MountainWord>> GetMountainWordsAsync(string userProfileId, CancellationToken cancellationToken = default)
        {
            if (Waits is not null)
                await Waits.Task;
            return Failing ? throw new InvalidOperationException("no database") : All;
        }
    }

#pragma warning disable BL0016 // A fake of the runtime itself.
    /// <summary>A browser that takes every call and keeps what it was sent.</summary>
    private sealed class Browser : IJSRuntime, IJSObjectReference
    {
        public List<(string Name, object?[] Args)> Calls { get; } = [];

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            Calls.Add((identifier, args ?? []));
            return ValueTask.FromResult(identifier is "import" or "create" ? (TValue)(object)this : default!);
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
#pragma warning restore BL0016
}
