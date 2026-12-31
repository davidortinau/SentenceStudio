using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;
using WordAssociationPage = SentenceStudio.WebUI.Pages.WordAssociation;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>A round of Word Association on the real page: collecting answers, checking them once, and the finish.</summary>
public sealed class WordAssociationRoundPageTests
{
    [Fact]
    public async Task Check_TakesWhatIsStillOnTheLine_AndChecksEachAnswerOnce()
    {
        await using var round = await OpenAsync(("여행", "travel"));
        round.Text().Should().Contain("Word 1 of 1").And.Contain("What does it make you think of?").And.Contain("Skip this word");
        await round.WriteAsync("비행끼");
        round.Line().Should().BeNullOrEmpty();
        await round.SubmitAsync();   // a second tap finds nothing on the line
        round.Texts("button", "answer-0").Should().Equal("비행끼");
        round.Has("answer-1").Should().BeFalse();
        await round.TypeAsync("지우개");
        round.Texts("button", "check").Should().Equal("Check 2 answers");
        round.Fixture.Ai.Respond = _ => Verdicts(("비행끼", true, false, "비행기"), ("지우개", false, false, null));
        round.Fixture.Ai.Hold();

        var checking = round.ClickAsync("check");
        await round.Fixture.Ai.Started;
        round.Text().Should().Contain("Checking your answers");
        round.Texts("button", "answer-1").Should().Equal("지우개");
        await round.ClickAsync("check");
        await round.TypeAsync("지우개");
        round.Fixture.Ai.Release();
        await checking;

        round.Fixture.Ai.Prompts.Should().ContainSingle();
        round.Texts("h2", "checked-title").Should().Equal("1 of 2 goes with it");
        round.Attribute("checked-0-text", "aria-label").Should().Be("비행기");
        round.Texts("div", "checked-0-why").Single().Should().Contain("You wrote 비행끼.");
        round.Texts("span", "checked-0-points").Should().Equal("1 point");
        round.Texts("span", "checked-1-points").Should().Equal("No link");
        round.Announcement().Should().StartWith("1 of 2 goes with it.");
        (await round.Fixture.RowsAsync<UserActivity>()).Should().ContainSingle().Which.Input.Should().Be("비행끼; 지우개");
        (await round.Fixture.RowsAsync<VocabularyProgress>()).Should().ContainSingle().Which.TotalAttempts.Should().Be(1);
    }

    [Fact]
    public async Task AddMore_ChecksOnlyTheNewAnswer_AndShowsAllOfThem()
    {
        await using var round = await OpenAsync(("여행", "travel"));
        round.Fixture.Ai.Respond = _ => Verdicts(("여권", true, false, null));
        await round.TypeAsync("여권");
        await round.ClickAsync("check");

        await round.ClickAsync("more");
        round.Texts("button", "next").Should().Equal(["See your round"], "nothing new was written yet");
        round.Fixture.Ai.Respond = _ => Verdicts(("제주도에 갔어요", true, true, null));
        await round.TypeAsync("제주도에 갔어요");
        await round.ClickAsync("check");

        round.Texts("h2", "checked-title").Should().Equal("2 of 2 go with it");
        round.Texts("span", "checked-1-points").Should().Equal("2 points");
        (await round.Fixture.RowsAsync<UserActivity>()).Select(row => row.Input).Should().BeEquivalentTo("여권", "제주도에 갔어요");
        await round.ClickAsync("next");
        round.Texts("h2", "finish-title").Should().Equal("3 points, your best round yet");
        (await round.Fixture.RowsAsync<WordAssociationScore>()).Should().ContainSingle().Which.RoundScore.Should().Be(3);
    }

    [Fact]
    public async Task ASkippedWord_IsNotInTheFinish()
    {
        await using var round = await OpenAsync(("여행", "travel"), ("약속", "promise"));
        round.Fixture.Ai.Respond = _ => Verdicts(("하나", true, false, null));
        var skipped = round.ForSam().Items.Single().Label!;
        await round.ClickAsync("skip");
        round.Text().Should().Contain("Word 2 of 2");
        await round.TypeAsync("하나");
        await round.ClickAsync("check");
        await round.ClickAsync("next");

        round.Text().Should().Contain("What you linked").And.NotContain(skipped);
        (await round.Fixture.RowsAsync<WordAssociationScore>()).Should().ContainSingle().Which.RoundScore.Should().Be(1);
        await round.ClickAsync("again");
        round.Text().Should().Contain("Word 1 of 2");
    }

