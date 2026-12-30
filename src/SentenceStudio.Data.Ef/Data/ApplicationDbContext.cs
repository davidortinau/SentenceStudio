#if !IOS && !ANDROID && !MACCATALYST && !MACOS
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
#endif
using System;
using Microsoft.EntityFrameworkCore;
using SentenceStudio.Data.AppOperations;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Models.Numbers;

namespace SentenceStudio.Data;

#if IOS || ANDROID || MACCATALYST || MACOS
public partial class ApplicationDbContext : DbContext
#else
public partial class ApplicationDbContext : IdentityDbContext<ApplicationUser>
#endif
{
    public ApplicationDbContext() { }

    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options)
    {
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        if (!optionsBuilder.IsConfigured)
        {
#if IOS || ANDROID || MACCATALYST || MACOS
            optionsBuilder.UseSqlite("Data Source=dummy.db");
#else
            optionsBuilder.UseNpgsql("Host=localhost;Database=sentencestudio_design;Username=postgres;Password=postgres");
            // Suppress PendingModelChangesWarning so MigrateAsync() can apply pending migrations
            // without throwing for the legacy server design-time fallback.
            // Mobile fallback contexts must detect SQLite snapshot drift.
            optionsBuilder.ConfigureWarnings(w =>
                // code-rules: allow pending-model-changes (the legacy timestamp switch makes every DateTime column differ from the snapshot; ApplicationModelDriftTests checks every other change; issue 712)
                w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
#endif
        }

        base.OnConfiguring(optionsBuilder);
    }

    /// <summary>
    /// Enables WAL journal mode for concurrent read access across multiple processes.
    /// Call once after database creation/migration. SQLite-only.
    /// </summary>
    public void EnableWalMode()
    {
#if IOS || ANDROID || MACCATALYST || MACOS
        Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");
#endif
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Composite indexes use property names: an anonymous-type lambda builds an expression
        // tree that the trimmer flags (IL2026) for NativeAOT.
        // Singular table names: the device stores and the sync protocol use the same names
        // Synced entities use string (GUID) PKs — tell EF not to auto-generate values
        modelBuilder.Entity<LearningResource>().ToTable("LearningResource").HasKey(e => e.Id);
        modelBuilder.Entity<LearningResource>().Property(e => e.Id).ValueGeneratedNever();
        
        modelBuilder.Entity<VocabularyWord>().ToTable("VocabularyWord").HasKey(e => e.Id);
        modelBuilder.Entity<VocabularyWord>().Property(e => e.Id).ValueGeneratedNever();
        // Explicit nullable mapping — [ObservableProperty] source generator can strip
        // nullability annotations, causing EF Core to skip IsDBNull checks on read.
        modelBuilder.Entity<VocabularyWord>().Property(e => e.NativeLanguageTerm).IsRequired(false);
        modelBuilder.Entity<VocabularyWord>().Property(e => e.TargetLanguageTerm).IsRequired(false);
        modelBuilder.Entity<VocabularyWord>().Property(e => e.Lemma).IsRequired(false);
        modelBuilder.Entity<VocabularyWord>().Property(e => e.Language).IsRequired(false);
        modelBuilder.Entity<VocabularyWord>().Property(e => e.Tags).IsRequired(false);
        modelBuilder.Entity<VocabularyWord>().Property(e => e.MnemonicText).IsRequired(false);
        modelBuilder.Entity<VocabularyWord>().Property(e => e.MnemonicImageUri).IsRequired(false);
        modelBuilder.Entity<VocabularyWord>().Property(e => e.AudioPronunciationUri).IsRequired(false);
        modelBuilder.Entity<VocabularyWord>().Property(e => e.UserProfileId).IsRequired(false);
        modelBuilder.Entity<VocabularyWord>().HasIndex(e => e.UserProfileId);
        // LexicalUnitType enum: explicit int conversion + default value (0 = Unknown)
        // Required for reliable 0-storage on backfill across both PostgreSQL (server) and SQLite (MAUI)
        modelBuilder.Entity<VocabularyWord>().Property(e => e.LexicalUnitType).HasConversion<int>().HasDefaultValue(LexicalUnitType.Unknown);

        // PartOfSpeech is stored as its canonical lowercase token rather than an
        // int so an unmodelled future value stays readable in the column and
        // round-trips through VocabularyPartOfSpeech.Other instead of becoming
        // an undefined enum member. Null means "never classified" and is valid
        // for every legacy row.
        modelBuilder.Entity<VocabularyWord>()
            .Property(e => e.PartOfSpeech)
            .HasConversion(
                v => v == null ? null : VocabularyPartOfSpeechTokens.ToToken(v.Value),
                v => VocabularyPartOfSpeechTokens.FromToken(v))
            .IsRequired(false);
        
        modelBuilder.Entity<VocabularyList>().ToTable("VocabularyList").HasKey(e => e.Id);
        modelBuilder.Entity<VocabularyList>().Property(e => e.Id).ValueGeneratedNever();
        
        modelBuilder.Entity<SkillProfile>().ToTable("SkillProfile").HasKey(e => e.Id);
        modelBuilder.Entity<SkillProfile>().Property(e => e.Id).ValueGeneratedNever();
        
        modelBuilder.Entity<UserProfile>().ToTable("UserProfile").HasKey(e => e.Id);
        modelBuilder.Entity<UserProfile>().Property(e => e.Id).ValueGeneratedNever();
        // The Learning mode is stored as its name, so every client reads it (docs/known-words-plan.md).
        modelBuilder.Entity<UserProfile>().Property(e => e.LearningMode)
            .HasConversion<string>().HasDefaultValue(LearningMode.LearnerLed);
        
        modelBuilder.Entity<Challenge>().ToTable("Challenge").HasKey(e => e.Id);
        modelBuilder.Entity<Challenge>().Property(e => e.Id).ValueGeneratedNever();
        
        modelBuilder.Entity<Conversation>().ToTable("Conversation").HasKey(e => e.Id);
        modelBuilder.Entity<Conversation>().Property(e => e.Id).ValueGeneratedNever();
        // Owner scoping for the legacy conversation activity. Nullable: rows that
        // predate scoping have no trustworthy owner and are never claimed by a
        // backfill — they stay null and stay hidden. Index is owner-first so the
        // owner-scoped list query is a single index range scan.
        modelBuilder.Entity<Conversation>().Property(e => e.UserProfileId).IsRequired(false);
        modelBuilder.Entity<Conversation>().HasIndex(e => e.UserProfileId);
        modelBuilder.Entity<Conversation>().HasIndex(nameof(Conversation.UserProfileId), nameof(Conversation.CreatedAt));

        modelBuilder.Entity<ConversationChunk>().ToTable("ConversationChunk").HasKey(e => e.Id);
        modelBuilder.Entity<ConversationChunk>().Property(e => e.Id).ValueGeneratedNever();
        modelBuilder.Entity<ConversationChunk>().Property(e => e.UserProfileId).IsRequired(false);
        modelBuilder.Entity<ConversationChunk>().HasIndex(e => e.UserProfileId);
        modelBuilder.Entity<ConversationChunk>().HasIndex(nameof(ConversationChunk.UserProfileId), nameof(ConversationChunk.ConversationId));
        
        modelBuilder.Entity<ResourceVocabularyMapping>().ToTable("ResourceVocabularyMapping").HasKey(e => e.Id);
        modelBuilder.Entity<ResourceVocabularyMapping>().Property(e => e.Id).ValueGeneratedNever();
        modelBuilder.Entity<ResourceVocabularyMapping>()
            .HasIndex(nameof(ResourceVocabularyMapping.ResourceId), nameof(ResourceVocabularyMapping.VocabularyWordId));
        modelBuilder.Entity<ResourceVocabularyMapping>()
            .HasIndex(e => e.VocabularyWordId);
        
        modelBuilder.Entity<VocabularyProgress>().ToTable("VocabularyProgress").HasKey(e => e.Id);
        modelBuilder.Entity<VocabularyProgress>().Property(e => e.Id).ValueGeneratedNever();
        modelBuilder.Entity<LearningResource>()
            .HasIndex(e => e.UserProfileId);
        
        modelBuilder.Entity<VocabularyLearningContext>().ToTable("VocabularyLearningContext").HasKey(e => e.Id);
        modelBuilder.Entity<VocabularyLearningContext>().Property(e => e.Id).ValueGeneratedNever();

        // Synced entities (string GUID PKs)
        modelBuilder.Entity<DailyPlanCompletion>().ToTable("DailyPlanCompletion").HasKey(e => e.Id);
        modelBuilder.Entity<DailyPlanCompletion>().Property(e => e.Id).ValueGeneratedNever();
        modelBuilder.Entity<DailyPlanCompletion>().Property(e => e.IsArchived)
            .HasDefaultValue(false).IsConcurrencyToken();
        // §14a: Date is a user-local calendar day, not an instant. On PG we
        // force the column to `date` (TZ-less) so Npgsql's legacy-timestamp
        // behavior cannot shift the value on read in non-UTC server zones.
        // SQLite stores DateTime as ISO8601 TEXT regardless and has no TZ
        // arithmetic, so the legacy bug doesn't apply there — leave its
        // mapping alone.
        var isNpgsql = Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true;
        if (isNpgsql)
        {
            modelBuilder.Entity<DailyPlanCompletion>()
                .Property(e => e.Date)
                .HasColumnType("date");
        }
        // Only one active row per (user, local-day, plan-item); archived rows
        // retain their original ids and progress when a plan is regenerated.
        modelBuilder.Entity<DailyPlanCompletion>()
            .HasIndex(nameof(DailyPlanCompletion.UserProfileId), nameof(DailyPlanCompletion.Date), nameof(DailyPlanCompletion.PlanItemId))
            .IsUnique()
            .HasFilter(isNpgsql ? "\"IsArchived\" = FALSE" : "\"IsArchived\" = 0");

        // Parent DailyPlan — owns generation metadata + language-neutral
        // narrative/rationale facts. One row per (user, local-day, language).
        modelBuilder.Entity<DailyPlan>().ToTable("DailyPlan").HasKey(e => e.Id);
        modelBuilder.Entity<DailyPlan>().Property(e => e.Id).ValueGeneratedNever();
        modelBuilder.Entity<DailyPlan>().Property(e => e.RationaleFacts).IsRequired(false);
        modelBuilder.Entity<DailyPlan>().Property(e => e.NarrativeFacts).IsRequired(false);
        modelBuilder.Entity<DailyPlan>().Property(e => e.FocusVocabularyFacts).IsRequired(false);
        if (isNpgsql)
        {
            // §14a — same rationale as DailyPlanCompletion.Date above.
            modelBuilder.Entity<DailyPlan>()
                .Property(e => e.Date)
                .HasColumnType("date");
        }
        // One plan per learner, day and language (the product owner's rule).
        modelBuilder.Entity<DailyPlan>()
            .HasIndex(nameof(DailyPlan.UserProfileId), nameof(DailyPlan.Date), nameof(DailyPlan.Language))
            .IsUnique();

        modelBuilder.Entity<UserActivity>().ToTable("UserActivity").HasKey(e => e.Id);
        modelBuilder.Entity<UserActivity>().Property(e => e.Id).ValueGeneratedNever();

        modelBuilder.Entity<DiaryEntry>().ToTable("DiaryEntry").HasKey(e => e.Id);
        modelBuilder.Entity<DiaryEntry>().Property(e => e.Id).ValueGeneratedNever();
        modelBuilder.Entity<DiaryEntry>().Property(e => e.Language).IsRequired(false);
        modelBuilder.Entity<DiaryEntry>().Property(e => e.PromptText).IsRequired(false);
        modelBuilder.Entity<DiaryEntry>().Property(e => e.PromptHint).IsRequired(false);
        modelBuilder.Entity<DiaryEntry>().Property(e => e.FeedbackRecommended).IsRequired(false);
        modelBuilder.Entity<DiaryEntry>().Property(e => e.FeedbackNotes).IsRequired(false);
        modelBuilder.Entity<DiaryEntry>().Property(e => e.FeedbackStrengths).IsRequired(false);
        // One diary entry per (user, day, language). Allows multi-language diaries later
        // without breaking the one-per-day-per-language rule.
        modelBuilder.Entity<DiaryEntry>()
            .HasIndex(nameof(DiaryEntry.UserProfileId), nameof(DiaryEntry.EntryDate), nameof(DiaryEntry.Language))
            .IsUnique();
        
        // Non-synced entities (keep int auto-increment PKs)
        modelBuilder.Entity<StreamHistory>().ToTable("StreamHistory").HasKey(e => e.Id);
        modelBuilder.Entity<StreamHistory>().Property(e => e.Id).ValueGeneratedNever();
        modelBuilder.Entity<StreamHistory>().Property(e => e.UserProfileId).IsRequired(false);
        modelBuilder.Entity<StreamHistory>().HasIndex(nameof(StreamHistory.UserProfileId), nameof(StreamHistory.CreatedAt));
        modelBuilder.Entity<Story>().ToTable("Story").HasKey(e => e.Id);
        modelBuilder.Entity<GradeResponse>().ToTable("GradeResponse").HasKey(e => e.Id);
        // Phase 3 (docs/sync-all-tables-plan.md): text IDs and an owner, so these rows sync.
        modelBuilder.Entity<SceneImage>().ToTable("SceneImage").HasKey(e => e.Id);
        modelBuilder.Entity<SceneImage>().Property(e => e.Id).ValueGeneratedNever();
        modelBuilder.Entity<SceneImage>().HasIndex(e => e.UserProfileId);
        modelBuilder.Entity<ConversationScenario>().ToTable("ConversationScenario").HasKey(e => e.Id);
        modelBuilder.Entity<ConversationScenario>().Property(e => e.Id).ValueGeneratedNever();
        modelBuilder.Entity<ConversationScenario>().HasIndex(e => e.UserProfileId);
        modelBuilder.Entity<ExampleSentence>().ToTable("ExampleSentence").HasKey(e => e.Id);
        modelBuilder.Entity<ExampleSentence>().Property(e => e.Id).ValueGeneratedNever();
        modelBuilder.Entity<ExampleSentence>().HasIndex(e => e.UserProfileId);
        // Text IDs so these rows sync (docs/sync-all-tables-plan.md).
        modelBuilder.Entity<MinimalPair>().ToTable("MinimalPair").HasKey(e => e.Id);
        modelBuilder.Entity<MinimalPair>().Property(e => e.Id).ValueGeneratedNever();
        modelBuilder.Entity<MinimalPairSession>().ToTable("MinimalPairSession").HasKey(e => e.Id);
        modelBuilder.Entity<MinimalPairSession>().Property(e => e.Id).ValueGeneratedNever();
        modelBuilder.Entity<MinimalPairAttempt>().ToTable("MinimalPairAttempt").HasKey(e => e.Id);
        modelBuilder.Entity<MinimalPairAttempt>().Property(e => e.Id).ValueGeneratedNever();
        modelBuilder.Entity<ActivitySession>().ToTable("ActivitySession").HasKey(e => e.Id);
        modelBuilder.Entity<ActivitySession>().Property(e => e.Id).ValueGeneratedNever();
        modelBuilder.Entity<ActivitySession>().Property(e => e.Status).HasConversion<string>();
        modelBuilder.Entity<ActivitySession>().HasIndex(nameof(ActivitySession.UserId), nameof(ActivitySession.ActivityType), nameof(ActivitySession.Status));
        modelBuilder.Entity<ActivitySession>()
            .HasIndex(nameof(ActivitySession.UserId), nameof(ActivitySession.ActivityType), nameof(ActivitySession.LaunchContextKey))
            .IsUnique()
            .HasFilter("\"Status\" = 'InProgress'");
        modelBuilder.Entity<ConversationMemoryState>().ToTable("ConversationMemoryState").HasKey(e => e.Id);
        modelBuilder.Entity<ConversationMemoryState>().Property(e => e.Id).ValueGeneratedNever();
        modelBuilder.Entity<ConversationMemoryState>().HasIndex(e => e.UserProfileId);

        // Configure relationships for vocabulary progress tracking
        modelBuilder.Entity<VocabularyProgress>()
            .HasOne(vp => vp.VocabularyWord)
            .WithMany()
            .HasForeignKey(vp => vp.VocabularyWordId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<VocabularyLearningContext>()
            .HasOne(vlc => vlc.VocabularyProgress)
            .WithMany(vp => vp.LearningContexts)
            .HasForeignKey(vlc => vlc.VocabularyProgressId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<VocabularyLearningContext>()
            .HasOne(vlc => vlc.LearningResource)
            .WithMany()
            .HasForeignKey(vlc => vlc.LearningResourceId)
            .OnDelete(DeleteBehavior.SetNull);

        // Configure Conversation to ConversationChunk relationship
        modelBuilder.Entity<Conversation>()
            .HasMany(c => c.Chunks)
            .WithOne()
            .HasForeignKey(cc => cc.ConversationId)
            .OnDelete(DeleteBehavior.Cascade);

        // Conversation.ScenarioId is a plain reference with no constraint (phase 3).
        modelBuilder.Entity<Conversation>().HasIndex(c => c.ScenarioId);

        // Configure Conversation to ConversationMemoryState relationship
        modelBuilder.Entity<ConversationMemoryState>()
            .HasOne(cms => cms.Conversation)
            .WithMany()
            .HasForeignKey(cms => cms.ConversationId)
            .OnDelete(DeleteBehavior.Cascade);

        // Unique constraint for one memory state per conversation
        modelBuilder.Entity<ConversationMemoryState>()
            .HasIndex(cms => cms.ConversationId)
            .IsUnique();

        // YouTube channel monitoring entities — string GUID PKs, synced
        modelBuilder.Entity<MonitoredChannel>().ToTable("MonitoredChannel").HasKey(e => e.Id);
        modelBuilder.Entity<MonitoredChannel>().Property(e => e.Id).ValueGeneratedNever();

        modelBuilder.Entity<VideoImport>().ToTable("VideoImport").HasKey(e => e.Id);
        modelBuilder.Entity<VideoImport>().Property(e => e.Id).ValueGeneratedNever();

        // MonitoredChannel → VideoImport (one-to-many)
        modelBuilder.Entity<VideoImport>()
            .HasOne(vi => vi.MonitoredChannel)
            .WithMany(mc => mc.VideoImports)
            .HasForeignKey(vi => vi.MonitoredChannelId)
            .OnDelete(DeleteBehavior.SetNull);

        // VideoImport → LearningResource (optional FK)
        modelBuilder.Entity<VideoImport>()
            .HasOne(vi => vi.LearningResource)
            .WithMany()
            .HasForeignKey(vi => vi.LearningResourceId)
            .OnDelete(DeleteBehavior.SetNull);

        // Index for quick lookups: find imports by YouTube video ID
        modelBuilder.Entity<VideoImport>()
            .HasIndex(vi => vi.VideoId);

        // Index for channel polling: find active channels due for check
        modelBuilder.Entity<MonitoredChannel>()
            .HasIndex(nameof(MonitoredChannel.IsActive), nameof(MonitoredChannel.LastCheckedAt));

        // WordAssociationScore — string GUID PK, not synced but uses GUIDs for consistency
        modelBuilder.Entity<WordAssociationScore>().ToTable("WordAssociationScore").HasKey(e => e.Id);
        modelBuilder.Entity<WordAssociationScore>().Property(e => e.Id).ValueGeneratedNever();

        // Create unique constraint to ensure one progress record per vocabulary word per user
        modelBuilder.Entity<VocabularyProgress>()
            .HasIndex(nameof(VocabularyProgress.VocabularyWordId), nameof(VocabularyProgress.UserId))
            .IsUnique();

        // Configure many-to-many relationship between LearningResource and VocabularyWord
        modelBuilder.Entity<LearningResource>()
            .HasMany(lr => lr.Vocabulary)
            .WithMany(vw => vw.LearningResources)
            .UsingEntity<ResourceVocabularyMapping>(
                j => j.HasOne(rvm => rvm.VocabularyWord).WithMany(vw => vw.ResourceMappings),
                j => j.HasOne(rvm => rvm.Resource).WithMany(lr => lr.VocabularyMappings));

        // Configure VocabularyWord to ExampleSentence relationship
        modelBuilder.Entity<VocabularyWord>()
            .HasMany(vw => vw.ExampleSentences)
            .WithOne(es => es.VocabularyWord)
            .HasForeignKey(es => es.VocabularyWordId)
            .OnDelete(DeleteBehavior.Cascade);

        // Configure ExampleSentence to LearningResource relationship
        modelBuilder.Entity<ExampleSentence>()
            .HasOne(es => es.LearningResource)
            .WithMany()
            .HasForeignKey(es => es.LearningResourceId)
            .OnDelete(DeleteBehavior.SetNull);

        // Configure MinimalPair relationships and constraints
        modelBuilder.Entity<MinimalPair>()
            .HasOne(mp => mp.VocabularyWordA)
            .WithMany()
            .HasForeignKey(mp => mp.VocabularyWordAId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<MinimalPair>()
            .HasOne(mp => mp.VocabularyWordB)
            .WithMany()
            .HasForeignKey(mp => mp.VocabularyWordBId)
            .OnDelete(DeleteBehavior.Cascade);

        // Unique constraint to prevent duplicate pairs (normalized order)
        modelBuilder.Entity<MinimalPair>()
            .HasIndex(nameof(MinimalPair.UserId), nameof(MinimalPair.VocabularyWordAId), nameof(MinimalPair.VocabularyWordBId))
            .IsUnique();

        // Configure MinimalPairAttempt relationships
        modelBuilder.Entity<MinimalPairAttempt>()
            .HasOne(mpa => mpa.Session)
            .WithMany(mps => mps.Attempts)
            .HasForeignKey(mpa => mpa.SessionId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<MinimalPairAttempt>()
            .HasOne(mpa => mpa.Pair)
            .WithMany()
            .HasForeignKey(mpa => mpa.PairId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<MinimalPairAttempt>()
            .HasOne(mpa => mpa.PromptWord)
            .WithMany()
            .HasForeignKey(mpa => mpa.PromptWordId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<MinimalPairAttempt>()
            .HasOne(mpa => mpa.SelectedWord)
            .WithMany()
            .HasForeignKey(mpa => mpa.SelectedWordId)
            .OnDelete(DeleteBehavior.Restrict);

        // Indexes for efficient queries
        modelBuilder.Entity<MinimalPairAttempt>()
            .HasIndex(nameof(MinimalPairAttempt.PairId), nameof(MinimalPairAttempt.CreatedAt));

        modelBuilder.Entity<MinimalPairAttempt>()
            .HasIndex(nameof(MinimalPairAttempt.SessionId), nameof(MinimalPairAttempt.SequenceNumber));

        // RefreshToken and ASP.NET Identity belong to the PostgreSQL server model.
#if IOS || ANDROID || MACCATALYST || MACOS
        modelBuilder.Ignore<RefreshToken>();
        modelBuilder.Ignore<ApplicationUser>();
#else
        modelBuilder.Entity<RefreshToken>().ToTable("RefreshTokens");
        modelBuilder.Entity<RefreshToken>()
            .HasOne(rt => rt.User)
            .WithMany()
            .HasForeignKey(rt => rt.UserId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<RefreshToken>()
            .HasIndex(rt => rt.Token)
            .IsUnique();
#endif

        // PhraseConstituent — join entity for phrase-to-constituent relationships
        modelBuilder.Entity<PhraseConstituent>().ToTable("PhraseConstituent").HasKey(e => e.Id);
        modelBuilder.Entity<PhraseConstituent>().Property(e => e.Id).ValueGeneratedNever();
        
        // Both FKs target VocabularyWord — must disambiguate with explicit HasForeignKey
        modelBuilder.Entity<PhraseConstituent>()
            .HasOne(pc => pc.PhraseWord)
            .WithMany()
            .HasForeignKey(pc => pc.PhraseWordId)
            .OnDelete(DeleteBehavior.Cascade);
        
        modelBuilder.Entity<PhraseConstituent>()
            .HasOne(pc => pc.ConstituentWord)
            .WithMany()
            .HasForeignKey(pc => pc.ConstituentWordId)
            .OnDelete(DeleteBehavior.SetNull);
        
        // Indexes for efficient lookups
        modelBuilder.Entity<PhraseConstituent>()
            .HasIndex(pc => pc.PhraseWordId);
        
        modelBuilder.Entity<PhraseConstituent>()
            .HasIndex(pc => pc.ConstituentWordId);
        
        // Unique constraint: one constituent link per phrase-constituent pair
        modelBuilder.Entity<PhraseConstituent>()
            .HasIndex(nameof(PhraseConstituent.PhraseWordId), nameof(PhraseConstituent.ConstituentWordId))
            .IsUnique();

        // NumberDrill entities configuration (Phase 1 — MVP)
        modelBuilder.Entity<NumberContext>().ToTable("NumberContext").HasKey(e => e.Id);
        modelBuilder.Entity<NumberContext>().Property(e => e.Id).ValueGeneratedNever();
        modelBuilder.Entity<NumberContext>().HasIndex(e => e.Code).IsUnique();
        modelBuilder.Entity<NumberContext>().Property(e => e.DefaultSystem).HasConversion<string>();

        modelBuilder.Entity<NumberCounter>().ToTable("NumberCounter").HasKey(e => e.Id);
        modelBuilder.Entity<NumberCounter>().Property(e => e.Id).ValueGeneratedNever();
        modelBuilder.Entity<NumberCounter>().Property(e => e.System).HasConversion<string>();

        modelBuilder.Entity<NumberSubMode>().ToTable("NumberSubMode").HasKey(e => e.Id);
        modelBuilder.Entity<NumberSubMode>().Property(e => e.Id).ValueGeneratedNever();
        modelBuilder.Entity<NumberSubMode>().HasIndex(e => e.Code).IsUnique();

        modelBuilder.Entity<NumberMasteryProgress>().ToTable("NumberMasteryProgress").HasKey(e => e.Id);
        modelBuilder.Entity<NumberMasteryProgress>().Property(e => e.Id).ValueGeneratedNever();
        modelBuilder.Entity<NumberMasteryProgress>().HasIndex(e => e.UserProfileId);
        modelBuilder.Entity<NumberMasteryProgress>().Property(e => e.System).HasConversion<string>();
        modelBuilder.Entity<NumberMasteryProgress>()
            .HasIndex(nameof(NumberMasteryProgress.UserProfileId), nameof(NumberMasteryProgress.LanguageCode), nameof(NumberMasteryProgress.ContextCode), nameof(NumberMasteryProgress.CounterId), nameof(NumberMasteryProgress.System), nameof(NumberMasteryProgress.Bucket))
            .IsUnique();

        modelBuilder.Entity<NumberAttempt>().ToTable("NumberAttempt").HasKey(e => e.Id);
        modelBuilder.Entity<NumberAttempt>().Property(e => e.Id).ValueGeneratedNever();
        modelBuilder.Entity<NumberAttempt>().HasIndex(e => e.UserProfileId);
        modelBuilder.Entity<NumberAttempt>().Property(e => e.System).HasConversion<string>();

        // Lookup history (decision 4 B): owner-scoped and synced. The ID is derived from owner,
        // language, direction and text (SyncIds.VocabularyLookup); the resource is a plain
        // reference with no constraint, so a lookup never fails to sync over a missing resource.
        modelBuilder.Entity<VocabularyLookup>().ToTable("VocabularyLookup").HasKey(e => e.Id);
        modelBuilder.Entity<VocabularyLookup>().Property(e => e.Id).ValueGeneratedNever();
        modelBuilder.Entity<VocabularyLookup>().Property(e => e.Direction).HasConversion<string>();
        modelBuilder.Entity<VocabularyLookup>().Property(e => e.ResourceId).IsRequired(false);
        modelBuilder.Entity<VocabularyLookup>().Ignore(e => e.TargetTerm);
        modelBuilder.Entity<VocabularyLookup>().Ignore(e => e.NativeTerm);
        modelBuilder.Entity<VocabularyLookup>().HasIndex(nameof(VocabularyLookup.UserProfileId), nameof(VocabularyLookup.LastLookedUpAt));

        // Duplicate decisions (docs/duplicate-merge-ai-plan.md): owner-scoped and synced. The ID
        // is derived from owner, kind, term and copies (SyncIds.VocabularyDuplicateDecision); the
        // word IDs are plain references with no constraint, since a merge removes copies.
        modelBuilder.Entity<VocabularyDuplicateDecision>().ToTable("VocabularyDuplicateDecision").HasKey(e => e.Id);
        modelBuilder.Entity<VocabularyDuplicateDecision>().Property(e => e.Id).ValueGeneratedNever();
        modelBuilder.Entity<VocabularyDuplicateDecision>().Property(e => e.Kind).HasConversion<string>();
        modelBuilder.Entity<VocabularyDuplicateDecision>().Property(e => e.DecidedBy).HasConversion<string>();
        modelBuilder.Entity<VocabularyDuplicateDecision>().Ignore(e => e.CopyIdList);
        modelBuilder.Entity<VocabularyDuplicateDecision>().HasIndex(nameof(VocabularyDuplicateDecision.UserProfileId), nameof(VocabularyDuplicateDecision.TermKey));

        // Study dashboard (redesign): the Self study combinations studied, one row per
        // owner, language, resources and skill (SyncIds.SelfStudyRecent), and each change of a
        // word's stage. Both owner-scoped and synced; word and resource IDs are plain references.
        modelBuilder.Entity<SelfStudyRecent>().ToTable("SelfStudyRecent").HasKey(e => e.Id);
        modelBuilder.Entity<SelfStudyRecent>().Property(e => e.Id).ValueGeneratedNever();
        modelBuilder.Entity<SelfStudyRecent>().Ignore(e => e.ResourceIdList);
        modelBuilder.Entity<SelfStudyRecent>().HasIndex(nameof(SelfStudyRecent.UserProfileId), nameof(SelfStudyRecent.LastStudiedAt));
        modelBuilder.Entity<VocabularyStageChange>().ToTable("VocabularyStageChange").HasKey(e => e.Id);
        modelBuilder.Entity<VocabularyStageChange>().Property(e => e.Id).ValueGeneratedNever();
        modelBuilder.Entity<VocabularyStageChange>().Property(e => e.FromStage).HasConversion<string>();
        modelBuilder.Entity<VocabularyStageChange>().Property(e => e.ToStage).HasConversion<string>();
        modelBuilder.Entity<VocabularyStageChange>().HasIndex(nameof(VocabularyStageChange.UserProfileId), nameof(VocabularyStageChange.ChangedAt));

        // Settings by language (docs/settings-by-language.md): one row per owner, study language
        // and setting name (SyncIds.LearnerSetting). Owner-scoped and synced.
        modelBuilder.Entity<LearnerSetting>().ToTable("LearnerSetting").HasKey(e => e.Id);
        modelBuilder.Entity<LearnerSetting>().Property(e => e.Id).ValueGeneratedNever();
        modelBuilder.Entity<LearnerSetting>().HasIndex(nameof(LearnerSetting.UserProfileId), nameof(LearnerSetting.UpdatedAt));

        // Daily Review (docs/daily-review-plan.md): the words it is bringing back, and every answer
        // given in it. Owner-scoped and synced; word IDs are plain references, like a stage change's.
        modelBuilder.Entity<DailyReviewWord>().ToTable("DailyReviewWord").HasKey(e => e.Id);
        modelBuilder.Entity<DailyReviewWord>().Property(e => e.Id).ValueGeneratedNever();
        modelBuilder.Entity<DailyReviewWord>().HasIndex(nameof(DailyReviewWord.UserProfileId), nameof(DailyReviewWord.NextVisitOn));
        modelBuilder.Entity<DailyReviewAnswer>().ToTable("DailyReviewAnswer").HasKey(e => e.Id);
        modelBuilder.Entity<DailyReviewAnswer>().Property(e => e.Id).ValueGeneratedNever();
        modelBuilder.Entity<DailyReviewAnswer>().HasIndex(nameof(DailyReviewAnswer.UserProfileId), nameof(DailyReviewAnswer.VocabularyWordId));

        // Ignore entities that shouldn't be in the database
        modelBuilder.Ignore<Reply>();
        modelBuilder.Ignore<GrammarNotes>();
        modelBuilder.Ignore<Sentence>();
        modelBuilder.Ignore<SyntacticSentence>();
        modelBuilder.Ignore<ShadowingSentence>();
        modelBuilder.Ignore<Question>();
        modelBuilder.Ignore<Lesson>();

        if (HiddenRows.IsNpgsql(Database.ProviderName))
            ConfigureHiddenRows(modelBuilder);

        modelBuilder.ConfigureApplicationOperations();
        modelBuilder.ConfigureUtcInstants();

        base.OnModelCreating(modelBuilder);
    }


    /// <summary>
    /// The hidden-row table (<see cref="HiddenRows"/>), which the migration made and EF never
    /// creates, and the filters that leave a learner's hidden rows out of every query. A row is
    /// hidden for its own owner only, so each filter is owner-scoped. The filters name the
    /// context itself (<c>this</c>) so EF runs them on the context that queries.
    /// </summary>
    private void ConfigureHiddenRows(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SyncHiddenRow>(hidden =>
        {
            hidden.ToTable("SyncHiddenRow", table => table.ExcludeFromMigrations());
            hidden.HasKey(nameof(SyncHiddenRow.TableName), nameof(SyncHiddenRow.RowId));
        });
        modelBuilder.Entity<VocabularyWord>().HasQueryFilter(HiddenRows.Filter, word =>
            !Set<SyncHiddenRow>().Any(h => h.TableName == HiddenRows.WordTable && h.RowId == word.Id
                && h.OwnerId == word.UserProfileId));
        modelBuilder.Entity<VocabularyProgress>().HasQueryFilter(HiddenRows.Filter, progress =>
            !Set<SyncHiddenRow>().Any(h => h.TableName == HiddenRows.WordTable && h.RowId == progress.VocabularyWordId
                && h.OwnerId == progress.UserId));
        modelBuilder.Entity<ExampleSentence>().HasQueryFilter(HiddenRows.Filter, sentence =>
            !Set<SyncHiddenRow>().Any(h => h.TableName == HiddenRows.WordTable && h.RowId == sentence.VocabularyWordId
                && h.OwnerId == sentence.UserProfileId));
        modelBuilder.Entity<MinimalPair>().HasQueryFilter(HiddenRows.Filter, pair =>
            !Set<SyncHiddenRow>().Any(h => h.OwnerId == pair.UserId
                && ((h.TableName == HiddenRows.PairTable && h.RowId == pair.Id)
                    || (h.TableName == HiddenRows.WordTable
                        && (h.RowId == pair.VocabularyWordAId || h.RowId == pair.VocabularyWordBId)))));
    }

    public DbSet<LearningResource> LearningResources => Set<LearningResource>();
    public DbSet<VocabularyWord> VocabularyWords => Set<VocabularyWord>();
    public DbSet<VocabularyList> VocabularyLists => Set<VocabularyList>();
    public DbSet<SkillProfile> SkillProfiles => Set<SkillProfile>();
    public DbSet<UserProfile> UserProfiles => Set<UserProfile>();
    public DbSet<StreamHistory> StreamHistories => Set<StreamHistory>();
    public DbSet<Challenge> Challenges => Set<Challenge>();
    public DbSet<Story> Stories => Set<Story>();
    public DbSet<GradeResponse> GradeResponses => Set<GradeResponse>();
    public DbSet<UserActivity> UserActivities => Set<UserActivity>();
    public DbSet<DiaryEntry> DiaryEntries => Set<DiaryEntry>();
    public DbSet<SceneImage> SceneImages => Set<SceneImage>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<ConversationChunk> ConversationChunks => Set<ConversationChunk>();
    public DbSet<ConversationScenario> ConversationScenarios => Set<ConversationScenario>();
    public DbSet<ResourceVocabularyMapping> ResourceVocabularyMappings => Set<ResourceVocabularyMapping>();
    public DbSet<VocabularyProgress> VocabularyProgresses => Set<VocabularyProgress>();
    public DbSet<VocabularyLearningContext> VocabularyLearningContexts => Set<VocabularyLearningContext>();
    public DbSet<DailyPlanCompletion> DailyPlanCompletions => Set<DailyPlanCompletion>();
    public DbSet<DailyPlan> DailyPlans => Set<DailyPlan>();
    public DbSet<ExampleSentence> ExampleSentences => Set<ExampleSentence>();
    public DbSet<MinimalPair> MinimalPairs => Set<MinimalPair>();
    public DbSet<MinimalPairSession> MinimalPairSessions => Set<MinimalPairSession>();
    public DbSet<MinimalPairAttempt> MinimalPairAttempts => Set<MinimalPairAttempt>();
    public DbSet<ActivitySession> ActivitySessions => Set<ActivitySession>();
    public DbSet<ConversationMemoryState> ConversationMemoryStates => Set<ConversationMemoryState>();
    public DbSet<WordAssociationScore> WordAssociationScores => Set<WordAssociationScore>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<MonitoredChannel> MonitoredChannels => Set<MonitoredChannel>();
    public DbSet<VideoImport> VideoImports => Set<VideoImport>();
    public DbSet<PhraseConstituent> PhraseConstituents => Set<PhraseConstituent>();

    // NumberDrill entities (Phase 1 — MVP)
    public DbSet<NumberContext> NumberContexts => Set<NumberContext>();
    public DbSet<NumberCounter> NumberCounters => Set<NumberCounter>();
    public DbSet<NumberSubMode> NumberSubModes => Set<NumberSubMode>();
    public DbSet<NumberMasteryProgress> NumberMasteryProgresses => Set<NumberMasteryProgress>();
    public DbSet<NumberAttempt> NumberAttempts => Set<NumberAttempt>();

    public DbSet<VocabularyLookup> VocabularyLookups => Set<VocabularyLookup>();

    public DbSet<VocabularyDuplicateDecision> VocabularyDuplicateDecisions => Set<VocabularyDuplicateDecision>();

    public DbSet<SelfStudyRecent> SelfStudyRecents => Set<SelfStudyRecent>();

    public DbSet<VocabularyStageChange> VocabularyStageChanges => Set<VocabularyStageChange>();

    public DbSet<LearnerSetting> LearnerSettings => Set<LearnerSetting>();

    public DbSet<DailyReviewWord> DailyReviewWords => Set<DailyReviewWord>();

    public DbSet<DailyReviewAnswer> DailyReviewAnswers => Set<DailyReviewAnswer>();

}
