using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace SuikodenAccess;

/// <summary>
/// Suikoden I's world map, which Fmain_c runs and not Village_c. Read from the game's
/// own code (Fmain_c.cell_chk, padReaction, fieldMain):
///   cells    FIELD_WORK.field_index, 160 wide; the player stands on (x + 15, y + 9)
///   walls    a cell can be walked on when its number is FIELD_DATA.atari or higher;
///            aboard a ship only the lowest numbers, the water, can
///   places   FIELD_WORK.map_info, two cells by two; the first one whose story check
///            passes swallows whoever steps on it
/// Here a cell is its place in field_index, so the player, walls and places agree.
/// </summary>
internal static class Gsd1World
{
    internal sealed class Place
    {
        public string Name;                              // null: a battlefield, only to go around
        public string To;                                // "va1.0", as in the story list
        public List<int[]> Cells = new();
    }

    private const int Wide = 160, AtX = 15, AtY = 9;
    private const int MaxX = 129 + AtX, MaxY = 102 + AtY;   // the game lets nobody further

    private static Fmain_c _map;
    private static float _at = -1f, _seenAt = -1f, _nextTry, _loadedAt = -999f;
    private static int _tries;
    private static bool _hooked, _was;
    private static ushort[] _cells;
    private static int _atari, _area;
    private static bool _sailing;

    /// <summary>The world map is what the player is on (or was, just before a battle).</summary>
    internal static bool On => _map != null && _seenAt > Gsd1Nav.VillageAt;

    /// <summary>When the player last had control here, or -1.</summary>
    internal static float CapturedAt => _at;

    /// <summary>"wa.0": the region as a room of the story list.</summary>
    internal static string Key => Letter(_area) is char c ? $"w{c}.0" : "w.0";

    internal static char? Letter(int area) => area switch { >= 0 and <= 10 => (char)('a' + area), 11 => 'z', _ => null };

    internal static int X { get { try { return _map.map_offsetX + AtX; } catch { return 0; } } }
    internal static int Y { get { try { return _map.map_offsetY + AtY; } catch { return 0; } } }

    /// <summary>Changes on every frame of a step, so standing still can be told.</summary>
    internal static int Moving { get { try { return _map.f_work.move_counter; } catch { return 0; } } }

    // ── the hook ────────────────────────────────────────────────────────────

    public static void Tick()
    {
        if (!_hooked)
        {
            if (_tries >= 60 || Time.realtimeSinceStartup < _nextTry) return;
            _nextTry = Time.realtimeSinceStartup + 1f;
            _tries++;
            try
            {
                // One int goes in and one comes out; the postfix only keeps the instance.
                var step = AccessTools.Method(typeof(Fmain_c), "fieldMain");
                new Harmony(PluginInfo.GUID + ".world1").Patch(step, postfix: new HarmonyMethod(typeof(Gsd1World), nameof(Capture)));
                _hooked = true;
                Plugin.Logger.LogInfo("[World1] patched Fmain_c.fieldMain");
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"[World1] hook failed: {e.Message}"); }
            return;
        }
        bool on = On && Gsd1Nav.Live;
        if (on && !_was)
        {
            Load(true);
            Narration.Label("World map");
        }
        _was = on;
    }

    private static void Capture(Fmain_c __instance)
    {
        try
        {
            _map = __instance;
            _seenAt = Time.realtimeSinceStartup;
            if (__instance.field_win == null && __instance.field_exit_flg == 0) _at = _seenAt;
        }
        catch { }
    }

    // ── walls ───────────────────────────────────────────────────────────────

    /// <summary>Copy the region's cells. They hardly change, so now and then is enough.</summary>
    internal static void Load(bool now = false)
    {
        if (!now && Time.realtimeSinceStartup - _loadedAt < 2f) return;
        _loadedAt = Time.realtimeSinceStartup;
        try
        {
            var work = _map.f_work;
            // Both games have an OldSrcBase, so by name.
            var game = Gsd.FindIn("GSD1.dll", "OldSrcBase").GetProperty("game_work").GetValue(null);
            _area = NavProbeShared.ToInt(UiText.Member(UiText.Member(game, "party_data"), "area_no"));
            _atari = work.fdata.atari;
            _sailing = _map.field_apx == 1;
            _cells = work.field_index;
        }
        catch (Exception e) { _cells = null; Plugin.Logger.LogWarning($"[World1] map not readable: {e.Message}"); }
    }

    internal static bool Blocked(int x, int y)
    {
        if (x < AtX || y < AtY || x > MaxX || y > MaxY) return true;
        int at = y * Wide + x;
        if (_cells == null || at >= _cells.Length) return true;
        int cell = _cells[at];
        if (!_sailing) return cell < _atari && !(_area is 0 or 11 && cell is 0x4c or 0xa1);
        if (cell <= 0x14) return false;
        try                                              // whirlpools, once they can be crossed
        {
            if (_area == 9 && cell is >= 0x12f and <= 0x136) return !_map.HSS_chk();
            if (_area == 10 && cell is >= 0x132 and <= 0x139) return (Gsd1Flags.ReadAll()[0xc1] & 4) == 0;
        }
        catch { }
        return true;
    }

    // ── places ──────────────────────────────────────────────────────────────

    /// <summary>The places that can be entered now, each once.</summary>
    internal static List<Place> Places()
    {
        var found = new List<Place>();
        var taken = new HashSet<(int, int)>();
        Load();
        try
        {
            var all = _map.f_work.map_info;
            for (int i = 0; i < all.Length; i++)
            {
                var m = all[i];
                if (m == null || (m.villageZX == 0 && m.villageZY == 0)) continue;
                if (taken.Contains((m.villageZX, m.villageZY)) || !Fmain_c.VillageEnterCheck(m.inCheck)) continue;
                taken.Add((m.villageZX, m.villageZY));   // the castle has one for each size it grows to
                if (string.IsNullOrEmpty(m.label)) continue;
                string to = $"{m.label}.{m.mapEMapNo}";
                var place = found.Find(p => p.To == to);
                if (place == null) found.Add(place = new Place { To = to, Name = NameOf(m) });
                for (int y = 0; y < 2; y++)
                    for (int x = 0; x < 2; x++) place.Cells.Add(new[] { m.villageZX + 10 + x, m.villageZY + 8 + y });
            }
        }
        catch (Exception e) { Plugin.Logger.LogWarning($"[World1] places not readable: {e.Message}"); }
        return found;
    }

    private static string NameOf(G1_fdata_c.MAPINFO m)
    {
        string label = m.label, name = Gsd1Rooms.TownName(label);
        if (name != null) return name;
        try { name = G1_string_id_h.G1_SID_MSG(m.name_id)?.Trim(); } catch { }
        if (name == "") name = null;
        return name != null && name[0] != '<' && name.Any(char.IsLetter) ? name : null;
    }

    /// <summary>Which place a "go to place n of region a" exit means: its room, or null.</summary>
    internal static string RoomOf(int area, int place)
    {
        try
        {
            var m = G1_fdata_c.area_info[area].map_info[place];
            return string.IsNullOrEmpty(m.label) ? null : $"{m.label}.{m.mapEMapNo}";
        }
        catch { return null; }
    }
}
