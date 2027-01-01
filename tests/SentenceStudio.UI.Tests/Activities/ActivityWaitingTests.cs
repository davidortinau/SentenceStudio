using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.WebUI.Shared.Activities;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>What is on screen while an activity reads or writes what it needs.</summary>
public sealed class ActivityWaitingTests
{
    private const string Slow = "This can take a little while.";

    public static TheoryData<WaitingFor> Shapes => [.. Enum.GetValues<WaitingFor>()];

    [Theory]
    [MemberData(nameof(Shapes))]
    public async Task EveryShape_SaysWhatIsDone_HasRoomForTheLineAfterIt_AndKeepsItsBarsFromAScreenReader(WaitingFor shape)
    {
        await using var fixture = await ActivityPageFixture.CreateAsync();
        await using var html = new HtmlRenderer(fixture.Services, fixture.Services.GetRequiredService<ILoggerFactory>());

        var page = await html.Dispatcher.InvokeAsync(async () =>
            (await html.RenderComponentAsync<ActivityWaiting>(Parameters(shape))).ToHtmlString());

        page.Should().Contain("Reading it").And.Contain("aria-busy=\"true\"").And.Contain("class=\"coming");
        Regex.Match(page, @"class=""practice-label waiting-slow invisible""[^>]*>([^<]*)<").Groups[1].Value.Should().Be(Slow);
        // Nothing is said yet, and it stands outside what is busy.
        Regex.IsMatch(page, @"^\s*<div class=""visually-hidden"" role=""status""[^>]*></div>").Should().BeTrue();
        foreach (Match bar in Regex.Matches(page, @"<div class=""coming"))
            IsHidden(page[..bar.Index], page[bar.Index..]).Should().BeTrue($"a bar of {shape} is hidden");
    }

    [Fact]
    public async Task WhatIsDone_IsSaidOnce_AndAfterEightSecondsThatItTakesLonger()
    {
        await using var fixture = await ActivityPageFixture.CreateAsync();
        var (id, _) = await fixture.Renderer.RenderAsync<ActivityWaiting>(Parameters(WaitingFor.Text));
        string Said() => fixture.Renderer.Dispatcher.InvokeAsync(() => fixture.Renderer.ElementTexts(id, "div", "data-testid", found => found == "it-announcement").Single())
            .GetAwaiter().GetResult();
        bool IsSlow()
        {
            string? look = null;
            fixture.Renderer.Dispatcher.InvokeAsync(() => fixture.Renderer.TryGetAttribute(id, "data-testid", "it-slow", "class", out look)).GetAwaiter().GetResult();
            return !look!.Contains("invisible");
        }

        Said().Should().BeEmpty("what is there at once was not waited for");
        await Task.Delay(1500);
        Said().Should().Be("Reading it");
        IsSlow().Should().BeFalse();
        await Task.Delay(8000);
        IsSlow().Should().BeTrue();
        Said().Should().Be("Reading it");

        await fixture.Renderer.RemoveAsync(id);
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    private static ParameterView Parameters(WaitingFor shape) => ParameterView.FromDictionary(new Dictionary<string, object?>
    {
        ["Id"] = "it", ["For"] = shape, ["Said"] = "Reading it",
    });

    /// <summary>Whether the element that starts <paramref name="after"/> is hidden from a screen reader, by itself or by what it is in.</summary>
    private static bool IsHidden(string before, string after)
    {
        if (after[..after.IndexOf('>')].Contains("aria-hidden=\"true\""))
            return true;
        var open = new Stack<bool>();
        foreach (Match tag in Regex.Matches(before, @"<(/?)(?:div|section|span|h2)\b([^>]*)>"))
        {
            if (tag.Groups[1].Value.Length > 0)
                open.Pop();
            else
                open.Push(tag.Groups[2].Value.Contains("aria-hidden=\"true\""));
        }
        return open.Contains(true);
    }
}
