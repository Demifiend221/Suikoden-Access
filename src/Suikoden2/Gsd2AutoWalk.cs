using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SuikodenAccess;

/// <summary>
/// Auto-walk for Suikoden II (Shift+P), the counterpart of Gsd1AutoWalk. It holds
/// the direction the route needs, as if the player were pressing it, so the game's
/// own collision and events stay in charge. Any movement key, a menu, dialogue or a
/// map change ends it. Walking here is 8-way, and exits are walked through.
///
/// The direction is pressed through GRInputManager.IsPress, the remaster's own input,
/// which was seen to move the player in play.
/// </summary>
internal static partial class Gsd2Path
{
    private const float StuckSeconds = 0.7f, FaceSeconds = 0.3f, ThroughSeconds = 2.5f;
    private const int MaxStuck = 5, MaxReroutes = 60, MaxChases = 3;

    private static bool _walking, _walkHooksTried, _walkHooksOk, _moved;
    private static Target _walkTarget;
    private static List<Node> _walkPath;
    private static string _walkMap;
    private static int _walkDir = -1;                    // index into DX/DY; -1 presses nothing
    private static float _walkTickAt = -1f, _movedAt, _faceUntil = -1f, _throughUntil = -1f;
    private static (int X, int Y, int, int) _at;
    private static int _stuck, _reroutes, _chases;

    /// <summary>Extra cells to route around, learned by bumping into them.</summary>
    private static readonly HashSet<int> _avoid = new HashSet<int>();
    private static readonly SlipGuard _slip = new();
    private const float PushSeconds = 2.5f;
    private static float _pushUntil = -1f;
    private static (int X, int Y) _pushFrom;

    internal static bool Walking => _walking;

    /// <summary>0 north, 1 east, 2 south, 3 west, or -1. A diagonal counts as its side.</summary>
    internal static int WalkDirection => _walkDir < 0 ? -1 : DX[_walkDir] > 0 ? 1 : DX[_walkDir] < 0 ? 3 : DY[_walkDir] < 0 ? 0 : 2;

    // NewEventPlayerMove stops in menus but keeps running in scenes, so both are asked.
    private static bool FieldIsLive() => NavProbe.Live && !NavProbe.SceneRunning && Time.realtimeSinceStartup - NavProbe.CapturedAt < 0.4f;

    private static void ToggleWalk(object ec)
    {
        if (_walking) { StopWalk("Stopped", "toggled off"); return; }
        if (!Gsd1Path.AutoWalkEnabled) { Narration.Label("Auto-walk is turned off in the settings file"); return; }
        if (_index < 0 || _index >= _targets.Count) { Narration.Label("No target selected"); return; }
        if (!FieldIsLive()) { Narration.Label("Cannot walk right now"); return; }
        if (!EnsureWalkHooks()) { Narration.Label("Auto-walk is not available"); return; }

        var t = _targets[_index];
        _avoid.Clear();
        var path = Route(ec, t, true);
        if (path == null) { SayNoPath(t); return; }

        _walkTarget = t;
        _walkPath = path;
        _walkMap = Gsd2Walk.CurrentMapKey;
        _stuck = _reroutes = _chases = 0;
        _faceUntil = _throughUntil = -1f;
        _walkDir = -1;
        _movedAt = Time.realtimeSinceStartup;
        _at = Place();
        _walking = true;
        _moved = false;
        Plugin.Logger.LogInfo($"[Walk2] start: {t.Name} ({t.X},{t.Y}) from ({_at.X},{_at.Y}) on {_walkMap}, " +
                              $"{path.Count - 1} steps: {Describe(path)}");
        Narration.Label(path.Count < 2 && t.Exit != null ? $"Going through {t.Name}"
                                                         : $"Walking to {t.Name}, {path.Count - 1} steps");
    }

    private static void StopWalk(string say, string why)
    {
        _walking = false;
        _walkDir = -1;
        _faceUntil = _throughUntil = -1f;
        _pushUntil = -1f;
        _avoid.Clear();
        _slip.Clear();
        Plugin.Logger.LogInfo($"[Walk2] stop: {why}; at ({_at.X},{_at.Y}), stuck {_stuck}, reroutes {_reroutes}");
        if (say != null) Narration.Label(say);
    }

