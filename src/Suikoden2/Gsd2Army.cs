extern alias g2;
using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Battle = g2::w_battle;
using Land = g2::w_data;
using People = g2::w_chara;
using Units = g2::w_unit;

namespace SuikodenAccess;

// ─────────────────────────────────────────────────────────────────────────────
// SUIKODEN II ARMY BATTLES - units on a field of 16 by 12 squares.
//
// The game keeps the whole battle in static fields: w_battle (whose turn, the
// cursor, the step being played), w_unit (the units), w_data (the ground) and w_win
// (the open menu). So nothing is hooked: this class looks 20 times a second and says
// what changed. Force 0 is the player's side, 1 the enemy's.
//
// w_battle.move_map holds the squares that can be chosen now: where the unit can go,
// whom it can attack, whom a rune reaches.
// ─────────────────────────────────────────────────────────────────────────────
internal static class Gsd2Army
{
    // w_battle.__WAR_STEP, the ones that matter here
    private const int PickUnit = 4, PickSquare = 5, PickAction = 9, PickEnemy = 10, FightOpens = 14, Fight = 15,
                      FightCloses = 16, PickRune = 19, PickWay = 20, PickRuneTarget = 21, ConfirmArea = 22, PickArea = 23,
                      Options = 25, EndTurn = 26, LeaveIt = 28;
    private const int Width = 16, Height = 12, InBattle = 4, AskEndTurn = 526, AskLeaveIt = 527;
    private const float Every = 0.05f;

    private sealed class Unit
    {
        public int Force, No, X, Y, Flag, Damage, Hp;
        public bool Done;
        public string Name;
        public bool Here => Flag == 1;
        public int Left => Math.Max(0, Hp - Damage);
    }

    private sealed class Rune { public Unit Unit; public int Chara, Slot, Left; public string Name; }

    private static readonly List<Rune> _runes = new();
    private static readonly Unit[,] _units = new Unit[2, 15];
    private static readonly HashSet<string> _panel = new();      // words of the screen's own panels
    private static float _next, _movedAt;
    private static bool _begun, _failed;
    private static int _step = -1, _x = -1, _y = -1, _cursor = -1, _menu = -1, _force = -1;
    private static (Unit who, Unit whom) _fight;
    private static bool _someoneHurt;
    private static readonly List<Unit> _moving = new();

    private static int _kind, _at = -1;                         // J, L, U, O: the list of units
    private static int _way;
    private static string _banner;
    private static readonly string[] Ways = { "North", "East", "South", "West" };   // w_battle.area_select
    private static readonly string[] Kinds = { "Your units", "Enemies", "Towns and castles" };
    private static bool _j, _k, _l, _u, _o, _g, _h, _i, _p;

    internal static bool Active => _begun;

    public static void Tick()
    {
        if (_failed) return;
        try
        {
            Banner();
            if (_begun) Keys();                                 // every frame, or presses are missed
            float now = Time.realtimeSinceStartup;
            if (now < _next) return;
            _next = now + Every;
            if (!On()) { if (_begun) Forget(); else _next = now + 0.5f; return; }
            if (!_begun) { Begin(); return; }
            Look(now);
        }
        catch (Exception e)
        {
            _failed = true; _begun = false;
            Plugin.Logger.LogWarning($"[Army2] turned off for this session: {e}");
        }
    }

    private static bool On() => g2::War2UIHD.g_uiHD != null && (int)g2::w_main.war_main_step is >= 3 and <= 5
                                && Units.unit != null;

    private static void Forget()
    {
        _begun = false; _step = _x = _y = _cursor = _menu = _force = _at = -1; _kind = 0;
        _fight = default; _moving.Clear(); _panel.Clear(); Array.Clear(_units, 0, _units.Length);
    }

