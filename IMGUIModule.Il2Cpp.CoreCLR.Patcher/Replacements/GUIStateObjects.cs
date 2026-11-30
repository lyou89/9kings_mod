using System.Collections.Generic;

namespace IMGUIModule.Il2Cpp.CoreCLR
{
    internal class GUIStateObjects
    {
        // This game's interop does not expose UnityEngine.GUIStateObjects.s_StateCache.
        private static readonly Dictionary<int, Il2CppSystem.Object> s_StateCache = new Dictionary<int, Il2CppSystem.Object>();

        public static Il2CppSystem.Object GetStateObject(Il2CppSystem.Type t, int controlID)
        {
            Il2CppSystem.Object o;
            if (!s_StateCache.TryGetValue(controlID, out o) || !t.IsInstanceOfType(o))
            {
                o = Il2CppSystem.Activator.CreateInstance(t);
                s_StateCache[controlID] = o;
            }
            return o;
        }

        public static Il2CppSystem.Object QueryStateObject(Il2CppSystem.Type t, int controlID)
        {
            Il2CppSystem.Object o;
            if (!s_StateCache.TryGetValue(controlID, out o))
                return null;
            return t.IsInstanceOfType(o) ? o : null;
        }
    }
}
