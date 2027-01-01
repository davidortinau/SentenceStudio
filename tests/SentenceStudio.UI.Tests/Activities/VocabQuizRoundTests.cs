using System.Collections;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Services;
using SentenceStudio.Services.Api;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// What a round of the real page keeps of its answers and says of them, through the rules every client shares: the
/// marks, a wrong choice, how well a word is known, the summary, and the same after leaving and resuming.
/// </summary>
public sealed class VocabQuizRoundTests
{
    [Fact]
    public async Task AWrongChoice_WaitsForNext_AndNamesOnlyTheWordItWasMixedUpWith()
    {
        await using var harness = await OpenAsync(choices: true, delayMs: 1000);
        var word = harness.Get<VocabularyQuizItem>("currentItem").Word;
        // The sound buttons are on, so until the answer a choice is a letter; it is then only what was chosen from.
        Choices(harness.Html()).Should().Equal("Option A", "Option B", "Option C", "Option D");
        var other = await ChooseWrongAsync(harness);

        var page = harness.Html();
        Choices(page).Should().HaveCount(4).And.OnlyContain(said => harness.Get<List<VocabularyWord>>("distractorScope").Any(known => known.TargetLanguageTerm == said));
        Row(page, "wrong").Should().Contain(other.TargetLanguageTerm).And.Contain("Your answer").And.Contain("bi-x-lg");
        Row(page, "right").Should().Contain(word.TargetLanguageTerm).And.Contain("Correct").And.Contain("bi-check-lg");
        page.Should().Contain($"{word.TargetLanguageTerm} means “{word.NativeLanguageTerm}”").And.Contain("id=\"quiz-next\"").And.NotContain("round-next-filling");
        Regex.Match(page, @"data-testid=""quiz-mixed-up"">([^<]+)<").Groups[1].Value.Should().Be(other.NativeLanguageTerm);
        var rest = harness.Get<List<VocabularyQuizItem>>("sessionItems").Select(item => item.Word).Where(item => item.Id != word.Id && item.Id != other.Id).ToList();
        rest.Should().NotBeEmpty();
        foreach (var asked in rest)
            page.Should().NotContain(asked.NativeLanguageTerm, "it may still be asked in this round");
        Marks(page).Should().Equal("wrong", "ahead", "ahead", "ahead");

        await Task.Delay(1400);
        harness.Get<VocabularyQuizItem>("currentItem").Word.Id.Should().Be(word.Id, "it is looked at for as long as the learner wants");
        await harness.DispatchAsync("NextItem");
        harness.Get<VocabularyQuizItem>("currentItem").Word.Id.Should().NotBe(word.Id);
    }

    [Fact]
    public async Task ARightChoice_GoesOnByItself()
    {
        await using var harness = await OpenAsync(choices: true, delayMs: 1000);
        var word = harness.Get<VocabularyQuizItem>("currentItem").Word;

        await harness.DispatchAsync("SelectMultipleChoice", word.TargetLanguageTerm);

        var page = harness.Html();
        page.Should().Contain("round-next-filling").And.Contain("--fill-time: 1000ms");
        Marks(page).Should().Equal("right", "ahead", "ahead", "ahead");
        await harness.WaitUntilAsync(() => harness.Get<VocabularyQuizItem>("currentItem").Word.Id != word.Id, 4000);
    }

    [Fact]
    public async Task BeforeAnAnswer_NothingOnThePageGivesItAway()
    {
        await using var harness = await OpenAsync();
        var word = harness.Get<VocabularyQuizItem>("currentItem").Word;
        harness.Html().Should().NotContain(word.TargetLanguageTerm);
        Told(harness).Should().Contain(word.NativeLanguageTerm).And.NotContain(word.TargetLanguageTerm);

        await harness.DispatchAsync("OpenFacts");
        var facts = harness.Html();
        facts.Should().Contain("How well you know this word").And.Contain("Back to the question").And.Contain("Right answers").And.Contain("None yet")
            .And.NotContain(word.TargetLanguageTerm).And.NotContain($">{word.NativeLanguageTerm}<");

        harness.Set("showInfoPanel", false);
        await harness.DispatchAsync("StateHasChanged");
        harness.Html().Should().Contain("id=\"quiz-text-input\"", "the question is as it was");
    }

