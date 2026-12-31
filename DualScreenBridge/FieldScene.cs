// The scene round FieldPhoto, and the real land for the field flight. Map Haacks 0.17.0 / 0.18.0.
//
// FieldScene: cloudhaacker's idea for the photo run. The jump to midday and the land popping in are hidden behind the map in the
// hero's hands (HeroLook.cs has the camera). The map is drawn square by square as the squares are photographed. The player stays there
// while the land is painted; then the squares turn from the painted map into the real land, and the camera goes back out. The map is
// the player's own game's painted map. The game's keys are held off meanwhile; the map key or Esc leaves early while painting.
//
// FieldLand: the game keeps up to 67 land blocks, the first continent has 58. While the hero walks the field they are loaded one at a
// time, so the fly-away shows real land everywhere, with the flat picture only under it. L in the F5 view switches it off and on.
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
        private const float In = HeroLook.In, Out = HeroLook.Out, Hold = 0.9f, Turn = 2.4f, Flip = 0.45f;
        private enum Part { Off, In, Full, Out }
        private static Part part;
        private static float since;                         // unscaled time the part began
        private static Texture2D map, live;
        private static Rect uv;                             // the photographed squares' part of the map picture
        private static int cols, rows;
        private static float[] drawn;                       // when each square was done, 0 = not yet
        private static float[] flips;                       // how long after "revealed" each square turns into the real land
        private static int done;
        private static float revealed;
        private static string note;

        internal static bool On { get { return part != Part.Off; } }
        internal static bool Coming { get { return part == Part.In; } }
        internal static bool Covered { get { return part == Part.Full; } }
        // The live land has been up long enough to be seen.
        internal static bool Revealed { get { return live != null && Time.unscaledTime - revealed > Turn + Flip + Hold; } }
        internal static void Note(string s) { note = s; }

        // picture: RGB rows from the top. area: the squares' part of it in pixels, from its top left corner.
        internal static void Begin(byte[] picture, int w, int h, Rect area, int squaresAcross, int squaresDown)
        {
            cols = squaresAcross; rows = squaresDown; done = 0;
            drawn = new float[cols * rows];
            note = null;
            Drop(ref map); Drop(ref live);
            map = Picture(picture, w, h);
            uv = new Rect(area.x / w, 1f - (area.y + area.height) / h, area.width / w, area.height / h);
            KeyHold.Set(true);
            Hud(false);
            try { HeroLook.Begin(); } catch (Exception e) { MelonLogger.Msg("hero's map: " + (e.InnerException ?? e).Message); }
            Go(Part.In);
        }

        internal static void Drawn(int col, int row)
        {
            if (drawn == null || col < 0 || row < 0 || col >= cols || row >= rows) return;
            drawn[row * cols + col] = Time.unscaledTime;
            done++;
        }

        // The finished land, the same squares: each one turns over in its own time, roughly from the top left.
        internal static void Reveal(byte[] picture, int w, int h)
        {
            if (part != Part.Full) return;
            Drop(ref live);
            live = Picture(picture, w, h);
            var dice = new System.Random(8);
            flips = new float[cols * rows];
            for (int y = 0; y < rows; y++)
                for (int x = 0; x < cols; x++) flips[y * cols + x] = Turn * Mathf.Clamp01(0.75f * (x + y) / (cols + rows - 2f) + 0.25f * (float)dice.NextDouble());
            revealed = Time.unscaledTime;
            note = "The land as it really is";
        }

        // Always safe to call; the map goes away by itself.
        internal static void End() { if (part == Part.In || part == Part.Full) Go(Part.Out); }

        private static void Go(Part p) { part = p; since = Time.unscaledTime; }

        private static Texture2D Picture(byte[] rgb, int w, int h)
        {
            var flipped = new byte[rgb.Length];
            for (int y = 0; y < h; y++) Buffer.BlockCopy(rgb, y * w * 3, flipped, (h - 1 - y) * w * 3, w * 3);
            var t = new Texture2D(w, h, TextureFormat.RGB24, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            t.LoadRawTextureData(flipped);
            t.Apply(false, true);
            return t;
        }

        private static void Drop(ref Texture2D t) { if (t != null) UnityEngine.Object.Destroy(t); t = null; }

        // The game's own switch for its on-screen display (minimap and all), the one Masterpiece Reborn's photo mode uses.
        private static bool hudOff;
        internal static void Hud(bool on)
        {
            if (on != hudOff) return;
            try
            {
                Type t = GameApi.Find("FieldGUIManager");
                object gui = GameApi.Invoke(null, t, "Get");
                if (gui == null) return;
                foreach (MethodInfo m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                    if (m.Name == (on ? "RestoreRequest" : "HideRequest") && m.GetParameters().Length == 1)
                    {
                        m.Invoke(gui, new[] { Enum.ToObject(m.GetParameters()[0].ParameterType, 12) });
                        hudOff = !on;
                        return;
                    }
            }
            catch (Exception e) { MelonLogger.Msg("field picture: on-screen display not " + (on ? "put back: " : "hidden: ") + (e.InnerException ?? e).Message); }
        }

        // Every frame.
        internal static void Tick()
        {
            if (part == Part.Off) return;
            float t = Time.unscaledTime - since;
            if (part == Part.Out && t >= Out)
            {
                part = Part.Off;
                HeroLook.Done();
                KeyHold.Set(false);
                Hud(true);
                Drop(ref map); Drop(ref live);
                if (paper != null) { paper.Release(); UnityEngine.Object.Destroy(paper); paper = null; }
                drawn = flips = null;
                return;
            }
            try
            {
                HeroLook.HoldStill();
                DrawPaper();
                if (part == Part.In) { HeroLook.Show(t, paper, PaperRect()); if (t >= In) { Go(Part.Full); HeroLook.Drop(); } }
                else if (part == Part.Out) HeroLook.Show(In * (1f - t / Out), paper, PaperRect());
            }
            catch (Exception e)
            {
                MelonLogger.Msg("field picture: scene camera: " + (e.InnerException ?? e).Message);
                HeroLook.Drop();
                if (part == Part.In) Go(Part.Full);          // the picture still gets made, just without the camera move
            }
        }

        // ---- the map itself, drawn into a picture that both the sheet in his hands and the screen show ----

        private static RenderTexture paper;
        private static Material ink;

        private static Rect PaperRect()
        {
            float sw = Screen.width, sh = Screen.height, h = sh * 0.82f, w = h * cols / rows;
            if (w > sw * 0.94f) { w = sw * 0.94f; h = w * rows / cols; }
            float b = Mathf.Round(sh * 0.012f);
            return new Rect(Mathf.Round((sw - w) / 2f) - b, Mathf.Round(sh * 0.05f) - b, Mathf.Round(w) + 2 * b, Mathf.Round(h) + 2 * b);
        }

        private static void DrawPaper()
        {
            if (map == null) return;
            Rect p = PaperRect();
            int w = Mathf.Max(16, (int)p.width), h = Mathf.Max(16, (int)p.height);
            if (paper == null || !paper.IsCreated())
            {
                if (paper != null) UnityEngine.Object.Destroy(paper);
                paper = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32) { hideFlags = HideFlags.HideAndDontSave };
                paper.Create();
            }
            w = paper.width; h = paper.height;
            if (ink == null) ink = new Material(Shader.Find("Sprites/Default")) { hideFlags = HideFlags.HideAndDontSave };
            RenderTexture before = RenderTexture.active;
            RenderTexture.active = paper;
            GL.PushMatrix();
            try
            {
                GL.LoadPixelMatrix(0, w, h, 0);
                GL.Clear(false, true, new Color(0.45f, 0.32f, 0.18f, 1f));
                float b = Mathf.Round(Screen.height * 0.012f), now = Time.unscaledTime;
                var r = new Rect(b, b, w - 2 * b, h - 2 * b);
                Lay(Texture2D.whiteTexture, r, new Rect(0, 0, 1, 1), new Color(0.87f, 0.77f, 0.56f, 1f));     // bare paper
                Lay(map, r, uv, new Color(1f, 1f, 1f, 0.14f));                                                // the land, just hinted at
                for (int y = 0; y < rows; y++)
                    for (int x = 0; x < cols; x++)
                    {
                        float at = drawn[y * cols + x];
                        if (at <= 0f) continue;
                        float x0 = Mathf.Round(r.x + r.width * x / cols), x1 = Mathf.Round(r.x + r.width * (x + 1) / cols), y0 = Mathf.Round(r.y + r.height * y / rows), y1 = Mathf.Round(r.y + r.height * (y + 1) / rows);
                        var square = new Rect(x0, y0, x1 - x0, y1 - y0);
                        float turned = live != null && flips != null ? Mathf.Clamp01((now - revealed - flips[y * cols + x]) / Flip) : 0f;
                        if (turned < 1f) Lay(map, square, new Rect(uv.x + uv.width * x / cols, uv.y + uv.height * (rows - 1 - y) / rows, uv.width / cols, uv.height / rows), new Color(1f, 1f, 1f, Mathf.Clamp01((now - at) / 0.4f)));
                        if (turned > 0f) Lay(live, square, new Rect(x / (float)cols, (rows - 1 - y) / (float)rows, 1f / cols, 1f / rows), new Color(1f, 1f, 1f, turned));
                    }
            }
            finally
            {
                GL.PopMatrix();
                RenderTexture.active = before;
            }
        }

        private static void Lay(Texture t, Rect to, Rect from, Color c)
        {
            ink.mainTexture = t;
            ink.SetPass(0);
            GL.Begin(GL.QUADS);
            GL.Color(c);
            GL.TexCoord2(from.xMin, from.yMax); GL.Vertex3(to.xMin, to.yMin, 0f);
            GL.TexCoord2(from.xMax, from.yMax); GL.Vertex3(to.xMax, to.yMin, 0f);
            GL.TexCoord2(from.xMax, from.yMin); GL.Vertex3(to.xMax, to.yMax, 0f);
            GL.TexCoord2(from.xMin, from.yMin); GL.Vertex3(to.xMin, to.yMax, 0f);
            GL.End();
        }

        internal static void OnGUI()
        {
            if (part == Part.Off || paper == null || Event.current.type != EventType.Repaint) return;
            float t = Time.unscaledTime - since, a = 1f;
            if (part == Part.In) a = HeroLook.WhiteAt(t);
            else if (part == Part.Out) a = HeroLook.WhiteAt(In * (1f - t / Out));
            if (a <= 0f) return;
            Color old = GUI.color;
            float sw = Screen.width, sh = Screen.height;
            Rect p = PaperRect();
            GUI.color = new Color(1f, 1f, 1f, a);                                                              // white all round
            GUI.DrawTexture(new Rect(0, 0, sw, sh), Texture2D.whiteTexture);
            GUI.DrawTexture(p, paper, ScaleMode.StretchToFill, false);
            var style = new GUIStyle(GUI.skin.label) { fontSize = Mathf.Max(12, Screen.height / 36), alignment = TextAnchor.MiddleCenter };
            style.normal.textColor = Color.white;
            GUI.color = new Color(0.36f, 0.25f, 0.14f, a);
            bool all = done >= cols * rows;
            GUI.Label(new Rect(0, p.yMax, sw, sh - p.yMax), all && note != null ? note : "Drawing the map...  " + done * 100 / Mathf.Max(1, cols * rows) + "%", style);
            GUI.color = old;
        }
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
        private const float Pause = 0.35f;                  // between two blocks while the hero walks, so nothing stutters
        private static bool on, off, viewWas, showing, failed;
        private static float next, look, sum, began, recheck;
        private static int frames, up, told, last = -1, drawnLast = -1, whole, first;
        private static readonly List<int> all = new List<int>();

        // From BridgeMod.OnUpdate, every frame. view: MapCamera's F5 view is open on the field.
        internal static void Tick(bool view)
        {
            if (failed) return;
            try
            {
                bool field = GameApi.MapNo() == MapGeo.FieldMap;
                if (view && !viewWas) off = false;
                viewWas = view;
                if (view && Input.GetKeyDown(KeyCode.L))
                {
                    off = !off;
                    FieldPhoto.Say(off ? "Real land: off  (L: on)" : "Real land: on  (L: off)", 4f);
                }
                if (!view) off = false;
                if (!field || off || !MapKey.realLandPref.Value || FieldPhoto.UsingLand) { if (on) Stop(!field ? "left the field" : off ? "switched off" : "not wanted now"); return; }
                if (!on)
                {
                    string detail;
                    if (Time.unscaledTime < next || GameApi.InBattle() || (!view && !GameApi.PlayerFree(out detail))) return;
                    next = Time.unscaledTime + 1f;
                    if (!Start()) return;
                }
                float now = Time.unscaledTime;
                bool show = view || MapKey.Busy || FieldScene.On || HeroMap.On;
                if (!show && now >= recheck)                    // another continent by now?
                {
                    recheck = now + 10f;
                    List<int> here = FieldBlocks.All();
                    if (here.Count > 0 && (here.Count != whole || here[0] != first)) { Stop("another continent"); return; }
                }
                if (show != showing)
                {
                    showing = FieldBlocks.Show = show;
                    if (!show) FieldBlocks.PutSwitchBack();
                    if (show) { sum = 0f; frames = 0; look = now + 0.9f; }
                    else if (told++ < 6) MelonLogger.Msg(string.Format(CultureInfo.InvariantCulture, "real land: {0} of {1} pieces loaded in that flight, {2:0.0} ms a frame", up, all.Count, sum * 1000f / Mathf.Max(1, frames)));
                }
                if (show) { FieldBlocks.KeepAllOn(); sum += Time.unscaledDeltaTime; frames++; }
                // Nearest first, one at a time; in a flight everything at once, as the player is looking.
                if (FieldBlocks.Want.Count < all.Count && (show || now >= next))
                {
                    next = now + Pause;
                    do FieldBlocks.Want.Add(all[FieldBlocks.Want.Count]); while (show && FieldBlocks.Want.Count < all.Count);
                }
                if (now < look) return;
                look = now + (show || up < all.Count ? 0.5f : 5f);
                up = 0;
                int drawn = 0;
                Transform root;
                foreach (int c in all)
                {
                    if (!FieldBlocks.Built(c, out root)) continue;
                    up++;
                    if (!show || told > 5) continue;
                    foreach (Renderer r in root.GetComponentsInChildren<Renderer>()) if (r.enabled) { drawn++; break; }
                }
                if (view && up != last) FieldPhoto.Say("Real land: " + up + " of " + all.Count + " pieces  (L: off)", 4f);
                if (show && told <= 5 && drawn != drawnLast) MelonLogger.Msg("real land: in the flight " + up + " of " + all.Count + " pieces loaded, " + drawn + " switched on");
                if (!show && up == all.Count && last != up) MelonLogger.Msg(string.Format(CultureInfo.InvariantCulture, "real land: all {0} pieces loaded {1:0} s after the hero could walk", up, now - began));
                if (show) drawnLast = drawn;
                last = up;
            }
            catch (Exception e)
            {
                failed = true;
                MelonLogger.Msg("real land: switched off: " + (e.InnerException ?? e).Message);
                Stop("error");
            }
        }

        private static bool Start()
        {
            string why = FieldBlocks.Prepare();
            if (why != null) { failed = true; MelonLogger.Msg("real land: " + why); return false; }
            int slots = FieldBlocks.Slots();
            if (slots <= 26) { next = Time.unscaledTime + 5f; return false; }        // the game's view distance is too low: the picture shows
            all.Clear();
            all.AddRange(FieldBlocks.All());
            if (all.Count == 0) return false;
            whole = all.Count; first = all[0]; recheck = Time.unscaledTime + 10f;
            Transform hero = GameApi.HeroTransform();
            if (hero != null) { Vector3 p = hero.position; all.Sort((a, b) => Far(a, p).CompareTo(Far(b, p))); }
            // The hero's own block and the nine first places of the game's list are never touched; his block is always up anyway.
            int most = slots - 9, of = all.Count;
            if (all.Count > most) all.RemoveRange(most, all.Count - most);
            FieldBlocks.Want.Clear();
            FieldBlocks.On = on = true;
            began = Time.unscaledTime; last = -1; up = 0;
            MelonLogger.Msg("real land: loading " + all.Count + " of " + of + " pieces; the game keeps " + slots);
            return true;
        }

        private static float Far(int cord, Vector3 p)
        {
            float x = 2800f - 200f * (cord % 100) - p.x, z = 200f * (cord / 100 - 1) - 2000f - p.z;
            return x * x + z * z;
        }

        private static void Stop(string why)
        {
            on = showing = false;
            MelonLogger.Msg("real land: let go (" + why + ")");
            if (FieldPhoto.UsingLand) return;                   // the photos use the same list; they start with their own
            FieldBlocks.On = FieldBlocks.Show = false;
            FieldBlocks.Want.Clear();
            FieldBlocks.PutSwitchBack();
        }
    }
}
