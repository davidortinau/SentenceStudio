using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.ReflectionFreeJson.Tests;

/// <summary>
/// Shared JSON paths that NativeAOT publish flagged (IL2026) run here with reflection JSON off.
/// </summary>
public sealed class SharedJsonReflectionFreeTests
{
    [Fact]
    public void VocabQuizSessionSnapshot_RoundTripsWithCamelCaseNamesAndKeepsDefaults()
    {
        var snapshot = new VocabQuizSessionSnapshot
        {
            PlanItemId = "plan-1",
            FocusVocabularyIds = ["w-1", "w-2"],
            BatchPool = [new VocabQuizBatchItemSnapshot { WordId = "w-1" }],
            RoundCursor = 3,
            CorrectCount = 2,
            UserMode = "MultipleChoice",
        };

        var json = snapshot.Serialize();
        var restored = VocabQuizSessionSnapshot.Deserialize(json);

        json.Should().Contain("\"planItemId\":\"plan-1\"").And.Contain("\"roundCursor\":3");
        restored.PlanItemId.Should().Be("plan-1");
        restored.FocusVocabularyIds.Should().Equal("w-1", "w-2");
        restored.BatchPool.Should().ContainSingle().Which.WordId.Should().Be("w-1");
        restored.RoundCursor.Should().Be(3);
        restored.CorrectCount.Should().Be(2);
        restored.UserMode.Should().Be("MultipleChoice");

        var sparse = VocabQuizSessionSnapshot.Deserialize("""{"planItemId":"p"}""");
        sparse.ResourceIds.Should().BeEmpty();
        sparse.UserMode.Should().BeEmpty();
    }

    [Fact]
    public async Task VersionCheckService_ReadsTheCamelCaseReply()
    {
        var handler = new CapturingHandler(_ => CapturingHandler.JsonReply(
            """{"latestVersion":"2.5","date":"2026-12-01","title":"New"}"""));
        var service = new VersionCheckService(new HttpClient(handler) { BaseAddress = new Uri("http://localhost") });

        await service.CheckForUpdateAsync("2.4");

        service.LatestVersion.Should().Be("2.5");
        service.IsUpdateAvailable.Should().BeTrue();
    }
}
