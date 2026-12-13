#if DEBUG
using Com.Ailoha.Android.Agent;
using Com.Ailoha.Android.Agent.Compose;

namespace SentenceStudio.Native.Android;

[global::Android.App.Application]
public sealed class DebugAgentApplication : global::Android.App.Application
{
    public DebugAgentApplication(IntPtr handle, global::Android.Runtime.JniHandleOwnership transfer)
        : base(handle, transfer)
    {
    }

    public override void OnCreate()
    {
        base.OnCreate();
        var options = new AilohaAgentOptions();
        // A fix session's copy runs beside the developer's Debug app on the same phone: its
        // agent takes a port of its own, the only one the phone relay forwards.
        if (AndroidServiceHost.IsSessionPackage(PackageName))
            options = options.Copy(AndroidServiceHost.SessionAilohaPort, options.BrokerPort,
                enableBrokerRegistration: false, options.EnableNetworkCapture, options.EnableLogCapture,
                options.EnableProfiler, options.EnableWebView, options.AppName);
        var port = AilohaAndroidAgent.Start(this, options);
        AilohaComposeAgent.Install();
        global::Android.Util.Log.Info("SentenceStudio.Native.Android", $"Debug inspection listening on {port}");
    }
}
#endif
