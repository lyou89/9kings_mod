using KingManagement;
using Experience;
using HarmonyLib;
using System;

namespace NineKings
{
    internal static class KingXP
    {
        [HarmonyPatch(typeof(KingSettings), "GetLevel")]
        private static class KingTotalXP
        {
            private static void Postfix(KingSettings __instance, ref ExperienceLevelResult __result)
            {
                int totalXP = __instance.TotalXP;
                int level = __result.Level;
                float progress = __result.LevelProgress;
                NineKingsPlugin.LogSource?.LogInfo($"King {__instance.King} - TotalXP {totalXP} - Level {level} - Progress {progress}");
                // print the __instance address as hexadecimal to the log
                IntPtr instanceAddress = __instance.Pointer;
                NineKingsPlugin.LogSource?.LogInfo($"KingSettings instance address: {instanceAddress:X}");
            }
        }
    }
}
