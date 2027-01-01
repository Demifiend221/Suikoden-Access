using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SuikodenAccess;

/// <summary>The next leg of the way to the selected target.</summary>
internal struct Leg
{
    public string Id, Name;
    public int Dx, Dy, Steps;                            // the next step's direction; 0 steps = there
    public bool Blocked;                                 // no way there
}

/// <summary>
/// Two helpers on top of the target list, the same in both games:
///   the guiding sound  ticks from the side the next step of the route goes to, higher for north
///                      and lower for south, faster as the target comes closer. The player walks.
///   the map tour       walks from one person or thing to the next by itself. Off unless allowed
///                      in the settings file.
/// </summary>
internal static class Guide
{
    public static ConfigEntry<bool> TourAllowed;

    private const float RouteSeconds = 0.4f, LookSeconds = 3f;

    private static bool _broken;
    private static string _map;

    public static void Tick()
    {
        if (_broken) return;
        try { Step(); }
        catch (Exception e)
        {
            _broken = true;
            Plugin.Logger.LogWarning($"[Guide] turned off for this session: {e}");
        }
    }

    private static void Step()
    {
        var kb = Keyboard.current;
        if (kb == null || Gsd1TextInput.IsOpen || Gsd2Army.Active || Gsd1Army.Active) return;
        bool first = Gsd1Nav.Live;
        bool live = (first || NavProbe.Live) && ControlCue.HasControl;

        if (HotKey.Pressed(kb, Key.Y)) ToggleSound(live);
        if (HotKey.Pressed(kb, Key.E)) ToggleTour(live);
        if (!live || !_on && !_touring) return;

        string map = first ? "1:" + Gsd1Names.MapKey(Gsd1Nav.Village) : "2:" + Gsd2Walk.CurrentMapKey;
        if (map != _map)
        {
            _map = map;
            _leg = default;
            if (_touring) EndTour("Exploring stopped, this is another place");
            // The next story step goes on through the next map; anything else was left behind.
            if (_on && _target != null && !_target.StartsWith("story:", StringComparison.Ordinal)) { _on = false; Speech.Speak("Guiding sound off", false); }
        }
        if (_touring) Tour(kb, first);
        if (_on) Sound(first);
    }

    // ── the guiding sound ───────────────────────────────────────────────────

    private static bool _on;
    private static string _target;
    private static Leg _leg;
    private static (int, int, int, int) _at;
    private static float _nextRoute, _nextTick;

    private static void ToggleSound(bool live)
    {
        if (!_on && !live) { Speech.Speak("Not while you cannot walk"); return; }
        _on = !_on;
        _target = null;
        _nextRoute = _nextTick = 0f;
        _map = null;
        if (!_on) Speech.Speak("Guiding sound off");
    }

    private static void Sound(bool first)
    {
        float now = Time.realtimeSinceStartup;
        if (now >= _nextRoute)
        {
            _nextRoute = now + RouteSeconds;
            var place = first ? Gsd1Path.Place() : Gsd2Path.Place();
            // People move, so the route is looked up again now and then while standing still.
            if (place != _at || _target == null || now >= _staleAt)
            {
                _at = place;
                _staleAt = now + 2f;
                if (!(first ? Gsd1Path.Lead(out _leg) : Gsd2Path.Lead(out _leg)))
                {
                    _on = false;
                    Speech.Speak("No target selected");
                    return;
                }
                if (_leg.Id != _target)
                {
                    bool quiet = _target != null;        // J and L have just said the name
                    _target = _leg.Id;
                    if (!quiet) Speech.Speak($"Guiding sound to {_leg.Name}");
                }
                if (_leg.Blocked) { _on = false; Speech.Speak($"No path to {_leg.Name}. Guiding sound off"); return; }
                if (_leg.Steps == 0) { _on = false; Speech.Speak($"Arrived at {_leg.Name}"); return; }
            }
        }
        if (now < _nextTick || _leg.Steps == 0) return;
        _nextTick = now + Math.Clamp(0.2f + 0.05f * _leg.Steps, 0.25f, 0.9f);
        Sounds.Play(Cue.Guide, _leg.Dx, -_leg.Dy);
    }

    private static float _staleAt;

    // ── the map tour ────────────────────────────────────────────────────────

    private static bool _touring, _wasWalking;
    private static string _going;
    private static float _goOnAt;
    private static int _unreached;
    private static readonly Dictionary<string, HashSet<string>> _visited = new();

    private static void ToggleTour(bool live)
    {
        if (_touring)
        {
            Gsd1Path.HaltWalk();
            Gsd2Path.HaltWalk();
            EndTour("Exploring stopped");
            return;
        }
        if (!TourAllowed.Value) { Speech.Speak("Exploring by itself is turned off in the settings file"); return; }
        if (!Gsd1Path.AutoWalkEnabled) { Speech.Speak("Auto-walk is turned off in the settings file"); return; }
        if (!live) { Speech.Speak("Not while you cannot walk"); return; }
        _touring = true;
        _wasWalking = false;
        _going = null;
        _unreached = 0;
        _goOnAt = 0f;
        _map = (Gsd1Nav.Live ? "1:" + Gsd1Names.MapKey(Gsd1Nav.Village) : "2:" + Gsd2Walk.CurrentMapKey);
        Speech.Speak("Exploring this place");
    }

    private static void EndTour(string say)
    {
        _touring = false;
        Speech.Speak(say, false);
    }

    private static void Tour(Keyboard kb, bool first)
    {
        float now = Time.realtimeSinceStartup;
        if (Gsd1Path.PlayerIsSteering(kb)) { EndTour("Exploring stopped"); return; }
        if (first ? Gsd1Path.Walking : Gsd2Path.Walking) { _wasWalking = true; return; }
        if (!_visited.TryGetValue(_map, out var seen)) _visited[_map] = seen = new HashSet<string>();
        if (_wasWalking)
        {
            // Time to press the confirm key. A conversation holds the tour until it is over.
            _wasWalking = false;
            if (_going != null) seen.Add(_going);
            _goOnAt = now + LookSeconds;
            return;
        }
        if (now < _goOnAt) return;

        var spots = new List<Spot>();
        if (first) Gsd1Path.CollectSpots(spots); else Gsd2Path.CollectSpots(spots);
        var place = first ? Gsd1Path.Place() : Gsd2Path.Place();
        int exits = spots.Count(s => s.Kind == Cue.Exit);
        var next = spots.Where(s => s.Kind != Cue.Exit && !seen.Contains(s.Id) && !s.Id.StartsWith("story:", StringComparison.Ordinal))
                        .OrderBy(s => s.Cells.Min(c => Math.Abs(c.X - place.X) + Math.Abs(c.Y - place.Y))).FirstOrDefault();
        if (next == null)
        {
            string rest = _unreached == 0 ? "" : $" {_unreached} could not be reached.";
            EndTour($"Everything here has been visited.{rest} {(exits == 1 ? "1 exit" : exits + " exits")}");
            return;
        }
        _going = next.Id;
        if (first ? Gsd1Path.WalkTo(next.Id) : Gsd2Path.WalkTo(next.Id)) { _wasWalking = true; return; }
        seen.Add(next.Id);                               // the next one on the following frame
        _unreached++;
    }
}
