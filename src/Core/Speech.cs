using System;

namespace SuikodenAccess;

/// <summary>
/// The mod's single speech outlet, backed by Prism. Prism picks the running screen
/// reader, or a system voice when there is none. Call from the main thread.
/// Speak never throws; if Prism is unusable, lines go to the log instead.
/// </summary>
internal static class Speech
{
    private const long RetryMs = 5000;

    private static IntPtr _context, _backend;
    private static ulong _features;
    private static long _lastBackendAttempt;
    private static bool _dead;            // prism.dll missing or unusable: log only

    private static string _lastText;
    private static long _lastAt;

    /// <summary>An identical line repeated within this many milliseconds is dropped.</summary>
    public static int DuplicateWindowMs = 100;
    public static bool LogSpeech;

    public static string BackendName { get; private set; } = "none";

    public static void Initialize()
    {
        try
        {
            PrismNative.InstallResolver();
            _context = PrismNative.prism_init(IntPtr.Zero);
            if (_context == IntPtr.Zero) { Disable("prism_init returned null"); return; }
            AcquireBackend();
        }
        catch (Exception e) { Disable(e.Message); }
    }

    public static void Shutdown()
    {
        if (_dead) return;
        try
        {
            FreeBackend();
            if (_context != IntPtr.Zero) PrismNative.prism_shutdown(_context);
        }
        catch (Exception e) { Plugin.Logger?.LogWarning($"[Speech] shutdown: {e.Message}"); }
        _context = IntPtr.Zero;
        _dead = true;
    }

    /// <summary>Speak text. interrupt: true cuts off current speech, false queues behind it.
    /// While a scene is being described, lines that come by themselves queue instead.</summary>
    public static void Speak(string text, bool interrupt = true) => SpeakAsIs(Short ? Shorten(text) : text, interrupt && !SceneNarrator.Guarded && !Unheard);

    private static bool _unheard;

    /// <summary>An outcome: who hit whom, who fell, what was won. It queues, and what the game shows
    /// next by itself, such as the command menu of the next round, waits behind it. Only a press
    /// of the player may cut it off.</summary>
    public static void Tell(string text)
    {
        _unheard = true;
        Speak(text, false);
    }

    private static bool Unheard { get { if (_unheard && Pressed) _unheard = false; return _unheard; } }

    /// <summary>Every frame, so that no press is missed.</summary>
    public static void Tick() => _ = Unheard;

    /// <summary>The player has just pressed something.</summary>
    public static bool Pressed
    {
        get
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null && kb.anyKey.wasPressedThisFrame) return true;
            var pad = UnityEngine.InputSystem.Gamepad.current;
            return pad != null && (pad.buttonSouth.wasPressedThisFrame || pad.buttonEast.wasPressedThisFrame ||
                                   pad.buttonWest.wasPressedThisFrame || pad.buttonNorth.wasPressedThisFrame ||
                                   pad.startButton.wasPressedThisFrame || pad.dpad.up.wasPressedThisFrame || pad.dpad.down.wasPressedThisFrame ||
                                   pad.dpad.left.wasPressedThisFrame || pad.dpad.right.wasPressedThisFrame ||
                                   pad.leftStick.up.wasPressedThisFrame || pad.leftStick.down.wasPressedThisFrame ||
                                   pad.leftStick.left.wasPressedThisFrame || pad.leftStick.right.wasPressedThisFrame);
        }
    }

    /// <summary>Fewer words: no list positions, and menus do not explain the entry you are on.</summary>
    public static bool Short;

    // ", 3 of 12" at the end. Not "HP 3 of 12", nor "level 1, 0 of 2", which are about somebody.
    private static readonly System.Text.RegularExpressions.Regex Position = new(@"(?<!level \d+)[,.] \d+ of \d+$");

    private static string Shorten(string text) => text == null ? null : Position.Replace(text, "");

    public static void SpeakAsIs(string text, bool interrupt)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        // An embedded NUL would silently truncate the C string.
        text = text.Replace("\0", "").Trim();

        long now = Environment.TickCount64;
        if (text == _lastText && now - _lastAt < DuplicateWindowMs) return;
        _lastText = text;
        _lastAt = now;

        if (LogSpeech) Plugin.Logger?.LogInfo($"[Speech] {(interrupt ? "now" : "queued")}: {text}");
        if (_dead) { LogUnspoken(text); return; }

        try
        {
            // On a system voice or nothing, look again now and then: a screen
            // reader may have been started since.
            bool screenReader = _backend != IntPtr.Zero && (_features & PrismNative.IsScreenReader) != 0;
            if (!screenReader && now - _lastBackendAttempt >= RetryMs) AcquireBackend();

            if (TrySend(text, interrupt)) return;

            // The screen reader may have been closed or restarted: pick again, once.
            if (now - _lastBackendAttempt >= RetryMs || _backend != IntPtr.Zero)
            {
                AcquireBackend();
                if (TrySend(text, interrupt)) return;
            }
            LogUnspoken(text);
        }
        catch (Exception e) { Disable(e.Message); LogUnspoken(text); }
    }

    public static void Stop()
    {
        if (_dead || _backend == IntPtr.Zero) return;
        try { PrismNative.prism_backend_stop(_backend); }
        catch (Exception e) { Plugin.Logger?.LogWarning($"[Speech] stop: {e.Message}"); }
    }

    private static bool TrySend(string text, bool interrupt)
    {
        if (_backend == IntPtr.Zero) return false;
        int error = (_features & PrismNative.SupportsOutput) != 0
            ? PrismNative.prism_backend_output(_backend, text, interrupt)
            : PrismNative.prism_backend_speak(_backend, text, interrupt);
        if (error == PrismNative.Ok) return true;
        Plugin.Logger?.LogWarning($"[Speech] {BackendName}: {PrismNative.ErrorText(error)}");
        return false;
    }

    private static void AcquireBackend()
    {
        _lastBackendAttempt = Environment.TickCount64;
        // Create before freeing, so a failed attempt keeps the voice we have.
        var fresh = PrismNative.prism_registry_create_best(_context);
        if (fresh == IntPtr.Zero)
        {
            Plugin.Logger?.LogWarning("[Speech] Prism found no usable speech backend.");
            return;
        }
        FreeBackend();
        _backend = fresh;
        _features = PrismNative.prism_backend_get_features(fresh);
        var name = PrismNative.BackendName(fresh);
        if (name != BackendName) Plugin.Logger?.LogInfo($"[Speech] Prism backend: {name}");
        BackendName = name;
    }

    private static void FreeBackend()
    {
        if (_backend != IntPtr.Zero) PrismNative.prism_backend_free(_backend);
        _backend = IntPtr.Zero;
    }

    private static void Disable(string why)
    {
        _dead = true;
        Plugin.Logger?.LogError($"[Speech] Prism unavailable, speech goes to the log only: {why}");
    }

    private static void LogUnspoken(string text)
    {
        if (!LogSpeech) Plugin.Logger?.LogInfo($"[Speech] unspoken: {text}");
    }
}
