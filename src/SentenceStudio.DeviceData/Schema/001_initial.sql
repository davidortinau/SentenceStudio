-- The device database, version 1 (docs/nativeaot-data-plan-2026-12.md, phase 0).
-- Tables and indexes as the EF-built SQLite database had them on 2026-12-18 (same column names
-- as PostgreSQL), without foreign keys: pulled rows arrive in any order, and the server, which
-- keeps them, decides what exists.

CREATE TABLE "UserProfile" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_UserProfile" PRIMARY KEY,
    "Name" TEXT NULL,
    "NativeLanguage" TEXT NOT NULL,
    "TargetLanguage" TEXT NOT NULL,
    "TargetLanguages" TEXT NULL,
    "DisplayLanguage" TEXT NULL,
    "Email" TEXT NULL,
    "OpenAI_APIKey" TEXT NULL,
    "PreferredSessionMinutes" INTEGER NOT NULL,
    "TargetCEFRLevel" TEXT NULL,
    "CreatedAt" TEXT NOT NULL
, "IanaTimeZoneId" TEXT NULL, "VocabQuizShowTextWithPhoto" INTEGER NOT NULL DEFAULT 0, "LearningMode" TEXT NOT NULL DEFAULT 'LearnerLed');

CREATE TABLE "LearnerSetting" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_LearnerSetting" PRIMARY KEY,
    "UserProfileId" TEXT NOT NULL,
    "Language" TEXT NOT NULL,
    "Name" TEXT NOT NULL,
    "Value" TEXT NULL,
    "UpdatedAt" TEXT NOT NULL
);
CREATE INDEX "IX_LearnerSetting_UserProfileId_UpdatedAt" ON "LearnerSetting" ("UserProfileId", "UpdatedAt");

CREATE TABLE "LearningResource" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_LearningResource" PRIMARY KEY,
    "SkillID" TEXT NULL,
    "OldVocabularyListID" TEXT NULL,
    "IsSmartResource" INTEGER NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "UpdatedAt" TEXT NOT NULL,
    "UserProfileId" TEXT NULL,
    "Title" TEXT NULL,
    "Description" TEXT NULL,
    "MediaType" TEXT NULL,
    "MediaUrl" TEXT NULL,
    "Transcript" TEXT NULL,
    "Translation" TEXT NULL,
    "Language" TEXT NULL,
    "Tags" TEXT NULL,
    "SmartResourceType" TEXT NULL
);
CREATE INDEX "IX_LearningResource_UserProfileId" ON "LearningResource" ("UserProfileId");

CREATE TABLE "VocabularyWord" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_VocabularyWord" PRIMARY KEY,
    "CreatedAt" TEXT NOT NULL,
    "UpdatedAt" TEXT NOT NULL,
    "NativeLanguageTerm" TEXT NULL,
    "TargetLanguageTerm" TEXT NULL,
    "Lemma" TEXT NULL,
    "Language" TEXT NULL,
    "Tags" TEXT NULL,
    "MnemonicText" TEXT NULL,
    "MnemonicImageUri" TEXT NULL,
    "AudioPronunciationUri" TEXT NULL
, "LexicalUnitType" INTEGER NOT NULL DEFAULT 0, "PartOfSpeech" TEXT NULL, "UserProfileId" TEXT NULL);
CREATE INDEX "IX_VocabularyWord_UserProfileId" ON "VocabularyWord" ("UserProfileId");

CREATE TABLE "ResourceVocabularyMapping" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_ResourceVocabularyMapping" PRIMARY KEY,
    "ResourceId" TEXT NOT NULL,
    "VocabularyWordId" TEXT NOT NULL
);
CREATE INDEX "IX_ResourceVocabularyMapping_ResourceId_VocabularyWordId" ON "ResourceVocabularyMapping" ("ResourceId", "VocabularyWordId");
CREATE INDEX "IX_ResourceVocabularyMapping_VocabularyWordId" ON "ResourceVocabularyMapping" ("VocabularyWordId");

CREATE TABLE "SkillProfile" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_SkillProfile" PRIMARY KEY,
    "Title" TEXT NULL,
    "Description" TEXT NULL,
    "Language" TEXT NOT NULL,
    "UserProfileId" TEXT NULL,
    "CreatedAt" TEXT NOT NULL,
    "UpdatedAt" TEXT NOT NULL
