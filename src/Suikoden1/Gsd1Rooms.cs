using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace SuikodenAccess;

/// <summary>
/// What an exit leads to and what an object is, from the game's own data.
///
/// The loaded area (Village_c.vil) holds the event scripts of ALL its rooms, not
/// just the current one, so a door can be named by what is behind it: the room
/// whose scripts open the inn is the inn. Rooms without a service take their name
/// from suikoden1_rooms.txt, which is written by hand and holds no game text.
///
/// Command lengths were worked out from all 4,847 scripts in the 88 areas; 95%
/// parse to exactly their end. Commands whose length is not certain stop the walk.
/// </summary>
internal static class Gsd1Rooms
{
    private sealed class Script
    {
        public byte[] Form, Com;
        public int X, Y, Image, Flag;
        public int Rx0, Rx1, Ry0, Ry1;
        public bool Region, PushKey, FormKnown = true, Whole, Scene;
        public readonly List<int[]> Checks = new();
        public readonly List<(int Map, int X, int Y)> Warps = new();
        public readonly List<int> Services = new();
        public int Goods;                                // what a shop sells: 0 items, anything else armor
        public readonly List<int> Messages = new();       // numbers inside this area's text block
        public int Speaker = -1;
    }

    private sealed class Room
    {
        public int MapNum, MapSub;
        public List<Script> Scripts = new();
    }

    private const int ChestFlag = 0x20;

    // How many bytes follow each script command, counted in the game's own handlers
    // (Event_c.eventCommandFunction). Those that depend on what follows are in Operands.
    private static readonly Dictionary<int, int> Length = new()
    {
        { 0x00, 5 }, { 0x01, 1 }, { 0x02, 0 }, { 0x03, 3 }, { 0x05, 3 }, { 0x08, 2 }, { 0x09, 2 }, { 0x0a, 1 },
        { 0x0b, 1 }, { 0x0c, 0 }, { 0x0e, 2 }, { 0x10, 2 }, { 0x11, 2 }, { 0x12, 2 }, { 0x13, 0 }, { 0x14, 1 },
        { 0x16, 2 }, { 0x17, 1 }, { 0x18, 0 }, { 0x19, 0 }, { 0x1a, 1 }, { 0x1b, 1 }, { 0x1c, 3 }, { 0x1d, 1 },
        { 0x1e, 0 }, { 0x21, 2 }, { 0x23, 1 }, { 0x24, 0 }, { 0x25, 0 }, { 0x26, 2 }, { 0x27, 0 }, { 0x28, 0 },
        { 0x29, 2 }, { 0x2a, 0 }, { 0x2b, 0 }, { 0x2c, 0 }, { 0x2d, 0 }, { 0x2e, 0 }, { 0x30, 0 }, { 0x31, 0 },
        { 0x33, 0 }, { 0x35, 1 }, { 0x36, 0 }, { 0x37, 0 }, { 0x38, 0 }, { 0x39, 0 }, { 0x3a, 1 }, { 0x3c, 1 },
        { 0x3e, 1 }, { 0x3f, 2 }, { 0x41, 1 }, { 0x42, 1 }, { 0x43, 2 }, { 0x44, 1 }, { 0x46, 0 }, { 0x48, 1 },
        { 0x4a, 2 }, { 0x4e, 1 }, { 0x51, 2 }, { 0x52, 0 }, { 0x53, 2 }, { 0x54, 0 }, { 0x55, 1 }, { 0x56, 1 },
        { 0x57, 1 }, { 0x58, 1 }, { 0x59, 0 }, { 0x5a, 2 }, { 0xf8, 0 }, { 0xf9, 0 }, { 0xfa, 0 }, { 0xfb, 0 },
        { 0xfc, 0 }, { 0xfd, 0 },
    };

