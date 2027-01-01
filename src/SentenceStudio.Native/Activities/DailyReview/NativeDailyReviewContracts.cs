using System.Collections.Immutable;
using SentenceStudio.Services.DailyReview;

namespace SentenceStudio.Native;

public static class NativeDailyReviewAccess
{
    public const string Screen = "native.daily-review.screen";
    public const string Loading = "native.daily-review.loading";
    public const string Error = "native.daily-review.error";
    public const string Empty = "native.daily-review.empty";
    public const string Back = "native.daily-review.back";
    public const string Notice = "native.daily-review.notice";
    public const string Subject = "native.daily-review.subject";
    public const string Action = "native.daily-review.action";
    public const string Progress = "native.daily-review.progress";
    public const string Title = "native.daily-review.title";
    public const string Start = "native.daily-review.start";
    public const string Different = "native.daily-review.pick.different";
    /// <summary>Words that can be the pick or be added are "native.daily-review.word.{index}".</summary>
    public const string Word = "native.daily-review.word";
    public const string Instruction = "native.daily-review.instruction";
    public const string Prompt = "native.daily-review.prompt";
    public const string Hint = "native.daily-review.hint";
    public const string Hear = "native.daily-review.hear";
    /// <summary>Options and form tiles are "native.daily-review.option.{index}".</summary>
    public const string Option = "native.daily-review.option";
    /// <summary>The rows of "why it looks different" are "native.daily-review.row.{index}".</summary>
    public const string Row = "native.daily-review.row";
    public const string Input = "native.daily-review.input";
    public const string Check = "native.daily-review.check";
    public const string DontKnow = "native.daily-review.dont-know";
    public const string Override = "native.daily-review.override";
    public const string Next = "native.daily-review.next";
    public const string Feedback = "native.daily-review.feedback";
    public const string Record = "native.daily-review.record";
    public const string Finish = "native.daily-review.finish";
    /// <summary>The finish screen's words are "native.daily-review.finish.word.{index}".</summary>
    public const string FinishWord = "native.daily-review.finish.word";
    public const string Done = "native.daily-review.done";
    /// <summary>The next step of today's plan, from the finish screen.</summary>
    public const string NextStep = "native.daily-review.next-step";
    public const string Note = "native.daily-review.note";
    public const string NoteNext = "native.daily-review.note.next";
    public const string SameChange = "native.daily-review.same-change";
    public const string After = "native.daily-review.after";
    public const string KeepWord = "native.daily-review.pick.keep";
    public const string PlayBoth = "native.daily-review.play-both";
    public const string More = "native.daily-review.more";
    public const string Again = "native.daily-review.again";
    /// <summary>The places of "You again" are "native.daily-review.again.place.{index}".</summary>
    public const string Place = "native.daily-review.again.place";
    public const string Later = "native.daily-review.again.later";
    public const string UseIt = "native.daily-review.again.use";
    public const string QuickCard = "native.study.quick-pass";
    public const string QuickStart = "native.study.quick-pass.start";
    public const string QuickNotToday = "native.study.quick-pass.not-today";
}

public enum NativeDailyReviewSound { None, Loading, Example, Mine }

/// <summary>
/// What a head draws. <see cref="Review"/> is the session itself: before its start, on a step, or
/// finished. Everything that must live through a fold or a rotation is here, never in a view.
/// </summary>
public sealed record NativeDailyReviewState(
    NativePhase Phase,
    NativeDestination Destination = NativeDestination.Activity,
    DailyReviewMode Mode = DailyReviewMode.Session,
    DailyReviewState? Review = null,
    DailyReviewStep? Step = null,
    DailyReviewProgress? Progress = null,
    string Language = "",
    int Minutes = 0,
    int PickMisses = 0,
    ImmutableArray<DailyReviewCandidate> CanAdd = default,
    bool CanGoOn = false,
    bool CanOverride = false,
    bool IsGrading = false,
    bool NotInThere = false,
    bool PhraseLoading = false,
    string? Audible = null,
    NativeDailyReviewSound Sound = NativeDailyReviewSound.None,
    bool IsRecording = false,
    bool HasRecording = false,
    bool SaveFailed = false,
    NativeMessage? Notice = null,
    string? ErrorKey = null,
    DailyReviewStart? Start = null,
    bool IsResuming = false,
    bool CanSwap = false,
    DailyReviewFinish? Finish = null,
    string? Note = null,
    bool ShowsPlaces = false,
    int? TranslatingPlace = null)
{
    /// <summary>The finish screen's lines about today are still being written; empty once there are none.</summary>
    public bool IsWritingNote => Finish is not null && Note is null;

    /// <summary>The start screen is up: before the session begins, and when one begun before is opened again.</summary>
    public bool IsStarting => Start is not null;

    public DailyReviewAnswerState Answer => Review?.Answer ?? new();
    public bool IsAnswered => Answer.Verdict != DailyReviewVerdict.None;

    /// <summary>A field is on screen and takes text: the first answer, or the right one typed once.</summary>
    public bool Types => Step?.Kind is DailyReviewStepKind.Recall or DailyReviewStepKind.TypeForm or DailyReviewStepKind.Sentence
        && !ShowsPlaces && (!IsAnswered || Answer.MustRetype);
}
