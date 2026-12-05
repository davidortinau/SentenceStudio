using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Next;

/// <summary>Source AccountViews.Readiness: the profile sync wait, or its error with Retry and Sign Out.</summary>
internal sealed class ReadinessComponent(NextApplicationController controller) : Component
{
    protected override Element Body()
    {
        var text = NextApplicationController.Text;
        var style = controller.Style;
        var busy = controller.IsBusy;
        var sections = new List<Element>
        {
            AccountParts.Header(style, "native.auth", text("MainLayout_SyncingProfile")),
        };
        if (controller.Auth.Phase == NativePhase.Loading)
            sections.Add(new Section("native.auth.sync.loading")
            {
                Children = [new Surface("native.auth.sync.loading.content")
                {
                    Spacing = SourceUiLayout.ItemGap,
                    Alignment = "center",
                    FlexibleWidth = true,
                    FrameAlignment = "center",
                    Children =
                    [
                        new Progress("native.auth.sync.progress")
                        {
                            Title = text("MainLayout_Syncing"),
                            TintLight = NextRoles.Primary,
                            TintDark = NextRoles.Primary,
                        },
                        style.Text("native.auth.sync.description",
                            $"{text("MainLayout_SyncingDescription")}\n{text("MainLayout_ThisMayTakeAMoment")}",
                            SourceTextRole.Body2, NextTextTone.Secondary),
                    ],
                }],
            });
        else
        {
            sections.Add(new Section("native.auth.sync.notices")
            {
                Children = [style.InlineMessage(NativeAccess.AuthError,
                    text(controller.Auth.ErrorKey ?? NativeText.ConnectionError), NativeMessageKind.Error, text)],
            });
            sections.Add(new Section("native.auth.sync.retry.section")
            {
                // Source SubmitRow: the prominent action centred on the page, no row behind it.
                Children = [NextStyle.CenteredRow("native.auth.sync.retry.row", new ActionButton("native.auth.sync.retry")
                {
                    Title = text(NativeText.Retry),
                    Style = "borderedProminent",
                    IsEnabled = !busy,
                    Action = controller.RetryReadiness,
                })],
            });
            sections.Add(new Section("native.auth.sync.signout.section")
            {
                Children = [new ActionButton("native.auth.sync.signout")
                {
                    Title = text("Nav_Logout"),
                    IsEnabled = !busy,
                    Action = controller.SignOut,
                }],
            });
        }
        return new Form("native.auth.sync.screen") { BackgroundLight = NextRoles.Page, BackgroundDark = NextRoles.Page, RowBackgroundLight = NextRoles.Card, RowBackgroundDark = NextRoles.Card, Children = sections.ToArray() };
    }
}
