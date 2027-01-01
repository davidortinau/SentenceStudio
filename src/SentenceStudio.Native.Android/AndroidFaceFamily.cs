using System.Runtime.CompilerServices;
using Android.Graphics;
using Android.Runtime;
using Java.Lang.Reflect;
using AndroidApplication = Android.App.Application;
using ComposeFontFamily = AndroidX.Compose.FontFamily;
using FaceFile = Android.Graphics.Fonts.Font;
using FaceFiles = Android.Graphics.Fonts.FontFamily;
using FaceStyle = Android.Graphics.Fonts.FontStyle;
using JavaObject = Java.Lang.Object;

namespace SentenceStudio.Native.Android;

/// <summary>A font file of one weight, and the one that draws what it has no letters for.</summary>
internal sealed record AndroidFace(int Weight, int File, int Fallback);

/// <summary>
/// A Compose family whose faces each have a fallback of their own weight. Compose asks the next font of a family only for another
/// weight, never for a missing letter, so each face is one of Android's own typefaces with its fallback in it. Compose takes such
/// typefaces through its public <c>AndroidTypeface</c>; that has a name C# cannot implement, so it is a Java proxy
/// (kept from R8 in proguard-compose-jni.cfg).
/// </summary>
internal sealed class AndroidFaceFamily : JavaObject, IInvocationHandler
{
    private readonly AndroidFace[] _faces;
    private readonly Typeface?[] _made;

    private AndroidFaceFamily(AndroidFace[] faces) => (_faces, _made) = (faces, new Typeface?[faces.Length]);

    /// <param name="faces">From the lightest to the heaviest.</param>
    internal static ComposeFontFamily Of(params AndroidFace[] faces)
    {
        var typeface = Java.Lang.Class.ForName("androidx.compose.ui.text.platform.AndroidTypeface", false, AndroidApplication.Context.ClassLoader)!;
        using var proxy = Proxy.NewProxyInstance(typeface.ClassLoader, [typeface], new AndroidFaceFamily(faces))!;
        var family = JNIEnv.FindClass("androidx/compose/ui/text/font/LoadedFontFamily");
        try
        {
            var made = JNIEnv.NewObject(family, JNIEnv.GetMethodID(family, "<init>", "(Landroidx/compose/ui/text/font/Typeface;)V"), new JValue(proxy));
            return Wrapped(made, JniHandleOwnership.TransferLocalRef);
        }
        finally
        {
            JNIEnv.DeleteGlobalRef(family);
        }
    }

    // The facade wraps only the families it makes itself.
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern ComposeFontFamily Wrapped(IntPtr handle, JniHandleOwnership transfer);

    public JavaObject? Invoke(JavaObject? proxy, Method? method, JavaObject[]? args) => method?.Name switch
    {
        "hashCode" => Java.Lang.Integer.ValueOf(GetHashCode()),
        "equals" => Java.Lang.Boolean.ValueOf(proxy is not null && args is [{ } other] && JNIEnv.IsSameObject(proxy.Handle, other.Handle)),
        "toString" => new Java.Lang.String(nameof(AndroidFaceFamily)),
        // It belongs to no other family.
        "getFontFamily" => null,
        _ => OfWeight(args is [{ } weight, ..] ? weight.JavaCast<AndroidX.Compose.UI.Text.Font.FontWeight>()!.Weight : 400),
    };

    private Typeface OfWeight(int weight)
    {
        var at = System.Array.FindIndex(_faces, face => face.Weight >= weight);
        if (at < 0)
            at = _faces.Length - 1;
        return _made[at] ??= Make(_faces[at]);
    }

    private static Typeface Make(AndroidFace face)
    {
        FaceFiles File(int id) => new FaceFiles.Builder(new FaceFile.Builder(AndroidApplication.Context.Resources!, id).SetWeight(face.Weight)!.Build()).Build();
        return new Typeface.CustomFallbackBuilder(File(face.File))
            .AddCustomFallback(File(face.Fallback))!
            // Its own weight, or Android would thicken it or look for another.
            .SetStyle(new FaceStyle(face.Weight, global::Android.Graphics.Fonts.FontSlant.Upright))!
            .SetSystemFallback("sans-serif")!
            .Build()!;
    }
}
