using System.Diagnostics;
using System.Text;
using FluentAssertions;
using SentenceStudio.Services.WordPlaces;
using SentenceStudio.Shared.Models;
using Xunit.Abstractions;

namespace SentenceStudio.UnitTests.Services.WordPlaces;

/// <summary>
/// Which of a learner's words are in a text, and where. A wrong place is worse than a missing one, so
/// most of these sentences hold something that only looks like the word.
/// </summary>
public sealed class WordPlaceFinderTests(ITestOutputHelper output)
{
    /// <summary>A word as "term", "term=meaning", "term:pos=meaning" or "term:pos=meaning&lt;lemma".</summary>
    private static WordToFind Word(string text)
    {
        var lemma = text.Split('<') is [_, var l] ? l : null;
        text = text.Split('<')[0];
        var meaning = text.Split('=') is [_, var m] ? m : null;
        text = text.Split('=')[0];
        var pos = text.Split(':') is [_, var p] ? VocabularyPartOfSpeechTokens.FromToken(p) : null;
        return new WordToFind(text.Split(':')[0], text.Split(':')[0], lemma, pos, meaning);
    }

    private static IReadOnlyList<WordPlace> Find(string language, string text, params string[] words) =>
        WordPlaceFinder.For(words.Select(Word), language).Find(text);

    private static string[] Forms(string text, string words) =>
        [.. Find("Korean", text, words.Split('/', StringSplitOptions.TrimEntries))
            .Select(place => place.Sentence.Substring(place.Start, place.Length))];

    // Verbs and adjectives

