using Microsoft.EntityFrameworkCore;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device;
using SentenceStudio.Shared.Models;
using SentenceStudio.Data.Stores;
using Microsoft.Extensions.DependencyInjection;

namespace SentenceStudio.Native.Tests.Device.Stores;

// Each test runs an EF repository method and the device store's over the same rows (the EF file and
// its copies, see DeviceStoreParityFixture) and asserts the same answer.
public sealed class DeviceStoreParityTests : IDisposable
{
    private static readonly string A = DeviceStoreParityFixture.OwnerA;
    private static readonly string B = DeviceStoreParityFixture.OwnerB;
    private readonly DeviceStoreParityFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private static string Show(DateTime? time) => time?.Ticks.ToString() ?? "-";

    private static string Show(LearningResource r) =>
        $"{r.Id}|{r.UserProfileId}|{r.Title}|{r.MediaType}|{r.Language}|{r.IsSmartResource}|{r.SmartResourceType}|{r.Tags}|{r.SkillID}|{Show(r.CreatedAt)}|{Show(r.UpdatedAt)}";

    private static string Show(VocabularyWord w) =>
        $"{w.Id}|{w.UserProfileId}|{w.TargetLanguageTerm}|{w.NativeLanguageTerm}|{w.Lemma}|{w.Language}|{w.Tags}|{w.MnemonicText}|{w.LexicalUnitType}|{w.PartOfSpeech}|{Show(w.CreatedAt)}|{Show(w.UpdatedAt)}";

    private static string Show(SkillProfile s) =>
        $"{s.Id}|{s.UserProfileId}|{s.Title}|{s.Description}|{s.Language}|{s.IsArchived}|{Show(s.CreatedAt)}|{Show(s.UpdatedAt)}";

#pragma warning disable CS0618
    private static string Show(VocabularyProgress p) =>
        $"{p.Id}|{p.UserId}|{p.VocabularyWordId}|{p.MasteryScore}|{p.TotalAttempts}|{p.CorrectAttempts}|{p.CurrentStreak}|{p.ProductionInStreak}|{p.ReviewInterval}|{p.EaseFactor}|{p.VerificationState}|{p.ExposureCount}|{p.QuizProductionDemonstrations}|{Show(p.NextReviewDate)}|{Show(p.LastPracticedAt)}|{Show(p.LastExposedAt)}|{Show(p.FirstSeenAt)}|{Show(p.CreatedAt)}|{Show(p.UpdatedAt)}";
#pragma warning restore CS0618

    private static string ShowDeep(VocabularyProgress p) =>
        Show(p) + " word=" + (p.VocabularyWord is null ? "-" : Show(p.VocabularyWord)) + " contexts=["
        + string.Join(";", p.LearningContexts.OrderBy(c => c.Id).Select(c =>
            $"{c.Id}|{c.VocabularyProgressId}|{c.LearningResourceId}|{c.Activity}|{c.InputMode}|{c.WasCorrect}|{c.DifficultyScore}|{c.ResponseTimeMs}|{c.UserConfidence}|{Show(c.LearnedAt)}|res={(c.LearningResource is null ? "-" : Show(c.LearningResource))}"))
        + "]";

    private static string ShowWord(VocabularyWord w) =>
        Show(w) + " resources=[" + string.Join(",", w.LearningResources.Select(Show).OrderBy(x => x, StringComparer.Ordinal)) + "]";

    private static List<string> Sorted(IEnumerable<string> items) => items.OrderBy(x => x, StringComparer.Ordinal).ToList();

    // ----- Resources

    [Theory]
    [InlineData(null)]
    [InlineData("Podcast")]
    [InlineData("All")]
    public async Task ResourcesInTargetLanguage_match_in_order(string? type)
    {
        foreach (var owner in new[] { A, B })
        {
            var ef = await _fixture.EfResources.GetResourcesInTargetLanguageAsync(owner, type);
            var device = await _fixture.DeviceResources.GetResourcesInTargetLanguageAsync(owner, type);
            Assert.Equal(ef.Select(Show), device.Select(Show));
            Assert.All(device, resource => Assert.Equal(owner, resource.UserProfileId));
        }
    }

