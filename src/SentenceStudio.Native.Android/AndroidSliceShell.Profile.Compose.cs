using AndroidX.Compose;
using AndroidX.Compose.UI.Text.Input;
using SentenceStudio.Native.Features.Profile;
using ComposeButton = AndroidX.Compose.Button;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Profile (source Profile.razor, iOS ProfileView) on the shared ProfileCoordinator.
/// Save sends the editable fields through the owner-checked profile API, then keeps
/// the server's values locally; email is read-only here. Change Password and Delete My
/// Account go through the shared auth presenter, as on iOS (AndroidSliceShell.ProfileAccount).
/// </summary>
internal sealed partial class AndroidSliceShell
{
    /// <summary>The Profile page in the Settings detail pane (the pane draws its header).</summary>
    private ComposableNode RenderProfile(AndroidVisualPalette palette) =>
        new Composed(composer =>
        {
            var scroll = composer.Remember(() => new AndroidX.Compose.ScrollState());
            return ProfilePage(palette, scroll);
        });

    private ComposableNode ProfilePage(AndroidVisualPalette palette, AndroidX.Compose.ScrollState scroll)
    {
        var viewport = new Column(Arrangement.SpacedBy(16))
        {
            Modifier = Modifier.FillMaxSize().VerticalScroll(scroll)
                .Padding(AndroidVisualTheme.PagePadding, AndroidVisualTheme.PagePadding,
                    AndroidVisualTheme.PagePadding, 48)
                .TestTag("native.profile.scroll"),
        };
        var page = new Column
        {
            Modifier.FillMaxSize().TestTag("native.profile.screen"),
            viewport,
        };
        var profile = _profile;
        var state = profile?.State;
        if (profile is null || state is null || state.Phase != ProfilePhase.Ready)
        {
            var phase = profile is null ? ProfilePhase.Blocked : state!.Phase;
            if (phase is ProfilePhase.Loading or ProfilePhase.Closed)
                viewport.Add(new Row(Arrangement.SpacedBy(10), Alignment.Vertical.CenterVertically)
                {
                    Modifier.FillMaxWidth().TestTag("native.profile.status"),
                    new CircularProgressIndicator { Modifier = Modifier.Size(24) },
                    Body(Localize("Common_Loading"), palette, secondary: true),
                });
            else
                viewport.Add(StatusAlert(Localize(phase switch
                {
                    ProfilePhase.Missing => "NativeProfile_NotFound",
                    ProfilePhase.LoadError => "Profile_LoadFailed",
                    _ => "NativeProfile_OwnerUnavailable",
                }), palette, error: true, automationId: "native.profile.status"));
            if (phase is ProfilePhase.Missing or ProfilePhase.LoadError && profile is not null)
                viewport.Add(Action(Localize(NativeText.Retry), "native.profile.retry",
                    () => RunMore(() => profile.ReloadAsync(_lifetime.Token)), true,
                    primary: false));
            // Sign out stays reachable when the profile cannot load.
            viewport.Add(SettingsSignOut(palette));
            return page;
        }

        var draft = state.Draft;
        var editable = !state.IsSaving;
        // Save sends only the editable fields; email is shown read-only so an edit
        // is never silently dropped. The language being studied is chosen in the Study header,
        // and its settings on the Languages page: a save sends the stored one unchanged.
        viewport.Add(Card(palette, "native.profile.personal",
            ProfileHeading(Localize("Profile_PersonalInformation"), palette),
            ProfileField(Localize("Profile_Name"), Localize("Profile_NamePlaceholder"),
                draft.Name, "native.profile.name", profile.SetName, editable),
            ProfileField(Localize("Profile_Email"), Localize("Profile_EmailPlaceholder"),
                draft.Email, "native.profile.email", profile.SetEmail, enabled: false),
            Caption(Localize("NativeProfile_EmailReadOnly"), palette,
                "native.profile.email.readonly"),
            MoreDropdown("profile.native", "native.profile.language.native",
                Localize("Profile_NativeLanguage"),
                NativeOnboardingOptions.NativeLanguages
                    .Select(language => (language, LanguageName(language))).ToArray(),
                draft.NativeLanguage,
                value => ProfileEdit(profile.SetNativeLanguage(value)), editable, palette)));

        viewport.Add(Action(Localize("Profile_SaveProfile"), "native.profile.save",
            () => RunMore(async () =>
            {
                // The profile row and the settings by language follow the save (the app's
                // language can depend on the native language).
                if (await profile.SaveAsync(_lifetime.Token))
                {
                    await RefreshProfileSummaryAsync();
                    Publish(OpenLanguageSettings);
                }
            }), enabled: state.CanSave && !IsLanguageSettingSaving));
        if (ProfileSaveMessage(state, palette) is { } saveStatus)
            viewport.Add(saveStatus);

        viewport.Add(ProfilePasswordCard(palette));
        viewport.Add(ProfileDangerCard(profile, palette));
        // Logout at the bottom of Profile (it left the Settings list).
        viewport.Add(SettingsSignOut(palette));
        if (state.ShowDeleteConfirmation)
            page.Add(ProfileDeleteDialog(profile, palette));
        return page;
    }

