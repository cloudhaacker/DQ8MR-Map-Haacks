// The land round a town in the town's own fly-up. Map Haacks 0.19.0. Design: cloudhaacker; code: Claude (AI).
//
// A town is a map of its own: past its walls the game has a strip of ground and then nothing, so the fly-up showed the painted map or the
// table there. Now the field picture the player's own game made (FieldPhoto) lies round the town, 400 units each way:
// - after arriving in the town, one tile every other frame is drawn into one picture; the town's own spot is cut out along its outline;
// - the town's own ground past the walls is measured by slices (as FieldPhoto.Heights does) and LandShape works out how the land lies;
// - in the flight it fades in with the camera's height, tinted to the light the town's ground has at that hour, and is drawn after the
//   town but behind anything that stands in front of it (walls, houses).
// It needs the town's photo (made on its first fly-up), its place on the field and a field picture with heights; without them the flight
// stays as it was.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    internal static partial class TownOnField
    {
        private static class Land
        {
            private const float Across = 800f, Fade = 90f;      // field units: how far it reaches in all, and its soft outer edge
            private const int Px = 2048, Grid = 160;
            private const float FadeFrom = 10f, FadeOver = 25f; // camera above the hero

            private struct Tile { public string File; public float X0, Z0, X1, Z1; }
            private enum Step { Off, Tiles, Cut, Measure, Work, Ready, Failed }
            private static Step step;
            private static int map = int.MinValue, next, orderI = int.MinValue, orderJ;
            private static float x0, z0, wait;
            private static Place place;
            private static readonly List<Tile> tiles = new List<Tile>();
            private static Color32 seaColour;
            private static RenderTexture paper;
            private static Texture2D picture;
            private static LandShape shape;
            private static volatile string worked;              // null while the thread runs, "" when done, else what went wrong
            private static GameObject go;
            private static Mesh mesh;
            private static Material mat, ink;
            private static int[] tri;
            private static bool inFlight, hidden;
            private static Color light = Color.white;
            private static float lift;
            private static readonly List<int> ringAt = new List<int>();
            private static readonly List<Color32> ringColour = new List<Color32>();

            internal static void Tick()
            {
                if (step == Step.Failed && GameApi.MapNo() == map) return;
                try { Run(); }
                catch (Exception e)
                {
                    Free();
                    map = GameApi.MapNo(); step = Step.Failed;
                    Say("switched off here: " + (e.InnerException ?? e).Message);
                }
            }

            // In the town and all of it there: the hero can walk, or a flight is on (which only starts when he can).
            private static bool Settled()
            {
                string detail;
                try { return GameApi.HeroTransform() != null && (MapKey.Busy || GameApi.PlayerFree(out detail)) && OutdoorTown(); }
                catch (Exception) { return false; }              // still loading
            }

            private static void Say(string s) { MelonLogger.Msg("land round the town: " + s); }

            private static void Run()
            {
                int here = GameApi.MapNo();
                Place p;
                bool town = here > 0 && here != MapGeo.FieldMap && Places().TryGetValue(here, out p);
                if (!town)
                {
                    Show(false);
                    // Kept while he is in one of the town's houses; on the field it isn't needed and the field picture may be made again.
                    if (here == MapGeo.FieldMap && step != Step.Off) Free();
                    return;
                }
                if (here != map)
                {
                    Free();
                    if (Time.unscaledTime < wait) return;
                    wait = Time.unscaledTime + 2f;
                    if (!FieldPhoto.Made || !Settled()) return;
                    map = here;
                    step = Begin() ? Step.Tiles : Step.Failed;
                    return;
                }
                switch (step)
                {
                    case Step.Tiles:
                        if (paper == null || !paper.IsCreated()) StartPaper();       // lost (window size, display): from the start again
                        else if ((Time.frameCount & 1) == 0) { if (next < tiles.Count) DrawTile(tiles[next++]); else step = Step.Cut; }
                        break;
                    case Step.Cut:
                    {
                        Pic pic = Load(map);                                          // null until the first fly-up has photographed the town
                        if (pic == null || pic.G == null) return;
                        if (!paper.IsCreated()) { step = Step.Tiles; return; }
                        CutOut(pic);
                        step = Step.Measure;
                        break;
                    }
                    case Step.Measure:
                        if (!Settled()) return;
                        Measure(Load(map));
                        worked = null;
                        LandShape s = shape;
                        new Thread(delegate () { try { s.Run(); worked = ""; } catch (Exception e) { worked = e.Message; } }) { IsBackground = true }.Start();
                        step = Step.Work;
                        break;
                    case Step.Work:
                        if (worked == null) return;
                        if (worked.Length > 0) throw new Exception(worked);
                        Build();
                        step = Step.Ready;
                        break;
                    case Step.Ready:
                        Fly();
                        break;
                }
            }

            // ---- the picture ----

            private static bool Begin()
            {
                place = Places()[map];
                Vector2 mid = ToField(place, 0f, 0f);
                x0 = mid.x - Across / 2f; z0 = mid.y - Across / 2f;
                CultureInfo c = CultureInfo.InvariantCulture;
                string dir = FieldPhoto.Dir, sea = null;
                shape = new LandShape { S = place.S, R = place.R, Tx = place.Tx, Tz = place.Tz, X0 = x0, Z0 = z0, Size = Across, N = Grid };
                tiles.Clear();
                foreach (string line in File.ReadAllLines(Path.Combine(dir, "fieldfill.txt")))
                {
                    string[] p = line.Trim().Split(' ');
                    if (p[0] == "height" && p.Length > 1) shape.Plain = float.Parse(p[1], c);
                    else if (p[0] == "under" && p.Length > 5)
                    {
                        var t = new Tile { File = Path.Combine(dir, p[1]), X0 = float.Parse(p[2], c), Z0 = float.Parse(p[3], c), X1 = float.Parse(p[4], c), Z1 = float.Parse(p[5], c) };
                        if (Mathf.Max(t.X0, t.X1) > x0 && Mathf.Min(t.X0, t.X1) < x0 + Across && Mathf.Max(t.Z0, t.Z1) > z0 && Mathf.Min(t.Z0, t.Z1) < z0 + Across) tiles.Add(t);
                    }
                    else if (p[0] == "cover" && p.Length > 5 && sea == null) sea = Path.Combine(dir, p[1]);
                    else if (p[0] == "heights" && p.Length > 6)
                    {
                        shape.Tops = File.ReadAllBytes(Path.Combine(dir, p[1]));
                        shape.Left = float.Parse(p[2], c); shape.Top = float.Parse(p[3], c); shape.TopCell = float.Parse(p[4], c); shape.TopW = int.Parse(p[5], c); shape.TopH = int.Parse(p[6], c);
                        if (shape.Tops.Length != shape.TopW * shape.TopH * 2) shape.Tops = null;
                    }
                    else if (p[0] == "drape" && p.Length > 6)
                    {
                        byte[] raw = File.ReadAllBytes(Path.Combine(dir, p[1]));
                        shape.DrapeX = float.Parse(p[2], c); shape.DrapeZ = float.Parse(p[3], c); shape.DrapeCell = float.Parse(p[4], c); shape.DrapeW = int.Parse(p[5], c); shape.DrapeH = int.Parse(p[6], c);
                        if (raw.Length == shape.DrapeW * shape.DrapeH * 4) { shape.Drape = new float[raw.Length / 4]; Buffer.BlockCopy(raw, 0, shape.Drape, 0, raw.Length); }
                    }
                    else if (p[0] == "land" && p.Length > 4)
                    {
                        var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                        if (ImageConversion.LoadImage(t, File.ReadAllBytes(Path.Combine(dir, p[1])), false))
                        {
                            Color32[] px = t.GetPixels32();
                            int w = t.width, h = t.height;
                            shape.Land = new byte[w * h]; shape.LandW = w; shape.LandH = h;
                            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) shape.Land[y * w + x] = px[(h - 1 - y) * w + x].a;
                            shape.LandX = float.Parse(p[2], c); shape.LandZ = float.Parse(p[3], c); shape.LandCell = float.Parse(p[4], c);
                        }
                        UnityEngine.Object.Destroy(t);
                    }
                }
                if (shape.Tops == null) { Say("the field picture has no land heights; make it again to see the land round town " + map); return false; }
                if (tiles.Count == 0) { Say("the field picture doesn't reach town " + map); return false; }
                seaColour = SeaColour(sea);
                StartPaper();
                return true;
            }

            // The sea as the photo run took it: the still sea laid over the marked corners.
            private static Color32 SeaColour(string file)
            {
                var none = new Color32(24, 52, 96, 255);
                if (file == null || !File.Exists(file)) return none;
                var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                try
                {
                    if (!ImageConversion.LoadImage(t, File.ReadAllBytes(file), false)) return none;
                    long r = 0, g = 0, b = 0, n = 0;
                    foreach (Color32 c in t.GetPixels32()) if (c.a > 250) { r += c.r; g += c.g; b += c.b; n++; }
                    return n > 50 ? new Color32((byte)(r / n), (byte)(g / n), (byte)(b / n), 255) : none;
                }
                finally { UnityEngine.Object.Destroy(t); }
            }

            private static void StartPaper()
            {
                DropPaper();
                paper = new RenderTexture(Px, Px, 0, RenderTextureFormat.ARGB32) { hideFlags = HideFlags.HideAndDontSave };
                paper.Create();
                RenderTexture was = RenderTexture.active;
                RenderTexture.active = paper;
                GL.Clear(false, true, seaColour);
                RenderTexture.active = was;
                next = 0;
            }

            private static void DrawTile(Tile t)
            {
                if (!File.Exists(t.File)) return;
                var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                RenderTexture was = RenderTexture.active;
                bool pushed = false;
                try
                {
                    if (!ImageConversion.LoadImage(tex, File.ReadAllBytes(t.File), true)) return;
                    tex.wrapMode = TextureWrapMode.Clamp;
                    if (ink == null) ink = new Material(Shader.Find("Sprites/Default")) { hideFlags = HideFlags.HideAndDontSave };
                    ink.mainTexture = tex;
                    const float u0 = 8f / 512f, u1 = 1f - u0;       // the tiles' own border (FieldPaint: 8 of 512)
                    float a = Px / Across, l = (t.X0 - x0) * a, r = (t.X1 - x0) * a, top = (t.Z0 - z0) * a, low = (t.Z1 - z0) * a;
                    RenderTexture.active = paper;
                    GL.PushMatrix(); pushed = true;
                    GL.LoadPixelMatrix(0, Px, 0, Px);                // x with the field's x, up with its z
                    ink.SetPass(0);
                    GL.Begin(GL.QUADS);
                    GL.Color(Color.white);
                    GL.TexCoord2(u0, u1); GL.Vertex3(l, top, 0f);
                    GL.TexCoord2(u1, u1); GL.Vertex3(r, top, 0f);
                    GL.TexCoord2(u1, u0); GL.Vertex3(r, low, 0f);
                    GL.TexCoord2(u0, u0); GL.Vertex3(l, low, 0f);
                    GL.End();
                }
                finally
                {
                    if (pushed) GL.PopMatrix();
                    RenderTexture.active = was;
                    UnityEngine.Object.Destroy(tex);
                }
            }

            // Out of the graphics card into a texture of our own, see-through where the town stands.
            private static void CutOut(Pic pic)
            {
                float a = Px / Across, lx = 1e9f, hx = -1e9f, lz = 1e9f, hz = -1e9f;
                foreach (float x in new[] { pic.MinX, pic.MaxX })
                    foreach (float z in new[] { pic.MinZ, pic.MaxZ })
                    {
                        Vector2 f = ToField(place, x, z);
                        lx = Mathf.Min(lx, f.x); hx = Mathf.Max(hx, f.x); lz = Mathf.Min(lz, f.y); hz = Mathf.Max(hz, f.y);
                    }
                int px0 = Mathf.Clamp(Mathf.FloorToInt((lx - x0) * a), 0, Px - 1), px1 = Mathf.Clamp(Mathf.CeilToInt((hx - x0) * a), px0 + 1, Px);
                int py0 = Mathf.Clamp(Mathf.FloorToInt((lz - z0) * a), 0, Px - 1), py1 = Mathf.Clamp(Mathf.CeilToInt((hz - z0) * a), py0 + 1, Px);
                int w = px1 - px0, h = py1 - py0;
                RenderTexture was = RenderTexture.active;
                Texture2D part = null;
                try
                {
                    part = new Texture2D(w, h, TextureFormat.RGBA32, false);
                    picture = new Texture2D(Px, Px, TextureFormat.RGBA32, true) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
                    RenderTexture.active = paper;
                    part.ReadPixels(new Rect(px0, py0, w, h), 0, 0);
                    picture.ReadPixels(new Rect(0, 0, Px, Px), 0, 0);
                    RenderTexture.active = was;
                    Color32[] px = part.GetPixels32();
                    var plain = (Color32[])px.Clone();
                    for (int y = 0; y < h; y++)
                        for (int x = 0; x < w; x++)
                        {
                            Vector2 t = FromField(place, x0 + (px0 + x + 0.5f) / a, z0 + (py0 + y + 0.5f) / a);
                            px[y * w + x].a = (byte)(255f * (1f - pic.A(t.x, t.y)));
                        }
                    picture.SetPixels32(px0, py0, w, h, px);
                    picture.Apply(true, true);

                    // For the light: the picture's grass on the town's own strip of ground, metre by metre.
                    shape.MinX = pic.MinX; shape.MinZ = pic.MinZ; shape.Cell = 1f;
                    int gw = shape.GW = Mathf.CeilToInt(pic.MaxX - pic.MinX), gh = shape.GH = Mathf.CeilToInt(pic.MaxZ - pic.MinZ);
                    var inside = new bool[pic.G.Length];
                    for (int i = 0; i < inside.Length; i++) inside[i] = pic.G[i] > 0;
                    float[] away = Dist(inside, pic.GW, pic.GH);
                    shape.Out = new float[gw * gh];
                    ringAt.Clear(); ringColour.Clear();
                    for (int j = 0; j < gh; j++)
                        for (int i = 0; i < gw; i++)
                        {
                            int gi = Mathf.Min(pic.GW - 1, (int)((i + 0.5f) / pic.Cell)), gj = Mathf.Min(pic.GH - 1, (int)((j + 0.5f) / pic.Cell));
                            float d = shape.Out[j * gw + i] = away[gj * pic.GW + gi] * pic.Cell;
                            if (d < 2f || d > 25f) continue;
                            Vector2 f = ToField(place, pic.MinX + i + 0.5f, pic.MinZ + j + 0.5f);
                            int x = (int)((f.x - x0) * a) - px0, y = (int)((f.y - z0) * a) - py0;
                            if (x < 0 || y < 0 || x >= w || y >= h) continue;
                            Color32 c = plain[y * w + x];
                            if (c.g > c.r && c.g > c.b + 20) { ringAt.Add(j * gw + i); ringColour.Add(c); }
                        }
                }
                finally
                {
                    RenderTexture.active = was;
                    if (part != null) UnityEngine.Object.Destroy(part);
                    DropPaper();
                }
            }

            private static void DropPaper()
            {
                if (paper != null) { paper.Release(); UnityEngine.Object.Destroy(paper); }
                paper = null;
            }

            // ---- the town's own ground, from straight above ----

            private const int Side = 8, Levels = Side * Side;

            // Runs with only the town's ground on: no people, sky, houses, trees or pieces of ours. shoot gets the camera and the pieces.
            private static void Above(int w, int h, Action<Camera, List<Renderer>> shoot)
            {
                Camera main = MainCamera();
                if (main == null) throw new Exception("no camera");
                float allArea = w * (float)h;
                var ground = new List<Renderer>();
                var off = new List<Renderer>();
                bool fog = RenderSettings.fog;
                float bias = QualitySettings.lodBias;
                RenderTexture was = RenderTexture.active;
                GameObject holder = new GameObject("MapHaacksTownGround");
                try
                {
                    foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
                    {
                        if (r == null || !r.enabled || (main.cullingMask & (1 << r.gameObject.layer)) == 0) continue;
                        Material m = r.sharedMaterial;
                        string sh = m != null && m.shader != null ? m.shader.name : "";
                        Bounds b = r.bounds;
                        bool tree = sh.IndexOf("Tree", StringComparison.OrdinalIgnoreCase) >= 0 || r.name.StartsWith("tree", StringComparison.OrdinalIgnoreCase);
                        if (r is SkinnedMeshRenderer || r is ParticleSystemRenderer || IsSky(r) || b.size.x > 1500f || b.size.z > 1500f || tree || IsStructure(r, allArea)) { r.enabled = false; off.Add(r); }
                        else ground.Add(r);
                    }
                    Camera cam = holder.AddComponent<Camera>();
                    cam.CopyFrom(main);
                    cam.enabled = false;
                    cam.ResetProjectionMatrix();
                    cam.orthographic = true;
                    cam.orthographicSize = h * 0.5f;
                    cam.layerCullDistances = new float[32];
                    cam.useOcclusionCulling = false;
                    cam.clearFlags = CameraClearFlags.SolidColor;
                    cam.backgroundColor = Key;
                    cam.nearClipPlane = 1f;
                    cam.farClipPlane = 2000f;
                    holder.transform.rotation = Quaternion.Euler(90f, 0f, 0f);          // up = +Z, right = +X, as the town's photo
                    holder.transform.position = new Vector3(shape.MinX + w * 0.5f, 1000f, shape.MinZ + h * 0.5f);
                    RenderSettings.fog = false;
                    QualitySettings.lodBias = 100f;
                    shoot(cam, ground);
                    cam.targetTexture = null;
                }
                finally
                {
                    foreach (Renderer r in off) if (r != null) r.enabled = true;
                    RenderSettings.fog = fog;
                    QualitySettings.lodBias = bias;
                    RenderTexture.active = was;
                    UnityEngine.Object.Destroy(holder);
                }
            }

            private static Color32[] Shoot(Camera cam, int w, int h, Action draw)
            {
                RenderTexture rt = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32);
                Texture2D read = null;
                try
                {
                    cam.targetTexture = rt;
                    draw();
                    RenderTexture.active = rt;
                    read = new Texture2D(w, h, TextureFormat.RGBA32, false);
                    read.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                    return read.GetPixels32();
                }
                finally
                {
                    cam.targetTexture = null;
                    RenderTexture.active = null;
                    RenderTexture.ReleaseTemporary(rt);
                    if (read != null) UnityEngine.Object.Destroy(read);
                }
            }

            // Clear colour only, not a purple thing.
            private static bool Empty(Color32 c) { return c.r > 250 && c.g < 5 && c.b > 250; }

            private static void Measure(Pic pic)
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                int w = shape.GW, h = shape.GH, seen = 0;
                shape.Ground = new float[w * h];
                float low = 0f, up = 1f;
                Above(w, h, delegate (Camera cam, List<Renderer> ground)
                {
                    float lo = 1e9f, hi = -1e9f;
                    foreach (Renderer r in ground)
                    {
                        Bounds b = r.bounds;
                        if (b.max.x < pic.MinX || b.min.x > pic.MaxX || b.max.z < pic.MinZ || b.min.z > pic.MaxZ) continue;
                        lo = Mathf.Min(lo, b.min.y); hi = Mathf.Max(hi, b.max.y);
                    }
                    if (hi <= lo) throw new Exception("the town has no ground to measure");
                    low = lo; up = Mathf.Clamp((hi - lo) / Levels, 0.25f, 4f);
                    // Each small photo sees only what is higher than its level; the highest level a spot still shows up in is its height.
                    Color32[] px = Shoot(cam, w * Side, h * Side, delegate
                    {
                        for (int k = 0; k < Levels; k++)
                        {
                            cam.rect = new Rect(k % Side / (float)Side, k / Side / (float)Side, 1f / Side, 1f / Side);
                            cam.aspect = w / (float)h;
                            cam.farClipPlane = cam.transform.position.y - (low + up * k) + 0.01f;
                            cam.Render();
                        }
                        cam.rect = new Rect(0, 0, 1, 1);
                    });
                    for (int y = 0; y < h; y++)
                        for (int x = 0; x < w; x++)
                        {
                            int top = Levels - 1;
                            for (; top >= 0; top--) if (!Empty(px[(top / Side * h + y) * w * Side + top % Side * w + x])) break;
                            shape.Ground[y * w + x] = top < 0 ? LandShape.None : low + up * (top + 1);
                            if (top >= 0) seen++;
                        }
                });
                // Without enough ground to compare: the hero stands on the town's ground, and the field's gates lie at the built-in height.
                Transform hero = GameApi.HeroTransform();
                shape.OffIfUnknown = 30.3f - place.S * (hero != null ? hero.position.y : 0f);
                Say(string.Format(CultureInfo.InvariantCulture, "town {0}: {1} field tiles; town ground on {2:0}% of its {3}x{4} m, heights {5:0.0} to {6:0.0} in steps of {7:0.00}, {8} ms", map, tiles.Count, 100f * seen / (w * h), w, h, low, low + up * Levels, up, watch.ElapsedMilliseconds));
            }

            // The picture was taken at midday. The town's own grass past the walls, as it looks now, against the same spots of the picture.
            private static void MatchLight()
            {
                light = Color.white;
                int w = shape.GW, h = shape.GH;
                var now = new List<byte>[3]; var then = new List<byte>[3];
                for (int i = 0; i < 3; i++) { now[i] = new List<byte>(); then[i] = new List<byte>(); }
                Above(w, h, delegate (Camera cam, List<Renderer> ground)
                {
                    cam.aspect = w / (float)h;
                    Color32[] px = Shoot(cam, w * 2, h * 2, delegate { cam.Render(); });
                    for (int k = 0; k < ringAt.Count; k++)
                    {
                        int x = ringAt[k] % w * 2, y = ringAt[k] / w * 2;
                        Color32 a = px[y * w * 2 + x], b = px[(y + 1) * w * 2 + x + 1], c = ringColour[k];
                        if (Empty(a) || Empty(b)) continue;
                        now[0].Add((byte)((a.r + b.r) / 2)); now[1].Add((byte)((a.g + b.g) / 2)); now[2].Add((byte)((a.b + b.b) / 2));
                        then[0].Add(c.r); then[1].Add(c.g); then[2].Add(c.b);
                    }
                });
                int n = now[0].Count;
                if (n >= 150)
                {
                    var f = new float[3];
                    for (int i = 0; i < 3; i++) { now[i].Sort(); then[i].Sort(); f[i] = Mathf.Clamp(now[i][n / 2] / Mathf.Max(1f, then[i][n / 2]), 0.1f, 1.4f); }
                    light = new Color(f[0], f[1], f[2]);
                }
                Say(string.Format(CultureInfo.InvariantCulture, "light matched to the town's grass: red x{0:0.00}, green x{1:0.00}, blue x{2:0.00} ({3} spots compared)", light.r, light.g, light.b, n));
            }

            // ---- the sheet ----

            private static void Build()
            {
                const int n = Grid + 1;
                var v = new Vector3[n * n];
                var uv = new Vector2[v.Length];
                var col = new Color[v.Length];
                for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++)
                    {
                        int k = j * n + i;
                        float u = i / (float)Grid, w = j / (float)Grid, x, z;
                        shape.ToTown(x0 + u * Across, z0 + w * Across, out x, out z);
                        v[k] = new Vector3(x, shape.Y[k], z);
                        uv[k] = new Vector2(u, w);
                        // A round soft edge, so no corners show from above.
                        float a = Mathf.Clamp01((0.5f - new Vector2(u - 0.5f, w - 0.5f).magnitude) * Across / Fade);
                        col[k] = new Color(1f, 1f, 1f, a * a * (3f - 2f * a));
                    }
                tri = new int[Grid * Grid * 6];
                LandShape.Order(tri, Grid, Grid / 2, Grid / 2);
                mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
                mesh.MarkDynamic();
                mesh.vertices = v; mesh.uv = uv; mesh.colors = col; mesh.triangles = tri;
                mesh.RecalculateBounds();
                if (mat == null) mat = new Material(Shader.Find("Sprites/Default")) { hideFlags = HideFlags.HideAndDontSave };
                mat.mainTexture = picture;
                go = new GameObject("MapHaacksTownLand");
                UnityEngine.Object.DontDestroyOnLoad(go);
                go.SetActive(false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                orderI = int.MinValue;
                Say(string.Format(CultureInfo.InvariantCulture, "town {0}: ready; field height = {1:0.00} x town height + {2:0.0} ({3} spots compared{4}), land heights {5:0} to {6:0}", map, shape.S, shape.Off, shape.Compared, shape.Compared < 12 ? ", too few: built-in height" : "", shape.Low, shape.High));
            }

            private static void Fly()
            {
                Camera cam = MapKey.Busy ? MapKey.FlyCamera : null;
                if (!MapKey.Busy) inFlight = false;
                if (MapKey.DevTools && MapKey.Busy) Tune();
                if (cam == null || hidden) { Show(false); return; }
                if (!inFlight)
                {
                    inFlight = true;
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    SetQueue();
                    MatchLight();
                    Say("got ready for the flight in " + watch.ElapsedMilliseconds + " ms");
                }
                Transform hero = GameApi.HeroTransform();
                Vector3 at = cam.transform.position;
                float a = Mathf.Clamp01((at.y - (hero != null ? hero.position.y : 0f) - FadeFrom) / FadeOver);
                a = a * a * (3f - 2f * a);
                if (a <= 0f) { Show(false); return; }
                mat.color = new Color(light.r, light.g, light.b, a);
                FogLift.On(cam, a);
                go.transform.position = new Vector3(0f, lift, 0f);
                Vector2 f = ToField(place, at.x, at.z);
                int ci = Mathf.Clamp(Mathf.RoundToInt((f.x - x0) / Across * Grid), 0, Grid), cj = Mathf.Clamp(Mathf.RoundToInt((f.y - z0) / Across * Grid), 0, Grid);
                if (ci != orderI || cj != orderJ)
                {
                    orderI = ci; orderJ = cj;
                    LandShape.Order(tri, Grid, ci, cj);
                    mesh.triangles = tri;
                }
                Show(true);
            }

            // After everything else in the town: it writes no depth, so whatever came later would paint over it.
            private static void SetQueue()
            {
                int top = 3000;
                foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
                {
                    if (r == null || !r.enabled || r is ParticleSystemRenderer || r.gameObject.layer == 5 || r.gameObject.layer >= 30) continue;
                    if (r.name.StartsWith("MapHaacks") || r.name.StartsWith("_UIDrawCall")) continue;
                    foreach (Material m in r.sharedMaterials) if (m != null) top = Mathf.Max(top, m.renderQueue);
                }
                mat.renderQueue = top + 1;
            }

            // Only with MapCamera installed, during a town's flight: Ctrl+G land on/off, Ctrl+T / Ctrl+B up / down 0.5 m (Shift 5 m).
            private static void Tune()
            {
                if (!Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl)) return;
                if (Input.GetKeyDown(KeyCode.G)) { hidden = !hidden; Say(hidden ? "off" : "on"); }
                float d = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) ? 5f : 0.5f;
                float move = Input.GetKeyDown(KeyCode.T) ? d : Input.GetKeyDown(KeyCode.B) ? -d : 0f;
                if (move == 0f) return;
                lift += move;
                Say("raised by " + lift.ToString("0.0", CultureInfo.InvariantCulture));
            }

            private static void Show(bool on) { if (go != null && go.activeSelf != on) go.SetActive(on); }

            internal static void Free()
            {
                DropPaper();
                if (go != null) UnityEngine.Object.Destroy(go);
                if (mesh != null) UnityEngine.Object.Destroy(mesh);
                if (picture != null) UnityEngine.Object.Destroy(picture);
                go = null; mesh = null; picture = null; shape = null; tri = null;
                tiles.Clear(); ringAt.Clear(); ringColour.Clear();
                inFlight = false;
                map = int.MinValue; step = Step.Off;
            }
        }
    }
}
