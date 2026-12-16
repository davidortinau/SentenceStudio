using System.Globalization;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Contracts.Auth;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Native.Features.Profile;
using SentenceStudio.Native.Features.Settings;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.iOS.Views.Settings;

/// <summary>
/// Source NativeForm.Page (Styling/NativeForm.cs:19-24): the form ID is on the list and the page
/// ID on the container around it. A Surface is the container (a VStack is not an element).
/// </summary>
internal static class AppFormPage
{
    // Source SettingsView.Form (SettingsView.cs:340-342): every settings page uses these IDs.
    internal const string ScreenId = "native.settings.screen";
    internal const string FormId = "native.settings.form";

    internal static Surface Screen(Form form, string id = ScreenId) => new(id)
    {
        FlexibleWidth = true,
        FlexibleHeight = true,
        Children = [form],
    };
}

/// <summary>
/// The Profile page (source Features/Profile/ProfileView and ApplicationScene.Profile) on the
/// shared ProfileCoordinator: the editable profile, Save in the toolbar, Sign Out last.
/// </summary>
/// <remarks>
/// Delete asks in the system alert, as the source does (Profile.razor ConfirmDelete); Delete sends
/// the request and a refusal shows the reason under the Danger Zone.
/// </remarks>
internal sealed class ProfileComponent(AppController controller) : Component
{
    // Source alert "native.profile.delete.confirmation"; Next names the actions key + "." + id,
    // so this key keeps the source action IDs "native.profile.delete.cancel" and ".confirm".
    private const string Confirmation = "native.profile.delete";

    protected override Element Body()
    {
        var text = AppController.Text;
        var profile = controller.Profile;
        var state = profile?.State;
        Element page = profile is null ? Unavailable(text) : state!.Phase != ProfilePhase.Ready
            ? NotReady(state, text) : Ready(state, text);
        page = controller.Style.MessageToast("native.profile.toast", controller.ProfileToast,
            controller.CloseProfileToast, page);
        return new Alert(Confirmation)
        {
            Title = text("Profile_ConfirmDelete"),
            Message = text("Profile_DeleteConfirmationMessage"),
            IsPresented = state?.ShowDeleteConfirmation == true,
            Actions =
            [
                new DialogAction { Identifier = "cancel", Title = text("Profile_Cancel"), Role = "cancel" },
                new DialogAction
                {
                    Identifier = "confirm", Title = text("Profile_Delete"), Role = "destructive",
                    IsEnabled = !controller.IsDeletingAccount,
                },
            ],
            Selected = id =>
            {
                if (id == "confirm")
                    controller.ConfirmProfileDelete();
                else
                    controller.CancelProfileDelete();
            },
            Dismissed = _ => controller.CancelProfileDelete(),
            Children = [page],
        };
    }

    private Form Unavailable(Func<string, string> text) => Page(text,
    [
        new Section("native.profile.unavailable")
        {
            Children =
            [
                Notice(controller.Style, text, "native.profile.status", text("Profile_LoadFailed"), error: true),
                new ActionButton("native.profile.retry")
                {
                    Title = text(NativeText.Retry),
                    IsEnabled = !controller.IsBusy,
                    Action = controller.OpenProfile,
                },
            ],
        },
        SignOut(controller, text),
    ]);

    private Form NotReady(ProfileState state, Func<string, string> text)
    {
        var status = state.Phase switch
        {
            ProfilePhase.Missing => "NativeProfile_NotFound",
            ProfilePhase.Blocked => "NativeProfile_OwnerUnavailable",
            ProfilePhase.LoadError => "Profile_LoadFailed",
            _ => "Common_Loading",
        };
        var rows = new List<Element>
        {
            state.Phase == ProfilePhase.Loading
                ? new Progress("native.profile.status") { Title = string.Empty, AccessibilityText = text(status) }
                : Notice(controller.Style, text, "native.profile.status", text(status), error: true),
        };
        if (state.Phase is ProfilePhase.Missing or ProfilePhase.LoadError)
            rows.Add(new ActionButton("native.profile.retry")
            {
                Title = text(NativeText.Retry),
                IsEnabled = !controller.IsBusy,
                Action = controller.RetryProfile,
            });
        return Page(text, [new Section("native.profile.unavailable") { Children = [.. rows] },
            SignOut(controller, text)]);
    }