    [Theory]
    [InlineData("이 노래가 익숙해요.", "익숙하다:adjective=to be familiar", "익숙해요")]
    [InlineData("익숙한 목소리인데?", "익숙하다:adjective=to be familiar", "익숙한")]
    [InlineData("이제 익숙해졌어요.", "익숙하다:adjective=to be familiar", "익숙해졌어요")]
    [InlineData("주말마다 할머니를 도와요.", "돕다:verb=to help", "도와요")]
    [InlineData("제가 도와 드릴게요.", "돕다:verb=to help", "도와")]
    [InlineData("친구가 이사를 도와줬어요.", "돕다:verb=to help", "도와줬어요")]
    [InlineData("밤에 음악을 들어요.", "듣다:verb=to listen", "들어요")]
    [InlineData("그 소식을 들으면 기뻐할 거예요.", "듣다:verb=to listen", "들으면")]
    [InlineData("어제 점심을 먹었습니다.", "먹다:verb=to eat", "먹었습니다")]
    [InlineData("먹는 것보다 만드는 게 좋아요.", "먹다:verb=to eat / 만들다:verb=to make", "먹는 만드는")]
    [InlineData("김치를 만듭니다.", "만들다:verb=to make", "만듭니다")]
    [InlineData("만들면 보여 주세요.", "만들다:verb=to make", "만들면")]
    [InlineData("길을 몰라서 물어봤어요.", "모르다:verb=to not know / 묻다:verb=to ask", "몰라서 물어봤어요")]
    [InlineData("이름을 불렀는데 대답이 없었다.", "부르다:verb=to call / 없다:adjective=to not exist", "불렀는데 없었다")]
    [InlineData("날씨가 추워졌네요.", "춥다:adjective=to be cold", "추워졌네요")]
    [InlineData("더운 여름이 끝났다.", "덥다:adjective=to be hot / 끝나다:verb=to end", "더운 끝났다")]
    [InlineData("감기가 다 나았어요.", "낫다:verb=to recover", "나았어요")]
    [InlineData("요즘 너무 바빠서 못 갔어요.", "바쁘다:adjective=to be busy / 가다:verb=to go", "바빠서 갔어요")]
    [InlineData("편지를 받았지만 보내지 않았다.", "받다:verb=to receive / 보내다:verb=to send", "받았지만 보내지")]
    [InlineData("하늘이 파랗고 구름이 하얘요.", "파랗다:adjective=to be blue / 하얗다:adjective=to be white", "파랗고 하얘요")]
    [InlineData("선생님이 오셨습니다.", "오다:verb=to come", "오셨습니다")]
    [InlineData("어디에서 오셨어요?", "오다:verb=to come", "오셨어요")]
    [InlineData("커피 드릴까요, 아니면 차를 마실래요?", "마시다:verb=to drink", "마실래요")]
    [InlineData("의사가 되었다.", "되다:verb=to become", "되었다")]
    [InlineData("의사가 됐어요.", "되다:verb=to become", "됐어요")]
    [InlineData("큰 집에서 살아요.", "크다:adjective=to be big / 살다:verb=to live", "큰 살아요")]
    [InlineData("새 옷을 사요.", "사다:verb=to buy", "사요")]
    [InlineData("옷을 사고 싶어요.", "사다:verb=to buy", "사고")]
    [InlineData("매일 공부하겠다고 약속했어요.", "공부하다:verb=to study / 약속하다:verb=to promise", "공부하겠다고 약속했어요")]
    [InlineData("밥을 먹으면서 텔레비전을 봤어요.", "먹다:verb=to eat / 보다:verb=to watch", "먹으면서 봤어요")]
    [InlineData("걷기 시작했어요.", "걷다:verb=to walk / 시작하다:verb=to start", "걷기 시작했어요")]
    [InlineData("벌써 집에 갈 시간이에요. 같이 갈 수 있어요?", "가다:verb=to go", "갈")]
    [InlineData("제주도에 가 본 적이 있어요.", "보다:verb=to try / 있다:verb=to exist", "본 있어요")]
    [InlineData("문이 잠겨 있으니까 열쇠가 필요해요.", "필요하다:adjective=to be necessary / 있다=to exist", "있으니까 필요해요")]
    [InlineData("울지 마세요.", "울다:verb=to cry", "울지")]
    [InlineData("맥주까지 마셨어요.", "마시다:verb=to drink", "마셨어요")]
    [InlineData("아버지 마시는 커피예요.", "마시다:verb=to drink", "마시는")]
    [InlineData("밥을 먹으려 했어요. 그는 떠나려 한다.", "먹다:verb=to eat / 떠나다:verb=to leave", "먹으려 떠나려")]
    [InlineData("공원을 거니는 사람들", "거닐다:verb=to stroll", "거니는")]
    [InlineData("전화를 걸 수 있어요.", "걸다:verb=to hang", "걸")]
    [InlineData("목숨을 건졌어요.", "건지다:verb=to rescue", "건졌어요")]
    [InlineData("밥을 먹으려 할 때 전화가 왔어요.", "먹다:verb=to eat", "먹으려")]
    [InlineData("단지 마시고 싶었어요.", "마시다:verb=to drink", "마시고")]
    [InlineData("빨리 집에 와.", "와:verb=come<오다", "와")]
    [InlineData("결국 사고 말았어요.", "사다:verb=to buy", "사고")]
    [InlineData("물에서 건지는 사람", "건지다:verb=to rescue", "건지는")]
    [InlineData("아프지 마시고 물을 마시고 쉬세요.", "마시다:verb=to drink", "마시고")]
    [InlineData("그림을 그리고 있어요.", "그리다:verb=to draw", "그리고")]
    [InlineData("허리가 가늘어요.", "가늘다:adjective=to be thin", "가늘어요")]
    [InlineData("벽에 그림을 걸고 전화를 걸었어요.", "걸다:verb=to hang", "걸고")]
    [InlineData("밖에 나가지 마세요.", "나가다:verb=to go out", "나가지")]
    [InlineData("책을 읽는 아이가 귀여워요.", "읽다:verb=to read / 귀엽다:adjective=to be cute", "읽는 귀여워요")]
    [InlineData("예쁜 꽃이 피었습니다.", "예쁘다=pretty", "예쁜")]
    public void PredicateIsFoundInItsForms(string text, string words, string forms) =>
        Forms(text, words).Should().Equal(forms.Split(' '));