    [Fact]
    public async Task WithOnlySound_TheWordIsNotShownUntilItIsAnswered_OnScreenOrToSam()
    {
        await using var harness = await OpenAsync(beforeRender: h =>
        {
            var preferences = h.Services.GetRequiredService<VocabularyQuizPreferences>();
            preferences.UseTextPrompt = false;
            preferences.UseAudioPrompt = true;
            preferences.UsePhotoPrompt = false;
        });
        var word = harness.Get<VocabularyQuizItem>("currentItem").Word;
        var page = harness.Html();
        page.Should().Contain("Listen, then write the word in Korean").And.Contain("aria-label=\"Play again\"")
            .And.NotContain(word.NativeLanguageTerm).And.NotContain(word.TargetLanguageTerm);
        Told(harness).Should().NotContain(word.NativeLanguageTerm).And.NotContain(word.TargetLanguageTerm);

        harness.Set("userInput", "가나");
        await harness.DispatchAsync("SubmitTextInput");
        harness.Html().Should().Contain(word.NativeLanguageTerm);
        Told(harness).Should().Contain(word.NativeLanguageTerm).And.Contain(word.TargetLanguageTerm);
    }

    [Fact]
    public async Task ASoundAnsweredWithAChoice_KeepsItsButton_AndAPictureComesWithWhatIsSaidOfTheAnswer()
    {
        await using var harness = await OpenAsync(beforeRender: h =>
        {
            var preferences = h.Services.GetRequiredService<VocabularyQuizPreferences>();
            preferences.UseTextPrompt = false;
            preferences.UseAudioPrompt = true;
            preferences.UsePhotoPrompt = false;
            preferences.ShowMnemonicImage = true;
        });
        var word = harness.Get<VocabularyQuizItem>("currentItem").Word;
        word.MnemonicImageUri = "https://example.invalid/word.png";
        harness.Set("userMode", "MultipleChoice");
        await harness.DispatchAsync("StateHasChanged");
        harness.Html().Should().Contain("quiz-listen-button").And.NotContain("quiz-photo-t");

        await harness.DispatchAsync("SelectMultipleChoice", harness.Get<string>("correctAnswer"));
        var answered = harness.Html();
        answered.Should().Contain("quiz-listen-button").And.Contain(word.NativeLanguageTerm);
        var asked = answered[answered.IndexOf("class=\"quiz-asked", StringComparison.Ordinal)..answered.IndexOf("data-testid=\"quiz-between\"", StringComparison.Ordinal)];
        asked.Should().NotContain("quiz-photo-t", "nothing is added beside what was asked");
        answered.Should().Contain("id=\"quiz-photo-thumbnail\"").And.Contain("id=\"quiz-photo-toggle\"");
        answered.Should().Contain("practice-between-top", "the sentence leaves room for the picture under it");
        harness.Get<bool>("isCountingDown").Should().BeTrue();

        await harness.DispatchAsync("ToggleMnemonicImage");

        harness.Get<bool>("isCountingDown").Should().BeFalse("the question waits while its picture is looked at");
        harness.Html().Should().Contain("id=\"quiz-next\"").And.NotContain("round-next-filling");
    }

