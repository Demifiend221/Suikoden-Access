using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using Share.UI.Window;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SuikodenAccess;

/// <summary>
/// Describes what a sighted player sees: story scenes, places and people. The words are
/// our own, in suikoden1_scenes.txt and suikoden2_scenes.txt (format explained there).
///   scene   spoken when the room and the story flags match, usually as the scene opens
///   beat    spoken inside a scene, when its script reaches a certain step: what someone does
///   place   spoken on the first visit, once the player can walk and the room was named
///   face    spoken before the first line of a person, found by the portrait on screen,
///           so it works in every language and never describes someone not shown
/// Each is told once per playthrough. F9 repeats the surroundings, R the last speaker.
/// </summary>
internal static class SceneNarrator
{
    public static ConfigEntry<bool> Scenes, Places, People;

    private const float PollSeconds = 0.2f, PlaceDelay = 0.7f;
    private const int CharsPerSecond = 15;               // a calm voice; faster ones only end the guard early

    private sealed class Entry
    {
        public string Id, Where, Text;
        public (int Byte, int Bit)[] On, Off;
        public int Event, Step;
    }

    private sealed class Book
    {
        public readonly List<Entry> Scenes = new(), Places = new(), Starts = new();
        public readonly Dictionary<(string Room, int Event), List<Entry>> Beats = new();
        public readonly Dictionary<string, string> Faces = new(StringComparer.Ordinal);
    }

    private static readonly Book[] _books = new Book[3];
    private static HashSet<string> _told;
    private static bool _broken;
    private static float _nextPoll, _controlSince = -1f;
    private static string _room, _placePending;
    private static UIMessageWindow _window;
    private static string _lastFace;                     // "2:080", the last person described or speaking

    // ── every frame ─────────────────────────────────────────────────────────

    public static void Tick()
    {
        if (_broken) return;
        try
        {
            Keys();
            Guard();
            float now = Time.realtimeSinceStartup;
            Beats(now);
            if (now < _nextPoll) return;
            _nextPoll = now + PollSeconds;
            Poll(now);
        }
        catch (Exception e) { Fail(e); }
    }

    private static void Fail(Exception e)
    {
        _broken = true;
        Plugin.Logger.LogWarning($"[Scenes] descriptions turned off for this session: {e}");
    }

    private static int Game => Gsd1Nav.Live ? 1 : NavProbe.Live ? 2 : 0;

    private static string Room(int game) => game == 1 ? Gsd1Rooms.RoomId(Gsd1Nav.Village) : Gsd2Rooms.Room(NavProbe.Player);

    private static Func<(int Byte, int Bit), bool> Flags(int game)
    {
        var all = game == 1 ? Gsd1Story.Guide.Read() : Gsd2Story.Guide.Read();
        return all == null ? null : f => f.Byte < all.Length && (all[f.Byte] & f.Bit) != 0;
    }

    private const float FreshSeconds = 4f;
    private const int LoadedFlags = 12;                  // so many at once is a loaded game, not a scene
    private static readonly Dictionary<(int, int), float> _setAt = new();
    private static byte[] _before;
    private static int _beforeGame;

    /// <summary>Notes which flags have just been set. Many a scene marks itself as done in its
    /// first step, before anyone could look, so a fresh flag does not count against it yet.</summary>
    private static void NoteFresh(int game, float now)
    {
        var all = game == 1 ? Gsd1Story.Guide.Read() : Gsd2Story.Guide.Read();
        if (_before == null || _beforeGame != game || all == null || _before.Length != all.Length) _setAt.Clear();
        else
        {
            var fresh = new List<(int, int)>();
            for (int i = 0; i < all.Length; i++)
                for (int bit = 1; bit < 256; bit <<= 1)
                    if ((all[i] & ~_before[i] & bit) != 0) fresh.Add((i, bit));
            if (fresh.Count >= LoadedFlags) _setAt.Clear();
            else foreach (var f in fresh) _setAt[f] = now;
        }
        _before = all;
        _beforeGame = game;
    }

