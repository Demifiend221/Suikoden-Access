using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace SuikodenAccess;

// ─────────────────────────────────────────────────────────────────────────────
// BATTLE NARRATOR - who is hit, for how much, who falls, and what the fight brought.
//
// Damage is shown only as numbers flying off a character. Both games keep everyone
// in battle_work.pm_data, party first and then the enemies, so the hit points are
// watched there, and the status effects too. BattleActions adds who did it. The windows themselves
// (UIBattleMain, UIBattleResultMain) are shared by both games.
// ─────────────────────────────────────────────────────────────────────────────
internal static class BattleNarrator
{
    private const BindingFlags Static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

    private sealed class Member { public string Name, Mp; public int Hp, MaxHp; public bool Dead; }

    private sealed class Gain { public string Name; public int FirstExp = -1, Exp, FirstLevel, Level; }

    private static readonly SortedDictionary<int, Member> _party = new();
    private static readonly SortedDictionary<int, string> _enemies = new();   // cell of the enemy window -> spoken name
    private static readonly SortedDictionary<int, Gain> _gains = new();
    private static readonly Dictionary<int, (int hp, bool dead)> _was = new();
    private static object _main;
    private static readonly Dictionary<int, int> _figures = new(), _atRound = new();
    private static float _next, _gainsAt = -1f;
    private static bool _announced;
    private static string _opening;
    private static int _players, _monsters, _from;       // Suikoden I leaves place 0 of the list empty

    // Suikoden I keeps the battle screen after the fight; walking again is what ends it.
    private static bool _over = true;
    private static float _startedAt;

    internal static bool InBattle
    {
        get
        {
            try { return !_over && _main is Component c && c != null && c.gameObject.activeInHierarchy; }
            catch { return false; }
        }
    }

    internal static int Hook(Func<Type, string, string, int> patch, Type main)
    {
        int n = patch(main, "SetPartyWindowPlayerStatus", nameof(PartyPost));
        var results = Gsd.FindAnywhere("UIBattleResultMain");
        if (results == null) return n;
        n += patch(results, "SetCharacterData", nameof(GainNamePost));
        n += patch(results, "SetCharacterNowParam", nameof(GainNowPost));
        n += patch(results, "SetCharacterUpExp", nameof(GainExpPost));
        n += patch(results, "SetCharacterUpLevel", nameof(GainLevelPost));
        return n;
    }

    /// <summary>A battle window opened: this is the live battle screen.</summary>
    internal static void Note(object main) { _main = main; Begin(); }

    private static void Begin() { _over = false; _startedAt = Time.realtimeSinceStartup; }

    internal static void Start()
    {
        Begin();
        _party.Clear(); _who.Clear(); _enemies.Clear(); _gains.Clear(); _was.Clear(); _figures.Clear(); _atRound.Clear();
        _states.Clear(); _changes.Clear();
        _gainsAt = -1f; _announced = false; _players = _monsters = 0;
        BattleActions.Clear();
    }

    /// <summary>Who the fight is against, once: said with the first command.</summary>
    internal static string TakeOpening() { try { if (InBattle) ReadEnemies(); } catch { } var s = _opening; _opening = null; return s; }

    /// <summary>A party member as a target, by place in the party window.</summary>
    internal static string Health(int index) => _party.TryGetValue(index, out var m) ? $"{m.Name}, {m.Hp} of {m.MaxHp}{StatesOf(FighterOf(m.Name))}" : null;

    internal static string Enemy(int index) => _enemies.TryGetValue(index, out var s) ? s + StatesOf(PlaceOf(index)) : null;

    // ── what the windows are told ───────────────────────────────────────────

    // SetPartyWindowPlayerStatus(int index, Sprite face, string name, int hpNow, int hpMax, mpNow[], mpMax[], bool isDead)
    private static void PartyPost(object[] __args)
    {
        try
        {
            var name = Convert.ToString(__args[2])?.Trim();
            if (string.IsNullOrEmpty(name)) return;
            _party[Convert.ToInt32(__args[0])] = new Member
            {
                Name = name, Hp = Convert.ToInt32(__args[3]), MaxHp = Convert.ToInt32(__args[4]),
                Mp = Charges(__args[5], __args[6]), Dead = Convert.ToBoolean(__args[7]),
            };
        }
        catch { }
    }

