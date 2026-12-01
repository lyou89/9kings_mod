using System;
using System.Collections.Generic;
using IGeneric = Il2CppSystem.Collections.Generic;
using System.IO;
using System.Text;
using Core;
using GameplayInterface;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Policies;

namespace NineKings
{
    internal static class PolicyFilter
    {
        private static List<string> _goodAllKingsPolicies = new List<string>();
        private static List<string> _goodKingOrSpecialPolicies = new List<string>();

        internal static void Load(string path)
        {
            _goodAllKingsPolicies = new List<string>();
            _goodKingOrSpecialPolicies = new List<string>();

            if (!File.Exists(path))
            {
                NineKingsPlugin.LogSource?.LogInfo($"No policy filter. {path} was not found, so Policy.GetAll and Policy.GetRandom stay on the full list.");
                return;
            }

            string yaml = File.ReadAllText(path);
            _goodAllKingsPolicies = ReadList(yaml, "Good_All_Kings_Policies") ?? new List<string>();
            _goodKingOrSpecialPolicies = ReadList(yaml, "Good_Kings_Special_Policies") ?? new List<string>();

            NineKingsPlugin.LogSource?.LogInfo($"Loaded {_goodAllKingsPolicies.Count} good all-kings policies and {_goodKingOrSpecialPolicies.Count} good king/special policies from {path}");
        }

        internal static string ClassName(Policy policy)
        {
            if (policy == null)
                return "NullPolicy";

            IntPtr klass = IL2CPP.il2cpp_object_get_class(policy.Pointer);
            string name = IL2CPP.il2cpp_class_get_name_(klass);
            return string.IsNullOrEmpty(name) ? "Policy" : name;
        }

        private static List<string> ReadList(string yaml, string key)
        {
            string[] lines = yaml.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = StripComment(lines[i]).Trim();
                int colon = trimmed.IndexOf(':');
                if (colon < 0 || trimmed.Substring(0, colon).Trim() != key)
                    continue;

                string rest = trimmed.Substring(colon + 1).Trim();
                if (rest.StartsWith("[", StringComparison.Ordinal) && rest.EndsWith("]", StringComparison.Ordinal))
                    return SplitInline(rest.Substring(1, rest.Length - 2));

                var names = new List<string>();
                for (int j = i + 1; j < lines.Length; j++)
                {
                    string item = StripComment(lines[j]).Trim();
                    if (item.Length == 0)
                        continue;
                    if (!item.StartsWith("-", StringComparison.Ordinal))
                        break;

                    string name = item.Substring(1).Trim().Trim('"', '\'');
                    if (name.Length > 0)
                        names.Add(name);
                }

                return names;
            }

            return null;
        }

        private static List<string> SplitInline(string text)
        {
            var names = new List<string>();
            string[] parts = text.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                string name = parts[i].Trim().Trim('"', '\'');
                if (name.Length > 0)
                    names.Add(name);
            }

            return names;
        }

        private static string StripComment(string line)
        {
            int hash = line.IndexOf('#');
            return hash < 0 ? line : line.Substring(0, hash);
        }

        private static void selectGoodPolicies(ref IGeneric.List<Policy> pool, string poolName)
        {
            if (pool == null)
            {
                NineKingsPlugin.LogSource?.LogInfo($"{poolName} is null");
                return;
            }

            NineKingsPlugin.LogSource?.LogInfo($"{poolName} count: {pool.Count}");

            IGeneric.List<Policy> existingAllKingsPolicies = new IGeneric.List<Policy>();
            IGeneric.List<Policy> existingKingOrSpecialPolicies = new IGeneric.List<Policy>();

            IGeneric.List<Policy> goodKingOrSpecialPool = new IGeneric.List<Policy>();
            IGeneric.List<Policy> goodAllKingsPolicies = new IGeneric.List<Policy>();

            foreach (var policy in pool)
            {
                NineKingsPlugin.LogSource?.LogInfo($"{poolName} Policy: {ClassName(policy)}");

                if (policy == null)
                {
                    continue;
                }

                if (policy.Owner == CardOwnership.All_Kings)
                {
                    existingAllKingsPolicies.Add(policy);
                    if (_goodAllKingsPolicies.Contains(ClassName(policy)))
                    {
                        goodAllKingsPolicies.Add(policy);
                    }
                }
                else
                {
                    existingKingOrSpecialPolicies.Add(policy);
                    if (_goodKingOrSpecialPolicies.Contains(ClassName(policy)))
                    {
                        goodKingOrSpecialPool.Add(policy);
                    }
                }
            }

            if (goodKingOrSpecialPool.Count == 0)
            {
                NineKingsPlugin.LogSource?.LogInfo($"No good king/special policies found in {poolName}. Keeping original pool.");
                goodKingOrSpecialPool = existingKingOrSpecialPolicies;
            }

            if (goodAllKingsPolicies.Count == 0)
            {
                NineKingsPlugin.LogSource?.LogInfo($"No good all-kings policies found in {poolName}. Keeping original pool.");
                goodAllKingsPolicies = existingAllKingsPolicies;
            }

            pool.Clear();
            foreach (var policy in goodAllKingsPolicies)
            {
                pool.Add(policy);
            }
            foreach (var policy in goodKingOrSpecialPool)
            {
                pool.Add(policy);
            }
            NineKingsPlugin.LogSource?.LogInfo($"After filtering, {poolName} count: {pool.Count}");
        }

        [HarmonyPatch(typeof(GameplayUI_PolicyView), "SelectPolicies")]
        private static class KingTotalXP
        {
            private static void Prefix(
                ref int amountToCreate,
                ref IGeneric.List<Policy> primaryPool,
                ref IGeneric.List<Policy> fallbackPool,
                ref IGeneric.List<Policy> forcedKingPool,
                ref IGeneric.List<Policy> rainbowSpecialPool,
                ref IGeneric.List<Policy> chaosSpecialPool,
                ref bool repeatPrimaryPool
            )
            {
                // Log the parameters to the log
                NineKingsPlugin.LogSource?.LogInfo($"SelectPolicies called with amountToCreate: {amountToCreate}repeatPrimaryPool: {repeatPrimaryPool}");

                // Log the primaryPool contents to the log
                selectGoodPolicies(ref primaryPool, "PrimaryPool");

                // Log the fallbackPool contents to the log
                selectGoodPolicies(ref fallbackPool, "FallbackPool");

                // Log the forcedKingPool contents to the log
                selectGoodPolicies(ref forcedKingPool, "ForcedKingPool");

                // Log the rainbowSpecialPool contents to the log
                selectGoodPolicies(ref rainbowSpecialPool, "RainbowSpecialPool");

                // Log the chaosSpecialPool contents to the log
                selectGoodPolicies(ref chaosSpecialPool, "ChaosSpecialPool");

                amountToCreate = 9;
            }
        }
    }
}
