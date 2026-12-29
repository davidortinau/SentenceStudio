-- Daily Review (docs/daily-review-plan.md): the words it brings back and the answers given in it.
-- Both sync; an updated app copies just these two tables once ("_sync_catchup").

CREATE TABLE "DailyReviewWord" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_DailyReviewWord" PRIMARY KEY,
    "UserProfileId" TEXT NOT NULL,
    "VocabularyWordId" TEXT NOT NULL,
    "Language" TEXT NOT NULL,
    "SourceDay" TEXT NOT NULL,
    "PickedOn" TEXT NOT NULL,
    "VisitsDone" INTEGER NOT NULL,
    "NextVisitOn" TEXT NOT NULL,
    "MissedStep" TEXT NULL,
    "CompletedAt" TEXT NULL,
    "CreatedAt" TEXT NOT NULL,
    "UpdatedAt" TEXT NOT NULL
);
CREATE INDEX "IX_DailyReviewWord_UserProfileId_NextVisitOn" ON "DailyReviewWord" ("UserProfileId", "NextVisitOn");

CREATE TABLE "DailyReviewAnswer" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_DailyReviewAnswer" PRIMARY KEY,
    "UserProfileId" TEXT NOT NULL,
    "VocabularyWordId" TEXT NOT NULL,
    "DailyReviewWordId" TEXT NULL,
    "SessionDay" TEXT NOT NULL,
    "Kind" TEXT NOT NULL,
    "Step" TEXT NOT NULL,
    "Prompt" TEXT NOT NULL,
    "ExpectedAnswer" TEXT NOT NULL,
    "UserInput" TEXT NULL,
    "WasCorrect" INTEGER NULL,
    "ResponseTimeMs" INTEGER NOT NULL,
    "AnsweredAt" TEXT NOT NULL
);
CREATE INDEX "IX_DailyReviewAnswer_UserProfileId_VocabularyWordId" ON "DailyReviewAnswer" ("UserProfileId", "VocabularyWordId");

INSERT INTO "_sync_catchup" ("TableName") VALUES ('DailyReviewWord'), ('DailyReviewAnswer');
