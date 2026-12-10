using System.Globalization;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Next;

/// <summary>
/// First-run onboarding (source Features/Onboarding/OnboardingView and Onboarding.razor): six
/// steps on the shared NativeAuthPresenter onboarding calls. The steps are pages of one Form
/// (source too), not a paged TabView.
/// </summary>
internal sealed class OnboardingComponent(NextApplicationController controller) : Component
{
    private const string Screen = "native.onboarding.screen";
    private int _renderedStep = -1;
    private bool _nameFocused;

    protected override Element Body()
    {
        var text = NextApplicationController.Text;
        // The draft loads for this owner first; the root keeps its key on this path too.
        if (!controller.IsOnboardingShown)
            return new Form(Screen)
            {
                ScrollDismissesKeyboard = "interactively",
                BackgroundLight = AppColors.Page.Light,
                BackgroundDark = AppColors.Page.Dark,
                RowBackgroundLight = AppColors.Card.Light,
                RowBackgroundDark = AppColors.Card.Dark,
                Children = [new Section("native.onboarding.loading.section")
                {
                    Children = [new Progress("native.onboarding.loading") { Title = string.Empty, AccessibilityText = text("Common_Loading") }],
                }],
            };
        var style = controller.Style;
        var appearance = controller.Appearance;
        var busy = controller.IsBusy;
        var step = controller.OnboardingStep;
        var draft = controller.OnboardingDraft;
        // Source FocusRequested: the name field takes focus each time its step opens.
        if (step != _renderedStep)
            _nameFocused = step == 3;
        _renderedStep = step;
        var sections = new List<Element>
        {
            // Source OnboardingView.Heading: on the page (no row background), the welcome one centred.
            new Section("native.onboarding.heading.section")
            {
                Children = [new Surface("native.onboarding.heading.content")
                {
                    FlexibleWidth = true,
                    FrameAlignment = step == 0 ? "center" : "leading",
                    RowBackgroundHidden = true,
                    Children = [style.Text("native.onboarding.heading", text(step switch
                    {
                        0 => "Onboarding_Welcome",
                        1 => "Onboarding_NativeLanguage",
                        2 => "Onboarding_TargetLanguage",
                        3 => "Onboarding_YourName",
                        4 => "Onboarding_LearningPreferences",
                        _ => "Onboarding_AllSet",
                    }), step == 0 ? SourceTextRole.Display : SourceTextRole.Title1, heading: true)],
                }],
            },
        };
        var notices = new List<Element>();
        if (controller.Auth.HasPendingSync)
            notices.Add(style.Text("native.onboarding.sync.pending",
                $"{text("DebugHealth_CoreSync")}: {text("DebugHealth_Pending")}", SourceTextRole.Body2,
                NextTextTone.Secondary));
        if (controller.OnboardingErrorKey is { } error)
            notices.Add(style.Text("native.onboarding.error", text(error), SourceTextRole.Body2,
                NextTextTone.Danger));
        if (notices.Count > 0)
            sections.Add(new Section("native.onboarding.notices") { Children = [.. notices] });

        switch (step)
        {
            case 0:
                sections.Add(Intro(style, text("Onboarding_SetupJourney")));
                sections.Add(new Section("native.onboarding.start.section")
                {
                    Children = [DrawnRow("native.onboarding.start.row", NextStyle.Prominent("native.onboarding.start",
                        text("Onboarding_GetStarted"), !busy, controller.NextOnboardingStep))],
                });
                break;
            case 1:
                sections.Add(Languages(style, "native", NativeOnboardingOptions.NativeLanguages,
                    draft.NativeLanguage, busy, language => controller.ChooseOnboardingLanguage(true, language)));
                break;
            case 2:
                sections.Add(Languages(style, "target", NativeOnboardingOptions.TargetLanguages,
                    draft.TargetLanguage, busy, language => controller.ChooseOnboardingLanguage(false, language)));
                break;
            case 3:
                sections.Add(new Section("native.onboarding.name.section")
                {
                    Children = [new TextField("native.onboarding.name")
                    {
                        AccessibilityText = text("Onboarding_YourName"),
                        Placeholder = text("Onboarding_EnterName"),
                        Value = draft.Name,
                        IsEnabled = !busy,
                        Focused = _nameFocused,
                        FocusChanged = focused => _nameFocused = focused,
                        Changed = name => controller.ChangeOnboardingDraft(controller.OnboardingDraft with { Name = name }),
                    }],
                });
                if (controller.OnboardingNamesLoading)
                    sections.Add(new Section("native.onboarding.names.section")
                    {
                        Children = [new HStack("native.onboarding.names.loading")
                        {
                            Children =
                            [
                                new Progress("native.onboarding.names.progress"),
                                style.Text("native.onboarding.names.loading.label",
                                    text("Onboarding_GeneratingNames"), SourceTextRole.Body2, NextTextTone.Secondary),
                            ],
                        }],
                    });
                else if (!controller.OnboardingNames.IsDefaultOrEmpty)
                    sections.Add(new Section("native.onboarding.names.section")
                    {
                        HeaderColorLight = AppColors.Text.Light,
                        HeaderColorDark = AppColors.Text.Dark,
                        Title = text("Onboarding_OrChooseSuggested"),
                        Children = [.. controller.OnboardingNames.Select((name, index) =>
                            (Element)new ActionButton($"native.onboarding.names.{index}")
                            {
                                Title = name,
                                // Source NativeForm.Action: Primary tint and label ink.
                                TintLight = AppColors.PrimaryText.Light,
                                TintDark = AppColors.PrimaryText.Dark,
                                ForegroundLight = AppColors.PrimaryText.Light,
                                ForegroundDark = AppColors.PrimaryText.Dark,
                                IsEnabled = !busy,
                                Action = () => controller.ChooseOnboardingName(name),
                            })],
                    });
                break;
            case 4:
                sections.Add(Preferences(text, draft, busy));
                break;
            default:
                sections.Add(Intro(style, text("Onboarding_CreateStarterContent")));
                if (busy)
                {
                    string[] keys = controller.OnboardingCreatingStarter
                        ? ["Onboarding_SavingProfile", "Onboarding_GeneratingVocab", "Onboarding_CreatingSkillProfile"]
                        : ["Onboarding_SavingProfile"];
                    var done = controller.OnboardingStepsDone;
                    sections.Add(new Section("native.onboarding.steps")
                    {
                        Children = [.. keys.Select((key, index) =>
                        {
                            var id = $"native.onboarding.progress.{index}";
                            Element marker = index == done
                                ? new Progress(id + ".marker")
                                : NextStyle.Glyph(id + ".marker", index < done ? "checkmark.circle.fill" : "circle",
                                    index < done ? AppColors.Success : AppColors.Secondary, imageScale: NextStyle.SourceImageScale);
                            return (Element)new HStack(id)
                            {
                                Children = [marker, style.Text(id + ".label", text(key), SourceTextRole.Body2)],
                            };
                        })],
                    });
                }
                else
                {
                    sections.Add(new Section("native.onboarding.finish.section")
                    {
                        Children = [DrawnRow("native.onboarding.finish.starter.row",
                            NextStyle.Prominent("native.onboarding.finish.starter",
                                text("Onboarding_CreateStarter"), true, () => controller.FinishOnboarding(true)))],
                    });
                    sections.Add(new Section("native.onboarding.skip.section")
                    {
                        Children = [new ActionButton("native.onboarding.finish.skip")
                        {
                            Title = text("Onboarding_SkipSetup"),
                            // Source NativeForm.Action: Primary tint and label ink.
                            TintLight = AppColors.PrimaryText.Light,
                            TintDark = AppColors.PrimaryText.Dark,
                            ForegroundLight = AppColors.PrimaryText.Light,
                            ForegroundDark = AppColors.PrimaryText.Dark,
                            Action = () => controller.FinishOnboarding(false),
                        }],
                    });
                }
                break;
        }

        if (step is > 0 and < NextApplicationController.OnboardingSteps - 1)
            sections.Add(new Section("native.onboarding.navigation")
            {
                RowBackgroundLight = AppColors.Page.Light,
                RowBackgroundDark = AppColors.Page.Dark,
                // Source HStack(back, next) with ItemGap spacing. The released app draws each button
                // leading in an equal half of the row (Back x 32, Next x 205), so match that drawing.
                Children = [new Surface("native.onboarding.navigation.row")
                {
                    Axis = "horizontal",
                    Spacing = SourceUiLayout.ItemGap,
                    FlexibleWidth = true,
                    Children =
                    [
                        Half("native.onboarding.back.half", new ActionButton("native.onboarding.back")
                        {
                            Title = text("Onboarding_Back"),
                            Style = "bordered",
                            // Source NativeForm.Bordered: Primary tint and label ink.
                            TintLight = AppColors.PrimaryText.Light,
                            TintDark = AppColors.PrimaryText.Dark,
                            ForegroundLight = AppColors.PrimaryText.Light,
                            ForegroundDark = AppColors.PrimaryText.Dark,
                            IsEnabled = !busy,
                            Action = controller.BackOnboardingStep,
                        }),
                        Half("native.onboarding.next.half", NextStyle.Prominent("native.onboarding.next",
                            text("Onboarding_Next"), controller.CanGoNextOnboarding, controller.NextOnboardingStep)),
                    ],
                }],
            });

        sections.Add(new Section("native.onboarding.progress.section")
        {
            RowBackgroundLight = AppColors.Page.Light,
            RowBackgroundDark = AppColors.Page.Dark,
            Children = [new Surface("native.onboarding.progress")
            {
                Axis = "horizontal",
                // Source OnboardingView.StepDots: spacing 4.
                Spacing = 4,
                FlexibleWidth = true,
                FrameAlignment = "center",
                Children = [.. Enumerable.Range(0, NextApplicationController.OnboardingSteps).Select(index =>
                {
                    var color = index == step ? appearance.Primary : appearance.InactiveStepDot;
                    return (Element)new AppCircle(index == step ? "native.onboarding.step" : $"native.onboarding.dot.{index}")
                    {
                        Diameter = 8,
                        FillLight = color.Light,
                        FillDark = color.Dark,
                        AccessibilityText = index == step ? $"{step + 1} / {NextApplicationController.OnboardingSteps}" : "",
                    };
                })],
            }],
        });
        sections.Add(new Section("native.onboarding.signout.section")
        {
            Children = [new ActionButton("native.onboarding.signout")
            {
                Title = text("Nav_Logout"),
                Symbol = "arrow.left.square",
                // Source NativeForm.Action: Primary tint and label ink.
                TintLight = AppColors.PrimaryText.Light,
                TintDark = AppColors.PrimaryText.Dark,
                ForegroundLight = AppColors.PrimaryText.Light,
                ForegroundDark = AppColors.PrimaryText.Dark,
                IsEnabled = !busy,
                Action = controller.SignOut,
            }],
        });
        return new Form(Screen) { ScrollDismissesKeyboard = "interactively", BackgroundLight = AppColors.Page.Light, BackgroundDark = AppColors.Page.Dark, RowBackgroundLight = AppColors.Card.Light, RowBackgroundDark = AppColors.Card.Dark, Children = [.. sections] };
    }

