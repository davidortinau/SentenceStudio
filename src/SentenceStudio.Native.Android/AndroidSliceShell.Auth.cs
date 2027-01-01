using AndroidX.Compose;
using AndroidX.Compose.UI.Text.Input;
using SentenceStudio.Native;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.Native.Android;

internal sealed partial class AndroidSliceShell
{
    private void SubmitRegistration() => Execute(async cancellationToken =>
    {
        if (_auth is null || _accountEntry != AccountEntry.Register
            || Auth.UserId is not null
            || Auth.Phase is NativePhase.Loading or NativePhase.PendingSync
                or NativePhase.Blocked
            || !AndroidRegistrationPolicy.CanSubmit(
                Email.Value, Password.Value,
                ConfirmPassword.Value))
            return;

        var email = Email.Value.Trim();
        // The words stay this address's, also when it is confirmed later.
        if (_start is not null)
            await _start.RegisteringAsync(email, cancellationToken);
        var result = await _auth.RegisterAsync(
            email, Password.Value, StartDefaults.NameFor(null, email), cancellationToken);
        if (_start is not null && result.Outcome is not (NativeRegistrationOutcome.SignedIn or NativeRegistrationOutcome.ConfirmationRequired)
            && result.AuthState?.UserId is null)
            await _start.NotRegisteredAsync(cancellationToken);
        if (result is {
            Outcome: NativeRegistrationOutcome.SignedIn,
            AuthState: { } signedIn
        })
        {
            Publish(() =>
            {
                Password.Value = string.Empty;
                ConfirmPassword.Value = string.Empty;
            });
            await HandleAuthAsync(signedIn, cancellationToken);
        }
        else if (result.Outcome == NativeRegistrationOutcome.ConfirmationRequired)
            Publish(() =>
            {
                _registrationComplete = true;
                Password.Value = string.Empty;
                ConfirmPassword.Value = string.Empty;
                Error.Value = string.Empty;
            });
        else
            ShowError(Localize(result.ErrorKey ?? NativeText.UnexpectedError));
    });

    private void SendResetLink() => Execute(async cancellationToken =>
    {
        if (_auth is null || _accountEntry != AccountEntry.Recovery
            || Auth.UserId is not null
            || Auth.Phase is NativePhase.Loading or NativePhase.PendingSync
                or NativePhase.Blocked
            || string.IsNullOrWhiteSpace(Email.Value))
            return;

        var result = await _auth.RequestPasswordRecoveryAsync(
            Email.Value.Trim(), cancellationToken);
        if (result.Outcome == NativePasswordRecoveryOutcome.Accepted)
            Publish(() =>
            {
                _resetSent = true;
                Error.Value = string.Empty;
            });
        else
            ShowError(Localize(result.ErrorKey ?? "NativeAuth_RecoveryFailed"));
    });

