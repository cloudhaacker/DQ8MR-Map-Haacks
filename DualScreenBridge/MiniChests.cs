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

        // 0.12.4: how the pictures are drawn. 0.12.1-0.12.3 hung an NGUI UITexture under each of MR's markers; in 0.12.3's
        // video those stayed put on the minimap while the map scrolled (NGUI 2.x evidently did not redraw our added widget
        // when MR moved its marker). Now nothing is added to MR's minimap: MR's own sprite is switched off as before, and our
        // overlay (the same OnGUI layer that draws the full map's chests) draws the chest picture at wherever MR's marker
        // is this frame, read from the marker's transform through the camera that draws the minimap, clipped to that
        // camera's part of the screen (and to the minimap panel's clip area when it has one).
        private struct Pic { public Transform At; public GameObject Marker; public float Side; public Texture Tex; }
        private static readonly List<Pic> pics = new List<Pic>();
        private static Camera cam;
        private static int camLayer = -1, camLogs;
        private static Component panel;
        private static int sizeLogs;
        private static bool wantPanel;   // 0.14.1: a clip panel was found once, so never draw unclipped
        private static bool camBad;
        private static int lastBadLayer = -999;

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
                if (!On()) { Undress(); return; }
                Texture closed = MapChests.ClosedPicture, open = MapChests.OpenPicture;
                if (closed == null || open == null || markers == null) return;
                var list = new List<Pic>();
                foreach (object m in markers)
                {
                    if (m == null) continue;
                    Add(list, unopenedF.GetValue(m) as GameObject, closed);
                    Add(list, openedF.GetValue(m) as GameObject, open);
                }
                if (camBad || (wantPanel && panel == null)) { Undress(); return; }
                // Only now that we know we can draw them: MR's own sprites off.
                foreach (Pic p in list)
                {
                    Behaviour sb = p.At.GetComponent(widgetType) as Behaviour;
                    if (sb != null && sb.enabled) { sb.enabled = false; hidden.Add(sb); }
                }
                pics.Clear();
                pics.AddRange(list);
                FindArrow();
                if (list.Count > 0 && lastDressed != list.Count && logs < 10) { logs++; MelonLogger.Msg("minimap chests: drawing our chest on " + list.Count + " of Masterpiece Reborn's chest markers (map " + GameApi.MapNo() + ")"); }
                lastDressed = list.Count;
            }
            catch (Exception e)
            {
                if (logs < 10) { logs++; MelonLogger.Msg("minimap chests: " + (e.InnerException ?? e).Message); }
                nextTick = now + 5f;
            }
        }

        private static void Add(List<Pic> list, GameObject go, Texture picture)
        {
            if (go == null) return;
            Component sprite = go.GetComponent(widgetType);
            if (sprite == null) sprite = go.GetComponentInChildren(widgetType, true);
            if (sprite == null) return;
            Vector3 ss = sprite.transform.localScale;
            float w0 = Mathf.Abs(ss.x), h0 = Mathf.Abs(ss.y);
            if (w0 < 0.001f || h0 < 0.001f) return;
            // 0.14.1: after a battle MR rebuilds its minimap and the panel we clip to is destroyed: find it again.
            if (cam == null || camLayer != go.layer || (wantPanel && panel == null)) FindCamera(go);
            list.Add(new Pic { At = sprite.transform, Marker = go, Side = Mathf.Max(w0, h0) * Size(), Tex = picture });
        }

        // The camera that draws the minimap's layer (the one named like the minimap if several do), and the panel's clip.
        private static void FindCamera(GameObject go)
        {
            camLayer = go.layer;
            cam = null;
            foreach (Camera c in Camera.allCameras)
            {
                if ((c.cullingMask & (1 << go.layer)) == 0) continue;
                // A camera that draws straight to the screen beats one that draws into a picture; then one named like the minimap.
                int score = (c.targetTexture == null ? 2 : 0) + (c.name.ToLowerInvariant().Contains("mini") ? 1 : 0);
                int best = cam == null ? -1 : (cam.targetTexture == null ? 2 : 0) + (cam.name.ToLowerInvariant().Contains("mini") ? 1 : 0);
                if (score > best) cam = c;
            }
            panel = null;
            Type panelType = GameApi.Find("UIPanel");
            if (panelType != null)
                for (Transform t = go.transform; t != null && panel == null; t = t.parent)
                {
                    Component p = t.GetComponent(panelType);
                    if (p != null && Convert.ToInt32(GameApi.Invoke(p, null, "get_clipping")) != 0) panel = p;
                }
            if (panel != null) wantPanel = true;
            camBad = cam == null || cam.targetTexture != null;
            if (camLogs < 6 && (!camBad || camLayer != lastBadLayer))
            {
                camLogs++;
                if (camBad) lastBadLayer = camLayer;
                MelonLogger.Msg("minimap chests: minimap camera " + (cam != null ? cam.name + " rect " + cam.pixelRect + (cam.targetTexture != null ? " into a picture (" + cam.targetTexture.name + ")" : " on screen") : "not found")
                    + "; clip panel " + (panel != null ? panel.name : "none") + (camBad ? "; can't draw over it, Masterpiece Reborn's own markers stay" : ""));
            }
        }

        // From our overlay's OnGUI.
        public static void Draw()
        {
            if (pics.Count == 0 || cam == null || camBad || !cam.enabled || !cam.gameObject.activeInHierarchy) return;
            if (Event.current.type != EventType.Repaint) return;
            if (TownOnField.FlyTestOn || FieldScene.On || HeroMap.On) return;   // 0.18.2: nor over the hero's map; 0.15.1: stray chests over MapCamera's F5 fly test
            if (!On()) return;
            Rect clip = cam.pixelRect;
            // 0.14.1 (cloudhaacker's test): with the clip panel gone (destroyed when MR rebuilt the minimap after a battle) every
            // chest on the map was drawn over the whole screen. MR's markers rely on that clipping, so no panel, no drawing.
            if (wantPanel && panel == null) return;
            if (panel != null)
            {
                try
                {
                    Vector4 cr = (Vector4)GameApi.Invoke(panel, null, "get_clipRange");
                    Transform pt = panel.transform;
                    Vector3 a = cam.WorldToScreenPoint(pt.TransformPoint(new Vector3(cr.x - cr.z * 0.5f, cr.y - cr.w * 0.5f, 0f)));
                    Vector3 b = cam.WorldToScreenPoint(pt.TransformPoint(new Vector3(cr.x + cr.z * 0.5f, cr.y + cr.w * 0.5f, 0f)));
                    Rect pr = Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
                    if (!(cr.z > 1f && cr.w > 1f)) return;
                    clip = Rect.MinMaxRect(Mathf.Max(clip.xMin, pr.xMin), Mathf.Max(clip.yMin, pr.yMin), Mathf.Min(clip.xMax, pr.xMax), Mathf.Min(clip.yMax, pr.yMax));
                }
                catch (Exception) { return; }
            }
            if (clip.width <= 0f || clip.height <= 0f) return;
            // Screen y goes up, GUI y goes down.
            GUI.BeginGroup(new Rect(clip.xMin, Screen.height - clip.yMax, clip.width, clip.height));
            drawn.Clear();
            foreach (Pic p in pics)
            {
                if (p.At == null || p.Marker == null || !p.Marker.activeInHierarchy) continue;
                Vector3 c = cam.WorldToScreenPoint(p.At.position);
                Transform parent = p.At.parent != null ? p.At.parent : p.At;
                // 0.21.0 (cloudhaacker): the size follows the minimap's zoom again, as its other icons do. 0.14.2 had fixed it because it
                // could grow without end, so it now has a smallest and a largest size, measured from the minimap window.
                Vector3 e = cam.WorldToScreenPoint(p.At.position + parent.TransformVector(new Vector3(p.Side, 0f, 0f)));
                float marker = new Vector2(e.x - c.x, e.y - c.y).magnitude, px = Mathf.Round(Mathf.Clamp(marker, clip.height * 0.045f, clip.height * 0.14f));
                if (px < 1f) continue;
                int mapNo = GameApi.MapNo();
                if (sizeLogMap != mapNo)
                {
                    sizeLogMap = mapNo;
                    if (sizeLogs++ < 8) MelonLogger.Msg(string.Format("minimap chests: {0:0} px on screen (minimap window {1:0} px tall; by the marker {2:0} px at this zoom)", px, clip.height, marker));
                }
                GUI.DrawTexture(new Rect(c.x - px * 0.5f - clip.xMin, (Screen.height - c.y) - px * 0.5f - (Screen.height - clip.yMax), px, px), p.Tex, ScaleMode.ScaleToFit, true);
                drawn.Add(new Rect(c.x - px * 0.5f, (Screen.height - c.y) - px * 0.5f, px, px));
            }
            GUI.EndGroup();
            if (drawn.Count > 0) DrawArrow(clip);
        }

        // 0.12.5: our chests are drawn in OnGUI, which is always above Masterpiece Reborn's minimap, so a chest next to the
        // hero covered the hero's arrow (cloudhaacker's screenshots). We can't slip under the arrow, so when one of our chests
        // overlaps it we draw the arrow (MiniMap.mpCursor, or mpStar indoors) again on top: the same NGUI sprites, read from
        // their atlas UV rect, transform corners (so the turn follows the hero) and colour.
        private static readonly List<Rect> drawn = new List<Rect>();
        private static readonly List<Component> arrow = new List<Component>();
        private static FieldInfo cursorF, starF, msGoF;
        private static MethodInfo uvM, matM, pivotM, colorM;
        private static Type spriteType;
        private static bool arrowMissing;
        private static int arrowLogs;

        private static void FindArrow()
        {
            arrow.Clear();
            if (arrowMissing) return;
            try
            {
                if (cursorF == null)
                {
                    Type mm = GameApi.Find("MiniMap"), ms = GameApi.Find("MapSprite");
                    spriteType = GameApi.Find("UISprite");
                    if (mm != null) { cursorF = mm.GetField("mpCursor", All); starF = mm.GetField("mpStar", All); }
                    if (ms != null) msGoF = ms.GetField("game_object", All);
                    if (spriteType != null)
                    {
                        uvM = spriteType.GetMethod("get_outerUV", All, null, Type.EmptyTypes, null);
                        matM = spriteType.GetMethod("get_material", All, null, Type.EmptyTypes, null);
                        pivotM = spriteType.GetMethod("get_pivotOffset", All, null, Type.EmptyTypes, null);
                        colorM = spriteType.GetMethod("get_color", All, null, Type.EmptyTypes, null);
                    }
                    if (cursorF == null || msGoF == null || uvM == null || matM == null || pivotM == null)
                    {
                        arrowMissing = true;
                        MelonLogger.Msg("minimap chests: can't find the minimap's hero arrow; chests may cover it");
                        return;
                    }
                }
                object owner = mrOwnerF.GetValue(null);
                if (owner == null) return;
                var gos = new List<GameObject>();
                object cur = cursorF.GetValue(owner);
                if (cur != null) gos.Add(msGoF.GetValue(cur) as GameObject);
                if (starF != null) gos.Add(starF.GetValue(owner) as GameObject);
                foreach (GameObject go in gos)
                {
                    if (go == null) continue;
                    foreach (Component c in go.GetComponentsInChildren(spriteType, true)) arrow.Add(c);
                }
                if (arrowLogs < 3 && arrow.Count > 0) { arrowLogs++; MelonLogger.Msg("minimap chests: hero arrow found (" + arrow.Count + " sprite(s)); drawn again over any chest that touches it"); }
            }
            catch (Exception e) { arrowMissing = true; MelonLogger.Msg("minimap chests: hero arrow: " + (e.InnerException ?? e).Message); }
        }

        private static void DrawArrow(Rect clip)
        {
            foreach (Component sp in arrow)
            {
                try
                {
                    if (sp == null || !sp.gameObject.activeInHierarchy || !((Behaviour)sp).enabled) continue;
                    Material mat = matM.Invoke(sp, null) as Material;
                    Texture tex = mat != null ? mat.mainTexture : null;
                    if (tex == null) continue;
                    Rect uv = (Rect)uvM.Invoke(sp, null);
                    Vector2 po = (Vector2)pivotM.Invoke(sp, null);
                    Transform t = sp.transform;
                    // NGUI 2.x: a widget spans local x po.x..po.x+1, y po.y-1..po.y (localScale is its size).
                    Vector3 bl = cam.WorldToScreenPoint(t.TransformPoint(new Vector3(po.x, po.y - 1f, 0f)));
                    Vector3 br = cam.WorldToScreenPoint(t.TransformPoint(new Vector3(po.x + 1f, po.y - 1f, 0f)));
                    Vector3 tl = cam.WorldToScreenPoint(t.TransformPoint(new Vector3(po.x, po.y, 0f)));
                    Vector2 g0 = new Vector2(bl.x, Screen.height - bl.y), g1 = new Vector2(br.x, Screen.height - br.y), g3 = new Vector2(tl.x, Screen.height - tl.y);
                    Vector2 across = g1 - g0, up = g3 - g0;
                    float w = across.magnitude, h = up.magnitude;
                    if (w < 1f || h < 1f) continue;
                    Vector2 centre = (g1 + g3) * 0.5f;
                    Rect bounds = new Rect(centre.x - (w + h) * 0.5f, centre.y - (w + h) * 0.5f, w + h, w + h);
                    if (!clip.Overlaps(new Rect(bounds.x, Screen.height - bounds.yMax, bounds.width, bounds.height))) continue;
                    bool hit = false;
                    foreach (Rect r in drawn) if (r.Overlaps(bounds)) { hit = true; break; }
                    if (!hit) continue;
                    // Mirrored sprite (GUI y points down, so a normal one has a negative cross product here).
                    if (across.x * up.y - across.y * up.x > 0f) uv = new Rect(uv.xMax, uv.y, -uv.width, uv.height);
                    float angle = Mathf.Atan2(across.y, across.x) * Mathf.Rad2Deg;
                    Matrix4x4 keep = GUI.matrix;
                    Color keepCol = GUI.color;
                    if (colorM != null) GUI.color = (Color)colorM.Invoke(sp, null);
                    UnityEngine.GUIUtility.RotateAroundPivot(angle, centre);
                    GUI.DrawTextureWithTexCoords(new Rect(centre.x - w * 0.5f, centre.y - h * 0.5f, w, h), tex, uv, true);
                    GUI.matrix = keep;
                    GUI.color = keepCol;
                }
                catch (Exception e)
                {
                    if (arrowLogs < 6) { arrowLogs++; MelonLogger.Msg("minimap chests: drawing the hero arrow: " + (e.InnerException ?? e).Message); }
                }
            }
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

        // Game markers chosen (or we can't draw over the minimap): our pictures off, MR's sprites back on.
        private static void Undress()
        {
            pics.Clear();
            foreach (Behaviour b in hidden) if (b != null) b.enabled = true;
            if (hidden.Count > 0 && logs < 10) { logs++; MelonLogger.Msg("minimap chests: back to Masterpiece Reborn's own markers"); }
            hidden.Clear();
            lastDressed = -1;
        }
    }
}
