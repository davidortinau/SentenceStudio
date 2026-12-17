using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Api.Coach.Tools;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Coach.Operations.Handlers;

/// <summary>Arguments for changing one of the learner's own settings.</summary>
/// <remarks>
/// One setting per call, named from a closed list. A general "apply this object to my profile"
/// shape would let the model reach any column on <see cref="UserProfile"/>, including the email
/// address and the stored API key, and no amount of downstream filtering would make that shape
/// safe to expose.
/// </remarks>
public sealed record CoachPreferenceChangeArgs(
    [property: Description(
        "Which setting to change, for the language the learner is studying. session_minutes: the "
        + "length Today's Plan is made for, from now on; it also resizes today's plan to match, "
        + "keeping its words and resource. cefr_level: the level the learner says they are at now. "
        + "Any other setting is declined: tell the learner to change it in the app's own settings "
        + "screen.")]
    string Setting,
    [property: Description(
        "The new value, as text. For session_minutes one of 5, 10, 15, 20, 30 or 45. For cefr_level "
        + "one of A1, A2, B1, B2, C1 or C2; when the learner studies Korean, also a TOPIK level, "
        + "TOPIK 1 to TOPIK 6.")]
    string Value,
    [property: Description("Leave empty. The application fills in the study language the change is for.")]
    string? Language = null,
    [property: Description("Leave empty. The application fills in whether the change is for that language alone.")]
    string? Scope = null);

/// <summary>The single setting an update replaced, and today's plan as it was before it.</summary>
/// <param name="Value">What the store that was written held before; null when it held nothing.</param>
/// <param name="PlanBefore">Today's plan before the session length resized it; null when it was not resized.</param>
/// <param name="PlanAfterVersion">The plan version the resize produced, so undo can tell whether the plan changed since.</param>
/// <param name="Language">
/// The study language whose own value was written (docs/settings-by-language.md); null when the
/// profile's value, the one for all languages, was.
/// </param>
/// <param name="Written">The stored text the change wrote, so undo can tell whether it was changed again since.</param>
public sealed record CoachPreferencePriorState(
    string Setting, string? Value, PlanSnapshot? PlanBefore = null, string? PlanAfterVersion = null,
    string? Language = null, string? Written = null);

/// <summary>
/// Changes one learner-owned setting.
/// </summary>
/// <remarks>
/// <para>
/// The settable list is closed, and everything not on it is unreachable rather than merely
/// discouraged: email, the OpenAI key, the identifier, and the creation timestamp are absent from
/// the switch, so there is no argument that reaches them.
/// </para>
/// <para>
/// RFC §6.5: no setting is changeable by the coach until that specific setting is approved. A
/// setting that is not approved is refused with a stable, typed "not available", and its
/// normalizer, applier and label stay reviewed and tested against the day it is approved.
/// </para>
/// <para>
/// Session length and level are study settings a language can hold for itself
/// (docs/settings-by-language.md). Both are read and written for the language the learner is
/// studying, in the store a change made in Settings would go to; the card names the language
/// when the change is that language's alone.
/// </para>
/// <para>
/// Two of the candidate settings would be protected rather than soft if approved. Changing the
/// target or native language re-points generation, planning, and every future review at a
/// different language, which is a consequence broad enough that a one-tap accept would
/// understate it.
/// </para>
/// </remarks>
public sealed class CoachPreferenceChangeHandler : CoachWriteHandlerBase<CoachPreferenceChangeArgs>
{
    private const string TargetLanguage = "target_language";
    private const string NativeLanguage = "native_language";
    private const string DisplayLanguage = "display_language";
    private const string SessionMinutes = "session_minutes";
    private const string CefrLevel = "cefr_level";
    private const string QuizShowTextWithPhoto = "quiz_show_text_with_photo";

    private const int ValueMaxLength = 60;

    /// <summary>The change is the studied language's own value.</summary>
    private const string ScopeLanguage = "language";

