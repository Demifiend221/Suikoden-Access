// Entry point. Based on Suikoden Access by Artemis626 (MIT, see LICENSE-Suikoden-Access.txt).
using System;
using System.Reflection;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace SuikodenAccess;

internal static class PluginInfo
{
    // Permanent identity: BepInEx names the config file after it. Deliberately not
    // the original mod's id, so the two are never mistaken for each other.
    public const string GUID = "suikoden.accessibility.prism";
    public const string Name = "Suikoden Accessibility";
    public const string Version = "0.1.0";
}

[BepInEx.BepInPlugin(PluginInfo.GUID, PluginInfo.Name, PluginInfo.Version)]
public class Plugin : BasePlugin
{
    internal static ManualLogSource Logger { get; private set; }

    public override void Load()
    {
        Logger = Log;

        Speech.LogSpeech = Config.Bind("Speech", "LogSpeech", true,
            "Write every spoken line to BepInEx/LogOutput.log. Useful for bug reports.").Value;
        Speech.DuplicateWindowMs = Config.Bind("Speech", "DuplicateWindowMs", 100,
            "Drop an identical line repeated within this many milliseconds. 0 turns this off.").Value;

        Speech.Short = Config.Bind("Speech", "Short", false,
            "Say less: leave out list positions such as 3 of 12, and the explanation of each menu entry. F2 still reads a whole page.").Value;
        Directions.Style = Config.Bind("Speech", "Directions", DirectionStyle.Compass,
            "How directions are given. Compass: 4 north, 2 east. Screen: 4 up, 2 right. Clock: 1 o'clock, 4 steps.").Value;
        string keys = HotKey.Bind(Config);

        Gsd1Path.AutoWalkEnabled = Config.Bind("Navigation", "AutoWalk", true,
            "Allow G to walk to the selected target.").Value;
        Gsd1Place.AnnounceRooms = Config.Bind("Navigation", "AnnounceRooms", true,
            "Say where you are each time you enter a room, change floors or go outside. " +
            "When off, only a new town or dungeon is announced.").Value;

        ControlCue.Enabled = Config.Bind("Sounds", "ControlReturned", true,
            "Play a short chime when dialogue or a cutscene ends and you can move again.").Value;
        Sounds.Volume = Math.Clamp(Config.Bind("Sounds", "Volume", 35,
            "Volume of the mod's own sounds, 0 to 100.").Value, 0, 100) / 100.0;
        Explore.On = Config.Bind("Sounds", "Exploration", true,
            "Sounds for exploring on foot. F3 switches this in the game.");
        Explore.Walls = Config.Bind("Sounds", "WallBump", true, "Play a knock when you walk against a wall.");
        Explore.Nearby = Config.Bind("Sounds", "Nearby", true,
            "Play a sound when a person, thing or exit is near, and when you face one closely enough to use it.");

        Guide.TourAllowed = Config.Bind("Navigation", "ExploreMap", false,
            "Allow E to walk to every person and thing on the map, one after the other. " +
            "It stops with E or any movement key, and waits 3 seconds at each so you can press confirm.");

        SceneNarrator.Scenes = Config.Bind("Descriptions", "Scenes", true,
            "Describe what story scenes look like as they begin. F10 switches all descriptions in the game.");
        SceneNarrator.Places = Config.Bind("Descriptions", "Places", true,
            "Describe a place on your first visit. F9 repeats it.");
        SceneNarrator.People = Config.Bind("Descriptions", "People", true,
            "Describe people before their first line. R repeats the last speaker's looks.");

        MovieNarrator.Movies = Config.Bind("Descriptions", "Movies", true,
            "Describe the opening movies while they play.");

        Speech.Initialize();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { Sounds.Close(); Speech.Shutdown(); };

        PatchAllTolerantly(new Harmony(PluginInfo.GUID));

        Logger.LogInfo($"{PluginInfo.Name} v{PluginInfo.Version} loaded. Speech backend: {Speech.BackendName}");
        Speech.Speak($"{PluginInfo.Name} loaded");
        if (keys != null)
        {
            Logger.LogWarning($"[Keys] {keys}");
            Speech.Speak($"Settings file, Keys: {keys}", false);
        }
        TitleProbe.Install();
    }

    /// <summary>
    /// Patch one class at a time. Harmony.PatchAll stops at the first bad class,
    /// which would let one broken hook take the whole mod down.
    /// </summary>
    private static void PatchAllTolerantly(Harmony harmony)
    {
        int ok = 0, failed = 0;
        Type[] types;
        try { types = Assembly.GetExecutingAssembly().GetTypes(); }
        catch (ReflectionTypeLoadException e) { types = e.Types; }

        foreach (var type in types)
        {
            if (type == null) continue;
            try
            {
                var applied = harmony.CreateClassProcessor(type).Patch();
                if (applied != null && applied.Count > 0) ok++;
            }
            catch (Exception e)
            {
                failed++;
                Logger.LogError($"Harmony patch class '{type.FullName}' failed and was skipped: {e.Message}");
            }
        }
        Logger.LogInfo($"Harmony: {ok} patch class(es) applied, {failed} skipped.");
    }
}
