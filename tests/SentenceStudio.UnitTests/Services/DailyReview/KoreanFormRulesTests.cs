using FluentAssertions;
using SentenceStudio.Services;
using SentenceStudio.Services.DailyReview;

namespace SentenceStudio.UnitTests.Services.DailyReview;

public sealed class KoreanFormRulesTests
{
    /// <summary>
    /// 아/어요, 았/었어요, (으)면, 고, 아/어서, 지만, 잖아요 for each kind of stem.
    /// </summary>
    [Theory]
    // Regular consonant stems
    [InlineData("먹다", "verb", "to eat", "먹어요 먹었어요 먹으면 먹고 먹어서 먹지만 먹잖아요")]
    [InlineData("받다", "verb", "to receive", "받아요 받았어요 받으면 받고 받아서 받지만 받잖아요")]
    [InlineData("입다", "verb", "to wear", "입어요 입었어요 입으면 입고 입어서 입지만 입잖아요")]
    [InlineData("웃다", "verb", "to laugh", "웃어요 웃었어요 웃으면 웃고 웃어서 웃지만 웃잖아요")]
    [InlineData("앉다", "verb", "to sit", "앉아요 앉았어요 앉으면 앉고 앉아서 앉지만 앉잖아요")]
    [InlineData("많다", "adjective", "to be many", "많아요 많았어요 많으면 많고 많아서 많지만 많잖아요")]
    [InlineData("좋다", "adjective", "to be good", "좋아요 좋았어요 좋으면 좋고 좋아서 좋지만 좋잖아요")]
    [InlineData("얇다", "adjective", "to be thin", "얇아요 얇았어요 얇으면 얇고 얇아서 얇지만 얇잖아요")]
    // Vowel stems
    [InlineData("가다", "verb", "to go", "가요 갔어요 가면 가고 가서 가지만 가잖아요")]
    [InlineData("보다", "verb", "to see", "봐요 봤어요 보면 보고 봐서 보지만 보잖아요")]
    [InlineData("배우다", "verb", "to learn", "배워요 배웠어요 배우면 배우고 배워서 배우지만 배우잖아요")]
    [InlineData("마시다", "verb", "to drink", "마셔요 마셨어요 마시면 마시고 마셔서 마시지만 마시잖아요")]
    [InlineData("보내다", "verb", "to send", "보내요 보냈어요 보내면 보내고 보내서 보내지만 보내잖아요")]
    [InlineData("켜다", "verb", "to turn on", "켜요 켰어요 켜면 켜고 켜서 켜지만 켜잖아요")]
    [InlineData("되다", "verb", "to become", "돼요 됐어요 되면 되고 돼서 되지만 되잖아요")]
    [InlineData("쉬다", "verb", "to rest", "쉬어요 쉬었어요 쉬면 쉬고 쉬어서 쉬지만 쉬잖아요")]
    // 하다
    [InlineData("공부하다", "verb", "to study", "공부해요 공부했어요 공부하면 공부하고 공부해서 공부하지만 공부하잖아요")]
    // ㅡ
    [InlineData("쓰다", "verb", "to write", "써요 썼어요 쓰면 쓰고 써서 쓰지만 쓰잖아요")]
    [InlineData("바쁘다", "adjective", "to be busy", "바빠요 바빴어요 바쁘면 바쁘고 바빠서 바쁘지만 바쁘잖아요")]
    [InlineData("예쁘다", "adjective", "to be pretty", "예뻐요 예뻤어요 예쁘면 예쁘고 예뻐서 예쁘지만 예쁘잖아요")]
    [InlineData("따르다", "verb", "to follow", "따라요 따랐어요 따르면 따르고 따라서 따르지만 따르잖아요")]
    // ㄹ
    [InlineData("만들다", "verb", "to make", "만들어요 만들었어요 만들면 만들고 만들어서 만들지만 만들잖아요")]
    // 르
    [InlineData("모르다", "verb", "to not know", "몰라요 몰랐어요 모르면 모르고 몰라서 모르지만 모르잖아요")]
    [InlineData("부르다", "verb", "to call", "불러요 불렀어요 부르면 부르고 불러서 부르지만 부르잖아요")]
    // ㅂ
    [InlineData("춥다", "adjective", "to be cold", "추워요 추웠어요 추우면 춥고 추워서 춥지만 춥잖아요")]
    [InlineData("돕다", "verb", "to help", "도와요 도왔어요 도우면 돕고 도와서 돕지만 돕잖아요")]
    [InlineData("가깝다", "adjective", "to be near", "가까워요 가까웠어요 가까우면 가깝고 가까워서 가깝지만 가깝잖아요")]
    // ㄷ
    [InlineData("듣다", "verb", "to listen", "들어요 들었어요 들으면 듣고 들어서 듣지만 듣잖아요")]
    [InlineData("깨닫다", "verb", "to realize", "깨달아요 깨달았어요 깨달으면 깨닫고 깨달아서 깨닫지만 깨닫잖아요")]
    [InlineData("걷다", "verb", "to walk", "걸어요 걸었어요 걸으면 걷고 걸어서 걷지만 걷잖아요")]
    // ㅅ
    [InlineData("낫다", "verb", "to recover", "나아요 나았어요 나으면 낫고 나아서 낫지만 낫잖아요")]
    [InlineData("짓다", "verb", "to build", "지어요 지었어요 지으면 짓고 지어서 짓지만 짓잖아요")]
    // ㅎ
    [InlineData("그렇다", "adjective", "to be so", "그래요 그랬어요 그러면 그렇고 그래서 그렇지만 그렇잖아요")]
    [InlineData("하얗다", "adjective", "to be white", "하얘요 하얬어요 하야면 하얗고 하얘서 하얗지만 하얗잖아요")]
    // A phrase keeps what comes before its verb
    [InlineData("가고 싶다", "expression", "to want to go", "가고 싶어요 / 가고 싶었어요 / 가고 싶으면 / 가고 싶고 / 가고 싶어서 / 가고 싶지만 / 가고 싶잖아요")]
    public void EveryClassMakesItsForms(string word, string kind, string meaning, string expected)
    {
        var read = KoreanFormRules.Read(word, null, kind, meaning)!;
        KoreanForm[] forms = [KoreanForm.PolitePresent, KoreanForm.PolitePast, KoreanForm.If, KoreanForm.And,
            KoreanForm.So, KoreanForm.But, KoreanForm.AsYouKnow];

        forms.Select(form => KoreanFormRules.Make(read, form)).Should()
            .Equal(expected.Split(expected.Contains('/') ? " / " : " "));
    }

