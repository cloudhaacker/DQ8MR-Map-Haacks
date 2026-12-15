// Map Haacks: our chest pictures on Masterpiece Reborn's minimap (0.12.0).
//
// Masterpiece Reborn's chest option (DQ8MR.Mods.Toolkit.TreasureMarkers) puts one marker per chest on its minimap: small
// copies of a minimap icon, red for unopened (Marker.Unopened) and grey for opened (Marker.Opened), which MR moves and
// shows or hides every frame (TreasureMarkers.Place). We leave all of that to MR and only change how a marker looks: each
// marker gets a child "MapHaacksChest" with an NGUI UITexture showing our chest picture (closed or open, the same pictures
// as the full map's), and MR's own sprite on the marker is switched off. Because the picture is a child of MR's marker, it
// moves, shows and hides exactly as MR's dot would; when MR rebuilds its markers (a new place), the new ones are dressed
// again. "Minimap chests: Game markers" (MinimapChestStyle 0) takes our pictures off and gives MR's sprites back.
// Whether the minimap shows chests at all (and which) stays Masterpiece Reborn's own setting.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    internal static class MiniChests
    {
        private const string ChildName = "MapHaacksChest";
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private static FieldInfo markersF, unopenedF, openedF, mrMapNoF, mrOwnerF;
        private static MethodInfo mrModeM;
        private static int nudgeLogs, sizeLogMap = int.MinValue;
        private static Type texType, widgetType;
        private static bool missing;
        private static float nextTick;
        private static int logs, lastDressed = -1;
        // MR sprites we switched off, to switch back on when the player picks the game's markers.
        private static readonly List<Behaviour> hidden = new List<Behaviour>();

        private static bool On() { return MapKey.miniChestStylePref == null || MapKey.miniChestStylePref.Value != 0; }
        private static float Size() { return MapKey.miniChestSizePref != null ? Mathf.Clamp(MapKey.miniChestSizePref.Value, 0.5f, 6f) : 2.6f; }

        private static bool Load()
        {
            if (missing) return false;
            if (markersF != null) return true;
            Type tm = GameApi.Find("DQ8MR.Mods.Toolkit.TreasureMarkers");
            Type marker = GameApi.Find("DQ8MR.Mods.Toolkit.TreasureMarkers+Marker");
            texType = GameApi.Find("UITexture");
            widgetType = GameApi.Find("UIWidget");
            if (tm != null) { markersF = tm.GetField("_markers", All); mrMapNoF = tm.GetField("_mapNo", All); mrOwnerF = tm.GetField("_owner", All); mrModeM = tm.GetMethod("get_Mode", All); }
            if (marker != null) { unopenedF = marker.GetField("Unopened", All); openedF = marker.GetField("Opened", All); }
            if (markersF == null || unopenedF == null || openedF == null || texType == null || widgetType == null)
            {
                missing = true; markersF = null;
                MelonLogger.Msg("minimap chests: Masterpiece Reborn's chest markers have changed shape; its own markers stay");
                return false;
            }
            return true;
        }

        // From MapKey's Update, every frame; does its work 4 times a second.
        public static void Tick()
        {
            float now = Time.unscaledTime;
            if (now < nextTick) return;
            nextTick = now + 0.25f;
            try
            {
                if (!Load()) return;
                IList markers = markersF.GetValue(null) as IList;
                Nudge(markers);
                if (!On()) { Undress(markers); return; }
                Texture closed = MapChests.ClosedPicture, open = MapChests.OpenPicture;
                if (closed == null || open == null || markers == null) return;
                int dressed = 0, total = 0;
                foreach (object m in markers)
                {
                    if (m == null) continue;
                    total++;
                    if (Dress(unopenedF.GetValue(m) as GameObject, closed)) dressed++;
                    if (Dress(openedF.GetValue(m) as GameObject, open)) dressed++;
                }
                if (dressed > 0 && logs < 10) { logs++; MelonLogger.Msg("minimap chests: " + dressed + " marker pictures put on " + total + " of Masterpiece Reborn's chest markers"); }
                lastDressed = dressed;
            }
            catch (Exception e)
            {
                if (logs < 10) { logs++; MelonLogger.Msg("minimap chests: " + (e.InnerException ?? e).Message); }
                nextTick = now + 5f;
            }
        }

        // Adds our picture to one of MR's markers (once), sized from MR's own sprite. True when a picture was added now.
        private static bool Dress(GameObject go, Texture picture)
        {
            if (go == null) return false;
            Transform t = FindOurs(go.transform);
            if (t != null)
            {
                // Already dressed; MR may have switched its sprite back on (it does not today, but cheap to keep right).
                foreach (Component w in go.GetComponentsInChildren(widgetType, true))
                {
                    if (w.transform == t || w.transform.IsChildOf(t)) continue;   // our own picture
                    Behaviour b = w as Behaviour;
                    if (b != null && b.enabled) { b.enabled = false; hidden.Add(b); }
                }
                return false;
            }
            Component sprite = go.GetComponent(widgetType);
            if (sprite == null) sprite = go.GetComponentInChildren(widgetType, true);
            if (sprite == null)
            {
                if (logs < 10) { logs++; MelonLogger.Msg("minimap chests: marker " + go.name + " has no NGUI widget; left as it is"); }
                return false;
            }
            // This game's NGUI (2.x) sizes a widget by its transform's scale (the scale is the size in pixels), not width/height.
            // Our picture is a child of MR's sprite, so a child scale of 1 is the sprite's own size; it is made square on the
            // sprite's longer side, times MinimapChestSize.
            Vector3 ss = sprite.transform.localScale;
            float w0 = Mathf.Abs(ss.x), h0 = Mathf.Abs(ss.y);
            if (w0 < 0.001f || h0 < 0.001f) return false;
            float side = Mathf.Max(w0, h0) * Size();
            int depth = Convert.ToInt32(GameApi.Invoke(sprite, null, "get_depth"));

            var child = new GameObject(ChildName);
            child.layer = go.layer;
            child.transform.SetParent(sprite.transform, false);
            child.transform.localPosition = new Vector3(0f, 0f, -0.01f);
            child.transform.localRotation = Quaternion.identity;
            child.transform.localScale = new Vector3(side / w0, side / h0, 1f);
            Component tex = child.AddComponent(texType);
            // The sprite's own shader (the game's NGUI shader for this panel), so the picture draws like the icon it replaces.
            Material mat = null;
            try { mat = GameApi.Invoke(sprite, null, "get_material") as Material; } catch (Exception) { }
            if (mat != null && mat.shader != null) GameApi.Invoke(tex, null, "set_shader", mat.shader);
            GameApi.Invoke(tex, null, "set_mainTexture", picture);
            GameApi.Invoke(tex, null, "set_depth", depth + 1);

            Behaviour sb = sprite as Behaviour;
            if (sb != null && sb.enabled) { sb.enabled = false; hidden.Add(sb); }
            if (sizeLogMap != GameApi.MapNo() && logs < 10) { logs++; sizeLogMap = GameApi.MapNo(); MelonLogger.Msg(string.Format("minimap chests: MR's marker {0:0.#}x{1:0.#} (depth {2}, shader {3}, under {4}); our chest drawn {5:0.#}x{5:0.#}", w0, h0, depth, mat != null && mat.shader != null ? mat.shader.name : "?", sprite.name, side)); }
            return true;
        }

        // 0.12.3: MR builds its marker list once per place, the moment its minimap first moves there, and works out each
        // dungeon chest's floor at that moment. Arriving in a cave that is before the game has the place's chests and floors
        // ready: 0.12.2's log shows MR with its 5 cave markers but our own list (the same data, read later) still empty, and
        // none of MR's markers showed until a battle or an opened chest made MR build again. So once our own list for this
        // place is ready (MapChests rebuilds it every 3 s), we make MR build again by forgetting the map it built for
        // (TreasureMarkers._mapNo; its next Move rebuilds), and once more 1.5 s later in case the floors came in late. Again
        // whenever our count for the place changes.
        private static int nudgedMap = int.MinValue, nudgedCount = -1, followUps, diagMap = int.MinValue;
        private static float followAt, diagAt;
        private static FieldInfo floorF, dngTexF;

        private static void Nudge(IList markers)
        {
            if (mrMapNoF == null || mrOwnerF == null || mrModeM == null) return;
            if (Convert.ToInt32(mrModeM.Invoke(null, null)) == 0 || mrOwnerF.GetValue(null) == null) return;
            int mapNo = GameApi.MapNo();
            if (Convert.ToInt32(mrMapNoF.GetValue(null)) != mapNo) return;   // MR has not built for this place yet
            int ours = MapChests.OurCount(mapNo), theirs = markers != null ? markers.Count : 0;
            float now = Time.unscaledTime;
            if (mapNo != diagMap) { diagMap = mapNo; diagAt = now + 3f; }
            if (ours > 0 && (mapNo != nudgedMap || ours != nudgedCount))
            {
                nudgedMap = mapNo; nudgedCount = ours; followUps = 1; followAt = now + 1.5f;
                Rebuild(mapNo, "our list has " + ours + ", Masterpiece Reborn's " + theirs);
                diagAt = now + 3f;
            }
            else if (followUps > 0 && now >= followAt && mapNo == nudgedMap)
            {
                followUps--;
                Rebuild(mapNo, "second build, in case the floors came in late");
            }
            else if (diagAt > 0f && now >= diagAt && mapNo == diagMap)
            {
                diagAt = 0f;
                Diagnose(markers, mapNo);
            }
        }

        private static void Rebuild(int mapNo, string why)
        {
            mrMapNoF.SetValue(null, -999);
            if (nudgeLogs < 20) { nudgeLogs++; MelonLogger.Msg("minimap chests: map " + mapNo + ": asking Masterpiece Reborn's minimap to build its chest markers again (" + why + ")"); }
        }

        // One line per place, 3 s after the last build: how many of MR's markers are showing, and the floor names it compares.
        private static void Diagnose(IList markers, int mapNo)
        {
            if (nudgeLogs >= 40 || markers == null) return;
            nudgeLogs++;
            try
            {
                if (floorF == null)
                {
                    Type marker = GameApi.Find("DQ8MR.Mods.Toolkit.TreasureMarkers+Marker");
                    Type tm = GameApi.Find("DQ8MR.Mods.Toolkit.TreasureMarkers");
                    floorF = marker != null ? marker.GetField("Floor", All) : null;
                    dngTexF = tm != null ? tm.GetField("DngTexName", All) : null;
                }
                int shown = 0;
                var floors = new List<string>();
                foreach (object m in markers)
                {
                    if (m == null) continue;
                    GameObject u = unopenedF.GetValue(m) as GameObject, o = openedF.GetValue(m) as GameObject;
                    if ((u != null && u.activeSelf) || (o != null && o.activeSelf)) shown++;
                    string f = floorF != null ? floorF.GetValue(m) as string : null;
                    if (f != null && !floors.Contains(f)) floors.Add(f);
                }
                FieldInfo dng = dngTexF != null ? dngTexF.GetValue(null) as FieldInfo : null;
                object owner = mrOwnerF.GetValue(null);
                string now = dng != null && owner != null ? dng.GetValue(owner) as string : null;
                MelonLogger.Msg("minimap chests: map " + mapNo + ": " + shown + " of " + markers.Count + " Masterpiece Reborn markers showing; minimap floor " + (now ?? "-") + ", marker floors " + (floors.Count > 0 ? string.Join(", ", floors.ToArray()) : "-"));
            }
            catch (Exception e) { MelonLogger.Msg("minimap chests: check failed: " + (e.InnerException ?? e).Message); }
        }

        private static Transform FindOurs(Transform root)
        {
            foreach (Transform c in root.GetComponentsInChildren<Transform>(true)) if (c.name == ChildName) return c;
            return null;
        }

        // Game markers chosen: our pictures off, MR's sprites back on.
        private static void Undress(IList markers)
        {
            if (markers != null)
                foreach (object m in markers)
                {
                    if (m == null) continue;
                    foreach (FieldInfo f in new[] { unopenedF, openedF })
                    {
                        GameObject go = f.GetValue(m) as GameObject;
                        Transform t = go != null ? FindOurs(go.transform) : null;
                        if (t != null) UnityEngine.Object.Destroy(t.gameObject);
                    }
                }
            foreach (Behaviour b in hidden) if (b != null) b.enabled = true;
            if (hidden.Count > 0 && logs < 10) { logs++; MelonLogger.Msg("minimap chests: back to Masterpiece Reborn's own markers"); }
            hidden.Clear();
        }
    }
}
