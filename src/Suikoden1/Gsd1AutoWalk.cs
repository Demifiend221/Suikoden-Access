using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SuikodenAccess;

/// <summary>
/// Auto-walk for Suikoden I (Shift+P): holds the direction the A* route needs, one
/// cell at a time, as if the player were pressing it. The game's own collision and
/// events stay in charge. Any movement key, a menu, dialogue or a map change ends it.
///
/// How the game samples input is not proven yet, so there are three ways to press a
/// direction. A walk that does not move tries the next one; the log names the one
/// that worked.
///   1. Pad.PadRead      the PS1-style button word
///   2. + GRInputManager.IsPress
///   3. + Village_c.currentPad, written just before NewPlayerMove
/// </summary>
internal static partial class Gsd1Path
{
    public static bool AutoWalkEnabled = true;

    private const float StuckSeconds = 0.7f;
    private const float FaceSeconds = 0.12f, PushSeconds = 0.6f;
    private static readonly SlipGuard _slip = new();
    private static readonly Queue<int> _push = new();   // directions still to try against a door
    private const int MaxStuck = 5, MaxReroutes = 40, MaxChases = 3, MaxStage = 3;

    private static bool _walking, _hooksTried;
    private static Target _walkTarget;
    private static List<Node> _walkPath;
    private static string _walkMap;
    private static int _walkDir = -1;             // index into DX/DY; -1 presses nothing
    private static float _walkTickAt = -1f, _movedAt, _faceUntil = -1f;
    private static int _posX, _posY, _posDx, _posDy;
    private static int _stuck, _reroutes, _chases;
    private static int _stage = 1;
    private static bool _stageProven;

    /// <summary>Extra cells to route around, learned by bumping into them.</summary>
    private static readonly HashSet<int> _avoid = new HashSet<int>();

    private static int CellKey(int x, int y) => (x << 16) | (y & 0xffff);

    private static void ToggleWalk()
    {
        if (_walking) { StopWalk("Stopped", "toggled off"); return; }
        if (!AutoWalkEnabled) { Narration.Label("Auto-walk is turned off in the settings file"); return; }
        if (_index < 0 || _index >= _targets.Count) { Narration.Label("No target selected"); return; }
        if (!FieldIsLive()) { Narration.Label("Cannot walk right now"); return; }
        if (!EnsureHooks()) { Narration.Label("Auto-walk is not available"); return; }

        var t = _targets[_index];
        _avoid.Clear();
        var path = Route(t);
        if (path == null) { SayNoPath(t); return; }

        _walkTarget = t;
        _walkPath = path;
        _walkMap = Gsd1Names.MapKey(_village);
        _stuck = _reroutes = _chases = 0;
        _faceUntil = -1f;
        _walkDir = -1;
        _movedAt = Time.realtimeSinceStartup;
        ReadPosition();
        _walking = true;
        Plugin.Logger.LogInfo($"[Walk] start: {t.Name} ({t.TileX},{t.TileY}) from ({_posX},{_posY}), " +
                              $"{path.Count - 1} cells, input stage {_stage}");
        Narration.Label($"Walking to {t.Name}, {path.Count - 1} steps");
    }

    private static void StopWalk(string say, string why)
    {
        _walking = false;
        _walkDir = -1;
        _faceUntil = -1f;
        _push.Clear();
        _slip.Clear();
        _avoid.Clear();
        Plugin.Logger.LogInfo($"[Walk] stop: {why}; at ({PlayerTileX()},{PlayerTileY()}), " +
                              $"stuck {_stuck}, reroutes {_reroutes}");
        if (say != null) Narration.Label(say);
    }

    // NewPlayerMove runs while the player has control, and not in menus,
    // dialogue, cutscenes or battle.
    private static bool FieldIsLive() => Time.realtimeSinceStartup - Gsd1Nav.CapturedAt < 0.4f;

