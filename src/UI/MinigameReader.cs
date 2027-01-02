extern alias g2;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Over = g2::EventOverlayClass;
using Win = g2::WIN;

namespace SuikodenAccess;

/// <summary>
/// The minigames of Suikoden II that run on a stage of their own: the mole game, the cliff race,
/// the dance, fishing and the cooking contest. Their words and lists pass through a few shared
/// window functions, which are read here. What is only drawn is added game by game: a tone from
/// the place where a mole comes up, the knots climbed, the steps of the dance, the pull on the line.
/// </summary>
internal static class MinigameReader
{
    private static bool _failed;
    private static float _next, _at = -1f;
    private static object _game;
    private static IGame _play;

    public static bool Active { get; private set; }

    private interface IGame
    {
        void Tick();
        string Status();
    }

    private sealed class Silent : IGame
    {
        public void Tick() { }
        public string Status() => null;
    }

    internal static bool TryHook(Harmony h)
    {
        void Patch(Type type, string name, string with)
        {
            try { h.Patch(type.GetMethod(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static), postfix: new HarmonyMethod(typeof(MinigameReader), with)); }
            catch (Exception e) { Plugin.Logger.LogWarning($"[Minigame] {type.Name}.{name} not available: {e.Message}"); }
        }
        Patch(typeof(Over.Overlay_mogura), "moguramain", nameof(Mole));
        Patch(typeof(Over.Overlay_kikori), "kikorimain", nameof(Climb));
        Patch(typeof(Over.Overlay_h_dance), "DanceMain", nameof(Dance));
        Patch(typeof(Over.Overlay_fishing), "OverlayBaseFishingMain", nameof(Fish));
        Patch(typeof(Over.Overlay_rbattle), "RbattleMain", nameof(Cook));
        foreach (var type in new[] { typeof(Over.Overlay_mogura), typeof(Over.Overlay_kikori), typeof(Over.Overlay_h_dance), typeof(Over.Overlay_fishing), typeof(Over.Overlay_rbattle) })
            Patch(type, "Entry", nameof(Entered));
        Patch(typeof(g2::window), "WindowBoxCreate", nameof(Boxed));
        try { h.Patch(typeof(g2::window).GetMethod("WindowAddStr"), prefix: new HarmonyMethod(typeof(MinigameReader), nameof(Written))); }
        catch (Exception e) { Plugin.Logger.LogWarning($"[Minigame] window.WindowAddStr not available: {e.Message}"); }
        Patch(typeof(g2::window), "WindowClear", nameof(Cleared));
        Patch(typeof(g2::window), "WindowBoxMove", nameof(Moved));
        Plugin.Logger.LogInfo("[Minigame] patched the minigames of Suikoden II");
        return true;
    }

    // These run inside the game: note what happened and leave the rest to Tick.
    private static void Mole(Over.Overlay_mogura __instance) => Seen(__instance);
    private static void Climb(Over.Overlay_kikori __instance) => Seen(__instance);
    private static void Dance(Over.Overlay_h_dance __instance) => Seen(__instance);
    private static void Fish(Over.Overlay_fishing __instance) => Seen(__instance);
    private static void Cook(Over.Overlay_rbattle __instance) => Seen(__instance);

    private static void Seen(object game) { _game = game; _at = Time.realtimeSinceStartup; }
    // The windows are written while the game loads, before its main function first runs.
    private static void Entered() => _at = Time.realtimeSinceStartup + 3f;
    /// <summary>A minigame is running or loading: its window texts belong to this reader.</summary>
    internal static bool Fresh => Time.realtimeSinceStartup - _at < 0.5f;

    private static readonly Queue<string> _said = new();
    private static Win _list;
    private static int _row = -1;
    private static bool _moved;
    private static float _movedAt, _lastMove;

