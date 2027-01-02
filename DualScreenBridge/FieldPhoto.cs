// Map Haacks 0.16.0: the player's own game photographs the whole field and makes the filled field picture from it, so the download
// holds no pictures of the game. Started from the options page ("Field picture").
//
// 1. The game's painted map is copied small (it says where trees stand). Its pictures are only in memory once the field map has been
//    opened, so the player may be asked to open the map once.
// 2. The game loads every land block of the continent by itself while the player stands still, and each square is photographed
//    straight down (cloudhaacker's block test in MapCamera 0.7.2, about 6 seconds).
// 3. FieldPaint fills the marked spots on a background thread, about 10 seconds, while the game goes on.
// 4. FieldFill shows the result. It is kept in UserData/DualScreenBridge/fieldpic and used from then on.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    internal static class FieldPhoto
    {
        private const int Px = 480, Over = 2;               // pixels per 200 unit block; photographed at twice that, then averaged
        private const float Size = 200f;
        private const int MapTile = 512, MapCols = 4, MapRows = 3;     // the painted map's tiles a3 .. c6 cover this continent
        private enum Step { Off, Waiting, Cover, Photos, Painting }
        private static Step step;
        private static int tries;
        private static string note = "";
        private static float noteUntil;

        // painted map
        private static byte[] map;
        private static readonly Dictionary<int, Texture> mapTiles = new Dictionary<int, Texture>();
        private static int mapNext;
        private static float nextLook;

        // photos
        private static readonly List<int> squares = new List<int>(), blocks = new List<int>(), gone = new List<int>(), dark = new List<int>();
        private static readonly Dictionary<int, float> built = new Dictionary<int, float>();
        private static readonly Dictionary<int, int> builtFrame = new Dictionary<int, int>();
        private static int at, minX, minZ, cols, rows, frames, shotFrame, failRow;
        private static float turn, worst;
        private static double shootMs;
        private static float[] tall;                       // how high the land is, a quarter of the photo's size
        private static byte[] canvas, bed, seaPic;        // bed: the ground without the sea over it, at half size
        private static readonly Stopwatch clock = new Stopwatch();

        // painting
        private static FieldPaint paint;
        private static volatile string painted;             // "ok" or what went wrong, set by the thread

        internal static string Dir { get { return Path.Combine(Path.Combine(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "UserData"), "DualScreenBridge"), "fieldpic"); } }
        internal static bool Made { get { return File.Exists(Path.Combine(Dir, "fieldfill.txt")); } }
        // While photos are taken the map key waits.
        internal static bool Running { get { return UsingLand || FieldScene.On || HeroMap.On; } }
        internal static bool UsingLand { get { return step == Step.Cover || step == Step.Photos; } }
        internal static bool Working { get { return step != Step.Off; } }

        internal static string State()
        {
            switch (step)
            {
                case Step.Waiting: return "Waiting";
                case Step.Cover:
                case Step.Photos: return "Photos";
                case Step.Painting: return "Painting " + (paint != null ? paint.Percent : 0) + "%";
                default: return Made ? "Made" : "Not made";
            }
        }

        // 0.21.0 (cloudhaacker): the first map press on the field makes the picture, nobody has to look for it in the options.
        private static bool declined;                       // stopped by the player: not again by itself until the next start
        internal static bool ShouldMap()
        {
            if (declined || Made || step != Step.Off || GameApi.MapNo() != MapGeo.FieldMap) return false;
            string why = Plan();
            if (why != null) { Log("not made by itself here: " + why); declined = true; }
            return why == null;
        }

        internal static void Request() { if (step == Step.Off) { step = Step.Waiting; tries = 0; Log("asked for"); } }

        internal static void Cancel()
        {
            if (step == Step.Photos) Finish("stopped by the player");
            if (step == Step.Waiting) { step = Step.Off; Log("not wanted any more"); }
        }

        private static void Log(string s) { MelonLogger.Msg("field picture: " + s); }
        internal static void Say(string s, float seconds) { note = s; noteUntil = Time.unscaledTime + seconds; }

        // From BridgeMod.OnUpdate, every frame.
        public static void Tick()
        {
            FieldScene.Tick();
            if (FieldKeep.NoFights && step != Step.Photos && !FieldScene.On && !HeroMap.On && !MapKey.Live) FieldKeep.NoFights = false;
            if (step == Step.Off) return;
            try
            {
                if (step == Step.Waiting) Wait();
                else if (step == Step.Cover)
                {
                    if (GameApi.MapNo() != MapGeo.FieldMap || GameApi.InBattle()) { FieldScene.End(); step = Step.Waiting; }
                    else if (FieldScene.Covered) Begin();
                }
                else if (step == Step.Photos)
                {
                    if (Input.GetKeyDown(KeyCode.Escape) || MapKey.KeyPressed) { declined = true; Finish("stopped by the player"); }
                    else Photos();
                }
                else if (FieldScene.On) Watch();
                else if (painted != null) Show();
                else if (paint != null) Say("Map Haacks: painting the field picture, " + paint.Percent + "%  (you can play on)", 1f);
            }
            catch (Exception e)
            {
                MelonLogger.Error("field picture: " + (e.InnerException ?? e));
                if (step == Step.Photos) Finish("stopped by an error");
                FieldScene.End();
                step = Step.Off;
                Say("Map Haacks: the field picture could not be made (see the log)", 8f);
            }
        }

        // 0.18.0 (cloudhaacker): the player stays with the map until it is done. The painter has the land finished well before all its
        // files are written; from then on the squares turn from the painted map into the real land.
        private static float watchFrom;
        private static bool turned;

        private static void Watch()
        {
            if (!FieldScene.Covered) return;                                                   // already on its way out
            FieldPaint p = paint;
            if (painted != null && painted != "ok") { FieldScene.End(); return; }
            if (!turned && p != null && p.SmallReady) { turned = true; FieldScene.Reveal(p.Small, p.SmallW, p.SmallH); p.Small = null; }
            if (!turned && p != null) FieldScene.Note("Painting the land...  " + Mathf.Min(100, p.Percent * 100 / 60) + "%");
            if (painted != null && FieldScene.Revealed) { Show(); FieldScene.End(); return; }
            if (GameApi.InBattle() || GameApi.MapNo() != MapGeo.FieldMap || Time.unscaledTime - watchFrom > 90f || Input.GetKeyDown(KeyCode.Escape) || MapKey.KeyPressed)
            {
                Log("the scene ends early, painting goes on");
                FieldScene.End();
            }
        }

        public static void OnGUI()
        {
            FieldScene.OnGUI();
            if (Time.unscaledTime > noteUntil || note.Length == 0 || Event.current.type != EventType.Repaint) return;
            var style = new GUIStyle(GUI.skin.label) { fontSize = Mathf.Max(12, Screen.height / 40), alignment = TextAnchor.MiddleCenter };
            var r = new Rect(0f, Screen.height * 0.04f, Screen.width, Screen.height * 0.06f);
            style.normal.textColor = Color.black;
            foreach (Vector2 o in new[] { new Vector2(-2, 0), new Vector2(2, 0), new Vector2(0, -2), new Vector2(0, 2) }) GUI.Label(new Rect(r.x + o.x, r.y + o.y, r.width, r.height), note, style);
            style.normal.textColor = Color.white;
            GUI.Label(r, note, style);
        }

        private static void Wait()
        {
            if (GameApi.MapNo() != MapGeo.FieldMap) { Say("Map Haacks: go out to the field to make the field picture", 1f); return; }
            if (map == null || mapNext < MapCols * MapRows)
            {
                if (!CopyMap())
                {
                    if (map == null && Time.unscaledTime >= nextAsk) { nextAsk = Time.unscaledTime + 0.25f; AskForMap(); }
                    return;
                }
                LetMapGo();
                Log("the game's painted map copied");
            }
            string detail;
            if (FieldScene.On || HeroMap.On || MapKey.Busy || BridgeMod.RealMapOpen || Time.timeScale == 0f || GameApi.InBattle() || GameApi.HeroTransform() == null || !GameApi.PlayerFree(out detail)) return;
            Start();
        }

        // 0.18.0: the player doesn't have to open the map first. The game's map window (always in memory) names the file its painted
        // field map is in; the game's own loader fetches it, as it does when the map opens, and it is given back once copied.
        private static string mapFile;
        private static float mapAsked = -1f, nextAsk;
        private static bool mapOurs, mapFailed;

        private static void AskForMap()
        {
            string why = null;
            try
            {
                if (!mapFailed)
                {
                    Type resource = GameApi.Find("NGUIResource"), menus = GameApi.Find("SubMenuPrefabs");
                    object res = GameApi.Invoke(null, resource, "get_Instance"), menu = GameApi.Invoke(null, menus, "get_Instance");
                    if (mapFile == null)
                    {
                        string window = (string)GameApi.Invoke(null, resource, "ReplacePath", GameApi.GetField(menu, menus, "guiMapPrefabPath"));
                        if (!(bool)GameApi.Invoke(res, resource, "IsLoaded", window))
                        {
                            if (mapAsked < 0f) { mapAsked = Time.unscaledTime; GameApi.Invoke(res, resource, "Load", window); }
                            else if (Time.unscaledTime - mapAsked > 10f) why = "the map window did not load";
                            if (why == null) { Say("Map Haacks: getting the map ready", 1f); return; }
                        }
                        else
                        {
                            var prefab = GameApi.Invoke(res, resource, "GetPrefabResource", window) as GameObject;
                            Component part = prefab != null ? prefab.GetComponentInChildren(GameApi.Find("GUIMapWorldWindow"), true) : null;
                            string file = part != null ? GameApi.GetField(part, null, "windowPrefabFilename") as string : null;
                            if (string.IsNullOrEmpty(file)) why = "the map window names no field map";
                            else { mapFile = (string)GameApi.Invoke(null, resource, "ReplacePath", file); mapAsked = -1f; }
                        }
                    }
                    if (mapFile != null)
                    {
                        if ((bool)GameApi.Invoke(res, resource, "IsLoaded", mapFile))
                        {
                            if (mapAsked < 0f) mapAsked = Time.unscaledTime;
                            else if (Time.unscaledTime - mapAsked > 10f) why = "loaded, but its pictures were not found";
                        }
                        else if (mapAsked < 0f)
                        {
                            mapAsked = Time.unscaledTime;
                            mapOurs = true;
                            GameApi.Invoke(res, resource, "Load", mapFile);
                            Log("asked the game for its painted map (" + mapFile + ")");
                        }
                        else if (Time.unscaledTime - mapAsked > 15f) why = "it did not load in 15 s";
                        if (why == null) { Say("Map Haacks: getting the map ready", 1f); return; }
                    }
                }
            }
            catch (Exception e) { why = (e.InnerException ?? e).Message; }
            if (!mapFailed) { mapFailed = true; Log("could not fetch the painted map (" + why + "); the player has to open the map once"); }
            Say("Map Haacks: open the map once, wait a moment and close it again", 1f);
        }

        private static void LetMapGo()
        {
            if (mapOurs && !BridgeMod.RealMapOpen)
                try { Type t = GameApi.Find("NGUIResource"); GameApi.Invoke(GameApi.Invoke(null, t, "get_Instance"), t, "Unload", mapFile); }
                catch (Exception e) { Log("painted map not given back: " + (e.InnerException ?? e).Message); }
            mapOurs = false; mapAsked = -1f; mapFailed = false;
        }

        // One tile a frame, at half size. True when all are copied.
        private static bool CopyMap()
        {
            if (mapTiles.Count < MapCols * MapRows)
            {
                if (Time.unscaledTime < nextLook) return false;
                nextLook = Time.unscaledTime + 1f;
                mapTiles.Clear();
                foreach (Texture2D t in Resources.FindObjectsOfTypeAll<Texture2D>())
                {
                    if (t == null || t.name.Length != 11 || !t.name.StartsWith("map_") || !t.name.EndsWith("Atlas")) continue;
                    int row = t.name[4] - 'a', col = t.name[5] - '3';
                    if (row >= 0 && row < MapRows && col >= 0 && col < MapCols && t.width >= MapTile) mapTiles[row * MapCols + col] = t;
                }
                if (mapTiles.Count < MapCols * MapRows) return false;
                map = new byte[MapCols * MapTile * MapRows * MapTile * 3];
                mapNext = 0;
            }
            Texture tex = mapTiles[mapNext];
            if (tex == null) { mapTiles.Clear(); map = null; mapNext = 0; return false; }      // unloaded meanwhile
            RenderTexture before = RenderTexture.active, rt = RenderTexture.GetTemporary(MapTile, MapTile, 0, RenderTextureFormat.ARGB32);
            var read = new Texture2D(MapTile, MapTile, TextureFormat.RGB24, false);
            try
            {
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;
                read.ReadPixels(new Rect(0, 0, MapTile, MapTile), 0, 0);
                byte[] raw = read.GetRawTextureData();
                int x = mapNext % MapCols, y = mapNext / MapCols, line = MapCols * MapTile * 3;
                for (int j = 0; j < MapTile; j++) Buffer.BlockCopy(raw, (MapTile - 1 - j) * MapTile * 3, map, (y * MapTile + j) * line + x * MapTile * 3, MapTile * 3);
            }
            finally
            {
                RenderTexture.active = before;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.Destroy(read);
            }
            if (++mapNext < MapCols * MapRows) return false;
            mapTiles.Clear();
            return true;
        }

        // ---- photos ----

        // The land of this continent and its squares, or why there can be no picture of it.
        private static string Plan()
        {
            string why = FieldBlocks.Prepare();
            if (why == null && FieldBlocks.Slots() <= 26) why = "Masterpiece Reborn's view distance is at its lowest; set it to Far, then try again";
            blocks.Clear(); squares.Clear(); gone.Clear(); dark.Clear(); built.Clear(); builtFrame.Clear();
            if (why == null)
            {
                blocks.AddRange(FieldBlocks.All());
                if (blocks.Count == 0) why = "the game lists no land here";
            }
            if (why == null)
            {
                int maxX = int.MinValue, maxZ = int.MinValue;
                minX = minZ = int.MaxValue;
                foreach (int c in blocks) { int x = c % 100, z = c / 100 - 1; minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minZ = Math.Min(minZ, z); maxZ = Math.Max(maxZ, z); }
                cols = maxX - minX + 1; rows = maxZ - minZ + 1;
                // The marks are for the first continent only.
                if (cols * rows > 160 || minX != 15 || minZ != 1) why = "this continent has no marks yet (" + cols + "x" + rows + " squares from " + minX + "," + minZ + ")";
            }
            return why;
        }

        private static void Start()
        {
            string why = Plan();
            if (why != null) { Log("can't start: " + why); step = Step.Off; Say("Map Haacks: no field picture: " + why, 10f); return; }
            for (int z = 0; z < rows; z++)
                for (int i = 0; i < cols; i++) squares.Add((minZ + z + 1) * 100 + minX + ((z & 1) == 0 ? i : cols - 1 - i));
            step = Step.Cover;
            const float perUnit = MapTile / 800f;            // the squares' part of the painted map's copy (see Finish)
            FieldScene.Begin(map, MapCols * MapTile, MapRows * MapTile, new Rect((2900f - (2900f - Size * minX)) * perUnit - 3 * MapTile, (2100f + Size * minZ - 2100f) * perUnit, cols * Size * perUnit, rows * Size * perUnit), cols, rows);
        }

        // The map covers the screen: now the light and the land may jump.
        private static void Begin()
        {
            canvas = new byte[cols * Px * rows * Px * 4];
            bed = new byte[cols * (Px / 2) * rows * (Px / 2) * 4];
            tall = new float[cols * Px / 4 * (rows * Px / 4)];
            for (int i = 0; i < tall.Length; i++) tall[i] = FieldPaint.Unknown - 1f;
            seaPic = null; seaEven = 0f;
            at = frames = shotFrame = failRow = 0; worst = 0f; shootMs = 0;
            turn = Time.unscaledTime;
            FieldKeep.NoFights = true;
            FieldKeep.BlockFights();
            FieldBlocks.On = FieldBlocks.Show = true;
            step = Step.Photos;
            Want();
            clock.Reset(); clock.Start();
            Log(blocks.Count + " blocks, " + squares.Count + " squares; the game keeps " + FieldBlocks.Slots() + " blocks at a time");
        }

        // A square's own block and the eight round it.
        private static List<int> Round(int cord)
        {
            var l = new List<int>();
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int c = cord + dz * 100 + dx;
                    if (blocks.Contains(c) && !gone.Contains(c)) l.Add(c);
                }
            return l;
        }

        private static void Want()
        {
            FieldBlocks.Want.Clear();
            int most = Math.Max(9, FieldBlocks.Slots() - 10);
            for (int i = at; i < squares.Count; i++)
                foreach (int c in Round(squares[i]))
                {
                    if (FieldBlocks.Want.Contains(c)) continue;
                    if (FieldBlocks.Want.Count >= most) return;
                    FieldBlocks.Want.Add(c);
                }
        }

        private static void Photos()
        {
            if (GameApi.MapNo() != MapGeo.FieldMap) { Finish("the map changed"); return; }
            if (GameApi.InBattle()) { Finish("a fight started"); return; }
            if (clock.Elapsed.TotalSeconds > 60) { Finish("it took too long"); return; }       // the screen is covered: never stay stuck
            if (Time.timeScale == 0f) { turn = Time.unscaledTime; return; }
            FieldKeep.HoldMidday();
            FieldBlocks.KeepAllOn();
            if (++frames > 2) worst = Mathf.Max(worst, Time.unscaledDeltaTime);
            if (at >= squares.Count) { Finish(null); return; }

            float now = Time.unscaledTime;
            Transform root;
            foreach (int c in blocks)
            {
                if (!FieldBlocks.Built(c, out root)) { built.Remove(c); builtFrame.Remove(c); }
                else if (!built.ContainsKey(c)) { built[c] = now; builtFrame[c] = frames; }
            }
            if (frames - shotFrame < 3) return;              // a photo every third frame at most, so the game stays smooth
            foreach (int c in Round(squares[at]))
            {
                if (!built.ContainsKey(c))
                {
                    if (now - turn <= 15f) return;
                    gone.Add(c);
                    Log("block " + c + " did not load in 15 s; left out");
                    if (++failRow >= 3) { Finish("three blocks did not load"); return; }
                    turn = now;
                    Want();
                    return;
                }
                // The game fades a new block in over about a third of a second.
                if (now - built[c] < 0.45f || frames - builtFrame[c] < 20) return;
                if (dark.Contains(c) || !FieldBlocks.Built(c, out root)) continue;
                int on = 0, off = 0;
                foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true)) if (r.enabled && r.gameObject.activeInHierarchy) on++; else off++;
                if (on == 0 && off > 0)                       // loaded, but still switched off
                {
                    if (now - turn < 2f) return;
                    dark.Add(c);
                }
            }
            var w = Stopwatch.StartNew();
            Shoot(squares[at]);
            FieldScene.Drawn(squares[at] % 100 - minX, squares[at] / 100 - 1 - minZ);
            shootMs += w.Elapsed.TotalMilliseconds;
            shotFrame = frames; failRow = 0; at++;
            turn = now;
            Want();
        }

        private static Camera MainCamera()
        {
            foreach (Camera c in Camera.allCameras) if (c.name == "a main") return c;
            return Camera.main;
        }

        private static bool IsSea(Renderer r)
        {
            Transform p = r.transform.parent;
            return p != null && p.name.StartsWith("world") && r.name.ToLowerInvariant().StartsWith("sea");
        }

        private static void Shoot(int cord)
        {
            Camera main = MainCamera();
            if (main == null) throw new Exception("the game's camera was not found");
            int px = Px * Over, x = cord % 100, z = cord / 100 - 1;
            var go = new GameObject("MapHaacksFieldPhoto");
            var hidden = new List<Renderer>();
            var sea = new List<Renderer>();
            var shadows = new List<Projector>();
            bool fog = RenderSettings.fog;
            RenderTexture before = RenderTexture.active, rt = RenderTexture.GetTemporary(px, px, 24, RenderTextureFormat.ARGB32);
            var read = new Texture2D(px, px, TextureFormat.RGBA32, false);
            Camera cam = null;
            try
            {
                cam = go.AddComponent<Camera>();
                cam.CopyFrom(main);
                cam.enabled = false;
                cam.ResetProjectionMatrix();
                cam.orthographic = true;
                cam.orthographicSize = Size / 2f;
                cam.aspect = 1f;
                cam.rect = new Rect(0, 0, 1, 1);
                cam.layerCullDistances = new float[32];
                cam.useOcclusionCulling = false;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.nearClipPlane = 1f;
                cam.farClipPlane = 2000f;
                go.transform.rotation = Quaternion.Euler(90f, 180f, 0f);     // like the game's maps: -Z up, -X right
                go.transform.position = new Vector3(2800f - 200f * x, 1000f, 200f * z - 2000f);
                foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
                {
                    if (!r.enabled) continue;
                    string n = r.name.ToLowerInvariant();
                    bool water = IsSea(r);
                    if (water || n.StartsWith("back") || n.Contains("farthest") || n.Contains("sky") || n.StartsWith("maphaacks") || CastleMist.IsLine(r)) { r.enabled = false; hidden.Add(r); if (water) sea.Add(r); }
                }
                foreach (string name in new[] { "UnityCharacter", "CharacterShadow" })
                {
                    Type t = GameApi.Find(name);
                    if (t == null) continue;
                    foreach (UnityEngine.Object o in UnityEngine.Object.FindObjectsOfType(t))
                        if (o is Component)
                            foreach (Renderer r in ((Component)o).GetComponentsInChildren<Renderer>()) if (r.enabled) { r.enabled = false; hidden.Add(r); }
                }
                foreach (Projector p in UnityEngine.Object.FindObjectsOfType<Projector>()) if (p.enabled) { p.enabled = false; shadows.Add(p); }
                RenderSettings.fog = false;
                cam.targetTexture = rt;
                // On black, on white (the difference is what shows through), and with the sea (what changes is sea).
                var shots = new byte[3][];
                for (int pass = 0; pass < 3; pass++)
                {
                    if (pass == 2) foreach (Renderer r in sea) r.enabled = true;
                    cam.backgroundColor = pass == 1 ? Color.white : Color.black;
                    cam.Render();
                    RenderTexture.active = rt;
                    read.ReadPixels(new Rect(0, 0, px, px), 0, 0);
                    shots[pass] = read.GetRawTextureData();
                }
                Paste(shots[0], shots[1], shots[2], x - minX, z - minZ);
                foreach (Renderer r in sea) r.enabled = false;
                Heights(cam, shots[0], shots[1], x - minX, z - minZ);
            }
            finally
            {
                foreach (Renderer r in hidden) if (r != null) r.enabled = true;
                foreach (Projector p in shadows) if (p != null) p.enabled = true;
                RenderSettings.fog = fog;
                RenderTexture.active = before;
                if (cam != null) cam.targetTexture = null;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.Destroy(read);
                UnityEngine.Object.Destroy(go);
            }
        }

        // How high the land is. The game's land takes no fog here (0.18.0 to 0.18.2 measured nothing that way), so it is cut in slices
        // instead: 64 small photos side by side, each seeing only what is higher than its level. The highest level a spot still shows
        // up in is its height, to within 4.
        private const int Levels = 64, Side = 8;             // up to 258: the mountains go well past 66, 0.18.3's top
        private const float Lowest = 6f, LevelStep = 4f;
        private static float heightTime;
        private static void Heights(Camera cam, byte[] black, byte[] white, int col, int row)
        {
            const int Q = Px / 4, S = Q * Side, Fine = Px * Over / Q;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            float oldFar = cam.farClipPlane;
            RenderTexture was = cam.targetTexture, rt = RenderTexture.GetTemporary(S, S, 24, RenderTextureFormat.ARGB32);
            var read = new Texture2D(S, S, TextureFormat.RGBA32, false);
            byte[] shot;
            try
            {
                cam.targetTexture = rt;
                cam.backgroundColor = new Color(1f, 0f, 1f, 1f);          // a colour no land has
                for (int k = 0; k < Levels; k++)
                {
                    cam.rect = new Rect(k % Side / (float)Side, k / Side / (float)Side, 1f / Side, 1f / Side);
                    cam.aspect = 1f;
                    cam.farClipPlane = cam.transform.position.y - (Lowest + LevelStep * k);
                    cam.Render();
                }
                RenderTexture.active = rt;
                read.ReadPixels(new Rect(0, 0, S, S), 0, 0);
                shot = read.GetRawTextureData();
            }
            finally
            {
                cam.rect = new Rect(0, 0, 1, 1);
                cam.aspect = 1f;
                cam.farClipPlane = oldFar;
                cam.targetTexture = was;
                RenderTexture.active = null;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.Destroy(read);
            }
            for (int y = 0; y < Q; y++)
                for (int x = 0; x < Q; x++)
                {
                    int f = (((Q - 1 - y) * Fine + Fine / 2) * Px * Over + x * Fine + Fine / 2) * 4;
                    if (white[f] - black[f] + white[f + 1] - black[f + 1] + white[f + 2] - black[f + 2] > 60) continue;      // see-through
                    int top = Levels - 1;
                    for (; top >= 0; top--)
                    {
                        int i = ((top / Side * Q + Q - 1 - y) * S + top % Side * Q + x) * 4;
                        if (shot[i] < 250 || shot[i + 1] > 5 || shot[i + 2] < 250) break;
                    }
                    tall[(row * Q + y) * cols * Q + col * Q + x] = Lowest + LevelStep * (top + 0.5f);
                }
            heightTime += watch.ElapsedMilliseconds;
        }

        // Used when enough of the land was seen and it isn't all one height (then something was in the way).
        private static bool HeightsRight()
        {
            var count = new int[Levels + 1];
            int n = 0;
            foreach (float h in tall) if (h > FieldPaint.Unknown) { n++; count[Mathf.Clamp(Mathf.RoundToInt((h - Lowest) / LevelStep + 0.5f), 0, Levels)]++; }
            int most = 0;
            string list = "";
            for (int i = 0; i < count.Length; i++)
            {
                if (count[i] > count[most]) most = i;
                if (n > 0 && count[i] * 100L >= n) list += " " + (Lowest + LevelStep * (i - 0.5f)).ToString("0", CultureInfo.InvariantCulture) + ":" + (n > 0 ? count[i] * 100L / n : 0) + "%";
            }
            bool good = n > tall.Length / 20 && count[most] < n * 0.9f;
            Log(string.Format(CultureInfo.InvariantCulture, "land heights: {0}% of the picture measured in {1:0.0} s, heights{2}: {3}", n * 100L / tall.Length, heightTime / 1000f, list, good ? "used" : "not used, the filled spots stay flat"));
            heightTime = 0f;
            return good;
        }

        private static void Paste(byte[] black, byte[] white, byte[] withSea, int col, int row)
        {
            int px = Px * Over, line = cols * Px * 4, land = 0;
            for (int y = 0; y < Px; y++)
            {
                int dst = (row * Px + y) * line + col * Px * 4, src = (px - 1 - y * Over) * px * 4;
                for (int x = 0; x < Px; x++, dst += 4)
                {
                    int r = 0, g = 0, b = 0, a = 0;
                    for (int sy = 0; sy < Over; sy++)
                        for (int sx = 0; sx < Over; sx++)
                        {
                            int i = src - sy * px * 4 + (x * Over + sx) * 4;
                            if (Math.Abs(withSea[i] - black[i]) + Math.Abs(withSea[i + 1] - black[i + 1]) + Math.Abs(withSea[i + 2] - black[i + 2]) > 6) continue;
                            int through = Math.Max(0, (white[i] - black[i] + white[i + 1] - black[i + 1] + white[i + 2] - black[i + 2]) / 3);
                            a += 255 - through;
                            r += black[i]; g += black[i + 1]; b += black[i + 2];
                        }
                    if (a < 16) continue;
                    land++;
                    canvas[dst] = (byte)Math.Min(255, r * 255 / a); canvas[dst + 1] = (byte)Math.Min(255, g * 255 / a); canvas[dst + 2] = (byte)Math.Min(255, b * 255 / a);
                    canvas[dst + 3] = (byte)(a / (Over * Over));
                }
            }
            // What lies there without the sea: near a beach the game's sea is see-through and the sand goes on under it.
            const int Big = Over * 2;
            for (int y = 0; y < Px / 2; y++)
                for (int x = 0; x < Px / 2; x++)
                {
                    int r = 0, g = 0, b = 0, a = 0;
                    for (int sy = 0; sy < Big; sy++)
                        for (int sx = 0; sx < Big; sx++)
                        {
                            int i = ((px - 1 - y * Big - sy) * px + x * Big + sx) * 4;
                            a += 255 - Math.Max(0, (white[i] - black[i] + white[i + 1] - black[i + 1] + white[i + 2] - black[i + 2]) / 3);
                            r += black[i]; g += black[i + 1]; b += black[i + 2];
                        }
                    if (a < 64) continue;
                    int d = ((row * (Px / 2) + y) * cols * (Px / 2) + col * (Px / 2) + x) * 4;
                    bed[d] = (byte)Math.Min(255, r * 255 / a); bed[d + 1] = (byte)Math.Min(255, g * 255 / a); bed[d + 2] = (byte)Math.Min(255, b * 255 / a);
                    bed[d + 3] = (byte)(a / (Big * Big));
                }
            if (land > 0) return;
            // Of the squares that are nothing but sea the most even one is kept: a still picture of it covers the corner of land that sticks out.
            var s = new byte[Px * Px * 3];
            long bright = 0;
            for (int y = 0; y < Px; y++)
                for (int x = 0; x < Px; x++)
                {
                    int i = ((px - 1 - y * Over) * px + x * Over) * 4, d = (y * Px + x) * 3;
                    for (int k = 0; k < 3; k++) { s[d + k] = (byte)((withSea[i + k] + withSea[i + 4 + k] + withSea[i - px * 4 + k] + withSea[i - px * 4 + 4 + k]) / 4); bright += s[d + k]; }
                }
            if (bright > 0) KeepSea(s);
        }

        // 0.18.4: the first such square lay at the sea's edge and was partly black, which showed as a black shape on the coast.
        private static float seaEven;
        private static void KeepSea(byte[] s)
        {
            const int Cell = Px / 16;
            double least = double.MaxValue, sum = 0;
            for (int cy = 0; cy < 16; cy++)
                for (int cx = 0; cx < 16; cx++)
                {
                    long c = 0;
                    for (int y = 0; y < Cell; y += 3) for (int x = 0; x < Cell; x += 3) { int d = ((cy * Cell + y) * Px + cx * Cell + x) * 3; c += s[d] + s[d + 1] + s[d + 2]; }
                    least = Math.Min(least, c); sum += c;
                }
            float even = sum > 0 ? (float)(least * 256 / sum) : 0f;
            if (seaPic != null && even <= seaEven + 0.02f) return;
            seaPic = s; seaEven = even;
        }

        // problem: null when every square is done.
        private static void Finish(string problem)
        {
            clock.Stop();
            if (problem != null) FieldScene.End();
            FieldBlocks.On = FieldBlocks.Show = false;
            FieldBlocks.PutSwitchBack();
            FieldBlocks.Want.Clear();
            FieldKeep.ReleaseClock();
            byte[] photo = canvas, under = bed;
            canvas = bed = null;
            Log(string.Format(CultureInfo.InvariantCulture, "photos {0}: {1} of {2} squares in {3:0.0} s, {4:0} ms each, worst frame {5:0} ms, {6} blocks left out, sea sample {7}",
                problem ?? "done", at, squares.Count, clock.Elapsed.TotalSeconds, at > 0 ? shootMs / at : 0, worst * 1000f, gone.Count, seaPic != null ? "kept (evenness " + seaEven.ToString("0.00", CultureInfo.InvariantCulture) + ")" : "missing"));
            if (problem != null)
            {
                step = ++tries < 3 && !problem.StartsWith("stopped") ? Step.Waiting : Step.Off;
                Say("Map Haacks: field picture stopped (" + problem + ")" + (step == Step.Waiting ? "; it tries again" : ""), 6f);
                return;
            }
            bool high = HeightsRight();
            var p = new FieldPaint
            {
                Tall = high ? tall : null,
                Photo = photo, W = cols * Px, H = rows * Px, Left = 2900.0 - 200 * minX, Top = 200.0 * minZ - 2100, Ppu = Px / (double)Size,
                // GUIMapWorld's own rule: 800 units a tile, x from 2900 to the left, z from -2100 down; ours starts at tile a3.
                Map = map, MapW = MapCols * MapTile, MapH = MapRows * MapTile, MapPpu = MapTile / 800.0, MapLeft = 2900 * MapTile / 800.0 - 3 * MapTile, MapTop = 2100 * MapTile / 800.0,
                SeaPic = seaPic, SeaSize = Px, Bed = under, Log = Log
            };
            map = null; mapNext = 0; seaPic = null; tall = null;
            turned = false; watchFrom = Time.unscaledTime;
            string dir = Dir + ".new", version = "game " + Application.version + ", Map Haacks 0.37.0";
            paint = p; painted = null;
            step = Step.Painting;
            new Thread(delegate ()
            {
                try
                {
                    using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("field_marks.bin")) p.Marks = FieldPaint.ReadMarks(s, out p.MarksW, out p.MarksH);
                    if (Directory.Exists(dir)) Directory.Delete(dir, true);
                    p.Run(dir, version);
                    painted = "ok";
                }
                catch (Exception e) { painted = e.ToString(); }
            }) { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal, Name = "Map Haacks field picture" }.Start();
        }

        // The finished picture takes the old one's place, never in the middle of a flight.
        private static void Show()
        {
            if (MapKey.Busy) return;
            string how = painted;
            painted = null; paint = null; step = Step.Off;
            if (how != "ok") { Log("painting failed: " + how); Say("Map Haacks: the field picture could not be painted (see the log)", 8f); return; }
            if (Directory.Exists(Dir)) Directory.Delete(Dir, true);
            Directory.Move(Dir + ".new", Dir);
            FieldFill.Reload();
            Say("Map Haacks: the field picture is ready. Open the map to see it", 8f);
        }
    }

    // The game's own block loading (MapCamera's BlockWorld): three small patches that do nothing unless photos are being taken.
    internal static class FieldBlocks
    {
        public static bool On, Show;                        // On: the land in Want is loaded. Show: it is also drawn, wherever the game's camera looks
        public static readonly List<int> Want = new List<int>();
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private static bool patched;
        private static MethodInfo slots, find, errors, scene;
        private static FieldInfo table, autoOff;
        private static bool? autoWas;

        // null when ready, else what is missing.
        public static string Prepare()
        {
            Type map = GameApi.Find("dq_fieldmap"), sub = GameApi.Find("field_sub"), flag = GameApi.Find("CObjectDrawFlag"), mg = GameApi.Find("mglib"), loop = GameApi.Find("mloop");
            if (map == null || sub == null || flag == null || mg == null || loop == null) return "the game's field classes were not found";
            slots = sub.GetMethod("BuildFieldBlockNum", Any);
            find = sub.GetMethod("SearchFieldBlockInfo", Any, null, new[] { typeof(int) }, null);
            errors = sub.GetMethod("CheckLoadErrorBlockList", Any, null, new[] { typeof(int) }, null);
            table = sub.GetField("fldmap_table", Any);
            autoOff = map.GetField("FieldMapAutoOnOffFlag", Any);
            scene = loop.GetMethod("GetMainScene", Any, null, Type.EmptyTypes, null);
            MethodInfo near = map.GetMethod("GetNearFieldAreaMapCord", Any, null, new[] { typeof(Vector3), typeof(int[]) }, null);
            MethodInfo dist = flag.GetMethod("CheckDistClip", Any, null, new[] { typeof(float) }, null), view = null;
            foreach (MethodInfo m in mg.GetMethods(Any)) if (m.Name == "mgInsideScreen" && m.GetParameters().Length == 1) view = m;
            if (slots == null || find == null || table == null || autoOff == null || scene == null || near == null || dist == null || view == null) return "this game version loads its field differently";
            if (!patched)
            {
                var harmony = new HarmonyLib.Harmony("maphaacks.fieldphoto");
                harmony.Patch(near, null, new HarmonyLib.HarmonyMethod(typeof(FieldBlocks).GetMethod("AfterNear", Any)));
                harmony.Patch(dist, new HarmonyLib.HarmonyMethod(typeof(FieldBlocks).GetMethod("BeforeDist", Any)));
                harmony.Patch(view, null, new HarmonyLib.HarmonyMethod(typeof(FieldBlocks).GetMethod("AfterView", Any)));
                patched = true;
            }
            return null;
        }

        // The game keeps the blocks in the first "slots" places of its list. Ours take the last of those; the hero's own block and
        // the eight round it are never touched. The 26 long lists (which blocks are really played on) stay as they are.
        private static void AfterNear(int[] __1)
        {
            if (!On || __1 == null || __1.Length <= 26) return;
            int keep = Math.Min(Slots(), __1.Length);
            var need = new List<int>();
            foreach (int c in Want) if (Array.IndexOf(__1, c, 0, keep) < 0) need.Add(c);
            var free = new List<int>();
            for (int i = keep - 1; i > 9 && free.Count < need.Count; i--) if (!Want.Contains(__1[i])) free.Add(i);
            for (int i = 0; i < free.Count; i++) __1[free[free.Count - 1 - i]] = need[i];
        }

        private static void BeforeDist(ref float __0) { if ((Show || InTown) && __0 > 1000f) __0 = 1000f; }     // every tree in its near version
        private static void AfterView(ref bool __result) { if (Show || InTown) __result = true; }
        private static bool InTown { get { return MapKey.TownFlight; } }

        // The game switches off blocks well behind its camera; held off while photos are taken.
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

        public static int Slots() { return (int)slots.Invoke(null, null); }

        private static object Get(object o, string name)
        {
            if (o == null) return null;
            for (Type t = o.GetType(); t != null; t = t.BaseType)
            {
                FieldInfo f = t.GetField(name, Any | BindingFlags.DeclaredOnly);
                if (f != null) return f.GetValue(f.IsStatic ? null : o);
                PropertyInfo p = t.GetProperty(name, Any | BindingFlags.DeclaredOnly);
                if (p != null && p.GetIndexParameters().Length == 0) return p.GetValue(o, null);
            }
            return null;
        }

        private static object Static(string name)
        {
            Type t = GameApi.Find("dq_fieldmap");
            FieldInfo f = t.GetField(name, Any);
            if (f != null) return f.GetValue(null);
            PropertyInfo p = t.GetProperty(name, Any);
            return p != null ? p.GetValue(null, null) : null;
        }

        // Every block of the continent the hero is on, from the game's own table.
        public static List<int> All()
        {
            var list = new List<int>();
            if (table == null && Prepare() != null) return list;
            object cache = Static("fieldmap_cache_world_id");
            int world = cache != null ? Convert.ToInt32(cache) : 0;
            if (world <= 0) { object id = Get(Get(Static("FldMapInfo"), "AreaInfo"), "world_id"); world = id != null ? Convert.ToInt32(id) : 0; }
            var all = table.GetValue(null) as Array;
            if (all == null) return list;
            foreach (object e in all)
            {
                if (e == null || !(Get(e, "block_name") is string)) break;
                if (Convert.ToInt32(Get(e, "area_type")) != world) continue;
                int cord = Convert.ToInt32(Get(e, "field_cord"));
                if (cord <= 100 || list.Contains(cord)) continue;
                if (errors != null && (bool)errors.Invoke(null, new object[] { cord })) continue;
                list.Add(cord);
            }
            return list;
        }

        public static bool Built(int cord, out Transform root)
        {
            root = null;
            object block = find.Invoke(null, new object[] { cord });
            object id = Get(block, "map_id"), s = scene.Invoke(null, null), map = null;
            if (id == null || Convert.ToInt32(id) < 0 || s == null) return false;
            for (Type t = s.GetType(); t != null && map == null; t = t.BaseType)
            {
                MethodInfo get = t.GetMethod("GetMap", Any | BindingFlags.DeclaredOnly, null, new[] { typeof(int) }, null);
                if (get != null) map = get.Invoke(s, new object[] { Convert.ToInt32(id) });
            }
            object unity = Get(map, "unityMap"), ready = Get(unity, "IsBuilt");
            if (!(ready is bool) || !(bool)ready) return false;
            var c = unity as Component;
            root = c != null ? c.transform : null;
            return root != null;
        }
    }

    // While photos are taken: the clock stands at midday and no fight starts (MapCamera's SurveyWorld). Story fights always go through.
    internal static class FieldKeep
    {
        public static volatile bool NoFights;
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private static bool patched, holding;
        private static MethodInfo eventBattle;
        private static float saved, midday = -1f;

        public static void BlockFights()
        {
            if (patched) return;
            patched = true;
            try
            {
                Type btl = GameApi.Find("btl_cmn"), rare = GameApi.Find("DQ8MR.Mods.Toolkit.Ds3RareMonsters"), place = GameApi.Find("place_mons"), ext = GameApi.Find("dq_ctrl_ext");
                eventBattle = ext != null ? ext.GetMethod("IsRunEventBattle", Any) : null;
                var harmony = new HarmonyLib.Harmony("maphaacks.fieldphoto.fights");
                var no = new HarmonyLib.HarmonyMethod(typeof(FieldKeep).GetMethod("NoFight", Any));
                int n = 0;
                foreach (MethodInfo m in new[] { btl != null ? btl.GetMethod("RandomEncount", Any) : null, btl != null ? btl.GetMethod("ScoutEncount", Any) : null, place != null ? place.GetMethod("CheckPlaceMonsterBattle", Any) : null })
                    if (m != null) { harmony.Patch(m, no); n++; }
                MethodInfo take = rare != null ? rare.GetMethod("TakePending", Any) : null;
                if (take != null) { harmony.Patch(take, null, new HarmonyLib.HarmonyMethod(typeof(FieldKeep).GetMethod("NoRareFight", Any))); n++; }
                MelonLogger.Msg("field picture: fights held off while photographing (" + n + " of 4 checks)");
            }
            catch (Exception e) { MelonLogger.Msg("field picture: could not hold off fights: " + e.Message); }
        }

        private static bool NoFight(ref bool __result)
        {
            if (!NoFights) return true;
            try { if (eventBattle != null && (bool)eventBattle.Invoke(null, null)) return true; } catch (Exception) { }
            __result = false;
            return false;
        }

        private static void NoRareFight(ref bool __result) { if (NoFights) __result = false; }

        private static object Scene() { return GameApi.Invoke(null, GameApi.Find("mloop"), "GetMainScene"); }
        private static float Now(object s) { return Convert.ToSingle(s.GetType().GetMethod("GetTime", Type.EmptyTypes).Invoke(s, null)); }
        private static void Set(object s, float t) { s.GetType().GetMethod("SetTime", new[] { typeof(float) }).Invoke(s, new object[] { t }); }
        private static void Run(object s, bool on) { s.GetType().GetMethod("TimeStepEnable", new[] { typeof(bool) }).Invoke(s, new object[] { on }); }

        public static void HoldMidday()
        {
            object s = Scene();
            if (s == null) return;
            if (midday < 0f)
            {
                Type xmap = GameApi.Find("xmap");
                midday = (Convert.ToSingle(xmap.GetField("NOON_TIME", Any).GetValue(null)) + Convert.ToSingle(xmap.GetField("EVENING_TIME", Any).GetValue(null))) / 2f;
            }
            if (!holding) { saved = Now(s); holding = true; Run(s, false); }
            if (Mathf.Abs(Now(s) - midday) > 0.0001f) Set(s, midday);
        }

        public static void ReleaseClock()
        {
            if (!holding) return;
            holding = false;
            try
            {
                object s = Scene();
                if (s == null) return;
                Set(s, saved);
                Run(s, true);
            }
            catch (Exception e) { MelonLogger.Msg("field picture: clock not put back: " + e.Message); }
        }
    }
}
