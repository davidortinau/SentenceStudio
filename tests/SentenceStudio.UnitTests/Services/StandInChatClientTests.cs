using System.ComponentModel;
using FluentAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Contracts.Coach.Intent;
using SentenceStudio.Services;

namespace SentenceStudio.UnitTests.Services;

/// <summary>
/// The session stack's stand-in AI: recognisable text, a valid instance of whatever type a
/// structured call asks for (through MEAI's own schema, not per-type JSON), and refused outside
/// Development.
/// </summary>
public sealed class StandInChatClientTests
{
    private readonly IChatClient _client = new StandInChatClient();

    [Fact]
    public async Task APlainRequest_GetsTheMarkedReply()
    {
        var response = await _client.GetResponseAsync("Hello Sam");

        response.Text.Should().StartWith(StandInChatClient.Marker);
        response.FinishReason.Should().Be(ChatFinishReason.Stop);
    }

    [Fact]
    public async Task AStructuredRequest_GetsAValidInstanceOfTheType()
    {
        var response = await _client.GetResponseAsync<Sample>("Give me a sample");

        var sample = response.Result;
        sample.Title.Should().Be(StandInChatClient.StringValue);
        sample.Nickname.Should().BeNull();
        sample.Count.Should().Be(1, "the schema's minimum is respected");
        sample.Mood.Should().Be(SampleMood.Calm, "the first enum value is used");
        sample.Tags.Should().BeEmpty();
        sample.Child.Should().NotBeNull();
        sample.Child.Name.Should().Be(StandInChatClient.StringValue);
        sample.Short.Should().HaveLength(3, "the schema's maxLength is respected");
    }

    [Fact]
    public async Task ATranslateSentenceRequest_GetsASentenceForEachOfTheFirstTwoPromptTerms()
    {
        const string prompt = "Generate 5 sentences.\n- 안녕하세요 = hello\n- 감사합니다 = thank you\n- 물 = water\n";

        var response = await _client.GetResponseAsync<SentenceStudio.Shared.Models.TranslationResponse>(prompt);

        response.Result.Sentences.Should().HaveCount(2);
        response.Result.Sentences[0].SentenceText.Should().Be("안녕하세요");
        response.Result.Sentences[0].RecommendedTranslation.Should().Be("hello");
        response.Result.Sentences[0].TranslationVocabulary.Should().Equal("안녕하세요");
        response.Result.Sentences[1].SentenceText.Should().Be("감사합니다");
    }

    [Fact]
    public async Task AListRequest_GetsAnEmptyList()
    {
        var response = await _client.GetResponseAsync<List<SampleChild>>("Give me some");

        response.Result.Should().BeEmpty();
    }

    [Fact]
    public async Task SamsTurnIntent_ParsesAndCarriesTheMarkedMessage()
    {
        var response = await _client.GetResponseAsync<CoachTurnIntent>("Hi Sam");

        var intent = response.Result;
        intent.Kind.Should().Be(CoachIntentKind.NoChange);
        intent.CoachMessage.Should().StartWith(StandInChatClient.Marker);
        intent.ConstraintDelta.Should().BeNull();
        intent.PedagogicalAnswer.Should().BeNull();
        intent.EvidenceReferences.Should().BeEmpty();
    }

    [Fact]
    public async Task Streaming_GivesTheSameText()
    {
        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in _client.GetStreamingResponseAsync("Hello"))
            updates.Add(update);

        updates.ToChatResponse().Text.Should().Be(StandInChatClient.ReplyText);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    [InlineData("")]
    public void TheSettingAbsentOrOff_MeansTheRealClient(string? value)
    {
        AiClientRegistration.UseStandIn(Configuration(value), "Development").Should().BeFalse();
        AiClientRegistration.UseStandIn(Configuration(value), "Production").Should().BeFalse();
    }

    [Fact]
    public void TheSettingOnInDevelopment_MeansTheStandIn()
    {
        AiClientRegistration.UseStandIn(Configuration("true"), "Development").Should().BeTrue();
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void TheSettingOnOutsideDevelopment_Throws(string environment)
    {
        var act = () => AiClientRegistration.UseStandIn(Configuration("true"), environment);

        act.Should().Throw<InvalidOperationException>().WithMessage($"*{AiClientRegistration.StandInSettingKey}*");
    }

    [Fact]
    public void AddStandInChatClients_RegistersEveryTier()
    {
        using var provider = new ServiceCollection().AddStandInChatClients().BuildServiceProvider();

        provider.GetRequiredService<IChatClient>().Should().BeOfType<StandInChatClient>();
        provider.GetRequiredKeyedService<IChatClient>(AiTier.Fast.ToKey()).Should().BeOfType<StandInChatClient>();
        provider.GetRequiredKeyedService<IChatClient>(AiTier.Reasoning.ToKey()).Should().BeOfType<StandInChatClient>();
    }

    private static IConfiguration Configuration(string? value) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [AiClientRegistration.StandInSettingKey] = value })
            .Build();

    public enum SampleMood { Calm, Busy }

    public sealed class Sample
    {
        [Description("A title.")] public string Title { get; set; } = string.Empty;
        public string? Nickname { get; set; }
        [System.ComponentModel.DataAnnotations.Range(1, 10)] public int Count { get; set; }
        public SampleMood Mood { get; set; } = SampleMood.Busy;
        public List<string> Tags { get; set; } = ["x"];
        public SampleChild Child { get; set; } = null!;
        [System.ComponentModel.DataAnnotations.MaxLength(3)] public string Short { get; set; } = string.Empty;
    }

    public sealed class SampleChild
    {
        public string Name { get; set; } = string.Empty;
    }
}
