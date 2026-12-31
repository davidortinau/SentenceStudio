using SentenceStudio.Shared.Models;
using SentenceStudio.WebUI.Services;
using WritingPage = SentenceStudio.WebUI.Pages.Writing;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// Issue 433: which vocabulary blocks the Writing page shows after the shuffle button, after a
/// grade and after Continue practice. The assertions read the blocks the page rendered.
/// </summary>
public sealed class WritingVocabularyBlocksTests
{
    private const string NoMoreWords = "These are all the words for this activity.";

    // Eight words: a plan launch names the first six, so the last two are the learner's
    // words that the plan did not choose.
    private static readonly (string Target, string Native)[] Seed =
    [
        ("바다", "sea"), ("엽서", "postcard"), ("구름", "cloud"), ("나무", "tree"),
        ("사과", "apple"), ("의자", "chair"), ("창문", "window"), ("연필", "pencil"),
    ];

    private static string[] Terms(params int[] oneBased) =>
        oneBased.Select(index => Seed[index - 1].Target).ToArray();

    [Fact]
    public async Task PlanWords_ShuffleButton_BringsTheNextPlanWords_AndOnlyPlanWords()
    {
        await using var fixture = await ActivityPageFixture.CreateAsync(OpenActivity.Services);
        var (id, page) = await OpenWithPlanWordsAsync(fixture, planWords: 6);
        (await ShownAsync(fixture, id, page)).Should().Equal(Terms(1, 2, 3, 4));

        await fixture.Renderer.ClickElementAsync(id, "id", "writing-shuffle");
        (await ShownAsync(fixture, id, page)).Should().Equal(Terms(5, 6, 1, 2));

        await fixture.Renderer.ClickElementAsync(id, "id", "writing-shuffle");
        (await ShownAsync(fixture, id, page)).Should().Equal(Terms(3, 4, 5, 6));

        Said(fixture, id).Should().BeFalse("a shuffle that brought new words has nothing to say");
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    /// <summary>
    /// The review's finding on pull request 441: the blocks a session ended on must not decide
    /// where the next session starts. The Captain's decision 1 is here too: in a plan, a grade
    /// moves on to the next plan words, and never to a word outside the plan.
    /// </summary>
    [Fact]
    public async Task PlanWords_ContinuePractice_StartsAgainAtTheFirstPlanWords()
    {
        await using var fixture = await ActivityPageFixture.CreateAsync(OpenActivity.Services);
        var (id, page) = await OpenWithPlanWordsAsync(fixture, planWords: 6);
        fixture.Ai.Respond = _ => new GradeResponse
        {
            Accuracy = 90, Fluency = 70, VocabularyAnalysis = new List<VocabularyAnalysis>()
        };

        var afterEachGrade = new List<string[]>();
        foreach (var sentence in new[] { "첫 문장", "둘째 문장", "셋째 문장" })
        {
            await fixture.Renderer.Dispatcher.InvokeAsync(() => Members.Set(page, "userInput", sentence));
            await fixture.Renderer.InvokeAsync(page, "GradeMe");
            await fixture.Renderer.InvokeAsync(page, "WriteAnother");
            afterEachGrade.Add(await ShownAsync(fixture, id, page));
        }
        afterEachGrade[0].Should().Equal(Terms(5, 6, 1, 2));
        afterEachGrade[1].Should().Equal(Terms(3, 4, 5, 6));
        afterEachGrade[2].Should().Equal(Terms(1, 2, 3, 4));

        // One manual shuffle, so the session ends on blocks that are not the first four.
        await fixture.Renderer.ClickElementAsync(id, "id", "writing-shuffle");
        (await ShownAsync(fixture, id, page)).Should().Equal(Terms(5, 6, 1, 2));

        await fixture.Renderer.InvokeAsync(page, "ShowSummary");
        await fixture.Renderer.InvokeAsync(page, "ContinueAfterSummary");

        (await ShownAsync(fixture, id, page)).Should().Equal(Terms(1, 2, 3, 4),
            "a new session starts at the plan's first words, as the native apps do");
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    /// <summary>The reviewer's own steps: three grades, no manual shuffle, End session, Continue.</summary>
    [Fact]
    public async Task PlanWords_ThreeGradesThenContinue_ShowsTheFirstPlanWords()
    {
        await using var fixture = await ActivityPageFixture.CreateAsync(OpenActivity.Services);
        var (id, page) = await OpenWithPlanWordsAsync(fixture, planWords: 6);
        fixture.Ai.Respond = _ => new GradeResponse
        {
            Accuracy = 90, Fluency = 70, VocabularyAnalysis = new List<VocabularyAnalysis>()
        };
        foreach (var sentence in new[] { "첫 문장", "둘째 문장", "셋째 문장" })
        {
            await fixture.Renderer.Dispatcher.InvokeAsync(() => Members.Set(page, "userInput", sentence));
            await fixture.Renderer.InvokeAsync(page, "GradeMe");
            await fixture.Renderer.InvokeAsync(page, "WriteAnother");
        }

        await fixture.Renderer.InvokeAsync(page, "ShowSummary");
        await fixture.Renderer.InvokeAsync(page, "ContinueAfterSummary");

        (await ShownAsync(fixture, id, page)).Should().Equal(Terms(1, 2, 3, 4));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FourWords_ShuffleButton_SaysTheseAreAllTheWords(bool planLaunch)
    {
        await using var fixture = await ActivityPageFixture.CreateAsync(OpenActivity.Services);
        var (id, page) = planLaunch
            ? await OpenWithPlanWordsAsync(fixture, planWords: 4, seeded: 4)
            : await OpenWithResourceAsync(fixture, seeded: 4);
        var before = await ShownAsync(fixture, id, page);
        before.Should().BeEquivalentTo(Terms(1, 2, 3, 4));

        await fixture.Renderer.ClickElementAsync(id, "id", "writing-shuffle");

        (await ShownAsync(fixture, id, page)).Should().BeEquivalentTo(before);
        fixture.Renderer.RenderedText(id).Should().Contain(NoMoreWords);
    }

    [Fact]
    public async Task ResourceWords_ShuffleButton_AlwaysBringsAWordThatWasNotShowing()
    {
        await using var fixture = await ActivityPageFixture.CreateAsync(OpenActivity.Services);
        var (id, page) = await OpenWithResourceAsync(fixture, seeded: 5);
        var shown = await ShownAsync(fixture, id, page);

        for (var i = 0; i < 20; i++)
        {
            await fixture.Renderer.ClickElementAsync(id, "id", "writing-shuffle");
            var next = await ShownAsync(fixture, id, page);
            next.Should().HaveCount(4).And.OnlyHaveUniqueItems();
            next.Except(shown).Should().NotBeEmpty("each tap brings the word that was not showing");
            shown = next;
        }
        Said(fixture, id).Should().BeFalse();
    }

    /// <summary>Opens Writing as a plan item does: the plan's words by id, in the plan's order.</summary>
    private static async Task<(int Id, WritingPage Page)> OpenWithPlanWordsAsync(
        ActivityPageFixture fixture, int planWords, int seeded = 8)
    {
        var (resource, words) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, Seed[..seeded]);
        return await OpenAsync(fixture, page =>
        {
            Members.Set(page, "ResourceIdParam", resource.Id);
            Members.Set(page, "FocusVocabularyIdsParam",
                string.Join(',', words.Take(planWords).Select(word => word.Id)));
        });
    }

    private static async Task<(int Id, WritingPage Page)> OpenWithResourceAsync(
        ActivityPageFixture fixture, int seeded)
    {
        var (resource, _) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, Seed[..seeded]);
        return await OpenAsync(fixture, page => Members.Set(page, "ResourceIdParam", resource.Id));
    }

    // The renderer has no query string, so the page first loads with no launch parameters;
    // the parameters are then set as the query would and the page loads again.
    private static async Task<(int Id, WritingPage Page)> OpenAsync(
        ActivityPageFixture fixture, Action<WritingPage> launch)
    {
        var (id, page) = await fixture.Renderer.RenderAsync<WritingPage>();
        await fixture.Renderer.Dispatcher.InvokeAsync(() => launch(page));
        await fixture.Renderer.InvokeAsync(page, "LoadVocabulary");
        Members.Get<string>(page, "_owner").Should().Be(ActivityPageFixture.OwnerA);
        fixture.Toasts.Clear();
        return (id, page);
    }

    private static bool Said(ActivityPageFixture fixture, int id) => fixture.Renderer.TryGetAttribute(id, "id", "writing-notice", "id", out _);

    /// <summary>The seeded words the page shows, in the order it rendered them.</summary>
    private static async Task<string[]> ShownAsync(ActivityPageFixture fixture, int id, WritingPage page)
    {
        await fixture.Renderer.InvokeAsync(page, "StateHasChanged");
        var text = fixture.Renderer.RenderedText(id);
        return Seed.Select(word => (word.Target, At: text.IndexOf(word.Target, StringComparison.Ordinal)))
            .Where(word => word.At >= 0)
            .OrderBy(word => word.At)
            .Select(word => word.Target)
            .ToArray();
    }
}
