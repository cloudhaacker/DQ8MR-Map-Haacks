using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using MelonLoader;
using UnityEngine;

namespace MapCamera
{
    // 0.5.0, cloudhaacker's request: a survey that runs by itself and puts the hero in EVERY cell of the loaded map, in bounds
    // or not, so whatever the game loads near him (trees, rocks, mountain tops) is there when the cell is photographed.
    //
    // Shift + F6 starts it (and stops it). The hero is held in place every frame while he is out of bounds, so he no longer
    // falls through the world: he stands on the highest surface in the cell (or at his starting height over empty space).
    // Each cell: move him, wait for the game to load what is near him, photograph the cell straight down. Cells already taken
    // standing in them by the normal survey are skipped. Progress is saved in the survey folder (auto.txt), so stopping and
    // pressing Shift + F6 again carries on; after the last cell he goes back to where he started, the survey is stitched,
    // and the screen and the log say it is done.
    //
    // Exits, doors and story spots (the game's event points) would take him to another map, so he is never put on one: the
    // spot in the cell is moved off it, and if the whole cell is covered he stays where he is and the cell is photographed
    // from there. If the map changes anyway, the run stops, that cell is marked to skip, and the log says where.
    public partial class MapCameraMod
    {
        private MelonPreferences_Entry<float> autoWait;
        private bool autoOn, autoDq8, autoPinned;
        private string autoKey;
        private Vector3 autoHome, autoPin;
        private float autoFeet, autoHeight, autoNext, autoStarted, autoDoneUntil;
        private int autoIndex, autoKept, autoStartCount, autoSkippedEvents;
        private bool autoMoved;
        private readonly List<SurveyWant> autoCells = new List<SurveyWant>();
        private readonly HashSet<long> autoDone = new HashSet<long>();
        private readonly List<Vector4> autoEvents = new List<Vector4>();   // x, z, radius (world units)

        private void AutoPrefs(MelonPreferences_Category cat)
        {
            autoWait = cat.CreateEntry("AutoSurveyWaitSeconds", 0.5f, null, "Auto survey (Shift + survey key): how long to wait in each cell for the game to load what is near the hero", false, false, null);
        }

        private static bool Ctrl() { return Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl); }

        // 0.5.1, Ctrl + F6: every piece drawn in the survey cell the hero stands in, for the square patches in the 0.5.0 stitch
        // (flat, lighter ground tiles that run out over the sea near Farebury: stand-in low-detail tiles?).
        private void CellDump()
        {
            Camera main = MainCamera();
            if (main == null || Hero() == null) { MelonLogger.Msg("MapCamera: cell dump found no hero"); return; }
            float h, feet; Vector3 at;
            if (!EnsureBook(main, out h, out feet, out at)) return;
            float cell = book.Cell;
            int cx = Mathf.FloorToInt(at.x / cell), cz = Mathf.FloorToInt(at.z / cell);
            Rect r = new Rect(cx * cell, cz * cell, cell, cell);
            var chars = new HashSet<Renderer>();
            var tmp = new List<Renderer>();
            HideCharacters(tmp);
            foreach (Renderer x in tmp) { chars.Add(x); x.enabled = true; }
            int lodGroups = UnityEngine.Object.FindObjectsOfType<LODGroup>().Length;
            MelonLogger.Msg(string.Format(CultureInfo.InvariantCulture, "MapCamera: cell dump: cell {0},{1} ({2:0}..{3:0} x {4:0}..{5:0}), hero at {6:0.0},{7:0.0},{8:0.0}; {9} LOD groups in the scene; main camera at {10:0},{11:0},{12:0}",
                cx, cz, r.xMin, r.xMax, r.yMin, r.yMax, at.x, at.y, at.z, lodGroups, main.transform.position.x, main.transform.position.y, main.transform.position.z));
            int n = 0, shown = 0;
            foreach (Renderer rd in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (!rd.gameObject.activeInHierarchy || chars.Contains(rd) || rd is ParticleSystemRenderer) continue;
                Bounds b = rd.bounds;
                if (b.max.x < r.xMin || b.min.x > r.xMax || b.max.z < r.yMin || b.min.z > r.yMax) continue;
                string nm = rd.name.ToLowerInvariant();
                if (nm.StartsWith("_uidrawcall")) continue;
                n++;
                if (shown >= 200) continue;
                shown++;
                string path = rd.name; Transform p = rd.transform.parent;
                for (int i = 0; i < 4 && p != null; i++, p = p.parent) path = p.name + "/" + path;
                MeshFilter mf = rd.GetComponent<MeshFilter>();
                int verts = mf != null && mf.sharedMesh != null ? mf.sharedMesh.vertexCount : -1;
                Material m = rd.sharedMaterial;
                LODGroup lg = rd.GetComponentInParent<LODGroup>();
                MelonLogger.Msg(string.Format(CultureInfo.InvariantCulture,
                    "MapCamera: cell dump:   {0} [{1}] layer {2} {3} y {4:0.0}..{5:0.0} size {6:0}x{7:0} verts {8} mat '{9}' shader '{10}'{11}",
                    path, rd.GetType().Name, rd.gameObject.layer, rd.enabled ? "on" : "OFF", b.min.y, b.max.y, b.size.x, b.size.z, verts,
                    m != null ? m.name : "", m != null && m.shader != null ? m.shader.name : "", lg != null ? " LOD group " + lg.name : ""));
            }
            MelonLogger.Msg("MapCamera: cell dump: " + n + " pieces touch this cell" + (n > shown ? " (first " + shown + " listed)" : ""));
            surveyNote = "cell dump: " + n + " pieces in cell " + cx + "," + cz + " (see the log)";
        }

