using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Repositories;
using SentenceStudio.Services;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Services.LanguageSegmentation;
using SentenceStudio.Services.Progress;
using SentenceStudio.Services.Timer;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebUI.Pages;
using SentenceStudio.WebUI.Services;
using SentenceStudio.WebUI.Shared.DailyReview;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// The empty page of each activity that works with words, over scratch SQLite with two learners: who is offered
/// something to add, what is saved and for whom, and how the activity goes on with it.
/// </summary>
public sealed class MaterialPageTests
{
    private const string Mine = ActivityPageFixture.OwnerA;
    private const string Theirs = ActivityPageFixture.OwnerB;
    private const string Typed = "바다, sea\n하늘 = sky\n학교\tschool\n구름, cloud\n나무, tree";

    public static TheoryData<string> Routes => ["vocab-quiz", "vocab-matching", "cloze", "translation", "writing", "word-association", "shadowing", "daily-review", "conjugation", "minimal-pairs"];

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task ALearnerWithoutWords_AddsThemThere_AndTheActivityGoesOnWithThem(string route)
    {
        await using var opened = await Opened.CreateAsync(route);
        await opened.Fixture.SeedResourceAsync(Theirs, ("비밀", "secret"));
        await opened.OpenAsync();

        opened.Text().Should().Contain("Add words to practice").And.Contain("Level 1").And.NotContain("비밀");
        opened.Has("material-written").Should().BeTrue();
        opened.Fixture.Toasts.Should().BeEmpty("the page says what is missing");
        opened.Started.Should().BeEmpty("no time is counted before there is something to do");

        await opened.TypeAsync("material-written", Typed);
        await opened.ClickAsync("material-words");

        var made = (await opened.Fixture.RowsAsync<LearningResource>()).Should().ContainSingle(row => row.UserProfileId == Mine).Subject;
        (made.MediaType, made.Language, made.Title).Should().Be(("Vocabulary List", "Korean", "My word list"));
        (await opened.Fixture.RowsAsync<VocabularyWord>()).Where(word => word.UserProfileId == Mine).Select(word => word.TargetLanguageTerm)
            .Should().BeEquivalentTo("바다", "하늘", "학교", "구름", "나무");
        (await opened.Fixture.RowsAsync<VocabularyWord>()).Should().ContainSingle(word => word.UserProfileId == Theirs);
        opened.Has("material").Should().BeFalse();
        opened.Fixture.Renderer.Unhandled.Should().BeEmpty();
        var address = route switch
        {
            "vocab-quiz" or "vocab-matching" or "word-association" => $"?resourceIds={made.Id}",
            "daily-review" or "conjugation" or "minimal-pairs" => null,
            _ => $"?resourceId={made.Id}",
        };
        if (address is null)
            opened.Fixture.Navigation.Visited.Should().BeEmpty("the activity chooses from all the learner's words itself");
        else
            opened.Fixture.Navigation.Visited.Should().ContainSingle().Which.Should().EndWith(address);
        opened.IsGoingOn().Should().BeTrue();
        // Word Association and the pairs' list count no time.
        opened.Started.Should().HaveCount(route is "word-association" or "minimal-pairs" or "daily-review" or "conjugation" ? 0 : 1);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task ALearnerWithWords_IsToldTheOtherReason_AndOffersNothingToAdd(string route)
    {
        await using var opened = await Opened.CreateAsync(route);
        // A word without a meaning cannot be practiced, and is a word all the same.
        await opened.Fixture.SeedResourceAsync(Mine, ("바다", ""));
        opened.Fixture.Ai.Respond = _ => null;

        await opened.OpenAsync();

        opened.Has("material").Should().BeFalse();
        opened.Text().Should().NotContain("Add words to practice");
        opened.Started.Should().BeEmpty();
        opened.Fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task WithNobodySignedIn_NothingIsOffered(string route)
    {
        await using var opened = await Opened.CreateAsync(route);
        opened.Fixture.Preferences.ActiveId = string.Empty;

        await opened.OpenAsync();

        opened.Has("material").Should().BeFalse();
        opened.Started.Should().BeEmpty();
        (await opened.Fixture.RowsAsync<LearningResource>()).Should().BeEmpty();
    }

    [Fact]
    public async Task APlanStep_KeepsItsAddress_WhenWordsAreAdded()
    {
        await using var opened = await Opened.CreateAsync("vocab-matching");
        await opened.OpenAsync();
        await opened.SetAsync("PlanItemId", "step-1");

        await opened.TypeAsync("material-written", Typed);
        await opened.ClickAsync("material-words");

        opened.Fixture.Navigation.Visited.Should().BeEmpty();
    }

    [Fact]
    public async Task ADoubleTap_AddsOnce()
    {
        await using var opened = await Opened.CreateAsync("reading");
        await opened.OpenAsync();
        opened.YouTube.Tracks = [new() { LanguageCode = "ko" }];
        opened.YouTube.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await opened.TypeAsync("material-link", "https://youtu.be/dQw4w9WgXcQ");

        var first = opened.SubmitAsync("material-link-form");
        opened.Text().Should().Contain("Adding it…");
        opened.Attribute("material-captions", "disabled").Should().Be("True");
        await opened.SubmitAsync("material-link-form");
        opened.YouTube.Hold.SetResult();
        await first;

        opened.YouTube.Asked.Should().Equal("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "https://www.youtube.com/watch?v=dQw4w9WgXcQ");
        (await opened.Fixture.RowsAsync<LearningResource>()).Should().ContainSingle().Which.Transcript.Should().Contain("안녕하세요");
        opened.Fixture.Navigation.Visited.Should().ContainSingle();
    }

    [Theory]
    [InlineData("https://example.com/watch?v=x", "That isn't a link to a YouTube video.")]
    [InlineData("http://169.254.169.254/latest", "That isn't a link to a YouTube video.")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", "That video couldn't be read.")]
    public async Task AFailure_SaysWhy_KeepsWhatWasTyped_AndCanBeTriedAgain(string link, string why)
    {
        await using var opened = await Opened.CreateAsync("video-watching");
        await opened.OpenAsync();
        // What a request that runs out of time throws.
        opened.YouTube.Fails = new TaskCanceledException();
        await opened.TypeAsync("material-link", link);

        await opened.SubmitAsync("material-link-form");

        opened.Text().Should().Contain(why);
        opened.Attribute("material-link", "value").Should().Be(link);
        opened.YouTube.Asked.Where(asked => asked != "https://www.youtube.com/watch?v=dQw4w9WgXcQ").Should().BeEmpty("only a video's own address is asked for");
        (await opened.Fixture.RowsAsync<LearningResource>()).Should().BeEmpty();
        opened.Fixture.Navigation.Visited.Should().BeEmpty();

        opened.YouTube.Fails = null;
        await opened.TypeAsync("material-link", "https://youtu.be/dQw4w9WgXcQ");
        await opened.SubmitAsync("material-link-form");
        opened.Has("material-error").Should().BeFalse();
        (await opened.Fixture.RowsAsync<LearningResource>()).Should().ContainSingle();
    }

    [Fact]
    public async Task LeavingWhileItIsAdded_OpensNothing()
    {
        await using var opened = await Opened.CreateAsync("video-watching");
        await opened.OpenAsync();
        opened.YouTube.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await opened.TypeAsync("material-link", "https://youtu.be/dQw4w9WgXcQ");
        var adding = opened.SubmitAsync("material-link-form");

        await opened.LeaveAsync();
        opened.YouTube.Hold.SetResult();
        await adding;

        opened.Fixture.Navigation.Visited.Should().BeEmpty();
        opened.Fixture.Renderer.Unhandled.Should().BeEmpty();
        opened.Started.Should().BeEmpty();
    }

    [Theory]
    [InlineData("material-words")]
    [InlineData("material-levels")]
    public async Task AnotherLearnerSigningInMeanwhile_GetsNothing_AndNothingIsWritten(string button)
    {
        await using var opened = await Opened.CreateAsync("cloze");
        await opened.OpenAsync();
        await opened.TypeAsync("material-written", Typed);
        opened.Fixture.Preferences.ActiveId = Theirs;

        await opened.ClickAsync(button);

        opened.Has("material-error").Should().BeTrue();
        (await opened.Fixture.RowsAsync<LearningResource>()).Should().BeEmpty();
        (await opened.Fixture.RowsAsync<VocabularyWord>()).Should().BeEmpty();
    }

    [Fact]
    public async Task TheWordsOfALevel_AreAdded_AndPracticed()
    {
        await using var opened = await Opened.CreateAsync("vocab-matching");
        await opened.OpenAsync();
        opened.Text().Should().Contain("National Institute of Korean Language");

        await opened.ClickAsync("material-level-2");
        opened.Text().Should().Contain("Add 2,809 words");
        await opened.ClickAsync("material-level-1");
        await opened.ClickAsync("material-levels");

        (await opened.Fixture.RowsAsync<VocabularyWord>()).Should().HaveCount(881).And.OnlyContain(word => word.UserProfileId == Mine);
        opened.IsGoingOn().Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EverydayWords_AreOffered_WhereThereAreNoneByLevel(bool hasOldList)
    {
        await using var opened = await Opened.CreateAsync("vocab-matching");
        await opened.LearnAsync(Mine, "German");
        if (hasOldList)
        {
            // The start's list was kept and its words were deleted.
            var (resource, _) = await opened.Fixture.SeedResourceAsync(Mine);
            await opened.ChangeAsync(db => { var row = db.LearningResources.Single(row => row.Id == resource.Id); (row.Language, row.Tags) = ("German", "starter,vocabulary"); });
        }
        await opened.OpenAsync();
        opened.Text().Should().Contain("Start with everyday words").And.NotContain("Level 1");

        opened.Fixture.Ai.Respond = _ => throw new HttpRequestException("offline");
        await opened.ClickAsync("material-starter");
        opened.Has("material-error").Should().BeTrue();

        opened.Fixture.Ai.Respond = _ => "Wasser,water\nBrot,bread\nMilch,milk";
        await opened.ClickAsync("material-starter");
        (await opened.Fixture.RowsAsync<VocabularyWord>()).Select(word => (word.TargetLanguageTerm, word.Language, word.UserProfileId)).Should()
            .BeEquivalentTo([("Wasser", "German", Mine), ("Brot", "German", Mine), ("Milch", "German", Mine)]);
        opened.IsGoingOn().Should().BeTrue();
    }

    [Fact]
    public async Task TheSource_AnswersOnlyForWhoIsSignedIn()
    {
        await using var opened = await Opened.CreateAsync("cloze");
        await opened.Fixture.SeedResourceAsync(Theirs, ("비밀", "secret"));
        var source = opened.Fixture.Services.CreateScope().ServiceProvider.GetRequiredService<IActivityMaterialSource>();

        (await source.HasWordsAsync(Mine, default)).Should().BeFalse("another learner's words are not theirs");
        foreach (var owner in new[] { Theirs, string.Empty })
        {
            foreach (var call in new Func<Task>[]
            {
                () => source.TargetLanguageAsync(owner, default), () => source.HasWordsAsync(owner, default), () => source.VideoTitleAsync(owner, "https://youtu.be/dQw4w9WgXcQ", default),
                () => source.CaptionsAsync(owner, "https://youtu.be/dQw4w9WgXcQ", default), () => source.ReadCaptionsAsync(owner, new(), default),
                () => source.SaveAsync(owner, new() { Title = "Not saved" }, [], default),
            })
                await call.Should().ThrowAsync<UnauthorizedAccessException>();
        }
        opened.YouTube.Asked.Should().BeEmpty();
        (await opened.Fixture.RowsAsync<LearningResource>()).Should().ContainSingle();
    }

    /// <summary>An activity's page opened by its address, without a resource.</summary>
    private sealed class Opened(ActivityPageFixture fixture, string route, Sessions sessions) : IAsyncDisposable
    {
        private int id;
        private IComponent page = null!;

        public ActivityPageFixture Fixture => fixture;
        public FakeYouTube YouTube => fixture.Services.GetRequiredService<FakeYouTube>();

        /// <summary>The practice rows that were begun.</summary>
        public List<string> Started => sessions.Started;

        public static async Task<Opened> CreateAsync(string route)
        {
            var sessions = (Sessions)(object)DispatchProxy.Create<IProgressService, Sessions>();
            var fixture = await ActivityPageFixture.CreateAsync(services =>
            {
                OpenActivity.Services(services);
                services.AddSingleton((IProgressService)(object)sessions);
                services.AddSingleton<IActivityTimerService>(sp => new ActivityTimerService(sp.GetRequiredService<IProgressService>()));
                services.AddSingleton<IAudioPlayerFactory>(new ActivityPageHarness.FakeAudioFactory());
                services.AddSingleton<IVoiceRecorder>(ThrowingVoice.Create());
                services.AddTransient<VideoWatchingService>();
                services.AddSingleton<StreamHistoryRepository>();
                services.AddSingleton<ClozureService>();
                services.AddSingleton<TranscriptSentenceExtractor>();
                services.AddSingleton<LanguageSegmenterFactory>();
                services.AddSingleton<ShadowingService>();
                services.AddSingleton<VocabQuizLaunchValidator>();
                services.AddSingleton<IActivitySessionService, ActivitySessionService>();
                services.AddSingleton(new PhotoViewerCoordinator(ThrowingStub<IPhotoViewerService>.Create(), NullLogger<PhotoViewerCoordinator>.Instance));
                services.AddScoped<ExampleSentenceRepository>();
                services.AddSingleton<VocabularyExampleGenerationService>();
                services.AddScoped<MinimalPairRepository>();
            });
            fixture.Ai.Respond = type => type == typeof(ClozureResponse)
                ? new ClozureResponse { Sentences = [new() { SentenceText = "바다가 넓어요.", RecommendedTranslation = "The sea is wide.", VocabularyWord = "바다", VocabularyWordAsUsed = "바다가", VocabularyWordGuesses = ["바다가", "하늘이"] }] }
                : type == typeof(TranslationResponse) ? new TranslationResponse { Sentences = [new() { SentenceText = "바다가 넓어요.", RecommendedTranslation = "The sea is wide.", TranslationVocabulary = ["바다가"] }] }
                : type == typeof(ShadowingSentencesResponse) ? new ShadowingSentencesResponse { Sentences = [new() { TargetLanguageText = "바다가 넓어요.", NativeLanguageText = "The sea is wide." }] }
                : null;
            return new(fixture, route, sessions);
        }

        public async Task OpenAsync()
        {
            (id, page) = route switch
            {
                "vocab-quiz" => await RenderAsync<VocabQuiz>(),
                "vocab-matching" => await RenderAsync<VocabMatching>(),
                "cloze" => await RenderAsync<Cloze>(),
                "translation" => await RenderAsync<Translation>(),
                "writing" => await RenderAsync<Writing>(),
                "word-association" => await RenderAsync<WordAssociation>(),
                "shadowing" => await RenderAsync<Shadowing>(),
                "daily-review" => await RenderAsync<DailyReviewActivity>(),
                "conjugation" => await RenderAsync<DailyReviewActivity>(new() { ["Mode"] = DailyReviewMode.Conjugation }),
                "minimal-pairs" => await RenderAsync<MinimalPairs>(),
                "reading" => await RenderAsync<Reading>(),
                _ => await RenderAsync<VideoWatching>(),
            };
            // Translate asks for a skill beside the words.
            if (route == "translation")
                await SetAsync("SkillIdParam", "skill");
            fixture.Renderer.Unhandled.Should().BeEmpty();
        }

        private async Task<(int, IComponent)> RenderAsync<TPage>(Dictionary<string, object?>? parameters = null) where TPage : IComponent
        {
            var (made, component) = await fixture.Renderer.RenderAsync<TPage>(ParameterView.FromDictionary(parameters ?? []));
            return (made, component);
        }

        /// <summary>The activity is past its empty page.</summary>
        public bool IsGoingOn() => route switch
        {
            "vocab-quiz" => Members.Get<object?>(page, "currentItem") is not null,
            "vocab-matching" => Members.Get<int>(page, "totalPairs") > 0,
            "cloze" => Has("cloze-prompt") || Text().Contains("The sea is wide.", StringComparison.Ordinal),
            "translation" => Has("translation-start"),
            "writing" => Has("writing-input"),
            "word-association" => Has("association-input"),
            "shadowing" => Text().Contains("바다가 넓어요.", StringComparison.Ordinal),
            // New words have not been missed, and five nouns have no forms: both say so now.
            "daily-review" or "conjugation" => Has("daily-review-empty"),
            _ => Text().Contains("Create", StringComparison.Ordinal),
        };

        public Task SetAsync(string parameter, object? value) => fixture.Renderer.Dispatcher.InvokeAsync(() => Members.Set(page, parameter, value));

        public Task LearnAsync(string owner, string language) => ChangeAsync(db => db.UserProfiles.Single(row => row.Id == owner).TargetLanguage = language);

        public async Task ChangeAsync(Action<ApplicationDbContext> change)
        {
            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            change(db);
            await db.SaveChangesAsync();
        }

        public Task TypeAsync(string field, string text) => fixture.Renderer.TypeIntoAsync(id, field, text);
        public Task ClickAsync(string testId) => fixture.Renderer.ClickElementAsync(id, "data-testid", testId);
        public Task SubmitAsync(string form) => fixture.Renderer.ChangeElementAsync(id, form, null, "onsubmit");
        public Task LeaveAsync() => fixture.Renderer.RemoveAsync(id);

        public string Text() => On(() => fixture.Renderer.RenderedText(id));
        public bool Has(string testId) => On(() => fixture.Renderer.TryGetAttribute(id, "data-testid", testId, "data-testid", out _));
        public string? Attribute(string testId, string name) => On(() => fixture.Renderer.TryGetAttribute(id, "data-testid", testId, name, out var value) ? value : null);

        private T On<T>(Func<T> read) => fixture.Renderer.Dispatcher.InvokeAsync(read).GetAwaiter().GetResult();

        public ValueTask DisposeAsync() => fixture.DisposeAsync();
    }

    /// <summary>The plan's service, which begins a practice row for each timer.</summary>
    public class Sessions : DispatchProxy
    {
        public List<string> Started { get; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name != nameof(IProgressService.StartAdHocSessionAsync))
                throw new NotSupportedException(targetMethod.Name);
            Started.Add(args!.OfType<PlanActivityType>().Single().ToString());
            return Task.FromResult("adhoc-1");
        }
    }

    /// <summary>No page records anything here.</summary>
    public class ThrowingVoice : DispatchProxy
    {
        public static IVoiceRecorder Create() => DispatchProxy.Create<IVoiceRecorder, ThrowingVoice>();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod!.ReturnType == typeof(Task) ? Task.CompletedTask : targetMethod.ReturnType == typeof(ValueTask) ? default(ValueTask) : null;
    }
}
