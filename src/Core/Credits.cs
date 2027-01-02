using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

namespace SuikodenAccess;

/// <summary>The names of the makers, which Suikoden II writes over its opening memories: what
/// someone did at the top, their name below.</summary>
internal static class Credits
{
    private static readonly List<TMP_Text> _new = new();
    private static float _at;

    /// <summary>True when the text is one of them. Called whenever a text is set.</summary>
    public static bool Note(TMP_Text text, string name)
    {
        if (name != "text" || text.transform.parent?.name != "Map") return false;
        if (!_new.Contains(text)) _new.Add(text);
        _at = Time.realtimeSinceStartup;
        return true;
    }

    public static void Tick()
    {
        if (_new.Count == 0 || Time.realtimeSinceStartup - _at < 0.3f) return;
        var lines = _new.Where(t => t != null && !string.IsNullOrWhiteSpace(t.text))
            .OrderByDescending(t => t.transform.position.y).Select(t => Dlg.Clean(t.text)).ToList();
        _new.Clear();
        if (lines.Count > 0) Speech.Speak(string.Join(", ", lines), false);
    }
}
