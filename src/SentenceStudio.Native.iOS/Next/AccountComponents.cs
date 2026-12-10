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

    // The released auth pages (LoginPage, RegisterPage, ForgotPasswordPage .razor:7) cap the card
    // column at 440 px in the middle of the window. iOS keeps the full-width Form.
    internal const double MacOSCardWidth = 440;

    // iOS keeps each page's existing root: only Sign-in had the screen surface.
    internal static Element Page(Form form, string id, bool iosScreen = false) => OperatingSystem.IsMacOS()
        ? new Surface(id)
        {
            FlexibleWidth = true,
            FlexibleHeight = true,
            FrameAlignment = "center",
            FillLight = AppColors.Page.Light,
            FillDark = AppColors.Page.Dark,
            Children = [form.Frame(maxWidth: MacOSCardWidth)],
        }
        : iosScreen ? NextFormPage.Screen(form, id) : form;

    /// <summary>Source SignInView.Brand: the translate mark in the text colour beside the Brand name.</summary>
    internal static Surface Brand(NextStyle style, string prefix) => new(prefix + ".brand")
    {
        Axis = "horizontal",
        Spacing = SourceUiLayout.ItemGap,
        Alignment = "center",
        Children =
        [
            NextStyle.Glyph(prefix + ".brand.symbol", "translate", AppColors.Text, imageScale: NextStyle.SourceImageScale),
            style.Text(prefix + ".brand.name", "SentenceStudio", SourceTextRole.Brand, heading: true),
        ],
    };

    /// <summary>
    /// Source SignInView.SecretField: the field beside its label, with the show/hide button after
    /// the field (its own target, so tapping the field does not toggle it). The plain
    /// Primary button is named by its Show/Hide password action.
    /// </summary>
    internal static Element SecretField(NextStyle style, string id, string label, string placeholder,
        string value, bool shown, bool enabled, Action<string> changed, Action toggle, bool focused,
        Action<bool> focusChanged, string contentType = "password")
    {
        var text = NextApplicationController.Text;
        // One field that reveals in place, so the system does not offer to save the password
        // when Show is tapped.
        var macOS = OperatingSystem.IsMacOS();
        var input = new SecureField(id)
        {
            Placeholder = macOS ? string.Empty : Prompt(placeholder, value), Value = value, IsEnabled = enabled, Revealed = shown,
            ContentType = contentType, Changed = changed,
            // Source SignInView.cs:136-138 swaps TextField and SecureField on Show/Hide, which closes the
            // keyboard; the toggle clears the focus this field reports.
            Focused = focused, FocusChanged = focusChanged,
            // Source SignInView.cs:139: the field is named by its label. A named field keeps its own
            // element in Next .25, so it still takes text.
            AccessibilityText = label,
            // Source SignInView.cs:132-151: no alignment, so the placeholder is at the field's start.
        };
        var row = new Surface(id + ".input")
                {
                    Axis = "horizontal",
                    Spacing = SourceUiLayout.ItemGap,
                    Alignment = "center",
                    Children =
                    [
                        // macOS: a full-width field, as in AuthField. Next .46 SecureField has no
                        // prompt, and a hidden label draws no placeholder (measured), so the
                        // placeholder is drawn under the field while it is empty.
                        macOS ? UnderPlaceholder(id, placeholder, value, input.LabelsHidden()) : input,
                        new ActionButton(id + ".visibility")
                        {
                            Style = "plain",
                            TintLight = AppColors.PrimaryText.Light,
                            TintDark = AppColors.PrimaryText.Dark,
                            ForegroundLight = AppColors.PrimaryText.Light,
                            ForegroundDark = AppColors.PrimaryText.Dark,
                            IsEnabled = enabled,
                            AccessibilityText = text(shown ? NativeText.HidePassword : NativeText.ShowPassword),
                            Action = toggle,
                            Children = [NextStyle.Glyph(id + ".visibility.icon", shown ? "eye.slash" : "eye",
                                imageScale: NextStyle.SourceImageScale)],
                        },
                    ],
                };
        return macOS
            ? Stacked(style, id, label, row)
            : new LabeledContent(id + ".row") { Title = label, Children = [row] };
    }

    // The released auth forms (LoginPage.razor:24-38) put a .form-label over a full-width
    // .form-control (mb-2 = 8 px). A macOS Form draws a LabeledContent in two columns, which
    // wraps the placeholder in the 440 card, so macOS stacks the label over an input box.
    // Spacing 5: the released .form-label line box (21 px) plus its 8 px margin puts the label
    // centre 20 pt above the box; a SwiftUI Text frame is tighter, so the gap is smaller.
    // A click in the 12/6 pt box padding does not reach the field on macOS (measured; known
    // difference). A box OnTapGesture or a zero-duration OnLongPressGesture got no event there.
    private static Surface Stacked(NextStyle style, string id, string label, Element input) => new(id + ".row")
    {
        Spacing = 5,
        Alignment = "leading",
        FlexibleWidth = true,
        Children =
        [
            style.Text(id + ".label", label, SourceTextRole.FormLabel),
            style.InputBox(id + ".box", input.TextFieldStyle(TextFieldStyle.Plain), compact: true),
        ],
    };

    /// <summary>
    /// An auth page field (Sign-in, Register, Forgot): the source <see cref="Field"/> row on iOS;
    /// on macOS the released stacked label over a full-width input box.
    /// </summary>
    internal static Element AuthField(NextStyle style, string id, string label, string placeholder, string value,
        bool enabled, Action<string> changed, bool focused = false, Action<bool>? focusChanged = null)
    {
        if (!OperatingSystem.IsMacOS())
            return Field(id, label, placeholder, value, enabled, changed, focused, focusChanged);
        // A Next TextField is SwiftUI TextField(text:prompt:) { Text(placeholder) }; a macOS Form
        // draws that label as a row title and puts the editable part in the trailing half, so a
        // left-half click missed it (ac92b130 review M1, measured). labelsHidden makes the field
        // the full width of the box, with leading text, as the released input. Next passes the
        // placeholder as the SwiftUI prompt only when it has a colour; without a prompt a hidden
        // label draws no placeholder (measured).
        return Stacked(style, id, label, new TextField(id)
        {
            Placeholder = placeholder, Value = value, IsEnabled = enabled, Changed = changed,
            PlaceholderColorLight = AppColors.Tertiary.Light,
            PlaceholderColorDark = AppColors.Tertiary.Dark,
            AccessibilityText = label,
            SubmitBehavior = "dismiss",
            Focused = focused,
            FocusChanged = focusChanged,
        }.LabelsHidden());
    }

    // One structure for empty and filled values, so the field keeps its identity and focus while
    // typing; the placeholder is hidden (not removed) once there is a value. The field is on top
    // and full width, so a click on the field text area reaches it.
    private static Element UnderPlaceholder(string id, string placeholder, string value, Element field)
    {
        var shown = new Text(id + ".placeholder") { Value = placeholder }.ForegroundStyle(AppColors.Tertiary.ToColor());
        return new CustomLayout(id + ".layers")
        {
            Layout = AppUnderLayout.Instance,
            Children = [value.Length > 0 ? shown.Hidden() : shown, field],
        };
    }

    // A macOS Form draws a field's placeholder as a second row label, also when the field has a
    // value (no TextField labelsHidden in Next .44; reported as a runtime gap). The released Blazor
    // field shows its placeholder only while empty, so macOS drops it once there is a value. One
    // space, not an empty string: an empty prompt makes the macOS row taller (measured).
    private static string Prompt(string placeholder, string value) =>
        OperatingSystem.IsMacOS() && value.Length > 0 ? " " : placeholder;

    internal static LabeledContent Field(string id, string label, string placeholder, string value,
        bool enabled, Action<string> changed, bool focused = false, Action<bool>? focusChanged = null) => new(id + ".row")
    {
        Title = label,
        Children = [new TextField(id)
        {
            Placeholder = Prompt(placeholder, value), Value = value, IsEnabled = enabled, Changed = changed,
            // Source NativeForm.cs:36-38: the field is named by its label.
            AccessibilityText = label,
            // Source LabeledContent rows: the value at the row's end. One Return closes the keyboard.
            TextAlignment = "trailing",
            SubmitBehavior = "dismiss",
            Focused = focused,
            FocusChanged = focusChanged,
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
        // ac92b130 review L1: iOS keeps the source rows, which have no focus binding here.
        var macOS = OperatingSystem.IsMacOS();
        var sections = new List<Element> { AccountParts.Header(style, "native.register", text("Register_CreateAccount")) };
        if (controller.RegistrationComplete)
        {
            sections.Add(new Section("native.register.sent")
            {
                Children =
                [
                    NextStyle.Glyph("native.register.sent.icon", "envelope.badge", AppColors.PrimaryText, 48),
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
                Children = [NextStyle.CenteredRow("native.register.go-to-sign-in.row", style.AuthSubmit(
                    "native.register.go-to-sign-in", text("Register_GoToSignIn"), true, controller.OpenSignIn,
                    () => NextStyle.Prominent("native.register.go-to-sign-in", text("Register_GoToSignIn"),
                        true, controller.OpenSignIn)))],
            });
            return AccountParts.Page(new Form(Screen) { ScrollDismissesKeyboard = "interactively", BackgroundLight = AppColors.Page.Light, BackgroundDark = AppColors.Page.Dark, RowBackgroundLight = AppColors.Card.Light, RowBackgroundDark = AppColors.Card.Dark, Children = [.. sections] }, Screen + ".page");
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
                AccountParts.AuthField(style, "native.register.display-name", text("Register_DisplayName"),
                    text("Register_YourName"), controller.RegisterName, !busy, controller.ChangeRegisterName,
                    macOS && controller.FocusedSecret == "native.register.display-name",
                    macOS ? focused => controller.ChangeSecretFocus("native.register.display-name", focused) : null),
                AccountParts.AuthField(style, "native.register.email", text(NativeText.Email),
                    text("Common_EmailPlaceholder"), controller.Email, !busy, controller.ChangeEmail,
                    macOS && controller.FocusedSecret == "native.register.email",
                    macOS ? focused => controller.ChangeSecretFocus("native.register.email", focused) : null),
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
                Spacing = 4,
                Children =
                [
                    NextStyle.Glyph(id + ".icon",
                        met switch { true => "checkmark.circle", false => "xmark.circle", _ => "circle" },
                        NextStyle.RoleOf(tone), imageScale: NextStyle.SourceImageScale),
                    style.Text(id + ".label", label, SourceTextRole.Caption1, tone),
                ],
            });
        }
        var passwordsMismatch = !string.IsNullOrEmpty(password)
            && !string.IsNullOrEmpty(confirm) && password != confirm;
        Element mismatch = new HStack("native.register.mismatch")
        {
            AccessibilityText = text("Register_PasswordsDoNotMatch"),
            Spacing = SourceUiLayout.ItemGap,
            Children =
            [
                NextStyle.Glyph("native.register.mismatch.icon", "exclamationmark.triangle",
                    AppColors.Danger, imageScale: NextStyle.SourceImageScale),
                style.Text("native.register.mismatch.label", text("Register_PasswordsDoNotMatch"),
                    SourceTextRole.Caption1, NextTextTone.Danger),
            ],
        };
        if (!passwordsMismatch)
            mismatch = mismatch.Hidden();
        var checksSection = new VStack("native.register.checks")
        {
            Alignment = HorizontalAlignment.Leading,
            Spacing = SourceUiLayout.ItemGap,
            Children =
            [
                new VStack("native.register.rules")
                {
                    Alignment = HorizontalAlignment.Leading,
                    Spacing = 2,
                    Children = [.. checks],
                },
                mismatch,
            ],
        };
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
                checksSection,
            ],
        });
        sections.Add(new Section("native.register.submit.section")
        {
            // The released Form places this disabled action at the leading inset, with no row behind it.
            Children =
            [
                new Surface("native.register.submit.row")
                {
                    FlexibleWidth = true,
                    FrameAlignment = "leading",
                    RowBackgroundHidden = true,
                    Children =
                    [
                        style.AuthSubmit(
                            "native.register.submit",
                            text(busy ? "Register_CreatingAccount" : "Register_CreateAccount"),
                            controller.CanRegister, controller.Register,
                            () => NextStyle.Prominent(
                                "native.register.submit",
                                text(busy ? "Register_CreatingAccount" : "Register_CreateAccount"),
                                controller.CanRegister, controller.Register)),
                    ],
                },
            ],
        });
        sections.Add(new Section("native.register.sign-in.section")
        {
            HeaderColorLight = AppColors.Text.Light,
            HeaderColorDark = AppColors.Text.Dark,
            Title = text("Register_AlreadyHaveAccount"),
            Children = [new ActionButton("native.register.sign-in")
            {
                TintLight = AppColors.PrimaryText.Light,
                TintDark = AppColors.PrimaryText.Dark,
                ForegroundLight = AppColors.PrimaryText.Light,
                ForegroundDark = AppColors.PrimaryText.Dark,
                Title = text(NativeText.SignIn),
                IsEnabled = !busy,
                Action = controller.OpenSignIn,
            }],
        });
        return AccountParts.Page(new Form(Screen) { ScrollDismissesKeyboard = "interactively", BackgroundLight = AppColors.Page.Light, BackgroundDark = AppColors.Page.Dark, RowBackgroundLight = AppColors.Card.Light, RowBackgroundDark = AppColors.Card.Dark, Children = [.. sections] }, Screen + ".page");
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
        // ac92b130 review L1: iOS keeps the source rows, which have no focus binding here.
        var macOS = OperatingSystem.IsMacOS();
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
                Children = [NextStyle.CenteredRow("native.forgot.back.row", style.AuthSubmit(
                    "native.forgot.back", text("ForgotPassword_BackToSignIn"), true, controller.OpenSignIn,
                    () => NextStyle.Prominent("native.forgot.back", text("ForgotPassword_BackToSignIn"),
                        true, controller.OpenSignIn)))],
            });
            return AccountParts.Page(new Form(Screen) { ScrollDismissesKeyboard = "interactively", BackgroundLight = AppColors.Page.Light, BackgroundDark = AppColors.Page.Dark, RowBackgroundLight = AppColors.Card.Light, RowBackgroundDark = AppColors.Card.Dark, Children = [.. sections] }, Screen + ".page");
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
                AccountParts.AuthField(style, "native.forgot.email", text(NativeText.Email),
                    text("Common_EmailPlaceholder"), controller.Email, !busy, controller.ChangeEmail,
                    macOS && controller.FocusedSecret == "native.forgot.email",
                    macOS ? focused => controller.ChangeSecretFocus("native.forgot.email", focused) : null),
            ],
        });
        sections.Add(new Section("native.forgot.submit.section")
        {
            // Source SubmitRow: the prominent action centred on the page, no row behind it.
            Children = [NextStyle.CenteredRow("native.forgot.submit.row", style.AuthSubmit(
                "native.forgot.submit", text(busy ? "ForgotPassword_Sending" : "ForgotPassword_SendResetLink"),
                controller.CanRequestRecovery, controller.RequestRecovery,
                () => NextStyle.Prominent("native.forgot.submit",
                    text(busy ? "ForgotPassword_Sending" : "ForgotPassword_SendResetLink"),
                    controller.CanRequestRecovery, controller.RequestRecovery)))],
        });
        sections.Add(new Section("native.forgot.back.section")
        {
            Children = [new ActionButton("native.forgot.back")
            {
                TintLight = AppColors.PrimaryText.Light,
                TintDark = AppColors.PrimaryText.Dark,
                ForegroundLight = AppColors.PrimaryText.Light,
                ForegroundDark = AppColors.PrimaryText.Dark,
                Title = text("ForgotPassword_BackToSignIn"),
                IsEnabled = !busy,
                Action = controller.OpenSignIn,
            }],
        });
        return AccountParts.Page(new Form(Screen) { ScrollDismissesKeyboard = "interactively", BackgroundLight = AppColors.Page.Light, BackgroundDark = AppColors.Page.Dark, RowBackgroundLight = AppColors.Card.Light, RowBackgroundDark = AppColors.Card.Dark, Children = [.. sections] }, Screen + ".page");
    }
}
