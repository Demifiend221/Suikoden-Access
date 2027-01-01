using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Reflection;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SuikodenAccess;

// ─────────────────────────────────────────────────────────────────────────────
// GSD2 PATHFINDING — Suikoden 2. TRUE A*, built on the rule measured 2026-09-29
// (handoff §12–§13). Suikoden 1's Gsd1Path is the model.
//
// THE COLLISION RULE, and what each half was scored against
//
//   blocked(x, y) = Func1(x, y) || objectMask(x, y) || person(x, y)
//
//   Func1       EVENTCON.EventMapAtariCheckFunc1(0, 0, ref RECT{8x, 8y, 8, 8})
//               != 0. The map's TERRAIN, for ANY cell - the GSD2 counterpart of
//               GSD1's GNDAtariCheck. dir/w/h make no difference; the answer is
//               about the cell containing (rec.x, rec.y). 0 inconsistencies
//               across nine overlapping 21x21 windows.
//   objectMask  each TATEMONO's pattern atari_data, a per-8x8-cell bitmask,
//               rows counted UP from the object's base: cell (map_x + c,
//               map_y - r). The GSD2 counterpart of BLDAtariCheck. The x anchor
//               is ambiguous by one cell, so BOTH anchors are used - the union
//               is still walk-clean and is what explained every refusal.
//   person      displayed people are the ENTITY channel (§11.2): Func1 does not
//               see them. Blocked from their live positions; footprint per
//               §11.2, widened by the paired otyp=4's height.
//
//   Scored on the camp: 0 of 648 walked cells called blocked; 50 of 50 cardinal
//   terrain refusals explained. The player's footprint is ONE cell.
//
// MOVEMENT is 8-way, measured: a diagonal is refused iff its destination is
// blocked or BOTH side cells are. The engine lets the player cut past a single
// solid corner (59 observed), so the search does too - refusing it would make
// routes longer than the ones the player can actually walk.
//
// SAFETY. Func1 is CALLED, never patched (approved 2026-09-28). It writes
// movement state (currentMoveDir / wallMoveDir / isMoveChanged) but never the
// position; the next frame recomputes it. Calls happen only on P, are cached
// per request, and Gsd2Walk is quarantined afterwards so the write can never
// become a [BLOCKED] row.
//
// SELF-CHECK: the player is standing somewhere walkable, so if the object layer
// calls the player's own cell blocked, that layer is dropped for the request. The
// terrain rule does call some doorways solid (the camp tents), and those are left
// as they were entered, so that alone does not stop a route.
//
// GOAL. A route ends on a free cell BESIDE the target (any cell touching a
// person's footprint, or an object's cell), found by one multi-goal search so it
// is the nearest such cell by route, and ends with the way to face.
//
// UNITS. One grid cell is px - EVENT_POS/8, half a tile - which is the grid the
// engine itself steps on (isOnGrid / isCheckNextGrid). Routes are spoken in
// those cells as "steps".
//
// KEYS (as Suikoden 1)
//   J / L        previous / next target        K        read current target
//   Shift+J / L  cycle category                P        pathfind, speak route
//   Shift+P      walk there (Gsd2AutoWalk.cs)
//   Shift+K      name the selected target (typed; kept in suikoden2_npc_names.txt)
//
// TARGETS are the DISPLAYED entities only (disp=1). A target is what the player
// named it with Shift+K (Gsd2Names), else what the game's data says it is
// (Gsd2Rooms), else "person 1..n".
// ─────────────────────────────────────────────────────────────────────────────
internal static partial class Gsd2Path
{
    public static bool Enabled = true;

    private const BindingFlags ANY = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

    private static object _ec;

    // ── collision: Func1 ────────────────────────────────────────────────────
    private static MethodInfo _f1;
    private static Type _rectType;
    private static FieldInfo _rx, _ry, _rw, _rh;
    private static readonly Dictionary<int, bool> _terrain = new Dictionary<int, bool>();
    private static int _f1Calls, _f1Throws;
    private static string _f1FirstThrow;

    private static bool BindFunc1(object ec)
    {
        if (_f1 != null) return true;
        for (var t = ec.GetType(); t != null && _f1 == null; t = t.BaseType)
            foreach (var m in t.GetMethods(ANY | BindingFlags.DeclaredOnly))
                if (m.Name == "EventMapAtariCheckFunc1" && m.GetParameters().Length == 3 && m.GetParameters()[2].ParameterType.IsByRef)
                { _f1 = m; break; }
        if (_f1 == null) { Plugin.Logger.LogWarning("[Nav2] EventMapAtariCheckFunc1(int,int,ref RECT) not found - no terrain."); return false; }
        _rectType = _f1.GetParameters()[2].ParameterType.GetElementType();
        _rx = _rectType.GetField("x"); _ry = _rectType.GetField("y"); _rw = _rectType.GetField("w"); _rh = _rectType.GetField("h");
        if (_rx == null || _ry == null || _rw == null || _rh == null)
        { Plugin.Logger.LogWarning($"[Nav2] {_rectType.FullName} lacks x/y/w/h - no terrain."); _f1 = null; return false; }
        return true;
    }

    private static bool Terrain(int x, int y)
    {
        int key = (x << 16) | (y & 0xffff);
        if (_terrain.TryGetValue(key, out bool b)) return b;
        var r = Activator.CreateInstance(_rectType);
        _rx.SetValue(r, 8 * x); _ry.SetValue(r, 8 * y); _rw.SetValue(r, 8); _rh.SetValue(r, 8);
        _f1Calls++;
        try { b = Convert.ToInt32(_f1.Invoke(_ec, new object[] { 0, 0, r })) != 0; }
        catch (Exception e)
        {
            // An unanswerable cell is SOLID: open space the router invents walks
            // a blind player into a wall.
            _f1Throws++; _f1FirstThrow ??= (e.InnerException ?? e).Message; b = true;
        }
        _terrain[key] = b;
        return b;
    }

    // ── collision: object masks (per map, static) ───────────────────────────
    private static string _maskFor;
    private static readonly HashSet<int> _objMask = new HashSet<int>();
    private static int _maskObjects, _maskUnresolved;

    private static void BuildObjectMask(object ec, string mapKey)
    {
        if (_maskFor == mapKey) return;
        _maskFor = mapKey; _objMask.Clear(); _maskObjects = 0; _maskUnresolved = 0;
        try
        {
            var mdat = Val(ec, "mdat");
            var arr = Val(mdat, "map");
            int cnt = NavProbeShared.CountOf(arr), mno = Get(ec, "mno");
            var map = UiText.Element(arr, (mno >= 0 && mno < cnt) ? mno : 0);
            var tds = Val(map, "tatemono_data");
            var opd = Val(map, "machi_opd");
            var anim = Val(opd, "anime_table");
            var pats = Val(opd, "pattern_table");
            int n = NavProbeShared.CountOf(tds);
            for (int i = 0; i < Math.Max(n, 0); i++)
            {
                var td = UiText.Element(tds, i);
                int mx = Get(td, "map_x"), my = Get(td, "map_y");
                object ptn = null;
                try
                {
                    var an = UiText.Element(anim, Get(td, "anime_no"));
                    var tim = UiText.Element(Val(an, "timer_table"), 0);
                    ptn = UiText.Element(pats, Get(tim, "pattern_no"));
                }
                catch { }
                if (ptn == null || mx == int.MinValue) { _maskUnresolved++; continue; }
                int cw = Get(ptn, "size_x") / 8, ch = Get(ptn, "size_y") / 8;
                var ad = Val(ptn, "atari_data");
                int adn = NavProbeShared.CountOf(ad);
                if (cw <= 0 || ch <= 0 || adn <= 0) { _maskUnresolved++; continue; }
                var bytes = new int[adn];
                for (int j = 0; j < adn; j++) bytes[j] = NavProbeShared.ToInt(UiText.Element(ad, j)) & 0xff;
                _maskObjects++;
                for (int r = 0; r < ch; r++)
                    for (int c = 0; c < cw; c++)
                    {
                        int bit = r * cw + c;
                        if (bit / 8 >= adn) continue;
                        if (((bytes[bit / 8] >> (7 - bit % 8)) & 1) == 0) continue;
                        int cx = mx + c, cy = my - r;
                        _objMask.Add(Key(cx, cy));
                        _objMask.Add(Key(cx + 1, cy));   // the other x anchor (§12.1)
                    }
            }
        }
        catch (Exception e) { Plugin.Logger.LogWarning($"[Nav2] object mask failed on {mapKey}: {e.Message}"); }
        Plugin.Logger.LogInfo($"[Nav2] object mask for {mapKey}: {_objMask.Count} cells from {_maskObjects} objects ({_maskUnresolved} unresolved).");
    }

