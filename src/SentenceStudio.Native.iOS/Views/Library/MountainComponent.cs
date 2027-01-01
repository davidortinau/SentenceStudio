using System.Globalization;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.Features.WordMountain;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.Native.iOS.Views.Library;

/// <summary>
/// The Library's "Your mountain": a dot for each word met, by source, by practice or over time. What can be done stands under
/// it, and nothing there moves it: its height comes from the window alone.
/// </summary>
internal sealed class MountainComponent : Component, IDisposable
{
    private const string Prefix = "native.mountain";
    private const double HoldSeconds = 0.18;
    private const string OverTime = "OverTime";

    private readonly AppController _controller;
    private readonly MountainPicture _picture;
    private readonly MountainOverTime _time;
    // Made anew: the language of the app can change while it runs.
    private static MountainText Say => new(AppController.Text, CultureInfo.CurrentUICulture);
    private double _width, _height;
    private bool? _held;
    private (Mountain Mountain, ColorScheme Scheme, string Theme, byte[] Circles, string Layers)? _miniature;

    internal MountainComponent(AppController controller)
    {
        _controller = controller;
        _picture = new(controller);
        _time = new(controller);
    }

    /// <summary>The app left the screen.</summary>
    internal void StandStill() => _time.StandStill();

    public void Dispose() => _time.Dispose();

    internal void Update()
    {
        Render("mountain");
        _picture.Render("mountain-picture");
        _time.Update();
    }

    // A finger that moves at once scrolls the page. One that rests on the mountain for a moment picks, the lens follows
    // it, and the page stands still until it lifts. The gesture is the page's: on the picture, no scroll could start there.
    private void Hold(CoreGraphics.CGPoint at)
    {
        var first = _held is null;
        // Over time has no word to pick.
        if (_held == false || _time.Player is not null)
            return;
        _held = _picture.Follow(at, first);
        if (first && _held == true)
            Render("mountain-held");
    }

    private void LetGo()
    {
        var held = _held == true;
        _held = null;
        if (held)
            Render("mountain-held");
    }

    protected override Element Body()
    {
        var style = _controller.PageStyle;
        var browser = _controller.Mountain;
        var wide = _controller.IsRegularWidth;
        var page = new Scroll(Prefix + ".page")
        {
            // A phone's page has its bar; beside the list the row there is the title.
            Title = wide ? string.Empty : Say.Title,
            TitleDisplayMode = "inline",
            Spacing = LayoutMetrics.PageGap,
            Padding = LayoutMetrics.CardInset,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children = browser is null ? [] : [.. Content(style, browser)],
        };
        return new Sheet(Prefix + ".sort.sheet")
        {
            Destination = browser is { IsSorting: true } ? SortingPage(style, browser) : null,
            Detents = "large",
            Dismissed = reason =>
            {
                if (!DismissReason.ByApp(reason))
                    browser?.CloseSorting();
            },
            Children = [WithViews(browser, page.ScrollDisabled(_held == true)
                .Gesture(HoldSeconds, Hold, _ => LetGo(), CoordinateSpace.Global).OnGeometryChange(size =>
            {
                if (Math.Abs(size.Width - _width) < 0.5 && Math.Abs(size.Height - _height) < 0.5)
                    return;
                (_width, _height) = (size.Width, size.Height);
                Render("mountain-size");
                _time.Update();
            }))],
        };
    }

    private Element WithViews(AppMountainBrowser? browser, Element page) => new VStack(Prefix + ".whole")
    {
        Spacing = 0,
        Children = browser?.Mountain is { Met: > 0 }
            ? [Views(browser).Padding(new EdgeInsets(8, LayoutMetrics.CardInset, 8, LayoutMetrics.CardInset)), page] : [page],
    }.Background(AppColors.Page.ToColor());

