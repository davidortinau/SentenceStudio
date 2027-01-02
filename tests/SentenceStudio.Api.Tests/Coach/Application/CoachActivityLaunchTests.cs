using FluentAssertions;
using SentenceStudio.Api.Coach.Agents;
using SentenceStudio.Api.Coach.Application;
using SentenceStudio.Contracts.Coach;
using SentenceStudio.Contracts.Coach.Intent;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Api.Tests.Coach.Application;

/// <summary>
/// "Start a conversation in German about getting directions" from the dashboard opens that
/// conversation (Captain, 2026-11-17). The server checks every part of what the model asked for
/// and passes on only what it could check; it opens by itself only when the learner said start.
/// </summary>
public class CoachActivityLaunchTests
{
    [Fact]
    public async Task A_german_directions_conversation_opens_with_its_language_and_scenario()
    {
        using var harness = new CoachApplicationHarness();
        var sessionId = await harness.StartSessionAsync();
        harness.Coach.NextResult = Launch(new CoachActivityLaunchIntent
        {
            Activity = "Conversation", Language = "german", Scenario = "getting directions"
        });

        var result = await SubmitAsync(harness, sessionId, "Start a conversation in German about getting directions");

        var launch = result.Value!.ActivityLaunch!;
        launch.Activity.Should().Be(CoachActivityKind.Conversation);
        launch.Language.Should().Be("German");
        launch.ScenarioId.Should().Be("scn:asking-for-directions");
        launch.ScenarioName.Should().Be("Asking for Directions");
        launch.AutoStart.Should().BeTrue("the learner said start");
    }

    [Fact]
    public async Task A_launch_the_learner_did_not_ask_for_never_opens_by_itself()
    {
        using var harness = new CoachApplicationHarness();
        var sessionId = await harness.StartSessionAsync();
        harness.Coach.NextResult = Launch(new CoachActivityLaunchIntent { Activity = "Reading" });

        var result = await SubmitAsync(harness, sessionId, "What could I practise next?");

        result.Value!.ActivityLaunch!.AutoStart.Should().BeFalse("the model offered it; the learner did not ask");
    }

    [Fact]
    public async Task Unchecked_parts_are_dropped_not_passed_on()
    {
        using var harness = new CoachApplicationHarness();
        var sessionId = await harness.StartSessionAsync();
        harness.Coach.NextResult = Launch(new CoachActivityLaunchIntent
        {
            Activity = "Reading", Language = "Klingon", ResourceId = "someone-elses", SkillId = "not-mine",
            Scenario = "directions"
        });

        var result = await SubmitAsync(harness, sessionId, "start a reading activity");

        var launch = result.Value!.ActivityLaunch!;
        launch.Language.Should().BeNull();
        launch.ResourceIds.Should().BeEmpty();
        launch.SkillId.Should().BeNull();
        launch.ScenarioId.Should().BeNull("only a conversation takes a scenario");
    }

    [Fact]
    public async Task An_activity_the_app_does_not_have_opens_nothing()
    {
        using var harness = new CoachApplicationHarness();
        var sessionId = await harness.StartSessionAsync();
        harness.Coach.NextResult = Launch(new CoachActivityLaunchIntent { Activity = "Karaoke" });

        var result = await SubmitAsync(harness, sessionId, "start karaoke");

        result.Value!.ActivityLaunch.Should().BeNull();
    }

    [Fact]
    public async Task A_question_never_opens_by_itself_and_a_native_language_is_dropped()
    {
        using var harness = new CoachApplicationHarness();
        var sessionId = await harness.StartSessionAsync();
        harness.Coach.NextResult = Launch(new CoachActivityLaunchIntent { Activity = "Conversation", Language = "English" });

        var result = await SubmitAsync(harness, sessionId, "Do I have any conversation scenarios?");

        result.Value!.ActivityLaunch!.AutoStart.Should().BeFalse("a question is not a request to start");
        result.Value.ActivityLaunch.Language.Should().BeNull("practising in your own language teaches nothing");
    }

    [Fact]
    public async Task An_owned_resource_is_kept()
    {
        using var harness = new CoachApplicationHarness();
        harness.ValidationData.OwnedResourceIds.Add("res-1");
        var sessionId = await harness.StartSessionAsync();
        harness.Coach.NextResult = Launch(new CoachActivityLaunchIntent { Activity = "Cloze", ResourceId = "res-1" });

        var result = await SubmitAsync(harness, sessionId, "open a cloze on this resource");

        result.Value!.ActivityLaunch!.ResourceIds.Should().Equal("res-1");
    }

    [Theory]
    [InlineData("getting directions", "Asking for Directions")]
    [InlineData("ordering coffee at a cafe", "Ordering Coffee")]
    [InlineData("주말 계획", "Weekend Plans")]
    [InlineData("talking about the weather", null)]
    [InlineData("a hot oatmeal breakfast", null)]
    [InlineData("주말에 뭐 할지", "Weekend Plans")]
    [InlineData("길어서 힘든 대화", null)]
    public void A_scenario_is_matched_from_the_learners_words(string words, string? expected)
    {
        BuiltInConversationScenarios.Match(words)?.Name.Should().Be(expected);
        if (expected is null)
            BuiltInConversationScenarios.Match(words).Should().BeNull();
    }

