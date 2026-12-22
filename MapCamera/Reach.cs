using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MelonLoader;
using UnityEngine;

namespace MapCamera
{
    // 0.4.0, cloudhaacker's question: is more of the world modelled past the invisible walls than we can walk to?
    // Ctrl + F4 "edge look": logs what the game has loaded around the hero right now (pieces grouped by their top object, how
    // far they reach from the hero in survey cells, how many pieces sit in each ring of cells), then photographs every survey
    // cell out to where the loaded world ends (at most 6 cells each way), not just the 3 x 3 around the hero like the normal
    // survey. The hero doesn't move. The cells go into the same survey folder, so Shift + F11 stitches them with the rest.
    public partial class MapCameraMod
    {
        private readonly List<SurveyWant> reachQueue = new List<SurveyWant>();
        private float reachNext;
        private int reachStartCount, reachAsked;

        private bool EnsureBook(Camera main, out float heroHeight, out float feet, out Vector3 heroAt)
        {
            HeroBody(main, out heroAt, out feet, out heroHeight);
            string key = Place.Key();
            if (book == null || key != bookKey)
            {
                bookKey = key;
                book = SurveyBook.Open(outDir, Place.Now(outDir), heroHeight, surveyCell.Value, surveyPpu.Value, cutHeights.Value);
                heroCell = long.MinValue;
                surveyQueue.Clear();
            }
            return book != null;
        }

        private void ReachUpdate()
        {
            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            if (ctrl && Pressed(moveKey.Value)) EdgeLook();
            if (reachQueue.Count == 0 || Time.unscaledTime < reachNext) return;
            reachNext = Time.unscaledTime + 0.2f;
            if (Time.timeScale == 0f || InBattle() || !Walking()) return;
            Camera main = MainCamera();
            if (main == null || Hero() == null) return;
            float h, feet; Vector3 at;
            if (!EnsureBook(main, out h, out feet, out at)) return;
            if (surveyDaylight.Value) SurveyWorld.HoldMidday();
            SurveyWant want = reachQueue[0];
            reachQueue.RemoveAt(0);
            SurveyShoot(main, want, feet, h);
            if (reachQueue.Count == 0)
                MelonLogger.Msg(string.Format("MapCamera: edge look: done; {0} of {1} cells kept (the rest were empty or no better than shots already kept); {2} cells in {3}. Shift+F11 stitches.",
                    book.Count - reachStartCount, reachAsked, book.Count, book.Folder));
        }

