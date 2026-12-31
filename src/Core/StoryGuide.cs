using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using UnityEngine;

namespace SuikodenAccess;

/// <summary>
/// Where the story goes on. Neither game keeps a "current objective", but every story
/// scene waits for some story flags to be set and one of its own to be clear. A list
/// per game (numbers only) holds those conditions for all areas; the flags are read live.
///
/// Many scenes can be waiting at once, optional ones too. The next step is the one
/// unlocked by the flag set most recently, so the order in which flags appear is
/// remembered, also between sessions.
/// </summary>
internal sealed class StoryGuide
{
    internal sealed class Step
    {
        public string Room, File;                        // "va01.0", "va01"
        public int X0, X1, Y0, Y1, Dir = -1, Slot = -1;  // a zone, or a person to talk to
        public bool Auto;                                // plays by itself on entering the room
        public (int Byte, int Bit)[] On, Off, Sets;
        public int Depth, Followers;
        public int Once;                                 // refused once: not again before coming back in
        public bool Conditional;                         // also depends on the party or the castle
        public int X = -1, Y = -1;                       // a thing to examine (Suikoden I)
        public bool Sure;                                // unlocked by the newest flag, not merely still open
        public int Age;                                  // when it was unlocked; larger is later
    }

    private readonly List<Step> _steps = new();
    private readonly HashSet<(int, int)> _awaited = new();   // flags some step waits for
    private readonly HashSet<(int, int)> _matters = new();   // flags some step waits for or sets
    private readonly Dictionary<string, string[]> _ways = new();
    private readonly Dictionary<string, string> _rides = new();   // a scene there carries the player on
    private readonly Dictionary<(int, int), string> _hints = new();
    private bool _loaded;
    private const int Slack = 50, Leap = 200;            // five flags, twenty flags

    private readonly Dictionary<(int, int), int> _age = new();
    private readonly Dictionary<(int, int), int> _known = new();   // from earlier sessions, in order
    private byte[] _flags;
    private int _clock;
    private float _nextRead;

    // ── what differs between the games ──────────────────────────────────────
    public string Table;                                 // the embedded list
    public string AgeFile;                               // the order flags appeared in, per player
    public Func<byte[]> Read;                            // the live flags, or null
    public Func<int, bool> Reused = _ => false;          // bytes several areas use for their own scenes
    public Func<string, string, bool> SamePlace = (a, b) => a == b;
    public Func<string, bool> AlwaysSure = _ => false;
    public bool FlagsInOrder;                            // flag numbers follow the story (Suikoden I)

    private string AgePath => Path.Combine(Paths.ConfigPath, AgeFile);
    private bool Shared((int Byte, int Bit) f) => Reused(f.Byte);

    // How old a flag is when nobody saw it appear: below every real age.
    private int Guess((int Byte, int Bit) f) =>
        !FlagsInOrder ? 0 : _place.TryGetValue(f, out int p) && p >= 0 ? p - 100000 : -200000;
    private readonly Dictionary<(int, int), int> _place = new();

    // ── reading ─────────────────────────────────────────────────────────────

    /// <summary>Notice newly set story flags. Called while the field runs.</summary>
    public void Tick()
    {
        if (Time.realtimeSinceStartup < _nextRead) return;
        _nextRead = Time.realtimeSinceStartup + 0.5f;
        try
        {
            LoadTable();
            var now = Read();
            if (now == null) return;

            var fresh = new List<(int, int)>();
            for (int i = 0; i < now.Length; i++)
            {
                int was = _flags == null ? 0 : _flags[i];
                if (now[i] == was) continue;
                for (int bit = 1; bit < 256; bit <<= 1)
                {
                    if (!_matters.Contains((i, bit))) continue;
                    if ((now[i] & bit) != 0 && (was & bit) == 0) fresh.Add((i, bit));
                    else if ((now[i] & bit) == 0) _age.Remove((i, bit));
                }
            }
            bool first = _flags == null;
            _flags = now;
            if (fresh.Count == 0) return;

            // Many at once is a loaded save, not progress: use the order seen before.
            bool loaded = first || fresh.Count > 12;
            _clock++;
            bool learned = false;
            // The remembered order can come from another save. If this one is further along
            // than anything remembered, go by the flag numbers alone.
            var seen = fresh.Where(_known.ContainsKey).Select(Guess).DefaultIfEmpty(int.MinValue).Max();
            bool trust = !FlagsInOrder || fresh.All(f => _known.ContainsKey(f) || Guess(f) <= seen);
            foreach (var f in fresh)
            {
                if (loaded) { _age[f] = trust && _known.TryGetValue(f, out int k) ? k : Guess(f); continue; }
                _age[f] = _clock;
                if (!Shared(f) && !_known.ContainsKey(f)) { _known[f] = _clock; learned = true; }
            }
            Plugin.Logger.LogInfo((loaded ? "[Story] loaded " : "[Story] set ") + string.Join(" ", fresh.Select(f => $"{f.Item1}.{f.Item2}")));
            if (learned) File.WriteAllLines(AgePath, _known.OrderBy(k => k.Value).Select(k => $"{k.Value} {k.Key.Item1}.{k.Key.Item2}"));
        }
        catch (Exception e)
        {
            _nextRead = float.MaxValue;
            Plugin.Logger.LogWarning($"[Story] turned off for this session: {e.Message}");
        }
    }

