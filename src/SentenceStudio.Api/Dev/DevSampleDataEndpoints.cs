using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SentenceStudio.Api.Auth;
using SentenceStudio.Contracts;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Dev;

/// <summary>
/// <c>POST /api/v1/dev/sample-data?set=basic|languages|many|reading</c>: gives the signed-in local test
/// account a named data set so a session stack can reach the screens that need vocabulary and
/// history. <c>scripts/session-stack.sh seed [set]</c> calls it.
/// </summary>
/// <remarks>
/// <para>
/// The sets: <c>basic</c> (the default) is a Korean skill, a resource of ten words and six quiz
/// answers. <c>languages</c> adds a Spanish skill and resource of ten words and puts Spanish
/// among the profile's study languages, so the study-language toggle and target-language
/// scoping have two languages to show. <c>many</c> adds 30 Korean lists of 100 words (3,000
/// words, ten answered in each list), for screens that do work per word. <c>reading</c> adds
/// three texts for the Reading activity, one of each shape a transcript takes: scenes with
/// speakers, paragraphs, and one unbroken run of sentences.
/// <c>languages</c>, <c>many</c> and <c>reading</c> include <c>basic</c>.
/// </para>
/// <para>
/// Mapped only in Development with <c>DevSampleData:Enabled</c> on, which only the session stack
/// sets, and it serves only the fixture accounts in <see cref="DevTestAccountSeeder.Accounts"/>.
/// The owner is the signed-in profile; every write is for that owner. Each part is tagged, so
/// running a set again adds nothing, and a set cut short is finished by the next run.
/// </para>
/// </remarks>
public static class DevSampleDataEndpoints
{
    public const string SettingKey = "DevSampleData:Enabled";
    public const string Route = "/api/v1/dev/sample-data";

    /// <summary>Tags the basic resource, so a second run finds it.</summary>
    public const string ResourceTag = "session-stack-sample";

    /// <summary>Tags the Spanish resource of the <c>languages</c> set.</summary>
    public const string SpanishTag = "session-stack-spanish";

    /// <summary>Tags each list of the <c>many</c> set.</summary>
    public const string ManyTag = "session-stack-many";

    /// <summary>Tags each text of the <c>reading</c> set.</summary>
    public const string ReadingTag = "session-stack-reading";

    public const string BasicSet = "basic";
    public const string ReadingSet = "reading";
    public const string LanguagesSet = "languages";
    public const string ManySet = "many";

    internal const int ManyLists = 30;
    internal const int ManyWordsPerList = 100;
    internal const int ManyAnswersPerList = 10;

    internal static readonly (string Korean, string English)[] Words =
    [
        ("커피", "coffee"),
        ("물", "water"),
        ("우유", "milk"),
        ("빵", "bread"),
        ("케이크", "cake"),
        ("주문하다", "to order"),
        ("마시다", "to drink"),
        ("맛있다", "to be delicious"),
        ("따뜻하다", "to be warm"),
        ("얼마예요", "how much is it")
    ];

    internal static readonly (string Spanish, string English)[] SpanishWords =
    [
        ("el café", "coffee"),
        ("el agua", "water"),
        ("la leche", "milk"),
        ("el pan", "bread"),
        ("el pastel", "cake"),
        ("pedir", "to order"),
        ("beber", "to drink"),
        ("rico", "delicious"),
        ("caliente", "hot"),
        ("¿cuánto cuesta?", "how much is it")
    ];

    private const string Transcript =
        "손님: 안녕하세요. 따뜻한 커피 한 잔 주세요.\n" +
        "직원: 네. 빵이나 케이크도 주문하시겠어요?\n" +
        "손님: 케이크 하나 주세요. 얼마예요?\n" +
        "직원: 만 원이에요. 맛있게 드세요.";

    private const string Translation =
        "Customer: Hello. One warm coffee, please.\n" +
        "Staff: Sure. Would you also like to order bread or cake?\n" +
        "Customer: One cake, please. How much is it?\n" +
        "Staff: It's ten thousand won. Enjoy.";

