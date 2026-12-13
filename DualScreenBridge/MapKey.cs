using System;
using System.Reflection;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    // The map button (Phase 9, first part). Select on the controller or M on the keyboard opens the game's own map, the same way
    // the phone version's on-screen Map button does (FieldGUIManager.TopToMap), so the game picks the right map (town, dungeon or
    // field) and closes it again with B as usual; the button again closes it too (GUIMap.CloseButton). With the fly-away on, the
    // camera lifts from the hero up to a bird's-eye view first, the game's map fades in over it, and on closing the camera swoops
    // back down to exactly where it was. Works without the viewer or a second screen; the same DLL runs on the Thor.
    // Masterpiece Reborn uses Select for Hide/Show UI by default; while Select is the map button, that one action is ignored
    // when it comes from Select (MapButtonHidesUi = true gives it back).
    internal static class MapKey
    {
        private static MelonPreferences_Entry<string> keyPref, buttonPref;
        private static MelonPreferences_Entry<bool> flyPref, hideUiPref;
        private static MelonPreferences_Entry<float> secondsPref, heightPref;

        private enum State { Idle, Rising, Opening, Open, Falling }
        private static State state = State.Idle;
        private static float t, waitUntil, savedTimeScale = 1f, heroH = 2.3f, startFov, topHeight;
        private static Vector3 startPos, hero;
        private static Quaternion startRot;
        private static GameObject flyGo;
        private static Camera flyCam;
        private static bool hideShowPatched;
        private static float closedAt = -1f;

        public static void Init()
        {
            var cat = MelonPreferences.CreateCategory("MapHaacks", "Map Haacks");
            keyPref = cat.CreateEntry("MapKey", "M", null, "Keyboard key that opens and closes the map", false, false, null);
            buttonPref = cat.CreateEntry("MapButton", "Select", null, "Controller button for the map: Select, L3, R3 or None", false, false, null);
            hideUiPref = cat.CreateEntry("MapButtonHidesUi", false, null, "Let Select also do Masterpiece Reborn's Hide/Show UI (off: Select only opens the map)", false, false, null);
            flyPref = cat.CreateEntry("FlyAway", true, null, "Camera flies up into the map and back down", false, false, null);
            secondsPref = cat.CreateEntry("FlySeconds", 0.7f, null, "How long the flight up (and back down) takes", false, false, null);
            heightPref = cat.CreateEntry("FlyHeightHeroHeights", 60f, null, "How high the camera flies before the map appears, in hero heights", false, false, null);
            PatchHideShow();
            MelonLogger.Msg("map key: " + keyPref.Value + " / " + buttonPref.Value + (flyPref.Value ? ", fly-away on" : ", fly-away off"));
        }

        private static int ButtonIndex()
        {
            switch ((buttonPref.Value ?? "").Trim().ToLowerInvariant())
            {
                case "select": case "back": case "view": case "share": return Pad.Back;
                case "l3": return Pad.L3;
                case "r3": return Pad.R3;
                default: return -1;
            }
        }

        private static bool Pressed()
        {
            try
            {
                KeyCode k = (KeyCode)Enum.Parse(typeof(KeyCode), keyPref.Value, true);
                if (Input.GetKeyDown(k)) return true;
            }
            catch (Exception) { }
            int b = ButtonIndex();
            return b >= 0 && Pad.Pressed(b);
        }

        public static void Update()
        {
            Pad.Update();
            switch (state)
            {
                case State.Idle:
                    if (Pressed() && CanOpen()) Begin();
                    break;
                case State.Rising:
                    t += Time.unscaledDeltaTime / Mathf.Max(0.1f, secondsPref.Value);
                    if (t >= 1f) { t = 1f; Pose(1f); OpenGameMap(); } else Pose(t);
                    break;
                case State.Opening:
                    if (BridgeMod.RealMapOpen) { state = State.Open; EndFlight(); }
                    else if (Time.unscaledTime > waitUntil) { MelonLogger.Msg("map key: the game did not open its map"); state = State.Idle; EndFlight(); }
                    break;
                case State.Open:
                    if (!BridgeMod.RealMapOpen)
                    {
                        if (!flyPref.Value) { state = State.Idle; break; }
                        if (closedAt < 0f) closedAt = Time.unscaledTime;
                        if (ReadyToFall()) { closedAt = -1f; StartFall(); }
                        break;
                    }
                    if (Pressed()) CloseGameMap();
                    break;
                case State.Falling:
                    t -= Time.unscaledDeltaTime / Mathf.Max(0.1f, secondsPref.Value);
                    if (t <= 0f) { state = State.Idle; EndFlight(); } else Pose(t);
                    break;
            }
        }

        // Only while the hero could walk: not in a fight, a menu, a talk or a cutscene.
        private static bool CanOpen()
        {
            string detail;
            if (BridgeMod.RealMapOpen || GameApi.InBattle() || !GameApi.PlayerFree(out detail)) return false;
            return FieldGui() != null;
        }

        private static UnityEngine.Object FieldGui()
        {
            Type t2 = GameApi.Find("FieldGUIManager");
            return t2 != null ? UnityEngine.Object.FindObjectOfType(t2) : null;
        }

        private static void Begin()
        {
            if (!flyPref.Value) { OpenGameMap(); return; }
            Camera main = MainCamera();
            Transform h = GameApi.HeroTransform();
            if (main == null || h == null) { OpenGameMap(); return; }
            hero = h.position;
            heroH = HeroHeight(h);
            startPos = main.transform.position;
            startRot = main.transform.rotation;
            startFov = main.fieldOfView;
            topHeight = Mathf.Max(10f, heightPref.Value) * heroH;
            savedTimeScale = Time.timeScale;
            Time.timeScale = 0f;
            flyGo = new GameObject("MapHaacksFlyAway");
            flyCam = flyGo.AddComponent<Camera>();
            flyCam.CopyFrom(main);
            flyCam.rect = new Rect(0, 0, 1, 1);
            flyCam.targetTexture = null;
            flyCam.depth = 30f;              // over the game's view, under its menus and fades
            flyCam.orthographic = false;
            flyCam.layerCullDistances = new float[32];
            t = 0f;
            state = State.Rising;
            Pose(0f);
        }

        private static void OpenGameMap()
        {
            if (flyGo != null) Time.timeScale = savedTimeScale;   // the game's map fade runs on game time
            try
            {
                UnityEngine.Object gui = FieldGui();
                if (gui == null) throw new Exception("no field screen");
                GameApi.Invoke(gui, null, "TopToMap");
                state = State.Opening;
                waitUntil = Time.unscaledTime + 4f;
                MelonLogger.Msg("map key: opening the map");
            }
            catch (Exception e)
            {
                MelonLogger.Msg("map key: could not open the map: " + (e.InnerException ?? e).Message);
                state = State.Idle;
                EndFlight();
            }
        }

        private static void CloseGameMap()
        {
            try
            {
                Type guiMap = GameApi.Find("GUIMap");
                foreach (UnityEngine.Object o in UnityEngine.Object.FindObjectsOfType(guiMap))
                {
                    if (BridgeMod.Map.Owns(o)) continue;
                    GameApi.Invoke(o, null, "CloseButton");
                    MelonLogger.Msg("map key: closing the map");
                    return;
                }
            }
            catch (Exception e) { MelonLogger.Msg("map key: could not close the map: " + (e.InnerException ?? e).Message); }
        }

        // After the map closes, wait until the hero is back in control before swooping down (the game fades back in meanwhile).
        private static bool ReadyToFall()
        {
            string detail;
            return GameApi.PlayerFree(out detail) || Time.unscaledTime > closedAt + 6f;
        }

        private static void StartFall()
        {
            Camera main = MainCamera();
            if (main == null) { state = State.Idle; return; }
            startPos = main.transform.position;
            startRot = main.transform.rotation;
            startFov = main.fieldOfView;
            Transform h = GameApi.HeroTransform();
            if (h != null) hero = h.position;
            savedTimeScale = Time.timeScale;
            Time.timeScale = 0f;
            flyGo = new GameObject("MapHaacksFlyAway");
            flyCam = flyGo.AddComponent<Camera>();
            flyCam.CopyFrom(main);
            flyCam.rect = new Rect(0, 0, 1, 1);
            flyCam.targetTexture = null;
            flyCam.depth = 30f;
            flyCam.layerCullDistances = new float[32];
            t = 1f;
            state = State.Falling;
            Pose(1f);
        }

        private static void EndFlight()
        {
            if (flyGo != null)
            {
                UnityEngine.Object.Destroy(flyGo);
                flyGo = null; flyCam = null;
                Time.timeScale = savedTimeScale <= 0f ? 1f : savedTimeScale;
            }
        }

        // t 0 = the game's camera, 1 = straight down over the hero, north up, with a narrowed lens so the view flattens like a map.
        private static void Pose(float k)
        {
            if (flyCam == null) return;
            float e = k * k * (3f - 2f * k);
            float fov = Mathf.Lerp(startFov, 20f, e);
            float wideHalf = topHeight * Mathf.Tan(30f * Mathf.Deg2Rad);
            float height = wideHalf / Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
            Quaternion top = Quaternion.Euler(90f, Mathf.LerpAngle(startRot.eulerAngles.y, 0f, e), 0f);
            flyCam.transform.position = Vector3.Lerp(startPos, hero + Vector3.up * height, e);
            flyCam.transform.rotation = Quaternion.Slerp(startRot, top, Mathf.Clamp01(e * 1.4f));
            flyCam.fieldOfView = fov;
            flyCam.farClipPlane = Mathf.Max(flyCam.farClipPlane, height * 3f);
        }

        private static Camera MainCamera()
        {
            foreach (Camera c in Camera.allCameras) if (c.name == "a main") return c;
            return Camera.main;
        }

        private static float HeroHeight(Transform h)
        {
            Bounds b = new Bounds(h.position, Vector3.zero);
            bool any = false;
            foreach (SkinnedMeshRenderer r in h.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            return any && b.size.y > 0.5f ? b.size.y : 2.3f;
        }

        // Masterpiece Reborn's Hide/Show UI (action 3) answers "not pressed" while it comes from the map button.
        private static void PatchHideShow()
        {
            if (hideShowPatched) return;
            hideShowPatched = true;
            try
            {
                Type ib = GameApi.Find("DQ8MR.Mods.Toolkit.InputBindings");
                if (ib == null) return;
                var harmony = new HarmonyLib.Harmony("maphaacks.mapkey");
                HarmonyLib.HarmonyMethod pre = new HarmonyLib.HarmonyMethod(typeof(MapKey).GetMethod("NoHideShow", BindingFlags.Static | BindingFlags.NonPublic));
                int n = 0;
                foreach (MethodInfo m in ib.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (m.ReturnType != typeof(bool)) continue;
                    if (m.Name != "Read" && m.Name != "ReadMasked" && m.Name != "ReadRaw" && m.Name != "Held" && m.Name != "Down") continue;
                    ParameterInfo[] ps = m.GetParameters();
                    if (ps.Length == 0 || !ps[0].ParameterType.IsEnum) continue;
                    harmony.Patch(m, pre);
                    n++;
                }
                MelonLogger.Msg("map key: watching " + n + " Masterpiece Reborn button checks for Hide/Show UI");
            }
            catch (Exception e) { MelonLogger.Msg("map key: Hide/Show UI not taken over: " + e.Message); }
        }

        private static bool NoHideShow(object[] __args, ref bool __result)
        {
            if (hideUiPref == null || hideUiPref.Value || __args == null || __args.Length == 0) return true;
            if (Convert.ToInt32(__args[0]) != 3 || ButtonIndex() != Pad.Back) return true;
            if (!Pad.Held(Pad.Back)) return true;
            __result = false;
            return false;
        }
    }

    // The controller through Masterpiece Reborn's SDL reader (it polls once per frame), Unity's joystick buttons without it.
    internal static class Pad
    {
        public const int Back = 4, L3 = 7, R3 = 8;
        private static bool tried;
        private static MethodInfo tick, available, button;
        private static readonly object[] two = new object[2];

        public static void Update()
        {
            if (!tried)
            {
                tried = true;
                Type sdl = GameApi.Find("DQ8MR.Mods.Toolkit.SdlController");
                if (sdl != null)
                {
                    const BindingFlags S = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
                    tick = sdl.GetMethod("Tick", S);
                    available = sdl.GetMethod("get_Available", S);
                    button = sdl.GetMethod("Button", S, null, new[] { typeof(int), typeof(int) }, null);
                }
            }
            try { if (tick != null) tick.Invoke(null, null); } catch (Exception) { tick = null; }
        }

        private static bool Sdl
        {
            get { try { return available != null && button != null && (bool)available.Invoke(null, null); } catch (Exception) { return false; } }
        }

        public static bool Held(int b) { return Read(b, 0); }
        public static bool Pressed(int b) { return Read(b, 1); }

        private static bool Read(int b, int phase)
        {
            if (Sdl)
            {
                two[0] = b; two[1] = phase;
                try { return (bool)button.Invoke(null, two); } catch (Exception) { return false; }
            }
            int unity = b == Back ? 6 : b == L3 ? 8 : b == R3 ? 9 : -1;
            if (unity < 0) return false;
            KeyCode k = KeyCode.JoystickButton0 + unity;
            return phase == 1 ? Input.GetKeyDown(k) : Input.GetKey(k);
        }
    }
}
