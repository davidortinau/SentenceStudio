using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Issue 356: the store's rows that show a stored term (a phrase's parts on the word page, the
/// word search of a resource) show it without the white space it was stored with, on real
/// SQLite, for the owner only; the stored word is not changed by being read.
/// </summary>
public sealed class NativeVocabularyStoreShownTermTests
{
    private const string UserA = NativeSliceFixture.UserA;
    private const string UserB = NativeSliceFixture.UserB;
    private const string StoredTarget = " 죽다\n";
    private const string StoredNative = "  to die\n";

    [Fact]
    public async Task PhraseParts_ATermStoredWithWhiteSpace_IsShownWithoutIt()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(UserA);
        await fixture.SeedAsync(UserB);
        var phraseId = fixture.WordId(UserA, 0);
        var partId = fixture.WordId(UserA, 1);
        await StoreWithWhiteSpaceAsync(fixture, partId);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var phrase = await db.VocabularyWords.SingleAsync(item => item.Id == phraseId);
            phrase.LexicalUnitType = LexicalUnitType.Phrase;
            db.PhraseConstituents.Add(new PhraseConstituent
            {
                PhraseWordId = phraseId, ConstituentWordId = partId
            });
            // Another learner's word as a part is not shown at all.
            db.PhraseConstituents.Add(new PhraseConstituent
            {
                PhraseWordId = phraseId, ConstituentWordId = fixture.WordId(UserB, 1)
            });
            await db.SaveChangesAsync();
        }
        fixture.Activate(UserA);
        var store = fixture.Provider.GetRequiredService<INativeResourceStore>();

        var detail = (await store.GetOwnedVocabularyAsync(UserA, phraseId, default))!;

        var part = Assert.Single(detail.Constituents);
        Assert.Equal(partId, part.Id);
        Assert.Equal("죽다", part.TargetTerm);
        Assert.Equal("to die", part.NativeTerm);
        await AssertStoredUnchangedAsync(fixture, partId);
    }

    [Fact]
    public async Task ResourceWordSearch_ATermStoredWithWhiteSpace_IsShownWithoutIt()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(UserA);
        await fixture.SeedAsync(UserB);
        // The search offers the owner's words that are not in the resource yet.
        const string ownId = "padded-own";
        const string foreignId = "padded-foreign";
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            foreach (var (id, owner) in new[] { (ownId, UserA), (foreignId, UserB) })
                db.VocabularyWords.Add(new VocabularyWord
                {
                    Id = id, UserProfileId = owner,
                    TargetLanguageTerm = "죽다", NativeLanguageTerm = "to die",
                    Language = "Korean", LexicalUnitType = LexicalUnitType.Word,
                    CreatedAt = new DateTime(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc),
                    UpdatedAt = new DateTime(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc)
                });
            await db.SaveChangesAsync();
            // The white space is written past SaveChanges, which trims a term it writes
            // (issue 357): these are rows from before that.
            foreach (var id in new[] { ownId, foreignId })
                await NativeSliceFixture.StoreTermsPastTheSaveAsync(db, id, StoredTarget, StoredNative);
        }
        fixture.Activate(UserA);
        var store = fixture.Provider.GetRequiredService<INativeResourceStore>();

        var rows = await store.SearchVocabularyAsync(
            UserA, fixture.ResourceId(UserA), "Korean", "죽다", default);

        var row = Assert.Single(rows);
        Assert.Equal(ownId, row.Id);
        Assert.Equal("죽다", row.TargetTerm);
        Assert.Equal("to die", row.NativeTerm);
        // The same search by the meaning finds the same one word of the owner's.
        var byMeaning = Assert.Single(await store.SearchVocabularyAsync(
            UserA, fixture.ResourceId(UserA), "Korean", "to die", default));
        Assert.Equal(ownId, byMeaning.Id);
        Assert.Equal("to die", byMeaning.NativeTerm);
        await AssertStoredUnchangedAsync(fixture, ownId);
    }

    private static async Task StoreWithWhiteSpaceAsync(NativeSliceFixture fixture, string wordId)
    {
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await NativeSliceFixture.StoreTermsPastTheSaveAsync(db, wordId, StoredTarget, StoredNative);
    }

    private static async Task AssertStoredUnchangedAsync(NativeSliceFixture fixture, string wordId)
    {
        using var scope = fixture.Scope();
        var stored = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .VocabularyWords.AsNoTracking().SingleAsync(item => item.Id == wordId);
        Assert.Equal(StoredTarget, stored.TargetLanguageTerm);
        Assert.Equal(StoredNative, stored.NativeLanguageTerm);
    }
}
