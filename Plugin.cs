using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace NineKings
{
    public static class PluginInfo
    {
        public const string PLUGIN_GUID = "com.lyou89.9kings";
        public const string PLUGIN_NAME = "9 Kings";
        public const string PLUGIN_VERSION = "1.0.0";
    }

    [BepInPlugin(PluginInfo.PLUGIN_GUID, PluginInfo.PLUGIN_NAME, PluginInfo.PLUGIN_VERSION)]
    public sealed class NineKingsPlugin : BasePlugin
    {
        internal static ManualLogSource LogSource { get; private set; }
        internal static ConfigEntry<bool> ShowPanel { get; private set; }
        internal static ConfigEntry<string> RestoreRound { get; private set; }

        public override void Load()
        {
            LogSource = Log;
            ShowPanel = Config.Bind(
                "Battle",
                "ShowPanel",
                true,
                "Show the troop roster inside the game. Left Alt toggles this.");
            RestoreRound = Config.Bind(
                "Save",
                "RestoreRound",
                "",
                "Year number F6 restores, such as 9. Empty restores the newest save_round folder.");

            string pluginDirectory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            PolicyFilter.Load(Path.Combine(pluginDirectory, "GameMod.yaml"));
            new Harmony(PluginInfo.PLUGIN_GUID).PatchAll(typeof(NineKingsPlugin).Assembly);
            DamageLedger.Install();

            AddComponent<TroopPanel>();
            Log.LogInfo($"Plugin {PluginInfo.PLUGIN_GUID} is loaded!");
        }
    }
}
