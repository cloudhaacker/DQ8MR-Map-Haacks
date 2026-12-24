using System;
using System.Collections.Generic;
using MelonLoader;
using UnityEngine;

namespace MapCamera
{
    // Phase 9 test, no map yet: one key lifts a camera from where the game's camera is up over the hero until it looks straight
    // down (turned like the game's maps), narrowing the lens on the way so the view flattens like a map; the same key flies it back to exactly where it
    // started and hands the screen back. The game holds still meanwhile, like photo mode. At the top: WASD, arrows or
    // the left stick move over the land (0.7.3), wheel, Z/X or the triggers change the height, C goes back over the hero, O fog.
    public partial class MapCameraMod
    {
        private MelonPreferences_Entry<string> flyKey;
        private MelonPreferences_Entry<float> flyHeight, flySeconds;
        private MelonPreferences_Entry<bool> flyNorthUp;
        private int flyState;           // 0 off, 1 rising, 2 at the top, 3 coming back
        private float flyT, flyTopHeight, flyHeroH, flyStartFov, flySavedTimeScale = 1f;
        private Vector3 flyStartPos, flyHero, flyPan;        // flyPan: moved away from the hero at the top
        private Quaternion flyStartRot;
        private GameObject flyGo;
        private Camera flyCam;
        private bool flySavedFog, flyFogOn = true;
        private float flyLongest;
        private CameraKeeper flyKeeper;

        private void FlyPrefs(MelonPreferences_Category cat)
        {
            flyKey = cat.CreateEntry("FlyTestKey", "F5", null, "Fly-away test: camera up to a bird's-eye view and back (no map yet)", false, false, null);
            flyHeight = cat.CreateEntry("FlyHeightHeroHeights", 150f, null, "How high the fly test goes, in hero heights", false, false, null);
            flySeconds = cat.CreateEntry("FlySeconds", 1.5f, null, "How long the flight up (and back) takes", false, false, null);
            flyNorthUp = cat.CreateEntry("FlyNorthUp", true, null, "Turn on the way up so the view lies like the game's own map (Farebury at the top)", false, false, null);
        }

        // True while the fly test owns the screen.
        private bool FlyUpdate()
        {
            if (flyState == 0)
            {
                if (Pressed(flyKey.Value)) FlyStart();
                return flyState != 0;
            }
            float dt = Time.unscaledDeltaTime;
            if (flyCam == null || MainCamera() == null) { FlyEnd(); return false; }
            Pad.Update();
            if (flyState == 2)
            {
                float wheel = Input.mouseScrollDelta.y + (Input.GetKey(KeyCode.Z) ? 5f * dt : 0f) - (Input.GetKey(KeyCode.X) ? 5f * dt : 0f)
                    + (Pad.Axis(5) - Pad.Axis(4)) * 5f * dt;
                FlyMove(dt);
                if (wheel != 0f) flyTopHeight = Mathf.Clamp(flyTopHeight * Mathf.Pow(0.9f, wheel), flyHeroH * 10f, flyHeroH * 2000f);
                if (Input.GetKeyDown(KeyCode.O)) { flyFogOn = !flyFogOn; RenderSettings.fog = flyFogOn && flySavedFog; }
                if (Pressed(flyKey.Value)) { flyState = 3; flyT = 1f; }
            }
            else
            {
                flyT += (flyState == 1 ? 1f : -1f) * dt / Mathf.Max(0.1f, flySeconds.Value);
                if (flyT >= 1f && flyState == 1) { flyT = 1f; flyState = 2; }
                if (flyT <= 0f && flyState == 3) { FlyEnd(); return true; }
                if (dt > flyLongest) flyLongest = dt;
            }
            FlyPose(flyT);
            return true;
        }