    [Fact]
    public async Task APictureAlone_KeepsAPlaceForItsWord_WithoutSayingIt()
    {
        await using var harness = await OpenAsync(beforeRender: h =>
        {
            var preferences = h.Services.GetRequiredService<VocabularyQuizPreferences>();
            preferences.UseTextPrompt = false;
            preferences.UseAudioPrompt = false;
            preferences.UsePhotoPrompt = true;
        });
        var item = harness.Get<VocabularyQuizItem>("currentItem");
        item.Word.MnemonicImageUri = "https://example.invalid/word.png";
        await harness.DispatchAsync("LoadCurrentItem", false);
        harness.Set("userMode", "MultipleChoice");
        await harness.DispatchAsync("StateHasChanged");
        var word = harness.Get<VocabularyQuizItem>("currentItem").Word;
        Place(harness.Html()).Should().Contain("invisible").And.NotContain(word.NativeLanguageTerm);

        await harness.DispatchAsync("SelectMultipleChoice", harness.Get<string>("correctAnswer"));

        Place(harness.Html()).Should().Contain("invisible", "the place is as large as before").And.Contain(word.NativeLanguageTerm);

        static string Place(string page) => Regex.Match(page, @"<div class=""practice-kept"">.*?</div>\s*</div>", RegexOptions.Singleline).Value;
    }

    [Fact]
    public async Task ARoundLeftAndResumed_EndsInASummaryOfAllOfIt()
    {
        await using var harness = await OpenAsync();
        var order = harness.Get<List<VocabularyQuizItem>>("roundWordOrder").Select(item => item.Word).ToList();
        harness.Get<List<VocabularyQuizItem>>("sessionItems").Select(item => item.Word.Id).Should().Equal(order.Select(word => word.Id), "the marks are in the order asked");

        await TypeAsync(harness, "가나");
        await harness.DispatchAsync("NextItem");
        await TypeAsync(harness, order[1].TargetLanguageTerm!);
        await harness.DispatchAsync("NextItem");

        await ResumeAsync(harness);
        Marks(harness.Html()).Should().Equal("wrong", "right", "current", "ahead");
        foreach (var word in order.Skip(2))
        {
            await TypeAsync(harness, word.TargetLanguageTerm!);
            await harness.DispatchAsync("NextItem");
        }

        var summary = harness.Html();
        summary.Should().Contain("Vocabulary Quiz, round 1").And.Contain("3 of 4 right").And.Contain($"{order[0].TargetLanguageTerm}").And.Contain("It comes back in a later round.")
            .And.Contain("You wrote 가나").And.Contain("3 right").And.Contain("Next round").And.Contain("Finish quiz")
            .And.NotContain("tomorrow", "no step of today's plan is done");

        // The summary itself is resumed with what was answered.
        await ResumeAsync(harness);
        harness.Html().Should().Contain("3 of 4 right").And.Contain("You wrote 가나");

        await harness.DispatchAsync("SetupNewRound");
        harness.Get<List<VocabularyQuizItem>>("batchPool").Should().OnlyContain(item => item.WrongAnswer == null, "what was answered belongs to its round");
        Marks(harness.Html()).Should().Equal("current", "ahead", "ahead", "ahead");
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(4, true)]
    public async Task LeavingOnAnAnsweredQuestion_GoesOnFromTheNextOne(int answers, bool finished)
    {
        await using var harness = await OpenAsync();
        var order = harness.Get<List<VocabularyQuizItem>>("roundWordOrder").Select(item => item.Word).ToList();
        for (var i = 0; i < answers; i++)
        {
            if (i > 0)
                await harness.DispatchAsync("NextItem");
            await TypeAsync(harness, "가나");
        }
        var key = harness.Get<string>("launchContextKey");
        await harness.DispatchAsync("RecordPendingAttemptAsync");
        await harness.DispatchAsync("SavePastAnsweredItem");
        await harness.DispatchAsync("PersistSnapshotAsync");

        // Asked again, the answer would be scored twice.
        var saved = VocabQuizSavedState.Deserialize((await harness.Services.GetRequiredService<IActivitySessionService>()
            .GetResumableAsync(ActivityPageHarness.OwnerA, "VocabularyReview", key))!.StateJson);
        saved.Snapshot.CurrentTurnInRound.Should().Be(answers);
        saved.Snapshot.TotalTurns.Should().Be(answers);
        saved.SummaryVisible.Should().Be(finished);
        saved.Snapshot.RoundsCompleted.Should().Be(finished ? 1 : 0);
        saved.Snapshot.BatchPool.Count(word => word.WrongAnswer is not null).Should().Be(answers);
        if (!finished)
            saved.Snapshot.UserMode.Should().Be(harness.Get<List<VocabularyQuizItem>>("roundWordOrder")[answers].ChooseInteractionMode());
    }