    // Source NativeForm.CenteredRow asks for a centred button, but the released app draws it at
    // the row's leading content edge (Get Started x 32), so this page follows the drawn app.
    private static Surface DrawnRow(string key, Element child) => new(key)
    {
        FlexibleWidth = true,
        FrameAlignment = "leading",
        RowBackgroundHidden = true,
        Children = [child],
    };

    private static Surface Half(string key, Element child) => new(key)
    {
        FlexibleWidth = true,
        FrameAlignment = "leading",
        Children = [child],
    };

    private static Section Intro(NextStyle style, string value) => new("native.onboarding.intro.section")
    {
        // Source NativeForm.Notice (not an error): Body2, secondary tone.
        Children = [style.Text("native.onboarding.intro", value, SourceTextRole.Body2, NextTextTone.Secondary)],
    };

    private static Section Languages(NextStyle style, string kind, IEnumerable<string> languages, string selected,
        bool busy, Action<string> choose) => new($"native.onboarding.{kind}.section")
    {
        Children = [.. languages.Select(language =>
        {
            var id = $"native.onboarding.{kind}.{language}";
            var row = new List<Element>
            {
                style.Text(id + ".title", language, SourceTextRole.Body1),
                new Spacer(id + ".spacer"),
                // Released Choice keeps the checkmark in every row (.hidden when not chosen), so
                // each row has the checkmark height.
                new AppSymbol(id + ".selected")
                {
                    Name = "checkmark",
                    ColorLight = AppColors.PrimaryText.Light,
                    ColorDark = AppColors.PrimaryText.Dark,
                    ImageScale = NextStyle.SourceImageScale,
                    Opacity = selected == language ? 1 : 0,
                    AccessibilityHidden = selected != language,
                },
            };
            return (Element)new ActionButton(id)
            {
                AccessibilityText = language,
                AccessibilitySelected = selected == language,
                // Released OnboardingView.Choice: a default Form button, so the whole row takes a
                // tap, with Text ink (SecondaryText when disabled).
                ForegroundLight = busy ? AppColors.Secondary.Light : AppColors.Text.Light,
                ForegroundDark = busy ? AppColors.Secondary.Dark : AppColors.Text.Dark,
                FullWidth = true,
                IsEnabled = !busy,
                Action = () => choose(language),
                Children = [new HStack(id + ".row") { Children = [.. row] }],
            };
        })],
    };