    /// <summary>What the game wrote into one window: row, then column, then text.</summary>
    private sealed class Page
    {
        public Win Win;
        public bool Open, WasOpen;
        public readonly SortedDictionary<int, SortedDictionary<int, string>> Rows = new();
        public float ChangedAt, OpenedAt;
        public bool Boxed;         // made with a bar: wait for the bar before reading
        public float BarAt = -9f;  // the bar is moved every frame while the list is in use
        public string Last, Source;   // the last text written at once, with names put in, and as given
        public int X, Y;
        public bool IsPurse;       // your money stands here; F2 says it
        public string Full, Rest;  // a message typed out letter by letter, and what is left of it
        public string All = "";    // the whole text when it was last read
        public string Told = "";
        public int First = 99;   // the highest row the bar has been on
        public string Row(int y) => Rows.TryGetValue(y, out var r) ? string.Join(" ", r.Values) : "";
        public string Until(int y) => Join(Rows.Where(r => r.Key < y && r.Value.Count > 0).Select(r => string.Join(" ", r.Value.Values)));
    }
    private static readonly Dictionary<IntPtr, Page> _pages = new();

    private static void Written(Win __0, string __1, int __2)
    {
        if (!Fresh || __0 == null || string.IsNullOrEmpty(__1)) return;
        var page = PageOf(__0);
        if (__2 > 0) { Typed(page, __1); return; }
        // Inside a message the game calls itself for the name of the hero and for what follows it.
        int name = page.Last?.IndexOf(Name) ?? -1;
        if (name >= 0)
        {
            if (page.Source.EndsWith(__1, StringComparison.Ordinal) && __1.Length < page.Source.Length) return;
            if (__1.Length < 20 && !__1.Contains('\u2220') && name + 2 <= page.Last.Length)
            {
                page.Last = page.Last[..name] + __1 + page.Last[(name + 2)..];
                Put(page, page.Last, page.X, page.Y);
                return;
            }
        }
        if (page.Full != null && page.Full.EndsWith(__1, StringComparison.Ordinal)) return;
        page.Full = page.Rest = null;
        page.Last = page.Source = __1;
        Put(page, __1, page.X = __0.cursor_pos_x, page.Y = __0.cursor_pos_y);
    }

    private static void Boxed(Win __0) { if (Fresh && __0 != null) PageOf(__0).Boxed = true; }

    private static Page PageOf(Win win) => _pages.TryGetValue(win.Pointer, out var page) ? page : _pages[win.Pointer] = new Page { Win = win };

    private const char Name = '\u2642';   // followed by a number that says whose name
    private static readonly System.Text.RegularExpressions.Regex Named = new("\u2642(.)", System.Text.RegularExpressions.RegexOptions.Singleline);

    private static string NameFor(System.Text.RegularExpressions.Match m)
    {
        var d = g2::EVENTCON.game_work?.game_data;
        char c = m.Groups[1].Value[0];
        if (d == null) return "";
        return (c == '\u3231' || c == g2::window.STR_NO_1 ? d.bozu_name : c == g2::window.STR_NO_6 ? d.team_name : c == g2::window.STR_NO_7 ? d.base_name : null) ?? "";
    }

    private static void Put(Page page, string all, int x, int y)
    {
        foreach (string line in all.Split('\u2220', '\n'))
        {
            string text = Tidy(line);
            if (!page.Rows.TryGetValue(y, out var row)) page.Rows[y] = row = new();
            if (!row.TryGetValue(x, out string old) || old != text)
            {
                foreach (int later in row.Keys.Where(k => k > x).ToArray()) row.Remove(later);
                if (text.Length > 0) row[x] = text; else row.Remove(x);
                page.ChangedAt = Time.realtimeSinceStartup;
            }
            x = 0;
            y++;
        }
    }

    /// <summary>Each call passes what is left of the message. Its parts are read as a whole when
    /// their first letter appears.</summary>
    private static void Typed(Page page, string rest)
    {
        // Where a name stands, the game passes the name and then goes on with the rest.
        if (page.Rest != null && page.Rest.Length > 2 && page.Rest.Contains(Name) && !page.Rest.EndsWith(rest, StringComparison.Ordinal)
            && rest.EndsWith(page.Rest[(page.Rest.IndexOf(Name) + 2)..], StringComparison.Ordinal))
        {
            page.Full = page.Full[..^page.Rest.Length] + rest;
            page.Rest = rest;
            return;
        }
        if (page.Rest == null || !page.Rest.EndsWith(rest, StringComparison.Ordinal)) { page.Full = rest; page.Rest = null; }
        int from = page.Rest == null ? -1 : page.Full.Length - page.Rest.Length, to = page.Full.Length - rest.Length;
        page.Rest = rest;
        if (from == to) return;
        if (to == 0 && rest.All(c => char.IsDigit(c) || c is ',' or '.' or ' ')) { page.IsPurse = true; _money = rest.Trim(); return; }
        if (page.IsPurse) return;
        int start = 0;
        foreach (string part in page.Full.Split(PageEnd))
        {
            if (start > from && start <= to && part.Length > 0) _said.Enqueue(Named.Replace(part, NameFor));
            start += part.Length + 1;
        }
    }

