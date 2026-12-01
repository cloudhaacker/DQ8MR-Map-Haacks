using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(MapCamera.MapCameraMod), "MapCamera", "0.1.1", "cloudhaacker (ideas, design, testing) and Claude (code)")]

namespace MapCamera
{
    // A Windows tool for making map pictures from your own copy of DQ8MR, kept apart from DualScreenBridge.
    //  F8  saves the map art the game has loaded (town and dungeon maps, area map tiles) as PNG at its full size, and lists
    //      every loaded map-like texture with its size in the log.
    //  F9  photographs everything loaded around you straight from above (no perspective) as one big PNG.
    //  F10 the same, with everything above about head height cut away, for rooms with a ceiling.
    // Pictures go to UserData/MapCamera in the game folder. Keys and sizes are in UserData/MelonPreferences.cfg [MapCamera].
    public class MapCameraMod : MelonMod
    {
        private MelonPreferences_Entry<string> dumpKey, topKey, roomKey;
        private MelonPreferences_Entry<int> resolution, antiAlias;
        private MelonPreferences_Entry<bool> hideCharacters, transparent;
        private MelonPreferences_Entry<float> cutHeights, radius;
        private string outDir;
        private volatile int encoding;

        public override void OnInitializeMelon()
        {
            var cat = MelonPreferences.CreateCategory("MapCamera");
            dumpKey = cat.CreateEntry("DumpKey", "F8", null, "Save the loaded map art as PNG", false, false, null);
            topKey = cat.CreateEntry("TopDownKey", "F9", null, "Photograph the loaded area from above", false, false, null);
            roomKey = cat.CreateEntry("RoomKey", "F10", null, "Photograph from above with the ceiling cut away", false, false, null);
            resolution = cat.CreateEntry("Resolution", 4096, null, "Long side of the photo in pixels (up to 16384)", false, false, null);
            antiAlias = cat.CreateEntry("AntiAliasing", 8, null, "MSAA samples for photos: 1, 2, 4 or 8", false, false, null);
            hideCharacters = cat.CreateEntry("HideCharacters", true, null, "Leave the hero, party and townsfolk out of photos", false, false, null);
            transparent = cat.CreateEntry("TransparentBackground", false, null, "Empty space transparent instead of black", false, false, null);
            cutHeights = cat.CreateEntry("CutHeights", 1.6f, null, "Room photos cut this many hero heights above the hero's feet", false, false, null);
            radius = cat.CreateEntry("RadiusHeroHeights", 0f, null, "Only photograph this far around the hero, in hero heights (0 = all that is loaded)", false, false, null);
            outDir = Path.Combine(MelonUtils.UserDataDirectory, "MapCamera");
            MelonLogger.Msg("MapCamera ready: " + dumpKey.Value + " saves map art, " + topKey.Value + " photographs from above, "
                + roomKey.Value + " photographs a room without its ceiling. Output: " + outDir);
        }

        public override void OnUpdate()
        {
            try
            {
                if (Pressed(dumpKey.Value)) DumpArt();
                else if (Pressed(topKey.Value)) Photograph(false);
                else if (Pressed(roomKey.Value)) Photograph(true);
            }
            catch (Exception e) { MelonLogger.Error("MapCamera: " + e); }
        }

        private static bool Pressed(string key)
        {
            try { return Input.GetKeyDown((KeyCode)Enum.Parse(typeof(KeyCode), key, true)); }
            catch (Exception) { return false; }
        }

        // ---- F8: map art at full size ----

