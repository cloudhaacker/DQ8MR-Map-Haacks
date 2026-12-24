// Map Haacks 0.17.0, two things round FieldPhoto and FieldBlocks:
//
// FieldScene: cloudhaacker's idea for the photo run. The jump to midday and the land popping in are hidden: the camera moves in on
// the hero, a map comes up over the whole screen and is drawn square by square as the squares are photographed, then the camera
// pulls back. The map is the player's own game's painted map (FieldPhoto copies it anyway). The game's keys are held off meanwhile.
//
// FieldLand: a test in the F5 view (MapCamera), key L. The game keeps up to 67 land blocks, the continent has 58: load them all, so
// real land stands where otherwise the flat picture shows.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    internal static class FieldScene
    {
        private const float In = 1.1f, Hold = 0.35f, Out = 0.9f;
        private enum Part { Off, In, Full, Out }
        private static Part part;
        private static float since;                         // unscaled time the part began
        private static Camera cam;
        private static Texture2D map;
        private static Rect uv;                             // the photographed squares' part of the map picture
        private static int cols, rows;
        private static float[] drawn;                       // when each square was done, 0 = not yet
        private static int done;

        internal static bool On { get { return part != Part.Off; } }
        internal static bool Covered { get { return part == Part.Full; } }

        // picture: RGB rows from the top. area: the squares' part of it in pixels, from its top left corner.
        internal static void Begin(byte[] picture, int w, int h, Rect area, int squaresAcross, int squaresDown)
        {
            cols = squaresAcross; rows = squaresDown; done = 0;
            drawn = new float[cols * rows];
            var flipped = new byte[picture.Length];
            for (int y = 0; y < h; y++) Buffer.BlockCopy(picture, y * w * 3, flipped, (h - 1 - y) * w * 3, w * 3);
            if (map != null) UnityEngine.Object.Destroy(map);
            map = new Texture2D(w, h, TextureFormat.RGB24, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            map.LoadRawTextureData(flipped);
            map.Apply(false, true);
            uv = new Rect(area.x / w, 1f - (area.y + area.height) / h, area.width / w, area.height / h);
            KeyHold.Set(true);
            Go(Part.In);
        }

        internal static void Drawn(int col, int row)
        {
            if (drawn == null || col < 0 || row < 0 || col >= cols || row >= rows) return;
            drawn[row * cols + col] = Time.unscaledTime;
            done++;
        }

        // Always safe to call; the map goes away by itself.
        internal static void End() { if (part == Part.In || part == Part.Full) Go(Part.Out); }

        private static void Go(Part p) { part = p; since = Time.unscaledTime; }

        // Every frame.
        internal static void Tick()
        {
            if (part == Part.Off) return;
            float t = Time.unscaledTime - since;
            try
            {
                if (part == Part.In) { Move(t / In); if (t >= In) { Go(Part.Full); DropCamera(); } }
                else if (part == Part.Out && t > Hold) Move(1f - (t - Hold) / Out);
            }
            catch (Exception e) { MelonLogger.Msg("field picture: scene camera: " + e.Message); DropCamera(); }
            if (part == Part.Out && t >= Hold + Out)
            {
                part = Part.Off;
                DropCamera();
                KeyHold.Set(false);
                if (map != null) UnityEngine.Object.Destroy(map);
                map = null; drawn = null;
            }
        }

        // From the game's own view (k 0) to just behind the hero's head, looking down as if at a map in his hands (k 1).
        private static void Move(float k)
        {
            Camera main = null;
            foreach (Camera c in Camera.allCameras) if (c.name == "a main") main = c;
            Transform hero = GameApi.HeroTransform();
            if (main == null || hero == null) { DropCamera(); return; }
            if (cam == null)
            {
                cam = new GameObject("MapHaacksScene").AddComponent<Camera>();
                cam.CopyFrom(main);
                cam.depth = main.depth + 0.1f;
            }
            k = Mathf.Clamp01(k);
            float e = k * k * (3f - 2f * k);
            Vector3 from = main.transform.position, head = hero.position + Vector3.up * 2.1f;
            Vector3 back = from - head; back.y = 0f;
            back = back.sqrMagnitude > 0.01f ? back.normalized : -hero.forward;
            Vector3 to = head + back * 1.6f + Vector3.up * 0.9f;
            cam.transform.position = Vector3.Lerp(from, to, e);
            cam.transform.rotation = Quaternion.Slerp(main.transform.rotation, Quaternion.LookRotation(head - back * 0.8f - Vector3.up * 1.2f - to), e);
            cam.fieldOfView = main.fieldOfView;
            cam.nearClipPlane = Mathf.Min(main.nearClipPlane, 0.1f);
        }

        private static void DropCamera()
        {
            if (cam != null) UnityEngine.Object.Destroy(cam.gameObject);
            cam = null;
        }

        internal static void OnGUI()
        {
            if (part == Part.Off || map == null || Event.current.type != EventType.Repaint) return;
            float t = Time.unscaledTime - since, a = 1f;
            if (part == Part.In) a = Mathf.Clamp01((t / In - 0.45f) / 0.5f);
            else if (part == Part.Out) a = Mathf.Clamp01(1f - (t - Hold) / (Out * 0.6f));
            if (a <= 0f) return;
            Color old = GUI.color;
            float sw = Screen.width, sh = Screen.height;
            Fill(new Rect(0, 0, sw, sh), new Color(0.13f, 0.09f, 0.06f, a));                        // the dark round it
            float h = sh * 0.82f, w = h * cols / rows;
            if (w > sw * 0.94f) { w = sw * 0.94f; h = w * rows / cols; }
            var r = new Rect(Mathf.Round((sw - w) / 2f), Mathf.Round(sh * 0.05f), Mathf.Round(w), Mathf.Round(h));
            float b = Mathf.Round(sh * 0.012f);
            Fill(new Rect(r.x - b, r.y - b, r.width + 2 * b, r.height + 2 * b), new Color(0.45f, 0.32f, 0.18f, a));
            Fill(r, new Color(0.87f, 0.77f, 0.56f, a));                                              // bare paper
            GUI.color = new Color(1f, 1f, 1f, 0.14f * a);                                            // the land, just hinted at
            GUI.DrawTextureWithTexCoords(r, map, uv);
            for (int y = 0; y < rows; y++)
                for (int x = 0; x < cols; x++)
                {
                    float since1 = drawn[y * cols + x];
                    if (since1 <= 0f) continue;
                    float x0 = Mathf.Round(r.x + r.width * x / cols), x1 = Mathf.Round(r.x + r.width * (x + 1) / cols), y0 = Mathf.Round(r.y + r.height * y / rows), y1 = Mathf.Round(r.y + r.height * (y + 1) / rows);
                    GUI.color = new Color(1f, 1f, 1f, a * Mathf.Clamp01((Time.unscaledTime - since1) / 0.4f));
                    GUI.DrawTextureWithTexCoords(new Rect(x0, y0, x1 - x0, y1 - y0), map,
                        new Rect(uv.x + uv.width * x / cols, uv.y + uv.height * (rows - 1 - y) / rows, uv.width / cols, uv.height / rows));
                }
            var style = new GUIStyle(GUI.skin.label) { fontSize = Mathf.Max(12, Screen.height / 36), alignment = TextAnchor.MiddleCenter };
            style.normal.textColor = Color.white;
            GUI.color = new Color(0.95f, 0.88f, 0.72f, a);
            GUI.Label(new Rect(0, r.yMax + b, sw, sh - r.yMax - b), "Drawing the map...  " + done * 100 / Mathf.Max(1, cols * rows) + "%", style);
            GUI.color = old;
        }

        private static void Fill(Rect r, Color c) { GUI.color = c; GUI.DrawTexture(r, Texture2D.whiteTexture); }
    }

    // The game sees no keys while the scene runs (the same reads as MapCamera's InputBlock: locking the game's pad alone is not
    // enough, Masterpiece Reborn reads the keyboard by itself).
    internal static class KeyHold
    {
        private static volatile bool on;
        private static bool installed;

        internal static void Set(bool hold)
        {
            if (hold && !installed)
            {
                installed = true;
                var harmony = new HarmonyLib.Harmony("maphaacks.scene.input");
                int n = Patch(harmony, "DQ8MR.Mods.Toolkit.InputBindings", "Controller", "MovementConfigured", "CameraInverted", "CameraSensitivity", "AxisChoice", "BindingName", "PadKey", "SharedCancelHoldKey", "Preference")
                    + Patch(harmony, "CGamePad", "Connect", "ConnectDualShock", "GetAutoRepeatStatus")
                    + Patch(harmony, "DQ8MR.Mods.Toolkit.Clicks");
                MelonLogger.Msg("field picture: " + n + " game input reads can be held off");
            }
            on = hold;
            try
            {
                object pad = GameApi.Invoke(null, GameApi.Find("mloop"), "GetMainGamePad");
                if (pad != null) pad.GetType().GetMethod("KeyLock").Invoke(pad, new object[] { hold });
            }
            catch (Exception e) { MelonLogger.Msg("field picture: pad not locked: " + (e.InnerException ?? e).Message); }
        }

        private static int Patch(HarmonyLib.Harmony harmony, string name, params string[] skip)
        {
            Type type = GameApi.Find(name);
            if (type == null) return 0;
            int count = 0;
            foreach (MethodInfo m in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (m.IsSpecialName || m.IsAbstract || m.ContainsGenericParameters || Array.IndexOf(skip, m.Name) >= 0 || m.Name.StartsWith("get_")) continue;
                string prefix = m.ReturnType == typeof(bool) ? "NoBool" : m.ReturnType == typeof(float) ? "NoFloat" : m.ReturnType == typeof(int) ? "NoInt" : null;
                if (prefix == null) continue;
                try { harmony.Patch(m, new HarmonyLib.HarmonyMethod(typeof(KeyHold).GetMethod(prefix, BindingFlags.Static | BindingFlags.NonPublic))); count++; }
                catch (Exception e) { MelonLogger.Msg("field picture: could not hold off " + name + "." + m.Name + ": " + e.Message); }
            }
            return count;
        }

        private static bool NoBool(ref bool __result) { if (!on) return true; __result = false; return false; }
        private static bool NoFloat(ref float __result) { if (!on) return true; __result = 0f; return false; }
        private static bool NoInt(ref int __result) { if (!on) return true; __result = 0; return false; }
    }

    internal static class FieldLand
    {
        private static bool on, told;
        private static float began, look, sum;
        private static int frames, last;
        private static readonly List<int> all = new List<int>();

        // From BridgeMod.OnUpdate. view: MapCamera's F5 view is open on the field.
        internal static void Tick(bool view)
        {
            try
            {
                if (!view || FieldPhoto.Working) { if (on) Stop("view closed"); return; }
                if (Input.GetKeyDown(KeyCode.L)) { if (on) Stop("switched off"); else Start(); }
                if (!on) return;
                FieldBlocks.KeepAllOn();
                sum += Time.unscaledDeltaTime; frames++;
                if (Time.unscaledTime < look) return;
                look = Time.unscaledTime + 0.25f;
                int up = 0;
                Transform root;
                foreach (int c in all) if (FieldBlocks.Built(c, out root)) up++;
                float s = Time.unscaledTime - began;
                if (up != last) FieldPhoto.Say("Real land: " + up + " of " + all.Count + " pieces  (L: off)", 4f);
                last = up;
                if (told || (up < all.Count && s < 30f)) return;
                told = true;
                MelonLogger.Msg(string.Format(CultureInfo.InvariantCulture, "whole land: {0} of {1} blocks up after {2:0.0} s, the game keeps {3}, {4:0.0} ms a frame meanwhile, time scale {5}", up, all.Count, s, FieldBlocks.Slots(), sum * 1000f / Mathf.Max(1, frames), Time.timeScale));
                sum = 0f; frames = 0;
            }
            catch (Exception e)
            {
                MelonLogger.Msg("whole land: switched off: " + (e.InnerException ?? e).Message);
                Stop("error");
            }
        }

        private static void Start()
        {
            string why = FieldBlocks.Prepare();
            if (why != null) { MelonLogger.Msg("whole land: " + why); FieldPhoto.Say("Real land: " + why, 6f); return; }
            all.Clear();
            all.AddRange(FieldBlocks.All());
            Transform hero = GameApi.HeroTransform();
            if (hero != null)                                 // nearest first, for games that keep fewer blocks
            {
                Vector3 p = hero.position;
                all.Sort((a, b) => Far(a, p).CompareTo(Far(b, p)));
            }
            FieldBlocks.Want.Clear();
            int most = Math.Max(0, FieldBlocks.Slots() - 10);
            for (int i = 0; i < all.Count && i < most; i++) FieldBlocks.Want.Add(all[i]);
            FieldBlocks.On = on = true;
            told = false; began = Time.unscaledTime; look = sum = 0f; frames = 0; last = -1;
            MelonLogger.Msg("whole land: asking for " + FieldBlocks.Want.Count + " of " + all.Count + " blocks");
        }

        private static float Far(int cord, Vector3 p)
        {
            float x = 2800f - 200f * (cord % 100) - p.x, z = 200f * (cord / 100 - 1) - 2000f - p.z;
            return x * x + z * z;
        }

        private static void Stop(string why)
        {
            on = false;
            MelonLogger.Msg(string.Format(CultureInfo.InvariantCulture, "whole land: {0}; {1} blocks were up, {2:0.0} ms a frame", why, last, sum * 1000f / Mathf.Max(1, frames)));
            FieldBlocks.On = false;
            FieldBlocks.Want.Clear();
            FieldBlocks.PutSwitchBack();
        }
    }
}
