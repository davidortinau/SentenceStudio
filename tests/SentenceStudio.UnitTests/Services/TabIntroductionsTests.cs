using FluentAssertions;
using Moq;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;
using SentenceStudio.Services.Starting;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UnitTests.Services;

public sealed class TabIntroductionsTests
{
    private static string English(string key) =>
        SentenceStudio.LocalizationManager.Instance.GetString(key, new System.Globalization.CultureInfo("en"));

    private static IUserProfileStore Learner(DateTime createdAt, params (string, string, string?)[] settings)
    {
        var store = new Mock<IUserProfileStore>();
        store.Setup(profiles => profiles.GetByIdAsync("me", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserProfile { Id = "me", CreatedAt = createdAt });
        store.Setup(profiles => profiles.GetLanguageSettingsAsync("me", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LearnerSettingsOverview("English", "Korean", ["Korean"], "English", 15, new LearnerSettingValues(settings)));
        return store.Object;
    }

    [Fact]
    public async Task Only_accounts_made_since_the_release_get_them()
    {
        (await TabIntroductions.OpenAsync(Learner(StartDefaults.NewAccountsFrom.AddTicks(-1)), "me")).Should().BeEmpty();
        (await TabIntroductions.OpenAsync(Learner(DateTime.MinValue), "me")).Should().BeEmpty();
        (await TabIntroductions.OpenAsync(Learner(StartDefaults.NewAccountsFrom), null)).Should().BeEmpty();
        (await TabIntroductions.OpenAsync(Learner(StartDefaults.NewAccountsFrom), "me"))
            .Should().BeEquivalentTo([IntroducedTab.Study, IntroducedTab.Library, IntroducedTab.Sam], "no level was guessed here");
        (await TabIntroductions.OpenAsync(Learner(StartDefaults.NewAccountsFrom, ("Korean", LearnerSettings.CurrentLevel, "cefr:A1"),
                ("", LearnerSettings.IntroStudy, "true")), "me"))
            .Should().BeEquivalentTo([IntroducedTab.Library, IntroducedTab.Settings, IntroducedTab.Sam]);
    }

    [Fact]
    public async Task A_page_opened_while_Got_it_is_stored_does_not_bring_the_card_back()
    {
        var stored = new TaskCompletionSource<bool>();
        var store = Mock.Get(Learner(StartDefaults.NewAccountsFrom));
        store.Setup(profiles => profiles.SetLanguageSettingAsync("me", LearnerSettings.AllLanguages, LearnerSettings.IntroStudy, LearnerSettings.Yes, It.IsAny<CancellationToken>()))
            .Returns(stored.Task);
        var gotIt = TabIntroductions.GotItAsync(store.Object, "me", IntroducedTab.Study);
        (await TabIntroductions.OpenAsync(store.Object, "me")).Should().BeEquivalentTo([IntroducedTab.Library, IntroducedTab.Sam]);

        // It could not be stored, and is there again.
        stored.SetResult(false);
        (await gotIt).Should().BeFalse();
        (await TabIntroductions.OpenAsync(store.Object, "me")).Should().Contain(IntroducedTab.Study);
    }

    [Fact]
    public void The_cards_say_what_the_pictures_say()
    {
        Mountain Words(int count, string? source) => Mountain.BySource(Enumerable.Range(0, count)
            .Select(at => new MountainWord($"w{at}", "", "", source, false, null, null, 0)).ToList());
        TabIntroductions.Card(IntroducedTab.Settings, English).Body.Should()
            .Be("15 minutes a day, and level A1. They’re both in Languages, whenever you want to change them.");
        TabIntroductions.Card(IntroducedTab.Library, English, Words(12, WordSources.Class)).Should().Be(new TabIntroduction(IntroducedTab.Library,
            "Your first 12 words", "Each dot is a word you tapped, grouped by where you met it. Tap one to try it. Quick add brings in more.", "Got it"));
        TabIntroductions.Card(IntroducedTab.Library, English, Words(1, WordSources.List)).Title.Should().Be("Your first word");
        TabIntroductions.Card(IntroducedTab.Library, English, Words(20, WordSources.List)).Body.Should().NotContain("tapped");
        TabIntroductions.Card(IntroducedTab.Library, English).Title.Should().Be("Your mountain");
        TabIntroductions.Card(IntroducedTab.Study, English).Title.Should().Be("This is Study");
        TabIntroductions.Card(IntroducedTab.Sam, English).Title.Should().Be("Sam can see what you’re studying");
    }

    [Fact]
    public void Every_step_of_the_start_has_its_words()
    {
        StartState At(StartStep step, int tapped = 0, StartProblem problem = StartProblem.None, bool signedIn = false) =>
            new(step, "Korean", "English", null, Enumerable.Range(0, tapped).Select(at => $"{at}").ToArray(), signedIn, false, problem, WordCount: tapped);
        StartText.Screen(At(StartStep.Open), English).Second.Should().Be("Sign in or create an account");
        StartText.Screen(At(StartStep.Open, signedIn: true), English).Second.Should().BeNull();
        StartText.Screen(At(StartStep.Account, 12), English).Title.Should().Be("Keep your 12 words");
        StartText.Screen(At(StartStep.Account, 1), English).Title.Should().Be("Keep your word");
        StartText.Screen(At(StartStep.Account), English).Should().Match<StartScreenText>(text => text.Title == "Keep your mountain" && text.Note == null);
        StartText.Screen(At(StartStep.Question, 12), English).Title.Should().Be("Add these 12 words to your mountain?");
        StartText.Screen(At(StartStep.Question, 1), English).Title.Should().Be("Add this word to your mountain?");
        StartText.Screen(At(StartStep.Checking, 2, StartProblem.Offline), English).Main.Should().Be("Try again");
        StartText.Screen(At(StartStep.Saving, 0, StartProblem.NoStarterWords), English).Second.Should().Be("Go on");
        StartText.Screen(At(StartStep.Saving), English).Main.Should().BeNull();
        StartText.Count(0, English).Should().Be("0 words");
        StartText.Count(1, English).Should().Be("1 word");
        StartText.Count(2810, English).Should().Be("2,810 words");
    }
}
