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

        private static Type markersType;
        private static FieldInfo markersList, unopenedField, openedField;
        private static MethodInfo markerWhere;
        private static bool missing;
        private static readonly List<Spot> spots = new List<Spot>();
        private static float nextRead;
        private static int lastMap = -1, logs;
        private static Texture2D closedTex, openTex;
        private static volatile byte[][] rgba;
        private static int drawing;

        private static IList Markers()
        {
            if (missing) return null;
            if (markersType == null)
            {
                const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
                markersType = GameApi.Find("DQ8MR.Mods.Toolkit.TreasureMarkers");
                Type marker = GameApi.Find("DQ8MR.Mods.Toolkit.TreasureMarkers+Marker");
                if (markersType == null || marker == null) { missing = true; MelonLogger.Msg("map chests: no TreasureMarkers in this game version"); return null; }
                markersList = markersType.GetField("_markers", all);
                markerWhere = markersType.GetMethod("Where", all, null, new[] { marker }, null);
                unopenedField = marker.GetField("Unopened", all);
                openedField = marker.GetField("Opened", all);
                if (markersList == null || markerWhere == null || unopenedField == null || openedField == null)
                { missing = true; MelonLogger.Msg("map chests: TreasureMarkers has changed shape; no chests on the map"); return null; }
            }
            return markersList.GetValue(null) as IList;
        }

        // Twice a second: the chests MR shows here, in map units. While the full map is open MR may stop updating its minimap
        // icons, so an empty answer then keeps the last list for the same map.
        private static void Refresh(bool mapOpen)
        {
            float now = Time.realtimeSinceStartup;
            if (now < nextRead) return;
            nextRead = now + 0.5f;
            int map = GameApi.MapNo();
            if (map != lastMap) { spots.Clear(); lastMap = map; }
            IList markers = Markers();
            Vector3 hero, rot;
            if (markers == null || !LivePosProbe.Read(out hero, out rot)) return;
            var found = new List<Spot>();
            foreach (object m in markers)
            {
                GameObject shut = unopenedField.GetValue(m) as GameObject, open = openedField.GetValue(m) as GameObject;
                bool isOpen = open != null && open.activeSelf;
                if (!isOpen && (shut == null || !shut.activeSelf)) continue;
                Vector3 pos = (Vector3)markerWhere.Invoke(null, new[] { m });
                Vector2 mu; bool w;
                if (!MapGeo.MuNow(pos, hero, out mu, out w)) continue;
                found.Add(new Spot { Mu = mu, Open = isOpen });
            }
            if (found.Count == 0 && mapOpen && spots.Count > 0) return;
            bool changed = found.Count != spots.Count;
            spots.Clear();
            spots.AddRange(found);
            if (changed && logs < 12) { logs++; MelonLogger.Msg("map chests: " + found.Count + " chest(s) of " + markers.Count + " markers on map " + map); }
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
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.LoadRawTextureData(flipped);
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
                Pictures();
                object mr; bool world;
                Refresh(MrMap.Ready(out mr, out world));
            }
            catch (Exception) { }
        }

        // From our overlay's OnGUI, before the fly-away's own picture (which covers the chests while it is up).
        public static void Draw()
        {
            if (Event.current.type != EventType.Repaint || spots.Count == 0 || !MapKey.ChestsAllowed()) return;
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
