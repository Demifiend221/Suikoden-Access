extern alias g1;
extern alias g2;
using System;
using System.Linq;
using HarmonyLib;
using ShareUI.Component;
using UnityEngine;
using Stone1 = g1::D_stone_c;
using Check1 = g1::G1_stone_h;
using Stone2 = g2::EventOverlayClass.STONE_WORK;
using Names2 = g2::EventOverlayClass.s_main;
using Pick2 = g2::EventOverlayClass.s_phase;

namespace SuikodenAccess;

// ─────────────────────────────────────────────────────────────────────────────
// THE TABLET OF STARS - who has joined and who is missing, both games.
//
// Both tablets are two columns of stars with a cursor. An empty star has no name on
// the screen, so it is read as not joined, without giving the name away.
//   Suikoden I   D_stone_c.demo_work.select_book is the star, 0 to 107. Names and
//                stars come from UIStone, the rest from G1_stone_h.
//   Suikoden II  seven screens of 18. STONE_WORK is only known to the running event,
//                so it is taken from StoneMain as it is called.
// ─────────────────────────────────────────────────────────────────────────────
internal static class StarReader
{
    private const float Every = 0.05f;
    private const int PerScreen = 18;

    private static bool _failed, _open;
    private static float _next, _stone2At = -10f;
    private static Stone2 _stone2;
    private static int _at = -1;

    internal static bool Active => _open;

    internal static bool TryHook(Harmony h)
    {
        h.Patch(typeof(Names2).GetMethod(nameof(Names2.StoneMain)), postfix: new HarmonyMethod(typeof(StarReader), nameof(Seen2)));
        return true;
    }

    private static void Seen2(Stone2 __1) { _stone2 = __1; _stone2At = Time.realtimeSinceStartup; }

    public static void Tick()
    {
        float now = Time.realtimeSinceStartup;
        if (_failed || now < _next) return;
        _next = now + (_open ? Every : 0.25f);
        try
        {
            if (now - _stone2At < 0.5f) { Look2(); Person(_stone2?.st_ui); }
            else if (Ui1() is { } ui) { Look1(ui); Person(ui.uiCharacterStatus); }
            else { _open = false; _at = -1; _stone2 = null; _page = null; }
        }
        catch (Exception e)
        {
            _failed = true; _open = false;
            Plugin.Logger.LogWarning($"[Stars] turned off for this session: {e}");
        }
    }

    // ── Suikoden I ──────────────────────────────────────────────────────────

    private static Stone1.UIStone Ui1()
    {
        if (!Gsd.Playing(1)) return null;
        var ui = Framework.Singleton<g1::GlobalWork>.Instance?.event_c?.uiStone;
        return ui != null && ui.is_complete_initialize && Stone1.demo_work != null ? ui : null;
    }

    private static void Look1(Stone1.UIStone ui)
    {
        int at = Stone1.demo_work.select_book;
        if (at == _at || at > 107) return;
        if (!_open) Opened(Enumerable.Range(0, 108).Count(Check1.chkCarvedName));
        _at = at;
        bool joined = Check1.chkCarvedName(at);
        string state = !joined ? "not joined yet" : Check1.chkDead(at) ? ui.GetOneMoji((short)at) + ", dead"
                     : !Check1.chkMember(at) ? ui.GetOneMoji((short)at) + ", away" : ui.GetOneMoji((short)at);
        Say(ui.GetOneName((short)at), state, at);
    }

    // ── Suikoden II ─────────────────────────────────────────────────────────

    private static void Look2()
    {
        var stone = _stone2;
        if (stone?.sekiban == null) return;
        int screen = stone.sekiban.gamen_no, at = screen * PerScreen + stone.cursol_pos;
        if (at == _at || Names2.GetStarID(at) < 0) return;
        if (!_open)
        {
            int joined = 0;
            for (int i = 0; i < 7 * PerScreen; i++)
                if (Names2.GetStarID(i) >= 0 && Pick2.SelectCharID(i / PerScreen, i % PerScreen) >= 0) joined++;
            Opened(joined);
        }
        _at = at;
        Say(Names2.GetStarStr(at), Pick2.SelectCharID(screen, stone.cursol_pos) < 0 ? "not joined yet" : Names2.GetNameStr(at), at);
    }

    // ── both ────────────────────────────────────────────────────────────────

    /// <summary>Choosing a star opens that person's page: who and how strong, the rest with F2.</summary>
    private static void Person(CharacterDetailSetter page)
    {
        var parts = MenuDetailReader.Page(page);
        if (parts == null) { _page = null; return; }
        bool fresh = _page == null;
        _page = page;
        if (fresh) Speech.Speak(string.Join(". ", parts.Take(2)), true);
    }

    /// <summary>F2: how many have joined. An open page is read by MenuDetailReader.</summary>
    internal static bool Status()
    {
        if (!_open) return false;
        Speech.Speak($"{_joined} of 108 have joined. {_last}", true);
        return true;
    }

    private static CharacterDetailSetter _page;
    private static int _joined;
    private static string _last;

    private static void Opened(int joined)
    {
        _open = true; _joined = joined;
        _quietUntil = Time.realtimeSinceStartup + 1f;                // the first star waits for this sentence
        Speech.Speak($"Tablet of Stars. {joined} of 108 have joined.", false);
    }

    private static void Say(string star, string who, int at)
    {
        _last = $"{who}. {DescriptionReader.StripTags(star)}, {(at % 2 == 0 ? "left" : "right")}";
        Speech.Speak(_last, Time.realtimeSinceStartup > _quietUntil);
    }

    private static float _quietUntil;
}
