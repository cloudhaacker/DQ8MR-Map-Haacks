using System;
using System.Collections.Generic;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    // Live field map: the app draws the field area map itself. Once, the 42 field tiles and the hero cursor go to the app (it keeps
    // them on the device); after that only the hero's spot and facing go, about ten times a second, read straight from the scene.
    // Off until the app sends "live:on"; "live:need:<tile indices>[;cursor]" says what the app is missing.
    internal static partial class LiveMap
    {
        // Field: map 27. GUIMapWorld.GetLocalMapInfo: x + 58000, z + 42000, 16000 world units per tile, 7x6 tiles, row a at the top.
        // Tiles show at 512:448, so the app's sheet is 1024x896 per tile.
        private const int FieldMap = 27;
        private const float OriginX = 58000f, OriginZ = 42000f, TileWorld = 16000f, TileW = 1024f, TileH = 896f;
        private const float SendInterval = 0.1f;

        private static bool on;
        private static readonly Queue<int> need = new Queue<int>();
        private static bool needCursor, needPlaces, needMarks;
        private static List<int> placeMaps;
        private static float nextSeen;
        private static string lastSeen;
        private static float nextSend, nextTile;
        private static string lastState;
        private static int lastMap = int.MinValue;
        private static int skipReads;
        private static float holdSince, freeSince;
        private static bool wasFree = true;
        private static volatile int encoding;
        private static readonly JpegEncoder Encoder = new JpegEncoder();
        private static int sentTiles, logs;
        private static bool failed;

        public static void Command(string command)
        {
            if (command == "live:on") { CacheLoad(); on = true; haveSeen = false; haveWarnAt = -1f; lastState = null; lastSeen = null; TownReset(); ChestsReset(); }
            else if (command.StartsWith("live:td:")) TownWanted(command.Substring(8));
            else if (command.StartsWith("live:have:")) TownHave(command.Substring(10));
            else if (command == "live:off") { on = false; need.Clear(); needCursor = needPlaces = needMarks = false; }
            else if (command.StartsWith("live:need:"))
            {
                need.Clear();
                string rest = command.Substring(10);
                needCursor = rest.Contains("cursor");
                needPlaces = rest.Contains("places");
                needMarks = rest.Contains("marks");
                foreach (string part in rest.Split(',', ';'))
                {
                    int index;
                    if (int.TryParse(part, out index) && index >= 0 && index < 42) need.Enqueue(index);
                }
                MelonLogger.Msg("live map: app needs " + need.Count + " tiles" + (needCursor ? ", the cursor" : "") + (needPlaces ? ", the places" : "") + (needMarks ? ", the place dots" : ""));
            }
        }

        public static void Tick(BridgeClient client)
        {
            if (!on || failed || client == null || !client.Connected) return;
            try
            {
                float now = Time.realtimeSinceStartup;
                if (now >= nextSend)
                {
                    nextSend = now + SendInterval;
                    string state = State();
                    Timing(lastMap, state);
                    if (state != lastState) { lastState = state; client.SetLive(state); }
                }
                if (now >= nextSeen)
                {
                    nextSeen = now + 1f;
                    string seen = Seen();
                    if (seen != null && seen != lastSeen) { lastSeen = seen; client.Enqueue(BridgeClient.TypeSeen, System.Text.Encoding.UTF8.GetBytes(seen)); }
                }
                TownCapture(client);
                ChestTick(client);
                if ((need.Count > 0 || needCursor || needPlaces || needMarks) && now >= nextTile && encoding == 0)
                {
                    nextTile = now + 0.15f;
                    SendArt(client);
                }
            }
            catch (Exception e)
            {
                failed = true;
                MelonLogger.Warning("live map stopped: " + (e.InnerException ?? e));
            }
        }

        private static string State()
        {
            int map = -1;
            try { map = GameApi.MapNo(); } catch (Exception) { }
            float now = Time.realtimeSinceStartup;
            string detail;
            bool free = GameApi.PlayerFree(out detail);
            if (map != lastMap) { lastMap = map; skipReads = 2; holdSince = now; freeSince = free ? now : 0f; }
            // Doors into houses that belong to the town's own map (Kalderasha's house, the well) change no map number,
            // only the hero's control (a transition), so the moment the hero stops being free also starts a hold.
            if (wasFree && !free && holdSince <= 0f) holdSince = now;
            if (free && !wasFree) freeSince = now;
            wasFree = free;
            if (GameApi.InBattle()) return "off";
            bool field = map == FieldMap;
            // While a map or room loads the game reports a placeholder spot (the map centre, facing north), so the last spot
            // stays up until the hero has been free for half a second and the map has been measured, or for 10 s at most.
            if (holdSince > 0f)
            {
                bool ready = free && freeSince > 0f && now - freeSince >= 0.5f && (field || TownKnown(map));
                if (!ready && now - holdSince < 10f) return lastState ?? "off";
                holdSince = 0f;
            }
            if (!field && !TownKnown(map)) return "off";
            Vector3 pos, rot;
            if (!LivePosProbe.Read(out pos, out rot)) return lastState ?? "off";
            // The first reads after a map change can still carry the old map's position.
            if (skipReads > 0) { skipReads--; return lastState ?? "off"; }
            if (!field) return TownState(map, pos, rot) ?? "off";
            if (Mathf.Max(Mathf.Abs(pos.x), Mathf.Abs(pos.z)) <= 2000f) return "off";
            float x = (pos.x + OriginX) / TileWorld * TileW, y = (pos.z + OriginZ) / TileWorld * TileH;
            float facing = rot.y * Mathf.Rad2Deg - 180f;
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "field {0:0.0} {1:0.0} {2:0}", x, y, facing);
        }

        // One tile (or the cursor) per call: blit on the main thread, JPEG on a worker so the game does not stall.
        private static void SendArt(BridgeClient client)
        {
            GameObject all = BridgeMod.Map.LiveTiles;
            // Places come from the cache when there is no copy (fast mode).
            if (needPlaces && all == null && cachedPlaces != null)
            {
                needPlaces = false;
                client.Enqueue(BridgeClient.TypePlaces, System.Text.Encoding.UTF8.GetBytes(cachedPlaces));
                lastSeen = null;
                MelonLogger.Msg("live map: sent the places from the cache");
                return;
            }
            if (all == null) return;
            if (needPlaces)
            {
                needPlaces = false;
                string places = Places();
                if (places != null) { client.Enqueue(BridgeClient.TypePlaces, System.Text.Encoding.UTF8.GetBytes(places)); lastSeen = null; }
                return;
            }
            if (needMarks)
            {
                needMarks = false;
                for (int kind = 0; kind < 2; kind++)
                {
                    byte[] png = Mark(kind);
                    if (png == null) continue;
                    byte[] payload = new byte[png.Length + 1];
                    payload[0] = (byte)kind;
                    Buffer.BlockCopy(png, 0, payload, 1, png.Length);
                    client.Enqueue(BridgeClient.TypeMark, payload);
                    MelonLogger.Msg("live map: sent the " + (kind == 0 ? "town" : "dungeon") + " dot (" + png.Length + " bytes)");
                }
                return;
            }
            if (needCursor)
            {
                needCursor = false;
                byte[] png = Cursor();
                if (png != null) { client.Enqueue(BridgeClient.TypeCursor, png); MelonLogger.Msg("live map: sent the cursor (" + png.Length + " bytes)"); }
                return;
            }
            int index = need.Peek();
            int row = index / 7, col = index % 7;
            Transform tile = all.transform.Find(string.Format("Sprite ({0}{1:D2})", (char)(97 + row), col));
            Texture tex; Rect uv; string tileKind;
            if (tile == null || !LiveMapProbe.Source(tile, out tex, out uv, out tileKind)) { need.Dequeue(); return; }
            need.Dequeue();
            int w = (int)TileW, h = (int)TileH;
            byte[] raw = Grab(tex, uv, w, h, TextureFormat.RGB24);
            encoding = 1;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    byte[] jpg = Encoder.Encode(raw, w, h);
                    byte[] payload = new byte[jpg.Length + 2];
                    payload[0] = (byte)row; payload[1] = (byte)col;
                    Buffer.BlockCopy(jpg, 0, payload, 2, jpg.Length);
                    client.Enqueue(BridgeClient.TypeTile, payload);
                    sentTiles++;
                    if (logs < 3 || need.Count == 0) { logs++; MelonLogger.Msg("live map: sent tile " + row + "," + col + " (" + jpg.Length / 1024 + " KB, " + sentTiles + " so far)"); }
                }
                catch (Exception e) { MelonLogger.Warning("live map tile failed: " + e.Message); }
                finally { encoding = 0; }
            });
        }

        private static byte[] Grab(Texture tex, Rect uv, int w, int h, TextureFormat format)
        {
            RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
            RenderTexture previous = RenderTexture.active;
            Texture2D read = new Texture2D(w, h, format, false);
            try
            {
                RenderTexture.active = rt;
                GL.Clear(true, true, new Color(0f, 0f, 0f, 0f));
                Graphics.Blit(tex, rt, new Vector2(uv.width, uv.height), new Vector2(uv.x, uv.y));
                RenderTexture.active = rt;
                read.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                read.Apply();
                return read.GetRawTextureData();
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.Destroy(read);
            }
        }

        // Field place dots (GUIMapWorld.mBigMapIcon). SetLocalMapPos puts bigMapIcon at -hero map units x 1.5 with scale 1.5, so a
        // dot's position inside bigMapIcon is in plain map units (512x448 per tile, y up); our sheet is 2 pixels per map unit, y down.
        private static string Places()
        {
            GameObject layer = BridgeMod.Map.LiveIcons;
            Array icons = BridgeMod.Map.LivePlaceIcons;
            if (layer == null || icons == null) return null;
            var text = new System.Text.StringBuilder();
            placeMaps = new List<int>();
            int count = 0;
            foreach (object icon in icons)
            {
                if (icon == null) continue;
                GameObject go = GameApi.GetField(icon, null, "gameObject") as GameObject;
                if (go == null) continue;
                int mapNo = Convert.ToInt32(GameApi.GetField(icon, null, "mapNo"));
                Transform dot = go.transform.Find("tenmetu") ?? go.transform;
                Vector3 p = layer.transform.InverseTransformPoint(dot.position);
                int kind = go.name.Contains("Red") ? 1 : 0;
                text.AppendFormat(System.Globalization.CultureInfo.InvariantCulture, "{0} {1} {2:0.0} {3:0.0}\n", mapNo, kind, p.x * 2f, -p.y * 2f);
                placeMaps.Add(mapNo);
                if (count++ < 3) MelonLogger.Msg(string.Format("live map: place {0} ({1}) at sheet {2:0},{3:0}", go.name, mapNo, p.x * 2f, -p.y * 2f));
            }
            MelonLogger.Msg("live map: sent " + count + " places");
            if (count > 0) { SetPlaces(text.ToString()); CacheSave(); }
            return text.ToString();
        }

        // The places whose dot the game shows (GUIMapWorld.SetFieldIconPos): listed world places only once visited, others always.
        private static string Seen()
        {
            if (placeMaps == null) return null;
            HashSet<int> listed = HeadlessMap.WorldPlaces();
            object save = GameApi.Invoke(null, GameApi.Find("dq_main"), "get_SaveData");
            if (listed == null || save == null) return null;
            var shown = new List<string>();
            foreach (int mapNo in placeMaps)
                if (!listed.Contains(mapNo) || Convert.ToBoolean(GameApi.Invoke(save, null, "GetVisitMap", mapNo)))
                    shown.Add(mapNo.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return string.Join(",", shown.ToArray());
        }

        // One dot picture per kind: every sprite of the first such place (blinking dot and its highlight), placed and tinted as in the game.
        private static byte[] Mark(int kind)
        {
            Array icons = BridgeMod.Map.LivePlaceIcons;
            Type sprite = GameApi.Find("UISprite");
            if (icons == null || sprite == null) return null;
            foreach (object icon in icons)
            {
                GameObject go = icon != null ? GameApi.GetField(icon, null, "gameObject") as GameObject : null;
                if (go == null || (go.name.Contains("Red") ? 1 : 0) != kind) continue;
                byte[] png = Composite(go, 3f);
                if (png != null) return png;
            }
            return null;
        }

        // Every sprite under go (a place dot, the interior star), placed and tinted as in the game, as one PNG at px pixels per map unit.
        private static byte[] Composite(GameObject go, float px)
        {
            Type sprite = GameApi.Find("UISprite");
            if (go == null || sprite == null) return null;
            Component[] parts = go.GetComponentsInChildren(sprite, true);
            if (parts.Length == 0) return null;
            var rects = new List<Rect>();
            Rect bounds = new Rect();
            for (int i = 0; i < parts.Length; i++)
            {
                Transform t = parts[i].transform;
                Vector3 c = go.transform.InverseTransformPoint(t.position);
                Vector2 rel = (Vector2)GameApi.Invoke(parts[i], null, "get_relativeSize");
                Vector3 scale = new Vector3(t.lossyScale.x / go.transform.lossyScale.x, t.lossyScale.y / go.transform.lossyScale.y, 1f);
                Rect r = new Rect((c.x - scale.x * rel.x / 2f) * px, (c.y - scale.y * rel.y / 2f) * px, scale.x * rel.x * px, scale.y * rel.y * px);
                rects.Add(r);
                bounds = i == 0 ? r : Rect.MinMaxRect(Mathf.Min(bounds.xMin, r.xMin), Mathf.Min(bounds.yMin, r.yMin), Mathf.Max(bounds.xMax, r.xMax), Mathf.Max(bounds.yMax, r.yMax));
            }
            int w = Mathf.Max(4, Mathf.CeilToInt(bounds.width)), h = Mathf.Max(4, Mathf.CeilToInt(bounds.height));
            Color32[] result = new Color32[w * h];
            for (int i = 0; i < parts.Length; i++)
            {
                Texture tex; Rect uv; string kindName;
                if (!LiveMapProbe.Source(parts[i].transform, out tex, out uv, out kindName)) continue;
                int pw = Mathf.Max(1, Mathf.RoundToInt(rects[i].width)), ph = Mathf.Max(1, Mathf.RoundToInt(rects[i].height));
                int ox = Mathf.RoundToInt(rects[i].xMin - bounds.xMin), oy = Mathf.RoundToInt(rects[i].yMin - bounds.yMin);
                Color tint = Color.white;
                System.Reflection.PropertyInfo prop = parts[i].GetType().GetProperty("color");
                if (prop != null && prop.PropertyType == typeof(Color)) tint = (Color)prop.GetValue(parts[i], null);
                Texture2D t2 = new Texture2D(pw, ph, TextureFormat.RGBA32, false);
                t2.LoadRawTextureData(Grab(tex, uv, pw, ph, TextureFormat.RGBA32));
                Color32[] src = t2.GetPixels32();
                UnityEngine.Object.Destroy(t2);
                for (int y = 0; y < ph; y++)
                    for (int x = 0; x < pw; x++)
                    {
                        int dx = ox + x, dy = oy + y;
                        if (dx < 0 || dy < 0 || dx >= w || dy >= h) continue;
                        Color s = src[y * pw + x];
                        s *= tint;
                        Color d = result[dy * w + dx];
                        float a = s.a + d.a * (1f - s.a);
                        Color o = a > 0f ? (s * s.a + d * d.a * (1f - s.a)) / a : Color.clear;
                        o.a = a;
                        result[dy * w + dx] = o;
                    }
            }
            Texture2D png = new Texture2D(w, h, TextureFormat.RGBA32, false);
            png.SetPixels32(result);
            png.Apply();
            byte[] bytes = ImageConversion.EncodeToPNG(png);
            UnityEngine.Object.Destroy(png);
            return bytes;
        }

        // The game's red hero arrow: map_cursor_base under map_cursor, each tinted with its widget colour, as one PNG.
        private static byte[] Cursor()
        {
            GameObject icons = BridgeMod.Map.LiveIcons;
            if (icons == null) return null;
            Transform top = icons.transform.Find("icon_cursor/map_cursor");
            Transform bottom = icons.transform.Find("icon_cursor/map_cursor_base");
            if (top == null) return null;
            Texture tex; Rect uv; string kind;
            if (!LiveMapProbe.Source(top, out tex, out uv, out kind)) return null;
            int w = Mathf.Max(8, Mathf.RoundToInt(uv.width * tex.width)), h = Mathf.Max(8, Mathf.RoundToInt(uv.height * tex.height));
            Color32[] result = new Color32[w * h];
            foreach (Transform layer in new[] { bottom, top })
            {
                if (layer == null || !LiveMapProbe.Source(layer, out tex, out uv, out kind)) continue;
                Color tint = Color.white;
                foreach (Component c in layer.GetComponents<Component>())
                {
                    System.Reflection.PropertyInfo p = c != null ? c.GetType().GetProperty("color") : null;
                    if (p != null && p.PropertyType == typeof(Color)) { tint = (Color)p.GetValue(c, null); break; }
                }
                Texture2D t = new Texture2D(w, h, TextureFormat.RGBA32, false);
                t.LoadRawTextureData(Grab(tex, uv, w, h, TextureFormat.RGBA32));
                Color32[] px = t.GetPixels32();
                UnityEngine.Object.Destroy(t);
                for (int i = 0; i < px.Length; i++)
                {
                    Color s = px[i];
                    s *= tint;
                    Color d = result[i];
                    float a = s.a + d.a * (1f - s.a);
                    Color o = a > 0f ? (s * s.a + d * d.a * (1f - s.a)) / a : Color.clear;
                    o.a = a;
                    result[i] = o;
                }
            }
            Texture2D png = new Texture2D(w, h, TextureFormat.RGBA32, false);
            png.SetPixels32(result);
            png.Apply();
            byte[] bytes = ImageConversion.EncodeToPNG(png);
            UnityEngine.Object.Destroy(png);
            return bytes;
        }
    }
}
