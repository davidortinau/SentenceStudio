using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Tests;

/// <summary>The real decoder (NAudio with NLayer) on a real MP3: the bars follow the clip.</summary>
public sealed class NativeClipWaveformTests
{
    private static readonly string Clip = Path.Combine(AppContext.BaseDirectory, "fixtures", "audio", "speech-gap-speech.mp3");

    [Fact]
    public async Task Measure_DrawsTheSilenceBetweenTheWordsLowerThanTheWords()
    {
        var waveform = new NativeClipWaveform(new AudioAnalyzer(NullLogger<AudioAnalyzer>.Instance),
            NullLogger<NativeClipWaveform>.Instance);

        var bars = await waveform.MeasureAsync(await File.ReadAllBytesAsync(Clip),
            NativeShadowingWaveform.BarCount, CancellationToken.None);

        Assert.NotNull(bars);
        Assert.Equal(NativeShadowingWaveform.BarCount, bars.Length);
        Assert.Equal(1f, bars.Max());
        // "Good morning", 0.9 s of silence, "good evening" in 2.36 s: the middle of the clip is the gap.
        var gap = bars[(int)(0.45 * bars.Length)..(int)(0.6 * bars.Length)];
        var words = bars[(int)(0.05 * bars.Length)..(int)(0.3 * bars.Length)];
        Assert.True(gap.Max() < 0.1f, $"gap peaks at {gap.Max()}");
        Assert.True(words.Average() > 0.3f, $"words average {words.Average()}");
    }

    [Fact]
    public async Task Measure_ReturnsNullForBytesThatAreNotAnMp3()
    {
        var waveform = new NativeClipWaveform(new AudioAnalyzer(NullLogger<AudioAnalyzer>.Instance),
            NullLogger<NativeClipWaveform>.Instance);
        Assert.Null(await waveform.MeasureAsync([1, 2, 3, 4], 80, CancellationToken.None));
    }
}