    // Outside the page that is held: the system's segmented control gets no touch under a gesture of an element around it.
    private Picker Views(AppMountainBrowser browser) => new(Prefix + ".view")
    {
        Title = Say.Title,
        Style = "segmented",
        Selection = browser.IsOverTime ? OverTime : browser.View.ToString(),
        Options =
        [
            new PickerOption { Value = nameof(MountainView.BySource), Title = Say.BySource },
            new PickerOption { Value = nameof(MountainView.ByPractice), Title = Say.ByPractice },
            new PickerOption { Value = OverTime, Title = Say.OverTime },
        ],
        Changed = value =>
        {
            if (value == OverTime)
                _controller.ShowMountainOverTime();
            else
                _controller.UseMountain(open => open.Show(Enum.Parse<MountainView>(value)));
        },
    };

    private IEnumerable<Element> Content(AppStyle style, AppMountainBrowser browser)
    {
        if (browser.Mountain is not { } mountain)
        {
            yield return browser.HasFailed ? Failed(style) : new Surface(Prefix + ".loading")
            {
                FlexibleWidth = true,
                FrameAlignment = "center",
                PaddingTop = 96,
                Children = [new Progress(Prefix + ".loading.progress") { Title = string.Empty, AccessibilityText = AppController.Text("Common_Loading") }],
            };
            yield break;
        }
        if (mountain.Met == 0)
        {
            yield return Empty(style);
            yield break;
        }
        if (_controller.IsLibraryIntroducedOnMountain)
            foreach (var card in AppIntroduction.Card(_controller, IntroducedTab.Library, style))
                yield return card;
        // Large text has no room in the corner beside the peak: the numbers go over the mountain.
        var beside = style.TextScale <= 1.2;
        // The view before stays until the words' past is read, in the same place and as large.
        var isPlayed = _time.Player is not null;
        var controls = isPlayed ? _time.Controls(style, Math.Max(0, _width - 2 * LayoutMetrics.CardInset),
            _height - LayoutMetrics.CardInset - LayoutMetrics.PageGap - RoomHeight(style, beside), hasMonth: beside) : null;
        var numbers = isPlayed ? _time.NumbersOver : Numbers(style, Say, Prefix, mountain.Met, mountain.Known);
        if (!beside)
            yield return numbers;
        var picture = isPlayed ? _time.Picture : new ComponentHost(Prefix + ".picture.host", _picture);
        yield return new CustomLayout(Prefix + ".room")
        {
            Layout = AppOverlayLayout.Instance,
            Children = beside ? [numbers.AllowsHitTesting(false), picture] : [picture],
        }.Frame(maxWidth: double.PositiveInfinity).Frame(height: RoomHeight(style, beside)).OnGeometryChange(size => _time.SetRoom(size.Width, size.Height));
        if (browser.NoticeKey is { } notice && !browser.IsSorting)
            yield return style.Alert(Prefix + ".notice", AppController.Text(notice), NativeMessageKind.Warning, compact: true);
        if (controls is not null)
            yield return controls;
        else if (browser is { IsOverTime: true, OverTimeFailed: true })
            yield return TimeFailed(style);
        else if (browser is { IsOverTime: true, IsOverTimeLater: true })
            yield return style.Text(Prefix + ".time.later", Say.OverTimeLater(browser.OverTimeFrom, DateOnly.FromDateTime(DateTime.Now)), TextRole.Body1);
        else if (browser.PickedWord is { } word)
            yield return Card(style, browser, word);
        else if (browser.View == MountainView.BySource)
            yield return Sources(style, browser, mountain);
        else
            yield return Practice(style, browser, mountain);
    }

    /// <summary>
    /// As tall as its width makes the triangle, and on a wide window so that what stands under it is in view too.
    /// Only the window and the text size decide it, so a card that opens does not move a dot.
    /// </summary>
    private double RoomHeight(AppStyle style, bool beside)
    {
        var width = Math.Max(0, _width - 2 * LayoutMetrics.CardInset);
        // A little flatter on a phone, so that what belongs to a lit source ends above the tab bar.
        var full = width * (_controller.IsRegularWidth ? 0.88 : 0.8);
        if (!_controller.IsRegularWidth && !style.IsPhoneOnItsSide)
            return Math.Max(180, full);
        var rest = 44 + 170 * Math.Max(1, style.TextScale) + (beside ? 0 : 100);
        return Math.Max(220, Math.Min(full, _height - rest));
    }