    private Toolbar Ready(ProfileState state, Func<string, string> text)
    {
        var style = controller.Style;
        var draft = state.Draft;
        var editable = !state.IsSaving;
        var sections = new List<Element>();
        Element? saveStatus = state.SaveStatus switch
        {
            ProfileSaveStatus.Saving => new Progress("native.profile.save.status") { Title = string.Empty, AccessibilityText = text("NativeProfile_Saving") },
            ProfileSaveStatus.Saved or ProfileSaveStatus.Failed when state.SaveMessageKey is { } key =>
                Notice(style, text, "native.profile.save.status", text(key),
                    error: state.SaveStatus == ProfileSaveStatus.Failed),
            _ => null,
        };
        if (saveStatus is not null)
            sections.Add(new Section("native.profile.save.section") { Children = [saveStatus] });

        // Save sends only the editable fields; email is read-only so an edit is never dropped.
        sections.Add(new Section("native.profile.personal")
        {
            HeaderColorLight = AppColors.Text.Light,
            HeaderColorDark = AppColors.Text.Dark,
            Title = text("Profile_PersonalInformation"),
            Children =
            [
                AccountParts.Field("native.profile.name", text("Profile_Name"), text("Profile_NamePlaceholder"),
                    draft.Name, editable, value => controller.EditProfile(profile => profile.SetName(value))),
                new LabeledContent("native.profile.email.row")
                {
                    Title = text("Profile_Email"),
                    Children = [new Text("native.profile.email") { Value = draft.Email }],
                },
                style.Text("native.profile.email.readonly", text("NativeProfile_EmailReadOnly"),
                    TextRole.Caption1, AppTextTone.Secondary),
            ],
        });

        var languages = NativeOnboardingOptions.NativeLanguages
            .Select(language => new PickerOption { Value = language, Title = AppController.LanguageName(language) }).ToArray();
        sections.Add(new Section("native.profile.languages")
        {
            HeaderColorLight = AppColors.Text.Light,
            HeaderColorDark = AppColors.Text.Dark,
            Title = text("Profile_LanguageSettings"),
            Children =
            [
                Choice("native.profile.language.native", editable, text("Profile_NativeLanguage"), languages,
                    draft.NativeLanguage, value => controller.EditProfile(profile => profile.SetNativeLanguage(value))),
                Choice("native.profile.language.target", editable, text("Profile_TargetLanguage"), languages,
                    draft.TargetLanguage, value => controller.EditProfile(profile => profile.SetTargetLanguage(value))),
                Choice("native.profile.language.display", editable, text("Profile_DisplayLanguage"),
                    [
                        new PickerOption { Value = "English", Title = text("Profile_DisplayLanguage_English") },
                        new PickerOption { Value = "Korean", Title = text("Profile_DisplayLanguage_Korean") },
                        new PickerOption
                        {
                            Value = LearnerProfileOptions.DisplayLanguageSameAsTarget,
                            Title = text("Profile_DisplayLanguage_SameAsTarget"),
                        },
                    ], draft.DisplayLanguage,
                    value => controller.EditProfile(profile => profile.SetDisplayLanguage(value))),
            ],
        });
        sections.Add(new Section("native.profile.preferences")
        {
            HeaderColorLight = AppColors.Text.Light,
            HeaderColorDark = AppColors.Text.Dark,
            Title = text("Profile_LearningPreferences"),
            Children =
            [
                Choice("native.profile.minutes", editable, text("Profile_SessionDuration"),
                    [.. NativeOnboardingOptions.SessionMinutes.Select(minute => new PickerOption
                    {
                        Value = minute.ToString(CultureInfo.InvariantCulture),
                        Title = minute.ToString(CultureInfo.CurrentCulture),
                    })],
                    draft.PreferredSessionMinutes.ToString(CultureInfo.InvariantCulture),
                    value =>
                    {
                        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var minute))
                            controller.EditProfile(profile => profile.SetSessionMinutes(minute));
                    }),
                Choice("native.profile.level", editable, text("Profile_TargetCEFRLevel"),
                    [.. NativeOnboardingOptions.CefrLevels.Select(level => new PickerOption { Value = level, Title = level })],
                    draft.TargetCefrLevel,
                    value => controller.EditProfile(profile => profile.SetTargetCefrLevel(value))),
            ],
        });

        // Source Profile.razor Change Password: the three secure fields, the rules under the new
        // password once it is typed, and the button while the form is valid.
        var changing = controller.IsChangingPassword;
        var passwordRows = new List<Element>
        {
            Secret("native.profile.password.current", text("Profile_CurrentPassword"),
                text("Profile_CurrentPasswordPlaceholder"), controller.ProfileCurrentPassword, "password",
                !changing, controller.ChangeProfileCurrentPassword),
            Secret("native.profile.password.new", text("Profile_NewPassword"),
                text("Profile_NewPasswordPlaceholder"), controller.ProfileNewPassword, "newPassword",
                !changing, controller.ChangeProfileNewPassword),
        };
        if (!string.IsNullOrEmpty(controller.ProfileNewPassword))
            passwordRows.Add(Rules(style, text, controller.ProfileNewPassword));
        passwordRows.Add(Secret("native.profile.password.confirm", text("Profile_ConfirmNewPassword"),
            text("Profile_ConfirmNewPasswordPlaceholder"), controller.ProfileConfirmPassword, "newPassword",
            !changing, controller.ChangeProfileConfirmPassword));
        if (controller.ProfilePasswordErrorKey is { } passwordError)
            passwordRows.Add(Notice(style, text, "native.profile.password.error", text(passwordError), error: true));
        // Source ProfileView.cs:130 (NativeForm.Action): Primary tint and foreground.
        passwordRows.Add(changing
            ? new Progress("native.profile.password.change")
            {
                Title = string.Empty, AccessibilityText = text("Profile_ChangePassword"),
            }
            : FormButton("native.profile.password.change", text("Profile_ChangePassword"), "lock",
                string.Empty, AppColors.PrimaryText.Light, AppColors.PrimaryText.Dark,
                controller.CanChangePassword && !controller.IsBusy, controller.ChangeProfilePassword));
        sections.Add(new Section("native.profile.password")
        {
            HeaderColorLight = AppColors.Text.Light,
            HeaderColorDark = AppColors.Text.Dark,
            Title = text("Profile_ChangePassword"),
            Children = [.. passwordRows],
        });

        var dangerRows = new List<Element>
        {
            style.Text("native.profile.danger.description", text("Profile_DangerZoneDescription"),
                TextRole.Body2, AppTextTone.Secondary),
            // Source ProfileView.cs:139-145: Danger tint and foreground over the Form text ink.
            controller.IsDeletingAccount
                ? new Progress("native.profile.delete.request")
                {
                    Title = string.Empty, AccessibilityText = text("Profile_DeleteMyAccount"),
                }
                : FormButton("native.profile.delete.request", text("Profile_DeleteMyAccount"), "trash",
                    "destructive", controller.Appearance.Danger.Light, controller.Appearance.Danger.Dark,
                    editable && !controller.IsBusy, controller.RequestProfileDelete),
        };
        if (controller.ProfileDeleteErrorKey is { } deleteError)
            dangerRows.Add(Notice(style, text, "native.profile.delete.error",
                string.Format(CultureInfo.CurrentCulture, text(deleteError),
                    text(controller.ProfileDeleteErrorDetailKey ?? NativeText.UnexpectedError)),
                error: true));
        sections.Add(new Section("native.profile.danger")
        {
            HeaderColorLight = AppColors.Text.Light,
            HeaderColorDark = AppColors.Text.Dark,
            Title = text("Profile_DangerZone"),
            Children = [.. dangerRows],
        });
        sections.Add(SignOut(controller, text));
        return new Toolbar("native.profile.toolbar")
        {
            Children =
            [
                Page(text, sections),
                new ToolbarItem("native.profile.save.item")
                {
                    Placement = "primaryAction",
                    Children = [new ActionButton("native.profile.save")
                    {
                        Title = text("Common_Save"),
                        AccessibilityText = text("Profile_SaveProfile"),
                        IsEnabled = state.CanSave && !controller.IsBusy,
                        Action = controller.SaveProfile,
                    }],
                },
            ],
        };
    }

    private static Form Page(Func<string, string> text, IEnumerable<Element> sections) => new("native.profile.screen")
    {
        ScrollDismissesKeyboard = "interactively",
        TitleDisplayMode = "inline",
        BackgroundLight = AppColors.Page.Light,
        BackgroundDark = AppColors.Page.Dark,
        RowBackgroundLight = AppColors.Card.Light,
        RowBackgroundDark = AppColors.Card.Dark,
        Title = text("Profile_PageTitle"),
        Children = [.. sections],
    };

    private static Picker Choice(string id, bool enabled, string title, PickerOption[] options,
        string selected, Action<string> changed) => new(id)
    {
        SystemFont = true,
        TintLight = AppColors.PrimaryText.Light,
        TintDark = AppColors.PrimaryText.Dark,
        Title = title,
        Style = "menu",
        IsEnabled = enabled,
        Options = options,
        Selection = selected,
        Changed = changed,
    };

    private static LabeledContent Secret(string id, string label, string placeholder, string value,
        string contentType, bool enabled, Action<string> changed) => new(id + ".row")
    {
        Title = label,
        Children = [new SecureField(id)
        {
            Placeholder = placeholder, Value = value, IsEnabled = enabled, TextAlignment = "trailing",
            ContentType = contentType,
            Changed = changed,
            // Source NativeForm.cs:36-38 (ProfileView.cs:189 secure: true): named by its label.
            AccessibilityText = label,
        }],
    };

    /// <summary>Source Profile.razor: each policy rule, met or not, under a typed new password.</summary>
    private static VStack Rules(AppStyle style, Func<string, string> text, string password)
    {
        var rules = new List<Element>();
        foreach (var rule in PasswordPolicy.Rules)
        {
            var met = PasswordPolicy.IsMet(rule, password);
            var id = "native.profile.rule." + PasswordPolicy.AutomationSuffix(rule);
            var tone = met ? AppTextTone.Success : AppTextTone.Danger;
            var label = text(PasswordPolicy.LabelKey(rule));
            rules.Add(new HStack(id)
            {
                AccessibilityText = label,
                Spacing = 4,
                Children =
                [
                    AppStyle.Glyph(id + ".icon", met ? "checkmark.circle" : "xmark.circle",
                        AppStyle.RoleOf(tone), imageScale: AppStyle.SourceImageScale),
                    style.Text(id + ".label", label, TextRole.Caption1, tone),
                ],
            });
        }
        return new VStack("native.profile.rules") { Alignment = HorizontalAlignment.Leading, Spacing = LayoutMetrics.ItemGap, Children = [.. rules] };
    }

    /// <summary>Source SettingsView.SignOut: the destructive row, off while the profile saves.</summary>
    internal static Section SignOut(AppController controller, Func<string, string> text) =>
        new("native.settings.sign-out.section")
        {
            // Source SettingsView.cs:228-239: a centered label in the Danger foreground.
            Children = [FormButton("native.settings.sign-out", text("Nav_Logout"), string.Empty, "destructive",
                controller.Appearance.Danger.Light, controller.Appearance.Danger.Dark,
                !controller.IsProfileSaving && !controller.IsBusy, controller.SignOut, centered: true)],
        };

    /// <summary>
    /// Source NativeForm.Notice (NativeForm.cs:181-188): an error is the compact inline error message
    /// with no row behind it; other notices are Body2 secondary text.
    /// </summary>
    private static Element Notice(AppStyle style, Func<string, string> text, string id, string message,
        bool error) => error
        ? style.InlineMessage(id, message, NativeMessageKind.Error, text, compact: true)
        : style.Text(id, message, TextRole.Body2, AppTextTone.Secondary);

    /// <summary>
    /// A Form row button with an explicit tint and foreground, as the released Profile and sign-out rows
    /// (NativeForm.Action). The shared ActionButton keeps that ink in every state and adds .disabled.
    /// </summary>
    internal static Element FormButton(string id, string title, string symbol, string role,
        string inkLight, string inkDark, bool enabled, Action? action, bool centered = false) => new ActionButton(id)
    {
        Title = title,
        Symbol = symbol,
        Role = role,
        Action = action,
        IsEnabled = enabled,
        AccessibilityText = centered ? title : string.Empty,
        FullWidth = centered,
        TintLight = inkLight,
        TintDark = inkDark,
        ForegroundLight = inkLight,
        ForegroundDark = inkDark,
    };
}

