using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using MelonLoader;
using UnityEngine;

namespace MapCamera
{
    // 0.7.0, F3: can each player's own game make the field picture by itself, without walking the hero through every cell?
    //
    // The game loads the field in blocks of 200 units, each its own file, and everything that decides which blocks are loaded asks
    // dq_fieldmap.GetNearFieldAreaMapCord for a list of block numbers near the hero. While the test runs, the block we want (and the
    // next two, so they load while this one is photographed) take the last places of that list: the game loads, lights and draws
    // them itself wherever the hero stands, and unloads them once they are off the list. Two of its checks are answered for it
    // meanwhile: "is this block in the game camera's view" (yes) and "how far is this piece" (never farther than 50 units, so
    // every tree is drawn in its near version). Each block is photographed straight down, sea left out, and pasted into one
    // picture turned like the game's maps, at the survey stitch's scale. The hero never moves.
    //
    // 0.7.1, after the first run (58 blocks in 10 s; every block that showed matched the survey, but the east was missing):
    // - dq_fieldmap.FieldMapAutoOnOff switches off blocks more than 300 units behind the game camera. Its switch
    //   (FieldMapAutoOnOffFlag) is held off while the test runs and put back after.
    // - Ground reaches a little past its own block, so a square is photographed only when the blocks round it are up too.
    // - Every square of the grid is photographed, also those with no block of their own (mountains, coast from next door).
    // - Two renders, on black and on white, give true see-through edges.
    // 0.7.2: a third render with the sea shown tells where the sea lies over the picture; those spots are left empty. (0.7.1
    // stopped the camera just above sea level, which also cut off the beach in the southeast, which lies right at that height.)
    //
    // The log gives the numbers that decide whether players can have this: seconds in all, per square, and the worst frame.
    public partial class MapCameraMod
    {
        private MelonPreferences_Entry<string> blockKey;
        private bool blockOn;
        private readonly List<int> blockList = new List<int>();       // squares, in the order they are photographed
        private readonly List<int> blockAll = new List<int>();        // squares that have a block of their own
        private readonly List<int> blockDark = new List<int>(), blockGone = new List<int>();       // blocks that would not load
        private int blockAt, blockFailed, blockFailRow, blockShots, blockMinX, blockMinZ, blockCols, blockRows, blockMissing, blockFrames, blockShotFrame;
        private string blockPlace;
        private float blockTurn;
        private readonly Dictionary<int, float> blockAsked = new Dictionary<int, float>(), blockBuilt = new Dictionary<int, float>();
        private readonly Dictionary<int, int> blockBuiltFrame = new Dictionary<int, int>();
        private double blockPhotoMs, blockPhotoWorst, blockLoadSum;
        private int blockLoads;
        private float blockWorstFrame, blockFrameSum;
        private readonly Stopwatch blockClock = new Stopwatch();
        private byte[] blockCanvas;
        private const int BlockPx = 480;          // per block of 200 units: 2.4 px per unit, like the 8192 stitch
        private const float BlockSize = 200f;

        private void BlockPrefs(MelonPreferences_Category cat)
        {
            blockKey = cat.CreateEntry("BlockTestKey", "F3", null, "Block test on the field: the game loads and photographs every block by itself while you stand still", false, false, null);
        }

        private void BlockUpdate()
        {
            if (Pressed(blockKey.Value))
            {
                if (blockOn) BlockStop("stopped");
                else if (!autoOn && !surveyOn && stitching == null) BlockStart();
                return;
            }
            if (!blockOn) return;
            try { BlockStep(); }
            catch (Exception e) { MelonLogger.Error("MapCamera: block test: " + (e.InnerException ?? e)); BlockStop("stopped by an error"); }
        }

