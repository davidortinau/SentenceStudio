using System.Globalization;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Contracts.Auth;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Views.Account;

/// <summary>
/// What the start's account step asks for: a new account, a sign-in, or the address for a new password. A field is large
/// text on a rule, as an answer is typed elsewhere.
/// </summary>
internal static class AccountForms
{
    private const double FieldSize = 22;

    private static string Text(string key) => AppController.Text(key);

    // What went wrong stands over the button that was tapped, where it is seen.

    internal static IEnumerable<Element> For(AppController controller, AppStyle style) => controller.AccountEntry switch
    {
        AccountEntryPage.SignIn => SignIn(controller, style),
        AccountEntryPage.Recovery => Recovery(controller, style),
        _ => Register(controller, style),
    };

    private static IEnumerable<Element> SignIn(AppController controller, AppStyle style)
    {
        var busy = controller.IsBusy;
        var loading = controller.Auth.Phase == NativePhase.Loading;
        var enabled = controller.CanAuthenticate && !busy;
        yield return Heading(style, "native.auth.heading", Text(NativeText.SignIn));
        yield return Field(controller, style, NativeAccess.Email, Text(NativeText.Email), Text("Common_EmailPlaceholder"), controller.Email, enabled, controller.ChangeEmail);
        yield return Secret(controller, style, NativeAccess.Password, Text(NativeText.Password), Text("Common_PasswordPlaceholder"), controller.Password,
            controller.ShowPassword, enabled, controller.ChangePassword, controller.TogglePassword);
        yield return new Toggle(NativeAccess.RememberMe)
        {
            TintLight = AppColors.SwitchTrack.Light,
            TintDark = AppColors.SwitchTrack.Dark,
            Title = Text(NativeText.RememberMe),
            IsOn = controller.RememberMe,
            IsEnabled = enabled,
            Changed = controller.ChangeRememberMe,
        }.Font(style.SizedFont(AppStyle.ReadableText * style.TextScale, 400));
        // Without a connection the page said so before it led here.
        if (controller.Auth is { ErrorKey: { } error, Phase: not NativePhase.PendingSync })
            yield return style.InlineMessage(NativeAccess.AuthError, Text(error), NativeMessageKind.Error, Text, compact: true);
        yield return StartButtons.Leading(style, NativeAccess.SignIn, Text(busy || loading ? "Login_SigningIn" : NativeText.SignIn), controller.SignIn, controller.CanSignIn);
        yield return Row("native.auth.others",
            StartButtons.Link(style, "native.auth.forgot", Text("Login_ForgotPassword"), controller.OpenRecovery, !busy),
            StartButtons.Link(style, "native.auth.register", Text("Register_CreateAccount"), controller.OpenRegister, controller.OffersRegister));
    }

    private static IEnumerable<Element> Register(AppController controller, AppStyle style)
    {
        var busy = controller.IsBusy;
        if (controller.RegistrationComplete)
        {
            yield return Heading(style, "native.register.complete", Text("Register_CheckYourEmail"));
            yield return style.Text("native.register.sent.detail", string.Format(CultureInfo.CurrentCulture, Text("Register_VerificationSent"), controller.Email.Trim()), TextRole.Body1);
            yield return StartButtons.Leading(style, "native.register.go-to-sign-in", Text("Register_GoToSignIn"), controller.OpenSignIn);
            yield break;
        }
        yield return Heading(style, "native.register.heading", Text("Register_CreateAccount"));
        yield return Field(controller, style, "native.register.email", Text(NativeText.Email), Text("Common_EmailPlaceholder"), controller.Email, !busy, controller.ChangeEmail);
        var (password, confirm) = (controller.RegisterPassword, controller.RegisterConfirm);
        yield return Secret(controller, style, "native.register.password", Text(NativeText.Password), Text("Common_PasswordPlaceholder"), password,
            controller.ShowRegisterPassword, !busy, controller.ChangeRegisterPassword, controller.ToggleRegisterPassword, "newPassword");
        yield return Rules(style, password);
        yield return Secret(controller, style, "native.register.confirm-password", Text("Register_ConfirmPassword"), Text("Register_ConfirmPasswordPlaceholder"), confirm,
            controller.ShowRegisterConfirm, !busy, controller.ChangeRegisterConfirm, controller.ToggleRegisterConfirm, "newPassword");
        if (password.Length > 0 && confirm.Length > 0 && password != confirm)
            yield return Mark(style, "native.register.mismatch", "exclamationmark.triangle", Text("Register_PasswordsDoNotMatch"), AppTextTone.Danger);
        if (controller.AccountFormErrorKey is { } error)
            yield return style.InlineMessage("native.register.error", Text(error), NativeMessageKind.Error, Text, compact: true);
        yield return StartButtons.Leading(style, "native.register.submit", Text(busy ? "Register_CreatingAccount" : "Register_CreateAccount"), controller.Register, controller.CanRegister);
        yield return Row("native.register.sign-in.row",
            ((Element)style.Text("native.register.sign-in.label", Text("Register_AlreadyHaveAccount"), TextRole.Body1)).Frame(minHeight: LayoutMetrics.MinimumTouchHeight),
            StartButtons.Link(style, "native.register.sign-in", Text(NativeText.SignIn), controller.OpenSignIn, !busy));
    }

