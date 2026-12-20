-- The device database, version 2 (docs/nativeaot-phase2-plan.md, batch 0).
-- The 16 synced tables version 1 left out, as the EF-built SQLite database had them on
-- 2026-12-18, without foreign keys (as in version 1).

CREATE TABLE "UserActivity" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_UserActivity_new" PRIMARY KEY,
    "Activity" TEXT NULL,
    "Input" TEXT NULL,
    "Fluency" REAL NOT NULL,
    "Accuracy" REAL NOT NULL,
    "UserProfileId" TEXT NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "UpdatedAt" TEXT NOT NULL
);

CREATE TABLE "NumberAttempt" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_NumberAttempt" PRIMARY KEY,
    "UserProfileId" TEXT NOT NULL,
    "LanguageCode" TEXT NOT NULL,
    "ContextCode" TEXT NOT NULL,
    "SubModeCode" TEXT NOT NULL,
    "CounterId" TEXT NULL,
    "System" TEXT NOT NULL,
    "Bucket" TEXT NOT NULL,
    "PromptValue" TEXT NOT NULL,
    "ExpectedAnswer" TEXT NOT NULL,
    "UserAnswer" TEXT NULL,
    "IsCorrect" INTEGER NOT NULL,
    "ErrorClass" TEXT NULL,
    "LatencyMs" INTEGER NOT NULL,
    "AttemptedAt" TEXT NOT NULL
);
CREATE INDEX "IX_NumberAttempt_UserProfileId" ON "NumberAttempt" ("UserProfileId");

CREATE TABLE "WordAssociationScore" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_WordAssociationScore" PRIMARY KEY,
    "UserProfileId" TEXT NOT NULL,
    "RoundScore" INTEGER NOT NULL,
    "TotalClues" INTEGER NOT NULL,
    "WordCount" INTEGER NOT NULL,
    "WordIds" TEXT NULL,
    "CreatedAt" TEXT NOT NULL,
    "UpdatedAt" TEXT NOT NULL
);

CREATE TABLE "MinimalPair" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_MinimalPair" PRIMARY KEY,
    "UserId" TEXT NOT NULL,
    "VocabularyWordAId" TEXT NOT NULL,
    "VocabularyWordBId" TEXT NOT NULL,
    "ContrastLabel" TEXT NULL,
    "CreatedAt" TEXT NOT NULL,
    "UpdatedAt" TEXT NOT NULL
);
CREATE UNIQUE INDEX "IX_MinimalPair_UserId_VocabularyWordAId_VocabularyWordBId" ON "MinimalPair" ("UserId", "VocabularyWordAId", "VocabularyWordBId");
CREATE INDEX "IX_MinimalPair_VocabularyWordAId" ON "MinimalPair" ("VocabularyWordAId");
CREATE INDEX "IX_MinimalPair_VocabularyWordBId" ON "MinimalPair" ("VocabularyWordBId");

CREATE TABLE "MinimalPairSession" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_MinimalPairSession" PRIMARY KEY,
    "UserId" TEXT NOT NULL,
    "Mode" TEXT NOT NULL,
    "PlannedTrialCount" INTEGER NULL,
    "StartedAt" TEXT NOT NULL,
    "EndedAt" TEXT NULL,
    "CreatedAt" TEXT NOT NULL,
    "UpdatedAt" TEXT NOT NULL
);

CREATE TABLE "MinimalPairAttempt" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_MinimalPairAttempt" PRIMARY KEY,
    "UserId" TEXT NOT NULL,
    "SessionId" TEXT NOT NULL,
    "PairId" TEXT NOT NULL,
    "PromptWordId" TEXT NOT NULL,
    "SelectedWordId" TEXT NOT NULL,
    "IsCorrect" INTEGER NOT NULL,
    "SequenceNumber" INTEGER NOT NULL,
    "CreatedAt" TEXT NOT NULL
);
CREATE INDEX "IX_MinimalPairAttempt_PairId_CreatedAt" ON "MinimalPairAttempt" ("PairId", "CreatedAt");
CREATE INDEX "IX_MinimalPairAttempt_PromptWordId" ON "MinimalPairAttempt" ("PromptWordId");
CREATE INDEX "IX_MinimalPairAttempt_SelectedWordId" ON "MinimalPairAttempt" ("SelectedWordId");
CREATE INDEX "IX_MinimalPairAttempt_SessionId_SequenceNumber" ON "MinimalPairAttempt" ("SessionId", "SequenceNumber");

