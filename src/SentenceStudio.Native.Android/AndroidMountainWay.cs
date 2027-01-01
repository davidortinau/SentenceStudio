using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The ways into and out of the mountain: whether its page is in use, and what it opened that comes back to it.
/// What is on screen follows from this and from the window, so folding, Back and a tab tapped again need no state of
/// their own. Used on the UI thread (docs/moeum.md, "Milestone 4: Android").
/// </summary>
internal sealed class AndroidMountainWay
{
    private enum Step { None, Opening, Open }

    private bool _inUse;
    private Step _word, _quiz;

    /// <summary>
    /// The phone's page. Beside the list the mountain is what the Library shows, so there is no page above it
    /// then, and folding shows one only when the mountain was used.
    /// </summary>
    internal bool ShowsPage(bool split) => _inUse && !split;

    /// <summary>A word was opened and its page is not there yet.</summary>
    internal bool IsWordOpening => _word == Step.Opening;

    /// <summary>The page was opened, or the mountain beside the list was touched.</summary>
    internal void Use() => _inUse = true;

    /// <summary>Back from the page, the tab tapped again, another place chosen in the list, another learner.</summary>
    internal void Leave() => (_inUse, _word) = (false, Step.None);

    internal void OpenWord() => (_inUse, _word) = (true, Step.Opening);

    /// <summary>Vocabulary closed, or was opened by something else.</summary>
    internal void ForgetWord() => _word = Step.None;

    /// <param name="open">The word's page, or the duplicates it led to, is open or still saving.</param>
    /// <returns>True once, when the word the mountain opened was closed: the list under it closes too.</returns>
    internal bool WordIsOver(bool open)
    {
        if (_word == Step.Opening && open)
            _word = Step.Open;
        if (_word != Step.Open || open)
            return false;
        _word = Step.None;
        return true;
    }

    internal void OpenQuiz() => (_inUse, _quiz) = (true, Step.Opening);

    /// <param name="running">A quiz or an activity fills the screen. A word Sam opens above it changes nothing here.</param>
    /// <returns>True once, when the quiz the mountain started is over.</returns>
    internal bool QuizIsOver(bool running)
    {
        if (_quiz == Step.Opening && running)
            _quiz = Step.Open;
        if (_quiz != Step.Open || running)
            return false;
        _quiz = Step.None;
        return true;
    }

    internal void Reset() => (_inUse, _word, _quiz) = (false, Step.None, Step.None);

    /// <summary>
    /// The word a screen reader's value asks for: one step on is the next lit word, and a place further away
    /// the lit word nearest to it on that side. -1 when there is none.
    /// </summary>
    internal static int Target(Mountain mountain, MountainLight light, int picked, float value)
    {
        var target = Math.Clamp((int)Math.Round(value), 0, mountain.Met - 1);
        // Nothing is picked: the value stands at the first word, so the first step goes to it.
        if (picked < 0)
            return target <= 1 ? mountain.Step(-1, 1, light) : Lit(target, 1);
        return target == picked ? -1 : Lit(target, target > picked ? 1 : -1);

        int Lit(int from, int by)
        {
            for (var at = from; at >= 0 && at < mountain.Met; at += by)
                if (light.On(mountain.Words[at]))
                    return at;
            // None that far: the last one on the way.
            for (var at = from - by; at >= 0 && at < mountain.Met && at != picked; at -= by)
                if (light.On(mountain.Words[at]))
                    return at;
            return -1;
        }
    }
}