    private static void WalkTick(Keyboard kb)
    {
        if (!_walking) return;
        float now = Time.realtimeSinceStartup;
        _walkTickAt = now;

        if (Gsd1Names.MapKey(_village) != _walkMap) { StopWalk(null, "map changed"); return; }
        if (!FieldIsLive()) { StopWalk(null, "player lost control (menu, dialogue or event)"); return; }
        if (PlayerIsSteering(kb)) { StopWalk("Stopped", "manual input"); return; }

        if (_faceUntil > 0f)
        {
            if (now < _faceUntil) return;
            if (_push.Count == 0) { FinishWalk(); return; }
            _walkDir = _push.Dequeue();
            _faceUntil = now + PushSeconds;
            return;
        }

        bool moved = ReadPosition();
        // The position reads 0,0 for a moment while the next map loads.
        if (_posX == 0 && _posY == 0) { StopWalk(null, "leaving the map"); return; }
        if (moved)
        {
            _movedAt = now;
            if (!_stageProven && _walkDir >= 0)
            {
                _stageProven = true;
                Plugin.Logger.LogInfo($"[Walk] input stage {_stage} moves the player.");
            }
        }

        if (_slip.Check(_posX, _posY) is { } wall)
        {
            _avoid.Add(CellKey(wall.X, wall.Y));
            Plugin.Logger.LogInfo($"[Walk] pushed aside at ({wall.X},{wall.Y})");
            if (!Reroute("pushed aside")) return;
        }

        int at = _walkPath.FindIndex(n => n.X == _posX && n.Y == _posY);
        if (at < 0)
        {
            if (!Reroute("off the path")) return;
            at = 0;
        }

        bool touch = _walkTarget.Touch;
        int distance = Distance(_walkTarget);
        if (at >= _walkPath.Count - 1 || (touch && distance <= 1)) { Arrive(); return; }

        if (now - _movedAt > StuckSeconds)
        {
            _movedAt = now;
            if (!_stageProven && _stage < MaxStage)
            {
                _stage++;
                Plugin.Logger.LogInfo($"[Walk] no movement; trying input stage {_stage}.");
                return;
            }
            if (touch && distance <= 3) { Arrive(); return; }   // bumped into who we came for
            if (++_stuck > MaxStuck)
            {
                StopWalk($"Blocked. {_walkTarget.Name}, {BearingTo(_walkTarget)}", "stuck");
                return;
            }
            var next = _walkPath[at + 1];
            _avoid.Add(CellKey(next.X, next.Y));
            Plugin.Logger.LogInfo($"[Walk] bumped at ({_posX},{_posY}) going to ({next.X},{next.Y})");
            if (!Reroute("bumped")) return;
            at = 0;
            if (_walkPath.Count < 2) { Arrive(); return; }
        }

        _walkDir = DirectionTo(_walkPath[at + 1].X - _posX, _walkPath[at + 1].Y - _posY);
        _slip.Aim(_posX, _posY, _walkPath[at + 1].X, _walkPath[at + 1].Y);
    }

    private static bool Reroute(string why)
    {
        if (++_reroutes > MaxReroutes)
        {
            StopWalk($"Could not get through. {_walkTarget.Name}, {BearingTo(_walkTarget)}", "too many reroutes");
            return false;
        }
        var path = Route(_walkTarget);
        if (path == null)
        {
            StopWalk($"Lost the path to {_walkTarget.Name}. {BearingTo(_walkTarget)}", "no route after " + why);
            return false;
        }
        Plugin.Logger.LogInfo($"[Walk] reroute ({why}) from ({_posX},{_posY}): {Describe(path)}");
        _walkPath = path;
        return true;
    }

    private static void Arrive()
    {
        // People wander: see where they are now, and follow a little if needed.
        RefreshTargets();
        var current = _targets.Find(t => t.Id == _walkTarget.Id);
        if (current != null) _walkTarget = current;
        if (_walkTarget.Person && Distance(_walkTarget) > 3 && _chases++ < MaxChases)
        {
            var path = Route(_walkTarget);
            if (path != null && path.Count > 1 && path[path.Count - 1] is Node end &&
                (end.X != _posX || end.Y != _posY)) { _walkPath = path; return; }
        }

        // Turn to face what we came for, so the confirm button works at once.
        int dx = _walkTarget.TileX - _posX, dy = _walkTarget.TileY - _posY;
        bool touch = _walkTarget.Touch;
        if (touch && Math.Abs(dx) + Math.Abs(dy) == 1)
        {
            _walkDir = DirectionTo(dx, dy);
            _faceUntil = Time.realtimeSinceStartup + FaceSeconds;
            return;
        }
        // A closed door opens when the player pushes against it. Nearly all are seen
        // from below, so up comes first.
        if (_walkTarget.Press)
        {
            _push.Enqueue(0);
            foreach (int dir in new[] { 1, 3, 2 })
                if (Blocked(_posX + DX[dir], _posY + DY[dir])) _push.Enqueue(dir);
            _walkDir = _push.Dequeue();
            _faceUntil = Time.realtimeSinceStartup + PushSeconds;
            return;
        }
        FinishWalk();
    }

    private static void FinishWalk()
    {
        int distance = Distance(_walkTarget);
        StopWalk(distance <= 1 ? $"Arrived at {_walkTarget.Name}" + (_walkTarget.Press ? ". Push against the door to open it" : "")
                               : $"Arrived. {_walkTarget.Name}, {BearingTo(_walkTarget)}", "arrived");
    }

    private static int Distance(Target t)
    {
        int best = Math.Abs(t.TileX - _posX) + Math.Abs(t.TileY - _posY);
        if (t.Cells != null)
            foreach (var c in t.Cells) best = Math.Min(best, Math.Abs(c[0] - _posX) + Math.Abs(c[1] - _posY));
        return best;
    }

