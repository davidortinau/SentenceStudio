namespace SentenceStudio.Services;

/// <summary>
/// IDs for synced rows that must be one per real-world thing on every device and the web
/// (docs/sync-all-tables-plan.md). Built from the row's own columns so the
/// same text comes out everywhere, including in the SQL migration that converted existing
/// rows (keep the formats identical to that migration).
/// </summary>
public static class SyncIds
{
    /// <summary>One Minimal Pair per learner and (stored-order) word pair.</summary>
    public static string MinimalPair(string userId, string wordAId, string wordBId)
    {
        Require(userId, nameof(userId));
        Require(wordAId, nameof(wordAId));
        Require(wordBId, nameof(wordBId));
        return $"mp:{userId}:{wordAId}:{wordBId}";
    }

    /// <summary>One memory per conversation.</summary>
    public static string ConversationMemory(string conversationId)
    {
        Require(conversationId, nameof(conversationId));
        return $"cm:{conversationId}";
    }

    /// <summary>
    /// A built-in conversation scenario: the same fixed ID on every client, so built-ins never
    /// sync and a synced conversation's scenario reference means the same scenario everywhere
    /// (phase 3). The key is the scenario's English name in lower case with
    /// spaces as hyphens ("First Meeting" is "scn:first-meeting"); keep it identical to the
    /// migration that converted existing rows.
    /// </summary>
    public static string BuiltInScenario(string englishName)
    {
        Require(englishName, nameof(englishName));
        return "scn:" + englishName.Trim().ToLowerInvariant().Replace(' ', '-');
    }

    /// <summary>True for a built-in scenario's fixed ID.</summary>
    public static bool IsBuiltInScenario(string? id) =>
        id?.StartsWith("scn:", StringComparison.Ordinal) == true;

    /// <summary>
    /// One activity run per learner, activity and launch (plan card, focus words, resources,
    /// due-only and skill: <c>VocabQuizSessionSnapshot.BuildLaunchContextKey</c>). Later runs of
    /// the same launch reuse the row. Not for device-only receipts.
    /// </summary>
    public static string ActivitySession(string userId, string activityType, string launchContextKey)
    {
        Require(userId, nameof(userId));
        Require(activityType, nameof(activityType));
        ArgumentNullException.ThrowIfNull(launchContextKey);
        return $"as:{userId}:{activityType}:{launchContextKey}";
    }

    /// <summary>
    /// The row that keeps one run's record once its run row is reused or replaced: the run ID
    /// and the UTC second the run started. Every client derives the same ID for the same run, so
    /// clients that keep the same record make one row (docs/activity-session-format.md).
    /// </summary>
    public static string ActivitySessionRecord(string runId, DateTime startedAt)
    {
        Require(runId, nameof(runId));
        var utc = startedAt.Kind == DateTimeKind.Local
            ? startedAt.ToUniversalTime()
            : DateTime.SpecifyKind(startedAt, DateTimeKind.Utc);
        // Whole seconds: PostgreSQL keeps microseconds and SQLite text keeps ticks.
        return runId + "@" + utc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",
            System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// One plan per learner, day and language, made on a device (docs/sync-contract.md, "Rows
    /// that are one per day"). "dp:" and the first 16 bytes, as lower-case hex, of the SHA-256 of
    /// the UTF-8 text <c>owner U+001F day U+001F language</c>, where day is <c>yyyy-MM-dd</c> and
    /// language is trimmed and lower-cased (invariant), empty when the plan has none. Two devices
    /// that plan the same day offline make the same ID, so the server sees one row twice. Plans
    /// the server or the web make keep the GUID they were made with.
    /// </summary>
    public static string DailyPlan(string userId, DateTime day, string? language)
    {
        Require(userId, nameof(userId));
        return HashedId("dp:", userId, Day(day), (language ?? string.Empty).Trim().ToLowerInvariant());
    }

    /// <summary>
    /// One plan item's row per learner, day and plan item ("dc:", as <see cref="DailyPlan"/>, of
    /// <c>owner U+001F day U+001F planItemId</c>). The plan item ID is already stable
    /// (<c>PlanConverter.GeneratePlanItemId</c>).
    /// </summary>
    public static string DailyPlanCompletion(string userId, DateTime day, string planItemId)
    {
        Require(userId, nameof(userId));
        Require(planItemId, nameof(planItemId));
        return HashedId("dc:", userId, Day(day), planItemId);
    }

    /// <summary>
    /// One diary entry per learner, day and language ("de:", as <see cref="DailyPlan"/>, of
    /// <c>owner U+001F day U+001F language</c>). Entries made before this ID keep theirs.
    /// </summary>
    public static string DiaryEntry(string userId, DateTime day, string? language)
    {
        Require(userId, nameof(userId));
        return HashedId("de:", userId, Day(day), (language ?? string.Empty).Trim().ToLowerInvariant());
    }

    private static string Day(DateTime day) =>
        day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// One lookup per learner, language, direction and normalized text.
    /// "lk:" and the first 16 bytes, as lower-case hex, of the SHA-256 of the
    /// UTF-8 text <c>owner U+001F language U+001F direction U+001F text</c>, where language is
    /// trimmed and lower-cased (invariant), direction is "ToNative" or "ToTarget" and text is
    /// <see cref="NormalizeLookupText"/>. Every client (including the Flutter port) must build
    /// it the same way (docs/sync-all-tables-plan.md, "Lookup history").
    /// </summary>
    public static string VocabularyLookup(
        string userId, string? language,
        SentenceStudio.Shared.Models.VocabularyLookupDirection direction, string text)
    {
        Require(userId, nameof(userId));
        var normalized = NormalizeLookupText(text);
        Require(normalized, nameof(text));
        return HashedId("lk:", userId,
            (language ?? string.Empty).Trim().ToLowerInvariant(), direction.ToString(), normalized);
    }

    /// <summary>
    /// The text a lookup is keyed by: Unicode NFC, trimmed, every run of white space made one
    /// space, lower-cased (invariant), so "  Hello   World " and "hello world" are one lookup.
    /// </summary>
    public static string NormalizeLookupText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;
        var composed = text.Normalize(System.Text.NormalizationForm.FormC).Trim();
        var builder = new System.Text.StringBuilder(composed.Length);
        var inSpace = false;
        foreach (var character in composed)
        {
            if (char.IsWhiteSpace(character))
            {
                if (!inSpace)
                    builder.Append(' ');
                inSpace = true;
                continue;
            }
            builder.Append(character);
            inSpace = false;
        }
        return builder.ToString().ToLowerInvariant();
    }

