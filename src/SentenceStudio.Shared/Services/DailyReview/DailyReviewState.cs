using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services.DailyReview;

/// <summary>What a step asks. The names are stored (saved sessions, answers, missed steps).</summary>
public enum DailyReviewStepKind
{
    /// <summary>The word as the learner saved it; choose what it means.</summary>
    Meaning,
    /// <summary>A conjugated form; choose the word it is a form of, by its dictionary meaning.</summary>
    MeaningForm,
    /// <summary>The meaning; type the word.</summary>
    Recall,
    /// <summary>How the stem changes. Nothing to answer.</summary>
    WhatChanged,
    SpotForms,
    TypeForm,
    /// <summary>Listen, record, listen back. Never judged.</summary>
    Say,
    Sentence,
    /// <summary>Add a word or go on to the mix. Not a question.</summary>
    Offer,
    MixMeaning,
    MixWord,
}

public enum DailyReviewStage { Returning, New, Mix, QuickPass, Forms }

/// <summary>What is run: the day's session, a pass over today's misses, or a Conjugation round.</summary>
public enum DailyReviewMode { Session, QuickPass, Conjugation }

/// <summary>An option or a form tile; <see cref="Note"/> is shown once it is answered.</summary>
public sealed record DailyReviewOption(string Text, bool IsRight, string? Note = null);

/// <summary>A form, whether the stem changed in it, and the part of it that is the word (the rest is the ending).</summary>
public sealed record DailyReviewFormRow(string Text, bool Changes, string Word = "");

/// <summary>
/// An answer as it was first given, kept in the session for the mix and the finish screen.
/// <see cref="Answer"/> is the right one to show for it.
/// </summary>
public sealed record DailyReviewGiven(string StepId, string WordId, DailyReviewStepKind Kind, DailyReviewStage Stage,
    DailyReviewVerdict Verdict, string Input, string Answer, int ResponseTimeMs = 0, bool Overridden = false);

/// <summary>
/// One step, complete: it can be shown and answered from the saved session alone.
/// </summary>
public sealed record DailyReviewStep
{
    public string Id { get; init; } = string.Empty;
    public DailyReviewStepKind Kind { get; init; }
    public DailyReviewStage Stage { get; init; }
    public string WordId { get; init; } = string.Empty;

    /// <summary>What is asked about; empty for <see cref="DailyReviewStepKind.Offer"/>.</summary>
    public string Prompt { get; init; } = string.Empty;

    /// <summary>True when <see cref="Prompt"/> is in the language being learned (it can be heard).</summary>
    public bool PromptIsTarget { get; init; }

    /// <summary>The word (dictionary form for form steps) and its meaning, for instructions and feedback.</summary>
    public string Word { get; init; } = string.Empty;
    public string Meaning { get; init; } = string.Empty;

    /// <summary>Accepted typed answers, the shown one first.</summary>
    public ImmutableArray<string> Answers { get; init; } = [];
    public ImmutableArray<DailyReviewOption> Options { get; init; } = [];

    public KoreanForm? Form { get; init; }
    public string? Ending { get; init; }
    public KoreanStemClass? StemClass { get; init; }
    public ImmutableArray<DailyReviewFormRow> Rows { get; init; } = [];
    public string? LookAlike { get; init; }
    public string? LookAlikeMeaning { get; init; }

    /// <summary>The meaning of a phrase to say, when there is one.</summary>
    public string? PromptMeaning { get; init; }

    /// <summary>For a word coming back: the day it was picked, so it does not seem to come from nowhere.</summary>
    public string? PickedOn { get; init; }

    /// <summary>A step added because an earlier one was missed.</summary>
    public bool IsRepair { get; init; }

    /// <summary>
    /// "You again": where the word was met, shown before its sentence is asked for. An app that does not
    /// know them reads a plain <see cref="DailyReviewStepKind.Sentence"/> step.
    /// </summary>
    public ImmutableArray<DailyReviewPlace> Places { get; init; } = [];
    public int PlaceCount { get; init; }

    /// <summary>Whether this is "You again". A session saved before there were places has none at all.</summary>
    [JsonIgnore]
    public bool IsAgain => !Places.IsDefaultOrEmpty;
}

public enum DailyReviewVerdict { None, Right, Wrong, NotJudged }

/// <summary>The current step's answer so far. Written to history only when the learner goes on.</summary>
public sealed record DailyReviewAnswerState
{
    public DailyReviewVerdict Verdict { get; init; }
    public string Input { get; init; } = string.Empty;

    /// <summary>What is in the field and not sent yet, so a pose change or a restart keeps it.</summary>
    public string Draft { get; init; } = string.Empty;
    public ImmutableArray<int> Chosen { get; init; } = [];

    /// <summary>A missed typed answer has to be typed once before going on.</summary>
    public bool MustRetype { get; init; }
    public bool Overridden { get; init; }

