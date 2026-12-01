using System;
using System.Reflection;
using MelonLoader;
using UnityEngine;

namespace MapCamera
{
    // The controller, read straight from Masterpiece Reborn's SDL reader (DQ8MR.Mods.Toolkit.SdlController), which photo mode
    // does not block. Without SDL it falls back to Unity's joystick buttons and the game's stock axes.
    // Sticks: 0 left X, 1 left Y (up = +), 2 right X, 3 right Y (down = +), 4 left trigger, 5 right trigger (0..1).
    internal static class Pad
    {
        public const int A = 0, B = 1, X = 2, Y = 3, Back = 4, Start = 6, L3 = 7, R3 = 8, L1 = 9, R1 = 10, Up = 11, Down = 12, Left = 13, Right = 14;

        private static bool tried, logged;
        private static MethodInfo tick, available, button, axis;
        private static readonly object[] one = new object[1], two = new object[2];
        // Unity joystick buttons in XInput order, per SDL button above (-1 = none there).
        private static readonly int[] unityButton = { 0, 1, 2, 3, 6, -1, 7, 8, 9, 4, 5, -1, -1, -1, -1 };

        public static void Update()
        {
            if (!tried)
            {
                tried = true;
                Type sdl = Game.Find("DQ8MR.Mods.Toolkit.SdlController");
                if (sdl != null)
                {
                    const BindingFlags S = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
                    tick = sdl.GetMethod("Tick", S);
                    available = sdl.GetMethod("get_Available", S);
                    button = sdl.GetMethod("Button", S, null, new[] { typeof(int), typeof(int) }, null);
                    axis = sdl.GetMethod("Axis", S, null, new[] { typeof(int) }, null);
                }
            }
            try { if (tick != null) tick.Invoke(null, null); } catch (Exception) { tick = null; }
            if (!logged)
            {
                logged = true;
                MelonLogger.Msg("MapCamera: controller read through " + (Sdl ? "SDL" : "Unity joystick input"));
            }
        }

        public static bool Sdl
        {
            get
            {
                try { return available != null && button != null && axis != null && (bool)available.Invoke(null, null); }
                catch (Exception) { return false; }
            }
        }

        public static float Axis(int i)
        {
            if (Sdl)
            {
                one[0] = i;
                try { return (float)axis.Invoke(null, one); } catch (Exception) { return 0f; }
            }
            string name = i == 0 ? "Horizontal" : i == 1 ? "Vertical" : i == 2 ? "Camera Horizontal" : i == 3 ? "Camera Vertical" : null;
            if (name == null) return 0f;
            // These stock axes also carry the keyboard; photo mode already reads those keys itself.
            if (i < 2 && AnyMoveKey()) return 0f;
            try { float v = Input.GetAxisRaw(name); return Mathf.Abs(v) < 0.2f ? 0f : v; } catch (Exception) { return 0f; }
        }

        public static bool Held(int b) { return Read(b, 0); }
        public static bool Pressed(int b) { return Read(b, 1); }

        public static bool AnyHeld()
        {
            for (int b = 0; b <= Right; b++) if (Held(b)) return true;
            return false;
        }

        private static bool Read(int b, int phase)
        {
            if (Sdl)
            {
                two[0] = b; two[1] = phase;
                try { return (bool)button.Invoke(null, two); } catch (Exception) { return false; }
            }
            if (b < 0 || b >= unityButton.Length || unityButton[b] < 0) return false;
            KeyCode k = KeyCode.JoystickButton0 + unityButton[b];
            return phase == 1 ? Input.GetKeyDown(k) : Input.GetKey(k);
        }

        private static bool AnyMoveKey()
        {
            return Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.D)
                || Input.GetKey(KeyCode.UpArrow) || Input.GetKey(KeyCode.DownArrow) || Input.GetKey(KeyCode.LeftArrow) || Input.GetKey(KeyCode.RightArrow);
        }
    }
}
