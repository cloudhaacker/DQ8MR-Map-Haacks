using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    // What the fly-away learns about each place the first time the map opens there, so the next flights need no guessing:
    // - the size of the map's view at zoom 1 and the map picture's bounds, kept on disk (UserData/DualScreenBridge/flyaway.txt),
    //   so the camera aims at the exact view from the press on, even after a restart;
    // - the painted-ground picture, kept in memory for this session (the last 8 places), so the ground is down from the
    //   first frame of the flight and nothing pops in.
    internal static class PlaceMemory
    {
        internal sealed class Memo { public float KW, KH, G; public bool HasBounds; public Vector2 BMin, BMax; }
        internal sealed class Picture { public Texture2D Tex; public MapView View; public float Used; }

        private static readonly Dictionary<string, Memo> memos = new Dictionary<string, Memo>();
        private static readonly Dictionary<string, Picture> pictures = new Dictionary<string, Picture>();
        private static bool loaded;
        private const int MaxPictures = 8;

        private static string FilePath()
        {
            string dir = Path.Combine(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "UserData"), "DualScreenBridge");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "flyaway.txt");
        }

        private static void Load()
        {
            if (loaded) return;
            loaded = true;
            try
            {
                string p = FilePath();
                if (!File.Exists(p)) return;
                foreach (string line in File.ReadAllLines(p))
                {
                    string[] f = line.Split(' ');
                    if (f.Length < 9) continue;
                    Func<int, float> n = i => float.Parse(f[i], CultureInfo.InvariantCulture);
                    memos[f[0]] = new Memo { KW = n(1), KH = n(2), G = n(3), HasBounds = f[8] == "1", BMin = new Vector2(n(4), n(5)), BMax = new Vector2(n(6), n(7)) };
                }
                MelonLogger.Msg("map key: the fly-away knows " + memos.Count + " places");
            }
            catch (Exception e) { MelonLogger.Msg("map key: could not read flyaway.txt: " + e.Message); }
        }

        public static Memo Get(string key)
        {
            Load();
            Memo m;
            return key != null && memos.TryGetValue(key, out m) ? m : null;
        }

        public static void Put(string key, Memo m)
        {
            Load();
            if (key == null) return;
            Memo old;
            if (memos.TryGetValue(key, out old) && Mathf.Abs(old.KW - m.KW) < 0.01f * m.KW && Mathf.Abs(old.KH - m.KH) < 0.01f * m.KH
                && old.HasBounds == m.HasBounds && (old.BMin - m.BMin).magnitude < 0.5f && (old.BMax - m.BMax).magnitude < 0.5f) return;
            memos[key] = m;
            try
            {
                var lines = new List<string>();
                foreach (var kv in memos)
                    lines.Add(string.Format(CultureInfo.InvariantCulture, "{0} {1:0.###} {2:0.###} {3:0.####} {4:0.##} {5:0.##} {6:0.##} {7:0.##} {8}",
                        kv.Key, kv.Value.KW, kv.Value.KH, kv.Value.G, kv.Value.BMin.x, kv.Value.BMin.y, kv.Value.BMax.x, kv.Value.BMax.y, kv.Value.HasBounds ? 1 : 0));
                File.WriteAllLines(FilePath(), lines.ToArray());
                MelonLogger.Msg("map key: remembered " + key + " for the next flights");
            }
            catch (Exception e) { MelonLogger.Msg("map key: could not write flyaway.txt: " + e.Message); }
        }

        // 0.21.0: areas the hero has mapped (towns and caves; the field has its picture). Places known from before count too.
        private static HashSet<string> mapped;
        private static string MappedPath() { return Path.Combine(Path.GetDirectoryName(FilePath()), "mapped.txt"); }

        public static bool Mapped(string area)
        {
            Load();
            if (mapped == null)
            {
                mapped = new HashSet<string>();
                try { if (File.Exists(MappedPath())) foreach (string l in File.ReadAllLines(MappedPath())) if (l.Trim().Length > 0) mapped.Add(l.Trim()); }
                catch (Exception e) { MelonLogger.Msg("map key: could not read mapped.txt: " + e.Message); }
            }
            if (mapped.Contains(area)) return true;
            foreach (string key in memos.Keys) if (key == area || key.StartsWith(area + "_")) return true;
            return false;
        }

        public static void SetMapped(string area)
        {
            if (mapped == null || !mapped.Add(area)) return;
            try { File.WriteAllLines(MappedPath(), new List<string>(mapped).ToArray()); }
            catch (Exception e) { MelonLogger.Msg("map key: could not write mapped.txt: " + e.Message); }
        }

        public static Picture GetPicture(string key)
        {
            Picture p;
            if (key == null || !pictures.TryGetValue(key, out p) || p.Tex == null) return null;
            p.Used = Time.unscaledTime;
            return p;
        }

        public static void PutPicture(string key, Texture2D tex, MapView view)
        {
            if (key == null) return;
            Picture old;
            if (pictures.TryGetValue(key, out old) && old.Tex != null && old.Tex != tex) UnityEngine.Object.Destroy(old.Tex);
            pictures[key] = new Picture { Tex = tex, View = view, Used = Time.unscaledTime };
            while (pictures.Count > MaxPictures)
            {
                string oldest = null; float t = float.MaxValue;
                foreach (var kv in pictures) if (kv.Value.Used < t) { t = kv.Value.Used; oldest = kv.Key; }
                if (oldest == null) break;
                if (pictures[oldest].Tex != null) UnityEngine.Object.Destroy(pictures[oldest].Tex);
                pictures.Remove(oldest);
            }
        }

        public static void Forget(string key)
        {
            Picture p;
            if (key == null || !pictures.TryGetValue(key, out p)) return;
            pictures.Remove(key);
            if (p.Tex != null) UnityEngine.Object.Destroy(p.Tex);
        }

        // ---- Saved pictures (opt-in: SaveMapPictures) -------------------------------------------------------------------------
        // Each picture is saved at full size (half size before 0.10.1), compressed, in UserData/DualScreenBridge/flyaway/<key>.map (about 1-2 MB each),
        // written on a worker thread so the flight never waits. On arriving in a place its saved picture is read in the
        // background, so the painted map is ready before the first press, even after a restart.
        public static bool SaveEnabled;
        private const uint Magic = 0x3248464D;   // "MFH2" (0.10.6: pictures without the hero's arrow)
        private const uint OldMagic = 0x4D484650; // "PFHM": 0.9.1-0.10.5 pictures, which have the arrow painted in
        private static readonly Queue<KeyValuePair<string, byte[]>> loadedRaw = new Queue<KeyValuePair<string, byte[]>>();
        private static readonly HashSet<string> loading = new HashSet<string>(), missing = new HashSet<string>();

        private static string PictureDir()
        {
            string dir = Path.Combine(Path.GetDirectoryName(FilePath()), "flyaway");
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static string PicturePath(string key) { return Path.Combine(PictureDir(), key + ".map"); }

        public static void Save(string key, Texture2D tex, MapView view)
        {
            if (!SaveEnabled || key == null || tex == null) return;
            try
            {
                int w = tex.width, h = tex.height; // full size (0.10.1): the painted map must stay as sharp as a fresh capture
                RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
                Graphics.Blit(tex, rt);
                RenderTexture was = RenderTexture.active;
                RenderTexture.active = rt;
                var small = new Texture2D(w, h, TextureFormat.RGBA32, false);
                small.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                RenderTexture.active = was;
                RenderTexture.ReleaseTemporary(rt);
                byte[] raw = small.GetRawTextureData();
                UnityEngine.Object.Destroy(small);
                string path = PicturePath(key);
                missing.Remove(key);
                System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        string tmp = path + ".tmp";
                        using (var fs = File.Create(tmp))
                        using (var bw = new BinaryWriter(fs))
                        {
                            bw.Write(Magic); bw.Write(w); bw.Write(h);
                            bw.Write(view.C.x); bw.Write(view.C.y); bw.Write(view.HalfW); bw.Write(view.HalfH); bw.Write(view.G);
                            using (var gz = new System.IO.Compression.GZipStream(fs, System.IO.Compression.CompressionMode.Compress, true))
                                gz.Write(raw, 0, raw.Length);
                        }
                        if (File.Exists(path)) File.Delete(path);
                        File.Move(tmp, path);
                    }
                    catch (Exception) { }
                });
                MelonLogger.Msg("map key: saving the painted map for " + key);
            }
            catch (Exception e) { MelonLogger.Msg("map key: could not save the painted map: " + e.Message); }
        }

        // Saving was just switched on: saves the pictures already held this session that aren't on disk yet.
        public static void SaveHeld()
        {
            int n = 0;
            foreach (var kv in new List<KeyValuePair<string, Picture>>(pictures))
            {
                if (kv.Value.Tex == null || File.Exists(PicturePath(kv.Key))) continue;
                Save(kv.Key, kv.Value.Tex, kv.Value.View);
                n++;
            }
            missing.Clear();
            if (n > 0) MelonLogger.Msg("map key: saving " + n + " painted map(s) already held this session");
        }

        // Starts reading a saved picture in the background (arriving in a place); Pump hands it over on the main thread.
        public static void Preload(string key)
        {
            if (!SaveEnabled || key == null || pictures.ContainsKey(key) || loading.Contains(key) || missing.Contains(key)) return;
            string path = PicturePath(key);
            if (!File.Exists(path)) { missing.Add(key); return; }
            loading.Add(key);
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                byte[] all = null;
                try { all = File.ReadAllBytes(path); } catch (Exception) { }
                lock (loadedRaw) loadedRaw.Enqueue(new KeyValuePair<string, byte[]>(key, all));
            });
        }

        // Reads a saved picture now (a press before the background read finished).
        public static Picture LoadNow(string key)
        {
            Picture p = GetPicture(key);
            if (p != null || !SaveEnabled || key == null || missing.Contains(key)) return p;
            string path = PicturePath(key);
            if (!File.Exists(path)) { missing.Add(key); return null; }
            try { Unpack(key, File.ReadAllBytes(path)); } catch (Exception) { }
            return GetPicture(key);
        }

        public static void Pump()
        {
            KeyValuePair<string, byte[]> item;
            while (true)
            {
                lock (loadedRaw) { if (loadedRaw.Count == 0) return; item = loadedRaw.Dequeue(); }
                loading.Remove(item.Key);
                if (item.Value != null && !pictures.ContainsKey(item.Key)) Unpack(item.Key, item.Value);
            }
        }

        private static void Unpack(string key, byte[] all)
        {
            try
            {
                using (var ms = new MemoryStream(all))
                using (var br = new BinaryReader(ms))
                {
                    uint magic = br.ReadUInt32();
                    if (magic == OldMagic)
                    {
                        br.Close();
                        try { File.Delete(PicturePath(key)); } catch (Exception) { }
                        missing.Add(key);
                        MelonLogger.Msg("map key: old picture for " + key + " (with the hero's arrow) dropped; the next map press there saves a clean one");
                        return;
                    }
                    if (magic != Magic) return;
                    int w = br.ReadInt32(), h = br.ReadInt32();
                    if (w < Screen.width * 0.75f)
                    {
                        // A half-size picture from 0.9.1-0.10.0: dropped, so the next press there captures a sharp one.
                        br.Close();
                        try { File.Delete(PicturePath(key)); } catch (Exception) { }
                        missing.Add(key);
                        MelonLogger.Msg("map key: old half-size picture for " + key + " dropped; the next map press there saves a full-size one");
                        return;
                    }
                    var view = new MapView { C = new Vector2(br.ReadSingle(), br.ReadSingle()), HalfW = br.ReadSingle(), HalfH = br.ReadSingle(), G = br.ReadSingle() };
                    byte[] raw = new byte[w * h * 4];
                    using (var gz = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionMode.Decompress))
                    {
                        int read = 0;
                        while (read < raw.Length) { int n = gz.Read(raw, read, raw.Length - read); if (n <= 0) break; read += n; }
                    }
                    var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                    tex.LoadRawTextureData(raw);
                    tex.Apply(false, false);
                    tex.wrapMode = TextureWrapMode.Clamp;
                    PutPicture(key, tex, view);
                    MelonLogger.Msg("map key: painted map for " + key + " ready from disk");
                }
            }
            catch (Exception e) { MelonLogger.Msg("map key: saved painted map for " + key + " unreadable: " + e.Message); }
        }

        // Deletes everything saved (pictures and remembered views).
        public static void ClearSaved()
        {
            mapped = null;
            try { if (File.Exists(MappedPath())) File.Delete(MappedPath()); } catch (Exception) { }
            try
            {
                string dir = Path.Combine(Path.GetDirectoryName(FilePath()), "flyaway");
                long bytes = 0; int files = 0;
                if (Directory.Exists(dir))
                {
                    foreach (string f in Directory.GetFiles(dir)) { bytes += new FileInfo(f).Length; files++; File.Delete(f); }
                }
                if (File.Exists(FilePath())) File.Delete(FilePath());
                memos.Clear(); missing.Clear();
                MelonLogger.Msg(string.Format("map key: cleared the fly-away's saved data ({0} pictures, {1:0.0} MB)", files, bytes / 1048576f));
            }
            catch (Exception e) { MelonLogger.Msg("map key: could not clear the saved data: " + e.Message); }
        }

        // Space the saved pictures take now.
        public static float SavedMegabytes()
        {
            try
            {
                string dir = Path.Combine(Path.GetDirectoryName(FilePath()), "flyaway");
                if (!Directory.Exists(dir)) return 0f;
                long b = 0;
                foreach (string f in Directory.GetFiles(dir)) b += new FileInfo(f).Length;
                return b / 1048576f;
            }
            catch (Exception) { return 0f; }
        }

        public static bool Holds(Texture2D tex)
        {
            foreach (var kv in pictures) if (kv.Value.Tex == tex) return true;
            return false;
        }
    }
}
