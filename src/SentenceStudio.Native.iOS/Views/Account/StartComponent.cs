using Microsoft.SwiftUI.Elements;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Native.iOS.Views.Library;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.Native.iOS.Views.Account;

/// <summary>
/// The start's one page: the two languages, the words already met, the account, and the waits and the question after a
/// sign-in. Every step and every text is the shared one's. Wide, what it says stands beside what it asks; narrow, over it.
/// </summary>
internal sealed class StartComponent : Component, IDisposable
{
    private const string Prefix = "native.start";

    /// <summary>A page lower than this has no room for buttons that stay in sight (a phone on its side).</summary>
    private const double StayingMinHeight = 560;

    /// <summary>A phone this high on its side is an opened Duo.</summary>
    private const double BookMinHeight = 500;

    private const double GroupGap = 32;

    private readonly AppController _controller;
    private readonly StartPictures _pictures;
    private StartStep _step;
    private double _steps;
    private CoreGraphics.CGRect _book, _window;

    internal StartComponent(AppController controller)
    {
        _controller = controller;
        _pictures = new(controller);
    }

    private static string Text(string key) => AppController.Text(key);

    internal void Update()
    {
        Render("start");
        _pictures.Show(_controller.StartShown);
    }

    protected override Element Body()
    {
        var style = _controller.PageStyle;
        var state = _controller.StartShown;
        var screen = StartText.Screen(state, Text);
        if (state.Step != _step)
            (_step, _steps) = (state.Step, _steps + 1);
        var content = IsWide(style, state) ? Wide(style, state, screen) : Narrow(style, state, screen);
        var page = new VStack(Prefix)
        {
            Spacing = 0,
            // The page has no title bar that would say it is another one.
            Announcement = screen.Title,
            AnnouncementRequest = _steps,
            // Back is a button of the system's bar: at the top, or in the rail at the side of a Duo.
            Children = [new NavigationStack(Prefix + ".stack")
            {
                Children = [new Toolbar(Prefix + ".toolbar") { Children = [content, .. Back(state)] }
                    .ToolbarVisibility(state.CanGoBack ? Visibility.Automatic : Visibility.Hidden, ToolbarPlacement.NavigationBar)],
            }],
        };
        // "Account deleted." is said here.
        return style.MessageToast("native.auth.toast", _controller.AccountToast, _controller.CloseAccountToast, page);
    }

    // Each step, and each form of the account's, opens at its top.
    private string PageOf(StartState state) => state.Step == StartStep.Account ? $"{Prefix}.page.{_controller.AccountEntry.ToString().ToLowerInvariant()}"
        : $"{Prefix}.page.{state.Step.ToString().ToLowerInvariant()}";

    private static bool IsOnItsSide(AppStyle style) => style.ViewportWidth > style.ViewportHeight;

    // A partly folded Duo held upright has a half over the other; a form stays whole there, as the keyboard takes the lower half.
    private bool IsWide(AppStyle style, StartState state) => NativeAdaptiveLayout.StudyBoardSideBySide(style.ViewportWidth, style.TextScale)
        || _controller.IsHingePartlyOpen && (IsOnItsSide(style) || state.Step != StartStep.Account);

    private static bool IsWelcome(StartState state) => state.Step is StartStep.Open or StartStep.Loading;

    private static bool HasMountain(StartState state) => state.Words is not null
        && (state.Step == StartStep.Words || state.WordCount > 0 && state.Step is StartStep.Account or StartStep.Question);

    private static double TopOf(AppStyle style, double inset) => style.ViewportHeight < StayingMinHeight ? 16 : inset;

    private static bool Stays(AppStyle style) =>
        style.ViewportHeight >= StayingMinHeight && style.TextScale <= NativeAdaptiveLayout.ActivitySideBySideMaxTextScale;

    // ------------------------------------------------------------------ side by side