/// <summary>Settings > Learning mode (source SettingsView LearningMode) on the shared LearningModeSetting.</summary>
/// <remarks>The picker is off while a change saves, as the source does.</remarks>
internal sealed class LearningModeComponent(AppController controller) : Component
{
    protected override Element Body() => AppFormPage.Screen(new Form(AppFormPage.FormId)
    {
        TitleDisplayMode = "inline",
        BackgroundLight = AppColors.Page.Light,
        BackgroundDark = AppColors.Page.Dark,
        RowBackgroundLight = AppColors.Card.Light,
        RowBackgroundDark = AppColors.Card.Dark,
        Title = AppController.Text("LearningMode_Title"),
        Children = PageSections(),
    });

    /// <summary>The page's sections, so a host can show them inside another settings form.</summary>
    internal Element[] PageSections()
    {
        var text = AppController.Text;
        var style = controller.Style;
        var state = controller.LearningMode;
        var rows = new List<Element>();
        if (state.Mode is not { } mode)
        {
            rows.Add(state.ErrorKey is { } loadError
                ? style.Text("native.settings.learning-mode.error", text(loadError), TextRole.Body2,
                    AppTextTone.Danger)
                : new Progress("native.settings.learning-mode.loading") { Title = string.Empty, AccessibilityText = text("Common_Loading") });
        }
        else
        {
            rows.Add(new Picker("native.settings.learning-mode")
            {
                SystemFont = true,
                Title = text("LearningMode_Title"),
                // Source SettingsView.cs:306-320: the segments are named by the picker title.
                AccessibilityText = text("LearningMode_Title"),
                Style = "segmented",
                IsEnabled = !state.Saving,
                Options =
                [
                    new PickerOption { Value = nameof(LearningMode.LearnerLed), Title = text("LearningMode_LearnerLed") },
                    new PickerOption { Value = nameof(LearningMode.PracticeLed), Title = text("LearningMode_PracticeLed") },
                ],
                Selection = mode.ToString(),
                Changed = value =>
                {
                    if (Enum.TryParse<LearningMode>(value, out var chosen))
                        controller.SelectLearningMode(chosen);
                },
            });
            rows.Add(style.Text("native.settings.learning-mode.detail", text(mode == LearningMode.LearnerLed
                ? "LearningMode_LearnerLedDetail" : "LearningMode_PracticeLedDetail"),
                TextRole.Body2, AppTextTone.Secondary));
            if (state.Saving)
                rows.Add(new Progress("native.settings.learning-mode.saving"));
            if (state.ErrorKey is { } error)
                rows.Add(style.Text("native.settings.learning-mode.error", text(error), TextRole.Body2,
                    AppTextTone.Danger));
        }
        return [new Section("native.settings.learning-mode.section") { Children = [.. rows] }];
    }
}