    [Fact]
    public async Task LeavingWhileNextIsStillRunning_SkipsNoQuestion()
    {
        await using var harness = await OpenAsync();
        await TypeAsync(harness, "가나");
        await harness.DispatchAsync("RecordPendingAttemptAsync");
        await harness.DispatchAsync("StepPastCurrentItem", true);

        await harness.DispatchAsync("SavePastAnsweredItem");

        harness.Get<int>("currentTurnInRound").Should().Be(1, "the turn was already done with");
    }

    [Fact]
    public async Task LeavingOnTheLastWordThereIs_FinishesTheQuiz()
    {
        await using var harness = await OpenAsync();
        var key = harness.Get<string>("launchContextKey");
        await TypeAsync(harness, harness.Get<VocabularyQuizItem>("currentItem").Word.TargetLanguageTerm!);
        // Every other word has left the quiz, and this one does with its answer.
        var last = harness.Get<VocabularyQuizItem>("currentItem");
        last.Progress!.MasteryScore = .95f;
        last.Progress.CurrentStreak = 9;
        harness.Get<List<VocabularyQuizItem>>("batchPool").RemoveAll(item => item != last);
        harness.Get<List<VocabularyQuizItem>>("roundWordOrder").RemoveAll(item => item != last);
        harness.Set("pendingAttempt", null!);
        harness.Set("scoredAnswerThisRun", true);

        await harness.DispatchAsync("DisposeAsync");

        (await harness.Services.GetRequiredService<IActivitySessionService>().GetResumableAsync(ActivityPageHarness.OwnerA, "VocabularyReview", key))
            .Should().BeNull("a run without words could never be continued");
    }

    [Fact]
    public async Task AWrongRetype_SaysThatItIsNotRight_UntilItIsChanged()
    {
        await using var harness = await OpenAsync();
        var right = harness.Get<VocabularyQuizItem>("currentItem").Word.TargetLanguageTerm!;
        await TypeAsync(harness, "가나");
        harness.Html().Should().NotContain("fw-semibold text-danger");

        harness.Set("userInput", "가다");
        await harness.DispatchAsync("SubmitTextInput");
        var page = harness.Html();
        page.Should().Contain("fw-semibold text-danger").And.Contain("You wrote 가다. Type the correct answer to go on.");

        harness.Set("userInput", right);
        await harness.DispatchAsync("SubmitTextInput");
        harness.Html().Should().Contain("id=\"quiz-next\"").And.NotContain("fw-semibold text-danger");
    }

    [Theory]
    [InlineData("plan-step")]
    [InlineData(null)]
    public async Task TomorrowsDailyReview_IsNamedOnlyWhenTheMissesCanBeInIt(string? planItem)
    {
        await using var harness = await OpenAsync();
        await TypeAsync(harness, "가나");
        harness.Set("PlanItemId", planItem);
        harness.Set("currentTurnInRound", 3);
        await harness.DispatchAsync("NextItem");

        if (planItem is null)
            harness.Html().Should().NotContain("Daily Review");
        else
            harness.Html().Should().Contain("tomorrow’s Daily Review");
    }

