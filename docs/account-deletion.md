# Deleting an account

`DELETE /api/auth/account` (`AuthEndpoints.DeleteAccount`) is the one path every client uses. The owner is the signed-in caller's profile, read on the server.

1. **Everything in the database**, in one transaction (`CoachDataDeletionService`): Sam's data, the learner's conversations, and by
   `LearnerDataDeletionContributor` everything they studied with and did. A second pass has to find nothing, or all of it is rolled back.
2. **Feedback records.** The public issues on GitHub stay.
3. **Photos** of Describe a Scene, which are files and so go once the rows are committed. A retry finds those that are left.
4. **The profile**, what was noted about it for the learner's devices, and the sign-in account with its tokens.

What is the learner's comes from the model (`LearnerDataErasure.Tables`): a table added later that has a `UserProfileId` or `UserId` is covered without being listed.
`LearnerDataErasurePostgresTests` fills every table for two learners on the real schema, deletes one, and then looks for their ID in every text column of the database.

- **Another learner's data stays.** A word of the deleted learner that somebody else's progress, sentences, pairs or resources use is kept without an owner.
  Deleting it would take their rows with it.
- **The change log for devices** is written by triggers that wait for the end of the transaction. They are asked to write at once
  (`SET CONSTRAINTS ALL IMMEDIATE`), and the log is then emptied.
- **Nothing is saved for an account that is gone.** An access token stays valid until it expires, so before any request that can save something
  the API looks whether the account exists (`AccountExistsMiddleware`) and otherwise refuses it like an expired token: the app signs out. It asks for the
  sign-in account, as some saves make a missing profile. Pages open in a browser and imports that were running save to the database themselves, so the API, the
  web app and the workers also refuse new rows for a learner without a profile (`OwnerExistsInterceptor`).

Not removed: tables that name no owner (`Story`, `Challenge`, `GradeResponse`, `VocabularyList`), the speech clip cache, which is shared and named by a hash of the text,
the administrators' audit entries, and the copy on the learner's devices until the app is deleted there.

Accounts deleted before this kept their learning data on the server without a profile. Removing those rows is a separate step that needs approval.
