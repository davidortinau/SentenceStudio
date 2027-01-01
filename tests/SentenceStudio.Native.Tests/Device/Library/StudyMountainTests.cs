using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Data.Stores;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Native.Features.WordMountain;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device.Library;

/// <summary>Today's mountain on Study without a screen, on real device databases.</summary>
public sealed class StudyMountainTests : IDisposable
{
    private const string A = DeviceTestDatabase.OwnerA;
    private const string B = DeviceTestDatabase.OwnerB;
    private readonly DeviceTestDatabase _db = new();
    private readonly DeviceUserScopeProvider _scope = new();
    private readonly NativeSliceFixture.ScratchPreferences _preferences = new();
    private readonly Gate _gate;
    private readonly ServiceProvider _services;
    private readonly StudyMountain _study;

    public StudyMountainTests()
    {
        _gate = new(new DeviceMountainWordStore(_db.Databases, _db.Scope, NullLogger<DeviceMountainWordStore>.Instance));
        _services = new ServiceCollection().AddSingleton<ITodaysMountainStore>(_gate)
            .AddTransient<IPlanDateContext>(_ => new PlanDateContext(TimeZoneInfo.Utc)).BuildServiceProvider();
        _study = New();
        SignIn(A);
    }

    private StudyMountain New() => new(_services.GetRequiredService<IServiceScopeFactory>(), _scope, _preferences, NullLogger<StudyMountain>.Instance);

    public void Dispose()
    {
        _study.Dispose();
        _services.Dispose();
        _db.Dispose();
    }

    private void SignIn(string owner)
    {
        _db.Scope.Owner = owner;
        _scope.SetActiveUser(owner);
    }

    /// <summary>A store whose answers can wait.</summary>
    private sealed class Gate(ITodaysMountainStore inner) : ITodaysMountainStore
    {
        public TaskCompletionSource? Waits { get; set; }

        public async Task<TodaysWords> GetTodaysWordsAsync(string userProfileId, TodaysSet set, IPlanDateContext date, CancellationToken cancellationToken = default)
        {
            var waits = Waits;
            var words = await inner.GetTodaysWordsAsync(userProfileId, set, date, cancellationToken);
            if (waits is not null)
                await waits.Task;
            return words;
        }
    }

    private static NativePlanCard Card(string id, string? resource, bool completed, params string[] focus) =>
        new(id, PlanActivityType.VocabularyReview, id, id, 5, 0, completed, resource, null, [.. focus]);

    private static NativeDashboardState Guided(params NativePlanCard[] cards) =>
        new(NativePhase.Ready, Cards: [.. cards]) { TargetLanguage = "Korean" };

    private static NativeDashboardState SelfStudy(params string[] resources) => Guided() with
    {
        Mode = NativeDashboardMode.ChooseOwn, ChooseOwn = new([], [], [.. resources], null),
    };

    [Fact]
    public void TheWords_AreThoseOfTheFocusInUse_AndNoneWithoutAPlan()
    {
        var guided = Guided(Card("quiz", null, true, "w1", "w2"), Card("read", "r1", false));
        Assert.Equal(["w1", "w2"], StudyMountain.SetOf(guided).WordIds);
        Assert.Equal(["r1"], StudyMountain.SetOf(Guided(Card("read", "r1", false))).ResourceIds);
        foreach (var phase in new[] { NativePhase.Loading, NativePhase.Error, NativePhase.Empty, NativePhase.PendingSync, NativePhase.Blocked })
            Assert.True(StudyMountain.SetOf(guided with { Phase = phase }).IsEmpty);
        Assert.True(StudyMountain.SetOf(Guided()).IsEmpty);
        Assert.True(StudyMountain.SetOf(guided with { IsNewUser = true }).IsEmpty);

        Assert.Equal(["r2"], StudyMountain.SetOf(SelfStudy("r2")).ResourceIds);
        Assert.True(StudyMountain.SetOf(SelfStudy()).IsEmpty);
        // The choices not read yet, or not readable.
        Assert.True(StudyMountain.SetOf(Guided(Card("quiz", null, false, "w1")) with { Mode = NativeDashboardMode.ChooseOwn }).IsEmpty);
    }

