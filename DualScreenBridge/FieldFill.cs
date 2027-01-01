// Map Haacks 0.15.0: the painted ground (tools/mapart/fill.py) laid on the 3D field where the game has only flat filler or nothing.
//
// cloudhaacker's idea: the picture lies under the modelled field, so everything real still shows. Tiles in
// UserData/DualScreenBridge/fieldfill (fieldfill.txt says where each one goes; no folder, no fill), in two layers (0.15.1):
// - "under": the whole filled land just above the sea. The game only loads 200 m blocks of land near the hero; everywhere else
//   this shows instead of bare sea.
// - "patch": only the painted spots, just above the flat base ground (height 20), where that ground is loaded.
// Shown during the fly-up and MapCamera's F5 fly test, never while walking.
// - Depth-tested and drawn after every other piece of the field, so taller ground, trees and rocks cover it.
// - The flight's camera leaves out more of what is right in front of it the higher it is, so far-off depths stay exact (no flicker).
// - One tile is loaded every other frame, on the field only.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    internal static class FieldFill
    {
        private struct Tile { public string File; public float X0, Z0, X1, Z1; public bool Under, Cover, Bed; }
        private static readonly List<Tile> tiles = new List<Tile>();
        private static readonly List<Texture2D> textures = new List<Texture2D>();
        private static bool read, failed, hiddenByKey, queueSet;
        private static int next;
        private static Camera testCam;
        private static float testNear;
        private static float height = 20f, underY = 1f, bedY = -4.5f, extra, border = 8f, size = 512f;
        private static GameObject root, under, patch, cover, bed;
        private static Material mat, bedMat;
        private static int seaOrder;
        private static bool seaLogged;

        // All of the field's picture is loaded and laid out.
        internal static bool HasAll { get { return !failed && !hiddenByKey && root != null && tiles.Count > 0 && next >= tiles.Count; } }

        // From TownOnField.Tick, every frame. seen = the flight's camera while it runs.
        public static void Tick(bool want, Camera seen)
        {
            if (failed) return;
            if (lent) { if (!want) return; Return(); }          // laid round a town now
            try
            {
                if (!read) Read();
                if (tiles.Count == 0) return;
                if (next < tiles.Count && (Time.frameCount & 1) == 0 && (GameApi.MapNo() == MapGeo.FieldMap || TownOnField.Kept.FillHere)) LoadOne();
                if (root == null) return;
                if (want && MapKey.DevTools) Keys();
                bool show = want && !hiddenByKey && seen != null;
                if (show)
                {
                    float up = seen.transform.position.y - height;
                    float a = Mathf.Clamp01((up - 25f) / 55f);
                    a = a * a * (3f - 2f * a);
                    if (!queueSet)
                    {
                        var watch = System.Diagnostics.Stopwatch.StartNew();
                        SetQueue(); FindSea(); MatchLight(seen);
                        MelonLogger.Msg("field fill: got ready for the flight in " + watch.ElapsedMilliseconds + " ms");
                    }
                    if (seen.name == "MapCameraFlyTest")
                    {
                        if (testCam != seen) { testCam = seen; testNear = seen.nearClipPlane; }   // the test's own value, for the way down
                        seen.nearClipPlane = Near(testNear, up);
                    }
                    mat.color = bedMat.color = new Color(light.r, light.g, light.b, a);
                    FogLift.On(seen, a);
                    bed.transform.position = new Vector3(0f, bedY, 0f);
                    under.transform.position = new Vector3(0f, underY, 0f);
                    cover.transform.position = new Vector3(0f, height + 0.8f, 0f);
                    patch.transform.position = new Vector3(0f, height + extra + 0.5f, 0f);
                    if (a <= 0f) show = false;
                    Strays(a > 0.6f);
                    if (TownOnField.Kept.LandOnField && !cover.activeSelf) cover.SetActive(true);      // the kept land's flat corners over the sea
                    CastleMist.Tick(a, light);
                }
                else { Strays(false); CastleMist.Off(); if (!want) queueSet = false; }
                if (root.activeSelf != show) root.SetActive(show);
            }
            catch (Exception e)
            {
                failed = true;
                if (root != null) root.SetActive(false);
                try { Strays(false); } catch (Exception) { }
                MelonLogger.Msg("field fill: switched off (" + (e.InnerException ?? e).Message + ")");
            }
        }

        // ---- 0.24.0: round a town too. Where the field's real land stands round the town (TownOnField.Kept), its gaps are the field's own:
        // the mountains without a back, the flat base that sticks out over the sea, bare sea where nothing was modelled. The same tiles fill
        // them, laid down with the land. Drawn after everything solid and before smoke and fire (23000), which the town has.
        private static bool lent, lentLight;
        private static float lightAt = -100f;
        private static Material[] townMats;
        private const int TownQueue = 22960;

        internal static bool Lend(Vector3 at, Quaternion turn, float scale)
        {
            if (failed || hiddenByKey || root == null || tiles.Count == 0 || next < tiles.Count) return false;
            Strays(false);
            if (townMats == null)
            {
                townMats = new Material[3];
                for (int i = 0; i < 3; i++) townMats[i] = new Material(mat.shader) { hideFlags = HideFlags.HideAndDontSave, renderQueue = TownQueue + i };
            }
            root.transform.position = at; root.transform.rotation = turn; root.transform.localScale = Vector3.one * scale;
            under.transform.localPosition = new Vector3(0f, underY, 0f);
            cover.transform.localPosition = new Vector3(0f, height + 0.8f, 0f);
            patch.transform.localPosition = new Vector3(0f, height + extra + 0.5f, 0f);
            Dress(under, townMats[0], 0); Dress(patch, townMats[1], 0); Dress(cover, townMats[2], 0);
            cover.SetActive(true); bed.SetActive(false);
            lent = true; lentLight = false;
            root.SetActive(true);
            return true;
        }

        // Every frame of the town's flight: the light once, and the game's fog away as the camera climbs, as on the field.
        internal static void InTown(Camera seen, float up, int map)
        {
            if (!lent || seen == null) return;
            if (!lentLight)
            {
                lentLight = true;
                // A photo of the town takes everything away for a frame or more: no new look at the light for that.
                if (Time.unscaledTime - lightAt > 20f) { MatchLight(seen); foreach (Material m in townMats) m.color = light; }
                lightAt = Time.unscaledTime;
            }
            float a = Mathf.Clamp01((up - 25f) / 55f);
            a = a * a * (3f - 2f * a);
            FogLift.On(seen, a);
            CastleMist.Tick(a, light, map, root.transform);
        }

        internal static void Return()
        {
            if (!lent) return;
            lent = false;
            CastleMist.Off();
            if (root == null) return;
            root.SetActive(false);
            root.transform.position = Vector3.zero; root.transform.rotation = Quaternion.identity; root.transform.localScale = Vector3.one;
            Dress(under, mat, 0); Dress(patch, mat, 1); Dress(cover, mat, 2);
            cover.SetActive(false); bed.SetActive(true);
        }

        private static void Dress(GameObject layer, Material m, int order)
        {
            foreach (Renderer r in layer.GetComponentsInChildren<Renderer>(true)) { r.sharedMaterial = m; r.sortingOrder = order; }
        }

        // Near clip for a camera "up" units above the ground (also used by the map key's own flight on the field).
        internal static float Near(float near, float up) { return Mathf.Max(near, Mathf.Min(0.1f * (up - 20f), 500f)); }

        // 0.15.4 (cloudhaacker's screenshot: the loaded ground was darker than the picture round it): the picture was taken at
        // midday, the game's ground follows the clock. At the start of a flight the ground near the hero is photographed small,
        // straight down, and compared with the same spot of the picture; the picture then takes on that light.
        private static Color light = Color.white;
        private static void MatchLight(Camera seen)
        {
            light = Color.white;
            if (land == null || seen == null) return;
            const int N = 100, Fine = 4;                       // 0.16.2: 1 unit a pixel, about what the screen shows, then averaged
            float half = N * landCell / 2f;                    // 400 units across
            // In a town the land lies turned and shifted: everything here counts in the field's own coordinates, and our root turns it.
            Vector3 mid = lent ? root.transform.InverseTransformPoint(new Vector3(8f, 0f, -30f)) : GameApi.HeroTransform() != null ? GameApi.HeroTransform().position : seen.transform.position;
            int i0 = Mathf.RoundToInt((landX - mid.x) / landCell) - N / 2, j0 = Mathf.RoundToInt((mid.z - landZ) / landCell) - N / 2;
            var off = new List<Renderer>();
            bool fog = RenderSettings.fog, shown = root.activeSelf;
            RenderTexture before = RenderTexture.active;
            RenderTexture rt = null;
            GameObject go = null;
            Texture2D read = null;
            try
            {
                root.SetActive(false);
                foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
                {
                    if (!r.enabled) continue;
                    string n = r.name.ToLowerInvariant();
                    Transform p = r.transform.parent;
                    bool sea = p != null && p.name.StartsWith("world") && n.StartsWith("sea");
                    if (lent) sea = !n.StartsWith("maphaacks_") || n.StartsWith("maphaacks_sea");      // only the kept land
                    if (sea || r is SkinnedMeshRenderer || r is ParticleSystemRenderer || !lent && n.StartsWith("maphaacks") || n.StartsWith("back") || n.Contains("farthest") || n.Contains("sky")) { r.enabled = false; off.Add(r); }
                }
                RenderSettings.fog = false;
                rt = RenderTexture.GetTemporary(N * Fine, N * Fine, 24, RenderTextureFormat.ARGB32);
                go = new GameObject("MapHaacksLight");
                Camera cam = go.AddComponent<Camera>();
                cam.CopyFrom(seen);
                cam.enabled = false;
                cam.ResetProjectionMatrix();
                cam.orthographic = true;
                cam.orthographicSize = half * root.transform.localScale.x;
                cam.aspect = 1f;
                cam.rect = new Rect(0, 0, 1, 1);
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.magenta;
                cam.nearClipPlane = 1f;
                cam.farClipPlane = 2000f;
                cam.layerCullDistances = new float[32];
                cam.useOcclusionCulling = false;
                go.transform.rotation = root.transform.rotation * Quaternion.Euler(90f, 180f, 0f);
                go.transform.position = root.transform.TransformPoint(new Vector3(landX - (i0 + N / 2) * landCell, 1000f, landZ + (j0 + N / 2) * landCell));
                cam.targetTexture = rt;
                cam.Render();
                cam.targetTexture = null;
                RenderTexture.active = rt;
                read = new Texture2D(N * Fine, N * Fine, TextureFormat.RGBA32, false);
                read.ReadPixels(new Rect(0, 0, N * Fine, N * Fine), 0, 0);
                Color32[] now = read.GetPixels32();
                double lr = 0, lg = 0, lb = 0, pr = 0, pg = 0, pb = 0;
                int used = 0;
                for (int j = 0; j < N; j++)
                    for (int i = 0; i < N; i++)
                    {
                        int x = i0 + i, y = j0 + j;
                        if (lent && (i - N / 2) * (i - N / 2) + (j - N / 2) * (j - N / 2) < 350) continue;       // the town itself
                        if (x < 0 || y < 0 || x >= landW || y >= landH) continue;
                        Color32 pic = land[(landH - 1 - y) * landW + x];
                        if (pic.a < 250) continue;
                        double r = 0, g = 0, b = 0;
                        bool empty = false;
                        for (int k = 0; k < Fine * Fine && !empty; k++)
                        {
                            Color32 live = now[((N - 1 - j) * Fine + k / Fine) * N * Fine + i * Fine + k % Fine];
                            empty = live.r == 255 && live.g == 0 && live.b == 255;
                            r += live.r; g += live.g; b += live.b;
                        }
                        if (empty) continue;
                        lr += r / (Fine * Fine); lg += g / (Fine * Fine); lb += b / (Fine * Fine); pr += pic.r; pg += pic.g; pb += pic.b; used++;
                    }
                if (used >= 300 && pr > 0 && pg > 0 && pb > 0)
                    light = new Color(Mathf.Clamp((float)(lr / pr), 0.1f, 1.3f), Mathf.Clamp((float)(lg / pg), 0.1f, 1.3f), Mathf.Clamp((float)(lb / pb), 0.1f, 1.3f));
                MelonLogger.Msg(string.Format(CultureInfo.InvariantCulture, "field fill: light matched to the live ground: red x{0:0.00}, green x{1:0.00}, blue x{2:0.00} ({3} of {4} spots compared)", light.r, light.g, light.b, used, N * N));
            }
            catch (Exception e) { MelonLogger.Msg("field fill: light not matched: " + (e.InnerException ?? e).Message); }
            finally
            {
                foreach (Renderer r in off) if (r != null) r.enabled = true;
                RenderSettings.fog = fog;
                RenderTexture.active = before;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
                if (go != null) UnityEngine.Object.Destroy(go);
                if (read != null) UnityEngine.Object.Destroy(read);
                root.SetActive(shown);
            }
        }

        private static void FindSea()
        {
            foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                Transform p = r.transform.parent;
                if (p == null || !p.name.StartsWith("world") || !r.name.ToLowerInvariant().StartsWith("sea")) continue;
                // 0.16.1: the seabed (cloudhaacker: the beach goes on under the water) lies below the sea and is drawn just before it,
                // so the game's own see-through sea blends over it.
                int queue = int.MaxValue;
                string shaders = "";
                foreach (Material m in r.sharedMaterials) if (m != null) { queue = Mathf.Min(queue, m.renderQueue); shaders += " " + (m.shader != null ? m.shader.name : "?"); }
                if (queue < int.MaxValue) bedMat.renderQueue = queue - 1;
                if (seaOrder != r.sortingOrder)
                {
                    seaOrder = r.sortingOrder;
                    foreach (Renderer b in bed.GetComponentsInChildren<Renderer>(true)) b.sortingOrder = seaOrder - 1;
                }
                if (!seaLogged)
                {
                    seaLogged = true;
                    MelonLogger.Msg("field fill: seabed drawn before the sea: sea at queue " + queue + ", order " + seaOrder + " (" + shaders.Trim() + ")");
                }
                bedY = r.bounds.min.y - 4.5f;
                float y = Mathf.Min(r.bounds.max.y + 0.8f, height - 0.5f);
                if (Mathf.Abs(y - underY) > 0.01f)
                    MelonLogger.Msg(string.Format(CultureInfo.InvariantCulture, "field fill: sea at height {0:0.0}..{1:0.0}, land picture at {2:0.0}, patches at {3:0.0}", r.bounds.min.y, r.bounds.max.y, y, height + extra + 0.5f));
                underY = y;
                return;
            }
        }

        // ---- 0.15.2: pieces of the field that spoil the picture (cloudhaacker's screenshots), off while the picture shows ----
        // 1. The game's flat filler ground that sticks out over the sea past the painted coast. It is part of a block's one big
        //    ground model (hills and all), so those flat triangles are left out of a copy of the model shown meanwhile (0.15.3);
        //    the picture below has the same ground without the corner. If the game keeps its models locked, a still picture of
        //    the sea is laid over the marked corners instead.
        // 2. Moving-texture pieces standing alone where the game has no ground loaded (a black and white strip by a cliff).
        private static Color32[] land;
        private static int landW, landH, strayLogs;
        private static float landX, landZ, landCell = 4f;
        private static bool straysOff;
        private static readonly List<Renderer> strays = new List<Renderer>();
        private struct Cut { public MeshFilter Filter; public Mesh Own, Copy; }
        private static readonly List<Cut> cuts = new List<Cut>();

        // Keeps a spot within the land's own rectangle (and "from", where the hero is). False when the land isn't known or not laid out here.
        private static Vector4 landBox;
        private static Color32[] boxOf;
        internal static bool OnLand(Vector3 from, ref Vector3 spot)
        {
            if (land == null || root == null || !lent && GameApi.MapNo() != MapGeo.FieldMap) return false;
            if (boxOf != land)
            {
                int i0 = landW, i1 = -1, j0 = landH, j1 = -1;
                for (int j = 0; j < landH; j++)
                    for (int i = 0; i < landW; i++)
                        if (land[(landH - 1 - j) * landW + i].a >= 60) { i0 = Mathf.Min(i0, i); i1 = Mathf.Max(i1, i); j0 = Mathf.Min(j0, j); j1 = Mathf.Max(j1, j); }
                if (i1 < 0) return false;
                boxOf = land;
                landBox = new Vector4(landX - (i1 + 1) * landCell, landZ + j0 * landCell, landX - i0 * landCell, landZ + (j1 + 1) * landCell);
            }
            Transform t = root.transform;
            Vector3 a = t.InverseTransformPoint(from), b = t.InverseTransformPoint(spot);
            b.x = Mathf.Clamp(b.x, Mathf.Min(landBox.x, a.x), Mathf.Max(landBox.z, a.x));
            b.z = Mathf.Clamp(b.z, Mathf.Min(landBox.y, a.z), Mathf.Max(landBox.w, a.z));
            spot = t.TransformPoint(b);
            return true;
        }

        // 0.32.0: how high the land is at a spot of the view, to within a few metres (trees count). False: not known here.
        internal static bool GroundAt(ref Vector3 spot)
        {
            if (drape == null || root == null || !lent && GameApi.MapNo() != MapGeo.FieldMap) return false;
            Vector3 at = root.transform.InverseTransformPoint(spot);
            at.y = Drape(at.x, at.z);
            spot = root.transform.TransformPoint(at);
            return true;
        }

        private static bool Sea(float x, float z)
        {
            int i = Mathf.FloorToInt((landX - x) / landCell), j = Mathf.FloorToInt((z - landZ) / landCell);
            return i >= 0 && j >= 0 && i < landW && j < landH && land[(landH - 1 - j) * landW + i].a < 60;
        }

        // Leaves the flat filler triangles that reach over the sea out of a copy of the model. Returns how many (-1: model locked).
        private static int CutSlab(Renderer r)
        {
            MeshFilter mf = r.GetComponent<MeshFilter>();
            Mesh own = mf != null ? mf.sharedMesh : null;
            if (own == null) return 0;
            if (!own.isReadable) return -1;
            Matrix4x4 m = r.transform.localToWorldMatrix;
            Vector3[] v = own.vertices;
            for (int i = 0; i < v.Length; i++) v[i] = m.MultiplyPoint3x4(v[i]);
            int gone = 0;
            var lists = new List<int[]>();
            for (int s = 0; s < own.subMeshCount; s++)
            {
                if (own.GetTopology(s) != MeshTopology.Triangles) return 0;
                int[] t = own.GetTriangles(s);
                var keep = new List<int>(t.Length);
                for (int k = 0; k + 2 < t.Length; k += 3)
                {
                    Vector3 a = v[t[k]], b = v[t[k + 1]], c = v[t[k + 2]];
                    float lo = Mathf.Min(a.y, Mathf.Min(b.y, c.y)), hi = Mathf.Max(a.y, Mathf.Max(b.y, c.y));
                    bool drop = false;
                    if (hi - lo < 0.5f && Mathf.Abs(lo - height) < 2f)
                    {
                        float longest = Mathf.Max((a - b).magnitude, Mathf.Max((b - c).magnitude, (c - a).magnitude));
                        int n = Mathf.Clamp(Mathf.CeilToInt(longest / landCell), 1, 80);
                        for (int p = 0; p <= n && !drop; p++)
                            for (int q = 0; q <= n - p && !drop; q++)
                            {
                                Vector3 at = a + (b - a) * (p / (float)n) + (c - a) * (q / (float)n);
                                drop = Sea(at.x, at.z);
                            }
                    }
                    if (drop) gone++;
                    else { keep.Add(t[k]); keep.Add(t[k + 1]); keep.Add(t[k + 2]); }
                }
                lists.Add(keep.ToArray());
            }
            if (gone == 0) return 0;
            Mesh copy = UnityEngine.Object.Instantiate(own);
            for (int s = 0; s < lists.Count; s++) copy.SetTriangles(lists[s], s);
            mf.sharedMesh = copy;
            cuts.Add(new Cut { Filter = mf, Own = own, Copy = copy });
            return gone;
        }

        // Part of a footprint that is open sea in the picture, 0..1.
        private static float SeaPart(Bounds b)
        {
            int n = 0, sea = 0;
            for (float z = b.min.z + 2f; z < b.max.z; z += landCell)
                for (float x = b.min.x + 2f; x < b.max.x; x += landCell)
                {
                    int i = Mathf.FloorToInt((landX - x) / landCell), j = Mathf.FloorToInt((z - landZ) / landCell);
                    if (i < 0 || j < 0 || i >= landW || j >= landH) continue;
                    n++;
                    if (land[(landH - 1 - j) * landW + i].a < 60) sea++;
                }
            return n > 0 ? sea / (float)n : 0f;
        }

        private static void Strays(bool off)
        {
            if (off == straysOff) return;
            straysOff = off;
            if (!off)
            {
                foreach (Renderer r in strays) if (r != null) r.enabled = true;
                strays.Clear();
                foreach (Cut c in cuts)
                {
                    if (c.Filter != null && c.Filter.sharedMesh == c.Copy) c.Filter.sharedMesh = c.Own;
                    if (c.Copy != null) UnityEngine.Object.Destroy(c.Copy);
                }
                cuts.Clear();
                if (cover != null) cover.SetActive(false);
                return;
            }
            if (land == null) return;
            var ground = new List<Bounds>();
            var pieces = new List<Renderer>();
            foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || r is SkinnedMeshRenderer || r is ParticleSystemRenderer) continue;
                if (r.gameObject.layer == 5 || r.gameObject.layer >= 30 || r.name.StartsWith("MapHaacks") || r.name.StartsWith("_UIDrawCall")) continue;
                Transform p = r.transform.parent;
                if (p != null && p.name.StartsWith("world")) continue;       // mountains and sea
                Bounds b = r.bounds;
                if (b.size.x > 600f || b.size.z > 600f) continue;            // sky
                pieces.Add(r);
                if ((r.name.Contains("_01-m") || r.name.EndsWith("_ji")) && b.size.x > 50f && b.size.z > 50f) ground.Add(b);
            }
            bool log = strayLogs < 3;
            if (log) strayLogs++;
            int slabs = 0, lone = 0, listed = 0, locked = 0, looked = 0;
            foreach (Renderer r in pieces)
            {
                Bounds b = r.bounds;
                if (b.size.x > 20f && b.size.z > 20f && b.min.y < height + 1f && b.max.y > height - 1f && SeaPart(b) > 0f)
                {
                    looked++;
                    int gone = CutSlab(r);
                    if (gone < 0) locked++;
                    if (gone > 0) slabs += gone;
                    if (log && gone != 0) MelonLogger.Msg("field fill: ground over the sea, " + (gone < 0 ? "model locked: " : gone + " flat triangles left out: ") + Describe(r));
                }
                bool inside = false;
                foreach (Bounds g in ground)
                    if (b.center.x > g.min.x - 5f && b.center.x < g.max.x + 5f && b.center.z > g.min.z - 5f && b.center.z < g.max.z + 5f) { inside = true; break; }
                if (inside || ground.Count == 0) continue;
                bool moving = false;
                foreach (Material m in r.sharedMaterials) if (m != null && m.shader != null && m.shader.name.StartsWith("Anim")) moving = true;
                if (log && listed++ < 60) MelonLogger.Msg("field fill: where no ground is loaded" + (moving ? " (off): " : ": ") + Describe(r));
                if (moving) { r.enabled = false; strays.Add(r); lone++; }
            }
            if (locked > 0 && cover != null) cover.SetActive(true);
            if (log) MelonLogger.Msg("field fill: " + ground.Count + " ground blocks loaded; looked at " + looked + " pieces by the sea, left out " + slabs + " flat triangles, " + locked + " models locked" + (locked > 0 ? " (still sea laid over the marked corners)" : "") + "; " + lone + " lone moving pieces off");
        }

        private static string Describe(Renderer r)
        {
            Bounds b = r.bounds;
            string mats = "";
            foreach (Material m in r.sharedMaterials) if (m != null) mats += " [" + m.name + "|" + (m.shader != null ? m.shader.name : "") + "|" + (m.mainTexture != null ? m.mainTexture.name : "no picture") + "]";
            return string.Format(CultureInfo.InvariantCulture, "{0}/{1} at {2:0},{3:0} size {4:0}x{5:0} height {6:0.0}..{7:0.0}{8}", r.transform.parent != null ? r.transform.parent.name : "", r.name, b.center.x, b.center.z, b.size.x, b.size.z, b.min.y, b.max.y, mats);
        }

        // A new picture was made: everything of the old one goes, the new tiles load one by one.
        internal static void Reload()
        {
            Return();
            Strays(false);
            if (root != null) UnityEngine.Object.Destroy(root);
            root = under = patch = cover = bed = null;
            foreach (Mesh m in meshes) if (m != null) UnityEngine.Object.Destroy(m);
            foreach (Texture2D t in textures) if (t != null) UnityEngine.Object.Destroy(t);
            meshes.Clear(); textures.Clear(); tiles.Clear();
            land = null; drape = null; next = 0; read = failed = queueSet = false;
        }

        private static readonly List<Mesh> meshes = new List<Mesh>();
        private static void Read()
        {
            read = true;
            // 0.16.0: the picture the player's own game made comes first; else a fieldfill folder (cloudhaacker's survey picture).
            string dir = FieldPhoto.Made ? FieldPhoto.Dir : Path.Combine(Path.GetDirectoryName(FieldPhoto.Dir), "fieldfill");
            string list = Path.Combine(dir, "fieldfill.txt");
            if (!File.Exists(list)) return;
            CultureInfo c = CultureInfo.InvariantCulture;
            foreach (string line in File.ReadAllLines(list))
            {
                string[] p = line.Trim().Split(' ');
                if (p[0] == "height" && p.Length > 1) height = float.Parse(p[1], c);
                else if (p[0] == "border" && p.Length > 2) { border = float.Parse(p[1], c); size = float.Parse(p[2], c); }
                else if (p[0] == "drape" && p.Length > 6 && File.Exists(Path.Combine(dir, p[1])))
                {
                    byte[] raw = File.ReadAllBytes(Path.Combine(dir, p[1]));
                    drapeX = float.Parse(p[2], c); drapeZ = float.Parse(p[3], c); drapeCell = float.Parse(p[4], c); drapeW = int.Parse(p[5], c); drapeH = int.Parse(p[6], c);
                    if (raw.Length == drapeW * drapeH * 4) { drape = new float[drapeW * drapeH]; Buffer.BlockCopy(raw, 0, drape, 0, raw.Length); }
                }
                else if (p[0] == "land" && p.Length > 4 && File.Exists(Path.Combine(dir, p[1])))
                {
                    var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (ImageConversion.LoadImage(t, File.ReadAllBytes(Path.Combine(dir, p[1])), false))
                    {
                        landW = t.width; landH = t.height; land = t.GetPixels32();
                        landX = float.Parse(p[2], c); landZ = float.Parse(p[3], c); landCell = float.Parse(p[4], c);
                    }
                    UnityEngine.Object.Destroy(t);
                }
                else if ((p[0] == "under" || p[0] == "patch" || p[0] == "cover" || p[0] == "bed") && p.Length > 5)
                {
                    var t = new Tile { File = Path.Combine(dir, p[1]), X0 = float.Parse(p[2], c), Z0 = float.Parse(p[3], c), X1 = float.Parse(p[4], c), Z1 = float.Parse(p[5], c), Under = p[0] == "under", Cover = p[0] == "cover", Bed = p[0] == "bed" };
                    if (File.Exists(t.File)) tiles.Add(t);
                }
            }
            MelonLogger.Msg("field fill: " + tiles.Count + " tiles from " + Path.GetFileName(dir) + ", ground height " + height.ToString("0.0", c) + (drape != null ? ", filled spots follow the land" : ", filled spots flat"));
        }

        // 0.18.0: the height the filled spots are laid at (FieldPaint.Raise), null for older pictures: flat.
        private static float[] drape;
        private static int drapeW, drapeH;
        private static float drapeX, drapeZ, drapeCell;

        private static float Drape(float x, float z)
        {
            float u = Mathf.Clamp((drapeX - x) / drapeCell, 0f, drapeW - 1.001f), v = Mathf.Clamp((z - drapeZ) / drapeCell, 0f, drapeH - 1.001f);
            int i = (int)u, j = (int)v, at = j * drapeW + i;
            return Mathf.Lerp(Mathf.Lerp(drape[at], drape[at + 1], u - i), Mathf.Lerp(drape[at + drapeW], drape[at + drapeW + 1], u - i), v - j);
        }

        // One tile as a sheet: flat, or for the filled spots a grid that follows the land.
        private static Mesh Sheet(Tile t, float u0, float u1)
        {
            int n = drape != null && !t.Under && !t.Cover && !t.Bed ? 32 : 1;
            var v = new Vector3[(n + 1) * (n + 1)];
            var uv = new Vector2[v.Length];
            var col = new Color[v.Length];
            for (int j = 0; j <= n; j++)
                for (int i = 0; i <= n; i++)
                {
                    float a = i / (float)n, b = j / (float)n, x = Mathf.Lerp(t.X0, t.X1, a), z = Mathf.Lerp(t.Z0, t.Z1, b);
                    int k = j * (n + 1) + i;
                    v[k] = new Vector3(x, n > 1 ? Drape(x, z) - height - 0.5f : 0f, z);     // the patches' parent lies at height + 0.5
                    uv[k] = new Vector2(Mathf.Lerp(u0, u1, a), Mathf.Lerp(u1, u0, b));
                    col[k] = Color.white;
                }
            var tri = new int[n * n * 6];
            for (int j = 0, k = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    int a = j * (n + 1) + i, b = a + n + 1;
                    tri[k++] = a; tri[k++] = a + 1; tri[k++] = b + 1;
                    tri[k++] = a; tri[k++] = b + 1; tri[k++] = b;
                }
            var mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            mesh.vertices = v; mesh.uv = uv; mesh.colors = col; mesh.triangles = tri;
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void LoadOne()
        {
            if (mat == null)
            {
                Shader sh = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent");
                if (sh == null) { failed = true; MelonLogger.Msg("field fill: no shader to draw with"); return; }
                mat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
                bedMat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
                MelonLogger.Msg("field fill: drawn with " + sh.name);
            }
            if (root == null)
            {
                root = new GameObject("MapHaacksFieldFill");
                UnityEngine.Object.DontDestroyOnLoad(root);
                root.SetActive(false);
                under = new GameObject("MapHaacksFillUnder");
                under.transform.SetParent(root.transform, false);
                patch = new GameObject("MapHaacksFillPatch");
                patch.transform.SetParent(root.transform, false);
                cover = new GameObject("MapHaacksFillCover");
                cover.transform.SetParent(root.transform, false);
                cover.SetActive(false);
                bed = new GameObject("MapHaacksFillBed");
                bed.transform.SetParent(root.transform, false);
            }
            Tile t = tiles[next++];
            // Loading into a DXT texture keeps it compressed: a quarter of the video memory.
            bool dxt = SystemInfo.SupportsTextureFormat(TextureFormat.DXT5);
            var tex = new Texture2D(4, 4, dxt ? TextureFormat.DXT5 : TextureFormat.RGBA32, true) { hideFlags = HideFlags.HideAndDontSave };
            if (!ImageConversion.LoadImage(tex, File.ReadAllBytes(t.File), true)) { MelonLogger.Msg("field fill: can't read " + Path.GetFileName(t.File)); return; }
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            textures.Add(tex);

            float u0 = border / size, u1 = 1f - u0;
            Mesh mesh = Sheet(t, u0, u1);
            meshes.Add(mesh);
            var go = new GameObject("MapHaacksFill" + next);
            go.transform.SetParent((t.Under ? under : t.Cover ? cover : t.Bed ? bed : patch).transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = t.Bed ? bedMat : mat;
            // Patches after the land picture. The seabed before everything: a sorting order counts before the queue, and with a higher
            // one than the sea's it was drawn over the water (0.16.1).
            r.sortingOrder = t.Bed ? seaOrder - 1 : t.Under ? 0 : t.Cover ? 2 : 1;
            var block = new MaterialPropertyBlock();
            block.SetTexture("_MainTex", tex);
            r.SetPropertyBlock(block);
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            if (next == tiles.Count) MelonLogger.Msg("field fill: all " + textures.Count + " tiles ready (" + tex.width + "x" + tex.height + " " + tex.format + ")");
        }

        // After everything else in the field. The fill writes no depth, so whatever is drawn later (the sea under it) would paint over it.
        private static void SetQueue()
        {
            queueSet = true;
            int top = 3000, pieces = 0;
            string name = "";
            foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (r == null || !r.enabled || r is ParticleSystemRenderer || r.gameObject.layer == 5 || r.gameObject.layer >= 30) continue;
                if (r.name.StartsWith("MapHaacks") || r.name.StartsWith("_UIDrawCall")) continue;
                foreach (Material m in r.sharedMaterials)
                    if (m != null) { pieces++; if (m.renderQueue > top) { top = m.renderQueue; name = r.name; } }
            }
            if (mat.renderQueue == top + 1) return;
            mat.renderQueue = top + 1;
            MelonLogger.Msg("field fill: drawn at queue " + (top + 1) + " (after " + pieces + " materials" + (name.Length > 0 ? ", last is " + name : "") + ")");
        }

        // Only with MapCamera installed: Ctrl+G fill on/off, Ctrl+T / Ctrl+B up / down 0.5 m (Shift 5 m).
        private static void Keys()
        {
            if (!Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl)) return;
            if (Input.GetKeyDown(KeyCode.G)) { hiddenByKey = !hiddenByKey; MelonLogger.Msg("field fill: " + (hiddenByKey ? "off" : "on")); }
            float d = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) ? 5f : 0.5f;
            float move = Input.GetKeyDown(KeyCode.T) ? d : Input.GetKeyDown(KeyCode.B) ? -d : 0f;
            if (move == 0f) return;
            extra += move;
            MelonLogger.Msg("field fill: height " + (height + extra).ToString("0.0", CultureInfo.InvariantCulture));
        }
    }

    // 0.16.1: the game's distance fog darkens its loaded land the higher the camera is, but not our picture (cloudhaacker's "darker
    // squares": 19% darker at 900 hero heights at night). As the picture fades in, the fog is moved away, for the flight's camera only.
    internal class FogLift : MonoBehaviour
    {
        private static FogLift one;
        private static int logs;
        private float lift, start, end;
        private bool fog, changed;
        private int seen;

        public static void On(Camera cam, float amount)
        {
            if (one == null || one.gameObject != cam.gameObject) one = cam.gameObject.GetComponent<FogLift>();
            if (one == null) one = cam.gameObject.AddComponent<FogLift>();
            one.lift = amount;
            one.seen = Time.frameCount;
        }

        private void OnPreRender()
        {
            if (lift <= 0f || Time.frameCount - seen > 1 || !RenderSettings.fog) return;
            fog = true; start = RenderSettings.fogStartDistance; end = RenderSettings.fogEndDistance;
            changed = true;
            if (lift > 0.98f)
            {
                if (logs++ < 2) MelonLogger.Msg(string.Format(CultureInfo.InvariantCulture, "field fill: the game's fog ({0}, {1:0}..{2:0}, colour {3}) lifted for the flight, camera at {4:0}", RenderSettings.fogMode, start, end, RenderSettings.fogColor, transform.position.y));
                RenderSettings.fog = false;
                return;
            }
            RenderSettings.fogStartDistance = start / (1f - lift);
            RenderSettings.fogEndDistance = end / (1f - lift);
        }

        private void OnPostRender()
        {
            if (!changed) return;
            changed = false;
            RenderSettings.fog = fog; RenderSettings.fogStartDistance = start; RenderSettings.fogEndDistance = end;
        }
    }
}
