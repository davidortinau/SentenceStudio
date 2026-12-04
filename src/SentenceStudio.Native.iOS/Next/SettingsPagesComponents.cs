using System.Globalization;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Native.Features.Profile;
using SentenceStudio.Native.Features.Settings;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.iOS.Next;

/// <summary>
/// The Profile page (source Features/Profile/ProfileView and ApplicationScene.Profile) on the
/// shared ProfileCoordinator: the editable profile, Save in the toolbar, Sign Out last.
/// </summary>
/// <remarks>
/// Waits for Next runtime: a confirmation dialog (R13); a sheet stands in for the source
/// alert. Waits for Next runtime: Picker IsEnabled; while a save runs, a picker change is
/// ignored instead. Waits for Next runtime: accessibility label "Save profile" on Save.
/// </remarks>
internal sealed class ProfileComponent(NextApplicationController controller) : Component
{
    private const string Confirmation = "native.profile.delete.confirmation";

    protected override Element Body()
    {
        var text = NextApplicationController.Text;
        var profile = controller.Profile;
        var state = profile?.State;
        Element page = profile is null ? Unavailable(text) : state!.Phase != ProfilePhase.Ready
            ? NotReady(state, text) : Ready(state, text);
        var deleting = state?.ShowDeleteConfirmation == true;
        return new Sheet(Confirmation)
        {
            Destination = deleting ? new VStack(Confirmation + ".content")
            {
                Children =
                [
                    controller.Style.Text(Confirmation + ".title", text("Profile_ConfirmDelete"),
                        SourceTextRole.Title3, heading: true),
                    new Text(Confirmation + ".message") { Value = text("Profile_DeleteConfirmationMessage") },
                    new ActionButton("native.profile.delete.confirm")
                    {
                        Title = text("Profile_Delete"),
                        Role = "destructive",
                        Style = "borderedProminent",
                        TintLight = controller.Appearance.DangerButtonFill.Light,
                        TintDark = controller.Appearance.DangerButtonFill.Dark,
                        FullWidth = true,
                        // Account deletion is not available on this device (source: disabled).
                        IsEnabled = false,
                        Action = controller.CancelProfileDelete,
                    },
                    new ActionButton("native.profile.delete.cancel")
                    {
                        Title = text("Profile_Cancel"),
                        Role = "cancel",
                        Style = "bordered",
                        FullWidth = true,
                        Action = controller.CancelProfileDelete,
                    },
                ],
            } : null,
            Detents = "height:260",
            DragIndicator = "visible",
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
                controller.Style.Text("native.profile.status", text("Profile_LoadFailed"),
                    SourceTextRole.Body2, NextTextTone.Danger),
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
                ? new Progress("native.profile.status") { Title = text(status) }
                : controller.Style.Text("native.profile.status", text(status), SourceTextRole.Body2,
                    NextTextTone.Danger),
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
            ProfileSaveStatus.Saving => new Progress("native.profile.save.status") { Title = text("NativeProfile_Saving") },
            ProfileSaveStatus.Saved or ProfileSaveStatus.Failed when state.SaveMessageKey is { } key =>
                style.Text("native.profile.save.status", text(key), SourceTextRole.Body2,
                    state.SaveStatus == ProfileSaveStatus.Failed ? NextTextTone.Danger : NextTextTone.Success),
            _ => null,
        };
        if (saveStatus is not null)
            sections.Add(new Section("native.profile.save.section") { Children = [saveStatus] });

        // Save sends only the editable fields; email is read-only so an edit is never dropped.
        sections.Add(new Section("native.profile.personal")
        {
            HeaderColorLight = NextRoles.Text,
            HeaderColorDark = NextRoles.Text,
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
                    SourceTextRole.Caption1, NextTextTone.Secondary),
            ],
        });

        var languages = NativeOnboardingOptions.NativeLanguages
            .Select(language => new PickerOption { Value = language, Title = language }).ToArray();
        sections.Add(new Section("native.profile.languages")
        {
            HeaderColorLight = NextRoles.Text,
            HeaderColorDark = NextRoles.Text,
            Title = text("Profile_LanguageSettings"),
            Children =
            [
                Choice("native.profile.language.native", text("Profile_NativeLanguage"), languages,
                    draft.NativeLanguage, value => controller.EditProfile(profile => profile.SetNativeLanguage(value))),
                Choice("native.profile.language.target", text("Profile_TargetLanguage"), languages,
                    draft.TargetLanguage, value => controller.EditProfile(profile => profile.SetTargetLanguage(value))),
                Choice("native.profile.language.display", text("Profile_DisplayLanguage"),
                    [
                        new PickerOption { Value = "English", Title = text("Profile_DisplayLanguage_English") },
                        new PickerOption { Value = "Korean", Title = text("Profile_DisplayLanguage_Korean") },
                    ], draft.DisplayLanguage,
                    value => controller.EditProfile(profile => profile.SetDisplayLanguage(value))),
            ],
        });
        sections.Add(new Section("native.profile.preferences")
        {
            HeaderColorLight = NextRoles.Text,
            HeaderColorDark = NextRoles.Text,
            Title = text("Profile_LearningPreferences"),
            Children =
            [
                Choice("native.profile.minutes", text("Profile_SessionDuration"),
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
                Choice("native.profile.level", text("Profile_TargetCEFRLevel"),
                    [.. NativeOnboardingOptions.CefrLevels.Select(level => new PickerOption { Value = level, Title = level })],
                    draft.TargetCefrLevel,
                    value => controller.EditProfile(profile => profile.SetTargetCefrLevel(value))),
            ],
        });

        // Change Password and Delete My Account are not available on this device yet; their
        // controls stay, disabled, with the reason.
        sections.Add(new Section("native.profile.password")
        {
            HeaderColorLight = NextRoles.Text,
            HeaderColorDark = NextRoles.Text,
            Title = text("Profile_ChangePassword"),
            Children =
            [
                DisabledSecret("native.profile.password.current", text("Profile_CurrentPassword"),
                    text("Profile_CurrentPasswordPlaceholder")),
                DisabledSecret("native.profile.password.new", text("Profile_NewPassword"),
                    text("Profile_NewPasswordPlaceholder")),
                DisabledSecret("native.profile.password.confirm", text("Profile_ConfirmNewPassword"),
                    text("Profile_ConfirmNewPasswordPlaceholder")),
                new ActionButton("native.profile.password.change")
                {
                    Title = text("Profile_ChangePassword"),
                    Symbol = "key",
                    IsEnabled = false,
                },
                style.Text("native.profile.password.unavailable", text("NativeProfile_AccountActionUnavailable"),
                    SourceTextRole.Caption1, NextTextTone.Secondary),
            ],
        });
        sections.Add(new Section("native.profile.danger")
        {
            HeaderColorLight = NextRoles.Text,
            HeaderColorDark = NextRoles.Text,
            Title = text("Profile_DangerZone"),
            Children =
            [
                style.Text("native.profile.danger.description", text("Profile_DangerZoneDescription"),
                    SourceTextRole.Body2, NextTextTone.Secondary),
                new ActionButton("native.profile.delete.request")
                {
                    Title = text("Profile_DeleteMyAccount"),
                    Symbol = "trash",
                    Role = "destructive",
                    TintLight = controller.Appearance.DangerButtonFill.Light,
                    TintDark = controller.Appearance.DangerButtonFill.Dark,
                    IsEnabled = editable,
                    Action = controller.RequestProfileDelete,
                },
                style.Text("native.profile.delete.unavailable", text("NativeProfile_AccountActionUnavailable"),
                    SourceTextRole.Caption1, NextTextTone.Secondary),
            ],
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
                        IsEnabled = state.CanSave && !controller.IsBusy,
                        Action = controller.SaveProfile,
                    }],
                },
            ],
        };
    }

    private static Form Page(Func<string, string> text, IEnumerable<Element> sections) => new("native.profile.screen")
    {
        Title = text("Profile_PageTitle"),
        Children = [.. sections],
    };

    private static Picker Choice(string id, string title, PickerOption[] options, string selected,
        Action<string> changed) => new(id)
    {
        Title = title,
        Style = "menu",
        Options = options,
        Selection = selected,
        Changed = changed,
    };

    private static LabeledContent DisabledSecret(string id, string label, string placeholder) => new(id + ".row")
    {
        Title = label,
        Children = [new SecureField(id) { Placeholder = placeholder, Value = string.Empty, IsEnabled = false }],
    };

    /// <summary>Source SettingsView.SignOut: the destructive row, off while the profile saves.</summary>
    internal static Section SignOut(NextApplicationController controller, Func<string, string> text) =>
        new("native.settings.sign-out.section")
        {
            Children = [new ActionButton("native.settings.sign-out")
            {
                Title = text("Nav_Logout"),
                Role = "destructive",
                TintLight = controller.Appearance.Danger.Light,
                TintDark = controller.Appearance.Danger.Dark,
                FullWidth = true,
                IsEnabled = !controller.IsProfileSaving && !controller.IsBusy,
                Action = controller.SignOut,
            }],
        };
}

