using SentenceStudio.Api.Coach.Runtime;
using SentenceStudio.Api.Coach.Validation;
using SentenceStudio.Api.Coach.Operations;
using SentenceStudio.Contracts.Coach;

namespace SentenceStudio.Api.Coach.Tools;

/// <summary>
/// The source of truth for which tools the coach may use.
/// Replaces the static <see cref="CoachToolNames.All"/> as the canonical registry.
/// Registrations are frozen after startup validation; late registration throws.
/// </summary>
public interface ICoachToolRegistry
{
    /// <summary>All registered tools, in registration order.</summary>
    IReadOnlyList<CoachToolRegistration> All { get; }

    /// <summary>
    /// The tools enabled for the current configuration.
    /// Filters <see cref="All"/> by feature flags in <see cref="CoachOptions"/>.
    /// </summary>
    IReadOnlyList<CoachToolRegistration> Enabled { get; }

    /// <summary>The enabled tool names, for allow-list checks.</summary>
    IReadOnlyList<string> EnabledNames { get; }

    /// <summary>True if the named tool is registered (regardless of feature flags).</summary>
    bool IsRegistered(string name);

    /// <summary>True if the named tool is enabled (registered and all feature requirements met).</summary>
    bool IsEnabled(string name);

    /// <summary>Returns the registration for the named tool, or null if not registered.</summary>
    CoachToolRegistration? Find(string name);

    /// <summary>
    /// True once the registry has been sealed and no further tool may be added.
    /// </summary>
    /// <remarks>
    /// Startup validation asserts this before it trusts the registry as the source of truth for
    /// embargo coverage. Scanning an open registry would prove nothing: any code that ran later
    /// could add a tool whose result shape was never examined.
    /// </remarks>
    bool IsFrozen { get; }
}

/// <inheritdoc />
public sealed class CoachToolRegistry : ICoachToolRegistry
{
    private readonly Dictionary<string, CoachToolRegistration> _byName;
    private readonly List<CoachToolRegistration> _all;
    private readonly List<CoachToolRegistration> _enabled;
    private readonly List<string> _enabledNames;
    private bool _frozen;

    public CoachToolRegistry(CoachOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        _all = [];
        _byName = new Dictionary<string, CoachToolRegistration>(StringComparer.Ordinal);
        _enabled = [];
        _enabledNames = [];

        RegisterCoreTools();
        RegisterSamReadTools();
        RegisterSamWriteTools();

        Recompute(options);
    }

    public IReadOnlyList<CoachToolRegistration> All => _all;
    public IReadOnlyList<CoachToolRegistration> Enabled => _enabled;
    public IReadOnlyList<string> EnabledNames => _enabledNames;

    public bool IsRegistered(string name) => _byName.ContainsKey(name);
    public bool IsEnabled(string name) => _enabledNames.Contains(name);
    public CoachToolRegistration? Find(string name) => _byName.GetValueOrDefault(name);

    /// <inheritdoc />
    public bool IsFrozen => _frozen;

    /// <summary>
    /// Seals the registry. After this call, <see cref="Register"/> throws.
    /// </summary>
    /// <remarks>
    /// Called by <see cref="CoachToolServiceCollectionExtensions"/> during startup, after every
    /// tool is registered and before <see cref="Validation.CoachOutputContract"/> validates the
    /// result shapes. The order matters: validation is only meaningful against a registry that
    /// can no longer grow, and freezing before validation is what turns "these shapes passed" into
    /// "every shape the coach can ever return passed". Freezing is idempotent.
    /// </remarks>
    public void Freeze() => _frozen = true;

    /// <summary>
    /// Adds a registration. Throws if already frozen or if the name is duplicate.
    /// </summary>
    public void Register(CoachToolRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        if (_frozen)
        {
            throw new InvalidOperationException(
                $"The coach tool registry is frozen. Cannot register '{registration.Name}' after startup validation.");
        }

        if (!_byName.TryAdd(registration.Name, registration))
        {
            throw new InvalidOperationException(
                $"The tool '{registration.Name}' is already registered.");
        }

        _all.Add(registration);
    }

    private void Recompute(CoachOptions options)
    {
        _enabled.Clear();
        _enabledNames.Clear();

        foreach (var reg in _all)
        {
            if (MeetsRequirements(reg, options))
            {
                _enabled.Add(reg);
                _enabledNames.Add(reg.Name);
            }
        }
    }

