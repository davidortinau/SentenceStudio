-- Where a resource is from, as the learner chose it (docs/moeum.md, "Milestone 3"). Earlier pulls
-- left the column out, so an updated app copies the resources once more ("_sync_catchup").

ALTER TABLE "LearningResource" ADD COLUMN "SourceKind" TEXT NULL;

INSERT OR IGNORE INTO "_sync_catchup" ("TableName") VALUES ('LearningResource');
