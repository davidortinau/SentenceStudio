using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using SentenceStudio.Abstractions;
using SentenceStudio.Services;
using SentenceStudio.Models;
using ReadingPage = SentenceStudio.WebUI.Pages.Reading;
#pragma warning disable BL0016

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// Reading stored the chosen speed but played at normal speed. The speed now reaches the player
/// in use, as the native Reading does: the app's own player (MAUI) or the browser's (WebApp).
/// </summary>
public sealed class ReadingPlaybackSpeedTests
{
    [Fact]
    public async Task WithTheAppsOwnPlayer_AChosenSpeedIsPlayed_AndStored()
    {
        var audio = new ActivityPageHarness.FakeAudioFactory();
        await using var fixture = await ActivityPageFixture.CreateAsync(
            services => services.AddSingleton<IAudioPlayerFactory>(audio));
        var (_, page) = await fixture.Renderer.RenderAsync<ReadingPage>();
        var manager = new TimestampedAudioManager(
            new SentenceTimingCalculator(NullLogger<SentenceTimingCalculator>.Instance),
            audio, NullLogger<TimestampedAudioManager>.Instance);
        const string transcript = "바다가 파래요.";
        await manager.LoadAudioAsync(new TimestampedAudio
        {
            AudioData = [1, 2, 3],
            FullTranscript = transcript,
            Characters = SentenceStudio.Services.Speech.TimestampedSpeech.ToCharacters(
                transcript.Select((c, i) => (c.ToString(), i * 0.2, i * 0.2 + 0.2))),
            Duration = 2,
        });
        await fixture.Renderer.Dispatcher.InvokeAsync(() =>
        {
            Members.Set(page, "_audioManager", manager);
            Members.Set(page, "isAudioLoaded", true);
            Members.Set(page, "_useJsAudio", false);
        });

        await fixture.Renderer.InvokeAsync(page, "OnSpeedChanged", new ChangeEventArgs { Value = "1.5" });

        audio.Players.Should().ContainSingle().Which.Rate.Should().Be(1.5);
        fixture.Preferences.Get("ReadingActivity_PlaybackSpeed", 1.0f).Should().Be(1.5f);
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task WithTheBrowsersPlayer_AChosenSpeedIsSentToTheAudioElement()
    {
        var js = new RateRecordingJsRuntime();
        await using var fixture = await ActivityPageFixture.CreateAsync(services => services.AddSingleton<IJSRuntime>(js));
        var (_, page) = await fixture.Renderer.RenderAsync<ReadingPage>();
        await fixture.Renderer.Dispatcher.InvokeAsync(() =>
        {
            Members.Set(page, "_audioManager", new TimestampedAudioManager(
                new SentenceTimingCalculator(NullLogger<SentenceTimingCalculator>.Instance),
                ThrowingStub<IAudioPlayerFactory>.Create(), NullLogger<TimestampedAudioManager>.Instance));
            Members.Set(page, "isAudioLoaded", true);
            Members.Set(page, "_useJsAudio", true);
        });

        await fixture.Renderer.InvokeAsync(page, "OnSpeedChanged", new ChangeEventArgs { Value = "0.75" });

        js.Rates.Should().Equal(0.75);
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task BeforeTheAudioIsLoaded_TheSpeedIsOnlyStored()
    {
        var js = new RateRecordingJsRuntime();
        await using var fixture = await ActivityPageFixture.CreateAsync(services => services.AddSingleton<IJSRuntime>(js));
        var (_, page) = await fixture.Renderer.RenderAsync<ReadingPage>();

        await fixture.Renderer.InvokeAsync(page, "OnSpeedChanged", new ChangeEventArgs { Value = "2" });

        js.Rates.Should().BeEmpty("there is no clip to speed up yet; loading applies it");
        fixture.Preferences.Get("ReadingActivity_PlaybackSpeed", 1.0f).Should().Be(2f);
    }

    private sealed class RateRecordingJsRuntime : IJSRuntime
    {
        public List<double> Rates { get; } = [];

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            if (identifier == "audioInterop.setPlaybackRate")
            {
                Rates.Add(Convert.ToDouble(args![0], System.Globalization.CultureInfo.InvariantCulture));
                return ValueTask.FromResult((TValue)(object)true);
            }
            return ValueTask.FromResult(default(TValue)!);
        }
    }
}
#pragma warning restore BL0016