    /// <summary>How many bytes belong to the command at this place, or -1.</summary>
    private static int Operands(byte[] c, int i)
    {
        int a = i + 1 < c.Length ? c[i + 1] : 0, b = i + 2 < c.Length ? c[i + 2] : 0;
        return c[i] switch
        {
            0x04 => b == 255 ? 3 : 2,
            0x06 => 1 + 3 * a,                                // choices, three bytes each
            0x07 => b is 5 or 6 ? 2 : 3,
            0x0d or 0x3b => 1 + a,                            // a list
            0x0f or 0x1f or 0x45 or 0x47 => a == 255 ? 2 : 1,
            0x20 => a is 252 or 254 ? 2 : 1,
            0x22 => a == 2 ? 2 : 1,
            0x34 => a == 255 ? 1 : 1 + 4 * a,                 // people to place, four bytes each
            // Code of the area itself, which reads what it likes. These fit every script.
            0x3d => a switch { 1 or 7 or 12 or 26 => 2, 22 => 3, 11 => 4, 18 => 5, _ => 1 },
            0x40 => a switch { 254 => 4, 253 => 2, _ => 1 },
            0x49 => a == 253 ? 2 : 1,
            0x4b => a < 3 ? 3 : 2,
            0x4c => a switch { 0 when b == 0 => 3, < 3 => 2, 3 => 4, _ => 1 },
            0x4d => a == 3 ? 3 : 2,
            0x4f => a == 1 ? 1 : 3,
            0x50 => a < 3 ? 2 : 1,
            _ => Length.TryGetValue(c[i], out int w) ? w : -1,
        };
    }

    // EVENTSHOP's first operand. 8 is "discard something", part of every chest.
    private static readonly Dictionary<int, string> Service = new()
    {
        { 2, "shop" }, { 3, "blacksmith" }, { 4, "rune shop" }, { 5, "appraiser" }, { 6, "inn" },
    };

    private static string _area;                          // the game's file name, such as "va1"
    private static readonly List<Room> _rooms = new();
    private static Dictionary<string, string> _labels;

    // ── loading ─────────────────────────────────────────────────────────────

    private static bool Load(object village)
    {
        var vil = UiText.Member(village, "vil");
        if (vil == null) return false;
        string area = (vil as UnityEngine.Object)?.name;
        if (string.IsNullOrEmpty(area)) return false;
        area = area.Replace("(Clone)", "").Trim().ToLowerInvariant();
        if (area == _area) return _rooms.Count > 0;

        _area = area;
        _rooms.Clear();
        _titles.Clear();
        var maps = UiText.Member(vil, "eventData");
        var messages = UiText.Member(vil, "sce_msg");
        int n = NavProbeShared.CountOf(maps);
        for (int m = 0; m < n; m++)
        {
            var data = UiText.Element(maps, m);
            var room = new Room { MapNum = Int(data, "mapPutMapnum"), MapSub = Int(data, "mapPutMapsub") };
            var own = Ints(UiText.Member(data, "mapMSGP"));
            var list = UiText.Member(data, "eventDat");
            int count = NavProbeShared.CountOf(list);
            for (int i = 0; i < count; i++)
            {
                var raw = UiText.Element(list, i);
                if (raw == null) continue;
                var s = new Script
                {
                    X = Int(raw, "x"), Y = Int(raw, "y"), Image = Int(raw, "image"), Flag = Int(raw, "flag1"),
                    Form = Bytes(UiText.Member(raw, "eventForm")), Com = Bytes(UiText.Member(raw, "eventCom")),
                };
                ReadForm(s);
                ReadCom(s, own, messages, n);
                room.Scripts.Add(s);
            }
            _rooms.Add(room);
        }
        Plugin.Logger.LogInfo($"[Rooms] {_area}: {_rooms.Count} rooms; " +
                              string.Join("; ", Enumerable.Range(0, _rooms.Count).Select(r => $"{r} {RoomName(r)}")));
        return _rooms.Count > 0;
    }

    private static void ReadForm(Script s)
    {
        bool px = false, py = false;
        for (int i = 0; i < s.Form.Length; i++)
        {
            int op = s.Form[i];
            if (op == 0x06) break;
            if (op == 0x04) { s.PushKey = true; i++; continue; }   // one operand, always 0
            if (op == 0x05) continue;
            int w = Gsd1Events.FormLength(op);
            if (w < 0 || i + w >= s.Form.Length) { s.FormKnown = false; break; }
            int a = w > 0 ? s.Form[i + 1] : 0, b = w > 1 ? s.Form[i + 2] : 0;
            if (op is 0x0b or 0x01) { s.Rx0 = a; s.Rx1 = b; px = true; }
            else if (op is 0x0c or 0x02) { s.Ry0 = a; s.Ry1 = b; py = true; }
            else if (op is 0x07 or 0x08) s.Checks.Add(new[] { op, a, b });
            else s.FormKnown = false;                     // also asks for something else
            i += w;
        }
        // One range alone is a whole edge or band of the map.
        s.Region = px || py;
        if (px && !py) s.Ry1 = 255;
        if (py && !px) s.Rx1 = 255;
    }