    // A fighter keeps their number for the whole fight, but the party window follows the
    // places, and in Suikoden I the back row steps forward when somebody falls.
    private static readonly Dictionary<int, string> _who = new();

    private static Member MemberOf(int i) =>
        _who.TryGetValue(i, out var name) ? _party.Values.FirstOrDefault(m => m.Name == name) : null;

    private static void NameFighters(object all)
    {
        if (_who.Count > 0 || _party.Count < _players) return;
        var left = _party.Values.ToList();
        for (int i = 0; i < _players; i++)
        {
            int max = Convert.ToInt32(UiText.Member(UiText.Element(all, i + _from), "max_hp") ?? 0);
            var m = left.Count > 0 && left[0].MaxHp == max ? left[0] : left.Find(x => x.MaxHp == max) ?? left.FirstOrDefault();
            if (m == null) return;
            left.Remove(m);
            _who[i] = m.Name;
        }
    }

    private static string Charges(object now, object max)
    {
        if (now is not Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<int> n || max is not Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<int> m) return null;
        var said = new List<string>();
        for (int i = 0; i < n.Length && i < m.Length; i++) if (m[i] > 0) said.Add($"level {i + 1}: {n[i]} of {m[i]}");
        return said.Count == 0 ? null : "runes " + string.Join(", ", said);
    }

    private static Gain GainOf(object index)
    {
        int i = Convert.ToInt32(index);
        if (!_gains.TryGetValue(i, out var g)) _gains[i] = g = new Gain();
        return g;
    }

    private static void GainNamePost(object[] __args) { try { GainOf(__args[0]).Name = Convert.ToString(__args[1])?.Trim(); } catch { } }

    // SetCharacterNowParam(int player_no, int level, int exp, ...)
    private static void GainNowPost(object[] __args)
    {
        try
        {
            var g = GainOf(__args[0]);
            if (g.FirstExp >= 0) return;
            g.FirstLevel = g.Level = Convert.ToInt32(__args[1]);
            g.FirstExp = g.Exp = Convert.ToInt32(__args[2]);
        }
        catch { }
    }

    private static void GainExpPost(object[] __args)
    {
        try
        {
            var g = GainOf(__args[0]);
            int exp = Convert.ToInt32(__args[1]);
            if (g.FirstExp < 0) g.FirstExp = exp;
            if (exp == g.Exp) return;
            g.Exp = exp; _gainsAt = Time.realtimeSinceStartup;
        }
        catch { }
    }

    private static void GainLevelPost(object[] __args)
    {
        try { GainOf(__args[0]).Level = Convert.ToInt32(__args[1]); _gainsAt = Time.realtimeSinceStartup; } catch { }
    }

    // ── watching ────────────────────────────────────────────────────────────

    public static void Tick()
    {
        float now = Time.realtimeSinceStartup;
        if (now < _next) return;
        _next = now + 0.1f;
        try
        {
            if (_gainsAt >= 0f && now - _gainsAt > 0.6f) { _gainsAt = -1f; SayGains(); }
            if (!_over && now - _startedAt > 2f && ControlCue.HasControl) _over = true;
            if (!InBattle) return;
            ReadEnemies();
            Watch();
        }
        catch (Exception e)
        {
            _next = float.MaxValue;
            Plugin.Logger.LogWarning($"[Battle] narration turned off for this session: {e}");
        }
    }

    private static void ReadEnemies()
    {
        if (_enemies.Count > 0) return;
        var cells = UiText.Member(UiText.Member(_main, "m_monster"), "m_monsterList");
        int count = Convert.ToInt32(UiText.Member(cells, "Count") ?? 0);
        var found = new SortedDictionary<int, string>();
        for (int i = 0; i < count; i++)
        {
            if (UiText.Element(cells, i) is not Component c || c == null || !c.gameObject.activeSelf) continue;
            var name = UiText.First(c);
            if (!string.IsNullOrWhiteSpace(name)) found[i] = DescriptionReader.StripTags(name).Trim();
        }
        if (found.Count == 0) return;
        // The same number for the whole fight, however many of them have fallen.
        foreach (var same in found.GroupBy(x => x.Value).ToList())
        {
            int k = 0;
            foreach (var x in same) _enemies[x.Key] = same.Count() > 1 ? $"{x.Value} {++k}" : x.Value;
        }
        Plugin.Logger.LogInfo("[Battle] enemies: " + string.Join(", ", _enemies.Select(x => $"{x.Key}={x.Value}")));
        if (_announced) return;
        _announced = true;
        _opening = string.Join(", ", found.Values.GroupBy(x => x).Select(g => g.Count() > 1 ? $"{g.Count()} {g.Key}" : g.Key));
    }

