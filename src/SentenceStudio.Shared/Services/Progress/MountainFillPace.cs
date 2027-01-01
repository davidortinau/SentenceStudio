namespace SentenceStudio.Services.Progress;

/// <summary>
/// How fast the words that became known fill in on today's mountain, one after another: about four seconds at the
/// most, however many they are. With animations removed they are all filled in at once.
/// </summary>
public sealed record MountainFillPace(int Words)
{
    /// <summary>Before the first one, so that the page is there to see it.</summary>
    public static TimeSpan Wait { get; } = TimeSpan.FromMilliseconds(500);

    /// <summary>From one word to the next, and after the last.</summary>
    public TimeSpan Each { get; } = TimeSpan.FromMilliseconds(Math.Clamp(4000.0 / Math.Max(1, Words), 60, 350));

    public TimeSpan Duration => Wait + Each * (Words + 1);

    /// <summary>How many have begun to fill in at a time, and how large each of them is then, 1 is whole.</summary>
    public int Begun(TimeSpan elapsed) => elapsed < Wait ? 0 : Math.Min(Words, 1 + (int)((elapsed - Wait) / Each));

    /// <param name="at">Its place in <see cref="TodaysMountain.Filling"/>.</param>
    public double Size(int at, TimeSpan elapsed)
    {
        var done = Math.Clamp((elapsed - Wait - Each * at) / (Each * 1.5), 0, 1);
        // A little larger than it stays, then back.
        return done < 0.7 ? 1.25 * (1 - Math.Pow(1 - done / 0.7, 2)) : 1.25 - 0.25 * (done - 0.7) / 0.3;
    }
}
