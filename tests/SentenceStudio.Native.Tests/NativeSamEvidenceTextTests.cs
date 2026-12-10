using System.Globalization;
using SentenceStudio.Contracts.Coach;

namespace SentenceStudio.Native.Tests;

// The native heads render Sam's evidence cards through NativeSamEvidenceText. The API writes the
// card's Label and Summary in English only, so these tests hold the mapping to the closed codes,
// in Korean, for every member the API can send.
public sealed class NativeSamEvidenceTextTests
{
    private static readonly CultureInfo Korean = CultureInfo.GetCultureInfo("ko");
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");

    private static Func<string, string> Text(CultureInfo culture) =>
        key => LocalizationManager.Instance.GetString(key, culture);

    private static CoachEvidenceDto Item(
        CoachEvidenceKind kind = CoachEvidenceKind.VocabularyDue,
        CoachDefinitionCode? definition = CoachDefinitionCode.UndueVocabularySearch) => new()
    {
        Kind = kind,
        Label = "Vocabulary",
        Summary = "Your words that are not currently due for review.",
        WindowStartDate = new DateOnly(2026, 1, 1),
        WindowEndDate = new DateOnly(2026, 1, 7),
        DefinitionCode = definition,
    };

    // ClientReportedScreen is never projected to a card; Unknown is the unreadable-code sentinel.
    private static bool HasCard(CoachDefinitionCode code) =>
        code is not (CoachDefinitionCode.Unknown or CoachDefinitionCode.ClientReportedScreen);

    public static TheoryData<CoachDefinitionCode> CardDefinitions()
    {
        var data = new TheoryData<CoachDefinitionCode>();
        foreach (var code in Enum.GetValues<CoachDefinitionCode>().Where(HasCard))
            data.Add(code);
        return data;
    }

    public static TheoryData<CoachEvidenceKind> NamedKinds()
    {
        var data = new TheoryData<CoachEvidenceKind>();
        foreach (var kind in Enum.GetValues<CoachEvidenceKind>().Where(k => k != CoachEvidenceKind.Unrecognized))
            data.Add(kind);
        return data;
    }

    public static TheoryData<CoachEvidenceValueCode> NamedValues()
    {
        var data = new TheoryData<CoachEvidenceValueCode>();
        foreach (var code in Enum.GetValues<CoachEvidenceValueCode>().Where(c => c != CoachEvidenceValueCode.Unknown))
            data.Add(code);
        return data;
    }

    [Theory]
    [MemberData(nameof(CardDefinitions))]
    public void Summary_is_Korean_for_every_definition_the_API_can_send(CoachDefinitionCode code)
    {
        var item = Item(definition: code);

        var summary = NativeSamEvidenceText.Summary(item, Text(Korean));

        Assert.Equal(Text(Korean)($"Coach_EvidenceDefinition_{code}"), summary);
        Assert.NotEqual(item.Summary, summary);
        Assert.NotEqual(Text(English)($"Coach_EvidenceDefinition_{code}"), summary);
        Assert.Matches("[\\uAC00-\\uD7A3]", summary);
    }

    [Theory]
    [MemberData(nameof(NamedKinds))]
    public void Heading_is_Korean_for_every_evidence_kind(CoachEvidenceKind kind)
    {
        var heading = NativeSamEvidenceText.Heading(Item(kind: kind), Text(Korean));

        Assert.Equal(Text(Korean)($"Coach_EvidenceKind_{kind}"), heading);
        Assert.NotEqual("Vocabulary", heading);
        Assert.Matches("[\\uAC00-\\uD7A3]", heading);
    }

    [Theory]
    [MemberData(nameof(NamedValues))]
    public void Value_label_is_Korean_for_every_value_code(CoachEvidenceValueCode code)
    {
        var value = new CoachEvidenceValueDto
        {
            Label = "Rows read",
            Code = code,
            Value = 3,
            Unit = CoachEvidenceUnit.Count,
        };

        var label = NativeSamEvidenceText.ValueLabel(value, Text(Korean));

        Assert.Equal(Text(Korean)($"Coach_EvidenceValue_{code}"), label);
        Assert.NotEqual("Rows read", label);
        Assert.Matches("[\\uAC00-\\uD7A3]", label);
    }

    [Fact]
    public void A_null_definition_keeps_the_server_prose_and_an_unknown_one_omits_it()
    {
        Assert.Equal("Your words that are not currently due for review.",
            NativeSamEvidenceText.Summary(Item(definition: null), Text(Korean)));
        Assert.Equal(string.Empty,
            NativeSamEvidenceText.Summary(Item(definition: CoachDefinitionCode.Unknown), Text(Korean)));
        Assert.Equal(string.Empty,
            NativeSamEvidenceText.Summary(Item(definition: CoachDefinitionCode.ClientReportedScreen), Text(Korean)));
    }

    [Fact]
    public void An_unrecognized_kind_falls_back_to_the_server_label_never_another_heading()
    {
        Assert.Equal("Vocabulary",
            NativeSamEvidenceText.Heading(Item(kind: CoachEvidenceKind.Unrecognized), Text(Korean)));
    }

    [Fact]
    public void A_value_with_no_code_keeps_the_server_label()
    {
        var value = new CoachEvidenceValueDto
        {
            Label = "Rows read",
            Code = null,
            Value = 3,
            Unit = CoachEvidenceUnit.Count,
        };

        Assert.Equal("Rows read", NativeSamEvidenceText.ValueLabel(value, Text(Korean)));
    }
}
