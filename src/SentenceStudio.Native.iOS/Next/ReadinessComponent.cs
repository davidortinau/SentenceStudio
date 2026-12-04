using Microsoft.SwiftUI.Next.Elements;

namespace SentenceStudio.Native.iOS.Next;

internal sealed class ReadinessComponent(NextApplicationController controller) : Component
{
    protected override Element Body()
    {
        var text = NextApplicationController.Text;
        var loading = controller.Auth.Phase == NativePhase.Loading;
        var sections = new List<Element>
        {
            new Section("native.auth.sync.header")
            {
                Children = [new Text("native.auth.sync.heading")
                {
                    Value = text("MainLayout_SyncingProfile")
                }]
            },
        };
        if (loading)
            sections.Add(new Section("native.auth.sync.loading")
            {
                Children =
                [
                    new Progress("native.auth.sync.progress") { Title = text("MainLayout_Syncing") },
                    new Text("native.auth.sync.description")
                    {
                        Value = $"{text("MainLayout_SyncingDescription")}\n{text("MainLayout_ThisMayTakeAMoment")}"
                    },
                ],
            });
        else
            sections.Add(new Section("native.auth.sync.pending")
            {
                Children =
                [
                    new Text(NativeAccess.AuthError)
                    {
                        Value = text(controller.Auth.ErrorKey ?? NativeText.ConnectionError)
                    },
                    new ActionButton("native.auth.sync.retry")
                    {
                        Title = text(NativeText.Retry), IsEnabled = !controller.IsBusy,
                        Action = controller.RetryReadiness,
                    },
                    new ActionButton("native.auth.sync.signout")
                    {
                        Title = text("Nav_Logout"), IsEnabled = !controller.IsBusy,
                        Action = controller.SignOut,
                    },
                ],
            });
        return new Form("native.auth.sync.screen") { BackgroundLight = NextRoles.Page, BackgroundDark = NextRoles.Page, RowBackgroundLight = NextRoles.Card, RowBackgroundDark = NextRoles.Card, Children = sections.ToArray() };
    }
}
