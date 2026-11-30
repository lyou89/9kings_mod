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
        private static readonly Random Random = new Random();
        private static bool _active;
        private static bool _ready;
        private static bool _applying;
        private static List<string> _allKingsPolicies = new List<string>();
        private static List<string> _highPctNames = new List<string>();
        private static List<string> _goodPolicies = new List<string>();
        private static string[] _order = Array.Empty<string>();
        private static Policy[] _chosen = Array.Empty<Policy>();
        private static Policy[] _highPct = Array.Empty<Policy>();

        internal static void Load(string path)
        {
            _active = false;
            _ready = false;
            _allKingsPolicies = new List<string>();
            _highPctNames = new List<string>();
            _order = Array.Empty<string>();
            _chosen = Array.Empty<Policy>();
            _highPct = Array.Empty<Policy>();

            if (!File.Exists(path))
            {
                NineKingsPlugin.LogSource?.LogInfo($"No policy filter. {path} was not found, so Policy.GetAll and Policy.GetRandom stay on the full list.");
                return;
            }

            string yaml = File.ReadAllText(path);
            List<string> names = ReadList(yaml, "All_Kings_Policies");
            if (names == null || names.Count == 0)
            {
                NineKingsPlugin.LogSource?.LogInfo($"{path} has an empty All_Kings_Policies list. Policy.GetAll and Policy.GetRandom stay on the full list.");
                return;
            }

            _allKingsPolicies = names;
            _highPctNames = ReadList(yaml, "High_Pct_Policies") ?? new List<string>();
            _goodPolicies = ReadList(yaml, "Good_Policies") ?? new List<string>();
            _active = true;
            NineKingsPlugin.LogSource?.LogInfo(
                $"Policy filter loaded {names.Count.ToString()} All_Kings name(s) and {_highPctNames.Count.ToString()} High_Pct name(s) from {path}. GetRandom gives the High_Pct names a 1/5 chance, split evenly.");
        }

        internal static string ClassName(Policy policy)
        {
            if (policy == null)
                return "NullPolicy";

            IntPtr klass = IL2CPP.il2cpp_object_get_class(policy.Pointer);
            string name = IL2CPP.il2cpp_class_get_name_(klass);
            return string.IsNullOrEmpty(name) ? "Policy" : name;
        }

        private static void Apply(ref Il2CppReferenceArray<Policy> policies)
        {
            if (!_active || _applying || policies == null || policies.Count == 0)
                return;

            _applying = true;
            try
            {
                var all = new List<Policy>(policies.Count);
                for (int i = 0; i < policies.Count; i++)
                {
                    Policy policy = policies[i];
                    if (policy != null)
                        all.Add(policy);
                }

                if (all.Count == 0)
                    return;

                if (!_ready)
                    Choose(all);

                var byName = new Dictionary<string, Policy>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < all.Count; i++)
                {
                    string name = ClassName(all[i]);
                    if (!byName.ContainsKey(name))
                        byName.Add(name, all[i]);
                }

                var kept = new List<Policy>(_order.Length);
                for (int i = 0; i < _order.Length; i++)
                {
                    Policy policy;
                    if (byName.TryGetValue(_order[i], out policy))
                        kept.Add(policy);
                }

                _chosen = kept.ToArray();
                _highPct = Resolve(byName, _highPctNames);
                policies = _chosen;
            }
            catch (Exception ex)
            {
                NineKingsPlugin.LogSource?.LogWarning($"Policy filter left GetAll unchanged: {ex.Message}");
            }
            finally
            {
                _applying = false;
            }
        }

        private static void Choose(List<Policy> all)
        {
            var byName = new Dictionary<string, Policy>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < all.Count; i++)
            {
                string name = ClassName(all[i]);
                if (!byName.ContainsKey(name))
                    byName.Add(name, all[i]);
            }

            var order = new List<string>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var missing = new List<string>();
            for (int i = 0; i < _allKingsPolicies.Count; i++)
            {
                string wanted = _allKingsPolicies[i];
                Policy policy;
                if (!byName.TryGetValue(wanted, out policy))
                {
                    if (!used.Contains(wanted))
                        missing.Add(wanted);
                    continue;
                }

                string actual = ClassName(policy);
                if (!used.Add(actual))
                    continue;

                order.Add(actual);
            }

            int namedCount = order.Count;
            for (int i = 0; i < all.Count; i++)
            {
                Policy policy = all[i];
                if (policy.Owner == CardOwnership.All_Kings)
                    continue;

                string actual = ClassName(policy);
                if (!used.Add(actual))
                    continue;

                order.Add(actual);
            }

            _order = order.ToArray();
            _ready = true;

            var text = new StringBuilder();
            text.Append("Policy list is ");
            text.Append(_order.Length.ToString());
            text.Append(" policies (");
            text.Append(namedCount.ToString());
            text.Append(" from All_Kings_Policies, ");
            text.Append((_order.Length - namedCount).ToString());
            text.Append(" from other kings).");
            for (int i = 0; i < _order.Length; i++)
            {
                text.Append('\n');
                text.Append(_order[i]);
            }

            if (missing.Count > 0)
            {
                text.Append("\nNot in the game list: ");
                text.Append(string.Join(", ", missing));
            }

            Policy[] highPct = Resolve(byName, _highPctNames);
            if (_highPctNames.Count > 0)
            {
                text.Append("\nHigh_Pct_Policies: ");
                text.Append(highPct.Length.ToString());
                text.Append(" found");
                var foundNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < highPct.Length; i++)
                    foundNames.Add(ClassName(highPct[i]));

                var missingHigh = new List<string>();
                for (int i = 0; i < _highPctNames.Count; i++)
                {
                    if (!foundNames.Contains(_highPctNames[i]))
                        missingHigh.Add(_highPctNames[i]);
                }

                if (missingHigh.Count > 0)
                {
                    text.Append(". Not in the game list: ");
                    text.Append(string.Join(", ", missingHigh));
                }
            }

            NineKingsPlugin.LogSource?.LogInfo(text.ToString());
        }

        private static void ApplyRandom(ref Policy policy)
        {
            if (!_active || _applying)
                return;

            try
            {
                if (!_ready)
                    Policy.GetAll();

                if (_chosen == null || _chosen.Length == 0)
                    return;

                Policy[] high = _highPct;
                if (high != null && high.Length > 0 && Random.Next(5) == 0)
                {
                    policy = high[Random.Next(high.Length)];
                    return;
                }

                var highNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (high != null)
                {
                    for (int i = 0; i < high.Length; i++)
                        highNames.Add(ClassName(high[i]));
                }

                var pool = new List<Policy>(_chosen.Length);
                for (int i = 0; i < _chosen.Length; i++)
                {
                    if (!highNames.Contains(ClassName(_chosen[i])))
                        pool.Add(_chosen[i]);
                }

                if (pool.Count == 0)
                    pool.AddRange(high ?? Array.Empty<Policy>());
                if (pool.Count == 0)
                    return;

                policy = pool[Random.Next(pool.Count)];
            }
            catch (Exception ex)
            {
                NineKingsPlugin.LogSource?.LogWarning($"Policy filter left GetRandom unchanged: {ex.Message}");
            }
        }

        private static Policy[] Resolve(Dictionary<string, Policy> byName, List<string> names)
        {
            var found = new List<Policy>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < names.Count; i++)
            {
                Policy policy;
                if (!byName.TryGetValue(names[i], out policy))
                    continue;

                string actual = ClassName(policy);
                if (!used.Add(actual))
                    continue;

                found.Add(policy);
            }

            return found.ToArray();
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

        // [HarmonyPatch(typeof(Policy), nameof(Policy.GetAll))]
        // private static class GetAllPatch
        // {
        //     private static void Postfix(ref Il2CppReferenceArray<Policy> __result)
        //     {
        //         Apply(ref __result);
        //     }
        // }

        // [HarmonyPatch(typeof(Policy), nameof(Policy.GetRandom))]
        // private static class GetRandomPatch
        // {
        //     private static void Postfix(ref Policy __result)
        //     {
        //         ApplyRandom(ref __result);
        //     }
        // }

        private static void selectGoodPolicies(ref IGeneric.List<Policy> pool, string poolName)
        {
            if (pool == null)
            {
                NineKingsPlugin.LogSource?.LogInfo($"{poolName} is null");
                return;
            }

            NineKingsPlugin.LogSource?.LogInfo($"{poolName} count: {pool.Count}");
            IGeneric.List<Policy> newPool = new IGeneric.List<Policy>(pool.Count);
            foreach (var policy in pool)
            {
                NineKingsPlugin.LogSource?.LogInfo($"{poolName} Policy: {ClassName(policy)}");
                if (_goodPolicies.Contains(ClassName(policy)))
                {
                    newPool.Add(policy);
                }
            }
            if (newPool.Count == 0)
            {
                NineKingsPlugin.LogSource?.LogInfo($"No good policies found in {poolName}. Keeping original pool.");
            }
            else {
                pool = newPool;
            }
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
