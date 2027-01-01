using System.Xml.Linq;
using FluentAssertions;
using SentenceStudio.Services;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.UnitTests.Services;

public sealed class StartWordsTests
{
    private static string Root()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "Directory.Build.targets")))
            folder = folder.Parent;
        return folder?.FullName ?? throw new DirectoryNotFoundException("The repository root was not found.");
    }

    [Fact]
    public void A_list_nobody_reviewed_does_not_ship()
    {
        foreach (var list in StartWords.All.Where(list => !list.Reviewed))
        {
            StartWords.For(list.Language, list.ExplainedIn, showUnreviewed: false).Should().BeNull();
            StartWords.For(list.Language, list.ExplainedIn, showUnreviewed: true).Should().BeSameAs(list);
        }

        // Only Debug turns the lists on by itself, and no script or workflow does.
        var targets = XDocument.Load(Path.Combine(Root(), "Directory.Build.targets"));
        targets.Descendants("ShowUnreviewedStartWords").Should().ContainSingle()
            .Which.Attribute("Condition")!.Value.Should().Contain("'$(Configuration)' == 'Debug'");
        targets.Descendants("RuntimeHostConfigurationOption").Should().ContainSingle()
            .Which.Attribute("Include")!.Value.Should().Be(StartWords.ShowUnreviewedSwitch);
        targets.Descendants("Error").Should().ContainSingle();
        // An Android app is a Library to MSBuild.
        targets.Descendants("IsStartWordsApp").Should().ContainSingle()
            .Which.Attribute("Condition")!.Value.Should().Contain("'$(OutputType)' == 'Exe'").And.Contain("'$(AndroidApplication)' == 'true'");
        targets.Descendants("Target").Should().ContainSingle()
            .Which.Attribute("Condition")!.Value.Should().Contain("'$(IsStartWordsApp)' == 'true'");
        var folders = new[] { "scripts", Path.Combine(".github", "workflows") }.Select(folder => Path.Combine(Root(), folder));
        folders.SelectMany(folder => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            .Where(file => Path.GetExtension(file) is ".sh" or ".yml" or ".py")
            .Where(file => File.ReadAllText(file).Contains("ShowUnreviewedStartWords")).Should().BeEmpty();
    }

    [Fact]
    public void The_words_to_tap_are_whole_and_each_is_there_once()
    {
        var korean = StartWords.For("Korean", "English", showUnreviewed: true)!;
        korean.Words.Should().HaveCount(41).And.OnlyHaveUniqueItems(word => word.Term);
        korean.Groups.Select(group => (group.Source, group.Words.Count)).Should()
            .Equal((WordSources.Drama, 13), (WordSources.Class, 12), (WordSources.App, 12), (WordSources.Audio, 4));
        korean.Words.Should().OnlyContain(word => word.Term.Trim() == word.Term && word.Meaning != "" && word.Lemma != "");
        // The reviewed starter words are all among them.
        StarterPack.ForLanguage("Korean")!.Select(word => word.TargetLanguageTerm).Should().BeSubsetOf(korean.Words.Select(word => word.Term));
        StartWords.For("German", "English", true).Should().BeNull();
        StartWords.For("Korean", "French", true).Should().BeNull("the meanings are English");
        foreach (var key in korean.Groups.Select(group => group.TitleKey).Concat(StartWords.Places.Select(StartWords.ResourceTextKey)))
            SentenceStudio.LocalizationManager.Instance.GetString(key).Should().NotBe(key);
    }

    [Fact]
    public void The_tapped_words_make_a_mountain_of_rings_by_source()
    {
        var mountain = StartWords.Mountain(StartWords.For("Korean", "English", true)!, ["물", "왜", "같이", "gone"]);
        mountain.Sources.Select(source => (source.Source, source.Met, source.Known)).Should()
            .Equal((WordSources.Drama, 2, 0), (WordSources.App, 1, 0));
    }

    [Theory]
    [InlineData("Jamie", "x@example.test", "Jamie")]
    [InlineData(null, "jamie.lee@example.test", "jamie.lee")]
    [InlineData("Jamie@Example.test", "jamie@example.test", "jamie")]
    [InlineData(" ", "nobody", "nobody")]
    public void The_name_is_the_accounts_or_what_stands_before_the_at(string? account, string email, string name) =>
        StartDefaults.NameFor(account, email).Should().Be(name);

    [Theory]
    [InlineData("English", "ko-KR", "English", "en")]
    [InlineData("Korean", "en-US", "Korean", "ko")]
    [InlineData("French", "ko-KR", "English", "ko")]
    [InlineData("French", "pt-BR", "English", "en")]
    public void The_apps_language_is_the_chosen_one_when_it_has_it(string explainIn, string device, string stored, string culture)
    {
        StartDefaults.DisplayLanguage(explainIn).Should().Be(stored);
        StartDefaults.InterfaceCulture(explainIn, device).Should().Be(culture);
    }

    [Fact]
    public void A_draft_comes_back_as_it_was_and_one_it_cannot_read_is_none()
    {
        var draft = StartDraft.New("Korean", "English") with { Tapped = ["물"], LanguagesChosen = true };
        StartDraft.FromStored(draft.ToStored()).Should().BeEquivalentTo(draft);
        foreach (var stored in new[] { null, "", "{", "null", "[]", "{\"version\":1}",
                     (draft with { Version = 2 }).ToStored(), (draft with { Learning = "Klingon" }).ToStored() })
            StartDraft.FromStored(stored).Should().BeNull();
    }
}

