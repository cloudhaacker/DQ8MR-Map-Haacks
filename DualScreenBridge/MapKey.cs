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

        private enum State { Idle, Rising, Opening, FadingIn, Open, FadingOut, Closing, Falling }
        private static State state = State.Idle;
        private static float t, alpha, stamp, savedTimeScale = 1f, heroH = 2.3f, startFov, topDist;
        private static Vector3 startPos, target;
        private static Quaternion startRot;
        private static GameObject flyGo;
        private static Camera flyCam;
        private static RenderTexture flyRt;
        private static bool hideShowPatched, closeOwn, paused;
        private const float FadeSeconds = 0.25f, MapSettle = 0.7f, TopFov = 20f;
        private static MelonPreferences_Entry<float> settlePref;

        public static void Init()
        {
            var cat = MelonPreferences.CreateCategory("MapHaacks", "Map Haacks");
            keyPref = cat.CreateEntry("MapKey", "M", null, "Keyboard key that opens and closes the map", false, false, null);
            buttonPref = cat.CreateEntry("MapButton", "Select", null, "Controller button for the map: Select, L3, R3 or None", false, false, null);
            hideUiPref = cat.CreateEntry("MapButtonHidesUi", false, null, "Let Select also do Masterpiece Reborn's Hide/Show UI (off: Select only opens the map)", false, false, null);
            flyPref = cat.CreateEntry("FlyAway", true, null, "Camera flies up into the map and back down", false, false, null);
            secondsPref = cat.CreateEntry("FlySeconds", 0.8f, null, "How long the flight up (and back down) takes", false, false, null);
            heightPref = cat.CreateEntry("FlyHeightHeroHeights", 60f, null, "On the field, how much ground the top view shows, in hero heights", false, false, null);
            settlePref = cat.CreateEntry("MapSettleSeconds", 0.7f, null, "How long the game's map gets to appear behind the top view before the crossfade", false, false, null);
            PatchHideShow();
            PatchClose();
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

        // Open:  rise (game paused) -> top view held while the game opens its map behind it -> quick crossfade into the map.
        // Close: quick crossfade from the map to the top view -> the game closes its map behind it -> swoop back down.
        public static void Update()
        {
            Pad.Update();
            float dt = Time.unscaledDeltaTime, fly = Mathf.Max(0.1f, secondsPref.Value);
            switch (state)
            {
                case State.Idle:
                    if (Pressed() && CanOpen()) Begin();
                    break;
                case State.Rising:
                    t = Mathf.Min(1f, t + dt / fly);
                    Pose(t);
                    if (t >= 1f) OpenGameMap();
                    break;
                case State.Opening:
                    Pose(1f);
                    if (BridgeMod.RealMapOpen) { if (stamp < 0f) stamp = Time.unscaledTime; }
                    if (stamp >= 0f && Time.unscaledTime - stamp > Mathf.Max(0f, settlePref.Value)) state = State.FadingIn;
                    else if (stamp < 0f && Time.unscaledTime > openDeadline) { MelonLogger.Msg("map key: the game did not open its map"); EndFlight(); state = State.Idle; }
                    break;
                case State.FadingIn:
                    Pose(1f);
                    alpha -= dt / FadeSeconds;
                    if (alpha <= 0f) { EndFlight(); state = State.Open; }
                    break;
                case State.Open:
                    if (!BridgeMod.RealMapOpen)
                    {
                        // Closed some way we did not catch: show the top view at once and come down from there.
                        if (flyPref.Value && StartTopView()) { alpha = 1f; state = State.Closing; stamp = Time.unscaledTime; }
                        else state = State.Idle;
                        break;
                    }
                    if (Pressed()) BeginClose();
                    break;
                case State.FadingOut:
                    Pose(1f);
                    alpha += dt / FadeSeconds;
                    if (alpha >= 1f) { alpha = 1f; CloseGameMap(); state = State.Closing; stamp = Time.unscaledTime; }
                    break;
                case State.Closing:
                    Pose(1f);
                    string detail;
                    if (!BridgeMod.RealMapOpen && (GameApi.PlayerFree(out detail) || Time.unscaledTime - stamp > 6f)) StartFall();
                    else if (BridgeMod.RealMapOpen && Time.unscaledTime - stamp > 4f) { MelonLogger.Msg("map key: the map did not close"); EndFlight(); state = State.Open; }
                    break;
                case State.Falling:
                    t = Mathf.Max(0f, t - dt / fly);
                    Pose(t);
                    if (t <= 0f) { EndFlight(); state = State.Idle; }
                    break;
            }
        }

        private static float openDeadline;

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
            if (!flyPref.Value || !StartTopView()) { OpenGameMap(); return; }
            Pause(true);
            alpha = 1f;
            t = 0f;
            state = State.Rising;
            MelonLogger.Msg(string.Format("map key: flying up ({0:0} units above the {1})", topDist, Mathf.Approximately(target.x, startPos.x) ? "hero" : "area"));
            Pose(0f);
        }

        // Our camera, drawn over everything (OnGUI) from a picture, so it can fade over the game's map.
        private static bool StartTopView()
        {
            Camera main = MainCamera();
            Transform h = GameApi.HeroTransform();
            if (main == null || h == null) { MelonLogger.Msg("map key: no fly-away (" + (main == null ? "no game camera" : "hero not found") + ")"); return false; }
            heroH = HeroHeight(h);
            startPos = main.transform.position;
            startRot = main.transform.rotation;
            startFov = main.fieldOfView;
            FrameTheArea(h.position);
            if (flyGo == null)
            {
                flyGo = new GameObject("MapHaacksFlyAway");
                flyCam = flyGo.AddComponent<Camera>();
            }
            flyCam.CopyFrom(main);
            flyCam.rect = new Rect(0, 0, 1, 1);
            flyCam.orthographic = false;
            flyCam.layerCullDistances = new float[32];
            flyCam.depth = -50f;
            flyCam.enabled = false;   // drawn by hand into flyRt, shown by OnGUI
            int w = Mathf.Max(64, Screen.width), hgt = Mathf.Max(64, Screen.height);
            if (flyRt == null || flyRt.width != w || flyRt.height != hgt)
            {
                if (flyRt != null) { flyRt.Release(); UnityEngine.Object.Destroy(flyRt); }
                flyRt = new RenderTexture(w, hgt, 24, RenderTextureFormat.ARGB32);
                flyRt.antiAliasing = 2;
            }
            flyCam.targetTexture = flyRt;
            flyCam.aspect = (float)w / hgt;
            return true;
        }

        // Where the top view looks and from how far: a town or dungeon is framed whole and centred, like the game's area map;
        // on the field the view centres on the hero and shows FlyHeightHeroHeights of ground.
        private static void FrameTheArea(Vector3 hero)
        {
            float aspect = Screen.height > 0 ? (float)Screen.width / Screen.height : 16f / 9f;
            float tanHalf = Mathf.Tan(TopFov * 0.5f * Mathf.Deg2Rad);
            bool field = false;
            try { field = Convert.ToInt32(GameApi.MapNo()) == 27; } catch (Exception) { }
            Bounds area;
            if (!field && PlaceBounds(hero, out area))
            {
                target = new Vector3(area.center.x, hero.y, area.center.z);
                float halfZ = area.size.z * 0.55f, halfX = area.size.x * 0.55f / aspect;
                topDist = Mathf.Max(halfZ, halfX, heroH * 6f) / tanHalf;
            }
            else
            {
                target = hero;
                topDist = Mathf.Max(10f, heightPref.Value) * heroH * Mathf.Tan(30f * Mathf.Deg2Rad) / tanHalf;
            }
        }

        // The ground the place covers: renderers near the hero, leaving out sky domes and other giant backdrops.
        private static bool PlaceBounds(Vector3 hero, out Bounds area)
        {
            area = new Bounds(hero, Vector3.zero);
            bool any = false;
            float reach = heroH * 200f, giant = heroH * 150f;
            foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy || r is ParticleSystemRenderer) continue;
                Bounds b = r.bounds;
                if (b.size.x > giant || b.size.z > giant) continue;
                string n = r.name.ToLowerInvariant();
                if (n.Contains("sky") || n.StartsWith("back") || n.Contains("farthest") || n.StartsWith("sea")) continue;
                Vector3 d = b.center - hero; d.y = 0f;
                if (d.magnitude > reach) continue;
                if (!any) { area = b; any = true; } else area.Encapsulate(b);
            }
            return any && area.size.x > heroH * 4f;
        }

        private static void Pause(bool on)
        {
            if (on == paused) return;
            paused = on;
            if (on) { savedTimeScale = Time.timeScale; Time.timeScale = 0f; }
            else Time.timeScale = savedTimeScale <= 0f ? 1f : savedTimeScale;
        }

        private static void OpenGameMap()
        {
            Pause(false);   // the game's map opening runs on game time
            try
            {
                UnityEngine.Object gui = FieldGui();
                if (gui == null) throw new Exception("no field screen");
                GameApi.Invoke(gui, null, "TopToMap");
                state = flyGo != null ? State.Opening : State.Open;
                stamp = -1f;
                openDeadline = Time.unscaledTime + 4f;
                MelonLogger.Msg("map key: opening the map");
            }
            catch (Exception e)
            {
                MelonLogger.Msg("map key: could not open the map: " + (e.InnerException ?? e).Message);
                EndFlight();
                state = State.Idle;
            }
        }

        private static void BeginClose()
        {
            if (flyPref.Value && StartTopView()) { alpha = 0f; state = State.FadingOut; }
            else CloseGameMap();
        }

        private static void CloseGameMap()
        {
            try
            {
                Type guiMap = GameApi.Find("GUIMap");
                foreach (UnityEngine.Object o in UnityEngine.Object.FindObjectsOfType(guiMap))
                {
                    if (BridgeMod.Map.Owns(o)) continue;
                    closeOwn = true;
                    try { GameApi.Invoke(o, null, "CloseButton"); } finally { closeOwn = false; }
                    MelonLogger.Msg("map key: closing the map");
                    return;
                }
            }
            catch (Exception e) { MelonLogger.Msg("map key: could not close the map: " + (e.InnerException ?? e).Message); }
        }

        private static void StartFall()
        {
            Camera main = MainCamera();
            if (main == null || flyCam == null) { EndFlight(); state = State.Idle; return; }
            startPos = main.transform.position;
            startRot = main.transform.rotation;
            startFov = main.fieldOfView;
            Pause(true);
            t = 1f;
            state = State.Falling;
        }

        private static void EndFlight()
        {
            alpha = 0f;
            if (flyGo != null) { UnityEngine.Object.Destroy(flyGo); flyGo = null; flyCam = null; }
            Pause(false);
        }

        // t 0 = the game's camera, 1 = straight down over the area, north up, with a narrowed lens so the view flattens like a map.
        private static void Pose(float k)
        {
            if (flyCam == null) return;
            float e = k * k * (3f - 2f * k);
            float fov = Mathf.Lerp(startFov, TopFov, e);
            float dist = topDist * Mathf.Tan(TopFov * 0.5f * Mathf.Deg2Rad) / Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
            Quaternion top = Quaternion.Euler(90f, Mathf.LerpAngle(startRot.eulerAngles.y, 0f, e), 0f);
            flyCam.transform.position = Vector3.Lerp(startPos, target + Vector3.up * dist, e);
            flyCam.transform.rotation = Quaternion.Slerp(startRot, top, Mathf.Clamp01(e * 1.4f));
            flyCam.fieldOfView = fov;
            flyCam.farClipPlane = Mathf.Max(1000f, dist * 3f);
            flyCam.Render();
        }

        // Drawn after every camera, so it covers the game's view, menus and the map itself while it fades.
        public static void OnGUI()
        {
            if (flyRt == null || flyGo == null || alpha <= 0f || Event.current.type != EventType.Repaint) return;
            GUI.depth = -1000;
            GUI.color = new Color(1f, 1f, 1f, Mathf.Clamp01(alpha));
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), flyRt, ScaleMode.StretchToFill, false);
            GUI.color = Color.white;
        }

        // The map's own close (its button, B) runs our fade first, then the close.
        private static void PatchClose()
        {
            try
            {
                Type guiMap = GameApi.Find("GUIMap");
                if (guiMap == null) return;
                var harmony = new HarmonyLib.Harmony("maphaacks.mapclose");
                HarmonyLib.HarmonyMethod pre = new HarmonyLib.HarmonyMethod(typeof(MapKey).GetMethod("BeforeClose", BindingFlags.Static | BindingFlags.NonPublic));
                foreach (string name in new[] { "CloseButton", "OnClickPhysicalBackButton" })
                {
                    MethodInfo m = guiMap.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (m != null) harmony.Patch(m, pre);
                }
            }
            catch (Exception e) { MelonLogger.Msg("map key: map close not hooked: " + e.Message); }
        }

        private static bool BeforeClose(object __instance)
        {
            if (closeOwn || state != State.Open || !flyPref.Value || BridgeMod.Map.Owns(__instance)) return true;
            BeginClose();
            return state != State.FadingOut;   // our fade runs first and closes the map itself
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
