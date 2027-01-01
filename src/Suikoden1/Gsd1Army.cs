extern alias g1;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using War = g1::WarChapter;
using Panel = g1::G1_war_h.WAR_WIN_DETAIL_TYPE;
using Order = g1::W_window_c;

namespace SuikodenAccess;

// ─────────────────────────────────────────────────────────────────────────────
// SUIKODEN I ARMY BATTLES - charge, bow or magic, one team a round.
//
// WarChapter holds every part of the battle. Nothing is hooked: this class looks at
// the order being given (W_window_c: its step and cursor) and at the battle's own
// windows, whose words it speaks once they have stopped typing. The lines before and
// after the battle are ordinary dialogue and stay with DialoguePatch.
// ─────────────────────────────────────────────────────────────────────────────
internal static class Gsd1Army
{
    private const int PickOrder = 2, PickTeam = 3, Confirm = 4;       // W_window_c.war_window_step
    private const int Clash = 3;                                     // G1_w_main_c.war_main_step
    private const int OwnName = 66921, EnemyName = 66922;
    private const float Every = 0.05f, Settle = 0.3f;

    private static readonly Panel[] Told = { Panel.P_SERIFU, Panel.CPU, Panel.MESSAGE, Panel.INFO, Panel.DEAD, Panel.RESULT };
    private static readonly string[] _seen = new string[(int)Panel.MAX], _said = new string[(int)Panel.MAX];
    private static readonly float[] _since = new float[(int)Panel.MAX];
    private static War _war;
    private static g1::WarUIHDComponent _ui;
    private static bool _begun, _failed, _speech = true;
    private static float _next;
    private static (int step, int at, int yes) _order;
    private static string _own, _enemy, _note;                         // _note: what was found out this round

    internal static bool Active => _begun;

    public static void Tick()
    {
        if (_failed) return;
        float now = Time.realtimeSinceStartup;
        if (now < _next) return;
        _next = now + Every;
        try
        {
            _war = !Gsd.Playing(1) ? null : g1::ChapterManager.GR1Instance?.activeChapter?.TryCast<War>();
            if (_war?.warMain?.heisi_max_kazu == null || _war.warWindow == null) { if (_own != null) Forget(); _next = now + 0.1f; return; }
            _own ??= Word(OwnName); _enemy ??= Word(EnemyName);
            _speech = (int)_war.warMain.war_main_step is 6 or 7;       // WAR_SERIFU1, WAR_SERIFU2
            if (!_begun) { Begin(); return; }
            Panels(now);                                              // first: what was found out, then the question
            Orders();
        }
        catch (Exception e)
        {
            _failed = true; _begun = false;
            Plugin.Logger.LogWarning($"[Army1] turned off for this session: {e}");
        }
    }

    private static void Forget()
    {
        _begun = false; _ui = null; _order = default; _own = _enemy = _note = null; _speech = true;
        Array.Clear(_seen, 0, _seen.Length); Array.Clear(_said, 0, _said.Length);
    }

    private static void Begin()
    {
        if (_war.warMain.heisi_max_kazu[1] == 0) return;             // not set up yet
        _ui = UnityEngine.Object.FindObjectOfType<g1::WarUIHDComponent>();
        if (_ui == null) return;                                      // classic graphics: no windows to read
        _begun = true;
        Dlg.ResetNarration();
        string title = Clean(GameObject.Find("UI_Root/UI_Canvas_Root/WarHDHeader/Img_Bg/Text")?.GetComponent<TMPro.TMP_Text>()?.text);
        Plugin.Logger.LogInfo($"[Army1] army battle {_war.warInit.g_war_no}");
        Speech.Speak($"Army battle{(title.Length == 0 ? "" : ": " + title)}. {Soldiers(0)} soldiers against {Soldiers(1)}.", false);
    }

    /// <summary>
    /// The battle's windows use the same text objects as dialogue, and its counters are set all the
    /// time, which would keep a line from ever being read. Only the speeches around the battle are dialogue.
    /// </summary>
    internal static bool IsPanel(string words) =>
        _own != null && words != null && (_speech == false || words == _own || words == _enemy
                                          || (words.Length > 0 && words.All(c => char.IsDigit(c) || c is ',' or '.' or ' ')));

    // ── giving the order ────────────────────────────────────────────────────

    private static void Orders()
    {
        var w = _war.warWindow;
        int step = (int)w.war_window_step;
        if ((int)_war.warMain.war_main_step == Clash) _note = null;
        var now = (step, at: (int)w.curs_y, yes: w.kakunin_curs);
        if (now.Equals(_order)) return;
        string say = step switch
        {
            PickOrder => Choice(Panel.COMMAND, now.at),
            PickTeam => Team(w, now.at),
            Confirm => Choice(Panel.CONFIRM, now.yes + 1),
            _ => "",
        };
        if (step is PickOrder or PickTeam or Confirm)
        {
            if (string.IsNullOrEmpty(say)) return;                    // the words are not there yet
            if (step != _order.step)
                say = (step == PickOrder ? Line(Panel.MASH, 0) : step == Confirm ? Line(Panel.CONFIRM, 0) : "") + " " + say;
            Speech.Speak(say.Trim(), step == _order.step);
        }
        _order = now;
    }