    private static bool MeetsRequirements(CoachToolRegistration reg, CoachOptions options)
    {
        foreach (var feature in reg.RequiredFeatures)
        {
            switch (feature)
            {
                case "SamOverlay" when !options.IsSamOverlayEnabled:
                case "SamReadTools" when !options.IsSamReadToolsEnabled:
                case "SamWriteTools" when !options.IsSamWriteToolsEnabled:
                    return false;
            }
        }

        return true;
    }

    private void RegisterCoreTools()
    {
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.GetLearnerProfileSummary,
            ResultType = typeof(LearnerProfileSummary),
            RiskClass = CoachToolRiskClass.Read,
            EffectClass = CoachCapabilityEffectClass.Read,
            Description = "Reads the learner's languages, display language, preferred session length and level. A settings "
                + "snapshot, not a list: one record with no order and no paging, so there is nothing to sort and no "
                + "count to interpret. Scoped to this learner, and nothing is withheld."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.GetPracticeBalance,
            ResultType = typeof(PracticeBalanceSummary),
            RiskClass = CoachToolRiskClass.Read,
            EffectClass = CoachCapabilityEffectClass.Read,
            Description = "Reads how many minutes the learner practised each activity type over the last seven, fourteen or "
                + "thirty days, most minutes first. Bounded to that window: practice outside it is absent, not "
                + "zero. Activity types with nothing logged in the window are withheld and reported as a count with "
                + "a reason, so matched equals returned plus withheld and there is no further page to fetch. The "
                + "counts are activity types; minutes are values on the rows."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.GetVocabularyDueSummary,
            ResultType = typeof(VocabularyDueSummary),
            RiskClass = CoachToolRiskClass.Read,
            EffectClass = CoachCapabilityEffectClass.Read,
            Description = "Reads counts of the learner's tracked words — due now, due this week, never practised, and the "
                + "total tracked — with mastery bands and lapse rate, plus the most frequent category tags found on "
                + "the due words, most frequent first. The word counts cover every tracked word, not only the due "
                + "ones. The scope's counts describe the tag breakdown rather than the words: the tag list is a "
                + "bounded page, so matched is how many distinct tags were found and truncation means more exist. A "
                + "word carrying two tags is counted under each. Returns counts only, never the words themselves."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.GetResourceCatalog,
            ResultType = typeof(ResourceCatalogSummary),
            RiskClass = CoachToolRiskClass.Read,
            EffectClass = CoachCapabilityEffectClass.Read,
            Description = "Lists the resources the learner owns, as metadata only — never their contents. Ordered by "
                + "how recently each was used, most recent first, with never-used resources last. Large catalogues "
                + "come back as one page: when that happens the result says so, and the total count is the whole "
                + "catalogue while the rows returned are only the page."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.PreviewPracticePlan,
            ResultType = typeof(PlanPreviewSummary),
            RiskClass = CoachToolRiskClass.Read,
            EffectClass = CoachCapabilityEffectClass.Read,
            Description = "Builds a read-only preview of a practice plan for the constraints given. The result is "
                + "computed, not stored: it is a projection of what a plan would look like, so nothing here has been "
                + "saved and asking twice may answer differently as the learner's data moves. Items come back in the "
                + "order they would be practised, highest priority first. The constraints supplied by the caller "
                + "are the only filter, and anything they exclude is simply not in the projection rather "
                + "than reported as withheld. Counts are planned items."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.GetPracticeHistorySummary,
            ResultType = typeof(PracticeHistorySummary),
            RiskClass = CoachToolRiskClass.Read,
            EffectClass = CoachCapabilityEffectClass.Read,
            Description = "Reads the date of the learner's most recent recorded practice and how many whole days "
                + "have passed since then. The read covers the learner's full history, not a window. Returns null "
                + "fields when the learner has never practised. It returns a date and a count only (no order applies), "
                + "never the content of what was practised."
        });
    }

    private void RegisterSamReadTools()
    {
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.ListUserVocabularies,
            ResultType = typeof(VocabularySearchResult),
            RiskClass = CoachToolRiskClass.Read,
            EffectClass = CoachCapabilityEffectClass.Read,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools"],
            Description = "Searches the learner's vocabulary, ordered by mastery, strongest first. Words due for "
                + "review are listed like any other word. A "
                + "query, when supplied, narrows the search further. Matched and returned differ when the answer "
                + "is a page. Each match "
                + "carries its term, gloss, tags and mastery. Use get_vocabulary_due_summary for due counts, or "
                + "get_vocabulary_word_detail for one named word."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.GetVocabularyWordDetail,
            ResultType = typeof(VocabularyWordDetail),
            RiskClass = CoachToolRiskClass.Read,
            EffectClass = CoachCapabilityEffectClass.Read,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools"],
            Description = "Reads one vocabulary word the learner owns, named by the caller: term, gloss, tags, mastery, and "
                + "attempt counts. It returns no example sentences. A single item: no order, no paging, and no "
                + "count to interpret. The word is returned whether or not it is due, so this is the sanctioned way "
                + "past the due-word exclusion in list_user_vocabularies — for one word the learner has already "
                + "named, never for browsing."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.GetSkillList,
            ResultType = typeof(SkillListResult),
            RiskClass = CoachToolRiskClass.Read,
            EffectClass = CoachCapabilityEffectClass.Read,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools"],
            Description = "Lists the learner's skill profiles, most recently updated first. Archived skills are not "
                + "listed. Long lists come back as one page: when that happens the result says so, and the total "
                + "count is every skill the learner owns while the rows returned are only the page."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.GetSkillDetail,
            ResultType = typeof(SkillDetailResult),
            RiskClass = CoachToolRiskClass.Read,
            EffectClass = CoachCapabilityEffectClass.Read,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools"],
            Description = "Reads one skill profile the learner owns, named by the caller. A single item: no order, "
                + "no paging, and no count to interpret. The skill's description is returned when the "
                + "learner has set one."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.GetLearningResourceList,
            ResultType = typeof(LearningResourceListResult),
            RiskClass = CoachToolRiskClass.Read,
            EffectClass = CoachCapabilityEffectClass.Read,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools"],
            Description = "Lists the learner's learning resources as metadata only, most recently updated first. "
                + "Never returns transcript or diary text — the count is of resources, not of anything inside them. "
                + "Long lists come back as one page: when that happens the result says so, and the total count is "
                + "every resource the learner owns while the rows returned are only the page."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.GetLearningResourceDetail,
            ResultType = typeof(LearningResourceDetailResult),
            RiskClass = CoachToolRiskClass.Read,
            EffectClass = CoachCapabilityEffectClass.Read,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools"],
            Description = "Reads metadata for one learning resource the learner owns, named by the caller. A single "
                + "item: no order, no paging, and no count to interpret. Never returns the transcript; any item "
                + "count describes the resource's contents without disclosing them."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.GetCurrentProfileSummary,
            ResultType = typeof(CurrentProfileSummary),
            RiskClass = CoachToolRiskClass.Read,
            EffectClass = CoachCapabilityEffectClass.Read,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools"],
            Description = "Reads the learner's profile overview: languages, display language, level, preferred session "
                + "length, days since they started, and how many words, skills and resources they own. A settings "
                + "snapshot, not a list — one record with no order and no paging. Days since start is how long the "
                + "account has existed, not a practice streak. The word, skill and resource numbers are totals the "
                + "learner owns, not rows returned by this call."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.GetLearnerSettingsSummary,
            ResultType = typeof(LearnerSettingsSummary),
            RiskClass = CoachToolRiskClass.Read,
            EffectClass = CoachCapabilityEffectClass.Read,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools"],
            Description = "Reads the learner's app settings and preferences as they are now. A settings snapshot: "
                + "one record, no order, no paging, no count to interpret. Reading a setting here is not permission "
                + "to change it — no setting is currently approved for change."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.GetCurrentPlanSummary,
            ResultType = typeof(CurrentPlanSummary),
            RiskClass = CoachToolRiskClass.Read,
            EffectClass = CoachCapabilityEffectClass.Read,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools"],
            Description = "Reads today's plan as the dashboard shows it: each item's identifier, activity type, "
                + "whether it is done, minutes planned against minutes spent, the resource it uses (identifier and "
                + "title), the skill it practises and how many plan words it works on; and for the plan, its total "
                + "minutes, word count and the mastery figure the dashboard shows. Bounded to one calendar day in "
                + "the learner's own time zone, so an empty answer means no plan exists for today, not that the "
                + "learner has never had one. Items come in the plan's own order. Counts are plan items. It returns "
                + "no item text — an activity type is a closed category, and the plan's strategy label is bounded "
                + "plan metadata."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.GetVocabularyExampleSentences,
            ResultType = typeof(VocabularyExampleSentencesResult),
            RiskClass = CoachToolRiskClass.Read,
            EffectClass = CoachCapabilityEffectClass.Read,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools"],
            Description = "Reads the example sentences on one vocabulary word the learner owns, named by the caller, "
                + "main example first, each with its identifier for the propose_ example sentence tools. Works "
                + "for words never practised, and for words due for review. The total counts every sentence "
                + "on the word."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.GetPlanVocabulary,
            ResultType = typeof(PlanVocabularyResult),
            RiskClass = CoachToolRiskClass.Read,
            EffectClass = CoachCapabilityEffectClass.Read,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools"],
            Description = "Lists the words today's plan works on, the ones the dashboard previews, bounded to "
                + "today's plan and the learner's own words: each word's "
                + "identifier, the word, its meaning, its mastery out of 100 (null if never practised) and days since "
                + "last practice. Order is plan (the plan's own order) or weakest (lowest mastery first, words never "
                + "practised last); at most forty. Call it when the learner asks to see, preview or rank today's "
                + "words. The app shows the list under your reply, each row opening its word, so do not repeat the "
                + "words in your message: say in one sentence what the list is. A word whose answer is hidden on "
                + "their screen is left out and only counted; never guess it."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.GetCurrentScreen,
            ResultType = typeof(CurrentScreenResult),
            RiskClass = CoachToolRiskClass.Read,
            EffectClass = CoachCapabilityEffectClass.Read,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools"],
            Description = "Reads what the learner's app is showing right now, as the app reported it with this "
                + "message: the screen, the things on it (the word being quizzed, the resource or skill open, the "
                + "activity running), each with the identifier the vocabulary, resource and skill tools take, and "
                + "short screen state. A snapshot of one screen, not a search: the main thing comes first, the "
                + "rest in no order you may rely on, and the counts are of items and facts on screen, at most twelve "
                + "and sixteen. Nothing is read from stored data, so check an item with its own tool before acting. "
                + "Call it when the learner says this, it, here or this screen, or asks for something without "
                + "naming what it is about. When AnswerHidden is true the learner is still answering: do not "
                + "reveal the answer, its meaning or a sentence that gives it away."
        });
    }

    /// <summary>
    /// Registers the write-intent tools.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every one of them requires <c>SamWriteTools</c> on top of the read-tool features, so the
    /// whole family disappears together when the flag is off, and the flag defaults to off.
    /// </para>
    /// <para>
    /// Each carries a write risk class. That class is not documentation: the allow-list reads it
    /// to decide whether a <c>propose_</c> name may keep a verb like "removal", and the ledger
    /// reads it to decide which approval channel the proposal needs. A registration that named a
    /// write tool but declared <c>Read</c> would be refused at startup by the allow-list rather
    /// than quietly accepted.
    /// </para>
    /// <para>
    /// The result type is the same for all of them. A write tool answers with a proposal, never
    /// with the thing it proposed to change.
    /// </para>
    /// </remarks>
    private void RegisterSamWriteTools()
    {
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.ProposeVocabularyEntry,
            ResultType = typeof(CoachWriteProposalResult),
            RiskClass = CoachToolRiskClass.WriteSoft,
            EffectClass = CoachCapabilityEffectClass.LearnerData,
            Reversal = CoachCapabilityReversal.LedgerUndo,
            Confirmation = CoachCapabilityConfirmation.Accept,
            ReceiptKind = CoachCapabilityReceiptKind.Ledger,
            Scope = CoachCapabilityScope.Account,
            RequiredStage = CoachCapabilityStage.Semantic,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools", "SamWriteTools"],
            Description = "Proposes adding a vocabulary word to one of the learner's resources. Nothing is saved until the learner accepts the proposal."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.ProposeVocabularyEdit,
            ResultType = typeof(CoachWriteProposalResult),
            RiskClass = CoachToolRiskClass.WriteSoft,
            EffectClass = CoachCapabilityEffectClass.LearnerData,
            Reversal = CoachCapabilityReversal.LedgerUndo,
            Confirmation = CoachCapabilityConfirmation.Accept,
            ReceiptKind = CoachCapabilityReceiptKind.Ledger,
            Scope = CoachCapabilityScope.Account,
            RequiredStage = CoachCapabilityStage.Semantic,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools", "SamWriteTools"],
            Description = "Proposes changing a vocabulary word the learner owns. Nothing is saved until the learner accepts the proposal."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.ProposeVocabularyLink,
            ResultType = typeof(CoachWriteProposalResult),
            RiskClass = CoachToolRiskClass.WriteSoft,
            EffectClass = CoachCapabilityEffectClass.LearnerData,
            Reversal = CoachCapabilityReversal.LedgerUndo,
            Confirmation = CoachCapabilityConfirmation.Accept,
            ReceiptKind = CoachCapabilityReceiptKind.Ledger,
            Scope = CoachCapabilityScope.Account,
            RequiredStage = CoachCapabilityStage.Semantic,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools", "SamWriteTools"],
            Description = "Proposes linking an existing vocabulary word to one of the learner's resources. Nothing is saved until the learner accepts the proposal."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.ProposeVocabularyRemoval,
            ResultType = typeof(CoachWriteProposalResult),
            RiskClass = CoachToolRiskClass.WriteHard,
            EffectClass = CoachCapabilityEffectClass.LearnerData,
            Reversal = CoachCapabilityReversal.LedgerUndo,
            Confirmation = CoachCapabilityConfirmation.Confirm,
            ReceiptKind = CoachCapabilityReceiptKind.Ledger,
            Scope = CoachCapabilityScope.Account,
            RequiredStage = CoachCapabilityStage.Semantic,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools", "SamWriteTools"],
            Description = "Proposes removing a vocabulary word from the learner's resources. Nothing is removed until the learner confirms the proposal."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.ProposeSkillEntry,
            ResultType = typeof(CoachWriteProposalResult),
            RiskClass = CoachToolRiskClass.WriteSoft,
            EffectClass = CoachCapabilityEffectClass.LearnerData,
            Reversal = CoachCapabilityReversal.LedgerUndo,
            Confirmation = CoachCapabilityConfirmation.Accept,
            ReceiptKind = CoachCapabilityReceiptKind.Ledger,
            Scope = CoachCapabilityScope.Account,
            RequiredStage = CoachCapabilityStage.Semantic,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools", "SamWriteTools"],
            Description = "Proposes creating a skill for the learner to practise. Nothing is saved until the learner accepts the proposal."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.ProposeSkillEdit,
            ResultType = typeof(CoachWriteProposalResult),
            RiskClass = CoachToolRiskClass.WriteSoft,
            EffectClass = CoachCapabilityEffectClass.LearnerData,
            Reversal = CoachCapabilityReversal.LedgerUndo,
            Confirmation = CoachCapabilityConfirmation.Accept,
            ReceiptKind = CoachCapabilityReceiptKind.Ledger,
            Scope = CoachCapabilityScope.Account,
            RequiredStage = CoachCapabilityStage.Semantic,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools", "SamWriteTools"],
            Description = "Proposes changing a skill the learner owns. Nothing is saved until the learner accepts the proposal."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.ProposeSkillArchive,
            ResultType = typeof(CoachWriteProposalResult),
            RiskClass = CoachToolRiskClass.WriteHard,
            EffectClass = CoachCapabilityEffectClass.LearnerData,
            Reversal = CoachCapabilityReversal.LedgerUndo,
            Confirmation = CoachCapabilityConfirmation.Confirm,
            ReceiptKind = CoachCapabilityReceiptKind.Ledger,
            Scope = CoachCapabilityScope.Account,
            RequiredStage = CoachCapabilityStage.Semantic,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools", "SamWriteTools"],
            Description = "Proposes archiving a skill the learner owns, which hides it from their skills list without deleting it. Archiving can only be undone in the few minutes right after it happens; the app has no archive view to restore from later. Nothing changes until the learner confirms the proposal."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.ProposeResourceEntry,
            ResultType = typeof(CoachWriteProposalResult),
            RiskClass = CoachToolRiskClass.WriteSoft,
            EffectClass = CoachCapabilityEffectClass.LearnerData,
            Reversal = CoachCapabilityReversal.LedgerUndo,
            Confirmation = CoachCapabilityConfirmation.Accept,
            ReceiptKind = CoachCapabilityReceiptKind.Ledger,
            Scope = CoachCapabilityScope.Account,
            RequiredStage = CoachCapabilityStage.Semantic,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools", "SamWriteTools"],
            Description = "Proposes creating a learning resource for the learner. Nothing is saved until the learner accepts the proposal."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.ProposeResourceEdit,
            ResultType = typeof(CoachWriteProposalResult),
            RiskClass = CoachToolRiskClass.WriteSoft,
            EffectClass = CoachCapabilityEffectClass.LearnerData,
            Reversal = CoachCapabilityReversal.LedgerUndo,
            Confirmation = CoachCapabilityConfirmation.Accept,
            ReceiptKind = CoachCapabilityReceiptKind.Ledger,
            Scope = CoachCapabilityScope.Account,
            RequiredStage = CoachCapabilityStage.Semantic,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools", "SamWriteTools"],
            Description = "Proposes changing a learning resource the learner owns. Nothing is saved until the learner accepts the proposal."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.ProposeResourceRemoval,
            ResultType = typeof(CoachWriteProposalResult),
            RiskClass = CoachToolRiskClass.WriteHard,
            EffectClass = CoachCapabilityEffectClass.LearnerData,
            Reversal = CoachCapabilityReversal.LedgerUndo,
            Confirmation = CoachCapabilityConfirmation.Confirm,
            ReceiptKind = CoachCapabilityReceiptKind.Ledger,
            Scope = CoachCapabilityScope.Account,
            RequiredStage = CoachCapabilityStage.Semantic,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools", "SamWriteTools"],
            Description = "Proposes deleting a learning resource the learner owns. Nothing is deleted until the learner confirms the proposal."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.ProposePreferenceChange,
            ResultType = typeof(CoachWriteProposalResult),
            // Soft while session length and level are the reachable settings (see the handler's RiskClass).
            RiskClass = CoachToolRiskClass.WriteSoft,
            EffectClass = CoachCapabilityEffectClass.LearnerData,
            Reversal = CoachCapabilityReversal.LedgerUndo,
            Confirmation = CoachCapabilityConfirmation.Accept,
            ReceiptKind = CoachCapabilityReceiptKind.Ledger,
            Scope = CoachCapabilityScope.Account,
            RequiredStage = CoachCapabilityStage.Semantic,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools", "SamWriteTools"],
            Description = "Proposes changing one of the learner's own study settings, for the language they are studying. session_minutes is the length Today's Plan is made for from now on (5, 10, 15, 20, 30 or 45); approving it also resizes today's plan, keeping its words and resource, and one undo reverts both. Use it when the learner wants a different plan length from now on, not just today (that is a plan change). cefr_level is the level the learner says they are at now (A1 to C2, or TOPIK 1 to TOPIK 6 for Korean); use it when they tell you their level or ask you to set it. The proposal says when the change is for that language alone and not for all their languages. Every other setting is declined: tell the learner to change it in the app's own settings screen. Cannot reach the email address, the account, or any stored key."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.ProposeYouTubeImport,
            ResultType = typeof(CoachWriteProposalResult),
            RiskClass = CoachToolRiskClass.WriteHard,
            EffectClass = CoachCapabilityEffectClass.ExternalEffect,
            Reversal = CoachCapabilityReversal.None,
            Confirmation = CoachCapabilityConfirmation.Confirm,
            ReceiptKind = CoachCapabilityReceiptKind.Ledger,
            Scope = CoachCapabilityScope.Account,
            RequiredStage = CoachCapabilityStage.External,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools", "SamWriteTools"],
            Description = "Proposes importing a YouTube video's captions as a learning resource. Accepts YouTube video addresses only. Nothing is fetched or saved until the learner confirms the proposal."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.ProposeFeedback,
            ResultType = typeof(CoachWriteProposalResult),
            RiskClass = CoachToolRiskClass.WriteHard,
            EffectClass = CoachCapabilityEffectClass.ExternalEffect,
            Reversal = CoachCapabilityReversal.None,
            Confirmation = CoachCapabilityConfirmation.Confirm,
            ReceiptKind = CoachCapabilityReceiptKind.Ledger,
            Scope = CoachCapabilityScope.Account,
            RequiredStage = CoachCapabilityStage.External,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools", "SamWriteTools"],
            Description = "Proposes filing the learner's bug report or feature request about this app as a public GitHub issue, with the screen they were on attached by the app. Use it when the learner asks to log, report, or file a bug, problem, or request. Nothing is sent until the learner confirms."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.ProposeExampleSentenceEntry,
            ResultType = typeof(CoachWriteProposalResult),
            RiskClass = CoachToolRiskClass.WriteSoft,
            EffectClass = CoachCapabilityEffectClass.LearnerData,
            Reversal = CoachCapabilityReversal.LedgerUndo,
            Confirmation = CoachCapabilityConfirmation.Accept,
            ReceiptKind = CoachCapabilityReceiptKind.Ledger,
            Scope = CoachCapabilityScope.Account,
            RequiredStage = CoachCapabilityStage.Semantic,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools", "SamWriteTools"],
            Description = "Proposes adding an example sentence to one of the learner's vocabulary words. Use the sentence the learner gave, or one you wrote when they asked you to write one. Nothing is saved until the learner accepts the proposal."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.ProposeExampleSentenceEdit,
            ResultType = typeof(CoachWriteProposalResult),
            RiskClass = CoachToolRiskClass.WriteSoft,
            EffectClass = CoachCapabilityEffectClass.LearnerData,
            Reversal = CoachCapabilityReversal.LedgerUndo,
            Confirmation = CoachCapabilityConfirmation.Accept,
            ReceiptKind = CoachCapabilityReceiptKind.Ledger,
            Scope = CoachCapabilityScope.Account,
            RequiredStage = CoachCapabilityStage.Semantic,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools", "SamWriteTools"],
            Description = "Proposes changing one of the learner's example sentences, named by the identifier get_vocabulary_example_sentences returned. Nothing is saved until the learner accepts the proposal."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.ProposeExampleSentenceRemoval,
            ResultType = typeof(CoachWriteProposalResult),
            RiskClass = CoachToolRiskClass.WriteHard,
            EffectClass = CoachCapabilityEffectClass.LearnerData,
            Reversal = CoachCapabilityReversal.None,
            Confirmation = CoachCapabilityConfirmation.Confirm,
            ReceiptKind = CoachCapabilityReceiptKind.Ledger,
            Scope = CoachCapabilityScope.Account,
            RequiredStage = CoachCapabilityStage.Semantic,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools", "SamWriteTools"],
            Description = "Proposes deleting one of the learner's example sentences, named by the identifier get_vocabulary_example_sentences returned. It cannot be undone, so the learner must confirm. Nothing is deleted until they do."
        });
        Register(new CoachToolRegistration
        {
            Name = CoachToolNames.ProposePlanRegeneration,
            ResultType = typeof(CoachWriteProposalResult),
            RiskClass = CoachToolRiskClass.WriteSoft,
            EffectClass = CoachCapabilityEffectClass.LearnerData,
            Reversal = CoachCapabilityReversal.None,
            Confirmation = CoachCapabilityConfirmation.Accept,
            ReceiptKind = CoachCapabilityReceiptKind.Ledger,
            Scope = CoachCapabilityScope.Account,
            RequiredStage = CoachCapabilityStage.Semantic,
            EmbargoScope = CoachEmbargoScope.ToolResult,
            RequiredFeatures = ["SamOverlay", "SamReadTools", "SamWriteTools"],
            Description = "Proposes making a new Today's Plan for the learner, replacing the one they have, the same as Regenerate Plan on the dashboard. Use it when the learner asks for a new, fresh or another plan for today, or has no plan yet and asks for one. Pass an empty arguments object; the application fills in the rest. Not for a change to the plan's minutes, activities or focus. The new plan starts with nothing done; practice already logged stays in their history. Nothing changes until the learner accepts the proposal."
        });
    }
}