    private const char PageEnd = '\u2228';

    private static void Cleared(Win __0) { if (Fresh && __0 != null && _pages.TryGetValue(__0.Pointer, out var page)) page.Rows.Clear(); }

    private static void Moved(Win __1, byte __3) { if (!Fresh) return; float now = Time.realtimeSinceStartup; if (_row != __3 || _list?.Pointer != __1?.Pointer || now - _lastMove > 0.3f) _movedAt = now; _lastMove = now; _list = __1; _row = __3; _moved = true; }

    public static void Tick()
    {
        float now = Time.realtimeSinceStartup;
        if (_failed || now < _next) return;
        _next = now + 0.02f;
        try
        {
            if (_game == null || !Fresh) { if (Active) Leave(); return; }
            if (!Active || _play == null)
            {
                Active = true;
                _play = _game switch
                {
                    Over.Overlay_mogura m => new Moles(m),
                    Over.Overlay_kikori k => new Cliff(k),
                    Over.Overlay_h_dance d => new Dancing(d),
                    Over.Overlay_fishing f => new Fishing(f),
                    Over.Overlay_rbattle r => new Cooking(r),
                    _ => null
                };
            }
            Words();
            try { _play?.Tick(); }
            catch (Exception e)
            {
                _play = new Silent();   // the words are still read
                Plugin.Logger.LogWarning($"[Minigame] this game's own sounds are off: {e}");
            }
        }
        catch (Exception e)
        {
            _failed = true;
            Leave();
            Plugin.Logger.LogWarning($"[Minigame] turned off for this session: {e}");
        }
    }

    private static void Leave()
    {
        Active = false;
        _play = null;
        _game = null;
        _list = null;
        _said.Clear();
        _pages.Clear();
        _rowTold = _money = null;
    }

    /// <summary>F2: how the game stands.</summary>
    public static bool Status()
    {
        if (!Active) return false;
        string text = _play?.Status(), money = _money == null ? null : $"You have {_money} potch";
        text = string.Join(". ", new[] { text, money }.Where(t => !string.IsNullOrEmpty(t)));
        Speech.Speak(text.Length > 0 ? text : "Nothing to report");
        return true;
    }

    private static string _rowTold, _money;
    private static readonly System.Text.RegularExpressions.Regex Codes = new(@"<[^>]*>|[\x00-\x1f\s\u2220\u2228]+");
    private static string Tidy(string text) => Codes.Replace(text ?? "", " ").Trim();

    private static void Words()
    {
        bool fresh = false;
        while (_said.Count > 0)
        {
            string text = Tidy(_said.Dequeue());
            if (text.Length == 0) continue;
            Speech.Speak(text, false);
            fresh = true;
        }
        float now = Time.realtimeSinceStartup;
        foreach (var page in _pages.Values)
        {
            page.WasOpen = page.Open;
            page.Open = page.Win.ui != null && page.Win.ui.gameObject.activeInHierarchy;
            if (page.Open && !page.WasOpen) { page.Told = page.All = ""; page.OpenedAt = now; if (_rowOf == page.Win.Pointer) _rowOf = IntPtr.Zero; }
        }
        if (_moved)
        {
            if (now - _movedAt > 0.6f) _moved = false;
            if (_list != null && _pages.TryGetValue(_list.Pointer, out var page) && page.Open && now - page.ChangedAt > 0.1f && now - _movedAt > 0.08f)
            {
                _moved = false;
                page.BarAt = now;
                page.Boxed = false;
                page.All = page.Until(99);
                string row = page.Row(_row);
                bool opened = _list.Pointer != _rowOf;
                page.First = opened ? _row : Math.Min(page.First, _row);
                string title = page.Until(page.First);   // the question stands above the first answer
                if (title.Length > 0 && title != page.Told && !page.Told.StartsWith(title))
                {
                    page.Told = title;
                    Speech.Speak(title, false);
                    opened = true;
                }
                if (row.Length > 0 && (row != _rowTold || opened)) { Speech.Speak(row, !fresh && !opened); _rowTold = row; _rowOf = _list.Pointer; }
            }
        }
        // A window without a bar only informs. Wait until it is written in full, and a little
        // longer for the bar, which a list gets after its text.
        foreach (var page in _pages.Values)
        {
            if (page.Boxed && now - page.OpenedAt < 1.2f || now - page.BarAt < 0.3f || !page.Open || now - page.ChangedAt < 0.3f || now - page.OpenedAt < 0.6f) continue;
            string text = page.Until(99);
            if (text == page.All) continue;
            page.Told = page.All = text;
            if (Purse.IsMatch(text)) _money = text.Split(' ')[0];
            else if (!page.IsPurse) Speech.Speak(text, false);
        }
    }

