using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebUI.Services;
using ConversationPage = SentenceStudio.WebUI.Pages.Conversation;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// Backports B14 (an empty AI reply added an empty bubble; a failed opening or reply was silent
/// because ConversationService swallowed it) and B15 (the opening pasted "SYSTEM INSTRUCTIONS ...
/// TASK ..." into one user message, which Azure's content filter rejects, so the chat opened
/// empty; the persona prompt now goes as the system instructions through
/// /api/v1/ai/chat-messages).
/// </summary>
public sealed class ConversationStartAndReplyTests
{
    private const string StartFailed = "Error starting conversation.";
    private const string ReplyFailed = "Error getting response. Please try again.";

    [Fact]
    public async Task Start_SendsThePersonaPromptAsSystemInstructions_NotPastedIntoTheMessage()
    {
        await using var fixture = await CreateFixtureAsync();
        fixture.Ai.Respond = type => type == typeof(string) ? "안녕하세요!" : null;

        var (_, page) = await fixture.Renderer.RenderAsync<ConversationPage>();

        var call = fixture.Ai.MessageCalls.Should().ContainSingle().Subject;
        call.Instructions.Should().StartWith("Conversation.system.scriban-txt");
        var message = call.Messages.Should().ContainSingle().Subject;
        message.Role.Should().Be("user");
        message.Content.Should().StartWith("StartConversation.scriban-txt")
            .And.NotContain("SYSTEM INSTRUCTIONS").And.NotContain("Conversation.system");
        fixture.Ai.Prompts.Should().BeEmpty("the opening no longer goes as one combined prompt");
        Members.Get<List<ConversationChunk>>(page, "chunks").Should().ContainSingle()
            .Which.Text.Should().Be("안녕하세요!");
    }

    [Fact]
    public async Task Start_WithAScenario_SendsTheScenarioPromptAsSystemInstructions()
    {
        var scenario = new ConversationScenario
        {
            Name = "Cafe",
            PersonaName = "민지",
            PersonaDescription = "a barista",
            SituationDescription = "ordering coffee",
            ConversationType = ConversationType.Finite,
        };
        await using var fixture = await CreateFixtureAsync(scenario);
        fixture.Ai.Respond = type => type == typeof(string) ? "어서 오세요!" : null;

        var (_, page) = await fixture.Renderer.RenderAsync<ConversationPage>();

        var call = fixture.Ai.MessageCalls.Should().ContainSingle().Subject;
        call.Instructions.Should().StartWith("Conversation.scenario.scriban-txt");
        call.Messages.Should().ContainSingle().Which.Content.Should().StartWith("StartConversation.scenario.scriban-txt");
        var opening = Members.Get<List<ConversationChunk>>(page, "chunks").Should().ContainSingle().Subject;
        opening.Text.Should().Be("어서 오세요!");
        opening.Author.Should().Be("민지");
    }

    [Fact]
    public async Task Start_AiFails_TellsTheLearner()
    {
        await using var fixture = await CreateFixtureAsync();
        fixture.Ai.Respond = _ => throw new HttpRequestException("content_filter");

        var (_, page) = await fixture.Renderer.RenderAsync<ConversationPage>();

        fixture.Toasts.Should().Contain(t => t.Text == StartFailed && t.Type == ToastType.Error);
        fixture.Toasts.Should().NotContain(t => t.Text.Contains("content_filter"));
        Members.Get<List<ConversationChunk>>(page, "chunks").Should().BeEmpty();
    }

    [Fact]
    public async Task Start_EmptyOpening_TellsTheLearner_NotAnEmptyChat()
    {
        await using var fixture = await CreateFixtureAsync();
        fixture.Ai.Respond = type => type == typeof(string) ? "" : null;

        var (_, page) = await fixture.Renderer.RenderAsync<ConversationPage>();

        fixture.Toasts.Should().Contain(t => t.Text == StartFailed && t.Type == ToastType.Error);
        Members.Get<List<ConversationChunk>>(page, "chunks").Should().BeEmpty();
    }