    private static void Begin()
    {
        Read();
        _panel.Clear();
        foreach (int id in new[] { 516, 517, 518, 521, 522, 523, 524, 525, 526, 527, 617, 618, 619, 620 }) _panel.Add(Word(id));
        for (int rune = 1; rune < 26; rune++) if (Word(People.GetTokusyuName(rune)) is { Length: > 0 } name) _panel.Add(name);
        foreach (var unit in _units) if (!string.IsNullOrEmpty(unit?.Name)) _panel.Add(unit.Name);
        ListRunes();
        _begun = true;
        Dlg.ResetNarration();                                   // the panels are filled already
        int mine = All(0).Count(), theirs = All(1).Count();
        Plugin.Logger.LogInfo($"[Army2] army battle {(g2::war_h.g_w_war_no)}, map {(g2::war_h.g_w_map_no)}, {mine} against {theirs}");
        string title = Clean(GameObject.Find("UI_Root/UI_Canvas_Root/WarHDHeader/Img_Bg/Text")?.GetComponent<TMP_Text>()?.text);
        Speech.Speak($"Army battle{(string.IsNullOrEmpty(title) ? "" : ": " + title)}. {Count(mine, "unit")} against {theirs}.", false);
    }

    // ── what changed ────────────────────────────────────────────────────────

    private static void Look(float now)
    {
        Runes();
        Changes(now);

        if ((int)g2::w_main.war_main_step != InBattle) return;
        int step = Step(), before = _step;
        _step = step;

        if (step >= 0 && Battle.active_force != _force)
        {
            _force = Battle.active_force;
            Speech.Speak(_force == 0 ? $"Turn {Round}, your side." : "Enemy turn.", false);
        }

        if (step != before)
        {
            if (step is FightOpens or Fight && _fight.who == null) FightBegins();
            if (_fight.who != null && step is not (FightOpens or Fight or FightCloses or 17)) FightEnds();
            // Told again even if the cursor is where it was: it is the next thing to decide.
            if (step is PickUnit or PickEnemy or (>= PickWay and <= PickArea)) _x = -1;
        }

        Menu(step);
        if (Mine && Choosing(step)) Cursor(step);
    }

    // The game counts each side's turn separately.
    private static long Round => (g2::war_sys.turn + 1) / 2;

    // ── the large words over the field: Victory, Defeat, Retreat ────────────
    // Their objects are always on, so only the calls that show them tell anything.

    internal static bool TryHook(Harmony h)
    {
        foreach (var name in new[] { nameof(g2::WarUIText.OpenWinEffect), nameof(g2::WarUIText.OpenLoseEffect), nameof(g2::WarUIText.OpenWithdrawalEffect) })
            h.Patch(typeof(g2::WarUIText).GetMethod(name), postfix: new HarmonyMethod(typeof(Gsd2Army), nameof(Shown)));
        return true;
    }

    private static void Shown(System.Reflection.MethodBase __originalMethod) => _banner = __originalMethod.Name;

    private static void Banner()
    {
        if (_banner == null) return;
        string part = _banner.Contains("Win") ? "Win" : _banner.Contains("Lose") ? "Lose" : "Withdrawal";
        _banner = null;
        var words = GameObject.Find("UI_Root/UI_Canvas_Root/WarUIText/" + part)?.GetComponentInChildren<TMP_Text>()?.text;
        Speech.Speak(Clean(words) is { Length: > 0 } say ? say : part == "Win" ? "Victory" : part == "Lose" ? "Defeat" : "Retreat", false);
    }

    private static bool Mine => Battle.active_force == 0 && Battle.now_unit_control == 0;

    private static bool Choosing(int step) => step is PickUnit or PickSquare or PickEnemy or (>= PickWay and <= PickArea);

    private static void Cursor(int step)
    {
        // Some runes have no cursor: they go one way, or reach everything around the unit.
        if (step is PickWay or ConfirmArea)
        {
            int way = step == PickWay ? Battle.area_select : 0;
            if (_x >= 0 && way == _way) return;
            bool opened = _x < 0;
            _x = 0; _way = way;
            string where = step == PickWay && way is >= 0 and < 4 ? Ways[way] + ": " : "";
            Speech.Speak($"{where}{Reached(Battle.move_map)}", !opened);
            return;
        }
        int x = Battle.cursor_x, y = Battle.cursor_y;
        if (x == _x && y == _y) return;
        bool first = _x < 0;
        _x = x; _y = y;
        string say = Square(x, y, step);
        if (step == PickEnemy) say += Odds(x, y);
        if (step == PickArea) say += ". " + Reached(g2::war_sys.map);
        Speech.Speak($"{say}. {x + 1}, {y + 1}", !first);
    }

