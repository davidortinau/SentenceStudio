namespace SentenceStudio.Native.Tests;

internal sealed class ScratchShadowingSpeech : INativeShadowingSpeech
{
    public NativeSpeechClipStatus Status { get; set; } = NativeSpeechClipStatus.Ready;
    public List<(string Owner, string Text, string Language)> Requests { get; } = [];
    /// <summary>When set, each request hangs until it completes, ignoring cancellation.</summary>
    public TaskCompletionSource<bool>? Hang { get; set; }

    /// <summary>When true, a timed clip carries timings: the text's characters spread evenly over the 4 s clip.</summary>
    public bool Timed { get; set; }

    public async Task<NativeSpeechClip> GetAsync(
        string owner, string text, string language, CancellationToken cancellationToken)
    {
        Requests.Add((owner, text, language));
        if (Hang is { } hang)
            await hang.Task;
        return new NativeSpeechClip(Status,
            Status == NativeSpeechClipStatus.Ready ? [1, 2, 3] : null);
    }

    public async Task<NativeSpeechClip> GetTimedAsync(
        string owner, string text, string language, CancellationToken cancellationToken)
    {
        var clip = await GetAsync(owner, text, language, cancellationToken);
        if (!Timed || clip.Status != NativeSpeechClipStatus.Ready)
            return clip;
        var each = 4000.0 / text.Length;
        return clip with
        {
            Timings = [.. text.Select((c, i) => new SentenceStudio.Contracts.Speech.CharacterTimestamp
                { Char = c.ToString(), StartMs = i * each, EndMs = (i + 1) * each })]
        };
    }
}
