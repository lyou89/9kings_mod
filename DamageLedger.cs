using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using Core.Entities;
using Il2CppInterop.Runtime;
using MonoMod.RuntimeDetour;

namespace NineKings
{
    internal static class DamageLedger
    {
        private const long DamageRva = 0x740260;
        private const int CurrentHpOffset = 0x58;

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate double DamageFn(
            IntPtr self,
            double damage,
            byte critical,
            float projectRange,
            long combustionStacks,
            IntPtr author,
            byte castleDamage,
            long midasStacks,
            IntPtr hitEffect,
            IntPtr method);

        [ThreadStatic]
        private static Stack<double> Before;

        private static readonly object Gate = new object();
        private static readonly Dictionary<Key, double> Sums = new Dictionary<Key, double>();
        private static DamageFn _hook;
        private static DamageFn _trampoline;
        private static unsafe delegate* unmanaged<IntPtr, double, byte, float, long, IntPtr, byte, long, IntPtr, IntPtr, double> _original;
        private static NativeDetour _detour;

        internal static void Install()
        {
            try
            {
                FieldInfo field = null;
                foreach (FieldInfo candidate in typeof(Entity).GetFields(BindingFlags.Static | BindingFlags.NonPublic))
                {
                    if (candidate.FieldType == typeof(IntPtr)
                        && candidate.Name.StartsWith("NativeMethodInfoPtr_Damage_Public_Virtual", StringComparison.Ordinal))
                    {
                        field = candidate;
                        break;
                    }
                }

                if (field == null)
                {
                    NineKingsPlugin.LogSource?.LogWarning("Entity.Damage has no native method pointer. Damage totals are off.");
                    return;
                }

                IntPtr methodInfo = (IntPtr)field.GetValue(null);
                if (methodInfo == IntPtr.Zero)
                {
                    NineKingsPlugin.LogSource?.LogWarning("Entity.Damage method info is empty. Damage totals are off.");
                    return;
                }

                IntPtr methodPointer = Marshal.ReadIntPtr(methodInfo);
                IntPtr module = GetModuleHandle("GameAssembly.dll");
                long rva = methodPointer.ToInt64() - module.ToInt64();
                if (rva != DamageRva)
                {
                    NineKingsPlugin.LogSource?.LogWarning($"Entity.Damage pointer RVA is {rva:X}, expected {DamageRva:X}. Damage totals are off.");
                    return;
                }

                _hook = OnDamage;
                _detour = new NativeDetour(methodPointer, Marshal.GetFunctionPointerForDelegate(_hook));
                _trampoline = _detour.GenerateTrampoline<DamageFn>();
                unsafe
                {
                    _original = (delegate* unmanaged<IntPtr, double, byte, float, long, IntPtr, byte, long, IntPtr, IntPtr, double>)Marshal.GetFunctionPointerForDelegate(_trampoline);
                }

                NineKingsPlugin.LogSource?.LogInfo("Entity.Damage native detour installed.");
            }
            catch (Exception ex)
            {
                NineKingsPlugin.LogSource?.LogWarning("Entity.Damage detour was not installed: " + ex.Message);
            }
        }

        internal static void Clear()
        {
            lock (Gate)
                Sums.Clear();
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

        private static unsafe double OnDamage(
            IntPtr self,
            double damage,
            byte critical,
            float projectRange,
            long combustionStacks,
            IntPtr author,
            byte castleDamage,
            long midasStacks,
            IntPtr hitEffect,
            IntPtr method)
        {
            if (Before == null)
                Before = new Stack<double>();
            Before.Push(TryReadHp(self, out double hp) ? hp : double.NaN);
            try
            {
                return _original(self, damage, critical, projectRange, combustionStacks, author, castleDamage, midasStacks, hitEffect, method);
            }
            finally
            {
                double before = Before.Count == 0 ? double.NaN : Before.Pop();
                try
                {
                    Record(self, author, before);
                }
                catch (Exception)
                {
                }
            }
        }

        private static void Record(IntPtr self, IntPtr author, double before)
        {
            if (double.IsNaN(before) || !TryReadHp(self, out double after))
                return;

            double removed = before - after;
            if (removed <= 0d)
                return;

            Entity receiver = Wrap(self);
            Entity source = Wrap(author);
            if (receiver == null || !TrySide(receiver, out bool receiverIsEnemy))
                return;

            if (source != null)
            {
                if (!TrySide(source, out bool authorIsEnemy) || authorIsEnemy == receiverIsEnemy)
                    return;
            }

            string receiverName = Label(receiver);
            string sourceName = source == null ? "(none)" : Label(source);
            var key = new Key(receiverIsEnemy, receiverName, sourceName);
            lock (Gate)
            {
                Sums.TryGetValue(key, out double total);
                Sums[key] = total + removed;
            }
        }

        private static Entity Wrap(IntPtr pointer)
        {
            if (pointer == IntPtr.Zero)
                return null;
            return new Entity(pointer);
        }

        private static bool TryReadHp(IntPtr entity, out double hp)
        {
            hp = 0d;
            if (entity == IntPtr.Zero)
                return false;
            try
            {
                hp = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(entity, CurrentHpOffset));
                return true;
            }
            catch (Exception)
            {
                return false;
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

        private static string Label(Entity entity)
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

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = false)]
        private static extern IntPtr GetModuleHandle(string name);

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
