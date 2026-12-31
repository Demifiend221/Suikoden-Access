using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace SuikodenAccess;

/// <summary>
/// Suikoden II's exits and what its people and objects are, from the event scripts
/// of the loaded area (EVENTCON.mdat, class MACHIDAT, asset name such as "vd01").
///
/// Only the loaded area is in memory, so what lies behind a door in another file is
/// looked up in suikoden2_rooms.txt. That list was worked out from where the
/// shopkeepers stand in all 236 areas; it holds our own words and no game text.
/// Area names are read from the game at run time.
///
/// Command lengths fit 19,675 of the 21,029 scripts to exactly their end. A walk
/// stops at anything it does not know.
/// </summary>
internal static class Gsd2Rooms
{
    internal sealed class Exit
    {
        public int X0, X1, Y0, Y1, Dir = -1;
        public string Name;
        public string To;                                // "va01.1", "world", or null when not known
        public int ToX, ToY;
        /// <summary>The story flags each script behind this exit asks for.</summary>
        internal readonly List<(int Byte, int Bit, bool Set)[]> Ways = new();
        /// <summary>At least one of its scripts would run now. A passage for one night of
        /// the story is there in the data all along, but stays shut.</summary>
        public bool Open => Ways.Count == 0 || Ways.Exists(w => w.All(f => Gsd2Story.IsSet((f.Byte, f.Bit)) == f.Set));
        public string Id => $"exit:{X0},{X1},{Y0},{Y1}";
    }

    // 0 south, 1 north, 2 west, 3 east: measured on doorways at map edges.
    internal static readonly string[] Compass = { "south", "north", "west", "east" };

    private const int FirstObject = 8;                   // slots 0 to 7 are the party
    private const int WorldMap = 11;                     // area numbers from here on are not towns

    private static readonly Dictionary<int, int> FormLength = new()
    {
        { 0, 0 }, { 1, 2 }, { 2, 2 }, { 3, 2 }, { 4, 2 }, { 5, 1 }, { 6, 1 }, { 7, 1 }, { 9, 1 }, { 10, 1 }, { 11, 1 },
        { 12, 1 }, { 13, 1 }, { 14, 2 }, { 15, 3 }, { 16, 2 }, { 18, 2 }, { 19, 1 }, { 20, 1 }, { 22, 1 }, { 23, 2 },
        { 24, 2 }, { 25, 1 }, { 26, 4 }, { 27, 2 }, { 28, 2 }, { 29, 2 }, { 30, 2 }, { 31, 4 }, { 33, 2 }, { 34, 2 },
        { 35, 2 }, { 36, 0 }, { 37, 4 }, { 38, 2 }, { 39, 1 }, { 40, 2 }, { 48, 3 },
    };

    // 30 (overlay), 96 (shop) and 123 (hour) carry their own counts and are handled in Walk.
    private static readonly Dictionary<int, int> Length = new()
    {
        { 0, 1 }, { 1, 1 }, { 2, 3 }, { 3, 2 }, { 4, 4 }, { 5, 4 }, { 6, 0 }, { 7, 0 }, { 8, 0 }, { 9, 2 }, { 10, 2 },
        { 11, 3 }, { 12, 3 }, { 13, 6 }, { 14, 6 }, { 15, 1 }, { 16, 0 }, { 17, 0 }, { 18, 1 }, { 19, 0 }, { 20, 1 },
        { 21, 1 }, { 22, 2 }, { 23, 2 }, { 24, 3 }, { 25, 4 }, { 26, 1 }, { 27, 2 }, { 28, 3 }, { 29, 1 }, { 31, 3 },
        { 32, 4 }, { 33, 6 }, { 34, 0 }, { 36, 1 }, { 37, 1 }, { 38, 0 }, { 39, 0 }, { 40, 5 }, { 41, 7 }, { 43, 2 },
        { 44, 0 }, { 45, 1 }, { 46, 0 }, { 47, 0 }, { 48, 7 }, { 49, 8 }, { 50, 0 }, { 51, 1 }, { 53, 3 }, { 54, 2 },
        { 55, 4 }, { 56, 7 }, { 57, 0 }, { 58, 0 }, { 59, 1 }, { 60, 0 }, { 62, 0 }, { 63, 7 }, { 64, 0 }, { 68, 5 },
        { 69, 1 }, { 70, 0 }, { 72, 0 }, { 73, 1 }, { 74, 1 }, { 76, 5 }, { 77, 4 }, { 80, 1 }, { 81, 0 }, { 83, 2 },
        { 84, 2 }, { 86, 5 }, { 88, 0 }, { 89, 3 }, { 90, 1 }, { 93, 3 }, { 94, 4 }, { 99, 2 }, { 100, 2 }, { 101, 2 },
        { 102, 1 }, { 104, 3 }, { 105, 3 }, { 106, 2 }, { 108, 1 }, { 109, 2 }, { 112, 8 }, { 114, 3 }, { 117, 0 },
        // 61, 110, 122 and 123 counted in the game's own handlers. Without them the entrances
        // behind a boat, a ladder or a change of the hour were missing.
        { 61, 2 }, { 110, 0 }, { 118, 5 }, { 119, 4 }, { 121, 1 }, { 122, 1 }, { 127, 3 }, { 128, 0 }, { 130, 1 }, { 133, 1 },
    };