, "IsArchived" INTEGER NOT NULL DEFAULT 0);

CREATE TABLE "VocabularyProgress" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_VocabularyProgress" PRIMARY KEY,
    "ApplicationAttempts" INTEGER NOT NULL,
    "ApplicationCorrect" INTEGER NOT NULL,
    "CorrectAttempts" INTEGER NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "CurrentPhase" INTEGER NOT NULL,
    "CurrentStreak" REAL NOT NULL,
    "EaseFactor" REAL NOT NULL,
    "ExposureCount" INTEGER NOT NULL,
    "FirstSeenAt" TEXT NOT NULL,
    "IsCompleted" INTEGER NOT NULL,
    "IsPromoted" INTEGER NOT NULL,
    "IsUserDeclared" INTEGER NOT NULL,
    "LastExposedAt" TEXT NULL,
    "LastPracticedAt" TEXT NOT NULL,
    "MasteredAt" TEXT NULL,
    "MasteryScore" REAL NOT NULL,
    "MultipleChoiceCorrect" INTEGER NOT NULL,
    "NextReviewDate" TEXT NULL,
    "ProductionAttempts" INTEGER NOT NULL,
    "ProductionCorrect" INTEGER NOT NULL,
    "ProductionInStreak" INTEGER NOT NULL,
    "RecognitionAttempts" INTEGER NOT NULL,
    "RecognitionCorrect" INTEGER NOT NULL,
    "ReviewInterval" INTEGER NOT NULL,
    "TextEntryCorrect" INTEGER NOT NULL,
    "TotalAttempts" INTEGER NOT NULL,
    "UpdatedAt" TEXT NOT NULL,
    "UserDeclaredAt" TEXT NULL,
    "UserId" TEXT NOT NULL,
    "VerificationState" INTEGER NOT NULL,
    "VocabularyWordId" TEXT NOT NULL, "QuizProductionDemonstrations" INTEGER NOT NULL DEFAULT 0, "QuizRecognitionDemonstrations" INTEGER NOT NULL DEFAULT 0
);
CREATE UNIQUE INDEX "IX_VocabularyProgress_VocabularyWordId_UserId" ON "VocabularyProgress" ("VocabularyWordId", "UserId");

CREATE TABLE "VocabularyLearningContext" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_VocabularyLearningContext" PRIMARY KEY,
    "VocabularyProgressId" TEXT NOT NULL,
    "LearningResourceId" TEXT NULL,
    "Activity" TEXT NOT NULL,
    "InputMode" TEXT NOT NULL,
    "WasCorrect" INTEGER NOT NULL,
    "DifficultyScore" REAL NOT NULL,
    "ResponseTimeMs" INTEGER NOT NULL,
    "UserConfidence" REAL NULL,
    "ContextType" TEXT NULL,
    "UserInput" TEXT NULL,
    "ExpectedAnswer" TEXT NULL,
    "LearnedAt" TEXT NOT NULL,
    "CorrectAnswersInContext" INTEGER NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "UpdatedAt" TEXT NOT NULL
);
CREATE INDEX "IX_VocabularyLearningContext_LearningResourceId" ON "VocabularyLearningContext" ("LearningResourceId");
CREATE INDEX "IX_VocabularyLearningContext_VocabularyProgressId" ON "VocabularyLearningContext" ("VocabularyProgressId");

CREATE TABLE "VocabularyStageChange" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_VocabularyStageChange" PRIMARY KEY,
    "UserProfileId" TEXT NOT NULL,
    "VocabularyWordId" TEXT NOT NULL,
    "FromStage" TEXT NOT NULL,
    "ToStage" TEXT NOT NULL,
    "ChangedAt" TEXT NOT NULL
);
CREATE INDEX "IX_VocabularyStageChange_UserProfileId_ChangedAt" ON "VocabularyStageChange" ("UserProfileId", "ChangedAt");

CREATE TABLE "DailyPlan" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_DailyPlan" PRIMARY KEY,
    "UserProfileId" TEXT NOT NULL,
    "Date" TEXT NOT NULL,
    "GeneratedAtUtc" TEXT NOT NULL,
    "Strategy" TEXT NOT NULL,
    "RationaleFacts" TEXT NULL,
    "NarrativeFacts" TEXT NULL,
    "CreatedAt" TEXT NOT NULL,
    "UpdatedAt" TEXT NOT NULL
