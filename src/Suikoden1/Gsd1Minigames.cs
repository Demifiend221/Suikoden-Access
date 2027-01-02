extern alias g1;
using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace SuikodenAccess;

/// <summary>
/// The minigames and the three craftsmen's lists of Suikoden I. In the cup game every swap of two
/// cups has a sound of its own, so that the coin can be followed by ear: low on the left for the
/// left pair, high on the right for the right pair, and the middle sound for the outer two. In the
/// card game each card is told as the hand moves over it.
/// </summary>
internal static class Gsd1Minigames
{
    private static float _at = -1f, _next;
    private static object _game;
    private static IGame _play;

    internal static bool Fresh => Time.realtimeSinceStartup - _at < 0.5f;

    private interface IGame { void Tick(); string Status(); }

    internal static bool TryHook(Harmony h)
    {
        void Patch(Type type, string name, string with)
        {
            try { h.Patch(type.GetMethod(name, BindingFlags.Public | BindingFlags.Instance), postfix: new HarmonyMethod(typeof(Gsd1Minigames), with)); }
            catch (Exception e) { Plugin.Logger.LogWarning($"[Minigame] {type.Name}.{name} not available: {e.Message}"); }
        }
        Patch(typeof(g1::Co_main_c), "coin_loop", nameof(CupLoop));
        Patch(typeof(g1::Co_disp_c), "ChangeCup", nameof(Swapped));
        Patch(typeof(g1::Ka_main_c), "ka_coin_loop", nameof(CardLoop));
        Patch(typeof(g1::Ms_ws_main_c), "ms_coin_loop", nameof(MelodyLoop));
        Patch(typeof(g1::Sd_ws_main_c), "sd_coin_loop", nameof(SoundLoop));
        Patch(typeof(g1::Ws_ws_main_c), "ws_coin_loop", nameof(FrameLoop));
        Patch(typeof(g1::MinigameBase), "InitSerifuWindow", nameof(Talk));
        Plugin.Logger.LogInfo("[Minigame] patched the minigames of Suikoden I");
        return true;
    }

    private static void Seen(object game) { _game = game; _at = Time.realtimeSinceStartup; }
    private static void CupLoop(g1::Co_main_c __instance) => Seen(__instance);
    private static void CardLoop(g1::Ka_main_c __instance) => Seen(__instance);
    private static void MelodyLoop(g1::Ms_ws_main_c __instance) => Seen(__instance);
    private static void SoundLoop(g1::Sd_ws_main_c __instance) => Seen(__instance);
    private static void FrameLoop(g1::Ws_ws_main_c __instance) => Seen(__instance);

    private static void Talk(string __1) { lock (_said) _said.Enqueue(__1); }
    private static readonly System.Collections.Generic.Queue<string> _said = new();

    private static void Swapped(int __0, int __1)
    {
        int side = __0 + __1 - 2;                    // left pair -1, outer pair 0, right pair 1
        Sounds.Play(Cue.Guide, side, side);
    }

    public static void Tick()
    {
        lock (_said) while (_said.Count > 0) { string text = Flat(_said.Dequeue()); if (text.Length > 0) Speech.Speak(text, false); }
        if (!Fresh) { _play = null; _game = null; return; }
        float now = Time.realtimeSinceStartup;
        if (now < _next) return;
        _next = now + 0.03f;
        try
        {
            _play ??= _game switch
            {
                g1::Co_main_c cups => new Cups(cups),
                g1::Ka_main_c cards => new Cards(cards),
                g1::Ms_ws_main_c tunes => new List(() => tunes.ms_yubi_ichi, () => At(tunes.melo_name, tunes.ms_yubi_ichi)),
                g1::Sd_ws_main_c sounds => new List(() => sounds.sel_sound, () => Word(sounds.sound_data[sounds.sel_sound].name)),
                g1::Ws_ws_main_c frames => new Frames(frames),
                _ => null,
            };
            _play?.Tick();
        }
        catch (Exception e) { Plugin.Logger.LogWarning("[Minigame] " + e); _next = now + 5f; }
    }

