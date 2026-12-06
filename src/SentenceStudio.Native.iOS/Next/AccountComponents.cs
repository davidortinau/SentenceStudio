using System.Globalization;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Contracts.Auth;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Next;

/// <summary>Source SignInView parts shared by the account pages.</summary>
internal static class AccountParts
{
    /// <summary>
    /// Source SignInView.Header: the brand over the heading, centred on the page with no row
    /// behind them.
    /// </summary>
    internal static Section Header(NextStyle style, string prefix, string heading) => new(prefix + ".header")
    {
        Children =
        [
            new Surface(prefix + ".header.content")
            {
                Spacing = SourceUiLayout.ItemGap,
                Alignment = "center",
                FlexibleWidth = true,
                FrameAlignment = "center",
                RowBackgroundHidden = true,
                Children =
                [
                    Brand(style, prefix),
                    style.Text(prefix + ".heading", heading, SourceTextRole.LoginHeading, heading: true),
                ],
            },
        ],
    };

    /// <summary>Source SignInView.Brand: the translate mark in the text colour beside the Brand name.</summary>
    internal static Surface Brand(NextStyle style, string prefix) => new(prefix + ".brand")
    {
        Axis = "horizontal",
        Spacing = SourceUiLayout.ItemGap,
        Alignment = "center",
        Children =
        [
            NextStyle.Glyph(prefix + ".brand.symbol", "translate", NextRoles.Text, imageScale: NextStyle.SourceImageScale),
            style.Text(prefix + ".brand.name", "SentenceStudio", SourceTextRole.Brand, heading: true),
        ],
    };

    /// <summary>
    /// Source SignInView.SecretField: the field beside its label, with the show/hide button after
    /// the field (its own target, so tapping the field does not toggle it). The plain
    /// Primary button is named by its Show/Hide password action.
    /// </summary>
    internal static LabeledContent SecretField(NextStyle style, string id, string label, string placeholder,
        string value, bool shown, bool enabled, Action<string> changed, Action toggle, bool focused,
        Action<bool> focusChanged, string contentType = "password")
    {
        var text = NextApplicationController.Text;
        // One field that reveals in place, so the system does not offer to save the password
        // when Show is tapped.
        var input = new SecureField(id)
        {
            Placeholder = placeholder, Value = value, IsEnabled = enabled, Revealed = shown,
            ContentType = contentType, Changed = changed,
            // Source SignInView.cs:136-138 swaps TextField and SecureField on Show/Hide, which closes the
            // keyboard; the toggle clears the focus this field reports.
            Focused = focused, FocusChanged = focusChanged,
            // Source SignInView.cs:139: the field is named by its label. A named field keeps its own
            // element in Next .25, so it still takes text.
            AccessibilityText = label,
            // Source SignInView.cs:132-151: no alignment, so the placeholder is at the field's start.
        };
        return new LabeledContent(id + ".row")
        {
            Title = label,
            Children =
            [
                new Surface(id + ".input")
                {
                    Axis = "horizontal",
                    Spacing = SourceUiLayout.ItemGap,
                    Alignment = "center",
                    Children =
                    [
                        input,
                        new Button(id + ".visibility")
                        {
                            Style = "plain",
                            TintLight = NextRoles.Primary,
                            TintDark = NextRoles.Primary,
                            ForegroundLight = NextRoles.Primary,
                            ForegroundDark = NextRoles.Primary,
                            IsEnabled = enabled,
                            AccessibilityText = text(shown ? NativeText.HidePassword : NativeText.ShowPassword),
                            Action = toggle,
                            Children = [NextStyle.Glyph(id + ".visibility.icon", shown ? "eye.slash" : "eye",
                                imageScale: NextStyle.SourceImageScale)],
                        },
                    ],
                },
            ],
        };
    }

    internal static LabeledContent Field(string id, string label, string placeholder, string value,
        bool enabled, Action<string> changed) => new(id + ".row")
    {
        Title = label,
        Children = [new TextField(id)
        {
            Placeholder = placeholder, Value = value, IsEnabled = enabled, Changed = changed,
            // Source NativeForm.cs:36-38: the field is named by its label.
            AccessibilityText = label,
            // Source LabeledContent rows: the value at the row's end. One Return closes the keyboard.
            TextAlignment = "trailing",
            SubmitBehavior = "dismiss",
        }],
    };
}

/// <summary>
/// Create Account (source Features/Authentication/AccountViews.Register) on the shared
/// NativeAuthPresenter registration.
/// </summary>
internal sealed class RegisterComponent(NextApplicationController controller) : Component
{
    private const string Screen = "native.register.screen";