    [Fact]
    public async Task AWordAnotherAppTookOutOfTheRound_WasRight_AndIsDone()
    {
        await using var harness = await OpenAsync();
        var (sessions, key) = (harness.Services.GetRequiredService<IActivitySessionService>(), harness.Get<string>("launchContextKey"));
        var saved = VocabQuizSavedState.Deserialize((await sessions.GetResumableAsync(ActivityPageHarness.OwnerA, "VocabularyReview", key))!.StateJson);
        var gone = saved.Snapshot.RoundWordOrder[0];
        var other = saved with
        {
            SummaryVisible = true,
            Snapshot = saved.Snapshot with
            {
                BatchPool = saved.Snapshot.BatchPool.Where(word => word.WordId != gone)
                    .Select(word => word with { WrongAnswer = new("to lend", false) }).ToList(),
                RoundWordOrder = saved.Snapshot.RoundWordOrder.Skip(1).ToList(),
                CurrentTurnInRound = 3, RoundsCompleted = 1,
            },
        };
        await sessions.SaveSnapshotAsync(ActivityPageHarness.OwnerA, "VocabularyReview", key, other.Serialize());

        await ResumeAsync(harness);

        harness.Html().Should().Contain("1 of 4 right").And.Contain("You chose “to lend”").And.Contain("is done for this quiz.");
    }

    [Fact]
    public async Task WithNoWordLeft_TheQuizIsFinished_AndSaysWhatItCameTo()
    {
        await using var harness = await OpenAsync();
        foreach (var item in harness.Get<List<VocabularyQuizItem>>("roundWordOrder").ToList())
        {
            item.SessionMCCorrect = item.SessionTextCorrect = 3;
            await TypeAsync(harness, item.Word.TargetLanguageTerm!);
            await harness.DispatchAsync("NextItem");
        }
        harness.Html().Should().Contain("Every word here is done").And.Contain("You answered 4 questions. 4 were right.").And.Contain("Finish quiz").And.NotContain("Next round");
    }

    [Fact]
    public async Task ASavedQuiz_IsOfferedWithItsNextQuestion_AndOneThatCannotBeUsedOnlyStartsAgain()
    {
        await using var harness = await OpenAsync();
        await TypeAsync(harness, "가나");
        await harness.DispatchAsync("NextItem");
        await harness.DispatchAsync("OnInitializedAsync");

        harness.Html().Should().Contain("Pick up where you left off").And.Contain("Question 2 of 4 is next.").And.Contain("id=\"quiz-resume\"").And.Contain("Start fresh")
            .And.NotContain("Use in a sentence", "no question is on screen");

        await harness.DispatchAsync("RejectResume", 1);
        harness.Html().Should().Contain("cannot be resumed").And.NotContain("id=\"quiz-resume\"").And.Contain("Start fresh");
    }

    [Fact]
    public async Task ASentenceThatDoesNotCount_IsAMiss_AndMarksOnlyWhatChanged()
    {
        ActivityPageHarness? opened = null;
        var ai = new ScriptedAiGateway();
        await using var harness = await VocabQuizSentenceShortcutTests.OpenQuizAsync(beforeRender: created => opened = created, configure: services =>
        {
            services.AddSingleton<IAiGatewayClient>(ai);
            services.AddSingleton<SentenceStudio.Abstractions.IFileSystemService>(_ => new TemplateFiles(opened!.AppData.FullName));
        });
        var item = harness.Get<VocabularyQuizItem>("currentItem");
        var term = item.Word.TargetLanguageTerm!;
        ai.Respond = _ => new GradeResponse
        {
            Accuracy = 60, Fluency = 70, CorrectedSentence = $"{term}에 갔어요",
            VocabularyAnalysis = [new() { UsedForm = term, DictionaryForm = term, UsageCorrect = false, UsageExplanation = "It needs another particle." }],
        };
        await harness.DispatchAsync("OpenSentenceShortcut");
        harness.Set("sentenceShortcutInput", $"{term}를 갔어요");

        await harness.DispatchAsync("SubmitSentenceShortcut");

        var page = harness.Html();
        page.Should().Contain("fit here yet").And.Contain("count yet").And.Contain("It needs another particle.").And.Contain("Accuracy 60%, fluency 70%");
        Regex.Match(page, @"word-part word-wrong""[^>]*>(?<text>[^<]*)<").Groups["text"].Value.Should().Be("를");
        Regex.Match(page, @"word-part word-right""[^>]*>(?<text>[^<]*)<").Groups["text"].Value.Should().Be("에");
        item.WrongAnswer.Should().Be(new VocabQuizWrongAnswer($"{term}를 갔어요", true));
        harness.Get<int>("totalTurns").Should().Be(1);
        (await harness.WithDbAsync(db => Task.FromResult(db.VocabularyLearningContexts.Count()))).Should().Be(0, "only a sentence that counts is recorded");
    }