    private static bool Fresh((int, int) flag) =>
        _setAt.TryGetValue(flag, out float at) && Time.realtimeSinceStartup - at < FreshSeconds;

    private static bool _newGame;

    private static void Poll(float now)
    {
        int game = Game;
        if (game == 0) return;
        string room = Room(game);
        var set = Flags(game);
        if (room == null || set == null) return;
        var book = Load(game);

        NoteFresh(game, now);
        string key = game + ":" + room;
        if (key != _room)
        {
            _room = key;
            _placePending = key;
            _controlSince = -1f;
            Plugin.Logger.LogInfo($"[Scenes] room {key}");
        }

        // Once per new game: the flags stay that way for its whole first scene.
        bool begun = !book.Starts.Any(s => s.On.All(set) && !s.Off.Any(set));
        if (begun) _newGame = false;
        else if (!_newGame && book.Starts.Any(s => Matches(s, room, set)))
        {
            _newGame = true;
            if (Told.RemoveWhere(t => t.StartsWith(game + ":", StringComparison.Ordinal)) > 0) Save();
            Plugin.Logger.LogInfo("[Scenes] a new game: everything may be described again.");
        }

        foreach (var scene in book.Scenes)
        {
            if (Told.Contains(scene.Id) || !Matches(scene, room, set, true)) continue;
            Tell(scene.Id);
            _placePending = null;                        // the scene says what the place looks like now
            if (Scenes.Value) Describe(scene.Text);
            break;
        }

        // The name of the room comes first, and a scene on the way in is not talked over.
        if (_placePending != key) return;
        if (!ControlCue.HasControl) { _controlSince = -1f; return; }
        if (_controlSince < 0f) _controlSince = now;
        if (now - _controlSince < PlaceDelay) return;
        _placePending = null;
        var place = Place(book, room, set);
        if (place == null || Told.Contains(place.Id)) return;
        Tell(place.Id);
        if (Places.Value) Describe(place.Text);
    }

    // ── moments inside a scene ──────────────────────────────────────────────

    private const int BeatReach = 120;                   // a script that jumped further took another turn
    private static float _nextBeat;
    private static readonly List<(int Event, int Step)> _running = new();

    private static void Beats(float now)
    {
        if (now < _nextBeat) return;
        _nextBeat = now + 0.1f;
        int game = Game;
        if (game == 0 || _room == null || !_room.StartsWith(game + ":", StringComparison.Ordinal)) return;
        var beats = Load(game).Beats;
        if (beats.Count == 0) return;
        _running.Clear();
        if (game == 1) Gsd1Script.Running(_running); else NavProbe.RunningEvents(_running);
        if (_running.Count == 0) return;
        string room = Room(game);
        foreach (var (no, step) in _running)
        {
            if (!beats.TryGetValue((room, no), out var list)) continue;
            // Whoever presses through quickly hears the latest moment, not a queue of old ones.
            Entry latest = null;
            foreach (var beat in list)
                if (beat.Step <= step && step < beat.Step + BeatReach && !Told.Contains(beat.Id)) { if (latest != null) Tell(latest.Id); latest = beat; }
            if (latest == null) continue;
            Tell(latest.Id);
            if (Scenes.Value) Describe(latest.Text);
        }
    }

    private static void Describe(string text) => Protect(text, false);

    /// <summary>The room's own line before the whole area's; the more flags it asks for, the better it fits.</summary>
    private static Entry Place(Book book, string room, Func<(int Byte, int Bit), bool> set) =>
        book.Places.Where(p => Matches(p, room, set))
            .OrderByDescending(p => p.Where == room).ThenByDescending(p => p.On.Length + p.Off.Length).FirstOrDefault();

    private static bool Matches(Entry e, string room, Func<(int Byte, int Bit), bool> set, bool starting = false) =>
        (e.Where == room || e.Where == room.Split('.')[0])
        && e.On.All(set) && !e.Off.Any(f => set(f) && !(starting && Fresh(f)));

