using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(MapCamera.MapCameraMod), "MapCamera", "0.7.1", "cloudhaacker (ideas, design, testing) and Claude (code)")]

namespace MapCamera
{
    // A Windows tool for making map pictures from your own copy of DQ8MR, kept apart from DualScreenBridge.
    //  F8  saves the map art the game has loaded (town and dungeon maps, area map tiles) as PNG at its full size, and lists
    //      every loaded map-like texture with its size in the log.
    //  F9  photographs everything loaded around you straight from above (no perspective) as one big PNG.
    //  F10 the same, with everything above about head height cut away, for rooms with a ceiling.
    // Pictures go to UserData/MapCamera in the game folder. Keys and sizes are in UserData/MelonPreferences.cfg [MapCamera].
    public partial class MapCameraMod : MelonMod
    {
        private MelonPreferences_Entry<string> dumpKey, topKey, roomKey, photoKey;
        private MelonPreferences_Entry<int> resolution, antiAlias;
        private MelonPreferences_Entry<bool> hideCharacters, transparent;
        private MelonPreferences_Entry<float> cutHeights, radius, tiltDegrees, artScale, fieldRadius;
        private MelonPreferences_Entry<bool> angles;
        private string outDir;
        private volatile int encoding;
        private Place placeNow;
        private string placeStamp;

        public override void OnInitializeMelon()
        {
            var cat = MelonPreferences.CreateCategory("MapCamera");
            dumpKey = cat.CreateEntry("DumpKey", "F8", null, "Save the loaded map art as PNG", false, false, null);
            topKey = cat.CreateEntry("TopDownKey", "F9", null, "Photograph the loaded area from above", false, false, null);
            roomKey = cat.CreateEntry("RoomKey", "F10", null, "Photograph from above with the ceiling cut away", false, false, null);
            resolution = cat.CreateEntry("Resolution", 4096, null, "Long side of the photo in pixels (up to 16384)", false, false, null);
            antiAlias = cat.CreateEntry("AntiAliasing", 8, null, "MSAA samples for photos: 1, 2, 4 or 8", false, false, null);
            hideCharacters = cat.CreateEntry("HideCharacters", true, null, "Leave the hero, party and townsfolk out of photos", false, false, null);
            transparent = cat.CreateEntry("TransparentBackground", false, null, "Empty space transparent instead of black", false, false, null);
            fieldRadius = cat.CreateEntry("FieldRadiusHeroHeights", 120f, null, "On the field, photograph this far around the hero in hero heights (farther land is low detail)", false, false, null);
            cutHeights = cat.CreateEntry("CutHeights1", 1.35f, null, "Room photos cut this many hero heights above the hero's feet", false, false, null);
            angles = cat.CreateEntry("Angles", true, null, "Also take four angled views (from the south, west, north and east)", false, false, null);
            tiltDegrees = cat.CreateEntry("TiltDegrees", 35f, null, "How far the angled views lean from straight down", false, false, null);
            artScale = cat.CreateEntry("ArtScale", 16f, null, "F8 also saves map window art this many times its reported size (the game may hold finer art than it reports)", false, false, null);
            radius = cat.CreateEntry("RadiusHeroHeights", 0f, null, "Only photograph this far around the hero, in hero heights (0 = all that is loaded)", false, false, null);
            outDir = Path.Combine(MelonUtils.UserDataDirectory, "MapCamera");
            photoKey = cat.CreateEntry("PhotoModeKey", "F7", null, "Enter and leave photo mode (a camera you steer)", false, false, null);
            SurveyPrefs(cat);
            FlyPrefs(cat);
            MovePrefs(cat);
            AutoPrefs(cat);
            BlockPrefs(cat);
            MelonLogger.Msg("MapCamera ready: " + photoKey.Value + " photo mode, " + dumpKey.Value + " saves map art, " + topKey.Value + " photographs from above, "
                + roomKey.Value + " photographs a room without its ceiling, " + surveyKey.Value + " survey on/off (Shift: auto survey of the whole loaded map), " + stitchKey.Value + " stitches the survey, " + flyKey.Value + " fly test, " + moveKey.Value + " move test, " + blockKey.Value + " block test (field). Output: " + outDir);
        }

        public override void OnUpdate()
        {
            try
            {
                if (!photoOn && FlyUpdate()) return;
                if (PhotoUpdate()) return;
                BlockUpdate();
                if (blockOn) return;
                SurveyUpdate();
                AutoUpdate();
                MoveUpdate();
                ReachUpdate();
                if (Pressed(dumpKey.Value)) DumpArt();
                else if (Pressed(topKey.Value)) Photograph(false);
                else if (Pressed(roomKey.Value)) Photograph(true);
            }
            catch (Exception e) { MelonLogger.Error("MapCamera: " + e); }
        }

