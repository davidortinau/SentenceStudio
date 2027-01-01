using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;
using SentenceStudio.UI.Tests.Activities;
using SentenceStudio.WebUI.Services;
using SentenceStudio.WebUI.Shared;
using IndexPage = SentenceStudio.WebUI.Pages.Index;
using ProfilePage = SentenceStudio.WebUI.Pages.Profile;

namespace SentenceStudio.UI.Tests.Pages;

/// <summary>
/// The Study page's language switch, "Add a language" and the start view of a language with
/// nothing to study (docs/settings-by-language.md), on the page the web and MAUI apps run, with
/// the real repositories on scratch SQLite and two learners. Both learners study Korean and
/// Spanish with English as their own language; only the first is signed in.
/// </summary>
public sealed class StudyLanguageSwitchTests
{
    private const string Owner = ActivityPageFixture.OwnerA;
    private const string Other = ActivityPageFixture.OwnerB;
    private static readonly BlazorLocalizationService Text = new();

    // ---- The shared rules -------------------------------------------------------------------

    [Fact]
    public async Task Rules_ListTheLanguagesStudied_AndOfferTheRestLessTheLearnersOwn()
    {
        await using var fixture = await CreateAsync();
        // The other learner's German content puts German in their switch only.
        await SeedAsync(fixture, Other, "German", resource: true, skill: true, word: true);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var mine = (await StudyLanguageQueries.ForOwnerAsync(db, Owner))!;
        var theirs = (await StudyLanguageQueries.ForOwnerAsync(db, Other))!;

        mine.Current.Should().Be("Korean");
        mine.Studied.Should().Equal("Korean", "Spanish");
        mine.Addable.Should().Equal("French", "German", "Japanese", "Chinese");
        mine.IsMenu.Should().BeTrue();
        mine.Offers("German").Should().BeTrue();
        mine.Offers("English").Should().BeFalse("the learner's own language is not offered");
        theirs.Studied.Should().Equal("Korean", "German", "Spanish");
        (await StudyLanguageQueries.ForOwnerAsync(db, "")).Should().BeNull("an absent owner has no switch");
        (await StudyLanguageQueries.ForOwnerAsync(db, "nobody")).Should().BeNull();
    }

    [Fact]
    public async Task Rules_ALanguageHasContent_ByAResourceOfTheLearnersOwn_ASkillOrAWord_PerLearner()
    {
        await using var fixture = await CreateAsync();
        await SeedAsync(fixture, Other, "German", resource: true, skill: true, word: true);
        await SeedAsync(fixture, Owner, "German", smart: true);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        (await StudyLanguageQueries.HasStudyContentAsync(db, Owner, "Korean")).Should().BeTrue();
        (await StudyLanguageQueries.HasStudyContentAsync(db, Owner, "German")).Should()
            .BeFalse("a smart list does not count, and the other learner's German is theirs");
        (await StudyLanguageQueries.HasStudyContentAsync(db, Other, "German")).Should().BeTrue();

        await SeedAsync(fixture, Owner, "Spanish", skill: true);
        await SeedAsync(fixture, Owner, "French", word: true);
        (await StudyLanguageQueries.HasStudyContentAsync(db, Owner, "spanish")).Should().BeTrue("a skill is something to study");
        (await StudyLanguageQueries.HasStudyContentAsync(db, Owner, "French")).Should().BeTrue("a word is something to study");
        (await StudyLanguageQueries.HasStudyContentAsync(db, Owner, "Japanese")).Should().BeFalse();
    }

    // ---- The switch on the Study page --------------------------------------------------------