    [Theory]
    [InlineData("그 타인은 말이 없었다.", "타다:verb=to ride")]
    [InlineData("가방을 샀어요.", "가다:verb=to go")]
    [InlineData("사람이 많아요.", "사다:verb=to buy")]
    [InlineData("세 가지 방법이 있다.", "가다:verb=to go")]
    [InlineData("가지가 부러졌다.", "가다:verb=to go")]
    [InlineData("가게에서 우유를 샀다.", "가다:verb=to go")]
    [InlineData("가게 문을 닫았어요.", "가다:verb=to go")]
    [InlineData("가족과 가을에 만나요.", "가다:verb=to go")]
    [InlineData("휴대폰을 가졌어요.", "가다:verb=to go")]
    [InlineData("우산을 가지고 나갔다.", "가다:verb=to go")]
    [InlineData("큰 사고가 났어요.", "사다:verb=to buy")]
    [InlineData("어제 본 사고 때문에 늦었어요.", "사다:verb=to buy")]
    [InlineData("사실은 몰랐어요.", "사다:verb=to buy")]
    [InlineData("사자가 잔다.", "사다:verb=to buy")]
    [InlineData("자기 방에서 나오지 않는다.", "자다:verb=to sleep")]
    [InlineData("자신 있게 말했다.", "자다:verb=to sleep")]
    [InlineData("아이가 잘 자라고 있어요.", "자다:verb=to sleep")]
    [InlineData("커피 한 잔 주세요.", "자다:verb=to sleep")]
    [InlineData("한국어를 잘 해요.", "자다:verb=to sleep")]
    [InlineData("나는 학생이다.", "날다:verb=to fly")]
    [InlineData("나는 학생이다.", "나다:verb=to come out")]
    [InlineData("우리 나라는 작다.", "나다:verb=to come out")]
    [InlineData("내 이름은 민수예요.", "내다:verb=to pay")]
    [InlineData("사과 하나 주세요.", "하다:verb=to do")]
    [InlineData("하지만 비가 왔다.", "하다:verb=to do")]
    [InlineData("한 사람이 왔다.", "하다:verb=to do")]
    [InlineData("해가 떴다.", "하다:verb=to do")]
    [InlineData("안 먹어요.", "알다:verb=to know")]
    [InlineData("보고서를 냈어요.", "보다:verb=to see")]
    [InlineData("생각보다 쉬웠다.", "보다:verb=to see")]
    [InlineData("보통 일곱 시에 일어나요.", "보다:verb=to see")]
    [InlineData("오늘 오전에 오이를 먹었다.", "오다:verb=to come")]
    [InlineData("주말에 주소를 물었다.", "주다:verb=to give")]
    [InlineData("아시아 여행을 했다.", "알다:verb=to know")]
    [InlineData("떨어진 잎을 주웠다.", "떨다:verb=to tremble / 주다:verb=to give")]
    [InlineData("문이 벌어졌다.", "벌다:verb=to earn")]
    [InlineData("의자에서 넘어졌어요.", "넘다:verb=to cross")]
    [InlineData("아파트가 높다.", "아프다:adjective=to be sick")]
    [InlineData("매우 좋아요.", "맵다:adjective=to be spicy")]
    [InlineData("그런데 왜 왔어요? 그래서 물어봤어요.", "그렇다:adjective=to be so")]
    [InlineData("지난 여름에 갔어요.", "지나다:verb=to pass")]
    [InlineData("다른 사람에게 물어보세요.", "다르다:adjective=to be different")]
    [InlineData("잡지를 읽었어요.", "잡다:verb=to catch")]
    [InlineData("남자가 웃었다.", "남다:verb=to remain")]
    [InlineData("감기에 걸렸어요.", "감다:verb=to wind / 걸다:verb=to hang")]
    [InlineData("신고했어요.", "신다:verb=to wear")]
    [InlineData("마음에 들어요.", "듣다:verb=to listen")]
    [InlineData("집에 들어갔어요.", "듣다:verb=to listen / 들다:verb=to lift")]
    [InlineData("음악을 들어요.", "들다:verb=to lift")]
    [InlineData("서울에 사는 친구", "사다:verb=to buy")]
    [InlineData("먹구름이 몰려왔다.", "먹다:verb=to eat / 몰다:verb=to drive")]
    [InlineData("좋아하는 노래예요.", "좋다:adjective=to be good")]
    [InlineData("이상한 일이에요.", "이상=more than")]
    [InlineData("바다에 갔어요.", "받다:verb=to receive")]
    [InlineData("감자, 생선, 그리고 빵을 샀다.", "그리다:verb=to draw")]
    [InlineData("나이가 꽤 들어 보였다.", "듣다:verb=to listen")]
    [InlineData("센터로 가 보라고 했다. 걷다 보면 괜찮아요.", "보다:verb=to see")]
    [InlineData("숨겨 주세요.", "주다:verb=to give / 줄다:verb=to decrease")]
    [InlineData("물 좀 주세요.", "줄다:verb=to decrease")]
    [InlineData("해마다 덥다.", "해:noun=sun")]
    [InlineData("신경 쓰지 마세요.", "쓰다:verb=to write")]
    [InlineData("신을 벗으세요.", "신다:verb=to wear")]
    [InlineData("전화를 걸어요.", "걷다:verb=to walk")]
    // 것 as it is spoken
    [InlineData("저 혼자 있을 건데 괜찮아요.", "걸다:verb=to hang")]
    [InlineData("질문을 할 거니까요. 그런 걸까? 먹을 겁니다.", "걸다:verb=to hang")]
    [InlineData("그거 네 거네. 같이 갈 거라고 했어요.", "걸다:verb=to hang")]
    [InlineData("나이가 들어서 그런 걸 수도 있어요.", "걸다:verb=to hang")]
    [InlineData("언제 갈 건지는 몰라요. 뭘 하는 건지는 몰라요.", "건지다:verb=to rescue")]
    [InlineData("밖에 나가지 마시고 가지 마시고 잡지 마시고 기다리세요.", "마시다:verb=to drink")]
    [InlineData("역에서 내려 한참 걸었어요. 내려 하루 종일 잤어요. 내려 하나 먹었다.", "내다:verb=to pay")]
    [InlineData("돈을 내려 놓으세요.", "돈 내다:verb=to pay")]
    [InlineData("바다에서 해를 봤어요.", "해 보다:verb=to try")]
    [InlineData("벽에 못이 하나 있어요.", "못 하다:verb=cannot do")]
    [InlineData("시간이 빨리 가는 거예요. 학교에 가는데도 몰라요.", "가늘다:adjective=to be thin")]
    [InlineData("가는 허리가 부러워요.", "가다:verb=to go / 가늘다:adjective=to be thin")]
    // 말다 said politely
    [InlineData("다들 아프지 마시고 행복하세요.", "마시다:verb=to drink")]
    [InlineData("포기하지 마시면 좋겠어요.", "마시다:verb=to drink")]
    [InlineData("커피를 마시고 나갔어요.", "말다:verb=to stop")]
    [InlineData("그리고 나서 버스를 기다려요. 그리고 말할 때는 달라요.", "그리다:verb=to draw")]
    [InlineData("사고 난 차예요. 마을 사고 난 곳이에요.", "사다:verb=to buy")]
    [InlineData("여름 내내 돌려 입는다. 과거를 돌아보면 아쉽다.", "돌다:verb=to turn")]
    [InlineData("커피를 내려 먹어요.", "내다:verb=to pay")]
    [InlineData("눈이 부셔요.", "불다:verb=to blow")]
    [InlineData("학교 안에서 하는 활동이에요.", "안 하다:verb=to not do")]
    [InlineData("뒤에 들어가 있는 표현이에요.", "들어 있다:verb=to contain")]
    public void SomethingThatOnlyLooksLikeThePredicateIsNotAPlace(string text, string words) =>
        Forms(text, words).Should().BeEmpty();