    private static void WalkTick(object ec, Keyboard kb)
    {
        if (!_walking) return;
        float now = Time.realtimeSinceStartup;
        _walkTickAt = now;

        if (Gsd2Walk.CurrentMapKey != _walkMap) { StopWalk(null, "map changed"); return; }
        if (!FieldIsLive()) { StopWalk(null, "player lost control (menu, dialogue, event or exit)"); return; }
        if (Gsd1Path.PlayerIsSteering(kb)) { StopWalk("Stopped", "manual input"); return; }

        if (_faceUntil > 0f)
        {
            if (now >= _faceUntil) FinishWalk();
            return;
        }

        var place = Place();
        if (place != _at)
        {
            _at = place;
            _movedAt = now;
            _moved = true;
        }

        if (_throughUntil > 0f)
        {
            // The game takes over as soon as the exit works, so this means it did not.
            if (now >= _throughUntil)
                StopWalk(_walkTarget.Zone ? $"Arrived at {_walkTarget.Name}" : $"At {_walkTarget.Name}, but it did not open", "exit did not trigger");
            return;
        }

        if (_slip.Check(_at.X, _at.Y) is { } wall)
        {
            _avoid.Add(Key(wall.X, wall.Y));
            Plugin.Logger.LogInfo($"[Walk2] pushed aside at ({wall.X},{wall.Y})");
            if (!Reroute(ec, "pushed aside")) return;
        }

        if (_pushUntil > 0f)
        {
            RefreshTargets(ec);
            var box = _targets.Find(t => t.Id == _walkTarget.Id);
            if (box == null) { StopWalk("The box is in place", "pushed"); return; }
            if ((box.X, box.Y) != _pushFrom) { _pushFrom = (box.X, box.Y); _pushUntil = now + PushSeconds; }
            else if (now >= _pushUntil) StopWalk($"The box does not move. {box.Name}, {BearingTo(box)}", "push had no effect");
            return;
        }

        int at = _walkPath.FindIndex(n => n.X == _at.X && n.Y == _at.Y);
        if (at < 0) at = Halfway();
        if (at < 0)
        {
            if (!Reroute(ec, "off the path")) return;
            at = 0;
        }
        if (at >= _walkPath.Count - 1) { Arrive(ec); return; }

        if (now - _movedAt > StuckSeconds)
        {
            _movedAt = now;
            if (_walkTarget.Exit == null && Gap(_walkTarget) <= 2) { Arrive(ec); return; }   // bumped into who we came for
            // A scene can hold the player still without taking control away.
            if (++_stuck >= 3 && !_moved) { StopWalk("Cannot walk right now", "never moved"); return; }
            if (_stuck > MaxStuck)
            {
                StopWalk($"Blocked. {_walkTarget.Name}, {BearingTo(_walkTarget)}", "stuck");
                return;
            }
            var next = _walkPath[at + 1];
            _avoid.Add(Key(next.X, next.Y));
            Plugin.Logger.LogInfo($"[Walk2] bumped at ({_at.X},{_at.Y}) going to ({next.X},{next.Y})");
            if (!Reroute(ec, "bumped")) return;
            at = 0;
            if (_walkPath.Count < 2) { Arrive(ec); return; }
        }

        _walkDir = WayTo(Math.Sign(_walkPath[at + 1].X - _at.X), Math.Sign(_walkPath[at + 1].Y - _at.Y));
        _slip.Aim(_at.X, _at.Y, _walkPath[at + 1].X, _walkPath[at + 1].Y);
    }

    // A slanting step passes through the cell beside or above the next one, on the world
    // map nearly every time. That is still on the way: the index of the step, or -1.
    private static int Halfway()
    {
        for (int i = 0; i + 1 < _walkPath.Count; i++)
        {
            var (a, b) = (_walkPath[i], _walkPath[i + 1]);
            if (a.X != b.X && a.Y != b.Y && ((_at.X == a.X && _at.Y == b.Y) || (_at.X == b.X && _at.Y == a.Y))) return i;
        }
        return -1;
    }

    private static bool Reroute(object ec, string why)
    {
        if (++_reroutes > MaxReroutes)
        {
            StopWalk($"Could not get through. {_walkTarget.Name}, {BearingTo(_walkTarget)}", "too many reroutes");
            return false;
        }
        var path = Route(ec, _walkTarget, false);
        if (path == null)
        {
            StopWalk($"Lost the path to {_walkTarget.Name}. {BearingTo(_walkTarget)}", "no route after " + why);
            return false;
        }
        Plugin.Logger.LogInfo($"[Walk2] reroute ({why}) from ({_at.X},{_at.Y}): {Describe(path)}");
        _walkPath = path;
        return true;
    }

