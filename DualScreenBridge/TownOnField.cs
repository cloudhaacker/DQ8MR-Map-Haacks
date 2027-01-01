// Map Haacks 0.13.0: towns shown in place on the field map.
//
// On the field the game doesn't load the towns, so the field map only shows the painted map there. Now:
// - Capture: the first time the map key's fly-away starts in a town (outdoors), we photograph the town straight down
//   (orthographic, camera up = +Z) at about 10 pixels a metre, with the people, the sky and the fog left out and the empty
//   background keyed out, and keep it (memory, plus UserData/DualScreenBridge/towns/town<map>.raw.gz in the background).
// - Placement: where the town sits on the field: field(x,z) = S * Rot(R) * town(x,z) + (Tx, Tz). Measured with 0.12.6's gate
//   log (Farebury: two gates). Built-in values, overridden by UserData/DualScreenBridge/townplace.txt ("map S R Tx Tz").
// - Field map: with the hero on the field and the map open, each town we have both a photo and a placement for is drawn on
//   the map at its place (GL quad, so the field map's uneven x/y scale is followed exactly), then MR's hero arrow is drawn
//   again on top where it would be covered.
// - 0.13.3: the photo is cut to the walled town's outline; the sheet fades in with height and hides the field's town model.
// - 0.13.1: also a flat sheet on the town's place in the 3D field, shown only during a fly-up or MapCamera's F5 fly test.
// - Tuning (keyboard, during a fly-up / F5 fly test or with the map open on the field), Ctrl+R/F (or PageUp/PageDown) raise/lower: Ctrl+I/J/K/L move the nearest town 1 m (Shift 10 m) up/left/down/right on
//   the map, Ctrl+U/O turn it 0.5 degrees (Shift 5), Ctrl+- / Ctrl+= shrink/grow 1% (Shift 5%), Ctrl+0 puts the built-in
//   values back. Every change is logged and saved to townplace.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Threading;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    internal static partial class TownOnField
    {
        private struct Place { public float S, R, Tx, Tz, Ty; }
        private sealed class Pic
        {
            public Texture2D Tex; public float MinX, MinZ, MaxX, MaxZ; public Vector2[] Hull = new Vector2[0];
            // 0.13.4: the town's outline as a grid (alpha 0-255, cell metres, from MinX/MinZ).
            public int Band = -1;                               // time of day it was taken (0 morning .. 3 night, -1 not known)
            public byte[] G; public int GW, GH, Dropped; public float Cell = 0.5f;
            public float A(float x, float z)
            {
                if (G == null) return 1f;
                int i = Mathf.FloorToInt((x - MinX) / Cell), j = Mathf.FloorToInt((z - MinZ) / Cell);
                if (i < 0 || j < 0 || i >= GW || j >= GH) return 0f;
                return G[j * GW + i] / 255f;
            }
        }

        private static readonly Dictionary<int, Place> builtIn = new Dictionary<int, Place>
        {
            // Farebury (map 1): first from the two gates in the 0.12.6 log, then lined up by cloudhaacker by eye; his final values.
            { 1, new Place { S = 1.0266f, R = 39.27f, Tx = -1594.70f, Tz = -1304.94f, Ty = 47.3f } },
        };
        private static Dictionary<int, Place> places;
        private static readonly Dictionary<int, Pic> pics = new Dictionary<int, Pic>();
        private static readonly HashSet<int> tried = new HashSet<int>();
        private static Material mat;
        private static int logs;
        private static float nextScan;

        private static string Dir()
        {
            return Path.Combine(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "UserData"), "DualScreenBridge");
        }

        // ---------- placements ----------
        // 0.23.1: where the towns really stand, read from the game's own files: the field holds its model of a town (p01_f01m01 for Farebury)
        // under a node with that town's coordinates. Ty is the height of the town's 0 here. The list above stays for the photo on the field,
        // which lies higher up and was lined up by eye.
        // m02 (0.29.0): from the land and the fence that are in both files, to a centimetre; the field's small model stands 10 m off. m03: its copy on the field stands a quarter turn and some way off in
        // its node; fitted on the town's model, good to about half a metre.
        private static readonly Dictionary<string, Place> exact = new Dictionary<string, Place>
        {
            { "m01", new Place { S = 1f, R = 38.1205f, Tx = -1594.090f, Tz = -1305.542f, Ty = 30f } },
            { "m02", new Place { S = 1f, R = 0f, Tx = -2071.832f, Tz = -840.466f, Ty = 31.501f } },
            { "m03", new Place { S = 1f, R = 270f, Tx = -1605.465f, Tz = -243.896f, Ty = 0f } },
        };
        private static bool Exact(int map, out Place p) { return exact.TryGetValue(Code(map), out p); }

        // The game's file name for a map: m01 is Farebury (map 1). Read once from the map that is loaded.
        private static readonly Dictionary<int, string> codes = new Dictionary<int, string> { { 1, "m01" } };
        private static float nextCode;
        private static string Code(int map)
        {
            string c;
            if (codes.TryGetValue(map, out c)) return c;
            if (map <= 0 || map == MapGeo.FieldMap || Time.unscaledTime < nextCode) return "";
            nextCode = Time.unscaledTime + 1f;
            Type t = GameApi.Find("UnityMap");
            string detail;
            if (t == null || !GameApi.PlayerFree(out detail)) return "";
            foreach (UnityEngine.Object o in UnityEngine.Object.FindObjectsOfType(t))
            {
                string kind = Convert.ToString(t.GetProperty("mapType").GetValue(o, null)), name = Convert.ToString(t.GetProperty("mapName").GetValue(o, null));
                if (kind != "Main" || string.IsNullOrEmpty(name)) continue;
                codes[map] = c = Path.GetFileName(name);
                Log("map " + map + " is " + c + (exact.ContainsKey(c) ? ", its place on the field is known" : ""));
                return c;
            }
            return "";
        }

        private static Dictionary<int, Place> Places()
        {
            if (places != null) return places;
            places = new Dictionary<int, Place>(builtIn);
            try
            {
                string f = Path.Combine(Dir(), "townplace.txt");
                if (File.Exists(f))
                    foreach (string line in File.ReadAllLines(f))
                    {
                        string[] p = line.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        if (p.Length < 5 || p[0].StartsWith("#")) continue;
                        places[int.Parse(p[0], CultureInfo.InvariantCulture)] = new Place
                        {
                            S = float.Parse(p[1], CultureInfo.InvariantCulture), R = float.Parse(p[2], CultureInfo.InvariantCulture),
                            Tx = float.Parse(p[3], CultureInfo.InvariantCulture), Tz = float.Parse(p[4], CultureInfo.InvariantCulture),
                            Ty = p.Length > 5 ? float.Parse(p[5], CultureInfo.InvariantCulture) : 30.3f
                        };
                    }
            }
            catch (Exception e) { Log("townplace.txt: " + e.Message); }
            return places;
        }

        private static void SavePlaces()
        {
            try
            {
                Directory.CreateDirectory(Dir());
                var lines = new List<string> { "# map scale turn(degrees) x z height  -- where each town sits on the field (Map Haacks)" };
                foreach (var kv in Places())
                    lines.Add(string.Format(CultureInfo.InvariantCulture, "{0} {1:0.0000} {2:0.00} {3:0.00} {4:0.00} {5:0.00}", kv.Key, kv.Value.S, kv.Value.R, kv.Value.Tx, kv.Value.Tz, kv.Value.Ty));
                File.WriteAllLines(Path.Combine(Dir(), "townplace.txt"), lines.ToArray());
            }
            catch (Exception e) { Log("saving townplace.txt: " + e.Message); }
        }

        private static Vector2 ToField(Place p, float x, float z)
        {
            float r = p.R * Mathf.Deg2Rad, c = Mathf.Cos(r), s = Mathf.Sin(r);
            return new Vector2(p.S * (x * c - z * s) + p.Tx, p.S * (x * s + z * c) + p.Tz);
        }

        // ---------- capture ----------
        // From MapKey.Update every frame.
        public static void Tick()
        {
            try
            {
                FindFlight();
                FieldFill.Tick(GameApi.MapNo() == MapGeo.FieldMap && (MapKey.Busy || flyTestOn), Seen());
                if (!MapKey.TownPhotos) { if (!photosOffDone) { photosOffDone = true; PhotosOff(); } return; }
                photosOffDone = false;
                FollowTime();
                if (MapKey.DevTools) Keys();
                Sheets();
                TownOutside();
                Land.Tick();
                if (!MapKey.IsRising) return;
                int map = GameApi.MapNo();
                if (map <= 0 || map == MapGeo.FieldMap) return;
                bool settled;
                int band = Band(out settled), key = map * 8 + band + 1;
                if (tried.Contains(key) || !OutdoorTown()) return;
                // 0.22.0: a photo for every time of day, each taken the first time the map opens there at that time.
                Pic have = Load(map);
                if (have != null && (band < 0 || have.Band == band || !settled || Kept.Stands(map))) return;      // 4.6 s of standing still for a photo that the real town has replaced
                tried.Add(key);
                Capture(map);
                Pic made;
                if (pics.TryGetValue(map, out made) && made != null && made != have)
                {
                    DropSheet(map);
                    if (have != null && have.Tex != null) UnityEngine.Object.Destroy(have.Tex);
                    MelonLogger.Msg("town on field: town " + map + ": photo for the " + BandName(band) + (settled ? "" : " (the light is still changing)"));
                }
            }
            catch (Exception e) { Log("capture: " + (e.InnerException ?? e).Message); }
        }

        // The town's photo from above, once it has been taken.
        internal static Texture PhotoOf(int map) { Pic p; return pics.TryGetValue(map, out p) && p != null ? p.Tex : null; }

        internal static bool TownBounds(int map, out Bounds b)
        {
            Pic p;
            b = new Bounds();
            if (!pics.TryGetValue(map, out p) || p == null) return false;
            b.SetMinMax(new Vector3(p.MinX, 0f, p.MinZ), new Vector3(p.MaxX, 0f, p.MaxZ));
            return true;
        }

        // ---- time of day (0.22.0) ----
        // The game's four: morning from 6, day from 9, evening from 17, night from 19; the light changes over during the first hour of each.
        private static readonly float[] bandFrom = { 6f, 9f, 17f, 19f };
        private static string BandName(int b) { return b == 0 ? "morning" : b == 1 ? "day" : b == 2 ? "evening" : b == 3 ? "night" : "time of day (not known)"; }

        private static int Band(out bool settled)
        {
            settled = true;
            float h;
            try
            {
                object scene = GameApi.Invoke(null, GameApi.Find("mloop"), "GetMainScene");
                h = Convert.ToSingle(scene.GetType().GetMethod("GetTime", Type.EmptyTypes).Invoke(scene, null));
            }
            catch (Exception) { return -1; }
            h = Mathf.Repeat(h, 24f);
            int b = 3;
            for (int i = 0; i < 4; i++) if (h >= bandFrom[i]) b = i;
            settled = Mathf.Repeat(h - bandFrom[b], 24f) >= 1f;
            // During the hour of change the photo of the time before is still the closer one at first.
            if (!settled && Mathf.Repeat(h - bandFrom[b], 24f) < 0.5f) b = (b + 3) % 4;
            return b;
        }

        // On the field: the photo that fits the time, when there is one.
        private static float nextTime;
        private static int bandNow = -2;
        private static void FollowTime()
        {
            if (Time.unscaledTime < nextTime || MapKey.Busy || flyTestOn) return;
            nextTime = Time.unscaledTime + 2f;
            bool settled;
            int band = Band(out settled);
            if (band == bandNow) return;
            bandNow = band;
            if (band < 0) return;
            foreach (int map in new List<int>(pics.Keys))
            {
                Pic old = pics[map];
                if (old == null || old.Band == band || !File.Exists(PicPath(map, band))) continue;
                pics.Remove(map);
                Pic now = Load(map);
                if (now == null) { pics[map] = old; continue; }
                DropSheet(map);
                if (old.Tex != null) UnityEngine.Object.Destroy(old.Tex);
            }
        }

        private static bool OutdoorTown()
        {
            Type gm = GameApi.Find("guidmap");
            if (Convert.ToInt32(GameApi.Invoke(null, gm, "get_GetDQMapMode")) != 2) return false;
            object info = GameApi.Invoke(null, gm, "get_GetTownMapInfo");
            return info != null && Convert.ToInt32(GameApi.GetField(info, null, "Interior")) == 0;
        }

        private static Camera MainCamera()
        {
            foreach (Camera c in Resources.FindObjectsOfTypeAll<Camera>())
                if (c != null && c.name == "a main" && c.gameObject.scene.IsValid()) return c;
            return Camera.main;
        }

        // 0.13.2: also our own painted ground and table (laid by the fly-away just before the photo, so they ended up in it),
        // fire, smoke, light rings, glare and the blob shadows under people.
        private static readonly string[] skipShaders = { "Map/Sky", "Custom/FireShader", "Custom/LightRingShader", "Kemuri", "Glare", "Common_shadow", "Unlit/", "Sprites/", "UI/" };
        private static bool IsSky(Renderer r)
        {
            if (r.name.StartsWith("MapHaacks") || (r.transform.root != null && r.transform.root.name.StartsWith("MapHaacks"))) return true;
            Material m = r.sharedMaterial;
            string s = m != null && m.shader != null ? m.shader.name : "";
            foreach (string k in skipShaders) if (s.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return r.name.IndexOf("sky", StringComparison.OrdinalIgnoreCase) >= 0 || r.name.IndexOf("fog", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static readonly Color Key = new Color(1f, 0f, 1f, 1f);

        private static void Capture(int map)
        {
            Kept.Hide();                        // the town as it is; back next frame
            Camera main = MainCamera();
            Transform hero = GameApi.HeroTransform();
            if (main == null || hero == null) { Log("town " + map + ": no camera or hero to photograph from"); return; }
            int mask = main.cullingMask;
            Vector3 h = hero.position;
            // The town's extent: every visible mesh the main camera draws, within 400 m of the hero, not sky-sized.
            bool any = false;
            Bounds b = new Bounds(h, Vector3.zero);
            var off = new List<Renderer>();
            var inc = new List<Renderer>();
            foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || (mask & (1 << r.gameObject.layer)) == 0) continue;
                if (r is SkinnedMeshRenderer || r is ParticleSystemRenderer || IsSky(r)) { off.Add(r); continue; }
                Bounds rb = r.bounds;
                if (rb.size.x > 1500f || rb.size.z > 1500f) { off.Add(r); continue; }
                if (Mathf.Abs(rb.center.x - h.x) > 400f || Mathf.Abs(rb.center.z - h.z) > 400f) continue;
                if (!any) { b = rb; any = true; } else b.Encapsulate(rb);
                inc.Add(r);
            }
            if (!any) { Log("town " + map + ": nothing to photograph"); return; }
            try
            {
                var big = new List<Renderer>();
                foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
                    if (r != null && r.enabled && r.gameObject.activeInHierarchy && (mask & (1 << r.gameObject.layer)) != 0 && !off.Contains(r)) big.Add(r);
                big.Sort((x, y) => (y.bounds.size.x * y.bounds.size.z).CompareTo(x.bounds.size.x * x.bounds.size.z));
                for (int i = 0; i < big.Count && i < 25; i++)
                {
                    Renderer r = big[i]; Bounds rb = r.bounds;
                    Material m = r.sharedMaterial;
                    if (MapKey.Debug) Log(string.Format(CultureInfo.InvariantCulture, "  in the photo: {0} (parent {1}, shader {2}) {3:0}x{4:0} m at {5:0},{6:0}, height {7:0.0}..{8:0.0}",
                        r.name, r.transform.parent != null ? r.transform.parent.name : "-", m != null && m.shader != null ? m.shader.name : "-", rb.size.x, rb.size.z, rb.center.x, rb.center.z, rb.min.y, rb.max.y));
                }
            }
            catch (Exception) { }
            float pad = 4f;
            float minX = b.min.x - pad, maxX = b.max.x + pad, minZ = b.min.z - pad, maxZ = b.max.z + pad;
            float w = maxX - minX, d = maxZ - minZ;
            float ppm = Mathf.Min(10f, 2048f / Mathf.Max(w, d));
            int pw = Mathf.Clamp(Mathf.CeilToInt(w * ppm), 64, 2048), ph = Mathf.Clamp(Mathf.CeilToInt(d * ppm), 64, 2048);

            GameObject go = new GameObject("MapHaacksTownPhoto");
            Camera cam = go.AddComponent<Camera>();
            cam.CopyFrom(main);
            cam.enabled = false;
            cam.orthographic = true;
            cam.orthographicSize = d * 0.5f;
            cam.aspect = w / d;
            cam.rect = new Rect(0, 0, 1, 1);
            cam.layerCullDistances = new float[32];
            cam.useOcclusionCulling = false;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Key;
            cam.nearClipPlane = 0.5f;
            cam.farClipPlane = (b.max.y - b.min.y) + 200f;
            go.transform.position = new Vector3((minX + maxX) * 0.5f, b.max.y + 50f, (minZ + maxZ) * 0.5f);
            go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);   // straight down; picture up = +Z, right = +X

            bool fog = RenderSettings.fog;
            float lodBias = QualitySettings.lodBias, shadowDistance = QualitySettings.shadowDistance;
            var wasOn = new List<Renderer>();
            RenderTexture rt = new RenderTexture(pw, ph, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = 1;   // 0.13.5: no smoothing, so the background colour can't blend into edges (pink fringes)
            RenderTexture prev = RenderTexture.active;
            Texture2D tex = new Texture2D(pw, ph, TextureFormat.RGBA32, false);
            Texture2D shape = new Texture2D(pw, ph, TextureFormat.RGBA32, false);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                foreach (Renderer r in off) if (r.enabled) { r.enabled = false; wasOn.Add(r); }
                RenderSettings.fog = false;
                QualitySettings.lodBias = 100f;
                QualitySettings.shadowDistance = Mathf.Max(shadowDistance, cam.farClipPlane + Mathf.Max(w, d));
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, pw, ph), 0, 0);
                // 0.13.4: a second photo of the structures only (no ground, flat sheets or trees), for the town's outline.
                var structOff = new List<Renderer>();
                float allArea = Mathf.Max(1f, b.size.x * b.size.z);
                foreach (Renderer r in inc) if (r.enabled && !IsStructure(r, allArea)) { r.enabled = false; structOff.Add(r); }
                try
                {
                    cam.Render();
                    RenderTexture.active = rt;
                    shape.ReadPixels(new Rect(0, 0, pw, ph), 0, 0);
                }
                finally { foreach (Renderer r in structOff) if (r != null) r.enabled = true; }
            }
            finally
            {
                foreach (Renderer r in wasOn) if (r != null) r.enabled = true;
                RenderSettings.fog = fog;
                QualitySettings.lodBias = lodBias;
                QualitySettings.shadowDistance = shadowDistance;
                RenderTexture.active = prev;
                cam.targetTexture = null;
                UnityEngine.Object.Destroy(go);
                rt.Release();
                UnityEngine.Object.Destroy(rt);
            }
            // Key out the background; everything else fully opaque, with a 1-pixel soft edge.
            Color32[] px = tex.GetPixels32();
            int keyed = 0;
            for (int i = 0; i < px.Length; i++)
            {
                Color32 c = px[i];
                bool bg = IsKey(c);
                if (bg) { px[i] = new Color32(0, 0, 0, 0); keyed++; } else px[i].a = 255;
            }
            Vector2[] hull = TownHull(inc, b);
            var pic = new Pic { MinX = minX, MinZ = minZ, MaxX = maxX, MaxZ = maxZ, Hull = hull };
            Color32[] sp = shape.GetPixels32();
            UnityEngine.Object.Destroy(shape);
            float area0 = Mathf.Max(1f, b.size.x * b.size.z);
            var pieces = new List<Bounds>();
            foreach (Renderer r in inc) if (r != null && IsStructure(r, area0)) pieces.Add(r.bounds);
            int structCells = BuildOutline(pic, sp, pw, ph, w, d, pieces);
            WallProbe(map, pic, h);
            int cut = 0;
            for (int j = 0; j < ph; j++)
            {
                float z = minZ + (j + 0.5f) / ph * d;
                for (int i = 0; i < pw; i++)
                {
                    int n = j * pw + i;
                    if (px[n].a == 0) continue;
                    float k = pic.A(minX + (i + 0.5f) / pw * w, z);
                    if (k >= 1f) continue;
                    px[n].a = (byte)(px[n].a * k);
                    cut++;
                }
            }
            Soften(px, pw, ph);
            tex.SetPixels32(px);
            tex.Apply(false, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            pic.Tex = tex;
            Log(string.Format(CultureInfo.InvariantCulture, "town {0}: outline of the walled town from {1} structure cells (0.5 m), inside {2} hull corners; {3} pieces outside the walls left out (bridges, torches...); {4:0}% of the photo outside it made see-through", map, structCells, hull.Length, pic.Dropped, 100f * cut / px.Length));
            if (MapKey.Debug) SaveDebug(map, tex, pic);
            pics[map] = pic;
            Log(string.Format(CultureInfo.InvariantCulture, "town {0}: photographed from above, {1}x{2} px, x {3:0.0}..{4:0.0}, z {5:0.0}..{6:0.0}, {7} renderers left out, {8:0}% background, {9} ms",
                map, pw, ph, minX, maxX, minZ, maxZ, wasOn.Count, 100f * keyed / px.Length, watch.ElapsedMilliseconds));
            bool still;
            pic.Band = Band(out still);
            Save(map, pic, px, pw, ph);
        }

        // 0.13.3: the town's outline. The ground mesh (one huge piece reaching past the walls), flat ground/water sheets and
        // trees are left out; the corners of everything else (walls, houses, gates, stalls) make a convex outline, 2 m wider.
        // In the photo everything outside it fades out over 3 m: the grass, river and trees around the walls that the town
        // scene only half-builds and the game's own town map doesn't show.
        private static Vector2[] TownHull(List<Renderer> inc, Bounds all)
        {
            float allArea = Mathf.Max(1f, all.size.x * all.size.z);
            var pts = new List<Vector2>();
            foreach (Renderer r in inc)
            {
                Bounds rb = r.bounds;
                float area = rb.size.x * rb.size.z;
                Material m = r.sharedMaterial;
                string sh = m != null && m.shader != null ? m.shader.name : "";
                if (area > allArea * 0.3f) continue;                        // the ground
                if (rb.size.y < 0.6f && area > 150f) continue;              // flat ground / water sheets
                if (sh.IndexOf("Tree", StringComparison.OrdinalIgnoreCase) >= 0 || r.name.StartsWith("tree", StringComparison.OrdinalIgnoreCase)) continue;
                pts.Add(new Vector2(rb.min.x, rb.min.z)); pts.Add(new Vector2(rb.max.x, rb.min.z));
                pts.Add(new Vector2(rb.max.x, rb.max.z)); pts.Add(new Vector2(rb.min.x, rb.max.z));
            }
            if (pts.Count < 3) return new Vector2[0];
            pts.Sort((a, c) => a.x != c.x ? a.x.CompareTo(c.x) : a.y.CompareTo(c.y));
            var h = new List<Vector2>();
            for (int pass = 0; pass < 2; pass++)
            {
                int start = h.Count;
                for (int k = 0; k < pts.Count; k++)
                {
                    Vector2 q = pass == 0 ? pts[k] : pts[pts.Count - 1 - k];
                    while (h.Count >= start + 2 && Cross(h[h.Count - 2], h[h.Count - 1], q) <= 0f) h.RemoveAt(h.Count - 1);
                    h.Add(q);
                }
                h.RemoveAt(h.Count - 1);
            }
            // 2 m wider all round.
            Vector2 c0 = Vector2.zero; foreach (Vector2 q in h) c0 += q; c0 /= h.Count;
            for (int i = 0; i < h.Count; i++) h[i] += (h[i] - c0).normalized * 2f;
            return h.ToArray();
        }

        private static bool IsStructure(Renderer r, float allArea)
        {
            Bounds rb = r.bounds;
            float area = rb.size.x * rb.size.z;
            Material m = r.sharedMaterial;
            string sh = m != null && m.shader != null ? m.shader.name : "";
            if (area > allArea * 0.3f) return false;                   // the ground
            if (rb.size.y < 0.6f && area > 150f) return false;         // flat ground / water sheets
            if (sh.IndexOf("Tree", StringComparison.OrdinalIgnoreCase) >= 0 || r.name.StartsWith("tree", StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        // Structures photo -> 0.5 m grid -> gaps closed (10 m) -> enclosed spaces (plazas) filled -> 1 m wider ->
        // kept inside the convex hull -> 2 m soft edge. Returns how many cells the structures covered.
        private static int BuildOutline(Pic pic, Color32[] sp, int pw, int ph, float w, float d, List<Bounds> pieces)
        {
            float cell = pic.Cell;
            int gw = Mathf.Max(1, Mathf.CeilToInt(w / cell)), gh = Mathf.Max(1, Mathf.CeilToInt(d / cell));
            var occ = new bool[gw * gh];
            int count = 0;
            for (int j = 0; j < ph; j++)
                for (int i = 0; i < pw; i++)
                {
                    if (IsKey(sp[j * pw + i])) continue;
                    int gi = Mathf.Min(gw - 1, i * gw / pw), gj = Mathf.Min(gh - 1, j * gh / ph);
                    if (!occ[gj * gw + gi]) { occ[gj * gw + gi] = true; count++; }
                }
            pic.GW = gw; pic.GH = gh; pic.G = new byte[gw * gh];
            if (count < 50)
            {
                // Nothing to go by: the convex hull alone.
                for (int j = 0; j < gh; j++) for (int i = 0; i < gw; i++)
                    pic.G[j * gw + i] = (byte)(255f * Mathf.Clamp01((Inside(pic.Hull, new Vector2(pic.MinX + (i + 0.5f) * cell, pic.MinZ + (j + 0.5f) * cell)) + 3f) / 3f));
                return count;
            }
            float R = 10f / cell;
            bool[] closed = Closed(occ, gw, gh, R);
            // 0.13.5: pieces sticking out past the walls (bridges, torches, posts outside the gates). For each piece reaching the
            // outline's edge: take its cells out and close again; if most of its footprint is then outside, it only stood
            // out there on its own, so it goes. Gatehouses sit in the wall line and stay inside without themselves.
            int dropped = 0;
            if (pieces != null && DropOutside)
            {
                var edgeDist = Dist(Not(closed), gw, gh);
                foreach (Bounds rb in pieces)
                {
                    if (rb.size.y > 4.5f) continue;   // only low pieces (bridges, torches, posts); buildings and gatehouses stay
                    int i0, j0, i1, j1;
                    if (!CellRect(pic, rb, out i0, out j0, out i1, out j1)) continue;
                    bool atEdge = false;
                    for (int j = j0; j <= j1 && !atEdge; j++) for (int i = i0; i <= i1; i++) if (edgeDist[j * gw + i] <= 4f / cell) { atEdge = true; break; }
                    if (!atEdge) continue;
                    var without = (bool[])occ.Clone();
                    for (int j = j0; j <= j1; j++) for (int i = i0; i <= i1; i++) without[j * gw + i] = false;
                    bool[] c2 = Closed(without, gw, gh, R);
                    int inside = 0, all = 0;
                    for (int j = j0; j <= j1; j++) for (int i = i0; i <= i1; i++) { all++; if (c2[j * gw + i]) inside++; }
                    if (all > 0 && inside < all * 0.4f) { occ = without; dropped++; }
                }
                if (dropped > 0) closed = Closed(occ, gw, gh, R);
            }
            pic.Dropped = dropped;
            float[] edge = Dist(Not(closed), gw, gh);
            for (int j = 0; j < gh; j++)
                for (int i = 0; i < gw; i++)
                {
                    int n = j * gw + i;
                    float a = Mathf.Clamp01(edge[n] / (2f / cell));
                    if (pic.Hull.Length >= 3) a *= Mathf.Clamp01((Inside(pic.Hull, new Vector2(pic.MinX + (i + 0.5f) * cell, pic.MinZ + (j + 0.5f) * cell)) + 2f) / 2f);
                    pic.G[n] = (byte)(a * 255f);
                }
            return count;
        }

        // 0.13.5's dropping of low pieces at the edge also took out big parts of the town (cloudhaacker's test); off until we have
        // something better to go by (the wall probe below).
        private const bool DropOutside = false;

        private static bool[] Not(bool[] a) { var b = new bool[a.Length]; for (int n = 0; n < a.Length; n++) b[n] = !a[n]; return b; }

        private static bool CellRect(Pic pic, Bounds rb, out int i0, out int j0, out int i1, out int j1)
        {
            i0 = Mathf.Max(0, Mathf.FloorToInt((rb.min.x - pic.MinX) / pic.Cell)); j0 = Mathf.Max(0, Mathf.FloorToInt((rb.min.z - pic.MinZ) / pic.Cell));
            i1 = Mathf.Min(pic.GW - 1, Mathf.FloorToInt((rb.max.x - pic.MinX) / pic.Cell)); j1 = Mathf.Min(pic.GH - 1, Mathf.FloorToInt((rb.max.z - pic.MinZ) / pic.Cell));
            return i1 >= i0 && j1 >= j0;
        }

        // Closing with radius R (cells) plus the spaces it encloses, then 2 m wider.
        private static bool[] Closed(bool[] occ, int gw, int gh, float R)
        {
            float[] dist = Dist(occ, gw, gh);
            var dil = new bool[occ.Length];
            for (int n = 0; n < occ.Length; n++) dil[n] = dist[n] <= R;
            var reach = new bool[occ.Length];
            var q = new Queue<int>();
            Action<int, int> Seed = (x0, y0) =>
            {
                int n0 = y0 * gw + x0;
                if (reach[n0] || dil[n0]) return;
                reach[n0] = true; q.Enqueue(n0);
            };
            for (int i = 0; i < gw; i++) { Seed(i, 0); Seed(i, gh - 1); }
            for (int j = 0; j < gh; j++) { Seed(0, j); Seed(gw - 1, j); }
            while (q.Count > 0)
            {
                int n = q.Dequeue(), x = n % gw, y = n / gw;
                if (x > 0) Seed(x - 1, y); if (x < gw - 1) Seed(x + 1, y); if (y > 0) Seed(x, y - 1); if (y < gh - 1) Seed(x, y + 1);
            }
            float[] toOut = Dist(reach, gw, gh);
            var closed = new bool[occ.Length];
            for (int n = 0; n < occ.Length; n++) closed[n] = toOut[n] > R - 2f / 0.5f;
            return closed;
        }

        // The background colour, also where the edge smoothing blended it into an edge (pink/purple fringes).
        private static bool IsKey(Color32 c)
        {
            if (c.r > 200 && c.g < 60 && c.b > 200) return true;
            return c.r > 120 && c.b > 120 && c.g < 110 && Mathf.Abs(c.r - c.b) < 70 && c.g < Mathf.Min(c.r, c.b) - 50;
        }

        // Chamfer distance (in cells) to the nearest true cell.
        private static float[] Dist(bool[] on, int w, int h)
        {
            var d = new float[w * h];
            for (int n = 0; n < d.Length; n++) d[n] = on[n] ? 0f : 1e9f;
            const float D = 1.4142f;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int n = y * w + x; float v = d[n];
                    if (v == 0f) continue;
                    if (x > 0) v = Mathf.Min(v, d[n - 1] + 1f);
                    if (y > 0)
                    {
                        v = Mathf.Min(v, d[n - w] + 1f);
                        if (x > 0) v = Mathf.Min(v, d[n - w - 1] + D);
                        if (x < w - 1) v = Mathf.Min(v, d[n - w + 1] + D);
                    }
                    d[n] = v;
                }
            for (int y = h - 1; y >= 0; y--)
                for (int x = w - 1; x >= 0; x--)
                {
                    int n = y * w + x; float v = d[n];
                    if (v == 0f) continue;
                    if (x < w - 1) v = Mathf.Min(v, d[n + 1] + 1f);
                    if (y < h - 1)
                    {
                        v = Mathf.Min(v, d[n + w] + 1f);
                        if (x < w - 1) v = Mathf.Min(v, d[n + w + 1] + D);
                        if (x > 0) v = Mathf.Min(v, d[n + w - 1] + D);
                    }
                    d[n] = v;
                }
            return d;
        }

        // For cloudhaacker: the photo and its outline as PNGs next to the saved picture.
        // 0.13.6/0.13.7 probe (cloudhaacker's idea): the invisible walls that keep the hero in town. 0.13.6 looked on layers 23/24 and
        // found only building boxes; the game's own ground check (FieldUtility.GetGroundHeight) uses mask 12582912 = layers
        // 22/23, and each collider's CollisionAttr says per triangle what it blocks (mask CAMERA = camera only). So: layers
        // 22-24, camera-only triangles skipped. Floor from rays down, then a fill from the hero's spot that steps 0.5 m unless
        // the floor jumps or a ray sideways at knee height hits a wall. Event points (the map's function points, where gate
        // exits should be) are listed and drawn. Saved as towns/town<map>-walls.png; not used for the outline yet.
        private const int WalkMask = 12582912 | (1 << 24);
        private static int camOnlySkipped;
        private static readonly Dictionary<string, int> attrSeen = new Dictionary<string, int>();

        private static bool Walkable(RaycastHit h)
        {
            CollisionAttrData d = null;
            try { var ca = h.collider != null ? h.collider.GetComponent<CollisionAttr>() : null; if (ca != null) d = ca.FindData(h.triangleIndex); } catch { }
            string key = d == null ? "no attr" : d.mask + "/" + d.atari + "/" + d.pass;
            int c; attrSeen.TryGetValue(key, out c); attrSeen[key] = c + 1;
            if (d != null && d.mask == COL_SELECT.CAMERA) { camOnlySkipped++; return false; }
            return true;
        }

        private static bool FirstHit(Vector3 o, Vector3 dir, float len, out RaycastHit best)
        {
            best = default(RaycastHit);
            RaycastHit[] hits = Physics.RaycastAll(o, dir, len, WalkMask, QueryTriggerInteraction.Ignore);
            float bd = float.MaxValue; bool any = false;
            foreach (RaycastHit h in hits) if (h.distance < bd && Walkable(h)) { bd = h.distance; best = h; any = true; }
            return any;
        }

        private struct EvBox { public string Name, Info, To; public Vector3 Pos, Size; public float RotY; public bool Door, Exit; }

        private static List<EvBox> EventPoints(Bounds area, bool raw = false)
        {
            var list = new List<EvBox>();
            var seen = new HashSet<object>();
            Action<CFuncPointMngr, string> Scan = (mngr, where) =>
            {
                if (mngr == null || !seen.Add(mngr)) return;
                for (int t = 1; t < 16; t++)
                {
                    try
                    {
                        mngr.GetStart((FP_TYPE)t);
                        CFuncPoint fp; int guard = 0;
                        while ((fp = mngr.Get()) != null && guard++ < 2000)
                        {
                            Vector3 p = fp.GetFuncPos(), sc = fp.GetFuncScale(), r = fp.GetFuncRot();
                            Vector3 up = p, us = sc; bool conv = false;
                            if (raw || !area.Contains(new Vector3(p.x, area.center.y, p.z)))
                            {
                                try { up = Conversion.DQ8ToUnityPos(p); Vector3 u2 = Conversion.DQ8ToUnityPos(p + sc); us = new Vector3(Mathf.Abs(u2.x - up.x), Mathf.Abs(u2.y - up.y), Mathf.Abs(u2.z - up.z)); conv = true; } catch { }
                            }
                            if (!area.Contains(new Vector3(up.x, area.center.y, up.z))) continue;
                            string ev = "", to = ""; bool door = false, exit = false;
                            if ((FP_TYPE)t == FP_TYPE.EVENT)
                                try { CFuncEventData e = fp.event_data; if (e != null && (e.type & EventTypeFlag.EV_FADE_OUT) != 0 && !string.IsNullOrEmpty(e.str)) { to = e.str; if (System.Text.RegularExpressions.Regex.IsMatch(e.str, @"^[a-z]+\d+i\d+$")) door = true; else exit = true; } if (e != null) ev = string.Format(" event {0} no {1} p {2},{3},{4} mark {5} str '{6}' func '{7}'", e.type, e.no, e.param1, e.param2, e.param3, e.draw_mark, e.str, e.funceventstr); } catch { }
                            list.Add(new EvBox { Name = fp.name, To = to, Pos = up, Size = us, RotY = r.y, Door = door, Exit = exit,
                                Info = string.Format("{0} [{1}] in {2}{3} on {4} raw pos {5:0.0},{6:0.0},{7:0.0} scale {8:0.00},{9:0.00},{10:0.00} rot {11:0.0}{12}",
                                    fp.name, (FP_TYPE)t, where, conv ? " (converted)" : "", fp.on_flg, p.x, p.y, p.z, sc.x, sc.y, sc.z, r.y, ev) });
                        }
                        mngr.GetEnd();
                    }
                    catch { }
                }
            };
            try
            {
                // dq_main.ActiveScene, CScene.Map, CSceneMap.Map, CMap.MapPartsList and CList.data are private: reflection.
                object sc = PrivField(typeof(dq_main), null, "ActiveScene");
                var maps = PrivField(typeof(CScene), sc, "Map") as Array;
                if (maps != null)
                    foreach (object sm in maps)
                    {
                        var cmap = PrivField(typeof(CSceneMap), sm, "Map") as CMap;
                        if (cmap == null) continue;
                        Scan(cmap.FuncPointMngr, "map");
                        var parts = PrivField(typeof(CMap), cmap, "MapPartsList") as Array;
                        if (parts == null) continue;
                        foreach (object head in parts)
                        {
                            object node = head; int g = 0;
                            var vis = new HashSet<object>();
                            while (node != null && vis.Add(node) && g++ < 5000)
                            {
                                var mp = PrivField(node.GetType(), node, "data") as CMapParts;
                                if (mp != null) Scan(mp.FuncPointMngr, "part");
                                var nx = node.GetType().GetMethod("GetNext", BindingFlags.Public | BindingFlags.Instance);
                                node = nx != null ? nx.Invoke(node, null) : null;
                            }
                        }
                    }
            }
            catch (Exception e) { Log("event points: " + (e.InnerException ?? e).Message); }
            return list;
        }

        // The town's ways indoors, in the scene's metres, for LiveShops. The way down a well is a ladder: the game names those "...-rng".
        internal struct Way { public Vector3 At; public string To; public bool Well; }
        internal static List<Way> WaysIn()
        {
            var list = new List<Way>();
            // The game keeps these in its own units; a town is a few hundred metres at most.
            foreach (EvBox e in EventPoints(new Bounds(Vector3.zero, new Vector3(2000f, 2000f, 2000f)), true))
                if (e.Door) list.Add(new Way { At = e.Pos, To = e.To, Well = (e.Name ?? "").EndsWith("-rng") });
            return list;
        }

        // Where a line of sight of the painting meets the ground: the lowest floor on it that isn't below the town, so no stall's roof.
        internal static bool GroundOn(Ray r, float low, out Vector3 at)
        {
            at = Vector3.zero;
            bool any = false;
            foreach (RaycastHit h in Physics.RaycastAll(r, 2000f, WalkMask, QueryTriggerInteraction.Ignore))
            {
                if (h.normal.y < 0.6f || h.point.y < low || any && h.point.y > at.y || !Walkable(h)) continue;
                at = h.point; any = true;
            }
            return any;
        }

        private static object PrivField(Type t, object o, string name)
        {
            if (t == null || (o == null && name != "ActiveScene")) return null;
            FieldInfo f = t.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
            return f != null ? f.GetValue(o) : null;
        }

        private static void WallProbe(int map, Pic pic, Vector3 hero)
        {
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                camOnlySkipped = 0; attrSeen.Clear();
                int gw = pic.GW, gh = pic.GH, N = gw * gh;
                float cell = pic.Cell, top = hero.y + 80f;
                var floor = new float[N];
                var has = new bool[N];
                RaycastHit hit;
                for (int j = 0; j < gh; j++)
                    for (int i = 0; i < gw; i++)
                    {
                        var o = new Vector3(pic.MinX + (i + 0.5f) * cell, top, pic.MinZ + (j + 0.5f) * cell);
                        if (FirstHit(o, Vector3.down, 200f, out hit)) { floor[j * gw + i] = hit.point.y; has[j * gw + i] = true; }
                    }
                var area = new Bounds(new Vector3(pic.MinX + gw * cell / 2f, hero.y, pic.MinZ + gh * cell / 2f), new Vector3(gw * cell, 400f, gh * cell));
                List<EvBox> evs;
                try { evs = EventPoints(area); } catch (Exception e) { evs = new List<EvBox>(); Log("event points: " + (e.InnerException ?? e).Message); }
                // 0.13.9: the walk starts from the hero and from every door and gate exit, so all of the town gets walked.
                var seedPts = new List<Vector3> { hero };
                foreach (EvBox e in evs) if (e.Door || e.Exit) seedPts.Add(e.Pos);
                var reach = new bool[N];
                var wall = new bool[N];
                var q = new Queue<int>();
                int start = -1, seeds = 0;
                foreach (Vector3 sp in seedPts)
                {
                    int si = Mathf.Clamp(Mathf.FloorToInt((sp.x - pic.MinX) / cell), 0, gw - 1), sj = Mathf.Clamp(Mathf.FloorToInt((sp.z - pic.MinZ) / cell), 0, gh - 1);
                    int best = -1; float bd = float.MaxValue;
                    for (int j = Mathf.Max(0, sj - 8); j <= Mathf.Min(gh - 1, sj + 8); j++)
                        for (int i = Mathf.Max(0, si - 8); i <= Mathf.Min(gw - 1, si + 8); i++)
                        {
                            int n = j * gw + i; if (!has[n]) continue;
                            float dd = (i - si) * (i - si) + (j - sj) * (j - sj); if (dd < bd) { bd = dd; best = n; }
                        }
                    if (best < 0 || reach[best]) continue;
                    if (start < 0) start = best;
                    reach[best] = true; q.Enqueue(best); seeds++;
                }
                if (start < 0) start = 0;
                int reached = seeds, rays = 0;
                int[] di = { 1, -1, 0, 0 }, dj = { 0, 0, 1, -1 };
                while (q.Count > 0)
                {
                    int n = q.Dequeue(), x = n % gw, y = n / gw;
                    for (int k = 0; k < 4; k++)
                    {
                        int nx = x + di[k], ny = y + dj[k];
                        if (nx < 0 || ny < 0 || nx >= gw || ny >= gh) continue;
                        int m = ny * gw + nx;
                        if (reach[m] || !has[m]) continue;
                        if (Mathf.Abs(floor[m] - floor[n]) > 0.8f) continue;
                        var a = new Vector3(pic.MinX + (x + 0.5f) * cell, Mathf.Max(floor[n], floor[m]) + 0.9f, pic.MinZ + (y + 0.5f) * cell);
                        rays++;
                        if (FirstHit(a, new Vector3(di[k], 0f, dj[k]), cell, out hit)) { wall[m] = true; continue; }
                        reach[m] = true; reached++; q.Enqueue(m);
                    }
                }
                var byLayer = new Dictionary<int, int>();
                foreach (Collider c in UnityEngine.Object.FindObjectsOfType<Collider>())
                {
                    if (c == null || !c.enabled || !c.bounds.Intersects(area)) continue;
                    int L = c.gameObject.layer; int cnt; byLayer.TryGetValue(L, out cnt); byLayer[L] = cnt + 1;
                }
                var sb = new System.Text.StringBuilder();
                foreach (var kv in byLayer) sb.Append(" layer ").Append(kv.Key).Append(" x").Append(kv.Value);
                var ab = new System.Text.StringBuilder();
                foreach (var kv in attrSeen) ab.Append(" [").Append(kv.Key).Append("] x").Append(kv.Value);
                for (int n = 0; n < N; n++) if (reach[n]) wall[n] = false;   // reached from another side: not a wall stop
                var oldG = (byte[])pic.G.Clone();
                bool[] fin = WallOutline(pic, wall, evs);
                if (MapKey.Debug) MelonLoader.MelonLogger.Msg(string.Format("town on field: town {0} wall probe: {1} of {2} squares have floor, walkable from the hero and {11} doors/gates: {3} ({4:0}% of the photo), {5} wall rays, {6} camera-only hits skipped, {7} ms; colliders{8}; triangle kinds (mask/atari/pass){9}; {10} event points",
                    map, Count(has), N, reached, 100f * reached / N, rays, camOnlySkipped, sw.ElapsedMilliseconds, sb, ab, evs.Count, seeds - 1));
                int shown = 0;
                if (!MapKey.Debug) return;   // the rest is the walls picture for lining up and bug reports
                foreach (EvBox e in evs) { if (shown++ >= 60) break; MelonLoader.MelonLogger.Msg("town on field:   point " + e.Info); }
                // Picture: black no floor, dark grey floor the hero can't reach, white reachable, red where a wall stopped the
                // fill, blue event points (box when they have a size, cross otherwise), yellow the photo's outline, green start.
                var px = new Color32[N];
                for (int n = 0; n < N; n++)
                    px[n] = reach[n] ? new Color32(235, 235, 235, 255) : wall[n] ? new Color32(220, 40, 40, 255) : has[n] ? new Color32(70, 70, 70, 255) : new Color32(0, 0, 0, 255);
                for (int j = 1; j < gh - 1; j++)
                    for (int i = 1; i < gw - 1; i++)
                    {
                        int n = j * gw + i;
                        if (oldG[n] > 127 && (oldG[n - 1] <= 127 || oldG[n + 1] <= 127 || oldG[n - gw] <= 127 || oldG[n + gw] <= 127)) px[n] = new Color32(255, 210, 0, 255);
                    }
                var blue = new Color32(40, 110, 255, 255);
                foreach (EvBox e in evs)
                {
                    int ci = Mathf.FloorToInt((e.Pos.x - pic.MinX) / cell), cj = Mathf.FloorToInt((e.Pos.z - pic.MinZ) / cell);
                    float hx = Mathf.Max(0.6f, e.Size.x / 2f), hz = Mathf.Max(0.6f, e.Size.z / 2f);
                    int rx = Mathf.Min(60, Mathf.CeilToInt(hx / cell)), rz = Mathf.Min(60, Mathf.CeilToInt(hz / cell));
                    for (int j = cj - rz; j <= cj + rz; j++)
                        for (int i = ci - rx; i <= ci + rx; i++)
                        {
                            if (i < 0 || j < 0 || i >= gw || j >= gh) continue;
                            bool edge = i == ci - rx || i == ci + rx || j == cj - rz || j == cj + rz || i == ci || j == cj;
                            if (edge) px[j * gw + i] = blue;
                        }
                }
                if (fin != null)
                    for (int j = 1; j < gh - 1; j++)
                        for (int i = 1; i < gw - 1; i++)
                        {
                            int n = j * gw + i;
                            if (fin[n] && (!fin[n - 1] || !fin[n + 1] || !fin[n - gw] || !fin[n + gw])) px[n] = new Color32(0, 255, 90, 255);
                        }
                px[start] = new Color32(0, 200, 0, 255);
                var t = new Texture2D(gw, gh, TextureFormat.RGBA32, false);
                t.SetPixels32(px); t.Apply();
                string dir = Path.Combine(Dir(), "towns");
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, "town" + map + "-walls.png"), t.EncodeToPNG());
                UnityEngine.Object.Destroy(t);
            }
            catch (Exception e) { Log("wall probe: " + (e.InnerException ?? e).Message); }
        }

        // 0.13.9, cloudhaacker's rule: the photo outline (BuildOutline) is the edge, except where a wall the walk ran into lies past it;
        // there the wall is the edge (whatever the yellow edge and those walls fence in counts as town). Then the town is cut
        // 1 m past each gate exit (event points that leave for another map, not doors into buildings), which drops the
        // bridges. Replaces pic.G (2 m soft edge); returns the new inside, or null if it looked wrong and the old edge stays.
        private static bool[] WallOutline(Pic pic, bool[] wall, List<EvBox> evs)
        {
            int gw = pic.GW, gh = pic.GH, N = gw * gh; float cell = pic.Cell;
            var Y = new bool[N]; int yIn = 0; double cx = 0, cy = 0;
            for (int n = 0; n < N; n++) if (pic.G[n] > 127) { Y[n] = true; yIn++; cx += n % gw; cy += n / gw; }
            if (yIn < 100) return null;
            cx /= yIn; cy /= yIn;
            // fence: the yellow inside plus the walls, their gaps bridged (1.5 m)
            float[] dw = Dist(wall, gw, gh);
            var fence = new bool[N];
            for (int n = 0; n < N; n++) fence[n] = Y[n] || dw[n] <= 1.5f / cell;
            var outside = new bool[N];
            var q = new Queue<int>();
            Action<int> Seed = n0 => { if (!outside[n0] && !fence[n0]) { outside[n0] = true; q.Enqueue(n0); } };
            for (int i = 0; i < gw; i++) { Seed(i); Seed((gh - 1) * gw + i); }
            for (int j = 0; j < gh; j++) { Seed(j * gw); Seed(j * gw + gw - 1); }
            while (q.Count > 0)
            {
                int n = q.Dequeue(), x = n % gw, y = n / gw;
                if (x > 0) Seed(n - 1); if (x < gw - 1) Seed(n + 1); if (y > 0) Seed(n - gw); if (y < gh - 1) Seed(n + gw);
            }
            var U = new bool[N];
            for (int n = 0; n < N; n++) U[n] = Y[n] || !outside[n] || wall[n];
            // close small gaps (1 m)
            float[] d1 = Dist(U, gw, gh);
            var dil = new bool[N]; for (int n = 0; n < N; n++) dil[n] = d1[n] <= 1f / cell;
            float[] d2 = Dist(Not(dil), gw, gh);
            for (int n = 0; n < N; n++) U[n] = d2[n] > 1f / cell;
            // gate cuts
            int exits = 0;
            foreach (EvBox e in evs)
            {
                if (!e.Exit) continue;
                float gx = (e.Pos.x - pic.MinX) / cell - 0.5f, gy = (e.Pos.z - pic.MinZ) / cell - 0.5f;
                float dx = gx - (float)cx, dy = gy - (float)cy, L = Mathf.Sqrt(dx * dx + dy * dy);
                if (L < 1f) continue;
                dx /= L; dy /= L; exits++;
                for (int j = 0; j < gh; j++)
                    for (int i = 0; i < gw; i++)
                    {
                        float off = (i - gx) * dx + (j - gy) * dy, side = Mathf.Abs(-(i - gx) * dy + (j - gy) * dx);
                        if (off > 1f / cell && side < 20f / cell) U[j * gw + i] = false;
                    }
            }
            // keep the part joined to the middle of the town
            int c0 = Mathf.Clamp((int)cy, 0, gh - 1) * gw + Mathf.Clamp((int)cx, 0, gw - 1);
            if (!U[c0]) { float bd = float.MaxValue; for (int n = 0; n < N; n++) if (U[n]) { float ddx = n % gw - (float)cx, ddy = n / gw - (float)cy, dd = ddx * ddx + ddy * ddy; if (dd < bd) { bd = dd; c0 = n; } } }
            var fin = new bool[N];
            if (U[c0]) { fin[c0] = true; q.Enqueue(c0); }
            while (q.Count > 0)
            {
                int n = q.Dequeue(), x = n % gw, y = n / gw;
                if (x > 0 && U[n - 1] && !fin[n - 1]) { fin[n - 1] = true; q.Enqueue(n - 1); }
                if (x < gw - 1 && U[n + 1] && !fin[n + 1]) { fin[n + 1] = true; q.Enqueue(n + 1); }
                if (y > 0 && U[n - gw] && !fin[n - gw]) { fin[n - gw] = true; q.Enqueue(n - gw); }
                if (y < gh - 1 && U[n + gw] && !fin[n + gw]) { fin[n + gw] = true; q.Enqueue(n + gw); }
            }
            // 0.13.10: fill enclosed holes. The outside fill can slip through a small gap in the walls into a pocket that the
            // gap closing then seals off (cloudhaacker's test: a C-shaped hole by the north-east stairs).
            var outer = new bool[N];
            Action<int> Out = n0 => { if (!outer[n0] && !fin[n0]) { outer[n0] = true; q.Enqueue(n0); } };
            for (int i = 0; i < gw; i++) { Out(i); Out((gh - 1) * gw + i); }
            for (int j = 0; j < gh; j++) { Out(j * gw); Out(j * gw + gw - 1); }
            while (q.Count > 0)
            {
                int n = q.Dequeue(), x = n % gw, y = n / gw;
                if (x > 0) Out(n - 1); if (x < gw - 1) Out(n + 1); if (y > 0) Out(n - gw); if (y < gh - 1) Out(n + gw);
            }
            int holes = 0;
            for (int n = 0; n < N; n++) if (!fin[n] && !outer[n]) { fin[n] = true; holes++; }
            int fIn = Count(fin), added = 0, removed = 0;
            for (int n = 0; n < N; n++) { if (fin[n] && !Y[n]) added++; if (!fin[n] && Y[n]) removed++; }
            if (fIn < yIn / 2 || fIn > yIn * 2)
            {
                MelonLoader.MelonLogger.Msg(string.Format("town on field: wall outline looked wrong ({0} squares against {1}); keeping the photo outline", fIn, yIn));
                return null;
            }
            float[] edge = Dist(Not(fin), gw, gh);
            for (int n = 0; n < N; n++) pic.G[n] = (byte)(255f * Mathf.Clamp01(edge[n] / (2f / cell)));
            MelonLoader.MelonLogger.Msg(string.Format(CultureInfo.InvariantCulture, "town on field: wall outline: {0} gate exit(s) cut 1 m out; {1:0} m2 added where walls lie past the photo outline, {2:0} m2 removed (bridges), {3:0} m2 of enclosed holes filled", exits, added * cell * cell, removed * cell * cell, holes * cell * cell));
            return fin;
        }

        private static int Count(bool[] a) { int c = 0; foreach (bool b in a) if (b) c++; return c; }

        private static void SaveDebug(int map, Texture2D tex, Pic pic)
        {
            try
            {
                string dir = Path.Combine(Dir(), "towns");
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, "town" + map + "-photo.png"), tex.EncodeToPNG());
                var o = new Texture2D(pic.GW, pic.GH, TextureFormat.RGBA32, false);
                var c = new Color32[pic.GW * pic.GH];
                for (int n = 0; n < c.Length; n++) { byte v = pic.G[n]; c[n] = new Color32(v, v, v, 255); }
                o.SetPixels32(c); o.Apply();
                File.WriteAllBytes(Path.Combine(dir, "town" + map + "-outline.png"), o.EncodeToPNG());
                UnityEngine.Object.Destroy(o);
            }
            catch (Exception e) { Log("saving the town photo PNGs: " + e.Message); }
        }

        private static float Cross(Vector2 o, Vector2 a, Vector2 b) { return (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x); }

        // Signed distance inside a counter-clockwise convex outline (negative outside).
        private static float Inside(Vector2[] hull, Vector2 p)
        {
            float best = float.MaxValue;
            for (int i = 0; i < hull.Length; i++)
            {
                Vector2 a = hull[i], b = hull[(i + 1) % hull.Length];
                Vector2 e = b - a;
                float len = e.magnitude;
                if (len < 1e-4f) continue;
                float dist = (e.x * (p.y - a.y) - e.y * (p.x - a.x)) / len;   // left of the edge = inside
                if (dist < best) best = dist;
            }
            return best;
        }

        private static int MaskToHull(Color32[] px, int pw, int ph, float minX, float minZ, float w, float d, Vector2[] hull)
        {
            if (hull.Length < 3) return 0;
            const float feather = 3f;
            int cut = 0;
            for (int j = 0; j < ph; j++)
            {
                float z = minZ + (j + 0.5f) / ph * d;   // rows run bottom (min z) to top
                for (int i = 0; i < pw; i++)
                {
                    int n = j * pw + i;
                    if (px[n].a == 0) continue;
                    float k = Mathf.Clamp01((Inside(hull, new Vector2(minX + (i + 0.5f) / pw * w, z)) + feather) / feather);
                    if (k >= 1f) continue;
                    px[n].a = (byte)(px[n].a * k);
                    cut++;
                }
            }
            return cut;
        }

        // Alpha of opaque pixels next to keyed ones halved, so the cut edge isn't jagged.
        private static void Soften(Color32[] px, int w, int h)
        {
            var edge = new List<int>();
            for (int y = 1; y < h - 1; y++)
                for (int x = 1; x < w - 1; x++)
                {
                    int i = y * w + x;
                    if (px[i].a == 0) continue;
                    if (px[i - 1].a == 0 || px[i + 1].a == 0 || px[i - w].a == 0 || px[i + w].a == 0) edge.Add(i);
                }
            foreach (int i in edge) px[i].a = 128;
        }

        // ---------- disk: a small header + gzip of the raw RGBA rows, written on a background thread ----------
        // 0.14.0: photos from earlier versions (town<map>.v4 .. v9.raw.gz, and the first town<map>.raw.gz) are deleted once.
        private static bool oldCleaned;
        private static void CleanOld()
        {
            if (oldCleaned) return;
            oldCleaned = true;
            try
            {
                string dir = Path.Combine(Dir(), "towns");
                if (!Directory.Exists(dir)) return;
                string keep = Path.GetFileName(PicPath(0)).Substring("town0".Length);   // ".vNN.raw.gz"
                int n = 0;
                foreach (string f in Directory.GetFiles(dir, "town*.raw.gz"))
                {
                    if (f.EndsWith(keep, StringComparison.OrdinalIgnoreCase)) continue;
                    try { File.Delete(f); n++; } catch (Exception) { }
                }
                if (n > 0) Log("deleted " + n + " town photo(s) from earlier versions");
            }
            catch (Exception) { }
        }

        private static string PicPath(int map, int band) { return band < 0 ? PicPath(map) : Path.Combine(Path.Combine(Dir(), "towns"), "town" + map + ".b" + band + ".v10.raw.gz"); }
        private static string PicPath(int map) { return Path.Combine(Path.Combine(Dir(), "towns"), "town" + map + ".v10.raw.gz"); }

        private static void Save(int map, Pic pic, Color32[] px, int w, int h)
        {
            byte[] raw = new byte[px.Length * 4];
            for (int i = 0; i < px.Length; i++) { raw[i * 4] = px[i].r; raw[i * 4 + 1] = px[i].g; raw[i * 4 + 2] = px[i].b; raw[i * 4 + 3] = px[i].a; }
            string path = PicPath(map, pic.Band);
            float a = pic.MinX, bz = pic.MinZ, c = pic.MaxX, dz = pic.MaxZ;
            Vector2[] hull = pic.Hull; byte[] grid = pic.G; int gw = pic.GW, gh = pic.GH;
            new Thread(delegate ()
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    using (FileStream fs = File.Create(path))
                    using (GZipStream gz = new GZipStream(fs, CompressionMode.Compress))
                    using (BinaryWriter bw = new BinaryWriter(gz))
                    {
                        bw.Write(0x4D485434); bw.Write(w); bw.Write(h); bw.Write(a); bw.Write(bz); bw.Write(c); bw.Write(dz);
                        bw.Write(hull.Length); foreach (Vector2 q in hull) { bw.Write(q.x); bw.Write(q.y); }
                        bw.Write(grid != null ? gw : 0); bw.Write(grid != null ? gh : 0); if (grid != null) bw.Write(grid);
                        bw.Write(raw);
                    }
                }
                catch (Exception) { }
            }) { IsBackground = true }.Start();
        }

        private static Pic Load(int map)
        {
            Pic p;
            if (pics.TryGetValue(map, out p)) return p;
            CleanOld();
            bool settled;
            int band = Band(out settled);
            string path = PicPath(map, band);
            // None for this time yet: day, evening, morning, night, then one from before 0.22.0.
            foreach (int other in new[] { 1, 2, 0, 3, -1 }) { if (File.Exists(path)) break; band = other; path = PicPath(map, other); }
            pics[map] = null;
            if (!File.Exists(path)) return null;
            try
            {
                using (FileStream fs = File.OpenRead(path))
                using (GZipStream gz = new GZipStream(fs, CompressionMode.Decompress))
                using (BinaryReader br = new BinaryReader(gz))
                {
                    if (br.ReadInt32() != 0x4D485434) return null;
                    int w = br.ReadInt32(), h = br.ReadInt32();
                    p = new Pic { Band = band, MinX = br.ReadSingle(), MinZ = br.ReadSingle(), MaxX = br.ReadSingle(), MaxZ = br.ReadSingle() };
                    int hn = br.ReadInt32();
                    p.Hull = new Vector2[Mathf.Clamp(hn, 0, 4096)];
                    for (int i = 0; i < p.Hull.Length; i++) p.Hull[i] = new Vector2(br.ReadSingle(), br.ReadSingle());
                    int ggw = br.ReadInt32(), ggh = br.ReadInt32();
                    if (ggw > 0 && ggh > 0) { p.GW = ggw; p.GH = ggh; p.G = br.ReadBytes(ggw * ggh); if (p.G.Length != ggw * ggh) p.G = null; }
                    byte[] raw = br.ReadBytes(w * h * 4);
                    if (raw.Length != w * h * 4) return null;
                    p.Tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                    p.Tex.LoadRawTextureData(raw);
                    p.Tex.Apply(false, false);
                    p.Tex.wrapMode = TextureWrapMode.Clamp;
                    p.Tex.filterMode = FilterMode.Bilinear;
                }
                pics[map] = p;
                Log("town " + map + ": " + BandName(p.Band) + " picture from an earlier visit loaded (" + p.Tex.width + "x" + p.Tex.height + ")");
                return p;
            }
            catch (Exception e) { Log("town " + map + ": " + e.Message); return null; }
        }

        // ---------- drawing on the field map ----------
        private struct Shown { public int Map; public Vector2[] Q; }
        private static readonly List<Shown> shown = new List<Shown>();

        public static void Draw()
        {
            shown.Clear();
            if (!MapKey.TownPhotos) return;
            if (Event.current.type != EventType.Repaint || !MapKey.ChestsAllowed()) return;
            if (GameApi.MapNo() != MapGeo.FieldMap) return;
            object mr; bool world;
            if (!MrMap.Ready(out mr, out world) || !world) return;
            Vector3 hero, rot; Vector2 heroMu; bool placeWorld;
            if (!LivePosProbe.Read(out hero, out rot) || !MapGeo.MuNow(hero, hero, out heroMu, out placeWorld)) return;
            MapView v; float upm;
            if (!MrMap.Read(mr, true, heroMu, out v, out upm) || v.HalfW <= 0f || v.HalfH <= 0f) return;
            float W = Screen.width, H = Screen.height, picH = H * v.G;
            if (Time.unscaledTime >= nextScan)
            {
                nextScan = Time.unscaledTime + 2f;
                foreach (int m in Places().Keys) Load(m);
            }
            if (!Material()) return;
            Func<Vector2, Vector2> toGui = mu => new Vector2(W * (0.5f + (mu.x - v.C.x) / (2f * v.HalfW)), picH * (0.5f - (mu.y - v.C.y) / (2f * v.HalfH)));
            GL.PushMatrix();
            GL.Viewport(new Rect(0f, H - picH, W, picH));
            GL.LoadPixelMatrix(0f, W, H - picH, H);
            try
            {
                foreach (var kv in Places())
                {
                    Pic p;
                    if (!pics.TryGetValue(kv.Key, out p) || p == null || p.Tex == null) continue;
                    Vector2[] q = new Vector2[4];
                    float[] xs = { p.MinX, p.MaxX, p.MaxX, p.MinX }, zs = { p.MinZ, p.MinZ, p.MaxZ, p.MaxZ };
                    for (int i = 0; i < 4; i++)
                    {
                        Vector2 f = ToField(kv.Value, xs[i], zs[i]);
                        q[i] = toGui(MapGeo.FieldMuOf(new Vector3(f.x, 0f, f.y)));
                    }
                    float minx = Mathf.Min(Mathf.Min(q[0].x, q[1].x), Mathf.Min(q[2].x, q[3].x)), maxx = Mathf.Max(Mathf.Max(q[0].x, q[1].x), Mathf.Max(q[2].x, q[3].x));
                    float miny = Mathf.Min(Mathf.Min(q[0].y, q[1].y), Mathf.Min(q[2].y, q[3].y)), maxy = Mathf.Max(Mathf.Max(q[0].y, q[1].y), Mathf.Max(q[2].y, q[3].y));
                    if (maxx < 0f || minx > W || maxy < 0f || miny > picH || maxx - minx < 2f) continue;
                    mat.mainTexture = p.Tex;
                    mat.SetPass(0);
                    GL.Begin(GL.QUADS);
                    GL.Color(Color.white);
                    float[] us = { 0f, 1f, 1f, 0f }, vs = { 0f, 0f, 1f, 1f };
                    for (int i = 0; i < 4; i++) { GL.TexCoord2(us[i], vs[i]); GL.Vertex3(q[i].x, H - q[i].y, 0f); }
                    GL.End();
                    shown.Add(new Shown { Map = kv.Key, Q = q });
                }
            }
            finally
            {
                GL.PopMatrix();
                GL.Viewport(new Rect(0f, 0f, W, H));
            }
            if (shown.Count > 0) DrawHeroArrow(mr, heroMu, v, W, picH);
        }

        private static bool Material()
        {
            if (mat != null) return true;
            foreach (string n in new[] { "Sprites/Default", "UI/Default", "Unlit/Transparent" })
            {
                Shader s = Shader.Find(n);
                if (s == null) continue;
                mat = new Material(s) { hideFlags = HideFlags.HideAndDontSave };
                Log("drawing with shader " + n);
                return true;
            }
            Log("no shader to draw town pictures with");
            return false;
        }

        // MR's hero arrow lives in its map picture, under our town; draw its sprites again on top (same sums as the minimap).
        private static Type spriteType;
        private static MethodInfo uvM, matM, pivotM, colorM;

        private static void DrawHeroArrow(object mr, Vector2 heroMu, MapView v, float W, float picH)
        {
            Transform mark = MrMap.Cursor(mr, true);
            Transform layer = mark != null ? MrMap.UnitsLayer(mr, true, mark) : null;
            if (mark == null || layer == null) return;
            if (spriteType == null)
            {
                spriteType = GameApi.Find("UISprite");
                if (spriteType == null) return;
                uvM = spriteType.GetMethod("get_outerUV", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                matM = spriteType.GetMethod("get_material", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                pivotM = spriteType.GetMethod("get_pivotOffset", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                colorM = spriteType.GetMethod("get_color", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
            }
            if (uvM == null || matM == null || pivotM == null) return;
            Vector3 fix = mark.position - layer.TransformPoint(new Vector3(heroMu.x, heroMu.y, 0f));
            Func<Vector3, Vector2> toGui = p =>
            {
                Vector3 m = layer.InverseTransformPoint(p - fix);
                return new Vector2(W * (0.5f + (m.x - v.C.x) / (2f * v.HalfW)), picH * (0.5f - (m.y - v.C.y) / (2f * v.HalfH)));
            };
            GUI.BeginGroup(new Rect(0f, 0f, W, picH));
            foreach (Component sp in mark.GetComponentsInChildren(spriteType, false))
            {
                try
                {
                    if (!((Behaviour)sp).enabled) continue;
                    Material m = matM.Invoke(sp, null) as Material;
                    Texture tex = m != null ? m.mainTexture : null;
                    if (tex == null) continue;
                    Rect uv = (Rect)uvM.Invoke(sp, null);
                    Vector2 po = (Vector2)pivotM.Invoke(sp, null);
                    Transform t = sp.transform;
                    Vector2 g0 = toGui(t.TransformPoint(new Vector3(po.x, po.y - 1f, 0f)));
                    Vector2 g1 = toGui(t.TransformPoint(new Vector3(po.x + 1f, po.y - 1f, 0f)));
                    Vector2 g3 = toGui(t.TransformPoint(new Vector3(po.x, po.y, 0f)));
                    Vector2 across = g1 - g0, up = g3 - g0;
                    float w = across.magnitude, h = up.magnitude;
                    if (w < 1f || h < 1f) continue;
                    Vector2 centre = (g1 + g3) * 0.5f;
                    if (across.x * up.y - across.y * up.x > 0f) uv = new Rect(uv.xMax, uv.y, -uv.width, uv.height);
                    Matrix4x4 keep = GUI.matrix; Color kc = GUI.color;
                    if (colorM != null) GUI.color = (Color)colorM.Invoke(sp, null);
                    UnityEngine.GUIUtility.RotateAroundPivot(Mathf.Atan2(across.y, across.x) * Mathf.Rad2Deg, centre);
                    GUI.DrawTextureWithTexCoords(new Rect(centre.x - w * 0.5f, centre.y - h * 0.5f, w, h), tex, uv, true);
                    GUI.matrix = keep; GUI.color = kc;
                }
                catch (Exception e) { Log("hero arrow on the field map: " + (e.InnerException ?? e).Message); }
            }
            GUI.EndGroup();
        }

        // ---------- tuning keys ----------
        private static void Keys()
        {
            if (!(Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))) return;
            bool big = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            float dx = 0f, dz = 0f, dr = 0f, ds = 1f; bool reset = false;
            float step = big ? 10f : 1f;
            // Map up is field -Z, map right is field -X (MapCamera 0.6.4's F5 view is turned the same way).
            if (Input.GetKeyDown(KeyCode.I)) dz = -step;
            if (Input.GetKeyDown(KeyCode.K)) dz = step;
            if (Input.GetKeyDown(KeyCode.J)) dx = step;
            if (Input.GetKeyDown(KeyCode.L)) dx = -step;
            if (Input.GetKeyDown(KeyCode.U)) dr = big ? 5f : 0.5f;
            if (Input.GetKeyDown(KeyCode.O)) dr = big ? -5f : -0.5f;
            if (Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus)) ds = big ? 0.95f : 0.99f;
            if (Input.GetKeyDown(KeyCode.Equals) || Input.GetKeyDown(KeyCode.KeypadPlus)) ds = big ? 1.05f : 1.01f;
            if (Input.GetKeyDown(KeyCode.Alpha0)) reset = true;
            float dy = 0f;
            if (Input.GetKeyDown(KeyCode.R) || Input.GetKeyDown(KeyCode.PageUp)) dy = big ? 5f : 0.5f;
            if (Input.GetKeyDown(KeyCode.F) || Input.GetKeyDown(KeyCode.PageDown)) dy = big ? -5f : -0.5f;
            if (dx == 0f && dz == 0f && dr == 0f && ds == 1f && dy == 0f && !reset) return;
            int map = sheetMap != int.MinValue ? sheetMap : (shown.Count > 0 ? shown[0].Map : int.MinValue);
            if (map == int.MinValue) { Log("tuning keys: no town showing to move (use them during a fly-up or MapCamera's F5 fly test on the field)"); return; }
            Place p = Places()[map];
            if (reset) { if (builtIn.ContainsKey(map)) p = builtIn[map]; }
            else
            {
                // Turn and grow around the town picture's centre so it stays put while you adjust.
                Pic pic = pics[map];
                float cx = (pic.MinX + pic.MaxX) * 0.5f, cz = (pic.MinZ + pic.MaxZ) * 0.5f;
                Vector2 before = ToField(p, cx, cz);
                p.R += dr; p.S *= ds;
                Vector2 after = ToField(p, cx, cz);
                p.Tx += before.x - after.x + dx; p.Tz += before.y - after.y + dz; p.Ty += dy;
            }
            Places()[map] = p;
            SavePlaces();
            DropSheet(map);
            MelonLogger.Msg(string.Format(CultureInfo.InvariantCulture, "town on field: town {0} on the field: scale {1:0.0000}, turn {2:0.00}, at {3:0.00},{4:0.00}, height {5:0.00}{6}", map, p.S, p.R, p.Tx, p.Tz, p.Ty, reset ? " (built-in values)" : ""));
        }

        // ---------- the town as a sheet in the 3D field (fly-up and MapCamera's F5 fly test) ----------
        // A flat picture on the town's place on the field, drawn after the scene and over it (the field has no town there),
        // only while a fly-up is running, so it is never seen while walking about.
        private static readonly Dictionary<int, GameObject> sheets = new Dictionary<int, GameObject>();
        private static Material sheetMat;
        private static int sheetMap = int.MinValue;
        private static float nextSheetCheck;
        private static bool flyTestOn;
        internal static bool FlyTestOn { get { return flyTestOn; } }

        // Which flight is running (4x a second): MapCamera's F5 fly test or our own.
        private static void FindFlight()
        {
            float now = Time.unscaledTime;
            if (now >= nextSheetCheck)
            {
                nextSheetCheck = now + 0.25f;
                flyTestOn = false;
                flyCam = null;
                foreach (Camera c in Camera.allCameras)
                {
                    if (c == null) continue;
                    if (c.name == "MapCameraFlyTest") { flyTestOn = true; flyCam = c; break; }
                    if (c.name == "MapHaacksFlyAway") flyCam = c;
                }
            }
        }

        private static Camera Seen() { return flyTestOn ? flyCam : (MapKey.FlyCamera != null ? MapKey.FlyCamera : flyCam); }

        private static void Sheets()
        {
            bool want = GameApi.MapNo() == MapGeo.FieldMap && (MapKey.Busy || flyTestOn);
            sheetMap = int.MinValue;
            foreach (var kv in Places())
            {
                GameObject go;
                sheets.TryGetValue(kv.Key, out go);
                if (!want || Kept.ShowsTown(kv.Key) || Kept.Coming(kv.Key))          // 0.25.0: the real town stands there
                {
                    if (go != null && go.activeSelf) go.SetActive(false);
                    ShowFieldTown(kv.Key, true);
                    continue;
                }
                if (go == null)
                {
                    Pic pic = Load(kv.Key);
                    if (pic == null || pic.Tex == null) continue;
                    go = MakeSheet(kv.Key, kv.Value, pic);
                    if (go == null) continue;
                    sheets[kv.Key] = go;
                }
                if (!go.activeSelf) go.SetActive(true);
                sheetMap = kv.Key;
                // 0.13.3: fades in as the camera climbs from 25 m to 80 m above the town (and out on the way down); once it is
                // mostly in, the field's own model of the town is switched off so only the photo shows.
                // 0.13.4: our own flight camera renders by hand, so it isn't in Camera.allCameras; read it from MapKey.
                Camera seen = Seen();
                float up = seen != null ? seen.transform.position.y - kv.Value.Ty : 1000f;
                float a = Mathf.Clamp01((up - 25f) / 55f);
                a = a * a * (3f - 2f * a);
                MeshRenderer mr = go.GetComponent<MeshRenderer>();
                if (mr != null && mr.sharedMaterial != null) { Color col = Color.white; col.a = a; mr.sharedMaterial.color = col; }
                ShowFieldTown(kv.Key, a < 0.6f);
            }
            if (!want) foreach (int m in new List<int>(hiddenField.Keys)) ShowFieldTown(m, true);
        }

        // The field's own model of a town: every renderer whose middle is inside the town's outline placed on the field and
        // that isn't sky-sized (the ground tiles under it stay), not ours, not people.
        private static readonly Dictionary<int, List<Renderer>> hiddenField = new Dictionary<int, List<Renderer>>();
        private static Camera flyCam;

        private static void ShowFieldTown(int map, bool show)
        {
            List<Renderer> list;
            if (show)
            {
                if (!hiddenField.TryGetValue(map, out list)) return;
                foreach (Renderer r in list) if (r != null) r.enabled = true;
                hiddenField.Remove(map);
                return;
            }
            if (hiddenField.ContainsKey(map)) return;
            Pic pic; Place p;
            if (!pics.TryGetValue(map, out pic) || pic == null || pic.Hull.Length < 3 || !Places().TryGetValue(map, out p)) return;
            var outline = new Vector2[pic.Hull.Length];
            for (int i = 0; i < outline.Length; i++) outline[i] = ToField(p, pic.Hull[i].x, pic.Hull[i].y);
            // The turn can flip the winding; make it counter-clockwise again.
            float area = 0f;
            for (int i = 0; i < outline.Length; i++) { Vector2 a0 = outline[i], b0 = outline[(i + 1) % outline.Length]; area += a0.x * b0.y - b0.x * a0.y; }
            if (area < 0f) Array.Reverse(outline);
            list = new List<Renderer>();
            foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || r is SkinnedMeshRenderer) continue;
                if (r.name.StartsWith("MapHaacks") || (r.transform.root != null && r.transform.root.name.StartsWith("MapHaacks"))) continue;
                Bounds rb = r.bounds;
                if (rb.size.x > 250f || rb.size.z > 250f) continue;
                if (OverPhoto(r, rb, pic, p)) { r.enabled = false; list.Add(r); continue; }
                // Wholly inside the town's outline: the walls, houses and smoke, never a ground tile or a bridge outside the walls.
                if (Inside(outline, new Vector2(rb.center.x, rb.center.z)) < -10f) continue;
                if (!InTown(pic, p, rb.min.x, rb.min.z) || !InTown(pic, p, rb.max.x, rb.min.z) || !InTown(pic, p, rb.max.x, rb.max.z) || !InTown(pic, p, rb.min.x, rb.max.z)) continue;
                r.enabled = false;
                list.Add(r);
            }
            hiddenField[map] = list;
            if (fieldLogs < 6) { fieldLogs++; Log("town " + map + ": the field's own town model switched off while the photo shows (" + list.Count + " pieces)"); }
        }
        private static int fieldLogs, overLogs;

        // 0.22.1: glows and other see-through pieces of the field that would still be drawn over the town's photo. Smoke stays.
        private static bool OverPhoto(Renderer r, Bounds b, Pic pic, Place p)
        {
            if (r is ParticleSystemRenderer || !InTown(pic, p, b.center.x, b.center.z)) return false;
            int queue = 0;
            string shader = "";
            foreach (Material m in r.sharedMaterials) if (m != null && m.renderQueue > queue) { queue = m.renderQueue; shader = m.shader != null ? m.shader.name : ""; }
            if (queue <= 3000 || shader.IndexOf("Kemuri", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            bool over = queue >= SheetQueue && b.size.x < 150f && b.size.z < 150f;
            if (overLogs < 24) { overLogs++; Log(string.Format(CultureInfo.InvariantCulture, "over the town's photo: {0} ({1}) queue {2}, size {3:0}x{4:0}, height {5:0}..{6:0}{7}", r.name, shader, queue, b.size.x, b.size.z, b.min.y, b.max.y, over ? ", switched off" : ", now under it")); }
            return over;
        }

        private static readonly List<Renderer> townOff = new List<Renderer>();
        private static int townOffMap = int.MinValue, townOffLogs;

        // While the map key's flight runs in a town, the town's own pieces that lie wholly outside its outline (trees, grass
        // slabs past the walls) are switched off; back on when it ends or the place changes.
        // 0.14.0: TownPhotos switched off: put everything back the way the game had it.
        private static bool photosOffDone;
        private static void PhotosOff()
        {
            try
            {
                foreach (GameObject go in sheets.Values) if (go != null && go.activeSelf) go.SetActive(false);
                foreach (int m in new List<int>(hiddenField.Keys)) ShowFieldTown(m, true);
                foreach (Renderer r in townOff) if (r != null) r.enabled = true;
                townOff.Clear();
                townOffMap = int.MinValue;
                Land.Free();
            }
            catch (Exception) { }
        }

        private static void TownOutside()
        {
            int map = GameApi.MapNo();
            bool want = MapKey.Busy && map > 0 && map != MapGeo.FieldMap;
            if (!want || map != townOffMap)
            {
                foreach (Renderer r in townOff) if (r != null) r.enabled = true;
                townOff.Clear();
                townOffMap = int.MinValue;
                if (!want) return;
            }
            if (townOffMap == map) return;
            Pic pic;
            if (!pics.TryGetValue(map, out pic) || pic == null) pic = Load(map);
            if (pic == null || pic.G == null) return;
            townOffMap = map;
            foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || r is SkinnedMeshRenderer) continue;
                if (r.name.StartsWith("MapHaacks") || (r.transform.root != null && r.transform.root.name.StartsWith("MapHaacks"))) continue;
                Bounds rb = r.bounds;
                if (rb.size.x > 300f || rb.size.z > 300f) continue;
                if (pic.A(rb.min.x, rb.min.z) > 0.05f || pic.A(rb.max.x, rb.min.z) > 0.05f || pic.A(rb.max.x, rb.max.z) > 0.05f || pic.A(rb.min.x, rb.max.z) > 0.05f || pic.A(rb.center.x, rb.center.z) > 0.05f) continue;
                if (Mathf.Abs(rb.center.x - (pic.MinX + pic.MaxX) * 0.5f) > 250f || Mathf.Abs(rb.center.z - (pic.MinZ + pic.MaxZ) * 0.5f) > 250f) continue;
                r.enabled = false;
                townOff.Add(r);
            }
            if (townOffLogs < 6) { townOffLogs++; Log("town " + map + ": " + townOff.Count + " pieces outside the walls switched off for the flight"); }
        }

        private static bool InTown(Pic pic, Place p, float fx, float fz)
        {
            Vector2 t = FromField(p, fx, fz);
            if (pic.G == null) return Inside(pic.Hull, t) >= -10f;
            return pic.A(t.x, t.y) > 0.3f;
        }

        private static Vector2 FromField(Place p, float fx, float fz)
        {
            float r = -p.R * Mathf.Deg2Rad, c = Mathf.Cos(r), s = Mathf.Sin(r);
            float x = (fx - p.Tx) / p.S, z = (fz - p.Tz) / p.S;
            return new Vector2(x * c - z * s, x * s + z * c);
        }

        private const int SheetQueue = 22990;

        private static GameObject MakeSheet(int map, Place p, Pic pic)
        {
            if (sheetMat == null)
            {
                Shader sh = Shader.Find("UI/Default");
                bool ui = sh != null;
                if (sh == null) sh = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent");
                if (sh == null) { Log("no shader for the town sheet"); return null; }
                sheetMat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
                // Over the field whatever its height (UI/Default takes its depth test from this property).
                if (ui) sheetMat.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
                // 0.22.1: after the field's own see-through pieces (they lay over the photo as light and dark patches, so it looked
                // see-through: cloudhaacker), but still before the smoke (23000).
                sheetMat.renderQueue = SheetQueue;
                Log("town sheet drawn with " + sh.name + (ui ? " (always on top)" : " (depth-tested, lifted 1 m)"));
            }
            Material m = new Material(sheetMat) { mainTexture = pic.Tex, hideFlags = HideFlags.HideAndDontSave };
            float y = p.Ty + (sheetMat.shader.name == "UI/Default" ? 0.2f : 1f);
            float[] xs = { pic.MinX, pic.MaxX, pic.MaxX, pic.MinX }, zs = { pic.MinZ, pic.MinZ, pic.MaxZ, pic.MaxZ };
            var verts = new Vector3[4];
            for (int i = 0; i < 4; i++) { Vector2 f = ToField(p, xs[i], zs[i]); verts[i] = new Vector3(f.x, y, f.y); }
            var mesh = new Mesh();
            mesh.vertices = verts;
            mesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2, 0, 1, 2, 0, 2, 3 };   // both sides
            mesh.RecalculateBounds();
            var go = new GameObject("MapHaacksTownSheet" + map);
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.layer = 0;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            Log(string.Format(CultureInfo.InvariantCulture, "town {0}: sheet laid on the field at {1:0.0},{2:0.0} (height {3:0.0})", map, (verts[0].x + verts[2].x) * 0.5f, (verts[0].z + verts[2].z) * 0.5f, y));
            return go;
        }

        private static void DropSheet(int map)
        {
            GameObject go;
            if (!sheets.TryGetValue(map, out go) || go == null) return;
            MeshFilter mf = go.GetComponent<MeshFilter>();
            if (mf != null) UnityEngine.Object.Destroy(mf.sharedMesh);
            MeshRenderer r = go.GetComponent<MeshRenderer>();
            if (r != null) UnityEngine.Object.Destroy(r.sharedMaterial);
            UnityEngine.Object.Destroy(go);
            sheets.Remove(map);
        }

        private static void Log(string s) { if (logs < 150) { logs++; MelonLogger.Msg("town on field: " + s); } }
    }
}
