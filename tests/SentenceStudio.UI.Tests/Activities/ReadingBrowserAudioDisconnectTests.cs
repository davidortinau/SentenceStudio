using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using SentenceStudio.Abstractions;
using SentenceStudio.Services;
using ReadingPage = SentenceStudio.WebUI.Pages.Reading;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// Reading drives the browser's audio element while a passage plays. A circuit that goes away
/// mid-playback ends the call quietly; a script failure on the same call is still the learner's
/// problem and surfaces.
/// </summary>
public sealed class ReadingBrowserAudioDisconnectTests
{
    private static readonly JSDisconnectedException Disconnected = new("Circuit disconnected");

    private static async Task<(ActivityPageFixture Fixture, ScriptedJsRuntime Js, ReadingPage Page)> OpenPlayingAsync()
    {
        var js = new ScriptedJsRuntime();
        var fixture = await ActivityPageFixture.CreateAsync(
            services => services.AddSingleton<IJSRuntime>(js));
        var (_, page) = await fixture.Renderer.RenderAsync<ReadingPage>();
        await fixture.Renderer.Dispatcher.InvokeAsync(() =>
        {
            var manager = new TimestampedAudioManager(
                new SentenceTimingCalculator(NullLogger<SentenceTimingCalculator>.Instance),
                ThrowingStub<IAudioPlayerFactory>.Create(),
                NullLogger<TimestampedAudioManager>.Instance);
            Members.Set(page, "_audioManager", manager);
            Members.Set(page, "isAudioLoaded", true);
            Members.Set(page, "_useJsAudio", true);
            Members.Set(page, "isAudioPlaying", true);
        });
        return (fixture, js, page);
    }

    [Fact]
    public async Task Pause_WhenTheCircuitDisconnects_EndsWithoutAnError()
    {
        var (fixture, js, page) = await OpenPlayingAsync();
        await using var _ = fixture;
        js.Failures["audioInterop.pause"] = Disconnected;

        await fixture.Renderer.InvokeAsync(page, "TogglePlayback");

        js.Calls.Should().Contain("audioInterop.pause");
        js.Calls.Should().NotContain("audioInterop.stopTimeTracking",
            "the pause did not happen, so there is no tracking to stop");
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task Pause_WhenTheScriptRejects_StillSurfaces()
    {
        var (fixture, js, page) = await OpenPlayingAsync();
        await using var _ = fixture;
        js.Failures["audioInterop.pause"] = new JSException("audio element missing");

        var toggle = () => fixture.Renderer.InvokeAsync(page, "TogglePlayback");

        await toggle.Should().ThrowAsync<JSException>();
    }

    [Theory]
    [InlineData("StartJsTimeTracking", "audioInterop.startTimeTracking")]
    [InlineData("StopJsTimeTracking", "audioInterop.stopTimeTracking")]
    public async Task TimeTracking_WhenTheCircuitDisconnects_EndsWithoutAnError(string method, string call)
    {
        var (fixture, js, page) = await OpenPlayingAsync();
        await using var _ = fixture;
        js.Failures[call] = Disconnected;

        await fixture.Renderer.InvokeAsync(page, method);

        js.Calls.Should().Contain(call);
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Theory]
    [InlineData("StartJsTimeTracking", "audioInterop.startTimeTracking")]
    [InlineData("StopJsTimeTracking", "audioInterop.stopTimeTracking")]
    public async Task TimeTracking_WhenTheScriptRejects_StillSurfaces(string method, string call)
    {
        var (fixture, js, page) = await OpenPlayingAsync();
        await using var _ = fixture;
        js.Failures[call] = new JSException("tracking failed");

        var run = () => fixture.Renderer.InvokeAsync(page, method);

        await run.Should().ThrowAsync<JSException>();
    }
}
