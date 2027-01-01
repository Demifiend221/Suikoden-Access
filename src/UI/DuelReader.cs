using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace SuikodenAccess;

// ─────────────────────────────────────────────────────────────────────────────
// DUEL READER - one against one, both games.
//
// A round: the opponent says a line, you choose Attack, Defend or Special, both
// choices are shown, blows follow. The line gives away what the opponent is about
// to do, so it is read exactly as written and F2 repeats it.
//
// Both games draw it with the same component, IkkiHDUIComponent (GSDShare). Its
// windows: 1 the opponent's line (Suikoden II; Suikoden I uses the ordinary
// dialogue window, which Dlg reads), 2 and 3 the two choices, 4 and 5 what happened
// to you and to the opponent. Health is not in it: that comes from each game's own
// work object. Health bars have no numbers, so the opponent's is told in percent.
// ─────────────────────────────────────────────────────────────────────────────
internal static class DuelReader
{
    private const int Line = 1, MyChoice = 2, TheirChoice = 3, MyDamage = 4, TheirDamage = 5;
    private const float Every = 0.05f;

    private static IkkiHDUIComponent _ui;
    private static object _duel1;                      // G1_i_main_c, Suikoden I
    private static float _next, _nextSearch, _lineUntil;
    private static bool _begun, _ended, _failed;
    private static int _cursor = -1;
    private static string _line;
    private static readonly string[] _shown = new string[6];
    private static readonly bool[] _open = new bool[6];
    private static bool _choosing;

    internal static bool Active => _ui != null && _begun && !_ended;

    // ── Suikoden I keeps its duel in an object only its event code knows ─────

    internal static bool TryHook(Harmony h)
    {
        var t = Gsd.FindIn("GSD1.dll", "G1_i_main_c");
        var m = t?.GetMethod("ikkiuchi", BindingFlags.Public | BindingFlags.Instance);
        if (m == null) return false;
        h.Patch(m, postfix: new HarmonyMethod(typeof(DuelReader), nameof(Started1)));
        Plugin.Logger.LogInfo("[Duel] patched G1_i_main_c.ikkiuchi");
        return true;
    }

    private static void Started1(object __instance) => _duel1 = __instance;

    // ── watching ────────────────────────────────────────────────────────────

    public static void Tick()
    {
        float now = Time.realtimeSinceStartup;
        if (_failed || now < _next) return;
        _next = now + Every;
        try
        {
            if (_ui == null)
            {
                if (_begun) Forget();
                if (now < _nextSearch) return;
                _nextSearch = now + 0.5f;
                _ui = UnityEngine.Object.FindObjectOfType<IkkiHDUIComponent>();
                if (_ui == null) return;
                Plugin.Logger.LogInfo("[Duel] duel screen found");
            }
            Look(now);
        }
        catch (Exception e)
        {
            _failed = true;
            Plugin.Logger.LogWarning($"[Duel] turned off for this session: {e}");
        }
    }

    private static void Forget()
    {
        _ui = null; _begun = _ended = _choosing = false; _cursor = -1; _line = null; _duel1 = null;
        Array.Clear(_shown, 0, _shown.Length); Array.Clear(_open, 0, _open.Length);
    }

    private static void Look(float now)
    {
        var windows = _ui.windows;
        if (windows == null || windows.Length < 6) return;

        if (!_begun)
        {
            // The numbers are in place before the first window opens.
            if (!Health(out var me, out var them)) return;
            _begun = true;
            Speech.Speak($"Duel. {me.Say()}. Against {them.Say()}.", false);
        }

        if (Opened(Line, out var line) && line != null) NoteLine(line, now, true);

        Choices(now);

        // Both windows open in the same frame, and are read as one line.
        bool mine = Opened(MyChoice, out var my), theirs = Opened(TheirChoice, out var their);
        if (mine || theirs)
        {
            my ??= Text(MyChoice); their ??= Text(TheirChoice);
            Health(out var me, out var them);
            Speech.Speak($"{me.Name}: {my}. {them.Name}: {their}.", true);
        }

        // The sums appear one after the other.
        if (Opened(MyDamage, out var hurt) && hurt != null) Blow(true, hurt);
        if (Opened(TheirDamage, out var hit) && hit != null) Blow(false, hit);
    }

    /// <summary>The opponent's line, from this screen or from the dialogue window.</summary>
    private static void NoteLine(string text, float now, bool speak)
    {
        _line = text;
        _lineUntil = now + 1f + text.Length * 0.07f;   // about as long as it takes to hear it
        if (!speak) return;
        Health(out _, out var them);
        Speech.Speak($"{them.Name}: {text}", true);
    }

    /// <summary>A label of the duel screen, which this class reads. They share their names with the dialogue box.</summary>
    internal static bool Owns(Component label) => _ui != null && label != null && label.transform.IsChildOf(_ui.transform);

    /// <summary>Suikoden I: Dlg has just read this line of dialogue.</summary>
    internal static void Heard(string text)
    {
        if (Active && !string.IsNullOrWhiteSpace(text)) NoteLine(text.Trim(), Time.realtimeSinceStartup, false);
    }

