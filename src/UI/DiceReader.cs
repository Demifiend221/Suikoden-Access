extern alias g1;
extern alias g2;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Chin = g2::EventOverlayClass.chin_h.CHIN_DAM_WORK;
using Main = g2::EventOverlayClass.ch_main;

namespace SuikodenAccess;

/// <summary>
/// The dice game Chinchirorin in both games. What people say is ordinary dialogue and is read
/// as such. This adds what is only drawn: your stake while you set it, and the dice.
///
/// Suikoden I also has a needle that swings over a scale while you hold the dice. The closer it
/// is to the middle when you throw, the better the throw. It is made audible: soft ticks from the
/// side the needle is on, and a double tick in the middle.
/// </summary>
internal static class DiceReader
{
    private static bool _failed;
    private static float _next;

    private static Chin _two;
    private static float _twoAt = -1f;

    private static int _stake = -1, _place = -1;
    private static string _thrown, _dice;
    private static bool _on;

    public static bool Active => _on;

    internal static bool TryHook(Harmony h)
    {
        // Once, whether it works or not: a second try would run each hook twice.
        try
        {
            void Patch(string name, string with) =>
                h.Patch(typeof(Main).GetMethod(name, BindingFlags.Public | BindingFlags.Instance), postfix: new HarmonyMethod(typeof(DiceReader), with));
            Patch("chin_main_sub", nameof(Seen));
            Patch("set_chin_msg", nameof(Said));
            Patch("set_select_chin_msg", nameof(Asked));
            Plugin.Logger.LogInfo("[Dice] patched the dice game of Suikoden II");
        }
        catch (Exception e) { Plugin.Logger.LogWarning($"[Dice] not available: {e.Message}"); }
        return true;
    }

    // These run inside the game: note what happened and leave the rest to Tick.
    private static void Seen(Chin __0) { _two = __0; _twoAt = Time.realtimeSinceStartup; }
    private static void Said(string __2) => _messages.Enqueue(__2);
    private static void Asked(Il2CppStructArray<int> __1) => _options = __1?.ToArray();

    private static readonly Queue<string> _messages = new();
    private static int[] _options;
    private static int _choice = -1;
    private static (int, int) _askedAt;

    public static void Tick()
    {
        float now = Time.realtimeSinceStartup;
        if (_failed || now < _next) return;
        _next = now + 0.02f;
        try
        {
            if (_two != null && now - _twoAt < 0.5f) { _on = true; Two(); return; }
            _two = null;
            if (Gsd.Playing(1))
            {
                var game = Framework.Singleton<g1::GlobalWork>.Instance?.turugai_func_c;
                if (game != null && game.renderManager != null && game.alc != null) { _on = true; One(game); return; }
            }
            if (_on) { _on = false; _stake = _place = -1; _options = null; _messages.Clear(); _thrown = _dice = null; _before = -1; _seen = _heard = null; _choice = -1; }
        }
        catch (Exception e)
        {
            _failed = true;
            _on = false;
            Plugin.Logger.LogWarning($"[Dice] turned off for this session: {e}");
        }
    }

    /// <summary>F2: the stake, your money and the last dice.</summary>
    public static bool Status()
    {
        if (!_on) return false;
        string stake = _stake > 0 ? $"Stake {_stake}. " : "";
        Speech.Speak($"{stake}{_thrown ?? "Nobody has thrown yet"}. You have {_money:N0} potch");
        return true;
    }

    private static int _money;

    // ── Suikoden II ─────────────────────────────────────────────────────────

    private static void Two()
    {
        var w = _two;
        _money = w.p_money;
        int step = w.step, sub = w.sstep;
        // The dice before the words about them.
        if (step != 5) _dice = null;

        // One hex digit per die, 0 while it rolls and 15 once it is out of the bowl.
        int value = w.dice_val;
        if (step == 5 && sub == 4)
        {
            _dice = null;
            // The arrow circles around the bowl. On its right side the throw is soft; the opponent
            // waits for the same spot. Further left the dice fly out of the bowl more easily.
            if (w.player == 1) Aim(w.cpos.vx > 0x5A000 ? 0 : w.cpos.vx < -0x5A000 ? -1 : 9);
        }
        else if (step == 5 && sub >= 6 && value != 0 && _dice == null)
            Thrown(w.player == 0 ? "Opponent" : "You", value >> 8 & 15, value >> 4 & 15, value & 15);

        while (_messages.Count > 0)
        {
            Speech.Speak(Tidy(_messages.Dequeue()), false);
            _options = null;
            _choice = -1;
        }
        if (_options != null && (step, sub) != _askedAt) { if (_choice < 0) _askedAt = (step, sub); else _options = null; }
        if (_options != null && w.win_cursor != _choice && w.win_cursor >= 0 && w.win_cursor < _options.Length)
        {
            Speech.Speak(Tidy(g2::string_h.SID_HONPRG(_options[w.win_cursor])), _choice >= 0);   // the question is said first
            _choice = w.win_cursor;
        }
        if (step == 4 && sub == 2) Stake(w.bet, w.cpos.vx switch { 194 => 1, 189 => 10, 184 => 100, _ => 1000 });   // where the cursor is drawn
        else _place = -1;
    }