, "FocusVocabularyFacts" TEXT NULL, "Language" TEXT NULL);
CREATE UNIQUE INDEX "IX_DailyPlan_UserProfileId_Date_Language" ON "DailyPlan" ("UserProfileId", "Date", "Language");

CREATE TABLE "DailyPlanCompletion" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_DailyPlanCompletion_new" PRIMARY KEY,
    "UserProfileId" TEXT NOT NULL,
    "Date" TEXT NOT NULL,
    "PlanItemId" TEXT NOT NULL,
    "ActivityType" TEXT NOT NULL,
    "ResourceId" TEXT NULL,
    "SkillId" TEXT NULL,
    "IsCompleted" INTEGER NOT NULL,
    "CompletedAt" TEXT NULL,
    "MinutesSpent" INTEGER NOT NULL,
    "EstimatedMinutes" INTEGER NOT NULL,
    "Priority" INTEGER NOT NULL,
    "TitleKey" TEXT NOT NULL,
    "DescriptionKey" TEXT NOT NULL,
    "Rationale" TEXT NOT NULL,
    "NarrativeJson" TEXT NULL,
    "CreatedAt" TEXT NOT NULL,
    "UpdatedAt" TEXT NOT NULL
, "IsArchived" INTEGER NOT NULL DEFAULT 0, "Language" TEXT NULL);
CREATE UNIQUE INDEX "IX_DailyPlanCompletion_UserProfileId_Date_PlanItemId" ON "DailyPlanCompletion" ("UserProfileId", "Date", "PlanItemId") WHERE "IsArchived" = 0;

CREATE TABLE "ActivitySession" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_ActivitySession" PRIMARY KEY,
    "UserId" TEXT NOT NULL,
    "ActivityType" TEXT NOT NULL,
    "LaunchContextKey" TEXT NOT NULL,
    "StateJson" TEXT NOT NULL,
    "Status" TEXT NOT NULL,
    "StartedAt" TEXT NOT NULL,
    "UpdatedAt" TEXT NOT NULL,
    "CompletedAt" TEXT NULL
);
CREATE INDEX "IX_ActivitySession_UserId_ActivityType_Status" ON "ActivitySession" ("UserId", "ActivityType", "Status");
CREATE UNIQUE INDEX "IX_ActivitySession_UserId_LaunchContextKey" ON "ActivitySession" ("UserId", "ActivityType", "LaunchContextKey") WHERE "Status" = 'InProgress';

CREATE TABLE "ExampleSentence" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_ExampleSentence" PRIMARY KEY,
    "VocabularyWordId" TEXT NOT NULL,
    "LearningResourceId" TEXT NULL,
    "TargetSentence" TEXT NOT NULL,
    "NativeSentence" TEXT NULL,
    "AudioUri" TEXT NULL,
    "IsCore" INTEGER NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "UpdatedAt" TEXT NOT NULL,
    "Source" INTEGER NOT NULL DEFAULT 0,
    "Status" INTEGER NOT NULL DEFAULT 1,
    "Register" INTEGER NOT NULL DEFAULT 0,
    "DifficultyLevel" INTEGER NULL,
    "IsFlagged" INTEGER NOT NULL DEFAULT 0,
    "UserProfileId" TEXT NULL
);
CREATE INDEX "IX_ExampleSentence_LearningResourceId" ON "ExampleSentence" ("LearningResourceId");
CREATE INDEX "IX_ExampleSentence_UserProfileId" ON "ExampleSentence" ("UserProfileId");
CREATE INDEX "IX_ExampleSentence_VocabularyWordId" ON "ExampleSentence" ("VocabularyWordId");