    private static void ReadCom(Script s, int[] own, object shared, int rooms)
    {
        var c = s.Com;
        int end = c.Length;
        while (end > 0 && c[end - 1] == 0xfd) end--;
        bool seen = false;
        for (int i = 0; i < end;)
        {
            int op = c[i];
            if (op == 0x32)                               // movement: pairs, closed by 5
            {
                i += 2;
                while (i < end && c[i] != 5) i += 2;
                i++;
                continue;
            }
            if (op is 0x15 or 0x2f)                       // jump table for a choice
            {
                if (i + 1 >= end) return;
                i += 2 + Math.Max(0, (c[i + 1] & 0x7f) - 1);
                continue;
            }
            int w = Operands(c, i);
            if (w < 0) return;
            if (i + w >= c.Length) return;
            int a = w > 0 ? c[i + 1] : 0, b = w > 1 ? c[i + 2] : 0, d = w > 2 ? c[i + 3] : 0;
            if (op == 0x03 && (a < rooms || a >= 250))
            {
                // Somebody speaks first: a scene that ends elsewhere, not a doorway.
                if (s.Warps.Count == 0) s.Scene = seen || s.Messages.Count > 0;
                s.Warps.Add((a, b, d));
            }
            // A watchman turns to the player and throws them out: Kouan's mansion.
            else if (op == 0x51) seen = true;
            else if (op == 0x43) { s.Services.Add(a); if (a == 2) s.Goods = b; }
            else if (op == 0x12 && s.Speaker < 0) s.Speaker = b;
            else if (op == 0x04 && b < own.Length) s.Messages.Add(own[b]);
            else if (op == 0x1c)
            {
                var block = Ints(UiText.Member(UiText.Element(shared, b), "msg_idx"));
                if (d < block.Length) s.Messages.Add(block[d]);
            }
            i += 1 + w;
        }
        s.Whole = true;
    }

    // ── answers ─────────────────────────────────────────────────────────────

    /// <summary>Where the doorway at this rectangle leads, or null.</summary>
    public static string ExitName(object village, Gsd1Events.MapEvent e)
    {
        try
        {
            var room = Current(village);
            if (room == null) return null;
            var here = room.Scripts.Where(s => s.Region && s.Rx0 <= e.Rx1 && e.Rx0 <= s.Rx1 &&
                                               s.Ry0 <= e.Ry1 && e.Ry0 <= s.Ry1).ToList();
            string to = e.HasWarp ? Destination(e.WarpMap, e.WarpX, e.WarpY)
                                  : here.Where(s => s.Warps.Count > 0)
                                        .Select(s => Destination(s.Warps[0].Map, s.Warps[0].X, s.Warps[0].Y)).FirstOrDefault();
            if (to == null) return null;

            // Shut at this point in the story: the script that would run now shows
            // a message where another one for the same door would go through.
            var now = here.FirstOrDefault(s => s.PushKey && s.FormKnown && Gsd1Flags.CanFire(s.Checks) == true);
            bool shut = now != null && now.Warps.Count == 0 && now.Messages.Count > 0;
            return (e.HasPushKey ? "door to " : "exit to ") + to + (shut ? ", locked" : "");
        }
        catch (Exception ex) { return Failed(ex); }
    }

    /// <summary>
    /// The name of a floor area that turns out to be a way out, or null. Some
    /// doorways run commands the event list cannot read before they lead away
    /// (the dragon knights' fortress, Kalekka, Neclord's castle). Every other
    /// floor area starts a scene: nothing is visible there, so nothing is said.
    /// </summary>
    public static string WalkExit(object village, Gsd1Events.MapEvent e)
    {
        try
        {
            var way = Current(village)?.Scripts.FirstOrDefault(s =>
                s.Region && !s.Scene && s.Warps.Count > 0 &&
                s.Rx0 == e.Rx0 && s.Rx1 == e.Rx1 && s.Ry0 == e.Ry0 && s.Ry1 == e.Ry1);
            return way == null ? null : "exit to " + Destination(way.Warps[0].Map, way.Warps[0].X, way.Warps[0].Y);
        }
        catch (Exception ex) { return Failed(ex); }
    }

    /// <summary>For a place that wants a button press but leads nowhere: does anybody
    /// say or show something there? Stairs inside a room and turning-back points do not.</summary>
    public static bool Speaks(object village, Gsd1Events.MapEvent e)
    {
        try
        {
            return Current(village)?.Scripts.Any(s => s.Region && s.Messages.Count > 0 &&
                s.Rx0 <= e.Rx1 && e.Rx0 <= s.Rx1 && s.Ry0 <= e.Ry1 && e.Ry0 <= s.Ry1) == true;
        }
        catch (Exception ex) { Failed(ex); return true; }
    }