    [Fact]
    public async Task TheHeading_IsAMenuOfTheLanguagesStudied_TheCurrentChecked_WithAddALanguage()
    {
        await using var fixture = await CreateAsync();
        var (id, _) = await fixture.Renderer.RenderAsync<IndexPage>();

        Attribute(fixture, id, "study-language-menu", "aria-label").Should().Be($"Korean, {Text["Study_SwitchLanguage"]}");
        Attribute(fixture, id, "study-language-option-korean", "aria-checked").Should().Be("true");
        Attribute(fixture, id, "study-language-option-spanish", "aria-checked").Should().Be("false");
        Attribute(fixture, id, "study-language-option-korean", "role").Should().Be("menuitemradio");
        foreach (var language in new[] { "french", "german", "japanese", "chinese" })
            fixture.Renderer.TryGetAttribute(id, "data-testid", $"study-language-add-{language}", "role", out _)
                .Should().BeTrue(language + " can be added");
        fixture.Renderer.TryGetAttribute(id, "data-testid", "study-language-add-english", "role", out _)
            .Should().BeFalse("English is the learner's own language");
        fixture.Renderer.RenderedText(id).Should().Contain(Text["Study_AddLanguage"]);
    }

    [Fact]
    public async Task TheHeading_WithNoOtherLanguageAndNothingToAdd_IsPlainText()
    {
        await using var fixture = await CreateAsync();
        var (plain, _) = await fixture.Renderer.RenderAsync<StudyLanguageSwitch>(ParameterView.FromDictionary(
            new Dictionary<string, object?> { ["Menu"] = new StudyLanguageMenu("Korean", ["Korean"], []) }));
        var (menu, _) = await fixture.Renderer.RenderAsync<StudyLanguageSwitch>(ParameterView.FromDictionary(
            new Dictionary<string, object?> { ["Menu"] = new StudyLanguageMenu("Korean", ["Korean"], ["German"]), ["Busy"] = true }));

        fixture.Renderer.TryGetAttribute(plain, "id", "study-language-heading", "class", out _).Should().BeTrue();
        fixture.Renderer.TryGetAttribute(plain, "data-testid", "study-language-menu", "id", out _).Should().BeFalse();
        fixture.Renderer.RenderedText(plain).Should().Contain("Korean");
        // A learner of one language can still add another; while a switch is saved the menu waits.
        Attribute(fixture, menu, "study-language-menu", "aria-busy").Should().Be("true");
        Attribute(fixture, menu, "study-language-menu", "disabled").Should().Be("True");
        Attribute(fixture, menu, "study-language-add-german", "role").Should().Be("menuitem");
    }

    [Fact]
    public async Task SwitchingToSpanish_SavesTheSignedInLearnersTargetLanguage_AndShowsSpanishsStartView()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await fixture.Renderer.RenderAsync<IndexPage>();
        Members.Get<bool>(page, "isNewUser").Should().BeFalse("Korean has something to study");

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-language-option-spanish");

