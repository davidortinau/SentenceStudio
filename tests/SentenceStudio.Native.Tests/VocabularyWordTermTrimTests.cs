using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests;

// Issue 357: a word's two terms are stored trimmed, whichever path saves them. A term stored with
// a line break after it or a space before it is drawn that way by the native quiz (issue 328).
// Every path writes through ApplicationDbContext, so the tests save through it and read the row
// back from a fresh context.
public sealed class VocabularyWordTermTrimTests
{
    private const string Untidy = " \t먹다 \r\n";
    private const string UntidyMeaning = "\n to eat \r\n";

    [Fact]
    public async Task NewWord_IsStoredWithBothTermsTrimmed()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 0);
        using (var scope = fixture.Scope())
        {
            var db = Db(scope);
            db.VocabularyWords.Add(new VocabularyWord
            {
                Id = "untidy-new", UserProfileId = NativeSliceFixture.UserA,
                TargetLanguageTerm = Untidy, NativeLanguageTerm = UntidyMeaning
            });
            await db.SaveChangesAsync();
        }

        var stored = await StoredAsync(fixture, "untidy-new");
        Assert.Equal("먹다", stored.TargetLanguageTerm);
        Assert.Equal("to eat", stored.NativeLanguageTerm);
    }

    [Fact]
    public async Task NewWord_SavedSynchronously_IsStoredWithBothTermsTrimmed()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 0);
        using (var scope = fixture.Scope())
        {
            var db = Db(scope);
            db.VocabularyWords.Add(new VocabularyWord
            {
                Id = "untidy-sync", UserProfileId = NativeSliceFixture.UserA,
                TargetLanguageTerm = Untidy, NativeLanguageTerm = UntidyMeaning
            });
            db.SaveChanges();
        }

        var stored = await StoredAsync(fixture, "untidy-sync");
        Assert.Equal("먹다", stored.TargetLanguageTerm);
        Assert.Equal("to eat", stored.NativeLanguageTerm);
    }

    /// <summary>
    /// The repository's term update stored its arguments as given (the web vocabulary page's
    /// swap of a word's two terms goes through it).
    /// </summary>
    [Fact]
    public async Task RepositoryTermUpdate_StoresBothTermsTrimmed()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 1);
        var id = fixture.WordId(NativeSliceFixture.UserA, 0);
        var repository = fixture.Provider.GetRequiredService<LearningResourceRepository>();

        var result = await repository.UpdateVocabularyWordTermsAsync(
            id, Untidy, UntidyMeaning, NativeSliceFixture.UserA);

        Assert.Equal(VocabularyWordTermsUpdateResult.Updated, result);
        var stored = await StoredAsync(fixture, id);
        Assert.Equal("먹다", stored.TargetLanguageTerm);
        Assert.Equal("to eat", stored.NativeLanguageTerm);
    }

    /// <summary>Mirrors callers that Update() a word object built outside the context.</summary>
    [Fact]
    public async Task DetachedUpdate_StoresBothTermsTrimmed()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 1);
        var id = fixture.WordId(NativeSliceFixture.UserA, 0);
        using (var scope = fixture.Scope())
        {
            var db = Db(scope);
            db.VocabularyWords.Update(new VocabularyWord
            {
                Id = id, UserProfileId = NativeSliceFixture.UserA,
                TargetLanguageTerm = Untidy, NativeLanguageTerm = UntidyMeaning, Language = "Korean"
            });
            await db.SaveChangesAsync();
        }

        var stored = await StoredAsync(fixture, id);
        Assert.Equal("먹다", stored.TargetLanguageTerm);
        Assert.Equal("to eat", stored.NativeLanguageTerm);
    }

    /// <summary>
    /// White space inside a term is the learner's ("to eat"), and a term with no white space
    /// around it, an empty one and a missing one are stored as given.
    /// </summary>
    [Fact]
    public async Task InnerWhiteSpace_EmptyAndMissingTerms_AreStoredAsGiven()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 0);
        using (var scope = fixture.Scope())
        {
            var db = Db(scope);
            db.VocabularyWords.AddRange(
                new VocabularyWord { Id = "inner", UserProfileId = NativeSliceFixture.UserA,
                    TargetLanguageTerm = "밥을 먹다", NativeLanguageTerm = "to eat  a meal" },
                new VocabularyWord { Id = "blank", UserProfileId = NativeSliceFixture.UserA,
                    TargetLanguageTerm = "물", NativeLanguageTerm = "" },
                new VocabularyWord { Id = "missing", UserProfileId = NativeSliceFixture.UserA,
                    TargetLanguageTerm = "집", NativeLanguageTerm = null });
            await db.SaveChangesAsync();
        }

        var inner = await StoredAsync(fixture, "inner");
        Assert.Equal("밥을 먹다", inner.TargetLanguageTerm);
        Assert.Equal("to eat  a meal", inner.NativeLanguageTerm);
        Assert.Equal("", (await StoredAsync(fixture, "blank")).NativeLanguageTerm);
        Assert.Null((await StoredAsync(fixture, "missing")).NativeLanguageTerm);
    }

    /// <summary>
    /// No change to stored rows (issue 357): a save that writes something else on a word stored
    /// untrimmed before this change leaves its terms as they are. Cleaning them is the Captain's.
    /// </summary>
    [Fact]
    public async Task SaveThatDoesNotWriteATerm_LeavesAStoredUntrimmedTermAsItIs()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 1);
        var id = fixture.WordId(NativeSliceFixture.UserA, 0);
        using (var scope = fixture.Scope())
        {
            // As a row stored before this change: written past the save hook.
            await Db(scope).VocabularyWords.Where(word => word.Id == id).ExecuteUpdateAsync(set => set
                .SetProperty(word => word.TargetLanguageTerm, Untidy)
                .SetProperty(word => word.NativeLanguageTerm, UntidyMeaning));
        }

        using (var scope = fixture.Scope())
        {
            var db = Db(scope);
            var word = await db.VocabularyWords.SingleAsync(candidate => candidate.Id == id);
            word.Tags = "food";
            await db.SaveChangesAsync();
        }

        var stored = await StoredAsync(fixture, id);
        Assert.Equal("food", stored.Tags);
        Assert.Equal(Untidy, stored.TargetLanguageTerm);
        Assert.Equal(UntidyMeaning, stored.NativeLanguageTerm);
    }

    /// <summary>
    /// The pasted or uploaded list (web "add resource" and "edit resource", native import): a
    /// Windows file ends each line in a carriage return, and "a, b" has a space before b.
    /// </summary>
    [Theory]
    [InlineData("먹다, to eat\r\n부엌, kitchen\r\n", "comma")]
    [InlineData(" 먹다 \t to eat \r\n부엌\tkitchen\r", "tab")]
    public void PastedList_GivesEachTermTrimmed(string list, string delimiter)
    {
        var words = VocabularyWord.ParseVocabularyWords(list, delimiter);

        Assert.Equal(2, words.Count);
        Assert.Equal("먹다", words[0].TargetLanguageTerm);
        Assert.Equal("to eat", words[0].NativeLanguageTerm);
        Assert.Equal("부엌", words[1].TargetLanguageTerm);
        Assert.Equal("kitchen", words[1].NativeLanguageTerm);
    }

    private static ApplicationDbContext Db(IServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

    private static async Task<VocabularyWord> StoredAsync(NativeSliceFixture fixture, string wordId)
    {
        using var scope = fixture.Scope();
        return await Db(scope).VocabularyWords.AsNoTracking().SingleAsync(word => word.Id == wordId);
    }
}
