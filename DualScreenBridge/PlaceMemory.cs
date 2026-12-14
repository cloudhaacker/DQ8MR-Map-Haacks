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

        public static bool Holds(Texture2D tex)
        {
            foreach (var kv in pictures) if (kv.Value.Tex == tex) return true;
            return false;
        }
    }
}
