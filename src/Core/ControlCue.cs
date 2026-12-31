using System;
using UnityEngine;

namespace SuikodenAccess;

/// <summary>
/// Knows whether the player has control, and plays a chime when dialogue or a
/// cutscene gives it back. Suikoden I runs its player-move method only while the
/// player has control, so control has returned once that method runs steadily again.
/// Suikoden II keeps running it during scenes, so there its running scripts are asked
/// as well (NavProbe.SceneRunning).
/// </summary>
internal static class ControlCue
{
    public static bool Enabled = true;

    private const float GapSeconds = 0.3f;       // no player-move for this long = control lost
    private const float SteadySeconds = 0.25f;   // running this long again = control is back

    private const float SceneSeconds = 1.5f;

    private static float _sceneAt = -1f;
    private static bool _live, _dialogue;
    private static float _liveSince, _dialogueAt = -1f;

    /// <summary>The player can walk, and has been able to for a moment.</summary>
    public static bool HasControl => _live && Time.realtimeSinceStartup - _liveSince >= SteadySeconds;

    public static void NoteDialogue()
    {
        _dialogue = true;
        _dialogueAt = Time.realtimeSinceStartup;
    }

    /// <summary>"... has joined your group!" often shows just as control returns, so it
    /// may not push the moment back: that would swallow the chime.</summary>
    public static void NoteHeader() => _dialogue = true;

    public static void Tick()
    {
        float now = Time.realtimeSinceStartup;
        float lastMove = Math.Max(Gsd1Nav.CapturedAt, NavProbe.CapturedAt);
        bool scene = NavProbe.SceneRunning || WindowReader.Active;   // a shop is no control either
        if (scene && _sceneAt < 0f) _sceneAt = now;
        if (!scene && _sceneAt >= 0f)
        {
            // A long scene counts even without a word said. Doors run a short script too.
            if (now - _sceneAt >= SceneSeconds) _dialogue = true;
            _sceneAt = -1f;
        }
        bool live = !scene && lastMove >= 0f && now - lastMove < GapSeconds;
        if (live && !_live) _liveSince = now;
        _live = live;

        // Control must have come back after the last line, not merely exist.
        if (!_dialogue || !HasControl || _liveSince <= _dialogueAt) return;
        _dialogue = false;
        Plugin.Logger.LogInfo("[Control] returned to the player.");
        if (Enabled) Sounds.Play(Cue.ControlBack);
    }
}