public sealed class StartMountainTests
{
    private static readonly StartWordList List = StartWords.For("Korean", "English", showUnreviewed: true)!;

    [Fact]
    public void A_tapped_word_falls_into_the_next_place_and_nothing_else_moves()
    {
        var mountain = new StartMountain();
        mountain.Show(List, ["물", "왜"], 300, 200).Should().OnlyContain(dot => !dot.Falls, "they were tapped before this visit");
        var tapped = new List<string> { "물", "왜" };
        var before = mountain.Show(List, tapped, 300, 200);
        foreach (var word in List.Words.Select(word => word.Term).Except(tapped).ToArray())
        {
            tapped.Add(word);
            var after = mountain.Show(List, tapped, 300, 200);
            after[^1].Should().Match<StartDot>(dot => dot.Term == word && dot.Falls);
            after.Take(2).Should().OnlyContain(dot => !dot.Falls);
            after.SkipLast(1).Select(dot => dot.Point).Should().Equal(before.Select(dot => dot.Point));
            mountain.Show(List, tapped, 300, 200).Should().Equal(after, "drawing it again changes nothing");
            before = after;
        }
        before.Select(dot => dot.Point).Should().OnlyHaveUniqueItems().And.HaveCount(41);

        // One taken back leaves a gap, which the next word fills.
        var gap = before[5].Point;
        tapped.RemoveAt(5);
        mountain.Show(List, tapped, 300, 200).Select(dot => dot.Point).Should().Equal(before.Where(dot => dot.Point != gap).Select(dot => dot.Point));
        tapped.Add(before[5].Term);
        mountain.Show(List, tapped, 300, 200)[^1].Point.Should().Be(gap);
    }

    [Fact]
    public void The_first_screens_mountain_is_the_same_every_time_and_stays_in_its_room()
    {
        var picture = StartPicture.For(600, 300, 14);
        picture.Select(layer => layer.Tone).Distinct().Should().HaveCount(4);
        picture.SelectMany(layer => layer.Circles.Chunk(3)).Should().OnlyContain(dot => dot[0] >= dot[2] && dot[0] <= 600 - dot[2] && dot[1] >= dot[2] && dot[1] <= 300 - dot[2]);
        picture.Should().BeEquivalentTo(StartPicture.For(600, 300, 14));
        StartPicture.For(3, 300, 14).Should().BeEmpty();
        StartPicture.For(0, 0, 0).Should().BeEmpty("a client can ask before its page has a size");
    }
}
