using System.ComponentModel;

namespace SentenceStudio.Services.DTOs;

/// <summary>
/// The AI's answer when the Vocabulary page's Populate Lemmas fills in dictionary forms. It is
/// public and listed in <c>AiResponseJsonContext</c>: the gateway's source-generated serializer
/// cannot read a type that is private to a page.
/// </summary>
public class LemmaPopulationResponse
{
    [Description("One entry for each numbered word in the request")]
    public List<LemmaPopulationItem> Lemmas { get; set; } = new();
}

public class LemmaPopulationItem
{
    [Description("The word's number in the request's list, starting at 1")]
    public int Id { get; set; }

    [Description("The word's dictionary form in the target language; the word itself when it is already in dictionary form")]
    public string Lemma { get; set; } = string.Empty;
}