    private static string Choice(Panel panel, int line)
    {
        string words = Line(panel, line);
        if (words.Length == 0 || panel != Panel.COMMAND) return words;
        return $"{words}, {line + 1} of 4";
    }

    private static string Team(Order w, int at)
    {
        string name = Line(Panel.NAME, 0);
        if (name.Length == 0 || at < 0 || at >= w.party.Length) return "";
        int team = w.party[at];
        // The window still shows the last team for a moment after the cursor moved.
        if (name != Word(_war.warData.w_character_name[team])) return "";
        var say = new List<string> { name };
        foreach (var words in new[] { Lines(Panel.POWER), Lines(Panel.HELP) }) if (words.Length > 0) say.Add(words);
        var people = Members(team).ToList();
        if (people.Count > 0) say.Add(string.Join(", ", people));
        return string.Join(". ", say.Select(x => x.TrimEnd('.'))) + $". {at + 1} of {w.party_num}";
    }

    /// <summary>The people of a team who can fight. The table is a byte[36,3], which the interop layer cannot index.</summary>
    private static IEnumerable<string> Members(int team)
    {
        var table = _war.warData.w_party_data.Pointer;
        for (int i = 0; i < 3; i++)
        {
            int who = Marshal.ReadByte(table, 32 + team * 3 + i);
            if (who >= _war.warCexist.c_exist.Length || (sbyte)_war.warCexist.c_exist[who] != -1) continue;
            string name = who == 0 ? Framework.Singleton<g1::GlobalWork>.Instance.game_work.playerName : Word(_war.warData.all_name[who]);
            if (!string.IsNullOrEmpty(name)) yield return name;
        }
    }

    // ── what the windows say ────────────────────────────────────────────────

    private static void Panels(float now)
    {
        foreach (var panel in Told)
        {
            int i = (int)panel;
            string words = Lines(panel);
            string before = _seen[i];
            if (words != before) { _seen[i] = words; _since[i] = now; }
            if (words.Length == 0)
            {
                // Closed by a quick press before it had settled: still worth hearing.
                if (!string.IsNullOrEmpty(before) && before != _said[i]) Tell(panel, before);
                _said[i] = null;
                continue;
            }
            if (words == _said[i] || now - _since[i] < Settle) continue;
            _said[i] = words;
            Tell(panel, words);
        }
    }

    private static void Tell(Panel panel, string words)
    {
        if (panel == Panel.MESSAGE) _note = words;
        Speech.Speak(panel == Panel.P_SERIFU ? $"{Word(_war.warData.w_character_name[_war.warWindow.player_te])}: {words}"
                         : panel == Panel.CPU ? $"{_enemy}: {words}" : panel == Panel.RESULT ? $"{words}. {Left()}" : words, false);
    }

    private static string Left() => $"{Soldiers(0)} soldiers left against {Soldiers(1)}";

    private static string Line(Panel panel, int line)
    {
        var window = Window(panel);
        return window == null || line < 0 || line >= window.texts.Length ? "" : Clean(window.texts[line]?.text);
    }

    private static string Lines(Panel panel)
    {
        var window = Window(panel);
        if (window == null) return "";
        var lines = new List<string>();
        for (int i = 0; i < window.texts.Length; i++)
            if (window.texts[i] is { } t && t.gameObject.activeInHierarchy && Clean(t.text) is { Length: > 0 } words) lines.Add(words);
        return string.Join(" ", lines);
    }

    private static g1::WarUIHDWindow Window(Panel panel)
    {
        if (_ui == null || (int)panel >= _ui.windows.Length) return null;
        var window = _ui.windows[(int)panel];
        return window != null && window.IsExist && window.texts != null ? window : null;
    }

    /// <summary>F2: both armies.</summary>
    public static bool Status()
    {
        if (!_begun) return false;
        Speech.Speak($"{_own}: {Soldiers(0)} of {_war.warMain.heisi_max_kazu[0]} soldiers. {_enemy}: {Soldiers(1)} of {_war.warMain.heisi_max_kazu[1]}.{(_note == null ? "" : " " + _note)}", true);
        return true;
    }

    private static int Soldiers(int side) => Math.Max(0, (int)_war.warMain.heisi_kazu[side]);
    private static string Word(int id) => Clean(g1::G1_string_id_h.G1_SID_MSG(id));
    private static string Clean(string s) => string.IsNullOrWhiteSpace(s) ? "" : string.Join(" ", Dlg.Clean(s).Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
}