    private Section Preferences(Func<string, string> text, NativeOnboardingDraft draft, bool busy)
    {
        var culture = CultureInfo.CurrentCulture;
        // A stored length outside the options (saved by another client) stays, first.
        var minutes = NativeOnboardingOptions.SessionMinutes.ToList();
        if (!minutes.Contains(draft.PreferredSessionMinutes))
            minutes.Insert(0, draft.PreferredSessionMinutes);
        return new Section("native.onboarding.preferences")
        {
            Children =
            [
                new Picker("native.onboarding.minutes")
                {
                    SystemFont = true,
                    TintLight = AppColors.PrimaryText.Light,
                    TintDark = AppColors.PrimaryText.Dark,
                    Title = text("Onboarding_StudyDuration"),
                    Style = "menu",
                    IsEnabled = !busy,
                    Options = [.. minutes.Select(value => new PickerOption
                    {
                        Value = value.ToString(CultureInfo.InvariantCulture),
                        Title = $"{value.ToString(culture)} {text("PlanMinutesLabel")}",
                    })],
                    Selection = draft.PreferredSessionMinutes.ToString(CultureInfo.InvariantCulture),
                    Changed = value =>
                    {
                        if (!busy && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture,
                                out var chosen) && minutes.Contains(chosen))
                            controller.ChangeOnboardingDraft(controller.OnboardingDraft with
                            {
                                PreferredSessionMinutes = chosen
                            });
                    },
                },
                new Picker("native.onboarding.level")
                {
                    SystemFont = true,
                    TintLight = AppColors.PrimaryText.Light,
                    TintDark = AppColors.PrimaryText.Dark,
                    Title = text("Onboarding_TargetLevel"),
                    Style = "menu",
                    IsEnabled = !busy,
                    Options = [.. NativeOnboardingOptions.CefrLevels.Select(value =>
                        new PickerOption { Value = value, Title = value })],
                    Selection = draft.TargetCefrLevel,
                    Changed = value =>
                    {
                        if (!string.IsNullOrWhiteSpace(value))
                            controller.ChangeOnboardingDraft(controller.OnboardingDraft with { TargetCefrLevel = value });
                    },
                },
            ],
        };
    }
}
