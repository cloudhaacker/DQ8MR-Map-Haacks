using System;
using System.Collections.Generic;
using System.IO;
using MelonLoader;
using UnityEngine;

namespace MapCamera
{
    // Photo mode: the game holds still (time stopped, the game's pad locked) while our orthographic camera takes over the screen
    // and is steered by keyboard and mouse; one key saves exactly the framed view at full resolution. Keys are listed in HelpLines.
    public partial class MapCameraMod
    {
        private bool photoOn, inputBlockReady;
        private readonly List<Behaviour> photoOff = new List<Behaviour>();
        private readonly List<Renderer> backdropHidden = new List<Renderer>();
        private bool backdropOff;
        private GameObject photoGo;
        private Camera photoCam;
        private Vector3 focus;
        private float yaw, tilt, viewHalf, cutY, floorY, heroH, feetY;
        private bool cutOn, floorOn, helpOn = true, hudOn = true;
        private readonly List<Renderer> photoHidden = new List<Renderer>();
        private readonly List<Renderer> floorHidden = new List<Renderer>();
        private float savedTimeScale = 1f, savedLodBias;
        private bool savedFog;
        private int savedMaxLod;
        private string lastSaved = "";
        private GUIStyle hudStyle;

        private static readonly string[] HelpLines =
        {
            "MOVE      W A S D / arrow keys      (hold Shift = fast, Ctrl = slow)",
            "ZOOM      mouse wheel  or  Z (in) / X (out)",
            "TURN      Q / E      snap to the nearest 45 degrees: N",
            "TILT      R (lean more) / F (back toward straight down)",
            "CEILING   C on/off,  T (raise) / G (lower)",
            "FLOOR     V hides everything below the hero's floor,  Y / B move it",
            "RESET     Backspace (back over the hero, straight down)",
            "PICTURE   F9 saves the framed view at full size",
            "BACKDROP  J hides the sky, sea and far scenery",
            "SCREEN    H help on/off,  U all text on/off",
            "LEAVE     F7",
            "",
            "CONTROLLER  left stick move, right stick turn and tilt, triggers zoom, L3 fast on/off, R3 snap turn",
            "            A picture,  B leave,  Y ceiling on/off (D-pad up/down moves it),  X floor on/off (L1/R1 move it)",
            "            Back reset,  Start help,  D-pad left backdrop,  D-pad right all text.  L3 + R3 together enters/leaves",
        };
        private bool padFast, releaseWait;
        private CameraKeeper photoKeeper;
        private int keepFrame;

        // Runs before the other keys; true while photo mode owns the keyboard.
        private bool PhotoUpdate()
        {
            Pad.Update();
            // Both stick clicks together, the second one pressed now.
            bool padToggle = Pad.Held(Pad.L3) && Pad.Held(Pad.R3) && (Pad.Pressed(Pad.L3) || Pad.Pressed(Pad.R3));
            if (!photoOn)
            {
                // The game keeps not seeing the controller until the buttons that left photo mode are let go.
                if (releaseWait && !Pad.AnyHeld()) { releaseWait = false; InputBlock.On = false; }
                if (Pressed(photoKey.Value) || padToggle) PhotoEnter();
                return photoOn;
            }
            if (Pressed(photoKey.Value) || padToggle || Pad.Pressed(Pad.B)) { PhotoExit(); return true; }
            Steer(Time.unscaledDeltaTime);
            if (Pressed(topKey.Value) || Pad.Pressed(Pad.A)) PhotoSave();
            return true;
        }