    [Theory]
    [InlineData("음악을 들어요.", "듣다:verb=to listen / 들다:verb=to lift", "")]
    [InlineData("음악을 듣고 가방을 들고 갔다.", "듣다:verb=to listen / 들다:verb=to lift", "듣고")]
    [InlineData("서울에서 사는 게 좋아요.", "살다:verb=to live / 사다:verb=to buy", "")]
    [InlineData("서울에서 살고 옷을 사서 입어요.", "살다:verb=to live / 사다:verb=to buy", "살고 사서")]
    [InlineData("매일 공부해요.", "공부:noun=study / 공부하다:verb=to study", "공부해요")]
    [InlineData("이웃을 도와줘요.", "돕다:verb=to help / 도와주다:verb=to help out", "도와줘요")]
    [InlineData("가지고 가세요.", "가다:verb=to go / 가지다:verb=to have", "가지고 가세요")]
    [InlineData("사고가 났다. 사과를 사고 싶다.", "사고:noun=accident / 사다:verb=to buy", "사고 사고")]
    [InlineData("신을 벗으세요.", "신:noun=shoes / 신다:verb=to wear", "")]
    [InlineData("학교생활이 즐거워요. 학교에 가요.", "학교:noun=school / 학교생활:noun=school life", "학교생활 학교")]
    public void OfTwoWordsTheLongerOneIsMeantAndNeitherWhenItCannotBeTold(string text, string words, string forms) =>
        Forms(text, words).Should().Equal(forms.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    // Nouns and the rest

    [Theory]
    [InlineData("학교에서는 한국어로 말해요.", "학교:noun=school / 한국어:noun=Korean", "학교 한국어")]
    [InlineData("말이 너무 빨라요.", "말:noun=words, speech", "말")]
    [InlineData("그 말을 믿어요?", "말:noun=word, speech", "말")]
    [InlineData("친구들이랑 도서관까지 걸었어요.", "친구:noun=friend / 도서관:noun=library", "친구 도서관")]
    [InlineData("내일은 약속이 있어요.", "약속:noun=promise / 내일=tomorrow", "내일 약속")]
    [InlineData("여기가 은행이에요?", "은행:noun=bank", "은행")]
    [InlineData("누구 목소리예요? 목소리인데…", "목소리:noun=voice", "목소리")]
    [InlineData("조용히 천천히 걸었다.", "천천히:adverb=slowly / 조용히:adverb=quietly", "조용히 천천히")]
    [InlineData("바다가 보여요.", "바다=sea", "바다")]
    [InlineData("바다가 보여요.", "바다:noun=sea", "바다")]
    [InlineData("물을 주세요.", "물:noun=water", "물")]
    [InlineData("비가 와요.", "비:noun=rain", "비")]
    [InlineData("경찰에 신고 했어요.", "신고:noun=report", "신고")]
    [InlineData("신고 전화가 왔어요.", "신고:noun=report", "신고")]
    [InlineData("신발을 신고 나갔어요.", "신고:verb=wearing<신다", "신고")]
    [InlineData("그 화가는 유명해요.", "화가:noun=painter", "화가")]
    [InlineData("시장에서 게를 샀어요.", "게:noun=crab", "게")]
    [InlineData("열이 나요.", "열:noun=fever", "열")]
    [InlineData("은으로 만든 반지예요.", "은:noun=silver", "은")]
    [InlineData("일이 많아요.", "일:noun=work", "일")]
    [InlineData("그리고 집으로 돌아갔다.", "그리고:adverb=and / 집:noun=house", "그리고 집")]
    [InlineData("안녕하세요!", "안녕하세요:expression=hello", "안녕하세요")]
    [InlineData("고민하지 마세요.", "고민:noun=worry", "고민")]
    public void NounIsFoundWithItsParticles(string text, string words, string forms) =>
        Forms(text, words).Should().Equal(forms.Split(' '));

    [Theory]
    [InlineData("정말 고마워요.", "말:noun=word, speech")]
    [InlineData("거짓말이에요.", "말:noun=word, speech")]
    [InlineData("주말에 만나요.", "말:noun=word, speech")]
    [InlineData("3월 말에 만나요.", "말:noun=word, speech")]
    [InlineData("들판에 말이 달린다.", "말:noun=horse")]
    [InlineData("말고 다른 거 주세요.", "말:noun=word, speech")]
    [InlineData("이 노래 좋아요. 이가 아파요.", "이=this / 이:noun=tooth")]
    [InlineData("이 사람은 누구예요?", "이:noun=two")]
    [InlineData("그 사람은 친구예요.", "그=that")]
    [InlineData("할 수 있어요. 수가 많다.", "수:noun=number")]
    [InlineData("눈이 와요.", "눈:noun=eye")]
    [InlineData("배가 고파요.", "배:noun=pear")]
    [InlineData("개인 정보예요.", "개:noun=dog")]
    [InlineData("회의가 길어요.", "회:noun=raw fish")]
    [InlineData("종이를 접었다.", "종:noun=bell")]
    [InlineData("나이가 몇이에요?", "나=I")]
    [InlineData("일요일에 일본에 가요.", "일:noun=work")]
    [InlineData("한국인 친구가 있다.", "한국:noun=Korea")]
    [InlineData("사과나무가 있다.", "사과:noun=apple")]
    [InlineData("늦어서 사과했어요.", "사과:noun=apple")]
    [InlineData("정치가가 연설했다.", "정치:noun=politics")]
    [InlineData("경기도에 살아요.", "경기:noun=match, game")]
    [InlineData("언제나 웃어요.", "언제=when")]
    [InlineData("사이다를 마셨다.", "사이:noun=gap, relationship")]
    [InlineData("손님이 왔다.", "손:noun=hand")]
    [InlineData("물론이죠.", "물:noun=water")]
    [InlineData("길이가 짧다. 길이 짧다.", "길:noun=road")]
    [InlineData("속도가 빠르다.", "속:noun=inside")]
    [InlineData("일과를 마쳤다.", "일:noun=work")]
    [InlineData("학교를 갔다.", "부터:particle=from / 를:particle=object")]
    [InlineData("왜 화가 났을까요? 화가 납니다. 화가 많이 나요. 화가 풀렸어요.", "화가:noun=painter")]
    [InlineData("슬리퍼를 신고 나가요.", "신고:noun=report")]
    [InlineData("산다는 게 쉽지 않아.", "게:noun=crab")]
    [InlineData("와, 진짜 재미없어요. 빨리 집에 와.", "와=and")]
    [InlineData("한국에서 온 사람이에요.", "온=whole")]
    [InlineData("비가 와요. 빨리 집에 와.", "와:expression=wow")]
    [InlineData("여행도 하고 조금 아파요.", "하고=and")]
    [InlineData("화를 내지 마세요.", "화=Tuesday")]
    [InlineData("남의 일이에요.", "남:noun=south")]
    [InlineData("마지막 열 번째예요.", "열:noun=fever")]
    [InlineData("별도로 계산해요. 별도 문의", "별:noun=star")]
    [InlineData("그건 과장된 얘기예요.", "과장님:noun=team leader<과장")]
    [InlineData("사과를 세 개 샀다.", "개:counter=counter for things")]
    public void SomethingThatOnlyLooksLikeTheNounIsNotAPlace(string text, string words) =>
        Forms(text, words).Should().BeEmpty();

    [Theory]
    [InlineData("밥을 먹고 싶어요.", "먹고 싶다:expression=to want to eat", "먹고 싶어요")]
    [InlineData("이웃에게 피해를 줬어요.", "피해 주다:verb=to cause harm", "피해를 줬어요")]
    [InlineData("막이 올랐어요.", "막 오르다:verb=to begin", "막이 올랐어요")]
    [InlineData("아침에 해가 떴어요.", "해 뜨다:verb=sun rises", "해가 떴어요")]
    [InlineData("벽에 못을 박았어요.", "못 박다:verb=to drive a nail", "못을 박았어요")]
    [InlineData("비가 오는 날이에요. 비가 와요.", "비가 오다:verb=to rain", "비가 오는")]
    [InlineData("내일 비 와요.", "비가 오다:verb=to rain", "")]
    [InlineData("한국 음식을 좋아해요.", "한국 음식:noun=Korean food", "한국 음식")]
    [InlineData("밥을 맛있게 먹었어요.", "밥을 먹다:verb=to have a meal", "")]
    [InlineData("아침밥을 먹었어요.", "밥을 먹다:verb=to have a meal", "")]
    [InlineData("오늘은 밥을 먹었어요.", "밥 먹다:verb=to have a meal", "밥을 먹었어요")]
    [InlineData("밥, 먹었어요?", "밥 먹다:verb=to have a meal", "")]
    [InlineData("사과하고 싶다.", "-고 싶다:expression=to want to")]
    public void WordsOfAPhraseStandTogether(string text, string words, string forms = "") =>
        Forms(text, words).Should().Equal(forms.Length == 0 ? [] : [forms]);

    [Fact]
    public void AnInflectedEntryIsFoundByItsSpellingAndElseByItsLemma()
    {
        Forms("어제 많이 먹었어요.", "먹었어요:verb=ate<먹다").Should().Equal("먹었어요");
        Forms("많이 먹어요.", "먹었어요:verb=ate<먹다").Should().Equal("먹어요");
        // The dictionary form is the entry meant where both could be.
        Find("Korean", "많이 먹어요.", "먹었어요:verb=ate<먹다", "먹다:verb=to eat").Select(place => place.WordId)
            .Should().Equal("먹다");
        Find("Korean", "많이 먹어요.", "먹었어요:verb=ate<먹다", "먹을게요:verb=I will eat<먹다").Should().BeEmpty();
    }

    [Fact]
    public void AfterDoingIsTheVerbAndNotTheNounSpelledLikeIt() =>
        Find("Korean", "옷을 사고 나서 집에 갔어요.", "사고:noun=accident", "사다:verb=to buy").Select(place => place.WordId)
            .Should().Equal("사다");

    [Fact]
    public void AfterAnAccidentIsTheNoun() =>
        Find("Korean", "교통 사고 나서 병원에 갔어요.", "사고:noun=accident", "사다:verb=to buy").Select(place => place.WordId)
            .Should().Equal("사고");

    [Fact]
    public void CopiesOfOneWordAreAllInTheTextAndTwoMeaningsOfOneSpellingAreNot()
    {
        WordToFind Of(string id, string meaning) => new(id, "다리", null, VocabularyPartOfSpeech.Noun, meaning);
        WordToFind School(string id, string meaning) => new(id, "학교", null, VocabularyPartOfSpeech.Noun, meaning);
        WordPlaceFinder.For([School("a", "school"), School("b", "School ")], "Korean").Find("학교에 가요.")
            .Select(place => place.WordId).Should().BeEquivalentTo("a", "b");
        WordPlaceFinder.For([Of("a", "leg"), Of("b", "bridge")], "Korean").Find("다리가 길어요.").Should().BeEmpty();
        WordPlaceFinder.For([Of("a", "leg")], "Korean").Find("다리가 길어요.").Should().BeEmpty();
    }

    // Other languages

    [Theory]
    [InlineData("German", "Der Hund schläft. Die Hundehütte ist leer.", "der Hund", "Hund")]
    [InlineData("German", "Ich stehe immer früh auf.", "immer", "immer")]
    [InlineData("German", "Das ist nimmer so. Zimmer frei.", "immer", "")]
    [InlineData("English", "Please LOOK after the cat.", "look after", "LOOK after")]
    [InlineData("English", "The catalogue is here.", "cat", "")]
    [InlineData("English", "I don't know the cat's name.", "don't / cat's", "don't cat's")]
    [InlineData("French", "J'aime l'homme aux chats.", "homme / aime", "aime homme")]
    [InlineData("Spanish", "¿Dónde está la biblioteca?", "la biblioteca / donde", "biblioteca")]
    [InlineData("English", "He saw\nthe sea.", "saw the sea", "saw the sea")]
    [InlineData("English", "Look, after that we left.", "look after", "")]
    public void AnotherLanguageIsMatchedByWholeWords(string language, string text, string words, string forms) =>
        Find(language, text, words.Split('/', StringSplitOptions.TrimEntries))
            .Select(place => place.Sentence.Substring(place.Start, place.Length))
            .Should().Equal(forms.Length == 0 ? [] : words.Contains('/') ? forms.Split(' ') : [forms]);

    [Fact]
    public void APlaceIsTheFirstSentenceWithoutTitlesAndSpeakers()
    {
        var text = "## 바다 이야기\n\n민수: 안녕하세요.\n지연: 어제\n바다에 갔어요. 바다는 추웠어요.\n민수: 바다요?\n";
        var place = Find("Korean", text, "바다:noun=sea", "민수:noun=Minsu").Should().ContainSingle().Subject;
        place.Should().Be(new WordPlace("바다", "어제 바다에 갔어요.", 1, text.IndexOf("어제", StringComparison.Ordinal), 3, 2));
    }

    [Fact]
    public void NothingIsFoundInAnEmptyTextOrWithoutWords()
    {
        Find("Korean", "  \n", "바다").Should().BeEmpty();
        Find("Korean", "바다에 가요.").Should().BeEmpty();
        Find("Korean", "바다에 가요.", "", " ", "…", "바다/해변").Should().BeEmpty();
    }

    [Fact]
    public void DecomposedHangulIsReadAsTheSameText() =>
        Forms("학교에서 배웠어요.".Normalize(NormalizationForm.FormD), "학교:noun=school").Should().Equal("학교");

    [Fact]
    public void FiveThousandWordsAgainstFiftyThousandCharactersIsQuick()
    {
        string[] sentences =
        [
            "이제 그 노래가 익숙해졌어요.", "친구들이랑 도서관까지 천천히 걸었어요.", "어제 산 옷이 마음에 들지 않아서 바꾸고 싶어요.",
            "할머니께서 만들어 주신 김치를 먹으면서 옛날이야기를 들었습니다.", "비가 오는 날에는 집에서 책을 읽는 게 제일 좋아요.",
        ];
        var syllables = "가나다라마바사아자차카파하고노도로모보소오조초코토포호구누두루무부수우주".ToCharArray();
        var random = new Random(5);
        var words = new List<WordToFind>();
        for (var index = 0; index < 5000; index++)
        {
            var term = string.Concat(Enumerable.Range(0, 2 + index % 3).Select(_ => syllables[random.Next(syllables.Length)]));
            words.Add(index % 3 == 0
                ? new($"w{index}", term + "하다", null, VocabularyPartOfSpeech.Verb, "to do")
                : new($"w{index}", term, null, VocabularyPartOfSpeech.Noun, "thing"));
        }
        words.Add(Word("익숙하다:adjective=to be familiar"));
        var text = new StringBuilder();
        for (var index = 0; text.Length < 50_000; index++)
            text.Append(sentences[index % sentences.Length]).Append(index % 8 == 7 ? "\n\n" : " ");
        WordPlaceFinder.For(words.Take(50), "Korean").Find(text.ToString()[..1000]);

        var clock = Stopwatch.StartNew();
        var finder = WordPlaceFinder.For(words, "Korean");
        var built = clock.Elapsed;
        var found = finder.Find(text.ToString());
        output.WriteLine($"index {built.TotalMilliseconds:F0} ms, text {(clock.Elapsed - built).TotalMilliseconds:F0} ms, found {found.Count}");

        found.Should().Contain(place => place.WordId == "익숙하다");
        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(3));
    }
}