    private static string BearingTo(Target t) => Bearing(PlayerTileX(), PlayerTileY(), t.TileX, t.TileY);

    /// <summary>Read the player's cell and offset. True if either changed.</summary>
    private static bool ReadPosition()
    {
        var player = UiText.Member(_village, "player");
        int x = PlayerTileX(), y = PlayerTileY();
        int dx = NavProbeShared.ToInt(UiText.Member(player, "map_dx"));
        int dy = NavProbeShared.ToInt(UiText.Member(player, "map_dy"));
        bool moved = x != _posX || y != _posY || dx != _posDx || dy != _posDy;
        _posX = x; _posY = y; _posDx = dx; _posDy = dy;
        return moved;
    }

    private static int DirectionTo(int dx, int dy)
    {
        if (dx == 0 && dy == 0) return -1;
        if (Math.Abs(dx) >= Math.Abs(dy)) return dx > 0 ? 1 : 3;
        return dy > 0 ? 2 : 0;
    }

    internal static bool PlayerIsSteering(Keyboard kb)
    {
        if (kb.upArrowKey.isPressed || kb.downArrowKey.isPressed ||
            kb.leftArrowKey.isPressed || kb.rightArrowKey.isPressed ||
            kb.wKey.isPressed || kb.aKey.isPressed || kb.sKey.isPressed || kb.dKey.isPressed) return true;
        try
        {
            var pad = Gamepad.current;
            if (pad == null) return false;
            return pad.dpad.up.isPressed || pad.dpad.down.isPressed ||
                   pad.dpad.left.isPressed || pad.dpad.right.isPressed ||
                   pad.leftStick.up.isPressed || pad.leftStick.down.isPressed ||
                   pad.leftStick.left.isPressed || pad.leftStick.right.isPressed;
        }
        catch { return false; }
    }

    // ── pressing a direction ────────────────────────────────────────────────

    /// <summary>The direction to press now, or -1. Goes quiet by itself if the
    /// walk loop stops running, so a direction can never stay held.</summary>
    private static int PressedDirection()
    {
        if (!_walking || _walkDir < 0) return -1;
        return Time.realtimeSinceStartup - _walkTickAt < 0.2f && FieldIsLive() ? _walkDir : -1;
    }

    private static uint PadBit(int dir) => dir switch
    {
        0 => Pad.P1_UP,
        1 => Pad.P1_RIGHT,
        2 => Pad.P1_DOWN,
        3 => Pad.P1_LEFT,
        _ => 0u,
    };

    // Installed on the first walk only: nothing is hooked for players who never use it.
    private static bool EnsureHooks()
    {
        if (_hooksTried) return _hooksOk;
        _hooksTried = true;
        try
        {
            var h = new Harmony(PluginInfo.GUID + ".walk");
            h.Patch(AccessTools.Method(typeof(Pad), nameof(Pad.PadRead)),
                    postfix: new HarmonyMethod(typeof(Gsd1Path), nameof(PadReadPost)));
            _hooksOk = true;
            h.Patch(AccessTools.Method(typeof(GRInputManager), nameof(GRInputManager.IsPress)),
                    postfix: new HarmonyMethod(typeof(Gsd1Path), nameof(IsPressPost)));
            Plugin.Logger.LogInfo($"[Walk] input hooks installed; pad bits N={PadBit(0):X} E={PadBit(1):X} " +
                                  $"S={PadBit(2):X} W={PadBit(3):X}");
        }
        catch (Exception e) { Plugin.Logger.LogWarning($"[Walk] input hook failed: {e.Message}"); }
        return _hooksOk;
    }

    private static bool _hooksOk;

    private static void PadReadPost(ref uint __result)
    {
        int dir = PressedDirection();
        if (dir >= 0) __result |= PadBit(dir);
    }

    private static void IsPressPost(GRInputManager.Type __0, ref bool __result)
    {
        if (_stage < 2 || __result) return;
        int dir = PressedDirection();
        if (dir < 0) return;
        __result = __0 == dir switch
        {
            0 => GRInputManager.Type.Up,
            1 => GRInputManager.Type.Right,
            2 => GRInputManager.Type.Down,
            _ => GRInputManager.Type.Left,
        };
    }

    /// <summary>Called from the existing NewPlayerMove prefix.</summary>
    internal static void BeforePlayerMove(object village)
    {
        if (_stage < 3) return;
        int dir = PressedDirection();
        if (dir >= 0) WriteCurrentPad(village, PadBit(dir));
    }

    private static void WriteCurrentPad(object village, uint bit)
    {
        try { if (village is Village_c v) v.currentPad |= bit; } catch { }
    }
}
