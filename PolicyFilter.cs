using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Core;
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
        private static string[] _order = Array.Empty<string>();
        private static Policy[] _chosen = Array.Empty<Policy>();

        internal static void Load(string path)
        {
            _active = false;
            _ready = false;
            _allKingsPolicies = new List<string>();
            _order = Array.Empty<string>();
            _chosen = Array.Empty<Policy>();

            if (!File.Exists(path))
            {
                NineKingsPlugin.LogSource?.LogInfo($"No policy filter. {path} was not found, so Policy.GetAll and Policy.GetRandom stay on the full list.");
                return;
            }

            List<string> names = ReadAllKingsPolicies(File.ReadAllText(path));
            if (names == null || names.Count == 0)
            {
                NineKingsPlugin.LogSource?.LogInfo($"{path} has an empty All_Kings_Policies list. Policy.GetAll and Policy.GetRandom stay on the full list.");
                return;
            }

            _allKingsPolicies = names;
            _active = true;
            NineKingsPlugin.LogSource?.LogInfo(
                $"Policy filter loaded {names.Count.ToString()} All_Kings name(s) from {path}. GetAll keeps those, then adds every policy whose king is not All_Kings. GetRandom picks from that list.");
        }

        internal static string ClassName(Policy policy)
        {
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

                policy = _chosen[Random.Next(_chosen.Length)];
            }
            catch (Exception ex)
            {
                NineKingsPlugin.LogSource?.LogWarning($"Policy filter left GetRandom unchanged: {ex.Message}");
            }
        }

        private static List<string> ReadAllKingsPolicies(string yaml)
        {
            string[] lines = yaml.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = StripComment(lines[i]).Trim();
                if (!trimmed.StartsWith("All_Kings_Policies", StringComparison.Ordinal))
                    continue;

                int colon = trimmed.IndexOf(':');
                if (colon < 0 || trimmed.Substring(0, colon).Trim() != "All_Kings_Policies")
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

        [HarmonyPatch(typeof(Policy), nameof(Policy.GetAll))]
        private static class GetAllPatch
        {
            private static void Postfix(ref Il2CppReferenceArray<Policy> __result)
            {
                Apply(ref __result);
            }
        }

        [HarmonyPatch(typeof(Policy), nameof(Policy.GetRandom))]
        private static class GetRandomPatch
        {
            private static void Postfix(ref Policy __result)
            {
                ApplyRandom(ref __result);
            }
        }
    }
}