    private List<ComposableNode> SignInForm(AndroidVisualPalette palette)
    {
        var state = Auth;
        var keyboard = KeyboardOptionsCompanion.Default;
        var emailKeyboard = keyboard.Copy(
            keyboard.Capitalization, keyboard.AutoCorrectEnabled,
            AndroidX.Compose.KeyboardType.Email,
            AndroidX.Compose.ImeAction.Next, keyboard.PlatformImeOptions,
            keyboard.ShowKeyboardOnFocus, keyboard.HintLocales);
        var passwordKeyboard = keyboard.Copy(
            keyboard.Capitalization, keyboard.AutoCorrectEnabled,
            AndroidX.Compose.KeyboardType.Password,
            AndroidX.Compose.ImeAction.Done, keyboard.PlatformImeOptions,
            keyboard.ShowKeyboardOnFocus, keyboard.HintLocales);

        var fields = new List<ComposableNode> { AccountFormTitle(NativeText.SignIn, palette) };
        if (_accountDeletedNotice)
            fields.Add(StatusAlert(Localize("Profile_AccountDeleted"), palette, success: true,
                automationId: "native.auth.account.deleted"));
        if (state.Phase is NativePhase.PendingSync or NativePhase.Error or NativePhase.Blocked)
            fields.Add(StatusAlert(Localize(state.ErrorKey ?? NativeText.UnexpectedError),
                palette, error: true, automationId: NativeAccess.AuthError));
        if (state.Phase == NativePhase.Loading)
        {
            fields.Add(new CircularProgressIndicator
            {
                Modifier = Modifier.Size(28).TestTag("native.auth.signin.progress")
            });
            fields.Add(Body(Localize("Common_Loading"), palette, secondary: true));
        }
        fields.AddRange(
        [
            new OutlinedTextField(
                Email, enabled: !Busy.Value
                    && state.Phase is not (NativePhase.Loading or NativePhase.Blocked),
                singleLine: true)
            {
                Modifier = Modifier.FillMaxWidth().TestTag(NativeAccess.Email)
                    .Semantics(semantics => semantics.ContentDescription(Localize(NativeText.Email))),
                Label = new Text(Localize(NativeText.Email)),
                Placeholder = new Text(Localize("Common_EmailPlaceholder")),
                KeyboardOptions = emailKeyboard,
            },
            new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth(),
                new OutlinedTextField(
                    Password,
                    enabled: !Busy.Value
                        && state.Phase is not (NativePhase.Loading or NativePhase.Blocked),
                    singleLine: true)
                {
                    Modifier = Modifier.Weight(1f).TestTag(NativeAccess.Password)
                        .Semantics(semantics => semantics.ContentDescription(
                            Localize(NativeText.Password))),
                    Label = new Text(Localize(NativeText.Password)),
                    Placeholder = new Text(Localize("Common_PasswordPlaceholder")),
                    VisualTransformation = ShowPassword.Value
                        ? AndroidX.Compose.UI.Text.Input.VisualTransformation.Companion.None
                        : new PasswordVisualTransformation('\u2022'),
                    KeyboardOptions = passwordKeyboard,
                    KeyboardActions = KeyboardActionsHelper.Create(
                        onDone: () =>
                        {
                            if (_auth is not null && !Busy.Value)
                                SignIn();
                        }),
                },
                new TextButton(
                    onClick: () => ShowPassword.Value = !ShowPassword.Value,
                    enabled: !Busy.Value)
                {
                    Modifier.HeightIn(min: AndroidVisualTheme.ControlHeight)
                        .WidthIn(min: 72)
                        .TestTag(NativeAccess.PasswordVisibility)
                        .Semantics(semantics => semantics.ContentDescription(
                            Localize(ShowPassword.Value
                                ? NativeText.HidePassword : NativeText.ShowPassword))),
                    new Text(Localize(ShowPassword.Value
                        ? NativeText.HidePasswordShort : NativeText.ShowPasswordShort)),
                },
            },
            new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth(),
                new Checkbox(@checked: Remember.Value,
                    onCheckedChange: value => Remember.Value = value,
                    enabled: !Busy.Value)
                {
                    Modifier = Modifier.TestTag(NativeAccess.RememberMe)
                        .Semantics(semantics => semantics.ContentDescription(
                            Localize(NativeText.RememberMe))),
                },
                Body(Localize(NativeText.RememberMe), palette),
            },
            Action(Localize(NativeText.SignIn), NativeAccess.SignIn,
                SignIn, !Busy.Value
                    && state.Phase is not (NativePhase.Loading or NativePhase.Blocked)
                    && _auth is not null
                    && !string.IsNullOrWhiteSpace(Email.Value)
                    && !string.IsNullOrWhiteSpace(Password.Value)),
        ]);
        if (state.Phase == NativePhase.PendingSync)
            fields.Add(Action(Localize(NativeText.Retry), "native.auth.retry",
                RetryAuth, !Busy.Value, primary: false));
        fields.Add(Action(Localize("Login_ForgotPassword"),
            "native.auth.forgot.open", OpenRecovery,
            !Busy.Value && state.Phase != NativePhase.Blocked,
            primary: false));
        fields.Add(Action($"{Localize("Login_NoAccountCreateOne")} " +
            Localize("Login_CreateOne"), "native.auth.register.open",
            OpenRegistration, !Busy.Value && state.Phase != NativePhase.Blocked,
            primary: false));
#if DEBUG
        fields.Add(Action("Debug preview (isolated sample, no API)",
            "native.debug.preview", OpenDebugPreview, !Busy.Value,
            primary: false));