    // ── collision: people (live) ────────────────────────────────────────────
    private static readonly HashSet<int> _people = new HashSet<int>();

    private static readonly HashSet<int> _boxes = new HashSet<int>();
    private static bool _useBoxes = true;

    private static void BuildPeople(object ec)
    {
        _people.Clear(); _boxes.Clear();
        _useBoxes = true;
        var eh = Val(ec, "ehuman");
        int n = NavProbeShared.CountOf(eh);
        for (int i = 1; i < Math.Max(n, 0); i++)
        {
            AddFootprint(eh, i, _people);
            if (Box(eh, i) is { } b) AddBox(b, _boxes);
        }
        AddPushBoxes(ec, eh, _boxes);
    }

    // A displayed otyp=4 slot with a size is an invisible solid box, which many
    // people stand in and which answers when they are talked to. Measured in play on
    // a 32x16 box at (8,21): the player is stopped at columns 8 to 12 and down to
    // row 24, so one column and two rows more than its size.
    private static (int X0, int Y0, int X1, int Y1)? Box(object eh, int i)
    {
        var h = UiText.Element(eh, i);
        if (h == null || Get(h, "otyp") != 4 || Get(h, "disp") != 1) return null;
        int w = Get(h, "w") / 8, t = Get(h, "h") / 8;
        if (w <= 0 || t <= 0) return null;
        int x = PosPx(Val(h, "x")), y = PosPx(Val(h, "y"));
        return x == int.MinValue || IsParked(x, y) ? null : (x, y, x + w, y + t + 1);
    }

    /// <summary>The middle of an invisible box, which is where it is spoken to; null for anything else.</summary>
    private static (int X, int Y)? Middle(int slot)
    {
        if (slot < 1 || Box(Val(_ec, "ehuman"), slot) is not { } b) return null;
        return ((b.X0 + b.X1) / 2, b.Y0 + (b.Y1 - b.Y0 - 1) / 2 + 1);
    }

    private static void AddBox((int X0, int Y0, int X1, int Y1) b, HashSet<int> into)
    {
        for (int y = b.Y0; y <= b.Y1; y++)
            for (int x = b.X0; x <= b.X1; x++) into.Add(Key(x, y));
    }

    // The box a person stands in belongs to them: a route ends beside it.
    private static void AddOwnBox(object eh, int x, int y, HashSet<int> into)
    {
        int n = NavProbeShared.CountOf(eh);
        for (int i = 1; i < n; i++)
            if (Box(eh, i) is { } b && x >= b.X0 && x <= b.X1 && y >= b.Y0 && y <= b.Y1) { AddBox(b, into); return; }
    }

    // The cells a displayed person occupies, for collision and as the thing a
    // route must end BESIDE. Hidden (disp=0) slots are not on the map: the
    // phantom 'character N' at (47,85) in the 2026-09-29 test was one.
    //   otyp=1  its own cell.
    //   otyp=2  one cell either side on its row (§11.2), and the rows below as
    //           tall as its otyp=4 partner (the (56,64) person with a 16x16
    //           partner also blocks the row below).
    private static void AddFootprint(object eh, int i, HashSet<int> into)
    {
        var h = UiText.Element(eh, i);
        if (h == null || Get(h, "disp") != 1) return;
        int otyp = Get(h, "otyp");
        if (otyp != 1 && otyp != 2) return;
        int x = PosPx(Val(h, "x")), y = PosPx(Val(h, "y"));
        if (x == int.MinValue || IsParked(x, y)) return;
        if (otyp == 1) { into.Add(Key(x, y)); return; }
        int rows = 1;
        var partner = UiText.Element(eh, i + 1);
        if (partner != null && Get(partner, "otyp") == 4) rows = Math.Max(1, Get(partner, "h") / 8);
        for (int dy = 0; dy < rows; dy++)
            for (int dx = -1; dx <= 1; dx++) into.Add(Key(x + dx, y + dy));
    }

    // ── the rule ────────────────────────────────────────────────────────────
    private static int _mapW = 120, _mapH = 120;
    private static bool _useObjects = true;
    private static int _blkTerrain, _blkObject, _blkPeople;

    private static bool Blocked(int x, int y)
    {
        if (x < 0 || y < 0 || x >= _mapW || y >= _mapH) return true;
        int k = Key(x, y);
        if (_avoid.Contains(k) || _towns.Contains(k)) return true;
        if (_people.Contains(k) || (_useBoxes && _boxes.Contains(k))) { _blkPeople++; return true; }
        if (_useObjects && _objMask.Contains(k)) { _blkObject++; return true; }
        if (Terrain(x, y)) { _blkTerrain++; return true; }
        return false;
    }

    private static int Key(int x, int y) => (x << 16) | (y & 0xffff);

    // ── A* ──────────────────────────────────────────────────────────────────
    // 0=N 1=NE 2=E 3=SE 4=S 5=SW 6=W 7=NW
    private static readonly int[] DX = { 0, 1, 1, 1, 0, -1, -1, -1 };
    private static readonly int[] DY = { -1, -1, 0, 1, 1, 1, 0, -1 };
    private static readonly string[] DName = { "north", "northeast", "east", "southeast", "south", "southwest", "west", "northwest" };

    private sealed class Node { public int X, Y, G, F; public Node Parent; }

    // ONE search to the nearest of several goal cells: the shortest route to any
    // cell beside the target, not the first goal (by straight-line distance) that
    // happens to be reachable.
    private static List<Node> FindPath(int sx, int sy, List<(int X, int Y)> goals, int margin = 40)
    {
        var goalKeys = new HashSet<int>();
        int minX = sx, maxX = sx, minY = sy, maxY = sy;
        foreach (var (gx, gy) in goals)
        {
            if (Blocked(gx, gy)) continue;
            goalKeys.Add(Key(gx, gy));
            minX = Math.Min(minX, gx); maxX = Math.Max(maxX, gx);
            minY = Math.Min(minY, gy); maxY = Math.Max(maxY, gy);
        }
        if (goalKeys.Count == 0) return null;
        var live = goals.FindAll(g => goalKeys.Contains(Key(g.X, g.Y)));
        minX = Math.Max(0, minX - margin); maxX = Math.Min(_mapW - 1, maxX + margin);
        minY = Math.Max(0, minY - margin); maxY = Math.Min(_mapH - 1, maxY + margin);

        // Open set ordered by (F, insertion order): lowest F, earliest on a tie -
        // what a linear scan of a list picks, in O(log n) instead of O(n).
        var open = new PriorityQueue<Node, (int, int)>();
        int seq = 0;
        var best = new Dictionary<int, Node>();
        var closed = new HashSet<int>();
        var start = new Node { X = sx, Y = sy, G = 0, F = Heuristic(sx, sy, live) };
        open.Enqueue(start, (start.F, seq++)); best[Key(sx, sy)] = start;

        int guard = 0;
        while (open.Count > 0)
        {
            if (++guard > 80000) return null;   // never hang the game thread
            var cur = open.Dequeue();
            if (goalKeys.Contains(Key(cur.X, cur.Y))) return Rebuild(cur);
            if (!closed.Add(Key(cur.X, cur.Y))) continue;

            for (int d = 0; d < 8; d++)
            {
                int nx = cur.X + DX[d], ny = cur.Y + DY[d];
                if (nx < minX || nx > maxX || ny < minY || ny > maxY) continue;
                if (closed.Contains(Key(nx, ny))) continue;
                if (Blocked(nx, ny)) continue;
                bool diag = DX[d] != 0 && DY[d] != 0;
                bool pinched = false;
                if (diag)
                {
                    bool a = Blocked(cur.X + DX[d], cur.Y), b = Blocked(cur.X, cur.Y + DY[d]);
                    if (a && b) continue;
                    pinched = a || b;                    // the game may slide past the corner instead
                }

                int ng = cur.G + (diag ? pinched ? 34 : 14 : 10);
                if (best.TryGetValue(Key(nx, ny), out var seen) && ng >= seen.G) continue;
                var node = new Node { X = nx, Y = ny, G = ng, F = ng + Heuristic(nx, ny, live), Parent = cur };
                best[Key(nx, ny)] = node;
                open.Enqueue(node, (node.F, seq++));
            }
        }
        return null;
    }