    /// <summary>The units on the coloured squares.</summary>
    private static string Reached(Il2CppStructArray<byte> squares)
    {
        var hit = new List<string>();
        for (int i = 0; i < squares.Length; i++)
            if (squares[i] != 0 && At(i % Width, i / Width) is { } u && !(u.Force == 0 && u.No == Battle.active_unit_number)) hit.Add(Who(u));
        return hit.Count == 0 ? "reaches nobody" : $"reaches {string.Join(", ", hit)}";
    }

    private static void Changes(float now)
    {
        var old = new Unit[2, 15];
        Array.Copy(_units, old, _units.Length);
        Read();
        for (int f = 0; f < 2; f++) for (int n = 0; n < 15; n++)
        {
            Unit was = old[f, n], is_ = _units[f, n];
            if (was == null || is_ == null) continue;
            if (is_.Flag != was.Flag)
            {
                if (is_.Here && !string.IsNullOrEmpty(is_.Name)) { _panel.Add(is_.Name); ListRunes(); Speech.Speak($"{Who(is_)} arrives at {Place(is_)}", false); }
                else if (was.Here) { _someoneHurt = true; Speech.Speak($"{Who(is_)} {(is_.Flag == 2 ? "is defeated" : "leaves the field")}", false); }
            }
            else if (is_.Here && is_.Damage != was.Damage)
            {
                _someoneHurt = true;
                bool worse = is_.Damage > was.Damage;
                if (!worse || is_.Left > 0) Speech.Speak($"{Who(is_)} {(worse ? "is hit" : "recovers")}, {is_.Left} of {is_.Hp} left", false);
            }
            // A move may pass through several squares: tell only where it ends.
            if (is_.Here && was.Here && (is_.X != was.X || is_.Y != was.Y)) { _movedAt = now; if (!_moving.Exists(m => m.Force == f && m.No == n)) _moving.Add(was); }
        }
        if (_moving.Count == 0 || now - _movedAt < 0.3f) return;
        foreach (var from in _moving)
        {
            var unit = _units[from.Force, from.No];
            // The player has just chosen this square, and heard it.
            if (!unit.Here || from.Force == 0 && Mine && unit.No == Battle.active_unit_number) continue;
            Speech.Speak($"{Who(unit)} moves to {Place(unit)}", false);
        }
        _moving.Clear();
    }

    private static void FightBegins()
    {
        int af = g2::w_bdisp.at_force, au = g2::w_bdisp.at_unit, df = g2::w_bdisp.df_force, du = g2::w_bdisp.df_unit;
        if (Battle.active_unit_number >= 0 && Battle.target_unit_number >= 0 && _step == FightOpens)
        { af = Battle.active_force; au = Battle.active_unit_number; df = Battle.target_force; du = Battle.target_unit_number; }
        Unit who = Get(af, au), whom = Get(df, du);
        if (who == null || whom == null) return;
        _fight = (who, whom); _someoneHurt = false;
        Speech.Speak($"{Who(who)} attacks {Who(whom)}", false);
    }

    private static void FightEnds()
    {
        if (!_someoneHurt) Speech.Speak("No damage", false);
        _fight = default;
    }

    /// <summary>Every rune has a number of uses, so one going down tells who used what.</summary>
    private static void Runes()
    {
        foreach (var rune in _runes)
        {
            int left = People.GetCharaTokusyuKaisu(rune.Chara, rune.Slot), before = rune.Left;
            rune.Left = left;
            if (left >= before) continue;
            _someoneHurt = true;                                // a rune is no failed attack
            Speech.Speak($"{Who(rune.Unit)} uses {rune.Name}", false);
        }
    }

    private static void ListRunes()
    {
        _runes.Clear();
        foreach (var unit in All(0).Concat(All(1))) for (int i = 0; i < 3; i++)
        {
            int who = Units.GetUnitChara(unit.Force, unit.No, i);
            for (int slot = 0; who >= 0 && slot < 3; slot++)
                if (People.GetCharaTokusyuKaisuMax(who, slot) > 0)
                    _runes.Add(new Rune { Unit = unit, Chara = who, Slot = slot, Left = People.GetCharaTokusyuKaisu(who, slot), Name = Word(People.GetTokusyuName((int)People.GetCharaTokusyu(who, slot))) });
        }
    }