/// <summary>Settings > About (source SettingsView About and ApplicationController.About) with What's New.</summary>
internal sealed class AboutComponent(AppController controller) : Component
{
    private const string WhatsNew = "native.whats-new";

    // Source ApplicationScene.Settings.cs:187: the About page container is native.settings.about
    // around the settings form (SettingsView.cs:340-342).
    protected override Element Body() => WithWhatsNew(AppFormPage.Screen(new Form(AppFormPage.FormId)
    {
        TitleDisplayMode = "inline",
        BackgroundLight = AppColors.Page.Light,
        BackgroundDark = AppColors.Page.Dark,
        RowBackgroundLight = AppColors.Card.Light,
        RowBackgroundDark = AppColors.Card.Dark,
        Title = AppController.Text("Settings_AboutSection"),
        Children = PageSections(),
    }, "native.settings.about"));

    /// <summary>The page's sections, so a host can show them inside another settings form.</summary>
    internal Element[] PageSections()
    {
        var text = AppController.Text;
        var style = controller.Style;
        var version = AppController.AppVersion;
        var actions = new List<Element>
        {
            // Source NativeForm.Action (NativeForm.cs:126-128): Primary tint and foreground; off while notes load.
            ProfileComponent.FormButton("native.settings.about.whats-new", text("Settings_WhatsNew"), "megaphone",
                string.Empty, AppColors.PrimaryText.Light, AppColors.PrimaryText.Dark, !controller.IsReleaseNotesLoading,
                controller.OpenWhatsNew),
        };
        if (controller.IsReleaseNotesLoading)
            actions.Add(new Progress("native.settings.about.loading") { Title = string.Empty, AccessibilityText = text("Common_Loading") });
        if (controller.AboutNoticeKey is { } notice)
            actions.Add(style.Text("native.settings.about.notice", text(notice), TextRole.Body2,
                notice == "Settings_NoReleaseNotes" ? AppTextTone.Secondary : AppTextTone.Danger));
        return
        [
            new Section("native.settings.about.version.section")
            {
                Children = [style.Text("native.settings.about.version",
                    string.Format(CultureInfo.CurrentCulture, text("Settings_VersionLabel"), version),
                    TextRole.Body1)],
            },
            new Section("native.settings.about.actions") { Children = [.. actions] },
        ];
    }

