using SentenceStudio.Contracts.Coach;

namespace SentenceStudio.Native;

/// <summary>
/// The words on a Sam evidence card, in the learner's language, chosen from the closed codes the
/// API sends. The API writes <c>Label</c> and <c>Summary</c> in English only, so a native head that
/// renders them shows a Korean learner English. This is the shared twin of the web's
/// <c>CoachEvidenceLocalizer</c>, with the same fallback rules; the unit tests hold the two
/// mappings together for every enum member.
/// </summary>
public static class NativeSamEvidenceText
{
    /// <summary>
    /// What an evidence card says, in the learner's language: the heading, the summary (empty when
    /// there is none to show) and one "label: value" line per value. Both native heads draw the
    /// card from this, so the words cannot differ between them or fall back to the API's English.
    /// </summary>
    public sealed record Card(string Heading, string Summary, IReadOnlyList<string> ValueLines);

    /// <summary>
    /// The card for one evidence item. <paramref name="formatValue"/> is the head's own number
    /// format (minutes, percent, count), kept per head because it reads that head's culture.
    /// </summary>
    public static Card Describe(CoachEvidenceDto item, Func<string, string> text,
        Func<CoachEvidenceValueDto, string> formatValue)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(formatValue);
        return new Card(
            Heading(item, text),
            Summary(item, text),
            [.. item.Values.Select(value => $"{ValueLabel(value, text)}: {formatValue(value)}")]);
    }

    /// <summary>
    /// The card heading: the localized kind, else the server's prose for a kind this build cannot
    /// name, else nothing. Never another kind's heading.
    /// </summary>
    public static string Heading(CoachEvidenceDto item, Func<string, string> text)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(text);
        var key = HeadingKey(item.Kind);
        return key is not null ? text(key) : item.Label ?? string.Empty;
    }

    /// <summary>
    /// The one-line summary. A null code (an older server) keeps the server's prose; an Unknown
    /// code omits the summary rather than print English beside a definition this build cannot name.
    /// </summary>
    public static string Summary(CoachEvidenceDto item, Func<string, string> text)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(text);
        var key = item.DefinitionCode is { } code ? SummaryKey(code) : null;
        if (key is not null)
            return text(key);
        return item.DefinitionCode is null ? item.Summary ?? string.Empty : string.Empty;
    }

    /// <summary>One value's label: localized from its code, else the server's prose.</summary>
    public static string ValueLabel(CoachEvidenceValueDto value, Func<string, string> text)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(text);
        var key = value.Code is { } code ? ValueKey(code) : null;
        return key is not null ? text(key) : value.Label ?? string.Empty;
    }

    /// <summary>The resource key for a kind's heading; null for a kind this build cannot name.</summary>
    public static string? HeadingKey(CoachEvidenceKind kind) => kind switch
    {
        CoachEvidenceKind.PracticeBalance => "Coach_EvidenceKind_PracticeBalance",
        CoachEvidenceKind.VocabularyDue => "Coach_EvidenceKind_VocabularyDue",
        CoachEvidenceKind.ResourceCatalog => "Coach_EvidenceKind_ResourceCatalog",
        CoachEvidenceKind.LearnerProfile => "Coach_EvidenceKind_LearnerProfile",
        CoachEvidenceKind.PlanPreview => "Coach_EvidenceKind_PlanPreview",
        _ => null,
    };

    /// <summary>
    /// The resource key for a definition's summary; null for Unknown and for ClientReportedScreen,
    /// which the API never projects to an evidence card.
    /// </summary>
    public static string? SummaryKey(CoachDefinitionCode code) => code switch
    {
        CoachDefinitionCode.OwnedResourceCatalog => "Coach_EvidenceDefinition_OwnedResourceCatalog",
        CoachDefinitionCode.OwnedResourceList => "Coach_EvidenceDefinition_OwnedResourceList",
        CoachDefinitionCode.OwnedResourceDetail => "Coach_EvidenceDefinition_OwnedResourceDetail",
        CoachDefinitionCode.ActiveSkillList => "Coach_EvidenceDefinition_ActiveSkillList",
        CoachDefinitionCode.ActiveSkillDetail => "Coach_EvidenceDefinition_ActiveSkillDetail",
        CoachDefinitionCode.TrackedVocabularyDueSummary => "Coach_EvidenceDefinition_TrackedVocabularyDueSummary",
        CoachDefinitionCode.UndueVocabularySearch => "Coach_EvidenceDefinition_UndueVocabularySearch",
        CoachDefinitionCode.TrackedVocabularyDetail => "Coach_EvidenceDefinition_TrackedVocabularyDetail",
        CoachDefinitionCode.LearnerSettingsSnapshot => "Coach_EvidenceDefinition_LearnerSettingsSnapshot",
        CoachDefinitionCode.LearnerOverviewSummary => "Coach_EvidenceDefinition_LearnerOverviewSummary",
        CoachDefinitionCode.PlanDaySummary => "Coach_EvidenceDefinition_PlanDaySummary",
        CoachDefinitionCode.PracticeWindowBalance => "Coach_EvidenceDefinition_PracticeWindowBalance",
        CoachDefinitionCode.DeterministicPlanPreview => "Coach_EvidenceDefinition_DeterministicPlanPreview",
        CoachDefinitionCode.LatestPracticeSummary => "Coach_EvidenceDefinition_LatestPracticeSummary",
        CoachDefinitionCode.PlanVocabulary => "Coach_EvidenceDefinition_PlanVocabulary",
        _ => null,
    };

    /// <summary>The resource key for a value's label; null for Unknown.</summary>
    public static string? ValueKey(CoachEvidenceValueCode code) => code switch
    {
        CoachEvidenceValueCode.RowsRead => "Coach_EvidenceValue_RowsRead",
        CoachEvidenceValueCode.RowsMatched => "Coach_EvidenceValue_RowsMatched",
        CoachEvidenceValueCode.RowsWithheld => "Coach_EvidenceValue_RowsWithheld",
        _ => null,
    };
}
