using System;
using System.Collections.Generic;
using HarmonyLib;
using ShareUI;
using ShareUI.Menu;
using ShareUI.Storage;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SuikodenAccess;

/// <summary>
/// What the shared list reader (MainMenuReader) cannot say on its own: item
/// descriptions, the defense change while choosing equipment, and F2 to read the
/// whole current sub-menu (the status page has numbers no cursor ever visits).
/// Patches only record; Tick speaks.
/// </summary>
internal static class MenuDetailReader
{
    private const float SettleSeconds = 0.35f;   // after the item name, which waits 0.2 s

    private static float _defenseAt = -1f;
    private static int _nowDefense, _newDefense;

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

    public static bool IsMenuOrStorage(Component ui)
    {
        try { return ui.GetComponentInParent<UIMainMenu>() != null || IsStorage(ui); }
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
            if (keyboard != null && keyboard.f2Key.wasPressedThisFrame) ReadCurrentMenu();
        }
        catch (Exception e) { Plugin.Logger.LogWarning($"[MenuDetail] tick: {e.Message}"); }
    }

    private static string DefenseText(int now, int next)
    {
        int delta = next - now;
        if (delta == 0) return $"Defense {next}, no change";
        return $"Defense {(delta > 0 ? "+" : "minus ")}{Math.Abs(delta)}, {now} to {next}";
    }

    private static void ReadCurrentMenu()
    {
        var menu = MainMenuReader.OpenMenu;
        if (menu == null) return;

        object current = menu;
        foreach (var name in new[] { "menuTool", "menuEmblem", "menuStrength", "menuEquip" })
        {
            var sub = UiText.Member(menu, name);
            if (UiText.Member(sub, "IsOpen") is true) { current = sub; break; }
        }

        List<string> labels = UiText.Visible(current);
        Speech.Speak(labels.Count == 0 ? "Nothing to read" : string.Join(", ", labels));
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

[HarmonyPatch(typeof(UISummary), nameof(UISummary.Set))]
internal static class SummaryPatch
{
    // NoteDescription ignores a line it was just given, so this cannot double up
    // with the general text hook.
    private static void Postfix(UISummary __instance, string summary)
    {
        try { if (MenuDetailReader.IsMenuOrStorage(__instance)) Narration.NoteDescription(summary); } catch { }
    }
}
