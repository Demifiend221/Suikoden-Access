using System;
using System.Collections.Generic;

namespace SuikodenAccess;

internal enum DirectionStyle { Compass, Screen, Clock }

/// <summary>How a direction is said, the same everywhere. X grows to the east, Y to the south.</summary>
internal static class Directions
{
    public static DirectionStyle Style;

    /// <summary>The way from here to there: "4 north, 2 east", "4 up, 2 right" or "1 o'clock, 4 steps".</summary>
    public static string Offset(int dx, int dy, string here = "here")
    {
        if (dx == 0 && dy == 0) return here;
        if (Style == DirectionStyle.Clock)
        {
            int hour = (int)Math.Round(Math.Atan2(dx, -dy) / (Math.PI / 6));
            int steps = Math.Max(Math.Abs(dx), Math.Abs(dy));
            return $"{(hour <= 0 ? hour + 12 : hour)} o'clock, {steps} {(steps == 1 ? "step" : "steps")}";
        }
        var parts = new List<string>();
        if (dy != 0) parts.Add($"{Math.Abs(dy)} {Word(dy < 0 ? "north" : "south")}");
        if (dx != 0) parts.Add($"{Math.Abs(dx)} {Word(dx < 0 ? "west" : "east")}");
        return string.Join(", ", parts);
    }

    /// <summary>One compass word in the chosen style. Steps of a route stay words on the clock too.</summary>
    public static string Word(string compass) => Style != DirectionStyle.Screen ? compass : compass switch
    {
        "north" => "up", "south" => "down", "west" => "left", "east" => "right",
        "northeast" => "up right", "southeast" => "down right", "southwest" => "down left", "northwest" => "up left",
        _ => compass,
    };
}
