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

        Speech.Initialize();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Speech.Shutdown();

        PatchAllTolerantly(new Harmony(PluginInfo.GUID));

        Logger.LogInfo($"{PluginInfo.Name} v{PluginInfo.Version} loaded. Speech backend: {Speech.BackendName}");
        Speech.Speak($"{PluginInfo.Name} loaded");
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