    /// <param name="month">The week's month, over time.</param>
    internal static Element Numbers(AppStyle style, MountainText say, string prefix, int met, int known, string? month = null)
    {
        var (number, label) = say.Met(met);
        return new VStack(prefix + ".numbers")
        {
            Alignment = HorizontalAlignment.Leading,
            Children =
            [
                new Text(prefix + ".number") { Value = number }
                    .Font(style.SizedFont(40 * Math.Min(1.5, style.TextScale), 800, heading: true)).ForegroundStyle(AppColors.Text.ToColor()),
                style.Text(prefix + ".number.label", label, TextRole.Body1Bold),
                style.Text(prefix + ".number.known", say.Known(known), TextRole.Body1, AppTextTone.Secondary),
                .. month is null ? Array.Empty<Element>() : [style.Text(prefix + ".month", month, TextRole.Body1Bold, color: AppColors.PrimaryText)],
            ],
        }
        // The mountain itself says both numbers.
        .AccessibilityElement(AccessibilityChildBehavior.Ignore).WithAccessibilityHidden(true);
    }

    // ------------------------------------------------------------------ under the mountain

    private Element Sources(AppStyle style, AppMountainBrowser browser, Mountain mountain)
    {
        var room = Math.Max(1, _width - 2 * LayoutMetrics.CardInset);
        var columns = Math.Clamp((int)(room / (160 * Math.Max(1, style.TextScale))), 1, 3);
        var lit = browser.Choice == MountainChoice.Source ? mountain.Sources.FirstOrDefault(source => source.Source == browser.Source) : null;
        return new Surface(Prefix + ".sources")
        {
            Spacing = LayoutMetrics.PageGap,
            FlexibleWidth = true,
            Children =
            [
                new VGrid(Prefix + ".sources.grid")
                {
                    Columns = columns,
                    Spacing = LayoutMetrics.ItemGap,
                    RowSpacing = LayoutMetrics.ItemGap,
                    Children = [.. mountain.Sources.Select(source => SourceButton(style, source, ReferenceEquals(source, lit)))],
                },
                lit is not null ? Lit(style, lit) : browser.Choice == MountainChoice.Words ? LitToday(style, mountain, browser.Light) : Legend(style),
            ],
        };
    }

