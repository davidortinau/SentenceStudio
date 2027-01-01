using Microsoft.Data.Sqlite;
using SentenceStudio.DeviceData;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Stores;

/// <summary>
/// Reads one row of a device table into its entity, every column by name into the property of the
/// same name (select the table's columns, for example <c>SELECT w.* FROM "VocabularyWord" w</c>).
/// Enums are stored as the EF model stored them: integers, except the learner's mode and a word's
/// part of speech, which are text.
/// </summary>
public static class DeviceRows
{
    public static VocabularyWord ReadVocabularyWord(SqliteDataReader reader) => new()
    {
        Id = reader.Str("Id"),
        UserProfileId = reader.StrOrNull("UserProfileId"),
        NativeLanguageTerm = reader.StrOrNull("NativeLanguageTerm"),
        TargetLanguageTerm = reader.StrOrNull("TargetLanguageTerm"),
        CreatedAt = reader.Time("CreatedAt"),
        UpdatedAt = reader.Time("UpdatedAt"),
        Lemma = reader.StrOrNull("Lemma"),
        Language = reader.StrOrNull("Language"),
        Tags = reader.StrOrNull("Tags"),
        MnemonicText = reader.StrOrNull("MnemonicText"),
        MnemonicImageUri = reader.StrOrNull("MnemonicImageUri"),
        AudioPronunciationUri = reader.StrOrNull("AudioPronunciationUri"),
        LexicalUnitType = (LexicalUnitType)reader.Int("LexicalUnitType"),
        PartOfSpeech = VocabularyPartOfSpeechTokens.FromToken(reader.StrOrNull("PartOfSpeech")),
    };

#pragma warning disable CS0618 // The legacy columns are still stored; the entity still has them.
    public static VocabularyProgress ReadVocabularyProgress(SqliteDataReader reader) => new()
    {
        Id = reader.Str("Id"),
        VocabularyWordId = reader.Str("VocabularyWordId"),
        UserId = reader.Str("UserId"),
        MasteryScore = reader.Float("MasteryScore"),
        TotalAttempts = reader.Int("TotalAttempts"),
        CorrectAttempts = reader.Int("CorrectAttempts"),
        CurrentStreak = reader.Float("CurrentStreak"),
        ProductionInStreak = reader.Int("ProductionInStreak"),
        QuizRecognitionDemonstrations = reader.Int("QuizRecognitionDemonstrations"),
        QuizProductionDemonstrations = reader.Int("QuizProductionDemonstrations"),
        RecognitionAttempts = reader.Int("RecognitionAttempts"),
        RecognitionCorrect = reader.Int("RecognitionCorrect"),
        ProductionAttempts = reader.Int("ProductionAttempts"),
        ProductionCorrect = reader.Int("ProductionCorrect"),
        ApplicationAttempts = reader.Int("ApplicationAttempts"),
        ApplicationCorrect = reader.Int("ApplicationCorrect"),
        CurrentPhase = (LearningPhase)reader.Int("CurrentPhase"),
        NextReviewDate = reader.TimeOrNull("NextReviewDate"),
        ReviewInterval = reader.Int("ReviewInterval"),
        EaseFactor = reader.Float("EaseFactor"),
        MultipleChoiceCorrect = reader.Int("MultipleChoiceCorrect"),
        TextEntryCorrect = reader.Int("TextEntryCorrect"),
        IsPromoted = reader.Bool("IsPromoted"),
        IsCompleted = reader.Bool("IsCompleted"),
        IsUserDeclared = reader.Bool("IsUserDeclared"),
        UserDeclaredAt = reader.TimeOrNull("UserDeclaredAt"),
        VerificationState = (VerificationStatus)reader.Int("VerificationState"),
        FirstSeenAt = reader.Time("FirstSeenAt"),
        LastPracticedAt = reader.Time("LastPracticedAt"),
        MasteredAt = reader.TimeOrNull("MasteredAt"),
        LastExposedAt = reader.TimeOrNull("LastExposedAt"),
        ExposureCount = reader.Int("ExposureCount"),
        CreatedAt = reader.Time("CreatedAt"),
        UpdatedAt = reader.Time("UpdatedAt"),
    };
#pragma warning restore CS0618

    public static VocabularyLearningContext ReadVocabularyLearningContext(SqliteDataReader reader) => new()
    {
        Id = reader.Str("Id"),
        VocabularyProgressId = reader.Str("VocabularyProgressId"),
        LearningResourceId = reader.StrOrNull("LearningResourceId"),
        Activity = reader.Str("Activity"),
        InputMode = reader.Str("InputMode"),
        WasCorrect = reader.Bool("WasCorrect"),
        DifficultyScore = reader.Float("DifficultyScore"),
        ResponseTimeMs = reader.Int("ResponseTimeMs"),
        UserConfidence = reader.FloatOrNull("UserConfidence"),
        ContextType = reader.StrOrNull("ContextType"),
        UserInput = reader.StrOrNull("UserInput"),
        ExpectedAnswer = reader.StrOrNull("ExpectedAnswer"),
        LearnedAt = reader.Time("LearnedAt"),
        CorrectAnswersInContext = reader.Int("CorrectAnswersInContext"),
        CreatedAt = reader.Time("CreatedAt"),
        UpdatedAt = reader.Time("UpdatedAt"),
    };

