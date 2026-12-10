using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Next;

internal sealed class SignInComponent(
    NextApplicationController controller,
    Func<Element> securePasswordField,
    Action? forgotPassword,
    Action? createAccount) : Component
{
    protected override Element Body()
    {
        var text = NextApplicationController.Text;
        var style = controller.Style;
        var busy = controller.IsBusy;
        var loading = controller.Auth.Phase == NativePhase.Loading;
        var sections = new List<Element> { AccountParts.Header(style, "native.auth", text(NativeText.SignIn)) };
        // Source SignInView notices: the error Notice, and Loading while a stored session restores.
        var notices = new List<Element>();
        // macOS (Area J): the released LoginPage .alert-danger has no icon, Body1 text and 16 pt padding.
        if (controller.Auth.ErrorKey is { } error)
            notices.Add(OperatingSystem.IsMacOS()
                ? style.InlineMessage(NativeAccess.AuthError, text(error), NativeMessageKind.Error, text, icon: false)
                : style.InlineMessage(NativeAccess.AuthError, text(error), NativeMessageKind.Error, text,
                    compact: true));
        if (!busy && loading)
            notices.Add(style.Text("native.auth.loading", text("Common_Loading"), SourceTextRole.Body2,
                NextTextTone.Secondary));
        if (notices.Count > 0)
            sections.Add(new Section("native.auth.notices") { Children = [.. notices] });
        var enabled = controller.CanAuthenticate && !busy;
        sections.Add(new Section("native.auth.credentials")
        {
            Children =
            [
                AccountParts.AuthField(style, NativeAccess.Email, text(NativeText.Email), text("Common_EmailPlaceholder"),
                    controller.Email, enabled, controller.ChangeEmail, controller.FocusedSecret == NativeAccess.Email,
                    focused => controller.ChangeSecretFocus(NativeAccess.Email, focused)),
                securePasswordField(),
                new Toggle(NativeAccess.RememberMe)
                {
                    SystemFont = true,
                    TintLight = AppColors.Primary.Light,
                    TintDark = AppColors.Primary.Dark,
                    Title = text(NativeText.RememberMe),
                    IsOn = controller.RememberMe,
                    IsEnabled = enabled,
                    Changed = controller.ChangeRememberMe,
                },
            ],
        });
        sections.Add(new Section("native.auth.submit.section")
        {
            // Captain-approved deviation from source SubmitRow (a system prominent pill that turns grey
            // when disabled): a full-width theme Primary button with OnPrimary text. Disabled, it keeps
            // the Primary fill at the theme disabled opacity. See docs/swiftui-next/README.md, R8-19.
            // macOS (Area J-8): the released app is the Blazor login, a .btn-primary with a white label.
            Children = [NextStyle.CenteredRow("native.auth.submit.row", style.Button(NativeAccess.SignIn,
                text(busy || loading ? "Login_SigningIn" : NativeText.SignIn), controller.SignIn,
                OperatingSystem.IsMacOS() ? NextButtonRole.Login : NextButtonRole.Primary,
                controller.CanSignIn, fullWidth: true))]
        });
        if (!controller.IsBusy && controller.Auth is { Phase: NativePhase.PendingSync, UserId: null })
            sections.Add(new Section("native.auth.retry.section")
            {
                Children = [new ActionButton("native.auth.retry")
                {
                    TintLight = AppColors.PrimaryText.Light,
                    TintDark = AppColors.PrimaryText.Dark,
                    ForegroundLight = AppColors.PrimaryText.Light,
                    ForegroundDark = AppColors.PrimaryText.Dark,
                    Title = text("NativeAuth_RestoreSessionRetry"),
                    Symbol = "arrow.clockwise",
                    Action = controller.RetryReadiness,
                }]
            });
        if (forgotPassword is not null)
            sections.Add(new Section("native.auth.forgot.section")
            {
                Children = [new ActionButton("native.auth.forgot")
                {
                    TintLight = AppColors.PrimaryText.Light,
                    TintDark = AppColors.PrimaryText.Dark,
                    ForegroundLight = AppColors.PrimaryText.Light,
                    ForegroundDark = AppColors.PrimaryText.Dark,
                    Title = text("Login_ForgotPassword"), Action = forgotPassword,
                    IsEnabled = !controller.IsBusy,
                }]
            });
        if (createAccount is not null)
            sections.Add(new Section("native.auth.register.section")
            {
                HeaderColorLight = AppColors.Text.Light,
                HeaderColorDark = AppColors.Text.Dark,
                Title = text("Login_NoAccountCreateOne"),
                Children = [new ActionButton("native.auth.register")
                {
                    TintLight = AppColors.PrimaryText.Light,
                    TintDark = AppColors.PrimaryText.Dark,
                    ForegroundLight = AppColors.PrimaryText.Light,
                    ForegroundDark = AppColors.PrimaryText.Dark,
                    Title = text("Login_CreateOne"), Action = createAccount,
                    IsEnabled = !controller.IsBusy,
                }]
            });
        // Source SignInView.cs:111-114 inside the app root (App/ApplicationScene.cs:84): the root's
        // native.app.root ID names the sign-in page's container.
        // No page-level OnTapGesture here: on a Form it takes the taps of the row buttons (Create one,
        // Forgot password). Next has no simultaneousGesture yet; the keyboard closes on scroll.
        // Released Profile.razor ConfirmDelete: "Account deleted." shows over Sign In.
        return controller.Style.MessageToast("native.auth.toast", controller.AccountToast,
            controller.CloseAccountToast, AccountParts.Page(new Form("native.auth.screen") { ScrollDismissesKeyboard = "interactively", BackgroundLight = AppColors.Page.Light, BackgroundDark = AppColors.Page.Dark, RowBackgroundLight = AppColors.Card.Light, RowBackgroundDark = AppColors.Card.Dark, Children = sections.ToArray() }, "native.app.root", iosScreen: true));
    }
}