    private static Type _base1, _manager2;

    private static object Work()
    {
        _manager2 ??= Gsd.FindIn("GSD2.dll", "BattleManager");
        _base1 ??= Gsd.FindIn("GSD1.dll", "BattleBase");
        if (Gsd2Running) return UiText.Member(_manager2?.GetProperty("Instance", Static)?.GetValue(null), "battle_work");
        return _base1?.GetProperty("battle_work", Static)?.GetValue(null);
    }

    private static bool Gsd2Running
    {
        get { try { return _manager2 != null && _manager2.GetProperty("Instance", Static)?.GetValue(null) != null; } catch { return false; } }
    }

    private static void Watch()
    {
        var work = Work();
        if (work == null) return;
        var all = UiText.Member(work, "pm_data");
        _players = Convert.ToInt32(UiText.Member(work, "player_kazu") ?? 0);
        _monsters = Convert.ToInt32(UiText.Member(work, "monster_kazu") ?? 0);
        _from = Gsd2Running ? 0 : 1;
        if (all == null || _players + _monsters is 0 or > 20) return;
        NameFighters(all);
        for (int i = 0; i < _players + _monsters; i++)
        {
            var one = UiText.Element(all, i + _from);
            if (one == null) continue;
            WatchStates(i, one);
            // Suikoden II works a whole round out before showing it: hp is ahead of the
            // screen, and disp_damage changes as each hit is shown. In Suikoden I hp
            // itself changes with the hit.
            int real = Math.Max(0, Convert.ToInt32(UiText.Member(one, "hp") ?? 0));
            object shown = UiText.Member(one, "disp_damage");
            int figure = Convert.ToInt32(shown ?? 0), max = Convert.ToInt32(UiText.Member(one, "max_hp") ?? 0);
            bool dead = Convert.ToInt32(UiText.Member(one, "disp_dead_flg") ?? UiText.Member(one, "dead_flg") ?? 0) != 0;
            if (!_was.TryGetValue(i, out var was)) { _was[i] = (real, dead); _figures[i] = figure; continue; }

            int hp = was.hp;
            // Suikoden I: the numbers were heard as they appeared, so only keep up with them.
            if (shown == null && BattleActions.Hears1) { if (Time.realtimeSinceStartup - _heardAt > 1.5f) hp = was.hp = real; }
            else if (shown == null) hp = real;
            else if (figure != _figures[i])
            {
                _figures[i] = figure;
                bool healed = (figure & 0x8000) != 0;               // the top bit marks healing
                figure &= 0x7fff;
                if (figure > 0) hp = healed ? Math.Min(max, was.hp + figure) : Math.Max(0, was.hp - figure);
            }
            _was[i] = (hp, dead);
            int by = shown == null || hp == was.hp ? Math.Abs(hp - was.hp) : figure;
            // Blows and spells of Suikoden II are told by BattleActions; what is left here comes at the end of a round.
            string poison = shown != null && hp < was.hp && Poisoned(i) && NameOf(i) is { } sick ? $"{sick} loses {by} to poison" : null;
            Changed(i, was.hp, hp, by, !was.dead && dead, poison);
        }
        SayStates();
    }

    // ── status effects ──────────────────────────────────────────────────────

    // Bits of PM_DATA.status, from each game's own status_henkan_table. Every word fits after
    // "is" and "no longer"; they are the words of the item texts where there are some. Being
    // off balance passes by itself within a round, so only its start is told.
    private const string OffBalance = "off balance";

    private static readonly (uint bit, string state)[] States1 =
    {
        (0x1, "poisoned"), (0x20, "paralyzed"), (0x80, "silenced"), (0x10, "wearing a bucket"),
        (0x40, OffBalance), (0x8000, "invincible"),
    };

    private static readonly (uint bit, string state)[] States2 =
    {
        (0x4, "poisoned"), (0x4000, "paralyzed"), (0x800, "silenced"), (0x2000, "asleep"), (0x1000, "panicking"),
        (0x100, "wearing a bucket"), (0x200, OffBalance), (0x10000, "shrunk"), (0x20, "under a countdown"), (0x40, "rusty"),
        (0x8000, "unfriendly"), (0x20000, "angry"), (0x40000, "boosted"), (0x80000, "awakened"), (0x80, "invincible"),
        (0x8, "toasty"), (0x400000, "reflecting magic"), (0x100000, "ready to counter"), (0x200000, "teleported away"), (0x4000000, "floating away"),
    };

