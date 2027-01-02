using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

namespace SuikodenAccess;

// ─────────────────────────────────────────────────────────────────────────────
// WINDOW READER - shops, inns, blacksmiths, rune masters, appraisers, traders.
//
// These screens are not UIWindowLists like the pause menu. They are the original
// games' text windows, children of UI_Root/UI_Canvas_Root named window_*, and the
// selection is a coloured bar ("boxtile(Clone)") lying over a row of one of them.
// So the reader works by position: whatever text the bar covers is selected, and
// the other windows say what it costs, does, and who it is good for. That holds
// for every facility without knowing any of them. Measured in play in the armor
// shop of Ryube Village, and in Gregminster: Suikoden I uses no colours, has no word
// beside its sums of money, and draws the shopkeeper's words in a window of style 17.
// ─────────────────────────────────────────────────────────────────────────────
internal static class WindowReader
{
    private const string Root = "UI_Root/UI_Canvas_Root", Bar = "boxtile(Clone)";
    private const string Heading = "#FFEA6B", Greyed = "#5E5E5E";
    private const float Every = 0.08f;

    private sealed class Cell { public string Text, Color; public int Blanks; public float X0, X1, Y0, Y1; public float Y => (Y0 + Y1) / 2; public float X => (X0 + X1) / 2; }

    private sealed class Window { public int Id; public bool Small, Talk; public Rect? Bar; public string Speaker; public List<List<Cell>> Rows = new(); }

    /// <summary>A window with a selection bar is on screen, so this class does the talking.</summary>
    internal static bool Active { get; private set; }

    private static Transform _root;
    private static float _next, _barAt;
    private static string _seen, _spokenRow, _spokenMessage, _spokenMoney;
    private static int _bar;                              // the window whose bar moved last
    private static readonly Dictionary<int, string> _bars = new();
    // What was already on screen when a menu opened: said before, so not said again under it.
    private static readonly Dictionary<int, HashSet<string>> _known = new();
    private static readonly HashSet<int> _menus = new();  // windows that have had a bar: lists, not information
    private static List<string> _spokenDetails = new();
    private static bool _failed;

    public static void Tick()
    {
        if (_failed || DiceReader.Active || MinigameReader.Active || Gsd2Army.Active || Gsd1Army.Active || Time.realtimeSinceStartup < _next) return;
        _next = Time.realtimeSinceStartup + Every;
        try { Look(); }
        catch (Exception e)
        {
            _failed = true; Active = false;
            Plugin.Logger.LogWarning($"[Window] turned off for this session: {e}");
        }
    }

    /// <summary>Say the selected line again with everything known about it.</summary>
    internal static bool Repeat()
    {
        if (!Active) return false;
        var windows = Read();
        var main = Selected(windows);
        if (main == null) return false;
        var parts = new List<string> { Line(main) };
        parts.AddRange(Details(windows, main, true));
        parts.Add(Money(windows));
        Narration.Label(Sentences(parts));
        return true;
    }