    [Fact]
    public void The_built_in_scenarios_are_the_ones_every_client_seeds()
    {
        var source = File.ReadAllText(FindSource("src/SentenceStudio.AppLib/Services/ScenarioService.cs"));
        foreach (var entry in BuiltInConversationScenarios.All)
            source.Should().Contain($"Name = \"{entry.Name}\"", "the server and the clients must name the same built-ins");
    }

    [Theory]
    [InlineData("Conversation", CoachActivityKind.Conversation)]
    [InlineData("vocab quiz", CoachActivityKind.VocabularyQuiz)]
    [InlineData("Describe a scene", CoachActivityKind.Scene)]
    [InlineData("How do you say", CoachActivityKind.HowDoYouSay)]
    [InlineData("", null)]
    public void Activity_names_parse_to_the_closed_set(string name, CoachActivityKind? expected) =>
        CoachSessionService.ParseActivity(name).Should().Be(expected);

    [Fact]
    public void Sam_can_open_every_activity_with_a_tile()
    {
        var opened = Activities().Select(CoachActivityRoutes.Route).ToHashSet();
        StudyBoardRules.Tiles.Select(tile => tile.Route).Should().BeSubsetOf(opened);
        // The plan's own types open one of those tiles.
        Enum.GetValues<PlanActivityType>().Select(StudyBoardRules.TileRoute).Should().BeSubsetOf(opened);
    }

    [Fact]
    public void Sam_is_told_the_name_of_every_activity_and_it_is_understood()
    {
        var told = typeof(CoachActivityLaunchIntent).GetProperty(nameof(CoachActivityLaunchIntent.Activity))!
            .GetCustomAttributes(typeof(System.ComponentModel.DescriptionAttribute), false)
            .Cast<System.ComponentModel.DescriptionAttribute>().Single().Description;
        var korean = Texts("AppResources.ko.resx");
        foreach (var tile in StudyBoardRules.Tiles)
            told.Should().Contain(korean[tile.LabelKey], "a learner asks by the name on the tile");
        foreach (var activity in Activities())
        {
            System.Text.RegularExpressions.Regex.IsMatch(told, $@"\b{activity}\b").Should().BeTrue($"{activity} has to be named");
            CoachSessionService.ParseActivity(activity.ToString()).Should().Be(activity);
        }
    }

    [Theory]
    [InlineData("AppResources.resx", "start {0}")]
    [InlineData("AppResources.ko.resx", "{0} 시작해줘")]
    public void Asking_to_start_an_activity_by_the_name_on_its_tile_opens_it(string file, string asks)
    {
        var texts = Texts(file);
        foreach (var tile in StudyBoardRules.Tiles)
        {
            var said = string.Format(asks, texts[tile.LabelKey]);
            new CoachWriteAuthority().IsExplicitActivityStart(said).Should().BeTrue(said);
            CoachActivityRoutes.Route(new CoachWriteAuthority().NamedActivity(said) ?? CoachActivityKind.Unknown).Should().Be(tile.Route, said);
        }
    }

    [Theory]
    [InlineData("활용형이 뭐야")]
    [InlineData("이 동사 활용형 알려줘")]
    [InlineData("What is a cloze?")]
    [InlineData("start a conversation about reading")]
    [InlineData("start a vocabulary review activity with words about food")]
    public void A_name_that_is_not_asked_for_or_not_the_only_one_is_left_to_the_model(string said) =>
        new CoachWriteAuthority().NamedActivity(said).Should().BeNull();

    [Theory]
    [InlineData("읽기를 시작했는데 너무 어려워요")]
    [InlineData("읽기 시작하지 마")]
    [InlineData("읽기는 시작하지 말아줘")]
    [InlineData("읽기 안 시작할래")]
    [InlineData("어제 쓰기를 시작했어요")]
    [InlineData("읽기 시작하면 졸려요")]
    [InlineData("쓰기 시작이 어려워요")]
    [InlineData("Starting conjugation drills confuses me")]
    [InlineData("started reading yesterday")]
    [InlineData("Opening the diary is slow")]
    [InlineData("Watching videos, then reading, is hard")]
    [InlineData("don't start reading")]
    public void Talking_about_starting_or_asking_not_to_is_no_request(string said)
    {
        new CoachWriteAuthority().IsExplicitActivityStart(said).Should().BeFalse();
        new CoachWriteAuthority().NamedActivity(said).Should().BeNull();
    }

    [Theory]
    [InlineData("읽기 시작할래", CoachActivityKind.Reading)]
    [InlineData("읽기 시작하자!", CoachActivityKind.Reading)]
    [InlineData("30분 동안 읽기 시작해 주세요", CoachActivityKind.Reading)]
    [InlineData("쓰기 열어줘", CoachActivityKind.Writing)]
    [InlineData("일기 시작하고 싶어요", CoachActivityKind.Diary)]
    [InlineData("영상 시청 틀어 줘", CoachActivityKind.VideoWatching)]
    [InlineData("활용형 시작", CoachActivityKind.Conjugation)]
    [InlineData("Let's start reading", CoachActivityKind.Reading)]
    public void A_request_to_start_is_understood_in_its_usual_forms(string said, CoachActivityKind named) =>
        new CoachWriteAuthority().NamedActivity(said).Should().Be(named);

