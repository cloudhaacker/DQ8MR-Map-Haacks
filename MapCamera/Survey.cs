using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using MelonLoader;
using UnityEngine;

namespace MapCamera
{
    // Survey: while you play normally, the ground around the hero is photographed straight down in square cells on a fixed world
    // grid (the field only loads full detail near the hero, so a map has to be gathered by walking). The cell the hero stands in is
    // kept as a best shot; its eight neighbours are taken too, as stand-ins until they are visited. A cell taken in the dark (night,
    // a fade) is taken again when the hero comes back in better light. The stitch key joins every cell of the place into one picture.
    // Cells go to UserData/MapCamera/survey/<place>/cells, the grid and what each cell holds to survey.txt beside them.
    public partial class MapCameraMod
    {
        private MelonPreferences_Entry<string> surveyKey, stitchKey;
        private MelonPreferences_Entry<float> surveyCell, surveyPpu;
        private MelonPreferences_Entry<int> stitchMax;
        private MelonPreferences_Entry<bool> stitchGame;
        private MelonPreferences_Entry<bool> surveyDaylight, surveyNoFights;
        private readonly List<string> stitchQueue = new List<string>();
        private bool surveyOn;
        private float surveyNext;
        private SurveyBook book;
        private string bookKey = "";
        private long heroCell = long.MinValue;
        private readonly List<SurveyWant> surveyQueue = new List<SurveyWant>();
        private int surveyWriting;
        private string surveyNoteText = "";
        private DateTime surveyNoteAt;
        private string surveyNote
        {
            get { return surveyNoteText; }
            set { surveyNoteText = value ?? ""; surveyNoteAt = DateTime.UtcNow; }
        }
        private Stitching stitching;

        private void SurveyPrefs(MelonPreferences_Category cat)
        {
            surveyKey = cat.CreateEntry("SurveyKey", "F6", null, "Survey on/off: photographs the ground around you as you walk", false, false, null);
            stitchKey = cat.CreateEntry("StitchKey", "F11", null, "Join this place's survey cells into one map picture", false, false, null);
            surveyCell = cat.CreateEntry("SurveyCellHeroHeights", 30f, null, "Survey cell size in hero heights (fixed per place once a survey has started)", false, false, null);
            surveyPpu = cat.CreateEntry("SurveyPixelsPerUnit", 12f, null, "Survey cell detail in pixels per world unit (fixed per place once a survey has started)", false, false, null);
            surveyDaylight = cat.CreateEntry("SurveyDaylight", true, null, "Hold the game's clock at midday while survey is on (put back when it stops)", false, false, null);
            surveyNoFights = cat.CreateEntry("SurveyNoFights", true, null, "No random fights while survey is on", false, false, null);
            stitchGame = cat.CreateEntry("StitchGameOrientation", true, null, "Stitched maps turned to match the game's own maps (south, -Z, at the top); false = north (+Z) up", false, false, null);
            stitchMax = cat.CreateEntry("StitchMaxSide", 8192, null, "Longest side of a stitched map in pixels (larger maps are scaled down; up to 16384)", false, false, null);
        }

        // Called every frame outside photo mode.
        private void SurveyUpdate()
        {
            if (Pressed(surveyKey.Value) && !autoOn && !Shift() && !Ctrl())
            {
                surveyOn = !surveyOn;
                heroCell = long.MinValue;
                surveyQueue.Clear();
                surveyNote = surveyOn ? "survey on" : "";
                MelonLogger.Msg("MapCamera: survey " + (surveyOn ? "on" : "off"));
                if (surveyOn && surveyNoFights.Value) SurveyWorld.BlockFights();
                SurveyWorld.NoFights = surveyOn && surveyNoFights.Value;
                if (!surveyOn) SurveyWorld.ReleaseClock();
            }
            if (Pressed(stitchKey.Value))
            {
                // Shift + the stitch key: every place surveyed so far, one after another.
                if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
                {
                    stitchQueue.Clear();
                    string root = Path.Combine(outDir, "survey");
                    if (Directory.Exists(root))
                        foreach (string d in Directory.GetDirectories(root))
                            if (File.Exists(Path.Combine(d, "survey.txt"))) stitchQueue.Add(d);
                    MelonLogger.Msg("MapCamera: stitching all " + stitchQueue.Count + " surveyed places");
                }
                else StitchStart(null);
            }
            if (stitching == null && stitchQueue.Count > 0) { string d = stitchQueue[0]; stitchQueue.RemoveAt(0); StitchStart(d); }
            if (stitching != null) StitchStep();
            if (surveyOn && !autoOn) SurveyTick();
        }