    private static void Look()
    {
        if (_root == null)
        {
            _root = GameObject.Find(Root)?.transform;
            if (_root == null) { Leave(); _next = Time.realtimeSinceStartup + 1f; return; }
        }
        bool any = false;
        for (int i = 0; i < _root.childCount && !any; i++) any = HasBar(_root.GetChild(i));
        if (any) { _barAt = Time.realtimeSinceStartup; if (!Active) { Active = true; Narration.DropDescription(); } }
        else if (!Active) return;

        var windows = Read();
        if (!any)
        {
            // Between two steps there is a moment without a bar, often with a word
            // from the shopkeeper. Only when it lasts is the visit over.
            if (windows.Count == 0 || Time.realtimeSinceStartup - _barAt > 3f) { Leave(); return; }
            string word = Message(windows);
            if (word == null || word == _spokenMessage) return;
            if (word != _seen) { _seen = word; return; }
            _spokenMessage = word;
            Narration.Label(word);
            return;
        }
        var main = Selected(windows);
        if (main == null) return;
        string row = Line(main), message = Message(windows), money = Money(windows);
        var details = Details(windows, main, false);
        // Texts are typed out letter by letter: wait until two looks agree.
        string now = string.Join("\u0001", main.Id, row, message, string.Join("\u0001", details), money);
        if (now != _seen) { _seen = now; return; }

        string key = main.Id + row;
        bool newMessage = message != null && message != _spokenMessage, newRow = key != _spokenRow, newMoney = money != null && money != _spokenMoney;
        var changed = details.Where(d => !_spokenDetails.Contains(d)).ToList();
        if (!newMessage && !newRow && !newMoney && changed.Count == 0) return;
        _spokenMessage = message; _spokenRow = key; _spokenDetails = details;
        if (money != null) _spokenMoney = money;

        var tell = newRow ? details : changed;
        var say = new List<string>();
        if (newMessage) say.Add(message);
        say.AddRange(changed.Where(d => IsQuestion(d) && !Narration.JustRead(d)));               // not again for every Yes and No
        if (newRow || newMessage) say.Add(row);
        say.AddRange(tell.Where(d => !IsQuestion(d)));
        if (newMoney) say.Add(money);
        Narration.Label(Sentences(say));
    }

    private static void Leave()
    {
        if (!Active) return;
        Active = false;
        _seen = _spokenRow = _spokenMessage = _spokenMoney = null;
        _bars.Clear(); _known.Clear(); _menus.Clear(); _spokenDetails = new();
    }

    // ── reading the screen ──────────────────────────────────────────────────

    private static bool HasBar(Transform w)
    {
        if (!w.gameObject.activeInHierarchy || !w.name.StartsWith("window_", StringComparison.Ordinal)) return false;
        var bar = w.Find(Bar);
        return bar != null && bar.gameObject.activeInHierarchy;
    }

    private static List<Window> Read()
    {
        var list = new List<Window>();
        for (int i = 0; i < _root.childCount; i++)
        {
            var w = _root.GetChild(i);
            if (!w.gameObject.activeInHierarchy || !w.name.StartsWith("window_", StringComparison.Ordinal)) continue;
            // Suikoden I keeps closed windows, words and all, with their parts switched off.
            var text = w.Find("text");
            if (text == null || !text.gameObject.activeInHierarchy) continue;
            var win = new Window { Id = w.gameObject.GetInstanceID(), Small = w.name.Contains("small"), Talk = w.name.Contains("_17") };
            if (HasBar(w))
            {
                var (x0, y0, x1, y1) = Corners(w.Find(Bar));
                win.Bar = new Rect(x0, y0, x1 - x0, y1 - y0);
            }
            var names = w.Find("index_text");
            if (names != null && names.gameObject.activeInHierarchy) win.Speaker = string.Join(" ", Cells(names).Select(c => c.Text)).Trim();
            foreach (var c in Cells(text).OrderByDescending(c => c.Y).ThenBy(c => c.X0))
                {
                    if (win.Rows.Count == 0 || win.Rows[^1][0].Y - c.Y > (c.Y1 - c.Y0) / 2) win.Rows.Add(new List<Cell>());
                    win.Rows[^1].Add(c);
                }
            foreach (var r in win.Rows) r.Sort((a, b) => a.X0.CompareTo(b.X0));
            list.Add(win);
        }
        return list;
    }

    private static List<Cell> Cells(Transform parent)
    {
        var cells = new List<Cell>();
        foreach (var t in parent.GetComponentsInChildren<TextMeshProUGUI>(false))
        {
            string raw = t.text;
            if (!t.enabled || string.IsNullOrEmpty(raw)) continue;
            if (DescriptionReader.StripTags(raw).Trim().Length == 0) { if (cells.Count > 0) cells[^1].Blanks++; continue; }
            var (x0, y0, x1, y1) = Corners(t.transform);
            var cell = new Cell { X0 = x0, Y0 = y0, X1 = x1, Y1 = y1, Text = DescriptionReader.StripTags(raw).Trim() };
            int at = raw.IndexOf("<color=", StringComparison.Ordinal);
            if (at >= 0 && raw.Length >= at + 14) cell.Color = raw.Substring(at + 7, 7).ToUpperInvariant();
            cells.Add(cell);
        }
        return cells;
    }