    [Fact]
    public async Task Reply_Empty_TellsTheLearnerAndAddsNoEmptyBubble()
    {
        await using var fixture = await CreateFixtureAsync();
        var page = await OpenAsync(fixture);
        fixture.Ai.Respond = type => type == typeof(Reply) ? new Reply { Message = "  " } : null;

        await SendAsync(fixture, page, "커피 주세요.");

        fixture.Toasts.Should().Contain(t => t.Text == ReplyFailed && t.Type == ToastType.Error);
        var chunks = Members.Get<List<ConversationChunk>>(page, "chunks");
        chunks.Should().ContainSingle("only the opening; no empty reply bubble and no unanswered message")
            .Which.Role.Should().Be(ConversationRole.Assistant);
        Members.Get<string>(page, "userInput").Should().Be("커피 주세요.");
    }

    [Fact]
    public async Task Reply_AiFails_TellsTheLearner()
    {
        await using var fixture = await CreateFixtureAsync();
        var page = await OpenAsync(fixture);
        fixture.Ai.Respond = _ => throw new HttpRequestException("AI unavailable");

        await SendAsync(fixture, page, "커피 주세요.");

        fixture.Toasts.Should().Contain(t => t.Text == ReplyFailed && t.Type == ToastType.Error);
        Members.Get<List<ConversationChunk>>(page, "chunks").Should().ContainSingle(
            "the unanswered message goes back to the input box");
        Members.Get<string>(page, "userInput").Should().Be("커피 주세요.");
        Members.Get<bool>(page, "isWaitingForReply").Should().BeFalse();
        (await fixture.RowsAsync<ConversationChunk>()).Select(chunk => chunk.Text).Should().Equal(
            new[] { "안녕하세요!" }, "the message saved when it was sent leaves the history with it");
    }

    [Fact]
    public async Task Reply_FailsThenSentAgain_SendsTheMessageOnce()
    {
        await using var fixture = await CreateFixtureAsync();
        var page = await OpenAsync(fixture);
        fixture.Ai.Respond = _ => throw new HttpRequestException("AI unavailable");
        await SendAsync(fixture, page, "커피 주세요.");
        fixture.Ai.Respond = type => type == typeof(Reply) ? new Reply { Message = "네, 잠시만요." } : null;

        await fixture.Renderer.InvokeAsync(page, "SendMessage");

        var chunks = Members.Get<List<ConversationChunk>>(page, "chunks");
        chunks.Select(chunk => chunk.Text).Should().Equal("안녕하세요!", "커피 주세요.", "네, 잠시만요.");
        Members.Get<string>(page, "userInput").Should().BeEmpty();
    }

    [Fact]
    public async Task Reply_ScoresTheOwnersWords()
    {
        await using var fixture = await CreateFixtureAsync();
        var (_, words) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("커피", "coffee"));
        await fixture.SeedResourceAsync(ActivityPageFixture.OwnerB, ("주스", "juice"));
        var page = await OpenAsync(fixture);
        fixture.Ai.Respond = type => type == typeof(Reply)
            ? new Reply
            {
                Message = "네, 커피 드릴게요.",
                Comprehension = 90,
                VocabularyAnalysis =
                [
                    new VocabularyAnalysis { DictionaryForm = "커피", UsedForm = "커피", UsageCorrect = true },
                    new VocabularyAnalysis { DictionaryForm = "주스", UsedForm = "주스", UsageCorrect = true },
                ]
            }
            : null;

        await SendAsync(fixture, page, "커피와 주스 주세요.");