    // ── menus ───────────────────────────────────────────────────────────────

    private static void Menu(int step)
    {
        var menu = step switch
        {
            PickAction => Battle.sel_win_data,
            PickRune => Battle.tokusyu_sel_win_data,
            Options => Battle.option_win_data,
            EndTurn => Battle.all_manuved_win_data,
            LeaveIt => Battle.all_extrust_win_data,
            _ => null
        };
        if (menu == null || !Mine) { _menu = -1; return; }
        if (g2::w_win.window_step != 1) return;                  // not open, or closing
        int at = g2::w_win.win_cursor;
        if (_menu == menu.Index && at == _cursor) return;
        bool first = _menu != menu.Index;
        string say = Row(menu, at);
        if (say == null) return;
        _menu = menu.Index; _cursor = at;
        if (first && step == EndTurn) say = $"{Word(AskEndTurn)} {say}";
        if (first && step == LeaveIt) say = $"{Word(AskLeaveIt)} {say}";
        if (step is PickAction or Options) Narration.LabelWithDescription(say, first);
        else Speech.Speak(say, !first);
    }

    private static string Row(g2::SELECT_WINDOW_TYPE menu, int at)
    {
        var words = menu.strings;
        if (at < 0 || words == null || at >= words.Length || at >= menu.max_select) return null;
        string say = Word(words[at]);
        if (string.IsNullOrEmpty(say)) return null;
        if (menu.sel_flag != null && at < menu.sel_flag.Length && menu.sel_flag[at] == 0) say += ", not possible";
        if (menu.Index != Battle.tokusyu_sel_win_data.Index) return say;
        if (menu.sel_kaisuMax != null && at < menu.sel_kaisuMax.Length && menu.sel_kaisuMax[at] > 0)
            say += $", {menu.sel_kaisu[at]} of {menu.sel_kaisuMax[at]} uses";
        for (int rune = 1; rune < 26; rune++)
            if (People.GetTokusyuName(rune) == words[at]) return $"{say}. {Word(People.GetTokusyuHelpMessage(rune))}";
        return say;
    }

    // ── telling about units and squares ─────────────────────────────────────

    private static string Square(int x, int y, int step)
    {
        var unit = At(x, y);
        string ground = Ground(x, y);
        if (unit == null) return ground;
        string say = $"{Who(unit)}, {Numbers(unit)}";
        if (unit.Force == 0 && unit.Done && step == PickUnit) say += ", has moved";
        return ground == Ground(0) ? say : $"{say}, in {ground}";
    }

    private static string Numbers(Unit u) =>
        $"attack {Units.GetUnitPower(u.Force, u.No)}, defense {Units.GetUnitToughness(u.Force, u.No)}, health {u.Left} of {u.Hp}";

    /// <summary>The chance of a hit each way, when the game shows it (it takes a scout).</summary>
    private static string Odds(int x, int y)
    {
        var target = At(x, y);
        if (target == null || Battle.attack_percent_disp_flag == 0) return "";
        byte f = (byte)Battle.active_force, u = (byte)Battle.active_unit_number, tf = (byte)target.Force, tu = (byte)target.No;
        return $". Chance to hit {(g2::w_kekka.CalcAttackHitRate(f, u, tf, tu))} percent, to be hit {(g2::w_kekka.CalcAttackHitRate(tf, tu, f, u))}";
    }

    private static string Details(Unit u)
    {
        int reach = Units.GetUnitAttackRange(u.Force, u.No);
        var with = new List<string>();
        var runes = new List<string>();
        for (int i = 0; i < 3; i++)
        {
            int who = Units.GetUnitChara(u.Force, u.No, i);
            if (who < 0) continue;
            string name = Clean(People.GetCharaUnitNameString(who));
            if (!string.IsNullOrEmpty(name) && name != u.Name) with.Add(name);
            for (int r = 0; r < 3; r++)
            {
                int rune = (int)People.GetCharaTokusyu(who, r);
                if (rune <= 0) continue;
                int max = People.GetCharaTokusyuKaisuMax(who, r);
                runes.Add(Word(People.GetTokusyuName(rune)) + (max > 0 ? $" {People.GetCharaTokusyuKaisu(who, r)} of {max}" : ""));
            }
        }
        string say = $"{Who(u)} at {Place(u)}. {Numbers(u)}, attacks over {Count(reach, "square")}";
        if (with.Count > 0) say += $". With {string.Join(" and ", with)}";
        if (runes.Count > 0) say += $". {string.Join(", ", runes)}";
        return say + ".";
    }