    private static readonly Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3> _corners = new(4);

    private static (float, float, float, float) Corners(Transform t)
    {
        var r = t.GetComponent<RectTransform>();
        if (r == null) return default;
        r.GetWorldCorners(_corners);
        var (a, b) = (_corners[0], _corners[2]);
        return (a.x, a.y, b.x, b.y);
    }

    // Earlier menus can stay open underneath with their bar still showing: the one
    // whose bar moved or appeared last is the one being used.
    private static Window Selected(List<Window> windows)
    {
        var bars = windows.Where(w => w.Bar != null).ToList();
        foreach (var gone in _bars.Keys.Where(k => !bars.Exists(w => w.Id == k)).ToList()) _bars.Remove(gone);
        foreach (var gone in _menus.Where(k => !windows.Exists(w => w.Id == k)).ToList()) { _menus.Remove(gone); _known.Remove(gone); }
        foreach (var w in bars)
        {
            string at = $"{w.Bar.Value.x:F1} {w.Bar.Value.y:F1}";
            if (_bars.TryGetValue(w.Id, out var was) && was == at) continue;
            _bars[w.Id] = at; _bar = w.Id;
            _menus.Add(w.Id);
            if (!_known.ContainsKey(w.Id)) _known[w.Id] = new HashSet<string>(_spokenDetails);
        }
        return bars.Find(w => w.Id == _bar) ?? bars.LastOrDefault();
    }

    // ── wording ─────────────────────────────────────────────────────────────

    private static string Line(Window w)
    {
        var b = w.Bar.Value;
        var on = w.Rows.SelectMany(r => r).Where(c => c.Y > b.yMin && c.Y < b.yMax && c.X > b.xMin && c.X < b.xMax).ToList();
        if (on.Count == 0) return "blank";
        return Words(on) + (on[0].Color == Greyed ? ", unavailable" : "");
    }

    /// <summary>What the shopkeeper says.</summary>
    /// <summary>The whole text of every window on screen, for screens that do their own talking.</summary>
    internal static List<string> Texts()
    {
        if (_root == null) _root = GameObject.Find(Root)?.transform;
        return _root == null ? new() : Read().Where(w => w.Rows.Count > 0).Select(w => string.Join(" ", w.Rows.Select(Words)).Trim()).ToList();
    }

    private static string Message(List<Window> windows)
    {
        var w = windows.FindLast(x => (x.Talk || !string.IsNullOrEmpty(x.Speaker)) && x.Bar == null && x.Rows.Count > 0);
        return w == null ? null : string.Join(" ", w.Rows.Select(Words));
    }

    private static string Money(List<Window> windows)
    {
        var purse = Purse(windows);
        return purse == null ? null : "You have " + Sum(purse);
    }

    // While selling, the price stands in a window of its own just like the purse,
    // only the purse is the small one.
    private static Window Purse(List<Window> windows)
    {
        var sums = windows.Where(IsSum).ToList();
        return sums.Find(w => w.Small) ?? sums.FirstOrDefault();
    }

    private static string Sum(Window w)
    {
        string s = string.Join(" ", w.Rows.Select(Words));
        return char.IsDigit(s[^1]) ? s + " potch" : s;
    }

    private static bool IsAmount(string s) => s.Length > 0 && s.All(c => char.IsDigit(c) || c is ',' or '.');

    private static bool IsSum(Window w) =>
        w.Bar == null && w.Rows.Count is (1 or 2) && string.IsNullOrEmpty(w.Speaker) && !w.Talk &&
        (w.Rows.Count == 1 && w.Rows[0].Count == 1 && IsAmount(w.Rows[0][0].Text) || HasWord(w));

