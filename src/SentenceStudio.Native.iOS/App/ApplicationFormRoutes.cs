namespace SentenceStudio.Native.iOS.App;

/// <summary>
/// Library routes: the Library root is a list; each row pushes its page (Resources,
/// Vocabulary, Skills, Minimal Pairs), and the page's editor is pushed above it.
/// </summary>
internal static class ApplicationFormRoutes
{
    internal const string LibraryResources = "library-resources";
    internal const string ResourceForm = "resource-form";
    internal const string Skills = "skills";
    internal const string SkillForm = "skill-form";
    internal const string Vocabulary = "vocabulary";
    internal const string VocabularyWordForm = "vocabulary-word-form";
    internal const string RecentLookups = "recent-lookups";
    internal const string VocabularyDuplicates = "vocabulary-duplicates";
    internal const string MinimalPairs = "minimal-pairs";
    internal const string MinimalPairsChild = "minimal-pairs-child";

    /// <summary>
    /// The resource form is pushed above the Resources page, or straight above the
    /// Library root when Study opens a resource; it is always the top route.
    /// </summary>
    internal static bool ShouldPopResourceForm(
        bool formMounted, IReadOnlyList<string> path) =>
        formMounted && path.Count > 0 && path[^1] == ResourceForm;

    /// <summary>
    /// A Study page the app closes by itself (the quiz after Done, an activity after its own
    /// exit) is still on the stack when the controller has already left it. While an action is
    /// running the stack refuses a pop ("Back navigation is disabled while this operation is in
    /// progress"), and the action that closed the page is still running when Study announces
    /// its reload and the scene is drawn again. The pop waits for the update that follows the
    /// action's end, which always comes (Captain's phone, 2026-11-30: Done on the quiz was
    /// shown as an unknown error on Study).
    /// </summary>
    internal static bool MustWaitToPopClosedPage(bool canNavigateBack, int depth) =>
        depth > 0 && !canNavigateBack;

    internal static bool ShouldPopSkillForm(
        bool formOpen, bool formMounted, bool canNavigateBack,
        IReadOnlyList<string> path) =>
        !formOpen && formMounted && canNavigateBack
        && path.Count == 2 && path[0] == Skills && path[1] == SkillForm;

    /// <summary>
    /// The word editor sits above the Vocabulary list, or above the duplicate page when its Edit
    /// opened the word; it is always the top route.
    /// </summary>
    internal static bool ShouldPopVocabularyWordForm(
        bool formOpen, bool formMounted, bool canNavigateBack,
        IReadOnlyList<string> path) =>
        !formOpen && formMounted && canNavigateBack
        && path.Count >= 2 && path[0] == Vocabulary
        && path[^1] == VocabularyWordForm;
}