    // The shop command's kinds. 34 to 37 are the castle's own: item or armor shop,
    // rune shop, scroll maker, blacksmith. 7 and 34 say what they sell (ShopKeeper).
    private static readonly Dictionary<int, string> Keeper = new()
    {
        { 7, "item shop keeper" }, { 9, "blacksmith" }, { 11, "appraiser" }, { 13, "rune shop keeper" },
        { 15, "innkeeper" }, { 31, "trader" }, { 34, "item shop keeper" },
        { 35, "rune shop keeper" }, { 36, "scroll maker" }, { 37, "blacksmith" },
    };

    private static string _file;                         // "vd01"
    private static int _map = -1;
    private static string _town;
    private static readonly List<Exit> _exits = new();
    private static readonly Dictionary<int, string> _objects = new();
    private static readonly Dictionary<int, int> _titles = new();   // slot -> text number
    private static readonly HashSet<int> _answers = new();          // slots with a talk event
    private static Dictionary<string, string> _labels;

    // ── answers ─────────────────────────────────────────────────────────────

    public static List<Exit> Exits(object ec) { Load(ec); return _exits; }

    /// <summary>What the person or object in this slot is, or null.</summary>
    public static string ObjectName(object ec, int slot)
    {
        Load(ec);
        if (_objects.TryGetValue(slot, out var name)) return name;
        if (!_titles.TryGetValue(slot, out int text)) return null;
        // Resolved late and once: the area's text may still be loading at first.
        string title = Title(Gsd1Rooms.FindText((uint)text));
        if (title != null) _objects[slot] = title;
        return title;
    }

    /// <summary>"va01.1", the area file and map the player is in, or null.</summary>
    public static string Room(object ec) { Load(ec); return _file == null ? null : $"{_file}.{_map}"; }

    /// <summary>Talking to this slot does something, so it is worth walking to.</summary>
    public static bool Answers(object ec, int slot) { Load(ec); return _answers.Contains(slot); }

    /// <summary>The room the player is in without the town, or null when it has no name.
    /// Named by the doorway one stands at, then by the map. One map often holds every
    /// house of a town: there the one doorway the player could walk to tells the house.</summary>
    public static string RoomName(object ec, int px, int py, Func<int, int, bool> canWalkTo)
    {
        Load(ec);
        if (_file == null) return null;
        string start = $"{_file}.{_map}:", near = null;
        int best = 4;
        var around = new HashSet<string>();
        foreach (var (key, label) in Labels)
        {
            if (!key.StartsWith(start, StringComparison.Ordinal)) continue;
            var at = key.Substring(start.Length).Split(',');
            if (at.Length != 2 || !int.TryParse(at[0], out int x) || !int.TryParse(at[1], out int y) || !canWalkTo(x, y)) continue;
            string name = label.Replace(MayBeEmpty, "");
            around.Add(name);
            int far = Math.Max(Math.Abs(x - px), Math.Abs(y - py));
            if (far < best) { best = far; near = name; }
        }
        if (near != null) return near;
        if (Labels.TryGetValue($"{_file}.{_map}", out var room)) return room;
        return around.Count == 1 ? around.First() : null;
    }

