using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace SuikodenAccess;

/// <summary>P/Invoke surface for prism.dll (v0.18.x C API: cdecl, UTF-8 strings).</summary>
internal static class PrismNative
{
    private const string Dll = "prism";
    private const CallingConvention Cc = CallingConvention.Cdecl;

    public const int Ok = 0;
    public const ulong SupportsSpeak = 1UL << 2;
    public const ulong SupportsOutput = 1UL << 5;
    public const ulong IsScreenReader = 1UL << 56;

    // NULL config is accepted and means "defaults".
    [DllImport(Dll, CallingConvention = Cc)] public static extern IntPtr prism_init(IntPtr config);
    [DllImport(Dll, CallingConvention = Cc)] public static extern void prism_shutdown(IntPtr context);
    [DllImport(Dll, CallingConvention = Cc)] public static extern IntPtr prism_registry_create_best(IntPtr context);
    [DllImport(Dll, CallingConvention = Cc)] public static extern void prism_backend_free(IntPtr backend);
    [DllImport(Dll, CallingConvention = Cc)] private static extern IntPtr prism_backend_name(IntPtr backend);
    [DllImport(Dll, CallingConvention = Cc)] public static extern ulong prism_backend_get_features(IntPtr backend);
    [DllImport(Dll, CallingConvention = Cc)] public static extern int prism_backend_stop(IntPtr backend);
    [DllImport(Dll, CallingConvention = Cc)] private static extern IntPtr prism_error_string(int error);

    [DllImport(Dll, CallingConvention = Cc)]
    public static extern int prism_backend_speak(IntPtr backend,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string text, [MarshalAs(UnmanagedType.I1)] bool interrupt);

    // "Output" is speech plus braille where the backend supports both.
    [DllImport(Dll, CallingConvention = Cc)]
    public static extern int prism_backend_output(IntPtr backend,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string text, [MarshalAs(UnmanagedType.I1)] bool interrupt);

    public static string BackendName(IntPtr backend) =>
        Marshal.PtrToStringUTF8(prism_backend_name(backend)) ?? "unknown";

    public static string ErrorText(int error) =>
        Marshal.PtrToStringUTF8(prism_error_string(error)) ?? error.ToString();

    /// <summary>Load prism.dll from the plugin's own folder, whatever the working directory is.</summary>
    public static void InstallResolver() =>
        NativeLibrary.SetDllImportResolver(typeof(PrismNative).Assembly, Resolve);

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? path)
    {
        if (name != Dll) return IntPtr.Zero;
        var file = Path.Combine(Path.GetDirectoryName(assembly.Location) ?? AppContext.BaseDirectory, "prism.dll");
        return NativeLibrary.TryLoad(file, out var handle) ? handle : IntPtr.Zero;
    }
}