    [Fact]
    public async Task ResourcesInTargetLanguage_keep_smart_lists_and_drop_other_languages()
    {
        var device = await _fixture.DeviceResources.GetResourcesInTargetLanguageAsync(A);
        Assert.Equal(["rs", "r2", "r4", "r1"], device.Select(r => r.Id));
        Assert.DoesNotContain(device, r => r.Id == "r3");
    }

    [Fact]
    public async Task VocabularyWordsInTargetLanguage_match_with_their_resources()
    {
        foreach (var owner in new[] { A, B })
        {
            var ef = await _fixture.EfResources.GetVocabularyWordsInTargetLanguageAsync(owner);
            var device = await _fixture.DeviceResources.GetVocabularyWordsInTargetLanguageAsync(owner);
            Assert.Equal(Sorted(ef.Select(ShowWord)), Sorted(device.Select(ShowWord)));
            Assert.All(device, word => Assert.Equal(owner, word.UserProfileId));
        }
    }

    [Fact]
    public async Task VocabularyWordsInTargetLanguage_follow_the_rule_for_words_without_a_language()
    {
        var ids = (await _fixture.DeviceResources.GetVocabularyWordsInTargetLanguageAsync(A)).Select(w => w.Id).ToHashSet();
        // w2 and w7 take a Korean resource's language; w3 only a German one; w9 is no one's.
        Assert.Contains("w2", ids);
        Assert.Contains("w7", ids);
        Assert.DoesNotContain("w3", ids);
        Assert.DoesNotContain("w4", ids);
        Assert.DoesNotContain("w9", ids);
        Assert.DoesNotContain("bw2", ids);
    }

    [Fact]
    public async Task AllVocabularyWordsWithResources_match()
    {
        foreach (var owner in new[] { A, B })
        {
            var ef = await _fixture.EfResources.GetAllVocabularyWordsWithResourcesAsync(owner);
            var device = await _fixture.DeviceResources.GetAllVocabularyWordsWithResourcesAsync(owner);
            Assert.Equal(Sorted(ef.Select(ShowWord)), Sorted(device.Select(ShowWord)));
        }
    }

    [Theory]
    [InlineData("r1")]
    [InlineData("r3")]
    [InlineData("b1")]
    [InlineData("missing")]
    public async Task Resource_matches_with_only_the_owners_words(string id)
    {
        foreach (var owner in new[] { A, B })
        {
            var ef = await _fixture.EfResources.GetResourceAsync(id, owner);
            var device = await _fixture.DeviceResources.GetResourceAsync(id, owner);
            Assert.Equal(ef is null, device is null);
            if (ef is null)
                continue;
            Assert.Equal(Show(ef), Show(device!));
            Assert.Equal(Sorted(ef.Vocabulary.Select(Show)), Sorted(device!.Vocabulary.Select(Show)));
        }
    }

    // ----- Progress

    [Fact]
    public async Task SummaryCounts_match()
    {
        foreach (var owner in new[] { A, B })
            Assert.Equal(await _fixture.EfProgress.GetVocabSummaryCountsAsync(owner),
                await _fixture.DeviceProgress.GetVocabSummaryCountsAsync(owner));
        // A word in no resource (w5) is met too; other-language progress (w4) does not count.
        Assert.Equal(8, (await _fixture.DeviceProgress.GetVocabSummaryCountsAsync(A)).Known
            + (await _fixture.DeviceProgress.GetVocabSummaryCountsAsync(A)).Learning
            + (await _fixture.DeviceProgress.GetVocabSummaryCountsAsync(A)).Review
            + (await _fixture.DeviceProgress.GetVocabSummaryCountsAsync(A)).New);
    }

    [Fact]
    public async Task SuccessRate_matches()
    {
        foreach (var owner in new[] { A, B })
            Assert.Equal(await _fixture.EfProgress.GetSuccessRate7dAsync(owner),
                await _fixture.DeviceProgress.GetSuccessRate7dAsync(owner));
        Assert.True(await _fixture.DeviceProgress.GetSuccessRate7dAsync(A) > 0);
    }