    /// <summary>What the object at this tile is, or null. An empty string means
    /// that nothing happens there, so it should not be offered at all.</summary>
    public static string ObjectName(object village, Gsd1Events.MapEvent e)
    {
        try
        {
            var room = Current(village);
            if (room == null) return null;
            var here = room.Scripts.Where(s => !s.Region && s.X == e.RawX && s.Y == e.RawY).ToList();
            if (here.Count == 0) return null;             // moved by the story; say nothing about it

            var chest = here.FirstOrDefault(s => (s.Flag & ChestFlag) != 0);
            if (chest != null)
                return Gsd1Flags.CanFire(chest.Checks) == false ? "opened treasure chest" : "treasure chest";

            foreach (var s in here)
                foreach (int kind in s.Services)
                {
                    if (kind == 7) return here.Any(x => x.Services.Contains(6)) ? "inn counter" : "save point";
                    if (kind == 2 && Labels.TryGetValue($"{_area}.{_rooms.IndexOf(room)}", out var own) &&
                        own.EndsWith("shop", StringComparison.Ordinal)) return own + " counter";
                    if (ServiceName(s, kind) is string name) return name + " counter";
                }

            foreach (var s in here)
                if (s.Messages.Count > 0 && Title(s.Messages[0]) is string title) return title;

            var speaker = here.FirstOrDefault(s => s.Speaker > 0);
            if (speaker != null)
            {
                string who = Gsd1GameNames.ForImage(speaker.Speaker, out bool unsure);
                return who == null || unsure ? "counter" : $"counter, {who}";
            }
            return here.All(s => s.Com.All(b => b == 0xfd)) ? "" : null;
        }
        catch (Exception ex) { return Failed(ex); }
    }

    /// <summary>The name of the room the player is in, or null when it has none.</summary>
    public static string Here(object village)
    {
        try
        {
            var room = Current(village);
            int i = room == null ? -1 : _rooms.IndexOf(room);
            return i < 0 ? null : Known(i);
        }
        catch (Exception ex) { return Failed(ex); }
    }

    /// <summary>As the exits call this room: its name or its number. Null while unknown.</summary>
    public static string HereOrNumber(object village)
    {
        var room = Current(village);
        return room == null ? null : RoomName(_rooms.IndexOf(room));
    }

    /// <summary>Stairs or a doorway of this room come out here, in the same room.</summary>
    public static bool ComesOut(object village, int x, int y)
    {
        var room = Current(village);
        int map = room == null ? -1 : _rooms.IndexOf(room);
        return map >= 0 && room.Scripts.SelectMany(s => s.Warps)
                               .Any(w => w.Map == map && Math.Abs(w.X - x) <= 2 && Math.Abs(w.Y - y) <= 2);
    }

    // get_map_idx is a map picture, and each room has up to two of them.
    private static Room Current(object village)
    {
        if (!Load(village)) return null;
        string key = Gsd1Names.MapKey(village);
        int dot = key?.LastIndexOf(".m", StringComparison.Ordinal) ?? -1;
        if (dot < 0 || !int.TryParse(key.Substring(dot + 2), out int map)) return null;
        var fits = _rooms.Where(r => r.MapNum == map || (r.MapSub != 255 && r.MapSub == map)).ToList();
        if (fits.Count < 2) return fits.FirstOrDefault();
        int live = NavProbeShared.CountOf(UiText.Member(village, "vil_ekp"));
        return fits.FirstOrDefault(r => r.Scripts.Count == live) ?? fits[0];
    }

    private static string Destination(int map, int arg, int room)
    {
        if (map < 250) return RoomName(map);
        // 252 goes to another area file of the same letter, counted from zero, and to
        // a room in it. The castle's files have their numbers in the list.
        if (map == 252 && _area.Length >= 2 && Labels.TryGetValue($"v{_area[1]}@{arg}", out var file) &&
            Labels.TryGetValue($"{file}.{room}", out var inside)) return inside;
        if (map == 252 && _area.Length >= 2 && arg < 15 &&
            Labels.TryGetValue($"v{_area[1]}{arg + 1:x}", out var other)) return other;
        if (map == 250 && Gsd1World.RoomOf(arg, room) is string place) return TownName(place.Substring(0, place.IndexOf('.'))) ?? "another area";
        return map == 252 ? "another area" : World(map, arg) == "wj.0" && _area is not "vs2" ? "the lake" : "the world map";
    }