    private void ProfileEdit(bool applied)
    {
        if (applied)
            RenderMoreNow();
    }

    private static ComposableNode ProfileHeading(string title, AndroidVisualPalette palette) =>
        Heading(title, palette, 20, Modifier.Semantics(semantics => semantics.Heading()));

    /// <summary>The last save attempt: progress, the source "Profile saved" success, or an honest error.</summary>
    private ComposableNode? ProfileSaveMessage(ProfileState state, AndroidVisualPalette palette)
    {
        if (state.SaveStatus == ProfileSaveStatus.Saving)
            return new Row(Arrangement.SpacedBy(10), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().TestTag("native.profile.save.status"),
                new CircularProgressIndicator { Modifier = Modifier.Size(24) },
                Body(Localize("NativeProfile_Saving"), palette, secondary: true),
            };
        if (state.SaveStatus is ProfileSaveStatus.Saved
                or ProfileSaveStatus.Failed
            && state.SaveMessageKey is { } key)
        {
            var saved = state.SaveStatus == ProfileSaveStatus.Saved;
            return StatusAlert(Localize(key), palette, error: !saved,
                automationId: "native.profile.save.status", success: saved);
        }
        return null;
    }

    private ComposableNode ProfileField(string label, string placeholder, string value,
        string tag, Func<string, bool> changed, bool enabled) =>
        new OutlinedTextField(value, text => ProfileEdit(changed(text)), enabled: enabled,
            singleLine: true)
        {
            Modifier = Modifier.FillMaxWidth().TestTag(tag)
                .Semantics(semantics => semantics.ContentDescription(label)),
            Label = new Text(label),
            Placeholder = new Text(placeholder),
        };

    /// <summary>
    /// Source Profile.razor Change Password: the three password fields, the rules under the new
    /// password once it is typed, and the button while the form is valid.
    /// </summary>
    private ComposableNode ProfilePasswordCard(AndroidVisualPalette palette)
    {
        var editable = !_changingPassword;
        var card = new List<ComposableNode>
        {
            new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
            {
                new Icon(Icons.Default.Lock, null)
                {
                    Modifier = Modifier.Size(22),
                    Tint = palette.Text,
                },
                ProfileHeading(Localize("Profile_ChangePassword"), palette),
            },
            ProfilePasswordField(Localize("Profile_CurrentPassword"),
                Localize("Profile_CurrentPasswordPlaceholder"), "native.profile.password.current",
                _profileCurrentPassword, value => _profileCurrentPassword = value, editable),
            ProfilePasswordField(Localize("Profile_NewPassword"),
                Localize("Profile_NewPasswordPlaceholder"), "native.profile.password.new",
                _profileNewPassword, value => _profileNewPassword = value, editable),
        };
        if (!string.IsNullOrEmpty(_profileNewPassword))
        {
            var rules = new Column(Arrangement.SpacedBy(4))
            {
                Modifier.FillMaxWidth().TestTag("native.profile.rules"),
            };
            foreach (var rule in AndroidRegistrationPolicy.PasswordRules(_profileNewPassword))
                rules.Add(PasswordRuleRow(rule, palette, "native.profile.rule"));
            card.Add(rules);
        }
        card.Add(ProfilePasswordField(Localize("Profile_ConfirmNewPassword"),
            Localize("Profile_ConfirmNewPasswordPlaceholder"), "native.profile.password.confirm",
            _profileConfirmPassword, value => _profileConfirmPassword = value, editable));
        if (_profilePasswordErrorKey is { } error)
            card.Add(StatusAlert(Localize(error), palette, error: true,
                automationId: "native.profile.password.error"));
        if (_profilePasswordChanged)
            card.Add(StatusAlert(Localize("Profile_PasswordChanged"), palette, success: true,
                automationId: "native.profile.password.status"));
        if (_changingPassword)
            card.Add(new Row(Arrangement.SpacedBy(10), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().TestTag("native.profile.password.progress"),
                new CircularProgressIndicator { Modifier = Modifier.Size(24) },
                Body(Localize("Profile_ChangePassword"), palette, secondary: true),
            });
        else
            card.Add(Action(Localize("Profile_ChangePassword"), "native.profile.password.change",
                ChangeProfilePassword, CanChangeProfilePassword && !Busy.Value));
        return Card(palette, "native.profile.password", [.. card]);
    }

