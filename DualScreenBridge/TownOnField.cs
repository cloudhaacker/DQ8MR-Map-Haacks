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
    internal static class TownOnField
    {
        private struct Place { public float S, R, Tx, Tz, Ty; }
        private sealed class Pic { public Texture2D Tex; public float MinX, MinZ, MaxX, MaxZ; public Vector2[] Hull = new Vector2[0]; }

        private static readonly Dictionary<int, Place> builtIn = new Dictionary<int, Place>
        {
            // Farebury (map 1): first from the two gates in the 0.12.6 log, then lined up by eye.
            { 1, new Place { S = 1.0586f, R = 37.27f, Tx = -1590.14f, Tz = -1308.86f, Ty = 30.3f } },   // John's by-eye fit on the clean photo, 2026-12-15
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
                Keys();
                Sheets();
                if (!MapKey.IsRising) return;
                int map = GameApi.MapNo();
                if (map <= 0 || map == MapGeo.FieldMap || tried.Contains(map)) return;
                if (!OutdoorTown()) return;
                tried.Add(map);
                if (Load(map) != null) return;   // already photographed on an earlier visit
                Capture(map);
            }
            catch (Exception e) { Log("capture: " + (e.InnerException ?? e).Message); }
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
                    Log(string.Format(CultureInfo.InvariantCulture, "  in the photo: {0} (parent {1}, shader {2}) {3:0}x{4:0} m at {5:0},{6:0}, height {7:0.0}..{8:0.0}",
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
            rt.antiAliasing = 4;
            RenderTexture prev = RenderTexture.active;
            Texture2D tex = new Texture2D(pw, ph, TextureFormat.RGBA32, false);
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
                bool bg = c.r > 200 && c.g < 60 && c.b > 200;
                if (bg) { px[i] = new Color32(0, 0, 0, 0); keyed++; } else px[i].a = 255;
            }
            Vector2[] hull = TownHull(inc, b);
            int cut = MaskToHull(px, pw, ph, minX, minZ, w, d, hull);
            Soften(px, pw, ph);
            tex.SetPixels32(px);
            tex.Apply(false, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            var pic = new Pic { Tex = tex, MinX = minX, MinZ = minZ, MaxX = maxX, MaxZ = maxZ, Hull = hull };
            Log(string.Format(CultureInfo.InvariantCulture, "town {0}: outline of the walled town from {1} corners, {2:0}% of the photo outside it made see-through", map, hull.Length, 100f * cut / px.Length));
            pics[map] = pic;
            Log(string.Format(CultureInfo.InvariantCulture, "town {0}: photographed from above, {1}x{2} px, x {3:0.0}..{4:0.0}, z {5:0.0}..{6:0.0}, {7} renderers left out, {8:0}% background, {9} ms",
                map, pw, ph, minX, maxX, minZ, maxZ, wasOn.Count, 100f * keyed / px.Length, watch.ElapsedMilliseconds));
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
        private static string PicPath(int map) { return Path.Combine(Path.Combine(Dir(), "towns"), "town" + map + ".v3.raw.gz"); }

        private static void Save(int map, Pic pic, Color32[] px, int w, int h)
        {
            byte[] raw = new byte[px.Length * 4];
            for (int i = 0; i < px.Length; i++) { raw[i * 4] = px[i].r; raw[i * 4 + 1] = px[i].g; raw[i * 4 + 2] = px[i].b; raw[i * 4 + 3] = px[i].a; }
            string path = PicPath(map);
            float a = pic.MinX, bz = pic.MinZ, c = pic.MaxX, dz = pic.MaxZ;
            Vector2[] hull = pic.Hull;
            new Thread(delegate ()
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    using (FileStream fs = File.Create(path))
                    using (GZipStream gz = new GZipStream(fs, CompressionMode.Compress))
                    using (BinaryWriter bw = new BinaryWriter(gz))
                    {
                        bw.Write(0x4D485433); bw.Write(w); bw.Write(h); bw.Write(a); bw.Write(bz); bw.Write(c); bw.Write(dz);
                        bw.Write(hull.Length); foreach (Vector2 q in hull) { bw.Write(q.x); bw.Write(q.y); }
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
            string path = PicPath(map);
            pics[map] = null;
            if (!File.Exists(path)) return null;
            try
            {
                using (FileStream fs = File.OpenRead(path))
                using (GZipStream gz = new GZipStream(fs, CompressionMode.Decompress))
                using (BinaryReader br = new BinaryReader(gz))
                {
                    if (br.ReadInt32() != 0x4D485433) return null;
                    int w = br.ReadInt32(), h = br.ReadInt32();
                    p = new Pic { MinX = br.ReadSingle(), MinZ = br.ReadSingle(), MaxX = br.ReadSingle(), MaxZ = br.ReadSingle() };
                    int hn = br.ReadInt32();
                    p.Hull = new Vector2[Mathf.Clamp(hn, 0, 4096)];
                    for (int i = 0; i < p.Hull.Length; i++) p.Hull[i] = new Vector2(br.ReadSingle(), br.ReadSingle());
                    byte[] raw = br.ReadBytes(w * h * 4);
                    if (raw.Length != w * h * 4) return null;
                    p.Tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                    p.Tex.LoadRawTextureData(raw);
                    p.Tex.Apply(false, false);
                    p.Tex.wrapMode = TextureWrapMode.Clamp;
                    p.Tex.filterMode = FilterMode.Bilinear;
                }
                pics[map] = p;
                Log("town " + map + ": picture from an earlier visit loaded (" + p.Tex.width + "x" + p.Tex.height + ")");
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
            // Map up is field -Z, map right is field +X.
            if (Input.GetKeyDown(KeyCode.I)) dz = -step;
            if (Input.GetKeyDown(KeyCode.K)) dz = step;
            if (Input.GetKeyDown(KeyCode.J)) dx = -step;
            if (Input.GetKeyDown(KeyCode.L)) dx = step;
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
            Log(string.Format(CultureInfo.InvariantCulture, "town {0} on the field: scale {1:0.0000}, turn {2:0.00}, at {3:0.00},{4:0.00}, height {5:0.00}{6}", map, p.S, p.R, p.Tx, p.Tz, p.Ty, reset ? " (built-in values)" : ""));
        }

        // ---------- the town as a sheet in the 3D field (fly-up and MapCamera's F5 fly test) ----------
        // A flat picture on the town's place on the field, drawn after the scene and over it (the field has no town there),
        // only while a fly-up is running, so it is never seen while walking about.
        private static readonly Dictionary<int, GameObject> sheets = new Dictionary<int, GameObject>();
        private static Material sheetMat;
        private static int sheetMap = int.MinValue;
        private static float nextSheetCheck;
        private static bool flyTestOn;

        private static void Sheets()
        {
            float now = Time.unscaledTime;
            if (now >= nextSheetCheck || (flyCam == null && GameApi.MapNo() == MapGeo.FieldMap && MapKey.Busy))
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
            bool want = GameApi.MapNo() == MapGeo.FieldMap && (MapKey.Busy || flyTestOn);
            sheetMap = int.MinValue;
            foreach (var kv in Places())
            {
                GameObject go;
                sheets.TryGetValue(kv.Key, out go);
                if (!want)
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
                Camera seen = flyCam != null ? flyCam : Camera.main;
                float up = seen != null ? seen.transform.position.y - kv.Value.Ty : 0f;
                if (flyCam == null && MapKey.Busy && !MapKey.IsRising) up = 1000f;   // the map is up: the flight camera is off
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
                // Wholly inside the outline (10 m slack): the walls, houses and smoke, never a ground tile that only overlaps it.
                if (Inside(outline, new Vector2(rb.min.x, rb.min.z)) < -10f || Inside(outline, new Vector2(rb.max.x, rb.min.z)) < -10f
                    || Inside(outline, new Vector2(rb.max.x, rb.max.z)) < -10f || Inside(outline, new Vector2(rb.min.x, rb.max.z)) < -10f) continue;
                r.enabled = false;
                list.Add(r);
            }
            hiddenField[map] = list;
            if (fieldLogs < 6) { fieldLogs++; Log("town " + map + ": the field's own town model switched off while the photo shows (" + list.Count + " pieces)"); }
        }
        private static int fieldLogs;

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
                sheetMat.renderQueue = 3000;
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

        private static void Log(string s) { if (logs < 80) { logs++; MelonLogger.Msg("town on field: " + s); } }
    }
}
