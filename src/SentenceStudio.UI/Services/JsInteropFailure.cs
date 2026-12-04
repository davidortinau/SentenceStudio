using Microsoft.JSInterop;

namespace SentenceStudio.WebUI;

/// <summary>
/// The ways a best-effort JavaScript call (a module's teardown, a focus, localStorage) fails when
/// there is nothing to do about it: the circuit or page is gone, the call was cancelled, the
/// script threw, or JavaScript is not available yet (prerendering). Anything else is a fault and
/// is left to surface: <c>catch (Exception ex) when (JsInteropFailure.IsExpected(ex))</c>.
/// </summary>
public static class JsInteropFailure
{
    public static bool IsExpected(Exception exception) => exception is
        JSDisconnectedException or JSException or OperationCanceledException or ObjectDisposedException
        or InvalidOperationException;
}