    private static void Choices(float now)
    {
        var box = _ui.commandWindow;
        bool open = box != null && box.IsOpen();
        if (!open) { _choosing = false; _cursor = -1; return; }
        var words = Words(box);
        if (words.Count < 3) return;                   // still being filled
        int at = Cursor();
        if (at < 0 || at >= words.Count || at == _cursor) return;
        bool first = !_choosing;
        _choosing = true; _cursor = at;
        string say = first ? $"{words[at]}, {at + 1} of {words.Count}" : words[at];
        // Do not cut the opponent's line off just because the choices came up.
        Narration.LabelWithDescription(say, queue: first && now < _lineUntil);
    }

    private static void Blow(bool mine, string text)
    {
        if (!Health(out var me, out var them)) return;
        var who = mine ? me : them;
        string left = who.Hp <= 0 ? "beaten" : mine ? $"{who.Hp} left" : $"{who.Percent} percent left";
        Speech.Speak($"{who.Name}: {text.TrimEnd('.', ' ')}, {left}", false);
        if (who.Hp <= 0) _ended = true;
    }

    // ── the screen ──────────────────────────────────────────────────────────

    /// <summary>True once for each time a window opens, when its words are there.</summary>
    private static bool Opened(int i, out string text)
    {
        text = null;
        var w = _ui.windows[i];
        if (w == null) return false;
        if (!w.IsOpen()) { _open[i] = false; _shown[i] = null; return false; }
        string now = Text(i);
        if (now == null || _open[i] && now == _shown[i]) return false;
        // A window can open with its old words for one look: wait until they hold still.
        if (_shown[i] != now) { _shown[i] = now; _open[i] = false; return false; }
        _open[i] = true;
        text = now;
        return true;
    }

    private static string Text(int i)
    {
        var words = Words(_ui.windows[i]);
        return words.Count == 0 ? null : string.Join(" ", words);
    }

    private static List<string> Words(IkkiHDWindow w)
    {
        var said = new List<string>();
        var labels = w.texts;
        for (int i = 0; labels != null && i < labels.Length; i++)
        {
            var label = labels[i];
            if (label == null || !label.gameObject.activeSelf) continue;
            string s = DescriptionReader.StripTags(label.text)?.Replace('\n', ' ').Trim();
            if (!string.IsNullOrEmpty(s)) said.Add(s);
        }
        return said;
    }

    // ── health ──────────────────────────────────────────────────────────────

    private struct Fighter
    {
        public string Name; public int Hp, Max; public bool Opponent;
        public int Percent => Max <= 0 ? 0 : Math.Clamp((int)Math.Ceiling(100.0 * Hp / Max), 0, 100);
        public string Say() => Opponent ? $"{Name}, {Percent} percent" : $"{Name}, {Hp} of {Max}";
    }

    private static Type _manager2;
    private static readonly Dictionary<int, string> _names2 = new();

    private static object Work2()
    {
        _manager2 ??= Gsd.FindIn("GSD2.dll", "BattleManager");
        var manager = _manager2?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
        return UiText.Member(manager, "ikki_work");
    }

    private static object Work() => _duel1 != null ? UiText.Member(_duel1, "ikki_work") : Work2();

    private static int Cursor() => NavProbeShared.ToInt(UiText.Member(Work(), "index"));

    private static bool Health(out Fighter me, out Fighter them)
    {
        me = new Fighter { Name = "You" };
        them = new Fighter { Name = "Opponent", Opponent = true };
        bool one = _duel1 != null;
        var work = Work();
        var all = UiText.Member(work, one ? "chara_tsuyosa" : "i_chara");
        object a = UiText.Element(all, 0), b = UiText.Element(all, 1);
        if (a == null || b == null) return false;
        me.Hp = NavProbeShared.ToInt(UiText.Member(a, "hp")); me.Max = NavProbeShared.ToInt(UiText.Member(a, "max_hp"));
        them.Hp = NavProbeShared.ToInt(UiText.Member(b, "hp")); them.Max = NavProbeShared.ToInt(UiText.Member(b, "max_hp"));
        if (one)
        {
            // Suikoden I has three duels: 1 Pahn and Teo, 2 the hero and Kwanda, 3 the hero and Teo.
            int which = NavProbeShared.ToInt(UiText.Member(_duel1, "g_ikki_no"));
            if (which == 1) me.Name = "Pahn";
            them.Name = which == 2 ? "Kwanda" : "Teo";
        }
        else them.Name = Name2(NavProbeShared.ToInt(UiText.Member(b, "chara_id"))) ?? them.Name;
        return me.Max > 0 && them.Max > 0;
    }

    private static string Name2(int id)
    {
        if (id <= 0) return null;
        if (_names2.TryGetValue(id, out var known)) return known;
        string name = null;
        try
        {
            name = Gsd.FindIn("GSD2.dll", "string_h")?.GetMethod("SID_MAIN", new[] { typeof(int) })?.Invoke(null, new object[] { id + 1 }) as string;
        }
        catch { }
        if (string.IsNullOrWhiteSpace(name)) return null;
        return _names2[id] = name.Trim();
    }

    /// <summary>F2 in a duel: the line again, and how both are doing.</summary>
    internal static bool Status()
    {
        if (!Active || !Health(out var me, out var them)) return false;
        string line = _line == null ? "" : $"{them.Name} said: {_line} ";
        Narration.Label($"{line}{me.Say()}. {them.Say()}.");
        return true;
    }
}