    private static void Arrive(object ec)
    {
        if (_walkTarget.Exit != null)
        {
            _walkDir = ThroughExit(_walkTarget.Exit, _at.X, _at.Y);
            _movedAt = Time.realtimeSinceStartup;
            _throughUntil = _movedAt + ThroughSeconds;
            return;
        }

        // Keep pushing until the box is where it belongs or will not move.
        if (_walkTarget.Push >= 0)
        {
            _walkDir = _walkTarget.Push;
            _pushFrom = (_walkTarget.X, _walkTarget.Y);
            _pushUntil = Time.realtimeSinceStartup + PushSeconds;
            return;
        }

        // People wander: see where they are now, and follow a little if needed.
        RefreshTargets(ec);
        var current = _targets.Find(t => t.Id == _walkTarget.Id);
        if (current != null) _walkTarget = current;
        if ((_walkTarget.Cat == Category.People || _walkTarget.Person) && Gap(_walkTarget) > 1 && _chases++ < MaxChases)
        {
            var path = Route(ec, _walkTarget, false);
            if (path != null && path.Count > 1) { _walkPath = path; return; }
        }

        // Turn to face what we came for, so the confirm button works at once.
        var foot = Footprint(_walkTarget);
        for (int far = 1; far <= 4; far++)
            for (int d = 0; d < 8; d += 2)
                if (foot.Contains(Key(_at.X + DX[d] * far, _at.Y + DY[d] * far)))
                {
                    _walkDir = d;
                    _faceUntil = Time.realtimeSinceStartup + FaceSeconds;
                    return;
                }
        FinishWalk();
    }

    private static void FinishWalk()
    {
        StopWalk(Gap(_walkTarget) <= 1 ? $"Arrived at {_walkTarget.Name}"
                                       : $"Arrived. {_walkTarget.Name}, {BearingTo(_walkTarget)}", "arrived");
    }

    /// <summary>Steps from the player to the closest cell of a target.</summary>
    private static int Gap(Target t)
    {
        int best = int.MaxValue;
        foreach (int f in Footprint(t)) best = Math.Min(best, Dist(f >> 16, (short)(f & 0xffff), _at.X, _at.Y));
        return best;
    }

    private static string BearingTo(Target t) => Bearing(_at.X, _at.Y, t.X, t.Y);

    // ── pressing a direction ────────────────────────────────────────────────

    /// <summary>The direction to press now, or -1. Goes quiet by itself if the
    /// walk loop stops running, so a direction can never stay held.</summary>
    private static int PressedDirection()
    {
        if (!_walking || _walkDir < 0) return -1;
        return Time.realtimeSinceStartup - _walkTickAt < 0.2f && FieldIsLive() ? _walkDir : -1;
    }

    // Installed on the first walk only: nothing is hooked for players who never use it.
    private static bool EnsureWalkHooks()
    {
        if (_walkHooksTried) return _walkHooksOk;
        _walkHooksTried = true;
        try
        {
            new Harmony(PluginInfo.GUID + ".walk2").Patch(
                AccessTools.Method(typeof(GRInputManager), nameof(GRInputManager.IsPress)),
                postfix: new HarmonyMethod(typeof(Gsd2Path), nameof(IsPressPost)));
            _walkHooksOk = true;
            Plugin.Logger.LogInfo("[Walk2] input hook installed.");
        }
        catch (Exception e) { Plugin.Logger.LogWarning($"[Walk2] input hook failed: {e.Message}"); }
        return _walkHooksOk;
    }

    private static void IsPressPost(GRInputManager.Type __0, ref bool __result)
    {
        if (__result) return;
        int dir = PressedDirection();
        if (dir < 0) return;
        __result = __0 switch
        {
            GRInputManager.Type.Up => DY[dir] < 0,
            GRInputManager.Type.Down => DY[dir] > 0,
            GRInputManager.Type.Left => DX[dir] < 0,
            GRInputManager.Type.Right => DX[dir] > 0,
            _ => false,
        };
    }
}
