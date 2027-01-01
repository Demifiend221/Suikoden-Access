using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SuikodenAccess;

internal enum Cue { ControlBack, Wall, Person, Thing, Exit, InReach, Guide }

/// <summary>
/// The mod's own short sounds, generated in code and played through Windows'
/// waveOut. The game's audio is CRIWARE, so nothing here touches it. A few voices
/// are kept open so cues can overlap.
/// </summary>
internal static class Sounds
{
    private const int Rate = 44100, Voices = 4;
    private const int HdrSize = 48;                       // sizeof(WAVEHDR) on x64
    private const int OffLength = 8, OffFlags = 24;
    private const uint Done = 0x1, Mapper = 0xFFFFFFFF;

    /// <summary>0 to 1. Read when a sound is first made.</summary>
    public static double Volume = 0.35;

    private static readonly Dictionary<(Cue, int, int), (IntPtr data, int bytes)> _made = new();
    private static readonly IntPtr[] _device = new IntPtr[Voices];
    private static readonly IntPtr[] _header = new IntPtr[Voices];
    private static bool _open, _failed;
    private static int _next;

    /// <param name="cue">What to play.</param>
    /// <param name="side">-1 left, 0 centre, 1 right.</param>
    /// <param name="height">-1 lower, 0 normal, 1 higher in pitch.</param>
    public static void Play(Cue cue, int side = 0, int height = 0)
    {
        if (_failed || Volume <= 0) return;
        try
        {
            if (!Send(Make(cue, side, height)))
            {
                // The output device may have changed, such as headphones unplugged.
                Close();
                if (!Send(Make(cue, side, height)))
                    Plugin.Logger.LogWarning("[Sound] Windows did not accept the sound.");
            }
        }
        catch (Exception e)
        {
            _failed = true;
            Plugin.Logger.LogWarning($"[Sound] turned off for this session: {e.Message}");
        }
    }

    private static bool Send((IntPtr data, int bytes) sound)
    {
        if (!_open && !Open()) return false;

        int v = -1;
        for (int i = 0; i < Voices && v < 0; i++)
        {
            int c = (_next + i) % Voices;
            uint flags = (uint)Marshal.ReadInt32(_header[c], OffFlags);
            if (flags == 0 || (flags & Done) != 0) v = c;
        }
        if (v < 0) return true;                          // all busy: skip this one
        _next = (v + 1) % Voices;

        IntPtr h = _header[v];
        if (Marshal.ReadInt32(h, OffFlags) != 0) waveOutUnprepareHeader(_device[v], h, HdrSize);
        for (int i = 0; i < HdrSize; i += 8) Marshal.WriteInt64(h, i, 0);
        Marshal.WriteIntPtr(h, 0, sound.data);
        Marshal.WriteInt32(h, OffLength, sound.bytes);
        if (waveOutPrepareHeader(_device[v], h, HdrSize) != 0) return false;
        return waveOutWrite(_device[v], h, HdrSize) == 0;
    }

    private static bool Open()
    {
        var format = new WaveFormat
        {
            Tag = 1, Channels = 2, Rate = Rate, BytesPerSecond = Rate * 4, BlockAlign = 4, Bits = 16, Extra = 0,
        };
        for (int i = 0; i < Voices; i++)
        {
            if (waveOutOpen(out _device[i], Mapper, ref format, IntPtr.Zero, IntPtr.Zero, 0) != 0)
            {
                _device[i] = IntPtr.Zero;
                Close();
                return false;
            }
            _header[i] = Marshal.AllocHGlobal(HdrSize);
            for (int b = 0; b < HdrSize; b += 8) Marshal.WriteInt64(_header[i], b, 0);
        }
        return _open = true;
    }

    public static void Close()
    {
        for (int i = 0; i < Voices; i++)
        {
            if (_device[i] != IntPtr.Zero)
            {
                waveOutReset(_device[i]);
                if (_header[i] != IntPtr.Zero) waveOutUnprepareHeader(_device[i], _header[i], HdrSize);
                waveOutClose(_device[i]);
            }
            if (_header[i] != IntPtr.Zero) Marshal.FreeHGlobal(_header[i]);
            _device[i] = _header[i] = IntPtr.Zero;
        }
        _open = false;
    }

