using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using System.ComponentModel.DataAnnotations.Schema;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SentenceStudio.Shared.Models;

public partial class VocabularyWord : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString();

    /// <summary>
    /// The learner (UserProfile.Id) who owns this word and its memory aids.
    /// Set by <see cref="SentenceStudio.Data.VocabularyWordOwnership"/> when exactly
    /// one account links to the word; null only for legacy rows with no single owner.
    /// Never serialized, so clients and AI responses cannot assign it.
    /// </summary>
    [JsonIgnore] public string? UserProfileId { get; set; }

    [Description("The word in the user's native language, usually English.")]
    [ObservableProperty]
    private string? nativeLanguageTerm;

    [Description("The word in the language being learned, usually Korean.")]
    [ObservableProperty]
    private string? targetLanguageTerm;

    // public double Fluency { get; set; }
    // public double Accuracy { get; set; }
    [JsonIgnore] public DateTime CreatedAt { get; set; }
    [JsonIgnore] public DateTime UpdatedAt { get; set; }

    // === NEW ENCODING FIELDS ===
    
    [Description("The dictionary form or lemma of the word, for grouping inflected forms")]
    [ObservableProperty]
    private string? lemma;

    [Description("The language of this vocabulary word, e.g. Korean, English, Spanish")]
    [ObservableProperty]
    private string? language;
    
    [Description("Comma-separated tags for categorizing vocabulary words")]
    [ObservableProperty]
    private string? tags;
    
    [Description("Silly story or memory association to aid recall")]
    [ObservableProperty]
    private string? mnemonicText;
    
    [Description("Image URL to visualize the mnemonic or concept")]
    [ObservableProperty]
    private string? mnemonicImageUri;
    
    [ObservableProperty]
    private string? audioPronunciationUri;

    [Description("Whether this entry is a single word, a phrase fragment, or a full sentence.")]
    [ObservableProperty]
    private LexicalUnitType lexicalUnitType = LexicalUnitType.Unknown;

    /// <summary>
    /// Canonical part of speech, persisted from the extraction pipeline.
    /// </summary>
    /// <remarks>
    /// Nullable on purpose: every row written before this column existed stays
    /// <c>null</c> ("never classified"), which is a valid, permanent state. The
    /// column stores the canonical lowercase token (see
    /// <see cref="VocabularyPartOfSpeechTokens"/>), not the numeric value, so an
    /// unmodelled future value stays readable and re-mappable without a data
    /// migration.
    /// </remarks>
    [Description("Canonical part of speech: noun, verb, adjective, adverb, expression, counter, or particle.")]
    [ObservableProperty]
    private VocabularyPartOfSpeech? partOfSpeech;

    [JsonIgnore]
    [NotMapped]
    public List<VocabularyList>? VocabularyLists { get; set; }
    
    // Navigation properties for many-to-many with LearningResource
    [JsonIgnore]
    public List<LearningResource> LearningResources { get; set; } = new List<LearningResource>();
    
    [JsonIgnore]
    public List<ResourceVocabularyMapping> ResourceMappings { get; set; } = new List<ResourceVocabularyMapping>();
    
    // Navigation property for example sentences
    [JsonIgnore]
    public List<ExampleSentence> ExampleSentences { get; set; } = new List<ExampleSentence>();
    
    // === DERIVED PROPERTIES (Not Mapped) ===
    
    [NotMapped]
    public double EncodingStrength { get; set; }
    
    [NotMapped]
    public string EncodingStrengthLabel { get; set; } = "Basic";
    
    public static List<VocabularyWord> ParseVocabularyWords(string vocabList, string delimiter = "comma") =>
        ParseVocabularyWords(vocabList, delimiter, out _);

    /// <summary>
    /// Parses the list and says how many non-blank lines were left out because they are not two
    /// terms (no delimiter, or more than one outside quotes), so a caller can tell the learner.
    /// </summary>
    public static List<VocabularyWord> ParseVocabularyWords(
        string vocabList, string delimiter, out int unreadableLines)
    {
        unreadableLines = 0;
        if (string.IsNullOrWhiteSpace(vocabList))
            return new List<VocabularyWord>();

        string _delimiter = delimiter == "tab" ? "\t" : ",";

        List<VocabularyWord> vocabWords = new List<VocabularyWord>();
        char lineBreak = '\n'; // Simplified for cross-platform compatibility
        string[] lines = vocabList.Split(lineBreak);

        foreach (var line in lines)
        {
            // A delimiter inside double quotes belongs to the term: a spreadsheet writes
            // 먹다,"to eat, to have". When that reading does not give two terms, the line is
            // split on every delimiter, as it always was (issue 427).
            string[] parts = SplitOutsideQuotes(line, _delimiter[0]);
            if (parts.Length != 2)
                parts = line.Split(_delimiter);
            if (parts.Length == 2)
            {
                vocabWords.Add(new VocabularyWord
                {
                    // Trimmed: a line of a Windows file ends in a carriage return, and "a, b"
                    // has a space before b. Stored, either is drawn by the native heads (issue 357).
                    TargetLanguageTerm = parts[0].Replace("\"", "").Trim(),
                    NativeLanguageTerm = parts[1].Replace("\"", "").Trim()
                });
            }
            else if (!string.IsNullOrWhiteSpace(line))
            {
                unreadableLines++;
            }
        }
        return vocabWords;
    }

    /// <summary>
    /// Splits a line on the delimiter, reading a term that opens with a double quote as a
    /// spreadsheet writes it: it runs to its closing quote, a doubled quote inside it does not
    /// close it, and a delimiter inside it does not split the line. A quote anywhere else is
    /// only a character. The quotes stay in the parts.
    /// </summary>
    private static string[] SplitOutsideQuotes(string line, char delimiter)
    {
        var parts = new List<string>();
        var start = 0;
        while (true)
        {
            var i = start;
            while (i < line.Length && line[i] != delimiter && char.IsWhiteSpace(line[i]))
                i++;
            if (i < line.Length && line[i] == '"')
            {
                i++;
                while (i < line.Length)
                {
                    if (line[i] != '"')
                        i++;
                    else if (i + 1 < line.Length && line[i + 1] == '"')
                        i += 2;
                    else
                        break;
                }
            }

            var end = i < line.Length ? line.IndexOf(delimiter, i) : -1;
            if (end < 0)
            {
                parts.Add(line[start..]);
                return parts.ToArray();
            }

            parts.Add(line[start..end]);
            start = end + 1;
        }
    }
}
