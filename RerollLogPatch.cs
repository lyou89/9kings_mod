using System;
using System.Collections.Generic;
using System.Reflection;
using Core;
using GameplayInterface;
using HarmonyLib;
using MultiplayerHubInterface;
using MultiplayerSystems;

namespace NineKings
{
    internal static class RerollLogPatch
    {
        private static readonly (Type Type, string Name)[] Targets =
        {
            (typeof(GameplayUI_PolicyView), "Reroll"),
            (typeof(GameplayUI_ShopView), "Reroll"),
            (typeof(GameplayUI_MerchantView), "RerollBtn_Click"),
            (typeof(GameplayUI_MerchantView), "StoreRerollBtn_Click"),
            (typeof(GameplayUI_DiplomatView.Screen02), "Reroll"),
            (typeof(GameplayUI_ProphetView.Screen02), "RerollBtn_Click"),
            (typeof(GameplayUI_PlacingView), "RerollKing"),
            (typeof(GameplayUI_PlacingView), "KingFaceRerollBtn_Click"),
            (typeof(MultiplayerMissionUI), "RerollButton_Click"),
            (typeof(MultiplayerManager), "RerollMissionWithId"),
        };

        [HarmonyPatch]
        private static class Patch
        {
            private static IEnumerable<MethodBase> TargetMethods()
            {
                foreach ((Type type, string name) in Targets)
                {
                    MethodInfo method = AccessTools.Method(type, name);
                    if (method == null)
                    {
                        NineKingsPlugin.LogSource.LogWarning("Reroll log skipped " + type.FullName + "." + name + " because it was not found.");
                        continue;
                    }

                    yield return method;
                }
            }

            private static void Postfix(MethodBase __originalMethod)
            {
                NineKingsPlugin.LogSource.LogInfo("Reroll " + ClassName(__originalMethod.DeclaringType) + "." + __originalMethod.Name);
            }
        }

        private static string ClassName(Type type)
        {
            if (type == null)
                return "unknown";
            if (type.IsNested && type.DeclaringType != null)
                return ClassName(type.DeclaringType) + "." + type.Name;
            if (string.IsNullOrEmpty(type.Namespace))
                return type.Name;
            return type.Namespace + "." + type.Name;
        }
    }
}