    private static string Who(Unit u) => u.Force == 0 ? u.Name : $"enemy {u.Name}";

    private static string Place(Unit u) => $"{u.X + 1}, {u.Y + 1}";

    private static string Ground(int x, int y) => x < 0 || y < 0 || x >= Width || y >= Height ? "outside" : Ground(Land.GetFieldData(x, y));

    // From the costs in w_data.field_move_cost, compared with the pictures of the fields.
    private static string Ground(int kind) => kind switch
    {
        0 => "open ground", 1 => "forest", 3 => "town or castle", 4 => "castle wall", 5 => "castle gate", _ => "impassable"
    };

    private static string Way(int x, int y)
    {
        int dx = x - Battle.cursor_x, dy = y - Battle.cursor_y;
        if (dx == 0 && dy == 0) return "under the cursor";
        var parts = new List<string>();
        if (dy != 0) parts.Add($"{Math.Abs(dy)} {(dy < 0 ? "north" : "south")}");
        if (dx != 0) parts.Add($"{Math.Abs(dx)} {(dx < 0 ? "west" : "east")}");
        return string.Join(", ", parts);
    }

    private static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n} {what}s";

    // ── keys: the same ones that list targets while walking ─────────────────

    private static void Keys()
    {
        var kb = Keyboard.current;
        if (kb == null) return;
        bool j = HotKey.Hit(kb, Key.J, ref _j), l = HotKey.Hit(kb, Key.L, ref _l), k = HotKey.Hit(kb, Key.K, ref _k),
             u = HotKey.Hit(kb, Key.U, ref _u), o = HotKey.Hit(kb, Key.O, ref _o), g = HotKey.Hit(kb, Key.G, ref _g),
             h = HotKey.Hit(kb, Key.H, ref _h), i = HotKey.Hit(kb, Key.I, ref _i), p = HotKey.Hit(kb, Key.P, ref _p);
        if (!(j || l || k || u || o || g || h || i || p)) return;
        if ((int)g2::w_main.war_main_step != InBattle) return;

        if (u || o)
        {
            _kind = (_kind + (o ? 1 : Kinds.Length - 1)) % Kinds.Length; _at = -1;
            Narration.Label($"{Kinds[_kind]}, {Targets().Count}");
            return;
        }
        if (h) { Narration.Label($"{Square(Battle.cursor_x, Battle.cursor_y, _step)}. {Battle.cursor_x + 1}, {Battle.cursor_y + 1}"); return; }
        if (i) { Near(); return; }

        var all = Targets();
        if (all.Count == 0) { Narration.Label($"{Kinds[_kind]}, none"); return; }
        if (j) _at = _at <= 0 ? all.Count - 1 : _at - 1;
        if (l) _at = _at >= all.Count - 1 ? 0 : _at + 1;
        _at = Math.Clamp(_at, 0, all.Count - 1);
        var (x, y, name) = all[_at];
        var unit = At(x, y);
        if (p) { Narration.Label(unit != null && _kind != 2 ? Details(unit) : $"{name}, {Way(x, y)}"); return; }
        if (g) { Jump(x, y); return; }
        Narration.Label($"{name}{(unit != null && _kind != 2 ? ", " + Numbers(unit) : "")}, {Way(x, y)}, {_at + 1} of {all.Count}");
    }

    private static List<(int x, int y, string name)> Targets()
    {
        if (_kind < 2)
            return All(_kind).OrderBy(Away).Select(u => (u.X, u.Y, u.Name + (u.Force == 0 && u.Done ? ", has moved" : ""))).ToList();
        var found = new List<(int, int, string)>();
        for (int y = 0; y < Height; y++) for (int x = 0; x < Width; x++)
            if (Land.GetFieldData(x, y) == 3) found.Add((x, y, At(x, y) is { } u ? $"{Ground(3)} with {Who(u)}" : Ground(3)));
        return found;
    }

    /// <summary>G: put the cursor on the chosen unit, as far as the game lets it go there now.</summary>
    private static void Jump(int x, int y)
    {
        bool can = Mine && Choosing(_step) && (_step == PickUnit || Battle.move_map[y * Width + x] != 0);
        if (!can) { Narration.Label(Mine && Choosing(_step) ? "Out of reach" : "The cursor cannot be moved now"); return; }
        Battle.cursor_x = x; Battle.cursor_y = y;
        if (x == _x && y == _y) _x = -1;                        // already there: say it all the same
    }

    private static int Away(Unit u) => Math.Abs(u.X - Battle.cursor_x) + Math.Abs(u.Y - Battle.cursor_y);

    private static void Near()
    {
        var near = All(0).Concat(All(1)).Where(u => Away(u) is > 0 and <= 4).OrderBy(Away).Select(u => $"{Who(u)} {Way(u.X, u.Y)}").ToList();
        Narration.Label(near.Count == 0 ? "No units within 4 squares" : string.Join(". ", near));
    }

    /// <summary>F2: whose turn, how the sides stand, and everything about the unit under the cursor.</summary>
    internal static bool Status()
    {
        if (!_begun) return false;
        int ready = All(0).Count(u => !u.Done);
        string say = $"Turn {Round}. {Count(All(0).Count(), "unit")}, {ready} still to move, against {All(1).Count()}.";
        var unit = At(Battle.cursor_x, Battle.cursor_y);
        Narration.Label(unit == null ? $"{say} {Square(Battle.cursor_x, Battle.cursor_y, _step)}." : $"{say} {Details(unit)}");
        return true;
    }

    /// <summary>The words of the unit panel and the menus, which the dialogue reader must leave alone.</summary>
    internal static bool IsPanel(string text)
    {
        if (!_begun || string.IsNullOrWhiteSpace(text)) return false;
        string s = Clean(text);
        return _panel.Contains(s) || s.All(c => char.IsDigit(c) || c is '/' or ' ') || s.StartsWith(Word(618) + " ", StringComparison.Ordinal) || s.StartsWith(Word(619) + " ", StringComparison.Ordinal);
    }

    // ── the game's data ─────────────────────────────────────────────────────

    private static int Step()
    {
        var now = Battle.now_control_act;
        var all = Battle.control_act_data;
        if (now == null || all == null) return -1;
        for (int i = 0; i < all.Length; i++) if (all[i] != null && all[i].Pointer == now.Pointer) return i;
        return -1;
    }

    private static void Read()
    {
        for (int f = 0; f < 2; f++) for (int n = 0; n < 15; n++)
        {
            var raw = Units.unit[f][n];
            var was = _units[f, n];
            if (raw == null) { _units[f, n] = null; continue; }
            _units[f, n] = new Unit
            {
                Force = f, No = n, X = raw.x, Y = raw.y, Flag = raw.flag, Damage = raw.damage,
                Done = raw.manuved_flag != 0,
                // Names and health do not change while a unit is on the field.
                Hp = was != null && was.Flag == raw.flag ? was.Hp : Units.GetUnitHP(f, n),
                Name = was != null && was.Flag == raw.flag ? was.Name : NameOf(f, n)
            };
        }
    }

    private static string NameOf(int force, int no)
    {
        if (Units.unit[force][no].flag == 0) return "";
        string name = Clean(Units.GetUnitBigName(force, no));    // empty for the hero, who has the player's name
        return string.IsNullOrEmpty(name) ? Clean(Units.GetUnitLeaderBigName(force, no)) : name;
    }

    private static Unit Get(int force, int no) => force is 0 or 1 && no is >= 0 and < 15 ? _units[force, no] : null;

    private static IEnumerable<Unit> All(int force)
    {
        for (int n = 0; n < 15; n++) if (_units[force, n] is { Here: true } u) yield return u;
    }

    private static Unit At(int x, int y) => All(0).Concat(All(1)).FirstOrDefault(u => u.X == x && u.Y == y);

    private static string Word(int id) => Clean(g2::string_h.SID_WAR(id));

    // The game's own marks for a new line and a new page.
    private static string Clean(string s) => s == null ? null : DescriptionReader.StripTags(s).Replace('∠', ' ').Replace('∨', ' ').Replace('\n', ' ').Trim();
}