        internal static bool Pressed(string key)
        {
            try { return Input.GetKeyDown((KeyCode)Enum.Parse(typeof(KeyCode), key, true)); }
            catch (Exception) { return false; }
        }

        // ---- F8: map art at full size ----

        private void DumpArt()
        {
            string dir = Path.Combine(outDir, "art");
            Directory.CreateDirectory(dir);
            var wanted = new Dictionary<Texture, string>();

            // The textures behind every town/dungeon map window that exists (the game's own, or DualScreenBridge's hidden copy).
            Type widget = Game.Find("UIWidget");
            int windows = 0;
            foreach (Transform t in Resources.FindObjectsOfTypeAll<Transform>())
            {
                if (t.name != "Sprite_map" || widget == null) continue;
                windows++;
                Component w = t.GetComponent(widget);
                if (w == null) continue;
                AddTexture(wanted, Game.TryGet(w, "mainTexture") as Texture, "window");
                Material m = Game.TryGet(w, "material") as Material;
                if (m != null) AddTexture(wanted, m.mainTexture, "material");
            }
            MelonLogger.Msg("MapCamera: " + windows + " map windows found" + (windows == 0 ? " (open the town map from the item menu, or run DualScreenBridge, then press again)" : ""));
            string textureName = Game.TryStatic(Game.Find("GUIMapTownAndDungeon"), "textureName") as string;
            if (!string.IsNullOrEmpty(textureName))
            {
                MelonLogger.Msg("MapCamera: current town map resource " + textureName);
                try { AddTexture(wanted, Resources.Load(textureName, typeof(Texture)) as Texture, "resource"); } catch (Exception) { }
            }

            // Everything loaded whose name looks like map art; all are listed, navi* ones are saved.
            var listed = new List<string>();
            foreach (Texture t in Resources.FindObjectsOfTypeAll<Texture>())
            {
                if (t == null || string.IsNullOrEmpty(t.name)) continue;
                string n = t.name.ToLowerInvariant();
                if (n.Contains("map") || n.Contains("navi")) listed.Add(t.name + " " + t.width + "x" + t.height + " (" + t.GetType().Name + ")");
                if (n.StartsWith("navi")) AddTexture(wanted, t, "loaded");
                // 0.6.2: the field map's own pictures (map_a0Atlas..map_f6Atlas, sea, world map) and the map screen itself.
                if ((n.StartsWith("map_") && n.EndsWith("atlas")) || n.StartsWith("mini_map") || n == "dq8mr map") AddTexture(wanted, t, "loaded");
            }
            try { DumpMapLayout(dir); } catch (Exception e) { MelonLogger.Warning("MapCamera: map layout not written: " + e.Message); }
            listed.Sort(StringComparer.Ordinal);
            MelonLogger.Msg("MapCamera: " + listed.Count + " loaded textures with map or navi in the name:");
            foreach (string line in listed) MelonLogger.Msg("  " + line);

            int saved = 0;
            foreach (var pair in wanted)
            {
                Texture tex = pair.Key;
                string file = Path.Combine(dir, Safe(tex.name) + "_" + tex.width + "x" + tex.height + ".png");
                try
                {
                    File.WriteAllBytes(file, ReadBack(tex, tex.width, tex.height));
                    saved++;
                    MelonLogger.Msg("MapCamera: saved " + Path.GetFileName(file) + " (from " + pair.Value + ")");
                    // The live map photographs the town map far sharper than the 256x256 the atlas reports, so the GPU may hold a
                    // bigger picture under the reported size: a big copy shows whether there is more detail to get.
                    float scale = Mathf.Clamp(artScale.Value, 1f, 32f);
                    int bw = Mathf.Min(8192, Mathf.RoundToInt(tex.width * scale)), bh = Mathf.Min(8192, Mathf.RoundToInt(tex.height * scale));
                    if (pair.Value != "loaded" && scale > 1f && (bw > tex.width || bh > tex.height))
                    {
                        string big = Path.Combine(dir, Safe(tex.name) + "_" + tex.width + "x" + tex.height + "_as_" + bw + "x" + bh + ".png");
                        File.WriteAllBytes(big, ReadBack(tex, bw, bh));
                        saved++;
                        MelonLogger.Msg("MapCamera: saved " + Path.GetFileName(big));
                    }
                }
                catch (Exception e) { MelonLogger.Warning("MapCamera: could not save " + tex.name + ": " + e.Message); }
            }
            MelonLogger.Msg("MapCamera: saved " + saved + " pictures to " + dir);
        }