    /// <summary>
    /// One decision per learner, kind, duplicate term and set of copies (docs/duplicate-merge-ai-plan.md).
    /// "dd:" and the first 16 bytes, as lower-case hex, of the SHA-256 of the UTF-8 text
    /// <c>owner U+001F kind U+001F term U+001F copies</c>, where kind is "Merged" or "KeptApart",
    /// term is the group's normalized target term (<see cref="VocabularyDuplicatePolicy.NormalizeTargetTerm"/>)
    /// and copies is <see cref="DuplicateDecisionCopies"/>. Every client (including the Flutter
    /// port) must build it the same way (docs/sync-all-tables-plan.md, "Duplicate decisions").
    /// </summary>
    public static string VocabularyDuplicateDecision(
        string userId, SentenceStudio.Shared.Models.VocabularyDuplicateDecisionKind kind,
        string termKey, IEnumerable<string> copyIds)
    {
        Require(userId, nameof(userId));
        Require(termKey, nameof(termKey));
        var copies = DuplicateDecisionCopies(copyIds);
        Require(copies, nameof(copyIds));
        return HashedId("dd:", userId, kind.ToString(), termKey, copies);
    }

    /// <summary>
    /// A copy an undone merge brings back (<c>vocabulary.undoDecision</c>): "rw:" and the first 16
    /// bytes, as lower-case hex, of the SHA-256 of the UTF-8 text <c>decision U+001F copy</c>, where
    /// decision is the merge's decision ID and copy is the ID the copy had before the merge. A new
    /// ID, so no device mistakes it for the removed row, and the same on every client, so a device
    /// that undoes the merge offline makes the server's row.
    /// </summary>
    public static string RestoredDuplicateCopy(string decisionId, string copyId)
    {
        Require(decisionId, nameof(decisionId));
        Require(copyId, nameof(copyId));
        return HashedId("rw:", decisionId, copyId);
    }

