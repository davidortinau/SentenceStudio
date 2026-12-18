using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Services;
using SentenceStudio.UI.Tests.Activities;
using SentenceStudio.WebUI.Services;
using ImportContentPage = SentenceStudio.WebUI.Pages.ImportContent;

namespace SentenceStudio.UI.Tests.Import;

/// <summary>
/// The Import page at phone width and in Korean. The header draws its primary actions only from
/// 768 px, so Import is also in the overflow menu while there is a preview to import; the
/// content-type choices and the auto-detect notes are read from the resources.
/// </summary>
public sealed class ImportContentHeaderAndTextTests : IDisposable
{
    // SetCulture changes the thread's cultures; the next test gets them back.
    private readonly System.Globalization.CultureInfo _culture = System.Globalization.CultureInfo.CurrentCulture;
    private readonly System.Globalization.CultureInfo _uiCulture = System.Globalization.CultureInfo.CurrentUICulture;

    public void Dispose()
    {
        System.Globalization.CultureInfo.CurrentCulture = _culture;
        System.Globalization.CultureInfo.CurrentUICulture = _uiCulture;
    }

    [Fact]
    public async Task BeforeAPreview_ThereIsNoImportAndNoOverflowMenu()
    {
        await using var fixture = await CreateAsync("en");
        var (id, _) = await fixture.Renderer.RenderAsync<ImportContentPage>();

        fixture.Renderer.TryGetAttribute(id, "id", "import-commit", "class", out _).Should().BeFalse();
        fixture.Renderer.TryGetAttribute(id, "id", "import-commit-menu", "class", out _).Should().BeFalse();
        fixture.Renderer.TryGetAttribute(id, "data-bs-toggle", "dropdown", "class", out _)
            .Should().BeFalse("an empty overflow menu is not drawn");
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Theory]
    [InlineData("en", "Please select at least one harvest option before continuing.")]
    [InlineData("ko", "계속하려면 최소 하나의 추출 옵션을 선택해주세요.")]
    public async Task WithAPreview_ImportIsInTheOverflowMenuToo_AndRunsTheSameCommit(string culture, string refusal)
    {
        await using var fixture = await CreateAsync(culture);
        var (id, page) = await fixture.Renderer.RenderAsync<ImportContentPage>();
        await ShowPreviewAsync(fixture, page);

        fixture.Renderer.TryGetAttribute(id, "id", "import-commit", "class", out _).Should().BeTrue("wide screens keep the header button");
        fixture.Renderer.TryGetAttribute(id, "id", "import-commit-menu", "class", out var menuClass).Should().BeTrue();
        menuClass.Should().Be("dropdown-item");

        // Nothing to harvest is chosen: the commit refuses, which shows the menu item runs it.
        await fixture.Renderer.Dispatcher.InvokeAsync(() =>
        {
            foreach (var harvest in new[] { "harvestTranscript", "harvestSentences", "harvestPhrases", "harvestWords" })
                Members.Set(page, harvest, false);
        });
        await fixture.Renderer.ClickElementAsync(id, "id", "import-commit-menu");

        fixture.Toasts.Should().ContainSingle().Which.Text.Should().Be(refusal);
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Theory]
    [InlineData("en", new[] { "Sentences", "Select content type:", "Looks like Phrases (60% confidence)", "Yes, it's Phrases", "Pick a different type" })]
    [InlineData("ko", new[] { "문장", "콘텐츠 유형 선택:", "문구(으)로 보입니다 (신뢰도 60%)", "네, 문구입니다", "다른 유형 선택", "취소" })]
    public async Task TheContentTypeChoicesAndAutoDetectNotes_AreInTheInterfaceLanguage(string culture, string[] expected)
    {
        await using var fixture = await CreateAsync(culture);
        var (id, page) = await fixture.Renderer.RenderAsync<ImportContentPage>();
        await fixture.Renderer.Dispatcher.InvokeAsync(() =>
        {
            SetEnum(page, "currentStep", "Harvest");
            Members.Set(page, "autoDetectResult", new ContentTypeDetectionResult { ContentType = ContentType.Phrases, Confidence = 0.6f });
            SetEnum(page, "autoDetectConfidenceBand", "Medium");
            Members.Set(page, "showTypeChooser", true);
        });
        await fixture.Renderer.InvokeAsync(page, "StateHasChanged");

        var text = fixture.Renderer.RenderedText(id);
        foreach (var phrase in expected)
            text.Should().Contain(phrase);
        if (culture == "ko")
        {
            foreach (var english in new[] { "Sentences", "Vocabulary", "Transcript", "Looks like", "Pick a different", "Select content type", "Cancel" })
                text.Should().NotContain(english, "a Korean interface shows no English on the Import page");
        }
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    private static async Task ShowPreviewAsync(ActivityPageFixture fixture, ImportContentPage page)
    {
        await fixture.Renderer.Dispatcher.InvokeAsync(() =>
        {
            SetEnum(page, "currentStep", "Preview");
            Members.Set(page, "previewResult", new ContentImportPreview());
        });
        await fixture.Renderer.InvokeAsync(page, "StateHasChanged");
    }

    private static void SetEnum(ImportContentPage page, string field, string value)
    {
        var info = typeof(ImportContentPage).GetField(field,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        info.SetValue(page, Enum.Parse(info.FieldType, value));
    }

    private static async Task<ActivityPageFixture> CreateAsync(string culture)
    {
        var fixture = await ActivityPageFixture.CreateAsync(services =>
        {
            services.AddSingleton<IContentImportService>(ThrowingStub<IContentImportService>.Create());
            services.AddSingleton<IImportResultStore>(ThrowingStub<IImportResultStore>.Create());
            services.AddSupplyValueFromQueryProvider();
        });
        fixture.Services.GetRequiredService<BlazorLocalizationService>().SetCulture(culture);
        return fixture;
    }
}
