using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using BepInEx.Configuration;
using CriWare;
using CriWare.CriMana;
using UnityEngine;

namespace SuikodenAccess;

/// <summary>
/// Describes the movies of both games while they play, the openings and those in the story. The words and their times are in
/// movies.txt; the film is recognised by its number of pictures, and its own picture
/// counter keeps the descriptions in step with it. Lines queue, nothing is cut off.
/// </summary>
internal static class MovieNarrator
{
    public static ConfigEntry<bool> Movies;

    private const float PollSeconds = 0.1f, SearchSeconds = 0.5f;
    private const double LateSeconds = 5;                // joining a film half way: what is long past stays unsaid

    private static readonly Dictionary<uint, List<(double At, string Text)>> _films = new();
    private static readonly HashSet<uint> _once = new(), _told = new();   // rune spells: described the first time only
    private static bool _loaded, _broken, _silent;
    private static float _nextPoll, _nextSearch, _talkingUntil;
    private static SoundManager _sound;
    private static uint _film;
    private static int _next;
    private static double _last;

    /// <summary>A film has been running for a while, so it is not just starting.</summary>
    public static bool UnderWay => _film != 0 && _last > 3;

    public static void Tick()
    {
        if (_broken) return;
        float now = Time.realtimeSinceStartup;
        if (now < _nextPoll) return;
        _nextPoll = now + PollSeconds;
        try { Poll(now); }
        catch (Exception e)
        {
            _broken = true;
            Plugin.Logger.LogWarning($"[Movies] descriptions turned off for this session: {e}");
        }
    }

    private static void Poll(float now)
    {
        if (!Position(now, out uint film, out double at))
        {
            // Skipped: the rest of the description would talk into the game.
            if (_film == 0) return;
            if (now < _talkingUntil) Speech.Stop();
            Plugin.Logger.LogInfo($"[Movies] over after {_last:0.0} seconds");
            _film = 0;
            return;
        }
        if (film != _film || at < _last - 1)
        {
            _film = film;
            _next = 0;
            _silent = _once.Contains(film) && !_told.Add(film);
            _talkingUntil = 0;
            Plugin.Logger.LogInfo($"[Movies] film of {film} pictures");
        }
        _last = at;
        if (!_films.TryGetValue(film, out var lines)) return;
        for (; _next < lines.Count && lines[_next].At <= at; _next++)
        {
            if (!Movies.Value || _silent || at - lines[_next].At > LateSeconds) continue;
            string text = lines[_next].Text;
            Speech.SpeakAsIs(text, false);
            _talkingUntil = Math.Max(now, _talkingUntil) + text.Length / 14f;
        }
    }

    private static bool Position(float now, out uint film, out double at)
    {
        film = 0;
        at = 0;
        if (_sound == null)
        {
            if (now < _nextSearch) return false;
            _nextSearch = now + SearchSeconds;
            _sound = UnityEngine.Object.FindObjectOfType<SoundManager>();
            if (_sound == null) return false;
        }
        var movie = _sound.criMovie;
        var player = movie == null ? null : movie.player;
        if (player == null || player.status != Player.Status.Playing || !player.isFrameInfoAvailable) return false;
        var info = player.frameInfo;
        if (info == null || info.framerateN == 0) return false;
        if (!_loaded) Load();
        film = info.totalFramesPerFile;
        at = info.frameNo * (double)info.framerateD / info.framerateN;
        return film != 0;
    }

    private static void Load()
    {
        _loaded = true;
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("movies.txt");
        if (stream == null) { Plugin.Logger.LogWarning("[Movies] movies.txt missing."); return; }
        using var reader = new StreamReader(stream);
        List<(double, string)> lines = null;
        while (reader.ReadLine() is string line)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            if (line.StartsWith("movie ", StringComparison.Ordinal))
            {
                var words = line.Split(' ');
                uint pictures = uint.Parse(words[1]);
                _films[pictures] = lines = new();
                if (words.Length > 2) _once.Add(pictures);
                continue;
            }
            if (line.StartsWith("also ", StringComparison.Ordinal)) { _films[uint.Parse(line.Substring(5))] = lines; continue; }
            int eq = line.IndexOf('=');
            lines?.Add((double.Parse(line.Substring(0, eq).Trim(), CultureInfo.InvariantCulture), line.Substring(eq + 1).Trim()));
        }
    }
}