    /// <summary>F2 inside a minigame.</summary>
    public static bool Status()
    {
        if (!Fresh) return false;
        string text = null;
        try { text = _play?.Status(); } catch { }
        if (text == null) return false;
        Speech.Speak(text);
        return true;
    }

    private static string Word(int id) => Flat(g1::G1_string_id_h.G1_SID_MSG(id));
    private static string Flat(string text) => Dlg.Clean(text ?? "").Replace('∠', ' ').Replace('∨', ' ').Trim();
    private static string At(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<int> names, int i) =>
        names != null && i >= 0 && i < names.Length ? Word(names[i]) : null;

    // ── The cup game ────────────────────────────────────────────────────────

    private sealed class Cups : IGame
    {
        private static readonly string[] Places = { "Left cup", "Middle cup", "Right cup" };
        private readonly g1::Co_main_c _o;
        private int _step = -1, _hand = -1;
        public Cups(g1::Co_main_c o) => _o = o;
        private static string Place(int i) => i >= 0 && i < 3 ? Places[i] : null;

        public void Tick()
        {
            int step = _o.co_main_coin_step;
            if (step != _step)
            {
                Plugin.Logger.LogDebug($"[Minigame] cups step {step}, coin {_o.coin_ichi}, hand {_o.yubi_ichi}");
                _step = step; _hand = -1;
                if (step == 7) Speech.Speak($"The coin goes under the {Place(_o.coin_ichi)?.ToLowerInvariant()}", false);
                if (step is 0x0D) Speech.Speak($"Empty. The coin was under the {Place(_o.coin_ichi)?.ToLowerInvariant()}", false);
                if (step is 0x0E) Speech.Speak("The coin is there!", false);
            }
            if (step == 0x0A && _o.yubi_ichi != _hand) { _hand = _o.yubi_ichi; Speech.Speak(Place(_hand)); }
        }

        public string Status() => _step == 0x0A ? $"{Place(_o.yubi_ichi)}. Winnings {_o.mouke}" : $"Winnings {_o.mouke}";
    }

    // ── The card game ───────────────────────────────────────────────────────

    /// <summary>Eight columns, six rows, covered cards with a person on each. Two of the same are
    /// taken away, and the cards around them are turned over for a moment.</summary>
    private sealed class Cards : IGame
    {
        private const int Open = 0, Covered = 1, Taken = 6, Gone = 10;
        private readonly g1::Ka_main_c _o;
        private readonly int[] _was = new int[Columns * Rows];
        private const int Columns = 8, Rows = 6;
        private int _x = -1, _y = -1, _face = -1;
        private bool _on;
        private int _step = -1, _told, _left;
        private float _leftAt;
        public Cards(g1::Ka_main_c o) { _o = o; _table = o.henkan_table; }