CREATE TABLE "DiaryEntry" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_DiaryEntry" PRIMARY KEY,
    "UserProfileId" TEXT NOT NULL,
    "EntryDate" TEXT NOT NULL,
    "Language" TEXT NULL,
    "PromptText" TEXT NULL,
    "PromptHint" TEXT NULL,
    "Content" TEXT NOT NULL,
    "WordCount" INTEGER NOT NULL,
    "WordGoal" INTEGER NOT NULL,
    "FeedbackRecommended" TEXT NULL,
    "FeedbackNotes" TEXT NULL,
    "FeedbackStrengths" TEXT NULL,
    "FeedbackAt" TEXT NULL,
    "CreatedAt" TEXT NOT NULL,
    "UpdatedAt" TEXT NOT NULL
);
CREATE UNIQUE INDEX "IX_DiaryEntry_UserProfileId_EntryDate_Language" ON "DiaryEntry" ("UserProfileId", "EntryDate", "Language");

CREATE TABLE "VocabularyLookup" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_VocabularyLookup" PRIMARY KEY,
    "UserProfileId" TEXT NOT NULL,
    "Text" TEXT NOT NULL,
    "Translation" TEXT NOT NULL,
    "Language" TEXT NOT NULL,
    "Direction" TEXT NOT NULL,
    "Activity" TEXT NOT NULL,
    "ResourceId" TEXT NULL,
    "FirstLookedUpAt" TEXT NOT NULL,
    "LastLookedUpAt" TEXT NOT NULL
);
CREATE INDEX "IX_VocabularyLookup_UserProfileId_LastLookedUpAt" ON "VocabularyLookup" ("UserProfileId", "LastLookedUpAt");

CREATE TABLE "SceneImage" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_SceneImage" PRIMARY KEY,
    "Url" TEXT NULL,
    "Description" TEXT NULL,
    "IsSelected" INTEGER NOT NULL,
    "UserProfileId" TEXT NULL
);
CREATE INDEX "IX_SceneImage_UserProfileId" ON "SceneImage" ("UserProfileId");

CREATE TABLE "Conversation" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_Conversation" PRIMARY KEY,
    "CreatedAt" TEXT NOT NULL,
    "Language" TEXT NOT NULL,
    "ScenarioId" TEXT NULL,
    "UserProfileId" TEXT NULL
);
CREATE INDEX "IX_Conversation_ScenarioId" ON "Conversation" ("ScenarioId");
CREATE INDEX "IX_Conversation_UserProfileId" ON "Conversation" ("UserProfileId");
CREATE INDEX "IX_Conversation_UserProfileId_CreatedAt" ON "Conversation" ("UserProfileId", "CreatedAt");

CREATE TABLE "ConversationChunk" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_ConversationChunk" PRIMARY KEY,
    "SentTime" TEXT NOT NULL,
    "Author" TEXT NULL,
    "ConversationId" TEXT NOT NULL,
    "Role" INTEGER NOT NULL,
    "GrammarCorrectionsJson" TEXT NULL,
    "Text" TEXT NULL,
    "Comprehension" REAL NOT NULL,
    "ComprehensionNotes" TEXT NULL, "UserProfileId" TEXT NULL
);
CREATE INDEX "IX_ConversationChunk_ConversationId" ON "ConversationChunk" ("ConversationId");
CREATE INDEX "IX_ConversationChunk_UserProfileId" ON "ConversationChunk" ("UserProfileId");
CREATE INDEX "IX_ConversationChunk_UserProfileId_ConversationId" ON "ConversationChunk" ("UserProfileId", "ConversationId");

CREATE TABLE "ConversationMemoryState" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_ConversationMemoryState" PRIMARY KEY,
    "UserProfileId" TEXT NOT NULL DEFAULT '',
    "ConversationId" TEXT NOT NULL,
    "SerializedState" TEXT NOT NULL,
    "ConversationSummary" TEXT NULL,
    "DiscussedVocabulary" TEXT NULL,
    "DetectedProficiencyLevel" TEXT NULL,
    "CreatedAt" TEXT NOT NULL,
    "UpdatedAt" TEXT NOT NULL
);
CREATE UNIQUE INDEX "IX_ConversationMemoryState_ConversationId" ON "ConversationMemoryState" ("ConversationId");
CREATE INDEX "IX_ConversationMemoryState_UserProfileId" ON "ConversationMemoryState" ("UserProfileId");

