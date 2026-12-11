using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace NineKings
{
    public static class PluginInfo
    {
        public const string PLUGIN_GUID = "com.lyou89.9kings";
        public const string PLUGIN_NAME = "9 Kings";
        public const string PLUGIN_VERSION = "1.0.0";
    }

    [BepInPlugin(PluginInfo.PLUGIN_GUID, PluginInfo.PLUGIN_NAME, PluginInfo.PLUGIN_VERSION)]
    public sealed class NineKingsPlugin : BasePlugin
    {
        internal static ManualLogSource LogSource { get; private set; }
        internal static ConfigEntry<bool> ShowPanel { get; private set; }
        internal static ConfigEntry<string> RestoreRound { get; private set; }
        internal static ConfigEntry<int> ExtraCardsAfterWave { get; private set; }
        internal static ConfigEntry<int> ExtraShopCards { get; private set; }
        internal static ConfigFile Settings { get; private set; }

        public override void Load()
        {
            LogSource = Log;
            Settings = Config;
            ShowPanel = Config.Bind(
                "Battle",
                "ShowPanel",
                true,
                "Show the troop and damage window. Left Alt toggles this.");
            RestoreRound = Config.Bind(
                "Save",
                "RestoreRound",
                "",
                "Year number F6 restores, such as 9. Empty restores the newest save_round folder.");
            ExtraCardsAfterWave = Config.Bind(
                "Cards",
                "ExtraCardsAfterWave",
                1,
                "Extra cards added to the offer after each wave. 0 leaves the game amount.");
            ExtraShopCards = Config.Bind(
                "Cards",
                "ExtraShopCards",
                0,
                new ConfigDescription(
                    "Extra cards added to each shop offer. 0 keeps the game's 3. 1, 2, or 3 add that many.",
                    new AcceptableValueList<int>(0, 1, 2, 3)));

            Harmony harmony = new Harmony(PluginInfo.PLUGIN_GUID);
            GuardNullNullableCopy(harmony);
            harmony.PatchAll(typeof(NineKingsPlugin).Assembly);

            AddComponent<TroopPanel>();
            Log.LogInfo($"Plugin {PluginInfo.PLUGIN_GUID} is loaded!");
        }

        private static void GuardNullNullableCopy(Harmony harmony)
        {
            Type patcher = FindHarmonySupport()?.GetType("Il2CppInterop.HarmonySupport.Il2CppDetourMethodPatcher");
            MethodInfo copy = patcher?.GetMethod("CopyMemory", BindingFlags.Static | BindingFlags.NonPublic);
            if (copy == null)
            {
                LogSource.LogWarning("Nullable copy guard was not installed. Damage totals are off.");
                return;
            }

            harmony.Patch(copy, prefix: new HarmonyMethod(typeof(NineKingsPlugin), nameof(SkipUnsafeNullableCopy)));
            LogSource.LogInfo("Unreadable nullable arguments are left empty instead of being copied.");
        }

        private static bool SkipUnsafeNullableCopy(IntPtr src, IntPtr dest, int size)
        {
            if (CanCopy(src, size, false) && CanCopy(dest, size, true))
                return true;

            if (System.Threading.Interlocked.Exchange(ref _loggedBadCopy, 1) == 0)
                LogSource?.LogWarning("Skipped a nullable copy from " + src.ToInt64().ToString("X") + " size " + size.ToString() + ".");
            return false;
        }

        private static int _loggedBadCopy;

        private static bool CanCopy(IntPtr address, int size, bool write)
        {
            if (address == IntPtr.Zero || size <= 0)
                return false;

            long cursor = address.ToInt64();
            long end = cursor + size;
            if (end < cursor)
                return false;

            while (cursor < end)
            {
                if (VirtualQuery(new IntPtr(cursor), out MemoryRegion region, (IntPtr)Marshal.SizeOf<MemoryRegion>()) == IntPtr.Zero)
                    return false;
                if (region.State != 0x1000 || (region.Protect & 0x100) != 0)
                    return false;

                uint access = region.Protect & 0xFF;
                bool allowed = write
                    ? access == 0x04 || access == 0x08 || access == 0x40 || access == 0x80
                    : access == 0x02 || access == 0x04 || access == 0x08 || access == 0x20 || access == 0x40 || access == 0x80;
                if (!allowed)
                    return false;

                long regionStart = region.BaseAddress.ToInt64();
                long regionEnd = regionStart + region.RegionSize.ToInt64();
                if (regionEnd <= cursor || cursor < regionStart)
                    return false;
                cursor = regionEnd;
            }

            return true;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryRegion
        {
            public IntPtr BaseAddress;
            public IntPtr AllocationBase;
            public uint AllocationProtect;
            public uint Alignment;
            public IntPtr RegionSize;
            public uint State;
            public uint Protect;
            public uint Type;
        }

        [DllImport("kernel32", SetLastError = false)]
        private static extern IntPtr VirtualQuery(IntPtr address, out MemoryRegion region, IntPtr length);

        private static Assembly FindHarmonySupport()
        {
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (string.Equals(assembly.GetName().Name, "Il2CppInterop.HarmonySupport", StringComparison.Ordinal))
                    return assembly;
            }

            string core = Path.GetDirectoryName(typeof(Harmony).Assembly.Location);
            string path = Path.Combine(core, "Il2CppInterop.HarmonySupport.dll");
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        }
    }
}
