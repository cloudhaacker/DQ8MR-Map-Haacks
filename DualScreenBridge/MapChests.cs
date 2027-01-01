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
    // The chests come from the game's own chest data, picked by the same rules as MR's chest option
    // (DQ8MR.Mods.Toolkit.TreasureMarkers), whose helpers we borrow; since 0.10.12 we build the list ourselves (MarkersHere)
    // instead of reading MR's, so it is right from the first map press in a new place and MR's minimap is never touched.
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
        private static MethodInfo whereM, interiorM, hasContentsM, fieldBuiltM, dungeonBaseM, wherePartM;
        private static Type markerType;
        private static FieldInfo worldF;
        private static bool ownMissing;
        private static bool missing;
        private static readonly List<Spot> spots = new List<Spot>();
        private static readonly List<object> ours = new List<object>();   // markers we built ourselves (MR's option off)
        private static string oursKey;
        private static float nextRead;
        private static int logs;
        private static string lastLog;
        private static Texture2D closedTex, openTex;
        // The chest pictures, for the minimap too (MiniChests); null until drawn.
        internal static Texture ClosedPicture { get { return closedTex; } }
        internal static Texture OpenPicture { get { return openTex; } }
        // How many chests our own list holds for this map (-1 when the list is for another place or not built yet).
        internal static int OurCount(int mapNo) { return oursKey != null && oursKey.StartsWith(mapNo + "/") ? builtCount : -1; }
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
            interiorM = tm.GetMethod("Interior", All);
            nameF = marker.GetField("Name", All);
            partF = marker.GetField("Part", All);
            floorF = marker.GetField("Floor", All);
            if (whereM == null || nameF == null || partF == null || floorF == null)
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

        // 0.10.12: the chest list for this place, built by us from the game's own data with the same rules as MR's
        // TreasureMarkers.Build (field: the field's chest list, chests with contents whose block exists; towns and dungeons:
        // the map's place parts that are chests with contents, dungeon chests with their floor), but without MR's minimap icons
        // and without touching MR's list. Before, we read MR's list, which only follows the place once MR's minimap has rebuilt
        // it: on arriving in the field it still held the cave's chests, and while the map was open it was empty, so the first
        // map press in a new place showed no chests. Rebuilt on arrival and every 3 s after (field blocks load as the hero
        // walks; parts can appear late).
        private static float nextBuild;
        private static readonly Dictionary<string, int> cords = new Dictionary<string, int>();      // field chests: the block each stands in
        private static int builtCount = -1;

        private static bool LoadOwn()
        {
            if (ownMissing) return false;
            if (markerType != null && hasContentsM != null) return true;
            markerType = GameApi.Find("DQ8MR.Mods.Toolkit.TreasureMarkers+Marker");
            worldF = markerType != null ? markerType.GetField("World", All) : null;
            hasContentsM = tm.GetMethod("HasContents", All);
            fieldBuiltM = tm.GetMethod("FieldChestBuilt", All);
            dungeonBaseM = tm.GetMethod("DungeonBase", All);
            Type parts = GameApi.Find("CMapParts");
            if (parts != null) wherePartM = tm.GetMethod("Where", All, null, new[] { parts }, null);
            if (worldF == null || hasContentsM == null || fieldBuiltM == null || dungeonBaseM == null || wherePartM == null)
            { ownMissing = true; MelonLogger.Msg("map chests: TreasureMarkers has changed shape; no chests on the map"); return false; }
            return true;
        }

        private static object NewMarker(string name, Vector3 world, object part, string floor)
        {
            object m = Activator.CreateInstance(markerType, true);
            nameF.SetValue(m, name);
            worldF.SetValue(m, world);
            partF.SetValue(m, part);
            floorF.SetValue(m, floor);
            return m;
        }

        private static IList MarkersHere(int mapNo, int dqi, object dq, object world)
        {
            string key = mapNo + "/" + dq + "/" + world;
            float now = Time.realtimeSinceStartup;
            if (key == oursKey && now < nextBuild) return ours;
            nextBuild = now + 3f;
            var list = new List<object>();
            object treasures = GameApi.Invoke(null, GameApi.Find("ScriptFunc"), "GetTreasureManager");
            if (treasures == null) return ours;   // still loading: keep what we had
            if (dqi == 0 || dqi == 3)
            {
                object node = GameApi.Invoke(null, GameApi.Find("field_sub"), "GetFieldTreasureList");
                object worldArg = Enum.ToObject(fieldBuiltM.GetParameters()[1].ParameterType, Convert.ToInt32(world));
                for (int guard = 0; node != null && guard < 5000; guard++)
                {
                    object box = GameApi.Invoke(node, null, "pGetData");
                    if (box != null)
                    {
                        string name = GameApi.GetField(box, null, "m_kanri_str") as string;
                        object t = name != null ? GameApi.Invoke(treasures, null, "GetTreasure", name) : null;
                        if ((bool)hasContentsM.Invoke(null, new[] { t }) && (bool)fieldBuiltM.Invoke(null, new[] { box, worldArg }))
                        {
                            list.Add(NewMarker(name, (Vector3)GameApi.GetField(box, null, "m_pos"), null, null));
                            cords[name] = Convert.ToInt32(GameApi.GetField(box, null, "area_cord"));
                        }
                    }
                    node = GameApi.Invoke(node, null, "GetNext");
                }
            }
            else if (dqi == 1 || dqi == 2)
            {
                bool interior = false;
                if (dqi == 2)
                {
                    object info = GameApi.Invoke(null, GameApi.Find("guidmap"), "get_GetTownMapInfo");
                    interior = info != null && Convert.ToInt32(GameApi.GetField(info, null, "Interior")) != 0;
                }
                object scene = interior ? null : GameApi.Invoke(null, GameApi.Find("mloop"), "GetMainScene");
                object cmap = scene != null ? GameApi.Invoke(scene, null, "GetMainMap") : null;
                MethodInfo getParts = null;
                if (cmap != null) foreach (MethodInfo mi in cmap.GetType().GetMethods(All)) if (mi.Name == "GetPlaceParts" && mi.GetParameters().Length == 2) getParts = mi;
                if (getParts != null)
                {
                    object[] args = { Enum.ToObject(getParts.GetParameters()[0].ParameterType, 0), 0 };
                    Array parts = getParts.Invoke(cmap, args) as Array;
                    int n = parts != null ? Math.Min(Convert.ToInt32(args[1]), parts.Length) : 0;
                    for (int i = 0; i < n; i++)
                    {
                        object part = parts.GetValue(i);
                        if (part == null) continue;
                        string id = GameApi.Invoke(part, null, "GetPartsID") as string;
                        if (string.IsNullOrEmpty(id)) continue;
                        object t = GameApi.Invoke(treasures, null, "GetTreasure", id);
                        if (!(bool)hasContentsM.Invoke(null, new[] { t })) continue;
                        string floor = null;
                        if (dqi == 1)
                        {
                            object bi = dungeonBaseM.Invoke(null, new[] { wherePartM.Invoke(null, new[] { part }) });
                            if (bi == null) continue;
                            floor = GameApi.GetField(bi, null, "tex_name") as string;
                        }
                        list.Add(NewMarker(id, (Vector3)GameApi.Invoke(part, null, "GetPosition"), part, floor));
                    }
                }
            }
            if (key != oursKey || list.Count > 0 || builtCount != 0)
            {
                ours.Clear();
                ours.AddRange(list);
            }
            if (key != oursKey || list.Count != builtCount)
                MelonLogger.Msg("map chests: chest list for map " + mapNo + ": " + list.Count + " chest(s) (our own list; Masterpiece Reborn's minimap chests " + (MrMode() == 0 ? "off" : "on") + ")");
            oursKey = key;
            builtCount = list.Count;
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
            if (!LoadOwn()) { spots.Clear(); return; }
            IList markers = MarkersHere(mapNo, dqi, dq, world);
            if (fieldish && Convert.ToInt32(world) != 15 && map != null && interiorM != null && Convert.ToInt32(interiorM.Invoke(null, new[] { map })) != 0) { spots.Clear(); return; }
            step = "treasure records";
            object treasures = GameApi.Invoke(null, GameApi.Find("ScriptFunc"), "GetTreasureManager");
            object saveData = GameApi.Invoke(null, GameApi.Find("dq_main"), "get_SaveData");
            object scenario = saveData != null ? GameApi.Invoke(saveData, null, "get_Scenario") : null;
            FieldInfo dngInfo = dngTexField != null ? dngTexField.GetValue(null) as FieldInfo : null;   // MR keeps MiniMap's field here
            string floor = dqi == 1 && dngInfo != null && map != null ? dngInfo.GetValue(map) as string : null;
            step = "chests";
            var found = new List<Spot>();
            var live = new List<LiveChests.Chest>();
            string placeHere = TownOnField.Kept.PlaceName(mapNo, dqi == 2, fieldish);
            int noTreasure = 0, noPlace = 0, unseen = 0;
            List<int> land = fieldish ? TownOnField.Kept.Blocks() : null;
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
                step = "chest place";
                string place = placeHere;
                Vector3 pos = (Vector3)whereM.Invoke(null, new[] { m });
                // 0.32.0 (cloudhaacker): only on continents he has been to. The game's list holds those of the whole world.
                if (fieldish)
                {
                    int cord;
                    bool here = land.Count > 0 && cords.TryGetValue(nameF.GetValue(m) as string, out cord) && land.Contains(cord);
                    if (!here && !LiveChests.Knows(flag)) { unseen++; continue; }
                    if (!here) place = null;
                }
                if (place != null) live.Add(new LiveChests.Chest { Flag = flag, At = new Vector3(-pos.x * 0.05f, pos.y * 0.05f, pos.z * 0.05f) });
                if (opened && mode != 2) continue;
                Vector2 mu; bool w;
                if (!MapGeo.MuNow(pos, hero, out mu, out w)) { noPlace++; continue; }
                found.Add(new Spot { Mu = mu, Open = opened });
            }
            LiveChests.Learn(placeHere, live);
            spots.Clear();
            spots.AddRange(found);
            string line = string.Format("map chests: {0} chest(s) on map {1} ({2} listed, {3} unknown, {4} off this map's picture, {6} on land not visited yet; MR minimap chests {5})",
                found.Count, mapNo, markers.Count, noTreasure, noPlace, MrMode() == 0 ? "off" : "on", unseen);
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

        // How big the game draws a town's place icons (map units), read from a town's map when one is up.
        private const float FieldShare = 2.4f;              // the field's map has 2.4 times the units across at its normal zoom
        private static float iconUnits = 45.6f, nextIcons;
        private static bool iconsRead;
        private static float IconUnits(object mr, bool world)
        {
            if (iconsRead || world || Time.unscaledTime < nextIcons) return iconUnits;
            nextIcons = Time.unscaledTime + 1f;
            try
            {
                Transform icons = MrMap.Field(mr, "_townIcons") as Transform;
                Type widget = GameApi.Find("UIWidget");
                if (icons == null || widget == null) return iconUnits;
                foreach (Component c in icons.GetComponentsInChildren(widget, false))
                {
                    if (!c.name.EndsWith("(Clone)") || !HeadlessMap.IsPlaceSprite(GameApi.GetField(c, null, "mSpriteName") as string)) continue;
                    // An NGUI 2 widget's scale is its size; in the units of the icon layer, which are the map's.
                    Vector3 across = icons.InverseTransformVector(c.transform.TransformVector(Vector3.right)), up = icons.InverseTransformVector(c.transform.TransformVector(Vector3.up));
                    float s = Mathf.Max(across.magnitude, up.magnitude);
                    if (s < 6f || s > 80f) { MelonLogger.Msg("map chests: town icon size " + s.ToString("0.0") + " looks wrong, not used"); iconsRead = true; return iconUnits; }
                    iconUnits = s; iconsRead = true;
                    MelonLogger.Msg("map chests: drawn as big as the town's icons, " + s.ToString("0.0") + " map units");
                    break;
                }
            }
            catch (Exception e) { iconsRead = true; MelonLogger.Msg("map chests: town icon size: " + (e.InnerException ?? e).Message); }
            return iconUnits;
        }

        // From our overlay's OnGUI, before the fly-away's own picture (which covers the chests while it is up).
        public static void Draw()
        {
            if (Event.current.type != EventType.Repaint || spots.Count == 0 || ModePref() == 0 || !MapKey.ChestsAllowed()) return;
            object mr; bool world;
            if (!MrMap.Ready(out mr, out world) || !Pictures()) return;
            if (!MrMap.IconsOn(mr)) return;   // 0.11.2: MR's Icons button (R1) hides our chests along with its own icons
            Vector3 hero, rot;
            Vector2 heroMu; bool placeWorld;
            if (!LivePosProbe.Read(out hero, out rot) || !MapGeo.MuNow(hero, hero, out heroMu, out placeWorld)) return;
            if (placeWorld != world) return;   // the World view inside a town or cave: this place's chests are not on it
            MapView v; float upm;
            if (!MrMap.Read(mr, world, heroMu, out v, out upm) || v.HalfW <= 0f || v.HalfH <= 0f) return;
            float W = Screen.width, H = Screen.height, picH = H * v.G;
            // 0.21.0 (cloudhaacker): as big as the town's own shop icons, and growing and shrinking with the map as they do. In map units,
            // so the zoom does the rest; kept big enough to make out on a far view and from filling the screen close up.
            float units = IconUnits(mr, world) * 0.7f * (world ? FieldShare : 1f);      // 0.22.0: about a third smaller than those, his wish
            float size = Mathf.Round(Mathf.Clamp(units * W / (2f * v.HalfW), H * 0.016f, H * 0.11f));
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
