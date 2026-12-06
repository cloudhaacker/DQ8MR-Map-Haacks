using System;
using System.Reflection;
using MelonLoader;

namespace MapCamera
{
    // While photo mode is on, the game must not see our keys: locking its pad was not enough, because Masterpiece Reborn reads
    // the keyboard through its own InputBindings (WASD walked the hero, V opened the menu). Every read there and on the game's
    // pad answers "nothing pressed" until photo mode ends.
    internal static class InputBlock
    {
        internal static volatile bool On;

        public static void Install()
        {
            var harmony = new HarmonyLib.Harmony("mapcamera.photomode.input");
            int patched = 0;
            patched += PatchReads(harmony, Game.Find("DQ8MR.Mods.Toolkit.InputBindings"), new[] { "Controller", "MovementConfigured", "CameraInverted", "CameraSensitivity", "AxisChoice", "BindingName", "PadKey", "SharedCancelHoldKey", "Preference" });
            patched += PatchReads(harmony, Game.Find("CGamePad"), new[] { "Connect", "ConnectDualShock", "GetAutoRepeatStatus" });
            // Masterpiece Reborn's mouse helper (wheel and clicks), so the wheel only zooms our camera.
            patched += PatchReads(harmony, Game.Find("DQ8MR.Mods.Toolkit.Clicks"), new string[0]);
            MelonLogger.Msg("MapCamera: photo mode blocks " + patched + " game input reads while it is on");
        }

        private static int PatchReads(HarmonyLib.Harmony harmony, Type type, string[] skip)
        {
            if (type == null) return 0;
            int count = 0;
            foreach (MethodInfo m in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (m.IsSpecialName || m.IsAbstract || m.ContainsGenericParameters) continue;
                if (Array.IndexOf(skip, m.Name) >= 0 || m.Name.StartsWith("get_")) continue;
                string prefix = m.ReturnType == typeof(bool) ? "BlockBool" : m.ReturnType == typeof(float) ? "BlockFloat" : m.ReturnType == typeof(int) ? "BlockInt" : null;
                if (prefix == null) continue;
                try
                {
                    harmony.Patch(m, new HarmonyLib.HarmonyMethod(typeof(InputBlock).GetMethod(prefix, BindingFlags.Static | BindingFlags.NonPublic)));
                    count++;
                }
                catch (Exception e) { MelonLogger.Msg("MapCamera: could not block " + type.Name + "." + m.Name + ": " + e.Message); }
            }
            return count;
        }

        private static bool BlockBool(ref bool __result) { if (!On) return true; __result = false; return false; }
        private static bool BlockFloat(ref float __result) { if (!On) return true; __result = 0f; return false; }
        private static bool BlockInt(ref int __result) { if (!On) return true; __result = 0; return false; }
    }
}