        private void SurveyTick()
        {
            if (Time.unscaledTime < surveyNext) return;
            surveyNext = Time.unscaledTime + 0.2f;
            if (Time.timeScale == 0f || InBattle() || !Walking()) return;
            if (surveyDaylight.Value) SurveyWorld.HoldMidday();
            Camera main = MainCamera();
            if (main == null || Hero() == null) return;
            Vector3 heroAt;
            float feet, heroHeight;
            HeroBody(main, out heroAt, out feet, out heroHeight);

            string key = Place.Key();
            if (book == null || key != bookKey)
            {
                bookKey = key;
                book = SurveyBook.Open(outDir, Place.Now(outDir), heroHeight, surveyCell.Value, surveyPpu.Value, cutHeights.Value);
                heroCell = long.MinValue;
                surveyQueue.Clear();
            }
            int cx = Mathf.FloorToInt(heroAt.x / book.Cell), cz = Mathf.FloorToInt(heroAt.z / book.Cell);
            long here = SurveyBook.Id(cx, cz);
            if (here != heroCell)
            {
                heroCell = here;
                surveyQueue.Clear();
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int q = dx == 0 && dz == 0 ? 2 : 1;
                        SurveyCell have = book.Get(cx + dx, cz + dz);
                        if (have == null || have.Quality < q || (q == 2 && have.Light < book.DarkLimit()))
                            surveyQueue.Add(new SurveyWant { X = cx + dx, Z = cz + dz, Quality = q });
                    }
            }
            // One cell per tick, so the game never stalls for long; cells the hero has walked away from are dropped.
            while (surveyQueue.Count > 0)
            {
                SurveyWant want = surveyQueue[0];
                surveyQueue.RemoveAt(0);
                if (Mathf.Abs(want.X - cx) > 1 || Mathf.Abs(want.Z - cz) > 1) continue;
                SurveyShoot(main, want, feet, heroHeight);
                break;
            }
        }