    // ── people ──────────────────────────────────────────────────────────────

    public static void NoteWindow(UIMessageWindow window) => _window = window;

    /// <summary>A line with a speaker is about to be read. True when a description went
    /// before it, so the line must queue.</summary>
    public static bool BeforeLine(string speaker)
    {
        if (_broken || string.IsNullOrEmpty(speaker)) return false;
        try
        {
            string face = Portrait(out int game);
            if (face == null) return false;
            var faces = Load(game).Faces;
            // An expression ("080_01") has its own line, or shares the plain portrait's.
            if (!faces.ContainsKey(face)) face = face.Split('_')[0];
            if (!faces.TryGetValue(face, out var looks)) return false;
            _lastFace = game + ":" + face;
            string id = $"{game}:face:{face}";
            if (!People.Value || Told.Contains(id)) return false;
            Tell(id);
            Protect($"{speaker.Trim()}: {looks}", !Guarded);
            return true;
        }
        catch (Exception e) { Fail(e); return false; }
    }

    /// <summary>The number of the portrait shown, from its picture's name:
    /// "fp_gsd1_105" in Suikoden I, "fp_080" or "fp_080_01" in Suikoden II.</summary>
    private static string Portrait(out int game)
    {
        game = 0;
        var box = _window?.messageWindow;
        if (box == null) return null;
        foreach (var image in new[] { box.faceImage, box.faceImageClassic })
        {
            if (image == null || !image.isActiveAndEnabled) continue;
            string name = image.sprite?.name;
            if (name == null || !name.StartsWith("fp_", StringComparison.Ordinal)) continue;
            bool first = name.StartsWith("fp_gsd1_", StringComparison.Ordinal);
            game = first ? 1 : 2;
            name = name.Substring(first ? 8 : 3);
            int end = 0;
            while (end < name.Length && (char.IsDigit(name[end]) || name[end] == '_')) end++;
            name = name.Substring(0, end).TrimEnd('_');
            return name.Length >= 3 ? name : null;
        }
        return null;
    }

    // ── a description is not cut off by what follows by itself ─────────────

    private static float _guardUntil = -1f;

    /// <summary>A description is probably still being read, so lines queue behind it.</summary>
    public static bool Guarded => Time.realtimeSinceStartup < _guardUntil;

    private static void Protect(string text, bool interrupt)
    {
        float now = Time.realtimeSinceStartup;
        Speech.SpeakAsIs(text, interrupt);
        _guardUntil = Math.Max(now, interrupt ? now : _guardUntil) + 0.5f + text.Length / (float)CharsPerSecond;
    }

    /// <summary>Any press ends the protection: whoever moves on wants to hear what comes next.</summary>
    private static void Guard()
    {
        if (!Guarded) return;
        var kb = Keyboard.current;
        var pad = Gamepad.current;
        if (kb != null && kb.anyKey.wasPressedThisFrame ||
            pad != null && (pad.buttonSouth.wasPressedThisFrame || pad.buttonEast.wasPressedThisFrame ||
                            pad.buttonWest.wasPressedThisFrame || pad.buttonNorth.wasPressedThisFrame ||
                            pad.startButton.wasPressedThisFrame))
            _guardUntil = -1f;
    }

    // ── F9, R, F10 ─────────────────────────────────────────────────────────────

    private static void Keys()
    {
        var kb = Keyboard.current;
        if (kb == null || Gsd1TextInput.IsOpen) return;
        if (HotKey.Pressed(kb, Key.F10))
        {
            bool on = !(Scenes.Value || Places.Value || People.Value || MovieNarrator.Movies.Value);
            Scenes.Value = Places.Value = People.Value = MovieNarrator.Movies.Value = on;    // saved to the settings file
            Speech.SpeakAsIs(on ? "Descriptions on" : "Descriptions off", true);
        }
        if (HotKey.Pressed(kb, Key.R)) Speech.SpeakAsIs(LastSpeaker(), true);
        if (HotKey.Pressed(kb, Key.F9)) Speech.SpeakAsIs(Surroundings(), true);
    }