    private Element Wide(AppStyle style, StartState state, StartScreenText screen)
    {
        // The opened Duo is a book: the system keeps a half on each side of its hinge. A phone on its side has no second half.
        var isBook = _controller.IsHingePartlyOpen || NativeDeviceIdiom.IsPhone && style.ViewportHeight >= BookMinHeight;
        var inset = !isBook && style.ViewportWidth >= 900 ? 40 : 28;
        var side = Math.Round(style.ViewportWidth * (!isBook ? 0.46 : IsOnItsSide(style) ? 0.5 : 1));
        var top = TopOf(style, inset);
        var isWelcome = IsWelcome(state);
        Element[] said = isWelcome
            ?
            [
                Welcome(style, side).Padding(new EdgeInsets(top, inset, 16, inset)),
                WelcomePicture(12, side, 40),
            ]
            : HasMountain(state)
            ?
            [
                Says(style, screen, side),
                _pictures.WordsPicture(isCentered: true).Frame(maxWidth: 420, minHeight: 40, maxHeight: 250).Padding(new EdgeInsets(16, 0, 12, 0))
                    .Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity, alignment: Alignment.Bottom),
                Count(style, state),
            ]
            : [Says(style, screen, side), new Spacer(Prefix + ".side.rest")];
        // Not the same element in another shape: the picture's room is measured anew.
        Element left = new VStack(Prefix + (isWelcome ? ".side.welcome" : ".side")) { Spacing = 0, Alignment = HorizontalAlignment.Leading, Children = said };
        if (!isWelcome)
            left = left.Padding(new EdgeInsets(top, inset, isBook ? 12 : top, inset));
        left = (isBook ? left.Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity, alignment: Alignment.TopLeading)
                : left.Frame(maxHeight: double.PositiveInfinity, alignment: Alignment.TopLeading).Frame(width: side))
            .Background((isWelcome ? AppColors.Primary : AppColors.Page).ToColor());
        // Its mountain stands on the edge of the screen.
        if (isWelcome)
            left = left.IgnoresSafeArea(SafeAreaRegions.Container, EdgeSet.Bottom);
        var answers = Answers(style, state, screen, inset, []).Frame(maxWidth: 720)
            .Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity, alignment: Alignment.Leading);
        if (isBook)
            return new CustomLayout(Prefix + ".book.layers")
            {
                Layout = AppOverlayLayout.Instance,
                Children =
                [
                    new VStack(Prefix + ".window").Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity)
                        .Background(AppColors.Page.ToColor()).OnGeometryChange(CoordinateSpace.Global, frame => Measured(ref _window, frame)).IgnoresSafeArea(),
                    new ArrangementView(Prefix + ".book") { Style = "split", Children = [left.SplitArrangementLayoutRatio(HingeShare(style)), answers] }
                        .OnGeometryChange(CoordinateSpace.Global, frame => Measured(ref _book, frame)),
                ],
            };
        return new HStack(Prefix + ".halves")
        {
            Spacing = 0,
            Alignment = VerticalAlignment.Top,
            Children = [left, answers],
        };
    }

    // The hinge is in the middle of the window. The halves share what the controls at the side leave of it, so the first
    // half is the larger share of that.
    private double HingeShare(AppStyle style)
    {
        if (_book.Width <= 0 || _book.Height <= 0 || _window.Width <= 0 || _window.Height <= 0)
            return 0.5;
        var share = IsOnItsSide(style) ? (_window.GetMidX() - _book.X) / _book.Width : (_window.GetMidY() - _book.Y) / _book.Height;
        return Math.Clamp(share, 0.4, 0.65);
    }

    private void Measured(ref CoreGraphics.CGRect place, CoreGraphics.CGRect frame)
    {
        if (Math.Abs(place.X - frame.X) < 0.5 && Math.Abs(place.Y - frame.Y) < 0.5 && Math.Abs(place.Width - frame.Width) < 0.5 && Math.Abs(place.Height - frame.Height) < 0.5)
            return;
        place = frame;
        Render("start-book");
    }

    // ------------------------------------------------------------------ one column

    private Element Narrow(AppStyle style, StartState state, StartScreenText screen)
    {
        const double inset = 20;
        if (!IsWelcome(state))
        {
            var over = new List<Element>();
            over.Add(Says(style, screen, style.ViewportWidth).Padding(new EdgeInsets(4, 0, 12, 0)));
            // Under the words it stays in sight, above "That's enough".
            if (HasMountain(state) && (state.Step != StartStep.Words || !Stays(style)))
                over.Add(Mountain(style, state, 150));
            return Answers(style, state, screen, inset, over);
        }
        var said = new VStack(Prefix + ".side.welcome")
        {
            Spacing = 0,
            Alignment = HorizontalAlignment.Leading,
            Children =
            [
                Welcome(style, style.ViewportWidth).Padding(new EdgeInsets(12, inset, 8, inset)),
                WelcomePicture(8.5, style.ViewportWidth, 96),
            ],
        }.Background(AppColors.Primary.ToColor());
        var asked = new VStack(Prefix + ".answers") { Spacing = 0, Alignment = HorizontalAlignment.Leading, Children = [.. Step(style, state, screen, isWhole: false)] }
            .Padding(new EdgeInsets(18, inset, 8, inset));
        return new VStack(Prefix + ".column")
        {
            Spacing = 0,
            Children =
            [
                // The colour behind the clock.
                new VStack(Prefix + ".top").Frame(maxWidth: double.PositiveInfinity, minHeight: 1, maxHeight: 1).Background(AppColors.Primary.ToColor()).ZIndex(1),
                new Scroll(PageOf(state))
                {
                    Padding = 0,
                    Spacing = 0,
                    BackgroundLight = AppColors.Page.Light,
                    BackgroundDark = AppColors.Page.Dark,
                    Children = [new VStack(Prefix + ".content") { Spacing = 0, Children = [said, asked] }.Frame(minHeight: style.ViewportHeight, alignment: Alignment.Top)],
                },
            ],
        };
    }

    // ------------------------------------------------------------------ parts

    private static VStack Welcome(AppStyle style, double width)
    {
        var (headline, tagline) = StartText.Welcome(Text);
        return new VStack(Prefix + ".welcome")
        {
            Spacing = 14,
            Alignment = HorizontalAlignment.Leading,
            Children =
            [
                new Text(Prefix + ".brand") { Value = "모음 moeum" }.Font(style.SizedFont(28 * Math.Min(style.TextScale, 1.6), 800, heading: true))
                    .Tracking(-0.56).ForegroundStyle(AppColors.OnPrimary.ToColor()).Padding(new EdgeInsets(0, 0, 12, 0)),
                Large(style, Prefix + ".headline", headline, Math.Clamp(width * (width < style.ViewportWidth ? 0.193 : 0.172), 50, 92), AppColors.OnPrimary, -0.04, 0.9),
                ((Element)style.Text(Prefix + ".tagline", tagline, TextRole.Title3, color: AppColors.OnPrimary, weight: 400)).FixedSize(horizontal: false, vertical: true).Padding(new EdgeInsets(8, 0, 0, 0)),
            ],
        };
    }

    // No steeper than this, and at the bottom of its room.
    private Element WelcomePicture(double spacing, double width, double least) => _pictures.WelcomePicture(spacing)
        .Frame(maxWidth: double.PositiveInfinity, minHeight: least, maxHeight: Math.Round(width * 0.68))
        .Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity, alignment: Alignment.Bottom)
        // A closed Duo has its clock beside the page.
        .IgnoresSafeArea(SafeAreaRegions.Container, EdgeSet.Horizontal);

    // Large text grows less than the rest, so that no word is broken.
    private static Element Large(AppStyle style, string id, string value, double size, ColorPair color, double tracking = -0.02, double line = 1.02)
    {
        // Hangul fills its square: as tight as Latin, its syllables would touch.
        if (value.Any(letter => letter is >= '가' and <= '힣'))
            (tracking, line) = (Math.Max(tracking, -0.02), 1.12);
        return new Text(id) { Value = value }.Font(style.SizedFont(size * Math.Clamp(style.TextScale, 0.9, 1.35), 800, heading: true))
            .Tracking(tracking * size).LineHeight(LineHeight.Multiple(line)).ForegroundStyle(color.ToColor())
            .FixedSize(horizontal: false, vertical: true);
    }

    private static VStack Says(AppStyle style, StartScreenText screen, double width) => new(Prefix + ".says")
    {
        Spacing = 14,
        Alignment = HorizontalAlignment.Leading,
        Children =
        [
            Large(style, Prefix + ".title", screen.Title, Math.Clamp(width * 0.11, 36, 52), AppColors.Text),
            .. screen.Body is { } body
                ? [((Element)style.Text(Prefix + ".body", body, TextRole.Body1, AppTextTone.Secondary)).FixedSize(horizontal: false, vertical: true)] : Array.Empty<Element>(),
        ],
    };

    // The number is the large part, wherever the language puts it.
    private static Element Count(AppStyle style, StartState state)
    {
        var said = StartText.Count(state.WordCount, Text);
        var number = System.Text.RegularExpressions.Regex.Match(said, @"[\d.,]*\d");
        Element Part(string id, string value, double size) => new Text(Prefix + ".count." + id) { Value = value }
            .Font(style.SizedFont(size * Math.Min(style.TextScale, 1.6), 800, heading: true)).ForegroundStyle(AppColors.Text.ToColor());
        return new HStack(Prefix + ".count")
        {
            Spacing = 7,
            Alignment = VerticalAlignment.FirstTextBaseline,
            Children =
            [
                .. number.Index > 0 ? [Part("before", said[..number.Index].Trim(), 22)] : Array.Empty<Element>(),
                .. number.Success ? [Part("number", number.Value, 40)] : Array.Empty<Element>(),
                .. said[(number.Index + number.Length)..].Trim() is { Length: > 0 } rest ? [Part("after", rest, 22)] : Array.Empty<Element>(),
            ],
        }.AccessibilityElement(AccessibilityChildBehavior.Combine);
    }

    private Element Mountain(AppStyle style, StartState state, double width)
    {
        var picture = _pictures.WordsPicture(isCentered: false).Frame(width: width, height: Math.Round(width * StartPictures.Flatness));
        // Very large text has no room for the count beside it.
        return style.TextScale > NativeAdaptiveLayout.ActivitySideBySideMaxTextScale
            ? new VStack(Prefix + ".mountain.column") { Spacing = 8, Alignment = HorizontalAlignment.Leading, Children = [picture, Count(style, state)] }
            : new HStack(Prefix + ".mountain.row")
            {
                Spacing = 16,
                Alignment = VerticalAlignment.Bottom,
                Children = [picture, Count(style, state), new Spacer(Prefix + ".mountain.rest")],
            };
    }

    private Element[] Back(StartState state) => !state.CanGoBack ? [] :
    [
        new ToolbarItem(Prefix + ".back.item")
        {
            Placement = "topBarLeading",
            Children =
            [
                new ActionButton(Prefix + ".back")
                {
                    Title = Text("Onboarding_Back"),
                    Symbol = "chevron.left",
                    TintLight = AppColors.Text.Light,
                    TintDark = AppColors.Text.Dark,
                    Action = _controller.BackInStart,
                },
            ],
        },
    ];

    /// <summary>What the step asks. The words' buttons stay in sight under them where the page is high enough.</summary>
    /// <param name="over">What stands over it in the same column.</param>
    private Element Answers(AppStyle style, StartState state, StartScreenText screen, double inset, IReadOnlyList<Element> over)
    {
        var stays = state.Step == StartStep.Words && Stays(style);
        var isWide = inset > 20;
        var page = new Scroll(PageOf(state))
        {
            Padding = 0,
            Spacing = 0,
            ScrollDismissesKeyboard = "interactively",
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children =
            [
                new VStack(Prefix + ".answers")
                {
                    Spacing = state.Step == StartStep.Words ? GroupGap : LayoutMetrics.PageGap,
                    Alignment = HorizontalAlignment.Leading,
                    Children = [.. over, .. Step(style, state, screen, isWhole: !stays)],
                }.Padding(new EdgeInsets(isWide ? TopOf(style, inset) : 8, inset, isWide ? TopOf(style, inset) : 12, inset))
                .Frame(maxWidth: double.PositiveInfinity, minHeight: stays ? null : style.ViewportHeight, alignment: Alignment.TopLeading),
            ],
        };
        if (!stays)
            return page;
        return new AppBottomInset(Prefix + ".staying")
        {
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children =
            [
                page,
                new VStack(Prefix + ".buttons")
                {
                    Spacing = 4,
                    Children = [.. isWide ? Array.Empty<Element>() : [Mountain(style, state, 118).Padding(new EdgeInsets(0, 0, 6, 0))], .. WordButtons(style, screen)],
                }.Padding(new EdgeInsets(10, inset, 4, inset)),
            ],
        };
    }

    /// <param name="isWhole">The step has a page of its own, as high as the window: its buttons stand at the end of it.</param>
    private IEnumerable<Element> Step(AppStyle style, StartState state, StartScreenText screen, bool isWhole)
    {
        Element[] buttons = [];
        switch (state.Step)
        {
            case StartStep.Open:
                yield return ((Element)style.Text(Prefix + ".title", screen.Title, TextRole.Title2, heading: true)).Padding(new EdgeInsets(0, 0, isWhole ? 12 : 8, 0));
                var (learning, explainIn) = StartText.Languages(Text);
                if (state.AsksLearning)
                    yield return Language(style, ".learning", learning, state.Learning,
                        LearnerProfileOptions.TargetLanguages.Where(language => state.AsksExplainIn || language != state.ExplainIn),
                        language => _controller.UseStart((start, token) => start.ChooseLearningAsync(language, token)));
                if (state.AsksExplainIn)
                    yield return Language(style, ".explain", explainIn, state.ExplainIn,
                        LearnerProfileOptions.Languages.Where(language => state.AsksLearning || language != state.Learning),
                        language => _controller.UseStart((start, token) => start.ChooseExplainInAsync(language, token)));
                buttons =
                [
                    ((Element)StartButtons.Leading(style, Prefix + ".begin", screen.Main!, () => _controller.UseStart((start, token) => start.StartAsync(token))))
                        .Padding(new EdgeInsets(14, 0, 2, 0)),
                    .. screen.Second is { } signIn ? [StartButtons.Quiet(style, Prefix + ".account", signIn, _controller.ShowStartAccount)] : Array.Empty<Element>(),
                ];
                break;
            case StartStep.Words when state.Words is { } list:
                if (state.Levels is { } levels)
                    yield return new VStack(Prefix + ".levels")
                    {
                        Spacing = 10,
                        Alignment = HorizontalAlignment.Leading,
                        Children =
                        [
                            style.Text(Prefix + ".levels.title", Text("Levels_Question"), TextRole.Body1, AppTextTone.Secondary),
                            .. Enumerable.Range(1, levels.Levels).Select(level => LevelWordsPage.Choice(_controller, style, Prefix, level, levels.CountUpTo(level), state.Level == level,
                                () => _controller.UseStart((start, token) => start.ChooseLevelAsync(level, token)), isSmall: true)),
                        ],
                    };
                foreach (var group in list.Groups)
                    yield return Group(style, state, group);
                buttons = isWhole ? [.. WordButtons(style, screen)] : [];
                break;
            case StartStep.Account:
                foreach (var element in AccountForms.For(_controller, style))
                    yield return element;
                if (screen.Note is { } note)
                    yield return style.Text(Prefix + ".note", note, TextRole.Body1, AppTextTone.Secondary);
                break;
            case StartStep.Question:
                buttons =
                [
                    StartButtons.Leading(style, Prefix + ".add", screen.Main!, () => _controller.UseStart((start, token) => start.AnswerAsync(true, token))),
                    StartButtons.Quiet(style, Prefix + ".do-not-add", screen.Second!, () => _controller.UseStart((start, token) => start.AnswerAsync(false, token))),
                ];
                break;
            case not StartStep.Loading when state.Problem == StartProblem.None:
                yield return new Progress(Prefix + ".waiting") { Title = string.Empty, AccessibilityText = Text("Common_Loading") }
                    .Frame(maxWidth: double.PositiveInfinity, minHeight: 120);
                break;
            case not StartStep.Loading:
                buttons =
                [
                    StartButtons.Leading(style, Prefix + ".retry", screen.Main!, _controller.RetryStart, !_controller.IsBusy),
                    .. screen.Second is { } goOn
                        ? [StartButtons.Quiet(style, Prefix + ".continue", goOn, () => _controller.UseStart((start, token) => start.ContinueWithoutWordsAsync(token)))]
                        : Array.Empty<Element>(),
                    .. _controller.OffersSignInOffline
                        ? [StartButtons.Quiet(style, Prefix + ".account", Text("Start_SignInOrCreate"), _controller.ShowStartAccount)] : Array.Empty<Element>(),
                ];
                break;
        }
        if (isWhole)
            yield return new Spacer(Prefix + ".rest");
        foreach (var button in buttons)
            yield return button;
        if (state.SignedIn && (state.Problem != StartProblem.None || state.Step is StartStep.Open or StartStep.Words or StartStep.Question))
            yield return StartButtons.Quiet(style, Prefix + ".sign-out", Text("Nav_Logout"), _controller.SignOut, "rectangle.portrait.and.arrow.right");
    }

    private IEnumerable<Element> WordButtons(AppStyle style, StartScreenText screen)
    {
        yield return StartButtons.Leading(style, Prefix + ".enough", screen.Main!, () => _controller.UseStart((start, token) => start.FinishWordsAsync(token)));
        yield return StartButtons.Quiet(style, Prefix + ".skip", screen.Second!, () => _controller.UseStart((start, token) => start.SkipWordsAsync(token)));
    }

    // A system menu whose label is the answer itself, large and on a rule.
    private static VStack Language(AppStyle style, string id, string name, string value, IEnumerable<string> offered, Action<string> changed)
    {
        var shown = AppController.LanguageName(value);
        return new(Prefix + id + ".row")
        {
            Spacing = 0,
            Alignment = HorizontalAlignment.Leading,
            Children =
            [
                // The menu has the name.
                ((Element)style.Text(Prefix + id + ".label", name, TextRole.Body1, AppTextTone.Secondary)).WithAccessibilityHidden(true),
                new Menu(Prefix + id)
                {
                    Title = shown,
                    AccessibilityText = $"{name}, {shown}",
                    Label =
                    [
                        new HStack(Prefix + id + ".value")
                        {
                            Children =
                            [
                                new Text(Prefix + id + ".value.text") { Value = shown }
                                    .Font(style.SizedFont(Math.Max(34 * Math.Min(style.TextScale, 1.6), AppStyle.ReadableText * style.TextScale), 700, heading: true)).ForegroundStyle(AppColors.Text.ToColor()),
                                new Spacer(Prefix + id + ".value.rest"),
                                AppStyle.Glyph(Prefix + id + ".chevron", "chevron.down", AppColors.Secondary, size: 18 * Math.Clamp(style.TextScale, 1, 1.8)),
                            ],
                        }.Frame(minHeight: 46).ContentShape(Shape.Rectangle),
                    ],
                    Children =
                    [
                        new Picker(Prefix + id + ".picker")
                        {
                            Title = name,
                            Style = "inline",
                            Selection = value,
                            Options = [.. offered.Select(language => new PickerOption { Value = language, Title = AppController.LanguageName(language) })],
                            Changed = changed,
                        },
                    ],
                },
                new VStack(Prefix + id + ".rule").Frame(maxWidth: double.PositiveInfinity, minHeight: 1, maxHeight: 1).Background(AppColors.Border.ToColor())
                    .Padding(new EdgeInsets(4, 0, 10, 0)),
            ],
        };
    }

    private VStack Group(AppStyle style, StartState state, StartWordGroup group) => new(Prefix + ".group." + group.Source)
    {
        Spacing = 12,
        Alignment = HorizontalAlignment.Leading,
        Children =
        [
            style.Text($"{Prefix}.group.{group.Source}.title", Text(group.TitleKey), TextRole.Body1, AppTextTone.Secondary),
            AppFlowLayout.Make($"{Prefix}.group.{group.Source}.words", 8, 8,
                [.. group.Words.Select((word, index) => Word(style, state, word, $"{Prefix}.word.{group.Source}.{index + 1}"))]),
        ],
    };

    // The ring's room is there before it is, on both sides, so a tapped word moves no other.
    private ActionButton Word(AppStyle style, StartState state, StartWord word, string id)
    {
        var isTapped = state.IsTapped(word.Term);
        var source = _controller.Appearance.Source(word.Source);
        var ring = Math.Round(14 * Math.Min(style.TextScale, 2));
        return new ActionButton(id)
        {
            Style = "plain",
            AccessibilityText = StartText.Spoken(word, Text),
            AccessibilitySelected = isTapped,
            Action = () => _controller.UseStart((start, token) => start.ToggleAsync(word.Term, token)),
            Children =
            [
                new HStack(id + ".label")
                {
                    Spacing = 6,
                    Children =
                    [
                        AppSourceMark.Sign(id + ".ring", isTapped ? source : new ColorPair(string.Empty, string.Empty), false, ring),
                        new Text(id + ".text") { Value = word.Term, SpeechLanguage = "ko-KR" }.Font(style.SizedFont(19 * style.TextScale, 700)).ForegroundStyle(AppColors.Text.ToColor()),
                    ],
                }.Padding(new EdgeInsets(8, 11, 8, ring + 17)).Frame(minHeight: 46)
                .Background(isTapped ? AppColors.Card.ToColor() : Color.Clear, Shape.Capsule)
                .Overlay(Shape.Capsule.Stroke((isTapped ? source : AppColors.Border).ToColor(), 2)).ContentShape(Shape.Capsule),
            ],
        };
    }

    public void Dispose() => _pictures.Dispose();
}