    /// <summary>Rows of a table get a comma between them; a sentence that runs on does not.</summary>
    private static string Join(IEnumerable<string> rows)
    {
        string all = "";
        foreach (string row in rows) all += all.Length == 0 ? row : (".,!?:;".Contains(all[^1]) || char.IsLower(row[0]) ? " " : ", ") + row;
        return all;
    }

    private static IntPtr _rowOf;
    private static readonly System.Text.RegularExpressions.Regex Purse = new(@"^[\d,. ]+\s*\w*$");

    // ── The mole game ───────────────────────────────────────────────────────

    /// <summary>Six holes, three on each side. A mole is a tone from its side, high, middle or low
    /// like its hole; a woodchuck, which must be left alone, is a thud from there.</summary>
    private sealed class Moles : IGame
    {
        private static bool _explained;
        private readonly Over.Overlay_mogura _o;
        private readonly int[] _hole = Enumerable.Repeat(-1, 16).ToArray();
        private int _miss, _clock = 99;
        private bool _running;

        public Moles(Over.Overlay_mogura o) => _o = o;

        public void Tick()
        {
            var d = _o.dw;
            if (d == null) return;
            bool running = d.sub_step == 8 && d.mw != null && d.mw.step == 1 && d.mogura != null;
            if (!_explained && d.sub_step == 7)
            {
                _explained = true;
                Speech.Speak("A tone from the left or the right, high, middle or low, is a mole in that hole. A thud is a woodchuck: leave it alone. " +
                    "The left holes are W, A and S, or the directions up, left and down. The right holes are C, X and Z, or the buttons on top, right and bottom", false);
            }
            if (running != _running)
            {
                _running = running;
                _miss = 0;
                _clock = 99;
                if (!running) Speech.Speak($"Score {d.now_score}", false);
            }
            if (!running) { Array.Fill(_hole, -1); return; }
            for (int i = 0; i < d.mogura.Length && i < _hole.Length; i++)
            {
                var m = d.mogura[i];
                int hole = m?.holl_no ?? -1;
                if (hole == _hole[i]) continue;
                _hole[i] = hole;
                if (hole >= 0) Sounds.Play(m.mogura_type == 3 ? Cue.Wall : Cue.Guide, hole >= 3 ? -1 : 1, hole is 5 or 0 ? 1 : hole is 4 or 1 ? 0 : -1);
            }
            if (d.mogura_miss_num > _miss) Speech.Speak($"Miss {d.mogura_miss_num}", false);
            _miss = d.mogura_miss_num;
            int left = d.mw.mogura_timer / 60;
            if (left != _clock && left is 30 or 20 or 10) Speech.Speak($"{left} seconds", false);
            _clock = left;
        }

        public string Status() => _o.dw == null ? null : $"Score {_o.dw.now_score}, best {_o.dw.max_score}. Misses {_o.dw.mogura_miss_num}. {(_o.dw.mw?.mogura_timer ?? 0) / 60} seconds left";
    }

    // ── The cliff race ──────────────────────────────────────────────────────

    /// <summary>Three climbers race up ropes by throwing a die. A 1 brings a flying squirrel that
    /// knocks the climber down to the last mark left in the rock.</summary>
    private sealed class Cliff : IGame
    {
        private const int Start = 28, Goal = 2;
        private readonly Over.Overlay_kikori _o;
        private readonly int[] _knot = { 0, 0, 0 }, _mark = { 0, 0, 0 };
        private int _turn = -1, _me = -1, _die, _was;