        private void SurveyShoot(Camera main, SurveyWant want, float feet, float heroHeight)
        {
            float cell = book.Cell;
            int px = Mathf.Clamp(Mathf.RoundToInt(cell * book.Ppu), 64, 2048);
            float top = book.Cut ? feet + book.CutHeights * heroHeight : feet + 300f * heroHeight;
            float depth = book.Cut ? (book.CutHeights + 30f) * heroHeight : 600f * heroHeight;   // caves slope down; 8 heights left lower parts black (Dec 9)

            GameObject go = new GameObject("MapCameraSurvey");
            Camera cam = go.AddComponent<Camera>();
            cam.CopyFrom(main);
            cam.enabled = false;
            cam.orthographic = true;
            cam.orthographicSize = cell / 2f;
            cam.aspect = 1f;
            cam.rect = new Rect(0, 0, 1, 1);
            cam.layerCullDistances = new float[32];
            cam.useOcclusionCulling = false;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = depth + cam.nearClipPlane;
            go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            go.transform.position = new Vector3((want.X + 0.5f) * cell, top + cam.nearClipPlane, (want.Z + 0.5f) * cell);

            var hidden = new List<Renderer>();
            var lowDetail = new List<Renderer>();
            var sea = new List<Renderer>();
            byte[] mask = null, seaMask = null;
            var shadows = new List<Projector>();
            bool fog = RenderSettings.fog;
            float lodBias = QualitySettings.lodBias, shadowDistance = QualitySettings.shadowDistance;
            int maxLod = QualitySettings.maximumLODLevel;
            RenderTexture rt = new RenderTexture(px, px, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = Mathf.Clamp(antiAlias.Value, 1, 8);
            Texture2D read = new Texture2D(px, px, TextureFormat.RGBA32, false);
            RenderTexture previous = RenderTexture.active;
            byte[] pixels = new byte[px * px * 4];
            try
            {
                // Sky domes and the far backdrop plate (the sea stays: on the field it is real coastline).
                foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
                {
                    if (!r.enabled) continue;
                    string n = r.name.ToLowerInvariant();
                    if (n.StartsWith("back") || n.Contains("farthest") || n.Contains("sky")) { r.enabled = false; hidden.Add(r); continue; }
                    if (IsLowDetail(r)) lowDetail.Add(r);
                    else if (IsSea(r)) sea.Add(r);
                }
                if (hideCharacters.Value)
                {
                    HideCharacters(hidden);
                    foreach (Projector p in UnityEngine.Object.FindObjectsOfType<Projector>())
                        if (p.enabled) { p.enabled = false; shadows.Add(p); }
                }
                RenderSettings.fog = false;
                QualitySettings.lodBias = 100f;
                QualitySettings.maximumLODLevel = 0;
                QualitySettings.shadowDistance = Mathf.Max(shadowDistance, depth * 2f);
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                read.ReadPixels(new Rect(0, 0, px, px), 0, 0);
                read.Apply();
                byte[] raw = read.GetRawTextureData();
                for (int row = 0; row < px; row++)
                    Buffer.BlockCopy(raw, (px - 1 - row) * px * 4, pixels, row * px * 4, px * 4);

                // 0.6.0: the same shot again without the game's low-detail world model (Map/world01/w01..., the plain stand-in
                // ground and rock the developers put where nobody was meant to look). Every pixel that changes is low-detail
                // ground; that becomes the cell's mask (white = low detail), so the fill tool knows exactly what to paint over.
                mask = new byte[px * px * 4];
                if (lowDetail.Count > 0)
                {
                    foreach (Renderer r in lowDetail) r.enabled = false;
                    try
                    {
                        cam.Render();
                        RenderTexture.active = rt;
                        read.ReadPixels(new Rect(0, 0, px, px), 0, 0);
                        read.Apply();
                    }
                    finally { foreach (Renderer r in lowDetail) if (r != null) r.enabled = true; }
                    byte[] raw2 = read.GetRawTextureData();
                    for (int row = 0; row < px; row++)
                    {
                        int src = (px - 1 - row) * px * 4, dst = row * px * 4;
                        for (int i = 0; i < px * 4; i += 4)
                        {
                            int d = Math.Abs(raw2[src + i] - pixels[dst + i]) + Math.Abs(raw2[src + i + 1] - pixels[dst + i + 1]) + Math.Abs(raw2[src + i + 2] - pixels[dst + i + 2]);
                            byte v = d > 30 ? (byte)255 : (byte)0;
                            mask[dst + i] = v; mask[dst + i + 1] = v; mask[dst + i + 2] = v;
                        }
                    }
                }
                for (int i = 3; i < mask.Length; i += 4) mask[i] = 255;

                // 0.6.3: and once more without the sea. All the shots of a cell are taken in the same frame, so the waves stand still
                // between them and every pixel that changes is sea (white in the cell's sea mask). The background is pink for this
                // one, so sea over nothing counts too; so does empty space, which should be see-through as well.
                seaMask = new byte[px * px * 4];
                if (sea.Count > 0)
                {
                    foreach (Renderer r in sea) r.enabled = false;
                    try
                    {
                        cam.backgroundColor = Color.magenta;
                        cam.Render();
                        RenderTexture.active = rt;
                        read.ReadPixels(new Rect(0, 0, px, px), 0, 0);
                        read.Apply();
                    }
                    finally
                    {
                        cam.backgroundColor = Color.black;
                        foreach (Renderer r in sea) if (r != null) r.enabled = true;
                    }
                    byte[] raw3 = read.GetRawTextureData();
                    for (int row = 0; row < px; row++)
                    {
                        int src = (px - 1 - row) * px * 4, dst = row * px * 4;
                        for (int i = 0; i < px * 4; i += 4)
                        {
                            int d = Math.Abs(raw3[src + i] - pixels[dst + i]) + Math.Abs(raw3[src + i + 1] - pixels[dst + i + 1]) + Math.Abs(raw3[src + i + 2] - pixels[dst + i + 2]);
                            if (d > 12) { seaMask[dst + i] = 255; seaMask[dst + i + 1] = 255; seaMask[dst + i + 2] = 255; }
                        }
                    }
                }
                for (int i = 3; i < seaMask.Length; i += 4) seaMask[i] = 255;
                if (!seaLogged)
                {
                    seaLogged = true;
                    string names = "";
                    foreach (Renderer r in sea) names += (names.Length > 0 ? ", " : "") + r.name;
                    MelonLogger.Msg("MapCamera: sea mask: " + (sea.Count > 0 ? sea.Count + " sea piece(s) here: " + names : "no sea piece here"));
                }
            }
            finally
            {
                foreach (Renderer r in hidden) if (r != null) r.enabled = true;
                foreach (Projector p in shadows) if (p != null) p.enabled = true;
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

            // Brightness of what is there: rooms fill only part of a cell and the rest is black, so black is left out of the mean.
            long sum = 0;
            int count = 0, lit = 0;
            for (int i = 0; i < pixels.Length; i += 4 * 7)
            {
                int lum = pixels[i] * 3 + pixels[i + 1] * 6 + pixels[i + 2];
                count++;
                if (lum > 80) { sum += lum; lit++; }
            }
            for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            float light = lit > 0 ? sum / (lit * 2550f) : 0f;
            SurveyCell have = book.Get(want.X, want.Z);
            // Nothing there (a fade to black, empty space beside a room), or no better than the shot already kept.
            if (count == 0 || lit < count / 100 + 1) return;
            string maskFile = book.MaskFile(want.X, want.Z), seaFile = book.SeaFile(want.X, want.Z);
            if (have != null && have.Quality >= want.Quality && light <= have.Light * 1.05f)
            {
                // The kept photo stays; only give it a mask if it has none yet (the ground is the same from here).
                if (mask != null && !File.Exists(maskFile)) WriteLater(maskFile, mask, px);
                if (seaMask != null && !File.Exists(seaFile)) WriteLater(seaFile, seaMask, px);
                return;
            }

            string file = book.CellFile(want.X, want.Z);
            if (mask != null) WriteLater(maskFile, mask, px);
            if (seaMask != null) WriteLater(seaFile, seaMask, px);
            book.Put(new SurveyCell { X = want.X, Z = want.Z, Quality = want.Quality, Light = light });
            book.SaveIndex();
            surveyNote = string.Format("survey: {0} cells in {1}", book.Count, book.Folder);
            System.Threading.Interlocked.Increment(ref surveyWriting);
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try { PngWriter.Write(file, pixels, px, px); }
                catch (Exception e) { MelonLogger.Error("MapCamera: survey cell not saved: " + e.Message); }
                finally { System.Threading.Interlocked.Decrement(ref surveyWriting); }
            });
        }