    // A story in scenes: "##" opens a scene and a name with a colon opens a speaker's line.
    internal const string StoryTitle = "A camera under the chair";
    internal const string StoryTranscript =
        "##Scene 1 · At the café\n" +
        "민지: 저기요, 혹시 이 카메라 주인이세요?\n" +
        "준호: 아, 네! 제 거예요. 정말 감사합니다.\n" +
        "민지: 의자 밑에 있었어요. 사진 찍는 거 좋아하세요?\n" +
        "준호: 네, 주말마다 사진을 찍으러 다녀요.\n" +
        "민지: 저도요. 오늘은 날씨가 좋아서 나왔어요.\n" +
        "준호: 그럼 같이 한 장 찍을까요?\n" +
        "\n" +
        "##Scene 2 · Looking at the photo\n" +
        "민지: 와, 잘 나왔네요. 저한테도 보내 주세요.\n" +
        "준호: 물론이죠. 번호 좀 알려 주시겠어요?\n" +
        "민지: 여기요. 다음 주말에도 같이 찍어요.\n" +
        "준호: 좋아요. 그때 봐요!";

    // A talk in paragraphs: a blank line ends a paragraph, a single line break inside a sentence
    // does not, and one paragraph is only a quoted line.
    internal const string TalkTitle = "Starting again";
    internal const string TalkTranscript =
        "자, 오늘은 새해 계획에 대해서 이야기해 볼게요. 여러분은 올해 어떤 계획을 세우셨어요?\n" +
        "\n" +
        "저는 매일 아침 30분씩 걷기로 했어요. 그런데 솔직히 말하면, 일주일쯤 지나니까 벌써\n" +
        "귀찮아지더라고요. 비가 오는 날에는 더 나가기 싫었어요.\n" +
        "\n" +
        "“오늘 하루쯤은 쉬어도 괜찮겠지?”\n" +
        "\n" +
        "이런 생각이 들면 저는 그냥 쉬어요. 대신 다음 날 다시 시작해요. 계획은 완벽하게 지키는 것보다 " +
        "다시 시작하는 것이 더 중요하다고 생각해요. 여러분도 포기하지 말고 다시 시작해 보세요. " +
        "그럼 다음 시간에 또 만나요.";

    // One run of sentences with no paragraph breaks, speakers or scenes.
    internal const string RunTitle = "A walk by the river";
    internal const string RunTranscript =
        "저는 주말에 강을 따라 걷는 것을 좋아해요. 아침 일찍 나가면 사람이 별로 없어요. " +
        "강 옆에는 큰 나무가 많이 있어요. 가끔 새들이 노래하는 소리도 들려요. " +
        "걷다가 힘들면 벤치에 앉아서 쉬어요. 그때 마시는 물은 정말 시원해요. " +
        "집에 돌아오는 길에는 빵집에 들러요. 갓 구운 빵 냄새가 참 좋아요. " +
        "이렇게 걷고 나면 기분이 좋아져요. 다음 주에도 또 걸을 거예요.";

    private const string SpanishTranscript =
        "Cliente: Hola. Un café caliente, por favor.\n" +
        "Camarero: Claro. ¿Quiere pedir pan o pastel también?\n" +
        "Cliente: Un pastel, por favor. ¿Cuánto cuesta?\n" +
        "Camarero: Son cinco euros. ¡Que aproveche!";

    private const string SpanishTranslation =
        "Customer: Hello. One hot coffee, please.\n" +
        "Waiter: Sure. Would you also like to order bread or cake?\n" +
        "Customer: One cake, please. How much is it?\n" +
        "Waiter: It's five euros. Enjoy!";

    public static bool IsEnabled(IConfiguration configuration, IHostEnvironment environment) =>
        environment.IsDevelopment()
        && string.Equals(configuration[SettingKey]?.Trim(), "true", StringComparison.OrdinalIgnoreCase);

    public static WebApplication MapDevSampleDataEndpoints(this WebApplication app)
    {
        if (IsEnabled(app.Configuration, app.Environment))
        {
            app.MapPost(Route, SeedAsync).RequireAuthorization();
        }
        return app;
    }

