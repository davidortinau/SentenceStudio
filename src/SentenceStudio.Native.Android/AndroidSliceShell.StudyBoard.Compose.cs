using SentenceStudio.Services;
using System.Collections.Immutable;
using System.Globalization;
using AndroidX.Compose;
using AndroidX.Compose.UI.Graphics.Vector;
using SentenceStudio.Application.Vocabulary;
using SentenceStudio.Native;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The Study page for a returning learner (iOS StudyBoardComponent): a header, a focus column
/// with the Guided and Self study cards and the Recent list, and one Activities card whose
/// tiles keep a fixed order. Exactly one focus is in use; today's plan is marked on its tiles
/// with numbered rings. The focus column sits beside the Activities card from the side-by-side
/// width (<see cref="NativeAdaptiveLayout.StudyBoardSideBySide"/>); each part is its own method
/// so another arrangement (a foldable's two halves) can place them. Colours are theme roles.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private const string StudyPrefix = "native.study";
    private const string StudyFilterMenuKey = "study.filter";
    private const int StudyCardRadius = 16;

    /// <summary>The Self study choosers can open: an owner with the choices loaded.</summary>
    private bool CanChooseSelfStudy =>
        !_preview && HasDashboardOwner(Auth.UserId) && Dashboard.ChooseOwn is not null;

    /// <param name="top">What stands over the board on the page; the header joins it.</param>
    private void AddStudyBoard(Column viewport, Column top, AndroidVisualPalette palette)
    {
        top.Add(StudyHeader(palette));
        viewport.Add(top);
        if (NativeAdaptiveLayout.StudyBoardSideBySide(WindowWidthDp, WindowFontScale))
        {
            // The focus column and the Activities card start at the same top edge.
            viewport.Add(new Row(Arrangement.SpacedBy(16), Alignment.Vertical.Top)
            {
                Modifier.FillMaxWidth().TestTag(StudyPrefix + ".columns"),
                StudyFocusWithMountain(NativeAdaptiveLayout.StudyFocusColumnWidth, besideActivities: true, palette),
                StudyActivitiesCard(palette, StudyMeasured(Modifier.Weight(1f), "activities")),
            });
            return;
        }
        var stacked = new Column(Arrangement.SpacedBy(12))
        {
            Modifier.FillMaxWidth().TestTag(StudyPrefix + ".focus"),
        };
        foreach (var part in StudyFocusColumn(palette))
            stacked.Add(part);
        viewport.Add(stacked);
        viewport.Add(StudyActivitiesCard(palette, Modifier.FillMaxWidth()));
    }

    /// <summary>
    /// Study in two halves (iOS DashboardSections.Halves): on a partly folded foldable the header
    /// and the focus column are on the first side of the hinge and the Activities card on the
    /// other, each scrolling on its own; beside each other held as a book, one above the other
    /// on a tabletop. The app bar heads the first half (iOS: the title is in the first half), so
    /// the halves start at the content's top. <paramref name="first"/> is the page's scrolled
    /// column and <paramref name="top"/> its notices; null when the board stays whole.
    /// </summary>
    private ComposableNode? StudyHalves(ComposableNode appBar, Column first, Column top, AndroidVisualPalette palette)
    {
        if (!NativeAdaptiveLayout.StudyInHalves(WindowPosture, Dashboard.IsNewUser && !_preview)
            || ContentFoldSplit() is not { } split)
            return null;
        var book = split.Axis == NativeHingeOrientation.Vertical;
        var box = ContentBoxDp;
        var firstWidth = book ? split.FirstDp : box.Width;
        var secondWidth = book ? box.Width - split.FirstDp - split.GapDp : box.Width;
        top.Add(StudyHeader(palette, firstWidth, cardsBelow: !book));
        first.Add(top);
        if (book)
            first.Add(StudyFocusWithMountain(Math.Floor(firstWidth - 2 * AndroidVisualTheme.PagePadding), besideActivities: false, palette));
        else
        {
            var focus = new Column(Arrangement.SpacedBy(12))
            {
                Modifier.FillMaxWidth().TestTag(StudyPrefix + ".focus"),
            };
            foreach (var part in StudyFocusColumn(palette))
                focus.Add(part);
            first.Add(focus);
        }
        var firstHalf = new Column
        {
            (book ? Modifier.Width((int)Math.Round(split.FirstDp)).FillMaxHeight()
                : Modifier.FillMaxWidth().Height((int)Math.Round(split.FirstDp)))
                .TestTag(StudyPrefix + ".half.first"),
            appBar,
            first,
        };
        var secondHalf = new Composed(composer =>
        {
            var scroll = composer.Remember(() => new AndroidX.Compose.ScrollState());
            return new Column(Arrangement.SpacedBy(8))
            {
                Modifier.FillMaxSize().VerticalScroll(scroll)
                    .Padding(start: AndroidVisualTheme.PagePadding, top: 16,
                        end: AndroidVisualTheme.PagePadding, bottom: SamFloatingBottomRoom(16))
                    .TestTag(StudyPrefix + ".half.second"),
                StudyActivitiesCard(palette, Modifier.FillMaxWidth(), secondWidth),
            };
        });
        var gap = (int)Math.Round(split.GapDp);
        if (book)
            return new Row
            {
                Modifier.FillMaxSize().TestTag(StudyPrefix + ".halves"),
                firstHalf,
                gap >= 1 ? new Spacer(Modifier.Width(gap).FillMaxHeight())
                    : new VerticalDivider { Color = palette.Border },
                new Box { Modifier.Weight(1f).FillMaxHeight(), secondHalf },
            };
        return new Column
        {
            Modifier.FillMaxWidth().Weight(1f).TestTag(StudyPrefix + ".halves"),
            firstHalf,
            gap >= 1 ? new Spacer(Modifier.Height(gap).FillMaxWidth())
                : new HorizontalDivider { Color = palette.Border },
            new Box { Modifier.Weight(1f).FillMaxWidth(), secondHalf },
        };
    }

    // ---- Header -------------------------------------------------------------------------------

    /// <summary>
    /// The language (the switch), how many words are met and known, and today's summary in a pill:
    /// beside the language where the row is wide enough at the current text size, under it
    /// where narrower, so its words keep a line.
    /// </summary>
    /// <param name="cardsBelow">The cards are stacked under it, so today's mountain is beside its text and not under them.</param>
    private ComposableNode StudyHeader(AndroidVisualPalette palette, double? width = null, bool? cardsBelow = null)
    {
        var state = Dashboard;
        var left = new Column(Arrangement.SpacedBy(2))
        {
            new Box { StudyMeasured(Modifier.Companion, "language"), StudyLanguageHeading(palette, 28) },
        };
        if (state.VocabSummary is { } vocab)
            left.Add(StudyWordCounts(StudySummaryText.From(vocab, Localize), palette));
        var pill = StudyTodayPill(state, palette);
        if (NativeAdaptiveLayout.StudyHeaderStacked(width ?? WindowWidthDp, WindowFontScale))
        {
            var column = new Column(Arrangement.SpacedBy(8))
            {
                Modifier.FillMaxWidth().TestTag(StudyPrefix + ".header"),
                cardsBelow ?? !NativeAdaptiveLayout.StudyBoardSideBySide(WindowWidthDp, WindowFontScale)
                    ? StudyHeaderWithMountain(left, (width ?? WindowWidthDp) - 2 * AndroidVisualTheme.PagePadding, palette) : left,
            };
            if (pill is not null)
                column.Add(pill);
            return column;
        }
        left.Modifier = Modifier.Weight(1f);
        var row = new Row(Arrangement.SpacedBy(16), Alignment.Vertical.Top)
        {
            Modifier.FillMaxWidth().TestTag(StudyPrefix + ".header"),
            left,
        };
        if (pill is not null)
            row.Add(pill);
        return row;
    }

    // The words met beside an open ring and the words known beside a filled dot, as everywhere the app
    // draws a word, with the accuracy on the next line. TalkBack hears one sentence.
    private ComposableNode StudyWordCounts(StudySummaryText summary, AndroidVisualPalette palette)
    {
        const string key = StudyPrefix + ".summary";
        ComposableNode Count(string id, string value, bool known) => new Row(Arrangement.SpacedBy(6), Alignment.Vertical.CenterVertically)
        {
            Modifier.Padding(end: 16).TestTag(key + id).ClearAndSetSemantics(_ => { }),
            WordMark(palette.Text, known),
            StudyStrong(value, palette, key + id + ".text"),
        };
        var lines = new Column(Arrangement.SpacedBy(2))
        {
            Modifier.TestTag(key).Semantics(semantics => semantics.ContentDescription(summary.Spoken)),
            new FlowRow { StudyMeasured(Modifier.Companion, "counts"), Count(".met", summary.Met, known: false), Count(".known", summary.Known, known: true) },
        };
        _studyAccuracyShown = summary.Accuracy is not null;
        if (summary.Accuracy is { } accuracy)
            lines.Add(new Box
            {
                StudyMeasured(Modifier.TestTag(key + ".accuracy").ClearAndSetSemantics(_ => { }), "accuracy"),
                StudyCaption(accuracy, palette, key + ".accuracy.text"),
            });
        return lines;
    }

    // After any study today: what it changed. Before: what the plan holds. Then the streak.
    private ComposableNode? StudyTodayPill(NativeDashboardState state, AndroidVisualPalette palette)
    {
        var parts = new List<ComposableNode>();
        if (state.StudyToday is { HasStudied: true } today)
        {
            parts.Add(StudyCaption(Localize("Study_Today"), palette, StudyPrefix + ".today"));
            if (today.Known > 0)
                parts.Add(StudyStrong(StudyFormat("Study_KnownToday", today.Known), palette,
                    StudyPrefix + ".today.known", palette.KnownText));
            parts.Add(StudyStrong(StudyFormat("Study_MovedUp", today.MovedUp), palette, StudyPrefix + ".today.moved"));
        }
        else if (state.Narrative?.VocabInsight is { } insight && (insight.NewCount > 0 || insight.ReviewCount > 0))
            parts.Add(StudyCaption(StudyFormat("Study_PreviewCounts", insight.NewCount, insight.ReviewCount),
                palette, StudyPrefix + ".today"));
        if (state.CurrentStreak > 0)
        {
            var warning = palette.Theme.WarningAlert;
            var badge = new Surface
            {
                Modifier = Modifier.TestTag(StudyPrefix + ".streak"),
                Shape = Shape.RoundedCorners(8),
                Color = Color.FromHex(warning.Fill),
            };
            badge.Add(new Text(StudyFormat("Dashboard_DayStreak", state.CurrentStreak))
            {
                Modifier = Modifier.Padding(horizontal: 8, vertical: 4),
                Color = Color.FromHex(warning.Text),
                FontSize = palette.Sp(12),
                FontWeight = FontWeight.SemiBold,
            });
            parts.Add(badge);
        }
        if (parts.Count == 0)
            return null;
        var flow = new FlowRow
        {
            Modifier.Padding(horizontal: 14, vertical: 8),
        };
        foreach (var part in parts)
            flow.Add(new Box { Modifier.Padding(end: 8, top: 2, bottom: 2).Align(Alignment.Vertical.CenterVertically), part });
        var surface = new Surface
        {
            Modifier = Modifier.TestTag(StudyPrefix + ".header.right"),
            Shape = Shape.RoundedCorners(StudyCardRadius),
            Color = palette.Card,
        };
        surface.Add(flow);
        return surface;
    }

    // ---- Focus column -------------------------------------------------------------------------

    /// <summary>The Guided and Self study cards (the one in use open) and the Recent list.</summary>
    private List<ComposableNode> StudyFocusColumn(AndroidVisualPalette palette)
    {
        var state = Dashboard;
        var guided = state.Mode != NativeDashboardMode.ChooseOwn;
        var parts = new List<ComposableNode>();
        // A plan change that failed; what went well is the snackbar's (WithDashboardToast).
        if (MessageBanners(state.PlanNotice, palette, StudyPrefix + ".notice") is { } notice)
            parts.Add(notice);
        parts.Add(guided ? GuidedExpanded(state, palette) : GuidedCollapsed(state, palette));
        if (state is { Phase: NativePhase.Ready, DailyReview.OffersQuickPass: true })
            parts.Add(QuickPassCard(state.DailyReview.Material.TodaysMisses.Length, palette));
        parts.Add(guided ? SelfStudyCollapsed(state, palette) : SelfStudyExpanded(state, palette));
        if (IntroductionCard(Services.Starting.IntroducedTab.Study, palette) is { } introduction)
            parts.Add(introduction);
        if (StudyRecent(state, palette) is { } recent)
            parts.Add(recent);
        return parts;
    }

    // The plan is done and some of its words were missed: a short pass now, or not today.
    private ComposableNode QuickPassCard(int words, AndroidVisualPalette palette)
    {
        const string key = NativeDailyReviewAccess.QuickCard;
        var title = Strong(DailyReviewWords.Count("DailyReview_QuickTitle", words), palette);
        title.Modifier = Modifier.TestTag(key + ".title").Semantics(semantics => semantics.Heading());
        return InUseCard(key, palette,
        [
            title,
            StudyCaption(DailyReviewWords["DailyReview_QuickBody"], palette, key + ".body"),
            Action(DailyReviewWords["DailyReview_QuickStart"], NativeDailyReviewAccess.QuickStart, StartQuickPass, StudyCommandsEnabled),
            Action(DailyReviewWords["DailyReview_NotToday"], NativeDailyReviewAccess.QuickNotToday, DeclineQuickPass,
                StudyCommandsEnabled, primary: false),
        ]);
    }

    private bool StudyCommandsEnabled => !_preview && !Busy.Value && HasDashboardOwner(Auth.UserId);

    // The focus in use: a raised card on the elevated surface.
    private static ComposableNode InUseCard(string tag, AndroidVisualPalette palette, IEnumerable<ComposableNode> children)
    {
        var content = new Column(Arrangement.SpacedBy(8))
        {
            Modifier.FillMaxWidth().Padding(AndroidVisualTheme.CardPadding),
        };
        foreach (var child in children)
            content.Add(child);
        var surface = new Surface
        {
            Modifier = Modifier.FillMaxWidth().Shadow(2, Shape.RoundedCorners(StudyCardRadius)).TestTag(tag),
            Shape = Shape.RoundedCorners(StudyCardRadius),
            Color = palette.Elevated,
        };
        surface.Add(content);
        return surface;
    }

    // A collapsed focus card is one row on the card surface: the focus's icon, its label in
    // capitals over what it holds, and anything trailing. Tapping it puts that focus in use.
    private ComposableNode CollapsedFocus(string tag, Icon icon, string label, string line,
        ComposableNode? trailing, NativeDashboardMode focus, AndroidVisualPalette palette)
    {
        var spoken = $"{label}, {line}";
        var enabled = StudyCommandsEnabled;
        var modifier = Modifier.FillMaxWidth().HeightIn(min: AndroidVisualTheme.ControlHeight).TestTag(tag);
        modifier = enabled
            ? modifier.Clickable(() => SelectStudyFocus(focus)).Semantics(semantics =>
            {
                semantics.ContentDescription(spoken);
                semantics.Role(SemanticsRole.Button);
            })
            : modifier.Semantics(semantics => semantics.ContentDescription(spoken));
        icon.Tint = palette.SecondaryText;
        var title = Body(line, palette, modifier: Modifier.TestTag(tag + ".line"));
        title.FontWeight = FontWeight.SemiBold;
        title.MaxLines = 1;
        title.Overflow = TextOverflow.Ellipsis;
        var row = new Row(Arrangement.SpacedBy(16), Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth().Padding(horizontal: AndroidVisualTheme.CardPadding, vertical: 12),
            icon,
            new Column(Arrangement.SpacedBy(2))
            {
                Modifier.Weight(1f),
                StudyCaption(label.ToUpper(CultureInfo.CurrentCulture), palette, tag + ".label"),
                title,
            },
        };
        if (trailing is not null)
            row.Add(trailing);
        var surface = new Surface
        {
            Modifier = modifier,
            Shape = Shape.RoundedCorners(StudyCardRadius),
            Color = palette.Card,
        };
        surface.Add(row);
        return surface;
    }

    private static ComposableNode FocusLabel(string tag, Icon icon, string label, AndroidVisualPalette palette)
    {
        icon.Tint = palette.Text;
        var text = new Text(label.ToUpper(CultureInfo.CurrentCulture))
        {
            Color = palette.Text,
            FontSize = palette.Sp(13),
            FontWeight = FontWeight.SemiBold,
        };
        return new Row(Arrangement.SpacedBy(6), Alignment.Vertical.CenterVertically)
        {
            Modifier.TestTag(tag).Semantics(semantics => semantics.Heading()),
            icon,
            text,
        };
    }

    private static Icon GuidedIcon() => new(Resource.Drawable.ic_auto_awesome, null) { Modifier = Modifier.Size(20) };

    private static Icon SelfStudyIcon() => new(Icons.Default.Person, null) { Modifier = Modifier.Size(20) };

    // A caption over a value, as the focus cards label their resource and skill.
    private static ComposableNode Captioned(string tag, string caption, AndroidVisualPalette palette,
        params ComposableNode[] values)
    {
        var column = new Column(Arrangement.SpacedBy(2))
        {
            Modifier.FillMaxWidth().TestTag(tag),
            StudyCaption(caption, palette, tag + ".caption"),
        };
        foreach (var value in values)
            column.Add(value);
        return column;
    }

    // The plan's skill as a control: it opens the skill's details in a dialog, as the lightbulb
    // opens why this plan.
    private ComposableNode GuidedSkillRow(string tag, string skillTitle, ComposableNode value,
        AndroidVisualPalette palette)
    {
        var spoken = $"{Localize("Study_Skill")}: {skillTitle}";
        var modifier = Modifier.FillMaxWidth().HeightIn(min: AndroidVisualTheme.ControlHeight).TestTag(tag);
        modifier = StudyCommandsEnabled
            ? modifier.Clickable(() => Publish(() => { _skillDetailsOpen = true; _planExplanationOpen = false; })).Semantics(semantics =>
            {
                semantics.ContentDescription(spoken);
                semantics.Role(SemanticsRole.Button);
            })
            : modifier.Semantics(semantics => semantics.ContentDescription(spoken));
        return new Column(Arrangement.SpacedBy(2))
        {
            modifier,
            StudyCaption(Localize("Study_Skill"), palette, tag + ".caption"),
            value,
        };
    }

    private bool _planExplanationOpen;
    private bool _skillDetailsOpen;

    // The plan's skill: its title and description, in the same kind of dialog as why this plan.
    private ComposableNode SkillDetailsDialog(string key, NativeChooseOwnOption skill, AndroidVisualPalette palette)
    {
        void Close() => Publish(() => _skillDetailsOpen = false);
        var body = new Column(Arrangement.SpacedBy(8))
        {
            Modifier.FillMaxWidth().VerticalScroll(_planExplanationScroll).TestTag(key + ".skill.details.body"),
        };
        if (string.IsNullOrWhiteSpace(skill.Description))
            body.Add(StudyCaption(Localize("Study_SkillNoDescription"), palette, key + ".skill.details.empty"));
        else
            body.Add(Body(skill.Description.Trim(), palette, modifier: Modifier.TestTag(key + ".skill.details.description")));
        var close = new TextButton(Close, enabled: true) { Modifier = Modifier.TestTag(key + ".skill.details.close") };
        close.Add(new Text(Localize("Common_Close")));
        return new AndroidX.Compose.AlertDialog(Close)
        {
            Modifier = PopupWindowSemantics(Modifier.TestTag(key + ".skill.details.panel")),
            Title = new Text(skill.Title),
            Text = body,
            ConfirmButton = close,
        };
    }

    private ComposableNode PlanExplanationDialog(string key, StudyPlanExplanation explanation, AndroidVisualPalette palette)
    {
        void Close() => Publish(() => _planExplanationOpen = false);
        var body = new Column(Arrangement.SpacedBy(8))
        {
            Modifier.FillMaxWidth().VerticalScroll(_planExplanationScroll).TestTag(key + ".explain.body"),
        };
        if (explanation.Rationale is { } rationale)
            body.Add(Body(rationale, palette));
        if (explanation.Story is { } story)
            body.Add(Body(story, palette));
        if (!explanation.FocusAreas.IsEmpty)
        {
            body.Add(StudyCaption(Localize("Dashboard_PlanFocusAreas"), palette, key + ".explain.areas.caption"));
            foreach (var area in explanation.FocusAreas)
                body.Add(Body("• " + area, palette));
        }
        if (!explanation.Resources.IsEmpty)
        {
            body.Add(StudyCaption(Localize("Dashboard_PlanWhyContent"), palette, key + ".explain.resources.caption"));
            foreach (var resource in explanation.Resources)
                body.Add(Body(resource.Title + ": " + resource.Reason, palette));
        }
        var close = new TextButton(Close, enabled: true) { Modifier = Modifier.TestTag(key + ".explain.close") };
        close.Add(new Text(Localize("Common_Close")));
        return new AndroidX.Compose.AlertDialog(Close)
        {
            Modifier = PopupWindowSemantics(Modifier.TestTag(key + ".explain.panel")),
            Title = new Text(Localize("Dashboard_ExplainPlan")),
            Text = body,
            ConfirmButton = close,
        };
    }

    private ComposableNode GuidedExpanded(NativeDashboardState state, AndroidVisualPalette palette)
    {
        const string key = StudyPrefix + ".guided";
        var top = new Row(Arrangement.SpaceBetween, Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth(),
            FocusLabel(key + ".label", GuidedIcon(), Localize("Study_Guided"), palette),
        };
        // Why the plan holds what it does, then the plan's vocabulary preview: icon buttons at the
        // trailing end of the header, as on web and iOS. The explanation is shown only when the
        // plan carries one, and the dialog never outlives it.
        var explanation = NativeStudyBoard.Explanation(state);
        if (explanation is null)
            _planExplanationOpen = false;
        var actions = new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically);
        if (explanation is not null)
            actions.Add(HeaderIconButton(Localize("Dashboard_ExplainPlan"), key + ".explain",
                () => Publish(() => { _planExplanationOpen = true; _skillDetailsOpen = false; }),
                new Icon(Resource.Drawable.ic_lightbulb, null) { Modifier = Modifier.Size(22) }, palette));
        if (state.Phase == NativePhase.Ready && state.Narrative?.VocabInsight?.PreviewWords is { Count: > 0 })
            actions.Add(HeaderIconButton(Localize("Dashboard_PreviewPlanVocabulary"), key + ".preview",
                OpenFlashcardPreview,
                new Icon(Resource.Drawable.ic_library_books, null) { Modifier = Modifier.Size(22) }, palette));
        if (explanation is not null || state.Narrative?.VocabInsight?.PreviewWords is { Count: > 0 })
            top.Add(actions);
        var children = new List<ComposableNode> { top };
        if (explanation is not null && _planExplanationOpen)
            children.Add(PlanExplanationDialog(key, explanation, palette));
        var guidedSkill = state.Phase == NativePhase.Ready
            ? StudySkillOption(state, NativeStudyBoard.GuidedContent(state.Cards).SkillId) : null;
        if (guidedSkill is null)
            _skillDetailsOpen = false;
        else if (_skillDetailsOpen)
            children.Add(SkillDetailsDialog(key, guidedSkill, palette));
        switch (state.Phase)
        {
            case NativePhase.Ready:
                var content = NativeStudyBoard.GuidedContent(state.Cards);
                if (!content.ResourceTitles.IsDefaultOrEmpty)
                {
                    var title = Body(content.ResourceTitles[0], palette, modifier: Modifier.TestTag(key + ".resource.title"));
                    title.FontWeight = FontWeight.SemiBold;
                    title.MaxLines = 2;
                    title.Overflow = TextOverflow.Ellipsis;
                    var values = new List<ComposableNode> { title };
                    if (content.ResourceTitles.Length > 1)
                        values.Add(StudyCaption(StudyFormat("Study_MoreCount", content.ResourceTitles.Length - 1),
                            palette, key + ".resource.more"));
                    children.Add(Captioned(key + ".resource", content.ResourceTitles.Length > 1
                            ? StudyFormat("Study_ResourcesCombined", content.ResourceTitles.Length)
                            : Localize("Study_Resource"), palette, [.. values]));
                }
                var stats = CombinedStats(state, content.ResourceIds);
                var due = state.Cards.FirstOrDefault(card => card.Activity == PlanActivityType.VocabularyReview)?.VocabDueCount;
                if (stats is not null)
                    children.Add(new Box
                    {
                        Modifier.FillMaxWidth().TestTag(key + ".mastery"),
                        MasteryBar(stats.Words == 0 ? 0f : (float)stats.Known / stats.Words, palette),
                    });
                var measures = new List<string>();
                if (stats is not null)
                    measures.Add(StudyFormat("Study_ResourceStats", stats.MasteryPercent, stats.Words));
                if (StudyBoardRules.GuidedWords(Localize, state.Narrative?.VocabInsight?.NewCount, state.Narrative?.VocabInsight?.ReviewCount, due) is { } words)
                    measures.Add(words);
                if (measures.Count > 0)
                    children.Add(StudyCaption(string.Join(" · ", measures), palette, key + ".mastery.text"));
                if (StudySkillTitle(state, content.SkillId) is { } skill)
                {
                    children.Add(new HorizontalDivider { Color = palette.Border });
                    var skillText = Body(skill, palette, modifier: Modifier.TestTag(key + ".skill.title"));
                    skillText.FontWeight = FontWeight.SemiBold;
                    children.Add(GuidedSkillRow(key + ".skill", skill, skillText, palette));
                }
                if (DailyReviewWords.Guided(state.DailyReview) is { } reviewLine)
                    children.Add(Captioned(key + ".daily-review", Localize("Activity_DailyReview"), palette,
                        StudyStrong(reviewLine, palette, key + ".daily-review.line")));
                // A plan card that was refused: the plan was read again and the card is named
                // (iOS StudyBoardComponent, NativeDashboardPresenter.ReloadAfterRefusedCardAsync).
                if (state.RefusedCard is { } refused)
                    children.Add(StatusAlert(string.Format(CultureInfo.CurrentCulture,
                            Localize(NativeText.CardRefused),
                            refused.TitleKey is { } refusedKey ? Localize(refusedKey) : refused.Title),
                        palette, automationId: "native.plan.refused"));
                break;
            case NativePhase.Idle or NativePhase.Loading:
                children.Add(StudyLoading(key + ".loading", palette));
                break;
            case NativePhase.Empty:
                children.Add(Body(Localize(state.ErrorKey ?? NativeText.NoPlan), palette, secondary: true,
                    modifier: Modifier.TestTag(key + ".empty")));
                children.Add(Action(Localize("Dashboard_GeneratePlan"), key + ".generate", GeneratePlan,
                    StudyCommandsEnabled, fillWidth: false));
                break;
            case NativePhase.PendingSync:
                children.Add(Body(Localize("Native_SyncPending"), palette, secondary: true,
                    modifier: Modifier.TestTag(key + ".sync")));
                children.Add(Action(Localize(NativeText.Retry), "native.dashboard.sync.retry", RefreshPlan,
                    StudyCommandsEnabled, primary: false, fillWidth: false));
                break;
            default:
                children.Add(StatusAlert(DashboardErrorText(state.ErrorKey), palette, error: true,
                    automationId: key + ".error"));
                if (state.Phase == NativePhase.Error)
                    children.Add(Action(Localize(NativeText.Retry), key + ".retry", GeneratePlan,
                        StudyCommandsEnabled, primary: false, fillWidth: false));
                break;
        }
        return InUseCard(key, palette, children);
    }

    private ComposableNode GuidedCollapsed(NativeDashboardState state, AndroidVisualPalette palette)
    {
        var content = state.Phase == NativePhase.Ready
            ? NativeStudyBoard.GuidedContent(state.Cards) : NativeGuidedContent.None;
        var (done, total) = state.Phase == NativePhase.Ready ? NativeStudyBoard.StepCount(state.Cards) : (0, 0);
        ComposableNode? ring = total == 0 ? null
            : StepRing(StudyPrefix + ".guided.collapsed.ring", (float)done / total, $"{done}/{total}", 48, palette,
                StudyFormat("Study_PlanSteps", done, total));
        return CollapsedFocus(StudyPrefix + ".guided.collapsed", GuidedIcon(), Localize("Study_Guided"),
            StudyResourceLine(content.ResourceTitles, StudySkillTitle(state, content.SkillId)), ring,
            NativeDashboardMode.TodaysPlan, palette);
    }

    private ComposableNode SelfStudyExpanded(NativeDashboardState state, AndroidVisualPalette palette)
    {
        const string key = StudyPrefix + ".self";
        var children = new List<ComposableNode>
        {
            FocusLabel(key + ".label", SelfStudyIcon(), Localize("Study_SelfStudy"), palette),
        };
        if (state.ChooseOwn is not { } choice)
        {
            children.Add(StudyLoading(key + ".loading", palette));
            return InUseCard(key, palette, children);
        }
        if (choice.ErrorKey is { } error)
        {
            children.Add(StatusAlert(Localize(error), palette, error: true, automationId: key + ".error"));
            children.Add(Action(Localize(NativeText.Retry), key + ".retry", RetryChooseOwn,
                StudyCommandsEnabled, primary: false, fillWidth: false));
            return InUseCard(key, palette, children);
        }
        var selected = choice.SelectedResourceIds.IsDefault ? [] : choice.SelectedResourceIds;
        var resources = (choice.Resources.IsDefault ? [] : choice.Resources)
            .Where(option => selected.Contains(option.Id, StringComparer.Ordinal)).ToArray();
        var lines = new List<ComposableNode>();
        if (resources.Length == 0)
            lines.Add(StudyStrong(Localize("Study_ChooseResources"), palette, key + ".resources.choose", palette.PrimaryText));
        foreach (var resource in resources)
        {
            var id = $"{key}.resource.{Uri.EscapeDataString(resource.Id)}";
            var title = StudyStrong(resource.Title, palette, id + ".title");
            title.MaxLines = 2;
            title.Overflow = TextOverflow.Ellipsis;
            lines.Add(title);
            if (state.ResourceStats.TryGetValue(resource.Id, out var stats))
                lines.Add(StudyCaption(StudyFormat("Study_ResourceStats", stats.MasteryPercent, stats.Words),
                    palette, id + ".stats"));
        }
        if (resources.Length > 1 && CombinedStats(state, [.. resources.Select(resource => resource.Id)]) is { } combined)
            lines.Add(StudyStrong(StudyFormat("Study_CombinedStats", combined.MasteryPercent, combined.Words),
                palette, key + ".resources.combined", palette.KnownText));
        if (state.ResourceStatsErrorKey is { } countsError)
            lines.Add(StudyCaption(Localize(countsError), palette, key + ".counts-error"));
        children.Add(SelfStudyRow(key + ".resources",
            resources.Length > 1 ? StudyFormat("Study_ResourcesCombined", resources.Length) : Localize("Study_Resource"),
            lines, ChooseSelector.Resources, palette));
        var skill = StudySkillTitle(state, choice.SelectedSkillId);
        children.Add(SelfStudyRow(key + ".skill", Localize("Study_Skill"),
            [skill is null
                ? StudyStrong(Localize("Study_ChooseSkill"), palette, key + ".skill.choose", palette.PrimaryText)
                : StudyStrong(skill, palette, key + ".skill.title")],
            ChooseSelector.Skills, palette));
        return InUseCard(key, palette, children);
    }

    // A row of the Self study card: its heading over what is chosen, opening the chooser.
    private ComposableNode SelfStudyRow(string tag, string heading, List<ComposableNode> lines,
        ChooseSelector chooser, AndroidVisualPalette palette)
    {
        var enabled = StudyCommandsEnabled && Dashboard.ChooseOwn is { ErrorKey: null };
        var modifier = Modifier.FillMaxWidth().HeightIn(min: AndroidVisualTheme.ControlHeight).TestTag(tag);
        modifier = enabled
            ? modifier.Clickable(() => Publish(() => _chooseSelector.Value = (int)chooser)).Semantics(semantics =>
            {
                semantics.ContentDescription(heading);
                semantics.Role(SemanticsRole.Button);
            })
            : modifier.Semantics(semantics => semantics.ContentDescription(heading));
        var column = new Column(Arrangement.SpacedBy(2))
        {
            Modifier.Weight(1f),
            StudyCaption(heading, palette, tag + ".heading"),
        };
        foreach (var line in lines)
            column.Add(line);
        return new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
        {
            modifier.Padding(vertical: 6),
            column,
            new Icon(Icons.AutoMirrored.Default.KeyboardArrowRight, null)
            {
                Modifier = Modifier.Size(20),
                Tint = palette.SecondaryText,
            },
        };
    }

    private ComposableNode SelfStudyCollapsed(NativeDashboardState state, AndroidVisualPalette palette)
    {
        var choice = state.ChooseOwn;
        var selected = choice?.SelectedResourceIds is { IsDefault: false } ids ? ids : [];
        var titles = (choice?.Resources is { IsDefault: false } all ? all : [])
            .Where(option => selected.Contains(option.Id, StringComparer.Ordinal))
            .Select(option => option.Title).ToImmutableArray();
        var skill = StudySkillTitle(state, choice?.SelectedSkillId);
        var line = titles.IsEmpty && skill is null
            ? Localize("Study_ChooseWhatToStudy") : StudyResourceLine(titles, skill);
        return CollapsedFocus(StudyPrefix + ".self.collapsed", SelfStudyIcon(), Localize("Study_SelfStudy"), line,
            null, NativeDashboardMode.ChooseOwn, palette);
    }

    // ---- Recent -------------------------------------------------------------------------------

    /// <summary>
    /// Up to three Self study combinations studied before in this language, last used first,
    /// leaving out the current choice. A row's first resource leads; then "+N more", the skill
    /// and when it was last used. Tapping one makes it the Self study choice.
    /// </summary>
    private ComposableNode? StudyRecent(NativeDashboardState state, AndroidVisualPalette palette)
    {
        const string key = StudyPrefix + ".recent";
        if (state.RecentSelfStudy.IsDefaultOrEmpty || state.ChooseOwn is not { } choice)
            return null;
        var current = choice.SelectedResourceIds.IsDefault ? [] : choice.SelectedResourceIds;
        var resourceTitles = (choice.Resources.IsDefault ? [] : choice.Resources)
            .ToDictionary(option => option.Id, option => option.Title, StringComparer.Ordinal);
        var rows = new List<ComposableNode>();
        var shown = 0;
        foreach (var recent in state.RecentSelfStudy)
        {
            if (shown == NativeDashboardPresenter.RecentShown)
                break;
            var isCurrent = recent.SkillId == choice.SelectedSkillId
                && recent.ResourceIds.Order(StringComparer.Ordinal).SequenceEqual(current.Order(StringComparer.Ordinal));
            if (isCurrent)
                continue;
            var titles = recent.ResourceIds.Where(resourceTitles.ContainsKey).Select(id => resourceTitles[id]).ToArray();
            var skill = StudySkillTitle(state, recent.SkillId);
            if (titles.Length == 0 && skill is null)
                continue;
            var parts = new List<string>();
            if (titles.Length > 1)
                parts.Add(StudyFormat("Study_MoreCount", titles.Length - 1));
            if (titles.Length > 0 && skill is not null)
                parts.Add(skill);
            parts.Add(LastUsed(recent.LastStudiedAt));
            var first = titles.Length > 0 ? titles[0] : skill!;
            var id = $"{key}.row.{Uri.EscapeDataString(recent.Id)}";
            var recentId = recent.Id;
            var spoken = $"{first}, {string.Join(", ", parts)}";
            if (shown > 0)
                rows.Add(new HorizontalDivider { Color = palette.Border });
            var modifier = Modifier.FillMaxWidth().HeightIn(min: AndroidVisualTheme.ControlHeight).TestTag(id);
            modifier = StudyCommandsEnabled
                ? modifier.Clickable(() => SelectRecentSelfStudy(recentId)).Semantics(semantics =>
                {
                    semantics.ContentDescription(spoken);
                    semantics.Role(SemanticsRole.Button);
                })
                : modifier.Semantics(semantics => semantics.ContentDescription(spoken));
            var title = StudyStrong(first, palette, id + ".title");
            title.MaxLines = 1;
            title.Overflow = TextOverflow.Ellipsis;
            var line = StudyCaption(string.Join(" · ", parts), palette, id + ".line");
            line.MaxLines = 1;
            line.Overflow = TextOverflow.Ellipsis;
            rows.Add(new Column(Arrangement.SpacedBy(2))
            {
                modifier.Padding(vertical: 6),
                title,
                line,
            });
            shown++;
        }
        if (shown == 0)
            return null;
        var card = new Column(Arrangement.SpacedBy(4))
        {
            Modifier.FillMaxWidth().Padding(horizontal: AndroidVisualTheme.CardPadding, vertical: 8),
        };
        foreach (var row in rows)
            card.Add(row);
        var surface = new Surface
        {
            Modifier = Modifier.FillMaxWidth().TestTag(key + ".card"),
            Shape = Shape.RoundedCorners(StudyCardRadius),
            Color = palette.Card,
        };
        surface.Add(card);
        var label = StudyCaption(Localize("Study_Recent").ToUpper(CultureInfo.CurrentCulture), palette, key + ".label");
        label.Modifier = Modifier.TestTag(key + ".label").Semantics(semantics => semantics.Heading());
        return new Column(Arrangement.SpacedBy(8))
        {
            Modifier.FillMaxWidth().TestTag(key),
            label,
            surface,
        };
    }

    // When a Recent combination was last used, on the learner's calendar.
    private static string LastUsed(DateTime studiedUtc)
    {
        var days = DateTime.Now.Date.Subtract(studiedUtc.ToLocalTime().Date).Days;
        return days switch
        {
            <= 0 => Localize("Study_UsedToday"),
            1 => Localize("Study_UsedYesterday"),
            < 7 => StudyFormat("Study_UsedDaysAgo", days),
            _ => studiedUtc.ToLocalTime().ToString("d", CultureInfo.CurrentCulture),
        };
    }

    // ---- Activities card ----------------------------------------------------------------------

    /// <summary>
    /// The tiles in their fixed order, today's plan steps marked, the plan's minutes left and
    /// the filter. <paramref name="modifier"/> places the card (beside the focus column or below).
    /// </summary>
    private ComposableNode StudyActivitiesCard(AndroidVisualPalette palette, Modifier modifier,
        double? aloneWidth = null)
    {
        const string key = StudyPrefix + ".activities";
        var state = Dashboard;
        var focus = state.Mode;
        var guided = focus != NativeDashboardMode.ChooseOwn;
        var marks = guided && state.Phase == NativePhase.Ready
            ? NativeStudyBoard.Marks(state.Cards)
            : ImmutableDictionary<string, NativePlanMark>.Empty;
        var name = Heading(Localize("Dashboard_Activities"), palette, 20,
            Modifier.TestTag(key + ".title").Semantics(semantics => semantics.Heading()));
        var width = aloneWidth ?? (NativeAdaptiveLayout.StudyBoardSideBySide(WindowWidthDp, WindowFontScale)
            ? WindowWidthDp - NativeAdaptiveLayout.StudyFocusColumnWidth : WindowWidthDp);
        // In large text the name has the row, whole, and the time and the filter go under it.
        var isStacked = WindowFontScale > 1 && NativeAdaptiveLayout.EffectiveWidth(width, WindowFontScale) < 350;
        var header = new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically) { Modifier.FillMaxWidth() };
        if (!isStacked)
            header.Add(new Box { Modifier.Weight(1f), name });
        if (guided && state.Phase == NativePhase.Ready && !state.Cards.IsDefaultOrEmpty)
        {
            var remaining = NativeStudyBoard.RemainingMinutes(state.Cards);
            header.Add(new Box
            {
                isStacked ? Modifier.Weight(1f) : Modifier.Companion,
                StudyCaption(remaining == 0
                    ? Localize("Study_PlanComplete") : StudyFormat("Study_MinutesToGo", remaining), palette, key + ".remaining"),
            });
        }
        else if (isStacked)
            header.Add(new Box { Modifier.Weight(1f) });
        header.Add(StudyFilterMenu(focus, palette));
        var content = new Column(Arrangement.SpacedBy(12))
        {
            // Narrower than other cards: a tile keeps its longest word ("Conversation") whole.
            Modifier.FillMaxWidth().Padding(horizontal: 12, vertical: AndroidVisualTheme.CardPadding),
            isStacked ? new Column { Modifier.FillMaxWidth(), name, header } : header,
        };
        if (_studyLaunchErrorKey is { } launchError)
            content.Add(StatusAlert(Localize(launchError), palette, automationId: key + ".launch-error"));
        var guidedContent = state.Phase == NativePhase.Ready
            ? NativeStudyBoard.GuidedContent(state.Cards) : NativeGuidedContent.None;
        var tiles = NativeStudyBoard.Visible(_studyFilter, focus, marks, state.TargetLanguage);
        // Alone across one of a foldable's halves, or beside the focus column on a wide window.
        var columns = aloneWidth is { } alone
            ? NativeAdaptiveLayout.StudyTileColumns(alone, WindowFontScale, besideFocus: false)
            : NativeAdaptiveLayout.StudyTileColumns(WindowWidthDp, WindowFontScale);
        var grid = new Column(Arrangement.SpacedBy(6))
        {
            Modifier.FillMaxWidth().TestTag(key + ".grid"),
        };
        // Daily Review's own line needs more height, and its row goes with it.
        var hasLine = DailyReviewWords.Tile(state.DailyReview) is not null;
        for (var start = 0; start < tiles.Length; start += columns)
        {
            var tall = hasLine && tiles.Skip(start).Take(columns).Any(tile => tile.Route == NativeActivityCatalog.DailyReview);
            var row = new Row(Arrangement.SpacedBy(6))
            {
                Modifier.FillMaxWidth(),
            };
            for (var index = start; index < start + columns; index++)
                row.Add(index < tiles.Length
                    ? StudyTile(tiles[index], state, marks, guidedContent, palette, tall)
                    : new Box { Modifier.Weight(1f) });
            grid.Add(row);
        }
        content.Add(grid);
        var surface = new Surface
        {
            Modifier = modifier.TestTag(key),
            Shape = Shape.RoundedCorners(StudyCardRadius),
            Color = palette.Card,
        };
        surface.Add(content);
        return surface;
    }

    private static string FilterTitle(NativeStudyFilter filter) => Localize(filter switch
    {
        NativeStudyFilter.TodaysPlan => "Study_FilterPlan",
        NativeStudyFilter.Recognize => "Study_GroupRecognize",
        NativeStudyFilter.Understand => "Study_GroupUnderstand",
        NativeStudyFilter.Build => "Study_GroupBuild",
        NativeStudyFilter.Express => "Study_GroupExpress",
        _ => "Study_FilterAll",
    });

    // The filter icon at rest, the filter's name beside it when one is on; a menu of the filters
    // offered with the one in effect checked.
    private ComposableNode StudyFilterMenu(NativeDashboardMode focus, AndroidVisualPalette palette)
    {
        const string key = StudyPrefix + ".activities.filter";
        var current = NativeStudyBoard.Effective(_studyFilter, focus);
        var on = current != NativeStudyFilter.All;
        var spoken = $"{Localize("Study_Filter")}, {FilterTitle(current)}";
        var anchor = new TextButton(() => ToggleMoreMenu(StudyFilterMenuKey), enabled: !Busy.Value)
        {
            Modifier = Modifier.HeightIn(min: AndroidVisualTheme.ControlHeight).TestTag(key)
                .Semantics(semantics =>
                {
                    semantics.ContentDescription(spoken);
                    semantics.StateDescription(FilterTitle(current));
                }),
        };
        var label = new Row(Arrangement.SpacedBy(4), Alignment.Vertical.CenterVertically)
        {
            new Icon(Resource.Drawable.ic_filter_list, null) { Modifier = Modifier.Size(22), Tint = palette.Text },
        };
        if (on)
            label.Add(new Text(FilterTitle(current)) { Color = palette.Text, FontSize = palette.Sp(14) });
        anchor.Add(label);
        var menu = new DropdownMenu(expanded: _moreMenu == StudyFilterMenuKey, onDismissRequest: CloseMoreMenu)
        {
            Modifier = PopupWindowSemantics(Modifier.TestTag(key + ".picker")),
        };
        foreach (var filter in NativeStudyBoard.Filters(focus))
        {
            var title = FilterTitle(filter);
            var chosen = filter == current;
            var value = filter;
            menu.Add(new DropdownMenuItem(text: new Text(title), onClick: () =>
            {
                CloseMoreMenu();
                SetStudyFilter(value);
            })
            {
                Modifier = Modifier.TestTag($"{key}.option.{filter.ToString().ToLowerInvariant()}")
                    .Semantics(semantics =>
                    {
                        semantics.ContentDescription(title);
                        semantics.Selected(chosen);
                    }),
                // Not color alone: the filter in effect carries a check.
                TrailingIcon = chosen
                    ? new Icon(Icons.Default.Check, null) { Modifier = Modifier.Size(20), Tint = palette.Text }
                    : null,
            });
        }
        return new Box { anchor, menu };
    }

    private static Icon StudyTileIcon(string route) => route switch
    {
        NativeStudyBoard.QuizRoute => new(Resource.Drawable.ic_checklist, null) { Modifier = Modifier.Size(22) },
        NativeActivityCatalog.VocabularyMatching => new(Resource.Drawable.ic_grid_view, null) { Modifier = Modifier.Size(22) },
        NativeActivityCatalog.MinimalPairs => new(Resource.Drawable.ic_hearing, null) { Modifier = Modifier.Size(22) },
        NativeActivityCatalog.Reading => new(Resource.Drawable.ic_book, null) { Modifier = Modifier.Size(22) },
        NativeActivityCatalog.VideoWatching => new(Resource.Drawable.ic_ondemand_video, null) { Modifier = Modifier.Size(22) },
        NativeActivityCatalog.Cloze => new(Resource.Drawable.ic_extension, null) { Modifier = Modifier.Size(22) },
        NativeActivityCatalog.Translation => new(Resource.Drawable.ic_translate, null) { Modifier = Modifier.Size(22) },
        NativeActivityCatalog.HowDoYouSay => new(Resource.Drawable.ic_chat_bubble, null) { Modifier = Modifier.Size(22) },
        NativeActivityCatalog.WordAssociation => new(Resource.Drawable.ic_lightbulb, null) { Modifier = Modifier.Size(22) },
        NativeActivityCatalog.Writing => new(Icons.Default.Create, null) { Modifier = Modifier.Size(22) },
        NativeActivityCatalog.Diary => new(Icons.Default.DateRange, null) { Modifier = Modifier.Size(22) },
        NativeActivityCatalog.Shadowing => new(Resource.Drawable.ic_graphic_eq, null) { Modifier = Modifier.Size(22) },
        NativeActivityCatalog.Conversation => new(Resource.Drawable.ic_forum, null) { Modifier = Modifier.Size(22) },
        NativeActivityCatalog.Scene => new(Resource.Drawable.ic_image, null) { Modifier = Modifier.Size(22) },
        NativeActivityCatalog.NumberDrill => new(Resource.Drawable.ic_tag, null) { Modifier = Modifier.Size(22) },
        NativeActivityCatalog.DailyReview => new(Resource.Drawable.ic_sync, null) { Modifier = Modifier.Size(22) },
        NativeActivityCatalog.Conjugation => new(Resource.Drawable.ic_call_split, null) { Modifier = Modifier.Size(22) },
        _ => new(Icons.Default.Info, null) { Modifier = Modifier.Size(22) },
    };

    private ComposableNode StudyTile(NativeStudyTile tile, NativeDashboardState state,
        ImmutableDictionary<string, NativePlanMark> marks, NativeGuidedContent guidedContent,
        AndroidVisualPalette palette, bool tall)
    {
        var id = $"{StudyPrefix}.tile.{tile.Route}";
        var name = Localize(tile.LabelKey);
        marks.TryGetValue(tile.Route, out var mark);
        var available = NativeStudyBoard.IsAvailable(tile, state.Mode, state.ChooseOwn, marks, guidedContent)
            && (mark is not null || state.Mode == NativeDashboardMode.ChooseOwn
                ? CanLaunchSelfStudy(tile.Route)
                : CanLaunchOutsidePlan(tile.Route));
        // The icon at the top leading corner and, for a plan step, its ring across from it. The
        // ring's number and fill say which step is next and which are done, so the tile carries
        // no Next, Resume or Done words.
        var icon = StudyTileIcon(tile.Route);
        icon.Tint = palette.Text;
        var top = new Row(Arrangement.SpaceBetween, Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth().HeightIn(min: StepMarkSize),
            icon,
        };
        if (mark is not null)
            top.Add(StepMark(id + ".ring", mark, palette));
        var title = Body(WholeWords(name), palette, modifier: Modifier.TestTag(id + ".title"));
        title.FontSize = palette.Sp(14);
        title.FontWeight = mark is null ? FontWeight.Normal : FontWeight.SemiBold;
        title.MaxLines = 2;
        title.Overflow = TextOverflow.Ellipsis;
        var body = new Column(Arrangement.SpacedBy(6))
        {
            Modifier.FillMaxWidth().Padding(horizontal: 6, vertical: 10),
            top,
            title,
        };
        // A plan step not yet done shows its planned minutes.
        // A tile's own line: how many words come back, never which. It takes the minutes' place, so the
        // tile stays as tall as the others in its row.
        var line = tile.Route == NativeActivityCatalog.DailyReview ? DailyReviewWords.Tile(state.DailyReview) : null;
        if (line is not null)
            body.Add(StudyCaption(line, palette, id + ".line"));
        else if (mark is { IsDone: false })
            body.Add(StudyCaption(StudyFormat("Study_Minutes", mark.Card.EstimatedMinutes), palette, id + ".status"));
        var spoken = new List<string> { name };
        if (mark is not null)
        {
            spoken.Add(mark.IsExtra ? StudyFormat("Study_ExtraStepSpoken", mark.Step)
                : StudyFormat("Study_StepState", mark.Step, NativeStudyBoard.StepCount(state.Cards).Total,
                    (int)Math.Round(mark.Fraction * 100)));
            if (mark.IsNext)
                spoken.Add(Localize(mark.IsResume ? "Study_Resume" : "Study_Next"));
            if (mark.IsDone)
                spoken.Add(Localize("Study_Done"));
        }
        // "Resume" is already said when it is also the step to do next.
        if (line is not null && !spoken.Contains(line))
            spoken.Add(line);
        if (!available && state.Mode == NativeDashboardMode.ChooseOwn && tile.UsesFocusContent)
            spoken.Add(Localize("Study_Unavailable"));
        var description = string.Join(", ", spoken);
        var route = tile.Route;
        var enabled = available && (StudyCommandsEnabled || _preview && mark is not null && !Busy.Value);
        // One height for every tile, so a row lines up whether a tile carries a plan ring, a
        // one-line or two-line name, and a status line or none.
        var modifier = Modifier.Weight(1f)
            .HeightIn(min: (int)Math.Ceiling((tall ? 138 : 120) * Math.Max(1f, WindowFontScale)))
            .TestTag(id)
            .Alpha(enabled ? 1f : 0.45f);
        modifier = enabled
            ? modifier.Clickable(() => LaunchStudyTile(route)).Semantics(semantics =>
            {
                semantics.ContentDescription(description);
                semantics.Role(SemanticsRole.Button);
            })
            : modifier.Semantics(semantics =>
            {
                semantics.ContentDescription(description);
                semantics.StateDescription(Localize("Study_Unavailable"));
            });
        var surface = new Surface
        {
            Modifier = modifier,
            Shape = Shape.RoundedCorners(12),
            Color = palette.Tile,
        };
        surface.Add(body);
        return surface;
    }

    // Known words over the words, on a track that shows on the raised card. Drawn as two boxes:
    // Material's linear indicator puts a stop dot at the end of the track, which reads as
    // progress at 0%.
    private static ComposableNode MasteryBar(float fraction, AndroidVisualPalette palette)
    {
        var track = new Box
        {
            Modifier.FillMaxWidth().Height(6).Background(palette.Border, Shape.RoundedCorners(3)),
        };
        if (fraction > 0f)
            track.Add(new Box
            {
                Modifier.FillMaxWidth(Math.Clamp(fraction, 0f, 1f)).Height(6)
                    .Background(palette.Success, Shape.RoundedCorners(3)),
            });
        return track;
    }

    private const int StepMarkSize = 30;

    // A plan step: a ring with its number, filled from the bottom as the step goes on and solid when it
    // is done. One past the study time is muted until then.
    private ComposableNode StepMark(string tag, NativePlanMark mark, AndroidVisualPalette palette)
    {
        var tint = mark.IsExtra ? palette.TertiaryText : palette.Success;
        var fraction = (float)Math.Clamp(mark.Fraction, 0, 1);
        var done = mark.IsDone;
        var line = 3 * WindowDensity;
        var modifier = Modifier.Size(new Dp(StepMarkSize * Math.Max(1, WindowFontScale))).TestTag(tag);
        if (mark.IsExtra && !done)
            modifier = modifier.Alpha(0.45f);
        return new Box
        {
            modifier.ClearAndSetSemantics(_ => { }).DrawBehind(scope =>
            {
                var radius = scope.Size.Width / 2;
                if (done)
                {
                    scope.DrawCircle(tint, radius);
                    return;
                }
                if (fraction > 0)
                    scope.ClipRect(new Rect(0, scope.Size.Height * (1 - fraction), scope.Size.Width, scope.Size.Height),
                        filled => filled.DrawCircle(tint.WithOpacity(0.35f), radius));
                scope.DrawCircle(tint, radius - line / 2, style: DrawingStyle.Stroke(line));
            }),
            new Text(mark.Step.ToString(CultureInfo.CurrentCulture))
            {
                Modifier = Modifier.Align(Alignment.Center),
                Color = !done ? palette.Text : mark.IsExtra ? palette.Background : palette.OnSuccess,
                FontSize = palette.Sp(14),
                FontWeight = FontWeight.Bold,
            },
        };
    }

    // How much of the plan is done: a determinate ring with done of total in the middle.
    private ComposableNode StepRing(string tag, float fraction, string label, int size,
        AndroidVisualPalette palette, string spoken) => new Box
    {
        Modifier.Size(new Dp(size * Math.Max(1, WindowFontScale))).TestTag(tag)
            .ClearAndSetSemantics(semantics => semantics.ContentDescription(spoken)),
        new CircularProgressIndicator
        {
            Modifier = Modifier.FillMaxSize(),
            Progress = Math.Clamp(fraction, 0f, 1f),
            Color = palette.Success,
            TrackColor = palette.Border,
            StrokeWidthDp = 3,
        },
        new Text(label)
        {
            Modifier = Modifier.Align(Alignment.Center),
            Color = palette.Text,
            FontSize = palette.Sp(12),
            FontWeight = FontWeight.SemiBold,
        },
    };

    // ---- What to read or watch ----------------------------------------------------------------

    /// <summary>
    /// The learner's resources that work for Reading or Video Watching, newest first, when none that was
    /// chosen does. A row starts the activity with it.
    /// </summary>
    private ComposableNode RenderResourcePicker(ResourcePick picker, AndroidVisualPalette palette) => new Composed(composer =>
    {
        const string key = StudyPrefix + ".resource";
        var (title, none) = ActivityResources.Keys(picker.Route);
        var searches = picker.Offered.Length >= ActivityResources.SearchFrom;
        var content = new Column(Arrangement.SpacedBy(8))
        {
            // With a search field the sheet keeps its height, however few are found.
            (searches ? Modifier.FillMaxWidth().FillMaxHeight(0.94f).ImePadding() : Modifier.FillMaxWidth())
                .Padding(horizontal: AndroidVisualTheme.PagePadding, vertical: AndroidVisualTheme.CardPadding),
            Heading(Localize(title), palette, 20,
                Modifier.Semantics(semantics => semantics.Heading())),
        };
        if (searches)
        {
            var label = Localize("Study_SearchResources");
            content.Add(new OutlinedTextField(picker.Search, enabled: true, singleLine: true)
            {
                Modifier = Modifier.FillMaxWidth().TestTag(key + ".search").Semantics(semantics => semantics.ContentDescription(label)),
                Placeholder = new Text(label),
                LeadingIcon = new Icon(Icons.Default.Search, null) { Modifier = Modifier.Size(20), Tint = palette.SecondaryText },
            });
        }
        content.Add(new Composed(_ =>
        {
            // Only the list is composed again for a letter.
            var shown = ActivityResources.Found(picker.Offered, picker.Search.Value.Text);
            return new Column
            {
                Modifier.FillMaxWidth().Weight(1f, fill: searches),
                shown.IsEmpty ? Body(Localize(picker.Offered.IsEmpty ? none : "Study_NoneFound"), palette, secondary: true, modifier: Modifier.TestTag(key + ".empty"))
                    : new LazyColumn<ActivityResourceOption>(shown, option => ResourceRow(picker.Route, option, palette))
                    {
                        Key = option => option.ResourceId,
                        Modifier = Modifier.FillMaxWidth().TestTag(key + ".rows"),
                    },
            };
        }));
        content.Add(Action(Localize("Common_Cancel"), key + ".cancel", DismissResourcePicker,
            !Busy.Value, primary: false));
        var sheet = new ModalBottomSheet(DismissResourcePicker, composer.Remember(() => new SheetStateHolder(skipPartiallyExpanded: true)))
        {
            Modifier = PopupWindowSemantics(Modifier.TestTag(key + ".screen")),
        };
        sheet.Add(content);
        return sheet;
    });

    private ComposableNode ResourceRow(string route, ActivityResourceOption option, AndroidVisualPalette palette)
    {
        var id = $"{StudyPrefix}.resource.option.{Uri.EscapeDataString(option.ResourceId)}";
        var added = StudyFormat("Study_VideoAdded", option.AddedAt.ToLocalTime().ToString("d", CultureInfo.CurrentCulture));
        var spoken = $"{option.Title}, {added}";
        var resourceId = option.ResourceId;
        var title = StudyStrong(option.Title, palette, id + ".title");
        title.MaxLines = 2;
        title.Overflow = TextOverflow.Ellipsis;
        return new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth().HeightIn(min: AndroidVisualTheme.ControlHeight).TestTag(id)
                .Clickable(() => PickResource(resourceId))
                .Semantics(semantics =>
                {
                    semantics.ContentDescription(spoken);
                    semantics.Role(SemanticsRole.Button);
                })
                .Padding(vertical: 8),
            new Icon(route == NativeActivityCatalog.Reading ? Resource.Drawable.ic_book : Resource.Drawable.ic_ondemand_video, null) { Modifier = Modifier.Size(22), Tint = palette.SecondaryText },
            new Column(Arrangement.SpacedBy(2))
            {
                Modifier.Weight(1f),
                title,
                StudyCaption(added, palette, id + ".added"),
            },
        };
    }

    // ---- Shared pieces ------------------------------------------------------------------------

    private static string StudyFormat(string key, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, Localize(key), values);

    private static Text StudyCaption(string value, AndroidVisualPalette palette, string tag)
    {
        var text = Body(value, palette, secondary: true, modifier: Modifier.TestTag(tag));
        text.FontSize = palette.Sp(13);
        return text;
    }

    private static Text StudyStrong(string value, AndroidVisualPalette palette, string tag, Color? color = null)
    {
        var text = Body(value, palette, modifier: Modifier.TestTag(tag));
        text.FontSize = palette.Sp(14);
        text.FontWeight = FontWeight.SemiBold;
        if (color is { } tone)
            text.Color = tone;
        return text;
    }

    private ComposableNode StudyLoading(string tag, AndroidVisualPalette palette)
    {
        var label = Localize("Common_Loading");
        return new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth().Padding(vertical: 8).TestTag(tag)
                .Semantics(semantics => semantics.ContentDescription(label)),
            new CircularProgressIndicator { Modifier = Modifier.Size(24) },
            Body(label, palette, secondary: true),
        };
    }

    private static string? StudySkillTitle(NativeDashboardState state, string? skillId) =>
        StudySkillOption(state, skillId)?.Title;

    private static NativeChooseOwnOption? StudySkillOption(NativeDashboardState state, string? skillId) =>
        skillId is null ? null
        : state.ChooseOwn?.Skills is { IsDefault: false } skills
            ? skills.FirstOrDefault(option => option.Id == skillId)
            : null;

    private static string StudyResourceLine(ImmutableArray<string> titles, string? skill)
    {
        var parts = new List<string>();
        if (!titles.IsDefaultOrEmpty)
        {
            parts.Add(titles[0]);
            if (titles.Length > 1)
                parts.Add(StudyFormat("Study_MoreCount", titles.Length - 1));
        }
        if (!string.IsNullOrWhiteSpace(skill))
            parts.Add(skill);
        return string.Join(" · ", parts);
    }

    private static ResourceWordStats? CombinedStats(NativeDashboardState state, ImmutableArray<string> ids)
    {
        if (ids.IsDefaultOrEmpty)
            return null;
        var found = ids.Where(state.ResourceStats.ContainsKey).Select(id => state.ResourceStats[id]).ToArray();
        return found.Length == 0 ? null : new(found.Sum(stat => stat.Words), found.Sum(stat => stat.Known));
    }

    /// <summary>
    /// Dashboard_UnableToLoadPlan carries a {0} reason; fill it as iOS
    /// DashboardSections.PlanErrorText does instead of showing the placeholder.
    /// </summary>
    private static string DashboardErrorText(string? errorKey)
    {
        var key = errorKey ?? NativeText.PlanError;
        var localized = Localize(key);
        return key == NativeText.PlanError
            ? string.Format(CultureInfo.CurrentCulture, localized, Localize(NativeText.UnexpectedError))
            : localized;
    }
}
