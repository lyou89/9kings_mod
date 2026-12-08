using GameplayInterface;
using Core.Entities;
using HarmonyLib;

namespace NineKings
{
    internal static class EntityMoveSpeedPatch
    {
        [HarmonyPatch(typeof(Entity), "GetMoveSpeed")]
        private static class MoveSpeed
        {
            private static void Postfix(Entity __instance, ref double __result)
            {
                if (__instance == null)
                    return;
                if (__instance is Troop troop)
                {
                    __result = __result > 5.0 ? 5.0 : __result;
                }
            }
        }
    }
}