    public static SentenceStudio.Shared.Models.Numbers.NumberMasteryProgress ReadNumberMasteryProgress(SqliteDataReader r) => new()
    {
        Id = r.Str("Id"), UserProfileId = r.Str("UserProfileId"), LanguageCode = r.Str("LanguageCode"),
        ContextCode = r.Str("ContextCode"), CounterId = r.StrOrNull("CounterId"),
        System = Enum.Parse<SentenceStudio.Shared.Models.Numbers.NumberSystem>(r.Str("System")), Bucket = r.Str("Bucket"),
        CorrectCount = r.Int("CorrectCount"), TotalCount = r.Int("TotalCount"),
        MedianLatencyMs = r.Int("MedianLatencyMs"), EaseFactor = r.Double("EaseFactor"),
        Interval = r.Int("Interval"), Repetitions = r.Int("Repetitions"), DueDate = r.Time("DueDate"),
        LastReviewed = r.TimeOrNull("LastReviewed"),
    };

    public static ExampleSentence ReadExampleSentence(SqliteDataReader r) => new()
    {
        Id = r.Str("Id"), VocabularyWordId = r.Str("VocabularyWordId"), LearningResourceId = r.StrOrNull("LearningResourceId"),
        TargetSentence = r.Str("TargetSentence"), NativeSentence = r.StrOrNull("NativeSentence"),
        AudioUri = r.StrOrNull("AudioUri"), IsCore = r.Bool("IsCore"), IsFlagged = r.Bool("IsFlagged"),
        CreatedAt = r.Time("CreatedAt"), UpdatedAt = r.Time("UpdatedAt"), Source = (ExampleSentenceSource)r.Int("Source"),
        Status = (ExampleSentenceStatus)r.Int("Status"), Register = (SpeechRegister)r.Int("Register"),
        DifficultyLevel = r.IntOrNull("DifficultyLevel"), UserProfileId = r.StrOrNull("UserProfileId"),
    };

    public static LearningResource ReadLearningResource(SqliteDataReader reader)
    {
        var resource = ReadResourceColumns(reader);
        resource.Loaded = LearningResourceValues.Of(resource);
        return resource;
    }

    private static LearningResource ReadResourceColumns(SqliteDataReader reader) => new()
    {
        Id = reader.Str("Id"),
        Title = reader.StrOrNull("Title"),
        Description = reader.StrOrNull("Description"),
        MediaType = reader.StrOrNull("MediaType"),
        MediaUrl = reader.StrOrNull("MediaUrl"),
        Transcript = reader.StrOrNull("Transcript"),
        Translation = reader.StrOrNull("Translation"),
        Language = reader.StrOrNull("Language"),
        SkillID = reader.StrOrNull("SkillID"),
        OldVocabularyListID = reader.StrOrNull("OldVocabularyListID"),
        Tags = reader.StrOrNull("Tags"),
        SourceKind = reader.StrOrNull("SourceKind"),
        IsSmartResource = reader.Bool("IsSmartResource"),
        SmartResourceType = reader.StrOrNull("SmartResourceType"),
        CreatedAt = reader.Time("CreatedAt"),
        UpdatedAt = reader.Time("UpdatedAt"),
        UserProfileId = reader.StrOrNull("UserProfileId"),
    };

    public static SkillProfile ReadSkillProfile(SqliteDataReader reader) => new()
    {
        Id = reader.Str("Id"),
        Title = reader.StrOrNull("Title"),
        Description = reader.StrOrNull("Description"),
        Language = reader.Str("Language"),
        UserProfileId = reader.StrOrNull("UserProfileId"),
        IsArchived = reader.Bool("IsArchived"),
        CreatedAt = reader.Time("CreatedAt"),
        UpdatedAt = reader.Time("UpdatedAt"),
    };

    public static UserProfile ReadUserProfile(SqliteDataReader reader) => new()
    {
        Id = reader.Str("Id"),
        Name = reader.StrOrNull("Name"),
        NativeLanguage = reader.Str("NativeLanguage"),
        TargetLanguage = reader.Str("TargetLanguage"),
        TargetLanguages = reader.StrOrNull("TargetLanguages"),
        DisplayLanguage = reader.StrOrNull("DisplayLanguage"),
        Email = reader.StrOrNull("Email"),
        OpenAI_APIKey = reader.StrOrNull("OpenAI_APIKey"),
        PreferredSessionMinutes = reader.Int("PreferredSessionMinutes"),
        TargetCEFRLevel = reader.StrOrNull("TargetCEFRLevel"),
        IanaTimeZoneId = reader.StrOrNull("IanaTimeZoneId"),
        VocabQuizShowTextWithPhoto = reader.Bool("VocabQuizShowTextWithPhoto"),
        LearningMode = ReadLearningMode(reader.StrOrNull("LearningMode")),
        CreatedAt = reader.Time("CreatedAt"),
    };

    /// <summary>The learner's mode as stored (its name; a number is read too); learner-led when absent.</summary>
    public static LearningMode ReadLearningMode(string? stored) =>
        Enum.TryParse<LearningMode>(stored, ignoreCase: true, out var mode) && Enum.IsDefined(mode)
            ? mode
            : LearningMode.LearnerLed;
}