CREATE TABLE "ConversationScenario" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_ConversationScenario" PRIMARY KEY,
    "Name" TEXT NOT NULL,
    "NameKorean" TEXT NULL,
    "PersonaName" TEXT NOT NULL,
    "PersonaDescription" TEXT NOT NULL,
    "SituationDescription" TEXT NOT NULL,
    "ConversationType" INTEGER NOT NULL,
    "QuestionBank" TEXT NULL,
    "IsPredefined" INTEGER NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "UpdatedAt" TEXT NOT NULL,
    "UserProfileId" TEXT NULL
);
CREATE INDEX "IX_ConversationScenario_UserProfileId" ON "ConversationScenario" ("UserProfileId");

CREATE TABLE "MonitoredChannel" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_MonitoredChannel" PRIMARY KEY,
    "UserProfileId" TEXT NULL,
    "LastCheckedAt" TEXT NULL,
    "CreatedAt" TEXT NOT NULL,
    "UpdatedAt" TEXT NOT NULL,
    "ChannelUrl" TEXT NULL,
    "ChannelName" TEXT NULL,
    "ChannelHandle" TEXT NULL,
    "YouTubeChannelId" TEXT NULL,
    "IsActive" INTEGER NOT NULL,
    "CheckIntervalHours" INTEGER NOT NULL,
    "Language" TEXT NULL
);
CREATE INDEX "IX_MonitoredChannel_IsActive_LastCheckedAt" ON "MonitoredChannel" ("IsActive", "LastCheckedAt");

CREATE TABLE "VideoImport" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_VideoImport" PRIMARY KEY,
    "UserProfileId" TEXT NULL,
    "MonitoredChannelId" TEXT NULL,
    "LearningResourceId" TEXT NULL,
    "CreatedAt" TEXT NOT NULL,
    "CompletedAt" TEXT NULL,
    "VideoId" TEXT NULL,
    "VideoTitle" TEXT NULL,
    "VideoUrl" TEXT NULL,
    "Status" INTEGER NOT NULL,
    "ErrorMessage" TEXT NULL,
    "RawTranscript" TEXT NULL,
    "CleanedTranscript" TEXT NULL,
    "Language" TEXT NULL
);
CREATE INDEX "IX_VideoImport_LearningResourceId" ON "VideoImport" ("LearningResourceId");
CREATE INDEX "IX_VideoImport_MonitoredChannelId" ON "VideoImport" ("MonitoredChannelId");
CREATE INDEX "IX_VideoImport_VideoId" ON "VideoImport" ("VideoId");

CREATE TABLE "VocabularyDuplicateDecision" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_VocabularyDuplicateDecision" PRIMARY KEY,
    "UserProfileId" TEXT NOT NULL,
    "TermKey" TEXT NOT NULL,
    "Kind" TEXT NOT NULL,
    "CopyIds" TEXT NOT NULL,
    "KeeperId" TEXT NULL,
    "DecidedBy" TEXT NOT NULL,
    "Reason" TEXT NULL,
    "Before" TEXT NULL,
    "DecidedAt" TEXT NOT NULL,
    "UndoneAt" TEXT NULL
);
CREATE INDEX "IX_VocabularyDuplicateDecision_UserProfileId_TermKey" ON "VocabularyDuplicateDecision" ("UserProfileId", "TermKey");

-- Until now a pull moved its position past rows of these tables without keeping them. Each table
-- listed here is copied in full on the next sync (DeviceSyncClient), then its row is removed.
-- A device that has never pulled takes everything in its first full copy and clears the list.
CREATE TABLE "_sync_catchup" (
    "TableName" TEXT NOT NULL PRIMARY KEY,
    "Cursor" TEXT NULL
);
INSERT INTO "_sync_catchup" ("TableName") VALUES
    ('UserActivity'), ('NumberAttempt'), ('WordAssociationScore'), ('MinimalPair'),
    ('MinimalPairSession'), ('MinimalPairAttempt'), ('DiaryEntry'), ('VocabularyLookup'),
    ('SceneImage'), ('Conversation'), ('ConversationChunk'), ('ConversationMemoryState'),
    ('ConversationScenario'), ('MonitoredChannel'), ('VideoImport'), ('VocabularyDuplicateDecision');