        // The game's low-detail world model: children of Map/world01 (w01a02-m, w01a03-m, ...), not the sea.
        internal static bool IsLowDetail(Renderer r)
        {
            Transform p = r.transform.parent;
            if (p == null || !p.name.StartsWith("world")) return false;
            return !r.name.ToLowerInvariant().StartsWith("sea");
        }

        // The game's sea plate: Map/world01/sea1 on the field.
        internal static bool IsSea(Renderer r)
        {
            Transform p = r.transform.parent;
            return p != null && p.name.StartsWith("world") && r.name.ToLowerInvariant().StartsWith("sea");
        }
        private bool seaLogged;

        private void WriteLater(string file, byte[] rgba, int px)
        {
            System.Threading.Interlocked.Increment(ref surveyWriting);
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try { PngWriter.Write(file, rgba, px, px); }
                catch (Exception e) { MelonLogger.Error("MapCamera: survey mask not saved: " + e.Message); }
                finally { System.Threading.Interlocked.Decrement(ref surveyWriting); }
            });
        }

        private static bool InBattle()
        {
            foreach (Camera c in Camera.allCameras) if (c.name == "a battle") return true;
            return false;
        }

        // The game's own "walking around freely" test (no cutscene, no event camera).
        private static bool Walking()
        {
            try
            {
                Type main = Game.Find("dq_main");
                if (main == null) return true;
                object walking = Game.Invoke(null, main, "IsWalkLoop");
                return walking == null || (bool)walking;
            }
            catch (Exception) { return true; }
        }

        // ---- Stitch: every cell of the current place into one picture, a few cells per frame ----

        private class Stitching
        {
            public SurveyBook Book;
            public List<SurveyCell> Cells;
            public int Next, MinX, MaxX, MinZ, MaxZ, Width, Height, CellPx;
            public float Scale;
            public byte[] Canvas, MaskCanvas;
            public int Masks, SeaMasks;
            public byte[] SeaCanvas;   // one byte per pixel: how much of it is sea
            public bool Turn;
            public Texture2D Load;
        }

        private void StitchStart(string dir)
        {
            if (stitching != null) return;
            SurveyBook b = book;
            if (dir != null) b = SurveyBook.OpenDir(dir);
            else if (b == null || Place.Key() != bookKey)
            {
                Camera main = MainCamera();
                float h = 1f;
                if (main != null) { Vector3 at; float feet; HeroBody(main, out at, out feet, out h); }
                b = SurveyBook.Open(outDir, Place.Now(outDir), h, surveyCell.Value, surveyPpu.Value, cutHeights.Value);
            }
            if (b.Count == 0) { surveyNote = "nothing surveyed here yet (" + surveyKey.Value + " starts a survey)"; MelonLogger.Msg("MapCamera: " + surveyNote); return; }
            // A cell with no other cell within two cells of it is a stray (taken mid-warp, for one); on Dec 6 one far-off sea cell
            // made the field picture twice as big as it needed to be. Strays are left out and named in the log.
            List<SurveyCell> all = b.All(), kept = new List<SurveyCell>();
            foreach (SurveyCell c in all)
            {
                bool near = false;
                foreach (SurveyCell o in all) if (o != c && Math.Abs(o.X - c.X) <= 2 && Math.Abs(o.Z - c.Z) <= 2) { near = true; break; }
                if (near || all.Count < 3) kept.Add(c);
                else MelonLogger.Msg("MapCamera: left out stray cell " + c.X + "," + c.Z + " of " + b.Folder + " (nothing near it)");
            }
            if (kept.Count == 0) kept = all;
            var s = new Stitching { Book = b, Cells = kept };
            int minX = int.MaxValue, maxX = int.MinValue, minZ = int.MaxValue, maxZ = int.MinValue;
            foreach (SurveyCell c in s.Cells) { minX = Math.Min(minX, c.X); maxX = Math.Max(maxX, c.X); minZ = Math.Min(minZ, c.Z); maxZ = Math.Max(maxZ, c.Z); }
            s.CellPx = Mathf.Clamp(Mathf.RoundToInt(b.Cell * b.Ppu), 64, 2048);
            int fullW = (maxX - minX + 1) * s.CellPx, fullH = (maxZ - minZ + 1) * s.CellPx;
            s.Scale = Mathf.Min(1f, Mathf.Clamp(stitchMax.Value, 512, 16384) / (float)Math.Max(fullW, fullH));
            s.Width = Mathf.Max(1, Mathf.RoundToInt(fullW * s.Scale));
            s.Height = Mathf.Max(1, Mathf.RoundToInt(fullH * s.Scale));
            s.MinX = minX; s.MaxX = maxX; s.MinZ = minZ; s.MaxZ = maxZ; s.Turn = stitchGame.Value;
            s.Canvas = new byte[(long)s.Width * s.Height * 4];
            s.MaskCanvas = new byte[(long)s.Width * s.Height * 4];
            s.SeaCanvas = new byte[(long)s.Width * s.Height];
            s.Load = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            stitching = s;
            MelonLogger.Msg(string.Format("MapCamera: stitching {0} cells of {1} into {2}x{3} ({4:0.###} px per unit)", s.Cells.Count, b.Folder, s.Width, s.Height, b.Ppu * s.Scale));
        }

        private void StitchStep()
        {
            Stitching s = stitching;
            for (int n = 0; n < 4 && s.Next < s.Cells.Count; n++, s.Next++)
            {
                SurveyCell c = s.Cells[s.Next];
                string file = s.Book.CellFile(c.X, c.Z);
                if (!File.Exists(file) || !ImageConversion.LoadImage(s.Load, File.ReadAllBytes(file))) continue;
                StitchPaste(s, c, s.Load.GetPixels32(), s.Load.width, s.Load.height, s.Canvas, 4);
                string mf = s.Book.MaskFile(c.X, c.Z);
                if (File.Exists(mf) && ImageConversion.LoadImage(s.Load, File.ReadAllBytes(mf)))
                {
                    StitchPaste(s, c, s.Load.GetPixels32(), s.Load.width, s.Load.height, s.MaskCanvas, 4);
                    s.Masks++;
                }
                string sf = s.Book.SeaFile(c.X, c.Z);
                if (File.Exists(sf) && ImageConversion.LoadImage(s.Load, File.ReadAllBytes(sf)))
                {
                    StitchPaste(s, c, s.Load.GetPixels32(), s.Load.width, s.Load.height, s.SeaCanvas, 1);
                    s.SeaMasks++;
                }
            }
            surveyNote = string.Format("stitching {0}/{1} cells...", s.Next, s.Cells.Count);
            if (s.Next < s.Cells.Count) return;
            StitchSave(s);
        }

        private static void StitchPaste(Stitching s, SurveyCell c, Color32[] src, int sw, int sh, byte[] canvas, int channels)
        {
            {
                // Where this cell lands in the picture (north up); edges rounded the same way for neighbours so no seams open.
                // 0.6.1: turned 180 degrees (cloudhaacker: the game's maps have Farebury at the top) when Turn is on.
                int gx = s.Turn ? s.MaxX - c.X : c.X - s.MinX, gy = s.Turn ? c.Z - s.MinZ : s.MaxZ - c.Z;
                int x0 = Mathf.RoundToInt(gx * s.CellPx * s.Scale), x1 = Mathf.RoundToInt((gx + 1) * s.CellPx * s.Scale);
                int y0 = Mathf.RoundToInt(gy * s.CellPx * s.Scale), y1 = Mathf.RoundToInt((gy + 1) * s.CellPx * s.Scale);
                int ow = x1 - x0, oh = y1 - y0;
                if (ow <= 0 || oh <= 0) return;
                for (int oy = 0; oy < oh; oy++)
                {
                    // Source rows covered by this output row (image rows run top down, Texture2D rows bottom up).
                    int r0 = oy * sh / oh, r1 = Math.Max(r0 + 1, (oy + 1) * sh / oh);
                    for (int ox = 0; ox < ow; ox++)
                    {
                        int c0 = ox * sw / ow, c1 = Math.Max(c0 + 1, (ox + 1) * sw / ow);
                        int r = 0, g = 0, b = 0, k = 0;
                        for (int sy = r0; sy < r1; sy++)
                        {
                            int baseIndex = s.Turn ? sy * sw : (sh - 1 - sy) * sw;
                            for (int sx = c0; sx < c1; sx++) { Color32 p = src[baseIndex + (s.Turn ? sw - 1 - sx : sx)]; r += p.r; g += p.g; b += p.b; k++; }
                        }
                        long at = ((long)(y0 + oy) * s.Width + x0 + ox) * channels;
                        if (channels == 1) { canvas[at] = (byte)(r / k); continue; }
                        canvas[at] = (byte)(r / k); canvas[at + 1] = (byte)(g / k); canvas[at + 2] = (byte)(b / k); canvas[at + 3] = 255;
                    }
                }
            }
        }

        private void StitchSave(Stitching s)
        {
            stitching = null;
            UnityEngine.Object.Destroy(s.Load);
            SurveyBook bk = s.Book;
            string name = Safe(bk.Folder) + "_stitched_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + s.Width + "x" + s.Height + ".png";
            string file2 = Path.Combine(bk.Dir, name);
            float ppu = bk.Ppu * s.Scale;
            File.WriteAllText(Path.ChangeExtension(file2, ".txt"), s.Turn
                ? string.Format(CultureInfo.InvariantCulture,
                    "stitched survey of {0}: {1} cells of {2:0.###} units, picture {3}x{4}, {5:0.####} px per unit, turned like the game's maps (south, -Z, up)\r\n" +
                    "left edge at x = {6:0.###}, top edge at z = {7:0.###}; world x = left - px / ppu, world z = top + py / ppu\r\n" +
                    "empty (transparent) where nothing was surveyed\r\n",
                    bk.Folder, s.Cells.Count, bk.Cell, s.Width, s.Height, ppu, (s.MaxX + 1) * bk.Cell, s.MinZ * bk.Cell)
                : string.Format(CultureInfo.InvariantCulture,
                    "stitched survey of {0}: {1} cells of {2:0.###} units, picture {3}x{4}, {5:0.####} px per unit, north (+Z) up\r\n" +
                    "left edge at x = {6:0.###}, top edge at z = {7:0.###}; world x = left + px / ppu, world z = top - py / ppu\r\n" +
                    "empty (transparent) where nothing was surveyed\r\n",
                    bk.Folder, s.Cells.Count, bk.Cell, s.Width, s.Height, ppu, s.MinX * bk.Cell, (s.MaxZ + 1) * bk.Cell));
            byte[] canvas = s.Canvas, maskCanvas = s.MaskCanvas, seaCanvas = s.SeaCanvas;
            int seaMasks = s.SeaMasks, masks = s.Masks, cellCount = s.Cells.Count;
            int w = s.Width, h = s.Height;
            surveyNote = "saving " + name;
            System.Threading.Interlocked.Increment(ref surveyWriting);
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    PngWriter.Write(file2, canvas, w, h);
                    if (masks > 0)
                    {
                        string mfile = Path.Combine(Path.GetDirectoryName(file2), Path.GetFileNameWithoutExtension(file2) + "_lowdetail.png");
                        PngWriter.Write(mfile, maskCanvas, w, h);
                        MelonLogger.Msg("MapCamera: saved " + Path.GetFileName(mfile) + " (white = the game's low-detail stand-in ground; " + masks + " of " + cellCount + " cells have a mask)");
                    }
                    if (seaMasks > 0)
                    {
                        // The same picture with the sea see-through, so the game's own moving sea can show there.
                        for (long i = 0; i < seaCanvas.LongLength; i++)
                            if (canvas[i * 4 + 3] != 0) canvas[i * 4 + 3] = (byte)(255 - seaCanvas[i]);
                        string lfile = Path.Combine(Path.GetDirectoryName(file2), Path.GetFileNameWithoutExtension(file2) + "_land.png");
                        PngWriter.Write(lfile, canvas, w, h);
                        MelonLogger.Msg("MapCamera: saved " + Path.GetFileName(lfile) + " (land only, the sea is see-through; " + seaMasks + " of " + cellCount + " cells have a sea mask)");
                    }
                    MelonLogger.Msg("MapCamera: saved " + name + " (" + (new FileInfo(file2).Length / 1024) + " KB)");
                    surveyNote = "saved " + name;
                }
                catch (Exception e) { MelonLogger.Error("MapCamera: stitched map not saved: " + e.Message); surveyNote = "stitch failed, see the log"; }
                finally { System.Threading.Interlocked.Decrement(ref surveyWriting); }
            });
        }

        private void SurveyGUI()
        {
            if (!surveyOn && !autoOn && !blockOn && Time.unscaledTime > autoDoneUntil && stitching == null && surveyWriting == 0 && (DateTime.UtcNow - surveyNoteAt).TotalSeconds > 6) return;
            string text = surveyNote.Length > 0 ? surveyNote : "survey on";
            if (surveyOn && !autoOn && !text.StartsWith("survey") && !text.StartsWith("auto")) text = "survey on  |  " + text;
            float lineH = hudStyle.fontSize * 1.5f;
            float w = hudStyle.fontSize * 0.55f * text.Length + 24f;
            GUI.color = new Color(0f, 0f, 0f, 0.5f);
            GUI.DrawTexture(new Rect(8, 8, w, lineH + 8), Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(new Rect(16, 12, w, lineH), text, hudStyle);
        }
    }

    internal class SurveyWant
    {
        public int X, Z, Quality;
    }

    internal class SurveyCell
    {
        public int X, Z, Quality;   // Quality 2: taken standing in it; 1: taken from next door
        public float Light;         // mean brightness 0..1
    }

    // One place's survey: its grid and the cells kept so far, read from and written to survey.txt.
    internal class SurveyBook
    {
        public string Dir, Folder;
        public float Cell, Ppu, CutHeights;
        public bool Cut;
        private readonly Dictionary<long, SurveyCell> cells = new Dictionary<long, SurveyCell>();
        private float darkLimit = -1f;

        public static long Id(int x, int z) { return ((long)x << 32) ^ (uint)z; }
        public int Count { get { return cells.Count; } }
        public SurveyCell Get(int x, int z) { SurveyCell c; return cells.TryGetValue(Id(x, z), out c) ? c : null; }
        public void Put(SurveyCell c) { cells[Id(c.X, c.Z)] = c; darkLimit = -1f; }
        public List<SurveyCell> All() { return new List<SurveyCell>(cells.Values); }
        public string CellFile(int x, int z) { return Path.Combine(Path.Combine(Dir, "cells"), "c_" + x + "_" + z + ".png"); }
        public string MaskFile(int x, int z) { return Path.Combine(Path.Combine(Dir, "cells"), "m_" + x + "_" + z + ".png"); }
        public string SeaFile(int x, int z) { return Path.Combine(Path.Combine(Dir, "cells"), "s_" + x + "_" + z + ".png"); }

        // Cells much darker than this place's usual light were taken at night or in a fade.
        public float DarkLimit()
        {
            if (darkLimit >= 0f) return darkLimit;
            var lights = new List<float>();
            foreach (SurveyCell c in cells.Values) lights.Add(c.Light);
            lights.Sort();
            darkLimit = lights.Count < 5 ? 0f : lights[lights.Count / 2] * 0.75f;
            return darkLimit;
        }

        // A place's survey from its folder alone (for stitching places you are not in).
        public static SurveyBook OpenDir(string dir)
        {
            var b = new SurveyBook();
            b.Dir = dir;
            b.Folder = Path.GetFileName(dir);
            b.Cell = 69f; b.Ppu = 12f;
            b.Read(Path.Combine(dir, "survey.txt"));
            return b;
        }

        public static SurveyBook Open(string outDir, Place place, float heroHeight, float cellHeights, float ppu, float cutHeights)
        {
            var b = new SurveyBook();
            b.Folder = place.Folder;
            b.Dir = Path.Combine(Path.Combine(outDir, "survey"), MapCameraMod.Safe(place.Folder));
            Directory.CreateDirectory(Path.Combine(b.Dir, "cells"));
            // Towns and the field are seen with their roofs and trees; rooms and dungeons are cut above the hero's head.
            b.Cut = place.Interior.Length > 0 || place.MapName.StartsWith("d");
            b.CutHeights = cutHeights;
            b.Cell = Mathf.Max(4f, Mathf.Round(Mathf.Max(1f, cellHeights) * heroHeight));
            b.Ppu = Mathf.Clamp(ppu, 1f, 64f);
            b.Read(Path.Combine(b.Dir, "survey.txt"));
            MelonLogger.Msg(string.Format(CultureInfo.InvariantCulture, "MapCamera: survey of {0}: {1} cells kept, cell {2} units at {3} px per unit{4}",
                b.Folder, b.Count, b.Cell, b.Ppu, b.Cut ? ", cut above the hero" : ""));
            return b;
        }

        private void Read(string index)
        {
            if (File.Exists(index))
            {
                foreach (string line in File.ReadAllLines(index))
                {
                    string[] f = line.Split(' ');
                    try
                    {
                        if (f.Length >= 7 && f[0] == "grid")
                        {
                            Cell = float.Parse(f[2], CultureInfo.InvariantCulture);
                            Ppu = float.Parse(f[4], CultureInfo.InvariantCulture);
                            Cut = f[6] == "1";
                            if (f.Length >= 9) CutHeights = float.Parse(f[8], CultureInfo.InvariantCulture);
                        }
                        else if (f.Length >= 5 && f[0] == "c" && File.Exists(CellFile(int.Parse(f[1]), int.Parse(f[2]))))
                            Put(new SurveyCell { X = int.Parse(f[1]), Z = int.Parse(f[2]), Quality = int.Parse(f[3]), Light = float.Parse(f[4], CultureInfo.InvariantCulture) });
                    }
                    catch (Exception) { }
                }
            }
        }

        public void SaveIndex()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("# MapCamera survey of ").Append(Folder).Append(". Cell X covers world x from X*cell to (X+1)*cell, the same for Z.\r\n");
            sb.Append("# Lines: c X Z quality(2 = taken standing in it, 1 = from next door) brightness. Delete a line (or its picture) to retake it.\r\n");
            sb.Append(string.Format(CultureInfo.InvariantCulture, "grid cell {0} ppu {1} cut {2} heights {3}\r\n", Cell, Ppu, Cut ? 1 : 0, CutHeights));
            foreach (SurveyCell c in cells.Values)
                sb.Append(string.Format(CultureInfo.InvariantCulture, "c {0} {1} {2} {3:0.####}\r\n", c.X, c.Z, c.Quality, c.Light));
            File.WriteAllText(Path.Combine(Dir, "survey.txt"), sb.ToString());
        }
    }
}