    /// <summary>What to call a room without a name.</summary>
    public static string Unnamed(object ec) { Load(ec); return _file == null || Labels.ContainsKey(_file) ? "another room" : $"area {_map + 1}"; }

    /// <summary>A doorway of this map that comes out here, in the same map.</summary>
    public static bool ComesOut(object ec, int x, int y)
    {
        string room = Room(ec);
        return _exits.Any(e => e.To == room && Math.Abs(e.ToX - x) <= 3 && Math.Abs(e.ToY - y) <= 3);
    }

    /// <summary>The town or dungeon without the room, or null.</summary>
    public static string TownName(object ec)
    {
        Load(ec);
        if (_file == null) return null;
        return _town ??= AreaName(NavProbeShared.ToInt(
            UiText.Member(UiText.Member(UiText.Member(ec, "mdat"), "msdat"), "name"))) ?? Called(_file);
    }

    // Sprites 1 to 173 are the named cast, and their names are texts 2 to 174 in
    // the same order: sprite 80 is Jowy, text 81. Everyone who introduces
    // themselves in the scripts agrees with this. Text 2 and 154 are placeholders.
    private const int LastCastSprite = 173;

    /// <summary>Who a person's sprite is, or null for an ordinary townsperson.
    /// Some areas also list names for their own sprites, soldiers for one.</summary>
    public static string PersonName(object ec, int sprite)
    {
        Load(ec);
        if (sprite <= 0) return null;
        if (_people.TryGetValue(sprite, out var known)) return known;
        int text = _localNames.TryGetValue(sprite, out int own) ? own
                 : sprite <= LastCastSprite && sprite is not (1 or 153) ? sprite + 1 : 0;
        string name = AreaName(text);
        // An empty answer may only mean the text is still loading, so it is not kept.
        if (name != null) _people[sprite] = name;
        return name;
    }

    private static readonly Dictionary<int, string> _people = new();
    private static readonly Dictionary<int, int> _localNames = new();   // sprite -> text number

    private static void ReadLocalNames(object mdat)
    {
        var tables = UiText.Member(UiText.Member(mdat, "etcdata"), "etc_epname");
        for (int i = 0; i < NavProbeShared.CountOf(tables); i++)
        {
            var rows = UiText.Member(UiText.Element(tables, i), "epname");
            for (int k = 0; k < NavProbeShared.CountOf(rows); k++)
            {
                var row = UiText.Element(rows, k);
                int sprite = NavProbeShared.ToInt(UiText.Member(row, "fpno")), text = NavProbeShared.ToInt(UiText.Member(row, "name"));
                if (sprite > 0 && text > 0) _localNames.TryAdd(sprite, text);
            }
        }
    }

    // ── loading ─────────────────────────────────────────────────────────────

    private static void Load(object ec)
    {
        try
        {
            var mdat = UiText.Member(ec, "mdat");
            if (mdat is UnityEngine.Object asset && asset == null) { Clear(); return; }   // unloaded, as in a battle
            string file = (mdat as UnityEngine.Object)?.name?.Replace("(Clone)", "").Trim().ToLowerInvariant();
            int map = NavProbeShared.ToInt(UiText.Member(ec, "mno"));
            if (string.IsNullOrEmpty(file) || map < 0) { Clear(); return; }
            if (file == _file && map == _map) return;
            Clear();
            _file = file;
            _map = map;
            Read(UiText.Member(mdat, "eventdata"));
            ReadLocalNames(mdat);
            Plugin.Logger.LogInfo($"[Rooms2] {_file}.{_map}: exits " +
                                  string.Join("; ", _exits.Select(e => $"({e.X0}-{e.X1},{e.Y0}-{e.Y1}) {e.Name}")) +
                                  " | objects " + string.Join("; ", _objects.Select(o => $"{o.Key} {o.Value}")));
        }
        catch (Exception e)
        {
            // The key is already set, so one bad map is reported once and stays unnamed.
            Plugin.Logger.LogWarning($"[Rooms2] {_file}.{_map}: {e}");
        }
    }