    /// <summary>
    /// A decision's copies as stored and hashed: the distinct, trimmed word IDs, ordinal-sorted,
    /// joined with ",".
    /// </summary>
    public static string DuplicateDecisionCopies(IEnumerable<string> copyIds) =>
        string.Join(',', copyIds.Select(id => id?.Trim() ?? string.Empty).Where(id => id.Length > 0)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));

    /// <summary>
    /// One smart resource (Daily Review, New Words and the rest) per learner and type.
    /// "sr:" and the first 16 bytes, as lower-case hex, of the SHA-256 of the UTF-8 text
    /// <c>owner U+001F type</c>, where type is the stored <c>SmartResourceType</c> ("DailyReview",
    /// "NewWords", "Struggling", "Phrases", "Sentences"). Every client that creates smart
    /// resources (including the Flutter port) must build it the same way
    /// (docs/sync-all-tables-plan.md, "Smart resources"). Lists made before this ID keep the
    /// GUID they were made with.
    /// </summary>
    public static string SmartResource(string userId, string smartResourceType)
    {
        Require(userId, nameof(userId));
        Require(smartResourceType, nameof(smartResourceType));
        return HashedId("sr:", userId, smartResourceType);
    }

    internal const string MyWordsPrefix = "mw:";

    /// <summary>
    /// One My Words list per learner and language (<see cref="SentenceStudio.Services.MyWords"/>). "mw:" and the first 16
    /// bytes, as lower-case hex, of the SHA-256 of the UTF-8 text <c>owner U+001F language</c>,
    /// where language is trimmed and lower-cased (invariant). Every client must build it the same way.
    /// </summary>
    public static string MyWords(string userId, string language)
    {
        Require(userId, nameof(userId));
        Require(language, nameof(language));
        return HashedId(MyWordsPrefix, userId, language.Trim().ToLowerInvariant());
    }

    /// <summary>
    /// One link per smart list and word. Every client refills the smart lists from the learner's
    /// progress, so two that add the same word to the same list before they sync must make the
    /// same row. "sl:" and the first 16 bytes, as lower-case hex, of the SHA-256 of the UTF-8
    /// text <c>list U+001F word</c>, where list is the smart list's ID as stored (an "sr:" ID, or
    /// the GUID of a list made before smart lists had this ID) and word is the word's ID. Every
    /// client that refills smart lists (including the Flutter port) must build it the same way
    /// (docs/sync-all-tables-plan.md, "Smart resources"). Links made before this ID, and the
    /// links of every other list, keep the GUID they were made with.
    /// </summary>
    public static string SmartResourceLink(string resourceId, string vocabularyWordId)
    {
        Require(resourceId, nameof(resourceId));
        Require(vocabularyWordId, nameof(vocabularyWordId));
        return HashedId("sl:", resourceId, vocabularyWordId);
    }

    /// <summary>
    /// A word linked to a resource by a device (<c>resource.link</c>, <c>resource.create</c>,
    /// <c>vocabulary.create</c>; docs/sync-contract.md). "rl:" and the first 16 bytes, as
    /// lower-case hex, of the SHA-256 of the UTF-8 text <c>resource U+001F word</c>. A device
    /// makes its own copy of the link under this ID, so the server's row and the device's are one.
    /// Links made any other way keep the GUID they were made with; a pair is linked once whatever
    /// its ID.
    /// </summary>
    public static string ResourceLink(string resourceId, string vocabularyWordId)
    {
        Require(resourceId, nameof(resourceId));
        Require(vocabularyWordId, nameof(vocabularyWordId));
        return HashedId("rl:", resourceId, vocabularyWordId);
    }

    /// <summary>
    /// A part of a phrase set by a device (<c>phrase.setParts</c>). "pp:" and the first 16 bytes,
    /// as lower-case hex, of the SHA-256 of the UTF-8 text <c>phrase U+001F part</c>, both word IDs.
    /// </summary>
    public static string PhrasePart(string phraseWordId, string constituentWordId)
    {
        Require(phraseWordId, nameof(phraseWordId));
        Require(constituentWordId, nameof(constituentWordId));
        return HashedId("pp:", phraseWordId, constituentWordId);
    }

    /// <summary>
    /// One Recent row per learner, language, resources and skill (Study dashboard redesign).
    /// "ss:" and the first 16 bytes, as lower-case hex, of the SHA-256 of the UTF-8 text
    /// <c>owner U+001F language U+001F resources U+001F skill</c>, where resources is
    /// <see cref="SelfStudyResourceIds"/> and skill is empty when there is none. Every client
    /// must build it the same way.
    /// </summary>
    public static string SelfStudyRecent(
        string userId, string language, IEnumerable<string> resourceIds, string? skillId)
    {
        Require(userId, nameof(userId));
        Require(language, nameof(language));
        var resources = SelfStudyResourceIds(resourceIds);
        if (resources.Length == 0 && string.IsNullOrWhiteSpace(skillId))
            throw new ArgumentException("A Recent row needs a resource or a skill.", nameof(resourceIds));
        return HashedId("ss:", userId, language.Trim(), resources, skillId?.Trim() ?? string.Empty);
    }

    /// <summary>Resource IDs as a Recent row stores them: distinct, trimmed, ordinal-sorted, joined with ",".</summary>
    public static string SelfStudyResourceIds(IEnumerable<string> resourceIds) =>
        string.Join(',', resourceIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal));

    /// <summary>
    /// One setting row per learner, study language and setting name (docs/settings-by-language.md).
    /// "ls:" and the first 16 bytes, as lower-case hex, of the SHA-256 of the UTF-8 text
    /// <c>owner U+001F language U+001F name</c>, where language is
    /// <see cref="SentenceStudio.Contracts.Profiles.LearnerProfileOptions.NormalizeLanguage"/>'s
    /// spelling, or empty for all languages. Every client (including the Flutter port) must
    /// build it the same way.
    /// </summary>
    public static string LearnerSetting(string userId, string? language, string name)
    {
        Require(userId, nameof(userId));
        Require(name, nameof(name));
        return HashedId("ls:", userId,
            SentenceStudio.Contracts.Profiles.LearnerProfileOptions.NormalizeLanguage(language) ?? string.Empty, name);
    }

    /// <summary>
    /// One Daily Review pick per learner, word and local day (<c>yyyy-MM-dd</c>). "dr:" and the
    /// first 16 bytes, as lower-case hex, of the SHA-256 of the UTF-8 text
    /// <c>owner U+001F word U+001F day</c>. Every client must build it the same way.
    /// </summary>
    public static string DailyReviewWord(string userId, string vocabularyWordId, string pickedOn)
    {
        Require(userId, nameof(userId));
        Require(vocabularyWordId, nameof(vocabularyWordId));
        Require(pickedOn, nameof(pickedOn));
        return HashedId("dr:", userId, vocabularyWordId, pickedOn);
    }

    private const string StartWordPrefix = "sw:";

    /// <summary>
    /// A resource the start makes (docs/moeum.md, "Milestone 7"): one per learner, draft and place. "st:" and the
    /// first 16 bytes, as lower-case hex, of the SHA-256 of the UTF-8 text <c>owner U+001F draft U+001F place</c>, so
    /// saving the same draft again makes the same rows, and another learner gets others.
    /// </summary>
    public static string StartResource(string userId, string draftId, string place)
    {
        Require(userId, nameof(userId));
        Require(draftId, nameof(draftId));
        Require(place, nameof(place));
        return HashedId("st:", userId, draftId, place);
    }

    /// <summary>A word the start makes ("sw:", as <see cref="StartResource"/>, of <c>owner U+001F draft U+001F term</c>).</summary>
    public static string StartWord(string userId, string draftId, string term)
    {
        Require(userId, nameof(userId));
        Require(draftId, nameof(draftId));
        Require(term, nameof(term));
        return HashedId(StartWordPrefix, userId, draftId, term);
    }

    /// <summary>
    /// A word of a level ("lw:", as <see cref="StartResource"/>, of <c>owner U+001F adding U+001F term</c>). Hundreds come at once and
    /// the device has linked the learner's own already, so the server takes them as any new word.
    /// </summary>
    public static string LevelWord(string userId, string addingId, string term)
    {
        Require(userId, nameof(userId));
        Require(addingId, nameof(addingId));
        Require(term, nameof(term));
        return HashedId("lw:", userId, addingId, term);
    }

    /// <summary>The server links a word the learner already has instead of one of these (docs/sync-contract.md).</summary>
    public static bool IsStartWord(string? id) => id?.StartsWith(StartWordPrefix, StringComparison.Ordinal) == true;

    /// <summary>The skill the start makes ("sk:", as <see cref="StartResource"/>, of <c>owner U+001F draft</c>).</summary>
    public static string StartSkill(string userId, string draftId)
    {
        Require(userId, nameof(userId));
        Require(draftId, nameof(draftId));
        return HashedId("sk:", userId, draftId);
    }

    /// <summary>
    /// <paramref name="prefix"/> and the first 16 bytes, as lower-case hex, of the SHA-256 of the
    /// UTF-8 text of <paramref name="parts"/> joined with U+001F.
    /// </summary>
    private static string HashedId(string prefix, params string[] parts)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(string.Join('\u001f', parts)));
        return prefix + Convert.ToHexString(hash, 0, 16).ToLowerInvariant();
    }

    private static void Require(string value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("A synced row ID needs every part of its key.", name);
    }
}