        private void DumpArt()
        {
            string dir = Path.Combine(outDir, "art");
            Directory.CreateDirectory(dir);
            var wanted = new Dictionary<Texture, string>();

            // The textures behind every town/dungeon map window that exists (the game's own, or DualScreenBridge's hidden copy).
            Type widget = Game.Find("UIWidget");
            int windows = 0;
            foreach (Transform t in Resources.FindObjectsOfTypeAll<Transform>())
            {
                if (t.name != "Sprite_map" || widget == null) continue;
                windows++;
                Component w = t.GetComponent(widget);
                if (w == null) continue;
                AddTexture(wanted, Game.TryGet(w, "mainTexture") as Texture, "window");
                Material m = Game.TryGet(w, "material") as Material;
                if (m != null) AddTexture(wanted, m.mainTexture, "material");
            }
            MelonLogger.Msg("MapCamera: " + windows + " map windows found" + (windows == 0 ? " (open the town map from the item menu, or run DualScreenBridge, then press again)" : ""));
            string textureName = Game.TryStatic(Game.Find("GUIMapTownAndDungeon"), "textureName") as string;
            if (!string.IsNullOrEmpty(textureName))
            {
                MelonLogger.Msg("MapCamera: current town map resource " + textureName);
                try { AddTexture(wanted, Resources.Load(textureName, typeof(Texture)) as Texture, "resource"); } catch (Exception) { }
            }

            // Everything loaded whose name looks like map art; all are listed, navi* ones are saved.
            var listed = new List<string>();
            foreach (Texture t in Resources.FindObjectsOfTypeAll<Texture>())
            {
                if (t == null || string.IsNullOrEmpty(t.name)) continue;
                string n = t.name.ToLowerInvariant();
                if (n.Contains("map") || n.Contains("navi")) listed.Add(t.name + " " + t.width + "x" + t.height + " (" + t.GetType().Name + ")");
                if (n.StartsWith("navi")) AddTexture(wanted, t, "loaded");
            }
            listed.Sort(StringComparer.Ordinal);
            MelonLogger.Msg("MapCamera: " + listed.Count + " loaded textures with map or navi in the name:");
            foreach (string line in listed) MelonLogger.Msg("  " + line);

            int saved = 0;
            foreach (var pair in wanted)
            {
                Texture tex = pair.Key;
                string file = Path.Combine(dir, Safe(tex.name) + "_" + tex.width + "x" + tex.height + ".png");
                try
                {
                    File.WriteAllBytes(file, ReadBack(tex));
                    saved++;
                    MelonLogger.Msg("MapCamera: saved " + Path.GetFileName(file) + " (from " + pair.Value + ")");
                }
                catch (Exception e) { MelonLogger.Warning("MapCamera: could not save " + tex.name + ": " + e.Message); }
            }
            MelonLogger.Msg("MapCamera: saved " + saved + " pictures to " + dir);
        }

        private static void AddTexture(Dictionary<Texture, string> wanted, Texture tex, string from)
        {
            if (tex == null || tex.width < 16 || tex.height < 16 || wanted.ContainsKey(tex)) return;
            wanted[tex] = from;
        }

        private static string Safe(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name.Replace(' ', '_');
        }

        // Any texture, readable or not, copied through the GPU at its own size.
        private static byte[] ReadBack(Texture tex)
        {
            RenderTexture rt = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32);
            RenderTexture previous = RenderTexture.active;
            Texture2D read = new Texture2D(tex.width, tex.height, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = rt;
                GL.Clear(true, true, new Color(0f, 0f, 0f, 0f));
                Graphics.Blit(tex, rt);
                read.ReadPixels(new Rect(0, 0, tex.width, tex.height), 0, 0);
                read.Apply();
                return ImageConversion.EncodeToPNG(read);
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.Destroy(read);
            }
        }

        // ---- F9 / F10: straight down, orthographic ----

        private void Photograph(bool room)
        {
            if (encoding > 0) { MelonLogger.Msg("MapCamera: still saving the last photo"); return; }
            Camera main = MainCamera();
            if (main == null) { MelonLogger.Warning("MapCamera: no game camera found"); return; }

            // The hero: CScene.GetControlChara().unityCharacter (a MonoBehaviour).
            Transform hero = Hero();
            Bounds heroBounds = new Bounds(main.transform.position, Vector3.zero);
            bool haveHero = false;
            if (hero != null)
                foreach (Renderer r in hero.GetComponentsInChildren<Renderer>())
                {
                    if (!r.enabled) continue;
                    if (!haveHero) { heroBounds = r.bounds; haveHero = true; } else heroBounds.Encapsulate(r.bounds);
                }
            float heroHeight = haveHero && heroBounds.size.y > 0.01f ? heroBounds.size.y : 1f;
            float feet = haveHero ? heroBounds.min.y : main.transform.position.y;
            Vector3 heroAt = haveHero ? heroBounds.center : main.transform.position;
            float cut = feet + cutHeights.Value * heroHeight;

            // What to hide: every character model and its blob shadow.
            var hidden = new List<Renderer>();
            if (hideCharacters.Value)
                foreach (string typeName in new[] { "UnityCharacter", "CharacterShadow" })
                {
                    Type t = Game.Find(typeName);
                    if (t == null) continue;
                    foreach (UnityEngine.Object o in UnityEngine.Object.FindObjectsOfType(t))
                    {
                        Component c = o as Component;
                        if (c == null) continue;
                        foreach (Renderer r in c.GetComponentsInChildren<Renderer>())
                            if (r.enabled) { r.enabled = false; hidden.Add(r); }
                    }
                }

            try
            {
                Bounds area;
                float floor = feet - 0.25f * heroHeight;
                if (!AreaToShoot(main, heroAt, heroHeight, room, cut, floor, out area)) { MelonLogger.Warning("MapCamera: nothing to photograph"); return; }
                Shoot(main, area, room, cut, floor, heroHeight, heroAt);
            }
            finally
            {
                foreach (Renderer r in hidden) if (r != null) r.enabled = true;
            }
        }