    private static void Clear()
    {
        _file = null; _map = -1; _town = null;
        _exits.Clear(); _pushes.Clear(); _objects.Clear(); _answers.Clear(); _titles.Clear(); _people.Clear(); _localNames.Clear();
    }

    /// <summary>Something to push: the script waits until it stands at a certain place.</summary>
    internal sealed class Push
    {
        public int Slot, Lo, Hi;
        public bool Sideways;                            // the place is a column, not a row
        public readonly List<(int Byte, int Bit)> On = new(), Off = new();
    }

    private static readonly List<Push> _pushes = new();
    public static List<Push> Pushes(object ec) { Load(ec); return _pushes; }

    // Condition 14 is slot and column, 15 slot and rows. The scripts of moving people use
    // them too, so only one that then sets the very flag it was waiting for counts.
    private static void ReadPush(List<int[]> form, List<int[]> com)
    {
        var at = form.FindAll(c => c[0] is 14 or 15);
        if (at.Count != 1 || form.Exists(c => c[0] is not (0 or 3 or 4 or 14 or 15))) return;
        var p = new Push { Slot = at[0][1], Sideways = at[0][0] == 14, Lo = at[0][2], Hi = at[0][0] == 14 ? at[0][2] : at[0][3] };
        foreach (var c in form)
            if (c[0] == 3) p.On.Add((c[1], c[2]));
            else if (c[0] == 4) p.Off.Add((c[1], c[2]));
        if (com.Exists(c => c[0] == 9 && p.Off.Contains((c[1], c[2])))) _pushes.Add(p);
    }

    private sealed class Door { public int X0, X1, Y0, Y1, Dir = -1, Area = -1, Town, Map, X, Y; public bool Other; public (int, int, bool)[] Flags; }

    private static void Read(object data)
    {
        var maps = UiText.Member(data, "mapeventdat");
        var blocks = UiText.Member(data, "sce_msg");
        int mapCount = NavProbeShared.CountOf(maps);
        if (_map >= mapCount) return;
        var events = UiText.Member(UiText.Element(maps, _map), "eventdat");
        int n = NavProbeShared.CountOf(events);

        var doors = new List<Door>();
        var approach = new List<(int X, int Y, int Area, int Town)>();   // the game starts loading the next area here
        for (int i = 0; i < n; i++)
        {
            var raw = UiText.Element(events, i);
            if (raw == null) continue;
            var form = Walk(Bytes(UiText.Member(raw, "eventForm")), FormLength, false);
            var com = Walk(Bytes(UiText.Member(raw, "eventCom")), Length, true);
            ReadPush(form, com);
            var talk = form.Find(c => c[0] == 5);
            if (talk != null) _answers.Add(talk[1]);
            if (talk != null && talk[1] >= FirstObject && IsSaveOrb(Bytes(UiText.Member(raw, "eventCom"))))
                _objects[talk[1]] = "save point";
            else if (talk != null) ReadObject(talk[1], com, blocks);

            var xs = form.Find(c => c[0] == 1) ?? Wide(form.Find(c => c[0] == 31));
            var ys = form.Find(c => c[0] == 2);
            if (xs == null || ys == null) continue;
            var facing = form.Find(c => c[0] == 9);
            var load = com.FindLast(c => c[0] == 31 && c[1] <= 3);
            var go = com.Find(c => (c[0] == 12 && c[1] < mapCount) || (c[0] == 32 && c[1] <= 3));
            go ??= CastleWay(Bytes(UiText.Member(raw, "eventCom")));
            if (go == null)
            {
                if (load != null) approach.Add((xs[1] + xs[2], ys[1] + ys[2], load[2], load[3]));
                continue;
            }
            bool same = go[0] == 12;
            doors.Add(new Door
            {
                X0 = Math.Min(xs[1], xs[2]), X1 = Math.Max(xs[1], xs[2]),
                Y0 = Math.Min(ys[1], ys[2]), Y1 = Math.Max(ys[1], ys[2]),
                Dir = facing != null && facing[1] <= 3 ? facing[1] : -1,
                Other = !same, Area = !same && load != null ? load[2] : -1, Town = !same && load != null ? load[3] : 0,
                Flags = form.Where(c => c[0] is 3 or 4).Select(c => (c[1], c[2], c[0] == 3)).ToArray(),
                Map = same ? go[1] : go[2], X = same ? go[2] : go[3], Y = same ? go[3] : go[4],
            });
        }

        foreach (var d in doors)
        {
            if (d.Other && d.Area < 0 && approach.Count > 0)
            {
                var a = approach.OrderBy(p => Math.Abs(p.X - d.X0 - d.X1) + Math.Abs(p.Y - d.Y0 - d.Y1)).First();
                d.Area = a.Area; d.Town = a.Town;
            }
            string to = Destination(d);
            // North into a building is a door; any other way out is just an exit.
            bool door = d.Dir == 1 && Labels.ContainsKey(_file) && Outdoors(_file, _map) &&
                        (to == "a building" || Labels.ContainsValue(to));
            string name = IsWorld(_file) ? to : (door ? "door to " : "exit to ") + to;
            var twin = _exits.Find(e => e.X0 == d.X0 && e.X1 == d.X1 && e.Y0 == d.Y0 && e.Y1 == d.Y1);
            // An empty shop's door can sit one tile off the open one's.
            twin ??= _exits.Find(e => e.X0 == d.X0 && e.X1 == d.X1 && Math.Abs(e.Y0 - d.Y0) <= 1 &&
                                      (e.Name.EndsWith(Empty, StringComparison.Ordinal) || to == Empty));
            if (twin != null) { twin.Ways.Add(d.Flags); if (twin.Name != name) twin.Name = Either(twin.Name, name); continue; }
            var exit = new Exit { X0 = d.X0, X1 = d.X1, Y0 = d.Y0, Y1 = d.Y1, Dir = d.Dir, Name = name,
                                  To = GoesTo(d), ToX = d.X, ToY = d.Y };
            exit.Ways.Add(d.Flags);
            _exits.Add(exit);
        }
        JoinStrips();
    }