    /// <summary>The change is the profile's value, the one for all languages.</summary>
    private const string ScopeAll = "all";

    /// <summary>
    /// The settings the coach may change: the session length and the learner's current level.
    /// </summary>
    /// <remarks>
    /// <para>
    /// RFC §6.5: "V1 allowed fields: empty set until Captain approves specific fields. Unknown
    /// field → validation error, no mutation." A name that is not listed here reaches no write.
    /// </para>
    /// <para>
    /// That keeps <see cref="QuizShowTextWithPhoto"/> unreachable. That setting decides whether
    /// a quiz can hide the target-language term next to a photo, which is a product-pedagogy
    /// question the Learning Value Gate has to answer before anything — least of all a model — can
    /// flip it on a learner's behalf.
    /// </para>
    /// <para>
    /// Adding a name here is the whole of approving a setting: the normalizer, the applier, and
    /// the label already exist for each candidate below and are covered by tests, so an approval
    /// is a one-line change that a reviewer can read in full.
    /// </para>
    /// </remarks>
    private static readonly string[] SettableNames = [SessionMinutes, CefrLevel];

    /// <summary>
    /// The candidate settings, in the order RFC §6.5 lists them. Not settable — see
    /// <see cref="SettableNames"/>.
    /// </summary>
    /// <remarks>
    /// Kept as a named set so the refusal tests can prove every candidate is refused, rather than
    /// proving it for whichever names somebody remembered to type into a test.
    /// </remarks>
    public static readonly string[] CandidateNames =
    [
        TargetLanguage, NativeLanguage, DisplayLanguage, SessionMinutes, CefrLevel, QuizShowTextWithPhoto
    ];

    /// <summary>True when no setting is approved for change, so every request is refused.</summary>
    public static bool IsClosed => SettableNames.Length == 0;

    /// <summary>
    /// The settings whose consequences reach past the setting itself.
    /// </summary>
    /// <remarks>
    /// Consulted by the registry to decide this tool's risk class, and by the ledger to decide
    /// which approval channel a given proposal needs.
    /// </remarks>
    private static readonly string[] ProtectedNames = [TargetLanguage, NativeLanguage];

