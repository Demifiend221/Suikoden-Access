using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SuikodenAccess;

/// <summary>Something worth walking to, in either game.</summary>
internal sealed class Spot
{
    public string Id, Name;
    public Cue Kind;                                     // Person, Thing or Exit
    public List<(int X, int Y)> Cells = new();
}

/// <summary>
/// Sounds for exploring on foot, the same in both games:
///   wall      a direction is held but the player is not moving
///   nearby    a person, thing or exit comes within a few steps (once per approach)
///   in reach  the player faces a person or thing closely enough to press confirm
/// Left and right come from that side; north is higher in pitch and south lower.
/// F3 turns all of it on or off, and I says what is nearby.
/// </summary>
internal static class Explore
{
    private const int NearSteps = 5, FarSteps = 7;       // enter and leave, apart so it cannot flutter
    private const float ScanSeconds = 0.25f, BumpRepeat = 0.5f;

    public static ConfigEntry<bool> On, Walls, Nearby;

    private static readonly List<Spot> _spots = new();
    private static readonly HashSet<string> _near = new();
    private static string _map, _reachId;
    private static float _nextScan, _stillSince, _nextBump;
    private static (int, int, int, int) _lastPlace;
    private static int _facing = -1;                     // 0 north, 1 east, 2 south, 3 west
    private static bool _broken;

    private static readonly int[] DX = { 0, 1, 0, -1 }, DY = { -1, 0, 1, 0 };

    public static void Tick()
    {
        if (_broken) return;
        try { Step(); }
        catch (Exception e)
        {
            _broken = true;
            Plugin.Logger.LogWarning($"[Explore] turned off for this session: {e}");
        }
    }

    private static void Step()
    {
        var kb = Keyboard.current;
        if (kb == null || Gsd1TextInput.IsOpen || Gsd2Army.Active || Gsd1Army.Active) return;
        if (kb.f3Key.wasPressedThisFrame)
        {
            On.Value = !On.Value;                        // saved to the settings file
            Speech.Speak(On.Value ? "Exploration sounds on" : "Exploration sounds off");
        }
        if (!ControlCue.HasControl) { _stillSince = 0f; return; }

        bool first = Gsd1Nav.Live;
        if (!first && !NavProbe.Live) return;
        var place = first ? Gsd1Path.Place() : Gsd2Path.Place();
        string map = first ? "1:" + Gsd1Names.MapKey(Gsd1Nav.Village) : "2:" + Gsd2Walk.CurrentMapKey;
        if (map != _map) { _map = map; _near.Clear(); _spots.Clear(); _reachId = null; _nextScan = 0f; }

        bool asked = kb.iKey.wasPressedThisFrame;
        if (!On.Value && !asked) return;

        float now = Time.realtimeSinceStartup;
        if (now >= _nextScan || asked)
        {
            _nextScan = now + ScanSeconds;
            _spots.Clear();
            if (first) Gsd1Path.CollectSpots(_spots); else Gsd2Path.CollectSpots(_spots);
        }
        if (asked) { SayNearby(place.X, place.Y); if (!On.Value) return; }

        if (!first && Gsd2Path.Walking) { _facing = Gsd2Path.WalkDirection; _stillSince = 0f; return; }
        if (first && Gsd1Path.Walking) { _facing = Gsd1Path.WalkDirection; _stillSince = 0f; return; }

        int held = HeldDirection();
        bool turned = held >= 0 && held != _facing;
        if (held >= 0) _facing = held;

        if (place != _lastPlace || held < 0 || turned || _stillSince == 0f)
        { _lastPlace = place; _stillSince = now; }

        Spot reach = InReach(place.X, place.Y, 2);
        bool bumped = held >= 0 && now - _stillSince >= (first ? 0.15f : 0.3f);
        // Somebody behind a counter answers from a step further away.
        if (bumped && reach == null) reach = InReach(place.X, place.Y, 3);

        if (Nearby.Value)
        {
            if (reach != null && reach.Id != _reachId) Sounds.Play(Cue.InReach, Side(_facing));
            _reachId = reach?.Id;
            Approach(place.X, place.Y);
        }

        if (Walls.Value && bumped && now >= _nextBump)
        {
            _nextBump = now + BumpRepeat;
            if (reach == null) Sounds.Play(Cue.Wall, Side(held), held == 0 ? 1 : held == 2 ? -1 : 0);
        }
    }

