using System;
using System.Collections.Generic;
using IGeneric = Il2CppSystem.Collections.Generic;
using BepInEx.Configuration;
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
        private const string AllKingsSection = "AllKingsPolicies";
        private const string SpecialSection = "SpecialPolicies";

        private static List<string> _goodAllKingsPolicies = new List<string>();
        private static List<string> _goodKingOrSpecialPolicies = new List<string>();
        private static readonly Dictionary<string, ConfigEntry<bool>> _allKingsSelections = new Dictionary<string, ConfigEntry<bool>>(StringComparer.Ordinal);
        private static readonly Dictionary<string, ConfigEntry<bool>> _specialSelections = new Dictionary<string, ConfigEntry<bool>>(StringComparer.Ordinal);
        private static bool _policyConfigReady;

        internal static void BindPolicyOptions(Policy[] policies)
        {
            if (_policyConfigReady || policies == null || policies.Length == 0 || NineKingsPlugin.Settings == null)
                return;

            var allKings = new List<string>();
            var specials = new List<string>();
            var seenAllKings = new HashSet<string>(StringComparer.Ordinal);
            var seenSpecials = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < policies.Length; i++)
            {
                Policy policy = policies[i];
                if (policy == null)
                    continue;

                string name = ClassName(policy);
                if (name.Length == 0)
                    continue;

                if (policy.Owner == CardOwnership.All_Kings)
                {
                    if (seenAllKings.Add(name))
                        allKings.Add(name);
                }
                else if (policy.Owner == CardOwnership.JackOfChaos || policy.Owner == CardOwnership.JackOfRainbow)
                {
                    if (seenSpecials.Add(name))
                        specials.Add(name);
                }
            }

            if (allKings.Count == 0 && specials.Count == 0)
                return;

            BindSection(
                AllKingsSection,
                allKings,
                _allKingsSelections,
                "All Kings policy. Turn on any number of these. Leave them all off to select none.");
            BindSection(
                SpecialSection,
                specials,
                _specialSelections,
                "Jack of Chaos or Jack of Rainbow policy. Turn on any number of these. Leave them all off to select none.");
            _policyConfigReady = true;
            RefreshGoodPolicies();
            NineKingsPlugin.LogSource?.LogInfo(
                $"Registered {allKings.Count} All Kings policies in {AllKingsSection} and {specials.Count} special policies in {SpecialSection}. {_goodAllKingsPolicies.Count} all-kings and {_goodKingOrSpecialPolicies.Count} special policies are selected.");
        }

        private static void BindSection(string section, List<string> names, Dictionary<string, ConfigEntry<bool>> selections, string description)
        {
            names.Sort(StringComparer.Ordinal);
            for (int i = 0; i < names.Count; i++)
            {
                string name = names[i];
                ConfigEntry<bool> entry = NineKingsPlugin.Settings.Bind(section, name, false, description);
                entry.SettingChanged += OnPolicySelectionChanged;
                selections[name] = entry;
            }
        }

        private static void OnPolicySelectionChanged(object sender, EventArgs args)
        {
            RefreshGoodPolicies();
        }

        private static void RefreshGoodPolicies()
        {
            _goodAllKingsPolicies = SelectedNames(_allKingsSelections);
            _goodKingOrSpecialPolicies = SelectedNames(_specialSelections);
        }

        private static List<string> SelectedNames(Dictionary<string, ConfigEntry<bool>> selections)
        {
            var selected = new List<string>();
            foreach (KeyValuePair<string, ConfigEntry<bool>> pair in selections)
            {
                if (pair.Value.Value)
                    selected.Add(pair.Key);
            }

            selected.Sort(StringComparer.Ordinal);
            return selected;
        }

        internal static string ClassName(Policy policy)
        {
            if (policy == null)
                return "NullPolicy";

            IntPtr klass = IL2CPP.il2cpp_object_get_class(policy.Pointer);
            string name = IL2CPP.il2cpp_class_get_name_(klass);
            return string.IsNullOrEmpty(name) ? "Policy" : name;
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