    private bool IsSet((int Byte, int Bit) f) =>
        _flags != null && f.Byte < _flags.Length && (_flags[f.Byte] & f.Bit) != 0;

    // ── answers ─────────────────────────────────────────────────────────────

    /// <summary>The scenes that carry the story on now, best first. Empty if unknown.</summary>
    public List<Step> Next(string room)
    {
        var none = new List<Step>();
        if (room == null || _flags == null) return none;
        string file = room.Substring(0, room.IndexOf('.'));
        var open = new List<Step>();
        var free = new List<Step>();                     // scenes anywhere that wait for nothing
        var here = new List<Step>();                     // this area's scenes that wait for nothing
        int latest = _age.Where(a => _awaited.Contains(a.Key) && !Shared(a.Key)).Select(a => a.Value).DefaultIfEmpty(FlagsInOrder ? int.MinValue : 0).Max();
        foreach (var s in _steps)
        {
            if (!s.On.All(IsSet) || s.Off.Any(IsSet)) continue;
            if (s.Auto && s.Room == room) continue;      // it would have played already
            bool own = SamePlace(s.File, file);
            var needs = own ? s.On : s.On.Where(f => !Shared(f)).ToArray();
            if (needs.Length == 0)
            {
                if (s.File == file) here.Add(s);
                if (FlagsInOrder && s.Depth >= 0 && s.Followers > 0) free.Add(s);
                continue;
            }
            if (!own && s.On.Any(Shared)) continue;
            s.Age = needs.Max(f => _age.TryGetValue(f, out int a) ? a : 0);
            if (s.Followers == 0 && !own && s.Age < latest) continue;
            // An older scene still waiting may be an optional one left behind.
            s.Sure = !s.Conditional && (AlwaysSure(s.File) || ((s.Age > 0 || FlagsInOrder) && s.Age >= latest));
            open.Add(s);
        }
        var top = open.OrderByDescending(s => s.Age)
                      // Of scenes unlocked together the main story has the most after it. With
                      // the order unknown, the furthest along is the likelier one.
                      .ThenByDescending(s => s.Age > 0 || FlagsInOrder ? s.Followers : s.Depth)
                      .ThenByDescending(s => s.Depth).FirstOrDefault();
        // Nothing waits for the newest flag: the next one in number is where the story goes on,
        // often in another town. Numbers a little back count too, they are not perfectly in order.
        if (free.Count > 0 && (top == null || top.Age < latest))
        {
            int reached = _age.Where(a => a.Value == latest && _place.ContainsKey(a.Key)).Select(a => _place[a.Key]).DefaultIfEmpty(-1).Max();
            free.AddRange(open.Where(s => s.Depth >= 0 && s.Followers > 0));   // left open, and as good
            var after = reached < 0 ? null : free.Where(s => s.Depth >= reached - Slack).OrderBy(s => s.Depth).FirstOrDefault();
            bool leap = after != null && after.Depth > reached + Leap;
            if (after != null && !(leap && here.Count > 0))   // too far on: first what is open around here
            {
                var same = free.Where(s => s.Sets.Intersect(after.Sets).Any())
                               .OrderByDescending(s => s.Room == room).ThenByDescending(s => s.File == file).ToList();
                foreach (var s in same) s.Sure = !s.Conditional && !leap;
                return same;
            }
        }
        if (here.Count > 0 && (top == null || (FlagsInOrder ? top.Age < latest : top.File != file)))
        {
            foreach (var s in here) s.Sure = !s.Conditional && (!FlagsInOrder || s.Depth >= 0);
            return here.OrderBy(s => s.Depth < 0 && FlagsInOrder ? int.MaxValue : s.Depth).ToList();
        }
        // The game may have carried the player off where no road leads back (an island, a prison).
        if (here.Count > 0 && top != null && top.Room != room && Toward(room, top.Room) == null)
            return here.OrderBy(s => s.Depth < 0 && FlagsInOrder ? int.MaxValue : s.Depth).ToList();
        if (top == null) return none;
        // The same scene can start from several places: all of them, this room's first.
        return open.Where(s => s.Age == top.Age && s.Sets.Intersect(top.Sets).Any())
                   .OrderByDescending(s => s.Room == room).ThenByDescending(s => s.File == file).ToList();
    }

    /// <summary>What to do, in our words, or null.</summary>
    public string Hint(Step s)
    {
        foreach (var f in s.Sets) if (_hints.TryGetValue(f, out var h)) return h;
        return null;
    }