    [Fact]
    public async Task DueVocabulary_matches_with_words_and_contexts()
    {
        foreach (var owner in new[] { A, B })
        {
            var ef = await _fixture.EfProgress.GetDueVocabularyAsync(_fixture.Now, owner);
            var device = await _fixture.DeviceProgress.GetDueVocabularyAsync(_fixture.Now, owner);
            Assert.Equal(Sorted(ef.Select(ShowDeep)), Sorted(device.Select(ShowDeep)));
            Assert.All(device, p => Assert.Equal(owner, p.UserId));
        }
        // p1 is due; p2 is Known; p3 is orphaned; p5 is another language; p8's word is no one's.
        Assert.Equal(["p1"], (await _fixture.DeviceProgress.GetDueVocabularyAsync(_fixture.Now, A)).Select(p => p.Id));
    }

    [Theory]
    [InlineData(15)]
    [InlineData(1)]
    [InlineData(0)]
    public async Task UnseenMappedVocabulary_matches(int limit)
    {
        foreach (var owner in new[] { A, B })
        {
            var ef = await _fixture.EfProgress.GetUnseenMappedVocabularyAsync(owner, limit);
            var device = await _fixture.DeviceProgress.GetUnseenMappedVocabularyAsync(owner, limit);
            // Synthetic rows carry the time they were made; compare the rest.
            string Compare(VocabularyProgress p) =>
                $"{p.Id}|{p.UserId}|{p.VocabularyWordId}|{p.EaseFactor}|{p.ReviewInterval}|{Show(p.VocabularyWord)}|"
                + string.Join(";", p.LearningContexts.Select(c => $"{c.Id}|{c.LearningResourceId}|{c.Activity}|{c.InputMode}"));
            Assert.Equal(ef.Select(Compare), device.Select(Compare));
        }
    }

    [Fact]
    public async Task ResourceWordStats_match()
    {
        var ids = new[] { "r1", "r2", "r3", "rs", "r4", "b1", "missing" };
        foreach (var owner in new[] { A, B })
        {
            var ef = await _fixture.EfProgress.GetResourceWordStatsAsync(owner, ids);
            var device = await _fixture.DeviceProgress.GetResourceWordStatsAsync(owner, ids);
            Assert.Equal(Sorted(ef.Select(p => $"{p.Key}={p.Value}")), Sorted(device.Select(p => $"{p.Key}={p.Value}")));
        }
    }

    [Fact]
    public async Task ProgressByWordIds_match_and_never_cross_owners()
    {
        var ids = new List<string> { "w1", "w2", "w5", "w9", "bw1", "w4" };
        foreach (var owner in new[] { A, B })
        {
            var ef = await _fixture.EfProgress.GetByWordIdsForUserAsync(ids, owner);
            var device = await _fixture.DeviceProgress.GetByWordIdsForUserAsync(ids, owner);
            Assert.Equal(Sorted(ef.Select(ShowDeep)), Sorted(device.Select(ShowDeep)));
            Assert.All(device, p => Assert.Equal(owner, p.UserId));
        }
    }

    [Fact]
    public async Task LearningMode_matches()
    {
        foreach (var owner in new[] { A, B, DeviceStoreParityFixture.Nobody })
            Assert.Equal(await _fixture.EfProgress.GetLearningModeAsync(owner),
                await _fixture.DeviceProgress.GetLearningModeAsync(owner));
        Assert.Equal(LearningMode.PracticeLed, await _fixture.DeviceProgress.GetLearningModeAsync(B));
    }

    // ----- Skills

