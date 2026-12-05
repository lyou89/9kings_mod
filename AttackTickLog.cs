using System;
using System.Collections.Generic;
using Core.Entities;
using HarmonyLib;

namespace NineKings
{
    internal static class AttackTickLog
    {
        private static readonly Dictionary<IntPtr, Sample> Counts = new Dictionary<IntPtr, Sample>();

        internal static void Clear()
        {
            Counts.Clear();
        }

        internal static bool TryGet(Troop troop, out int count, out double damage)
        {
            count = 0;
            damage = 0d;
            if (troop == null || !Counts.TryGetValue(troop.Pointer, out Sample sample))
                return false;
            count = sample.Count;
            damage = sample.Damage;
            return true;
        }

        [HarmonyPatch(typeof(Entity), nameof(Entity.CalculateAttackDamage))]
        private static class Patch
        {
            private static void Postfix(Entity __instance, int attackCount, Entity.AttackDamage __result)
            {
                if (__instance == null)
                    return;
                Counts[__instance.Pointer] = new Sample(attackCount, __result.Damage);
            }
        }

        private readonly struct Sample
        {
            internal readonly int Count;
            internal readonly double Damage;

            internal Sample(int count, double damage)
            {
                Count = count;
                Damage = damage;
            }
        }
    }
}
