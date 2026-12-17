using System.Collections;
using System.Reflection;
using Microsoft.AspNetCore.Components.Web.Virtualization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using SentenceStudio.Data;
using SentenceStudio.Models;
using SentenceStudio.Services;
using SentenceStudio.Services.DTOs;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebUI.Services;
using VocabularyPage = SentenceStudio.WebUI.Pages.Vocabulary;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// Issue 404: the web/MAUI Vocabulary page drew each row's status badge, and the search box's
/// status suggestions, from the English words the page compares internally. With the interface
/// in Korean a learner read Known, Learning and Unknown in English.
/// </summary>
public sealed class VocabularyStatusBadgeLocalizationTests
{
    private static readonly string[] EnglishStatusWords = ["Known", "Learning", "Unknown"];

    [Theory]
    [InlineData("grid")]
    [InlineData("list")]
    public async Task InKorean_EachRowsStatusBadge_IsKorean(string viewMode)
    {
        await using var fixture = await SeededFixtureAsync();
        var (id, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();
        Members.Set(page, "viewMode", viewMode);
        await ShowRowsAsync(fixture, id, page);

        var badges = BadgeTexts(fixture.Renderer, id);

        badges.Should().Contain(["알고 있음", "학습 중", "모름"], "each row says its status in the interface language");
        badges.Should().NotContain(EnglishStatusWords);
        // A badge with nothing computed in it is rendered as markup, not as an element.
        fixture.Renderer.RenderedText(id).Should().NotContain(">Known<");
    }

    [Fact]
    public async Task InKorean_TheCardsResourceCount_IsKorean()
    {
        await using var fixture = await SeededFixtureAsync();
        var (id, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();
        await ShowRowsAsync(fixture, id, page);

        var text = fixture.Renderer.RenderedText(id);

        text.Should().Contain("1개 리소스");
        text.Should().NotContain("resource(s)");
    }

    [Fact]
    public async Task InEnglish_EachRowsStatusBadge_IsUnchanged()
    {
        await using var fixture = await SeededFixtureAsync("en");
        var (id, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();
        await ShowRowsAsync(fixture, id, page);

        var badges = BadgeTexts(fixture.Renderer, id);
        badges.Should().Contain(["Learning", "Unknown"]);
        // Before issue 404 the Known badge had nothing computed in it and was rendered as markup.
        var text = fixture.Renderer.RenderedText(id);
        (badges.Contains("Known") || text.Contains(">Known<")).Should().BeTrue();
        text.Should().Contain("1 resource(s)");
    }

    /// <summary>Issue 559: the filter selects and the small-screen filter panel drew English literals.</summary>
    [Fact]
    public async Task InKorean_TheFilterControls_AreKorean()
    {
        // No row is drawn here (the list waits for a viewport), so every option and label is a filter's.
        await using var fixture = await SeededFixtureAsync();
        var (id, _) = await fixture.Renderer.RenderAsync<VocabularyPage>();

        var text = fixture.Renderer.RenderedText(id);

        foreach (var korean in new[]
        {
            "모든 단어", "연결됨", "고아 단어", "모든 상태", "알고 있음", "학습 중", "모름", "모든 리소스",
            "모든 언어", "연결", "유형", "상태", "리소스", "언어", "필터"
        })
            text.Should().Contain(korean);
        foreach (var english in new[]
        {
            "All Words", "Associated", "Orphaned", "All Status", "All Resources", "All Languages",
            "Association", "Type", "Status", "Resource", "Language", "Filters", "Known", "Learning", "Unknown"
        })
            text.Should().NotMatchRegex($@"\b{english}\b", "no filter label is left in English");
    }

    [Fact]
    public async Task InEnglish_TheFilterControls_KeepTheirWords()
    {
        await using var fixture = await SeededFixtureAsync("en");
        var (id, _) = await fixture.Renderer.RenderAsync<VocabularyPage>();

        var text = fixture.Renderer.RenderedText(id);

        text.Should().Contain("All Words").And.Contain("Orphaned").And.Contain("All Status")
            .And.Contain("All Resources").And.Contain("All Languages").And.Contain("Association")
            .And.Contain("Filters");
    }

    [Fact]
    public async Task InKorean_TheStatusSuggestions_AreKorean_AndStillInsertTheFilterValue()
    {
        await using var fixture = await SeededFixtureAsync();
        var (_, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();

        Members.Set(page, "searchQuery", "status:");
        await fixture.Renderer.InvokeAsync(page, "UpdateAutocomplete");

        var suggestions = Members.Get<List<AutocompleteSuggestion>>(page, "autocompleteSuggestions");
        suggestions.Select(s => s.DisplayText).Should().Equal("알고 있음", "학습 중", "모름");
        suggestions.Select(s => s.Value).Should().Equal(new[] { "known", "learning", "unknown" },
            "the value typed into the search box is the filter's own word");
    }

    [Theory]
    [InlineData("ko", "학습", "learning", "학습 중")]
    [InlineData("ko", "알", "known", "알고 있음")]
    [InlineData("ko", "모", "unknown", "모름")]
    [InlineData("en", "LEARN", "learning", "Learning")]
    public async Task TypingTheStartOfTheWordTheLearnerSees_FindsThatStatusSuggestion(
        string culture, string typed, string value, string label)
    {
        await using var fixture = await SeededFixtureAsync(culture);
        var (_, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();

        Members.Set(page, "searchQuery", "status:" + typed);
        await fixture.Renderer.InvokeAsync(page, "UpdateAutocomplete");

        var suggestions = Members.Get<List<AutocompleteSuggestion>>(page, "autocompleteSuggestions");
        suggestions.Should().ContainSingle();
        suggestions[0].Value.Should().Be(value);
        suggestions[0].DisplayText.Should().Be(label);
    }

    [Fact]
    public async Task InKorean_TheStatusFilterAndCounts_StillSortTheWords()
    {
        await using var fixture = await SeededFixtureAsync();
        var (_, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();

        Members.Get<int>(page, "statKnown").Should().Be(1);
        Members.Get<int>(page, "statLearning").Should().Be(1);
        Members.Get<int>(page, "statUnknown").Should().Be(1);

        Members.Set(page, "parsedQuery", fixture.Services.GetRequiredService<ISearchQueryParser>().Parse("status:learning"));
        await fixture.Renderer.InvokeAsync(page, "ApplyFilters");

        ((ICollection)Members.Get<object>(page, "filteredWords")).Count.Should().Be(1);
    }

    /// <summary>Issue 840: the sort group, the filter panel's close button and the duplicate panel drew English literals.</summary>
    [Fact]
    public async Task InKorean_TheSortGroupAndFilterCloseButton_HaveKoreanLabels()
    {
        await using var fixture = await SeededFixtureAsync();
        var (id, _) = await fixture.Renderer.RenderAsync<VocabularyPage>();

        fixture.Renderer.ElementTexts(id, "div", "aria-label", t => t == "정렬").Should().NotBeEmpty();
        fixture.Renderer.ElementTexts(id, "button", "aria-label", t => t == "닫기").Should().NotBeEmpty();
        fixture.Renderer.ElementTexts(id, "div", "aria-label", t => t == "Sort").Should().BeEmpty();
        fixture.Renderer.ElementTexts(id, "button", "aria-label", t => t == "Close").Should().BeEmpty();
    }

    [Theory]
    [InlineData("ko")]
    [InlineData("en")]
    public async Task TheDuplicatePanel_FocusedOnAWord_SpeaksTheInterfaceLanguage(string culture)
    {
        await using var fixture = await SeededFixtureAsync(culture, new ScriptedJsRuntime());
        var (id, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();
        var firstItem = Members.Get<IEnumerable>(page, "allWords").Cast<object>().First();
        var word = (VocabularyWord)firstItem.GetType().GetProperty("Word")!.GetValue(firstItem)!;
        var wordId = word.Id.ToString();

        await fixture.Renderer.InvokeAsync(page, "OpenDuplicateManagerAsync", "하나", wordId);

        var text = fixture.Renderer.RenderedText(id);
        if (culture == "ko")
        {
            text.Should().Contain("중복 찾기");
            text.Should().Contain("에 초점을 맞췄습니다");
            text.Should().Contain("이번 검사에서 일치하는 중복 기록이 없습니다.");
            foreach (var english in new[] { "Find Duplicates", "Focused on", "No duplicate records", "No duplicates found" })
                text.Should().NotContain(english);
        }
        else
        {
            text.Should().Contain("Focused on");
            text.Should().Contain("No duplicate records matched this scan.");
            text.Should().Contain("No duplicates found for '하나'.");
        }
    }

    [Fact]
    public async Task InKorean_ADuplicateGroupsFocusedAndCurrentWordBadges_AreKorean()
    {
        await using var fixture = await SeededFixtureAsync("ko", new ScriptedJsRuntime());
        // A second copy of 하나 whose native text differs, so the group is one to review.
        var (_, copies) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("하나", "a single one"));
        var (id, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();

        await fixture.Renderer.InvokeAsync(page, "OpenDuplicateManagerAsync", "하나", copies[0].Id);

        var text = fixture.Renderer.RenderedText(id);
        text.Should().Contain("강조됨").And.Contain("현재 단어");
        text.Should().NotContain(">Focused<").And.NotContain("Current word");
    }

    /// <summary>Issue 871: the Populate Lemmas and Assign Orphaned Words panels drew English titles, progress and result lines.</summary>
    [Fact]
    public async Task InKorean_PopulateLemmas_TitleProgressAndResultAreKorean()
    {
        await using var fixture = await SeededFixtureAsync();
        var (id, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();
        fixture.Ai.Hold();

        var running = fixture.Renderer.InvokeAsync(page, "PopulateLemmas");
        await fixture.Ai.Started;
        var progress = fixture.Renderer.RenderedText(id);
        fixture.Ai.Release();
        await running;
        var done = fixture.Renderer.RenderedText(id);

        progress.Should().Contain("표제어 채우기").And.Contain("배치 처리 중: 1/1...");
        done.Should().Contain("표제어 채우기 완료: 단어 3개 중 0개 업데이트됨");
        foreach (var text in new[] { progress, done })
            foreach (var english in new[] { "Populate Lemmas", "Processing", "Lemma population", "Batch error" })
                text.Should().NotContain(english);
    }

    [Fact]
    public async Task InKorean_AssignOrphanedWords_TitleAndResultsAreKorean()
    {
        await using var fixture = await SeededFixtureAsync();
        var (id, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();

        await fixture.Renderer.InvokeAsync(page, "AssignOrphanedWords");
        var none = fixture.Renderer.RenderedText(id);

        none.Should().Contain("고아 단어 할당").And.Contain("고아 단어가 없습니다.");
        none.Should().NotContain("Assign Orphaned Words").And.NotContain("No orphaned words found");

        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.VocabularyWords.Add(new VocabularyWord
            {
                Id = Guid.NewGuid().ToString(), TargetLanguageTerm = "넷", NativeLanguageTerm = "four",
                Language = "Korean", LexicalUnitType = LexicalUnitType.Word, UserProfileId = ActivityPageFixture.OwnerA,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        await fixture.Renderer.InvokeAsync(page, "AssignOrphanedWords");
        var assigned = fixture.Renderer.RenderedText(id);

        assigned.Should().Contain("고아 단어 1개를 'General Vocabulary'에 할당했습니다");
        assigned.Should().NotContain("Assigned").And.NotContain("orphaned word");
    }

    /// <summary>
    /// Issue 877: when the repository refuses the association (here the page's list is stale and
    /// names a "General Vocabulary" list recorded to another owner), the panel says so and
    /// does not claim the words were assigned.
    /// </summary>
    [Theory]
    [InlineData("en", "Could not assign the orphaned words to 'General Vocabulary'.", "Assigned")]
    [InlineData("ko", "고아 단어를 'General Vocabulary'에 할당하지 못했습니다.", "할당했습니다")]
    public async Task AssignOrphanedWords_WhenTheAssociationIsRefused_ShowsTheErrorNotTheAssignedLine(
        string culture, string expected, string notExpected)
    {
        await using var fixture = await SeededFixtureAsync(culture);
        var foreign = new LearningResource
        {
            Id = Guid.NewGuid().ToString(), Title = "General Vocabulary", MediaType = "Vocabulary List",
            Language = "Korean", UserProfileId = ActivityPageFixture.OwnerB,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        };
        var orphan = new VocabularyWord
        {
            Id = Guid.NewGuid().ToString(), TargetLanguageTerm = "넷", NativeLanguageTerm = "four",
            Language = "Korean", LexicalUnitType = LexicalUnitType.Word, UserProfileId = ActivityPageFixture.OwnerA,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        };
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.LearningResources.Add(foreign);
            db.VocabularyWords.Add(orphan);
            await db.SaveChangesAsync();
        }
        var (id, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();
        Members.Set(page, "availableResources", new List<LearningResource> { foreign });

        await fixture.Renderer.InvokeAsync(page, "AssignOrphanedWords");

        var text = fixture.Renderer.RenderedText(id);
        text.Should().Contain(expected).And.NotContain(notExpected);
        await using var check = fixture.Services.CreateAsyncScope();
        var verify = check.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        verify.ResourceVocabularyMappings.Any(m => m.VocabularyWordId == orphan.Id).Should().BeFalse();
    }

    [Fact]
    public async Task InEnglish_TheCleanupOperations_KeepTheirWords()
    {
        await using var fixture = await SeededFixtureAsync("en");
        var (id, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();

        await fixture.Renderer.InvokeAsync(page, "AssignOrphanedWords");
        fixture.Renderer.RenderedText(id).Should().Contain("Assign Orphaned Words").And.Contain("No orphaned words found.");

        await fixture.Renderer.InvokeAsync(page, "PopulateLemmas");
        fixture.Renderer.RenderedText(id).Should().Contain("Populate Lemmas")
            .And.Contain("Lemma population complete: updated 0 of 3 words");
    }

    /// <summary>Issue 876: Populate Lemmas could not read the AI's answer, so no word was updated.</summary>
    [Fact]
    public async Task PopulateLemmas_StoresTheLemmasTheAiAnswers()
    {
        await using var fixture = await SeededFixtureAsync("en");
        fixture.Ai.Respond = type => type == typeof(LemmaPopulationResponse)
            ? new LemmaPopulationResponse
            {
                Lemmas = [new() { Id = 1, Lemma = "lemma-a" }, new() { Id = 2, Lemma = "lemma-b" }, new() { Id = 3, Lemma = "lemma-c" }]
            }
            : null;
        var (id, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();

        await fixture.Renderer.InvokeAsync(page, "PopulateLemmas");

        fixture.Renderer.RenderedText(id).Should().Contain("Lemma population complete: updated 3 of 3 words");
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        (await db.VocabularyWords.Select(w => w.Lemma).ToListAsync())
            .Should().BeEquivalentTo("lemma-a", "lemma-b", "lemma-c");
    }

    [Fact]
    public async Task InKorean_MergingADuplicateGroup_ReportsInKorean()
    {
        await using var fixture = await SeededFixtureAsync("ko", new ScriptedJsRuntime());
        // A second copy of 하나 with the same meaning, so the copies merge.
        await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("하나", "one"));
        var (id, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();
        await fixture.Renderer.InvokeAsync(page, "OpenDuplicateManagerAsync", "하나", null);
        var group = Members.Get<IEnumerable>(page, "duplicateGroups").Cast<object>().First();

        await fixture.Renderer.InvokeAsync(page, "MergeDuplicateGroup", group);

        var text = fixture.Renderer.RenderedText(id);
        text.Should().Contain("'하나' 병합됨: 1개 유지, 1개 삭제");
        foreach (var english in new[] { "Merged", "Merging group", "duplicate record(s)", "Error merging" })
            text.Should().NotContain(english);
        fixture.Toasts.Select(m => m.Text).Should().Contain("'하나'의 중복 기록 1개를 병합했습니다.");
    }

    /// <summary>
    /// Issue 871: a merge that fails leaves the group's in-flight status on the duplicate panel
    /// beside its error line; both are in the interface language.
    /// </summary>
    [Fact]
    public async Task InKorean_AFailedGroupMerge_ShowsTheMergingStatusAndErrorInKorean()
    {
        await using var fixture = await SeededFixtureAsync("ko", new ScriptedJsRuntime());
        await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("하나", "one"));
        var (id, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();
        await fixture.Renderer.InvokeAsync(page, "OpenDuplicateManagerAsync", "하나", null);
        var group = Members.Get<IEnumerable>(page, "duplicateGroups").Cast<object>().First();

        await BreakTheWordTableAsync(fixture);
        await fixture.Renderer.InvokeAsync(page, "MergeDuplicateGroup", group);

        var text = fixture.Renderer.RenderedText(id);
        text.Should().Contain("그룹 병합 중: 하나...").And.Contain("'하나' 병합 중 오류가 발생했습니다: ");
        text.Should().NotContain("Merging group").And.NotContain("Error merging");
    }

    [Fact]
    public async Task InKorean_ShowMoreDuplicates_ButtonStatusAndErrorAreKorean()
    {
        await using var fixture = await SeededFixtureAsync("ko", new ScriptedJsRuntime());
        await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("하나", "one"));
        var (id, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();
        await fixture.Renderer.InvokeAsync(page, "OpenDuplicateManagerAsync", null, null);
        // Two review groups the page has not loaded yet, as after a scan with more than a page of them.
        Members.Set(page, "duplicateReviewGroupCount", 2 + Members.Get<IEnumerable>(page, "duplicateGroups").Cast<object>().Count());
        await fixture.Renderer.InvokeAsync(page, "StateHasChanged");

        var before = fixture.Renderer.RenderedText(id);
        before.Should().MatchRegex(@"더 보기 \(\d+개 남음\)");
        before.Should().NotContain("Show more").And.NotContain("remaining");

        await BreakTheWordTableAsync(fixture);
        await fixture.Renderer.InvokeAsync(page, "ShowMoreDuplicates");

        var failed = fixture.Renderer.RenderedText(id);
        failed.Should().Contain("중복 그룹을 더 불러오는 중...").And.Contain("중복 그룹을 더 불러오는 중 오류가 발생했습니다: ");
        failed.Should().NotContain("Loading more duplicate groups").And.NotContain("Error loading more");
    }

    [Fact]
    public async Task InKorean_AFailedDuplicateScanAndOrphanRead_SayErrorInKorean()
    {
        await using var fixture = await SeededFixtureAsync("ko", new ScriptedJsRuntime());
        var (id, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();
        await BreakTheWordTableAsync(fixture);

        await fixture.Renderer.InvokeAsync(page, "OpenDuplicateManagerAsync", null, null);
        var scan = fixture.Renderer.RenderedText(id);
        await fixture.Renderer.InvokeAsync(page, "AssignOrphanedWords");
        var orphans = fixture.Renderer.RenderedText(id);

        scan.Should().Contain("오류: ");
        orphans.Should().Contain("고아 단어 할당").And.Contain("오류: ");
        foreach (var text in new[] { scan, orphans })
            text.Should().NotContain("Error: ");
    }

    [Theory]
    [InlineData("ko", "이번 검사에서 일치하는 중복 기록이 없습니다.", "중복 검색 중...", "오류: ")]
    [InlineData("en", "No duplicate records matched this scan.", "Scanning for duplicates...", "Error: ")]
    public async Task AFailedDuplicateScan_ShowsTheError_NotThatNoDuplicatesMatched(
        string culture, string noMatches, string scanning, string error)
    {
        await using var fixture = await SeededFixtureAsync(culture, new ScriptedJsRuntime());
        var (id, page) = await fixture.Renderer.RenderAsync<VocabularyPage>();
        await BreakTheWordTableAsync(fixture);

        await fixture.Renderer.InvokeAsync(page, "OpenDuplicateManagerAsync", null, null);

        var text = fixture.Renderer.RenderedText(id);
        text.Should().Contain(error);
        text.Should().NotContain(noMatches);
        text.Should().NotContain(scanning);
    }

    /// <summary>A real storage failure: every later read or write of the words throws.</summary>
    private static async Task BreakTheWordTableAsync(ActivityPageFixture fixture)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var table = db.Model.FindEntityType(typeof(VocabularyWord))!.GetTableName();
        // The name is the model's own table name, not input.
        var rename = "ALTER TABLE \"" + table + "\" RENAME TO \"" + table + "_unavailable\"";
        await db.Database.ExecuteSqlRawAsync(rename);
    }

    /// <summary>Three words of the learner's: one Known by score, one being learned, one never practised.</summary>
    internal static async Task<ActivityPageFixture> SeededFixtureAsync(string culture = "ko", IJSRuntime? js = null)
    {
        var fixture = await ActivityPageFixture.CreateAsync(services =>
        {
            services.AddSingleton<ISearchQueryParser, SearchQueryParser>();
            services.AddSingleton(js ?? ThrowingStub<IJSRuntime>.Create());
        });
        fixture.Services.GetRequiredService<BlazorLocalizationService>().SetCulture(culture);
        var (_, words) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA,
            ("하나", "one"), ("둘", "two"), ("셋", "three"));
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.VocabularyProgresses.AddRange(
            new VocabularyProgress
            {
                VocabularyWordId = words[0].Id, UserId = ActivityPageFixture.OwnerA,
                MasteryScore = 1f, ProductionInStreak = 10, TotalAttempts = 10, CorrectAttempts = 10
            },
            new VocabularyProgress
            {
                VocabularyWordId = words[1].Id, UserId = ActivityPageFixture.OwnerA,
                MasteryScore = 0.3f, TotalAttempts = 2, CorrectAttempts = 1
            });
        await db.SaveChangesAsync();
        return fixture;
    }

    /// <summary>
    /// The list is virtualized and draws no row until the browser reports the viewport. This
    /// reports one, as the page's script would, so the rows are drawn.
    /// </summary>
    internal static async Task ShowRowsAsync(ActivityPageFixture fixture, int pageId, object page)
    {
        await fixture.Renderer.InvokeAsync(page, "StateHasChanged");
        var list = fixture.Renderer.FindComponent(pageId, c => c.GetType().IsGenericType
            && c.GetType().GetGenericTypeDefinition() == typeof(Virtualize<>))
            ?? throw new InvalidOperationException("The page drew no virtualized list.");
        var callbacks = list.GetType().GetInterfaces().Single(i => i.Name == "IVirtualizeJsCallbacks");
        var spacerVisible = callbacks.GetMethod("OnBeforeSpacerVisible")!;
        // An empty spacer above the rows and a viewport tall enough for all of them.
        var viewport = spacerVisible.GetParameters()
            .Select(p => p.ParameterType != typeof(float) ? Activator.CreateInstance(p.ParameterType)
                : p.Name == "containerSize" ? 2000f : 0f)
            .ToArray();
        await fixture.Renderer.Dispatcher.InvokeAsync(() => spacerVisible.Invoke(list, viewport));
    }

    private static List<string> BadgeTexts(ActivityTestRenderer renderer, int pageId) =>
        renderer.ElementTexts(pageId, "span", "class", value => value.Split(' ').Contains("badge"));
}
