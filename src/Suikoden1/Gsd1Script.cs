extern alias g1;
using System.Collections.Generic;

namespace SuikodenAccess;

/// <summary>The event script Suikoden I is running: which event of the room, and the place of
/// the command it is at. Used to tell the moments inside a scene.</summary>
internal static class Gsd1Script
{
    internal static void Running(List<(int Event, int Step)> into)
    {
        if (ControlCue.HasControl) return;               // the last script stays behind when it ends
        var script = g1::Village_c.event_c;
        if (script?.eventComTMP != null) into.Add((script.eventNo, script.eventComTMPindex));
    }
}
