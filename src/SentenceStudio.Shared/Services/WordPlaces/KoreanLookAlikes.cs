using System.Collections.Frozen;
using SentenceStudio.Services.DailyReview;

namespace SentenceStudio.Services.WordPlaces;

/// <summary>
/// What spelling alone does not tell apart in Korean, as reviewed lists: words of one spelling with
/// several meanings, and forms that are more often another word. Each entry costs a place that is
/// right and saves several that are wrong.
/// </summary>
internal static class KoreanLookAlikes
{
    /// <summary>
    /// Words of one spelling and several common meanings. Such a word is looked for only when the
    /// learner's meaning is the one a text nearly always has (after the colon); never when none is.
    /// </summary>
    private static readonly FrozenDictionary<string, string[]> Meanings = new Dictionary<string, string[]>(
        ("이 그 저 수 거 데 지 채 뿐 네 제 내 안 눈 배 차 병 시 상 장 반 절 초 팔 감 벌 종 창 표 회 개 대 점 풀 굴 줄 중 달 등 간 탈 김 "
            + "원 분 명 번 참 전 후 양 정 성 조 주 자 기 사 오 삼 육 칠 구 십 백 천 만 한 두 세 적 선 본 철 향 편 면 판 살 층 잔 권 마 "
            + "사과 다리 가지 거리 기사 이상 인상 수도 연기 동기 시기 차다 세다 지다 감다 배다 매다 이르다 쓰다 들다 걸리다 치다 붓다")
            .Split(' ').Select(term => KeyValuePair.Create(term, Array.Empty<string>())))
    {
        ["말"] = ["word", "words", "speech", "talk", "language", "saying"],
        ["일"] = ["work", "job", "task", "matter", "thing", "affair", "business"],
        ["약"] = ["medicine", "drug", "pill", "medication"],
        ["날"] = ["day", "date"],
        ["못"] = ["cannot", "can't", "not", "unable"],
        ["위"] = ["above", "top", "on", "up"],
        ["신"] = ["shoe", "shoes", "footwear"],
        ["곳"] = ["place", "spot"],
        ["시장"] = ["market"],
        ["의사"] = ["doctor", "physician"],
        ["가장"] = ["most", "the most"],
        ["이사"] = ["move", "moving", "move house"],
        ["인사"] = ["greeting", "greetings", "hello", "bow"],
        ["머리"] = ["head", "hair"],
        ["밤"] = ["night", "evening"],
        ["해"] = ["sun"],
        ["새"] = ["bird"],
        ["키"] = ["height", "tall"],
        ["타다"] = ["ride", "take", "board", "get on", "get in"],
        ["싸다"] = ["cheap", "inexpensive"],
        ["달다"] = ["sweet"],
        ["바르다"] = ["apply", "spread", "put on"],
        ["부르다"] = ["call", "sing"],
        ["맞다"] = ["right", "correct", "fit", "match"],
        ["남"] = ["other", "others", "other people", "stranger", "strangers"],
        ["화"] = ["anger"],
        ["열"] = ["fever", "heat"],
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Nouns found only with a particle: alone they are a number, a form of a verb or "about".</summary>
    public static readonly FrozenSet<string> OnlyWithParticle = Set("일 산 약 날 해 새 열 게 화가");

    /// <summary>Nouns in 다, which a word without a part of speech could be.</summary>
    public static readonly FrozenSet<string> NounsInDa =
        Set("바다 사이다 판다 캐나다 수다 소다 베란다 우간다 르완다 에어로다 겨울바다 밤바다 우크라이나다");

    /// <summary>Nouns whose 하다 is another word (이상하다 is "strange", 사과하다 "to apologize").</summary>
    public static readonly FrozenSet<string> OtherWithHada = Set("이상 사과 안녕 차지 가지 자기 다정 과장");

    /// <summary>
    /// Tokens that look like a noun and a particle and are more often another word, or are both.
    /// </summary>
    private static readonly FrozenSet<string> NotANoun = Set(
        "길이 종이 벌이 많이 같이 굳이 깊이 높이 넓이 놀이 먹이 "
        + "회의 강의 주의 거의 동의 논의 합의 정의 창의 예의 호의 "
        + "정도 온도 속도 강도 각도 포도 지도 수도 기도 파도 제도 태도 시도 효도 도로 대로 바로 새로 서로 따로 가로 세로 별로 실로 "
        + "불만 비만 대만 그만 이만 저만 자만 낭만 물만 별도 "
        + "성과 일과 안과 내과 외과 학과 통과 결과 전과 교과 "
        + "남은 남을 낮은 적은 숨은 젖은 신은 신을 신의 신이 검은 품은 안은 안을 감은 담은 담을 죽은 죽을 죽이 죽도 굽은 볼을 물을때 "
        + "해마다 나는 가는 파는 사는 자는 주는 피는 새는 차는 개는 배는 비는 지는 매는 "
        + "경기도 정치가 사이다 언제나 아이고 어디나 누구나 길가 물가 불가 평가 정가 "
        + "손가 시가 국가 휴가 추가 작가 화가");

    /// <summary>
    /// Tokens that look like a form of a verb or adjective and are more often another word. They are
    /// the word only where the next one says so (사고 싶어요, 가지 마세요), with their particles too.
    /// </summary>
    private static readonly FrozenSet<string> NotAPredicate = Set(
        "가지 가게 가나 가든 가구 사고 사기 사지 사실 사신 사자 사라 자기 자신 자라 자지 자고로 타자 타지 차고 차지 차도 차기 "
        + "하나 하지만 하기야 나는 나도 나라 나라고 나라는 나라면 나라니 나지 나니 나네 내게 내면 내지 내기 내도 보고서 보기 보다 보지 "
        + "주기 주자 주지 두지 오기 오지 오자 지고 지면 지게 지지 지도 지지 서면 서서 서기 세기 대지 대면 대기 크기 되게 "
        + "잡지 신고 참고 남자 감기 담기 업자 열기 물기 살기 안기 감자 살지도 "
        + "그런 그런데 그런데요 그래서 그래도 그러면 그러니까 그러니 그러며 그럴 그래 그렇지만 그렇게 그렇지 "
        + "이런 이런데 이래 이래서 이래도 이러면 이렇게 이럴 저런 저렇게 저래 어떤 어떻게 어때 어떨 "
        + "지난 다른 오른 어린이 원한 이른 모자라 고른 바른 기른 그른 대한 관한 통해 인한 위한 보니 해보 안다 산다 잔다 "
        + "그리고 그린 이어 이은 나서 나면서 내고 배고 배기 메기 베개 매기 피고 비기 비서 비고 비자 비지 재고 재기 치고 찌개 무신");

    /// <summary>것 as it is spoken, with what follows it (갈 건데, 할 거니까, 그런 걸까): also spellings of 걸다.</summary>
    private static readonly FrozenSet<string> SpokenThing = Set("걸 걸래 건데 건데요 건데도 건가 건가요 건지 건지도 걸요 걸까 걸까요 걸로 거네 거네요 거니 거니까 거니까요 거냐 거냐고 거는 "
        + "거라 거라고 거라고요 거라는 거라니 겁니다 겁니까 겁니다만");

    /// <summary>
    /// Terms that are a particle when the learner's meaning says so. Alone in a text they are something
    /// else: 하고 is 하다.
    /// </summary>
    private static readonly FrozenSet<string> Particles = Set("과 고 도 은 는 을 를 에 의 로 만 하고");

    private static readonly string[] ParticleMeanings =
        ["and", "with", "also", "too", "as well", "to", "at", "in", "of", "by", "only", "marker", "particle", "topic", "subject", "object"];

    /// <summary>Terms that alone are nearly always a form of a verb: 서 있다, 한국에서 온 사람.</summary>
    private static readonly FrozenSet<string> NeverAlone = Set("서 온 와 가");

    /// <summary>Parts of a phrase that are another word with a particle: 안 하다 is not in 안에서 하는, nor 들어 있다 in 들어가 있는.</summary>
    private static readonly FrozenSet<string> WithoutParticle = Set("안 잘 다 더 덜 꼭 또 좀 왜 들어 돌아 걸어 찾아 넘어 살아 내려 올라 따라");

    /// <summary>Nouns in 지, which what follows 지 in "do not" is not said of: 아버지 마시는 커피.</summary>
    private static readonly FrozenSet<string> NounsInJi =
        Set("단지 강아지 송아지 편지 휴지 바지 돼지 반지 먼지 이미지 페이지 메시지 소시지 오렌지");

    /// <summary>A verb before a noun, or a noun with its particle (신을 is 신다 or shoes): the verb only when the next word says so.</summary>
    private static readonly FrozenSet<string> ModifierOrNoun = Set("신을 신은 남을 담을 담은 안을 안은 감을 감은 품을 품은 굴을 길은 말은 물은 볼은 살은");

    /// <summary>The forms of one syllable that are nearly always the verb or adjective.</summary>
    public static readonly FrozenSet<string> ShortForms = Set("큰 긴 먼 된 될 돼 봐 줘 써 둬");

    /// <summary>
    /// Common verbs that share forms with others. The learner may not have the other one, so its
    /// presence in the language is known here: 사는 is 살다 as well as 사다, and then neither is found.
    /// </summary>
    public static readonly string[] Rivals = Split(
        "주다 살다 사다 듣다 들다 걷다 걸다 갈다 가다 날다 나다 쓸다 쓰다 팔다 파다 묻다 물다 빌다 불다 알다 안다 말다 마르다 달다 길다 밀다 놀다 "
        + "자라다 자다 가지다 나서다 나오다 나가다 사라지다 모자라다 지나다 지니다 웃기다 벗기다 맡기다 쫓기다 뺏기다 씻기다 안기다 남기다 신기다 "
        + "감기다 숨기다 굶기다 넘기다 담기다 굴다 구르다 얼다 열다 돌다 털다 떨다 벌다 늘다 덜다 낳다 낫다 이기다 비기다 보내다 지내다 들르다 들리다 마시다 돌아보다 알아보다 부시다 펴다");

    /// <summary>The verb that a shared form nearly always is, and the rarer one.</summary>
    private static readonly FrozenSet<(string, string)> Commoner = new[]
    {
        ("듣", "들"), ("가", "갈"), ("쓰", "쓸"), ("팔", "파"), ("묻", "물"), ("알", "안"), ("마르", "말"), ("놀", "노"), ("열", "여"),
    }.ToFrozenSet();

    /// <summary>What comes before 들어요 when it is 들다: 마음에 들어요, 힘이 들었어요.</summary>
    private static readonly FrozenSet<string> BeforeDeulda = Set(
        "마음에 맘에 힘 힘이 힘도 잠 잠이 잠에 손 손을 손들 돈 돈이 나이 나이가 정 정이 감기 감기가 병 병이 예 예를 가방을 짐을 철 철이 고개를 "
        + "머리를 물이 편을 편 보험을 적금을 시간이 생각이 기분이 느낌이 햇빛이 단풍이");

    /// <summary>What comes after 들어 when it is 듣다.</summary>
    private static readonly string[] AfterHeard = Split("봐 봤 보세 보면 보니 보고 보셨 주 줘 줬 드");

    /// <summary>The stems that also help the verb before them: 가 보세요 is "try", 도와 주세요 is no giving.</summary>
    private static readonly FrozenSet<string> Helpers = Set("보 주 두 내 놓 버리 대");

    /// <summary>How a verb ends before a helper: 숨겨 주세요, 맡겨 두었다.</summary>
    private const string BeforeHelper = "아어여해와워져려겨켜쳐셔춰둬러써꺼켜펴혀";

    private static readonly string[] AfterGo = Split("싶 있 나서 나니 나면 난 계 말");
    private static readonly string[] AfterGoSure = Split("싶 있 계");
    private static readonly string[] AfterJi = Split("않 마 말 못 아니");
    private static readonly string[] AfterGe = Split("되 돼 됐 된 될 됩");
    private static readonly string[] AfterGi = Split("때문 전 위해 위한 시작 쉽 쉬 어렵 어려 좋 힘들 싫 바라 바랍 직전 편 불편");
    private static readonly string[] AfterModifier = Split("적 후 뒤 것 거 게 다음 채 지");
    private static readonly string[] AfterFuture = Split("수 때 거 것 게 줄 뿐 만큼 예정 생각 텐데 정도 계획 시간 필요 사람 곳");

    public static bool HasOneMeaning(string term, string? meaning) =>
        !Meanings.TryGetValue(term, out var known) || known.Any(gloss => Says(meaning, gloss));

    public static bool IsAnotherWord(ReadOnlySpan<char> token) =>
        NotANoun.GetAlternateLookup<ReadOnlySpan<char>>().Contains(token);

    public static bool IsAnotherPredicate(ReadOnlySpan<char> token)
    {
        var lookup = NotAPredicate.GetAlternateLookup<ReadOnlySpan<char>>();
        if (lookup.Contains(token))
            return true;
        for (var length = 2; length < token.Length; length++)
            if (lookup.Contains(token[..length]) && KoreanWordForms.IsParticle(token[length - 1], token[length..], shortNoun: false))
                return true;
        return false;
    }

    public static bool CouldBeNoun(ReadOnlySpan<char> token) =>
        ModifierOrNoun.GetAlternateLookup<ReadOnlySpan<char>>().Contains(token);

    public static bool IsBound(string term, string? meaning, bool isVerb) =>
        !isVerb && NeverAlone.Contains(term) || Particles.Contains(term)
            && (string.IsNullOrWhiteSpace(meaning) || ParticleMeanings.Any(gloss => Says(meaning, gloss)));

    /// <summary>Whether a phrase's word before the last stands as it is.</summary>
    public static bool StandsAlone(string word, string last) => word switch
    {
        // The nail and the curtain, in the phrases they are in.
        "못" => last is not ("박" or "박히" or "뽑" or "빼" or "치"),
        "막" => last is not ("내리" or "올리" or "올라가" or "오르" or "열" or "열리" or "닫" or "닫히"),
        // 해 보다 is no sun, 해 뜨다 is.
        "해" => last is "보" or "주",
        _ => WithoutParticle.Contains(word),
    };

    /// <summary>가는 is nearly always 가다, and 가는 허리 is not: with both words known, neither is found.</summary>
    public static bool IsGoingOrThin(string stem, ReadOnlySpan<char> token) => stem is "가늘" && token.StartsWith("가는");

    /// <summary>Whether a bare 신고 is 신다 and no report: 슬리퍼를 신고, 양말 신고.</summary>
    public static bool IsWearing(string noun, ReadOnlySpan<char> token, ReadOnlySpan<char> previous) =>
        noun is "신고" && token.Length == 2
            && (previous.EndsWith("을") || previous.EndsWith("를") || previous is "신발" or "양말" or "구두" or "운동화" or "슬리퍼" or "부츠" or "안" or "잘");

    /// <summary>Whether the token is a commoner word the stem is spelled like: 것 and its ending for 걸다.</summary>
    public static bool IsCommonerWord(string stem, ReadOnlySpan<char> token, ReadOnlySpan<char> previous) => stem switch
    {
        // 전화를 걸 수 있어요 has its object; 그런 걸 수도 있어요 has not.
        "걸" when token is "걸" => !(previous.EndsWith("를") || previous is "전화"),
        "걸" => SpokenThing.GetAlternateLookup<ReadOnlySpan<char>>().Contains(token),
        // 언제 갈 건지는: after a modifier.
        "건지" => token is ("건지" or "건지는" or "건지도") && previous.Length > 0 && KoreanFormRules.FinalOf(previous[^1]) is (4 or 8),
        _ => false,
    };

    /// <summary>
    /// Whether a form in 려 without 고 or 면 is "about to" (먹으려 했어요). Alone it is another verb: 내려 is 내리다, 돌려 돌리다.
    /// </summary>
    public static bool IsAboutTo(ReadOnlySpan<char> token, ReadOnlySpan<char> next) =>
        next is not ("하나" or "하지만") && (next is not ("한" or "할" or "해") || token.EndsWith("으려")) && next.Length > 0 && next[0] is ('하' or '해' or '했' or '한' or '할' or '합')
            && KoreanWordForms.MakesVerb(next);

    /// <summary>Whether 마시- is 말다 said politely, and no drinking: 아프지 마시고.</summary>
    public static bool IsDont(string stem, ReadOnlySpan<char> previous) =>
        stem is "마시" && previous.Length > 1 && previous[^1] == '지' && !previous.EndsWith("까지") && !previous.EndsWith("아버지")
            && !NounsInJi.GetAlternateLookup<ReadOnlySpan<char>>().Contains(previous);

    public static bool IsCommoner(string stem, string rival) => Commoner.Contains((stem, rival));

    /// <summary>Whether 들어, 들어요 or 들었어요 is more likely 들다: after 마음에 (or 마음에 꼭), before 보여요.</summary>
    public static bool IsDeulda(ReadOnlySpan<char> token, ReadOnlySpan<char> previous, ReadOnlySpan<char> beforePrevious, ReadOnlySpan<char> next)
    {
        var lookup = BeforeDeulda.GetAlternateLookup<ReadOnlySpan<char>>();
        return lookup.Contains(previous) || lookup.Contains(beforePrevious) || token is "들어" && !StartsWithAny(next, AfterHeard);
    }

    /// <summary>
    /// Whether the verb only helps the one before it (가 보세요, 걷다 보면), which is another meaning than its
    /// own. 보다 entered as "to try" is that meaning.
    /// </summary>
    public static bool IsHelping(string stem, string? meaning, ReadOnlySpan<char> token, ReadOnlySpan<char> previous)
    {
        if (previous.IsEmpty || !Helpers.Contains(stem) || stem is "보" && Says(meaning, "try"))
            return false;
        return BeforeHelper.Contains(previous[^1]) || previous is "가" or "나가" or "찾아가"
            || stem is "보" && previous.Length > 1 && previous[^1] == '다' && (token.StartsWith("보면") || token.StartsWith("보니"));
    }

    /// <summary>
    /// Whether the next word shows that a token in 고, 지, 게 or 기 is a verb: 사고 싶어요, 가지 마세요, 가게 됐어요, 자기 전에.
    /// </summary>
    public static bool SaysPredicate(ReadOnlySpan<char> token, ReadOnlySpan<char> previous, ReadOnlySpan<char> next) => token.Length > 1 && token[^1] switch
    {
        // 그리고 나서 is "and then", 사고 나서 "after an accident" unless something is bought.
        '고' => StartsWithAny(next, token is "그리고" || token is "사고" && !IsObject(previous) ? AfterGoSure : AfterGo)
            || token is "사고" && next.StartsWith("말"),
        '지' => StartsWithAny(next, AfterJi),
        '게' => StartsWithAny(next, AfterGe),
        '기' => StartsWithAny(next, AfterGi),
        _ => false,
    };

    private static bool IsObject(ReadOnlySpan<char> word) =>
        word.Length > 1 && word[^1] is ('을' or '를' or '도') && word is not ("마을" or "가을" or "노을");

    public static bool FollowsModifier(ReadOnlySpan<char> next) => StartsWithAny(next, AfterModifier);

    public static bool FollowsFuture(ReadOnlySpan<char> next) => StartsWithAny(next, AfterFuture);

    private static bool StartsWithAny(ReadOnlySpan<char> next, string[] starts)
    {
        foreach (var start in starts)
            if (next.StartsWith(start, StringComparison.Ordinal))
                return true;
        return false;
    }

    /// <summary>Whether the learner's meaning has the gloss as words of its own.</summary>
    private static bool Says(string? meaning, string gloss)
    {
        for (var at = meaning?.IndexOf(gloss, StringComparison.OrdinalIgnoreCase) ?? -1; at >= 0;
            at = meaning!.IndexOf(gloss, at + 1, StringComparison.OrdinalIgnoreCase))
            if ((at == 0 || !char.IsLetter(meaning![at - 1]))
                && (at + gloss.Length == meaning!.Length || !char.IsLetter(meaning[at + gloss.Length])))
                return true;
        return false;
    }

    private static string[] Split(string words) => words.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static FrozenSet<string> Set(string words) => Split(words).ToFrozenSet(StringComparer.Ordinal);
}