    private static readonly Dictionary<int, uint> _states = new();
    private static readonly List<(int who, string what)> _changes = new();
    private static float _changedAt;

    private static uint BitsOf(object one) => Convert.ToUInt32(UiText.Member(one, "disp_status") ?? UiText.Member(one, "status") ?? 0u);

    private static List<string> Words(uint bits)
    {
        var said = (_from == 0 ? States2 : States1).Where(x => (bits & x.bit) != 0).Select(x => x.state).ToList();
        // Balloons are counted: a number in Suikoden II, one bit each in Suikoden I.
        int balloons = _from == 0 ? (int)(bits & 3) : (bits & 8) != 0 ? 3 : (bits & 4) != 0 ? 2 : (bits & 2) != 0 ? 1 : 0;
        if (balloons > 0) said.Add(balloons == 1 ? "carrying 1 balloon" : $"carrying {balloons} balloons");
        return said;
    }

    private static bool Poisoned(int i) => _states.TryGetValue(i, out var bits) && (bits & (_from == 0 ? 0x4u : 0x1u)) != 0;

    private static int FighterOf(string name) { foreach (var w in _who) if (w.Value == name) return w.Key; return -1; }

    /// <summary>The fighter behind a cell of the enemy window.</summary>
    private static int PlaceOf(int cell) { int k = _enemies.Keys.ToList().IndexOf(cell); return k < 0 ? -1 : _players + k; }

    /// <summary>", poisoned, asleep", or nothing.</summary>
    private static string StatesOf(int i) =>
        _states.TryGetValue(i, out var bits) && !(_was.TryGetValue(i, out var w) && (w.dead || w.hp <= 0)) ? string.Concat(Words(bits).Select(x => ", " + x)) : "";

    private static void WatchStates(int i, object one)
    {
        uint now = BitsOf(one);
        _states.TryGetValue(i, out uint before);
        if (now == before) return;
        _states[i] = now;
        Plugin.Logger.LogInfo($"[Battle] fighter {i}: status {before:x} -> {now:x}");
        var was = Words(before);
        var has = Words(now);
        foreach (var x in has.Except(was)) _changes.Add((i, x));
        foreach (var x in was.Except(has))
        {
            bool balloons = x.EndsWith("balloon") || x.EndsWith("balloons");
            if (x == OffBalance || balloons && has.Any(h => h.StartsWith("carrying"))) continue;
            _changes.Add((i, "no longer " + (balloons ? "carrying balloons" : x)));
        }
        _changedAt = Time.realtimeSinceStartup;
    }

