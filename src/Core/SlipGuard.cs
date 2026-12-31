using System.Collections.Generic;

namespace SuikodenAccess;

/// <summary>
/// Notices when the game slides the player around something instead of letting them
/// through. The player keeps moving, so auto-walk never looked stuck and could steer
/// back into the same spot for ever.
/// </summary>
internal sealed class SlipGuard
{
    private const int Limit = 2;
    private readonly Dictionary<(int, int), int> _slips = new();
    private (int X, int Y) _from, _want;
    private bool _set;

    public void Clear() { _slips.Clear(); _set = false; }

    /// <summary>Remember where the player is and which cell they are being steered to.</summary>
    public void Aim(int x, int y, int wantX, int wantY)
    {
        _from = (x, y); _want = (wantX, wantY); _set = true;
    }

    /// <summary>The cell to give up on, if the player was pushed aside there again.</summary>
    public (int X, int Y)? Check(int x, int y)
    {
        if (!_set || (x, y) == _from) return null;
        _set = false;
        if ((x, y) == _want) return null;
        _slips.TryGetValue(_want, out int n);
        _slips[_want] = ++n;
        return n >= Limit ? _want : null;
    }
}