    private ComposableNode ProfilePasswordField(string label, string placeholder, string tag,
        string value, Action<string> set, bool enabled) =>
        new OutlinedTextField(value, text => EditProfilePassword(() => set(text)),
            enabled: enabled, singleLine: true)
        {
            Modifier = Modifier.FillMaxWidth().TestTag(tag)
                .Semantics(semantics => semantics.ContentDescription(label)),
            Label = new Text(label),
            Placeholder = new Text(placeholder),
            VisualTransformation = new PasswordVisualTransformation('•'),
            KeyboardOptions = ProfilePasswordKeyboard(),
        };

    private static AndroidX.Compose.Foundation.Text.KeyboardOptions ProfilePasswordKeyboard()
    {
        var keyboard = KeyboardOptionsCompanion.Default;
        return keyboard.Copy(keyboard.Capitalization, keyboard.AutoCorrectEnabled,
            AndroidX.Compose.KeyboardType.Password, AndroidX.Compose.ImeAction.Next,
            keyboard.PlatformImeOptions, keyboard.ShowKeyboardOnFocus, keyboard.HintLocales);
    }

    private ComposableNode ProfileDangerCard(ProfileCoordinator profile, AndroidVisualPalette palette)
    {
        var title = Heading(Localize("Profile_DangerZone"), palette, 20,
            Modifier.Semantics(semantics => semantics.Heading()));
        title.Color = palette.Danger;
        var editable = !profile.State.IsSaving;
        ComposableNode delete = _deletingAccount
            ? new Row(Arrangement.SpacedBy(10), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().TestTag("native.profile.delete.progress"),
                new CircularProgressIndicator { Modifier = Modifier.Size(24) },
                Body(Localize("Profile_DeleteMyAccount"), palette, secondary: true),
            }
            : DangerAction(Localize("Profile_DeleteMyAccount"),
                "native.profile.delete.request", () => profile.RequestDelete(),
                editable && !Busy.Value, palette);
        var surface = new Surface
        {
            Modifier = Modifier.FillMaxWidth().Padding(bottom: 12)
                .Border(1, palette.Danger, AndroidVisualTheme.CardRadius)
                .TestTag("native.profile.danger"),
            Shape = Shape.RoundedCorners(AndroidVisualTheme.CardRadius),
            Color = palette.Card,
        };
        var content = new Column(Arrangement.SpacedBy(10))
        {
            Modifier.FillMaxWidth().Padding(AndroidVisualTheme.CardPadding),
            title,
            Body(Localize("Profile_DangerZoneDescription"), palette, secondary: true),
            delete,
        };
        if (_profileDeleteErrorKey is { } deleteError)
            content.Add(StatusAlert(string.Format(System.Globalization.CultureInfo.CurrentCulture,
                    Localize(deleteError),
                    Localize(_profileDeleteErrorDetailKey ?? NativeText.UnexpectedError)),
                palette, error: true, automationId: "native.profile.delete.error"));
        surface.Add(content);
        return surface;
    }

    /// <summary>Source btn-danger: a full-width destructive button (6.5:1 label contrast).</summary>
    private static ComposableNode DangerAction(string label, string tag, Action command,
        bool enabled, AndroidVisualPalette palette) =>
        new Composed(composer =>
        {
            var button = new ComposeButton(command, enabled: enabled)
            {
                Modifier = Modifier.FillMaxWidth().HeightIn(min: AndroidVisualTheme.ControlHeight)
                    .TestTag(tag).Semantics(semantics => semantics.ContentDescription(label)),
                Shape = Shape.RoundedCorners(AndroidVisualTheme.ControlRadius),
                Colors = composer.ButtonColors(
                    containerColor: palette.DangerContainer,
                    contentColor: palette.OnDanger,
                    disabledContainerColor: palette.Border,
                    disabledContentColor: palette.SecondaryText),
            };
            button.Add(new Text(label));
            return button;
        });

    /// <summary>Source confirmation modal: Delete sends the request (not while it runs).</summary>
    private ComposableNode ProfileDeleteDialog(ProfileCoordinator profile, AndroidVisualPalette palette)
    {
        var confirm = new TextButton(ConfirmProfileDelete, enabled: !_deletingAccount && !Busy.Value)
        {
            Modifier = Modifier.TestTag("native.profile.delete.confirm"),
        };
        confirm.Add(new Text(Localize("Profile_Delete")) { Color = palette.Danger });
        var cancel = new TextButton(profile.CancelDelete, enabled: !_deletingAccount)
        {
            Modifier = Modifier.TestTag("native.profile.delete.cancel"),
        };
        cancel.Add(new Text(Localize("Profile_Cancel")));
        return new AndroidX.Compose.AlertDialog(() =>
        {
            if (!_deletingAccount)
                profile.CancelDelete();
        })
        {
            Modifier = PopupWindowSemantics(Modifier.TestTag("native.profile.delete.confirmation")),
            Title = new Text(Localize("Profile_ConfirmDelete")),
            Text = new Text(Localize("Profile_DeleteConfirmationMessage")),
            ConfirmButton = confirm,
            DismissButton = cancel,
        };
    }
}