        public Cliff(Over.Overlay_kikori o) => _o = o;

        private static bool Ready(Over.kikori_h.KIKORI_WORK w) => w?.kc_type != null && w.kc_type.Length >= 3 && w.kc_type[0] != null && w.kc_type[2] != null;

        private string Who(int i) => i == _me ? "You" : i switch { 0 => "Red", 1 => "Blue", _ => "Green" };

        public void Tick()
        {
            var w = _o.kikori;
            if (!Ready(w)) return;
            int turn = w.kikori_turn, step = w.kikori_step;
            if (turn > 2) return;
            // Only the player gets the menu with the die.
            if (step == 2 && _me < 0 && w.box?.win?.ui != null && w.box.win.ui.gameObject.activeInHierarchy && w.ent_type?.flg != 1) _me = turn;
            if (turn != _turn || step == 0 && _was != 0)
            {
                _die = 0;
                for (int i = 0; i < 3; i++) Moved(i, Start - w.kc_type[i].kc_pos_no, Start - w.kc_type[i].mark_pos_no);
                if (turn != _turn && turn == _me) Speech.Speak(Places(), false);
                _turn = turn;
            }
            _was = step;
            if (step == 4 && _die == 0 && w.dice_deme > 0)
            {
                _die = w.dice_deme;
                Speech.Speak($"{Who(turn)} roll{(turn == _me ? "" : "s")} {_die}{(_die == 1 ? ". A flying squirrel swoops in" : "")}", false);
            }
        }

        private void Moved(int i, int knot, int mark)
        {
            if (mark != _mark[i] && mark == knot && mark > 0) Speech.Speak($"{Who(i)} place{(i == _me ? "" : "s")} a mark at knot {mark}", false);
            else if (knot < _knot[i]) Speech.Speak($"{Who(i)} {(i == _me ? "are" : "is")} knocked down to knot {knot}", false);
            else if (knot > _knot[i]) Speech.Speak($"{Who(i)}, knot {knot}", false);
            _knot[i] = knot;
            _mark[i] = mark;
        }

        private string Places() =>
            $"{(_me >= 0 ? One(_me) + ". " : "")}{string.Join(". ", Enumerable.Range(0, 3).Where(i => i != _me).Select(One))}";

        private string One(int i) => $"{Who(i)}, knot {_knot[i]} of {Start - Goal}, mark {(_mark[i] > 0 ? _mark[i].ToString() : "none")}";

        public string Status()
        {
            var w = _o.kikori;
            if (!Ready(w)) return null;
            for (int i = 0; i < 3; i++) { _knot[i] = Start - w.kc_type[i].kc_pos_no; _mark[i] = Start - w.kc_type[i].mark_pos_no; }
            return Places();
        }
    }

    // ── The dance ───────────────────────────────────────────────────────────

    /// <summary>The teacher dances a row of steps, one each second, and you repeat them in the same
    /// beat. Her steps are said as she shows them; in your turn every beat is a tone.</summary>
    private sealed class Dancing : IGame
    {
        private static readonly string[] Steps = { "Up", "Left", "Right", "Down", "L", "R" };
        private readonly Over.Overlay_h_dance _o;
        private int _beat = -1, _step = -1, _wrong, _given;

        public Dancing(Over.Overlay_h_dance o) => _o = o;

        public void Tick()
        {
            var d = _o.dance_work;
            if (d?.kal_buf == null) return;
            if (d.step != _step)
            {
                _step = d.step; _beat = -1; _wrong = d.dance_flg; _given = d.input_num;
                Plugin.Logger.LogDebug($"[Minigame] dance step {_step}, level {d.level}");
            }
            if (d.timer == 0) return;
            if (_step == 4)
            {
                int beat = d.timer / 60;
                if (beat == _beat || beat >= d.kal_buf.Length) return;
                _beat = beat;
                if (beat < d.level * 8) Speech.Speak(Steps[Math.Min(d.kal_buf[beat], (byte)5)]);
                return;
            }
            // Your turn. Each step belongs in the middle of its beat, which is where the sound comes.
            int now = (d.timer + 30) / 60;
            if (now != _beat) { _beat = now; Sounds.Play(Cue.Guide, 0, -1); }
            if (d.input_num == _given) return;
            _given = d.input_num;
            if (d.dance_flg != _wrong) { _wrong = d.dance_flg; Sounds.Play(Cue.Wall); }
        }