    // The region an exit comes out in, as a room of the story list. Gregminster at the end
    // of the story has another letter than its region.
    private static string World(int map, int arg) =>
        map == 251 && Gsd1World.Letter(arg) is char c ? $"w{c}.0"
        : _area is "vac" or "vad" ? "wz.0" : _area == "vs2" ? "wj.0" : _area.Length > 1 ? $"w{_area[1]}.0" : null;

    /// <summary>What a whole area file is called, or null.</summary>
    internal static string TownName(string file) =>
        Labels.TryGetValue(file.StartsWith("vb5", StringComparison.Ordinal) ? "vb5" : file, out var town) ? town : null;

    /// <summary>The room's name in the story list, such as "va1.2", or null.</summary>
    public static string RoomId(object village)
    {
        if (Gsd1World.On) return Gsd1World.Key;
        var room = Current(village);
        return room == null ? null : $"{_area}.{_rooms.IndexOf(room)}";
    }

    /// <summary>The room this way out leads to, by the same name; "world" for the
    /// world map, null when unknown.</summary>
    public static string LeadsTo(object village, Gsd1Events.MapEvent e)
    {
        var room = Current(village);
        if (room == null) return null;
        if (e.HasWarp) return Id(e.WarpMap, e.WarpX, e.WarpY);
        var way = room.Scripts.FirstOrDefault(s => s.Region && s.Warps.Count > 0 && s.Rx0 <= e.Rx1 && e.Rx0 <= s.Rx1 &&
                                                   s.Ry0 <= e.Ry1 && e.Ry0 <= s.Ry1);
        return way == null ? null : Id(way.Warps[0].Map, way.Warps[0].X, way.Warps[0].Y);
    }

    private static string Id(int map, int arg, int inside)
    {
        if (map < 250) return $"{_area}.{map}";
        // 251 names the region it comes out in, 250 a place in one; 254 and 255 stay in this one.
        if (map == 250) return Gsd1World.RoomOf(arg, inside);
        if (map != 252 || _area.Length < 2) return World(map, arg);
        return (Labels.TryGetValue($"v{_area[1]}@{arg}", out var file) ? file : $"v{_area[1]}{arg + 1:x}") + "." + inside;
    }

    /// <summary>What a room of any area is called: the room itself when it is in this
    /// area, otherwise the town. Null when it has no name.</summary>
    public static string PlaceName(string id)
    {
        int dot = id.IndexOf('.');
        string file = id.Substring(0, dot);
        if (file[0] == 'w') return "the world map";
        if (file == _area && !Gsd1World.On) return Known(int.Parse(id.Substring(dot + 1)));
        if (file.StartsWith("vb5", StringComparison.Ordinal)) file = "vb5";
        return Labels.TryGetValue(file, out var town) ? town : null;
    }

    // Item and armor shops are separate shops in the game. Published shop lists agree
    // with the second operand in every town but one (vb6.13, which has a label).
    private static string ServiceName(Script s, int kind) =>
        kind == 2 ? (s.Goods == 0 ? "item shop" : "armor shop") : Service.TryGetValue(kind, out var name) ? name : null;

    private static string RoomName(int map) => Known(map) ?? $"area {map}" + (DeadEnd(map) ? ", dead end" : "");

    /// <summary>One way in, the same way out, and nobody there to talk to: what a map
    /// would show. Side rooms like these are where dungeons keep their chests.</summary>
    private static bool DeadEnd(int map)
    {
        if (map <= 0 || map >= _rooms.Count || IsTown) return false;
        var scripts = _rooms[map].Scripts;
        if (scripts.Any(s => (s.Region && !s.Whole) || (s.Messages.Count > 0 && (s.Flag & ChestFlag) == 0))) return false;
        var ways = scripts.SelectMany(s => s.Warps).Where(w => w.Map != map).Distinct().ToList();
        return ways.Count == 1 && ways[0].Map < 250 &&
               _rooms.Where((_, i) => i != map).SelectMany(r => r.Scripts).SelectMany(s => s.Warps)
                     .Where(w => w.Map == map).Distinct().Count() == 1;
    }

    private static bool IsTown => _rooms.Skip(1).Any(r => r.Scripts.Any(s => s.Services.Any(Service.ContainsKey)));

