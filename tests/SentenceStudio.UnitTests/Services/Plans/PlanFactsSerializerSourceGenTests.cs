using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using FluentAssertions;
using SentenceStudio.Services.Plans;
using Xunit;

namespace SentenceStudio.UnitTests.Services.Plans;

/// <summary>
/// Plan facts use source-generated JSON metadata: NativeAOT has no reflection JSON, and the
/// trimmer removed the DTO constructors when the Shared assembly was not rooted. The stored
/// wire format must stay the same as the earlier reflection output.
/// </summary>
public class PlanFactsSerializerSourceGenTests
{
    private static NarrativeFactsDto SampleNarrative() => new()
    {
        Story = "오늘은 음식 단어를 연습해요.",
        FocusAreas = new List<string> { "food", "verbs" },
        Resources = new List<NarrativeResourceFactsDto>
        {
            new() { Id = "r1", Title = "Market Podcast", MediaType = "Podcast", SelectionReason = "new" },
        },
        VocabInsight = new NarrativeVocabInsightFactsDto
        {
            TotalDue = 12,
            ReviewCount = 9,
            NewCount = 3,
            AverageMastery = 0.42f,
            StrugglingCategories = new List<NarrativeTagInsightFactsDto>
            {
                new() { Tag = "food", WordCount = 4, AverageAccuracy = 0.5f, TotalAttempts = 20 },
            },
            SampleStrugglingWords = new List<string> { "사과" },
            PreviewWords = new List<NarrativePreviewWordFactsDto>
            {
                new() { WordId = "w1", TargetTerm = "사과", NativeTerm = "apple" },
            },
            PatternInsight = "particles",
        },
    };

    [Fact]
    public void Options_UseTheSourceGeneratedContext()
    {
        PlanFactsSerializer.ReadOptions.TypeInfoResolver.Should().BeSameAs(PlanFactsJsonContext.Default);
        PlanFactsSerializer.WriteOptions.TypeInfoResolver.Should().BeSameAs(PlanFactsJsonContext.Default);

        foreach (var type in new[]
                 {
                     typeof(FocusVocabularyFactsDto), typeof(RationaleFactsDto), typeof(NarrativeFactsDto),
                     typeof(NarrativeResourceFactsDto), typeof(NarrativeVocabInsightFactsDto),
                     typeof(NarrativeTagInsightFactsDto), typeof(NarrativePreviewWordFactsDto), typeof(List<string>),
                 })
        {
            PlanFactsJsonContext.Default.GetTypeInfo(type).Should().NotBeNull(type.Name);
        }
    }

    [Fact]
    public void SerializeNarrativeFacts_MatchesTheEarlierReflectionOutput()
    {
        var reflection = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        };
        var facts = SampleNarrative();

        PlanFactsSerializer.SerializeNarrativeFacts(facts)
            .Should().Be(JsonSerializer.Serialize(facts, reflection));
        PlanFactsSerializer.SerializeFocusVocabularyFacts(new[] { " w1 ", "w2", "w1" })
            .Should().Be("{\"vocabularyIds\":[\"w1\",\"w2\"],\"source\":\"deterministic-srs\"}");
        PlanFactsSerializer.SerializeRationaleFacts("due words")
            .Should().Be("{\"resourceSelectionReason\":\"due words\"}");
    }

    [Fact]
    public void DeserializeNarrativeFacts_ReadsCamelCaseAndLegacyPascalCase()
    {
        var camel = PlanFactsSerializer.SerializeNarrativeFacts(SampleNarrative());
        var pascal = JsonSerializer.Serialize(SampleNarrative(),
            new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() });

        foreach (var json in new[] { camel, pascal })
        {
            var read = PlanFactsSerializer.DeserializeNarrativeFacts(json);
            read.Should().BeEquivalentTo(SampleNarrative());
        }

        PlanFactsSerializer.DeserializeNarrativeFacts("{not json").Should().BeNull();
    }

    [Fact]
    public void FocusAndRationaleReads_KeepLegacyFallbacks()
    {
        PlanFactsSerializer.DeserializeFocusVocabularyFacts("[\"w1\",\" w2 \",\"w1\"]")
            .Should().Equal("w1", "w2");
        PlanFactsSerializer.DeserializeFocusVocabularyFacts("{\"VocabularyIds\":[\"w3\"],\"Source\":\"coach\"}")
            .Should().Equal("w3");
        PlanFactsSerializer.IsCoachFocus("{\"vocabularyIds\":[\"w3\"],\"source\":\"coach\"}").Should().BeTrue();
        PlanFactsSerializer.DeserializeRationaleFacts("{\"ResourceSelectionReason\":\"r\"}")!
            .ResourceSelectionReason.Should().Be("r");
    }
}