        (await TargetOfAsync(fixture, Owner)).Should().Be("Spanish");
        (await TargetOfAsync(fixture, Other)).Should().Be("Korean", "the other learner's profile is untouched");
        Members.Get<string?>(page, "startLanguage").Should().Be("Spanish");
        Members.Get<string?>(page, "languageError").Should().BeNull();
        var text = fixture.Renderer.RenderedText(id);
        text.Should().Contain(string.Format(Text["Dashboard_StartLanguageTitle"], "Spanish"));
        text.Should().Contain(Text["Dashboard_QuickStart"]);
        text.Should().Contain(Text["Dashboard_CreateYourOwn"]);
        Attribute(fixture, id, "study-language-option-spanish", "aria-checked").Should().Be("true", "the switch stays in the start view");
        fixture.Services.GetRequiredService<IAppState>().CurrentUserProfile!.TargetLanguage.Should().Be("Spanish");
    }

    [Fact]
    public async Task ASwitch_TakesAwayTheSmallMountainsWords_WhichAreTheLastLanguages()
    {
        await using var fixture = await CreateAsync();
        await SeedAsync(fixture, Owner, "Korean", resource: true, skill: true, word: true);
        var (_, page) = await fixture.Renderer.RenderAsync<IndexPage>();
        Members.Set(page, "todaysWords", TodaysWords.None);
        Members.Set(page, "todaysSet", TodaysSet.SelfStudy(["korean"]));

        await fixture.Renderer.InvokeAsync(page, "SwitchStudyLanguageAsync", "Spanish");

        Members.Get<TodaysWords?>(page, "todaysWords").Should().BeNull();
        Members.Get<TodaysSet?>(page, "todaysSet").Should().BeNull();
    }

    [Fact]
    public async Task AddingGerman_ThenGoingBackToKorean_LeavesGermanToAddAgain()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await fixture.Renderer.RenderAsync<IndexPage>();

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-language-add-german");

        (await TargetOfAsync(fixture, Owner)).Should().Be("German");
        Members.Get<string?>(page, "startLanguage").Should().Be("German");
        fixture.Renderer.RenderedText(id).Should().Contain(string.Format(Text["Dashboard_StartLanguageTitle"], "German"));
        Attribute(fixture, id, "study-language-option-german", "aria-checked").Should().Be("true");

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-language-option-korean");

        (await TargetOfAsync(fixture, Owner)).Should().Be("Korean");
        Members.Get<bool>(page, "isNewUser").Should().BeFalse();
        var menu = Members.Get<StudyLanguageMenu?>(page, "languageMenu")!;
        menu.Studied.Should().Equal("Korean", "Spanish");
        menu.Addable.Should().Contain("German", "a language chosen and left empty is not one the learner studies");
    }

    [Fact]
    public async Task ASwitchThatIsNotSaved_KeepsTheStoredLanguage_AndSaysSo()
    {
        await using var fixture = await CreateAsync();
        var (id, page) = await fixture.Renderer.RenderAsync<IndexPage>();
        await using (var scope = fixture.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER refuse_profile BEFORE UPDATE ON UserProfile BEGIN SELECT RAISE(ABORT, 'offline'); END;");

        await fixture.Renderer.ClickElementAsync(id, "data-testid", "study-language-option-spanish");

        (await TargetOfAsync(fixture, Owner)).Should().Be("Korean");
        Members.Get<string?>(page, "languageError").Should().Be(Text["Study_LanguageUnavailable"]);
        Members.Get<bool>(page, "isSwitchingLanguage").Should().BeFalse();
        Members.Get<bool>(page, "isNewUser").Should().BeFalse("the Korean page stays");
        fixture.Renderer.ElementTexts(id, "div", "data-testid", value => value == "study-language-error")
            .Should().Contain(Text["Study_LanguageUnavailable"]);
    }

    [Fact]
    public async Task ALanguageTheSwitchDoesNotOffer_IsRefused()
    {
        await using var fixture = await CreateAsync();
        var (_, page) = await fixture.Renderer.RenderAsync<IndexPage>();

        await fixture.Renderer.InvokeAsync(page, "SwitchStudyLanguageAsync", "English");
        await fixture.Renderer.InvokeAsync(page, "SwitchStudyLanguageAsync", "Klingon");

        (await TargetOfAsync(fixture, Owner)).Should().Be("Korean");
        Members.Get<string?>(page, "languageError").Should().Be(Text["Study_LanguageUnavailable"]);
    }

    [Fact]
    public async Task WithNoSignedInLearner_NothingIsSaved()
    {
        await using var fixture = await CreateAsync();
        var (_, page) = await fixture.Renderer.RenderAsync<IndexPage>();
        fixture.Preferences.ActiveId = string.Empty;
        fixture.Services.GetRequiredService<IAppState>().CurrentUserProfile = null;

        await fixture.Renderer.InvokeAsync(page, "SwitchStudyLanguageAsync", "Spanish");

        (await TargetOfAsync(fixture, Owner)).Should().Be("Korean");
        (await TargetOfAsync(fixture, Other)).Should().Be("Korean");
        Members.Get<string?>(page, "languageError").Should().Be(Text["Study_LanguageUnavailable"]);
    }

    // ---- The start view ----------------------------------------------------------------------

    [Fact]
    public async Task ALearnerWithNothingAtAll_KeepsTheWelcome_WithTheSwitchInReach()
    {
        await using var fixture = await CreateAsync(seedKorean: false);
        var (id, page) = await fixture.Renderer.RenderAsync<IndexPage>();

        Members.Get<bool>(page, "isNewUser").Should().BeTrue();
        Members.Get<string?>(page, "startLanguage").Should().BeNull();
        var text = fixture.Renderer.RenderedText(id);
        text.Should().Contain(Text["Dashboard_NewUserTitle"]);
        text.Should().NotContain(string.Format(Text["Dashboard_StartLanguageTitle"], "Korean"));
        fixture.Renderer.TryGetAttribute(id, "data-testid", "study-language-add-german", "role", out _).Should().BeTrue();
    }

    [Fact]
    public async Task ALanguageWithOnlyTheOtherLearnersContent_ShowsTheStartView()
    {
        await using var fixture = await CreateAsync();
        await SeedAsync(fixture, Other, "Spanish", resource: true, skill: true, word: true);
        await SetTargetAsync(fixture, Owner, "Spanish");

        var (_, page) = await fixture.Renderer.RenderAsync<IndexPage>();

        Members.Get<string?>(page, "startLanguage").Should().Be("Spanish");
    }

    [Fact]
    public async Task QuickStartInGerman_MakesTheAiStarterAndGermanBasics_ForTheSignedInLearnerOnly()
    {
        await using var fixture = await CreateAsync();
        await SeedAsync(fixture, Owner, "Korean", skill: true);
        await SetTargetAsync(fixture, Owner, "German");
        fixture.Ai.Respond = type => type == typeof(string) ? "Hallo, Hello\nDanke, Thank you\nhallo, Hi\nWasser, Water" : null;
        var (_, page) = await fixture.Renderer.RenderAsync<IndexPage>();
        Members.Get<string?>(page, "startLanguage").Should().Be("German");

        await fixture.Renderer.InvokeAsync(page, "CreateStarterResourceAsync");

        fixture.Ai.Prompts.Should().ContainSingle().Which.Should().Contain("GetStarterVocabulary");
        var resource = (await fixture.RowsAsync<LearningResource>()).Single(row => row.Language == "German");
        resource.UserProfileId.Should().Be(Owner);
        resource.Tags.Should().Contain("starter");
        var words = (await fixture.RowsAsync<VocabularyWord>()).Where(word => word.Language == "German").ToList();
        words.Select(word => word.TargetLanguageTerm).Should().BeEquivalentTo(["Hallo", "Danke", "Wasser"], "each word once");
        words.Should().OnlyContain(word => word.UserProfileId == Owner);
        (await fixture.RowsAsync<SkillProfile>()).Should().ContainSingle(skill => skill.Language == "German"
            && skill.Title == "German Basics" && skill.UserProfileId == Owner,
            "the Korean skill does not stand in for a German one");
        Members.Get<bool>(page, "isNewUser").Should().BeFalse();
        Members.Get<string?>(page, "startLanguage").Should().BeNull();
        Members.Get<string?>(page, "starterError").Should().BeNull();
        Members.Get<StudyLanguageMenu?>(page, "languageMenu")!.Studied.Should().Contain("German");
    }

    [Fact]
    public async Task QuickStart_WhenTheAiAnswersNothing_SavesNothingAndSaysSo()
    {
        await using var fixture = await CreateAsync();
        await SetTargetAsync(fixture, Owner, "French");
        var (_, page) = await fixture.Renderer.RenderAsync<IndexPage>();

        await fixture.Renderer.InvokeAsync(page, "CreateStarterResourceAsync");

        (await fixture.RowsAsync<LearningResource>()).Should().NotContain(row => row.Language == "French");
        (await fixture.RowsAsync<SkillProfile>()).Should().BeEmpty("a skill would end the start view with nothing to study");
        Members.Get<string?>(page, "starterError").Should().Be(Text["Dashboard_StarterCreateFailed"]);
        Members.Get<string?>(page, "startLanguage").Should().Be("French");
    }

    // ---- Profile ----------------------------------------------------------------------------

    [Fact]
    public async Task Profile_HasNoTargetLanguage_NativeLanguageIsPersonal_AndASaveKeepsTheStoredTarget()
    {
        await using var fixture = await CreateAsync(configure: services =>
            services.AddSingleton<IAuthService>(ThrowingStub<IAuthService>.Create()));
        await SetTargetAsync(fixture, Owner, "Spanish");
        var (id, page) = await fixture.Renderer.RenderAsync<ProfilePage>();

        Members.Get<bool>(page, "isLoading").Should().BeFalse();
        typeof(ProfilePage).GetField("targetLanguage", BindingFlags.Instance | BindingFlags.NonPublic).Should().BeNull();
        var text = fixture.Renderer.RenderedText(id);
        text.Should().NotContain("Target Language");
        text.Should().Contain(Text["Profile_NativeLanguage"]);
        fixture.Renderer.TryGetAttribute(id, "id", "profile-native-language", "data-testid", out _).Should().BeTrue();

        Members.Set(page, "name", "Renamed");
        await fixture.Renderer.InvokeAsync(page, "SaveProfile");

        await using var scope = fixture.Services.CreateAsyncScope();
        var stored = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().UserProfiles
            .AsNoTracking().SingleAsync(profile => profile.Id == Owner);
        stored.Name.Should().Be("Renamed");
        stored.TargetLanguage.Should().Be("Spanish", "the save sends the stored target language");
        stored.TargetLanguages.Should().Be("Korean,Spanish");
        fixture.Toasts.Should().ContainSingle(toast => toast.Type == ToastType.Success);
    }

    // ---- Fixture ----------------------------------------------------------------------------

    private static async Task<ActivityPageFixture> CreateAsync(
        bool seedKorean = true, Action<IServiceCollection>? configure = null)
    {
        DashboardStarterCreationTests.RecordingProgress.Calls.Clear();
        var fixture = await ActivityPageFixture.CreateAsync(services =>
        {
            ActivityPageFixture.WithLearnerScope(services);
            services.AddSingleton(DispatchProxy.Create<IProgressService, DashboardStarterCreationTests.RecordingProgress>());
            services.AddSingleton<IAppState, AppState>();
            services.AddSingleton<ISearchQueryParser, SearchQueryParser>();
            configure?.Invoke(services);
        });
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.UserProfiles.ExecuteUpdateAsync(set => set.SetProperty(p => p.TargetLanguages, "Korean,Spanish"));
        }
        if (seedKorean)
        {
            await fixture.SeedResourceAsync(Owner, ("물", "water"));
            await fixture.SeedResourceAsync(Other, ("밥", "rice"));
        }
        return fixture;
    }

    private static async Task SeedAsync(ActivityPageFixture fixture, string owner, string language,
        bool resource = false, bool skill = false, bool word = false, bool smart = false)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var now = DateTime.UtcNow;
        if (resource || smart)
            db.LearningResources.Add(new LearningResource
            {
                Id = Guid.NewGuid().ToString(), Title = $"{language} list", MediaType = "Vocabulary List",
                Language = language, UserProfileId = owner, IsSmartResource = smart, CreatedAt = now, UpdatedAt = now,
            });
        if (skill)
            db.SkillProfiles.Add(new SkillProfile
            {
                Id = Guid.NewGuid().ToString(), Title = $"{language} skill", Language = language,
                UserProfileId = owner, CreatedAt = now, UpdatedAt = now,
            });
        if (word)
            db.VocabularyWords.Add(new VocabularyWord
            {
                Id = Guid.NewGuid().ToString(), TargetLanguageTerm = $"{language}-{owner}", NativeLanguageTerm = "word",
                Language = language, UserProfileId = owner, CreatedAt = now, UpdatedAt = now,
            });
        await db.SaveChangesAsync();
    }

    private static async Task SetTargetAsync(ActivityPageFixture fixture, string owner, string language)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().UserProfiles
            .Where(p => p.Id == owner)
            .ExecuteUpdateAsync(set => set.SetProperty(p => p.TargetLanguage, language));
    }

    private static async Task<string?> TargetOfAsync(ActivityPageFixture fixture, string owner)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().UserProfiles
            .AsNoTracking().Where(p => p.Id == owner).Select(p => p.TargetLanguage).SingleAsync();
    }

    private static string? Attribute(ActivityPageFixture fixture, int id, string testId, string attribute)
    {
        fixture.Renderer.TryGetAttribute(id, "data-testid", testId, attribute, out var found)
            .Should().BeTrue($"the page has {testId}");
        return found;
    }
}