    protected override Element Body()
    {
        var text = NextApplicationController.Text;
        var style = controller.Style;
        var busy = controller.IsBusy;
        var sections = new List<Element> { AccountParts.Header(style, "native.register", text("Register_CreateAccount")) };
        if (controller.RegistrationComplete)
        {
            sections.Add(new Section("native.register.sent")
            {
                Children =
                [
                    NextStyle.Glyph("native.register.sent.icon", "envelope.badge", NextRoles.Primary, 48),
                    style.Text("native.register.complete", text("Register_CheckYourEmail"),
                        SourceTextRole.Title2, heading: true),
                    style.Text("native.register.sent.detail", string.Format(CultureInfo.CurrentCulture,
                        text("Register_VerificationSent"), controller.Email),
                        SourceTextRole.Body2, NextTextTone.Secondary),
                ],
            });
            sections.Add(new Section("native.register.go-to-sign-in.section")
            {
                // Source SubmitRow: the prominent action centred on the page, no row behind it.
                Children = [NextStyle.CenteredRow("native.register.go-to-sign-in.row", NextStyle.Prominent(
                    "native.register.go-to-sign-in", text("Register_GoToSignIn"), true, controller.OpenSignIn))],
            });
            return new Form(Screen) { ScrollDismissesKeyboard = "interactively", BackgroundLight = NextRoles.Page, BackgroundDark = NextRoles.Page, RowBackgroundLight = NextRoles.Card, RowBackgroundDark = NextRoles.Card, Children = [.. sections] };
        }

        if (controller.AccountErrorKey is { } error)
            sections.Add(new Section("native.register.notices")
            {
                Children = [style.Text("native.register.error", text(error), SourceTextRole.Body2,
                    NextTextTone.Danger)],
            });
        sections.Add(new Section("native.register.identity")
        {
            Children =
            [
                AccountParts.Field("native.register.display-name", text("Register_DisplayName"),
                    text("Register_YourName"), controller.RegisterName, !busy, controller.ChangeRegisterName),
                AccountParts.Field("native.register.email", text(NativeText.Email),
                    text("Common_EmailPlaceholder"), controller.Email, !busy, controller.ChangeEmail),
            ],
        });

        var password = controller.RegisterPassword;
        var confirm = controller.RegisterConfirm;
        var checks = new List<Element>();
        // All the rules, neutral until a password is typed, so the row keeps its height.
        foreach (var rule in PasswordPolicy.Rules)
        {
            bool? met = string.IsNullOrEmpty(password) ? null : PasswordPolicy.IsMet(rule, password);
            var id = "native.register.rule." + PasswordPolicy.AutomationSuffix(rule);
            var tone = met switch { true => NextTextTone.Success, false => NextTextTone.Danger, _ => NextTextTone.Secondary };
            var label = text(PasswordPolicy.LabelKey(rule));
            checks.Add(new HStack(id)
            {
                AccessibilityText = label,
                Children =
                [
                    NextStyle.Glyph(id + ".icon",
                        met switch { true => "checkmark.circle", false => "xmark.circle", _ => "circle" },
                        NextStyle.RoleOf(tone), imageScale: NextStyle.SourceImageScale),
                    style.Text(id + ".label", label, SourceTextRole.Caption1, tone),
                ],
            });
        }
        if (!string.IsNullOrEmpty(password) && !string.IsNullOrEmpty(confirm) && password != confirm)
            checks.Add(new HStack("native.register.mismatch")
            {
                Children =
                [
                    NextStyle.Glyph("native.register.mismatch.icon", "exclamationmark.triangle", NextRoles.Danger, imageScale: NextStyle.SourceImageScale),
                    style.Text("native.register.mismatch.label", text("Register_PasswordsDoNotMatch"),
                        SourceTextRole.Caption1, NextTextTone.Danger),
                ],
            });
        sections.Add(new Section("native.register.secrets")
        {
            Children =
            [
                AccountParts.SecretField(style, "native.register.password", text(NativeText.Password),
                    text("Common_PasswordPlaceholder"), password, controller.ShowRegisterPassword, !busy,
                    controller.ChangeRegisterPassword, controller.ToggleRegisterPassword,
                    controller.FocusedSecret == "native.register.password",
                    focused => controller.ChangeSecretFocus("native.register.password", focused), "newPassword"),
                AccountParts.SecretField(style, "native.register.confirm-password", text("Register_ConfirmPassword"),
                    text("Register_ConfirmPasswordPlaceholder"), confirm, controller.ShowRegisterConfirm, !busy,
                    controller.ChangeRegisterConfirm, controller.ToggleRegisterConfirm,
                    controller.FocusedSecret == "native.register.confirm-password",
                    focused => controller.ChangeSecretFocus("native.register.confirm-password", focused),
                    "newPassword"),
                new VStack("native.register.checks") { Children = [.. checks] },
            ],
        });
        sections.Add(new Section("native.register.submit.section")
        {
            // Source SubmitRow: the prominent action centred on the page, no row behind it.
            Children = [NextStyle.CenteredRow("native.register.submit.row", NextStyle.Prominent(
                "native.register.submit", text(busy ? "Register_CreatingAccount" : "Register_CreateAccount"),
                controller.CanRegister, controller.Register))],
        });
        sections.Add(new Section("native.register.sign-in.section")
        {
            HeaderColorLight = NextRoles.Text,
            HeaderColorDark = NextRoles.Text,
            Title = text("Register_AlreadyHaveAccount"),
            Children = [new ActionButton("native.register.sign-in")
            {
                Title = text(NativeText.SignIn),
                IsEnabled = !busy,
                Action = controller.OpenSignIn,
            }],
        });
        return new Form(Screen) { ScrollDismissesKeyboard = "interactively", BackgroundLight = NextRoles.Page, BackgroundDark = NextRoles.Page, RowBackgroundLight = NextRoles.Card, RowBackgroundDark = NextRoles.Card, Children = [.. sections] };
    }
}