        Members.Get<List<ConversationChunk>>(page, "chunks")[^1].Text.Should().Be("네, 커피 드릴게요.");
        var progress = (await fixture.RowsAsync<VocabularyProgress>()).Should().ContainSingle().Subject;
        progress.UserId.Should().Be(ActivityPageFixture.OwnerA);
        progress.VocabularyWordId.Should().Be(words[0].Id);
    }

    [Fact]
    public async Task Reply_InFlightWhenTheConversationRestarts_LandsNowhere()
    {
        await using var fixture = await CreateFixtureAsync();
        var page = await OpenAsync(fixture);
        fixture.Ai.Respond = type => type == typeof(Reply)
            ? new Reply { Message = "늦은 답장" }
            : type == typeof(string) ? "새 대화" : null;
        fixture.Ai.Hold();
        await fixture.Renderer.Dispatcher.InvokeAsync(() => Members.Set(page, "userInput", "안녕하세요"));

        var sending = fixture.Renderer.InvokeAsync(page, "SendMessage");
        await fixture.Ai.Started;
        var restarting = fixture.Renderer.InvokeAsync(page, "ChangeLanguage", "Japanese");
        fixture.Ai.Release();
        await Task.WhenAll(sending, restarting);

        Members.Get<List<ConversationChunk>>(page, "chunks").Should().ContainSingle(
            "the late reply belongs to the conversation that was replaced")
            .Which.Text.Should().Be("새 대화");
    }

    [Fact]
    public async Task Reply_SavesTheConversationAsItHappens_WithTheGradeOnTheLearnersMessage()
    {
        await using var fixture = await CreateFixtureAsync();
        var page = await OpenAsync(fixture);
        (await fixture.RowsAsync<SentenceStudio.Shared.Models.Conversation>()).Should().BeEmpty(
            "opening the page and leaving saves nothing");
        fixture.Ai.Respond = type => type == typeof(Reply)
            ? new Reply { Message = "네, 잠시만요.", Comprehension = 90 }
            : null;

        await SendAsync(fixture, page, "커피 주세요.");

        var saved = (await fixture.RowsAsync<SentenceStudio.Shared.Models.Conversation>()).Should().ContainSingle().Subject;
        saved.UserProfileId.Should().Be(ActivityPageFixture.OwnerA);
        saved.Language.Should().Be("Korean");
        var messages = (await fixture.RowsAsync<ConversationChunk>()).OrderBy(chunk => chunk.SentTime).ToList();
        messages.Select(chunk => chunk.Text).Should().Equal("안녕하세요!", "커피 주세요.", "네, 잠시만요.");
        messages[1].Comprehension.Should().Be(90);
        messages.Should().OnlyContain(chunk => chunk.UserProfileId == ActivityPageFixture.OwnerA && chunk.ConversationId == saved.Id);
    }

    [Fact]
    public async Task History_ContinuesAnEarlierConversationAfterThePageOpensAgain()
    {
        await using var fixture = await CreateFixtureAsync();
        var first = await OpenAsync(fixture);
        fixture.Ai.Respond = type => type == typeof(Reply) ? new Reply { Message = "네, 잠시만요." } : null;
        await SendAsync(fixture, first, "커피 주세요.");
        var conversationId = (await fixture.RowsAsync<SentenceStudio.Shared.Models.Conversation>()).Single().Id;

        fixture.Ai.Respond = type => type == typeof(string) ? "새로운 대화" : null;
        var (id, page) = await fixture.Renderer.RenderAsync<ConversationPage>();
        await fixture.Renderer.ClickElementAsync(id, "id", "conversation-history-open");
        var history = Members.Get<IReadOnlyList<ConversationSummary>>(page, "history");
        history.Should().ContainSingle().Which.Should().Match<ConversationSummary>(
            item => item.Id == conversationId && item.MessageCount == 3 && item.Preview == "네, 잠시만요.");
        fixture.Renderer.RenderedText(id).Should().Contain("Earlier conversations").And.Contain("3 messages");

        await fixture.Renderer.ClickElementAsync(id, "id", $"conversation-history-{conversationId}-open");

        Members.Get<bool>(page, "showHistory").Should().BeFalse();
        Members.Get<List<ConversationChunk>>(page, "chunks").Select(chunk => chunk.Text)
            .Should().Equal("안녕하세요!", "커피 주세요.", "네, 잠시만요.");
        fixture.Ai.Respond = type => type == typeof(Reply) ? new Reply { Message = "여기 있어요." } : null;
        await SendAsync(fixture, page, "감사합니다.");
        (await fixture.RowsAsync<SentenceStudio.Shared.Models.Conversation>()).Should().ContainSingle();
        (await fixture.RowsAsync<ConversationChunk>()).OrderBy(chunk => chunk.SentTime).Select(chunk => chunk.Text)
            .Should().Equal("안녕하세요!", "커피 주세요.", "네, 잠시만요.", "감사합니다.", "여기 있어요.");
    }

    [Fact]
    public async Task History_DeletesAfterConfirming_AndShowsNoOtherLearnersConversations()
    {
        await using var fixture = await CreateFixtureAsync();
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SentenceStudio.Data.ApplicationDbContext>();
            db.Conversations.Add(new SentenceStudio.Shared.Models.Conversation { Id = "theirs", UserProfileId = ActivityPageFixture.OwnerB, Language = "Korean" });
            db.ConversationChunks.Add(new ConversationChunk { Id = "their-line", ConversationId = "theirs", UserProfileId = ActivityPageFixture.OwnerB, Text = "남의 대화", SentTime = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        fixture.Ai.Respond = type => type == typeof(string) ? "안녕하세요!" : null;
        var (id, page) = await fixture.Renderer.RenderAsync<ConversationPage>();
        fixture.Ai.Respond = type => type == typeof(Reply) ? new Reply { Message = "네." } : null;
        await SendAsync(fixture, page, "하나");
        var mine = (await fixture.RowsAsync<SentenceStudio.Shared.Models.Conversation>())
            .Single(row => row.UserProfileId == ActivityPageFixture.OwnerA).Id;

        await fixture.Renderer.ClickElementAsync(id, "id", "conversation-history-open");
        Members.Get<IReadOnlyList<ConversationSummary>>(page, "history").Select(item => item.Id).Should().Equal(mine);
        await fixture.Renderer.ClickElementAsync(id, "id", $"conversation-history-{mine}-delete");
        fixture.Renderer.RenderedText(id).Should().Contain("Delete this conversation?");
        (await fixture.RowsAsync<ConversationChunk>()).Should().HaveCount(4, "nothing is deleted before the learner confirms");
        fixture.Ai.Respond = type => type == typeof(string) ? "새 대화" : null;

        await fixture.Renderer.ClickElementAsync(id, "id", $"conversation-history-{mine}-delete-confirm");

        (await fixture.RowsAsync<SentenceStudio.Shared.Models.Conversation>()).Select(row => row.Id).Should().Equal("theirs");
        (await fixture.RowsAsync<ConversationChunk>()).Select(row => row.Id).Should().Equal("their-line");
        // The open conversation was the one deleted: a new chat starts.
        Members.Get<List<ConversationChunk>>(page, "chunks").Select(chunk => chunk.Text).Should().Equal("새 대화");
        Members.Get<bool>(page, "showHistory").Should().BeFalse();
    }

    [Fact]
    public async Task Save_Fails_TellsTheLearner_KeepsTheTranscript_AndSavesWithTheNextMessage()
    {
        FailingStore? failing = null;
        await using var fixture = await CreateFixtureAsync(sp => failing = new FailingStore(
            new SentenceStudio.Data.ConversationRepository(sp,
                sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<SentenceStudio.Data.ConversationRepository>>())));
        var page = await OpenAsync(fixture);
        fixture.Ai.Respond = type => type == typeof(Reply) ? new Reply { Message = "네." } : null;
        failing!.Failing = true;

        await SendAsync(fixture, page, "하나");

        fixture.Toasts.Should().Contain(t => t.Type == ToastType.Error && t.Text.StartsWith("This conversation could not be saved."));
        Members.Get<List<ConversationChunk>>(page, "chunks").Select(chunk => chunk.Text).Should().Equal("안녕하세요!", "하나", "네.");
        (await fixture.RowsAsync<ConversationChunk>()).Should().BeEmpty();

        failing.Failing = false;
        await SendAsync(fixture, page, "둘");
        (await fixture.RowsAsync<ConversationChunk>()).OrderBy(chunk => chunk.SentTime).Select(chunk => chunk.Text)
            .Should().Equal("안녕하세요!", "하나", "네.", "둘", "네.");
    }

    private sealed class FailingStore(SentenceStudio.Data.Stores.IConversationStore inner) : SentenceStudio.Data.Stores.IConversationStore
    {
        public bool Failing { get; set; }
        public Task<List<SentenceStudio.Shared.Models.Conversation>> GetAllConversationsAsync() => inner.GetAllConversationsAsync();
        public Task<SentenceStudio.Shared.Models.Conversation?> GetMostRecentConversationAsync() => inner.GetMostRecentConversationAsync();
        public Task<SentenceStudio.Shared.Models.Conversation?> GetConversationAsync(string id) => inner.GetConversationAsync(id);
        public Task<List<ConversationChunk>> GetConversationChunksAsync(string conversationId) => inner.GetConversationChunksAsync(conversationId);
        public Task<string?> SaveConversationAsync(SentenceStudio.Shared.Models.Conversation conversation) =>
            Failing ? Task.FromResult<string?>(null) : inner.SaveConversationAsync(conversation);
        public Task<bool> SaveConversationChunkAsync(ConversationChunk chunk) =>
            Failing ? Task.FromResult(false) : inner.SaveConversationChunkAsync(chunk);
        public Task<bool> DeleteConversationAsync(string conversationId) => inner.DeleteConversationAsync(conversationId);
        public Task<bool> DeleteConversationChunkAsync(string chunkId) => inner.DeleteConversationChunkAsync(chunkId);
    }

    private static async Task<ConversationPage> OpenAsync(ActivityPageFixture fixture)
    {
        fixture.Ai.Respond = type => type == typeof(string) ? "안녕하세요!" : null;
        var (_, page) = await fixture.Renderer.RenderAsync<ConversationPage>();
        Members.Get<List<ConversationChunk>>(page, "chunks").Should().ContainSingle();
        fixture.Toasts.Clear();
        return page;
    }

    private static async Task SendAsync(ActivityPageFixture fixture, ConversationPage page, string text)
    {
        await fixture.Renderer.Dispatcher.InvokeAsync(() => Members.Set(page, "userInput", text));
        await fixture.Renderer.InvokeAsync(page, "SendMessage");
    }

    private static Task<ActivityPageFixture> CreateFixtureAsync(params ConversationScenario[] scenarios) =>
        CreateFixtureAsync(null, scenarios);

    private static Task<ActivityPageFixture> CreateFixtureAsync(
        Func<IServiceProvider, SentenceStudio.Data.Stores.IConversationStore>? store,
        params ConversationScenario[] scenarios) =>
        ActivityPageFixture.CreateAsync(services =>
        {
            services.AddSingleton<ConversationService>();
            services.AddSingleton<SpeechVoicePreferences>();
            services.AddSingleton<IScenarioService>(new FixedScenarios(scenarios.ToList()));
            // The web host's owner-scoped store (EfDataServiceExtensions), on the fixture's SQLite.
            services.AddSingleton<SentenceStudio.Data.ConversationRepository>();
            services.AddSingleton<SentenceStudio.Services.Plans.IPlanDateContext>(
                new SentenceStudio.Services.Plans.PlanDateContext(TimeZoneInfo.Utc));
            if (store is not null)
                services.AddSingleton(store);
        });

    private sealed class FixedScenarios(List<ConversationScenario> scenarios) : IScenarioService
    {
        public Task<List<ConversationScenario>> GetAllScenariosAsync() => Task.FromResult(scenarios.ToList());
        public Task<ConversationScenario?> GetScenarioAsync(string id) => throw new NotSupportedException();
        public Task<List<ConversationScenario>> GetPredefinedScenariosAsync() => throw new NotSupportedException();
        public Task<List<ConversationScenario>> GetUserScenariosAsync() => throw new NotSupportedException();
        public Task<ConversationScenario> GetDefaultScenarioAsync() => throw new NotSupportedException();
        public Task<ConversationScenario> CreateScenarioAsync(ConversationScenario scenario) => throw new NotSupportedException();
        public Task<bool> UpdateScenarioAsync(ConversationScenario scenario) => throw new NotSupportedException();
        public Task<bool> DeleteScenarioAsync(string id) => throw new NotSupportedException();
        public Task<string?> GetNextClarificationQuestionAsync(ScenarioCreationState state) => throw new NotSupportedException();
        public Task<ScenarioCreationState> ParseCreationResponseAsync(string response, ScenarioCreationState state) => throw new NotSupportedException();
        public Task<ConversationScenario> FinalizeScenarioCreationAsync(ScenarioCreationState state) => throw new NotSupportedException();
        public Task<ConversationScenario?> GetScenarioForEditingAsync(string name) => throw new NotSupportedException();
        public Task SeedPredefinedScenariosAsync() => Task.CompletedTask;
        public ScenarioIntent DetectScenarioIntent(string message) => throw new NotSupportedException();
    }
}
