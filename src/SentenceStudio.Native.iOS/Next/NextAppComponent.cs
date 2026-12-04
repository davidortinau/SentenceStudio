using Microsoft.SwiftUI.Next.Elements;

namespace SentenceStudio.Native.iOS.Next;

internal sealed class NextAppComponent : Component, IDisposable
{
    private readonly NextApplicationController _controller;
    private readonly ReadinessComponent _readiness;

    internal NextAppComponent(NextApplicationController controller)
    {
        _controller = controller;
        _readiness = new ReadinessComponent(controller);
        controller.Changed += OnChanged;
    }

    protected override Element Body() => new VStack("native.app.root")
    {
        Children = _controller.IsLaunching
            ? [new Progress("native.app.loading")
            {
                Title = NextApplicationController.Text("Common_Loading")
            }]
            : IsWaitingForSync
                ? [new ComponentHost("native.auth.sync", _readiness)]
                : [new Form("native.app.runtime-blocked")
            {
                Children = [new Section("native.app.runtime-blocked.message")
                {
                    // The runtime owner is adding secure input and the adaptive shell.
                    Children = [new Text("native.app.runtime-blocked.status")
                    {
                        Value = NextApplicationController.Text(
                            _controller.Auth.ErrorKey ?? "NativeApp_NextRuntimePending")
                    }]
                }]
            }]
    };

    private bool IsWaitingForSync => _controller.Auth is
        { UserId: not null, Phase: NativePhase.Loading or NativePhase.PendingSync };

    private void OnChanged()
    {
        if (IsWaitingForSync)
            _readiness.Render("readiness");
        Render("application");
    }

    public void Dispose() => _controller.Changed -= OnChanged;
}