    private static readonly System.Text.RegularExpressions.Regex Codes = new(@"<[^>]*>|[\x00-\x1f\s\u2220\u2228]+");

    private static string Tidy(string text) => Codes.Replace(text ?? "", " ").Trim();

    private static int _aim = 9;

    /// <summary>One sound each time the aim comes to a new place: a double tick where it is best,
    /// soft ones at the sides.</summary>
    /// <param name="at">0 best, -1 and 1 the far sides, 9 in between.</param>
    private static void Aim(int at)
    {
        if (at == _aim) return;
        _aim = at;
        if (at == 0) Sounds.Play(Cue.InReach);
        else if (at != 9) Sounds.Play(Cue.Guide, at, -1);
    }

    private static void Stake(int stake, int place)
    {
        if (stake == _stake && place == _place) return;
        Speech.Speak(_place >= 0 && stake == _stake ? place switch { 1 => "Ones", 10 => "Tens", 100 => "Hundreds", _ => "Thousands" } : $"Stake {stake}", _place >= 0);   // the first time after the question
        _stake = stake;
        _place = place;
    }

    private static void Thrown(string who, int a, int b, int c)
    {
        string Die(int n) => n is >= 1 and <= 6 ? n.ToString() : "out";
        _dice = $"{Die(a)}, {Die(b)}, {Die(c)}";
        _thrown = $"{who}: {_dice}";
        Speech.Speak(_thrown, false);
    }

    // ── Suikoden I ──────────────────────────────────────────────────────────

    private static int _before = -1;
    private static string _seen, _heard;
    private static float _look, _openAt;

    private static string Word(int i) => Tidy(g1::G1_string_id_h.G1_SID_MSG(g1::TurugaiFunc_c.t_chinMSG[i]));

    /// <summary>What the opponent says stands in a plain window next to the stake and the answers.
    /// It is typed out letter by letter, so wait until two looks agree.</summary>
    private static void Talk()
    {
        if (Time.realtimeSinceStartup < _look) return;
        _look = Time.realtimeSinceStartup + 0.1f;
        string bet = Word(1), yes = Word(3);
        string said = WindowReader.Texts().Find(t => Tidy(t).Length > 0 && !t.StartsWith(bet) && !t.StartsWith(yes));
        if (said != _seen) { _seen = said; return; }
        if (said == _heard) return;
        // After a pause in the typing only the rest is new.
        string rest = _heard != null && said != null && said.StartsWith(_heard) ? said[_heard.Length..] : said;
        _heard = said;
        if (rest != null) Speech.Speak(Tidy(rest), false);
    }

    private static void One(g1::TurugaiFunc_c game)
    {
        var w = game.alc;
        int step = game.btc == null ? 0 : (int)game.btc.bstep;
        _money = w.zkin;
        bool open = w.wind.w60_flg == 1;   // the opponent's window; 2 while it closes
        if (open) Talk(); else { _seen = _heard = null; _openAt = Time.realtimeSinceStartup; }
        bool asked = _heard != null || Time.realtimeSinceStartup - _openAt > 3f;   // the words first, if there are any
        // These steps ask yes or no. The cursor is 1 on yes.
        if (step is 0 or 2 or 8 or 9 or 11 or 12 && open)
        {
            if (game.wketa != _choice && asked)
            {
                Speech.Speak(Word(game.wketa == 1 ? 3 : 4), _choice >= 0);   // the question is said first
                _choice = game.wketa;
            }
        }
        else _choice = -1;
        if (step == 1 && open && asked) Stake(w.kkin, game.wketa);
        else if (step != 1 || !open) _place = -1;

        // While the winner is paid, the money is counted over coin by coin: say the sum once.
        if (step == 7) { if (_before < 0) _before = _money; }
        else if (_before >= 0)
        {
            int change = _money - _before;
            _before = -1;
            if (change != 0) Speech.Speak($"You {(change > 0 ? "win" : "lose")} {Math.Abs(change):N0} potch", false);
        }

        // Here side 1 is the opponent. The needle swings between about 0x75 and 0xCB; 0x90 to 0xB0 is best.
        bool mine = w.jyun_no == 0;
        int needle = w.metr.sx;
        if (step == 5)
        {
            _dice = null;
            if (mine && w.metr.m_flg != 0 && w.dise.t_flg >= 12)
                Aim(needle is >= 0x90 and <= 0xB0 ? 0 : needle < 0x80 ? -1 : needle > 0xC0 ? 1 : 9);
        }
        else if (step == 6 && _dice == null)
        {
            var d = w.dise.dis;
            Thrown(mine ? "You" : "Opponent", d[0].deme + 1, d[1].deme + 1, d[2].deme + 1);
        }
    }
}
