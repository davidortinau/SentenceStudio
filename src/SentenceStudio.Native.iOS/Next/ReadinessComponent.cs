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
                    FlexibleWidth = true,
                    FrameAlignment = "center",
                    Children =
                    [
                        // The 0.1.x IndeterminateProgress label is spoken, not drawn (refiso y-2 tree).
                        new Progress("native.auth.sync.progress")
                        {
                            Title = string.Empty,
                            AccessibilityText = text("MainLayout_Syncing"),
                            TintLight = AppColors.PrimaryText.Light,
                            TintDark = AppColors.PrimaryText.Dark,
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
                    text(controller.Auth.ErrorKey ?? NativeText.ConnectionError), NativeMessageKind.Error, text,
                    compact: true)],
            });
            sections.Add(new Section("native.auth.sync.retry.section")
            {
                // Source SubmitRow: the prominent action centred on the page, no row behind it.
                Children = [NextStyle.CenteredRow("native.auth.sync.retry.row", NextStyle.Prominent("native.auth.sync.retry",
                    text(NativeText.Retry), !busy, controller.RetryReadiness))],
            });
            sections.Add(new Section("native.auth.sync.signout.section")
            {
                Children = [new ActionButton("native.auth.sync.signout")
                {
                    TintLight = AppColors.PrimaryText.Light,
                    TintDark = AppColors.PrimaryText.Dark,
                    ForegroundLight = AppColors.PrimaryText.Light,
                    ForegroundDark = AppColors.PrimaryText.Dark,
                    Title = text("Nav_Logout"),
                    IsEnabled = !busy,
                    Action = controller.SignOut,
                }],
            });
        }
        return new Form("native.auth.sync.screen") { BackgroundLight = AppColors.Page.Light, BackgroundDark = AppColors.Page.Dark, RowBackgroundLight = AppColors.Card.Light, RowBackgroundDark = AppColors.Card.Dark, Children = sections.ToArray() };
    }
}