        private static Camera MainCamera()
        {
            foreach (Camera c in Camera.allCameras) if (c.name == "a main") return c;
            return Camera.main;
        }

        private static Transform Hero()
        {
            try
            {
                object scene = Game.Invoke(null, Game.Find("mloop"), "GetMainScene");
                object chara = scene != null ? Game.Invoke(scene, null, "GetControlChara") : null;
                Component unity = chara != null ? Game.TryGet(chara, "unityCharacter") as Component : null;
                return unity != null ? unity.transform : null;
            }
            catch (Exception) { return null; }
        }

        // The ground area of everything the game camera can draw, without sky domes and other giant backdrops.
        private bool AreaToShoot(Camera main, Vector3 heroAt, float heroHeight, bool room, float cut, float floor, out Bounds area)
        {
            area = new Bounds();
            var boxes = new List<Bounds>();
            var names = new List<string>();
            float reach = radius.Value > 0f ? radius.Value * heroHeight : float.MaxValue;
            foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy || (main.cullingMask & (1 << r.gameObject.layer)) == 0) continue;
                if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                Bounds b = r.bounds;
                if (room && (b.min.y > cut || b.max.y < floor)) continue;
                if (Flat(b.center - heroAt) > reach) continue;
                boxes.Add(b);
                names.Add(r.name);
            }
            if (boxes.Count == 0) return false;
            var sizes = new List<float>();
            foreach (Bounds b in boxes) sizes.Add(Mathf.Max(b.size.x, b.size.z));
            sizes.Sort();
            float limit = Mathf.Max(sizes[(int)(sizes.Count * 0.95f)] * 4f, heroHeight * 20f);
            bool any = false;
            int dropped = 0;
            for (int i = 0; i < boxes.Count; i++)
            {
                Bounds b = boxes[i];
                if (Mathf.Max(b.size.x, b.size.z) > limit)
                {
                    if (dropped++ < 8) MelonLogger.Msg(string.Format("MapCamera: left out {0} ({1:0}x{2:0}), too big to be ground", names[i], b.size.x, b.size.z));
                    continue;
                }
                if (!any) { area = b; any = true; } else area.Encapsulate(b);
            }
            if (radius.Value > 0f)
            {
                Vector3 min = area.min, max = area.max;
                min.x = Mathf.Max(min.x, heroAt.x - reach); max.x = Mathf.Min(max.x, heroAt.x + reach);
                min.z = Mathf.Max(min.z, heroAt.z - reach); max.z = Mathf.Min(max.z, heroAt.z + reach);
                area.SetMinMax(min, max);
            }
            MelonLogger.Msg(string.Format("MapCamera: {0} objects, area {1:0.0} x {2:0.0} (hero height {3:0.00}), heights {4:0.0} to {5:0.0}{6}",
                boxes.Count - dropped, area.size.x, area.size.z, heroHeight, area.min.y, area.max.y,
                room ? string.Format(", cut at {0:0.0}", cut) : ""));
            return any && area.size.x > 0.01f && area.size.z > 0.01f;
        }

        private static float Flat(Vector3 v) { return Mathf.Sqrt(v.x * v.x + v.z * v.z); }

        private void Shoot(Camera main, Bounds area, bool room, float cut, float floor, float heroHeight, Vector3 heroAt)
        {
            const int Tile = 2048;
            int longSide = Mathf.Clamp(resolution.Value, 256, 16384);
            float ppu = longSide / Mathf.Max(area.size.x, area.size.z);
            int width = Mathf.Max(1, Mathf.CeilToInt(area.size.x * ppu)), height = Mathf.Max(1, Mathf.CeilToInt(area.size.z * ppu));
            float tileWorld = Tile / ppu;
            int tilesX = (width + Tile - 1) / Tile, tilesY = (height + Tile - 1) / Tile;
            float top = room ? cut : area.max.y + heroHeight;
            float depth = room ? top - floor : top - area.min.y + heroHeight;

            GameObject go = new GameObject("MapCamera");
            Camera cam = go.AddComponent<Camera>();
            cam.CopyFrom(main);
            cam.enabled = false;
            cam.orthographic = true;
            cam.orthographicSize = tileWorld / 2f;
            cam.aspect = 1f;
            cam.rect = new Rect(0, 0, 1, 1);
            cam.layerCullDistances = new float[32];
            cam.useOcclusionCulling = false;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, transparent.Value ? 0f : 1f);
            cam.nearClipPlane = Mathf.Max(0.001f, heroHeight * 0.01f);
            cam.farClipPlane = depth + cam.nearClipPlane;
            go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);

            bool fog = RenderSettings.fog;
            float lodBias = QualitySettings.lodBias, shadowDistance = QualitySettings.shadowDistance;
            int maxLod = QualitySettings.maximumLODLevel;
            RenderTexture rt = new RenderTexture(Tile, Tile, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = Mathf.Clamp(antiAlias.Value, 1, 8);
            Texture2D read = new Texture2D(Tile, Tile, TextureFormat.RGBA32, false);
            RenderTexture previous = RenderTexture.active;
            byte[] canvas = new byte[(long)width * height * 4];
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                RenderSettings.fog = false;
                QualitySettings.lodBias = 100f;
                QualitySettings.maximumLODLevel = 0;
                QualitySettings.shadowDistance = Mathf.Max(shadowDistance, depth + tileWorld * 2f);
                cam.targetTexture = rt;
                for (int ty = 0; ty < tilesY; ty++)
                    for (int tx = 0; tx < tilesX; tx++)
                    {
                        // Canvas rows run top down from the area's far (+Z) edge; a render texture's rows run bottom up.
                        float cx = area.min.x + (tx + 0.5f) * tileWorld, cz = area.max.z - (ty + 0.5f) * tileWorld;
                        go.transform.position = new Vector3(cx, top, cz);
                        cam.Render();
                        RenderTexture.active = rt;
                        read.ReadPixels(new Rect(0, 0, Tile, Tile), 0, 0);
                        read.Apply();
                        byte[] px = read.GetRawTextureData();
                        int x0 = tx * Tile, y0 = ty * Tile;
                        int cols = Mathf.Min(Tile, width - x0), rows = Mathf.Min(Tile, height - y0);
                        for (int row = 0; row < rows; row++)
                        {
                            int srcRow = Tile - 1 - row;
                            Buffer.BlockCopy(px, srcRow * Tile * 4, canvas, ((y0 + row) * width + x0) * 4, cols * 4);
                        }
                    }
            }
            finally
            {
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
            if (!transparent.Value) for (int i = 3; i < canvas.Length; i += 4) canvas[i] = 255;

            string map = "";
            try { map = "_map" + Convert.ToInt32(Game.Invoke(null, Game.Find("dq_mapjump"), "GetMainMapNo")); } catch (Exception) { }
            string dir = Path.Combine(outDir, "photos");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, (room ? "room" : "top") + map + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + width + "x" + height + ".png");
            MelonLogger.Msg(string.Format("MapCamera: rendered {0}x{1} in {2} tiles ({3} ms, {4:0.00} px per unit), saving {5}",
                width, height, tilesX * tilesY, watch.ElapsedMilliseconds, ppu, Path.GetFileName(file)));
            // Where the picture sits in the world, so it can be lined up with the game's own maps and the live map later.
            File.WriteAllText(Path.ChangeExtension(file, ".txt"), string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "picture {0}x{1}, {2:0.####} px per unit, image top = +Z, right = +X\r\nworld x {3:0.###} to {4:0.###}\r\nworld z {5:0.###} to {6:0.###}\r\n" +
                "camera height {7:0.###}, depth {8:0.###}\r\nhero at {9:0.###}, {10:0.###}, {11:0.###} (height {12:0.###})\r\n",
                width, height, ppu, area.min.x, area.min.x + width / ppu, area.max.z - height / ppu, area.max.z, top, depth,
                heroAt.x, heroAt.y, heroAt.z, heroHeight));
            encoding = 1;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    var w = System.Diagnostics.Stopwatch.StartNew();
                    PngWriter.Write(file, canvas, width, height);
                    MelonLogger.Msg("MapCamera: saved " + Path.GetFileName(file) + " (" + (new FileInfo(file).Length / 1024) + " KB, " + w.ElapsedMilliseconds + " ms)");
                }
                catch (Exception e) { MelonLogger.Error("MapCamera: saving failed: " + e.Message); }
                finally { encoding = 0; }
            });
        }
    }

    // Reflection into the game's Assembly-CSharp, which this tool does not reference at build time.
    internal static class Game
    {
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        private static readonly Dictionary<string, Type> types = new Dictionary<string, Type>();

        public static Type Find(string name)
        {
            Type found;
            if (types.TryGetValue(name, out found)) return found;
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                string n = asm.GetName().Name;
                if (n != "Assembly-CSharp" && n != "Assembly-CSharp-firstpass") continue;
                found = asm.GetType(name);
                if (found != null) break;
            }
            types[name] = found;
            return found;
        }

        public static object Invoke(object target, Type type, string name)
        {
            for (Type t = target != null ? target.GetType() : type; t != null; t = t.BaseType)
            {
                MethodInfo m = t.GetMethod(name, All | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
                if (m != null) return m.Invoke(m.IsStatic ? null : target, null);
            }
            throw new MissingMethodException(name);
        }

        // A property or field by name, or null.
        public static object TryGet(object target, string name)
        {
            try
            {
                for (Type t = target.GetType(); t != null; t = t.BaseType)
                {
                    PropertyInfo p = t.GetProperty(name, All | BindingFlags.DeclaredOnly);
                    if (p != null && p.GetIndexParameters().Length == 0) return p.GetValue(target, null);
                    FieldInfo f = t.GetField(name, All | BindingFlags.DeclaredOnly);
                    if (f != null) return f.GetValue(target);
                }
            }
            catch (Exception) { }
            return null;
        }

        public static object TryStatic(Type type, string name)
        {
            if (type == null) return null;
            try
            {
                FieldInfo f = type.GetField(name, All);
                if (f != null && f.IsStatic) return f.GetValue(null);
                PropertyInfo p = type.GetProperty(name, All);
                if (p != null) return p.GetValue(null, null);
            }
            catch (Exception) { }
            return null;
        }
    }

    // A plain PNG writer (RGBA, rows top down) that streams, so photos bigger than Unity's texture limit can be saved.
    internal static class PngWriter
    {
        private static uint[] crcTable;

        public static void Write(string path, byte[] rgba, int width, int height)
        {
            using (var file = new FileStream(path, FileMode.Create, FileAccess.Write))
            {
                file.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);
                var ihdr = new byte[13];
                BigEndian(ihdr, 0, (uint)width);
                BigEndian(ihdr, 4, (uint)height);
                ihdr[8] = 8; ihdr[9] = 6;
                Chunk(file, "IHDR", ihdr, ihdr.Length);

                using (var data = new MemoryStream())
                {
                    data.WriteByte(0x78); data.WriteByte(0x9C);
                    uint a = 1, b = 0;
                    using (var deflate = new System.IO.Compression.DeflateStream(data, System.IO.Compression.CompressionMode.Compress, true))
                    {
                        var row = new byte[width * 4 + 1];
                        for (int y = 0; y < height; y++)
                        {
                            Buffer.BlockCopy(rgba, y * width * 4, row, 1, width * 4);
                            for (int i = 0; i < row.Length; i++) { a = (a + row[i]) % 65521; b = (b + a) % 65521; }
                            deflate.Write(row, 0, row.Length);
                        }
                    }
                    var adler = new byte[4];
                    BigEndian(adler, 0, (b << 16) | a);
                    data.Write(adler, 0, 4);
                    byte[] all = data.GetBuffer();
                    int length = (int)data.Length;
                    const int Part = 1 << 20;
                    for (int offset = 0; offset < length; offset += Part)
                    {
                        int n = Math.Min(Part, length - offset);
                        var part = new byte[n];
                        Buffer.BlockCopy(all, offset, part, 0, n);
                        Chunk(file, "IDAT", part, n);
                    }
                }
                Chunk(file, "IEND", new byte[0], 0);
            }
        }

        private static void Chunk(Stream s, string type, byte[] data, int length)
        {
            var head = new byte[8];
            BigEndian(head, 0, (uint)length);
            for (int i = 0; i < 4; i++) head[4 + i] = (byte)type[i];
            s.Write(head, 0, 8);
            s.Write(data, 0, length);
            uint crc = 0xFFFFFFFF;
            crc = Crc(crc, head, 4, 4);
            crc = Crc(crc, data, 0, length);
            var tail = new byte[4];
            BigEndian(tail, 0, crc ^ 0xFFFFFFFF);
            s.Write(tail, 0, 4);
        }

        private static uint Crc(uint crc, byte[] data, int offset, int length)
        {
            if (crcTable == null)
            {
                var table = new uint[256];
                for (uint n = 0; n < 256; n++)
                {
                    uint c = n;
                    for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
                    table[n] = c;
                }
                crcTable = table;
            }
            for (int i = offset; i < offset + length; i++) crc = crcTable[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
            return crc;
        }

        private static void BigEndian(byte[] buffer, int offset, uint value)
        {
            buffer[offset] = (byte)(value >> 24);
            buffer[offset + 1] = (byte)(value >> 16);
            buffer[offset + 2] = (byte)(value >> 8);
            buffer[offset + 3] = (byte)value;
        }
    }
}