        public void Tick()
        {
            int step0 = _o.ka_main_coin_step;
            if (step0 != _step) { _step = step0; Plugin.Logger.LogDebug($"[Minigame] cards step {step0}"); }
            // 16 and 17: the time is up and the game clears the table itself. 36: a wait, also after the last pair.
            bool on = step0 is (>= 12 and <= 15) or 18 || (step0 == 36 && _on);
            if (!on || _o.card == null) { _on = false; return; }
            if (!_on) { _on = true; _x = -1; for (int i = 0; i < _was.Length; i++) _was[i] = Read(i).Step; _told = _left = Left(); }

            int x = _o.yubi_x, y = _o.yubi_y;
            if (x < 0 || y < 0 || x >= Columns || y >= Rows) return;
            int hand = x * Rows + y;
            var opened = new System.Collections.Generic.List<string>();
            for (int i = 0; i < _was.Length; i++)
            {
                var (no, step) = Read(i);
                if (step == _was[i]) continue;
                if (step == Open && i != hand) opened.Add($"{Name(no)}, {i / Rows + 1}, {i % Rows + 1}");
                _was[i] = step;
            }
            var (card, now) = Read(hand);
            bool moved = x != _x || y != _y;
            int face = now == Open ? 0 : now == Covered ? 1 : now >= Taken ? 2 : _face;
            if (moved) Speech.Speak($"{Told(face, card)}, {x + 1}, {y + 1}");
            else if (face != _face && face == 0) Speech.Speak(Name(card));
            _x = x; _y = y; _face = face;
            // One pair can set off others, and a card on its way out flickers between states:
            // so the count is taken from what is left, once the table has been quiet for a moment.
            int left = Left();
            if (left == 0)
            {
                // The game moves on at once after the last pair: no waiting here.
                if (_told > 0) Speech.Speak($"All cards are gone. Time {_o.time_cnt / 100f:0.0}", false);
                _told = _left = 0;
            }
            else if (left != _left || !Still())
            {
                if (_left == _told && left < _told) Speech.Speak("Pair!", false);
                _left = left; _leftAt = Time.realtimeSinceStartup;
            }
            else if (_left != _told && Time.realtimeSinceStartup > _leftAt + 0.3f)
            {
                if (_left < _told) Speech.Speak($"{_told - _left} cards gone, {_left} left", false);
                _told = _left;
            }
            if (opened.Count > 0) Speech.Speak("Open: " + string.Join("; ", opened), false);
        }

        private static string Told(int face, int card) => face == 1 ? "Covered" : face == 2 ? "Empty" : Name(card);

        // A two-dimensional array of objects: the pointers stand one after another behind the head.
        private (int No, int Step) Read(int i)
        {
            var at = System.Runtime.InteropServices.Marshal.ReadIntPtr(_o.card.Pointer, 32 + 8 * i);
            if (at == IntPtr.Zero) return (0, Gone);
            var card = new g1::Ka_main_c.CARD_TYPE(at);
            return (card.card_no, card.step);
        }

        private static string Name(int no)
        {
            string name = null;
            try { name = Dlg.Clean(g1::Fhuman_c.GetCharacterName(_table[no], true) ?? ""); } catch { }
            return string.IsNullOrEmpty(name) ? $"Card {no}" : name;
        }
        private static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte> _table;

        private bool Still()
        {
            for (int i = 0; i < _was.Length; i++) if (Read(i).Step is > Covered and < Gone) return false;
            return true;
        }

        private int Left()
        {
            int left = 0;
            for (int i = 0; i < _was.Length; i++) if (Read(i).Step < Taken) left++;
            return left;
        }

        public string Status() => $"Time {_o.time_cnt / 100}, {Left()} cards left";
    }

    // ── The craftsmen ───────────────────────────────────────────────────────

    private sealed class Frames : IGame
    {
        private static readonly string[] Colors = { "Black", "Grey", "Blue", "Dark red", "Green", "Crimson", "Purple", "Olive" };
        private readonly g1::Ws_ws_main_c _o;
        private int _type, _color;
        public Frames(g1::Ws_ws_main_c o) { _o = o; _type = o.window_type; _color = o.color_type; }

        public void Tick()
        {
            if (_o.window_type != _type) { _type = _o.window_type; Speech.Speak($"Window {_type + 1}"); }
            if (_o.color_type != _color) { _color = _o.color_type; Speech.Speak(Color); }
        }

        private string Color => _color >= 0 && _color < Colors.Length ? Colors[_color] : $"Color {_color + 1}";
        public string Status() => $"Window {_type + 1}, {Color}";
    }

    private sealed class List : IGame
    {
        private readonly Func<int> _where;
        private readonly Func<string> _what;
        private int _last = -1;
        public List(Func<int> where, Func<string> what) { _where = where; _what = what; }

        public void Tick()
        {
            int at = _where();
            if (at == _last) return;
            _last = at;
            string text = _what();
            if (!string.IsNullOrEmpty(text)) Speech.Speak(text);
        }

        public string Status() => _what();
    }
}