        private void EdgeLook()
        {
            if (Time.timeScale == 0f || InBattle() || !Walking()) { MelonLogger.Msg("MapCamera: edge look only works while you can walk"); return; }
            Camera main = MainCamera();
            if (main == null || Hero() == null) { MelonLogger.Msg("MapCamera: edge look found no hero"); return; }
            float h, feet; Vector3 at;
            if (!EnsureBook(main, out h, out feet, out at)) return;
            float cell = book.Cell;

            // What is loaded: every drawn piece that isn't a character, sky, the far backdrop, UI or ours.
            var chars = new HashSet<Renderer>();
            var tmp = new List<Renderer>();
            HideCharacters(tmp);                       // switches them off...
            foreach (Renderer r in tmp) { chars.Add(r); r.enabled = true; }   // ...so we know them; back on at once
            var groups = new Dictionary<string, KeyValuePair<int, Bounds>>();
            var rings = new int[40];
            Bounds all = new Bounds(); bool any = false;
            int pieces = 0, far = 0;
            foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy || chars.Contains(r) || r is SkinnedMeshRenderer || r is ParticleSystemRenderer) continue;
                if (r.gameObject.layer == 5 || r.gameObject.layer >= 30) continue;
                string n = r.name.ToLowerInvariant();
                if (n.StartsWith("back") || n.Contains("farthest") || n.Contains("sky") || n.StartsWith("_uidrawcall") || n.StartsWith("mapcamera") || n.StartsWith("maphaacks")) continue;
                Bounds b = r.bounds;
                if (b.size.x > 5000f || b.size.z > 5000f) continue;   // sea plane or similar
                pieces++;
                Transform root = r.transform.root;
                string g = root != null ? root.name : r.name;
                KeyValuePair<int, Bounds> kv;
                if (groups.TryGetValue(g, out kv)) { Bounds gb = kv.Value; gb.Encapsulate(b); groups[g] = new KeyValuePair<int, Bounds>(kv.Key + 1, gb); }
                else groups[g] = new KeyValuePair<int, Bounds>(1, b);
                if (!any) { all = b; any = true; } else all.Encapsulate(b);
                float dx = b.center.x - at.x, dz = b.center.z - at.z;
                int ring = Mathf.FloorToInt(Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz)) / cell);
                if (ring < rings.Length) rings[ring]++; else far++;
            }
            if (!any) { MelonLogger.Msg("MapCamera: edge look: nothing loaded around the hero?"); return; }
            float reachW = (at.x - all.min.x) / cell, reachE = (all.max.x - at.x) / cell, reachS = (at.z - all.min.z) / cell, reachN = (all.max.z - at.z) / cell;
            MelonLogger.Msg(string.Format(CultureInfo.InvariantCulture,
                "MapCamera: edge look at {0:0},{1:0},{2:0} (map {3}, cell {4:0.0} units): {5} pieces in {6} groups; the loaded world reaches {7:0.0} cells west, {8:0.0} east, {9:0.0} south, {10:0.0} north of the hero ({11:0}x{12:0} units)",
                at.x, at.y, at.z, Place.Key(), cell, pieces, groups.Count, reachW, reachE, reachS, reachN, all.size.x, all.size.z));
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < 12; i++) sb.Append(i).Append(':').Append(rings[i]).Append(' ');
            int more = far; for (int i = 12; i < rings.Length; i++) more += rings[i];
            MelonLogger.Msg("MapCamera: edge look: pieces by ring of cells from the hero (ring: count) " + sb + "12+:" + more);
            foreach (var kv in groups.OrderByDescending(x => x.Value.Value.size.x * x.Value.Value.size.z).Take(20))
            {
                Bounds b = kv.Value.Value;
                MelonLogger.Msg(string.Format(CultureInfo.InvariantCulture, "MapCamera: edge look:   {0}: {1} pieces, {2:0}x{3:0} units, centre {4:0},{5:0} ({6:0.0} cells from the hero)",
                    kv.Key, kv.Value.Key, b.size.x, b.size.z, b.center.x, b.center.z, Mathf.Max(Mathf.Abs(b.center.x - at.x), Mathf.Abs(b.center.z - at.z)) / cell));
            }

            // Photograph out to where it ends, at most 6 cells each way, nearest first.
            int cx = Mathf.FloorToInt(at.x / cell), cz = Mathf.FloorToInt(at.z / cell);
            int w = Mathf.Clamp(Mathf.CeilToInt(reachW), 1, 6), e = Mathf.Clamp(Mathf.CeilToInt(reachE), 1, 6), s = Mathf.Clamp(Mathf.CeilToInt(reachS), 1, 6), nn = Mathf.Clamp(Mathf.CeilToInt(reachN), 1, 6);
            reachQueue.Clear();
            for (int dz = -s; dz <= nn; dz++)
                for (int dx = -w; dx <= e; dx++)
                    reachQueue.Add(new SurveyWant { X = cx + dx, Z = cz + dz, Quality = 1 });
            reachQueue.Sort((a, b) => Mathf.Max(Mathf.Abs(a.X - cx), Mathf.Abs(a.Z - cz)).CompareTo(Mathf.Max(Mathf.Abs(b.X - cx), Mathf.Abs(b.Z - cz))));
            reachStartCount = book.Count; reachAsked = reachQueue.Count;
            MelonLogger.Msg(string.Format("MapCamera: edge look: photographing {0} cells ({1} west to {2} east, {3} south to {4} north); about {5:0} s, stand still", reachQueue.Count, w, e, s, nn, reachQueue.Count * 0.2f));
        }
    }
}
