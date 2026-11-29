using System;
using System.Collections.Generic;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    // Live field map: the app draws the field area map itself. Once, the 42 field tiles and the hero cursor go to the app (it keeps
    // them on the device); after that only the hero's spot and facing go, about ten times a second, read straight from the scene.
    // Off until the app sends "live:on"; "live:need:<tile indices>[;cursor]" says what the app is missing.
    internal static class LiveMap
    {
        // Field: map 27. GUIMapWorld.GetLocalMapInfo: x + 58000, z + 42000, 16000 world units per tile, 7x6 tiles, row a at the top.
        // Tiles show at 512:448, so the app's sheet is 1024x896 per tile.
        private const int FieldMap = 27;
        private const float OriginX = 58000f, OriginZ = 42000f, TileWorld = 16000f, TileW = 1024f, TileH = 896f;
        private const float SendInterval = 0.1f;

        private static bool on;
        private static readonly Queue<int> need = new Queue<int>();
        private static bool needCursor;
        private static float nextSend, nextTile;
        private static string lastState;
        private static int lastMap = int.MinValue;
        private static int skipReads;
        private static volatile int encoding;
        private static readonly JpegEncoder Encoder = new JpegEncoder();
        private static int sentTiles, logs;
        private static bool failed;

        public static void Command(string command)
        {
            if (command == "live:on") { on = true; lastState = null; }
            else if (command == "live:off") { on = false; need.Clear(); needCursor = false; }
            else if (command.StartsWith("live:need:"))
            {
                need.Clear();
                string rest = command.Substring(10);
                needCursor = rest.Contains("cursor");
                foreach (string part in rest.Split(',', ';'))
                {
                    int index;
                    if (int.TryParse(part, out index) && index >= 0 && index < 42) need.Enqueue(index);
                }
                MelonLogger.Msg("live map: app needs " + need.Count + " tiles" + (needCursor ? " and the cursor" : ""));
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
                    if (state != lastState) { lastState = state; client.SetLive(state); }
                }
                if ((need.Count > 0 || needCursor) && now >= nextTile && encoding == 0)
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
            if (map != lastMap) { lastMap = map; skipReads = 2; }
            if (map != FieldMap || GameApi.InBattle()) return "off";
            Vector3 pos, rot;
            if (!LivePosProbe.Read(out pos, out rot)) return lastState ?? "off";
            // The first reads after a map change can still carry the old map's position.
            if (skipReads > 0) { skipReads--; return lastState ?? "off"; }
            if (Mathf.Max(Mathf.Abs(pos.x), Mathf.Abs(pos.z)) <= 2000f) return "off";
            float x = (pos.x + OriginX) / TileWorld * TileW, y = (pos.z + OriginZ) / TileWorld * TileH;
            float facing = rot.y * Mathf.Rad2Deg - 180f;
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "field {0:0.0} {1:0.0} {2:0}", x, y, facing);
        }

        // One tile (or the cursor) per call: blit on the main thread, JPEG on a worker so the game does not stall.
        private static void SendArt(BridgeClient client)
        {
            GameObject all = BridgeMod.Map.LiveTiles;
            if (all == null) return;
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
            Texture tex; Rect uv; string kind;
            if (tile == null || !LiveMapProbe.Source(tile, out tex, out uv, out kind)) { need.Dequeue(); return; }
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