    [Fact]
    public async Task AnAnswer_CanBeRemoved()
    {
        await using var round = await OpenAsync(("여행", "travel"));
        await round.WriteAsync("여권");
        round.Attribute("answer-0", "aria-label").Should().Be("Remove 여권");

        await round.ClickAsync("answer-0");

        round.Has("answer-0").Should().BeFalse();
        round.Has("skip").Should().BeTrue();
    }

    [Fact]
    public async Task AFailedCheck_KeepsTheAnswers_AndRecordsNothing()
    {
        await using var round = await OpenAsync(("여행", "travel"));
        round.Fixture.Ai.Respond = _ => throw new HttpRequestException("AI unavailable");
        await round.TypeAsync("여권");

        await round.ClickAsync("check");

        round.Has("notice").Should().BeTrue();
        round.Texts("button", "answer-0").Should().Equal("여권");
        round.Texts("button", "check").Should().Equal("Check 1 answer");
        (await round.Fixture.RowsAsync<UserActivity>()).Should().BeEmpty();
    }

    [Fact]
    public async Task LeavingWhileTheyAreChecked_RecordsNothing()
    {
        await using var round = await OpenAsync(("여행", "travel"));
        round.Fixture.Ai.Respond = _ => Verdicts(("여권", true, false, null));
        round.Fixture.Ai.Hold();
        await round.TypeAsync("여권");

        var checking = round.ClickAsync("check");
        await round.Fixture.Ai.Started;
        await round.Fixture.Renderer.RemoveAsync(round.Id);
        round.Fixture.Ai.Release();
        await checking;

        (await round.Fixture.RowsAsync<UserActivity>()).Should().BeEmpty();
        (await round.Fixture.RowsAsync<VocabularyProgress>()).Should().BeEmpty();
    }

    [Fact]
    public async Task AnswersTheGraderLeftOut_CanBeCheckedAgain()
    {
        await using var round = await OpenAsync(("여행", "travel"));
        await round.WriteAsync("여권");
        await round.TypeAsync("비행기");
        round.Fixture.Ai.Respond = _ => Verdicts(("여권", true, false, null));

        await round.ClickAsync("check");

        round.Texts("button", "check").Should().Equal("Check 1 answer");
        await round.ClickAsync("check");
        round.Texts("h2", "checked-title").Should().Equal("2 of 2 go with it");
    }

    /// <summary>The page asked for a Korean word's associations whatever the learner studied.</summary>
    [Fact]
    public async Task TheAnswers_AreCheckedInTheLanguagesOfTheLearnersProfile()
    {
        var fixture = await ActivityPageFixture.CreateAsync(services =>
        {
            OpenActivity.Services(services);
            services.AddSingleton<IFileSystemService>(new Languages());
        });
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            (await db.UserProfiles.FindAsync(ActivityPageFixture.OwnerA))!.TargetLanguage = "German";
            await db.SaveChangesAsync();
        }
        var (resource, _) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("Reise", "travel"));
        await using var round = await OpenActivity.OpenAsync<WordAssociationPage>(fixture, "association", "LoadWords", ("ResourceIdParam", resource.Id));
        fixture.Ai.Respond = _ => Verdicts(("Koffer", true, false, null));
        await round.TypeAsync("Koffer");

        await round.ClickAsync("check");

        fixture.Ai.Prompts.Should().Equal("German / English");
    }

    private static WordAssociationGradeResponse Verdicts(params (string Text, bool Related, bool IsSentence, string? Corrected)[] answers) => new()
    {
        Entries = [.. answers.Select(answer => new ClueGrade
        {
            Text = answer.Text, Related = answer.Related, IsCloze = answer.IsSentence, CorrectedText = answer.Corrected, Explanation = "A reason",
        })],
    };

    private static async Task<OpenActivity> OpenAsync(params (string, string)[] words)
    {
        var fixture = await ActivityPageFixture.CreateAsync(OpenActivity.Services);
        var (resource, _) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, words);
        return await OpenActivity.OpenAsync<WordAssociationPage>(fixture, "association", "LoadWords", ("ResourceIdParam", resource.Id));
    }

    private sealed class Languages : IFileSystemService
    {
        public string AppDataDirectory => Path.GetTempPath();

        public Task<Stream> OpenAppPackageFileAsync(string filename) =>
            Task.FromResult<Stream>(new MemoryStream("{{ target_language }} / {{ native_language }}"u8.ToArray()));
    }
}