        private void BlockStart()
        {
            Camera main = MainCamera();
            if (main == null || Hero() == null || Time.timeScale == 0f || InBattle() || !Walking() || !Place.Key().StartsWith("27|"))
            {
                MelonLogger.Msg("MapCamera: block test only starts on the field, while you can walk");
                surveyNote = "block test: only on the field, while you can walk";
                return;
            }
            string why = BlockWorld.Prepare();
            if (why != null) { MelonLogger.Msg("MapCamera: block test can't run: " + why); surveyNote = "block test can't run: " + why; return; }
            List<int> all = BlockWorld.AllBlocks();
            if (all.Count == 0) { MelonLogger.Msg("MapCamera: block test: the game's block table is empty"); return; }
            int maxX = int.MinValue, maxZ = int.MinValue;
            blockMinX = blockMinZ = int.MaxValue;
            foreach (int c in all)
            {
                int x = c % 100, z = c / 100 - 1;
                blockMinX = Math.Min(blockMinX, x); maxX = Math.Max(maxX, x);
                blockMinZ = Math.Min(blockMinZ, z); maxZ = Math.Max(maxZ, z);
            }
            blockCols = maxX - blockMinX + 1; blockRows = maxZ - blockMinZ + 1;
            if ((long)blockCols * blockRows > 400) { MelonLogger.Msg("MapCamera: block test: " + blockCols + "x" + blockRows + " blocks is more than one picture can hold"); return; }
            // Row by row, there and back, so the next square is always next door.
            blockList.Clear(); blockAll.Clear(); blockAll.AddRange(all); blockGone.Clear(); blockDark.Clear();
            for (int z = 0; z < blockRows; z++)
                for (int i = 0; i < blockCols; i++)
                    blockList.Add((blockMinZ + z + 1) * 100 + blockMinX + ((z & 1) == 0 ? i : blockCols - 1 - i));
            blockCanvas = new byte[(long)blockCols * BlockPx * blockRows * BlockPx * 4];
            blockAt = blockFailed = blockFailRow = blockShots = blockMissing = blockFrames = blockShotFrame = 0;
            blockPhotoMs = blockPhotoWorst = blockLoadSum = 0; blockLoads = 0; blockWorstFrame = blockFrameSum = 0f;
            blockAsked.Clear(); blockBuilt.Clear(); blockBuiltFrame.Clear(); blockTurn = Time.unscaledTime;
            blockPlace = Place.Key();
            if (surveyNoFights.Value) SurveyWorld.BlockFights();
            SurveyWorld.NoFights = true;
            BlockWorld.On = true;
            blockOn = true;
            BlockWant();
            blockClock.Reset(); blockClock.Start();
            MelonLogger.Msg(string.Format(CultureInfo.InvariantCulture, "MapCamera: block test started: {0} blocks, {5} squares ({1} across, {2} down), the game keeps {3} at a time; stand still. {4} stops.",
                all.Count, blockCols, blockRows, BlockWorld.Slots(), blockKey.Value, blockList.Count));
        }

        // The blocks of a square and the eight round it.
        private List<int> BlockRound(int cord)
        {
            var list = new List<int>();
            if (blockAll.Contains(cord) && !blockGone.Contains(cord)) list.Add(cord);
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int c = cord + dz * 100 + dx;
                    if (c != cord && blockAll.Contains(c) && !blockGone.Contains(c)) list.Add(c);
                }
            return list;
        }

        private void BlockWant()
        {
            BlockWorld.Want.Clear();
            int most = Math.Max(9, BlockWorld.Slots() - 10);
            for (int i = blockAt; i < blockList.Count; i++)
                foreach (int c in BlockRound(blockList[i]))
                {
                    if (BlockWorld.Want.Contains(c)) continue;
                    if (BlockWorld.Want.Count >= most) return;
                    BlockWorld.Want.Add(c);
                    if (!blockAsked.ContainsKey(c)) blockAsked[c] = Time.unscaledTime;
                }
        }