    /// <summary>The What's New sheet over a page that shows the About sections.</summary>
    internal Sheet WithWhatsNew(Element page) => new(WhatsNew + ".sheet")
    {
        Destination = controller.IsWhatsNewPresented && controller.ReleaseNotes is { } notes
            ? NotesSheet(notes, AppController.Text, controller.Style, controller.DismissWhatsNew) : null,
        DragIndicator = "hidden",
        Dismissed = reason =>
        {
            if (!DismissReason.ByApp(reason))
                controller.DismissWhatsNew();
        },
        Children = [page],
    };

    /// <summary>Released ApplicationScene.Settings.cs:182-186: one "Got it" closes the notes; no X.</summary>
    internal static Element NotesSheet(NativeReleaseNotes notes, Func<string, string> text, AppStyle style, Action close) =>
        new NavigationStack(WhatsNew + ".navigation")
        {
            Children = [new Toolbar(WhatsNew + ".toolbar")
            {
                Children =
                [
                    Notes(notes, text, style),
                    // Old bridge preview.76 SwiftUINode.swift:3021 placed "Got it" in the .automatic group: trailing, not bold.
                    new ToolbarItem(WhatsNew + ".done.item")
                    {
                        Placement = "primaryAction",
                        Children = [new ActionButton(WhatsNew + ".done")
                        {
                            Title = text("WhatsNew_GotIt"),
                            Action = close,
                        }],
                    },
                ],
            }],
        };

