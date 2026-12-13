using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using SentenceStudio.Native.Features.Lookups;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// Recent lookups on iOS (Captain 2026-11-04, decision 4 B): a SwiftUI page pushed above the
/// Vocabulary list from its toolbar, on the shared coordinator, with an automation ID on every
/// control. Behavior is covered by NativeLookupHistoryTests on the shared coordinator.
/// </summary>
public sealed class NativeRecentLookupsContractTests
{

    [Fact]
    public void AutomationIds_AreStableAndSafe()
    {
        Assert.Equal("lk-0a1b", RecentLookupsAccess.Key("lk:0a1b"));
        Assert.Equal("native.vocabulary.lookups.open", RecentLookupsAccess.Open);
    }

    private static string Source(string relativePath) => File.ReadAllText(
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(CurrentFile())!,
            "../../src/SentenceStudio.Native.iOS", relativePath)));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