        private void BlockStep()
        {
            if (Place.Key() != blockPlace) { BlockStop("stopped, the map changed"); return; }
            if (InBattle()) { BlockStop("stopped, a fight started"); return; }
            if (Time.timeScale == 0f) return;
            if (surveyDaylight.Value) SurveyWorld.HoldMidday();
            BlockWorld.KeepAllOn();
            blockFrames++;
            blockFrameSum += Time.unscaledDeltaTime;
            if (blockFrames > 2) blockWorstFrame = Mathf.Max(blockWorstFrame, Time.unscaledDeltaTime);
            if (blockAt >= blockList.Count) { BlockStop("DONE"); return; }

            int cord = blockList[blockAt];
            float now = Time.unscaledTime;
            Transform root;
            foreach (int c in blockAll)
            {
                bool up = BlockWorld.Built(c, out root);
                if (!up) { blockBuilt.Remove(c); blockBuiltFrame.Remove(c); }
                else if (!blockBuilt.ContainsKey(c))
                {
                    blockBuilt[c] = now; blockBuiltFrame[c] = blockFrames;
                    float asked;
                    if (blockAsked.TryGetValue(c, out asked) && asked >= 0f) { blockLoadSum += now - asked; blockLoads++; blockAsked[c] = -1f; }
                }
            }
            if (blockFrames - blockShotFrame < 3) return;            // a photo every third frame at most, so the game stays smooth
            int own = 0, ownOff = 0;
            foreach (int c in BlockRound(cord))
            {
                if (!blockBuilt.ContainsKey(c))
                {
                    if (now - blockTurn > 15f)
                    {
                        blockFailed++; blockFailRow++; blockGone.Add(c);
                        MelonLogger.Msg("MapCamera: block test: block " + BlockWorld.Name(c) + " did not load in 15 s; left out (" + BlockWorld.State(c) + ")");
                        if (blockFailRow >= 3) { BlockStop("stopped, three blocks in a row did not load"); return; }
                        blockTurn = now;
                        BlockWant();
                    }
                    return;
                }
                // The game fades a new block's pieces in over about a third of a second.
                float age = now - blockBuilt[c];
                if (age < 0.45f || blockFrames - blockBuiltFrame[c] < 20) return;
                BlockWorld.Built(c, out root);
                int on, off;
                BlockCount(root, out on, out off);
                if (on == 0 && off > 0 && !blockDark.Contains(c))             // loaded, but still switched off
                {
                    if (now - blockTurn < 2f) return;
                    blockDark.Add(c);                                         // waited once; not again for its neighbours
                }
                if (c == cord) { own = on; ownOff = off; }
            }
            var w = Stopwatch.StartNew();
            BlockShoot(cord);
            double ms = w.Elapsed.TotalMilliseconds;
            blockPhotoMs += ms; blockPhotoWorst = Math.Max(blockPhotoWorst, ms);
            blockShots++; blockFailRow = 0; blockShotFrame = blockFrames;
            if (own == 0 && ownOff > 0)
            {
                blockMissing++;
                MelonLogger.Msg("MapCamera: block test: " + BlockWorld.Name(cord) + " was loaded but all its " + ownOff + " pieces were off");
            }
            BlockNext();
            surveyNote = string.Format("block test: {0} of {1} squares, stand still ({2} stops)", blockAt, blockList.Count, blockKey.Value);
        }

        private void BlockNext()
        {
            blockAt++;
            blockTurn = Time.unscaledTime;
            BlockWant();
        }

        private static void BlockCount(Transform root, out int on, out int off)
        {
            on = off = 0;
            if (root == null) return;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                if (r.enabled && r.gameObject.activeInHierarchy) on++; else off++;
        }