        // 0.6.2: how the field map is put together, so it can be rebuilt as one picture offline: every sprite in the map_*
        // atlases (name and rectangle) and every map sprite on screen (where it sits, how big, which sprite).
        private static void DumpMapLayout(string dir)
        {
            var lines = new List<string>();
            Type atlasType = Game.Find("UIAtlas"), spriteType = Game.Find("UISprite");
            int atlases = 0, tiles = 0;
            if (atlasType != null)
            {
                foreach (UnityEngine.Object a in Resources.FindObjectsOfTypeAll(atlasType))
                {
                    Texture tex = Game.TryGet(a, "texture") as Texture;
                    if (tex == null || !(tex.name.StartsWith("map_") || tex.name.StartsWith("mini_map"))) continue;
                    atlases++;
                    lines.Add("atlas " + a.name + " texture " + tex.name + " " + tex.width + "x" + tex.height + " coords " + Game.TryGet(a, "coordinates"));
                    System.Collections.IEnumerable list = Game.TryGet(a, "spriteList") as System.Collections.IEnumerable;
                    if (list == null) continue;
                    foreach (object sp in list)
                    {
                        object o = Game.TryGet(sp, "outer");
                        object inner = Game.TryGet(sp, "inner");
                        lines.Add("  sprite " + Game.TryGet(sp, "name") + " outer " + R(o) + " inner " + R(inner));
                    }
                }
            }
            if (spriteType != null)
            {
                foreach (UnityEngine.Object c in Resources.FindObjectsOfTypeAll(spriteType))
                {
                    Component comp = c as Component;
                    if (comp == null) continue;
                    object atlas = Game.TryGet(comp, "atlas");
                    Texture tex = atlas != null ? Game.TryGet(atlas, "texture") as Texture : null;
                    if (tex == null || !tex.name.StartsWith("map_")) continue;
                    tiles++;
                    Transform t = comp.transform;
                    string path = t.name; Transform p = t.parent;
                    for (int i = 0; i < 4 && p != null; i++, p = p.parent) path = p.name + "/" + path;
                    lines.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "tile {0} sprite {1} atlas {2} local {3:0.###},{4:0.###} scale {5:0.###},{6:0.###} world {7:0.###},{8:0.###} active {9}",
                        path, Game.TryGet(comp, "spriteName"), tex.name, t.localPosition.x, t.localPosition.y, t.localScale.x, t.localScale.y,
                        t.position.x, t.position.y, comp.gameObject.activeInHierarchy));
                }
            }
            string file = Path.Combine(dir, "field_map_layout.txt");
            File.WriteAllLines(file, lines.ToArray());
            MelonLogger.Msg("MapCamera: field map layout: " + atlases + " atlases, " + tiles + " map sprites -> " + Path.GetFileName(file));
        }

        private static string R(object r)
        {
            if (!(r is Rect)) return "?";
            Rect x = (Rect)r;
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.###},{1:0.###},{2:0.###},{3:0.###}", x.x, x.y, x.width, x.height);
        }

        private static void AddTexture(Dictionary<Texture, string> wanted, Texture tex, string from)
        {
            if (tex == null || tex.width < 16 || tex.height < 16 || wanted.ContainsKey(tex)) return;
            wanted[tex] = from;
        }

        internal static string Safe(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name.Replace(' ', '_');
        }

        // Any texture, readable or not, copied through the GPU at its own size.
        private static byte[] ReadBack(Texture tex, int width, int height)
        {
            RenderTexture rt = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
            RenderTexture previous = RenderTexture.active;
            Texture2D read = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = rt;
                GL.Clear(true, true, new Color(0f, 0f, 0f, 0f));
                Graphics.Blit(tex, rt);
                read.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                read.Apply();
                return ImageConversion.EncodeToPNG(read);
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.Destroy(read);
            }
        }

        // ---- F9 / F10: straight down, orthographic ----

        private void Photograph(bool room)
        {
            if (encoding > 0) { MelonLogger.Msg("MapCamera: still saving the last photo"); return; }
            Camera main = MainCamera();
            if (main == null) { MelonLogger.Warning("MapCamera: no game camera found"); return; }

            Vector3 heroAt;
            float feet, heroHeight;
            HeroBody(main, out heroAt, out feet, out heroHeight);
            float cut = feet + cutHeights.Value * heroHeight;
            var hidden = new List<Renderer>();
            if (hideCharacters.Value) HideCharacters(hidden);

            try
            {
                Bounds area;
                float floor = feet - 0.25f * heroHeight;
                if (!AreaToShoot(main, heroAt, heroHeight, room, cut, floor, out area)) { MelonLogger.Warning("MapCamera: nothing to photograph"); return; }
                // Rooms: anything starting above the cut (ceilings, the floor above) or lying wholly under the hero's floor is
                // hidden, so the angled views show the room cut open; walls that span the cut stay.
                if (room)
                    foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
                    {
                        if (!r.enabled) continue;
                        Bounds b = r.bounds;
                        if (b.min.y > cut || b.max.y < floor) { r.enabled = false; hidden.Add(r); }
                    }
                string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                var jobs = new List<Job>();
                jobs.Add(Shoot(main, area, room, cut, floor, heroHeight, heroAt, 0f, 0f, "top", stamp));
                if (angles.Value)
                {
                    float tilt = Mathf.Clamp(tiltDegrees.Value, 5f, 80f);
                    jobs.Add(Shoot(main, area, room, cut, floor, heroHeight, heroAt, tilt, 0f, "fromS", stamp));
                    jobs.Add(Shoot(main, area, room, cut, floor, heroHeight, heroAt, tilt, 90f, "fromW", stamp));
                    jobs.Add(Shoot(main, area, room, cut, floor, heroHeight, heroAt, tilt, 180f, "fromN", stamp));
                    jobs.Add(Shoot(main, area, room, cut, floor, heroHeight, heroAt, tilt, 270f, "fromE", stamp));
                }
                Save(jobs);
            }
            finally
            {
                foreach (Renderer r in hidden) if (r != null) r.enabled = true;
            }
        }

        internal class Job
        {
            public string File;
            public byte[] Pixels;
            public int Width, Height;
        }

        // All views are written one after another on a worker, so the game only pauses for the renders.
        internal void Save(List<Job> jobs)
        {
            encoding = 1;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    foreach (Job job in jobs)
                    {
                        if (job == null) continue;
                        var w = System.Diagnostics.Stopwatch.StartNew();
                        PngWriter.Write(job.File, job.Pixels, job.Width, job.Height);
                        job.Pixels = null;
                        MelonLogger.Msg("MapCamera: saved " + Path.GetFileName(job.File) + " (" + (new FileInfo(job.File).Length / 1024) + " KB, " + w.ElapsedMilliseconds + " ms)");
                    }
                }
                catch (Exception e) { MelonLogger.Error("MapCamera: saving failed: " + e.Message); }
                finally { encoding = 0; }
            });
        }

        // The hero's body (CScene.GetControlChara().unityCharacter, skinned meshes only: a held weapon or an effect made the
        // height read 2.3 instead of 1.76).
        internal static void HeroBody(Camera main, out Vector3 at, out float feet, out float height)
        {
            Transform hero = Hero();
            Bounds body = new Bounds(main.transform.position, Vector3.zero);
            bool have = false;
            if (hero != null)
                foreach (Renderer r in hero.GetComponentsInChildren<Renderer>())
                {
                    if (!r.enabled || !(r is SkinnedMeshRenderer)) continue;
                    if (!have) { body = r.bounds; have = true; } else body.Encapsulate(r.bounds);
                }
            height = have && body.size.y > 0.01f ? body.size.y : 1f;
            feet = have ? body.min.y : main.transform.position.y;
            at = have ? body.center : main.transform.position;
        }

        // Every character model and its blob shadow, switched off; the caller switches them back on.
        internal static void HideCharacters(List<Renderer> hidden)
        {
            foreach (string typeName in new[] { "UnityCharacter", "CharacterShadow" })
            {
                Type t = Game.Find(typeName);
                if (t == null) continue;
                foreach (UnityEngine.Object o in UnityEngine.Object.FindObjectsOfType(t))
                {
                    Component c = o as Component;
                    if (c == null) continue;
                    foreach (Renderer r in c.GetComponentsInChildren<Renderer>())
                        if (r.enabled) { r.enabled = false; hidden.Add(r); }
                }
            }
        }

        internal static Camera MainCamera()
        {
            foreach (Camera c in Camera.allCameras) if (c.name == "a main") return c;
            return Camera.main;
        }

        internal static Transform Hero()
        {
            try
            {
                object scene = Game.Invoke(null, Game.Find("mloop"), "GetMainScene");
                object chara = scene != null ? Game.Invoke(scene, null, "GetControlChara") : null;
                Component unity = chara != null ? Game.TryGet(chara, "unityCharacter") as Component : null;
                return unity != null ? unity.transform : null;
            }
            catch (Exception) { return null; }
        }

        // The ground area of everything the game camera can draw, without sky domes and other giant backdrops.
        private bool AreaToShoot(Camera main, Vector3 heroAt, float heroHeight, bool room, float cut, float floor, out Bounds area)
        {
            area = new Bounds();
            var boxes = new List<Bounds>();
            var names = new List<string>();
            // The field keeps full detail only near the hero (farther land is a rough stand-in), so field photos default to a radius.
            float r0 = radius.Value > 0f ? radius.Value : (Place.OnField() ? fieldRadius.Value : 0f);
            float reach = r0 > 0f ? r0 * heroHeight : float.MaxValue;
            foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy || (main.cullingMask & (1 << r.gameObject.layer)) == 0) continue;
                if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                Bounds b = r.bounds;
                if (room && (b.min.y > cut || b.max.y < floor)) continue;
                if (Flat(b.center - heroAt) > reach) continue;
                boxes.Add(b);
                names.Add(r.name);
            }
            if (boxes.Count == 0) return false;
            var sizes = new List<float>();
            foreach (Bounds b in boxes) sizes.Add(Mathf.Max(b.size.x, b.size.z));
            sizes.Sort();
            float limit = Mathf.Max(sizes[(int)(sizes.Count * 0.95f)] * 4f, heroHeight * 20f);
            bool any = false;
            int dropped = 0;
            var big = new List<int>();
            for (int i = 0; i < boxes.Count; i++)
            {
                Bounds b = boxes[i];
                if (Mathf.Max(b.size.x, b.size.z) > limit) { big.Add(i); continue; }
                if (!any) { area = b; any = true; } else area.Encapsulate(b);
            }
            // A big piece is kept when it stretches the area by at most 60% each way (a town's or cave's ground mesh); sky domes,
            // backdrops and the open sea stretch it far more and are left out of the area (they are still drawn where it reaches).
            foreach (int i in big)
            {
                Bounds b = boxes[i], grown = area;
                grown.Encapsulate(b);
                if (any && grown.size.x <= area.size.x * 1.6f + heroHeight && grown.size.z <= area.size.z * 1.6f + heroHeight) { area = grown; continue; }
                if (!any) { area = b; any = true; continue; }
                if (dropped++ < 8) MelonLogger.Msg(string.Format("MapCamera: left out {0} ({1:0}x{2:0}), a backdrop", names[i], b.size.x, b.size.z));
            }
            if (r0 > 0f)
            {
                Vector3 min = area.min, max = area.max;
                min.x = Mathf.Max(min.x, heroAt.x - reach); max.x = Mathf.Min(max.x, heroAt.x + reach);
                min.z = Mathf.Max(min.z, heroAt.z - reach); max.z = Mathf.Min(max.z, heroAt.z + reach);
                area.SetMinMax(min, max);
            }
            MelonLogger.Msg(string.Format("MapCamera: {0} objects, area {1:0.0} x {2:0.0} (hero height {3:0.00}), heights {4:0.0} to {5:0.0}{6}",
                boxes.Count - dropped, area.size.x, area.size.z, heroHeight, area.min.y, area.max.y,
                room ? string.Format(", cut at {0:0.0}", cut) : ""));
            return any && area.size.x > 0.01f && area.size.z > 0.01f;
        }

        private static float Flat(Vector3 v) { return Mathf.Sqrt(v.x * v.x + v.z * v.z); }

        // One orthographic view of the area: tilt 0 looks straight down; otherwise the camera leans tilt degrees from straight
        // down, looking towards yaw (0 = towards +Z, so "fromS"). The area's corners are projected onto the camera's plane and
        // that rectangle is rendered in 2048 tiles.
        private Job Shoot(Camera main, Bounds area, bool room, float cut, float floor, float heroHeight, Vector3 heroAt, float tilt, float yaw, string label, string stamp)
        {
            const int Tile = 2048;
            Quaternion rot = Quaternion.Euler(90f - tilt, yaw, 0f);
            Vector3 right = rot * Vector3.right, up = rot * Vector3.up, forward = rot * Vector3.forward;
            Vector3 lo = area.min, hi = area.max;
            if (room) { lo.y = Mathf.Max(lo.y, floor); hi.y = Mathf.Min(hi.y, cut); }
            float minR = float.MaxValue, maxR = float.MinValue, minU = float.MaxValue, maxU = float.MinValue, minF = float.MaxValue, maxF = float.MinValue;
            for (int i = 0; i < 8; i++)
            {
                Vector3 c = new Vector3((i & 1) == 0 ? lo.x : hi.x, (i & 2) == 0 ? lo.y : hi.y, (i & 4) == 0 ? lo.z : hi.z);
                float r = Vector3.Dot(c, right), u = Vector3.Dot(c, up), f = Vector3.Dot(c, forward);
                minR = Mathf.Min(minR, r); maxR = Mathf.Max(maxR, r);
                minU = Mathf.Min(minU, u); maxU = Mathf.Max(maxU, u);
                minF = Mathf.Min(minF, f); maxF = Mathf.Max(maxF, f);
            }
            float spanR = maxR - minR, spanU = maxU - minU;
            int longSide = Mathf.Clamp(resolution.Value, 256, 16384);
            float ppu = longSide / Mathf.Max(spanR, spanU);
            int width = Mathf.Max(1, Mathf.CeilToInt(spanR * ppu)), height = Mathf.Max(1, Mathf.CeilToInt(spanU * ppu));
            float tileWorld = Tile / ppu;
            int tilesX = (width + Tile - 1) / Tile, tilesY = (height + Tile - 1) / Tile;
            float margin = heroHeight;
            // Straight-down room views keep the camera at the cut and stop just under the floor (the cut is a plane there).
            bool planeCut = room && tilt == 0f;
            float startF = planeCut ? -cut : minF - margin;
            float depth = planeCut ? cut - floor : maxF - minF + 2f * margin;

            GameObject go = new GameObject("MapCamera");
            Camera cam = go.AddComponent<Camera>();
            cam.CopyFrom(main);
            cam.enabled = false;
            cam.orthographic = true;
            cam.orthographicSize = tileWorld / 2f;
            cam.aspect = 1f;
            cam.rect = new Rect(0, 0, 1, 1);
            cam.layerCullDistances = new float[32];
            cam.useOcclusionCulling = false;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, transparent.Value ? 0f : 1f);
            cam.nearClipPlane = Mathf.Max(0.001f, heroHeight * 0.01f);
            // Angled room views clip at the cut height with an oblique near plane (a straight-down view uses the near plane itself);
            // the oblique plane also tilts the far plane, so that one is pushed well back.
            bool obliqueCut = room && tilt > 0f;
            cam.farClipPlane = (obliqueCut ? depth * 8f : depth) + cam.nearClipPlane;
            go.transform.rotation = rot;

            bool fog = RenderSettings.fog;
            float lodBias = QualitySettings.lodBias, shadowDistance = QualitySettings.shadowDistance;
            int maxLod = QualitySettings.maximumLODLevel;
            RenderTexture rt = new RenderTexture(Tile, Tile, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = Mathf.Clamp(antiAlias.Value, 1, 8);
            Texture2D read = new Texture2D(Tile, Tile, TextureFormat.RGBA32, false);
            RenderTexture previous = RenderTexture.active;
            byte[] canvas = new byte[(long)width * height * 4];
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                RenderSettings.fog = false;
                QualitySettings.lodBias = 100f;
                QualitySettings.maximumLODLevel = 0;
                QualitySettings.shadowDistance = Mathf.Max(shadowDistance, depth + tileWorld * 2f);
                cam.targetTexture = rt;
                for (int ty = 0; ty < tilesY; ty++)
                    for (int tx = 0; tx < tilesX; tx++)
                    {
                        // Canvas rows run top down from the view's top edge; a render texture's rows run bottom up.
                        float cr = minR + (tx + 0.5f) * tileWorld, cu = maxU - (ty + 0.5f) * tileWorld;
                        go.transform.position = right * cr + up * cu + forward * (startF - cam.nearClipPlane);
                        if (obliqueCut)
                        {
                            cam.ResetProjectionMatrix();
                            Matrix4x4 toCam = cam.worldToCameraMatrix;
                            Vector3 p = toCam.MultiplyPoint(new Vector3(heroAt.x, cut, heroAt.z));
                            Vector3 n = toCam.MultiplyVector(Vector3.down).normalized;
                            cam.projectionMatrix = cam.CalculateObliqueMatrix(new Vector4(n.x, n.y, n.z, -Vector3.Dot(p, n)));
                        }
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
                RenderSettings.fog = fog;
                QualitySettings.lodBias = lodBias;
                QualitySettings.maximumLODLevel = maxLod;
                QualitySettings.shadowDistance = shadowDistance;
                RenderTexture.active = previous;
                cam.targetTexture = null;
                UnityEngine.Object.Destroy(go);
                UnityEngine.Object.Destroy(read);
                rt.Release();
                UnityEngine.Object.Destroy(rt);
            }
            if (!transparent.Value) for (int i = 3; i < canvas.Length; i += 4) canvas[i] = 255;

            if (placeStamp != stamp) { placeNow = Place.Now(outDir); placeStamp = stamp; }
            Place place = placeNow;
            string map = "_" + place.FileTag;
            string dir = Path.Combine(Path.Combine(outDir, "photos"), Safe(place.Folder));
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, (room ? "room" : "area") + map + "_" + stamp + "_" + label + "_" + width + "x" + height + ".png");
            MelonLogger.Msg(string.Format("MapCamera: {0}: rendered {1}x{2} in {3} tiles ({4} ms, {5:0.00} px per unit)",
                label, width, height, tilesX * tilesY, watch.ElapsedMilliseconds, ppu));
            // Where the picture sits in the world, so it can be lined up with the game's own maps and the live map later.
            File.WriteAllText(Path.ChangeExtension(file, ".txt"), string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "view {0}: tilt {1:0.#} degrees from straight down, looking towards yaw {2:0.#} (0 = +Z)\r\n" +
                "picture {3}x{4}, {5:0.####} px per unit; picture right = ({6:0.###}, {7:0.###}, {8:0.###}), picture up = ({9:0.###}, {10:0.###}, {11:0.###})\r\n" +
                "picture left edge at {12:0.###} along right, top edge at {13:0.###} along up\r\n" +
                "area x {14:0.###} to {15:0.###}, y {16:0.###} to {17:0.###}, z {18:0.###} to {19:0.###}\r\n" +
                "hero at {20:0.###}, {21:0.###}, {22:0.###} (height {23:0.###}){24}\r\n" + place.Describe(),
                label, tilt, yaw, width, height, ppu, right.x, right.y, right.z, up.x, up.y, up.z, minR, maxU,
                area.min.x, area.max.x, area.min.y, area.max.y, area.min.z, area.max.z, heroAt.x, heroAt.y, heroAt.z, heroHeight,
                room ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "; room cut at {0:0.###}, floor at {1:0.###}", cut, floor) : ""));
            return new Job { File = file, Pixels = canvas, Width = width, Height = height };
        }
    }

    // Where the hero is, as the game names it: the map title (e.g. Farebury), the map's file name, the interior's file name and
    // the sub map number. Rooms have no display names in the game, so UserData/MapCamera/names.txt can give the interior names
    // ("m01i03 = Kalderasha's house"); photos are filed by place and room.
    internal class Place
    {
        public int MapNo = -1, SubMapNo = -1;
        public string Title = "", MapName = "", Interior = "", RoomName = "";

        public string Folder
        {
            get
            {
                string place = Title.Length > 0 ? Title : (MapName.Length > 0 ? MapName : "map" + MapNo);
                string room = RoomName.Length > 0 ? RoomName : Interior;
                return room.Length > 0 ? place + " - " + room : place;
            }
        }

        public string FileTag { get { return "map" + MapNo + (Interior.Length > 0 ? "_" + Interior : "") + (SubMapNo >= 0 ? "_sub" + SubMapNo : ""); } }

        public string Describe()
        {
            return string.Format("place: map {0} '{1}' (file {2}), sub map {3}, interior '{4}'{5}\r\n",
                MapNo, Title, MapName, SubMapNo, Interior, RoomName.Length > 0 ? " = " + RoomName : "");
        }

        public static bool OnField()
        {
            try
            {
                string name = Game.Invoke(null, Game.Find("dq_mapjump"), "GetNowMapName") as string;
                return name != null && name.StartsWith("f_");
            }
            catch (Exception) { return false; }
        }

        // Changes when the hero goes to another map or into another interior (cheap; no logging).
        public static string Key()
        {
            Type jump = Game.Find("dq_mapjump");
            string key = "";
            try { key += Convert.ToInt32(Game.Invoke(null, jump, "GetMainMapNo")); } catch (Exception) { }
            try { key += "|" + (Game.Invoke(null, jump, "get_NowInterior") as string); } catch (Exception) { }
            return key;
        }

        public static Place Now(string outDir)
        {
            var place = new Place();
            Type jump = Game.Find("dq_mapjump");
            try { place.MapNo = Convert.ToInt32(Game.Invoke(null, jump, "GetMainMapNo")); } catch (Exception) { }
            try { place.SubMapNo = Convert.ToInt32(Game.Invoke(null, jump, "GetSubMapNo")); } catch (Exception) { }
            try { place.MapName = Clean(Game.Invoke(null, jump, "GetNowMapName") as string); } catch (Exception) { }
            try { place.Interior = Clean(Game.Invoke(null, jump, "get_NowInterior") as string); } catch (Exception) { }
            try
            {
                MethodInfo title = Game.Find("dq_mapinfo").GetMethod("GetMapTitle", new[] { typeof(int) });
                string t = Clean(title.Invoke(null, new object[] { place.MapNo }) as string);
                if (t.Length > 2 && t[0] == '(' && t[t.Length - 1] == ')') t = t.Substring(1, t.Length - 2);
                place.Title = t;
            }
            catch (Exception) { }
            try
            {
                string names = Path.Combine(outDir, "names.txt");
                if (!File.Exists(names))
                {
                    Directory.CreateDirectory(outDir);
                    File.WriteAllText(names, "# Room names for MapCamera photos, one per line: interior = name, e.g.\r\n# m01i03 = Kalderasha's house\r\n# Each photo's .txt shows the interior it was taken in.\r\n");
                }
                foreach (string line in File.ReadAllLines(names))
                {
                    int eq = line.IndexOf('=');
                    if (line.StartsWith("#") || eq <= 0) continue;
                    if (place.Interior.Length > 0 && string.Equals(line.Substring(0, eq).Trim(), place.Interior, StringComparison.OrdinalIgnoreCase))
                        place.RoomName = line.Substring(eq + 1).Trim();
                }
            }
            catch (Exception) { }
            MelonLogger.Msg("MapCamera: " + place.Describe().Trim());
            return place;
        }

        private static string Clean(string text)
        {
            if (text == null) return "";
            var b = new System.Text.StringBuilder();
            foreach (char c in text) if (c >= ' ') b.Append(c);
            return b.ToString().Trim();
        }
    }

    // Reflection into the game's Assembly-CSharp, which this tool does not reference at build time.
    internal static class Game
    {
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        private static readonly Dictionary<string, Type> types = new Dictionary<string, Type>();

        public static Type Find(string name)
        {
            Type found;
            if (types.TryGetValue(name, out found)) return found;
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                string n = asm.GetName().Name;
                if (n != "Assembly-CSharp" && n != "Assembly-CSharp-firstpass") continue;
                found = asm.GetType(name);
                if (found != null) break;
            }
            types[name] = found;
            return found;
        }

        public static object Invoke(object target, Type type, string name)
        {
            for (Type t = target != null ? target.GetType() : type; t != null; t = t.BaseType)
            {
                MethodInfo m = t.GetMethod(name, All | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
                if (m != null) return m.Invoke(m.IsStatic ? null : target, null);
            }
            throw new MissingMethodException(name);
        }

        // A property or field by name, or null.
        public static object TryGet(object target, string name)
        {
            try
            {
                for (Type t = target.GetType(); t != null; t = t.BaseType)
                {
                    PropertyInfo p = t.GetProperty(name, All | BindingFlags.DeclaredOnly);
                    if (p != null && p.GetIndexParameters().Length == 0) return p.GetValue(target, null);
                    FieldInfo f = t.GetField(name, All | BindingFlags.DeclaredOnly);
                    if (f != null) return f.GetValue(target);
                }
            }
            catch (Exception) { }
            return null;
        }

        public static object TryStatic(Type type, string name)
        {
            if (type == null) return null;
            try
            {
                FieldInfo f = type.GetField(name, All);
                if (f != null && f.IsStatic) return f.GetValue(null);
                PropertyInfo p = type.GetProperty(name, All);
                if (p != null) return p.GetValue(null, null);
            }
            catch (Exception) { }
            return null;
        }
    }

    // A plain PNG writer (RGBA, rows top down) that streams, so photos bigger than Unity's texture limit can be saved.
    internal static class PngWriter
    {
        private static uint[] crcTable;

        public static void Write(string path, byte[] rgba, int width, int height)
        {
            using (var file = new FileStream(path, FileMode.Create, FileAccess.Write))
            {
                file.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);
                var ihdr = new byte[13];
                BigEndian(ihdr, 0, (uint)width);
                BigEndian(ihdr, 4, (uint)height);
                ihdr[8] = 8; ihdr[9] = 6;
                Chunk(file, "IHDR", ihdr, ihdr.Length);

                using (var data = new MemoryStream())
                {
                    data.WriteByte(0x78); data.WriteByte(0x9C);
                    uint a = 1, b = 0;
                    using (var deflate = new System.IO.Compression.DeflateStream(data, System.IO.Compression.CompressionMode.Compress, true))
                    {
                        var row = new byte[width * 4 + 1];
                        for (int y = 0; y < height; y++)
                        {
                            Buffer.BlockCopy(rgba, y * width * 4, row, 1, width * 4);
                            for (int i = 0; i < row.Length; i++) { a = (a + row[i]) % 65521; b = (b + a) % 65521; }
                            deflate.Write(row, 0, row.Length);
                        }
                    }
                    var adler = new byte[4];
                    BigEndian(adler, 0, (b << 16) | a);
                    data.Write(adler, 0, 4);
                    byte[] all = data.GetBuffer();
                    int length = (int)data.Length;
                    const int Part = 1 << 20;
                    for (int offset = 0; offset < length; offset += Part)
                    {
                        int n = Math.Min(Part, length - offset);
                        var part = new byte[n];
                        Buffer.BlockCopy(all, offset, part, 0, n);
                        Chunk(file, "IDAT", part, n);
                    }
                }
                Chunk(file, "IEND", new byte[0], 0);
            }
        }

        private static void Chunk(Stream s, string type, byte[] data, int length)
        {
            var head = new byte[8];
            BigEndian(head, 0, (uint)length);
            for (int i = 0; i < 4; i++) head[4 + i] = (byte)type[i];
            s.Write(head, 0, 8);
            s.Write(data, 0, length);
            uint crc = 0xFFFFFFFF;
            crc = Crc(crc, head, 4, 4);
            crc = Crc(crc, data, 0, length);
            var tail = new byte[4];
            BigEndian(tail, 0, crc ^ 0xFFFFFFFF);
            s.Write(tail, 0, 4);
        }

        private static uint Crc(uint crc, byte[] data, int offset, int length)
        {
            if (crcTable == null)
            {
                var table = new uint[256];
                for (uint n = 0; n < 256; n++)
                {
                    uint c = n;
                    for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
                    table[n] = c;
                }
                crcTable = table;
            }
            for (int i = offset; i < offset + length; i++) crc = crcTable[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
            return crc;
        }

        private static void BigEndian(byte[] buffer, int offset, uint value)
        {
            buffer[offset] = (byte)(value >> 24);
            buffer[offset + 1] = (byte)(value >> 16);
            buffer[offset + 2] = (byte)(value >> 8);
            buffer[offset + 3] = (byte)value;
        }
    }
}
