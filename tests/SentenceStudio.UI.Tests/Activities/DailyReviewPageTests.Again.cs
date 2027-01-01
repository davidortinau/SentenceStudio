using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebUI.Shared.DailyReview;

namespace SentenceStudio.UI.Tests.Activities;

// "You again": a word met in several texts ends the mix, its places first and then its sentence.
public sealed partial class DailyReviewPageTests
{
    private static readonly (string Title, string Kind, string Sentence)[] Met =
    [
        ("Textbook, chapter 6", WordSources.Class, "이 노래가 익숙해요."),
        ("Corner Store Ghost, episode 12", WordSources.Reading, "익숙한 목소리인데?"),
        ("Night Ferry, episode 4", WordSources.Drama, "이제 익숙해졌어요."),
    ];

    [Fact]
    public async Task YouAgain_ShowsTheWordAndItsPlaces_WithoutTheSentencesFieldOrButtons()
    {
        await using var fixture = await CreateAgainAsync();
        var (id, page) = await ToAgainAsync(fixture);

        fixture.Renderer.ElementTexts(id, "h2", "id", value => value == "daily-review-instruction").Should().Equal(Text["DailyReview_Again"]);
        Label(fixture, id, "daily-review-prompt").Should().Be("익숙하다");
        Shows(fixture, id, "to be used to");
        Shows(fixture, id, Format("DailyReview_AgainMet", 3));
        foreach (var (title, kind, sentence) in Met)
        {
            Shows(fixture, id, title);
            var place = Place(page, sentence);
            fixture.Renderer.ElementTexts(id, "span", "data-testid", value => value == $"daily-review-place-{place}-sentence").Should().Equal(sentence);
            Attribute(fixture, id, $"daily-review-place-{place}-sentence", "lang").Should().Be("ko-KR");
            Meaning(fixture, id, place).Should().Be(Text["DailyReview_ShowTranslation"]);
            fixture.Renderer.Everything(id).Should().Contain($"--ss-source-{kind}");
        }
        foreach (var other in new[] { "input", "form", "dont-know", "check", "next", "hear" })
            Has(fixture, id, $"daily-review-{other}").Should().BeFalse($"{other} belongs to the sentence");
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task ATranslation_IsAskedForOneAtATime_AndItsRowIsTextAfterwards()
    {
        await using var fixture = await CreateAgainAsync();
        var (id, page) = await ToAgainAsync(fixture);
        _help.Translate = prompt => prompt.Contains(Met[0].Sentence, StringComparison.Ordinal) ? "This song is familiar." : "Something else.";
        _help.HoldTranslation = new();
        int first = Place(page, Met[0].Sentence), second = Place(page, Met[1].Sentence);

        var asking = ClickAsync(fixture, id, $"daily-review-place-{first}");
        await UntilAsync(() => Task.FromResult(Meaning(fixture, id, first) == Text["DailyReview_Translating"]));
        await ClickAsync(fixture, id, $"daily-review-place-{second}");

        _help.Translations.Should().Be(1, "one is translated at a time");
        Meaning(fixture, id, second).Should().Be(Text["DailyReview_ShowTranslation"]);
        Attribute(fixture, id, $"daily-review-place-{second}", "aria-disabled").Should().Be("true");
        _help.HoldTranslation.SetResult();
        await asking;

        Meaning(fixture, id, first).Should().Be("This song is familiar.");
        Places(fixture, id).Should().NotContain($"daily-review-place-{first}", "there is nothing left to press").And.Contain($"daily-review-place-{second}");
        fixture.Renderer.ElementTexts(id, "div", "data-testid", value => value == "daily-review-announcement").Should().Equal("This song is familiar.");
        (await fixture.RowsAsync<ActivitySession>()).Single().StateJson.Should().Contain("This song is familiar.", "it is kept with the session");
        Has(fixture, id, "daily-review-again").Should().BeTrue();
    }

    [Fact]
    public async Task ATranslationThatCannotBeHad_IsSaid_AndCanBeAskedForAgain()
    {
        await using var fixture = await CreateAgainAsync();
        var (id, _) = await ToAgainAsync(fixture);

        await ClickAsync(fixture, id, "daily-review-place-0");

        Shows(fixture, id, Text["DailyReview_TranslateFailed"]);
        Meaning(fixture, id, 0).Should().Be(Text["DailyReview_ShowTranslation"]);
        _help.Translate = _ => "It is familiar.";
        await ClickAsync(fixture, id, "daily-review-place-0");
        Meaning(fixture, id, 0).Should().Be("It is familiar.");
        Has(fixture, id, "daily-review-notice").Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("It is familiar.")]
    public async Task ATranslationThatComesAfterLater_ChangesNothing(string? meaning)
    {
        await using var fixture = await CreateAgainAsync();
        var (id, page) = await ToAgainAsync(fixture);
        _help.Translate = _ => meaning;
        _help.HoldTranslation = new();
        var asking = ClickAsync(fixture, id, "daily-review-place-0");
        await UntilAsync(() => Task.FromResult(Meaning(fixture, id, 0) == Text["DailyReview_Translating"]));

        await ClickAsync(fixture, id, "daily-review-later");
        _help.HoldTranslation.SetResult();
        await asking;

        Runner(page).Session!.State.Finished.Should().BeTrue();
        await UntilAsync(() => Task.FromResult(Has(fixture, id, "daily-review-finish")));
        Has(fixture, id, "daily-review-notice").Should().BeFalse();
        var answer = (await fixture.RowsAsync<DailyReviewAnswer>()).Single(answer => answer.Step == DailyReviewAgainRules.LaterStep);
        (answer.UserProfileId, answer.WasCorrect).Should().Be((Owner, null));
        (await fixture.RowsAsync<ActivitySession>()).Single().StateJson.Should().NotContain("It is familiar.");
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task UseItInASentence_IsTheUsualStep_TimedFromThere()
    {
        await using var fixture = await CreateAgainAsync();
        var (id, page) = await ToAgainAsync(fixture);
        await Task.Delay(1500);

        await ClickAsync(fixture, id, "daily-review-use-it");

        Has(fixture, id, "daily-review-again").Should().BeFalse();
        Has(fixture, id, "daily-review-input").Should().BeTrue();
        Has(fixture, id, "daily-review-dont-know").Should().BeTrue();
        Members.Get<System.Diagnostics.Stopwatch>(page, "onStep").ElapsedMilliseconds.Should().BeLessThan(1500, "reading the places is not writing");
        await TypeAsync(fixture, id, "저는 이 일이 익숙해요.");
        _help.Sentences[^1].Should().Be("저는 이 일이 익숙해요.");
        await ClickAsync(fixture, id, "daily-review-next");
        Runner(page).Session!.State.Finished.Should().BeTrue();
        (await fixture.RowsAsync<DailyReviewAnswer>()).Should().ContainSingle(answer => answer.UserInput == "저는 이 일이 익숙해요.").Which.WasCorrect.Should().BeTrue();
    }

    private async Task<ActivityPageFixture> CreateAgainAsync()
    {
        var fixture = await CreateAsync(returning: false);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var word = await db.VocabularyWords.SingleAsync(word => word.TargetLanguageTerm == "익숙하다");
        foreach (var (title, kind, sentence) in Met)
        {
            db.LearningResources.Add(new LearningResource
            {
                Id = title, UserProfileId = Owner, Title = title, SourceKind = kind, Transcript = $"{sentence} 네.", Language = "Korean", MediaType = "Text",
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            });
            db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping { Id = "link " + title, ResourceId = title, VocabularyWordId = word.Id });
        }
        await db.SaveChangesAsync();
        return fixture;
    }

    private static async Task<(int Id, DailyReviewActivity Page)> ToAgainAsync(ActivityPageFixture fixture)
    {
        var (id, page) = await OpenAsync(fixture);
        // The session does not wait for the search; here it has to be over before the mix begins.
        await Members.Get<Task>(Runner(page), "AgainSearch");
        await ClickAsync(fixture, id, "daily-review-start");
        for (var steps = 0; Runner(page).Session!.Current is { IsAgain: false }; steps++)
        {
            steps.Should().BeLessThan(80);
            await StepAsync(fixture, id, page);
        }
        Runner(page).Session!.ShowsPlaces.Should().BeTrue();
        return (id, page);
    }

    private static int Place(DailyReviewActivity page, string sentence) =>
        Runner(page).Session!.Current!.Places.ToList().FindIndex(place => place.Sentence == sentence);

    private static string Meaning(ActivityPageFixture fixture, int id, int place) =>
        fixture.Renderer.ElementTexts(id, "span", "data-testid", value => value == $"daily-review-place-{place}-meaning").Single();

    /// <summary>The places that can be pressed.</summary>
    private static List<string> Places(ActivityPageFixture fixture, int id) => [.. Enumerable.Range(0, Met.Length).Select(place => $"daily-review-place-{place}")
        .Where(testId => fixture.Renderer.ElementTexts(id, "button", "data-testid", value => value == testId).Count > 0)];
}