    // The castle's shops, tavern and inn lead out to a map that depends on how far the
    // castle has grown: 111 fetches its size, 41 lists a label for each size, and 255
    // is a label, with the way out (32) after it.
    private static int[] CastleWay(byte[] b)
    {
        if (b.Length < 4 || b[0] != 111 || b[1] != 41) return null;
        int size = EVENTCON.game_work?.game_data?.base_lv ?? 0;
        if (size >= b[2] || 3 + size >= b.Length) return null;
        int label = b[3 + size], i = 3 + b[2];
        while (i + 1 < b.Length && !(b[i] == 255 && b[i + 1] == label)) i++;
        while (i + 1 < b.Length && b[i] == 255) i += 2;   // sizes that share a way out
        return i + 4 < b.Length && b[i] == 32 && b[i + 1] <= 3 ? new int[] { 32, b[i + 1], b[i + 2], b[i + 3], b[i + 4] } : null;
    }

    // Columns past 255 on the wide world maps: hundreds and the rest, twice.
    private static int[] Wide(int[] c) => c == null ? null : new[] { 1, c[1] * 100 + c[2], c[3] * 100 + c[4] };

    /// <summary>This is a region of the world map.</summary>
    public static bool OnWorldMap(object ec) { Load(ec); return IsWorld(_file); }
    private static bool IsWorld(string file) => file != null && file[0] == 'w';

    private static string GoesTo(Door d)
    {
        if (!d.Other) return $"{_file}.{d.Map}";
        if (d.Area == WorldMap + 1 && d.Town <= 10) return $"w{(char)('a' + d.Town)}.0";
        if (d.Area >= WorldMap) return "world";
        if (d.Area < 0) return null;
        // 250 and up mean "where the area begins", which is its first map.
        return $"v{(char)('a' + d.Area)}{d.Town + 1:00}.{(d.Map >= 200 ? 0 : d.Map)}";
    }