    // Octile distance to the NEAREST goal: admissible for 8-way movement costing
    // 10 / 14, so the first goal reached is the closest by route.
    private static int Heuristic(int x, int y, List<(int X, int Y)> goals)
    {
        int h = int.MaxValue;
        foreach (var (gx, gy) in goals)
        {
            int dx = Math.Abs(x - gx), dy = Math.Abs(y - gy);
            h = Math.Min(h, 10 * Math.Max(dx, dy) + 4 * Math.Min(dx, dy));
        }
        return h;
    }

    private static List<Node> Rebuild(Node n)
    {
        var path = new List<Node>();
        for (var c = n; c != null; c = c.Parent) path.Add(c);
        path.Reverse();
        return path;
    }

    private static string Describe(List<Node> path)
    {
        if (path == null || path.Count < 2) return "you are next to it";
        var parts = new List<string>();
        int runDir = -1, runLen = 0;
        for (int i = 1; i < path.Count; i++)
        {
            int dx = Math.Sign(path[i].X - path[i - 1].X), dy = Math.Sign(path[i].Y - path[i - 1].Y);
            int dir = -1;
            for (int d = 0; d < 8; d++) if (DX[d] == dx && DY[d] == dy) { dir = d; break; }
            if (dir < 0) continue;
            if (dir == runDir) runLen++;
            else
            {
                if (runLen > 0) parts.Add($"{Directions.Word(DName[runDir])} {runLen}");
                runDir = dir; runLen = 1;
            }
        }
        if (runLen > 0) parts.Add($"{Directions.Word(DName[runDir])} {runLen}");
        return string.Join(", ", parts);
    }

    // Which way to face at the end of the route: toward the target's footprint,
    // a cardinal direction when one is available (8-way facing exists, but
    // talking has only been seen done square-on).
    private static string Facing(int x, int y, HashSet<int> footprint)
    {
        foreach (int d in new[] { 0, 2, 4, 6, 1, 3, 5, 7 })
            if (footprint.Contains(Key(x + DX[d], y + DY[d]))) return Directions.Word(DName[d]);
        return null;
    }

    // ── targets ─────────────────────────────────────────────────────────────
    private enum Category { All = 0, People = 1, Objects = 2, Exits = 3, Story = 4, Count = 5 }
    private static readonly string[] CatNames = { "All", "People", "Objects", "Exits", "Story" };

    private sealed class Target { public string Id, Name, Key, Sig; public int X, Y, Slot, Push = -1; public Category Cat; public bool Named, Away, Person, Zone; public Gsd2Rooms.Exit Exit; }

    private static List<Target> _targets = new List<Target>();
    private static int _index = -1;
    private static string _selectedId, _listedMap;
    private static Category _category = Category.All;
    private static string _loggedFor;

    // otyp=33..36 style parked slots sit at (16,16): unused, not a destination.
    private static bool IsParked(int x, int y) => x == 16 && y == 16;

    private static void RefreshTargets(object ec)
    {
        _targets.Clear();
        ReadMapSize(ec);
        var eh = Val(ec, "ehuman");
        int n = NavProbeShared.CountOf(eh);
        var log = new System.Text.StringBuilder();
        string mk = Gsd2Walk.CurrentMapKey;
        for (int i = 1; i < Math.Max(n, 0); i++)
        {
            var h = UiText.Element(eh, i);
            if (h == null) continue;
            int otyp = Get(h, "otyp");
            if (otyp == 255 || otyp == int.MinValue) continue;
            int x = PosPx(Val(h, "x")), y = PosPx(Val(h, "y"));
            if (x == int.MinValue || IsParked(x, y) || x < 0 || y < 0 || x >= _mapW || y >= _mapH) continue;
            int disp = Get(h, "disp");
            string sig = Signature(h, otyp);
            // The sprite fields are logged so a later session can measure which
            // of them hold still for one occupant and change with another.
            log.Append($" [{i} otyp={otyp} disp={disp} ({x},{y}) sig={sig} ano={Get(h, "ano")} eano={Get(h, "eano")} fpno={Get(h, "fpno")} ityp={Get(h, "ityp")} tdat={Get(h, "tdat")}]");

            // Only what is on screen is a destination. disp=0 slots are hidden
            // (the 2026-09-29 phantom), and a displayed otyp=4 is the second half
            // of the otyp=2 person beside it, not someone else.
            // EventHumanNameGet is not used: called with the slot it returned the
            // recruitable-character roster by index. The sprite number names the
            // person instead (Gsd2Rooms.PersonName).
            if (disp != 1) continue;
            Category cat;
            if (otyp == 1 || otyp == 2) cat = Category.People;
            else if (otyp == 3) cat = Category.Objects;
            else if (otyp != 4) continue;
            else cat = Category.Objects;
            string known = Gsd2Rooms.ObjectName(ec, i);
            if (otyp == 4 && known == null) continue;   // the second half of a person, or scenery
            // Scenes put a second picture of the player where the player stands.
            if (cat == Category.People && x == Get(ec, "px") && y == Get(ec, "py")) continue;
            if (known != null && (known == "save point" || known.EndsWith("treasure chest", StringComparison.Ordinal))) cat = Category.Objects;
            if (Middle(i) is { } mid) (x, y) = mid;
            if (_category != Category.All && cat != _category) continue;
            // Flames, tables and other scenery nobody can use are not destinations.
            bool answers = Gsd2Rooms.Answers(ec, i);
            if (cat == Category.Objects && known == null && !answers &&
                Gsd2Names.Get(mk == null ? null : $"{mk}:{i}", sig) == null) continue;
            string key = mk == null ? null : $"{mk}:{i}";
            string given = Gsd2Names.Get(key, sig);
            string who = given == null && cat == Category.People ? Gsd2Rooms.PersonName(ec, Get(h, "fpno")) : null;
            string name = given ?? (who != null && known != null ? $"{who}, {known}" : who ?? known) ??
                          (cat == Category.People ? "person" : "something to examine");
            _targets.Add(new Target { Id = $"{i}", Name = name, Key = key, Sig = sig, Named = given != null,
                                      X = x, Y = y, Slot = i, Cat = cat });
        }
        if (_category == Category.All || _category == Category.Exits)
            foreach (var e in Gsd2Rooms.Exits(ec).Where(e => e.Open))
            {
                var (ex, ey) = NearestCell(e, Get(ec, "px"), Get(ec, "py"));
                string key = mk == null ? null : $"{mk}:{e.Id}";
                string given = Gsd2Names.Get(key, "exit");
                _targets.Add(new Target { Id = e.Id, Name = given ?? e.Name, Key = key, Sig = "exit", Named = given != null,
                                          X = ex, Y = ey, Slot = -1, Cat = Category.Exits, Exit = e });
            }
        if (_category == Category.All || _category == Category.Story) { AddPushes(ec, eh); AddStory(ec, eh); }
        if (mk != _loggedFor) { _loggedFor = mk; Plugin.Logger.LogInfo($"[Nav2] entities on {mk}:{log}"); }

        // Nearest first, so J/L walk outward from the player.
        int px = Get(ec, "px"), py = Get(ec, "py");
        // Several tents or rooms can share one map: what cannot be walked to comes last.
        foreach (var t in _targets) t.Away = OutOfReach(t);
        // A town with two ways in is one place on the world map: the nearer one.
        if (Gsd2Rooms.OnWorldMap(ec))
            _targets.RemoveAll(t => t.Cat == Category.Exits && t.Exit.To != null && !t.Named &&
                                    _targets.Exists(o => o != t && o.Cat == Category.Exits && o.Exit.To == t.Exit.To &&
                                                         (Dist(o.X, o.Y, px, py), o.Id).CompareTo((Dist(t.X, t.Y, px, py), t.Id)) < 0));
        // The way out of the tent next door is only noise when this one has its own.
        _targets.RemoveAll(t => t.Away && t.Exit?.To != null && t.Cat == Category.Exits && !t.Named &&
                                _targets.Exists(o => !o.Away && o.Cat == Category.Exits && o.Exit.To == t.Exit.To));
        _targets.Sort((a, b) => (a.Cat == Category.Story) != (b.Cat == Category.Story) ? (a.Cat == Category.Story ? -1 : 1) :
                                a.Away != b.Away ? a.Away.CompareTo(b.Away)
                                                 : Dist(a.X, a.Y, px, py).CompareTo(Dist(b.X, b.Y, px, py)));
        NumberRepeatedNames();

        int found = _selectedId == null ? -1 : _targets.FindIndex(t => t.Id == _selectedId);
        // The next story step stays selected as it moves on, and a new room starts at the top.
        if (found < 0 && _selectedId != null && (_selectedId.StartsWith("story:", StringComparison.Ordinal) || mk != _listedMap)) _index = 0;
        _listedMap = mk;
        _index = found >= 0 ? found : (_targets.Count > 0 ? Math.Max(0, Math.Min(_index, _targets.Count - 1)) : -1);
    }