CREATE TABLE "NumberMasteryProgress" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_NumberMasteryProgress" PRIMARY KEY,
    "UserProfileId" TEXT NOT NULL,
    "LanguageCode" TEXT NOT NULL,
    "ContextCode" TEXT NOT NULL,
    "CounterId" TEXT NULL,
    "System" TEXT NOT NULL,
    "Bucket" TEXT NOT NULL,
    "CorrectCount" INTEGER NOT NULL,
    "TotalCount" INTEGER NOT NULL,
    "MedianLatencyMs" INTEGER NOT NULL,
    "EaseFactor" REAL NOT NULL,
    "Interval" INTEGER NOT NULL,
    "Repetitions" INTEGER NOT NULL,
    "DueDate" TEXT NOT NULL,
    "LastReviewed" TEXT NULL
);
CREATE INDEX "IX_NumberMasteryProgress_UserProfileId" ON "NumberMasteryProgress" ("UserProfileId");
CREATE UNIQUE INDEX "IX_NumberMasteryProgress_UserProfileId_LanguageCode_ContextCod~" ON "NumberMasteryProgress" ("UserProfileId", "LanguageCode", "ContextCode", "CounterId", "System", "Bucket");

CREATE TABLE "SelfStudyRecent" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_SelfStudyRecent" PRIMARY KEY,
    "UserProfileId" TEXT NOT NULL,
    "Language" TEXT NOT NULL,
    "ResourceIds" TEXT NOT NULL,
    "SkillId" TEXT NULL,
    "LastStudiedAt" TEXT NOT NULL,
    "CreatedAt" TEXT NOT NULL
);
CREATE INDEX "IX_SelfStudyRecent_UserProfileId_LastStudiedAt" ON "SelfStudyRecent" ("UserProfileId", "LastStudiedAt");

CREATE TABLE "PhraseConstituent" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_PhraseConstituent" PRIMARY KEY,
    "PhraseWordId" TEXT NOT NULL,
    "ConstituentWordId" TEXT NULL,
    "CreatedAt" TEXT NOT NULL
);
CREATE INDEX "IX_PhraseConstituent_ConstituentWordId" ON "PhraseConstituent" ("ConstituentWordId");
CREATE INDEX "IX_PhraseConstituent_PhraseWordId" ON "PhraseConstituent" ("PhraseWordId");
CREATE UNIQUE INDEX "IX_PhraseConstituent_PhraseWordId_ConstituentWordId" ON "PhraseConstituent" ("PhraseWordId", "ConstituentWordId");

CREATE TABLE "StreamHistory" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_StreamHistory" PRIMARY KEY,
    "Phrase" TEXT NULL,
    "CreatedAt" TEXT NOT NULL,
    "UpdatedAt" TEXT NOT NULL,
    "Duration" REAL NOT NULL,
    "VoiceId" TEXT NULL,
    "AudioFilePath" TEXT NULL,
    "FileName" TEXT NULL,
    "Title" TEXT NULL,
    "Source" TEXT NULL,
    "SourceUrl" TEXT NULL,
    "UserProfileId" TEXT NULL
);
CREATE INDEX "IX_StreamHistory_UserProfileId_CreatedAt" ON "StreamHistory" ("UserProfileId", "CreatedAt");

-- Sync bookkeeping. The outbox holds this device's changes until the server answers them; the
-- state holds the pull position. TableName and RowId name the row a change is about (for an
-- answer: VocabularyProgress and the word's ID), so a pull leaves alone a row whose change is
-- still waiting to be sent. A row in _sync_provisional is a calculated row this device made
-- for itself offline (a word's progress after an answer); the next pull replaces it.
CREATE TABLE "_sync_outbox" (
    "Seq" INTEGER PRIMARY KEY AUTOINCREMENT,
    "ChangeId" TEXT NOT NULL UNIQUE,
    "OwnerId" TEXT NOT NULL,
    "Kind" TEXT NOT NULL,
    "TableName" TEXT NULL,
    "RowId" TEXT NULL,
    "Data" TEXT NOT NULL,
    "At" TEXT NOT NULL,
    "Attempts" INTEGER NOT NULL DEFAULT 0,
    "LastError" TEXT NULL
);
CREATE INDEX "IX__sync_outbox_Row" ON "_sync_outbox" ("TableName", "RowId");
CREATE TABLE "_sync_state" (
    "OwnerId" TEXT NOT NULL PRIMARY KEY,
    "Position" INTEGER NOT NULL,
    "Cursor" TEXT NULL,
    "PulledAt" TEXT NULL
);
CREATE TABLE "_sync_provisional" (
    "TableName" TEXT NOT NULL,
    "Id" TEXT NOT NULL,
    PRIMARY KEY ("TableName", "Id")
);