        private static bool Shift() { return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift); }

        // After SurveyUpdate (which leaves the survey key alone while Shift is held or the auto survey runs).
        private void AutoUpdate()
        {
            if (Pressed(surveyKey.Value) && Ctrl() && !autoOn) { CellDump(); return; }
            if (Pressed(surveyKey.Value))
            {
                if (autoOn) { AutoStop("stopped", true); return; }
                if (Shift()) { AutoStart(); return; }
            }
            if (!autoOn) return;
            AutoPin();
            if (Time.unscaledTime < autoNext) return;
            if (Time.timeScale == 0f) return;                 // a menu is open: wait
            if (InBattle()) { autoNext = Time.unscaledTime + 1f; return; }
            if (Place.Key() != autoKey)
            {
                if (autoIndex < autoCells.Count) { SurveyWant bad = autoCells[autoIndex]; AutoMark(bad, "map changed"); MelonLogger.Msg("MapCamera: auto survey: the map changed when the hero was put in cell " + bad.X + "," + bad.Z + "; that cell is marked to skip. Go back to where you were and press Shift+" + surveyKey.Value + " to carry on."); }
                AutoStop("the map changed", false);
                return;
            }
            if (surveyDaylight.Value) SurveyWorld.HoldMidday();
            Camera main = MainCamera();
            if (main == null || Hero() == null) return;

            if (autoIndex >= autoCells.Count) { AutoFinish(); return; }
            SurveyWant want = autoCells[autoIndex];
            if (!autoMoved)
            {
                AutoPlace(want);
                autoMoved = true;
                autoNext = Time.unscaledTime + Mathf.Clamp(autoWait.Value, 0.1f, 5f);
                return;
            }
            int before = book.Count;
            SurveyCell had = book.Get(want.X, want.Z);
            float hadLight = had != null ? had.Light : -1f; int hadQ = had != null ? had.Quality : 0;
            SurveyShoot(main, want, autoFeet, autoHeight);
            SurveyCell now = book.Get(want.X, want.Z);
            if (book.Count > before || (now != null && (now.Quality != hadQ || now.Light != hadLight))) autoKept++;
            AutoMark(want, "done");
            autoIndex++;
            autoMoved = false;
            autoNext = Time.unscaledTime + 0.05f;
            int left = autoCells.Count - autoIndex;
            float per = autoIndex > 0 ? (Time.unscaledTime - autoStarted) / autoIndex : 0.6f;
            surveyNote = string.Format(CultureInfo.InvariantCulture, "auto survey: cell {0} of {1}, {2} kept, about {3:0} min left  (Shift+{4} stops)",
                autoIndex, autoCells.Count, autoKept, Mathf.Ceil(left * per / 60f), surveyKey.Value);
        }

        public override void OnLateUpdate()
        {
            try { if (autoOn) AutoPin(); } catch (Exception) { }
        }

        private void AutoStart()
        {
            if (Time.timeScale == 0f || InBattle() || !Walking()) { MelonLogger.Msg("MapCamera: auto survey only starts while you can walk"); return; }
            Camera main = MainCamera();
            object chara = ControlChara();
            Transform ht = Hero();
            if (main == null || chara == null || ht == null) { MelonLogger.Msg("MapCamera: auto survey found no hero"); return; }
            float h, feet; Vector3 at;
            if (!EnsureBook(main, out h, out feet, out at)) return;
            float cell = book.Cell;

            Bounds all; int pieces;
            if (!LoadedWorld(at, out all, out pieces)) { MelonLogger.Msg("MapCamera: auto survey: nothing loaded around the hero?"); return; }
            int x0 = Mathf.FloorToInt(all.min.x / cell), x1 = Mathf.FloorToInt(all.max.x / cell);
            int z0 = Mathf.FloorToInt(all.min.z / cell), z1 = Mathf.FloorToInt(all.max.z / cell);
            long total = (long)(x1 - x0 + 1) * (z1 - z0 + 1);
            if (total > 8000) { MelonLogger.Msg("MapCamera: auto survey: the loaded area is " + total + " cells, too many; not started"); return; }

            AutoLoadDone();
            autoCells.Clear();
            int alreadyStood = 0, alreadyDone = 0;
            for (int z = z0; z <= z1; z++)
            {
                bool back = ((z - z0) & 1) == 1;   // snake: east on one row, west on the next
                for (int i = 0; i <= x1 - x0; i++)
                {
                    int x = back ? x1 - i : x0 + i;
                    SurveyCell have = book.Get(x, z);
                    if (have != null && have.Quality >= 2 && have.Light >= book.DarkLimit() && File.Exists(book.MaskFile(x, z)) && File.Exists(book.SeaFile(x, z))) { alreadyStood++; continue; }
                    if (autoDone.Contains(SurveyBook.Id(x, z))) { alreadyDone++; continue; }
                    autoCells.Add(new SurveyWant { X = x, Z = z, Quality = 2 });
                }
            }
            if (autoCells.Count == 0 && alreadyDone > 0)
            {
                // Everything was visited on an earlier run: start over (the shots kept stay; only better ones replace them).
                MelonLogger.Msg("MapCamera: auto survey: every cell here was visited on an earlier run; starting a fresh pass");
                autoDone.Clear();
                try { File.Delete(AutoFile()); } catch (Exception) { }
                AutoStart();
                return;
            }

            autoEvents.Clear();
            try { EventZones(all, h); } catch (Exception e) { MelonLogger.Msg("MapCamera: auto survey: event points not read (" + (e.InnerException ?? e).Message + "); the map-change check still protects the run"); }

            Vector3 cpos = HeroPosition(chara);
            Vector3 wpos = ht.position;
            autoDq8 = (cpos - wpos).magnitude > 1f && (new Vector3(wpos.x * -20f, wpos.y * 20f, wpos.z * 20f) - cpos).magnitude < (cpos - wpos).magnitude;
            autoHome = wpos;
            autoPin = wpos;
            autoPinned = false;
            autoFeet = feet;
            autoHeight = h;
            autoKey = Place.Key();
            autoIndex = 0;
            autoKept = 0;
            autoSkippedEvents = 0;
            autoMoved = false;
            autoStartCount = book.Count;
            autoStarted = Time.unscaledTime;
            autoNext = Time.unscaledTime;
            autoOn = true;
            if (surveyNoFights.Value) SurveyWorld.BlockFights();
            SurveyWorld.NoFights = true;
            float est = autoCells.Count * (Mathf.Clamp(autoWait.Value, 0.1f, 5f) + 0.15f);
            surveyNote = string.Format("auto survey: {0} cells to visit, about {1:0} min", autoCells.Count, Mathf.Ceil(est / 60f));
            MelonLogger.Msg(string.Format(CultureInfo.InvariantCulture,
                "MapCamera: auto survey started in {0}: loaded area {1:0}x{2:0} units ({3} pieces), cells {4}..{5} x {6}..{7} = {8}; {9} to visit, {10} already taken standing in them, {11} visited on an earlier run; {12} event points kept clear of; about {13:0} min. Shift+{14} stops.",
                book.Folder, all.size.x, all.size.z, pieces, x0, x1, z0, z1, total, autoCells.Count, alreadyStood, alreadyDone, autoEvents.Count, Mathf.Ceil(est / 60f), surveyKey.Value));
        }

        private void AutoFinish()
        {
            int newCells = book.Count - autoStartCount;
            float mins = (Time.unscaledTime - autoStarted) / 60f;
            AutoStop("done", true);
            string msg = string.Format(CultureInfo.InvariantCulture, "auto survey DONE: {0} cells visited in {1:0} min, {2} kept ({3} new); {4} cells in {5}. Stitching now...",
                autoCells.Count, mins, autoKept, newCells, book.Count, book.Folder);
            MelonLogger.Msg("MapCamera: " + msg + (autoSkippedEvents > 0 ? " (" + autoSkippedEvents + " cells photographed from beside them, as exits or story spots fill them)" : ""));
            surveyNote = msg;
            autoDoneUntil = Time.unscaledTime + 120f;
            StitchStart(null);
        }

        private void AutoStop(string why, bool goHome)
        {
            autoOn = false;
            autoPinned = false;
            if (goHome)
            {
                object chara = ControlChara();
                if (chara != null && SetHeroPosition(chara, autoDq8 ? ToDq8(autoHome) : autoHome))
                {
                    Transform ht = Hero();
                    if (ht != null) ht.position = autoHome;
                }
            }
            if (!surveyOn) { SurveyWorld.ReleaseClock(); SurveyWorld.NoFights = false; }
            else SurveyWorld.NoFights = surveyNoFights.Value;
            if (why != "done")
            {
                surveyNote = "auto survey " + why + " at cell " + autoIndex + " of " + autoCells.Count + "; Shift+" + surveyKey.Value + " carries on";
                autoDoneUntil = Time.unscaledTime + 30f;
                MelonLogger.Msg("MapCamera: " + surveyNote + (goHome ? " (hero put back where he started)" : ""));
            }
        }

        private static Vector3 ToDq8(Vector3 w) { return new Vector3(w.x * -20f, w.y * 20f, w.z * 20f); }

        // Holds the hero where we put him: past the invisible walls there is no floor, and the game would let him fall.
        private void AutoPin()
        {
            if (!autoPinned) return;
            Transform ht = Hero();
            if (ht == null) return;
            if ((ht.position - autoPin).sqrMagnitude < 0.0001f) return;
            object chara = ControlChara();
            if (chara != null) SetHeroPosition(chara, autoDq8 ? ToDq8(autoPin) : autoPin);
            ht.position = autoPin;
        }

        private void AutoPlace(SurveyWant want)
        {
            float cell = book.Cell;
            float cx = (want.X + 0.5f) * cell, cz = (want.Z + 0.5f) * cell;
            // The middle of the cell, else spots around it, clear of every exit, door and story spot.
            Vector2 spot = Vector2.zero; bool found = false;
            float[] offs = { 0f, 0.3f, -0.3f, 0.45f, -0.45f };
            foreach (float oz in offs)
            {
                foreach (float ox in offs)
                {
                    Vector2 p = new Vector2(cx + ox * cell, cz + oz * cell);
                    if (!NearEvent(p)) { spot = p; found = true; break; }
                }
                if (found) break;
            }
            if (!found) { autoSkippedEvents++; return; }   // stays where he is; the cell is photographed from there

            float y = autoHome.y;
            RaycastHit[] hits = Physics.RaycastAll(new Vector3(spot.x, autoHome.y + 5000f, spot.y), Vector3.down, 20000f, ~0, QueryTriggerInteraction.Ignore);
            bool hit = false;
            foreach (RaycastHit rh in hits) if (!hit || rh.point.y > y) { y = rh.point.y; hit = true; }
            if (!hit) { Vector3 g; if (GroundAt(new Vector3(spot.x, autoHome.y, spot.y), out g)) y = g.y; }
            autoPin = new Vector3(spot.x, y, spot.y);
            autoPinned = true;
            AutoPin();
        }

        private bool NearEvent(Vector2 p)
        {
            foreach (Vector4 e in autoEvents)
            {
                float dx = p.x - e.x, dz = p.y - e.y;
                if (dx * dx + dz * dz < e.z * e.z) return true;
            }
            return false;
        }

        // ---- progress file: cells already visited by the auto survey in this place ----

        private string AutoFile() { return Path.Combine(book.Dir, "auto.txt"); }

        private void AutoLoadDone()
        {
            autoDone.Clear();
            try
            {
                if (!File.Exists(AutoFile())) return;
                foreach (string line in File.ReadAllLines(AutoFile()))
                {
                    string[] f = line.Split(' ');
                    int x, z;
                    if (f.Length >= 2 && int.TryParse(f[0], out x) && int.TryParse(f[1], out z)) autoDone.Add(SurveyBook.Id(x, z));
                }
            }
            catch (Exception e) { MelonLogger.Msg("MapCamera: auto survey progress not read: " + e.Message); }
        }

        private void AutoMark(SurveyWant w, string what)
        {
            autoDone.Add(SurveyBook.Id(w.X, w.Z));
            try { File.AppendAllText(AutoFile(), w.X + " " + w.Z + " " + what.Replace(' ', '_') + "\r\n"); } catch (Exception) { }
        }

        // ---- what is loaded ----

        // Every drawn piece that isn't a character, sky, the far backdrop, UI, ours, or the sea plane.
        private static bool LoadedWorld(Vector3 at, out Bounds all, out int pieces)
        {
            var chars = new HashSet<Renderer>();
            var tmp = new List<Renderer>();
            HideCharacters(tmp);
            foreach (Renderer r in tmp) { chars.Add(r); r.enabled = true; }
            all = new Bounds(); pieces = 0;
            bool any = false;
            foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy || chars.Contains(r) || r is SkinnedMeshRenderer || r is ParticleSystemRenderer) continue;
                if (r.gameObject.layer == 5 || r.gameObject.layer >= 30) continue;
                string n = r.name.ToLowerInvariant();
                if (n.StartsWith("back") || n.Contains("farthest") || n.Contains("sky") || n.StartsWith("_uidrawcall") || n.StartsWith("mapcamera") || n.StartsWith("maphaacks")) continue;
                Bounds b = r.bounds;
                if (b.size.x > 5000f || b.size.z > 5000f) continue;
                pieces++;
                if (!any) { all = b; any = true; } else all.Encapsulate(b);
            }
            return any;
        }

        // The game's event points (exits, doors, story spots) in this map, as circles to keep the hero out of.
        // dq_main.ActiveScene -> CScene.Map[] -> CSceneMap.Map (CMap) -> FuncPointMngr, and each CMapParts in CMap.MapPartsList.
        private void EventZones(Bounds area, float heroHeight)
        {
            Type fpType = Game.Find("FP_TYPE"), conv = Game.Find("Conversion");
            if (fpType == null) return;
            object evType = Enum.Parse(fpType, "EVENT");
            MethodInfo toUnity = conv != null ? conv.GetMethod("DQ8ToUnityPos", new[] { typeof(Vector3) }) : null;
            var seen = new HashSet<object>();
            float margin = Mathf.Max(3f, heroHeight * 2f);
            Bounds wide = area; wide.Expand(new Vector3(200f, 0f, 200f));

            Action<object> scan = null;
            scan = mngr =>
            {
                if (mngr == null || !seen.Add(mngr)) return;
                MethodInfo start = mngr.GetType().GetMethod("GetStart", new[] { fpType });
                MethodInfo get = mngr.GetType().GetMethod("Get", Type.EmptyTypes);
                MethodInfo end = mngr.GetType().GetMethod("GetEnd", Type.EmptyTypes);
                if (start == null || get == null || end == null) return;
                start.Invoke(mngr, new[] { evType });
                try
                {
                    object fp; int guard = 0;
                    while ((fp = get.Invoke(mngr, null)) != null && guard++ < 4000)
                    {
                        Vector3 p, sc;
                        try { p = (Vector3)Game.Invoke(fp, null, "GetFuncPos"); sc = (Vector3)Game.Invoke(fp, null, "GetFuncScale"); }
                        catch (Exception) { continue; }
                        Vector3 up = p, us = sc;
                        if (!wide.Contains(new Vector3(p.x, wide.center.y, p.z)) && toUnity != null)
                        {
                            up = (Vector3)toUnity.Invoke(null, new object[] { p });
                            Vector3 u2 = (Vector3)toUnity.Invoke(null, new object[] { p + sc });
                            us = new Vector3(Mathf.Abs(u2.x - up.x), 0f, Mathf.Abs(u2.z - up.z));
                        }
                        if (!wide.Contains(new Vector3(up.x, wide.center.y, up.z))) continue;
                        float r = Mathf.Max(Mathf.Abs(us.x), Mathf.Abs(us.z)) + margin;
                        autoEvents.Add(new Vector4(up.x, up.z, Mathf.Min(r, 60f), 0f));
                    }
                }
                finally { end.Invoke(mngr, null); }
            };

            object scene = Game.TryStatic(Game.Find("dq_main"), "ActiveScene");
            Array maps = scene != null ? Game.TryGet(scene, "Map") as Array : null;
            if (maps == null) { MelonLogger.Msg("MapCamera: auto survey: no scene maps found for event points"); return; }
            foreach (object sm in maps)
            {
                if (sm == null) continue;
                object cmap = Game.TryGet(sm, "Map");
                if (cmap == null) continue;
                scan(Game.TryGet(cmap, "FuncPointMngr"));
                Array parts = Game.TryGet(cmap, "MapPartsList") as Array;
                if (parts == null) continue;
                foreach (object head in parts)
                {
                    object node = head; int g = 0;
                    var vis = new HashSet<object>();
                    while (node != null && vis.Add(node) && g++ < 5000)
                    {
                        object mp = Game.TryGet(node, "data");
                        if (mp != null) scan(Game.TryGet(mp, "FuncPointMngr"));
                        MethodInfo nx = node.GetType().GetMethod("GetNext", BindingFlags.Public | BindingFlags.Instance);
                        node = nx != null ? nx.Invoke(node, null) : null;
                    }
                }
            }
        }
    }
}
