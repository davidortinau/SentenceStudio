using FluentAssertions;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UnitTests.Services.DailyReview;

public sealed class SentenceComparisonTests
{
    /// <summary>A sentence as text with its marked parts in brackets.</summary>
    private static string Row(IEnumerable<SentenceWord> words) => string.Join(' ', words.Where(word => word.Parts.Length > 0)
        .Select(word => string.Concat(word.Parts.Select(part => part.Differs ? $"[{part.Text}]" : part.Text))));

    [Theory]
    // One particle.
    [InlineData("친구가 약속을 늦었어요", "친구가 약속에 늦었어요", "친구가 약속[을] 늦었어요", "친구가 약속[에] 늦었어요", 1)]
    // One syllable became two.
    [InlineData("남자가 개를 산책하고 있어요", "남자가 개를 산책시키고 있어요", "남자가 개를 산책[하]고 있어요", "남자가 개를 산책[시키]고 있어요", 1)]
    // A particle that was left out, and a word that was: the word stands beside the one it is most like.
    [InlineData("어제 친구 만났어요", "어제 친구를 만났어요", "어제 친구 만났어요", "어제 친구[를] 만났어요", 1)]
    [InlineData("어제 친구 만났어요", "어제 친구를 카페에서 만났어요", "어제 친구 만났어요", "어제 친구[를] [카페에서] 만났어요", 2)]
    [InlineData("책을 읽었어요", "어제 책을 읽었어요", "책을 읽었어요", "[어제] 책을 읽었어요", 1)]
    [InlineData("저는 저는 책을 읽어요", "저는 책을 읽어요", "[저는] 저는 책을 읽어요", "저는 책을 읽어요", 1)]
    // Another order, and other words side by side.
    [InlineData("저는 먹었어요 밥을", "저는 밥을 먹었어요", "저는 [먹었어요] [밥을]", "저는 [밥을] [먹었어요]", 1)]
    [InlineData("지난 주에 여행 갈 거예요", "지난 주에 여행 갔어요.", "지난 주에 여행 [갈] [거예요]", "지난 주에 여행 [갔어요].", 1)]
    // Another word altogether, and one of which more than half differs.
    [InlineData("음악을 봤어요", "음악을 들었어요", "음악을 [봤]어요", "음악을 [들었]어요", 1)]
    [InlineData("커피를 마셔요", "책을 읽어요", "[커피를] [마셔요]", "[책을] [읽어요]", 1)]
    [InlineData("날씨가 춥어요", "날씨가 추워요", "날씨가 [춥어요]", "날씨가 [추워요]", 1)]
    // Only the spacing.
    [InlineData("같이 여행가요", "같이 여행 가요", "같이 여행[가요]", "같이 여행 [가요]", 1)]
    // Nothing, and only the full stop.
    [InlineData("책을 읽어요", "책을 읽어요", "책을 읽어요", "책을 읽어요", 0)]
    [InlineData("책을 읽어요", "책을 읽어요.", "책을 읽어요", "책을 읽어요.", 0)]
    [InlineData("약속을 늦었어요.", "약속에 늦었어요", "약속[을] 늦었어요.", "약속[에] 늦었어요", 1)]
    // Several, each its own place.
    [InlineData("어제 친구을 만나서 밥이 먹었어요", "어제 친구를 만나서 밥을 먹었어요", "어제 친구[을] 만나서 밥[이] 먹었어요", "어제 친구[를] 만나서 밥[을] 먹었어요", 2)]
    [InlineData("Ich gehe mit der Hund spazieren.", "Ich gehe mit dem Hund spazieren.", "Ich gehe mit de[r] Hund spazieren.", "Ich gehe mit de[m] Hund spazieren.", 1)]
    // A German capital counts, but not the one at the start.
    [InlineData("ich habe einen hund", "Ich habe einen Hund.", "ich habe einen [h]und", "Ich habe einen [H]und.", 1)]
    [InlineData("本を読みます", "本を読みます。", "本を読みます", "本を読みます。", 0)]
    public void OnlyWhatChangedIsMarked(string wrote, string correct, string wroteRow, string correctRow, int places)
    {
        var compared = SentenceComparison.Of(wrote, correct);

        (Row(compared.Wrote), Row(compared.Correct), compared.Places).Should().Be((wroteRow, correctRow, places));
    }

    [Fact]
    public void ACorrectionIsOneChange_AndTheRecommendedSentenceIsLeftOut()
    {
        var correction = SentenceCorrection.Of("친구가 약속을 늦었어요", "친구가 약속에 늦었어요", "친구가 약속 시간에 늦게 왔어요.");

        (correction.NeedsChange, correction.Corrected, correction.Suggested, correction.AnotherWay).Should().Be((true, "친구가 약속에 늦었어요", null, null));
    }

    [Theory]
    [InlineData("여행은 즐거웠어요.", "여행은 즐거웠어요.")]
    [InlineData("여행이 재미있어요.", null)]
    [InlineData("", null)]
    public void WithNothingToChange_ARecommendedSentenceIsAnotherWayToSayIt(string recommended, string? anotherWay)
    {
        var correction = SentenceCorrection.Of("여행이 재미있어요", "여행이 재미있어요.", recommended);

        (correction.NeedsChange, correction.Suggested, correction.AnotherWay).Should().Be((false, null, anotherWay));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("주말마다 가까운 산에 올라가서 사진을 찍습니다")]
    [InlineData("저는 토요일에 등산하고 사진을 찍어요 (particle added)")]
    [InlineData("저는 토요일에 등산하고 사진을 찍어요 / 저는 토요일에 등산해요")]
    public void ACorrectionThatIsMissing_OrIsAnotherSentence_IsOnlyASuggestion(string? corrected)
    {
        var correction = SentenceCorrection.Of("저는 토요일에 등산하고 사진 찍어요", corrected, "저는 토요일에 등산하면서 사진을 찍어요.");

        (correction.Compared, correction.Corrected, correction.NeedsChange, correction.Suggested).Should()
            .Be((null, null, false, "저는 토요일에 등산하면서 사진을 찍어요."));
    }

    [Theory]
    [InlineData("저는학교에가요", "저는 학교에 가요", true)]
    [InlineData("춥어요", "추워요", true)]
    [InlineData("저는 weekend에 hiking을 했어요", "저는 주말에 등산을 했어요", true)]
    [InlineData("土曜日に山に登ります", "土曜日は山に登ります", true)]
    [InlineData("土曜日に山に登ります", "週末はよく友達と写真を撮ります", false)]
    public void SpacesAndShortSentencesAreStillCorrections(string wrote, string corrected, bool usable) =>
        SentenceCorrection.Of(wrote, corrected, null).NeedsChange.Should().Be(usable);

    [Theory]
    [InlineData("남자가 개와 산책하고 있어요 (more idiomatic)", null)]
    [InlineData("There are trees in the park.", null)]
    [InlineData("공원에서 개하고 놀아요 / 남자가 개를 산책시켜요", "남자가 개를 산책시켜요")]
    [InlineData(null, null)]
    public void ARecommendationIsOneSentence_AndNeverANote(string? recommended, string? shown) =>
        SentenceCorrection.Recommended("남자가 개를 산책해요", recommended).Should().Be(shown);

    [Fact]
    public void AGradeFromAServerWithoutTheNewFieldsStillSuggests() =>
        SentenceCorrection.Of("약속을 늦었어요", new GradeResponse { GrammarNotes = new() { RecommendedTranslation = "약속에 늦었어요." } })
            .Suggested.Should().Be("약속에 늦었어요.");
}
