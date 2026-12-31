using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebUI.Services;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>An activity page on screen, used as a learner does: by what it shows, and by its buttons and its line.</summary>
/// <param name="Name">What the page's element and test IDs start with.</param>
internal sealed record OpenActivity(ActivityPageFixture Fixture, int Id, IComponent Component, string Name) : IAsyncDisposable
{
    /// <summary>The services every one of these pages needs: a browser, and the learner's own scope.</summary>
    public static void Services(IServiceCollection services)
    {
        ActivityPageFixture.WithLearnerScope(services);
        services.AddSingleton<IJSRuntime>(new ActivityPageHarness.RecordingJsRuntime());
    }

    /// <summary>
    /// Opens the page with its launch. The renderer has no query string, so the page first loads with none; the
    /// launch is then set as the query would, and the page loads again.
    /// </summary>
    public static async Task<OpenActivity> OpenAsync<TPage>(ActivityPageFixture fixture, string name, string load, params (string Name, string? Value)[] launch)
        where TPage : IComponent
    {
        var (id, page) = await fixture.Renderer.RenderAsync<TPage>();
        if (launch.Length > 0)
        {
            await fixture.Renderer.Dispatcher.InvokeAsync(() =>
            {
                foreach (var (parameter, value) in launch)
                    Members.Set(page, parameter, value);
            });
            await fixture.Renderer.InvokeAsync(page, load);
            await fixture.Renderer.InvokeAsync(page, "StateHasChanged");
            fixture.Toasts.Clear();
        }
        fixture.Renderer.Unhandled.Should().BeEmpty();
        return new(fixture, id, page, name);
    }

    public string Text() => On(() => Fixture.Renderer.RenderedText(Id));
    public string Page() => On(() => Fixture.Renderer.Everything(Id));

    /// <param name="id">Without the activity's name.</param>
    public bool Has(string id) => On(() => Fixture.Renderer.TryGetAttribute(Id, "data-testid", $"{Name}-{id}", "data-testid", out _));

    public string? Attribute(string id, string name) =>
        On(() => Fixture.Renderer.TryGetAttribute(Id, "data-testid", $"{Name}-{id}", name, out var value) ? value : null);

    public List<string> Texts(string element, string id) => On(() => Fixture.Renderer.ElementTexts(Id, element, "data-testid", found => found == $"{Name}-{id}"));

    public string Announcement() => Texts("div", "announcement").Single();

    /// <summary>What is on the line.</summary>
    public string? Line() => Attribute("input", "value");

    public Task ClickAsync(string id) => Fixture.Renderer.ClickElementAsync(Id, "data-testid", $"{Name}-{id}");
    public Task TypeAsync(string text) => Fixture.Renderer.TypeIntoAsync(Id, $"{Name}-input", text);

    /// <summary>Enter, or the button that sends the line.</summary>
    public Task SubmitAsync() => Fixture.Renderer.ChangeElementAsync(Id, $"{Name}-form", null, "onsubmit");

    public async Task WriteAsync(string text)
    {
        await TypeAsync(text);
        await SubmitAsync();
    }

    public CoachScreenDescription ForSam() => On(() => (CoachScreenDescription)Component.GetType()
        .GetMethod("DescribeForSam", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(Component, null)!);

    private T On<T>(Func<T> read) => Fixture.Renderer.Dispatcher.InvokeAsync(read).GetAwaiter().GetResult();

    public ValueTask DisposeAsync() => Fixture.DisposeAsync();

    /// <summary>A grade with a corrected sentence, as the server answers now.</summary>
    public static GradeResponse Grade(string corrected, string meaning = "What it says.", double accuracy = 100, params string[] usedWords) => new()
    {
        Accuracy = accuracy,
        Fluency = 90,
        CorrectedSentence = corrected,
        SentenceMeaning = meaning,
        AccuracyExplanation = "Why it is so.",
        GrammarNotes = new GrammarNotes { Explanation = "Why it is so." },
        VocabularyAnalysis = usedWords.Select(word => new VocabularyAnalysis { DictionaryForm = word, UsedForm = word, UsageCorrect = true }).ToList(),
    };
}