    /// <summary>Before a noun now, past and future, and 아/어졌어요; "-" where the word has no such form.</summary>
    [Theory]
    [InlineData("먹다", "verb", "먹는 먹은 먹을 -")]
    [InlineData("가다", "verb", "가는 간 갈 -")]
    [InlineData("만들다", "verb", "만드는 만든 만들 -")]
    [InlineData("듣다", "verb", "듣는 들은 들을 -")]
    [InlineData("돕다", "verb", "돕는 도운 도울 -")]
    [InlineData("짓다", "verb", "짓는 지은 지을 -")]
    [InlineData("모르다", "verb", "모르는 모른 모를 -")]
    [InlineData("좋다", "adjective", "좋은 - 좋을 좋아졌어요")]
    [InlineData("바쁘다", "adjective", "바쁜 - 바쁠 바빠졌어요")]
    [InlineData("춥다", "adjective", "추운 - 추울 추워졌어요")]
    [InlineData("멀다", "adjective", "먼 - 멀 멀어졌어요")]
    [InlineData("그렇다", "adjective", "그런 - 그럴 그래졌어요")]
    [InlineData("익숙하다", "adjective", "익숙한 - 익숙할 익숙해졌어요")]
    [InlineData("다르다", "adjective", "다른 - 다를 달라졌어요")]
    [InlineData("재미있다", "adjective", "재미있는 - 재미있을 -")]
    public void ModifiersDependOnTheKindOfWord(string word, string kind, string expected)
    {
        var read = KoreanFormRules.Read(word, null, kind, null)!;
        KoreanForm[] forms = [KoreanForm.ModifierPresent, KoreanForm.ModifierPast, KoreanForm.ModifierFuture, KoreanForm.Became];

        forms.Select(form => KoreanFormRules.Make(read, form) ?? "-").Should().Equal(expected.Split(' '));
    }

    [Theory]
    [InlineData("바다", null, "sea")]
    [InlineData("바다", "noun", "sea")]
    [InlineData("걷다", "verb", "to do something")] // walk or roll up: the meaning does not say
    [InlineData("닫다", "adverb", "to close")]
    [InlineData("아니다", "adjective", "to not be")]
    [InlineData("드시다", "verb", "to eat (honorific)")]
    [InlineData("푸르다", "adjective", "to be blue")]
    [InlineData("이르다", "verb", "to reach")]
    [InlineData("약속", "noun", "promise")]
    [InlineData("덥석이르다", "verb", "to make up")]
    public void AWordItIsNotSureOfHasNoForms(string word, string? kind, string meaning) =>
        KoreanFormRules.Read(word, null, kind, meaning).Should().BeNull();