    // ── making the sounds ───────────────────────────────────────────────────

    private static (IntPtr data, int bytes) Make(Cue cue, int side, int height)
    {
        if (_made.TryGetValue((cue, side, height), out var ready)) return ready;
        short[] pcm = Render(cue, side, height, Volume);
        IntPtr p = Marshal.AllocHGlobal(pcm.Length * 2);  // kept for the session: playback reads it later
        Marshal.Copy(pcm, 0, p, pcm.Length);
        return _made[(cue, side, height)] = (p, pcm.Length * 2);
    }

    /// <summary>Interleaved stereo samples for one cue.</summary>
    private static short[] Render(Cue cue, int side, int height, double volume)
    {
        var mono = new List<double>();
        double shift = Math.Pow(2, height * 5 / 12.0);    // a fourth up or down
        switch (cue)
        {
            case Cue.ControlBack: Tone(mono, 659, 90); Tone(mono, 988, 90); break;     // rising pair
            case Cue.Wall:        Thud(mono, 110 * shift, 90); break;                  // dull knock
            case Cue.Person:      Tone(mono, 520, 45); Rest(mono, 35); Tone(mono, 520, 45); break;  // two soft taps
            case Cue.Thing:       Tone(mono, 1175, 110); break;                        // one bright ping
            case Cue.Exit:        Tone(mono, 740, 80); Tone(mono, 494, 110); break;    // falling pair
            case Cue.Guide:       Tone(mono, 700 * Math.Pow(2, height), 70); break;    // one octave up for north, down for south
            case Cue.InReach:     Tone(mono, 1568, 30); Rest(mono, 20); Tone(mono, 1568, 30); break; // quick double tick
        }

        // Keep a little in the far ear, so one-sided hearing still gets every cue.
        double left = side > 0 ? 0.15 : side < 0 ? 1 : 0.75, right = side < 0 ? 0.15 : side > 0 ? 1 : 0.75;
        var pcm = new short[mono.Count * 2];
        for (int i = 0; i < mono.Count; i++)
        {
            double s = Math.Clamp(mono[i], -1, 1) * volume * short.MaxValue;
            pcm[2 * i] = (short)(s * left);
            pcm[2 * i + 1] = (short)(s * right);
        }
        return pcm;
    }

    private static void Tone(List<double> to, double hz, int ms)
    {
        int n = Rate * ms / 1000;
        for (int i = 0; i < n; i++)
            to.Add(Math.Sin(2 * Math.PI * hz * i / Rate) * Math.Sin(Math.PI * i / n));
    }

    private static void Thud(List<double> to, double hz, int ms)
    {
        int n = Rate * ms / 1000;
        for (int i = 0; i < n; i++)
        {
            double fade = Math.Exp(-5.0 * i / n) * Math.Min(1, i / 60.0) * Math.Min(1, (n - i) / 60.0);
            double w = 2 * Math.PI * hz * i / Rate;
            // Overtones, so the knock is still heard on small laptop speakers.
            to.Add((Math.Sin(w) + 0.6 * Math.Sin(2 * w) + 0.35 * Math.Sin(3.7 * w)) * fade);
        }
    }

    private static void Rest(List<double> to, int ms)
    {
        for (int i = 0; i < Rate * ms / 1000; i++) to.Add(0);
    }

    // ── winmm ───────────────────────────────────────────────────────────────

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        public ushort Tag, Channels;
        public uint Rate, BytesPerSecond;
        public ushort BlockAlign, Bits, Extra;
    }

    [DllImport("winmm.dll")] private static extern int waveOutOpen(out IntPtr device, uint id, ref WaveFormat format, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] private static extern int waveOutPrepareHeader(IntPtr device, IntPtr header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutUnprepareHeader(IntPtr device, IntPtr header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutWrite(IntPtr device, IntPtr header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutReset(IntPtr device);
    [DllImport("winmm.dll")] private static extern int waveOutClose(IntPtr device);
}