    internal static Form Notes(NativeReleaseNotes notes, Func<string, string> text, AppStyle style)
    {
        var dated = string.Format(CultureInfo.CurrentCulture, text("Settings_VersionLabel"), notes.Version);
        if (DateOnly.TryParse(notes.Date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            dated += " \u00B7 " + date.ToString("D", CultureInfo.CurrentCulture);
        var sections = new List<Element>
        {
            new Section(WhatsNew + ".header.section")
            {
                Children = [new VStack(WhatsNew + ".header")
                {
                    Alignment = HorizontalAlignment.Leading,
                    Spacing = 4,
                    Children =
                    [
                        style.Text(WhatsNew + ".title", notes.Title, TextRole.Title3, heading: true),
                        style.Text(WhatsNew + ".version", dated, TextRole.Body2, AppTextTone.Secondary),
                    ],
                }],
            },
        };
        sections.AddRange(notes.Sections.Select((section, sectionIndex) => (Element)new Section($"{WhatsNew}.section.{sectionIndex}")
        {
            HeaderColorLight = AppColors.Text.Light,
            HeaderColorDark = AppColors.Text.Dark,
            Title = section.Title,
            Children = [.. section.Items.Select((item, itemIndex) =>
            {
                var id = $"{WhatsNew}.section.{sectionIndex}.item.{itemIndex}";
                return item.Headline is { } headline
                    ? (Element)new VStack(id)
                    {
                        Alignment = HorizontalAlignment.Leading,
                        Spacing = 2,
                        Children =
                        [
                            style.Text(id + ".headline", headline, TextRole.Body1, strong: true),
                            style.Text(id + ".text", item.Text, TextRole.Body2, AppTextTone.Secondary),
                        ],
                    }
                    : style.Text(id, item.Text, TextRole.Body1);
            })],
        }));
        return new Form(WhatsNew) { TitleDisplayMode = "inline", BackgroundLight = AppColors.Page.Light, BackgroundDark = AppColors.Page.Dark, RowBackgroundLight = AppColors.Card.Light, RowBackgroundDark = AppColors.Card.Dark, Title = text("Settings_WhatsNew"), Children = [.. sections] };
    }
}