    [Fact]
    public void AnUnclassifiedWordIsReadFromItsMeaning_AndTheLemmaWhenTheEntryIsConjugated()
    {
        KoreanFormRules.Read("먹다", null, null, "to eat")!.Kind.Should().Be(KoreanPredicateKind.Verb);
        var unsure = KoreanFormRules.Read("춥다", null, null, "to be cold")!;
        unsure.Kind.Should().Be(KoreanPredicateKind.Unknown);
        KoreanFormRules.Make(unsure, KoreanForm.ModifierPresent).Should().BeNull("춥는 or 추운 depends on the kind");
        KoreanFormRules.Make(unsure, KoreanForm.PolitePast).Should().Be("추웠어요");
        KoreanFormRules.Read("들었어요", "듣다", "verb", "listened")!.Dictionary.Should().Be("듣다");
    }

    public static TheoryData<string, string, string> Words()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var word in "먹다 받다 입다 웃다 앉다 가다 보다 배우다 마시다 보내다 켜다 되다 쉬다 공부하다 쓰다 따르다 만들다 살다 모르다 부르다 돕다 듣다 깨닫다 낫다 짓다 놓다 읽다 찾다 있다".Split(' '))
            data.Add(word, "verb", "to do");
        foreach (var word in "좋다 많다 바쁘다 예쁘다 춥다 덥다 가깝다 멀다 그렇다 빨갛다 하얗다 다르다 익숙하다 없다 맛있다".Split(' '))
            data.Add(word, "adjective", "to be so");
        data.Add("걷다", "verb", "to walk");
        data.Add("묻다", "verb", "to ask");
        return data;
    }

    [Theory]
    [MemberData(nameof(Words))]
    public void EveryFormIsFoundInASentenceByTheMatcher_AndNoMisspellingIsAForm(string word, string kind, string meaning)
    {
        var read = KoreanFormRules.Read(word, null, kind, meaning)!;

        // 만들 before a noun is the bare stem, which the matcher takes for no form at all.
        foreach (var (form, text) in KoreanFormRules.All(read).Where(made => made.Text != read.Stem))
            KoreanPredicateMatcher.Contains($"저는 {text} 네", word).Should().BeTrue($"{text} ({form}) is a form of {word}");
        var wrong = KoreanFormRules.Misspelled(read);
        wrong.Should().NotBeEmpty();
        wrong.Should().NotIntersectWith(KoreanFormRules.Accepted(read));
    }

    [Fact]
    public void ALookAlikeSharesSomeForms_WhichASpotTheFormsChoiceMustLeaveOut()
    {
        var listen = KoreanFormRules.Read("듣다", null, "verb", "to listen")!;
        var lift = KoreanFormRules.LookAlike(listen)!.Value.Word;

        lift.Dictionary.Should().Be("들다");
        KoreanFormRules.Accepted(listen).Intersect(KoreanFormRules.Accepted(lift))
            .Should().Contain(["들어요", "들었어요", "들어서"]).And.NotContain(["들면", "듣고"]);
    }

    [Theory]
    [InlineData("바쁘다", "바쁜", true)]
    [InlineData("바쁘다", "바빠요", false)]
    [InlineData("익숙하다", "익숙한", true)]
    [InlineData("익숙하다", "익숙해요", false)]
    [InlineData("듣다", "들으면", false)]
    [InlineData("듣다", "듣고", true)]
    [InlineData("만들다", "만드는", false)]
    [InlineData("다르다", "달라요", false)]
    public void AStemThatOnlyClosedItsLastSyllableIsUnchanged(string word, string form, bool keeps) =>
        KoreanFormRules.KeepsStem(KoreanFormRules.Read(word, word, word is "듣다" or "만들다" ? "verb" : "adjective", null)!, form).Should().Be(keeps);

    [Theory]
    [InlineData("그러다")]
    [InlineData("이러다")]
    [InlineData("저러다")]
    [InlineData("어쩌다")]
    public void WordsWithFormsOfTheirOwnGetNone(string word) => KoreanFormRules.Read(word, word, "verb", "to do so").Should().BeNull();
}