/// <summary>Settings > Learning mode (source SettingsView LearningMode) on the shared LearningModeSetting.</summary>
/// <remarks>Waits for Next runtime: Picker IsEnabled; a change while saving is ignored instead.</remarks>
internal sealed class LearningModeComponent(NextApplicationController controller) : Component
{
    protected override Element Body()
    {
        var text = NextApplicationController.Text;
        var style = controller.Style;
        var state = controller.LearningMode;
        var rows = new List<Element>();
        if (state.Mode is not { } mode)
        {
            rows.Add(state.ErrorKey is { } loadError
                ? style.Text("native.settings.learning-mode.error", text(loadError), SourceTextRole.Body2,
                    NextTextTone.Danger)
                : new Progress("native.settings.learning-mode.loading") { Title = text("Common_Loading") });
        }
        else
        {
            rows.Add(new Picker("native.settings.learning-mode")
            {
                Title = text("LearningMode_Title"),
                Style = "segmented",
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
                SourceTextRole.Body2, NextTextTone.Secondary));
            if (state.Saving)
                rows.Add(new Progress("native.settings.learning-mode.saving"));
            if (state.ErrorKey is { } error)
                rows.Add(style.Text("native.settings.learning-mode.error", text(error), SourceTextRole.Body2,
                    NextTextTone.Danger));
        }
        return new Form("native.settings.learning-mode.screen")
        {
            BackgroundLight = NextRoles.Page,
            BackgroundDark = NextRoles.Page,
            RowBackgroundLight = NextRoles.Card,
            RowBackgroundDark = NextRoles.Card,
            Title = text("LearningMode_Title"),
            Children = [new Section("native.settings.learning-mode.section") { Children = [.. rows] }],
        };
    }
}