    [Fact]
    public async Task Skills_match()
    {
        foreach (var owner in new[] { A, B })
        {
            var ef = await _fixture.EfSkills.ListInTargetLanguageAsync(owner);
            var device = await _fixture.DeviceSkills.ListInTargetLanguageAsync(owner);
            Assert.Equal(Sorted(ef.Select(Show)), Sorted(device.Select(Show)));
            foreach (var id in new[] { "s1", "s3", "s4", "s5", "nope" })
                foreach (var archived in new[] { false, true })
                {
                    var efOne = await _fixture.EfSkills.GetAsync(id, owner, archived);
                    var deviceOne = await _fixture.DeviceSkills.GetAsync(id, owner, archived);
                    Assert.Equal(efOne is null ? null : Show(efOne), deviceOne is null ? null : Show(deviceOne));
                    var efTwo = await _fixture.EfSkills.GetSkillProfileAsync(id, owner, archived);
                    var deviceTwo = await _fixture.DeviceSkills.GetSkillProfileAsync(id, owner, archived);
                    Assert.Equal(efTwo is null ? null : Show(efTwo), deviceTwo is null ? null : Show(deviceTwo));
                }
        }
        Assert.Equal(["s1", "s2"], Sorted((await _fixture.DeviceSkills.ListInTargetLanguageAsync(A)).Select(s => s.Id)));
    }

    // ----- Profile and settings

    [Fact]
    public async Task ProfileById_matches()
    {
        foreach (var owner in new[] { A, B })
        {
            var ef = await _fixture.EfProfiles.GetByIdAsync(owner);
            var device = await _fixture.DeviceProfilesPort.GetByIdAsync(owner);
            Assert.NotNull(device);
            Assert.Equal(ef!.Id, device.Id);
            Assert.Equal((ef.Name, ef.Email, ef.NativeLanguage, ef.TargetLanguage, ef.TargetLanguages, ef.DisplayLanguage,
                ef.PreferredSessionMinutes, ef.LearningMode, ef.CreatedAt.Ticks),
                (device.Name, device.Email, device.NativeLanguage, device.TargetLanguage, device.TargetLanguages,
                device.DisplayLanguage, device.PreferredSessionMinutes, device.LearningMode, device.CreatedAt.Ticks));
        }
        Assert.Null(await _fixture.DeviceProfilesPort.GetByIdAsync(DeviceStoreParityFixture.Nobody));
    }

    [Fact]
    public async Task LanguageSettings_match()
    {
        foreach (var owner in new[] { A, B })
        {
            var ef = await _fixture.EfProfiles.GetLanguageSettingsAsync(owner);
            var device = await _fixture.DeviceProfilesPort.GetLanguageSettingsAsync(owner);
            Assert.NotNull(ef);
            Assert.NotNull(device);
            Assert.Equal((ef.NativeLanguage, ef.StudiedLanguage, ef.ProfileDisplayLanguage, ef.ProfileSessionMinutes),
                (device.NativeLanguage, device.StudiedLanguage, device.ProfileDisplayLanguage, device.ProfileSessionMinutes));
            Assert.Equal(ef.Languages, device.Languages);
            foreach (var language in new[] { "Korean", "German" })
                Assert.Equal(ef.Own.Own(language, "quiz.direction"), device.Own.Own(language, "quiz.direction"));
        }
        var a = await _fixture.DeviceProfilesPort.GetLanguageSettingsAsync(A);
        Assert.Equal("Mixed", a!.Own.Own("Korean", "quiz.direction"));
        Assert.Null(a.Own.Own("German", "quiz.direction")); // the stray row's ID is not the contract's
    }

    private static readonly (string Language, string Name, string Value)[] Moved =
    [
        ("Korean", "quiz.direction", "TargetToNative"), // already a row: kept
        ("German", "quiz.direction", "NativeToTarget"),
        ("german", "quiz.advance.ms", "2000"),
        ("Korean", "quiz.direction", "not a direction"), // refused
    ];

