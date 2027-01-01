// The purple clouds round the castle, seen from above. Map Haacks 0.18.5. Idea: cloudhaacker; code: Claude (AI).
//
// In the game they are a few upright sheets that turn to face the player, so from the ground they look like cloud, and from the
// air like thin purple lines. During a flight each see-through sheet of the field is photographed once from the side; the purple
// ones are switched off, and a bank of fog lies over the place where they stand: three soft layers (MistPaint) in the sheets' own
// colour, turning slowly against each other. 0.18.4 laid the sheets' pictures flat instead, which looked like streaks.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    internal static class CastleMist
    {
        private const int N = 128, Layers = 3, Size = 320;
        private const float Wide = 2.05f;                       // the bank against the stretch of ground the sheets stand on
        private sealed class Sheet { public Renderer From; public Bounds At; public Color Tint; }
        private sealed class Bank { public Bounds At; public Transform[] Flat; }
        private static readonly List<Bank> banks = new List<Bank>();
        private static readonly Material[] mats = new Material[Layers];
        private static volatile byte[][] painted;                          // by the painting thread, all at once when done
        private static bool painting;
        private static readonly List<Sheet> sheets = new List<Sheet>();
        private static readonly List<Renderer> todo = new List<Renderer>();
        private static readonly HashSet<int> seen = new HashSet<int>();
        private static GameObject root;
        private static bool shown, failed;
        private static float nextScan;
        private static int scans, logs, looked;

        // From FieldFill.Tick, every frame of a flight over the field. strength 0..1: how far the flight picture has faded in.
        // 0.24.1: in a town (town = its map, place = how the field lies there) the same over the kept pieces of the field.
        private static int town;
        internal static void Tick(float strength, Color light, int inTown = 0, Transform place = null)
        {
            if (failed) return;
            try
            {
                if (town != inTown)
                {
                    Clear(); town = inTown;
                    // In a town before its chimney smoke (23000), by the queue alone; on the field after everything.
                    for (int k = 0; k < Layers; k++) if (mats[k] != null) mats[k].renderQueue = Queue(k);
                }
                if (root != null)
                {
                    root.transform.position = place != null ? place.position : Vector3.zero;
                    root.transform.rotation = place != null ? place.rotation : Quaternion.identity;
                    root.transform.localScale = place != null ? place.localScale : Vector3.one;
                }
                if (strength <= 0f) { Off(); return; }
                foreach (Sheet s in sheets) if (s.From == null) { Clear(); break; }                  // the land was loaded anew
                if (Time.unscaledTime >= nextScan && todo.Count == 0 && (sheets.Count == 0 ? scans < 8 : scans < 3)) Scan();
                if (todo.Count > 0) { Renderer r = todo[0]; todo.RemoveAt(0); if (r != null) Take(r); if (todo.Count == 0) Told(); }
                if (sheets.Count == 0 || !Ready()) return;
                bool on = strength > 0.5f;
                if (on != shown) { shown = on; root.SetActive(on); }
                foreach (Sheet s in sheets) if (s.From != null && s.From.enabled == on) s.From.enabled = !on;
                if (!on) return;
                float t = Time.unscaledTime, a = (strength - 0.5f) * 2f;
                for (int k = 0; k < Layers; k++) if (mats[k] != null) mats[k].color = new Color(light.r, light.g, light.b, a);
                for (int i = 0; i < banks.Count; i++)
                    for (int k = 0; k < Layers; k++)
                        banks[i].Flat[k].localRotation = Quaternion.Euler(90f, i * 47f + k * 125f + t * (k == 0 ? 0.5f : k == 1 ? -0.9f : 1.4f), 0f);
            }
            catch (Exception e)
            {
                failed = true;
                try { Off(); } catch (Exception) { }
                MelonLogger.Msg("castle clouds: switched off (" + (e.InnerException ?? e).Message + ")");
            }
        }

        private static int Queue(int layer) { return town != 0 ? 22970 + layer : 4000; }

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
                if (!r.enabled || r.gameObject.layer == 5 || r.gameObject.layer >= 30 || (r.name.StartsWith("MapHaacks") ? !r.name.StartsWith("MapHaacks_") : town != 0) || r.name.StartsWith("_UIDrawCall") || seen.Contains(r.GetInstanceID())) continue;
                Vector3 size = r.bounds.size;
                if (Mathf.Max(size.x, size.z) < 15f || size.y < 5f || size.x > 400f || size.z > 400f) continue;
                Material m = r.sharedMaterial;
                MeshFilter f = r.GetComponent<MeshFilter>();
                if (m == null || m.renderQueue < 2450 || f == null || f.sharedMesh == null || f.sharedMesh.vertexCount > 200) continue;
                string n = r.name.Replace("MapHaacks_", "").ToLowerInvariant();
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
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    int i = y * N + x;
                    float clear = Mathf.Min(white[i].r - black[i].r, Mathf.Min(white[i].g - black[i].g, white[i].b - black[i].b)) / 255f, a = Mathf.Clamp01(1f - clear);
                    if (a < 0.01f) continue;
                    sr += black[i].r; sg += black[i].g; sb += black[i].b; sa += a;
                }
            bool purple = sa > N * N * 0.02 && sr > sg * 1.12 && sb > sg * 1.2;
            if (logs < 60 && (purple || Faces(r)))
            {
                logs++;
                MelonLogger.Msg(string.Format(CultureInfo.InvariantCulture, "castle clouds: {0} {1} ({2}) at {3:0},{4:0} size {5:0}x{6:0}x{7:0} height {8:0}..{9:0}, {10:0}% filled, colour {11:0},{12:0},{13:0}",
                    purple ? "taken:" : "not purple:", r.name, r.sharedMaterial.shader.name, b.center.x, b.center.z, b.size.x, b.size.y, b.size.z, b.min.y, b.max.y, sa * 100 / (N * N), sa > 0 ? sr / sa : 0, sa > 0 ? sg / sa : 0, sa > 0 ? sb / sa : 0));
            }
            if (!purple || sheets.Count >= 40) return;

            Bounds there;
            if (r.name.StartsWith("MapHaacks_") && TownOnField.Kept.FieldBox(r, out there)) b = there;             // the bank is laid in the field's coordinates
            sheets.Add(new Sheet { From = r, At = b, Tint = new Color((float)(sr / sa), (float)(sg / sa), (float)(sb / sa)) });
        }

        // The layers are painted on a thread of their own (half a second), so the flight doesn't stop for them.
        private static bool Ready()
        {
            if (mats[0] == null)
            {
                if (painted == null)
                {
                    if (painting || todo.Count > 0) return false;
                    painting = true;
                    Color c = Color.black;
                    foreach (Sheet s in sheets) c += s.Tint / sheets.Count;
                    float r = c.r, g = c.g, b = c.b;
                    var worker = new Thread(() =>
                    {
                        var made = new byte[Layers][];
                        try { for (int k = 0; k < Layers; k++) made[k] = MistPaint.Layer(Size, 40 + k * 9, r, g, b, k == 0 ? 1f : k == 1 ? 0.9f : 0.75f); }
                        catch (Exception) { made = new byte[0][]; }
                        painted = made;
                    });
                    worker.IsBackground = true;
                    worker.Start();
                    return false;
                }
                if (painted.Length != Layers) throw new Exception("the fog could not be painted");
                for (int k = Layers - 1; k >= 0; k--)
                {
                    var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
                    tex.LoadRawTextureData(Whole(painted[k]));
                    tex.Apply(true, true);
                    mats[k] = new Material(Shader.Find("Sprites/Default")) { hideFlags = HideFlags.HideAndDontSave, mainTexture = tex, renderQueue = Queue(k) };
                }
                Lay();
            }
            return banks.Count > 0;
        }

        // The picture and its smaller copies, as LoadRawTextureData wants them.
        private static byte[] Whole(byte[] top)
        {
            var all = new List<byte>(top);
            byte[] from = top;
            for (int n = Size; n > 1; )
            {
                int h = n / 2;
                var to = new byte[h * h * 4];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < h; x++)
                        for (int c = 0; c < 4; c++)
                            to[(y * h + x) * 4 + c] = (byte)((from[(y * 2 * n + x * 2) * 4 + c] + from[(y * 2 * n + x * 2 + 1) * 4 + c] + from[((y * 2 + 1) * n + x * 2) * 4 + c] + from[((y * 2 + 1) * n + x * 2 + 1) * 4 + c]) / 4);
                all.AddRange(to);
                from = to; n = h;
            }
            return all.ToArray();
        }

        // One bank over each group of sheets that stand together.
        private static void Lay()
        {
            if (mats[0] == null) return;
            foreach (Bank old in banks) foreach (Transform t in old.Flat) if (t != null) UnityEngine.Object.Destroy(t.gameObject);
            banks.Clear();
            foreach (Sheet s in sheets)
            {
                Bank home = null;
                foreach (Bank k in banks) if (Mathf.Abs(k.At.center.x - s.At.center.x) < 150f && Mathf.Abs(k.At.center.z - s.At.center.z) < 150f) { home = k; break; }
                if (home == null) banks.Add(new Bank { At = s.At, Flat = new Transform[Layers] }); else home.At.Encapsulate(s.At);
            }
            if (root == null) { root = new GameObject("MapHaacksMist"); root.SetActive(shown); UnityEngine.Object.DontDestroyOnLoad(root); }
            foreach (Bank at in banks)
            {
                float across = Mathf.Max(at.At.size.x, at.At.size.z) * Wide;
                for (int k = 0; k < Layers; k++)
                {
                    GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    q.name = "MapHaacksMistLayer";
                    Collider c = q.GetComponent<Collider>();
                    if (c != null) UnityEngine.Object.Destroy(c);
                    Renderer qr = q.GetComponent<Renderer>();
                    qr.sharedMaterial = mats[k];
                    qr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    qr.receiveShadows = false;
                    qr.sortingOrder = town != 0 ? 0 : 60 + k;
                    q.transform.SetParent(root.transform, false);
                    float part = across * (1f - k * 0.13f), way = k * 2.4f, off = k == 0 ? 0f : across * 0.04f;
                    q.transform.localPosition = new Vector3(at.At.center.x + Mathf.Cos(way) * off, at.At.max.y + 6f + k * 7f, at.At.center.z + Mathf.Sin(way) * off);
                    q.transform.localScale = new Vector3(part, part, 1f);
                    at.Flat[k] = q.transform;
                }
                if (logs < 60) { logs++; MelonLogger.Msg(string.Format(CultureInfo.InvariantCulture, "castle clouds: fog of {0} layers at {1:0},{2:0}, {3:0} across, from height {4:0}", Layers, at.At.center.x, at.At.center.z, across, at.At.max.y + 6f)); }
            }
        }

        private static void Told()
        {
            if (logs < 60) { logs++; MelonLogger.Msg("castle clouds: " + sheets.Count + " purple sheets of " + looked + " looked at"); }
            Lay();
        }

        private static void Clear()
        {
            Off();
            foreach (Bank k in banks) foreach (Transform t in k.Flat) if (t != null) UnityEngine.Object.Destroy(t.gameObject);
            banks.Clear();
            sheets.Clear(); todo.Clear(); seen.Clear(); looked = 0;
        }
    }
}