        private void PhotoEnter()
        {
            Camera main = MainCamera();
            if (main == null) { MelonLogger.Warning("MapCamera: no game camera found"); return; }
            Vector3 heroAt;
            HeroBody(main, out heroAt, out feetY, out heroH);
            focus = new Vector3(heroAt.x, feetY, heroAt.z);
            yaw = 0f; tilt = 0f;
            viewHalf = 12f * heroH;
            cutY = feetY + cutHeights.Value * heroH;
            floorY = feetY - 0.25f * heroH;
            cutOn = false; floorOn = false;

            if (!inputBlockReady) { inputBlockReady = true; try { InputBlock.Install(); } catch (Exception e) { MelonLogger.Warning("MapCamera: input block failed: " + e.Message); } }
            InputBlock.On = true;
            photoHidden.Clear();
            photoOff.Clear();
            if (hideCharacters.Value)
            {
                HideCharacters(photoHidden);
                // Blob shadows are projectors, not renderers.
                foreach (Projector p in UnityEngine.Object.FindObjectsOfType<Projector>())
                    if (p.enabled) { p.enabled = false; photoOff.Add(p); }
            }
            savedTimeScale = Time.timeScale;
            Time.timeScale = 0f;
            LockPad(true);
            savedFog = RenderSettings.fog;
            savedLodBias = QualitySettings.lodBias;
            savedMaxLod = QualitySettings.maximumLODLevel;
            RenderSettings.fog = false;
            QualitySettings.lodBias = 100f;
            QualitySettings.maximumLODLevel = 0;

            photoKeeper = CameraKeeper.Take(main);
            Camera.onPreCull -= PhotoPreCull;
            Camera.onPreCull += PhotoPreCull;
            photoGo = new GameObject("MapCameraPhotoMode");
            photoCam = photoGo.AddComponent<Camera>();
            photoCam.CopyFrom(main);
            photoCam.orthographic = true;
            photoCam.rect = new Rect(0, 0, 1, 1);
            photoCam.depth = 90f;
            photoCam.targetTexture = null;
            photoCam.layerCullDistances = new float[32];
            photoCam.useOcclusionCulling = false;
            photoCam.clearFlags = CameraClearFlags.SolidColor;
            photoCam.backgroundColor = Color.black;
            photoOn = true;
            Place.Now(outDir);
            MelonLogger.Msg(string.Format("MapCamera: photo mode on (hero height {0:0.00}, feet at {1:0.0})", heroH, feetY));
        }

        private void PhotoExit()
        {
            photoOn = false;
            releaseWait = true;
            SetFloorHide(false);
            SetBackdrop(false);
            foreach (Behaviour b in photoOff) if (b != null) b.enabled = true;
            photoOff.Clear();
            foreach (Renderer r in photoHidden) if (r != null) r.enabled = true;
            photoHidden.Clear();
            if (photoGo != null) UnityEngine.Object.Destroy(photoGo);
            photoGo = null; photoCam = null;
            Time.timeScale = savedTimeScale;
            LockPad(false);
            Camera.onPreCull -= PhotoPreCull;
            if (photoKeeper != null) { photoKeeper.Restore(); photoKeeper = null; }
            RenderSettings.fog = savedFog;
            QualitySettings.lodBias = savedLodBias;
            QualitySettings.maximumLODLevel = savedMaxLod;
            MelonLogger.Msg("MapCamera: photo mode off");
        }

        // The game's own pad (keyboard and controller both feed it) stops reaching the hero while the camera is steered.
        private static void LockPad(bool on)
        {
            try
            {
                object pad = Game.Invoke(null, Game.Find("mloop"), "GetMainGamePad");
                if (pad != null) pad.GetType().GetMethod("KeyLock").Invoke(pad, new object[] { on });
            }
            catch (Exception e) { MelonLogger.Msg("MapCamera: could not lock the game's pad: " + e.Message); }
        }

        private static bool Held(KeyCode k) { return Input.GetKey(k); }
        private static bool Down(KeyCode k) { return Input.GetKeyDown(k); }