    private static bool HasWord(Window w) => w.Rows.Exists(r => r.Exists(c => c.Text.Equals("potch", StringComparison.OrdinalIgnoreCase))) &&
        !w.Rows.Exists(r => r.Exists(c => c.Color == Heading));

    /// <summary>The other windows: a question, then what the thing does, who it suits, how many you have.</summary>
    private static List<string> Details(List<Window> windows, Window main, bool all)
    {
        HashSet<string> known = null;
        if (!all) _known.TryGetValue(main.Id, out known);
        var said = new List<(int order, string text)>();
        bool equipment = windows.Exists(w => w.Rows.Count > 0 && w.Rows[0][0].Text.StartsWith("[", StringComparison.Ordinal));
        // "Are you sure?" with Yes and No under it in the same window.
        foreach (var q in main.Rows.Select(Words).Where(t => IsQuestion(t) && t != Line(main))) said.Add((-2, q));
        var purse = Purse(windows);
        foreach (var w in windows)
        {
            if (w == main || w.Bar != null || w.Rows.Count == 0 || _menus.Contains(w.Id) || !string.IsNullOrEmpty(w.Speaker) || w.Talk) continue;
            bool headings = w.Rows.Exists(r => r.Exists(c => c.Color == Heading));
            if (w == purse) continue;
            if (IsSum(w)) { said.Add((-1, HasWord(w) ? "Price " + Sum(w) : Words(w.Rows[0]))); continue; }
            bool people = w.Rows.TrueForAll(r => r.Count > 1 || r[0].Blanks == 2) ||
                          w.Rows.Exists(r => r.Exists(c => c.Text is "▲" or "▼"));     // name, arrow, amount
            // The party stands there for every ware; it only means something for equipment.
            if (people && !equipment && w.Rows.TrueForAll(r => r.Count == 1)) continue;
            var rows = w.Rows.Select(r => people && r.Count == 1 ? r[0].Text + (r[0].Color == Greyed ? " cannot equip it" : " no change") : Words(r, " "));
            string text = string.Join(headings || people || w.Rows.Count > 2 ? ", " : " ", rows);
            if (known == null || !known.Contains(text)) said.Add((headings ? 2 : people ? 1 : 0, text));
        }
        return said.OrderBy(x => x.order).Select(x => x.text).ToList();
    }

    private static bool IsQuestion(string s) => s.EndsWith("?", StringComparison.Ordinal);

    private static string Words(List<Cell> row) => Words(row, ", ");

    private static string Words(List<Cell> row, string beforeNumber)
    {
        var said = new List<string>();
        for (int i = 0; i < row.Count; i++)
        {
            string t = row[i].Text;
            if (t is "▲" or "△") t = "up";
            else if (t is "▼" or "▽") t = "down";
            else if (t is "－" or "-" or "---") t = "empty";
            else if (t.Length > 2 && t[0] == '[') t = t.Substring(1).Replace("] ", ", ").Replace("]", "");
            // A heading belongs to the value after it, an arrow to its number.
            bool joined = i > 0 && (row[i - 1].Color == Heading || row[i - 1].Text is "▲" or "△" or "▼" or "▽" || row[i].Text is "▲" or "△" or "▼" or "▽" ||
                                    t.Equals("potch", StringComparison.OrdinalIgnoreCase));
            joined |= beforeNumber == " " && IsAmount(t);
            if (joined && said.Count > 0) said[^1] += " " + t; else said.Add(t);
        }
        return string.Join(", ", said);
    }

    private static string Sentences(IEnumerable<string> parts)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var p in parts)
        {
            if (string.IsNullOrEmpty(p)) continue;
            if (sb.Length > 0) sb.Append(".?!".IndexOf(sb[^1]) >= 0 ? " " : ". ");
            sb.Append(p);
        }
        return sb.ToString();
    }
}
