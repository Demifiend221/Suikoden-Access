using UnityEngine.InputSystem;

namespace SuikodenAccess;

/// <summary>Shortcuts of one plain key. The games use Shift, Z and Escape as Cancel, Ctrl and C
/// as Triangle, X, Enter and Space as Circle, V as Square, Tab, WASD, the arrows and the numbers,
/// so none of those may be part of a shortcut: a held Shift closes dialogue.</summary>
internal static class HotKey
{
    /// <summary>True once per press. Callers keep the latch, as they do not run on every frame.</summary>
    public static bool Hit(Keyboard kb, Key key, ref bool was)
    {
        bool now = kb[key].isPressed, hit = now && !was;
        was = now;
        return hit;
    }
}