    private Task KnownNowAsync(string word) => _db.ExecAsync(A,
        """INSERT INTO "VocabularyStageChange" VALUES (@id, @owner, @word, 'Learning', 'Known', @at)""",
        ("@id", "c-" + word), ("@owner", A), ("@word", word), ("@at", DateTime.UtcNow));

    private Task MarkKnownAsync(string word) => _db.ExecAsync(A, """
        INSERT INTO "VocabularyProgress" (
            "Id", "ApplicationAttempts", "ApplicationCorrect", "CorrectAttempts", "CreatedAt", "CurrentPhase", "CurrentStreak",
            "EaseFactor", "ExposureCount", "FirstSeenAt", "IsCompleted", "IsPromoted", "IsUserDeclared", "LastPracticedAt", "MasteryScore",
            "MultipleChoiceCorrect", "ProductionAttempts", "ProductionCorrect", "ProductionInStreak", "RecognitionAttempts",
            "RecognitionCorrect", "ReviewInterval", "TextEntryCorrect", "TotalAttempts", "UpdatedAt", "UserDeclaredAt", "UserId",
            "VerificationState", "VocabularyWordId")
        VALUES (
            'p-' || @word, 0, 0, 0, @at, 0, 0, 0, 0, @at, 0, 0, 1, @at, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, @at, @at, @owner, @known, @word)
        """, ("@known", (int)VerificationStatus.Confirmed), ("@at", DateTime.UtcNow), ("@owner", A), ("@word", word));

    [Fact]
    public async Task AWordLearnedToday_FillsInOnce_OnThisDevice()
    {
        await _db.SeedLearnerAsync(A, "LearnerLed", "w1", "w2", "w3");
        var plan = Guided(Card("quiz", null, false, "w1", "w2"));
        await _study.FollowAsync(A, plan);
        var before = _study.In(300, 120)!;
        Assert.Equal((2, 0), (before.Met, before.Filling.Count));
        Assert.Same(before, _study.In(300, 120));

        await MarkKnownAsync("w1");
        await KnownNowAsync("w1");
        await _study.FollowAsync(A, plan with { });
        var after = _study.In(300, 120)!;
        Assert.Equal(["w1"], after.Filling);
        // The sync after the session reads them again while they fill in.
        await _study.FollowAsync(A, plan with { });
        Assert.Same(after, _study.In(300, 120));
        Assert.Equal(0, after.At(0).Known);
        _study.KeepFilled(after);
        Assert.Empty(_study.In(300, 120)!.Filling);

        // Also after a restart, and for another set.
        using var again = New();
        await again.FollowAsync(A, SelfStudy("resource-" + A[..8]));
        Assert.Equal((3, 0), (again.In(300, 120)!.Met, again.In(300, 120)!.Filling.Count));
    }

    [Fact]
    public async Task ALateAnswer_AnotherLearnerOrLanguage_AndALoadingPlan_ShowNothingOfTheLast()
    {
        await _db.SeedLearnerAsync(A, "LearnerLed", "w1", "w2", "w3");
        var plan = Guided(Card("quiz", null, false, "w1", "w2"));
        var wait = _gate.Waits = new();
        var late = _study.FollowAsync(A, plan);
        _gate.Waits = null;
        await _study.FollowAsync(A, Guided(Card("quiz", null, false, "w3")));
        wait.SetResult();
        await late;
        Assert.Equal(1, _study.In(300, 120)!.Met);

        // The same learner and language: the last words stand while they are read again.
        wait = _gate.Waits = new();
        late = _study.FollowAsync(A, plan);
        Assert.True(_study.HasWords);
        wait.SetResult();
        await late;
        Assert.Equal(2, _study.In(300, 120)!.Met);

        wait = _gate.Waits = new();
        late = _study.FollowAsync(A, plan with { TargetLanguage = "German" });
        Assert.False(_study.HasWords);
        Assert.Null(_study.In(300, 120));
        _gate.Waits = null;
        await _study.FollowAsync(A, plan with { Phase = NativePhase.Loading });
        wait.SetResult();
        await late;
        Assert.False(_study.HasWords);

        SignIn(B);
        await _study.FollowAsync(A, plan);
        Assert.False(_study.HasWords);
    }
}
