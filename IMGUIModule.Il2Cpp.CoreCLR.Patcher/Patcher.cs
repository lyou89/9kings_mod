// Ported from IllusionMods/BepisPlugins IMGUIModule.Il2Cpp.CoreCLR.Patcher
// (commit fe2c5e14), which is based on HC.BepInEx.ConfigurationManager.Il2Cpp.CoreCLR.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using BepInEx.Preloader.Core.Patching;
using MonoMod.RuntimeDetour;

namespace IMGUIModule.Il2Cpp.CoreCLR
{
    [PatcherPluginInfo(GUID, Name, Version)]
    public class Patcher : BasePatcher
    {
        public const string GUID = "com.lyou89.9kings.imguimodule.patcher";
        public const string Name = "IMGUIModule.Il2Cpp.CoreCLR.Patcher";
        public const string Version = "1.0.0";

        public static List<IDetour> Detours = new List<IDetour>();

        public override void Finalizer()
        {
            try
            {
                PatchAll(Log);
            }
            catch (Exception ex)
            {
                Log.LogError("IMGUI patcher failed: " + ex);
            }
        }

        public static void PatchAll(ManualLogSource log)
        {
            DetourMethods(typeof(GUI), typeof(UnityEngine.GUI), log);
            DetourMethods(typeof(GUILayout), typeof(UnityEngine.GUILayout), log);
            DetourMethods(typeof(GUILayoutGroup), typeof(UnityEngine.GUILayoutGroup), log);
            DetourMethods(typeof(GUIStateObjects), typeof(UnityEngine.GUIStateObjects), log);
            log.LogInfo("IMGUI patcher attached " + Detours.Count + " detours.");
        }

        private static void DetourMethods(Type replacement, Type original, ManualLogSource log)
        {
            foreach (MethodInfo to in replacement.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public))
            {
                Type[] parameters = to.GetParameters().Select(x => x.ParameterType).ToArray();
                MethodInfo from = to.Name == nameof(GUI.DoButtonGrid)
                    ? original.GetMethod(nameof(UnityEngine.GUI.DoButtonGrid))
                    : original.GetMethod(to.Name, parameters);
                if (from == null)
                {
                    log.LogWarning("No " + original.Name + "." + to.Name + " match for the replacement.");
                    continue;
                }
                try
                {
                    Detours.Add(new Detour(from, to));
                    log.LogInfo("Detoured " + original.Name + "." + to.Name);
                }
                catch (Exception ex)
                {
                    // DoWindow's IL still references the stripped LayoutedWindow constructor, so MonoMod cannot copy it.
                    try
                    {
                        NativeDetourConfig config = new NativeDetourConfig { SkipILCopy = true };
                        Detours.Add(new NativeDetour(from, to, config));
                        log.LogInfo("Detoured " + original.Name + "." + to.Name + " without copying the original.");
                    }
                    catch (Exception fallback)
                    {
                        log.LogError("Failed to detour " + original.Name + "." + to.Name + ": " + ex.Message + " | " + fallback);
                    }
                }
            }
        }
    }
}
