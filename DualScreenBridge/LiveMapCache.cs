using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    // Phase 2 test: what the live map learned from the hidden map copy (each town's art frame, which art goes with which map number,
    // the field place dots) is kept in UserData/DualScreenBridge/livecache.txt, so a later visit needs no copy at all.
    // With a file named DualScreenBridge.fast next to the game's exe, the copy is not built while the live map is on and already
    // knows the place; without it everything runs as in 0.7.6 (the cache is still written, and the timing lines still logged).
    internal static partial class LiveMap
    {
        public static bool On { get { return on; } }

        private static string cacheFile;
        private static string cachedPlaces;
        private static bool cacheLoaded;
        private static float shownSince = -1f;
        private static int timedMap = int.MinValue;
        // Whether the app said which town pictures it keeps (apps before the Phase 1 APK never do, and get every picture again).
        private static bool haveSeen;
        private static float haveWarnAt = -1f;
        // Maps that did not show without a copy this session: they get the copy again.
        private static readonly HashSet<int> fastFailed = new HashSet<int>();
        // The map whose copy was skipped on arrival; only such a map can fall back (in 0.7.9 Waterfall Cave L1 fell back while
        // its first copy was still being built, Dec 9).
        internal static int SkippedMap = int.MinValue;
        // Seconds the hero has been free to walk since the map changed (talks, menus, the title screen and save loads don't count).
        private static float freeWaited, lastTimingAt;

        private static void CacheLoad()
        {
            if (cacheLoaded) return;
            cacheLoaded = true;
            try
            {
                string dir = Path.Combine(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "UserData"), "DualScreenBridge");
                Directory.CreateDirectory(dir);
                cacheFile = Path.Combine(dir, "livecache.txt");
                if (!File.Exists(cacheFile)) return;
                var places = new System.Text.StringBuilder();
                int arts = 0, maps = 0;
                foreach (string line in File.ReadAllLines(cacheFile))
                {
                    string[] f = line.Split(' ');
                    if (f.Length == 8 && f[0] == "art")
                    {
                        var a = new TdArt
                        {
                            Name = f[1],
                            L = float.Parse(f[2], CultureInfo.InvariantCulture), T = float.Parse(f[3], CultureInfo.InvariantCulture),
                            R = float.Parse(f[4], CultureInfo.InvariantCulture), B = float.Parse(f[5], CultureInfo.InvariantCulture),
                            W = int.Parse(f[6]), H = int.Parse(f[7]),
                        };
                        tdArts[a.Name] = a;
                        arts++;
                    }
                    else if (f.Length == 3 && f[0] == "map") { tdMaps[int.Parse(f[1])] = f[2]; maps++; }
                    else if (f.Length == 5 && f[0] == "place") places.Append(line.Substring(6)).Append('\n');
                }
                if (places.Length > 0) SetPlaces(places.ToString());
                MelonLogger.Msg("live map: cache has " + arts + " town pictures for " + maps + " maps" + (cachedPlaces != null ? " and the field places" : ""));
            }
            catch (Exception e) { MelonLogger.Msg("live map: cache not read: " + e.Message); }
        }

        private static void CacheSave()
        {
            if (cacheFile == null) return;
            try
            {
                var sb = new System.Text.StringBuilder();
                sb.Append("# DualScreenBridge live map cache: delete this file to have everything measured again.\r\n");
                foreach (TdArt a in tdArts.Values)
                    sb.Append(string.Format(CultureInfo.InvariantCulture, "art {0} {1} {2} {3} {4} {5} {6}\r\n", a.Name, a.L, a.T, a.R, a.B, a.W, a.H));
                foreach (KeyValuePair<int, string> m in tdMaps) sb.Append("map " + m.Key + " " + m.Value + "\r\n");
                if (cachedPlaces != null)
                    foreach (string p in cachedPlaces.Split('\n')) if (p.Length > 0) sb.Append("place " + p + "\r\n");
                File.WriteAllText(cacheFile, sb.ToString());
            }
            catch (Exception e) { MelonLogger.Msg("live map: cache not written: " + e.Message); }
        }

        private static void SetPlaces(string text)
        {
            cachedPlaces = text;
            placeMaps = new List<int>();
            foreach (string p in text.Split('\n'))
            {
                int space = p.IndexOf(' '), mapNo;
                if (space > 0 && int.TryParse(p.Substring(0, space), out mapNo)) placeMaps.Add(mapNo);
            }
        }

        // Why the copy is not needed for this map right now, or null if it is.
        public static string SkipCopy(int map)
        {
            if (!on || fastFailed.Contains(map)) return null;
            CacheLoad();
            if (map == FieldMap)
            {
                if (need.Count > 0 || needCursor || needMarks) return null;
                if (needPlaces && cachedPlaces == null) return null;
                return "field, everything kept";
            }
            string name;
            if (!tdMaps.TryGetValue(map, out name) || !tdArts.ContainsKey(name)) return null;
            TdArt art = tdArts[name];
            int haveW, haveH;
            bool appHas = tdSent.Contains(name) || (tdHave.TryGetValue(name, out haveW) && tdHaveH.TryGetValue(name, out haveH) && haveW == art.W && haveH == art.H);
            return appHas ? "town art " + name + " kept" : null;
        }

        // Called with each live state: logs how long after a map change the hero's spot first showed for the new map.
        private static void Timing(int map, string state)
        {
            if (!haveSeen && haveWarnAt < 0f) haveWarnAt = Time.realtimeSinceStartup + 5f;
            if (!haveSeen && haveWarnAt > 0f && Time.realtimeSinceStartup > haveWarnAt)
            {
                haveWarnAt = 0f;
                MelonLogger.Warning("live map: the app never said which town pictures it keeps; it is older than the Phase 1 app (APK 2435854 or newer), so town pictures are sent again every session");
            }
            float now = Time.realtimeSinceStartup, step = Mathf.Min(now - lastTimingAt, 1f);
            lastTimingAt = now;
            if (map != timedMap) { timedMap = map; shownSince = now; freeWaited = 0f; return; }
            if (shownSince < 0f) return;
            float waited = now - shownSince;
            string detail;
            if (GameApi.PlayerFree(out detail) && !GameApi.InBattle()) freeWaited += step;
            if (state == null || state == "off" || state == lastState)
            {
                // In 0.7.8 this counted every second, so loading a save in the church (held in the priest's talk) gave up on fast mode there.
                if (BridgeMod.Fast && freeWaited > 5f && SkippedMap == map && !fastFailed.Contains(map))
                {
                    fastFailed.Add(map);
                    MelonLogger.Msg(string.Format(CultureInfo.InvariantCulture, "fast: map {0} not shown after {1:0.0} s of free walking ({2:0.0} s since the change) without a copy; building copies there again this session", map, freeWaited, waited));
                }
                return;
            }
            MelonLogger.Msg(string.Format(CultureInfo.InvariantCulture, "live map: map {0} shown {1:0.00} s after the map changed ({2})",
                map, waited, BridgeMod.Fast && SkipCopy(map) != null ? "fast, no copy" : "with the copy"));
            shownSince = -1f;
        }
    }
}