        private void Steer(float dt)
        {
            if (photoCam == null) { PhotoExit(); return; }
            float speed = Held(KeyCode.LeftShift) || Held(KeyCode.RightShift) ? 3f : (Held(KeyCode.LeftControl) || Held(KeyCode.RightControl) ? 0.25f : 1f);

            Quaternion turn = Quaternion.Euler(0f, yaw, 0f);
            Vector3 right = turn * Vector3.right, ahead = turn * Vector3.forward;
            float pan = viewHalf * 1.2f * speed * dt;
            if (Held(KeyCode.W) || Held(KeyCode.UpArrow)) focus += ahead * pan;
            if (Held(KeyCode.S) || Held(KeyCode.DownArrow)) focus -= ahead * pan;
            if (Held(KeyCode.D) || Held(KeyCode.RightArrow)) focus += right * pan;
            if (Held(KeyCode.A) || Held(KeyCode.LeftArrow)) focus -= right * pan;

            // Controller: sticks move and turn, triggers zoom.
            float lx = Pad.Axis(0), ly = Pad.Axis(1), rx = Pad.Axis(2), ry = Pad.Axis(3);
            if (Pad.Pressed(Pad.L3) && !Pad.Held(Pad.R3)) padFast = !padFast;
            float padSpeed = (padFast ? 3f : 1f) * pan / Mathf.Max(0.0001f, speed);
            focus += (right * lx + ahead * ly) * padSpeed;
            yaw += rx * 90f * dt;
            tilt -= ry * 40f * dt;
            if (Pad.Pressed(Pad.R3) && !Pad.Held(Pad.L3)) yaw = Mathf.Round(yaw / 45f) * 45f;

            float wheel = Input.mouseScrollDelta.y + (Pad.Axis(5) - Pad.Axis(4)) * 10f * dt;
            if (Held(KeyCode.Z)) wheel += 2f * speed * dt * 5f;
            if (Held(KeyCode.X)) wheel -= 2f * speed * dt * 5f;
            if (wheel != 0f) viewHalf = Mathf.Clamp(viewHalf * Mathf.Pow(0.88f, wheel), heroH * 0.5f, heroH * 2000f);

            if (Held(KeyCode.Q)) yaw -= 60f * speed * dt;
            if (Held(KeyCode.E)) yaw += 60f * speed * dt;
            if (Down(KeyCode.N)) yaw = Mathf.Round(yaw / 45f) * 45f;
            yaw = Mathf.Repeat(yaw, 360f);
            if (Held(KeyCode.R)) tilt += 30f * speed * dt;
            if (Held(KeyCode.F)) tilt -= 30f * speed * dt;
            tilt = Mathf.Clamp(tilt, 0f, 75f);

            if (Down(KeyCode.C) || Pad.Pressed(Pad.Y)) cutOn = !cutOn;
            if (Held(KeyCode.T) || Pad.Held(Pad.Up)) cutY += heroH * speed * dt;
            if (Held(KeyCode.G) || Pad.Held(Pad.Down)) cutY -= heroH * speed * dt;
            if (Down(KeyCode.V) || Pad.Pressed(Pad.X)) SetFloorHide(!floorOn);
            bool floorUp = Held(KeyCode.Y) || Pad.Held(Pad.R1), floorDown = Held(KeyCode.B) || Pad.Held(Pad.L1);
            if (floorUp || floorDown)
            {
                floorY += (floorUp ? 1f : -1f) * heroH * speed * dt;
                if (floorOn) { SetFloorHide(false); SetFloorHide(true); }
            }
            if (Down(KeyCode.Backspace) || Pad.Pressed(Pad.Back))
            {
                Vector3 heroAt;
                HeroBody(MainCamera() ?? photoCam, out heroAt, out feetY, out heroH);
                focus = new Vector3(heroAt.x, feetY, heroAt.z);
                yaw = 0f; tilt = 0f;
            }
            if (Down(KeyCode.J) || Pad.Pressed(Pad.Left)) SetBackdrop(!backdropOff);
            if (Down(KeyCode.H) || Pad.Pressed(Pad.Start)) helpOn = !helpOn;
            if (Down(KeyCode.U) || Pad.Pressed(Pad.Right)) hudOn = !hudOn;

            KeepHidden();
            float aspect = Screen.height > 0 ? (float)Screen.width / Screen.height : 1f;
            Aim(photoCam, focus, viewHalf, aspect);
        }

        // Points the camera at the focus from far back along its view, sets the orthographic size and the ceiling clip.
        private void Aim(Camera cam, Vector3 center, float halfHeight, float aspect)
        {
            Quaternion rot = Quaternion.Euler(90f - tilt, yaw, 0f);
            float back = Mathf.Max(400f * heroH, halfHeight * 4f);
            cam.transform.rotation = rot;
            cam.transform.position = center - (rot * Vector3.forward) * back;
            cam.nearClipPlane = Mathf.Max(0.01f, heroH * 0.05f);
            cam.farClipPlane = back * (cutOn ? 8f : 2.5f);
            cam.ResetProjectionMatrix();
            cam.orthographic = true;
            cam.orthographicSize = halfHeight;
            cam.aspect = aspect;
            if (cutOn)
            {
                Matrix4x4 toCam = cam.worldToCameraMatrix;
                Vector3 p = toCam.MultiplyPoint(new Vector3(center.x, cutY, center.z));
                Vector3 n = toCam.MultiplyVector(Vector3.down).normalized;
                cam.projectionMatrix = cam.CalculateObliqueMatrix(new Vector4(n.x, n.y, n.z, -Vector3.Dot(p, n)));
            }
        }

