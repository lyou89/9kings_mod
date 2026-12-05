using System;
using System.Collections.Generic;
using Core.Entities;
using HarmonyLib;
using Il2CppInterop.Runtime;

namespace NineKings
{
    internal static class DamageLedger
    {
        private const string None = "(none)";

        private static readonly object Gate = new object();
        private static readonly object NameGate = new object();
        private static readonly Dictionary<IntPtr, Stack<double>> Pending = new Dictionary<IntPtr, Stack<double>>();
        private static readonly Stack<Stack<double>> Spare = new Stack<Stack<double>>();
        private static readonly Dictionary<Key, double> Sums = new Dictionary<Key, double>();
        private static readonly Dictionary<IntPtr, string> ClassLabels = new Dictionary<IntPtr, string>();

        internal static void Clear()
        {
            TroopPanel.ClearLabels();
            lock (Gate)
            {
                foreach (Stack<double> stack in Pending.Values)
                {
                    stack.Clear();
                    Spare.Push(stack);
                }

                Pending.Clear();
                Sums.Clear();
            }
        }

        internal static void Copy(List<Cell> allies, List<Cell> enemies)
        {
            allies.Clear();
            enemies.Clear();
            lock (Gate)
            {
                foreach (KeyValuePair<Key, double> pair in Sums)
                {
                    Cell cell = new Cell(pair.Key.Receiver, pair.Key.Author, pair.Value);
                    if (pair.Key.ReceiverIsEnemy)
                        enemies.Add(cell);
                    else
                        allies.Add(cell);
                }
            }
        }

        private static void Push(IntPtr pointer, double hp)
        {
            lock (Gate)
            {
                if (!Pending.TryGetValue(pointer, out Stack<double> stack))
                {
                    stack = Spare.Count > 0 ? Spare.Pop() : new Stack<double>(8);
                    Pending.Add(pointer, stack);
                }

                stack.Push(hp);
            }
        }

        private static bool TryPop(IntPtr pointer, out double hp)
        {
            lock (Gate)
            {
                hp = 0d;
                if (!Pending.TryGetValue(pointer, out Stack<double> stack) || stack.Count == 0)
                    return false;

                hp = stack.Pop();
                if (stack.Count == 0)
                {
                    Pending.Remove(pointer);
                    stack.Clear();
                    Spare.Push(stack);
                }

                return true;
            }
        }

        private static void Add(bool receiverIsEnemy, string receiver, string author, double removed)
        {
            var key = new Key(receiverIsEnemy, receiver, author);
            lock (Gate)
            {
                Sums.TryGetValue(key, out double total);
                Sums[key] = total + removed;
            }
        }

        private static double ReadHp(Entity entity)
        {
            try
            {
                return entity.CurrentHP;
            }
            catch (Exception)
            {
                return double.NaN;
            }
        }

        private static bool TrySide(Entity entity, out bool isEnemy)
        {
            isEnemy = false;
            try
            {
                isEnemy = entity.IsEnemy;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static string LabelOf(Entity entity)
        {
            IntPtr pointer = entity.Pointer;
            if (TroopPanel.TryCachedLabel(pointer, out string known))
                return known;

            IntPtr klass = IntPtr.Zero;
            try
            {
                klass = IL2CPP.il2cpp_object_get_class(pointer);
            }
            catch (Exception)
            {
            }

            if (klass != IntPtr.Zero)
            {
                lock (NameGate)
                {
                    if (ClassLabels.TryGetValue(klass, out string cached))
                        return cached;
                }
            }

            string built = BuildLabel(entity);
            if (klass != IntPtr.Zero)
            {
                lock (NameGate)
                    ClassLabels[klass] = built;
            }

            return built;
        }

        private static string BuildLabel(Entity entity)
        {
            try
            {
                Troop troop = entity.TryCast<Troop>();
                if (troop != null)
                    return TroopPanel.TroopLabel(troop);
            }
            catch (Exception)
            {
            }

            try
            {
                IntPtr klass = IL2CPP.il2cpp_object_get_class(entity.Pointer);
                string name = IL2CPP.il2cpp_class_get_name_(klass);
                if (!string.IsNullOrEmpty(name))
                    return name;
            }
            catch (Exception)
            {
            }

            return "Entity";
        }

        [HarmonyPatch(typeof(Entity), nameof(Entity.Damage))]
        private static class Patch
        {
            private static void Prefix(Entity __instance)
            {
                if (__instance == null)
                    return;
                Push(__instance.Pointer, ReadHp(__instance));
            }

            private static void Postfix(Entity __instance, Entity author)
            {
                if (__instance == null || !TryPop(__instance.Pointer, out double before) || double.IsNaN(before))
                    return;

                double after = ReadHp(__instance);
                if (double.IsNaN(after))
                    return;

                double removed = before - after;
                if (removed <= 0d || !TrySide(__instance, out bool receiverIsEnemy))
                    return;

                if (author != null)
                {
                    if (!TrySide(author, out bool authorIsEnemy) || authorIsEnemy == receiverIsEnemy)
                        return;
                }

                Add(receiverIsEnemy, LabelOf(__instance), author == null ? None : LabelOf(author), removed);
            }
        }

        private readonly struct Key : IEquatable<Key>
        {
            internal readonly bool ReceiverIsEnemy;
            internal readonly string Receiver;
            internal readonly string Author;

            internal Key(bool receiverIsEnemy, string receiver, string author)
            {
                ReceiverIsEnemy = receiverIsEnemy;
                Receiver = receiver ?? "";
                Author = author ?? "";
            }

            public bool Equals(Key other)
            {
                return ReceiverIsEnemy == other.ReceiverIsEnemy
                    && string.Equals(Receiver, other.Receiver, StringComparison.Ordinal)
                    && string.Equals(Author, other.Author, StringComparison.Ordinal);
            }

            public override bool Equals(object obj)
            {
                return obj is Key other && Equals(other);
            }

            public override int GetHashCode()
            {
                return HashCode.Combine(ReceiverIsEnemy, Receiver, Author);
            }
        }

        internal readonly struct Cell
        {
            internal readonly string Receiver;
            internal readonly string Author;
            internal readonly double Amount;

            internal Cell(string receiver, string author, double amount)
            {
                Receiver = receiver;
                Author = author;
                Amount = amount;
            }
        }
    }
}
