using GameplayInterface;
using HarmonyLib;

namespace NineKings
{
    internal static class RerollCostPatch
    {
        [HarmonyPatch(typeof(GameplayUI_PolicyView), "Reroll")]
        private static class Reroll
        {
            private static void Postfix(GameplayUI_PolicyView __instance)
            {
                __instance.m_RerolledTimes = 0;
            }
        }

        [HarmonyPatch(typeof(GameplayUI_PolicyView), "get_NextRollCost")]
        private static class NextRollCost
        {
            private static void Postfix(ref int __result)
            {
                __result = 10;
            }
        }
    }
}
