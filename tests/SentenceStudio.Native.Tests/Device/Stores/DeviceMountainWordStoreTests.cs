using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device.Stores;

/// <summary>The mountain's words on a device and through EF, from the same rows of two learners.</summary>
public sealed class DeviceMountainWordStoreTests : IDisposable
{
    private static readonly string A = DeviceStoreParityFixture.OwnerA;
    private static readonly string B = DeviceStoreParityFixture.OwnerB;
    private readonly DeviceStoreParityFixture _fixture = new();

    private DeviceMountainWordStore Device => new(_fixture.Databases, _fixture.Scope, NullLogger<DeviceMountainWordStore>.Instance);

    public void Dispose() => _fixture.Dispose();

    private async Task SetAsync(string owner, string language, LearningMode mode)
    {
        await _fixture.EfQueryAsync(async db =>
        {
            await db.UserProfiles.Where(row => row.Id == owner).ExecuteUpdateAsync(set => set
                .SetProperty(row => row.TargetLanguage, language).SetProperty(row => row.LearningMode, mode));
            return new List<int>();
        });
        var database = await _fixture.Databases.ForOwnerAsync(owner, default);
        await database.WriteAsync((connection, transaction) => connection.ExecuteAsync(transaction,
            "UPDATE \"UserProfile\" SET \"TargetLanguage\" = @language, \"LearningMode\" = @mode WHERE \"Id\" = @owner", default,
            ("@language", language), ("@mode", mode.ToString()), ("@owner", owner)), default);
    }

    [Fact]
    public async Task Both_read_the_words_the_header_counts_in_each_language_and_mode()
    {
        foreach (var owner in new[] { A, B })
        {
            _fixture.Activate(owner);
            foreach (var language in new[] { "Korean", "German", "Spanish" })
                foreach (var mode in new[] { LearningMode.LearnerLed, LearningMode.PracticeLed })
                {
                    await SetAsync(owner, language, mode);

                    var device = Mountain.BySource(await Device.GetMountainWordsAsync(owner));
                    var server = Mountain.BySource(await _fixture.EfMountain.GetMountainWordsAsync(owner));

                    Assert.Equal(server.Words, device.Words);
                    Assert.Equal(server.Sources, device.Sources);
                    var (fresh, learning, familiar, review, known) = await _fixture.DeviceProgress.GetVocabSummaryCountsAsync(owner);
                    Assert.Equal((fresh + learning + familiar + review + known, known), (device.Met, device.Known));
                }
        }
    }

    [Fact]
    public async Task A_word_has_its_source_its_mark_and_never_practiced_means_no_attempts()
    {
        _fixture.Activate(A);
        await SetAsync(A, "Korean", LearningMode.LearnerLed);
        var words = (await Device.GetMountainWordsAsync(A)).ToDictionary(word => word.Id);

        // w1 is in a word list and, later, a podcast.
        Assert.Equal("audio", words["w1"].Source);
        // w6 is in a smart list alone, marked Known by the learner; w8 has dates from a lookup and no attempt.
        Assert.Equal((null, true), (words["w6"].Source, words["w6"].IsKnown));
        Assert.Equal((false, null, 0), (words["w8"].IsPracticed, words["w8"].LastPracticedAt, words["w8"].Attempts));
        await SetAsync(A, "Korean", LearningMode.PracticeLed);
        Assert.False((await Device.GetMountainWordsAsync(A)).Single(word => word.Id == "w6").IsKnown);
    }

    [Fact]
    public async Task Nobody_and_another_learner_read_nothing()
    {
        _fixture.Activate(A);
        Assert.Empty(await Device.GetMountainWordsAsync(B));
        Assert.Empty(await Device.GetMountainWordsAsync(string.Empty));
        Assert.Empty(await _fixture.EfMountain.GetMountainWordsAsync(string.Empty));
        Assert.Empty(await _fixture.EfMountain.GetMountainWordsAsync(DeviceStoreParityFixture.Nobody));
    }
}