#endif
        return fields;
    }

    private static Text AccountFormTitle(string key, AndroidVisualPalette palette) =>
        Heading(Localize(key), palette, 22, Modifier.Semantics(semantics => semantics.Heading()));

    private List<ComposableNode> RegistrationForm(AndroidVisualPalette palette)
    {
        var contents = new List<ComposableNode>
        {
            AccountFormTitle("Register_CreateAccount", palette)
        };
        if (Busy.Value)
            contents.Add(new CircularProgressIndicator
            {
                Modifier = Modifier.Size(24).TestTag("native.auth.register.progress")
            });
        if (_registrationComplete)
        {
            // Source RegisterPage: success mark (bi-envelope-check; CheckCircle is the
            // facade's kept stand-in), "Check your email", the address, Go to Sign In.
            contents.Add(new Icon(Icons.Default.CheckCircle, null)
            {
                Modifier = Modifier.Size(48),
                Tint = palette.Success,
            });
            var checkEmail = Heading(Localize("Register_CheckYourEmail"), palette, 20,
                Modifier.FillMaxWidth().TestTag("native.auth.register.complete")
                    .Semantics(semantics => semantics.Heading()));
            checkEmail.Align = TextAlign.Center;
            contents.Add(checkEmail);
            var sent = Body(string.Format(System.Globalization.CultureInfo.CurrentCulture,
                    Localize("Register_VerificationSent"), Email.Value.Trim()),
                palette, secondary: true, Modifier.FillMaxWidth());
            sent.Align = TextAlign.Center;
            contents.Add(sent);
            contents.Add(Action(Localize("Register_GoToSignIn"),
                "native.auth.register.signin", ReturnToSignIn, !Busy.Value));
            return contents;
        }

        if (!string.IsNullOrWhiteSpace(Error.Value))
            contents.Add(StatusAlert(Error.Value, palette, error: true,
                automationId: NativeAccess.AuthError));
        var keyboard = KeyboardOptionsCompanion.Default;
        var emailKeyboard = keyboard.Copy(
            keyboard.Capitalization, keyboard.AutoCorrectEnabled,
            AndroidX.Compose.KeyboardType.Email,
            AndroidX.Compose.ImeAction.Next, keyboard.PlatformImeOptions,
            keyboard.ShowKeyboardOnFocus, keyboard.HintLocales);
        var passwordKeyboard = keyboard.Copy(
            keyboard.Capitalization, keyboard.AutoCorrectEnabled,
            AndroidX.Compose.KeyboardType.Password,
            AndroidX.Compose.ImeAction.Done, keyboard.PlatformImeOptions,
            keyboard.ShowKeyboardOnFocus, keyboard.HintLocales);
        var canEdit = !Busy.Value && Auth.UserId is null
            && Auth.Phase is not (NativePhase.Loading or NativePhase.PendingSync
                or NativePhase.Blocked);
        var canSubmit = canEdit && AndroidRegistrationPolicy.CanSubmit(
            Email.Value, Password.Value,
            ConfirmPassword.Value);

        contents.Add(new OutlinedTextField(
            Email, enabled: canEdit, singleLine: true)
        {
            Modifier = Modifier.FillMaxWidth().TestTag("native.auth.register.email")
                .Semantics(semantics => semantics.ContentDescription(
                    Localize(NativeText.Email))),
            Label = new Text(Localize(NativeText.Email)),
            Placeholder = new Text(Localize("Common_EmailPlaceholder")),
            KeyboardOptions = emailKeyboard
        });
        contents.Add(PasswordEntry(
            Password, ShowPassword, Localize(NativeText.Password),
            Localize("Common_PasswordPlaceholder"),
            "native.auth.register.password", passwordKeyboard, canEdit));
        // Source RegisterPage: every rule, each marked met (check, success) or not
        // (cross, danger), with the state spoken too.
        foreach (var rule in AndroidRegistrationPolicy.PasswordRules(Password.Value))
            contents.Add(PasswordRuleRow(rule, palette));
        contents.Add(PasswordEntry(
            ConfirmPassword, ShowConfirmPassword,
            Localize("Register_ConfirmPassword"),
            Localize("Register_ConfirmPasswordPlaceholder"),
            "native.auth.register.confirm", passwordKeyboard, canEdit,
            submitOnDone: true));
        if (!string.IsNullOrEmpty(Password.Value)
            && !string.IsNullOrEmpty(ConfirmPassword.Value)
            && Password.Value != ConfirmPassword.Value)
            contents.Add(StatusAlert(
                Localize("Register_PasswordsDoNotMatch"),
                palette, error: true));
        contents.Add(Action(Localize(Busy.Value
                ? "Register_CreatingAccount" : "Register_CreateAccount"),
            "native.auth.register.submit", SubmitRegistration, canSubmit));
        contents.Add(Action(Localize("Register_GoToSignIn"),
            "native.auth.register.back", ReturnToSignIn, !Busy.Value,
            primary: false));
        return contents;
    }

    private List<ComposableNode> RecoveryForm(AndroidVisualPalette palette)
    {
        var contents = new List<ComposableNode>
        {
            AccountFormTitle("ForgotPassword_Title", palette)
        };
        if (Busy.Value)
            contents.Add(new CircularProgressIndicator
            {
                Modifier = Modifier.Size(24).TestTag("native.auth.recovery.progress")
            });
        if (_resetSent)
            contents.Add(StatusAlert(
                Localize("ForgotPassword_ResetSent"), palette, success: true));
        else
        {
            if (!string.IsNullOrWhiteSpace(Error.Value))
                contents.Add(StatusAlert(Error.Value, palette, error: true,
                    automationId: NativeAccess.AuthError));
            contents.Add(Body(Localize("ForgotPassword_Instructions"),
                palette, secondary: true));
            var keyboard = KeyboardOptionsCompanion.Default;
            var emailKeyboard = keyboard.Copy(
                keyboard.Capitalization, keyboard.AutoCorrectEnabled,
                AndroidX.Compose.KeyboardType.Email,
                AndroidX.Compose.ImeAction.Done, keyboard.PlatformImeOptions,
                keyboard.ShowKeyboardOnFocus, keyboard.HintLocales);
            var canEdit = !Busy.Value && Auth.UserId is null
                && Auth.Phase is not (NativePhase.Loading or NativePhase.PendingSync
                    or NativePhase.Blocked);
            var canSubmit = canEdit && !string.IsNullOrWhiteSpace(Email.Value);
            contents.Add(new OutlinedTextField(
                Email, enabled: canEdit, singleLine: true)
            {
                Modifier = Modifier.FillMaxWidth()
                    .TestTag("native.auth.recovery.email")
                    .Semantics(semantics => semantics.ContentDescription(
                        Localize(NativeText.Email))),
                Label = new Text(Localize(NativeText.Email)),
                Placeholder = new Text(Localize("Common_EmailPlaceholder")),
                KeyboardOptions = emailKeyboard,
                KeyboardActions = KeyboardActionsHelper.Create(onDone: () =>
                {
                    if (canSubmit)
                        SendResetLink();
                })
            });
            contents.Add(Action(Localize(Busy.Value
                    ? "ForgotPassword_Sending" : "ForgotPassword_SendResetLink"),
                "native.auth.recovery.send", SendResetLink, canSubmit));
        }
        contents.Add(Action(Localize("ForgotPassword_BackToSignIn"),
            "native.auth.recovery.back", ReturnToSignIn, !Busy.Value,
            primary: false));
        return contents;
    }

    private ComposableNode PasswordRuleRow(AndroidPasswordRuleRow rule, AndroidVisualPalette palette,
        string tagPrefix = "native.auth.register.rule")
    {
        var label = Localize(rule.LabelKey);
        var state = Localize(rule.Met ? "NativeAuth_PasswordRuleMet" : "NativeAuth_PasswordRuleNotMet");
        var color = rule.Met ? palette.Success : palette.Danger;
        return new Row(Arrangement.SpacedBy(4), Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth()
                .TestTag($"{tagPrefix}.{rule.AutomationSuffix}")
                .Semantics(semantics =>
                {
                    semantics.ContentDescription($"{label}, {state}");
                    semantics.StateDescription(state);
                }),
            new Icon(rule.Met ? Icons.Default.CheckCircle : Icons.Default.Close, null)
            {
                Modifier = Modifier.Size(16),
                Tint = color,
            },
            new Text(label) { Color = color, FontSize = palette.Sp(13) },
        };
    }

    private ComposableNode PasswordEntry(
        MutableState<string> value,
        MutableState<bool> visible,
        string label, string placeholder, string tag,
        AndroidX.Compose.Foundation.Text.KeyboardOptions options,
        bool enabled, bool submitOnDone = false)
    {
        var buttonLabel = Localize(visible.Value
            ? NativeText.HidePassword : NativeText.ShowPassword);
        var visibility = new TextButton(
            () => visible.Value = !visible.Value, enabled: enabled)
        {
            Modifier = Modifier.HeightIn(min: AndroidVisualTheme.ControlHeight)
                .WidthIn(min: AndroidVisualTheme.ControlHeight)
                .TestTag(tag + ".visibility")
                .Semantics(semantics => semantics.ContentDescription(buttonLabel))
        };
        visibility.Add(new Text(Localize(visible.Value
            ? NativeText.HidePasswordShort : NativeText.ShowPasswordShort)));
        return new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth(),
            new OutlinedTextField(value, enabled: enabled, singleLine: true)
            {
                Modifier = Modifier.Weight(1f).TestTag(tag)
                    .Semantics(semantics => semantics.ContentDescription(label)),
                Label = new Text(label),
                Placeholder = new Text(placeholder),
                VisualTransformation = visible.Value
                    ? VisualTransformation.Companion.None
                    : new PasswordVisualTransformation('\u2022'),
                KeyboardOptions = options,
                KeyboardActions = KeyboardActionsHelper.Create(onDone: () =>
                {
                    if (submitOnDone && enabled
                        && AndroidRegistrationPolicy.CanSubmit(
                            Email.Value, Password.Value,
                            ConfirmPassword.Value))
                        SubmitRegistration();
                })
            },
            visibility
        };
    }
}