    private Element SourceButton(AppStyle style, MountainSource source, bool lit)
    {
        var id = $"{Prefix}.source.{source.Source ?? WordSources.Unsorted}";
        // The lit one is filled with the text's colour, and written in the page's.
        var ink = lit ? AppColors.Page : AppColors.Text;
        Element name = style.Text(id + ".name", AppController.Text(WordSources.ShortTextKey(source.Source) ?? WordSources.TextKey(null)),
            TextRole.Body1Strong, color: ink);
        Element count = style.Text(id + ".count", source.Met.ToString("N0", CultureInfo.CurrentCulture), TextRole.Body1, color: ink);
        // Very large text has no room for the count beside the name.
        Element[] said = NativeAdaptiveLayout.RowsStack(_width, style.TextScale)
            ? [new VStack(id + ".said") { Alignment = HorizontalAlignment.Leading, Children = [name, count] }.Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading)]
            : [name.Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading), count];
        return new ActionButton(id)
        {
            Style = "plain",
            AccessibilityText = Say.Spoken(source),
            AccessibilitySelected = lit,
            Action = () => _controller.UseMountain(browser => browser.LightSource(source.Source)),
            Children = [((Element)new Surface(id + ".box")
            {
                Axis = "horizontal",
                Spacing = LayoutMetrics.ItemGap,
                FlexibleWidth = true,
                MinHeight = LayoutMetrics.MinimumTouchHeight,
                PaddingTop = 6,
                PaddingBottom = 6,
                PaddingLeading = 12,
                PaddingTrailing = 12,
                CornerRadius = 12,
                FillLight = lit ? AppColors.Text.Light : string.Empty,
                FillDark = lit ? AppColors.Text.Dark : string.Empty,
                BorderLight = lit ? AppColors.Text.Light : AppColors.Border.Light,
                BorderDark = lit ? AppColors.Text.Dark : AppColors.Border.Dark,
                BorderWidth = 1,
                Children =
                [
                    AppSourceMark.Resource(id + ".mark", source.Source, _controller.Appearance, style.TextScale),
                    .. said,
                ],
            }).ContentShape(Shape.Rectangle)],
        };
    }

    private Element Legend(AppStyle style)
    {
        var (met, known) = Say.Legend;
        var size = Math.Round(14 * style.TextScale);
        Element Sign(string id, string value, bool filled) => new HStack(Prefix + id)
        {
            Spacing = 6,
            Children = [AppSourceMark.Sign(Prefix + id + ".mark", AppColors.Text, filled, size), style.Text(Prefix + id + ".text", value, TextRole.Body1)],
        };
        return AppFlowLayout.Make(Prefix + ".legend", 16, 4,
        [
            style.Text(Prefix + ".hint", Say.Hint, TextRole.Body1, AppTextTone.Secondary), Sign(".legend.met", met, false), Sign(".legend.known", known, true),
        ]);
    }

    private Element Lit(AppStyle style, MountainSource source) => new Surface(Prefix + ".lit")
    {
        Spacing = LayoutMetrics.ItemGap,
        FlexibleWidth = true,
        Children =
        [
            style.Text(Prefix + ".lit.counts", Say.Spoken(source), TextRole.Body1),
            AppFlowLayout.Make(Prefix + ".lit.actions", LayoutMetrics.ItemGap, LayoutMetrics.ItemGap,
            [
                SeeList(style),
                .. source.Source is null ? [style.Button(Prefix + ".sort", Say.Sort, OpenSorting, AppButtonRole.Primary)] : Array.Empty<Element>(),
            ]),
        ],
    };

    /// <summary>Today's words, lit from Study's small mountain.</summary>
    private Surface LitToday(AppStyle style, Mountain mountain, MountainLight light) => new(Prefix + ".lit")
    {
        Spacing = LayoutMetrics.ItemGap,
        FlexibleWidth = true,
        Children =
        [
            style.Text(Prefix + ".lit.counts", Say.TodayLit(mountain, light), TextRole.Body1),
            AppFlowLayout.Make(Prefix + ".lit.actions", LayoutMetrics.ItemGap, LayoutMetrics.ItemGap,
            [
                style.Button(Prefix + ".show-all", Say.ShowAll, () => _controller.UseMountain(browser => browser.ShowAll()), AppButtonRole.Outline),
                SeeList(style),
            ]),
        ],
    };

    private ActionButton SeeList(AppStyle style) =>
        style.Button(Prefix + ".list", Say.SeeList, _controller.SeeMountainList, AppButtonRole.Outline, !_controller.IsBusy);

    private Element Practice(AppStyle style, AppMountainBrowser browser, Mountain mountain)
    {
        var old = browser.OldOnes;
        var notKnown = mountain.Met - mountain.Known;
        var lit = browser.Choice == MountainChoice.NotKnown;
        var buttons = new List<Element>();
        if (old.Count > 0)
            buttons.Add(style.Button(Prefix + ".bring-back", Say.BringBack(old.Count), () => _controller.PracticeFromMountain(old),
                AppButtonRole.Primary, !_controller.IsBusy));
        if (notKnown > 0)
            buttons.Add(style.Button(Prefix + ".not-known", Say.NotKnownCount(notKnown),
                () => _controller.UseMountain(open => open.LightNotKnown()), lit ? AppButtonRole.Secondary : AppButtonRole.Outline, selected: lit));
        if (lit)
            buttons.Add(SeeList(style));
        return new Surface(Prefix + ".practice")
        {
            Spacing = LayoutMetrics.PageGap,
            FlexibleWidth = true,
            Children =
            [
                style.Text(Prefix + ".practice.explained", Say.PracticeExplained, TextRole.Body1),
                AppFlowLayout.Make(Prefix + ".practice.actions", LayoutMetrics.ItemGap, LayoutMetrics.ItemGap, [.. buttons]),
            ],
        };
    }

    // ------------------------------------------------------------------ the picked word

    private Element Card(AppStyle style, AppMountainBrowser browser, MountainWord word)
    {
        const string key = Prefix + ".word";
        var card = Say.Card(word, DateOnly.FromDateTime(DateTime.Now), time => time.ToLocalTime());
        Element Round(string id, string symbol, string name, Action action) => new ActionButton(key + id)
        {
            Style = "plain",
            AccessibilityText = name,
            Action = action,
            Children = [((Element)AppStyle.Glyph(key + id + ".symbol", symbol, AppColors.Text, size: 18))
                .Frame(minWidth: LayoutMetrics.MinimumTouchHeight, minHeight: LayoutMetrics.MinimumTouchHeight).ContentShape(Shape.Rectangle)],
        };
        var language = _controller.Dashboard.TargetLanguage ?? string.Empty;
        Element names = new VStack(key + ".names")
        {
            Alignment = HorizontalAlignment.Leading,
            Spacing = 2,
            Children =
            [
                style.Text(key + ".term", card.Term, TextRole.Title1, heading: true, weight: 700, speechLanguage: language),
                .. card.Meaning.Length == 0 ? Array.Empty<Element>() : [style.Text(key + ".meaning", card.Meaning, TextRole.Body1)],
            ],
        };
        Element steps = new HStack(key + ".steps")
        {
            Spacing = 0,
            Children =
            [
                Round(".previous", "chevron.left", Say.PreviousWord, () => browser.Step(-1)),
                Round(".next", "chevron.right", Say.NextWord, () => browser.Step(1)),
                Round(".close", "xmark", AppController.Text("Common_Close"), browser.ClosePicked),
            ],
        };
        var stack = NativeAdaptiveLayout.RowsStack(_width, style.TextScale);
        var actions = new List<Element>();
        if (MountainPractice.CanPractice(word))
            actions.Add(style.Button(key + ".practice", Say.PracticeIt, () => _controller.PracticeFromMountain([word.Id]), enabled: !_controller.IsBusy));
        actions.Add(style.Button(key + ".open", Say.OpenWord, () => _controller.OpenMountainWord(word.Id), AppButtonRole.Outline, !_controller.IsBusy));
        return style.Card(key,
        [
            stack ? new VStack(key + ".top") { Alignment = HorizontalAlignment.Leading, Children = [steps, names] }
                : new HStack(key + ".top") { Alignment = VerticalAlignment.Top, Children = [names, new Spacer(key + ".top.spacer"), steps] },
            new HStack(key + ".state")
            {
                Spacing = LayoutMetrics.ItemGap,
                Children =
                [
                    AppSourceMark.Word(key + ".mark", word.Source, word.IsKnown, _controller.Appearance, style.TextScale),
                    style.Text(key + ".state.text", card.State, TextRole.Body1Strong),
                ],
            },
            style.Text(key + ".facts", $"{card.Source}. {card.Practiced}.", TextRole.Body1, AppTextTone.Secondary),
            AppFlowLayout.Make(key + ".actions", LayoutMetrics.ItemGap, LayoutMetrics.ItemGap, [.. actions]),
        ]);
    }

    // ------------------------------------------------------------------ nothing to show

    private Element Failed(AppStyle style) => new Surface(Prefix + ".failed")
    {
        Spacing = LayoutMetrics.PageGap,
        PaddingTop = 48,
        FlexibleWidth = true,
        Children =
        [
            style.Alert(Prefix + ".failed.text", AppController.Text("NativeVocabulary_LoadFailed"), NativeMessageKind.Error),
            style.Button(Prefix + ".retry", AppController.Text("Common_Retry"), _controller.RetryMountain, AppButtonRole.Secondary),
        ],
    };

    private Element TimeFailed(AppStyle style) => new Surface(Prefix + ".time.failed")
    {
        Spacing = LayoutMetrics.ItemGap,
        FlexibleWidth = true,
        Children =
        [
            style.Alert(Prefix + ".time.failed.text", Say.OverTimeFailed, NativeMessageKind.Error),
            style.Button(Prefix + ".time.retry", AppController.Text("Common_Retry"), _controller.ShowMountainOverTime, AppButtonRole.Secondary),
        ],
    };

    private Element Empty(AppStyle style) => new Surface(Prefix + ".empty")
    {
        Spacing = LayoutMetrics.PageGap,
        PaddingTop = 96,
        Alignment = "center",
        FlexibleWidth = true,
        FrameAlignment = "center",
        Children =
        [
            style.Text(Prefix + ".empty.text", AppController.Text("Vocabulary_NoWordsYet"), TextRole.Body1, AppTextTone.Secondary),
            style.Button(Prefix + ".empty.add", AppController.Text("Library_AddWord"), _controller.OpenNewWord),
        ],
    };

    // ------------------------------------------------------------------ sorting

    private void OpenSorting()
    {
        if (_controller.Mountain is { } browser && _controller.Auth.UserId is { Length: > 0 } owner)
            browser.OpenSortingAsync(owner).Observe(_controller.ReportMountainFailure);
    }

    /// <summary>The resources behind the words not sorted, each with the six choices, and the words in no resource.</summary>
    private NavigationStack SortingPage(AppStyle style, AppMountainBrowser browser)
    {
        const string key = Prefix + ".sort";
        var owner = _controller.Auth.UserId ?? string.Empty;
        var text = AppController.Text;
        var sections = new List<Section>();
        var notes = new List<Element>();
        if (browser.NoticeKey is { } notice)
            notes.Add(style.Text(key + ".notice", text(notice), TextRole.Body1, AppTextTone.Danger));
        if (browser.Put is { } put)
            notes.Add(style.Text(key + ".put", Say.PutDone(put.Words, put.Resource, browser.PutSkipped), TextRole.Body1, AppTextTone.Success));
        if (browser.Unsorted is not { } unsorted)
            notes.Add(new Progress(key + ".loading") { Title = string.Empty, AccessibilityText = text("Common_Loading") });
        else
        {
            notes.Add(style.Text(key + ".hint", unsorted.Resources.Count > 0 ? Say.SortHint : Say.SortDone, TextRole.Body1, AppTextTone.Secondary));
            if (unsorted.Resources.Count > 0)
                sections.Add(new Section(key + ".resources")
                {
                    Children = [.. unsorted.Resources.Select(resource => SortRow(style, browser, owner, resource))],
                });
            if (unsorted.WithoutResource.Count > 0)
                sections.Add(WithoutResource(style, browser, owner, unsorted.WithoutResource.Count));
        }
        sections.Insert(0, new Section(key + ".notes") { Children = [.. notes] });
        return new NavigationStack(key + ".stack")
        {
            Children = [new Toolbar(key + ".toolbar")
            {
                Children =
                [
                    new Form(key + ".screen")
                    {
                        Title = text(WordSources.TextKey(null)),
                        TitleDisplayMode = "inline",
                        BackgroundLight = AppColors.Page.Light,
                        BackgroundDark = AppColors.Page.Dark,
                        RowBackgroundLight = AppColors.Card.Light,
                        RowBackgroundDark = AppColors.Card.Dark,
                        Children = [.. sections],
                    },
                    new ToolbarItem(key + ".done.item")
                    {
                        Placement = "confirmationAction",
                        Children = [new ActionButton(key + ".done") { Title = text("Common_Done"), Action = browser.CloseSorting }],
                    },
                ],
            }],
        };
    }

    private Element SortRow(AppStyle style, AppMountainBrowser browser, string owner, UnsortedResource resource)
    {
        var id = $"{Prefix}.sort.resource.{resource.Id}";
        var words = string.Format(CultureInfo.CurrentCulture, AppController.Text("Vocabulary_WordCount"), resource.Words.ToString("N0", CultureInfo.CurrentCulture));
        return new Surface(id)
        {
            Spacing = 2,
            FlexibleWidth = true,
            Children =
            [
                style.Text(id + ".title", resource.Title, TextRole.Body1Strong),
                style.Text(id + ".words", string.IsNullOrWhiteSpace(resource.MediaType) ? words : $"{words} · {resource.MediaType}", TextRole.Body1, AppTextTone.Secondary),
                SourceMenu(style, id + ".source", AppController.Text("WordSource_Question"), !browser.IsSaving, $"{resource.Title}, {AppController.Text("WordSource_Question")}",
                    WordSources.All.Select(kind => (kind, AppController.Text(WordSources.TextKey(kind)))),
                    kind => browser.SetSourceAsync(owner, resource.Id, kind).Observe(_controller.ReportMountainFailure)),
            ],
        };
    }

    private Section WithoutResource(AppStyle style, AppMountainBrowser browser, string owner, int words)
    {
        const string key = Prefix + ".sort.without";
        return new Section(key)
        {
            Children =
            [
                style.Text(key + ".text", Say.WithoutResource(words), TextRole.Body1),
                .. browser.Targets.Count == 0 ? Array.Empty<Element>() : [SourceMenu(style, key + ".put", Say.PutInResource, !browser.IsSaving, Say.PutInResource,
                    browser.Targets.Select(target => (target.Id, target.Title)),
                    target => browser.PutInAsync(owner, target).Observe(_controller.ReportMountainFailure))],
                new ActionButton(key + ".list") { Style = "plain", Action = _controller.SeeMountainList, Children = [Act(style, key + ".list", Say.SeeList)] },
            ],
        };
    }

    /// <summary>What a row of the sorting page can do, in the colour of something to tap and tall enough to.</summary>
    private static Element Act(AppStyle style, string id, string title, string? symbol = null) => ((Element)new HStack(id + ".label")
    {
        Spacing = 6,
        Children =
        [
            style.Text(id + ".label.text", title, TextRole.Body1, color: AppColors.PrimaryText),
            .. symbol is null ? Array.Empty<Element>() : [AppStyle.Glyph(id + ".label.symbol", symbol, AppColors.PrimaryText, size: 13)],
        ],
    }).Frame(minHeight: LayoutMetrics.MinimumTouchHeight, alignment: Alignment.Leading).ContentShape(Shape.Rectangle);

    private static Menu SourceMenu(AppStyle style, string id, string title, bool enabled, string spoken, IEnumerable<(string Value, string Title)> choices, Action<string> chosen) => new(id)
    {
        Label = [Act(style, id, title, "chevron.up.chevron.down")],
        IsEnabled = enabled,
        AccessibilityText = spoken,
        Children = [.. choices.Select(choice => (Element)new ActionButton($"{id}.{choice.Value}")
        {
            Title = choice.Title,
            Action = () => chosen(choice.Value),
        })],
    };

    // ------------------------------------------------------------------ the small picture in the list

    /// <summary>The mountain at the size of a card's picture; only a picture, the card names it.</summary>
    internal Element Miniature(string key, double width, double height)
    {
        var (circles, layers) = (Array.Empty<byte>(), string.Empty);
        if (_controller.Mountain?.Mountain is { } mountain)
        {
            var scheme = _controller.Scheme;
            var theme = _controller.Appearance.Selection.ThemeId;
            if (_miniature is not { } made || !ReferenceEquals(made.Mountain, mountain) || made.Scheme != scheme || made.Theme != theme)
            {
                var bySource = mountain;
                var drawing = MountainDrawing.For(bySource, MountainLayout.For(bySource.Met, width, height, 14), scheme == ColorScheme.Dark);
                _miniature = made = (mountain, scheme, theme, drawing.CanvasCircles(), drawing.CanvasLayers(MountainPicture.Colors(_controller.Appearance, scheme), scheme == ColorScheme.Dark ? AppColors.Page.Dark : AppColors.Page.Light));
            }
            (circles, layers) = (made.Circles, made.Layers);
        }
        return new Canvas(key) { Circles = circles, Layers = layers, Width = width, Height = height, AccessibilityHidden = true };
    }
}