        private void BlockShoot(int cord)
        {
            Camera main = MainCamera();
            if (main == null) return;
            const int Over = 2;                 // photographed at twice the size, then averaged down
            int px = BlockPx * Over;
            int x = cord % 100, z = cord / 100 - 1;
            var go = new GameObject("MapCameraBlock");
            Camera cam = go.AddComponent<Camera>();
            cam.CopyFrom(main);
            cam.enabled = false;
            cam.orthographic = true;
            cam.orthographicSize = BlockSize / 2f;
            cam.aspect = 1f;
            cam.rect = new Rect(0, 0, 1, 1);
            cam.layerCullDistances = new float[32];
            cam.useOcclusionCulling = false;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 2000f;
            go.transform.rotation = Quaternion.Euler(90f, 180f, 0f);        // like the game's maps: -Z up, -X right
            go.transform.position = new Vector3(2800f - 200f * x, 1000f, 200f * z - 2000f);
            var hidden = new List<Renderer>();
            var shadows = new List<Projector>();
            bool fog = RenderSettings.fog;
            RenderTexture previous = RenderTexture.active;
            RenderTexture rt = RenderTexture.GetTemporary(px, px, 24, RenderTextureFormat.ARGB32);
            var read = new Texture2D(px, px, TextureFormat.RGBA32, false);
            byte[] black = null, white = null, withSea = null;
            var sea = new List<Renderer>();
            try
            {
                foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
                {
                    if (!r.enabled) continue;
                    string n = r.name.ToLowerInvariant();
                    if (n.StartsWith("back") || n.Contains("farthest") || n.Contains("sky") || n.StartsWith("maphaacks") || IsSea(r)) { r.enabled = false; hidden.Add(r); if (IsSea(r)) sea.Add(r); }
                }
                HideCharacters(hidden);
                foreach (Projector p in UnityEngine.Object.FindObjectsOfType<Projector>()) if (p.enabled) { p.enabled = false; shadows.Add(p); }
                RenderSettings.fog = false;
                cam.targetTexture = rt;
                for (int pass = 0; pass < 3; pass++)
                {
                    if (pass == 2) foreach (Renderer r in sea) r.enabled = true;
                    cam.backgroundColor = pass == 1 ? Color.white : Color.black;
                    cam.Render();
                    RenderTexture.active = rt;
                    read.ReadPixels(new Rect(0, 0, px, px), 0, 0);
                    byte[] shot = read.GetRawTextureData();
                    if (pass == 0) black = shot; else if (pass == 1) white = shot; else withSea = shot;
                }
                long line = (long)blockCols * BlockPx * 4;
                long at0 = (long)(z - blockMinZ) * BlockPx * line + (long)(x - blockMinX) * BlockPx * 4;
                for (int row = 0; row < BlockPx; row++)
                {
                    long dst = at0 + row * line;
                    int src = (px - 1 - row * Over) * px * 4;
                    for (int col = 0; col < BlockPx; col++, dst += 4)
                    {
                        int r = 0, g = 0, b = 0, a = 0;
                        for (int sy = 0; sy < Over; sy++)
                            for (int sx = 0; sx < Over; sx++)
                            {
                                int i = src - sy * px * 4 + (col * Over + sx) * 4;
                                // The sea changes only the spots it lies over; everything else comes out the same twice.
                                if (Math.Abs(withSea[i] - black[i]) + Math.Abs(withSea[i + 1] - black[i + 1]) + Math.Abs(withSea[i + 2] - black[i + 2]) > 6) continue;
                                // What the white background adds is how much of it shows through.
                                int through = (white[i] - black[i] + white[i + 1] - black[i + 1] + white[i + 2] - black[i + 2]) / 3;
                                if (through < 0) through = 0;
                                a += 255 - through;
                                r += black[i]; g += black[i + 1]; b += black[i + 2];
                            }
                        if (a < 16) continue;
                        blockCanvas[dst] = (byte)Math.Min(255, r * 255 / a); blockCanvas[dst + 1] = (byte)Math.Min(255, g * 255 / a); blockCanvas[dst + 2] = (byte)Math.Min(255, b * 255 / a);
                        blockCanvas[dst + 3] = (byte)(a / (Over * Over));
                    }
                }
            }
            finally
            {
                foreach (Renderer r in hidden) if (r != null) r.enabled = true;
                foreach (Projector p in shadows) if (p != null) p.enabled = true;
                RenderSettings.fog = fog;
                RenderTexture.active = previous;
                cam.targetTexture = null;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.Destroy(read);
                UnityEngine.Object.Destroy(go);
            }
        }

