using SentenceStudio.Services;

namespace SentenceStudio.Shared.Models;

/// <summary>
/// What a resource's form can change, as it was at one moment. A save compares the form with the values it
/// loaded (<see cref="LearningResource.Loaded"/>) and writes and sends only the fields that differ, so a
/// form open while another device changed the resource undoes nothing (docs/sync-contract.md).
/// </summary>
public sealed class LearningResourceValues
{
    private static readonly (string Column, Func<LearningResource, string?> Get, Action<LearningResource, string?> Set)[] Fields =
    [
        ("Title", resource => resource.Title, (resource, value) => resource.Title = value),
        ("Description", resource => resource.Description, (resource, value) => resource.Description = value),
        ("Tags", resource => resource.Tags, (resource, value) => resource.Tags = value),
        ("MediaType", resource => resource.MediaType, (resource, value) => resource.MediaType = value),
        ("MediaUrl", resource => resource.MediaUrl, (resource, value) => resource.MediaUrl = value),
        ("Transcript", resource => resource.Transcript, (resource, value) => resource.Transcript = value),
        ("Translation", resource => resource.Translation, (resource, value) => resource.Translation = value),
        ("Language", resource => resource.Language, (resource, value) => resource.Language = value),
        ("SkillID", resource => resource.SkillID, (resource, value) => resource.SkillID = value),
        ("SourceKind", resource => WordSources.Known(resource.SourceKind), (resource, value) => resource.SourceKind = value),
    ];

    private readonly string?[] _values;

    private LearningResourceValues(string?[] values) => _values = values;

    public static LearningResourceValues Of(LearningResource resource) =>
        new([.. Fields.Select(field => field.Get(resource))]);

    /// <summary>
    /// The columns whose value differs from <paramref name="loaded"/>, with their value here. A form shows
    /// no value and an empty one alike, and no type or language as "Other": those are no change.
    /// </summary>
    public IReadOnlyList<(string Column, string? Value)> ChangedFrom(LearningResourceValues loaded) =>
        [.. Fields.Select((field, at) => (field.Column, Value: _values[at], Before: loaded._values[at]))
            .Where(field => Shown(field.Column, field.Value) != Shown(field.Column, field.Before))
            .Select(field => (field.Column, field.Value))];

    /// <summary>Sets the named columns on a resource.</summary>
    public static void Apply(LearningResource resource, IEnumerable<(string Column, string? Value)> changes)
    {
        foreach (var (column, value) in changes)
            Fields.Single(field => field.Column == column).Set(resource, value);
    }

    /// <summary>
    /// After a save of these values the form takes what is stored now, which another device may have
    /// changed, and its next save compares with that. What was typed during the save stays, still unsaved.
    /// </summary>
    public void Saved(LearningResource form, LearningResource stored)
    {
        for (var at = 0; at < Fields.Length; at++)
            if (Fields[at].Get(form) == _values[at])
                Fields[at].Set(form, Fields[at].Get(stored));
        form.Loaded = Of(stored);
    }

    private static string Shown(string column, string? value) => !string.IsNullOrWhiteSpace(value) ? value
        : column is "MediaType" or "Language" ? "Other" : string.Empty;
}
