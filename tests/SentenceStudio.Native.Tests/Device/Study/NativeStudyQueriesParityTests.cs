using SentenceStudio.DeviceData;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Models.Numbers;

namespace SentenceStudio.Native.Tests.Device.Study;

// DeviceNativeStudyQueries against EfNativeStudyQueries over the same rows of one device database.
public sealed class NativeStudyQueriesParityTests : IDisposable
{
    private const string A = "11111111-1111-4111-8111-111111111111";
    private const string B = "22222222-2222-4222-8222-222222222222";
    private const string Empty = "33333333-3333-4333-8333-333333333333";
    private static readonly DateTime Day = StudyDeviceHarness.DayStart;
    private readonly StudyDeviceHarness _h = new();

    public void Dispose() => _h.Dispose();

    private async Task SeedAsync()
    {
        await _h.SeedAsync(A, db =>
        {
            db.UserProfiles.Add(new UserProfile
            {
                Id = A, Name = "Ann", Email = "a@example.invalid", NativeLanguage = "English",
                TargetLanguage = " Korean ", TargetLanguages = "Korean,German",
                CreatedAt = Day.AddDays(-30),
            });
            db.LearningResources.AddRange(
                Resource("r-ko", A, "Korean", false, "Korean list"),
                Resource("r-smart", A, "Korean", true, "Daily Review"),
                Resource("r-de", A, "German", false, "German list"),
                Resource("r-none", A, null, false, "No language"),
                Resource("r-b", B, "Korean", false, "B's list"));
            db.SkillProfiles.AddRange(
                new SkillProfile { Id = "s-ko", UserProfileId = A, Language = "Korean", Title = "Ko" },
                new SkillProfile { Id = "s-de", UserProfileId = A, Language = "German", Title = "De" });
            db.VocabularyWords.AddRange(
                Word("w-ko", A, "Korean"),
                Word("w-ko2", A, "korean "),
                Word("w-de", A, "German"),
                Word("w-nolang-de", A, null),
                Word("w-nolang-smart", A, null),
                Word("w-nolang-ko", A, null),
                Word("w-b", B, "Korean"));
            db.ResourceVocabularyMappings.AddRange(
                new ResourceVocabularyMapping { Id = "m1", ResourceId = "r-de", VocabularyWordId = "w-nolang-de" },
                new ResourceVocabularyMapping { Id = "m2", ResourceId = "r-smart", VocabularyWordId = "w-nolang-smart" },
                new ResourceVocabularyMapping { Id = "m3", ResourceId = "r-ko", VocabularyWordId = "w-nolang-ko" });
            db.NumberMasteryProgresses.AddRange(
                Number("n1", A, "ko", "age", 3, 5, Day.AddDays(-1)),
                Number("n2", A, "ko", "age", 2, 4, Day.AddDays(3)),
                Number("n3", A, "ko", "money", 1, 1, Day.AddDays(-2)),
                Number("n4", A, "ja", "age", 9, 9, Day),
                Number("n5", B, "ko", "age", 7, 7, Day));
            db.VocabularyStageChanges.AddRange(
                Change("c1", A, "w-ko", VocabularyStage.New, VocabularyStage.Learning, Day.AddHours(1)),
                Change("c2", A, "w-ko", VocabularyStage.Learning, VocabularyStage.Known, Day.AddHours(2)),
                Change("c3", A, "w-ko2", VocabularyStage.New, VocabularyStage.Learning, Day),
                Change("c4", A, "w-ko2", VocabularyStage.New, VocabularyStage.Learning, Day.AddTicks(-1)),
                Change("c5", A, "w-de", VocabularyStage.New, VocabularyStage.Learning, Day.AddHours(3)),
                Change("c6", A, "w-nolang-ko", VocabularyStage.New, VocabularyStage.Learning, Day.AddHours(4)),
                Change("c7", A, "w-nolang-de", VocabularyStage.New, VocabularyStage.Learning, Day.AddHours(4)),
                Change("c8", A, "w-b", VocabularyStage.New, VocabularyStage.Learning, Day.AddHours(5)),
                Change("c9", B, "w-b", VocabularyStage.New, VocabularyStage.Known, Day.AddHours(5)));
            db.SelfStudyRecents.AddRange(
                Recent("x1", A, "Korean", "r-ko", null, Day.AddHours(1)),
                Recent("x2", A, "Korean", "r-ko,r-smart", "s-ko", Day.AddHours(3)),
                Recent("x3", A, "Korean", "", "s-ko", Day.AddHours(2)),
                Recent("x4", A, "German", "r-de", null, Day.AddHours(9)),
                Recent("x5", B, "Korean", "r-b", null, Day.AddHours(9)));
            return Task.CompletedTask;
        });
        // An owner with nothing but a smart list: the new-learner shape.
        await _h.SeedAsync(Empty, db =>
        {
            db.UserProfiles.Add(new UserProfile
            {
                Id = Empty, Name = "Eve", Email = "e@example.invalid", NativeLanguage = "English",
                TargetLanguage = "Korean", CreatedAt = Day.AddDays(-1),
            });
            db.LearningResources.Add(Resource("r-smart-e", Empty, "Korean", true, "Daily Review"));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task ResourcePresenceAndVocabulary_MatchEf()
    {
        await SeedAsync();
        foreach (var owner in new[] { A, B, Empty, "44444444-4444-4444-8444-444444444444" })
        {
            var (ef, scope, lease) = _h.Ef(owner);
            using var _ = lease;
            Assert.Equal(await ef.GetResourcePresenceAsync(scope, owner, default),
                await _h.Queries.GetResourcePresenceAsync(_h.DeviceScope(), owner, default));
            Assert.Equal(await ef.HasVocabularyWordsAsync(scope, owner, default),
                await _h.Queries.HasVocabularyWordsAsync(_h.DeviceScope(), owner, default));
        }
        var presence = await _h.Queries.GetResourcePresenceAsync(_h.DeviceScope(), Empty, default);
        Assert.True(presence.Any);
        Assert.False(presence.Own);
    }

    [Fact]
    public async Task TargetLanguageAndStudyContent_MatchEf()
    {
        await SeedAsync();
        var (ef, scope, lease) = _h.Ef(A);
        using var _ = lease;
        Assert.Equal("Korean", await _h.Queries.GetTargetLanguageAsync(_h.DeviceScope(), A, default));
        Assert.Equal(await ef.GetTargetLanguageAsync(scope, A, default),
            await _h.Queries.GetTargetLanguageAsync(_h.DeviceScope(), A, default));
        foreach (var language in new[] { "Korean", "korean ", "German", "French", " " })
            Assert.Equal(await ef.HasStudyContentAsync(scope, A, language, default),
                await _h.Queries.HasStudyContentAsync(_h.DeviceScope(), A, language, default));

        var (efEmpty, emptyScope, emptyLease) = _h.Ef(Empty);
        using var __ = emptyLease;
        foreach (var language in new[] { "Korean", "German" })
        {
            var expected = await efEmpty.HasStudyContentAsync(emptyScope, Empty, language, default);
            Assert.False(expected);
            Assert.Equal(expected, await _h.Queries.HasStudyContentAsync(_h.DeviceScope(), Empty, language, default));
        }
    }

    [Fact]
    public async Task StudyProfileAndContentLanguages_MatchEf()
    {
        await SeedAsync();
        var (ef, scope, lease) = _h.Ef(A);
        using var _ = lease;
        Assert.Equal(await ef.GetStudyProfileAsync(scope, A, default),
            await _h.Queries.GetStudyProfileAsync(_h.DeviceScope(), A, default));
        Assert.Null(await _h.Queries.GetStudyProfileAsync(_h.DeviceScope(), B, default));
        Assert.Equal(
            (await ef.ContentLanguagesAsync(scope, A, default)).Order().ToArray(),
            (await _h.Queries.ContentLanguagesAsync(_h.DeviceScope(), A, default)).Order().ToArray());
        Assert.Equal(["German", "Korean"], (await _h.Queries.ContentLanguagesAsync(_h.DeviceScope(), A, default)).Order());
    }

    [Fact]
    public async Task NumberMasteryAndTitles_MatchEf()
    {
        await SeedAsync();
        var (ef, scope, lease) = _h.Ef(A);
        using var _ = lease;
        var expected = await ef.GetKoreanNumberMasteryAsync(scope, A, default);
        var actual = await _h.Queries.GetKoreanNumberMasteryAsync(_h.DeviceScope(), A, default);
        Assert.Equal(3, actual.Count);
        Assert.Equal(expected.OrderBy(r => r.ContextCode).ThenBy(r => r.TotalCount),
            actual.OrderBy(r => r.ContextCode).ThenBy(r => r.TotalCount));

        string[] ids = ["r-ko", "r-de", "r-b", "missing"];
        var efTitles = await ef.GetOwnedResourceTitlesAsync(scope, A, ids, default);
        var titles = await _h.Queries.GetOwnedResourceTitlesAsync(_h.DeviceScope(), A, ids, default);
        Assert.Equal(efTitles.OrderBy(t => t.Key), titles.OrderBy(t => t.Key));
        Assert.DoesNotContain("r-b", titles.Keys);
        Assert.Empty(await _h.Queries.GetOwnedResourceTitlesAsync(_h.DeviceScope(), A, [], default));
    }

    [Fact]
    public async Task StageChangesSince_MatchEfAtTheBoundary()
    {
        await SeedAsync();
        var (ef, scope, lease) = _h.Ef(A);
        using var _ = lease;
        var expected = await ef.GetStageChangesSinceAsync(scope, A, Day, default);
        var actual = await _h.Queries.GetStageChangesSinceAsync(_h.DeviceScope(), A, Day, default);
        Assert.Equal(expected.OrderBy(c => c.At).ThenBy(c => c.WordId), actual.OrderBy(c => c.At).ThenBy(c => c.WordId));
        // Korean words only (w-ko x2, w-ko2 at the cut, w-nolang-ko); not before the cut, German or B's.
        Assert.Equal(["w-ko", "w-ko", "w-ko2", "w-nolang-ko"], actual.Select(c => c.WordId).Order());
        Assert.Empty(await _h.Queries.GetStageChangesSinceAsync(_h.DeviceScope(), A, Day.AddDays(1), default));
    }

    [Fact]
    public async Task RecentSelfStudy_MatchEf()
    {
        await SeedAsync();
        var (ef, scope, lease) = _h.Ef(A);
        using var _ = lease;
        foreach (var take in new[] { 1, 3, 4, 10 })
        {
            var expected = await ef.GetRecentSelfStudyAsync(scope, A, "Korean", take, default);
            var actual = await _h.Queries.GetRecentSelfStudyAsync(_h.DeviceScope(), A, "Korean", take, default);
            Assert.Equal(expected.Select(r => (r.Id, r.ResourceIds, r.SkillId, r.LastStudiedAt)),
                actual.Select(r => (r.Id, r.ResourceIds, r.SkillId, r.LastStudiedAt)));
        }
        Assert.Equal(["x2", "x3", "x1"],
            (await _h.Queries.GetRecentSelfStudyAsync(_h.DeviceScope(), A, "Korean", 4, default)).Select(r => r.Id));
    }

    [Fact]
    public async Task Owners_NeverSeeEachOthersRows()
    {
        await SeedAsync();
        await _h.SeedAsync(B, db =>
        {
            db.UserProfiles.Add(new UserProfile
            {
                Id = B, Name = "Bo", Email = "b@example.invalid", NativeLanguage = "English",
                TargetLanguage = "Korean", CreatedAt = Day.AddDays(-30),
            });
            db.SelfStudyRecents.Add(Recent("x6", B, "Korean", "r-b", null, Day.AddHours(1)));
            db.NumberMasteryProgresses.Add(Number("n6", B, "ko", "age", 7, 7, Day));
            return Task.CompletedTask;
        });
        Assert.Equal(["x6"], (await _h.Queries.GetRecentSelfStudyAsync(_h.DeviceScope(), B, "Korean", 9, default))
            .Select(r => r.Id));
        Assert.DoesNotContain("x6", (await _h.Queries.GetRecentSelfStudyAsync(_h.DeviceScope(), A, "Korean", 9, default))
            .Select(r => r.Id));
        Assert.Empty(await _h.Queries.GetStageChangesSinceAsync(_h.DeviceScope(), B, Day, default));
        Assert.Equal("age", Assert.Single(await _h.Queries.GetKoreanNumberMasteryAsync(_h.DeviceScope(), B, default)).ContextCode);
        // A signed-in owner with no device file yet reads nothing, not another owner's rows.
        const string stranger = "55555555-5555-4555-8555-555555555555";
        Assert.Empty(await _h.Queries.GetRecentSelfStudyAsync(_h.DeviceScope(), stranger, "Korean", 9, default));
        Assert.False((await _h.Queries.GetResourcePresenceAsync(_h.DeviceScope(), stranger, default)).Any);
        // No usable owner: nothing is read or written.
        Assert.Empty(await _h.Queries.GetRecentSelfStudyAsync(_h.DeviceScope(), "not-a-profile", "Korean", 9, default));
        await _h.Queries.RecordSelfStudyAsync(_h.DeviceScope(), "not-a-profile", "id", "Korean", "r", null, DateTime.UtcNow, default);
    }

    [Fact]
    public async Task RecordSelfStudy_WritesLikeEf_AndQueuesTheRow()
    {
        using var efSide = new StudyDeviceHarness();
        await efSide.SeedAsync(StudyDeviceHarness.OwnerA, db =>
        {
            db.UserProfiles.Add(new UserProfile
            {
                Id = StudyDeviceHarness.OwnerA, Name = "Ann", Email = "a@example.invalid",
                NativeLanguage = "English", TargetLanguage = "Korean", CreatedAt = Day.AddDays(-30),
            });
            return Task.CompletedTask;
        });
        await _h.SeedAsync(StudyDeviceHarness.OwnerA, db =>
        {
            db.UserProfiles.Add(new UserProfile
            {
                Id = StudyDeviceHarness.OwnerA, Name = "Ann", Email = "a@example.invalid",
                NativeLanguage = "English", TargetLanguage = "Korean", CreatedAt = Day.AddDays(-30),
            });
            return Task.CompletedTask;
        });
        var owner = StudyDeviceHarness.OwnerA;
        var (ef, scope, lease) = efSide.Ef(owner);
        using var _ = lease;
        var first = new DateTime(2026, 9, 28, 11, 0, 0, DateTimeKind.Utc);
        var second = first.AddMinutes(5);

        foreach (var at in new[] { first, second })
        {
            await ef.RecordSelfStudyAsync(scope, owner, "ss:one", "Korean", "r1,r2", "s1", at, default);
            await _h.Queries.RecordSelfStudyAsync(_h.DeviceScope(), owner, "ss:one", "Korean", "r1,r2", "s1", at, default);
        }
        await ef.RecordSelfStudyAsync(scope, owner, "ss:two", "Korean", "", "s1", first, default);
        await _h.Queries.RecordSelfStudyAsync(_h.DeviceScope(), owner, "ss:two", "Korean", "", "s1", first, default);

        const string sql = "SELECT * FROM \"SelfStudyRecent\" ORDER BY \"Id\"";
        static (string, string, string, string?, DateTime, DateTime) Row(Microsoft.Data.Sqlite.SqliteDataReader r) =>
            (r.Str("Id"), r.Str("Language"), r.Str("ResourceIds"), r.StrOrNull("SkillId"),
             r.Time("LastStudiedAt"), r.Time("CreatedAt"));
        var expected = await efSide.QueryAsync(owner, sql, Row);
        var actual = await _h.QueryAsync(owner, sql, Row);
        Assert.Equal(2, actual.Count);
        Assert.Equal(expected, actual);
        Assert.Equal(first, actual[0].Item6);
        Assert.Equal(second, actual[0].Item5);

        // The new row, its update and the second new row are queued; nothing else.
        var queued = await _h.QueryAsync(owner,
            "SELECT \"Kind\", \"TableName\", \"RowId\", \"Data\" FROM \"_sync_outbox\" ORDER BY \"Seq\"",
            r => (r.Str("Kind"), r.Str("TableName"), r.Str("RowId"), r.Str("Data")));
        Assert.Equal(["ss:one", "ss:one", "ss:two"], queued.Select(q => q.Item3));
        Assert.All(queued, q => Assert.Equal("SelfStudyRecent", q.Item2));
        Assert.Contains("\"ResourceIds\":\"r1,r2\"", queued[0].Item4);
        Assert.DoesNotContain("ResourceIds", queued[1].Item4);
        Assert.Contains("\"LastStudiedAt\":\"2026-09-28T11:05:00.0000000Z\"", queued[1].Item4);
    }
    private static LearningResource Resource(string id, string owner, string? language, bool smart, string title) =>
        new() { Id = id, UserProfileId = owner, Language = language, IsSmartResource = smart, Title = title,
            MediaType = "Vocabulary List", CreatedAt = Day.AddDays(-10) };

    private static VocabularyWord Word(string id, string owner, string? language) =>
        new() { Id = id, UserProfileId = owner, Language = language, TargetLanguageTerm = id, NativeLanguageTerm = id };

    private static NumberMasteryProgress Number(
        string id, string owner, string language, string context, int correct, int total, DateTime due) =>
        new() { Id = id, UserProfileId = owner, LanguageCode = language, ContextCode = context, Bucket = id,
            CorrectCount = correct, TotalCount = total, DueDate = due };

    private static VocabularyStageChange Change(
        string id, string owner, string word, VocabularyStage from, VocabularyStage to, DateTime at) =>
        new() { Id = id, UserProfileId = owner, VocabularyWordId = word, FromStage = from, ToStage = to, ChangedAt = at };

    private static SelfStudyRecent Recent(
        string id, string owner, string language, string resources, string? skill, DateTime at) =>
        new() { Id = id, UserProfileId = owner, Language = language, ResourceIds = resources, SkillId = skill,
            LastStudiedAt = at, CreatedAt = at.AddDays(-1) };
}
