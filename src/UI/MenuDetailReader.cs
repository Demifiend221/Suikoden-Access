using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using ShareUI;
using ShareUI.Component;
using ShareUI.Menu;
using ShareUI.Storage;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SuikodenAccess;

/// <summary>
/// What the shared list reader (MainMenuReader) cannot say on its own: item
/// descriptions, the defense change while choosing equipment, and F2 to read the
/// current menu page in sentences.
/// </summary>
internal static class MenuDetailReader
{
    private const float SettleSeconds = 0.35f;   // after the item name, which waits 0.2 s

    private static float _defenseAt = -1f;
    private static int _nowDefense, _newDefense;

    /// <summary>The list whose row was selected last; null on the command column.</summary>
    public static Component FocusedList;

    public static void DefenseChanged(int now, int next)
    {
        _nowDefense = now;
        _newDefense = next;
        _defenseAt = Time.realtimeSinceStartup + SettleSeconds;
    }

    public static void DefenseHidden() => _defenseAt = -1f;

    /// <summary>True for UI that belongs to storage, which has no pause menu open behind it.</summary>
    public static bool IsStorage(object ui)
    {
        try { return ui is Component c && c.GetComponentInParent<UIStorage>() != null; }
        catch { return false; }
    }

    public static void Tick()
    {
        try
        {
            if (_defenseAt >= 0f && Time.realtimeSinceStartup >= _defenseAt)
            {
                _defenseAt = -1f;
                Narration.Detail(DefenseText(_nowDefense, _newDefense));
            }

            var keyboard = Keyboard.current;
            if (keyboard != null && HotKey.Pressed(keyboard, Key.F2) && !OpenPage() && !WindowReader.Repeat() && !StarReader.Status() && !DiceReader.Status() && !MinigameReader.Status() && !Gsd1Minigames.Status() && !DuelReader.Status() && !Gsd2Army.Status() && !Gsd1Army.Status() && !BattleNarrator.Status()) ReadCurrentMenu();
        }
        catch (Exception e) { Plugin.Logger.LogWarning($"[MenuDetail] {e}"); }
    }

    private static string DefenseText(int now, int next)
    {
        int delta = next - now;
        if (delta == 0) return $"Defense {next}, no change";
        return $"Defense {(delta > 0 ? "+" : "minus ")}{Math.Abs(delta)}, {now} to {next}";
    }

    // ── descriptions ────────────────────────────────────────────────────────

    /// <summary>
    /// The description panel that belongs to a row being announced, or null. It is
    /// read live rather than from text changes, because two items in a row with the
    /// same description produce no change. The panel carries the item's name, which
    /// keeps it from being attached to an unrelated row such as "Use".
    /// </summary>
    public static string DescriptionFor(string label)
    {
        try
        {
            if (FocusedList == null || string.IsNullOrEmpty(label)) return null;
            Component root = (Component)FocusedList.GetComponentInParent<UIMainMenu>()
                             ?? FocusedList.GetComponentInParent<UIStorage>();
            if (root == null) return null;

            string only = null;
            int unnamed = 0;
            foreach (var panel in root.GetComponentsInChildren<UISummary>(false))
            {
                if (!Shown(panel)) continue;
                string text = Read(panel.m_summary), name = Read(panel.m_name);
                if (text == null) continue;
                if (name == null) { unnamed++; only = text; }
                else if (label.StartsWith(name, StringComparison.Ordinal)) return text;
            }
            return unnamed == 1 ? only : null;
        }
        catch { return null; }
    }

    // ── F2 ──────────────────────────────────────────────────────────────────

    private static void ReadCurrentMenu()
    {
        var parts = new List<string>();
        if (MainMenuReader.OpenMenu is UIMainMenu menu)
        {
            if (menu.menuStrength.IsOpen) Status(menu.menuStrength.CharacterStatus, parts);
            else if (menu.menuTool.IsOpen) Rows(menu.menuTool, parts);
            else if (menu.menuEmblem.IsOpen) Rows(menu.menuEmblem, parts);
            else if (menu.menuEquip.IsOpen)
            {
                Rows(menu.menuEquip, parts);
                parts.Add($"Defense {menu.menuEquip.m_nowDef}");
            }
            else if (menu.menuFormation.IsOpen) Party(menu.menuFormationPartyList, parts);
            else Party(menu.menuTopPartyList, parts);
        }
        else if (IsStorage(FocusedList)) Rows(FocusedList.GetComponentInParent<UIStorage>(), parts);
        else { Speech.Speak("No menu open"); return; }

        Speech.Speak(parts.Count == 0 ? "Nothing to read" : string.Join(". ", parts));
    }

    private static void Party(UIMainMenuPartyList list, List<string> into)
    {
        foreach (var info in list.GetComponentsInChildren<CharacterInfoSetter>(false))
        {
            // Unused rows keep the designer's sample text and have no data.
            if (info.charaData == null || !Shown(info)) continue;
            string name = Read(info.m_charaName);
            if (name == null) continue;
            into.Add($"{name}, level {Read(info.m_lv)}, HP {Read(info.m_hpNow)} of {Read(info.m_hpMax)}, " +
                     Magic(info.m_mpNow, info.m_mpMax));
        }
    }

    /// <summary>F2 with a person's page on show outside the camp menu: putting a party together, the tablet of stars.</summary>
    private static bool OpenPage()
    {
        if (MainMenuReader.OpenMenu != null) return false;
        foreach (var page in UnityEngine.Object.FindObjectsOfType<CharacterDetailSetter>())
        {
            if (Page(page) is not { } parts) continue;
            Speech.Speak(string.Join(". ", parts));
            return true;
        }
        return false;
    }

