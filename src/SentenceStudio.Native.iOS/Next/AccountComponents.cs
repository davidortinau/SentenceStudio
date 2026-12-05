using System.Globalization;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Contracts.Auth;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Next;

/// <summary>Source SignInView.Header: the brand row over the screen's heading.</summary>
internal static class AccountParts
{
    internal static Section Header(string prefix, string heading) => new(prefix + ".header")
    {
        Children =
        [
            new HStack(prefix + ".brand")
            {
                Children =
                [
                    new Symbol(prefix + ".brand.symbol") { Name = "translate" },
                    new Text(prefix + ".brand.name") { Value = "SentenceStudio" },
                ],
            },
            new Text(prefix + ".heading") { Value = heading },
        ],
    };

    /// <summary>
    /// Source SignInView.SecretField: the field beside its label, with the show/hide button at
    /// the row's end (its own target, so tapping the field does not toggle it).
    /// </summary>
    internal static LabeledContent SecretField(string id, string label, string placeholder,
        string value, bool shown, bool enabled, Action<string> changed, Action toggle,
        string contentType = "password")
    {
        // One field that reveals in place, so the system does not offer to save the password
        // when Show is tapped.
        var input = new SecureField(id)
        {
            Placeholder = placeholder, Value = value, IsEnabled = enabled, Revealed = shown,
            ContentType = contentType, Changed = changed,
            // Source LabeledContent rows: the value at the row's end.
            TextAlignment = "trailing",
        };
        return new LabeledContent(id + ".row")
        {
            Title = label,
            Children =
            [
                input,
                new Button(id + ".visibility")
                {
                    Action = toggle,
                    Children = [new Symbol(id + ".visibility.icon") { Name = shown ? "eye.slash" : "eye" }],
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
        var sections = new List<Element> { AccountParts.Header("native.register", text("Register_CreateAccount")) };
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
                Children = [new ActionButton("native.register.go-to-sign-in")
                {
                    Title = text("Register_GoToSignIn"),
                    Style = "borderedProminent",
                    FullWidth = true,
                    Action = controller.OpenSignIn,
                }],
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
                        NextStyle.RoleOf(tone)),
                    style.Text(id + ".label", label, SourceTextRole.Caption1, tone),
                ],
            });
        }
        if (!string.IsNullOrEmpty(password) && !string.IsNullOrEmpty(confirm) && password != confirm)
            checks.Add(new HStack("native.register.mismatch")
            {
                Children =
                [
                    NextStyle.Glyph("native.register.mismatch.icon", "exclamationmark.triangle", NextRoles.Danger),
                    style.Text("native.register.mismatch.label", text("Register_PasswordsDoNotMatch"),
                        SourceTextRole.Caption1, NextTextTone.Danger),
                ],
            });
        sections.Add(new Section("native.register.secrets")
        {
            Children =
            [
                AccountParts.SecretField("native.register.password", text(NativeText.Password),
                    text("Common_PasswordPlaceholder"), password, controller.ShowRegisterPassword, !busy,
                    controller.ChangeRegisterPassword, controller.ToggleRegisterPassword, "newPassword"),
                AccountParts.SecretField("native.register.confirm-password", text("Register_ConfirmPassword"),
                    text("Register_ConfirmPasswordPlaceholder"), confirm, controller.ShowRegisterConfirm, !busy,
                    controller.ChangeRegisterConfirm, controller.ToggleRegisterConfirm, "newPassword"),
                new VStack("native.register.checks") { Children = [.. checks] },
            ],
        });
        sections.Add(new Section("native.register.submit.section")
        {
            Children = [new ActionButton("native.register.submit")
            {
                Title = text(busy ? "Register_CreatingAccount" : "Register_CreateAccount"),
                Style = "borderedProminent",
                FullWidth = true,
                IsEnabled = controller.CanRegister,
                Action = controller.Register,
            }],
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
        var sections = new List<Element> { AccountParts.Header("native.forgot", text("ForgotPassword_Title")) };
        if (controller.ResetSent)
        {
            sections.Add(new Section("native.forgot.notices")
            {
                Children = [style.Text("native.forgot.sent", text("ForgotPassword_ResetSent"),
                    SourceTextRole.Body2, NextTextTone.Success)],
            });
            sections.Add(new Section("native.forgot.back.section")
            {
                Children = [new ActionButton("native.forgot.back")
                {
                    Title = text("ForgotPassword_BackToSignIn"),
                    Style = "borderedProminent",
                    FullWidth = true,
                    Action = controller.OpenSignIn,
                }],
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
            Children = [new ActionButton("native.forgot.submit")
            {
                Title = text(busy ? "ForgotPassword_Sending" : "ForgotPassword_SendResetLink"),
                Style = "borderedProminent",
                FullWidth = true,
                IsEnabled = controller.CanRequestRecovery,
                Action = controller.RequestRecovery,
            }],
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