    private static string LastSpeaker()
    {
        if (_lastFace == null) return "Nobody with a portrait has spoken yet";
        return Load(_lastFace[0] - '0').Faces.TryGetValue(_lastFace.Substring(2), out var looks) ? looks : "No description";
    }

    private static string Surroundings()
    {
        int game = Game;
        string room = game == 0 ? null : Room(game);
        var set = game == 0 ? null : Flags(game);
        if (room == null || set == null) return "No description here";
        var book = Load(game);
        var now = book.Scenes.LastOrDefault(s => Matches(s, room, set)) ?? Place(book, room, set);
        return now?.Text ?? "No description here";
    }

    // ── what was told ───────────────────────────────────────────────────────

    private static string SeenPath => Path.Combine(BepInEx.Paths.ConfigPath, "SuikodenAccess.seen.txt");

    private static HashSet<string> Told
    {
        get
        {
            if (_told != null) return _told;
            _told = new HashSet<string>(StringComparer.Ordinal);
            try { if (File.Exists(SeenPath)) _told.UnionWith(File.ReadAllLines(SeenPath)); }
            catch (Exception e) { Plugin.Logger.LogWarning($"[Scenes] {SeenPath}: {e.Message}"); }
            return _told;
        }
    }

    private static void Tell(string id)
    {
        if (!Told.Add(id)) return;
        Plugin.Logger.LogInfo($"[Scenes] {id}");
        Save();
    }

    private static void Save()
    {
        try { File.WriteAllLines(SeenPath, Told.OrderBy(t => t, StringComparer.Ordinal)); }
        catch (Exception e) { Plugin.Logger.LogWarning($"[Scenes] not saved: {e.Message}"); }
    }

    // ── the tables ──────────────────────────────────────────────────────────

    private static Book Load(int game)
    {
        if (_books[game] != null) return _books[game];
        var book = _books[game] = new Book();
        string table = $"suikoden{game}_scenes.txt";
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(table);
        if (stream == null) { Plugin.Logger.LogWarning($"[Scenes] {table} missing."); return book; }
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is string line)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            int space = line.IndexOf(' '), eq = line.IndexOf('=');
            string kind = line.Substring(0, space);
            string head = (eq < 0 ? line.Substring(space) : line.Substring(space, eq - space)).Trim();
            string text = eq < 0 ? null : line.Substring(eq + 1).Trim();
            if (kind == "face") { book.Faces[head] = text; continue; }
            var part = head.Split(';');
            if (kind == "beat")
            {
                var beat = new Entry { Id = $"{game}:beat:{string.Join(";", part.Select(p => p.Trim()))}", Where = part[0].Trim(), Text = text, Event = int.Parse(part[1]), Step = int.Parse(part[2]) };
                if (!book.Beats.TryGetValue((beat.Where, beat.Event), out var list)) book.Beats[(beat.Where, beat.Event)] = list = new();
                list.Add(beat);
                continue;
            }
            var entry = new Entry
            {
                // The words are not part of the name, so correcting them tells nothing twice.
                Id = $"{game}:{kind}:{string.Join(";", part.Select(p => p.Trim()))}",
                Where = part[0].Trim(), Text = text,
                On = Parse(part.Length > 1 ? part[1] : ""), Off = Parse(part.Length > 2 ? part[2] : ""),
            };
            (kind == "scene" ? book.Scenes : kind == "start" ? book.Starts : book.Places).Add(entry);
        }
        Plugin.Logger.LogInfo($"[Scenes] {table}: {book.Scenes.Count} scenes, {book.Beats.Sum(b => b.Value.Count)} moments in them, {book.Places.Count} places, {book.Faces.Count} people.");
        return book;
    }

    private static (int, int)[] Parse(string flags) =>
        flags.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(f => f.Split('.'))
             .Select(p => (int.Parse(p[0]), int.Parse(p[1]))).ToArray();
}