        // Moves over the land at the top: most of a screen a second at any height, Shift three times as fast.
        private void FlyMove(float dt)
        {
            float x = Pad.Axis(0), y = Pad.Axis(1);
            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) x += 1f;
            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) x -= 1f;
            if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) y += 1f;
            if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) y -= 1f;
            if (Input.GetKeyDown(KeyCode.C) || Pad.Pressed(Pad.R3)) flyPan = Vector3.zero;
            Vector2 way = Vector2.ClampMagnitude(new Vector2(x, y), 1f);
            if (way == Vector2.zero) return;
            float speed = flyTopHeight * 0.8f * (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) ? 3f : 1f);
            Vector3 up = flyCam.transform.up, right = flyCam.transform.right;       // straight down: the screen's up lies on the ground
            up.y = right.y = 0f;
            flyPan = Vector3.ClampMagnitude(flyPan + (right.normalized * way.x + up.normalized * way.y) * speed * Mathf.Min(dt, 0.1f), 6000f);
        }

        private void FlyStart()
        {
            Camera main = MainCamera();
            if (main == null) { MelonLogger.Warning("MapCamera: no game camera found"); return; }
            float feet;
            HeroBody(main, out flyHero, out feet, out flyHeroH);
            flyHero.y = feet;
            flyStartPos = main.transform.position;
            flyStartRot = main.transform.rotation;
            flyStartFov = main.fieldOfView;
            flyTopHeight = Mathf.Max(10f, flyHeight.Value) * flyHeroH;

            if (!inputBlockReady) { inputBlockReady = true; try { InputBlock.Install(); } catch (Exception e) { MelonLogger.Warning("MapCamera: input block failed: " + e.Message); } }
            InputBlock.On = true;
            flySavedTimeScale = Time.timeScale;
            Time.timeScale = 0f;
            LockPad(true);
            flySavedFog = RenderSettings.fog;
            flyFogOn = true;

            flyKeeper = CameraKeeper.Take(main);
            flyGo = new GameObject("MapCameraFlyTest");
            flyCam = flyGo.AddComponent<Camera>();
            flyCam.CopyFrom(main);
            flyCam.rect = new Rect(0, 0, 1, 1);
            flyCam.depth = 90f;
            flyCam.targetTexture = null;
            flyCam.orthographic = false;
            flyPan = Vector3.zero;
            flyT = 0f;
            flyLongest = 0f;
            flyState = 1;
            FlyPose(0f);
            MelonLogger.Msg(string.Format("MapCamera: fly test up from {0} (camera fov {1:0}, hero height {2:0.00})", flyStartPos, flyStartFov, flyHeroH));
        }

        // t 0 = the game's own camera, 1 = straight down over the hero at the top height.
        private void FlyPose(float t)
        {
            float e = t * t * (3f - 2f * t);                       // ease in and out
            float topFov = 20f;
            float fov = Mathf.Lerp(flyStartFov, topFov, e);
            // The top position: high enough that the narrow lens shows the same ground as a wide lens at flyTopHeight.
            float wideHalf = flyTopHeight * Mathf.Tan(30f * Mathf.Deg2Rad);
            float height = wideHalf / Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
            float startYaw = flyStartRot.eulerAngles.y;
            float yaw = flyNorthUp.Value ? Mathf.LerpAngle(startYaw, 180f, e) : startYaw;
            Quaternion top = Quaternion.Euler(90f, yaw, 0f);
            Vector3 topPos = flyHero + flyPan + Vector3.up * height;
            flyCam.transform.position = Vector3.Lerp(flyStartPos, topPos, e);
            flyCam.transform.rotation = Quaternion.Slerp(flyStartRot, top, Mathf.Clamp01(e * 1.4f));
            flyCam.fieldOfView = fov;
            FlySky(e > 0.5f);
            flyCam.farClipPlane = Mathf.Max(flyCam.farClipPlane, height * 3f);
            flyCam.layerCullDistances = new float[32];
        }

        // Pieces of the sky dome hang in the picture from high up; off for the upper half of the flight.
        private readonly List<Renderer> flySkyOff = new List<Renderer>();
        private bool flySkyHidden;
        private void FlySky(bool hide)
        {
            if (hide == flySkyHidden) return;
            flySkyHidden = hide;
            if (hide)
            {
                foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
                {
                    string n = r.name.ToLowerInvariant();
                    if (r.enabled && (n.StartsWith("back") || n.Contains("farthest") || n.Contains("sky"))) { r.enabled = false; flySkyOff.Add(r); }
                }
                return;
            }
            foreach (Renderer r in flySkyOff) if (r != null) r.enabled = true;
            flySkyOff.Clear();
        }

        private void FlyEnd()
        {
            flyState = 0;
            FlySky(false);
            if (flyGo != null) UnityEngine.Object.Destroy(flyGo);
            flyGo = null; flyCam = null;
            Time.timeScale = flySavedTimeScale;
            RenderSettings.fog = flySavedFog;
            LockPad(false);
            if (flyKeeper != null) { flyKeeper.Restore(); flyKeeper = null; }
            releaseWait = true;   // the input block lifts once the keys are let go (shared with photo mode)
            MelonLogger.Msg(string.Format("MapCamera: fly test back down; slowest frame in flight {0:0} ms", flyLongest * 1000f));
        }

        private void FlyGUI()
        {
            if (flyState != 2) return;
            string text = "FLY TEST  " + flyKey.Value + " back down   WASD / left stick move (Shift faster, C hero)   wheel or Z/X height (" + (flyTopHeight / Mathf.Max(0.01f, flyHeroH)).ToString("0") + " hero heights)   O fog " + (flyFogOn ? "on" : "off");
            float lineH = hudStyle.fontSize * 1.5f;
            float w = hudStyle.fontSize * 0.55f * text.Length + 24f;
            GUI.color = new Color(0f, 0f, 0f, 0.5f);
            GUI.DrawTexture(new Rect(8, 8, w, lineH + 8), Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(new Rect(16, 12, w, lineH), text, hudStyle);
        }
    }
}
