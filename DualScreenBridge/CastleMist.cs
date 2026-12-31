// The purple clouds round the castle, seen from above. Map Haacks 0.18.4. Idea: cloudhaacker; code: Claude (AI).
//
// In the game they are a few upright sheets that turn to face the player, so from the ground they look like cloud, and from the
// air like thin purple lines. During a flight each sheet is photographed once from the side (by the game's own shader, so it looks
// as it does from the ground), the lines are switched off, and copies of that picture lie flat above the castle in layers, drifting
// slowly. Nothing is known in advance about the sheets: any see-through sheet of the field that photographs purple is taken.
using System;
using System.Collections.Generic;
using System.Globalization;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    internal static class CastleMist
    {
        private const int N = 128, Copies = 3;
        private sealed class Sheet { public Renderer From; public Texture2D Pic; public Material Mat; public Transform[] Flat; }
        private static readonly List<Sheet> sheets = new List<Sheet>();
        private static readonly List<Renderer> todo = new List<Renderer>();
        private static readonly HashSet<int> seen = new HashSet<int>();
        private static GameObject root;
        private static bool shown, failed;
        private static float nextScan;
        private static int scans, logs, looked;

        // From FieldFill.Tick, every frame of a flight over the field. strength 0..1: how far the flight picture has faded in.
        internal static void Tick(float strength, Color light)
        {
            if (failed) return;
            try
            {
                if (strength <= 0f) { Off(); return; }
                foreach (Sheet s in sheets) if (s.From == null) { Clear(); break; }                  // the land was loaded anew
                if (Time.unscaledTime >= nextScan && todo.Count == 0 && (sheets.Count == 0 ? scans < 8 : scans < 3)) Scan();
                if (todo.Count > 0) { Renderer r = todo[0]; todo.RemoveAt(0); if (r != null) Take(r); if (todo.Count == 0) Told(); }
                if (sheets.Count == 0) return;
                bool on = strength > 0.5f;
                if (on != shown) { shown = on; root.SetActive(on); }
                foreach (Sheet s in sheets) if (s.From != null && s.From.enabled == on) s.From.enabled = !on;
                if (!on) return;
                float t = Time.unscaledTime, a = (strength - 0.5f) * 2f;
                for (int i = 0; i < sheets.Count; i++)
                {
                    sheets[i].Mat.color = new Color(light.r, light.g, light.b, 0.8f * a);
                    for (int k = 0; k < Copies; k++) sheets[i].Flat[k].localRotation = Quaternion.Euler(90f, Turn(i, k) + t * (k == 1 ? -1.1f : 0.8f) * (1f + i % 3 * 0.3f), 0f);
                }
            }
            catch (Exception e)
            {
                failed = true;
                try { Off(); } catch (Exception) { }
                MelonLogger.Msg("castle clouds: switched off (" + (e.InnerException ?? e).Message + ")");
            }
        }

        internal static void Off()
        {
            scans = 0; nextScan = 0f;
            if (!shown) return;
            shown = false;
            if (root != null) root.SetActive(false);
            foreach (Sheet s in sheets) if (s.From != null) s.From.enabled = true;
        }

        // The photos of the land leave the lines out too.
        internal static bool IsLine(Renderer r)
        {
            foreach (Sheet s in sheets) if (s.From == r) return true;
            return Faces(r) && Mathf.Max(r.bounds.size.x, r.bounds.size.z) > 15f;
        }

        private static float Turn(int i, int k) { return (i * 47f + k * 128f) % 360f; }

        // "_by_" / "_ba_" in a shader's name: it turns the sheet to the camera, round the upright or altogether.
        private static bool Faces(Renderer r)
        {
            Material m = r.sharedMaterial;
            if (m == null || m.shader == null) return false;
            foreach (string part in m.shader.name.Split('/', '_', ' ')) if (part == "by" || part == "ba") return true;
            return false;
        }

        private static void Scan()
        {
            scans++;
            nextScan = Time.unscaledTime + 2f;
            var rest = new List<Renderer>();
            foreach (MeshRenderer r in UnityEngine.Object.FindObjectsOfType<MeshRenderer>())
            {
                if (!r.enabled || r.gameObject.layer == 5 || r.gameObject.layer >= 30 || r.name.StartsWith("MapHaacks") || r.name.StartsWith("_UIDrawCall") || seen.Contains(r.GetInstanceID())) continue;
                Vector3 size = r.bounds.size;
                if (Mathf.Max(size.x, size.z) < 15f || size.y < 5f || size.x > 400f || size.z > 400f) continue;
                Material m = r.sharedMaterial;
                MeshFilter f = r.GetComponent<MeshFilter>();
                if (m == null || m.renderQueue < 2450 || f == null || f.sharedMesh == null || f.sharedMesh.vertexCount > 200) continue;
                string n = r.name.ToLowerInvariant();
                if (n.Contains("sky") || n.StartsWith("back") || n.Contains("farthest") || n.StartsWith("sea")) continue;
                if (Faces(r)) todo.Add(r); else rest.Add(r);
            }
            todo.AddRange(rest);
            if (todo.Count > 60) todo.RemoveRange(60, todo.Count - 60);
            foreach (Renderer r in todo) seen.Add(r.GetInstanceID());
        }

        // One sheet from the side, on black and on white: the difference is what shows through.
        private static void Take(Renderer r)
        {
            looked++;
            Bounds b = r.bounds;
            float half = Mathf.Max(b.size.x, b.size.y, b.size.z) / 2f * 1.02f;
            int layer = r.gameObject.layer;
            bool fog = RenderSettings.fog;
            RenderTexture before = RenderTexture.active, rt = RenderTexture.GetTemporary(N, N, 24, RenderTextureFormat.ARGB32);
            var go = new GameObject("MapHaacksMistPhoto");
            var read = new Texture2D(N, N, TextureFormat.RGBA32, false);
            Color32[] black = null, white = null;
            try
            {
                Camera cam = go.AddComponent<Camera>();
                cam.enabled = false;
                cam.orthographic = true;
                cam.orthographicSize = half;
                cam.aspect = 1f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.cullingMask = 1 << 31;
                cam.nearClipPlane = 1f;
                cam.farClipPlane = 2f * half + 400f;
                cam.targetTexture = rt;
                r.gameObject.layer = 31;
                RenderSettings.fog = false;
                for (int side = 0; side < 2; side++)
                {
                    Vector3 way = side == 0 ? Vector3.forward : Vector3.right;
                    go.transform.position = b.center - way * (half + 150f);
                    go.transform.rotation = Quaternion.LookRotation(way, Vector3.up);
                    for (int k = 0; k < 2; k++)
                    {
                        cam.backgroundColor = k == 0 ? Color.black : Color.white;
                        cam.Render();
                        RenderTexture.active = rt;
                        read.ReadPixels(new Rect(0, 0, N, N), 0, 0);
                        if (k == 0) black = read.GetPixels32(); else white = read.GetPixels32();
                    }
                    int hit = 0;
                    for (int i = 0; i < black.Length; i++) if (white[i].g - black[i].g < 235) hit++;
                    if (hit > N * N / 40) break;                                                    // else it stands edge-on: from the other side
                }
            }
            finally
            {
                r.gameObject.layer = layer;
                RenderSettings.fog = fog;
                RenderTexture.active = before;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.Destroy(go);
                UnityEngine.Object.Destroy(read);
            }
            double sr = 0, sg = 0, sb = 0, sa = 0;
            var pic = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    int i = y * N + x;
                    float clear = Mathf.Min(white[i].r - black[i].r, Mathf.Min(white[i].g - black[i].g, white[i].b - black[i].b)) / 255f, a = Mathf.Clamp01(1f - clear);
                    if (a < 0.01f) { pic[i] = new Color32(120, 90, 160, 0); continue; }
                    sr += black[i].r; sg += black[i].g; sb += black[i].b; sa += a;
                    // No sheet ends in a straight line: the picture's rim fades out.
                    float u = (x + 0.5f) / N * 2f - 1f, v = (y + 0.5f) / N * 2f - 1f, rim = Mathf.Clamp01((1f - Mathf.Sqrt(u * u + v * v)) / 0.35f);
                    pic[i] = new Color32((byte)Mathf.Min(255f, black[i].r / a), (byte)Mathf.Min(255f, black[i].g / a), (byte)Mathf.Min(255f, black[i].b / a), (byte)(255f * a * rim * rim * (3f - 2f * rim)));
                }
            bool purple = sa > N * N * 0.02 && sr > sg * 1.12 && sb > sg * 1.2;
            if (logs < 60 && (purple || Faces(r)))
            {
                logs++;
                MelonLogger.Msg(string.Format(CultureInfo.InvariantCulture, "castle clouds: {0} {1} ({2}) at {3:0},{4:0} size {5:0}x{6:0}x{7:0} height {8:0}..{9:0}, {10:0}% filled, colour {11:0},{12:0},{13:0}",
                    purple ? "taken:" : "not purple:", r.name, r.sharedMaterial.shader.name, b.center.x, b.center.z, b.size.x, b.size.y, b.size.z, b.min.y, b.max.y, sa * 100 / (N * N), sa > 0 ? sr / sa : 0, sa > 0 ? sg / sa : 0, sa > 0 ? sb / sa : 0));
            }
            if (!purple || sheets.Count >= 40) return;

            var tex = new Texture2D(N, N, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            tex.SetPixels32(pic);
            tex.Apply(true, true);
            var mat = new Material(Shader.Find("Sprites/Default")) { hideFlags = HideFlags.HideAndDontSave, mainTexture = tex, renderQueue = 4000 };
            if (root == null) { root = new GameObject("MapHaacksMist"); root.SetActive(false); UnityEngine.Object.DontDestroyOnLoad(root); }
            var s = new Sheet { From = r, Pic = tex, Mat = mat, Flat = new Transform[Copies] };
            for (int k = 0; k < Copies; k++)
            {
                GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                q.name = "MapHaacksMistSheet";
                Collider c = q.GetComponent<Collider>();
                if (c != null) UnityEngine.Object.Destroy(c);
                Renderer qr = q.GetComponent<Renderer>();
                qr.sharedMaterial = mat;
                qr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                qr.receiveShadows = false;
                qr.sortingOrder = 60 + k;
                q.transform.SetParent(root.transform, false);
                float part = half * 2f, off = part * 0.14f, way = (sheets.Count * 73f + k * 120f) * Mathf.Deg2Rad;
                q.transform.position = new Vector3(b.center.x + Mathf.Cos(way) * off, b.max.y + 2f + k * 3f + sheets.Count * 0.25f, b.center.z + Mathf.Sin(way) * off);
                q.transform.localScale = new Vector3(part * (1f - k * 0.12f), part * (1f - k * 0.12f), 1f);
                s.Flat[k] = q.transform;
            }
            sheets.Add(s);
            shown = root.activeSelf;
        }

        private static void Told()
        {
            if (logs < 60) { logs++; MelonLogger.Msg("castle clouds: " + sheets.Count + " purple sheets of " + looked + " looked at"); }
        }

        private static void Clear()
        {
            Off();
            foreach (Sheet s in sheets) { UnityEngine.Object.Destroy(s.Pic); UnityEngine.Object.Destroy(s.Mat); foreach (Transform t in s.Flat) if (t != null) UnityEngine.Object.Destroy(t.gameObject); }
            sheets.Clear(); todo.Clear(); seen.Clear(); looked = 0;
        }
    }
}