    private static async Task<IResult> SeedAsync(
        string? set,
        ClaimsPrincipal user,
        UserManager<ApplicationUser> userManager,
        SkillProfileRepository skills,
        LearningResourceRepository resources,
        VocabularyProgressService progress,
        ApplicationDbContext db,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger(typeof(DevSampleDataEndpoints));
        var name = string.IsNullOrWhiteSpace(set) ? BasicSet : set.Trim().ToLowerInvariant();
        if (name is not (BasicSet or LanguagesSet or ManySet or ReadingSet))
        {
            return Results.Problem($"There is no sample-data set \"{set}\": the sets are basic, languages, many and reading.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var ownerId = user.FindFirstValue(AuthClaimTypes.UserProfileId);
        var account = user.FindFirstValue(ClaimTypes.NameIdentifier) is { } userId
            ? await userManager.FindByIdAsync(userId)
            : null;
        if (string.IsNullOrWhiteSpace(ownerId) || account is null || account.UserProfileId != ownerId)
        {
            logger.LogWarning("Sample data refused: the request has no profile of its own.");
            return Results.Unauthorized();
        }

        if (!DevTestAccountSeeder.Accounts.Any(fixture =>
                string.Equals(fixture.Email, account.Email, StringComparison.OrdinalIgnoreCase)))
        {
            return Results.Problem("Sample data is only for the local test accounts.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        var seeder = new Seeder(ownerId, skills, resources, progress, cancellationToken);
        var parts = new List<DevSampleDataPart>();
        try
        {
            parts.Add(await seeder.ListAsync("basic", "Korean", ResourceTag,
                new SkillProfile
                {
                    Title = "Ordering at a café",
                    Description = "Ask for drinks and food, and ask what it costs.",
                    Language = "Korean"
                },
                [("At the café", Words, Transcript, Translation)], answersPerList: 6));

            if (name == LanguagesSet)
            {
                parts.Add(await seeder.ListAsync("spanish", "Spanish", SpanishTag,
                    new SkillProfile
                    {
                        Title = "Pedir en un café",
                        Description = "Ask for drinks and food in Spanish, and ask what it costs.",
                        Language = "Spanish"
                    },
                    [("En el café", SpanishWords, SpanishTranscript, SpanishTranslation)], answersPerList: 4));
                parts.Add(await AddStudyLanguageAsync(db, ownerId, "Spanish", cancellationToken));
            }

            if (name == ManySet)
            {
                var lists = ManyWordLists();
                parts.Add(await seeder.ListAsync("many", "Korean", ManyTag,
                    new SkillProfile
                    {
                        Title = "Everyday vocabulary (many words)",
                        Description = "Thirty practice lists of a hundred words each (session stack sample data).",
                        Language = "Korean"
                    },
                    lists, answersPerList: ManyAnswersPerList));
            }

            if (name == ReadingSet)
            {
                parts.Add(await seeder.ListAsync("reading", "Korean", ReadingTag,
                    new SkillProfile
                    {
                        Title = "Reading practice",
                        Description = "Three texts for the Reading activity (session stack sample data).",
                        Language = "Korean"
                    },
                    [
                        (StoryTitle,
                            [("카메라", "camera"), ("정말", "really"), ("사진", "photo"), ("주말마다", "every weekend"),
                                ("날씨가", "the weather"), ("같이", "together")],
                            StoryTranscript, null),
                        (TalkTitle,
                            [("새해", "New Year"), ("계획에", "about a plan"), ("매일", "every day"),
                                ("솔직히", "honestly"), ("생각이", "a thought"), ("대신", "instead")],
                            TalkTranscript, null),
                        (RunTitle,
                            [("주말에", "on the weekend"), ("나무가", "trees"), ("가끔", "sometimes"),
                                ("벤치에", "on a bench")],
                            RunTranscript, null),
                    ],
                    answersPerList: 3,
                    mediaTypes: new Dictionary<string, string>
                    {
                        [StoryTitle] = "Other", [TalkTitle] = "Podcast", [RunTitle] = "Article",
                    }));
            }
        }
        catch (SampleDataException failure)
        {
            return Results.Problem(failure.Message, statusCode: StatusCodes.Status500InternalServerError);
        }

        logger.LogInformation("Sample data set {Set}: {Added} part(s) added, {Present} already present.",
            name, parts.Count(part => !part.AlreadyPresent), parts.Count(part => part.AlreadyPresent));
        return Results.Ok(new DevSampleDataResult(name, parts.All(part => part.AlreadyPresent), parts));
    }

    /// <summary>
    /// Puts <paramref name="language"/> among the owner's study languages (the profile's
    /// comma-separated list), keeping the current target language first. Only the owner's row.
    /// </summary>
    private static async Task<DevSampleDataPart> AddStudyLanguageAsync(
        ApplicationDbContext db, string ownerId, string language, CancellationToken cancellationToken)
    {
        var profile = await db.UserProfiles.FirstOrDefaultAsync(row => row.Id == ownerId, cancellationToken)
            ?? throw new SampleDataException("The signed-in profile was not found.");
        var current = profile.TargetLanguagesList;
        var present = current.Contains(language, StringComparer.OrdinalIgnoreCase);
        if (!present)
        {
            // The setter keeps TargetLanguage on the first entry, which stays the current one.
            profile.TargetLanguagesList = [.. current, language];
            await db.SaveChangesAsync(cancellationToken);
        }
        return new DevSampleDataPart("study-languages", present, language, null, 0, 0,
            [.. profile.TargetLanguagesList], 0);
    }

    /// <summary>
    /// 30 lists of 100 Korean-looking words, the same every time and all different from each
    /// other and from <see cref="Words"/>: three syllables each, numbered in English.
    /// </summary>
    internal static IReadOnlyList<(string Title, (string Target, string Native)[] Words, string? Transcript, string? Translation)> ManyWordLists()
    {
        string[] syllables =
        [
            "가", "나", "다", "라", "마", "바", "사", "아", "자", "차", "카", "타", "파", "하",
            "고", "노", "도", "로", "모", "보", "소", "오", "조", "초", "코", "토", "포", "호",
            "구", "누", "두", "루", "무", "부", "수", "우", "주", "추", "쿠", "투"
        ];
        var taken = new HashSet<string>(Words.Select(word => word.Korean), StringComparer.Ordinal);
        var lists = new List<(string, (string, string)[], string?, string?)>(ManyLists);
        var index = 0;
        var serial = 0;
        for (var list = 1; list <= ManyLists; list++)
        {
            var words = new (string, string)[ManyWordsPerList];
            for (var position = 0; position < ManyWordsPerList; position++)
            {
                string term;
                do
                {
                    // Unique for the first 40^3 indexes: each index is its own three digits.
                    var count = syllables.Length;
                    term = syllables[index % count]
                        + syllables[index / count % count]
                        + syllables[(index / (count * count) + index) % count];
                    index++;
                }
                while (!taken.Add(term));
                serial++;
                words[position] = (term, $"practice word {serial:0000}");
            }
            lists.Add(($"Practice list {list:00}", words, null, null));
        }
        return lists;
    }

    /// <summary>The writes of one sample part, every one for <c>ownerId</c>.</summary>
    private sealed class Seeder(
        string ownerId,
        SkillProfileRepository skills,
        LearningResourceRepository resources,
        VocabularyProgressService progress,
        CancellationToken cancellationToken)
    {
        /// <summary>
        /// One skill and its word lists, each list a resource tagged <paramref name="tag"/>. A
        /// list whose title is already there with that tag is left as it is; the skill is made
        /// only when no list of the part is there yet.
        /// </summary>
        public async Task<DevSampleDataPart> ListAsync(
            string part, string language, string tag, SkillProfile skill,
            IReadOnlyList<(string Title, (string Target, string Native)[] Words, string? Transcript, string? Translation)> lists,
            int answersPerList, IReadOnlyDictionary<string, string>? mediaTypes = null)
        {
            var existing = (await resources.GetAllResourcesLightweightAsync(userProfileId: ownerId))
                .Where(resource => resource.Tags?.Contains(tag, StringComparison.Ordinal) == true)
                .ToList();
            var missing = lists.Where(list => !existing.Any(resource =>
                string.Equals(resource.Title, list.Title, StringComparison.Ordinal))).ToList();
            if (missing.Count == 0)
            {
                return new DevSampleDataPart(part, true, language, null, existing.Count, 0, [], 0);
            }

            var skillId = existing.Select(resource => resource.SkillID)
                .FirstOrDefault(id => !string.IsNullOrEmpty(id));
            if (string.IsNullOrEmpty(skillId))
            {
                skillId = await skills.SaveAsync(skill, ownerId, triggerSync: false);
                if (string.IsNullOrEmpty(skillId))
                    throw new SampleDataException($"The {part} skill could not be saved.");
            }

            var wordCount = 0;
            var answers = 0;
            var sample = new List<string>();
            foreach (var list in missing)
            {
                var resource = new LearningResource
                {
                    Title = list.Title,
                    Description = "Session stack sample data.",
                    MediaType = mediaTypes?.GetValueOrDefault(list.Title) ?? "Vocabulary List",
                    Language = language,
                    Transcript = list.Transcript,
                    Translation = list.Translation,
                    SkillID = skillId,
                    Tags = $"vocabulary,{tag}"
                };
                var words = list.Words.Select(word => new VocabularyWord
                {
                    TargetLanguageTerm = word.Target,
                    NativeLanguageTerm = word.Native
                }).ToList();
                var created = await resources.CreateOwnedResourceWithVocabularyAsync(
                    resource, words, ownerId, cancellationToken, triggerSync: false);
                if (created.Status != ResourceCreationStatus.Success)
                    throw new SampleDataException($"The {part} resource \"{list.Title}\" was not created ({created.Status}).");
                wordCount += words.Count;
                if (sample.Count < 10)
                    sample.AddRange(words.Take(10 - sample.Count)
                        .Select(word => $"{word.TargetLanguageTerm} = {word.NativeLanguageTerm}"));

                // History: the first words of each list answered in a quiz, every third one
                // wrong, so the progress screens have something to show and words are due.
                for (var index = 0; index < Math.Min(answersPerList, words.Count); index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var wrong = index % 3 == 2;
                    await progress.RecordAttemptAsync(new VocabularyAttempt
                    {
                        VocabularyWordId = words[index].Id,
                        UserId = ownerId,
                        Activity = "VocabularyQuiz",
                        InputMode = (index % 2 == 0 ? InputMode.MultipleChoice : InputMode.Text).ToString(),
                        WasCorrect = !wrong,
                        LearningResourceId = resource.Id,
                        UserInput = wrong ? "?" : words[index].TargetLanguageTerm,
                        ExpectedAnswer = words[index].TargetLanguageTerm,
                        ResponseTimeMs = 4000
                    });
                    answers++;
                }
            }

            return new DevSampleDataPart(part, false, language, skill.Title,
                existing.Count + missing.Count, wordCount, sample, answers);
        }
    }

    private sealed class SampleDataException(string message) : Exception(message);
}

/// <summary>What one run of a set did.</summary>
/// <param name="Set">The set that ran.</param>
/// <param name="AlreadyPresent">True when every part was already there and nothing was added.</param>
public sealed record DevSampleDataResult(
    string Set,
    bool AlreadyPresent,
    IReadOnlyList<DevSampleDataPart> Parts);

/// <summary>
/// One part of a set: its lists (resources) and words, or, for <c>study-languages</c>, the
/// profile's study languages after the run (in <see cref="Words"/>).
/// </summary>
public sealed record DevSampleDataPart(
    string Name,
    bool AlreadyPresent,
    string Language,
    string? SkillTitle,
    int Resources,
    int WordsAdded,
    IReadOnlyList<string> Words,
    int Answers);
