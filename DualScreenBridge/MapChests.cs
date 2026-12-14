using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    // 0.10.7: chests on Masterpiece Reborn's full-width map (Phase 6).
    //
    // The chests come from MR's own chest option (DQ8MR.Mods.Toolkit.TreasureMarkers): its marker list, each with the chest's
    // position and two minimap icons, Unopened and Opened, of which MR shows the one that applies (neither when the option is
    // off). The bottom-screen live map reads the same list (LiveMapChests.cs).
    //
    // Each shown chest is placed with the same map sums as the hero's arrow (MapGeo.MuNow), then on screen with the view read
    // from MR's map every frame (MrMap.Read), so it follows zoom and pan. The picture is the live map's chest (ChestArt, style C):
    // solid when closed, grey and faded when opened. Drawn in our own overlay, under the fly-away's view: while the camera
    // flies up and down the 3D view covers them, so they appear with the map as it fades in and never on the preview.
    internal static class MapChests
    {
        private struct Spot { public Vector2 Mu; public bool Open; }

        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private static Type tm, miniMapType;
        private static FieldInfo markersList, modeField, ownerField, dngTexField, nameF, partF, floorF;
        private static MethodInfo whereM, buildM, clearM, interiorM;
        private static bool missing;
        private static readonly List<Spot> spots = new List<Spot>();
        private static readonly List<object> ours = new List<object>();   // markers we built ourselves (MR's option off)
        private static string oursKey;
        private static float nextRead;
        private static int logs;
        private static string lastLog;
        private static Texture2D closedTex, openTex;
        private static volatile byte[][] rgba;
        private static int drawing;

        // 0 off, 1 unopened only, 2 all (opened ones grey). Our own setting, apart from MR's "Chests on minimap".
        internal static int ModePref()
        {
            return MapKey.chestsPref != null ? Mathf.Clamp(MapKey.chestsPref.Value, 0, 2) : 2;
        }

        private static bool Load()
        {
            if (missing) return false;
            if (tm != null) return true;
            tm = GameApi.Find("DQ8MR.Mods.Toolkit.TreasureMarkers");
            Type marker = GameApi.Find("DQ8MR.Mods.Toolkit.TreasureMarkers+Marker");
            miniMapType = GameApi.Find("MiniMap");
            if (tm == null || marker == null || miniMapType == null) { missing = true; MelonLogger.Msg("map chests: no TreasureMarkers in this game version"); return false; }
            markersList = tm.GetField("_markers", All);
            modeField = tm.GetField("_mode", All);
            ownerField = tm.GetField("_owner", All);
            dngTexField = tm.GetField("DngTexName", All);
            whereM = tm.GetMethod("Where", All, null, new[] { marker }, null);
            clearM = tm.GetMethod("Clear", All, null, Type.EmptyTypes, null);
            interiorM = tm.GetMethod("Interior", All);
            foreach (MethodInfo m in tm.GetMethods(All)) if (m.Name == "Build" && m.GetParameters().Length == 5) buildM = m;
            nameF = marker.GetField("Name", All);
            partF = marker.GetField("Part", All);
            floorF = marker.GetField("Floor", All);
            if (markersList == null || whereM == null || buildM == null || clearM == null || nameF == null || partF == null || floorF == null)
            { missing = true; MelonLogger.Msg("map chests: TreasureMarkers has changed shape; no chests on the map"); return false; }
            return true;
        }

        private static int MrMode()
        {
            try { return Convert.ToInt32(GameApi.Invoke(null, tm, "get_Mode")); } catch (Exception) { return 0; }
        }

        // MiniMap is a plain object, not a Unity component (0.10.10 crashed asking Unity to find it): MR keeps the one it
        // used in TreasureMarkers._owner, and the game keeps it on its ButtonPanelWindow (field miniMap).
        private static object MiniMapNow()
        {
            object o = ownerField != null ? ownerField.GetValue(null) : null;
            if (o != null) return o;
            Type panel = GameApi.Find("ButtonPanelWindow");
            if (panel == null) return null;
            foreach (UnityEngine.Object w in UnityEngine.Object.FindObjectsOfType(panel))
            {
                object m = GameApi.GetField(w, null, "miniMap");
                if (m != null) return m;
            }
            return null;
        }

        // The chest list for this place. With MR's own minimap option on, MR keeps it; with it off, we ask MR's toolkit to build
        // it once per place (as its option would), keep the list, and clear MR's copy again so its minimap stays as the player set it.
        private static IList MarkersHere(object map, int mapNo, object dq, object world)
        {
            if (MrMode() != 0) { ours.Clear(); oursKey = null; return markersList.GetValue(null) as IList; }
            string key = mapNo + "/" + dq + "/" + world;
            if (key == oursKey) return ours;
            ours.Clear();
            oursKey = key;
            if (map == null) return ours;
            try
            {
                ParameterInfo[] ps = buildM.GetParameters();
                buildM.Invoke(null, new[] { map, mapNo, dq, 2, Enum.ToObject(ps[4].ParameterType, Convert.ToInt32(world)) });
                IList built = markersList.GetValue(null) as IList;
                if (built != null) foreach (object m in built) ours.Add(m);
            }
            catch (Exception e)
            {
                Exception inner = e.InnerException ?? e;
                MelonLogger.Msg("map chests: could not build the chest list for map " + mapNo + ": " + inner.GetType().Name + ": " + inner.Message);
            }
            try { clearM.Invoke(null, null); } catch (Exception) { }
            MelonLogger.Msg("map chests: built the chest list for map " + mapNo + " (" + ours.Count + " chests; Masterpiece Reborn's minimap chests are off)");
            return ours;
        }

        // Twice a second: which chests to show here and whether each is opened, the way MR's minimap decides (TreasureMarkers.Move).
        private static string step = "-";

        private static void Refresh(bool mapOpen)
        {
            step = "start";
            float now = Time.realtimeSinceStartup;
            if (now < nextRead) return;
            nextRead = now + 0.5f;
            int mode = ModePref();
            if (mode == 0 || !Load()) { spots.Clear(); return; }
            Vector3 hero, rot;
            if (!LivePosProbe.Read(out hero, out rot)) return;
            step = "map mode";
            object dq = GameApi.Invoke(null, GameApi.Find("guidmap"), "get_GetDQMapMode");
            int dqi = Convert.ToInt32(dq);
            int mapNo = GameApi.MapNo();
            bool fieldish = dqi == 0 || dqi == 3;
            object world = fieldish ? GameApi.Invoke(null, GameApi.Find("dq_fieldmap"), "GetFieldActiveWorldID") : (object)0;
            step = "minimap";
            object map = MiniMapNow();
            step = "marker list";
            IList markers = MarkersHere(map, mapNo, dq, world);
            if (markers == null) return;
            if (fieldish && Convert.ToInt32(world) != 15 && map != null && interiorM != null && Convert.ToInt32(interiorM.Invoke(null, new[] { map })) != 0) { spots.Clear(); return; }
            step = "treasure records";
            object treasures = GameApi.Invoke(null, GameApi.Find("ScriptFunc"), "GetTreasureManager");
            object saveData = GameApi.Invoke(null, GameApi.Find("dq_main"), "get_SaveData");
            object scenario = saveData != null ? GameApi.Invoke(saveData, null, "get_Scenario") : null;
            FieldInfo dngInfo = dngTexField != null ? dngTexField.GetValue(null) as FieldInfo : null;   // MR keeps MiniMap's field here
            string floor = dqi == 1 && dngInfo != null && map != null ? dngInfo.GetValue(map) as string : null;
            step = "chests";
            var found = new List<Spot>();
            int noTreasure = 0, noPlace = 0;
            foreach (object m in markers)
            {
                object t = treasures != null ? GameApi.Invoke(treasures, null, "GetTreasure", nameF.GetValue(m) as string) : null;
                if (t == null) { noTreasure++; continue; }
                object part = partF.GetValue(m);
                if (part != null && !(bool)GameApi.Invoke(part, null, "IsEnable")) continue;
                string f = floorF.GetValue(m) as string;
                if (f != null && floor != null && f != floor) continue;
                int flag = Convert.ToInt32(GameApi.GetField(t, null, "save_flag"));
                bool opened = flag >= 0 && scenario != null && (bool)GameApi.Invoke(scenario, null, "GetTreasureFlag", flag);
                if (opened && mode != 2) continue;
                step = "chest place";
                Vector3 pos = (Vector3)whereM.Invoke(null, new[] { m });
                Vector2 mu; bool w;
                if (!MapGeo.MuNow(pos, hero, out mu, out w)) { noPlace++; continue; }
                found.Add(new Spot { Mu = mu, Open = opened });
            }
            spots.Clear();
            spots.AddRange(found);
            string line = string.Format("map chests: {0} chest(s) on map {1} ({2} listed, {3} unknown, {4} off this map's picture; MR minimap chests {5})",
                found.Count, mapNo, markers.Count, noTreasure, noPlace, MrMode() == 0 ? "off" : "on");
            if (line != lastLog && logs < 20) { logs++; lastLog = line; MelonLogger.Msg(line); }
        }

        private static bool Pictures()
        {
            if (closedTex != null) return true;
            if (rgba == null)
            {
                if (System.Threading.Interlocked.Exchange(ref drawing, 1) == 0)
                    System.Threading.ThreadPool.QueueUserWorkItem(delegate
                    {
                        try { rgba = new[] { ChestArt.Rgba(false, false), ChestArt.Rgba(true, false) }; }
                        catch (Exception e) { MelonLogger.Warning("map chests: drawing the chest picture failed: " + e.Message); }
                    });
                return false;
            }
            closedTex = Make(rgba[0]);
            openTex = Make(rgba[1]);
            return true;
        }

        private static Texture2D Make(byte[] src)
        {
            int size = ChestArt.Size;
            byte[] flipped = new byte[src.Length];   // ChestArt rows go top down; Unity's go bottom up
            for (int y = 0; y < size; y++) Buffer.BlockCopy(src, y * size * 4, flipped, (size - 1 - y) * size * 4, size * 4);
            // 0.10.9: filled with SetPixels32 (LoadRawTextureData needs the whole mip chain when the texture has mipmaps).
            var px = new Color32[size * size];
            for (int i = 0; i < px.Length; i++) px[i] = new Color32(flipped[i * 4], flipped[i * 4 + 1], flipped[i * 4 + 2], flipped[i * 4 + 3]);
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.SetPixels32(px);
            tex.Apply(true, true);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            return tex;
        }

        // Called every frame (Update) so the list is fresh and the pictures are drawn before the first open.
        public static void Tick()
        {
            try
            {
                try { Pictures(); } catch (Exception e) { if (logs < 20) { logs++; MelonLogger.Msg("map chests: chest picture: " + e.Message); } rgba = null; }
                object mr; bool world;
                Refresh(MrMap.Ready(out mr, out world));
            }
            catch (Exception e)
            {
                if (logs < 6)
                {
                    logs++;
                    Exception inner = e is TargetInvocationException && e.InnerException != null ? e.InnerException : e;
                    string where = (inner.StackTrace ?? "").Replace("\r", "").Replace("\n", " | ");
                    if (where.Length > 600) where = where.Substring(0, 600);
                    MelonLogger.Msg("map chests: " + inner.GetType().Name + ": " + inner.Message + " at " + where + " (step " + step + ")");
                }
            }
        }

        // From our overlay's OnGUI, before the fly-away's own picture (which covers the chests while it is up).
        public static void Draw()
        {
            if (Event.current.type != EventType.Repaint || spots.Count == 0 || ModePref() == 0 || !MapKey.ChestsAllowed()) return;
            object mr; bool world;
            if (!MrMap.Ready(out mr, out world) || !Pictures()) return;
            Vector3 hero, rot;
            Vector2 heroMu; bool placeWorld;
            if (!LivePosProbe.Read(out hero, out rot) || !MapGeo.MuNow(hero, hero, out heroMu, out placeWorld)) return;
            if (placeWorld != world) return;   // the World view inside a town or cave: this place's chests are not on it
            MapView v; float upm;
            if (!MrMap.Read(mr, world, heroMu, out v, out upm) || v.HalfW <= 0f || v.HalfH <= 0f) return;
            float W = Screen.width, H = Screen.height, picH = H * v.G;
            float size = Mathf.Round(H * 0.05f);
            Color was = GUI.color;
            GUI.color = Color.white;
            GUI.BeginGroup(new Rect(0f, 0f, W, picH));   // never over MR's hint bar
            foreach (Spot s in spots)
            {
                float x = W * (0.5f + (s.Mu.x - v.C.x) / (2f * v.HalfW));
                float y = picH * (0.5f - (s.Mu.y - v.C.y) / (2f * v.HalfH));
                if (x < -size || x > W + size || y < -size || y > picH + size) continue;
                GUI.DrawTexture(new Rect(x - size * 0.5f, y - size * 0.5f, size, size), s.Open ? openTex : closedTex, ScaleMode.StretchToFill, true);
            }
            GUI.EndGroup();
            GUI.color = was;
        }
    }
}
