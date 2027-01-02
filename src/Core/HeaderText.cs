using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SuikodenAccess;

/// <summary>
/// The strip across the top of the screen. It shows the name of a place, but also
/// messages such as "Gremio" + "has joined your group!", each part typed out letter
/// by letter into its own text field (sprt_1, sprt_2 ...). Spoken once it has
/// stopped changing. A place name on its own is left to the arrival announcement.
/// </summary>
internal static class HeaderText
{
    private const string Prefix = "sprt_";
    private const float SettleSeconds = 0.7f;

    private static readonly SortedDictionary<int, string> _parts = new();
    private static float _changedAt;

    /// <summary>True when the text belongs to the strip.</summary>
    public static bool Note(string component, string text)
    {
        if (!component.StartsWith(Prefix, StringComparison.Ordinal) ||
            !int.TryParse(component.Substring(Prefix.Length), out int part)) return false;
        _parts[part] = text;
        _changedAt = Time.realtimeSinceStartup;
        return true;
    }

    public static void Tick()
    {
        if (WindowReader.Active || MinigameReader.Active) { _parts.Clear(); return; }     // a shop, read by WindowReader
        if (_parts.Count == 0 || Time.realtimeSinceStartup - _changedAt < SettleSeconds) return;
        string all = Dlg.Clean(string.Join(" ", _parts.Values));
        bool alone = _parts.Count == 1;
        _parts.Clear();
        if (string.IsNullOrEmpty(all) || (alone && Gsd1Place.IsPlaceName(all))) return;
        Plugin.Logger.LogInfo($"[Header] {all}");
        Speech.Speak(all, false);                        // queued: it follows a line of dialogue
        ControlCue.NoteHeader();
    }
}