    /// <summary>One sound per scan, nearest first: walking into a crowd gives a
    /// short series, not a burst.</summary>
    private static void Approach(int x, int y)
    {
        Spot closest = null;
        int best = NearSteps + 1;
        foreach (var s in _spots)
        {
            int d = Steps(s, x, y, out _, out _);
            if (d > FarSteps) _near.Remove(s.Id);
            else if (d < best && !_near.Contains(s.Id)) { best = d; closest = s; }
        }
        if (closest == null || Time.realtimeSinceStartup < _nextApproach) return;
        _nextApproach = Time.realtimeSinceStartup + ScanSeconds;
        _near.Add(closest.Id);
        Steps(closest, x, y, out int dx, out _);
        Sounds.Play(closest.Kind, Math.Abs(dx) <= 1 ? 0 : Math.Sign(dx));
        Plugin.Logger.LogInfo($"[Explore] near {closest.Name}, {best}");
    }

    private static float _nextApproach;

    private static Spot InReach(int x, int y, int depth)
    {
        if (_facing < 0) return null;
        Spot found = null;
        int best = int.MaxValue;
        foreach (var s in _spots)
        {
            if (s.Kind == Cue.Exit) continue;            // walked into, not talked to
            foreach (var (cx, cy) in s.Cells)
            {
                int dx = cx - x, dy = cy - y;
                int ahead = dx * DX[_facing] + dy * DY[_facing];
                int aside = Math.Abs(dx * DY[_facing]) + Math.Abs(dy * DX[_facing]);
                if (ahead < 0 || ahead > depth || aside > 1 || ahead + aside >= best) continue;
                best = ahead + aside;
                found = s;
            }
        }
        return found;
    }

    private static void SayNearby(int x, int y)
    {
        var said = new List<string>();
        foreach (var s in _spots.OrderBy(s => Steps(s, x, y, out _, out _)).Take(5))
        {
            if (Steps(s, x, y, out int dx, out int dy) > 12) break;
            var where = new List<string>();
            if (dy != 0) where.Add($"{(dy < 0 ? "north" : "south")} {Math.Abs(dy)}");
            if (dx != 0) where.Add($"{(dx > 0 ? "east" : "west")} {Math.Abs(dx)}");
            said.Add($"{s.Name}, {(where.Count == 0 ? "here" : string.Join(" ", where))}");
        }
        Speech.Speak(said.Count == 0 ? "Nothing nearby" : string.Join(". ", said));
    }

    /// <summary>Distance to a spot's closest cell, and the way there.</summary>
    private static int Steps(Spot s, int x, int y, out int dx, out int dy)
    {
        int best = int.MaxValue;
        dx = dy = 0;
        foreach (var (cx, cy) in s.Cells)
        {
            int d = Math.Max(Math.Abs(cx - x), Math.Abs(cy - y));
            if (d < best) { best = d; dx = cx - x; dy = cy - y; }
        }
        return best;
    }

    private static int Side(int direction) => direction == 1 ? 1 : direction == 3 ? -1 : 0;

    // Asked of the game rather than the keyboard, so rebound keys and controllers count.
    private static int HeldDirection()
    {
        if (GRInputManager.IsPress(GRInputManager.Type.Up)) return 0;
        if (GRInputManager.IsPress(GRInputManager.Type.Down)) return 2;
        if (GRInputManager.IsPress(GRInputManager.Type.Right)) return 1;
        if (GRInputManager.IsPress(GRInputManager.Type.Left)) return 3;
        return -1;
    }

    // ── one-time note of the game's own keys, to avoid clashes ──────────────
    private static bool _keysLogged;

    public static void LogGameKeys()
    {
        if (_keysLogged) return;
        try
        {
            var map = GRInputManager.baseKeyMap;
            if (map == null || map.Count == 0) return;
            _keysLogged = true;
            var said = new List<string>();
            foreach (var pair in map)
                said.Add($"{pair.Key}={string.Join("|", (string[])pair.Value)}");
            Plugin.Logger.LogInfo("[Keys] " + string.Join("; ", said));
        }
        catch (Exception e) { _keysLogged = true; Plugin.Logger.LogInfo($"[Keys] not readable: {e.Message}"); }
    }
}