    [Fact]
    public async Task AddDeviceSettingsWhereAbsent_writes_the_same_rows_and_queues_them()
    {
        Assert.True(await _fixture.EfProfileRepository.AddDeviceSettingsWhereAbsentAsync(A, Moved));
        Assert.True(await _fixture.DeviceProfiles.AddDeviceSettingsWhereAbsentAsync(A, Moved));

        var ef = await _fixture.EfQueryAsync(db => db.LearnerSettings.AsNoTracking()
            .Where(row => row.UserProfileId == A).ToListAsync());
        var device = await _fixture.DeviceQueryAsync(A,
            "SELECT * FROM \"LearnerSetting\" WHERE \"UserProfileId\" = '" + A + "'",
            r => (Id: r.Str("Id"), Language: r.Str("Language"), Name: r.Str("Name"), Value: r.StrOrNull("Value"),
                UpdatedAt: r.Time("UpdatedAt")));
        Assert.Equal(Sorted(ef.Select(r => $"{r.Id}|{r.Language}|{r.Name}|{r.Value}|{r.UpdatedAt.Ticks}")),
            Sorted(device.Select(r => $"{r.Id}|{r.Language}|{r.Name}|{r.Value}|{r.UpdatedAt.Ticks}")));

        // The two new rows are queued, in the same database; nothing else is.
        var queued = await _fixture.DeviceQueryAsync(A, "SELECT \"TableName\", \"RowId\", \"OwnerId\" FROM \"_sync_outbox\"",
            r => (Table: r.Str("TableName"), Row: r.Str("RowId"), Owner: r.Str("OwnerId")));
        Assert.Equal(2, queued.Count);
        Assert.All(queued, q => Assert.Equal(("LearnerSetting", A), (q.Table, q.Owner)));

        // A second move adds nothing and queues nothing more.
        Assert.True(await _fixture.DeviceProfiles.AddDeviceSettingsWhereAbsentAsync(A, Moved));
        Assert.Equal(2, (await _fixture.DeviceQueryAsync(A, "SELECT 1 FROM \"_sync_outbox\"", r => r.GetInt32(0))).Count);

        Assert.False(await _fixture.DeviceProfiles.AddDeviceSettingsWhereAbsentAsync(null, Moved));
        Assert.False(await _fixture.EfProfileRepository.AddDeviceSettingsWhereAbsentAsync(" ", Moved));
    }

    [Fact]
    public async Task SetLanguageSetting_writes_the_same_rows_and_queues_the_change()
    {
        (string? Language, string Name, string? Value)[] sets =
        [
            ("Korean", "quiz.direction", "TargetToNative"), // changes a value
            ("Korean", "quiz.direction", "TargetToNative"), // no change
            ("german", "quiz.direction", "NativeToTarget"), // new row
            ("German", "quiz.direction", null), // reset writes a row
            ("Korean", "quiz.direction", "bogus"), // refused
            ("Korean", "nope", "x"), // refused
        ];
        foreach (var (language, name, value) in sets)
        {
            var ef = await _fixture.EfProfileRepository.SetLanguageSettingAsync(A, language, name, value);
            var device = await _fixture.DeviceProfiles.SetLanguageSettingAsync(A, language, name, value);
            Assert.Equal(ef, device);
        }
        var efRows = await _fixture.EfQueryAsync(db => db.LearnerSettings.AsNoTracking()
            .Where(row => row.UserProfileId == A).ToListAsync());
        var deviceRows = await _fixture.DeviceQueryAsync(A,
            "SELECT * FROM \"LearnerSetting\" WHERE \"UserProfileId\" = '" + A + "'",
            r => (Id: r.Str("Id"), Language: r.Str("Language"), Name: r.Str("Name"), Value: r.StrOrNull("Value")));
        Assert.Equal(Sorted(efRows.Select(r => $"{r.Id}|{r.Language}|{r.Name}|{r.Value}")),
            Sorted(deviceRows.Select(r => $"{r.Id}|{r.Language}|{r.Name}|{r.Value}")));

        // Three changes were queued: the value change, the new row and the reset.
        Assert.Equal(3, (await _fixture.DeviceQueryAsync(A, "SELECT 1 FROM \"_sync_outbox\"", r => r.GetInt32(0))).Count);
        Assert.False(await _fixture.DeviceProfiles.SetLanguageSettingAsync(null, "Korean", "quiz.direction", "Mixed"));
        Assert.False(await _fixture.EfProfileRepository.SetLanguageSettingAsync("", "Korean", "quiz.direction", "Mixed"));
    }

    // ----- Owners

