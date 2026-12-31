using System.Collections.Generic;
using System.Linq;

namespace SuikodenAccess;

/// <summary>Tells two or three exits to the same place apart by where they are:
/// "west exit to ..." and "east exit to ..." instead of 1 and 2.</summary>
internal static class Sides
{
    private const int Apart = 3;                         // tiles; closer than this a side means little

    /// <summary>One word per place, in the order given, or null when sides do not
    /// tell them apart. X grows to the east and Y to the south.</summary>
    public static string[] Words(IReadOnlyList<(int X, int Y)> at)
    {
        if (at.Count is < 2 or > 3) return null;
        int wide = at.Max(p => p.X) - at.Min(p => p.X), tall = at.Max(p => p.Y) - at.Min(p => p.Y);
        bool across = wide >= tall;
        var order = Enumerable.Range(0, at.Count).OrderBy(i => across ? at[i].X : at[i].Y).ToList();
        for (int i = 1; i < order.Count; i++)
        {
            var (a, b) = (at[order[i - 1]], at[order[i]]);
            if ((across ? b.X - a.X : b.Y - a.Y) < Apart) return null;
        }
        var words = new string[at.Count];
        for (int i = 0; i < order.Count; i++)
            words[order[i]] = i == 0 ? (across ? "west" : "north")
                            : i == order.Count - 1 ? (across ? "east" : "south") : "middle";
        return words;
    }
}