/// <summary>Forgot Password (source AccountViews.ForgotPassword) on the shared recovery request.</summary>
internal sealed class ForgotPasswordComponent(NextApplicationController controller) : Component
{
    private const string Screen = "native.forgot.screen";

    protected override Element Body()
    {
        var text = NextApplicationController.Text;
        var style = controller.Style;
        var busy = controller.IsBusy;
        var sections = new List<Element> { AccountParts.Header(style, "native.forgot", text("ForgotPassword_Title")) };
        if (controller.ResetSent)
        {
            sections.Add(new Section("native.forgot.notices")
            {
                Children = [style.Text("native.forgot.sent", text("ForgotPassword_ResetSent"),
                    SourceTextRole.Body2, NextTextTone.Success)],
            });
            sections.Add(new Section("native.forgot.back.section")
            {
                // Source SubmitRow: the prominent action centred on the page, no row behind it.
                Children = [NextStyle.CenteredRow("native.forgot.back.row", NextStyle.Prominent(
                    "native.forgot.back", text("ForgotPassword_BackToSignIn"), true, controller.OpenSignIn))],
            });
            return new Form(Screen) { ScrollDismissesKeyboard = "interactively", BackgroundLight = NextRoles.Page, BackgroundDark = NextRoles.Page, RowBackgroundLight = NextRoles.Card, RowBackgroundDark = NextRoles.Card, Children = [.. sections] };
        }

        if (controller.AccountErrorKey is { } error)
            sections.Add(new Section("native.forgot.notices")
            {
                Children = [style.Text("native.forgot.error", text(error), SourceTextRole.Body2,
                    NextTextTone.Danger)],
            });
        sections.Add(new Section("native.forgot.form")
        {
            Children =
            [
                style.Text("native.forgot.instructions", text("ForgotPassword_Instructions"),
                    SourceTextRole.Body2, NextTextTone.Secondary),
                AccountParts.Field("native.forgot.email", text(NativeText.Email),
                    text("Common_EmailPlaceholder"), controller.Email, !busy, controller.ChangeEmail),
            ],
        });
        sections.Add(new Section("native.forgot.submit.section")
        {
            // Source SubmitRow: the prominent action centred on the page, no row behind it.
            Children = [NextStyle.CenteredRow("native.forgot.submit.row", NextStyle.Prominent(
                "native.forgot.submit", text(busy ? "ForgotPassword_Sending" : "ForgotPassword_SendResetLink"),
                controller.CanRequestRecovery, controller.RequestRecovery))],
        });
        sections.Add(new Section("native.forgot.back.section")
        {
            Children = [new ActionButton("native.forgot.back")
            {
                Title = text("ForgotPassword_BackToSignIn"),
                IsEnabled = !busy,
                Action = controller.OpenSignIn,
            }],
        });
        return new Form(Screen) { ScrollDismissesKeyboard = "interactively", BackgroundLight = NextRoles.Page, BackgroundDark = NextRoles.Page, RowBackgroundLight = NextRoles.Card, RowBackgroundDark = NextRoles.Card, Children = [.. sections] };
    }
}
