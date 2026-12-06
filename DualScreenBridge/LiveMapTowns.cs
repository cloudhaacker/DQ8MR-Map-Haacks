using System;
using System.Collections.Generic;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    // Live town and dungeon maps. While the map copy shows a town or dungeon map, its art is photographed once (twice: with and
    // without the shop/inn/church icons) and sent to the app, which keeps it on the device. After that only the hero's spot goes,
    // worked out from the scene with the same sums the game's own map uses (GUIMapTownAndDungeon.SetCursorTown/SetCursorDungeon),
    // so the hero keeps moving on the bottom screen while the game is paused and without waiting for the copy.
    // State: "td <art name> <x> <y> <facing> arrow|star", x and y in pixels of that art picture (y down).
    internal static partial class LiveMap
    {
        private class TdArt { public string Name; public float L, T, R, B; public int W, H; }

        private static readonly Dictionary<string, TdArt> tdArts = new Dictionary<string, TdArt>();
        private static readonly Dictionary<int, string> tdMaps = new Dictionary<int, string>();
        private static readonly HashSet<string> tdSent = new HashSet<string>();
        // Town art the app says it keeps, with its picture size ("live:have:name=WxH,..."); a different size (an older, blurrier
        // copy) is photographed again.
        private static readonly Dictionary<string, int> tdHave = new Dictionary<string, int>(), tdHaveH = new Dictionary<string, int>();
        private static bool starSent;
        private static Camera conv;
        private static MethodInfoCache cpp;
        private static int tdLogs, tdChecks;

        // Photographing: 0 idle, 1 window parts and cursor hidden (wait for NGUI to redraw), 2 shop icons hidden too.
        private static int capPhase, capFrame;
        private static GameObject capRoot, capDone;
        private static TdArt capArt;
        private static Transform capIcons;
        private static readonly List<Behaviour> capOff = new List<Behaviour>(), capOn = new List<Behaviour>();
        private static readonly List<KeyValuePair<Component, object>> capClip = new List<KeyValuePair<Component, object>>();

        private class MethodInfoCache { public System.Reflection.MethodInfo Exists; }

        private static void TownReset()
        {
            tdSent.Clear();
            starSent = false;
            capDone = null;
        }

        private static void TownHave(string list)
        {
            tdHave.Clear(); tdHaveH.Clear();
            foreach (string item in list.Split(','))
            {
                int eq = item.LastIndexOf('='), x = item.LastIndexOf('x');
                int w, h;
                if (eq <= 0 || x <= eq || !int.TryParse(item.Substring(eq + 1, x - eq - 1), out w) || !int.TryParse(item.Substring(x + 1), out h)) continue;
                string name = item.Substring(0, eq);
                tdHave[name] = w; tdHaveH[name] = h;
            }
            haveSeen = true;
            MelonLogger.Msg("live map: the app keeps " + tdHave.Count + " town and dungeon pictures" + (tdHave.Count > 0 ? ": " + list : ""));
        }

        // The app has no copy of this art (a new phone, cleared data): photograph it again next time it shows.
        private static void TownWanted(string name)
        {
            tdSent.Remove(name);
            tdHave.Remove(name);
            capDone = null;
            MelonLogger.Msg("live map: app asks for the town art " + name);
        }

        private static bool TownKnown(int map)
        {
            string name;
            return tdMaps.TryGetValue(map, out name) && tdArts.ContainsKey(name);
        }

        private static bool Exists(object o)
        {
            if (o == null) return false;
            if (cpp == null)
            {
                cpp = new MethodInfoCache();
                Type t = GameApi.Find("CppClass");
                if (t != null)
                    foreach (System.Reflection.MethodInfo m in t.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
                        if (m.Name == "op_Implicit" && m.ReturnType == typeof(bool)) cpp.Exists = m;
            }
            return cpp.Exists == null || Convert.ToBoolean(cpp.Exists.Invoke(null, new[] { o }));
        }

        private static string TownState(int map, Vector3 pos, Vector3 rot)
        {
            TdArt art = tdArts[tdMaps[map]];
            Type gm = GameApi.Find("guidmap");
            int mode = Convert.ToInt32(GameApi.Invoke(null, gm, "get_GetDQMapMode"));
            float x, y, facing;
            bool star = false;
            if (mode == 2)
            {
                object info = GameApi.Invoke(null, gm, "get_GetTownMapInfo");
                if (!Exists(info)) return null;
                if (conv == null)
                {
                    GameObject go = new GameObject("DualScreenTownConv");
                    UnityEngine.Object.DontDestroyOnLoad(go);
                    conv = go.AddComponent<Camera>();
                    conv.enabled = false;
                }
                conv.fieldOfView = Convert.ToSingle(GameApi.GetField(info, null, "TownDebugFov"));
                conv.nearClipPlane = 1f;
                conv.farClipPlane = 5000f;
                conv.aspect = 1.333333f;
                conv.transform.position = (Vector3)GameApi.GetField(info, null, "TownCamPos") * 20f;
                conv.transform.LookAt((Vector3)GameApi.GetField(info, null, "TownCamRef") * 20f);
                star = Convert.ToInt32(GameApi.GetField(info, null, "Interior")) != 0;
                Vector3 p = star ? (Vector3)GameApi.Invoke(null, gm, "get_InteriorPos") : pos;
                // The game: screen point minus half the screen, x negated, scaled to 640x510, 38 up.
                Vector3 v = conv.WorldToViewportPoint(p);
                x = -(v.x - 0.5f) * 640f;
                y = (v.y - 0.5f) * 510f + 38f;
                float north = Convert.ToSingle(GameApi.GetField(info, null, "MapNorthRot"));
                Vector3 dbg = (Vector3)GameApi.GetField(info, null, "TownDbgRot");
                facing = star ? 0f : (rot.y + north + dbg.y) * 57.29578f - 180f;
            }
            else if (mode == 1)
            {
                object info = GameApi.Invoke(null, gm, "GetNowActiveDngBaseInfo", pos);
                if (!Exists(info)) return null;
                object[] args = { pos, rot };
                GameApi.Invoke(null, gm, "SetActiveHosei", args);
                pos = (Vector3)args[0]; rot = (Vector3)args[1];
                float[] offset = (float[])GameApi.GetField(info, null, "center_offset");
                float[] scale = (float[])GameApi.GetField(info, null, "scale");
                float ax = (pos.x - offset[0]) * scale[0], ay = (pos.z - offset[1]) * scale[1];
                float r = Convert.ToSingle(GameApi.Invoke(null, gm, "get_DngCurRotOffset"));
                // Copied as the game has it: x uses x twice, y uses y twice.
                float bx = ax * Mathf.Cos(r) - ax * Mathf.Sin(r);
                float by = ay * Mathf.Sin(r) + ay * Mathf.Cos(r);
                x = bx * 1.25f;
                y = (-by + 38f) * 0.9960938f;
                facing = (rot.y + r) * 57.29578f - 180f;
            }
            else return null;
            // The copy's own marker, where there is one, to check these sums against.
            if (tdChecks < 6 && capIcons != null && BridgeMod.Map.LiveRoot != null)
            {
                Transform mark = capIcons.Find(star ? "icon_star" : "icon_cursor");
                if (mark != null)
                {
                    tdChecks++;
                    Vector3 o = BridgeMod.Map.LiveRoot.transform.position;
                    MelonLogger.Msg(string.Format("live map: {0} hero ours {1:0.0},{2:0.0} copy's {3:0.0},{4:0.0} facing {5:0}", art.Name, x, y, mark.position.x - o.x, mark.position.y - o.y, facing));
                }
            }
            float px = (x - art.L) / (art.R - art.L) * art.W, py = (art.T - y) / (art.T - art.B) * art.H;
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "td {0} {1:0.0} {2:0.0} {3:0} {4}", art.Name, px, py, facing, star ? "star" : "arrow");
        }

        private static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            for (int i = 0; i < t.childCount; i++)
            {
                Transform found = FindDeep(t.GetChild(i), name);
                if (found != null) return found;
            }
            return null;
        }

        // Runs every frame while live is on: measures each new town/dungeon copy, and photographs art the app does not have yet.
        private static void TownCapture(BridgeClient client)
        {
            HeadlessMap m = BridgeMod.Map;
            GameObject root = m.LiveRoot;
            if (capPhase != 0 && (root == null || root != capRoot)) { EndCapture(); return; }
            if (capPhase == 0)
            {
                if (root == null || root == capDone || m.LiveTown == null || !m.Ready || m.Age < 1.5f || encoding != 0) return;
                capDone = root;
                StartCapture(client, root);
                return;
            }
            if (Time.frameCount < capFrame + 2 || encoding != 0) return;
            Camera cam = m.LiveCamera;
            if (cam == null) { EndCapture(); return; }
            Send(client, capArt, capPhase == 1 ? 0 : 1, Photograph(capArt, root, cam));
            if (capPhase == 1)
            {
                // Second picture without the shop, inn, church and well icons, for when the app's Icons button is off.
                Type widget = GameApi.Find("UIWidget");
                foreach (Component c in capIcons.GetComponentsInChildren(widget, true))
                {
                    Behaviour b = c as Behaviour;
                    if (b == null || !b.enabled || !HeadlessMap.IsPlaceSprite(GameApi.GetField(c, null, "mSpriteName") as string)) continue;
                    b.enabled = false;
                    capOff.Add(b);
                }
                capPhase = 2;
                capFrame = Time.frameCount;
                return;
            }
            tdSent.Add(capArt.Name);
            EndCapture();
        }

        // The interior star, once per live session, from the first town or dungeon copy measured (photographed or not).
        private static void SendStar(BridgeClient client)
        {
            if (starSent || capIcons == null) return;
            Transform starIcon = capIcons.Find("icon_star");
            if (starIcon == null) return;
            byte[] png = Composite(starIcon.gameObject, StarPixels(starIcon));
            if (png == null) return;
            starSent = true;
            byte[] payload = new byte[png.Length + 1];
            payload[0] = 2;
            Buffer.BlockCopy(png, 0, payload, 1, png.Length);
            client.Enqueue(BridgeClient.TypeMark, payload);
            MelonLogger.Msg("live map: sent the interior star (" + png.Length + " bytes)");
        }

        // The star is drawn at the arrow picture's pixels per menu unit, so the app can draw both at one scale and the star keeps the
        // size it has next to the arrow on the game's own town map (the app draws the arrow 40 dp wide and the star 40 dp times
        // star width over arrow width). Falls back to 3 pixels per unit if the town map has no arrow to measure.
        private static float StarPixels(Transform star)
        {
            try
            {
                Transform arrow = capIcons != null ? capIcons.Find("icon_cursor/map_cursor") : null;
                Component widget = arrow != null ? arrow.GetComponent(GameApi.Find("UIWidget")) : null;
                Texture tex; Rect uv; string kind;
                if (widget != null && LiveMapProbe.Source(arrow, out tex, out uv, out kind))
                {
                    Vector2 rel = (Vector2)GameApi.Invoke(widget, null, "get_relativeSize");
                    float units = rel.x * arrow.lossyScale.x / star.lossyScale.x;
                    int pngWidth = Mathf.Max(8, Mathf.RoundToInt(uv.width * tex.width));
                    if (units > 0.5f)
                    {
                        float px = Mathf.Clamp(pngWidth / units, 1f, 12f);
                        MelonLogger.Msg(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                            "live map: arrow is {0:0.0} units ({1} px picture), star drawn at {2:0.00} px per unit", units, pngWidth, px));
                        return px;
                    }
                }
            }
            catch (Exception e) { MelonLogger.Msg("live map: could not measure the arrow: " + e.Message); }
            MelonLogger.Msg("live map: no arrow to measure; star drawn at 3 px per unit");
            return 3f;
        }

        private static void StartCapture(BridgeClient client, GameObject root)
        {
            Transform td = FindDeep(root.transform, "T&D_Map(Clone)");
            Transform mapT = td != null ? td.Find("map") : null;
            Transform artT = mapT != null ? mapT.Find("Sprite_map") : null;
            Transform icons = mapT != null ? mapT.Find("icon") : null;
            Type widget = GameApi.Find("UIWidget");
            Component sprite = artT != null && widget != null ? artT.GetComponent(widget) : null;
            if (sprite == null || icons == null) { if (tdLogs++ < 3) MelonLogger.Msg("live map: town copy has no Sprite_map"); return; }
            string name = GameApi.GetField(null, GameApi.Find("GUIMapTownAndDungeon"), "textureName") as string;
            if (string.IsNullOrEmpty(name)) return;
            // textureName is a resource path ("Texture/GUIMap/navi_m01Atlas"); the app and viewer use the name as a file name.
            name = name.Substring(name.LastIndexOf('/') + 1).Replace(' ', '_');
            Vector2 rel = (Vector2)GameApi.Invoke(sprite, null, "get_relativeSize");
            Vector3 o = root.transform.position;
            Vector3 a = artT.TransformPoint(Vector3.zero), b = artT.TransformPoint(new Vector3(rel.x, -rel.y, 0f));
            Texture tex; Rect uv; string kind;
            if (!LiveMapProbe.Source(artT, out tex, out uv, out kind)) { if (tdLogs++ < 3) MelonLogger.Msg("live map: no picture behind " + name); return; }
            var art = new TdArt
            {
                Name = name,
                L = Mathf.Min(a.x, b.x) - o.x, R = Mathf.Max(a.x, b.x) - o.x,
                T = Mathf.Max(a.y, b.y) - o.y, B = Mathf.Min(a.y, b.y) - o.y,
            };
            if (art.R - art.L < 1f || art.T - art.B < 1f) return;
            // The atlas reports a small stand-in texture (256x256 for Farebury) while the camera draws far finer art,
            // so the picture is sized from the map's on-screen size instead: 3.2 pixels per menu unit, 2048 across.
            int w = Mathf.Clamp(Mathf.RoundToInt((art.R - art.L) * 3.2f), 512, 2048);
            int h = Mathf.RoundToInt(w * (art.T - art.B) / (art.R - art.L));
            if (h > 2048) { w = Mathf.RoundToInt(w * 2048f / h); h = 2048; }
            art.W = w; art.H = h;
            int map = GameApi.MapNo();
            tdArts[name] = art;
            tdMaps[map] = name;
            CacheSave();
            capIcons = icons;
            tdChecks = 0;
            MelonLogger.Msg(string.Format("live map: map {0} art {1} ({2} {3}x{4}) rect {5:0},{6:0} to {7:0},{8:0}, picture {9}x{10}, root scale {11}",
                map, name, tex.name, tex.width, tex.height, art.L, art.T, art.R, art.B, w, h, root.transform.lossyScale.x));
            SendStar(client);
            int haveW, haveH;
            if (tdHave.TryGetValue(name, out haveW) && tdHaveH.TryGetValue(name, out haveH) && haveW == w && haveH == h)
            {
                tdSent.Add(name);
                MelonLogger.Msg("live map: the app already has " + name + " at this size; not photographed");
            }
            if (tdSent.Contains(name)) return;

            // First picture: the map with its icons, without the hero marker or anything of the window around it.
            HeadlessMap.CaptureBusy = true;
            foreach (Component c in root.GetComponentsInChildren(widget, true))
            {
                Behaviour bh = c as Behaviour;
                if (bh == null) continue;
                Transform t = c.transform;
                bool inMap = t.IsChildOf(mapT);
                bool marker = t.IsChildOf(icons) && (FindUp(t, icons, "icon_cursor") || FindUp(t, icons, "icon_star"));
                if (bh.enabled && (!inMap || marker)) { bh.enabled = false; capOff.Add(bh); }
                else if (!bh.enabled && inMap && !marker && BridgeMod.Map.IconSwitchedOff(c)) { bh.enabled = true; capOn.Add(bh); }
            }
            Type panel = GameApi.Find("UIPanel");
            System.Reflection.PropertyInfo clipping = panel != null ? panel.GetProperty("clipping") : null;
            if (clipping != null)
                foreach (Component p in root.GetComponentsInChildren(panel, true))
                {
                    object was = clipping.GetValue(p, null);
                    if (Convert.ToInt32(was) == 0) continue;
                    capClip.Add(new KeyValuePair<Component, object>(p, was));
                    clipping.SetValue(p, Enum.ToObject(clipping.PropertyType, 0), null);
                }
            capRoot = root;
            capArt = art;
            capPhase = 1;
            capFrame = Time.frameCount;
        }

        // True if t sits under icons' child called name.
        private static bool FindUp(Transform t, Transform icons, string name)
        {
            for (; t != null && t != icons; t = t.parent)
                if (t.name == name && t.parent == icons) return true;
            return false;
        }

        private static void EndCapture()
        {
            foreach (Behaviour b in capOff) if (b != null) b.enabled = true;
            foreach (Behaviour b in capOn) if (b != null) b.enabled = false;
            Type panel = GameApi.Find("UIPanel");
            System.Reflection.PropertyInfo clipping = panel != null ? panel.GetProperty("clipping") : null;
            foreach (var kv in capClip)
                if (kv.Key != null && clipping != null) clipping.SetValue(kv.Key, kv.Value, null);
            capOff.Clear(); capOn.Clear(); capClip.Clear();
            HeadlessMap.CaptureBusy = false;
            capPhase = 0;
            capRoot = null;
        }

        // The copy's own camera, pointed at the map art for one frame into a picture the size of the art.
        private static byte[] Photograph(TdArt art, GameObject root, Camera cam)
        {
            Vector3 o = root.transform.position;
            Transform ct = cam.transform;
            Vector3 savedPos = ct.position;
            float savedOrtho = cam.orthographicSize, savedAspect = cam.aspect;
            RenderTexture savedTarget = cam.targetTexture;
            RenderTexture rt = RenderTexture.GetTemporary(art.W, art.H, 24, RenderTextureFormat.ARGB32);
            RenderTexture previous = RenderTexture.active;
            Texture2D read = new Texture2D(art.W, art.H, TextureFormat.RGB24, false);
            try
            {
                ct.position = new Vector3(o.x + (art.L + art.R) / 2f, o.y + (art.T + art.B) / 2f, savedPos.z);
                cam.orthographicSize = (art.T - art.B) / 2f;
                cam.aspect = (art.R - art.L) / (art.T - art.B);
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                read.ReadPixels(new Rect(0, 0, art.W, art.H), 0, 0);
                read.Apply();
                return read.GetRawTextureData();
            }
            finally
            {
                RenderTexture.active = previous;
                cam.targetTexture = savedTarget;
                cam.aspect = savedAspect;
                cam.orthographicSize = savedOrtho;
                ct.position = savedPos;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.Destroy(read);
            }
        }

        // Type 12: "<name> <variant>\n" then the JPEG; variant 0 has every icon, 1 lacks the shop, inn, church and well icons.
        private static void Send(BridgeClient client, TdArt art, int variant, byte[] raw)
        {
            int w = art.W, h = art.H;
            string name = art.Name;
            encoding = 1;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    byte[] jpg = Encoder.Encode(raw, w, h);
                    byte[] head = System.Text.Encoding.UTF8.GetBytes(name + " " + variant + "\n");
                    byte[] payload = new byte[head.Length + jpg.Length];
                    Buffer.BlockCopy(head, 0, payload, 0, head.Length);
                    Buffer.BlockCopy(jpg, 0, payload, head.Length, jpg.Length);
                    client.Enqueue(BridgeClient.TypeTownArt, payload);
                    MelonLogger.Msg("live map: sent the town art " + name + " variant " + variant + " (" + jpg.Length / 1024 + " KB)");
                }
                catch (Exception e) { MelonLogger.Warning("live map town art failed: " + e.Message); }
                finally { encoding = 0; }
            });
        }
    }
}