    [Theory]
    [InlineData("활용형 연습 시작해줘", CoachActivityKind.Conjugation)]
    [InlineData("start conjugation practice", CoachActivityKind.Conjugation)]
    [InlineData("회화 연습 시작해줘", CoachActivityKind.Conversation)]
    public void Practice_after_the_name_is_still_the_activity(string said, CoachActivityKind named) =>
        new CoachWriteAuthority().NamedActivity(said).Should().Be(named);

    [Theory]
    [InlineData("활용형 연습 시작해줘", CoachActivityKind.Conjugation)]
    [InlineData("start a conversation", null)]
    [InlineData("start something", null)]
    public async Task A_named_activity_opens_even_when_the_model_asks_which_one(string said, CoachActivityKind? opens)
    {
        using var harness = new CoachApplicationHarness();
        var sessionId = await harness.StartSessionAsync();
        harness.Coach.NextResult = new()
        {
            Outcome = CoachAgentOutcome.Completed,
            Intent = new() { Kind = CoachIntentKind.AskClarification, ClarifyingQuestion = "Which one?", CoachMessage = "Which one?" }
        };

        var turn = (await SubmitAsync(harness, sessionId, said)).Value!;

        (turn.ActivityLaunch?.Activity).Should().Be(opens);
        string.IsNullOrEmpty(turn.ClarifyingQuestion).Should().Be(opens is not null);
    }

    [Fact]
    public async Task The_model_is_told_which_activity_was_named()
    {
        using var harness = new CoachApplicationHarness();
        var sessionId = await harness.StartSessionAsync();
        harness.Coach.NextResult = Launch(new CoachActivityLaunchIntent { Activity = "Conjugation" });
        await SubmitAsync(harness, sessionId, "활용형 시작해줘");

        CoachInstructions.BuildTurnMessage(harness.Coach.Requests[^1]).Should().Contain("Activity the learner asks to start: Conjugation");
    }

    [Theory]
    [InlineData("watch a video", true)]
    [InlineData("let's watch a video", true)]
    [InlineData("영상 틀어줘", true)]
    [InlineData("play a matching game", true)]
    [InlineData("I watch videos every night", false)]
    [InlineData("what does video mean", false)]
    [InlineData("Can I watch a video?", false)]
    public void Watching_starts_only_when_it_is_asked_for(string said, bool starts) =>
        new CoachWriteAuthority().IsExplicitActivityStart(said).Should().Be(starts);

    [Fact]
    public async Task A_video_is_opened_as_a_video_with_the_resource_named()
    {
        using var harness = new CoachApplicationHarness();
        harness.ValidationData.OwnedResourceIds.Add("video-1");
        var sessionId = await harness.StartSessionAsync();
        harness.Coach.NextResult = Launch(new CoachActivityLaunchIntent { Activity = "VideoWatching", ResourceId = "video-1" });

        var launch = (await SubmitAsync(harness, sessionId, "Watch the kitchen vlog video")).Value!.ActivityLaunch!;

        launch.Activity.Should().Be(CoachActivityKind.VideoWatching);
        launch.ResourceIds.Should().Equal("video-1");
    }

    private static Dictionary<string, string> Texts(string file) =>
        System.Xml.Linq.XDocument.Load(FindSource("src/SentenceStudio.Shared/Resources/Strings/" + file)).Root!.Elements("data")
            .ToDictionary(text => text.Attribute("name")!.Value, text => text.Element("value")!.Value);

    private static IEnumerable<CoachActivityKind> Activities() => Enum.GetValues<CoachActivityKind>().Where(activity => activity != CoachActivityKind.Unknown);

    [Fact]
    public void Every_activity_has_a_route_and_a_title()
    {
        foreach (var activity in Enum.GetValues<CoachActivityKind>().Where(a => a != CoachActivityKind.Unknown))
        {
            CoachActivityRoutes.Route(activity).Should().NotBeNullOrWhiteSpace();
            CoachActivityRoutes.TitleKey(activity).Should().StartWith("Activity_");
        }
    }

    private static CoachAgentTurnResult Launch(CoachActivityLaunchIntent launch) => new()
    {
        Outcome = CoachAgentOutcome.Completed,
        Intent = new CoachTurnIntent
        {
            Kind = CoachIntentKind.GeneralAnswer,
            CoachMessage = "Opening it now.",
            ActivityLaunch = launch
        }
    };

    private static Task<SentenceStudio.Api.Coach.Application.CoachOperationResult<CoachTurnResponse>> SubmitAsync(
        CoachApplicationHarness harness, string sessionId, string text) =>
        harness.Service.SubmitTurnAsync(sessionId, new CoachTurnRequest { InputKind = CoachTurnInputKind.Text, Text = text });

    private static string FindSource(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, relative)))
            dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new FileNotFoundException(relative), relative);
    }
}
