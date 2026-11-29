using FluentAssertions;
using SentenceStudio.Api.Coach.Application;
using SentenceStudio.Api.Coach.Runtime;
using SentenceStudio.Api.Coach.Tools;
using SentenceStudio.Contracts.Coach;

namespace SentenceStudio.Api.Tests.Coach;

/// <summary>
/// Sam's own copy is Korean when the display tag's language is Korean, read by the tag's
/// language part and not its first two letters (issue 361). <c>CoachLanguageResolver.ToTag</c>
/// keeps a stored value shaped like a tag, and the primary part may be three letters, so
/// "kok-IN" (Konkani) and "kos" (Kosraean) reach these places.
/// </summary>
public sealed class CoachDisplayLanguageReadingTests
{
    private const string EnglishQuestion = "Would you like a hint, or the answer?";
    private const string KoreanQuestion = "힌트를 드릴까요, 정답을 알려 드릴까요?";

    [Theory]
    [InlineData("kok-IN")]
    [InlineData("kok")]
    [InlineData("kos")]
    [InlineData("KOK-in")]
    public void AThreeLetterLanguageThatStartsWithKo_GetsTheEnglishHintOrAnswerQuestion(string tag)
    {
        // The resolver keeps the tag: the fault is reachable from a stored display language.
        CoachLanguageResolver.ToTag(tag, "en").Should().Be(tag);

        CoachDeterministicCopy.HintOrAnswerQuestion(tag).Should().Be(EnglishQuestion);
    }

    [Theory]
    [InlineData("ko")]
    [InlineData("ko-KR")]
    [InlineData("KO-kr")]
    [InlineData("ko_KR")]
    public void Korean_StillGetsTheKoreanHintOrAnswerQuestion(string tag) =>
        CoachDeterministicCopy.HintOrAnswerQuestion(tag).Should().Be(KoreanQuestion);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("en-US")]
    [InlineData("ja-JP")]
    public void AnotherLanguageOrNone_GetsTheEnglishHintOrAnswerQuestion(string? tag) =>
        CoachDeterministicCopy.HintOrAnswerQuestion(tag).Should().Be(EnglishQuestion);

    [Theory]
    [InlineData("kok-IN")]
    [InlineData("kos")]
    public void AThreeLetterLanguageThatStartsWithKo_GetsTheEnglishLatestStudyAnswer(string tag)
    {
        var withDate = CoachDeterministicCopy.ComposeLatestStudyAnswer(
            new DateOnly(2026, 8, 20), daysSince: 5, isCorrection: true, tag);
        var withDateInEnglish = CoachDeterministicCopy.ComposeLatestStudyAnswer(
            new DateOnly(2026, 8, 20), daysSince: 5, isCorrection: true, "en-US");
        var withoutData = CoachDeterministicCopy.ComposeLatestStudyAnswer(
            lastDate: null, daysSince: null, isCorrection: false, tag);

        withDate.Should().Be(withDateInEnglish);
        withoutData.Should().Be(CoachDeterministicCopy.LatestStudyNoDataEn);
    }

    [Theory]
    [InlineData("ko")]
    [InlineData("ko-KR")]
    public void Korean_StillGetsTheKoreanLatestStudyAnswer(string tag)
    {
        var withDate = CoachDeterministicCopy.ComposeLatestStudyAnswer(
            new DateOnly(2026, 8, 20), daysSince: 5, isCorrection: true, tag);
        var withoutData = CoachDeterministicCopy.ComposeLatestStudyAnswer(
            lastDate: null, daysSince: null, isCorrection: false, tag);

        withDate.Should().StartWith(CoachDeterministicCopy.LatestStudyCorrectionPreambleKo);
        withDate.Should().Contain("5일 전");
        withoutData.Should().Be(CoachDeterministicCopy.LatestStudyNoDataKo);
    }

    [Theory]
    [InlineData("kok-IN")]
    [InlineData("kos")]
    public void AThreeLetterLanguageThatStartsWithKo_GetsTheEnglishHelpAnswer(string tag)
    {
        var answer = CoachHelpCatalog.Compose(HelpContext(tag), "ko");
        var inEnglish = CoachHelpCatalog.Compose(HelpContext("en-US"), "ko");

        answer.PlainText.Should().Be(inEnglish.PlainText);
        answer.Blocks[0].Spans[0].Text.Should().StartWith("Here is what I can help with.");
        answer.Blocks.Select(b => b.Label).Should().Equal(inEnglish.Blocks.Select(b => b.Label));
        // The text is English, and it still carries the learner's own display tag.
        answer.Blocks.SelectMany(b => b.Spans).Should().OnlyContain(s => s.LanguageTag == tag);
    }

    [Theory]
    [InlineData("ko")]
    [InlineData("ko-KR")]
    [InlineData("ko_KR")]
    public void Korean_StillGetsTheKoreanHelpAnswer(string tag)
    {
        var answer = CoachHelpCatalog.Compose(HelpContext(tag), "ko");

        answer.Blocks[0].Spans[0].Text.Should().Contain("도와드릴");
        answer.PlainText.Should().NotContain("Today's Plan");
    }

    private static CoachHelpCatalog.HelpContext HelpContext(string displayLanguageTag)
    {
        var registry = new CoachToolRegistry(new CoachOptions
        {
            SamOverlay = new CoachFeatureSwitch { Enabled = true },
            SamReadTools = new CoachFeatureSwitch { Enabled = true },
            SamWriteTools = new CoachFeatureSwitch { Enabled = true }
        });

        return new CoachHelpCatalog.HelpContext(
            registry.EnabledNames,
            MemoryEnabled: true,
            VocabularyReviewAvailable: true,
            displayLanguageTag);
    }
}