    [Fact]
    public async Task Another_owners_rows_never_appear()
    {
        var resources = await _fixture.DeviceResources.GetResourcesInTargetLanguageAsync(B);
        Assert.Equal(["b1"], resources.Select(r => r.Id));
        var words = await _fixture.DeviceResources.GetAllVocabularyWordsWithResourcesAsync(B);
        Assert.Equal(["bw1", "bw2"], Sorted(words.Select(w => w.Id)));
        // bw1 is also linked by A's resource r1; B's word lists only B's resources.
        Assert.Equal(["b1"], words.Single(w => w.Id == "bw1").LearningResources.Select(r => r.Id));
        Assert.Null(await _fixture.DeviceResources.GetResourceAsync("r1", B));
        Assert.Null(await _fixture.DeviceSkills.GetAsync("s1", B));
        Assert.All(await _fixture.DeviceProgress.GetByWordIdsForUserAsync(["w1", "bw1"], B), p => Assert.Equal(B, p.UserId));
    }

    [Fact]
    public async Task No_owner_reads_nothing_and_the_active_owner_is_the_default()
    {
        _fixture.Activate(null);
        Assert.Empty(await _fixture.DeviceResources.GetResourcesInTargetLanguageAsync());
        Assert.Empty(await _fixture.DeviceResources.GetVocabularyWordsInTargetLanguageAsync());
        Assert.Empty(await _fixture.DeviceResources.GetAllVocabularyWordsWithResourcesAsync());
        Assert.Null(await _fixture.DeviceResources.GetResourceAsync("r1"));
        Assert.Equal((0, 0, 0, 0, 0), await _fixture.DeviceProgress.GetVocabSummaryCountsAsync());
        Assert.Equal(0, await _fixture.DeviceProgress.GetSuccessRate7dAsync());
        Assert.Empty(await _fixture.DeviceProgress.GetDueVocabularyAsync(_fixture.Now));
        Assert.Empty(await _fixture.DeviceProgress.GetUnseenMappedVocabularyAsync());
        Assert.Empty(await _fixture.DeviceProgress.GetByWordIdsForUserAsync(["w1"]));
        Assert.Empty(await _fixture.DeviceProgress.GetResourceWordStatsAsync("", ["r1"]));
        Assert.Empty(await _fixture.DeviceSkills.ListInTargetLanguageAsync());
        Assert.Null(await _fixture.DeviceSkills.GetAsync("s1"));
        Assert.Null(await _fixture.DeviceProfilesPort.GetLanguageSettingsAsync(null));
        Assert.False(await _fixture.DeviceProfiles.SetLanguageSettingAsync(null, "Korean", "quiz.direction", "Mixed"));

        _fixture.Activate(A);
        Assert.Equal(await _fixture.EfResources.GetResourcesInTargetLanguageAsync(),
            await _fixture.DeviceResources.GetResourcesInTargetLanguageAsync(), new ByIdComparer());
        Assert.Equal(await _fixture.EfProgress.GetVocabSummaryCountsAsync(), await _fixture.DeviceProgress.GetVocabSummaryCountsAsync());
        Assert.Equal(["s1", "s2"], Sorted((await _fixture.DeviceSkills.ListInTargetLanguageAsync()).Select(s => s.Id)));
    }

    [Fact]
    public async Task An_owner_without_rows_reads_nothing()
    {
        var nobody = DeviceStoreParityFixture.Nobody;
        Assert.Empty(await _fixture.DeviceResources.GetResourcesInTargetLanguageAsync(nobody));
        Assert.Empty(await _fixture.DeviceSkills.ListInTargetLanguageAsync(nobody));
        Assert.Equal((0, 0, 0, 0, 0), await _fixture.DeviceProgress.GetVocabSummaryCountsAsync(nobody));
        Assert.Null(await _fixture.DeviceProfilesPort.GetLanguageSettingsAsync(nobody));
    }

    private sealed class ByIdComparer : IEqualityComparer<LearningResource>
    {
        public bool Equals(LearningResource? x, LearningResource? y) => x?.Id == y?.Id;
        public int GetHashCode(LearningResource obj) => obj.Id.GetHashCode();
    }

    [Fact]
    public void Registration_names_the_four_stores()
    {
        var services = new ServiceCollection();
        services.AddDeviceSliceStores();
        foreach (var port in new[] { typeof(IUserProfileStore), typeof(ILearningResourceStore),
                     typeof(IVocabularyProgressStore), typeof(ISkillProfileStore) })
            Assert.Contains(services, d => d.ServiceType == port);
    }
}