    // ── where the story goes on ─────────────────────────────────────────────

    private static string StepWord(StoryGuide.Step s) => s.Sure ? "next story step" : "possible story step";

    // Boxes that still have to be pushed somewhere, with the way and the distance.
    private static void AddPushes(object ec, object eh)
    {
        foreach (var group in Gsd2Rooms.Pushes(ec).Where(p => p.On.All(Gsd2Story.IsSet) && !p.Off.Any(Gsd2Story.IsSet)).GroupBy(p => p.Slot))
        {
            var h = UiText.Element(eh, group.Key);
            int x = PosPx(Val(h, "x")), y = PosPx(Val(h, "y"));
            if (h == null || Get(h, "disp") != 1 || Get(h, "otyp") != 3 || x < 0 || y < 0 || IsParked(x, y)) continue;
            int Off(Gsd2Rooms.Push p) { int v = p.Sideways ? x : y; return v < p.Lo ? p.Lo - v : v > p.Hi ? p.Hi - v : 0; }
            var goal = group.OrderBy(p => Math.Abs(Off(p))).First();
            int far = Off(goal);
            if (far == 0) continue;
            int dir = goal.Sideways ? (far > 0 ? 2 : 6) : far > 0 ? 4 : 0;
            _targets.Add(new Target { Id = $"push:{group.Key}", Slot = group.Key, X = x, Y = y, Cat = Category.Story, Push = dir,
                                      Name = $"next story step: push this box {Math.Abs(far)} {Directions.Word(DName[dir])}" });
        }
    }

    // Measured in play in the fortress storeroom: a box at (168,206) stops the player at
    // columns 168 to 171 and rows 203 to 206. It can be pushed in all four directions.
    private const int PushSize = 4;
    private static void AddPushBoxes(object ec, object eh, HashSet<int> into)
    {
        foreach (int slot in Gsd2Rooms.Pushes(ec).Select(p => p.Slot).Distinct())
        {
            var h = UiText.Element(eh, slot);
            int x = PosPx(Val(h, "x")), y = PosPx(Val(h, "y"));
            if (h != null && Get(h, "disp") == 1 && Get(h, "otyp") == 3 && x >= 0 && y >= 0 && !IsParked(x, y)) AddBox((x, y - PushSize + 1, x + PushSize - 1, y), into);
        }
    }

    // Where to stand to push: on the far side from where it has to go.
    private static IEnumerable<List<(int X, int Y)>> PushSpots(Target t)
    {
        for (int back = 1; back <= 4; back++)
        {
            var spots = new List<(int X, int Y)>();
            for (int i = 1; i < PushSize - 1; i++)       // not its corners
                spots.Add(t.Push switch
                {
                    0 => (t.X + i, t.Y + back),
                    4 => (t.X + i, t.Y - PushSize + 1 - back),
                    2 => (t.X - back, t.Y - i),
                    _ => (t.X + PushSize - 1 + back, t.Y - i),
                });
            yield return spots;
        }
    }