    // One doorway is often made of two or three touching strips. Strips in a line are
    // joined; otherwise the larger one stands for the doorway.
    private static void JoinStrips()
    {
        for (int i = 0; i < _exits.Count; i++)
            for (int k = _exits.Count - 1; k > i; k--)
            {
                Exit a = _exits[i], b = _exits[k];
                if (a.Name != b.Name || a.Dir != b.Dir || a.X0 > b.X1 + 1 || b.X0 > a.X1 + 1 ||
                    a.Y0 > b.Y1 + 1 || b.Y0 > a.Y1 + 1) continue;
                if ((a.X0 == b.X0 && a.X1 == b.X1) || (a.Y0 == b.Y0 && a.Y1 == b.Y1))
                {
                    a.X0 = Math.Min(a.X0, b.X0); a.X1 = Math.Max(a.X1, b.X1);
                    a.Y0 = Math.Min(a.Y0, b.Y0); a.Y1 = Math.Max(a.Y1, b.Y1);
                }
                else if ((b.X1 - b.X0 + 1) * (b.Y1 - b.Y0 + 1) > (a.X1 - a.X0 + 1) * (a.Y1 - a.Y0 + 1)) _exits[i] = b;
                _exits[i].Ways.AddRange((_exits[i] == a ? b : a).Ways);
                _exits.RemoveAt(k);
                k = _exits.Count;                        // the joined one may touch others now
            }
    }

    // The story can send one doorway to different places. Say so little rather than
    // something that may be wrong today, except at the castle's shops, which stand
    // empty until their keeper joins.
    private const string Empty = "empty room", MayBeEmpty = ", may be empty";

    private static string Either(string a, string b)
    {
        if (a.EndsWith(Empty, StringComparison.Ordinal)) (a, b) = (b, a);
        if (a.EndsWith(MayBeEmpty, StringComparison.Ordinal) &&
            (b.EndsWith(Empty, StringComparison.Ordinal) || a == b + MayBeEmpty)) return a;
        return b.EndsWith(Empty, StringComparison.Ordinal) && a != "exit" ? a + MayBeEmpty : "exit";
    }

    // A Journeyman Orb asks one yes or no question, then opens the save screen: the
    // choice (40 0 0 2 n 2 n 3), its jump (41 2 0 1 255 0) and command 70 with 0 or 1
    // and 1. Found by its bytes, because the choice's length is not certain. It fits
    // 13 objects in all areas; every place checked against a walkthrough had its orb.
    private static bool IsSaveOrb(byte[] b)
    {
        for (int i = 0; i + 23 < b.Length; i++)
        {
            if (b[i] != 40 || b[i + 1] != 0 || b[i + 2] != 0 || b[i + 3] != 2 || b[i + 5] != 2 || b[i + 7] != 3 ||
                b[i + 4] != b[i + 6] || b[i + 8] != 73 || b[i + 10] != 41 || b[i + 11] != 2 || b[i + 12] != 0 ||
                b[i + 13] != 1 || b[i + 14] != 255 || b[i + 15] != 0) continue;
            int at = i + 16 + (b[i + 16] == 54 ? 3 : b[i + 16] == 127 ? 4 : 99);
            return at + 2 < b.Length && b[at] == 70 && b[at + 1] <= 1 && b[at + 2] == 1;
        }
        return false;
    }

    private static void ReadObject(int slot, List<int[]> com, object blocks)
    {
        if (slot < FirstObject) return;
        var shop = com.Find(c => c[0] == 96);
        if (shop != null && Keeper.TryGetValue(shop[1], out var keeper))
        {
            if (shop[1] is 7 or 34 && shop.Length > 8 && shop[8] == 1) keeper = "armor shop keeper";
            // Talking across a counter uses the counter's slot; the command names the person.
            _objects[shop[2] >= FirstObject ? shop[2] : slot] = keeper;
            return;
        }
        // A chest hides its closed picture, shows the open one and plays the chest sound.
        if (com.Exists(c => c[0] == 101 && c[1] == 4 && c[2] == 7) && com.Exists(c => c[0] == 1 && c[1] == slot))
        {
            var open = com.Find(c => c[0] == 0);
            if (open != null)
            {
                _objects[slot] = "treasure chest";
                _objects[open[1]] = "opened treasure chest";
            }
            return;
        }
        // Signs: a lone message. Kept by number and only used if it reads as a heading.
        if (com.Count != 1 || com[0][0] is not (23 or 24)) return;
        int block = com[0][0] == 24 ? com[0][2] : 0, line = com[0][^1];
        if (UiText.Member(UiText.Element(blocks, block), "msg_index") is not object list) return;
        if (line >= NavProbeShared.CountOf(list) || _file.Length != 4) return;
        int number = NavProbeShared.ToInt(UiText.Element(list, line));
        if (number > 0 && int.TryParse(_file.Substring(2), out int town))
            _titles.TryAdd(slot, (1001 + _file[1] - 'a') * 1000000 + town * 10000 + number);
    }