    // A level as the learner or the model writes it, or as it is stored: "B1", "cefr:B1",
    // "TOPIK 3", "topik:3", "3급". "TOPIK I" and "TOPIK II" are the exam's papers, not levels.
    private static readonly Regex LevelPattern = new(
        @"^(?:(?<scale>cefr|topik|토픽)\s*:?\s*)?(?:level\s*)?(?<level>[A-C][12]|[1-6])\s*급?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private readonly UserProfileRepository _profiles;
    private readonly CoachWriteOwnership _ownership;
    private readonly IPlanService? _plans;
    private readonly ILogger<CoachPreferenceChangeHandler> _logger;

    /// <param name="plans">Resizes today's plan with a new session length; absent, only the setting changes.</param>
    public CoachPreferenceChangeHandler(UserProfileRepository profiles, CoachWriteOwnership ownership,
        IPlanService? plans = null, ILogger<CoachPreferenceChangeHandler>? logger = null)
    {
        _profiles = profiles;
        _ownership = ownership;
        _plans = plans;
        _logger = logger ?? NullLogger<CoachPreferenceChangeHandler>.Instance;
    }

    public override string ToolName => CoachToolNames.ProposePreferenceChange;

    /// <summary>
    /// Classified by the most consequential setting the tool can reach.
    /// </summary>
    /// <remarks>
    /// The risk class is per tool, not per call. Session length and level are the reachable
    /// settings, and each is a one-tap change in Settings that one undo reverses, so the tool is
    /// soft (one approval). Approving the target or native language would reach a
    /// broad-consequence setting and makes the tool protected again; the guard test pins that.
    /// </remarks>
    public override CoachToolRiskClass RiskClass =>
        SettableNames.Any(name => ProtectedNames.Contains(name, StringComparer.Ordinal))
            ? CoachToolRiskClass.WriteHard
            : CoachToolRiskClass.WriteSoft;

    /// <inheritdoc />
    /// <remarks>
    /// Reversible because the previous value is a single field captured before the change, and the
    /// plan it resized is captured with it. A learner who regrets a change should not have to go and
    /// find the setting.
    /// </remarks>
    public override CoachWriteUndoKind UndoKind => CoachWriteUndoKind.RestoreFields;

    public override CoachWriteEntityKind EntityKind => CoachWriteEntityKind.UserProfile;

    protected override async Task<CoachWritePreview> PrepareAsync(
        string userProfileId, CoachPreferenceChangeArgs args, CancellationToken cancellationToken)
    {
        var change = await ValidateAsync(userProfileId, args, cancellationToken).ConfigureAwait(false);

        var lines = ChangeLines(change);
        if (ProtectedNames.Contains(change.Setting, StringComparer.Ordinal))
        {
            lines.Add("This changes what future practice and plans are generated in.");
        }
        if (change.Setting == SessionMinutes)
        {
            lines.Add($"Today\u2019s Plan is resized to {change.Value} minutes too, keeping its words and resource.");
        }

        // The language and the store are the application's, whatever the model sent: the learner
        // approves this language and this store, and the approval is checked against them.
        return new CoachWritePreview(
            $"Change {Subject(change.Setting, change.OwnLanguage)} to {change.After}",
            lines,
            change.Profile.Id,
            Canonical(new CoachPreferenceChangeArgs(
                change.Setting, change.Value, change.OwnLanguage,
                change.OwnLanguage is null ? ScopeAll : ScopeLanguage)));
    }

    protected override async Task<CoachWriteExecution> ExecuteAsync(
        string userProfileId, CoachPreferenceChangeArgs args, CancellationToken cancellationToken)
    {
        var change = await ValidateAsync(userProfileId, args, cancellationToken).ConfigureAwait(false);

        // An approval is for the language and the store its card named. A learner who has since
        // switched language, or given the language its own value in Settings, approved something
        // this would no longer do; nothing is written and they can ask again. A card that named
        // no store was made when the profile's value was the only one, and named that.
        if ((args.Scope ?? ScopeAll) != (change.OwnLanguage is null ? ScopeAll : ScopeLanguage)
            || !string.Equals(args.Language, change.OwnLanguage, StringComparison.Ordinal))
        {
            throw InvalidArgument(
                "The language being studied, or where this setting is kept, changed since this was offered. Ask again.");
        }

        await ApplyAsync(change, cancellationToken).ConfigureAwait(false);

        var lines = ChangeLines(change);
        PlanSnapshot? planBefore = null;
        string? planAfter = null;
        if (change.Setting == SessionMinutes)
            (planBefore, planAfter) = await ResizeTodaysPlanAsync(int.Parse(change.Value), lines, cancellationToken)
                .ConfigureAwait(false);

        return new CoachWriteExecution(
            $"Changed {Subject(change.Setting, change.OwnLanguage)} to {change.After}",
            lines,
            change.Profile.Id,
            Canonical(new CoachPreferencePriorState(
                change.Setting, change.StoreBefore, planBefore, planAfter, change.OwnLanguage, change.Stored)));
    }

    /// <summary>One validated change: what is written, where, and how the card words it.</summary>
    /// <param name="Value">The normalized value, as the arguments carry it.</param>
    /// <param name="Stored">The text the store receives.</param>
    /// <param name="OwnLanguage">
    /// The study language whose own value is written; null when the profile's value, the one for
    /// all languages, is.
    /// </param>
    /// <param name="StoreBefore">What that store holds now; null when it holds nothing.</param>
    /// <param name="Before">The value in effect now, as shown.</param>
    /// <param name="After">The value in effect after the change, as shown.</param>
    /// <param name="ScopeLine">What the change leaves alone, when it is one language's own.</param>
    private sealed record Change(
        UserProfile Profile, string Setting, string Value, string Stored, string? OwnLanguage,
        string? StoreBefore, string Before, string After, string? ScopeLine);

    private static List<string> ChangeLines(Change change)
    {
        var lines = new List<string> { $"{Heading(change.Setting, change.OwnLanguage)}: {change.Before} \u2192 {change.After}" };
        if (change.ScopeLine is not null)
            lines.Add(change.ScopeLine);
        return lines;
    }

    private async Task<Change> ValidateAsync(
        string userProfileId, CoachPreferenceChangeArgs args, CancellationToken cancellationToken)
    {
        var setting = Clean(args.Setting, 40).ToLowerInvariant();

        // Refused before the profile is loaded, so a closed tool issues no query about the learner
        // at all. The message names no candidate settings: listing what is not settable would read
        // as a menu, and the model would work through it.
        if (IsClosed)
        {
            throw InvalidArgument(
                "Changing settings from here is not available. Ask the learner to change it in the app's settings.");
        }

        if (!SettableNames.Contains(setting, StringComparer.Ordinal))
        {
            throw InvalidArgument($"A setting must be one of: {string.Join(", ", SettableNames)}.");
        }

        // Loaded through the ownership helper, which filters on the authenticated identity. The
        // repository's own SaveAsync takes no user id and would happily update any row it is
        // handed, so this load is the ownership check.
        var profile = await _ownership.FindProfileAsync(userProfileId, cancellationToken)
            .ConfigureAwait(false) ?? throw NotFoundOrNotOwned();

        var value = Clean(args.Value, ValueMaxLength);
        if (value.Length == 0)
        {
            throw InvalidArgument("A setting needs a value.");
        }

        return setting switch
        {
            SessionMinutes => SessionLength(
                profile, await StudySettingsAsync(profile.Id, cancellationToken).ConfigureAwait(false), value),
            CefrLevel => CurrentLevel(
                profile, await StudySettingsAsync(profile.Id, cancellationToken).ConfigureAwait(false), value),
            _ => ProfileColumn(profile, setting, value)
        };
    }

    // The one read of the learner's per-language settings, by the owner the ledger resolved.
    private async Task<LearnerSettingsOverview> StudySettingsAsync(string owner, CancellationToken cancellationToken) =>
        await _profiles.GetLanguageSettingsAsync(owner, cancellationToken).ConfigureAwait(false)
        ?? throw NotFoundOrNotOwned();

    /// <summary>
    /// The session length Today's Plan is made for: the studied language's own value when that
    /// is where a change made in Settings would go, otherwise the profile's value for all
    /// languages (<see cref="LearnerSettingsOverview.WritesOwn"/>).
    /// </summary>
    private Change SessionLength(UserProfile profile, LearnerSettingsOverview overview, string value)
    {
        var minutes = Minutes(value);
        var inEffect = Text(overview.Studied?.SessionMinutes ?? overview.ProfileSessionMinutes);
        if (inEffect == minutes)
        {
            throw InvalidArgument("That setting is already set to that value.");
        }

        var language = overview.WritesOwn(overview.StudiedLanguage, LearnerSettings.SessionMinutes)
            ? overview.StudiedLanguage
            : null;
        return new Change(
            profile, SessionMinutes, minutes, minutes, language,
            StoredNow(overview, SessionMinutes, language), inEffect, minutes,
            language is null
                ? null
                : $"Only for {Shown(language)}. All languages stays at {overview.ProfileSessionMinutes} minutes.");
    }

    /// <summary>
    /// The level the learner says they are at in the language being studied. A level belongs to
    /// one language and has no value for all languages.
    /// </summary>
    private Change CurrentLevel(UserProfile profile, LearnerSettingsOverview overview, string value)
    {
        if (overview.StudiedLanguage is not { } language || overview.Studied is not { } studied)
        {
            throw InvalidArgument("A level belongs to a language, and the learner is studying none.");
        }

        var level = Level(value, language);
        // Settings shows a level on the language's own scale, so two levels it would show as the
        // same one are the same setting.
        var shown = LanguageLevelScales.ShownFor(level, language);
        if (LanguageLevelScales.ShownFor(studied.CurrentLevel, language) == shown)
        {
            throw InvalidArgument("That setting is already set to that value.");
        }

        var after = CoachStudySettings.LevelText(level);
        if (shown is { } onScale && onScale != level)
        {
            after = $"{after} (shown as {CoachStudySettings.LevelText(onScale)})";
        }

        return new Change(
            profile, CefrLevel, level.Stored, level.Stored, language,
            StoredNow(overview, CefrLevel, language),
            Display(CoachStudySettings.LevelText(studied.CurrentLevel, language)), after, ScopeLine: null);
    }

    /// <summary>A candidate setting kept in a profile column. None is approved for change.</summary>
    private Change ProfileColumn(UserProfile profile, string setting, string value)
    {
        var (normalized, current) = setting switch
        {
            TargetLanguage => (Language(value), profile.TargetLanguage),
            NativeLanguage => (Language(value), profile.NativeLanguage),
            DisplayLanguage => (Language(value), profile.DisplayLanguage),
            QuizShowTextWithPhoto => (Boolean(value),
                profile.VocabQuizShowTextWithPhoto ? "true" : "false"),
            _ => throw InvalidArgument("That setting cannot be changed here.")
        };
        if (string.Equals(current ?? string.Empty, normalized, StringComparison.Ordinal))
        {
            throw InvalidArgument("That setting is already set to that value.");
        }

        return new Change(
            profile, setting, normalized, normalized, OwnLanguage: null, current, Display(current), normalized,
            ScopeLine: null);
    }

    /// <summary>
    /// What the store a change writes holds now: a language's own value, or the profile's value
    /// for all languages. Null when it holds nothing, or the setting has no such store.
    /// </summary>
    private static string? StoredNow(LearnerSettingsOverview overview, string setting, string? ownLanguage) =>
        (setting, ownLanguage) switch
        {
            (SessionMinutes, null) => Text(overview.ProfileSessionMinutes),
            (SessionMinutes, { } language) => overview.Own.Own(language, LearnerSettings.SessionMinutes),
            (CefrLevel, { } language) => overview.Own.Own(language, LearnerSettings.CurrentLevel),
            _ => null
        };

    /// <summary>The name a language's own value is stored under; null for a setting with no such store.</summary>
    private static string? OwnValueName(string setting) => setting switch
    {
        SessionMinutes => LearnerSettings.SessionMinutes,
        CefrLevel => LearnerSettings.CurrentLevel,
        _ => null
    };

    private static string Text(int minutes) => minutes.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// "From now on" includes today: today's plan is resized to the new length the way "I have 45
    /// minutes today" resizes it, keeping its words and resource. A day with no plan, or a plan that
    /// cannot be resized, keeps the setting change and says the plan is unchanged.
    /// </summary>
    private async Task<(PlanSnapshot? Before, string? AfterVersion)> ResizeTodaysPlanAsync(
        int minutes, List<string> lines, CancellationToken cancellationToken)
    {
        if (_plans is null)
            return (null, null);

        // The setting is already saved, so a plan that cannot be resized must not turn the whole
        // change into a failure: the receipt says the plan is unchanged and undo stays offered.
        PlanRevisionResult result;
        try
        {
            var snapshot = await _plans.GetTodaySnapshotAsync(cancellationToken).ConfigureAwait(false);
            if (snapshot.Items.Count == 0)
                return (null, null);

            result = await _plans.ApplyCoachConstraintsAsync(new CoachPlanRevisionRequest
            {
                Constraints = new PlanConstraints { AvailableMinutes = minutes },
                ExpectedPlanVersion = snapshot.Version,
                OperationKey = "session-minutes:" + Guid.NewGuid().ToString("N")
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Coach] The session length was saved, but today's plan could not be resized.");
            lines.Add("Today\u2019s Plan is unchanged.");
            return (null, null);
        }

        if (result.Outcome != PlanRevisionOutcome.Applied)
        {
            lines.Add("Today\u2019s Plan is unchanged.");
            return (null, null);
        }

        lines.Add($"Today\u2019s Plan: {result.After?.TotalEstimatedMinutes ?? minutes} minutes");
        return (result.Before, result.AfterPlanVersion);
    }

    private async Task ApplyAsync(Change change, CancellationToken cancellationToken)
    {
        if (change.OwnLanguage is null)
        {
            await ApplyToProfileAsync(change.Profile, change.Setting, change.Stored).ConfigureAwait(false);
            return;
        }

        await SetOwnValueAsync(change.Profile.Id, change.OwnLanguage, change.Setting, change.Stored, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Gives a study language its own value, or with a null value takes it away.</summary>
    private async Task SetOwnValueAsync(
        string owner, string language, string setting, string? value, CancellationToken cancellationToken)
    {
        if (OwnValueName(setting) is not { } name
            || !await _profiles.SetLanguageSettingAsync(owner, language, name, value, cancellationToken)
                .ConfigureAwait(false))
        {
            throw DataAccessFailure(new InvalidOperationException("The setting was not saved."));
        }
    }

    private async Task ApplyToProfileAsync(UserProfile profile, string setting, string value)
    {
        // The narrow setters are preferred where they exist: they issue a single-property update
        // and cannot clobber a concurrent change to an unrelated column, which the whole-entity
        // save can.
        if (setting == QuizShowTextWithPhoto)
        {
            if (!await _profiles
                    .SaveVocabQuizShowTextWithPhotoAsync(profile.Id, value == "true")
                    .ConfigureAwait(false))
            {
                throw DataAccessFailure(new InvalidOperationException("The setting was not saved."));
            }

            return;
        }

        if (setting == SessionMinutes)
        {
            if (!await _profiles.SavePreferredSessionMinutesAsync(profile.Id, int.Parse(value)).ConfigureAwait(false))
            {
                throw DataAccessFailure(new InvalidOperationException("The setting was not saved."));
            }

            return;
        }

        switch (setting)
        {
            case TargetLanguage:
                profile.TargetLanguage = value;
                break;
            case NativeLanguage:
                profile.NativeLanguage = value;
                break;
            case DisplayLanguage:
                profile.DisplayLanguage = value;
                break;
            default:
                throw InvalidArgument("That setting cannot be changed here.");
        }

        // The repository answers with the number of rows it wrote and -1 when it failed. Zero is
        // treated as a failure too: this path always issues an update for a detached profile, so
        // zero rows means the row was not there to write, and reporting that as a saved setting
        // would put a receipt in front of the learner for a change nothing kept.
        if (await _profiles.SaveAsync(profile).ConfigureAwait(false) <= 0)
        {
            throw DataAccessFailure(new InvalidOperationException("The setting was not saved."));
        }
    }

    protected override async Task<CoachWriteExecution> UndoAsync(
        string userProfileId,
        CoachPreferenceChangeArgs args,
        string priorStateJson,
        CancellationToken cancellationToken)
    {
        var prior = BindPriorState<CoachPreferencePriorState>(priorStateJson);

        // Reloaded through the ownership helper rather than trusting the stored identifier, so an
        // undo is scoped by the same check the original change was.
        var profile = await _ownership.FindProfileAsync(userProfileId, cancellationToken)
            .ConfigureAwait(false) ?? throw NotFoundOrNotOwned();

        var (restored, note) = prior.Language is { } language
            ? await RestoreOwnValueAsync(profile, prior, language, cancellationToken).ConfigureAwait(false)
            : await RestoreProfileValueAsync(profile, prior, args, cancellationToken).ConfigureAwait(false);

        var lines = new List<string> { $"{Heading(prior.Setting, prior.Language)}: {restored}" };
        if (note is not null)
        {
            lines.Add(note);
        }

        // Today's plan goes back as well, unless the learner changed it again since; then their
        // later change stands and the receipt says so. The setting is already restored, so a plan
        // that cannot be put back is reported, not turned into a failed undo.
        if (prior.PlanBefore is { } planBefore && _plans is not null)
        {
            string line;
            try
            {
                var undo = await _plans.UndoCoachRevisionAsync(new CoachPlanUndoRequest
                {
                    TargetSnapshot = planBefore,
                    ExpectedPlanVersion = prior.PlanAfterVersion,
                    OperationKey = "session-minutes-undo:" + Guid.NewGuid().ToString("N")
                }, cancellationToken).ConfigureAwait(false);
                line = undo.Outcome == PlanRevisionOutcome.Applied
                    ? "Today\u2019s Plan is back as it was."
                    : "Today\u2019s Plan changed since, so it was left as it is.";
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[Coach] The session length was restored, but today's plan could not be put back.");
                line = "Today\u2019s Plan could not be put back; it keeps the new length.";
            }
            lines.Add(line);
        }

        return new CoachWriteExecution(
            $"Put {Subject(prior.Setting, prior.Language)} back to {restored}",
            lines,
            profile.Id,
            PriorStateJson: null);
    }

    /// <summary>
    /// Puts a study language's own value back as it was, which for a language that had none takes
    /// the value away again. Returns the value then in effect, as shown, and what else the
    /// learner should know.
    /// </summary>
    private async Task<(string Restored, string? Note)> RestoreOwnValueAsync(
        UserProfile profile, CoachPreferencePriorState prior, string language, CancellationToken cancellationToken)
    {
        // The learner's own later change wins: undo restores the old value only while the
        // language still holds the value this change gave it.
        var now = await StudySettingsAsync(profile.Id, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(StoredNow(now, prior.Setting, language), prior.Written, StringComparison.Ordinal))
        {
            throw InvalidArgument(
                $"The {Label(prior.Setting).ToLowerInvariant()} was changed again since, so it was left as it is.");
        }

        await SetOwnValueAsync(profile.Id, language, prior.Setting, prior.Value, cancellationToken)
            .ConfigureAwait(false);

        // A language with no value of its own uses the one for all languages, as it is now.
        if (prior.Setting == SessionMinutes)
        {
            return prior.Value is null
                ? (Text(now.ProfileSessionMinutes), $"{Shown(language)} uses the length for all languages again.")
                : (prior.Value, null);
        }

        var level = LanguageLevel.TryParse(prior.Value, out var parsed) ? parsed : (LanguageLevel?)null;
        return (Display(CoachStudySettings.LevelText(level, language)), null);
    }

    /// <summary>
    /// Puts the profile's value, the one for all languages, back as it was. Returns it, as shown,
    /// and what else the learner should know.
    /// </summary>
    private async Task<(string Restored, string? Note)> RestoreProfileValueAsync(
        UserProfile profile, CoachPreferencePriorState prior, CoachPreferenceChangeArgs args,
        CancellationToken cancellationToken)
    {
        var restored = prior.Value ?? string.Empty;
        if (restored.Length == 0)
        {
            throw InvalidArgument("The previous setting was empty and cannot be restored.");
        }

        if (prior.Setting != SessionMinutes)
        {
            await ApplyToProfileAsync(profile, prior.Setting, restored).ConfigureAwait(false);
            return (Display(restored), null);
        }

        // The learner's own later change wins, for the setting as for the plan: undo restores the
        // old length only while the setting still holds the value this change set.
        // The stored value is read, not normalized: the old value may be a length the options
        // list no longer offers, and it must still be restorable.
        var now = await StudySettingsAsync(profile.Id, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(
                StoredNow(now, SessionMinutes, ownLanguage: null),
                prior.Written ?? Clean(args.Value, ValueMaxLength), StringComparison.Ordinal))
        {
            throw InvalidArgument("The session length was changed again since, so it was left as it is.");
        }

        await ApplyToProfileAsync(profile, SessionMinutes, restored).ConfigureAwait(false);

        // The length for all languages is not the plan's when the language studied has since
        // been given its own.
        return (Display(restored), now.Studied is { SessionMinutesIsOwn: true } studied
            ? $"{Shown(studied.Language)} keeps its own length of {studied.SessionMinutes} minutes."
            : null);
    }

    private string Language(string value)
    {
        // Rejects anything that is not a plain language name. The value is stored and later fed
        // to generation prompts, so free text here would be a way to put attacker-chosen content
        // into a prompt through a settings write.
        foreach (var c in value)
        {
            if (!char.IsLetter(c) && c != ' ' && c != '-' && c != '\'')
            {
                throw InvalidArgument("A language is a plain name, such as Korean or Spanish.");
            }
        }

        return value;
    }

    private string Minutes(string value)
    {
        // The lengths the profile screen offers, so Sam never sets one the app cannot show.
        if (!int.TryParse(value, out var minutes)
            || !LearnerProfileOptions.SessionMinutes.Contains(minutes))
        {
            throw InvalidArgument(
                $"A session length is one of: {string.Join(", ", LearnerProfileOptions.SessionMinutes)} minutes.");
        }

        return minutes.ToString();
    }

    /// <summary>
    /// Reads a level for <paramref name="language"/>. A CEFR level is a level in any language; a
    /// TOPIK level is a level in Korean only, and a bare number is one only there.
    /// </summary>
    private LanguageLevel Level(string value, string language)
    {
        var korean = LanguageLevelScales.ScaleFor(language) == LanguageLevelScales.Topik;
        var match = LevelPattern.Match(value);
        var text = match.Groups["level"].Value.ToUpperInvariant();
        var named = match.Groups["scale"].Value.ToLowerInvariant();
        // A number is a TOPIK level and a letter with a number a CEFR level; a scale that was
        // named must be that one.
        var scale = match.Success && char.IsDigit(text[0]) ? LanguageLevelScales.Topik : LanguageLevelScales.Cefr;
        var scaleFits = named.Length == 0 || (named == LanguageLevelScales.Cefr) == (scale == LanguageLevelScales.Cefr);
        if (!match.Success || !scaleFits || (scale == LanguageLevelScales.Topik && !korean))
        {
            var cefr = string.Join(", ", LearnerProfileOptions.CefrLevels);
            throw InvalidArgument(korean
                ? $"A level for Korean is TOPIK 1 to TOPIK 6, or one of: {cefr}."
                : $"A level must be one of: {cefr}. TOPIK levels are for Korean.");
        }

        return new LanguageLevel(scale, text);
    }

    private string Boolean(string value) => value.ToLowerInvariant() switch
    {
        "true" or "yes" or "on" => "true",
        "false" or "no" or "off" => "false",
        _ => throw InvalidArgument("That setting is either true or false.")
    };

    private static string Label(string setting) => setting switch
    {
        TargetLanguage => "Language being learned",
        NativeLanguage => "Own language",
        DisplayLanguage => "App language",
        SessionMinutes => "Session length",
        CefrLevel => "Current level",
        QuizShowTextWithPhoto => "Show text with photos",
        _ => setting
    };

    /// <summary>"Session length", or "Session length (Korean)" for a language's own value.</summary>
    private static string Heading(string setting, string? ownLanguage) =>
        ownLanguage is null ? Label(setting) : $"{Label(setting)} ({Shown(ownLanguage)})";

    /// <summary>"session length", or "session length for Korean" for a language's own value.</summary>
    private static string Subject(string setting, string? ownLanguage) =>
        ownLanguage is null
            ? Label(setting).ToLowerInvariant()
            : $"{Label(setting).ToLowerInvariant()} for {Shown(ownLanguage)}";

    // A study language is the learner's own profile text; a card shows it cleaned like any other.
    private static string Shown(string language) => Clean(language, 40);

    private static string Display(string? value) => string.IsNullOrWhiteSpace(value) ? "(not set)" : value;
}