    /// <summary>A person's page outside the camp menu, in phrases, or null if it is not on show.</summary>
    internal static List<string> Page(CharacterDetailSetter page)
    {
        if (page == null || !Shown(page.nameText)) return null;
        var parts = new List<string>();
        Status(page, parts);
        return parts;
    }

    private static void Status(CharacterDetailSetter s, List<string> into)
    {
        string level = (Read(s.levelText) ?? "").Replace("LV", "").Trim();
        into.Add($"{Read(s.nameText)}, level {level}");
        into.Add($"HP {(Read(s.hpText) ?? "").Replace("/", " of ")}");
        into.Add(Magic(s.nowMPText, s.maxMPText));
        if (Read(s.expText) is string exp) into.Add($"Experience {exp}");

        Pairs(null, s.statusNameTextList, s.statusNumTextList, into);
        into.Add($"Weapon, {Read(s.weaponNameText) ?? "none"}");
        Pairs(null, s.weaponInfoNameTexts, s.weaponInfoValueTexts, into);
        Pairs("Runes", s.emblemWindowInfoNameTexts, s.emblemWindowInfoValueTexts, into);
        Pairs("Equipment", s.equipInfoNameTexts, s.equipInfoValueTexts, into);
    }

    /// <summary>"STR 13, DEX 22": each value directly after its own name.</summary>
    private static void Pairs(string title, IList<TextMeshProUGUI> names, IList<TextMeshProUGUI> values, List<string> into)
    {
        var said = new List<string>();
        if (title != null) said.Add(title);
        for (int i = 0; values != null && i < values.Count; i++)
        {
            if (!Shown(values[i])) continue;
            string name = names != null && i < names.Count && Shown(names[i]) ? Read(names[i]) : null;
            string value = Read(values[i]);
            if (name == null && value == null) continue;
            said.Add($"{name} {value ?? "none"}".Trim());
        }
        if (said.Count > (title == null ? 0 : 1)) into.Add(string.Join(", ", said));
    }

    /// <summary>Spell charges, naming only the levels the character has.</summary>
    private static string Magic(IList<TextMeshProUGUI> now, IList<TextMeshProUGUI> max)
    {
        var said = new List<string>();
        for (int i = 0; now != null && i < now.Count; i++)
        {
            // The party page may show only what is left, without a maximum.
            string left = Digits(now[i]) ?? "0", most = max != null && i < max.Count ? Digits(max[i]) : null;
            if (left == "0" && (most ?? "0") == "0") continue;
            said.Add($"level {i + 1}, {left}" + (most == null ? "" : $" of {most}"));
        }
        return said.Count == 0 ? "no MP" : "MP " + string.Join(", ", said);
    }

    private static string Digits(TMP_Text t)
    {
        var s = new string((Read(t) ?? "").Where(char.IsDigit).ToArray());
        return s.Length == 0 ? null : s;
    }

    /// <summary>Every row on show, one phrase each, then any description panel.</summary>
    private static void Rows(Component root, List<string> into)
    {
        foreach (var cell in root.GetComponentsInChildren<UIWindowListCell>(false))
        {
            if (!Shown(cell)) continue;
            var texts = cell.GetComponentsInChildren<TMP_Text>(false)
                            .Where(Shown).Select(Read).Where(x => x != null);
            string row = string.Join(" ", texts);
            if (row.Length > 0) into.Add(row);
        }
        foreach (var panel in root.GetComponentsInChildren<UISummary>(false))
        {
            if (!Shown(panel)) continue;
            string row = string.Join(", ", new[] { Read(panel.m_name), Read(panel.m_summary) }.Where(x => x != null));
            if (row.Length > 0) into.Add(row);
        }
    }

    // ── what is really on screen ────────────────────────────────────────────

    /// <summary>
    /// Closed windows here stay active and are only faded out, so "active" alone
    /// reads the sample text of every closed page. Check the fades above it too.
    /// </summary>
    private static bool Shown(Component c)
    {
        if (c == null || !c.gameObject.activeInHierarchy) return false;
        for (var t = c.transform; t != null; t = t.parent)
        {
            var scale = t.localScale;
            if (Math.Abs(scale.x) < 0.001f || Math.Abs(scale.y) < 0.001f) return false;   // a canvas drawn by a camera is near 0.01 itself
            var group = t.GetComponent<CanvasGroup>();
            if (group != null && group.alpha < 0.05f) return false;
        }
        return true;
    }

    /// <summary>A label's text, or null when it is empty or only a dash.</summary>
    private static string Read(TMP_Text label)
    {
        if (label == null) return null;
        var text = DescriptionReader.StripTags(Dlg.Clean(label.text))?.Trim();
        return string.IsNullOrEmpty(text) || text.Trim('-', ' ').Length == 0 ? null : text;
    }
}

[HarmonyPatch]
internal static class EquipDefensePatch
{
    [HarmonyPatch(typeof(UIMainEquipMenu), nameof(UIMainEquipMenu.SetNewDefenseValue)), HarmonyPostfix]
    private static void New(UIMainEquipMenu __instance, int value)
    {
        try { MenuDetailReader.DefenseChanged(__instance.m_nowDef, value); } catch { }
    }

    [HarmonyPatch(typeof(UIMainEquipMenu), nameof(UIMainEquipMenu.HideDefenseDiffValue)), HarmonyPostfix]
    private static void Hide() => MenuDetailReader.DefenseHidden();
}