    [Fact]
    public async Task AQuizOnOneNamedWord_AsksIt_AmongTheLearnersOtherWords()
    {
        await using var harness = await OpenAsync();
        var word = harness.Get<VocabularyQuizItem>("currentItem").Word;
        harness.Set("FocusVocabularyIdsParam", word.Id);
        await harness.DispatchAsync("LoadVocabulary");
        harness.Get<List<VocabularyQuizItem>>("vocabItems").Should().ContainSingle().Which.Word.Id.Should().Be(word.Id);

        harness.Get<VocabularyQuizItem>("currentItem").PendingRecognitionCheck = true;
        await harness.DispatchAsync("ShowCurrentItemAsync", false);

        harness.Get<IList>("choiceOptions").Count.Should().BeGreaterThan(1, "one choice alone asks nothing");
    }

    private static async Task<ActivityPageHarness> OpenAsync(bool choices = false, int delayMs = 60000, Action<ActivityPageHarness>? beforeRender = null)
    {
        var harness = await VocabQuizSentenceShortcutTests.OpenQuizAsync(beforeRender: created =>
        {
            created.Services.GetRequiredService<VocabularyQuizPreferences>().AutoAdvanceDuration = delayMs;
            beforeRender?.Invoke(created);
        });
        if (choices)
        {
            harness.Get<VocabularyQuizItem>("currentItem").PendingRecognitionCheck = true;
            await harness.DispatchAsync("ShowCurrentItemAsync", false);
        }
        else
            harness.Set("userMode", "Text");
        await harness.DispatchAsync("StateHasChanged");
        return harness;
    }

    private static async Task TypeAsync(ActivityPageHarness harness, string answer)
    {
        harness.Set("userMode", "Text");
        harness.Set("userInput", answer);
        await harness.DispatchAsync("CheckAnswer");
    }

    private static async Task<VocabularyWord> ChooseWrongAsync(ActivityPageHarness harness)
    {
        var word = harness.Get<VocabularyQuizItem>("currentItem").Word;
        var other = harness.Get<List<VocabularyWord>>("distractorScope").First(candidate => candidate.Id != word.Id);
        await harness.DispatchAsync("SelectMultipleChoice", other.TargetLanguageTerm);
        return other;
    }

    private static async Task ResumeAsync(ActivityPageHarness harness)
    {
        harness.Set("resumableSession", await harness.Services.GetRequiredService<IActivitySessionService>()
            .GetResumableAsync(ActivityPageHarness.OwnerA, "VocabularyReview", harness.Get<string>("launchContextKey")));
        harness.Set("showSessionSummary", false);
        await harness.DispatchAsync("ResumePreviousSessionAsync");
        harness.Get<bool>("resumeRejected").Should().BeFalse();
    }

    /// <summary>What Sam is told of the screen.</summary>
    private static string Told(ActivityPageHarness harness)
    {
        var described = harness.Call<SentenceStudio.WebUI.Services.CoachScreenDescription>("DescribeForSam");
        return System.Text.Json.JsonSerializer.Serialize(described, new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    private static string[] Marks(string html) => Regex.Matches(html, @"data-mark=""(?<mark>[a-z]+)""").Select(match => match.Groups["mark"].Value).ToArray();

    /// <summary>What the choices say, without the words that only a screen reader has.</summary>
    private static string[] Choices(string page) =>
        [.. Regex.Matches(page, @"class=""practice-option-text""[^>]*>([^<]*)<").Select(match => match.Groups[1].Value)];

    private static string Row(string html, string state) =>
        Regex.Match(html, $@"data-state=""{state}"".*?(?=data-state=|id=""quiz-next"")", RegexOptions.Singleline).Value;
}
