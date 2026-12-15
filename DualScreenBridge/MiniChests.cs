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
        private static FieldInfo markersF, unopenedF, openedF;
        private static Type texType, widgetType;
        private static bool missing;
        private static float nextTick;
        private static int logs, lastDressed = -1;
        // MR sprites we switched off, to switch back on when the player picks the game's markers.
        private static readonly List<Behaviour> hidden = new List<Behaviour>();

        private static bool On() { return MapKey.miniChestStylePref == null || MapKey.miniChestStylePref.Value != 0; }
        private static float Size() { return MapKey.miniChestSizePref != null ? Mathf.Clamp(MapKey.miniChestSizePref.Value, 0.5f, 4f) : 1.6f; }

        private static bool Load()
        {
            if (missing) return false;
            if (markersF != null) return true;
            Type tm = GameApi.Find("DQ8MR.Mods.Toolkit.TreasureMarkers");
            Type marker = GameApi.Find("DQ8MR.Mods.Toolkit.TreasureMarkers+Marker");
            texType = GameApi.Find("UITexture");
            widgetType = GameApi.Find("UIWidget");
            if (tm != null) markersF = tm.GetField("_markers", All);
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
            int w0 = Convert.ToInt32(GameApi.Invoke(sprite, null, "get_width"));
            int h0 = Convert.ToInt32(GameApi.Invoke(sprite, null, "get_height"));
            int depth = Convert.ToInt32(GameApi.Invoke(sprite, null, "get_depth"));
            int size = Mathf.Max(4, Mathf.RoundToInt(Mathf.Max(w0, h0) * Size()));

            var child = new GameObject(ChildName);
            child.layer = go.layer;
            child.transform.SetParent(sprite.transform, false);
            child.transform.localPosition = Vector3.zero;
            child.transform.localRotation = Quaternion.identity;
            child.transform.localScale = Vector3.one;
            Component tex = child.AddComponent(texType);
            // The sprite's own shader (the game's NGUI shader for this panel), so the picture draws like the icon it replaces.
            Material mat = GameApi.Invoke(sprite, null, "get_material") as Material;
            if (mat != null && mat.shader != null) GameApi.Invoke(tex, null, "set_shader", mat.shader);
            GameApi.Invoke(tex, null, "set_mainTexture", picture);
            GameApi.Invoke(tex, null, "set_width", size);
            GameApi.Invoke(tex, null, "set_height", size);
            GameApi.Invoke(tex, null, "set_depth", depth + 1);

            Behaviour sb = sprite as Behaviour;
            if (sb != null && sb.enabled) { sb.enabled = false; hidden.Add(sb); }
            if (logs < 10 && lastDressed <= 0) { logs++; MelonLogger.Msg(string.Format("minimap chests: MR's marker {0}x{1} (depth {2}, shader {3}); our chest drawn {4}x{4}", w0, h0, depth, mat != null && mat.shader != null ? mat.shader.name : "?", size)); }
            return true;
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