        private void BlockStop(string how)
        {
            blockOn = false;
            BlockWorld.On = false;
            BlockWorld.PutSwitchBack();
            BlockWorld.Want.Clear();
            blockClock.Stop();
            SurveyWorld.ReleaseClock();
            SurveyWorld.NoFights = surveyOn && surveyNoFights.Value;
            double secs = blockClock.Elapsed.TotalSeconds;
            string msg = string.Format(CultureInfo.InvariantCulture,
                "block test {0}: {1} of {2} squares photographed in {3:0.0} s ({4:0.00} s each), {5} blocks did not load, {6} stayed switched off",
                how, blockShots, blockList.Count, secs, blockShots > 0 ? secs / blockShots : 0, blockFailed, blockMissing);
            MelonLogger.Msg("MapCamera: " + msg);
            if (blockShots > 0)
                MelonLogger.Msg(string.Format(CultureInfo.InvariantCulture, "MapCamera: block test: a block is ready {0:0.00} s after it is asked for on average (as many are asked for at a time as the game keeps), photo {1:0} ms on average ({2:0} ms worst), frames {3:0.0} ms on average, worst frame {4:0} ms",
                    blockLoadSum / Math.Max(1, blockLoads), blockPhotoMs / blockShots, blockPhotoWorst, blockFrameSum / Math.Max(1, blockFrames) * 1000f, blockWorstFrame * 1000f));
            surveyNote = msg;
            autoDoneUntil = Time.unscaledTime + 60f;
            byte[] canvas = blockCanvas;
            blockCanvas = null;
            if (canvas == null || blockShots == 0) return;
            int w = blockCols * BlockPx, h = blockRows * BlockPx;
            string dir = Path.Combine(outDir, "blocks");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "Field_blocks_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + w + "x" + h + ".png");
            // Left edge in world x, top edge in world z, as in the survey stitch's text file.
            File.WriteAllText(Path.ChangeExtension(file, ".txt"), string.Format(CultureInfo.InvariantCulture,
                "left edge at x = {0}, top edge at z = {1}, {2} px per unit; world x = left - px / ppu, world z = top + py / ppu\r\n", 2900f - 200f * blockMinX, 200f * blockMinZ - 2100f, BlockPx / BlockSize));
            System.Threading.Interlocked.Increment(ref surveyWriting);
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try { PngWriter.Write(file, canvas, w, h); MelonLogger.Msg("MapCamera: saved " + Path.GetFileName(file) + " in UserData/MapCamera/blocks"); }
                catch (Exception e) { MelonLogger.Error("MapCamera: block picture not saved: " + e.Message); }
                finally { System.Threading.Interlocked.Decrement(ref surveyWriting); }
            });
        }
    }

    // The game's own block loading, reached through reflection and three small patches that do nothing unless a test runs.
    internal static class BlockWorld
    {
        public static bool On;
        public static readonly List<int> Want = new List<int>();
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private static bool patched;
        private static MethodInfo slots, find, errors, scene;
        private static FieldInfo tableAll, autoOff;
        private static bool? autoWas;
        private static readonly Dictionary<int, string> names = new Dictionary<int, string>();

        // null when ready, else what is missing.
        public static string Prepare()
        {
            Type map = Game.Find("dq_fieldmap"), sub = Game.Find("field_sub"), flag = Game.Find("CObjectDrawFlag"), mg = Game.Find("mglib"), loop = Game.Find("mloop");
            if (map == null || sub == null || flag == null || mg == null || loop == null) return "the game's field classes were not found";
            slots = sub.GetMethod("BuildFieldBlockNum", All);
            find = sub.GetMethod("SearchFieldBlockInfo", All, null, new[] { typeof(int) }, null);
            errors = sub.GetMethod("CheckLoadErrorBlockList", All, null, new[] { typeof(int) }, null);
            tableAll = sub.GetField("fldmap_table", All);
            autoOff = map.GetField("FieldMapAutoOnOffFlag", All);
            scene = loop.GetMethod("GetMainScene", All, null, Type.EmptyTypes, null);
            MethodInfo near = map.GetMethod("GetNearFieldAreaMapCord", All, null, new[] { typeof(Vector3), typeof(int[]) }, null);
            MethodInfo dist = flag.GetMethod("CheckDistClip", All, null, new[] { typeof(float) }, null);
            MethodInfo view = null;
            foreach (MethodInfo m in mg.GetMethods(All)) if (m.Name == "mgInsideScreen" && m.GetParameters().Length == 1) view = m;
            if (slots == null || find == null || tableAll == null || autoOff == null || scene == null || near == null || dist == null || view == null)
                return "missing in this version:" + (slots == null ? " slots" : "") + (find == null ? " find" : "") + (tableAll == null ? " table" : "") + (autoOff == null ? " switch" : "") + (scene == null ? " scene" : "") + (near == null ? " near" : "") + (dist == null ? " dist" : "") + (view == null ? " view" : "");
            if (!patched)
            {
                var harmony = new HarmonyLib.Harmony("mapcamera.blocks");
                harmony.Patch(near, null, new HarmonyLib.HarmonyMethod(typeof(BlockWorld).GetMethod("AfterNear", All)));
                harmony.Patch(dist, new HarmonyLib.HarmonyMethod(typeof(BlockWorld).GetMethod("BeforeDist", All)));
                harmony.Patch(view, null, new HarmonyLib.HarmonyMethod(typeof(BlockWorld).GetMethod("AfterView", All)));
                patched = true;
            }
            return null;
        }

        // The game unloads a block that is not in the first "slots" places of the list, so ours take the last of those (the
        // farthest blocks give way). The 26-long lists are Masterpiece Reborn's "which blocks are really played on" and stay as they are.
        private static void AfterNear(int[] __1)
        {
            if (!On || __1 == null || __1.Length <= 26) return;
            int keep = Math.Min(Slots(), __1.Length);
            var need = new List<int>();
            foreach (int cord in Want) if (Array.IndexOf(__1, cord, 0, keep) < 0) need.Add(cord);
            if (need.Count == 0) return;
            // Free places from the far end; the hero's own block and the eight round it are never touched.
            var free = new List<int>();
            for (int i = keep - 1; i > 9 && free.Count < need.Count; i--) if (!Want.Contains(__1[i])) free.Add(i);
            // The game loads in list order, so what is wanted first goes first.
            for (int i = 0; i < free.Count; i++) __1[free[free.Count - 1 - i]] = need[i];
        }

        // The game switches off blocks well behind its camera; with its own switch off it keeps every loaded block on.
        public static void KeepAllOn()
        {
            if (autoWas == null) autoWas = (bool)autoOff.GetValue(null);
            autoOff.SetValue(null, false);
        }

        public static void PutSwitchBack()
        {
            if (autoWas != null) autoOff.SetValue(null, autoWas.Value);
            autoWas = null;
        }

        private static void BeforeDist(ref float __0) { if (On && __0 > 1000f) __0 = 1000f; }     // 1000 game units = 50 of Unity's
        private static void AfterView(ref bool __result) { if (On) __result = true; }

        public static int Slots() { return (int)slots.Invoke(null, null); }

        private static object Fields(string name)
        {
            return Game.TryStatic(Game.Find("dq_fieldmap"), name);
        }

        private static int World()
        {
            object cache = Fields("fieldmap_cache_world_id");
            int c = cache != null ? Convert.ToInt32(cache) : 0;
            if (c > 0) return c;
            object info = Game.TryGet(Fields("FldMapInfo"), "AreaInfo");
            object id = info != null ? Game.TryGet(info, "world_id") : null;
            return id != null ? Convert.ToInt32(id) : 0;
        }

        // Every block of the continent the hero is on, from the game's own table.
        public static List<int> AllBlocks()
        {
            var list = new List<int>();
            names.Clear();
            int world = World();
            var arr = tableAll.GetValue(null) as Array;
            if (arr == null) return list;
            foreach (object e in arr)
            {
                if (e == null) break;
                string name = Game.TryGet(e, "block_name") as string;
                if (name == null) break;
                if (Convert.ToInt32(Game.TryGet(e, "area_type")) != world) continue;
                int cord = Convert.ToInt32(Game.TryGet(e, "field_cord"));
                if (cord <= 100 || names.ContainsKey(cord)) continue;
                if (errors != null && (bool)errors.Invoke(null, new object[] { cord })) continue;
                names[cord] = name;
                list.Add(cord);
            }
            return list;
        }

        public static string Name(int cord) { string n; return names.TryGetValue(cord, out n) ? n : cord.ToString(); }

        public static bool Built(int cord, out Transform root)
        {
            root = null;
            object block = find.Invoke(null, new object[] { cord });
            if (block == null) return false;
            int id = Convert.ToInt32(Game.TryGet(block, "map_id"));
            if (id < 0) return false;
            object s = scene.Invoke(null, null);
            if (s == null) return false;
            object map = null;
            for (Type t = s.GetType(); t != null && map == null; t = t.BaseType)
            {
                MethodInfo get = t.GetMethod("GetMap", All | BindingFlags.DeclaredOnly, null, new[] { typeof(int) }, null);
                if (get != null) map = get.Invoke(s, new object[] { id });
            }
            object unity = map != null ? Game.TryGet(map, "unityMap") : null;
            if (unity == null) return false;
            object built = Game.TryGet(unity, "IsBuilt");
            if (!(built is bool) || !(bool)built) return false;
            var c = unity as Component;
            root = c != null ? c.transform : null;
            return root != null;
        }

        public static string State(int cord)
        {
            try
            {
                object block = find.Invoke(null, new object[] { cord });
                object info = Fields("FldMapInfo");
                return "block " + (block == null ? "not in memory" : "map id " + Game.TryGet(block, "map_id")) + ", load step " + Game.TryGet(info, "now_loadflag") + ", paused " + Game.TryGet(info, "pause_flag");
            }
            catch (Exception e) { return e.Message; }
        }
    }
}