    /// <summary>The next story scene as a target: the place or person in this room,
    /// or the exit to take when it plays somewhere else.</summary>
    private static void AddStory(object ec, object eh)
    {
        string room = Gsd2Rooms.Room(ec);
        var steps = Gsd2Story.Guide.Next(room);
        if (steps.Count == 0) return;
        int px = Get(ec, "px"), py = Get(ec, "py"), added = 0;
        // A place to go beats the people who only talk about it.
        bool zones = steps.Exists(s => s.Room == room && s.Slot < 0 && !s.Auto);
        // Several places that start the same scene are one step: the nearest that can be reached.
        if (zones)
            steps = steps.Where(s => s.Room == room && s.Slot < 0 && !s.Auto)
                         .OrderBy(s => OutOfReach(new Target { Exit = ZoneOf(s) }))
                         .ThenBy(s => { var c = NearestCell(ZoneOf(s), px, py); return Dist(c.X, c.Y, px, py); }).Take(1).ToList();
        foreach (var s in steps)
        {
            if (s.Room != room || s.Auto || added >= 3 || (s.Slot >= 0 && zones)) continue;
            string hint = Gsd2Story.Guide.Hint(s);
            if (s.Slot >= 0)
            {
                var h = UiText.Element(eh, s.Slot);
                int x = PosPx(Val(h, "x")), y = PosPx(Val(h, "y"));
                if (h == null || Get(h, "disp") != 1 || x < 0 || y < 0 || IsParked(x, y)) continue;
                string who = Gsd2Rooms.PersonName(ec, Get(h, "fpno")) ?? Gsd2Rooms.ObjectName(ec, s.Slot);
                bool person = Get(h, "otyp") is 1 or 2;
                if (Middle(s.Slot) is { } mid) (x, y) = mid;
                if (AddWayWithin(ec, room, x, y, StepWord(s) + (hint == null ? "" : ": " + hint))) return;
                _targets.Add(new Target { Id = "story:" + s.Slot, Slot = s.Slot, X = x, Y = y, Cat = Category.Story, Person = person,
                                          Name = StepWord(s) + ": " + (hint ?? (person ? $"talk to {who ?? "this person"}" : $"examine {who ?? "this"}")) });
            }
            else
            {
                // Already played or declined on this visit: it only comes back after leaving the room.
                bool spent = (Get(ec, "ewflg") & s.Once) != 0;
                var zone = ZoneOf(s);
                if (spent)
                {
                    var door = Gsd2Rooms.Exits(ec).Where(e => e.To != null)
                        .OrderBy(e => OutOfReach(new Target { Exit = e }))
                        .ThenBy(e => { var c = NearestCell(e, px, py); return Dist(c.X, c.Y, px, py); }).FirstOrDefault();
                    if (door != null)
                    {
                        var (dx, dy) = NearestCell(door, px, py);
                        _targets.Add(new Target { Id = "story:way", Slot = -1, X = dx, Y = dy, Cat = Category.Story, Exit = door,
                                                  Name = StepWord(s) + (hint == null ? "" : ": " + hint) + $", leave through the {door.Name} and come back" });
                        added++;
                        continue;
                    }
                }
                var (x, y) = NearestCell(zone, px, py);
                if (!spent && AddWayWithin(ec, room, x, y, StepWord(s) + (hint == null ? "" : ": " + hint))) return;
                _targets.Add(new Target { Id = "story:" + zone.Id, Slot = -1, X = x, Y = y, Cat = Category.Story, Exit = zone, Zone = true,
                                          Name = StepWord(s) + (hint == null ? "" : ": " + hint) +
                                                 (spent ? ", after leaving and coming back" : "") });
            }
            added++;
        }
        if (added > 0) return;

        var doors = Gsd2Rooms.Exits(ec).Where(e => e.To != null).Select(e => e.To).ToHashSet();
        foreach (var s in steps)
        {
            string next = s.Room == room ? null : Gsd2Story.Guide.Toward(room, s.Room, doors);
            if (next == null) continue;
            // Several tents can share one map: take the door that comes out nearest the scene.
            int cx = (s.X0 + s.X1) / 2, cy = (s.Y0 + s.Y1) / 2;
            bool last = next == s.Room && s.Slot < 0 && !s.Auto;
            var exit = Gsd2Rooms.Exits(ec).Where(e => e.To == next)
                .OrderBy(e => OutOfReach(new Target { Exit = e }))
                .ThenBy(e => last ? Dist(e.ToX, e.ToY, cx, cy) : 0)
                .ThenBy(e => { var c = NearestCell(e, px, py); return Dist(c.X, c.Y, px, py); }).FirstOrDefault();
            if (exit == null) continue;
            var (x, y) = NearestCell(exit, px, py);
            string town = s.File == room.Substring(0, 4) ? null : Gsd2Rooms.FileName(s.File);
            string what = Gsd2Story.Guide.Hint(s) ?? (town == null ? null : $"in {town}");
            _targets.Add(new Target { Id = "story:way", Slot = -1, X = x, Y = y, Cat = Category.Story, Exit = exit,
                                      Name = Gsd2Rooms.OnWorldMap(ec) ? $"{StepWord(s)}: {(what == null || what == $"in {exit.Name}" ? "" : what + ", ")}go to {exit.Name}"
                                                                       : $"{StepWord(s)}{(what == null ? "" : ": " + what)}, through the {exit.Name}" });
            return;
        }
    }

    // Several rooms can share one map. When the step is in another of them, go by the
    // exit from here that comes out nearest to it.
    private static bool AddWayWithin(object ec, string room, int x, int y, string name)
    {
        if (!OutOfReach(new Target { X = x, Y = y })) return false;
        var exit = Gsd2Rooms.Exits(ec).Where(e => e.To == room && !OutOfReach(new Target { Exit = e }))
                                      .OrderBy(e => Dist(e.ToX, e.ToY, x, y)).FirstOrDefault();
        if (exit == null) return false;
        var (ex, ey) = NearestCell(exit, Get(ec, "px"), Get(ec, "py"));
        _targets.Add(new Target { Id = "story:way", Slot = -1, X = ex, Y = ey, Cat = Category.Story, Exit = exit, Name = $"{name}, through the {exit.Name}" });
        return true;
    }

    // Doorways can lie just past the map's edge, so only an open end is cut to it.
    private static Gsd2Rooms.Exit ZoneOf(StoryGuide.Step s) =>
        new() { X0 = s.X0, Y0 = s.Y0, Dir = s.Dir, X1 = s.X1 == 999 ? _mapW - 1 : s.X1, Y1 = s.Y1 == 999 ? _mapH - 1 : s.Y1 };

    // The cell of a doorway closest to the player: what distance and bearing mean for it.
    private static (int X, int Y) NearestCell(Gsd2Rooms.Exit e, int px, int py) =>
        (Math.Clamp(px, e.X0, e.X1), Math.Clamp(py, e.Y0, e.Y1));

    // ── for the exploration sounds ──────────────────────────────────────────
    internal static (int X, int Y, int, int) Place() =>
        (Get(NavProbe.Player, "px"), Get(NavProbe.Player, "py"), Get(NavProbe.Player, "mx"), Get(NavProbe.Player, "my"));

    /// <summary>Everyone and everything on screen, without disturbing the list
    /// the player is browsing.</summary>
    internal static void CollectSpots(List<Spot> into)
    {
        var (targets, index, selected, category, listed) = (_targets, _index, _selectedId, _category, _listedMap);
        _targets = new List<Target>();
        _category = Category.All;
        try
        {
            RefreshTargets(NavProbe.Player);
            foreach (var t in _targets)
            {
                if (t.Cat == Category.Story && !t.Zone && t.Push < 0) continue;   // already there as an exit or person
                var spot = new Spot
                {
                    Id = t.Id, Name = t.Name, Kind = t.Cat == Category.People ? Cue.Person : t.Cat == Category.Exits ? Cue.Exit : Cue.Thing,
                    Cells = { (t.X, t.Y) },
                };
                foreach (int f in Footprint(t)) spot.Cells.Add((f >> 16, (short)(f & 0xffff)));
                into.Add(spot);
            }
        }
        finally { (_targets, _index, _selectedId, _category, _listedMap) = (targets, index, selected, category, listed); }
    }

    // ── for the guiding sound and the map tour (Guide) ──────────────────────

    /// <summary>The next leg to the selected target. False when nothing is selected.</summary>
    internal static bool Lead(out Leg leg)
    {
        leg = default;
        var ec = NavProbe.Player;
        RefreshTargets(ec);
        if (_index < 0 || _index >= _targets.Count) return false;
        var t = _targets[_index];
        _selectedId = t.Id;
        leg.Id = t.Id;
        leg.Name = t.Name;
        if (!_walking) _avoid.Clear();
        var path = Route(ec, t, true);
        if (path == null) { leg.Blocked = true; return true; }
        leg.Steps = path.Count - 1;
        if (leg.Steps > 0) (leg.Dx, leg.Dy) = (Math.Sign(path[1].X - path[0].X), Math.Sign(path[1].Y - path[0].Y));
        return true;
    }

    /// <summary>Selects this target and walks there. False, and silent, when there is no way.</summary>
    internal static bool WalkTo(string id)
    {
        _category = Category.All;
        var ec = NavProbe.Player;
        RefreshTargets(ec);
        int found = _targets.FindIndex(t => t.Id == id);
        if (found < 0 || _walking) return false;
        Select(found);
        _avoid.Clear();
        if (Route(ec, _targets[found], true) == null) return false;
        ToggleWalk(ec);
        return _walking;
    }

    internal static void HaltWalk() { if (_walking) StopWalk(null, "the tour was stopped"); }

    // Occupant fingerprint for a player-given name (see Gsd2Names). Only fields
    // that do not move with the entity are used: type and sprite size. Whether
    // they are enough to tell two occupants of one slot apart is NOT yet
    // measured - the entity log carries the other sprite fields for that.
    private static string Signature(object h, int otyp) => $"t{otyp}.{Get(h, "w")}x{Get(h, "h")}";