        // Sky domes, the far backdrop plate and the open sea: named so in this game, or far bigger than any building.
        private void SetBackdrop(bool on)
        {
            if (!on)
            {
                foreach (Renderer r in backdropHidden) if (r != null) r.enabled = true;
                backdropHidden.Clear();
                backdropOff = false;
                return;
            }
            foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (!r.enabled) continue;
                string n = r.name.ToLowerInvariant();
                Bounds b = r.bounds;
                bool named = n.StartsWith("back") || n.Contains("farthest") || n.Contains("sky") || n.StartsWith("sea");
                if (named || Mathf.Max(b.size.x, b.size.z) > 400f * heroH) { r.enabled = false; backdropHidden.Add(r); }
            }
            backdropOff = true;
        }

        // The game switches some of its renderers back on by itself every frame (in 0.3.1 the floor came back the moment V's
        // line stopped moving), so what floor-hide and backdrop-hide took away is taken away again every frame, and every
        // half second anything newly shown below the floor line is added.
        // Right before our camera draws, anything the game switched back on since Update is switched off again.
        private void PhotoPreCull(Camera cam)
        {
            if (!photoOn || cam == null || cam != photoCam) return;
            foreach (Renderer r in floorHidden) if (r != null && r.enabled) r.enabled = false;
            foreach (Renderer r in backdropHidden) if (r != null && r.enabled) r.enabled = false;
            foreach (Renderer r in photoHidden) if (r != null && r.enabled) r.enabled = false;
        }

        private void KeepHidden()
        {
            foreach (Renderer r in floorHidden) if (r != null && r.enabled) r.enabled = false;
            foreach (Renderer r in backdropHidden) if (r != null && r.enabled) r.enabled = false;
            foreach (Renderer r in photoHidden) if (r != null && r.enabled) r.enabled = false;
            // Characters the game shows again or brings in while photo mode is on (in 0.3.3 townsfolk popped back in, half there).
            if (hideCharacters.Value && keepFrame % 30 == 15) HideCharacters(photoHidden);
            if (floorOn && ++keepFrame % 30 == 0)
                foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
                    if (r.enabled && r.bounds.max.y < floorY) { r.enabled = false; floorHidden.Add(r); }
        }

        private void SetFloorHide(bool on)
        {
            if (!on)
            {
                foreach (Renderer r in floorHidden) if (r != null) r.enabled = true;
                floorHidden.Clear();
                floorOn = false;
                return;
            }
            foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
                if (r.enabled && r.bounds.max.y < floorY) { r.enabled = false; floorHidden.Add(r); }
            floorOn = true;
        }

