// The land round a town, in its fly-up and while walking about in it. Map Haacks 0.19.0 / 0.20.0. Design: cloudhaacker; code: Claude (AI).
//
// A town is a map of its own: past its walls the game has a strip of ground and then nothing, so the fly-up showed the painted map or the
// table there. Now the field picture the player's own game made (FieldPhoto) lies round the town, 400 units each way:
// - after arriving in the town, one tile every other frame is drawn into one picture; the town's own spot is cut out along its outline;
// - the town's own ground past the walls is measured by slices (as FieldPhoto.Heights does) and LandShape works out how the land lies;
// - 0.20.0 (cloudhaacker: the camera can look over the walls): it always shows while the town is loaded. Three sheets: "walk" close by, just
//   under the town's own strip of ground so that stays as it was; "wide", the whole continent, coarse, out to the horizon; and "fly";
// - in the flight "fly", which lies over the town's strip of ground, fades in with the camera's height, tinted to the light the town's ground has at that hour, and is drawn after the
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
        internal static bool LandReady { get { return Land.IsReady; } }

        private static class Land
        {
            internal static bool IsReady { get { return step == Step.Ready && GameApi.MapNo() == map; } }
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
            private sealed class Sheet
            {
                public GameObject Go; public Mesh Mesh; public Material Mat; public int[] Tri;
                public int Cells, OrderI = int.MinValue, OrderJ; public float X0, Z0, Size;
            }
            private const int WideCells = 140, WidePx = 1024;
            private static Sheet walk, wide, fly;
            private static Texture2D widePicture;
            private static float[] wideY; private static byte[] wideRgb;
            private static float wideX, wideZ, wideSize, wideReach = -1f;
            private static Material ink;
            private static bool inFlight, hidden, queued, census;
            private static int walkQueue, flyQueue;
            private static Color light = Color.white, lightNow = Color.white;
            private static float lift, nextLight, nextCamera;
            private static Camera eyes;
            private static int lightLogs;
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
                bool town = here > 0 && here != MapGeo.FieldMap && MapKey.townLandPref.Value && Places().TryGetValue(here, out p);
                if (!town)
                {
                    Show(false);
                    // Kept while he is in one of the town's houses; on the field it isn't needed and the field picture may be made again.
                    if ((here == MapGeo.FieldMap || !MapKey.townLandPref.Value) && step != Step.Off) Free();
                    queued = false;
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
                        new Thread(delegate () { try { s.Run(); wideY = s.Wide(wideX, wideZ, wideSize, WideCells); wideRgb = s.WidePicture(wideX, wideZ, wideSize, WidePx, seaColour.r, seaColour.g, seaColour.b); worked = ""; } catch (Exception e) { worked = e.Message; } }) { IsBackground = true }.Start();
                        step = Step.Work;
                        break;
                    case Step.Work:
                        if (worked == null) return;
                        if (worked.Length > 0) throw new Exception(worked);
                        Build();
                        step = Step.Ready;
                        break;
                    case Step.Ready:
                        Draw();
                        break;
                }
            }

            // ---- the picture ----

            private static bool Begin()
            {
                if (!Exact(map, out place)) place = Places()[map];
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
                            shape.Land = new byte[w * h]; shape.LandRgb = new byte[w * h * 3]; shape.LandW = w; shape.LandH = h;
                            for (int y = 0; y < h; y++)
                                for (int x = 0; x < w; x++)
                                {
                                    Color32 q = px[(h - 1 - y) * w + x];
                                    int k = y * w + x;
                                    shape.Land[k] = q.a; shape.LandRgb[k * 3] = q.r; shape.LandRgb[k * 3 + 1] = q.g; shape.LandRgb[k * 3 + 2] = q.b;
                                }
                            shape.LandX = float.Parse(p[2], c); shape.LandZ = float.Parse(p[3], c); shape.LandCell = float.Parse(p[4], c);
                        }
                        UnityEngine.Object.Destroy(t);
                    }
                }
                if (shape.Tops == null) { Say("the field picture has no land heights; make it again to see the land round town " + map); return false; }
                if (tiles.Count == 0) { Say("the field picture doesn't reach town " + map); return false; }
                if (shape.Land == null) { Say("the field picture is not complete; make it again"); return false; }
                wideSize = Mathf.Max(shape.LandW, shape.LandH) * shape.LandCell + 600f;
                wideX = shape.LandX - shape.LandW * shape.LandCell / 2f - wideSize / 2f; wideZ = shape.LandZ + shape.LandH * shape.LandCell / 2f - wideSize / 2f;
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
                Kept.Hide();                        // the town as it is; back next frame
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
                        if (r == null || !r.enabled || r.name.StartsWith("MapHaacks_") || (main.cullingMask & (1 << r.gameObject.layer)) == 0) continue;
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
                if (MapKey.DevTools)
                    try
                    {
                        // For looking at the seam outside the game: the ground, metre by metre from MinX, MinZ.
                        var raw = new byte[shape.Ground.Length * 4];
                        Buffer.BlockCopy(shape.Ground, 0, raw, 0, raw.Length);
                        File.WriteAllBytes(Path.Combine(Path.Combine(Dir(), "towns"), "town" + map + "-ground.raw"), raw);
                    }
                    catch (Exception) { }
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
                if (inFlight || nextLight == 0f || lightLogs++ < 4) Say(string.Format(CultureInfo.InvariantCulture, "light matched to the town's grass: red x{0:0.00}, green x{1:0.00}, blue x{2:0.00} ({3} spots compared)", light.r, light.g, light.b, n));
            }

            // ---- the sheets ----

            private static Sheet Make(string name, Texture2D tex, float[] y, int cells, float fromX, float fromZ, float size, bool round)
            {
                int n = cells + 1;
                var v = new Vector3[n * n];
                var uv = new Vector2[v.Length];
                var col = new Color[v.Length];
                for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++)
                    {
                        int k = j * n + i;
                        float u = i / (float)cells, w = j / (float)cells, x, z;
                        shape.ToTown(fromX + u * size, fromZ + w * size, out x, out z);
                        v[k] = new Vector3(x, y[k], z);
                        uv[k] = new Vector2(u, w);
                        // A round soft edge, so no corners show from above. The wide sheet's is set in WideAlpha.
                        float a = round ? Soft((0.5f - new Vector2(u - 0.5f, w - 0.5f).magnitude) * size / Fade) : 1f;
                        col[k] = new Color(1f, 1f, 1f, a);
                    }
                var s = new Sheet { Cells = cells, X0 = fromX, Z0 = fromZ, Size = size, Tri = new int[cells * cells * 6] };
                LandShape.Order(s.Tri, cells, cells / 2, cells / 2);
                s.Mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
                s.Mesh.MarkDynamic();
                s.Mesh.vertices = v; s.Mesh.uv = uv; s.Mesh.colors = col; s.Mesh.triangles = s.Tri;
                s.Mesh.RecalculateBounds();
                s.Mat = new Material(Shader.Find("Sprites/Default")) { mainTexture = tex, hideFlags = HideFlags.HideAndDontSave };
                s.Go = new GameObject(name);
                UnityEngine.Object.DontDestroyOnLoad(s.Go);
                s.Go.SetActive(false);
                s.Go.AddComponent<MeshFilter>().sharedMesh = s.Mesh;
                var r = s.Go.AddComponent<MeshRenderer>();
                r.sharedMaterial = s.Mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                return s;
            }

            private static float Soft(float t) { t = Mathf.Clamp01(t); return t * t * (3f - 2f * t); }

            private static void Build()
            {
                widePicture = new Texture2D(WidePx, WidePx, TextureFormat.RGBA32, true) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
                var px = new Color32[WidePx * WidePx];
                for (int i = 0; i < px.Length; i++) px[i] = new Color32(wideRgb[i * 3], wideRgb[i * 3 + 1], wideRgb[i * 3 + 2], 255);
                widePicture.SetPixels32(px);
                widePicture.Apply(true, true);
                wide = Make("MapHaacksTownWide", widePicture, wideY, WideCells, wideX, wideZ, wideSize, false);
                walk = Make("MapHaacksTownWalk", picture, shape.Under, Grid, x0, z0, Across, true);
                fly = Make("MapHaacksTownFly", picture, shape.Y, Grid, x0, z0, Across, true);
                wideY = null; wideRgb = null; shape.LandRgb = null; shape.Tops = null; shape.Drape = null;
                wideReach = -1f; nextLight = 0f; queued = false;
                Say(string.Format(CultureInfo.InvariantCulture, "town {0}: ready; field height = {1:0.00} x town height + {2:0.0} ({3} spots compared{4}), land heights {5:0} to {6:0}", map, shape.S, shape.Off, shape.Compared, shape.Compared < 12 ? ", too few: built-in height" : "", shape.Low, shape.High));
            }

            // The wide sheet starts under the close one's soft edge and fades out before it ends, or before the camera stops drawing.
            private static void WideAlpha(float reach)
            {
                if (Mathf.Abs(reach - wideReach) < 1f) return;
                wideReach = reach;
                int n = WideCells + 1;
                var col = new Color[n * n];
                for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++)
                    {
                        float fx = i / (float)WideCells * wideSize, fz = j / (float)WideCells * wideSize;
                        float d = new Vector2(wideX + fx - x0 - Across / 2f, wideZ + fz - z0 - Across / 2f).magnitude;
                        float edge = Mathf.Min(Mathf.Min(fx, wideSize - fx), Mathf.Min(fz, wideSize - fz));
                        col[j * n + i] = new Color(1f, 1f, 1f, Mathf.Min(Soft((d - 190f) / 80f), Mathf.Min(Soft(edge / 200f), Soft((reach - d) / (reach * 0.35f)))));
                    }
                wide.Mesh.colors = col;
            }

            // Every frame in the town.
            private static void Draw()
            {
                bool flight = MapKey.Busy && MapKey.FlyCamera != null;
                if (!flight) inFlight = false;
                if (MapKey.DevTools) Tune();
                Camera cam = flight ? MapKey.FlyCamera : Eyes();
                if (cam == null || hidden) { Show(false); return; }
                if (!queued) { FindQueues(); queued = true; }
                if (flight && !inFlight)
                {
                    inFlight = true;
                    FindQueues();
                    MatchLight();
                    lightNow = light;
                    nextLight = Time.unscaledTime + 20f;
                }
                else if (Time.unscaledTime >= nextLight && !MapKey.Busy && Settled())      // the hour goes on: look again now and then
                {
                    bool first = nextLight == 0f;
                    nextLight = Time.unscaledTime + 20f;
                    MatchLight();
                    if (first) lightNow = light;
                }
                lightNow = Color.Lerp(lightNow, light, Mathf.Clamp01(Time.unscaledDeltaTime * 0.7f));

                Vector3 at = cam.transform.position;
                Transform hero = GameApi.HeroTransform();
                float a = flight ? Soft((at.y - (hero != null ? hero.position.y : 0f) - FadeFrom) / FadeOver) : 0f;
                WideAlpha(flight ? 100000f : Mathf.Max(300f, cam.farClipPlane * 0.95f * shape.S));
                // Walking: after the ground, before smoke and the like, so those still show over the land. In the flight after everything.
                int q = flight ? flyQueue : walkQueue;
                wide.Mat.renderQueue = q; walk.Mat.renderQueue = q + 1; fly.Mat.renderQueue = q + 2;
                wide.Mat.color = walk.Mat.color = lightNow;
                fly.Mat.color = new Color(lightNow.r, lightNow.g, lightNow.b, a);
                if (flight) FogLift.On(cam, a);
                Vector2 f = ToField(place, at.x, at.z);
                foreach (Sheet s in new[] { wide, walk, fly })
                {
                    bool on = !Kept.ShowsAll && !Kept.Outside && (s != fly || a > 0f);            // the real land and sea are there
                    if (on)
                    {
                        s.Go.transform.position = new Vector3(0f, lift, 0f);
                        int ci = Mathf.Clamp(Mathf.RoundToInt((f.x - s.X0) / s.Size * s.Cells), 0, s.Cells), cj = Mathf.Clamp(Mathf.RoundToInt((f.y - s.Z0) / s.Size * s.Cells), 0, s.Cells);
                        if (ci != s.OrderI || cj != s.OrderJ)
                        {
                            s.OrderI = ci; s.OrderJ = cj;
                            LandShape.Order(s.Tri, s.Cells, ci, cj);
                            s.Mesh.triangles = s.Tri;
                        }
                    }
                    if (s.Go.activeSelf != on) s.Go.SetActive(on);
                }
            }

            private static Camera Eyes()
            {
                if (eyes == null || Time.unscaledTime >= nextCamera) { nextCamera = Time.unscaledTime + 3f; eyes = MainCamera(); }
                return eyes;
            }

            // The land writes no depth, so whatever is drawn later paints over it. See-through things (smoke, fire, water, glare) are told by
            // their shaders' names; the game draws them after the solid ones.
            private static readonly string[] thin = { "_z0", "_app", "smoke", "kemuri", "fire", "glare", "lightring", "shadow", "water", "sea", "sprites/", "unlit/", "ui/", "touch/", "particle" };
            private static void FindQueues()
            {
                int solid = 2000, top = 3000;
                Camera main = Eyes();
                var seen = new SortedDictionary<string, int>();
                foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
                {
                    if (r == null || !r.enabled || r is ParticleSystemRenderer || r.gameObject.layer == 5 || r.gameObject.layer >= 30) continue;
                    if (r.name.StartsWith("MapHaacks") || r.name.StartsWith("_UIDrawCall")) continue;
                    foreach (Material m in r.sharedMaterials)
                    {
                        if (m == null || m.shader == null) continue;
                        top = Mathf.Max(top, m.renderQueue);
                        if (r is SkinnedMeshRenderer || main != null && (main.cullingMask & (1 << r.gameObject.layer)) == 0) continue;
                        string name = m.shader.name.ToLowerInvariant();
                        bool see = false;
                        foreach (string t in thin) if (name.Contains(t)) { see = true; break; }
                        if (!see) solid = Mathf.Max(solid, m.renderQueue);
                        string key = m.renderQueue.ToString("00000") + (see ? " see-through " : " solid ") + m.shader.name;
                        int c; seen.TryGetValue(key, out c); seen[key] = c + 1;
                    }
                }
                walkQueue = solid + 1; flyQueue = top + 1;
                if (walkQueue < 2501) walkQueue = 2501;                                     // below that Unity would not sort it as see-through
                if (census) return;
                census = true;
                Say("drawn at queue " + walkQueue + " while walking, " + flyQueue + " in the flight; the camera sees " + (main != null ? main.farClipPlane.ToString("0") : "?") + " m");
                int n = 0;
                foreach (var kv in seen) if (n++ < 45) Say("  queue " + kv.Key + " x" + kv.Value);
            }

            // Only with MapCamera installed, in the town: Ctrl+G land on/off, Ctrl+T / Ctrl+B up / down 0.5 m (Shift 5 m).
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

            private static void Show(bool on)
            {
                foreach (Sheet s in new[] { wide, walk, fly }) if (s != null && s.Go != null && s.Go.activeSelf != on) s.Go.SetActive(on);
            }

            internal static void Free()
            {
                DropPaper();
                foreach (Sheet s in new[] { wide, walk, fly })
                {
                    if (s == null) continue;
                    if (s.Go != null) UnityEngine.Object.Destroy(s.Go);
                    if (s.Mesh != null) UnityEngine.Object.Destroy(s.Mesh);
                    if (s.Mat != null) UnityEngine.Object.Destroy(s.Mat);
                }
                wide = walk = fly = null;
                if (picture != null) UnityEngine.Object.Destroy(picture);
                if (widePicture != null) UnityEngine.Object.Destroy(widePicture);
                picture = widePicture = null; shape = null; wideY = null; wideRgb = null;
                tiles.Clear(); ringAt.Clear(); ringColour.Clear();
                inFlight = queued = false;
                map = int.MinValue; step = Step.Off;
            }
        }
    }
}