    private static string Known(int map)
    {
        if (map < 0 || map >= _rooms.Count) return null;
        if (Labels.TryGetValue($"{_area}.{map}", out var label)) return label;
        var kinds = _rooms[map].Scripts.SelectMany(s => s.Services.Select(k => (Kind: k, Name: ServiceName(s, k))))
                          .Where(k => k.Name != null).OrderBy(k => k.Kind).Select(k => k.Name)
                          .Distinct().OrderBy(n => n == "armor shop" ? 1 : 0).ToList();
        if (kinds.Count is 1 or 2) return string.Join(" and ", kinds);
        if (kinds.Count > 2) return "main hall";
        return map == 0 && IsTown && kinds.Count == 0 ? "outside" : null;
    }

    // ── text ────────────────────────────────────────────────────────────────

    /// <summary>
    /// The heading of a message, such as the name on a diary. Headings are centred
    /// with spaces; ordinary sentences are not, and are left for the player to
    /// find by examining the object.
    /// </summary>
    private static string Title(int number)
    {
        if (!_titles.TryGetValue(number, out var title)) _titles[number] = title = ReadTitle(number);
        return title;
    }

    private static readonly Dictionary<int, string> _titles = new();

    private static string ReadTitle(int number)
    {
        string text = Text(number);
        if (text == null || !text.StartsWith("  ", StringComparison.Ordinal)) return null;
        string line = text.Split('\n', '\r', '∠', '∨')[0];
        int code = line.IndexOf('☆');
        if (code >= 0) line = line.Substring(0, code);
        line = line.Trim().TrimEnd('.').Trim();
        if (line.IndexOf('♂') >= 0 || line.Length is < 3 or > 45) return null;
        return char.IsLower(line[0]) ? null : line;
    }

    private static bool _textLogged;

    private static string Text(int number)
    {
        // Blocks are numbered by letter and digit: va1 is 1002, vb1 is 1027.
        if (_area.Length < 3 || !int.TryParse(_area.Substring(2, 1), System.Globalization.NumberStyles.HexNumber, null, out int digit))
            return null;
        uint id = (uint)((1001 + 25 * (_area[1] - 'a') + digit) * 1000000 + number);
        string text = FindText(id);
        if (!_textLogged)
        {
            _textLogged = true;
            Plugin.Logger.LogInfo($"[Rooms] text {id}: {(text == null ? "not found" : "found")}");
        }
        return text;
    }

    /// <summary>A line of the running game's text by its full number, or null.
    /// Repeated lines are stored once, and a second table says where.</summary>
    internal static string FindText(uint id) =>
        Find(id) ?? Find(TextMasterData.dupTable?.ExchangeID(id) ?? id);

    private static string Find(uint id)
    {
        foreach (var pair in TextMasterData.stayTextSet)
            // The remaster's own menu text ("add_message") reuses the low numbers.
            if (pair.Value != null && !pair.Key.StartsWith("add_", StringComparison.Ordinal) &&
                pair.Value.IsExist((int)id)) return pair.Value.GetText((int)id);
        return null;
    }

    // ── small helpers ───────────────────────────────────────────────────────

    private static Dictionary<string, string> Labels => _labels ??= ReadLabels("suikoden1_rooms.txt");

    /// <summary>One of the hand-written lists built into the mod, "key = value" per line.</summary>
    internal static Dictionary<string, string> ReadLabels(string resource)
    {
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource);
        if (stream == null) { Plugin.Logger.LogWarning($"[Rooms] {resource} missing."); return labels; }
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is string line)
        {
            int eq = line.IndexOf('=');
            if (eq > 0 && line[0] != '#') labels[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
        }
        return labels;
    }

    private static bool _failed;

    private static string Failed(Exception e)
    {
        if (!_failed) Plugin.Logger.LogWarning($"[Rooms] {e}");
        _failed = true;
        return null;
    }

    private static int Int(object from, string name) => NavProbeShared.ToInt(UiText.Member(from, name));

    private static byte[] Bytes(object array)
    {
        if (array is not Il2CppStructArray<byte> a) return Array.Empty<byte>();
        var copy = new byte[a.Length];
        for (int i = 0; i < copy.Length; i++) copy[i] = a[i];
        return copy;
    }

    private static int[] Ints(object array)
    {
        if (array is not Il2CppStructArray<int> a) return Array.Empty<int>();
        var copy = new int[a.Length];
        for (int i = 0; i < copy.Length; i++) copy[i] = a[i];
        return copy;
    }
}