        // Saves exactly what is framed: the same view cut into 2048 tiles at Resolution pixels on the long side.
        private void PhotoSave()
        {
            if (encoding > 0) { lastSaved = "still saving the last picture..."; return; }
            const int Tile = 2048;
            float aspect = Screen.height > 0 ? (float)Screen.width / Screen.height : 1f;
            float halfW = viewHalf * aspect, halfH = viewHalf;
            int longSide = Mathf.Clamp(resolution.Value, 256, 16384);
            float ppu = longSide / (2f * Mathf.Max(halfW, halfH));
            int width = Mathf.Max(1, Mathf.RoundToInt(2f * halfW * ppu)), height = Mathf.Max(1, Mathf.RoundToInt(2f * halfH * ppu));
            float tileWorld = Tile / ppu;
            int tilesX = (width + Tile - 1) / Tile, tilesY = (height + Tile - 1) / Tile;
            Quaternion rot = Quaternion.Euler(90f - tilt, yaw, 0f);
            Vector3 right = rot * Vector3.right, up = rot * Vector3.up;

            GameObject go = new GameObject("MapCameraPhotoShot");
            Camera cam = go.AddComponent<Camera>();
            cam.CopyFrom(photoCam);
            cam.enabled = false;
            cam.rect = new Rect(0, 0, 1, 1);
            RenderTexture rt = new RenderTexture(Tile, Tile, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = Mathf.Clamp(antiAlias.Value, 1, 8);
            Texture2D read = new Texture2D(Tile, Tile, TextureFormat.RGBA32, false);
            RenderTexture previous = RenderTexture.active;
            byte[] canvas = new byte[(long)width * height * 4];
            float shadows = QualitySettings.shadowDistance;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                QualitySettings.shadowDistance = Mathf.Max(shadows, 400f * heroH * 3f);
                cam.targetTexture = rt;
                for (int ty = 0; ty < tilesY; ty++)
                    for (int tx = 0; tx < tilesX; tx++)
                    {
                        Vector3 center = focus + right * (-halfW + (tx + 0.5f) * tileWorld) + up * (halfH - (ty + 0.5f) * tileWorld);
                        Aim(cam, center, tileWorld / 2f, 1f);
                        cam.Render();
                        RenderTexture.active = rt;
                        read.ReadPixels(new Rect(0, 0, Tile, Tile), 0, 0);
                        read.Apply();
                        byte[] px = read.GetRawTextureData();
                        int x0 = tx * Tile, y0 = ty * Tile;
                        int cols = Mathf.Min(Tile, width - x0), rows = Mathf.Min(Tile, height - y0);
                        for (int row = 0; row < rows; row++)
                            Buffer.BlockCopy(px, (Tile - 1 - row) * Tile * 4, canvas, ((y0 + row) * width + x0) * 4, cols * 4);
                    }
            }
            finally
            {
                QualitySettings.shadowDistance = shadows;
                RenderTexture.active = previous;
                cam.targetTexture = null;
                UnityEngine.Object.Destroy(go);
                UnityEngine.Object.Destroy(read);
                rt.Release();
                UnityEngine.Object.Destroy(rt);
            }
            for (int i = 3; i < canvas.Length; i += 4) canvas[i] = 255;

            Place place = Place.Now(outDir);
            string dir = Path.Combine(Path.Combine(outDir, "photos"), Safe(place.Folder));
            Directory.CreateDirectory(dir);
            string label = string.Format("photo_turn{0:000}_tilt{1:00}{2}", yaw, tilt, cutOn ? "_cut" : "");
            string file = Path.Combine(dir, place.FileTag + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + label + "_" + width + "x" + height + ".png");
            File.WriteAllText(Path.ChangeExtension(file, ".txt"), string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "photo mode: turned {0:0.#} degrees (0 = +Z up), tilt {1:0.#} degrees from straight down\r\n" +
                "picture {2}x{3}, {4:0.####} px per unit; centre {5:0.###}, {6:0.###}, {7:0.###}\r\n" +
                "picture right = ({8:0.###}, {9:0.###}, {10:0.###}), picture up = ({11:0.###}, {12:0.###}, {13:0.###})\r\n" +
                "ceiling cut {14}, floor hidden below {15}\r\n",
                yaw, tilt, width, height, ppu, focus.x, focus.y, focus.z, right.x, right.y, right.z, up.x, up.y, up.z,
                cutOn ? cutY.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : "off",
                floorOn ? floorY.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : "off") + place.Describe());
            MelonLogger.Msg(string.Format("MapCamera: photo {0}x{1} in {2} tiles ({3} ms)", width, height, tilesX * tilesY, watch.ElapsedMilliseconds));
            lastSaved = "saving " + Path.GetFileName(file);
            Save(new List<Job> { new Job { File = file, Pixels = canvas, Width = width, Height = height } });
        }

        public override void OnGUI()
        {
            if (hudStyle == null)
            {
                hudStyle = new GUIStyle(GUI.skin.label);
                hudStyle.fontSize = Mathf.Max(14, Screen.height / 50);
                hudStyle.normal.textColor = Color.white;
            }
            if (flyState != 0) { FlyGUI(); return; }
            if (!photoOn) { SurveyGUI(); return; }
            if (!hudOn) return;
            var lines = new List<string>();
            lines.Add("PHOTO MODE    F9 / A take picture    F7 / B leave    H / Start help" + (padFast ? "    (stick fast)" : ""));
            lines.Add(string.Format("turn {0:0} deg   tilt {1:0} deg   view {2:0} m wide   ceiling {3}   floor {4}" + (backdropOff ? "   backdrop hidden" : ""),
                yaw, tilt, viewHalf * 2f * ((float)Screen.width / Mathf.Max(1, Screen.height)),
                cutOn ? string.Format("{0:0.0} above feet", (cutY - feetY)) : "off",
                floorOn ? string.Format("{0:0.0} from feet", (floorY - feetY)) : "shown"));
            if (encoding > 0) lines.Add("saving the picture...");
            else if (lastSaved.Length > 0) lines.Add(lastSaved.Replace("saving ", "saved "));
            if (helpOn) { lines.Add(""); lines.AddRange(HelpLines); }
            float lineH = hudStyle.fontSize * 1.5f;
            float boxW = hudStyle.fontSize * 44f, boxH = lines.Count * lineH + 12f;
            GUI.color = new Color(0f, 0f, 0f, 0.6f);
            GUI.DrawTexture(new Rect(8, 8, boxW, boxH), Texture2D.whiteTexture);
            GUI.color = Color.white;
            for (int i = 0; i < lines.Count; i++) GUI.Label(new Rect(16, 14 + i * lineH, boxW, lineH), lines[i], hudStyle);
        }
    }
}