/// <summary>Settings > About (source SettingsView About and ApplicationController.About) with What's New.</summary>
internal sealed class AboutComponent(NextApplicationController controller) : Component
{
    private const string WhatsNew = "native.whats-new";

    protected override Element Body()
    {
        var text = NextApplicationController.Text;
        var style = controller.Style;
        var version = NextApplicationController.AppVersion;
        var actions = new List<Element>
        {
            new ActionButton("native.settings.about.whats-new")
            {
                Title = text("Settings_WhatsNew"),
                Symbol = "megaphone",
                IsEnabled = !controller.IsReleaseNotesLoading,
                Action = controller.OpenWhatsNew,
            },
        };
        if (controller.IsReleaseNotesLoading)
            actions.Add(new Progress("native.settings.about.loading") { Title = text("Common_Loading") });
        if (controller.AboutNoticeKey is { } notice)
            actions.Add(style.Text("native.settings.about.notice", text(notice), SourceTextRole.Body2,
                notice == "Settings_NoReleaseNotes" ? NextTextTone.Secondary : NextTextTone.Danger));
        var page = new Form("native.settings.about.screen")
        {
            BackgroundLight = NextRoles.Page,
            BackgroundDark = NextRoles.Page,
            RowBackgroundLight = NextRoles.Card,
            RowBackgroundDark = NextRoles.Card,
            Title = text("Settings_AboutSection"),
            Children =
            [
                new Section("native.settings.about.version.section")
                {
                    Children = [style.Text("native.settings.about.version",
                        string.Format(CultureInfo.CurrentCulture, text("Settings_VersionLabel"), version),
                        SourceTextRole.Body1)],
                },
                new Section("native.settings.about.actions") { Children = [.. actions] },
            ],
        };
        return new Sheet(WhatsNew + ".sheet")
        {
            Destination = controller.IsWhatsNewPresented && controller.ReleaseNotes is { } notes
                ? Notes(notes, text, style) : null,
            DragIndicator = "visible",
            Dismissed = _ => controller.DismissWhatsNew(),
            Children = [page],
        };
    }

    private static Form Notes(NativeReleaseNotes notes, Func<string, string> text, NextStyle style)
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
                    Children =
                    [
                        style.Text(WhatsNew + ".title", notes.Title, SourceTextRole.Title3, heading: true),
                        style.Text(WhatsNew + ".version", dated, SourceTextRole.Body2, NextTextTone.Secondary),
                    ],
                }],
            },
        };
        sections.AddRange(notes.Sections.Select((section, sectionIndex) => (Element)new Section($"{WhatsNew}.section.{sectionIndex}")
        {
            HeaderColorLight = NextRoles.Text,
            HeaderColorDark = NextRoles.Text,
            Title = section.Title,
            Children = [.. section.Items.Select((item, itemIndex) =>
            {
                var id = $"{WhatsNew}.section.{sectionIndex}.item.{itemIndex}";
                return item.Headline is { } headline
                    ? (Element)new VStack(id)
                    {
                        Children =
                        [
                            style.Text(id + ".headline", headline, SourceTextRole.Body1, strong: true),
                            style.Text(id + ".text", item.Text, SourceTextRole.Body2, NextTextTone.Secondary),
                        ],
                    }
                    : style.Text(id, item.Text, SourceTextRole.Body1);
            })],
        }));
        return new Form(WhatsNew) { BackgroundLight = NextRoles.Page, BackgroundDark = NextRoles.Page, RowBackgroundLight = NextRoles.Card, RowBackgroundDark = NextRoles.Card, Title = text("Settings_WhatsNew"), Children = [.. sections] };
    }
}
