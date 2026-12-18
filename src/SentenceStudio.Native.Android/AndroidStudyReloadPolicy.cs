using SentenceStudio.Native;

namespace SentenceStudio.Native.Android;

/// <summary>What <see cref="AndroidStudyReloadPolicy.Next"/> asks the shell to do.</summary>
internal enum AndroidStudyReload { None, Now, Later }

/// <summary>
/// iOS AppController.Shell (ReloadStudyIfDue): a Study load that the trip away from the app
/// broke is loaded again once the learner is looking at Study. Armed on the return only by what
/// the trip could have broken (a Study load that was running, or one that had already failed);
/// one reload, then one more a little later if that failed too, then it is the learner's.
/// </summary>
internal sealed class AndroidStudyReloadPolicy
{
    /// <summary>The wait before the second reload, as iOS.</summary>
    public static readonly TimeSpan SecondReloadDelay = TimeSpan.FromSeconds(4);

    private bool _armed;
    private int _reloadsLeft;

    public bool IsArmed => _armed;

    /// <summary>The app came back to the foreground.</summary>
    /// <param name="couldHaveBroken">On Study, signed in, and a load was running or had failed.</param>
    public void Returned(bool couldHaveBroken)
    {
        _armed = couldHaveBroken;
        _reloadsLeft = 2;
    }

    public void Disarm() => _armed = false;

    /// <summary>
    /// Run on the return, each time an action ends and when the Study tab is chosen: the reload
    /// waits for the learner to look at Study, so it never holds up another screen.
    /// </summary>
    public AndroidStudyReload Next(bool foreground, bool onStudyPage, bool busy,
        NativePhase studyPhase, bool studyTabShown)
    {
        if (!_armed || !foreground)
            return AndroidStudyReload.None;
        if (!onStudyPage)
        {
            // The learner went on into an activity or the quiz: what Study does later is theirs.
            _armed = false;
            return AndroidStudyReload.None;
        }
        if (busy || studyPhase == NativePhase.Loading)
            return AndroidStudyReload.None;
        if (studyPhase != NativePhase.Error)
        {
            _armed = false;
            return AndroidStudyReload.None;
        }
        if (!studyTabShown)
            return AndroidStudyReload.None;
        if (_reloadsLeft == 2)
        {
            _reloadsLeft = 1;
            return AndroidStudyReload.Now;
        }
        // The first reload failed too. One more, a little later, and then it is the learner's.
        _armed = false;
        if (_reloadsLeft != 1)
            return AndroidStudyReload.None;
        _reloadsLeft = 0;
        return AndroidStudyReload.Later;
    }
}