    private static List<int[]> Walk(byte[] b, Dictionary<int, int> lengths, bool commands)
    {
        int end = b.Length;
        while (end > 0 && b[end - 1] == 0xcc) end--;
        while (end > 1 && b[end - 2] == 0xff && b[end - 1] == 0xfe) end -= 2;
        var found = new List<int[]>();
        for (int i = 0; i < end;)
        {
            int op = b[i], w;
            if (commands && op is 30 or 96)
            {
                int head = op == 30 ? 2 : 7;              // the last of these is the count of what follows
                if (i + head >= end) break;
                w = head + b[i + head];
            }
            else if (commands && op == 123 && i + 1 < end) w = b[i + 1] == 0 ? 2 : 3;
            else if (!lengths.TryGetValue(op, out w)) break;
            if (i + w >= end) break;
            var c = new int[w + 1];
            for (int k = 0; k <= w; k++) c[k] = b[i + k];
            found.Add(c);
            i += w + 1;
        }
        return found;
    }

    // ── names ───────────────────────────────────────────────────────────────

    private static string Destination(Door d)
    {
        if (d.Other && d.Area >= WorldMap) return "the world map";
        if (d.Other && d.Area < 0) return "another area";
        string file = d.Other ? $"v{(char)('a' + d.Area)}{d.Town + 1:00}" : _file;
        if (Labels.TryGetValue($"{file}.{d.Map}:{d.X},{d.Y}", out var label)) return label;

        bool town = Labels.ContainsKey(_file), outdoors = Outdoors(file, d.Map);
        if (!d.Other && d.Map == _map && !outdoors) return "another room";   // stairs and doors within one map
        if (!outdoors && Labels.TryGetValue($"{file}.{d.Map}", out label)) return label;
        if (file != _file)
        {
            string there = FileName(file), here = FileName(_file);
            if (there == null) return "another area";
            if (there != here) return there;
        }
        if (!town) return $"area {d.Map + 1}";
        if (outdoors) return Outdoors(_file, _map) ? "another part of town" : "outside";
        return Outdoors(_file, _map) ? "a building" : "another room";
    }

    private static bool Outdoors(string file, int map) =>
        Labels.TryGetValue($"{file}.{map}", out var kind) && kind == "outside";

    // The number of an area's name is only in memory for the loaded area, so the
    // list carries it for the others: "vd01 name = 356".
    internal static string FileName(string file) => Called(file) ??
        (Labels.TryGetValue(file + " name", out var id) && int.TryParse(id, out int number) ? AreaName(number) : null);

    // Areas the game itself leaves unnamed: "vb14 called = Mercenary Fortress".
    private static string Called(string file) => Labels.TryGetValue(file + " called", out var name) ? name : null;

    private static string AreaName(int number)
    {
        string text = number > 0 ? Gsd1Rooms.FindText((uint)number)?.Replace("∠", " ").Trim() : null;
        return string.IsNullOrEmpty(text) || text == "None" ? null : text;
    }

    private static string Title(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string line = text.Trim();
        if (line.Length > 30 || line.IndexOfAny(new[] { '∠', '∨', '♂', '☆', '◎', '\n', '.', '!', '?', ',' }) >= 0) return null;
        return char.IsUpper(line[0]) ? line : null;
    }

    private static Dictionary<string, string> Labels => _labels ??= Gsd1Rooms.ReadLabels("suikoden2_rooms.txt");

    private static byte[] Bytes(object array)
    {
        if (array is not Il2CppStructArray<byte> a) return Array.Empty<byte>();
        var copy = new byte[a.Length];
        for (int i = 0; i < copy.Length; i++) copy[i] = a[i];
        return copy;
    }
}