    // Shift+K: the player types the name they heard in dialogue. Typed rather than
    // taken from the last speaker, because party members speak too - taking the
    // speaker automatically is what mislabelled character B as "character A" in Suikoden 1.
    private static void NameSelected()
    {
        if (_index < 0 || _index >= _targets.Count) { Narration.Label("No target selected"); return; }
        var t = _targets[_index];
        if (t.Key == null) { Narration.Label("That target cannot be named"); return; }
        string key = t.Key, sig = t.Sig;
        Gsd1TextInput.Open($"Naming {t.Name}", name =>
        {
            Gsd2Names.Set(key, name, sig);
            if (_ec != null) RefreshTargets(_ec);
        });
    }

    private static void NumberRepeatedNames()
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var t in _targets) { counts.TryGetValue(t.Name, out int c); counts[t.Name] = c + 1; }
        foreach (var same in _targets.Where(t => t.Exit != null).GroupBy(t => t.Name)
                                     .Where(g => g.Count() > 1).Select(g => g.ToList()).ToList())
            if (same.Count == counts[same[0].Name] &&
                Sides.Words(same.Select(t => ((t.Exit.X0 + t.Exit.X1) / 2, (t.Exit.Y0 + t.Exit.Y1) / 2)).ToList()) is string[] sides)
            {
                counts[same[0].Name] = 0;
                for (int i = 0; i < same.Count; i++) { same[i].Name = $"{sides[i]} {same[i].Name}"; counts[same[i].Name] = 1; }
            }
        // Numbered by slot, not by distance, so a number stays with its person.
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var t in _targets.OrderBy(t => t.Slot < 0 ? int.MaxValue : t.Slot).ThenBy(t => t.Id, StringComparer.Ordinal))
        {
            if (counts[t.Name] < 2) continue;
            seen.TryGetValue(t.Name, out int k); seen[t.Name] = k + 1;
            t.Name = $"{t.Name} {k + 1}";
        }
    }

    private static int Dist(int ax, int ay, int bx, int by) => Math.Max(Math.Abs(ax - bx), Math.Abs(ay - by));

    private static void Select(int i)
    {
        if (_targets.Count == 0) { _index = -1; _selectedId = null; return; }
        _index = ((i % _targets.Count) + _targets.Count) % _targets.Count;
        _selectedId = _targets[_index].Id;
    }

    private static void SpeakCurrent(object ec)
    {
        if (_index < 0 || _index >= _targets.Count) { Narration.Label(_category == Category.Story ? "The next story step is not known here"
                                                                                                                    : $"No {CatNames[(int)_category].ToLowerInvariant()} targets"); return; }
        var t = _targets[_index];
        int px = Get(ec, "px"), py = Get(ec, "py");
        Narration.Label($"{t.Name}, {Bearing(px, py, t.X, t.Y)}{(t.Away ? ", not reachable from here" : "")}, " +
                        $"{_index + 1} of {_targets.Count}");
    }

    private static string Bearing(int fx, int fy, int tx, int ty) => Directions.Offset(tx - fx, ty - fy);

    // ── P ───────────────────────────────────────────────────────────────────
    private static void ReadMapSize(object ec)
    {
        int w = Get(ec, "mapw"), h = Get(ec, "maph");
        _mapW = w > 0 ? w / 8 : 120; _mapH = h > 0 ? h / 8 : 120;
    }

    private static HashSet<int> Footprint(Target t)
    {
        var cells = new HashSet<int>();
        if (t.Exit != null) return cells;
        if (t.Cat == Category.People || t.Person)
        {
            var eh = Val(_ec, "ehuman");
            AddFootprint(eh, t.Slot, cells);
            AddOwnBox(eh, t.X, t.Y, cells);
        }
        else if (t.Push < 0 && t.Slot > 0 && Box(Val(_ec, "ehuman"), t.Slot) is { } b) AddBox(b, cells);
        if (cells.Count == 0) cells.Add(Key(t.X, t.Y));
        return cells;
    }

    /// <summary>Read the collision layers as they are now. The terrain answers are
    /// kept until the map changes or the player asks for a new route.</summary>
    private static void ReadLayers(object ec, bool fresh)
    {
        string mk = Gsd2Walk.CurrentMapKey ?? "?";
        if (fresh || _terrainFor != mk) { _terrain.Clear(); _terrainFor = mk; }
        ReadMapSize(ec);
        BuildObjectMask(ec, mk);
        BuildPeople(ec);
        _useObjects = true;
        int own = Key(Get(ec, "px"), Get(ec, "py"));
        _people.Remove(own); _boxes.Remove(own);
        if (_objMask.Contains(own))
        {
            _useObjects = false;
            Plugin.Logger.LogInfo($"[Nav2] object layer off for this route: the player's own cell reads solid on {mk}.");
        }
    }

    private static string _terrainFor;

    /// <summary>The route to a target, or null. Speaks nothing.</summary>
    private static List<Node> Route(object ec, Target t, bool fresh)
    {
        if (!BindFunc1(ec)) return null;
        _f1Calls = 0; _f1Throws = 0; _f1FirstThrow = null;
        _blkTerrain = _blkObject = _blkPeople = 0;
        ReadLayers(ec, fresh);
        int px = Get(ec, "px"), py = Get(ec, "py");
        List<Node> path = null;
        // Towns on the world map swallow whoever steps on them: go around the others,
        // with a step to spare where there is room.
        if (Gsd2Rooms.OnWorldMap(ec))
            for (int spare = 1; spare >= 0 && path == null; spare--)
            {
                MarkOtherTowns(ec, t, px, py, spare);
                path = BestRoute(t, px, py);
                _towns.Clear();
            }
        path ??= BestRoute(t, px, py);
        // A box may be only a place to talk from, so a way through one beats no way.
        if (path == null && _boxes.Count > 0) { _useBoxes = false; path = BestRoute(t, px, py); }
        Gsd2Walk.Quarantine(ec, "pathfind");
        return path;
    }

    private static readonly HashSet<int> _towns = new();

    private static void MarkOtherTowns(object ec, Target t, int px, int py, int spare)
    {
        _towns.Clear();
        foreach (var e in Gsd2Rooms.Exits(ec))
        {
            if (t.Exit != null && t.Exit.To == e.To) continue;
            for (int y = e.Y0 - spare; y <= e.Y1 + spare; y++)
                for (int x = e.X0 - spare; x <= e.X1 + spare; x++) _towns.Add(Key(x, y));
        }
        _towns.Remove(Key(px, py));
    }

    private static List<Node> BestRoute(Target t, int px, int py)
    {
        foreach (var goals in GoalSets(t))
        {
            var path = goals.Contains((px, py)) ? new List<Node> { new Node { X = px, Y = py } } : FindPath(px, py, goals);
            if (path != null) return path;
        }
        return null;
    }

    // Where a route may end, best first.
    private static IEnumerable<List<(int X, int Y)>> GoalSets(Target t)
    {
        if (t.Push >= 0)
        {
            foreach (var spots in PushSpots(t)) yield return spots;
            yield break;
        }
        // An invisible box answers from the middle of its sides only, as the rope in the
        // storeroom showed: from (167,220) for the 16x16 box at (168,218), not from (167,218).
        if (t.Exit == null && Middle(t.Slot) is { } mid && Box(Val(_ec, "ehuman"), t.Slot) is { } solid)
            yield return new List<(int X, int Y)> { (solid.X0 - 1, mid.Y), (solid.X1 + 1, mid.Y), (mid.X, solid.Y1 + 1), (mid.X, solid.Y0 - 1) };
        if (t.Exit != null)
        {
            var e = t.Exit;
            var inside = new List<(int X, int Y)>();
            for (int y = e.Y0; y <= e.Y1; y++)
                for (int x = e.X0; x <= e.X1; x++) inside.Add((x, y));
            yield return inside;

            // Some doorways read as solid or lie past the map's edge: stop just
            // before them and walk on from there. The middle comes first, since the
            // opening is often narrower than the area that leads out.
            int mx = (e.X0 + e.X1) / 2, my = (e.Y0 + e.Y1) / 2;
            bool upDown = e.Dir is 0 or 1;
            if (e.Dir >= 0)
                for (int back = 1; back <= 4; back++)
                    for (int off = 0; off <= 1; off++)
                    {
                        int d = ExitDir(e);
                        var (nx, ny) = upDown ? (mx, d == 4 ? e.Y0 : e.Y1) : (d == 2 ? e.X0 : e.X1, my);
                        var middle = new List<(int X, int Y)>();
                        foreach (int side in off == 0 ? new[] { 0 } : new[] { -1, 1 })
                            middle.Add((nx - DX[d] * back + (upDown ? side : 0), ny - DY[d] * back + (upDown ? 0 : side)));
                        yield return middle;
                    }
            for (int back = 1; back <= 4; back++)
            {
                var before = new List<(int X, int Y)>();
                foreach (int d in e.Dir >= 0 ? new[] { ExitDir(e) } : new[] { 0, 2, 4, 6 })
                    foreach (var (x, y) in inside)
                    {
                        var c = (x - DX[d] * back, y - DY[d] * back);
                        if (!inside.Contains(c)) before.Add(c);
                    }
                yield return before;
            }
            yield break;
        }

        // In line with the target first: seen in play, a person answers from the row
        // or column they stand in and not from one beside it. Then anywhere square
        // on, corners, and straight across a counter.
        var foot = Footprint(t);
        var inLine = new List<(int X, int Y)>();
        for (int d = 0; d < 8; d += 2)
            for (int far = 1; far <= 8; far++)
            {
                var c = (X: t.X + DX[d] * far, Y: t.Y + DY[d] * far);
                if (foot.Contains(Key(c.X, c.Y))) continue;
                inLine.Add(c);
                break;
            }
        yield return inLine;
        for (int pass = 0; pass < 5; pass++)
        {
            var goals = new List<(int X, int Y)>();
            int far = Math.Max(1, pass);
            foreach (int f in foot)
                for (int d = pass == 1 ? 1 : 0; d < 8; d += 2)
                {
                    var c = (X: (f >> 16) + DX[d] * far, Y: (short)(f & 0xffff) + DY[d] * far);
                    if (!foot.Contains(Key(c.X, c.Y))) goals.Add(c);
                }
            yield return goals;
        }
    }

    // Gsd2Rooms.Compass order (south, north, west, east) as an index into DX/DY.
    private static int ExitDir(Gsd2Rooms.Exit e) => e.Dir switch { 0 => 4, 1 => 0, 2 => 6, 3 => 2, _ => -1 };

    /// <summary>The way to keep walking to go through an exit from here, or -1.</summary>
    private static int ThroughExit(Gsd2Rooms.Exit e, int x, int y)
    {
        if (e.Dir >= 0) return ExitDir(e);
        var (nx, ny) = NearestCell(e, x, y);
        return WayTo(Math.Sign(nx - x), Math.Sign(ny - y));
    }

    private static int WayTo(int dx, int dy)
    {
        for (int d = 0; d < 8; d++) if (DX[d] == dx && DY[d] == dy) return d;
        return -1;
    }

    private static void Pathfind(object ec)
    {
        if (_index < 0 || _index >= _targets.Count) { Narration.Label("No target selected"); return; }
        if (!BindFunc1(ec)) { Narration.Label("Collision unavailable"); return; }
        var t = _targets[_index];
        var sw = Stopwatch.StartNew();
        _avoid.Clear();
        int px = Get(ec, "px"), py = Get(ec, "py");
        var path = Route(ec, t, true);

        string stats = $"Func1 {_f1Calls} calls ({_f1Throws} threw{(_f1FirstThrow != null ? ": " + _f1FirstThrow : "")}), " +
                       $"blocked by terrain {_blkTerrain} / objects {_blkObject} / people {_blkPeople}, " +
                       $"objects {(_useObjects ? "on" : "OFF")}, {sw.ElapsedMilliseconds} ms";
        if (path == null)
        {
            SayNoPath(t);
            Plugin.Logger.LogInfo($"[Nav2] pathfind FAILED to {t.Name} ({t.X},{t.Y}) from ({px},{py}) on {Gsd2Walk.CurrentMapKey}: {stats}");
            return;
        }
        var end = path[path.Count - 1];
        string route;
        if (t.Exit != null)
        {
            int on = ThroughExit(t.Exit, end.X, end.Y);
            route = path.Count < 2 ? "you are at it" : Describe(path);
            if (on >= 0) route += $", {(path.Count < 2 ? "" : "then ")}keep going {Directions.Word(DName[on])}";
        }
        else
        {
            string face = Facing(end.X, end.Y, Footprint(t));
            route = Describe(path);
            if (face != null) route += path.Count < 2 ? $", face {face}" : $", then face {face}";
            else route = (path.Count < 2 ? "" : route + ". ") + $"{t.Name} is {(path.Count < 2 ? "" : "then ")}{Bearing(end.X, end.Y, t.X, t.Y)}";
        }
        Plugin.Logger.LogInfo($"[Nav2] path to {t.Name} ({t.X},{t.Y}) from ({px},{py}) on {Gsd2Walk.CurrentMapKey}: {path.Count - 1} steps -> {route} [{stats}]");
        Narration.Label(route);
    }

    private static void SayNoPath(Target t) =>
        Narration.Label($"No path to {t.Name}. {Bearing(Get(_ec, "px"), Get(_ec, "py"), t.X, t.Y)}");

    // ── what can be walked to at all ────────────────────────────────────────
    private const int ReachSlack = 4;                    // across a counter, or a doorway past the edge
    private const float ReachSeconds = 15f;
    private static readonly HashSet<int> _reach = new HashSet<int>();
    private static string _reachFor;
    private static float _reachAt;

    /// <summary>Flood the floor from the player, ignoring people, who move.</summary>
    private static void FindReach(object ec)
    {
        int px = Get(ec, "px"), py = Get(ec, "py");
        string mk = Gsd2Walk.CurrentMapKey;
        if (mk == null || !BindFunc1(ec)) { _reach.Clear(); return; }
        if (_reachFor == mk && _reach.Contains(Key(px, py)) && Time.realtimeSinceStartup - _reachAt < ReachSeconds) return;
        var sw = Stopwatch.StartNew();
        _reachFor = mk; _reachAt = Time.realtimeSinceStartup;
        _reach.Clear();
        ReadLayers(ec, false);
        _people.Clear(); _boxes.Clear(); _avoid.Clear();
        var todo = new Queue<(int X, int Y)>();
        todo.Enqueue((px, py)); _reach.Add(Key(px, py));
        while (todo.Count > 0 && _reach.Count < 80000)   // the largest world maps have 76,800 cells
        {
            var (x, y) = todo.Dequeue();
            for (int d = 0; d < 8; d++)
            {
                int nx = x + DX[d], ny = y + DY[d];
                if (_reach.Contains(Key(nx, ny)) || Blocked(nx, ny)) continue;
                if (d % 2 == 1 && Blocked(nx, y) && Blocked(x, ny)) continue;
                _reach.Add(Key(nx, ny)); todo.Enqueue((nx, ny));
            }
        }
        Gsd2Walk.Quarantine(ec, "reach");
        Plugin.Logger.LogInfo($"[Nav2] {_reach.Count} cells can be reached on {mk}, {sw.ElapsedMilliseconds} ms.");
    }

    private static bool OutOfReach(Target t)
    {
        if (_reachFor != Gsd2Walk.CurrentMapKey || _reach.Count < 4) return false;   // not known
        var (x0, x1, y0, y1) = t.Exit is { } e ? (e.X0, e.X1, e.Y0, e.Y1) : (t.X, t.X, t.Y, t.Y);
        for (int y = y0 - ReachSlack; y <= y1 + ReachSlack; y++)
            for (int x = x0 - ReachSlack; x <= x1 + ReachSlack; x++)
                if (_reach.Contains(Key(x, y))) return false;
        return true;
    }

    // ── tick ────────────────────────────────────────────────────────────────
    private static bool _j, _k, _l, _p, _m, _u, _o, _t, _g, _h;

    public static void Tick(object ec)
    {
        if (!Enabled || ec == null || Gsd2Army.Active) return;
        _ec = ec;
        try
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            bool shift = kb[UnityEngine.InputSystem.Key.LeftShift].isPressed || kb[UnityEngine.InputSystem.Key.RightShift].isPressed;
            bool j = HotKey.Down(kb, UnityEngine.InputSystem.Key.J), k = HotKey.Down(kb, UnityEngine.InputSystem.Key.K), l = HotKey.Down(kb, UnityEngine.InputSystem.Key.L), p = HotKey.Down(kb, UnityEngine.InputSystem.Key.P);

            bool u = HotKey.Hit(kb, UnityEngine.InputSystem.Key.U, ref _u), o = HotKey.Hit(kb, UnityEngine.InputSystem.Key.O, ref _o), t = HotKey.Hit(kb, UnityEngine.InputSystem.Key.T, ref _t),
                 g = HotKey.Hit(kb, UnityEngine.InputSystem.Key.G, ref _g), h = HotKey.Hit(kb, UnityEngine.InputSystem.Key.H, ref _h);

            // Text entry owns the keyboard while open: typing "j" must not cycle
            // targets underneath it. The latches follow the keys meanwhile, so a
            // letter still held when entry closes does not fire as a press.
            bool typing = Gsd1TextInput.Tick();
            if (_wasTyping && !typing) _blockMoveUntil = Time.realtimeSinceStartup + 0.3f;
            _wasTyping = typing;
            if (typing) { _j = j; _k = k; _l = l; _p = p; return; }

            WalkTick(ec, kb);
            NoteArrival(ec);
            if ((j && !_j) || (k && !_k) || (l && !_l) || (p && !_p) || u || o || t || g) { if (!_walking) FindReach(ec); }

            if (j && !_j) { if (shift) CycleCategory(ec, -1); else { RefreshTargets(ec); Select(_index - 1); SpeakCurrent(ec); } }
            if (l && !_l) { if (shift) CycleCategory(ec, 1); else { RefreshTargets(ec); Select(_index + 1); SpeakCurrent(ec); } }
            if (k && !_k) { RefreshTargets(ec); if (shift) NameSelected(); else SpeakCurrent(ec); }
            if (p && !_p) { RefreshTargets(ec); if (shift) ToggleWalk(ec); else { if (_walking) StopWalk(null, "route asked for"); Pathfind(ec); } }
            // The old Shift combinations above still work, but the game takes Shift as Cancel (HotKey).
            if (u) CycleCategory(ec, -1);
            if (o) CycleCategory(ec, 1);
            if (t) { RefreshTargets(ec); NameSelected(); }
            if (g) { RefreshTargets(ec); ToggleWalk(ec); }
            bool m = shift && HotKey.Down(kb, UnityEngine.InputSystem.Key.M);
            if (h || m && !_m) SayWhere(ec);
            _j = j; _k = k; _l = l; _p = p; _m = m;
        }
        catch (Exception e) { Plugin.Logger.LogWarning($"[Nav2] tick failed: {e.Message}"); }
    }

    // ── freezing the player while a name is typed ───────────────────────────
    private static bool _wasTyping;
    private static float _blockMoveUntil;

    /// <summary>Harmony prefix on EVENTCON.NewEventPlayerMove(), applied in
    /// NavProbe.TryHook. Skips the player's move while a name is being typed, so
    /// letters cannot walk the player, and for 0.3 s after, so the Enter that
    /// confirms a name does not also reach the game as "talk".</summary>
    /// <remarks>NewEventPlayerMove takes no arguments at all, so this is inside
    /// the hooking rule (no by-ref struct). Postfixes still run when a prefix
    /// skips, so NavProbe keeps capturing the live EVENTCON.</remarks>
    public static bool MoveBlockPrefix() =>
        !(Gsd1TextInput.IsOpen || Time.realtimeSinceStartup < _blockMoveUntil);

    // ── arriving somewhere new ──────────────────────────────────────────────
    private static string _spokenTown, _spokenRoom, _spokenName;
    private static int _lastX, _lastY;

    // Said on every change of map, and when a doorway or stairs lead to another place
    // on the same map. A new town or dungeon is named; inside one, only the room is.
    private static void NoteArrival(object ec)
    {
        if (!ControlCue.HasControl || !FieldIsLive()) return;
        string room = Gsd2Rooms.Room(ec);
        if (room == null) return;
        int x = Get(ec, "px"), y = Get(ec, "py");
        bool jumped = Math.Abs(x - _lastX) + Math.Abs(y - _lastY) > 4;
        _lastX = x; _lastY = y;
        if (Gsd2Rooms.OnWorldMap(ec)) { _spokenTown = null; _spokenRoom = room; return; }   // NavProbe says so

        string town = Gsd2Rooms.TownName(ec);
        bool newTown = town != null && town != _spokenTown;
        if (!newTown && (!Gsd1Place.AnnounceRooms || (room == _spokenRoom && !(jumped && Gsd2Rooms.ComesOut(ec, x, y))))) return;
        if (town != null) _spokenTown = town;
        string name = RoomHere(ec);
        bool sameName = room == _spokenRoom && name == _spokenName;   // between two rooms of one floor
        _spokenRoom = room; _spokenName = name;
        string say = newTown ? (name == null ? town : $"{town}, {name}") : sameName ? "another room" : name ?? Gsd2Rooms.Unnamed(ec);
        Plugin.Logger.LogInfo($"[Nav2] arrived: {say} ({room} at {x},{y})");
        Narration.Label(say);
    }

    private static string RoomHere(object ec)
    {
        if (!_walking) FindReach(ec);
        return Gsd2Rooms.RoomName(ec, Get(ec, "px"), Get(ec, "py"), (x, y) => _reachFor == Gsd2Walk.CurrentMapKey && _reach.Contains(Key(x, y)));
    }

    private static void SayWhere(object ec)
    {
        string town = Gsd2Rooms.TownName(ec), room = Gsd2Rooms.OnWorldMap(ec) ? null : RoomHere(ec);
        Narration.Label(town == null ? room ?? "This place has no name" : room == null ? town : $"{town}, {room}");
    }

    private static void CycleCategory(object ec, int delta)
    {
        _category = (Category)(((int)_category + delta + (int)Category.Count) % (int)Category.Count);
        _index = 0; _selectedId = null;
        RefreshTargets(ec);
        Narration.Label($"{CatNames[(int)_category]}: {_targets.Count} targets");
    }

    // ── field helpers ───────────────────────────────────────────────────────
    private static object Val(object inst, string name) => UiText.Member(inst, name);   // cached lookup

    private static int Get(object inst, string name) => inst == null ? int.MinValue : NavProbeShared.ToInt(Val(inst, name));

    private static int PosPx(object pos)
    {
        try
        {
            var all = Val(pos, "all");
            if (all == null) return int.MinValue;
            return (int)(Convert.ToInt64(all) / 65536 / 8);
        }
        catch { return int.MinValue; }
    }
}
