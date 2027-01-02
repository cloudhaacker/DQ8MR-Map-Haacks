// Sky all round in every flight and in the hero's-map scenes. Map Haacks 0.22.0. Design: cloudhaacker; code: Claude (AI).
//
// The game's sky is a plate that only fits its own camera, so our cameras showed a sliver of it, or nothing. His idea: copy what is
// there all around. At the start of a flight the sky alone is photographed (a quarter turn wide), laid four times round the inside of a
// ball, every other one mirrored so the edges meet, and the ball goes along with our camera, drawn before everything else. The game's
// own sky pieces are off in our pictures only.
using System;
using System.Collections.Generic;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    internal class SkyAll : MonoBehaviour
    {
        private const int PW = 256, PH = 180, W = 384, H = 192;
        private const float HalfUp = 35f;                   // the photo: 90 degrees wide, 70 high
        private static GameObject ball;
        private static Renderer ballR;
        private static Material mat;
        private static Texture2D tex;
        private static int[] from;                          // for each spot of the ball its spot in the photo
        private static float[] toRow;                       // how far it goes over into its row's (or the top's) plain colour
        private static int[] rowOf;
        private static readonly List<Renderer> skies = new List<Renderer>();
        private static int logs;
        private readonly List<Renderer> off = new List<Renderer>();

        internal static bool Ready { get; private set; }

        internal static void On(Camera cam) { if (Ready && cam != null && cam.GetComponent<SkyAll>() == null) cam.gameObject.AddComponent<SkyAll>(); }

        private static bool IsSky(Renderer r)
        {
            if (r is ParticleSystemRenderer || r.name.StartsWith("MapHaacks")) return false;
            Material m = r.sharedMaterial;
            string sh = (m != null && m.shader != null ? m.shader.name : "").ToLowerInvariant(), n = r.name.ToLowerInvariant();
            return sh.Contains("map/sky") || n.Contains("farthest") || n.StartsWith("back") && sh.Contains("sky");
        }

        // From the game's own camera, before our flight or scene starts.
        internal static void Take(Camera main)
        {
            Ready = false;
            if (main == null) return;
            var hidden = new List<Renderer>();
            RenderTexture was = RenderTexture.active, rt = null;
            GameObject go = null;
            Texture2D read = null;
            bool fog = RenderSettings.fog;
            try
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                skies.Clear();
                foreach (Renderer r in FindObjectsOfType<Renderer>())
                {
                    if (!r.enabled) continue;
                    if (IsSky(r)) skies.Add(r); else { r.enabled = false; hidden.Add(r); }
                }
                if (skies.Count == 0) return;
                go = new GameObject("MapHaacksSkyPhoto");
                Camera cam = go.AddComponent<Camera>();
                cam.CopyFrom(main);
                cam.enabled = false;
                cam.ResetProjectionMatrix();
                cam.rect = new Rect(0, 0, 1, 1);
                cam.fieldOfView = HalfUp * 2f;
                cam.aspect = 1f / Mathf.Tan(HalfUp * Mathf.Deg2Rad);
                cam.farClipPlane = Mathf.Max(main.farClipPlane, 20000f);
                cam.layerCullDistances = new float[32];
                cam.useOcclusionCulling = false;
                cam.clearFlags = CameraClearFlags.SolidColor;
                float yaw = main.transform.eulerAngles.y;
                go.transform.position = main.transform.position;
                go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                RenderSettings.fog = false;
                rt = RenderTexture.GetTemporary(PW, PH, 24, RenderTextureFormat.ARGB32);
                // 0.36.0: on black and on white. What differs is how much shows through: half-see-through clouds at the sky's edge had taken on
                // the single colour behind them, pink patches low in the sky over Alexandria.
                read = new Texture2D(PW, PH, TextureFormat.RGBA32, false);
                var shots = new Color32[2][];
                for (int i = 0; i < 2; i++)
                {
                    cam.backgroundColor = i == 0 ? Color.black : Color.white;
                    cam.targetTexture = rt;
                    cam.Render();
                    cam.targetTexture = null;
                    RenderTexture.active = rt;
                    read.ReadPixels(new Rect(0, 0, PW, PH), 0, 0);
                    shots[i] = read.GetPixels32();
                }
                Lay(Solid(shots[0], shots[1]));
                if (!Ready) return;
                ball.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                if (logs++ < 3) MelonLogger.Msg("sky: photographed from " + skies.Count + " pieces and laid all round, " + watch.ElapsedMilliseconds + " ms");
            }
            catch (Exception e) { Ready = false; if (logs++ < 6) MelonLogger.Msg("sky: not laid all round: " + (e.InnerException ?? e).Message); }
            finally
            {
                foreach (Renderer r in hidden) if (r != null) r.enabled = true;
                RenderSettings.fog = fog;
                RenderTexture.active = was;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
                if (read != null) Destroy(read);
                if (go != null) Destroy(go);
            }
        }

        private static bool Empty(Color32 c) { return c.a == 0; }

        // The sky's own colour, without what was behind it; nothing where less than half of it is there.
        private static Color32[] Solid(Color32[] dark, Color32[] bright)
        {
            for (int i = 0; i < dark.Length; i++)
            {
                Color32 a = dark[i], b = bright[i];
                float there = 1f - Mathf.Clamp01((b.r - a.r + b.g - a.g + b.b - a.b) / 765f);
                if (there < 0.5f) { dark[i] = new Color32(0, 0, 0, 0); continue; }
                dark[i] = new Color32((byte)Mathf.Min(255f, a.r / there), (byte)Mathf.Min(255f, a.g / there), (byte)Mathf.Min(255f, a.b / there), 255);
            }
            return dark;
        }

        private static void Lay(Color32[] photo)
        {
            // Each row's plain colour; rows without sky take the nearest row that has some.
            var rows = new Color[PH];
            var known = new bool[PH];
            int any = 0;
            for (int y = 0; y < PH; y++)
            {
                float r = 0, g = 0, b = 0; int n = 0;
                for (int x = 0; x < PW; x++) { Color32 c = photo[y * PW + x]; if (Empty(c)) continue; r += c.r; g += c.g; b += c.b; n++; }
                if (n < PW / 8) continue;
                rows[y] = new Color(r / n / 255f, g / n / 255f, b / n / 255f, 1f); known[y] = true; any++;
            }
            if (any < 8) return;
            for (int y = 0; y < PH; y++)
                for (int d = 1; !known[y] && d < PH; d++)
                {
                    int a = y - d, b = y + d;
                    if (a >= 0 && known[a]) { rows[y] = rows[a]; break; }
                    if (b < PH && known[b]) { rows[y] = rows[b]; break; }
                }
            if (from == null) Plan();
            // Below the horizon it goes over into the deep sea's colour, as dark as the sky is.
            Color haze = rows[PH / 2], sea = MapKey.DeepSea * Mathf.Clamp(haze.grayscale / 0.55f, 0.25f, 1f);
            var px = new Color32[W * H];
            for (int i = 0; i < px.Length; i++)
            {
                Color32 c = photo[from[i]];
                Color plain = rows[rowOf[i]];
                Color to = Empty(c) ? plain : Color.Lerp(c, plain, toRow[i]);
                float up = ((i / W + 0.5f) / H - 0.5f) * 180f;
                if (up < 0f) to = Color.Lerp(to, sea, Mathf.SmoothStep(0f, 1f, -up / 14f));
                to.a = 1f;
                px[i] = to;
            }
            if (tex == null) tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            tex.SetPixels32(px);
            tex.Apply(false, false);
            if (ball == null) MakeBall();
            Ready = true;
        }

        private static void Plan()
        {
            from = new int[W * H]; toRow = new float[W * H]; rowOf = new int[W * H];
            float top = Mathf.Tan(HalfUp * Mathf.Deg2Rad);
            for (int y = 0; y < H; y++)
            {
                float up = ((y + 0.5f) / H - 0.5f) * 180f;
                for (int x = 0; x < W; x++)
                {
                    // Four quarters; the second and fourth mirrored. The middle of the first is where the game's camera looked.
                    float turn = (x + 0.5f) / W * 4f, part = turn - Mathf.Floor(turn);
                    if (((int)turn & 1) == 1) part = 1f - part;
                    float side = (part - 0.5f) * 90f * Mathf.Deg2Rad;
                    // Below the horizon the horizon's own colour goes on.
                    float e = Mathf.Clamp(up, 0f, 80f) * Mathf.Deg2Rad;
                    float v = Mathf.Clamp01(Mathf.Tan(e) / Mathf.Cos(side) / top * 0.5f + 0.5f), u = Mathf.Tan(side) * 0.5f + 0.5f;
                    int i = y * W + x, py = Mathf.Clamp((int)(v * PH), 0, PH - 1);
                    from[i] = py * PW + Mathf.Clamp((int)(u * PW), 0, PW - 1);
                    rowOf[i] = up < 0f ? PH / 2 : py;
                    toRow[i] = up < 0f ? Mathf.Clamp01(-up / 6f) : Mathf.Clamp01((up - 22f) / 12f);
                }
            }
        }

        private static void MakeBall()
        {
            const int A = 48, B = 24;
            var v = new Vector3[(A + 1) * (B + 1)]; var uv = new Vector2[v.Length]; var col = new Color[v.Length];
            for (int j = 0; j <= B; j++)
                for (int i = 0; i <= A; i++)
                {
                    float up = (j / (float)B - 0.5f) * Mathf.PI, turn = (i / (float)A * 360f - 45f) * Mathf.Deg2Rad;
                    int k = j * (A + 1) + i;
                    v[k] = new Vector3(Mathf.Cos(up) * Mathf.Sin(turn), Mathf.Sin(up), Mathf.Cos(up) * Mathf.Cos(turn));
                    uv[k] = new Vector2(i / (float)A, j / (float)B);
                    col[k] = Color.white;
                }
            var t = new int[A * B * 6];
            for (int j = 0, k = 0; j < B; j++)
                for (int i = 0; i < A; i++)
                {
                    int a = j * (A + 1) + i, b = a + A + 1;
                    t[k++] = a; t[k++] = b; t[k++] = b + 1; t[k++] = a; t[k++] = b + 1; t[k++] = a + 1;
                }
            var mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave, vertices = v, uv = uv, colors = col, triangles = t };
            mesh.RecalculateBounds();
            // Before everything, without writing depth, like the painted ground under the scene.
            mat = new Material(Shader.Find("Sprites/Default")) { hideFlags = HideFlags.HideAndDontSave, mainTexture = tex, renderQueue = 990 };
            ball = new GameObject("MapHaacksSky");
            DontDestroyOnLoad(ball);
            ball.AddComponent<MeshFilter>().sharedMesh = mesh;
            ballR = ball.AddComponent<MeshRenderer>();
            ballR.sharedMaterial = mat;
            ballR.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ballR.receiveShadows = false;
            ballR.enabled = false;
        }

        private void OnPreCull()
        {
            if (!Ready || ball == null) return;
            Camera cam = GetComponent<Camera>();
            ball.transform.position = transform.position;
            ball.transform.localScale = Vector3.one * Mathf.Max(cam.nearClipPlane * 3f, cam.farClipPlane * 0.5f);
            ballR.enabled = true;
            off.Clear();
            foreach (Renderer r in skies) if (r != null && r.enabled) { r.enabled = false; off.Add(r); }
        }

        private void OnPostRender() { Back(); }
        private void OnDisable() { Back(); }

        private void Back()
        {
            if (ballR != null) ballR.enabled = false;
            foreach (Renderer r in off) if (r != null) r.enabled = true;
            off.Clear();
        }
    }
}