        public string Status() => null;
    }

    // ── Fishing ─────────────────────────────────────────────────────────────

    /// <summary>Once a fish bites, the pull on the line has to stay in a band that moves with the
    /// fish: below it the fish swims off, above it the line gives. A low, middle or high tone says
    /// where the pull is.</summary>
    private sealed class Fishing : IGame
    {
        private readonly Over.Overlay_fishing _o;
        private int _step = -1, _far = -1;
        private float _nextTone;

        public Fishing(Over.Overlay_fishing o) => _o = o;

        public void Tick()
        {
            var b = _o.bfi;
            if (b == null) return;
            if (b.stp != _step)
            {
                _step = b.stp;
                _far = -1;
                if (_step == 7) Speech.Speak("The line is in the water", false);
                if (_step == 8) { Sounds.Play(Cue.InReach); Speech.Speak("A bite! Press Confirm again and again. Low tone, pull harder. High tone, ease off. Middle tone, just right"); }
            }
            if (_step != 9 || b.fish == null) return;
            float now = Time.realtimeSinceStartup;
            if (now > _nextTone)
            {
                _nextTone = now + 0.3f;
                int half = b.fish.pow_range / 2;
                Sounds.Play(Cue.Guide, 0, b.shu_power < b.fish.now_power - half ? -1 : b.shu_power > b.fish.now_power + half ? 1 : 0);
            }
            int far = (b.distance + 50) / 100;
            if (far != _far) { if (_far >= 0) Speech.Speak($"{far * 100}", false); _far = far; }
        }

        public string Status() => _o.bfi == null || _step != 9 ? null : $"Distance {_o.bfi.distance}";
    }

    // ── The cooking contest ─────────────────────────────────────────────────

    private sealed class Cooking : IGame
    {
        // Everything the host says and all lists are windows, and read as such. What is left are the
        // moments without words: the cooking itself, where Confirm has to be pressed over and over,
        // and the judges' signs with their points.
        private readonly Over.Overlay_rbattle _o;
        private int _step = -1, _done = -1;
        private bool _signs;
        private int _total;
        private float _totalAt = float.MaxValue;
        public Cooking(Over.Overlay_rbattle o) => _o = o;

        public void Tick()
        {
            var w = _o.rb_work;
            if (w == null) return;
            if (w.step != _step)
            {
                Plugin.Logger.LogDebug($"[Minigame] cooking step {w.step}");
                _step = w.step; _done = -1;
            }
            if (_step == 5 && w.timer is > 0 and < 1500 && w.percent > 0)
            {
                int done = w.percent / 20;
                if (_done < 0) { _done = done; Speech.Speak("Press Confirm again and again, as fast as you can", false); }
                else if (done > _done) { _done = done; Speech.Speak($"{done * 20} percent", false); }
            }
            // The totals count up on the screen: say them once they stand still.
            int total = w.total0 * 1000 + w.total1;
            if (total != _total) { _total = total; _totalAt = total == 0 ? float.MaxValue : Time.realtimeSinceStartup + 0.7f; }
            if (Time.realtimeSinceStartup > _totalAt)
            {
                _totalAt = float.MaxValue;
                Speech.Speak($"Total: your side {w.total0}, the challenger {w.total1}", false);
            }
            bool signs = w.p_flg is { Length: >= 4 } f && f[0] != 0 && f[1] != 0 && f[2] != 0 && f[3] != 0;
            if (signs == _signs) return;
            _signs = signs;
            if (!signs || w.point_anime == null) return;
            var points = new int[4];
            for (int i = 0; i < 4; i++) points[i] = Math.Max(0, w.point_anime[i].anime_no - 3);
            Speech.Speak($"Points: {string.Join(", ", points)}. Together {points[0] + points[1] + points[2] + points[3]}", false);
        }

        public string Status() => _o.rb_work is { step: 5 } w ? $"{w.percent} percent cooked" : null;
    }
}
