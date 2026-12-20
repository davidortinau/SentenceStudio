-- Conversations used to stay on the device: their rows were never queued for the server, and a
-- message sent in one of them now would be refused (its conversation unknown there). Each table
-- listed here is queued once (DeviceSyncBackfill, after the next pull), in "Ordinal" order so
-- conversations go before their messages: the conversations up to "Until" (the largest rowid
-- now), then every message of those conversations, one sent after the upgrade included. "After"
-- is the last rowid queued, so a sync stopped halfway goes on where it stopped.
CREATE TABLE "_sync_backfill" (
    "TableName" TEXT NOT NULL PRIMARY KEY,
    "Ordinal" INTEGER NOT NULL,
    "After" INTEGER NOT NULL DEFAULT 0,
    "Until" INTEGER NOT NULL
);
INSERT INTO "_sync_backfill" ("TableName", "Ordinal", "Until")
SELECT 'Conversation', 1, (SELECT MAX(rowid) FROM "Conversation") WHERE EXISTS (SELECT 1 FROM "Conversation");
INSERT INTO "_sync_backfill" ("TableName", "Ordinal", "Until")
SELECT 'ConversationChunk', 2, (SELECT MAX(rowid) FROM "Conversation") WHERE EXISTS (SELECT 1 FROM "Conversation");