    /// <summary>The room to go to next on the way, "world" for the world map, or null.</summary>
    public string Toward(string from, string to, ICollection<string> doors = null) => Toward(from, to, out _, doors);

    // doors: where the exits of this room really lead; the first step has to be one of them.
    public string Toward(string from, string to, out int far, ICollection<string> doors = null) =>
        Search(from, to, false, out far, doors) ?? (_rides.Count == 0 ? null : Search(from, to, true, out far, doors));

    private string Search(string from, string to, bool ride, out int far, ICollection<string> doors)
    {
        far = 0;
        if (from == to) return null;
        var first = new Dictionary<string, string> { [from] = null };
        var cost = new Dictionary<string, int> { [from] = 0 };
        var todo = new PriorityQueue<string, int>();
        todo.Enqueue(from, 0);
        while (todo.TryDequeue(out var at, out int d))
        {
            if (at == to) { far = d; return first[at]; }
            if (d > cost[at]) continue;
            if (ride && at != from && _rides.TryGetValue(at, out var lands)) Reach(lands, 1);
            if (!_ways.TryGetValue(at, out var next)) continue;
            foreach (var n in at == from && doors != null ? doors : next)
                Reach(n, n == "world" || at == "world" ? 4 : 1);

            void Reach(string n, int step)
            {
                int c = d + step;
                if (cost.TryGetValue(n, out int old) && old <= c) return;
                cost[n] = c;
                first[n] = first[at] ?? n;
                todo.Enqueue(n, c);
            }
        }
        far = int.MaxValue;
        return null;
    }

    // ── the table ───────────────────────────────────────────────────────────

    private void LoadTable()
    {
        if (_loaded) return;
        _loaded = true;
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(Table);
        if (stream == null) { Plugin.Logger.LogWarning($"[Story] {Table} missing."); return; }
        using var reader = new StreamReader(stream);
        var world = new List<string>();
        while (reader.ReadLine() is string line)
        {
            if (line.StartsWith("step ", StringComparison.Ordinal))
            {
                var p = line.Substring(5).Split(';');
                var where = p[1].Trim().Split(' ');
                var s = new Step
                {
                    Room = p[0].Trim(), On = Flags(p[2]), Off = Flags(p[3]), Sets = Flags(p[4]),
                    Depth = int.Parse(p[5]), Followers = int.Parse(p[6]), Once = int.Parse(p[7]), Conditional = FlagsInOrder && p[7].Trim() == "1", Auto = where[0] == "auto",
                };
                s.File = s.Room.Substring(0, s.Room.IndexOf('.'));
                if (where[0] == "at") (s.X, s.Y) = (int.Parse(where[1]), int.Parse(where[2]));
                if (where[0] == "talk") s.Slot = int.Parse(where[1]);
                if (where[0] == "zone")
                {
                    (s.X0, s.X1, s.Y0, s.Y1) = (int.Parse(where[1]), int.Parse(where[2]), int.Parse(where[3]), int.Parse(where[4]));
                    if (where.Length > 5) s.Dir = int.Parse(where[5]);
                }
                if (FlagsInOrder) foreach (var f in s.Sets) if (!_place.TryGetValue(f, out int old) || s.Depth < old) _place[f] = s.Depth;
                _steps.Add(s);
                _awaited.UnionWith(s.On);
                _matters.UnionWith(s.On); _matters.UnionWith(s.Off); _matters.UnionWith(s.Sets);
            }
            else if (line.StartsWith("way ", StringComparison.Ordinal))
            {
                int eq = line.IndexOf('=');
                string room = line.Substring(4, eq - 4).Trim();
                _ways[room] = line.Substring(eq + 1).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (_ways[room].Contains("world")) world.Add(room);
            }
            else if (line.StartsWith("ride ", StringComparison.Ordinal))
            {
                var p = line.Substring(5).Split('=');
                _rides[p[0].Trim()] = p[1].Trim();
            }
            else if (line.StartsWith("hint ", StringComparison.Ordinal))
            {
                int eq = line.IndexOf('=');
                _hints[Flags(line.Substring(5, eq - 5))[0]] = line.Substring(eq + 1).Trim();
            }
        }
        _ways["world"] = world.ToArray();
        if (File.Exists(AgePath))
            foreach (var line in File.ReadAllLines(AgePath))
            {
                var p = line.Split(' ');
                if (p.Length != 2 || !int.TryParse(p[0], out int age)) continue;
                var f = Flags(p[1]);
                if (f.Length == 1) { _known[f[0]] = age; _clock = Math.Max(_clock, age); }
            }
        Plugin.Logger.LogInfo($"[Story] {_steps.Count} steps, {_ways.Count} rooms, {_known.Count} flags seen before.");
    }

    private static (int Byte, int Bit)[] Flags(string text)
    {
        var list = new List<(int, int)>();
        foreach (var t in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = t.Split('.');
            if (p.Length == 2 && int.TryParse(p[0], out int a) && int.TryParse(p[1], out int b)) list.Add((a, b));
        }
        return list.ToArray();
    }
}
