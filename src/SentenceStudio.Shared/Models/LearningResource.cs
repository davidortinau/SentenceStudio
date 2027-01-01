using System.ComponentModel;
using System.Text.Json.Serialization;
using System.ComponentModel.DataAnnotations.Schema;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SentenceStudio.Shared.Models;

[Table("LearningResources")]
public partial class LearningResource : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString();

    [ObservableProperty]
    private string? title;

    [ObservableProperty]
    private string? description;

    // The type of media (podcast, video, image, vocabulary list, etc.)
    [ObservableProperty]
    private string? mediaType;

    // URL to the media content (if applicable)
    [ObservableProperty]
    private string? mediaUrl;

    // Original text content/transcript
    [ObservableProperty]
    private string? transcript;

    // Optional translated text
    [ObservableProperty]
    private string? translation;

    // Language of the content (e.g. "Korean", "Spanish")
    [ObservableProperty]
    private string? language;

    // Skills related to this resource
    public string? SkillID { get; set; }

    // For compatibility with existing VocabularyList
    public string? OldVocabularyListID { get; set; }

    // Tags for easier filtering
    [ObservableProperty]
    private string? tags;

    /// <summary>
    /// Where the resource is from, as the learner chose it: one of <c>WordSources.All</c>, or null when
    /// its type says it. A save writes it only with <see cref="SourceKindChosen"/>.
    /// </summary>
    public string? SourceKind { get; set; }

    /// <summary>
    /// The learner chose <see cref="SourceKind"/> in this form (null: none again). Without it a save of a
    /// stored resource keeps the stored one, so a copy read before another device's choice cannot undo it.
    /// </summary>
    [NotMapped]
    [JsonIgnore]
    public bool SourceKindChosen { get; set; }

    // Smart resource properties
    public bool IsSmartResource { get; set; } = false;

    [ObservableProperty]
    private string? smartResourceType; // "DailyReview", "NewWords", "Struggling"

    [JsonIgnore]
    public DateTime CreatedAt { get; set; }

    [JsonIgnore]
    public DateTime UpdatedAt { get; set; }

    public string? UserProfileId { get; set; }

    // The vocabulary words associated with this resource (skip navigation)
    [NotMapped]
    public List<VocabularyWord> Vocabulary { get; set; } = new List<VocabularyWord>();

    // Navigation to join entity for more control
    [JsonIgnore]
    public List<ResourceVocabularyMapping> VocabularyMappings { get; set; } = new List<ResourceVocabularyMapping>();

    // Helper property to determine if this is a vocabulary list
    [NotMapped]
    public bool IsVocabularyList => MediaType == "Vocabulary List";

    // Helper property for system-generated resources
    [NotMapped]
    public bool IsSystemGenerated => IsSmartResource;
}