    // A spell reaches several one after the other, so wait a moment and name them together.
    private static void SayStates()
    {
        if (_changes.Count == 0 || Time.realtimeSinceStartup - _changedAt < 0.3f) return;
        var all = _changes.ToList();
        _changes.Clear();
        foreach (var same in all.GroupBy(x => x.what))
        {
            // Whoever has fallen loses everything with it: that is told already.
            var names = same.Where(x => !(_was.TryGetValue(x.who, out var w) && (w.dead || w.hp <= 0))).Select(x => NameOf(x.who)).Where(n => n != null).Distinct().ToList();
            if (names.Count == 0) continue;
            string who = names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];
            Speech.Speak($"{who} {(names.Count == 1 ? "is" : "are")} {same.Key}", false);
        }
    }

    /// <summary>A round is over: put right what was not seen, and say who is worse off.</summary>
    internal static string TakeRound()
    {
        if (!InBattle) return null;
        try
        {
            var all = UiText.Member(Work(), "pm_data");
            var said = new List<string>();
            for (int i = 0; i < _players + _monsters; i++)
            {
                if (!_was.TryGetValue(i, out var was)) continue;
                int real = Math.Max(0, Convert.ToInt32(UiText.Member(UiText.Element(all, i + _from), "hp") ?? 0));
                _was[i] = (real, was.dead);
                if (i >= _players || MemberOf(i) is not { } m) continue;
                bool changed = !_atRound.TryGetValue(i, out int before) ? real != m.MaxHp : before != real;
                _atRound[i] = m.Hp = real;
                m.Dead = real <= 0;
                if (changed) said.Add(real <= 0 ? $"{m.Name} down" : $"{m.Name} {real} of {m.MaxHp}");
            }
            return said.Count == 0 ? null : string.Join(", ", said);
        }
        catch { return null; }
    }

    private static float _heardAt = -999f;

    /// <summary>A fighter by number, party first.</summary>
    internal static string NameOf(int i) => i < 0 ? null
        : i < _players ? MemberOf(i)?.Name : _enemies.Values.ElementAtOrDefault(i - _players);

    /// <summary>Suikoden II: the number now on a fighter has been told, do not find it again.</summary>
    internal static void Shown(int i)
    {
        var one = UiText.Element(UiText.Member(Work(), "pm_data"), i + _from);
        _figures[i] = Convert.ToInt32(UiText.Member(one, "disp_damage") ?? 0);
    }

    /// <summary>A number appears on a fighter; say is the sentence for it when the attacker is known.</summary>
    internal static void Number(int i, int amount, bool healed, string say)
    {
        _heardAt = Time.realtimeSinceStartup;
        if (!_was.TryGetValue(i, out var was)) return;
        int max = Convert.ToInt32(UiText.Member(UiText.Element(UiText.Member(Work(), "pm_data"), i + _from), "max_hp") ?? 0);
        int hp = healed ? Math.Max(was.hp, Math.Min(max, was.hp + amount)) : Math.Max(0, was.hp - amount);
        if (healed) amount = hp - was.hp;                            // Suikoden I shows what the item could do, not what it did
        _was[i] = (hp, was.dead);
        Changed(i, was.hp, hp, amount, false, say ?? (NameOf(i) is not { } who ? null : healed ? hp == was.hp && hp == max ? $"{who} is already at full health" : null : amount > 0 ? $"{who} loses {amount}{(BattleActions.NobodyActs && Poisoned(i) ? " to poison" : "")}" : $"{who} takes no damage"));
    }

    private static void Changed(int i, int was, int hp, int by, bool fell, string told = null)
    {
        if (was == hp && !fell && told == null) return;
        string who = NameOf(i);
        if (who == null) return;
        if (i < _players && MemberOf(i) is { } m) { m.Hp = hp; m.Dead = hp <= 0; }
        string say = told ?? (hp < was ? $"{who} loses {by}" : hp > was ? $"{who} recovers {by}" : who);
        if (fell) say += i < _players ? ", and falls" : ", defeated";
        else if (i < _players) say += hp <= 0 || hp == was ? "" : hp > was ? $", now {hp}" : $", {hp} left";
        Plugin.Logger.LogInfo($"[Battle] fighter {i}: {was} -> {hp}{(fell ? ", fell" : "")}");
        Speech.Speak(say, false);
    }

    private static void SayGains()
    {
        var said = new List<string>();
        foreach (var g in _gains.Values)
        {
            if (string.IsNullOrEmpty(g.Name) || g.FirstExp < 0) continue;
            int gained = g.Exp - g.FirstExp + 1000 * Math.Max(0, g.Level - g.FirstLevel);
            if (gained <= 0 && g.Level <= g.FirstLevel) continue;
            said.Add($"{g.Name}: {gained} experience" + (g.Level > g.FirstLevel ? $", level up, now level {g.Level}" : ""));
            g.FirstExp = g.Exp; g.FirstLevel = g.Level;
        }
        if (said.Count > 0) Speech.Speak(string.Join(". ", said), false);
    }

    /// <summary>F2 in a fight: how everyone is doing.</summary>
    internal static bool Status()
    {
        if (!InBattle || _party.Count == 0) return false;
        var said = _party.Values.Select(m => $"{m.Name} {(m.Dead || m.Hp <= 0 ? "down" : $"{m.Hp} of {m.MaxHp}")}{StatesOf(FighterOf(m.Name))}{(m.Mp == null ? "" : ", " + m.Mp)}").ToList();
        var standing = _enemies.Values.Select((name, i) => (name, i: _players + i)).Where(x => !_was.TryGetValue(x.i, out var w) || (w.hp > 0 && !w.dead)).Select(x => x.name + StatesOf(x.i)).ToList();
        if (standing.Count > 0) said.Add("Against " + string.Join(", ", standing));
        Narration.Label(string.Join(". ", said));
        return true;
    }
}