    private static IEnumerable<Element> Recovery(AppController controller, AppStyle style)
    {
        var busy = controller.IsBusy;
        yield return Heading(style, "native.forgot.heading", Text("ForgotPassword_Title"));
        if (controller.ResetSent)
        {
            yield return style.Text("native.forgot.sent", Text("ForgotPassword_ResetSent"), TextRole.Body1, AppTextTone.Success);
            yield return StartButtons.Leading(style, "native.forgot.back", Text("ForgotPassword_BackToSignIn"), controller.OpenSignIn);
            yield break;
        }
        yield return style.Text("native.forgot.instructions", Text("ForgotPassword_Instructions"), TextRole.Body1, AppTextTone.Secondary);
        yield return Field(controller, style, "native.forgot.email", Text(NativeText.Email), Text("Common_EmailPlaceholder"), controller.Email, !busy, controller.ChangeEmail);
        if (controller.AccountFormErrorKey is { } error)
            yield return style.InlineMessage("native.forgot.error", Text(error), NativeMessageKind.Error, Text, compact: true);
        yield return StartButtons.Leading(style, "native.forgot.submit", Text(busy ? "ForgotPassword_Sending" : "ForgotPassword_SendResetLink"), controller.RequestRecovery, controller.CanRequestRecovery);
        yield return StartButtons.Link(style, "native.forgot.back", Text("ForgotPassword_BackToSignIn"), controller.OpenSignIn, !busy);
    }

    // ------------------------------------------------------------------ parts

    private static Element Heading(AppStyle style, string id, string value) => style.Text(id, value, TextRole.Title2, heading: true);

    private static Element Row(string id, params Element[] children) => AppFlowLayout.Make(id, LayoutMetrics.PageGap, 0, children);

    private static Element Field(AppController controller, AppStyle style, string id, string label, string placeholder, string value, bool enabled, Action<string> changed) =>
        OnRule(style, id, label, controller.FocusedSecret == id, new TextField(id)
        {
            AccessibilityText = label,
            Placeholder = placeholder,
            PlaceholderColorLight = AppColors.Tertiary.Light,
            PlaceholderColorDark = AppColors.Tertiary.Dark,
            Value = value,
            IsEnabled = enabled,
            SubmitBehavior = "dismiss",
            Changed = changed,
            Focused = controller.FocusedSecret == id,
            FocusChanged = focused => controller.ChangeSecretFocus(id, focused),
        }.KeyboardType(KeyboardType.EmailAddress).AutocorrectionDisabled().Font(FieldFont(style)));

    private static Element Secret(AppController controller, AppStyle style, string id, string label, string placeholder, string value, bool shown, bool enabled,
        Action<string> changed, Action toggle, string contentType = "password") =>
        OnRule(style, id, label, controller.FocusedSecret == id, new HStack(id + ".input")
        {
            Spacing = LayoutMetrics.ItemGap,
            Children =
            [
                // One field that reveals in place, so the system does not offer to save the password when Show is tapped.
                new SecureField(id)
                {
                    AccessibilityText = label,
                    Placeholder = placeholder,
                    Value = value,
                    IsEnabled = enabled,
                    Revealed = shown,
                    ContentType = contentType,
                    Changed = changed,
                    Focused = controller.FocusedSecret == id,
                    FocusChanged = focused => controller.ChangeSecretFocus(id, focused),
                }.Font(FieldFont(style)),
                new ActionButton(id + ".visibility")
                {
                    Style = "plain",
                    IsEnabled = enabled,
                    AccessibilityText = Text(shown ? NativeText.HidePassword : NativeText.ShowPassword),
                    Action = toggle,
                    Children = [((Element)AppStyle.Glyph(id + ".visibility.icon", shown ? "eye.slash" : "eye", AppColors.Secondary, size: 18 * Math.Clamp(style.TextScale, 1, 1.8)))
                        .Frame(width: LayoutMetrics.MinimumTouchHeight, height: LayoutMetrics.MinimumTouchHeight).ContentShape(Shape.Rectangle)],
                },
            ],
        });

    private static Font FieldFont(AppStyle style) => style.SizedFont(Math.Max(FieldSize * Math.Min(style.TextScale, 1.6), AppStyle.ReadableText * style.TextScale), 600);

    private static VStack OnRule(AppStyle style, string id, string label, bool focused, Element field) => new(id + ".row")
    {
        Alignment = HorizontalAlignment.Leading,
        Spacing = 0,
        Children =
        [
            // The field has the name.
            ((Element)style.Text(id + ".label", label, TextRole.Body1, AppTextTone.Secondary)).WithAccessibilityHidden(true),
            field.Frame(minHeight: LayoutMetrics.MinimumTouchHeight),
            new VStack(id + ".rule").Frame(maxWidth: double.PositiveInfinity, minHeight: 2, maxHeight: 2).Background((focused ? AppColors.PrimaryText : AppColors.Border).ToColor()),
        ],
    };

    private static Element Rules(AppStyle style, string password) => AppFlowLayout.Make("native.register.rules", LayoutMetrics.PageGap, 2,
        [.. PasswordPolicy.Rules.Select(rule =>
        {
            bool? met = password.Length == 0 ? null : PasswordPolicy.IsMet(rule, password);
            return Mark(style, "native.register.rule." + PasswordPolicy.AutomationSuffix(rule), met switch { true => "checkmark.circle", false => "xmark.circle", _ => "circle" },
                Text(PasswordPolicy.LabelKey(rule)), met switch { true => AppTextTone.Success, false => AppTextTone.Danger, _ => AppTextTone.Secondary });
        })]);

    private static Element Mark(AppStyle style, string id, string symbol, string label, AppTextTone tone) => new HStack(id)
    {
        AccessibilityText = label,
        Spacing = 4,
        Children = [AppStyle.Glyph(id + ".icon", symbol, AppStyle.RoleOf(tone), size: 15 * style.TextScale), style.Text(id + ".label", label, TextRole.Body1, tone)],
    };
}