    /// <summary>What the sentence grader said, and a model sentence.</summary>
    public string? Feedback { get; init; }
    public string? Model { get; init; }

    /// <summary>Not judged because the grader did not find the word, rather than because it could not be asked.</summary>
    public bool Unrecognized { get; init; }
    public int ResponseTimeMs { get; init; }
    public DateTime? AnsweredAt { get; init; }

    /// <summary>"Use it in a sentence" was chosen, so the places give way to the field.</summary>
    public bool PlacesSeen { get; init; }
}

/// <summary>A word that can be the pick or be added, as the start and offer screens show it.</summary>
public sealed record DailyReviewCandidate(string WordId, string Target, string Meaning, int Misses);

public enum DailyReviewOutcomeKind { NewPick, ExtraVisit, NextVisit, LastVisit, Done }

/// <summary>What became of a word in this session, for the finish screen; <see cref="MissedBefore"/> when its last visit had a miss.</summary>
public sealed record DailyReviewOutcome(
    string WordId, string Target, string Meaning, DailyReviewOutcomeKind Kind, string? NextVisitOn, bool MissedBefore = false);

public sealed record DailyReviewMissed(string WordId, DailyReviewStepKind Step);

/// <summary>
/// A Daily Review session or quick pass in progress, saved in <c>ActivitySession.StateJson</c>
/// (docs/activity-session-format.md). A reader refuses a version it does not know.
/// </summary>
public sealed record DailyReviewState
{
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;
    public string UserId { get; init; } = string.Empty;
    public string Day { get; init; } = string.Empty;
    public string Language { get; init; } = string.Empty;
    public string? SourceDay { get; init; }
    public bool IsQuickPass { get; init; }

    /// <summary>A Conjugation round, which is never saved: it asks about forms only and settles no visit.</summary>
    public bool IsConjugation { get; init; }
    public bool Started { get; init; }
    public bool Finished { get; init; }
    public int ReturningCount { get; init; }
    public string? PickWordId { get; init; }
    public ImmutableArray<DailyReviewCandidate> Candidates { get; init; } = [];
    public ImmutableArray<string> AddedWordIds { get; init; } = [];
    public ImmutableArray<DailyReviewStep> Steps { get; init; } = [];
    public int Index { get; init; }
    public DailyReviewAnswerState Answer { get; init; } = new();
    public ImmutableArray<DailyReviewMissed> Missed { get; init; } = [];
    public ImmutableArray<DailyReviewOutcome> Outcomes { get; init; } = [];
    public ImmutableArray<DailyReviewGiven> Given { get; init; } = [];

    /// <summary>The finish screen's note, once one was written for this session.</summary>
    public string? Note { get; init; }

    public string ToJson() => JsonSerializer.Serialize(this, DailyReviewJsonContext.Default.DailyReviewState);

    /// <summary>The saved session, or null when it is not one this build can read for this learner and day.</summary>
    public static DailyReviewState? Read(string? json, string owner, string day)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            return JsonSerializer.Deserialize(json, DailyReviewJsonContext.Default.DailyReviewState) is { } state
                && state.Version == CurrentVersion && state.UserId == owner && state.Day == day
                && state.Index >= 0 && state.Index <= state.Steps.Length ? state : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>A word with what the session needs to ask about it.</summary>
public sealed record DailyReviewWordInfo(
    string WordId, string Target, string Meaning, string? PartOfSpeech = null, string? Lemma = null, int Misses = 0,
    string? Example = null, string? ExampleMeaning = null)
{
    /// <summary>The word's review row, for a word coming back.</summary>
    public DailyReviewWord? Row { get; init; }

    /// <summary>A form step was missed the last time the word was worked on.</summary>
    public bool MissedForm { get; init; }

    /// <summary>What earlier days hold about the word; null when it was never asked about.</summary>
    public DailyReviewEarlier? Earlier { get; init; }
}

/// <summary>The last day a word was worked on, and the last time it was recalled right: the day and how long it took.</summary>
public sealed record DailyReviewEarlier(DateOnly Day, DateOnly? RecalledOn = null, int RecallMs = 0);

/// <summary>What a day's session is built from, read by each client's store.</summary>
public sealed record DailyReviewMaterial(
    string UserId, string Language, string NativeLanguage, DateOnly Day, DateOnly? SourceDay,
    ImmutableArray<DailyReviewWordInfo> Returning, ImmutableArray<DailyReviewWordInfo> Candidates,
    ImmutableArray<DailyReviewWordInfo> Pool, ImmutableArray<DailyReviewWordInfo> TodaysMisses)
{
    public bool HasPlannedPick => DailyReviewRules.HasPlannedPick(Returning.Length, Candidates.Length);
    public bool HasWork => Returning.Length > 0 || Candidates.Length > 0;
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(DailyReviewState))]
internal sealed partial class DailyReviewJsonContext : JsonSerializerContext;
