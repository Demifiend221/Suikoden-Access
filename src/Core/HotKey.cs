using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine.InputSystem;

namespace SuikodenAccess;

/// <summary>
/// The mod's keys. The code names each by its standard key; the [Keys] section of the
/// settings file can put another key in its place.
///
/// A shortcut is always one plain key. The games use Shift, Z and Escape as Cancel, Ctrl and C
/// as Triangle, X, Enter and Space as Circle, V as Square, Tab, WASD, the arrows and the numbers,
/// so none of those may be part of a shortcut: a held Shift closes dialogue.
/// </summary>
internal static class HotKey
{
    private static readonly (Key Standard, string Name, string What)[] All =
    {
        (Key.J, "PreviousTarget", "Previous target."),
        (Key.L, "NextTarget", "Next target."),
        (Key.K, "RepeatTarget", "Tell the current target again."),
        (Key.U, "PreviousKind", "Previous kind of target."),
        (Key.O, "NextKind", "Next kind of target."),
        (Key.P, "Route", "Tell the route to the target."),
        (Key.G, "Walk", "Walk to the target."),
        (Key.Y, "GuidingSound", "Guiding sound to the target on or off."),
        (Key.E, "ExploreMap", "Visit everything on the map, if ExploreMap is allowed under [Navigation]."),
        (Key.I, "Nearby", "What is nearby."),
        (Key.H, "WhereAmI", "Where am I."),
        (Key.T, "NameTarget", "Give the target your own name."),
        (Key.N, "NameRoom", "Name the room you are in. Suikoden I."),
        (Key.M, "MarkSpot", "Mark the spot you stand on as a target. Suikoden I."),
        (Key.R, "LastSpeaker", "What the last speaker looks like."),
        (Key.F2, "Status", "Read the page, the fighters or the armies."),
        (Key.F3, "ExplorationSounds", "Exploration sounds off or on."),
        (Key.F9, "Surroundings", "Describe the surroundings again."),
        (Key.F10, "Descriptions", "All descriptions off or on."),
    };

    private static readonly HashSet<Key> Taken = new()
    {
        Key.LeftShift, Key.RightShift, Key.LeftCtrl, Key.RightCtrl, Key.Escape, Key.Enter, Key.NumpadEnter, Key.Space, Key.Tab,
        Key.X, Key.Z, Key.C, Key.V, Key.W, Key.A, Key.S, Key.D, Key.B, Key.UpArrow, Key.DownArrow, Key.LeftArrow, Key.RightArrow,
        Key.Digit2, Key.Digit4, Key.Digit6, Key.Digit8, Key.Numpad2, Key.Numpad4, Key.Numpad6, Key.Numpad8, Key.Numpad0, Key.Numpad1, Key.Numpad3, Key.Numpad5, Key.Numpad7, Key.Numpad9,
    };

    private static readonly Dictionary<Key, Key> _chosen = new();

    /// <summary>Reads the [Keys] section. Returns what is wrong with it, or null.</summary>
    public static string Bind(ConfigFile config)
    {
        var wrong = new List<string>();
        var used = new Dictionary<Key, string>();
        foreach (var (standard, name, what) in All)
        {
            string text = config.Bind("Keys", name, standard.ToString(),
                what + " One key: a letter, F1 to F12, or a name such as Home, Insert, PageUp, Comma, Period.").Value?.Trim();
            var key = standard;
            if (!Enum.TryParse(text, true, out Key wanted) || !Enum.IsDefined(typeof(Key), wanted) || wanted == Key.None || char.IsDigit(text[0]))
                wrong.Add($"{text} for {name} is not a key");
            else if (Taken.Contains(wanted)) wrong.Add($"{text} for {name} is used by the game");
            else key = wanted;
            if (used.TryGetValue(key, out var other)) wrong.Add($"{key} is set for both {other} and {name}");
            used[key] = name;
            _chosen[standard] = key;
        }
        return wrong.Count == 0 ? null : string.Join(". ", wrong);
    }

    private static Key Of(Key standard) => _chosen.TryGetValue(standard, out var key) ? key : standard;

    public static bool Down(Keyboard kb, Key standard) => kb[Of(standard)].isPressed;

    /// <summary>True in the frame the key goes down. Only for callers that run on every frame.</summary>
    public static bool Pressed(Keyboard kb, Key standard) => kb[Of(standard)].wasPressedThisFrame;

    /// <summary>True once per press. Callers keep the latch, as they do not run on every frame.</summary>
    public static bool Hit(Keyboard kb, Key standard, ref bool was)
    {
        bool now = Down(kb, standard), hit = now && !was;
        was = now;
        return hit;
    }
}
