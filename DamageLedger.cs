using System;
using System.Collections.Generic;
using Core;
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
        private static readonly Dictionary<IntPtr, Stack<PendingHit>> Pending = new Dictionary<IntPtr, Stack<PendingHit>>();
        private static readonly Stack<Stack<PendingHit>> Spare = new Stack<Stack<PendingHit>>();
        private static readonly Dictionary<Key, double> Sums = new Dictionary<Key, double>();
        private static readonly Dictionary<IntPtr, string> ClassLabels = new Dictionary<IntPtr, string>();
        private static bool _seenEnemies;
        private static bool _frozen;

        internal static void Clear()
        {
            TroopPanel.ClearLabels();
            lock (Gate)
            {
                foreach (Stack<PendingHit> stack in Pending.Values)
                {
                    stack.Clear();
                    Spare.Push(stack);
                }

                Pending.Clear();
                Sums.Clear();
                _seenEnemies = false;
                _frozen = false;
            }
        }

        internal static bool AcceptingUpdates()
        {
            lock (Gate)
            {
                if (_frozen)
                    return false;
                int alive = EnemyCount();
                if (alive > 0)
                {
                    _seenEnemies = true;
                    return true;
                }

                if (_seenEnemies && alive == 0)
                {
                    _frozen = true;
                    return false;
                }

                return true;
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

        private static void Push(IntPtr pointer, double hp, bool enemiesWereAlive)
        {
            lock (Gate)
            {
                if (enemiesWereAlive)
                    _seenEnemies = true;
                if (!Pending.TryGetValue(pointer, out Stack<PendingHit> stack))
                {
                    stack = Spare.Count > 0 ? Spare.Pop() : new Stack<PendingHit>(8);
                    Pending.Add(pointer, stack);
                }

                stack.Push(new PendingHit(hp, enemiesWereAlive));
            }
        }

        private static bool TryPop(IntPtr pointer, out double hp, out bool enemiesWereAlive)
        {
            lock (Gate)
            {
                hp = 0d;
                enemiesWereAlive = false;
                if (!Pending.TryGetValue(pointer, out Stack<PendingHit> stack) || stack.Count == 0)
                    return false;

                PendingHit hit = stack.Pop();
                hp = hit.Hp;
                enemiesWereAlive = hit.EnemiesWereAlive;
                if (stack.Count == 0)
                {
                    Pending.Remove(pointer);
                    stack.Clear();
                    Spare.Push(stack);
                }

                return true;
            }
        }

        private static int EnemyCount()
        {
            try
            {
                return Wave.EnemiesAlive;
            }
            catch (Exception)
            {
                return -1;
            }
        }

        private static void FreezeIfFightOver()
        {
            lock (Gate)
            {
                if (_frozen || !_seenEnemies)
                    return;
                int alive = EnemyCount();
                if (alive == 0)
                    _frozen = true;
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
                int alive = EnemyCount();
                Push(__instance.Pointer, ReadHp(__instance), alive > 0);
            }

            private static void Postfix(Entity __instance, Entity author)
            {
                if (__instance == null || !TryPop(__instance.Pointer, out double before, out bool enemiesWereAlive) || double.IsNaN(before))
                    return;

                bool record = enemiesWereAlive || !_seenEnemies;
                if (record)
                {
                    double after = ReadHp(__instance);
                    double removed = double.IsNaN(after) ? 0d : before - after;
                    if (removed > 0d && TrySide(__instance, out bool receiverIsEnemy))
                    {
                        bool sameSide = false;
                        if (author != null)
                            sameSide = !TrySide(author, out bool authorIsEnemy) || authorIsEnemy == receiverIsEnemy;
                        if (!sameSide)
                            Add(receiverIsEnemy, LabelOf(__instance), author == null ? None : LabelOf(author), removed);
                    }
                }

                FreezeIfFightOver();
            }
        }

        private readonly struct PendingHit
        {
            internal readonly double Hp;
            internal readonly bool EnemiesWereAlive;

            internal PendingHit(double hp, bool enemiesWereAlive)
            {
                Hp = hp;
                EnemiesWereAlive = enemiesWereAlive;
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
