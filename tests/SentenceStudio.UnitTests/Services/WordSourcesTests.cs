using FluentAssertions;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using Xunit;

namespace SentenceStudio.UnitTests.Services;

/// <summary>Where a word came from: the one rule every client and the server use (docs/moeum.md, "Milestone 3").</summary>
public sealed class WordSourcesTests
{
    private static readonly DateTime Day = new(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);

    private static WordSources.Resource Of(string id, int day, string? kind = null, string? type = null, bool smart = false) =>
        new(id, kind, type, smart, Day.AddDays(day));

    [Theory]
    [InlineData("Video", "drama")]
    [InlineData("Podcast", "audio")]
    [InlineData("Audio", "audio")]
    [InlineData("Article", "reading")]
    [InlineData("Book", "reading")]
    [InlineData("Transcript", "reading")]
    [InlineData("Vocabulary List", "list")]
    [InlineData(" video ", "drama")]
    [InlineData("Image", null)]
    [InlineData("Conversation", null)]
    [InlineData("Other", null)]
    [InlineData("Smart Vocabulary List", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void AType_SaysASource_OrNone(string? type, string? expected)
    {
        WordSources.FromMediaType(type).Should().Be(expected);
        WordSources.OfResource(null, type).Should().Be(expected);
    }

    [Theory]
    [InlineData("class", "Video", "class")]
    [InlineData("Reading ", "Video", "reading")]
    [InlineData("list", "Video", "list")]
    [InlineData("hologram", "Video", "drama")]
    [InlineData("hologram", "Other", null)]
    [InlineData("unsorted", null, null)]
    public void WhatTheLearnerChose_ComesFirst_AndAnUnknownValueCountsAsNone(string kind, string? type, string? expected) =>
        WordSources.OfResource(kind, type).Should().Be(expected);

    [Fact]
    public void TheOldestResourceWithASource_Wins_WhateverTheOrderTheyAreReadIn()
    {
        var resources = new[] { Of("c", 3, type: "Video"), Of("a", 1, type: "Other"), Of("b", 2, kind: "class") };

        WordSources.OfWord(resources).Should().Be("class");
        WordSources.OfWord(resources.Reverse()).Should().Be("class");
    }

    [Fact]
    public void AWordList_CountsOnlyWhenNoOtherResourceHasASource()
    {
        WordSources.OfWord([Of("list", 1, type: "Vocabulary List"), Of("film", 9, type: "Video")]).Should().Be("drama");
        WordSources.OfWord([Of("list", 1, type: "Vocabulary List"), Of("other", 9, type: "Other")]).Should().Be("list");
        WordSources.OfWord([Of("sorted", 1, kind: "class", type: "Vocabulary List")]).Should().Be("class");
    }

    [Fact]
    public void SmartLists_MyWords_AndNothing_SayNothing()
    {
        var mine = SyncIds.MyWords("learner", "Korean");

        WordSources.OfWord([Of("s", 1, type: "Video", smart: true)]).Should().BeNull();
        WordSources.OfWord([Of(mine, 1, type: "Vocabulary List")]).Should().BeNull();
        WordSources.OfWord([Of(mine, 1, kind: "drama")]).Should().BeNull();
        WordSources.OfWord(Array.Empty<WordSources.Resource>()).Should().BeNull();
        WordSources.OfWord([Of(mine, 1, kind: "drama"), Of("s", 2, kind: "app", smart: true), Of("x", 3, type: "Podcast")])
            .Should().Be("audio");
    }

    [Fact]
    public void ADateNobodyGave_IsLast_AndTheIdSettlesATie()
    {
        var unknown = new WordSources.Resource("a", "class", null, false, default);
        var infinity = new WordSources.Resource("b", "app", null, false, DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc));

        WordSources.OfWord([unknown, infinity, Of("z", 5, kind: "drama")]).Should().Be("drama");
        WordSources.OfWord([infinity, unknown]).Should().Be("class");
        WordSources.OfWord([Of("B", 1, kind: "app"), Of("a", 1, kind: "drama")]).Should().Be("app", "IDs compare by their characters");
    }

    [Fact]
    public void AResourceMadeATranscript_KeepsTheSourceItHad()
    {
        WordSources.KeptAsTranscript(null, "Video").Should().Be("drama");
        WordSources.KeptAsTranscript("class", "Video").Should().Be("class");
        WordSources.KeptAsTranscript(null, "Other").Should().BeNull();
    }

    [Fact]
    public void AFilter_TakesASource_OrTheWordsWithoutOne()
    {
        WordSources.Matches("reading", "Reading").Should().BeTrue();
        WordSources.Matches("drama", "reading").Should().BeFalse();
        WordSources.Matches(null, WordSources.Unsorted).Should().BeTrue();
        WordSources.Matches(null, "reading").Should().BeFalse();
        WordSources.Matches("drama", "manhwa").Should().BeFalse();

        var parser = new SearchQueryParser();
        parser.Parse("source:reading 단풍").Filters.Should().Equal(new FilterToken("source", "reading"));
        // "resource:" ends in the same letters.
        parser.Parse("resource:news source:unsorted").Filters
            .Should().Equal(new FilterToken("resource", "news"), new FilterToken("source", "unsorted"));
        parser.DetectActiveFilter("resource:ne", 11).Should().Be(("resource", "ne"));
        parser.DetectActiveFilter("source:re", 9).Should().Be(("source", "re"));
    }

    [Fact]
    public void OneFilterOfEachType_AtOnce_AllCount()
    {
        var query = string.Join(' ', FilterToken.ValidTypes.Select(type => $"{type}:known"));

        var parsed = new SearchQueryParser().Parse(query);

        parsed.Filters.Select(filter => filter.Type).Should().Equal(FilterToken.ValidTypes);
        parsed.FreeTextTerms.Should().BeEmpty();
    }

    [Theory]
    [InlineData("source:class resource:classroom")]
    [InlineData("resource:classroom source:class")]
    public void ATokenInsideAnother_IsNotCutOutOfIt(string query)
    {
        var parsed = new SearchQueryParser().Parse(query + " 단풍");

        parsed.Filters.Should().BeEquivalentTo([new FilterToken("source", "class"), new FilterToken("resource", "classroom")]);
        parsed.FreeTextTerms.Should().Equal("단풍");
    }

    [Fact]
    public void EverySource_HasATextOfItsOwn_AndLeavingItUnsetNamesWhatTheTypeSays()
    {
        WordSources.All.Append(null).Select(WordSources.TextKey).Should().OnlyHaveUniqueItems();
        WordSources.All.Select(WordSources.ShortTextKey).Should().OnlyHaveUniqueItems().And.NotContainNulls();
        WordSources.ShortTextKey(null).Should().BeNull();
        string Text(string key) => key == "WordSource_FromType" ? "{0}, from its type" : key;

        WordSources.NotSetText("Video", Text).Should().Be("WordSource_Drama, from its type");
        WordSources.NotSetText("Other", Text).Should().Be("WordSource_NotSet");
    }
}
