using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Native;
using SentenceStudio.Native.iOS.Features.Activities;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

// Issue 356, the activity screens: a scratch SQLite database with one learner, one resource and
// four of its words, stored with the white space a term can be stored with (padded) or without
// it, and the services an activity's presenter reads them through. A case adds its presenter
// and what stands in for the network (register) and any rows of its own (seed), opens the real
// screen on it and draws what the screen renders. Nothing here trims a term the presenter is
// given: Stored only decides how the word is written to the database.
sealed class Issue356Scratch : IDisposable
{
    public const string Owner = "view-test-owner";
    public const string ResourceId = "view-test-resource";

    private readonly string _directory;

    private Issue356Scratch(ServiceProvider services, string directory) =>
        (Services, _directory) = (services, directory);

    public ServiceProvider Services { get; }

    public static Issue356Scratch Open(bool padded, Action<IServiceCollection>? register = null,
        Action<ApplicationDbContext, Func<string, string>>? seed = null)
    {
        (string Target, string Native)[] terms =
            [("죽다\n", " to die\n"), (" 부엌", " kitchen"), ("장마", "rainy season"), ("많이\r\n", "many\r\n")];
        string Stored(string term) => padded ? term : term.Trim();
        var directory = Path.Combine(Path.GetTempPath(), "sentencestudio-view-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var preferences = new ScratchViewPreferences();
        var userScope = new DeviceUserScopeProvider();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<ApplicationDbContext>(options => options
            .UseSqlite($"Data Source={Path.Combine(directory, "words.sqlite")};Pooling=False"));
        services.AddSingleton(preferences);
        services.AddSingleton<IPreferencesService>(preferences);
        services.AddSingleton<IFileSystemService>(new ScratchViewFiles(directory));
        services.AddSingleton(userScope);
        services.AddSingleton<IUserScopeProvider>(userScope);
        services.AddSingleton<LearningResourceRepository>();
        services.AddSingleton<VocabularyProgressRepository>();
        services.AddSingleton<VocabularyLearningContextRepository>();
        services.AddSingleton<VocabularyProgressService>();
        services.AddSingleton<IVocabularyProgressService>(sp =>
            sp.GetRequiredService<VocabularyProgressService>());
        // As NativeSliceRegistration makes it: a write marks the owner's data as waiting to sync.
        services.AddSingleton(new NativePendingWrites().UsePersistentStore(preferences));
        register?.Invoke(services);
        var provider = services.BuildServiceProvider();
        try
        {
            var day = new DateTime(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc);
            using (var scope = provider.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                db.Database.EnsureCreated();
                db.UserProfiles.Add(new UserProfile
                {
                    Id = Owner, Name = Owner, Email = "view-test@example.invalid",
                    NativeLanguage = "English", TargetLanguage = "Korean", CreatedAt = day
                });
                db.LearningResources.Add(new LearningResource
                {
                    Id = ResourceId, UserProfileId = Owner, Language = "Korean",
                    MediaType = "Vocabulary List", Title = "Story", CreatedAt = day
                });
                for (var index = 0; index < terms.Length; index++)
                {
                    db.VocabularyWords.Add(new VocabularyWord
                    {
                        Id = $"w-{index}", UserProfileId = Owner, Language = "Korean",
                        LexicalUnitType = LexicalUnitType.Word,
                        TargetLanguageTerm = Stored(terms[index].Target),
                        NativeLanguageTerm = Stored(terms[index].Native),
                        CreatedAt = day, UpdatedAt = day
                    });
                    db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping
                    {
                        Id = $"map-w-{index}", ResourceId = ResourceId, VocabularyWordId = $"w-{index}"
                    });
                }
                seed?.Invoke(db, Stored);
                SaveAsWritten(db);
            }
            preferences.Set(UserProfileRepository.ActiveProfileIdKey, Owner);
            userScope.SetActiveUser(Owner);
            return new Issue356Scratch(provider, directory);
        }
        catch
        {
            provider.Dispose();
            Directory.Delete(directory, recursive: true);
            throw;
        }
    }

    // Issue 500: saves what a case added, and then writes each new word's two terms as the case
    // gave them. Since issue 357 a save trims the terms of a word it writes
    // (ApplicationDbContext.VocabularyOwnership.cs), so a word a case meant to store with white
    // space was stored clean, and every issue 356 case that reads its words from the
    // VocabularyWords rows was given clean words both times: the ones that check what is stored
    // failed, and the others compared a clean word with itself. The Flashcards case was not one
    // of them. Its cards are the preview words of the stored plan, which Issue356FlashcardCases
    // writes into DailyPlan.NarrativeFacts as JSON; the save's hook does not touch that, so the
    // case drew terms with white space all along and this method changes nothing it draws. A row
    // can still hold white space (that save leaves a row it does not write as it is), and such
    // a row is what the other cases draw. ExecuteUpdate is one UPDATE that the save's hook does not
    // see. The read after it is what keeps this true: if the terms ever stop being stored as
    // written, the case fails here and says so.
    public static void SaveAsWritten(ApplicationDbContext db)
    {
        var written = db.ChangeTracker.Entries<VocabularyWord>()
            .Where(entry => entry.State == EntityState.Added)
            .Select(entry => (entry.Entity.Id, Target: entry.Entity.TargetLanguageTerm, Native: entry.Entity.NativeLanguageTerm))
            .ToList();
        db.SaveChanges();
        foreach (var (id, target, native) in written)
        {
            db.VocabularyWords.Where(word => word.Id == id).ExecuteUpdate(set => set
                .SetProperty(word => word.TargetLanguageTerm, target)
                .SetProperty(word => word.NativeLanguageTerm, native));
            var stored = db.VocabularyWords.AsNoTracking().Single(word => word.Id == id);
            if (stored.TargetLanguageTerm != target || stored.NativeLanguageTerm != native)
                throw new Exception($"The scratch database does not hold the word {id} as this case wrote it: its terms are {stored.TargetLanguageTerm?.Length} and {stored.NativeLanguageTerm?.Length} characters, not the {target?.Length} and {native?.Length} written.");
        }
    }

    // What a screen asks of the app: these services, the text key as its own text, and nothing
    // to navigate to or redraw.
    public ActivityScreenHost Host() =>
        new(Services, key => key, () => { }, _ => { }, () => { }, null, CancellationToken.None);

    // Off the main thread: this program's cases run on it, and a read must not wait on it.
    public static T Wait<T>(Func<Task<T>> work) => Task.Run(work).GetAwaiter().GetResult();

    public static void Wait(Func<Task> work) => Task.Run(work).GetAwaiter().GetResult();

    public void Dispose()
    {
        Services.Dispose();
        Directory.Delete(_directory, recursive: true);
    }
}
