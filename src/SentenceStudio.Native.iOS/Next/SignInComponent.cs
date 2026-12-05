using Microsoft.SwiftUI.Next.Elements;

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
        var sections = new List<Element>
        {
            new Section("native.auth.header")
            {
                Children =
                [
                    new HStack("native.auth.brand")
                    {
                        Children =
                        [
                            new Symbol("native.auth.brand.symbol") { Name = "translate" },
                            new Text("native.auth.brand.name") { Value = "SentenceStudio" },
                        ],
                    },
                    new Text("native.auth.heading") { Value = text(NativeText.SignIn) },
                ],
            },
        };
        if (controller.Auth.ErrorKey is { } error)
            sections.Add(new Section("native.auth.notices")
            {
                Children = [new Text(NativeAccess.AuthError) { Value = text(error) }]
            });
        sections.Add(new Section("native.auth.credentials")
        {
            Children =
            [
                new HStack("native.auth.email.row")
                {
                    Children =
                    [
                        new Text("native.auth.email.label") { Value = text(NativeText.Email) },
                        new TextField(NativeAccess.Email)
                        {
                            Placeholder = text("Common_EmailPlaceholder"),
                            Value = controller.Email,
                            IsEnabled = !controller.IsBusy,
                            Changed = controller.ChangeEmail,
                        },
                    ],
                },
                securePasswordField(),
                new Toggle(NativeAccess.RememberMe)
                {
                    SystemFont = true,
                    Title = text(NativeText.RememberMe),
                    IsOn = controller.RememberMe,
                    IsEnabled = !controller.IsBusy,
                    Changed = controller.ChangeRememberMe,
                },
            ],
        });
        sections.Add(new Section("native.auth.submit.section")
        {
            // Source SubmitRow: the prominent action centred on the page, no row behind it.
            Children = [NextStyle.CenteredRow("native.auth.submit.row", new ActionButton(NativeAccess.SignIn)
            {
                Title = text(controller.IsBusy ? "Login_SigningIn" : NativeText.SignIn),
                Style = "borderedProminent",
                IsEnabled = controller.CanSignIn,
                Action = controller.SignIn,
            })]
        });
        if (!controller.IsBusy && controller.Auth is { Phase: NativePhase.PendingSync, UserId: null })
            sections.Add(new Section("native.auth.retry.section")
            {
                Children = [new ActionButton("native.auth.retry")
                {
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
                    Title = text("Login_ForgotPassword"), Action = forgotPassword,
                    IsEnabled = !controller.IsBusy,
                }]
            });
        if (createAccount is not null)
            sections.Add(new Section("native.auth.register.section")
            {
                HeaderColorLight = NextRoles.Text,
                HeaderColorDark = NextRoles.Text,
                Title = text("Login_NoAccountCreateOne"),
                Children = [new ActionButton("native.auth.register")
                {
                    Title = text("Login_CreateOne"), Action = createAccount,
                    IsEnabled = !controller.IsBusy,
                }]
            });
        return new Form("native.auth.screen") { ScrollDismissesKeyboard = "interactively", BackgroundLight = NextRoles.Page, BackgroundDark = NextRoles.Page, RowBackgroundLight = NextRoles.Card, RowBackgroundDark = NextRoles.Card, Children = sections.ToArray() };
    }
}
