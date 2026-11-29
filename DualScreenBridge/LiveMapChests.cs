using System;
using System.Collections;
using System.Reflection;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    // Chest markers from DQ8MR's TreasureMarkers option. It draws them only on the field minimap (which this mod hides), from a
    // static list it keeps up to date there: each marker's chest position and two minimap icons, Unopened (red) and Opened (gray),
    // of which it shows the one that applies, or neither (option off, other floor). The live map reads that list.
    // Type 13: first line the sheet ("field" or a town art name), then "x y opened" per shown chest, in that sheet's pixels.
    internal static partial class LiveMap
    {
        private static Type markersType;
        private static FieldInfo markersList;
        private static MethodInfo markerWhere;
        private static FieldInfo unopenedField, openedField;
        private static bool chestsMissing;
        private static float nextChests;
        private static string lastChests;
        private static bool chestMarksSent;
        private static int chestLogs;

        private static void ChestsReset()
        {
            lastChests = null;
            chestMarksSent = false;
        }

        private static IList ChestMarkers()
        {
            if (chestsMissing) return null;
            if (markersType == null)
            {
                markersType = GameApi.Find("DQ8MR.Mods.Toolkit.TreasureMarkers");
                Type marker = GameApi.Find("DQ8MR.Mods.Toolkit.TreasureMarkers+Marker");
                if (markersType == null || marker == null) { chestsMissing = true; MelonLogger.Msg("live map: no TreasureMarkers in this game version"); return null; }
                const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
                markersList = markersType.GetField("_markers", all);
                markerWhere = markersType.GetMethod("Where", all, null, new[] { marker }, null);
                unopenedField = marker.GetField("Unopened", all);
                openedField = marker.GetField("Opened", all);
                if (markersList == null || markerWhere == null || unopenedField == null || openedField == null) { chestsMissing = true; MelonLogger.Msg("live map: TreasureMarkers has changed shape; no chests"); return null; }
            }
            return markersList.GetValue(null) as IList;
        }

        private static void ChestTick(BridgeClient client)
        {
            float now = Time.realtimeSinceStartup;
            if (now < nextChests) return;
            nextChests = now + 0.5f;
            IList markers = ChestMarkers();
            if (markers == null || lastState == null) return;
            string[] state = lastState.Split(' ');
            bool field = state[0] == "field";
            TdArt art = null;
            if (!field && (state[0] != "td" || state.Length < 2 || !tdArts.TryGetValue(state[1], out art))) return;
            int mode = field ? 0 : Convert.ToInt32(GameApi.Invoke(null, GameApi.Find("guidmap"), "get_GetDQMapMode"));
            var text = new System.Text.StringBuilder(field ? "field" : art.Name).Append('\n');
            int shown = 0;
            foreach (object m in markers)
            {
                GameObject shut = unopenedField.GetValue(m) as GameObject, open = openedField.GetValue(m) as GameObject;
                bool isOpen = open != null && open.activeSelf;
                if (!isOpen && (shut == null || !shut.activeSelf)) continue;
                Vector3 pos = (Vector3)markerWhere.Invoke(null, new[] { m });
                float x, y;
                if (field)
                {
                    x = (pos.x + OriginX) / TileWorld * TileW;
                    y = (pos.z + OriginZ) / TileWorld * TileH;
                }
                else
                {
                    if (!ChestTownPoint(mode, pos, out x, out y)) continue;
                    x = (x - art.L) / (art.R - art.L) * art.W;
                    y = (art.T - y) / (art.T - art.B) * art.H;
                }
                text.AppendFormat(System.Globalization.CultureInfo.InvariantCulture, "{0:0.0} {1:0.0} {2}\n", x, y, isOpen ? 1 : 0);
                shown++;
            }
            SendChestMarks(client);
            string result = text.ToString();
            if (result == lastChests) return;
            lastChests = result;
            client.Enqueue(BridgeClient.TypeChests, System.Text.Encoding.UTF8.GetBytes(result));
            if (chestLogs < 8) { chestLogs++; MelonLogger.Msg("live map: " + shown + " of " + markers.Count + " chest markers shown on " + (field ? "the field" : art.Name)); }
        }

        // Our own chest pictures (ChestArt), sent once per live session as marks 5 to 8: closed, opened, closed badge, opened badge.
        // Drawing takes about a second of CPU, so it runs once on a worker; the PNG encode (small) happens here on the main thread.
        private static volatile byte[][] chestRgba;
        private static byte[][] chestPng;
        private static int chestDrawing;

        private static void SendChestMarks(BridgeClient client)
        {
            if (chestMarksSent) return;
            if (chestPng == null)
            {
                if (chestRgba == null)
                {
                    if (System.Threading.Interlocked.Exchange(ref chestDrawing, 1) == 0)
                        System.Threading.ThreadPool.QueueUserWorkItem(delegate
                        {
                            try
                            {
                                var all = new byte[4][];
                                for (int i = 0; i < 4; i++) all[i] = ChestArt.Rgba(i % 2 == 1, i >= 2);
                                chestRgba = all;
                            }
                            catch (Exception e) { MelonLogger.Warning("live map: drawing the chest icons failed: " + e.Message); }
                        });
                    return;
                }
                chestPng = new byte[4][];
                int size = ChestArt.Size;
                for (int i = 0; i < 4; i++)
                {
                    // ChestArt rows go top down; Unity's pixel rows go bottom up.
                    byte[] src = chestRgba[i], flipped = new byte[src.Length];
                    for (int y = 0; y < size; y++) Buffer.BlockCopy(src, y * size * 4, flipped, (size - 1 - y) * size * 4, size * 4);
                    Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                    tex.LoadRawTextureData(flipped);
                    tex.Apply();
                    chestPng[i] = ImageConversion.EncodeToPNG(tex);
                    UnityEngine.Object.Destroy(tex);
                }
            }
            chestMarksSent = true;
            for (int i = 0; i < 4; i++)
            {
                byte[] payload = new byte[chestPng[i].Length + 1];
                payload[0] = (byte)(5 + i);
                Buffer.BlockCopy(chestPng[i], 0, payload, 1, chestPng[i].Length);
                client.Enqueue(BridgeClient.TypeMark, payload);
            }
            MelonLogger.Msg("live map: sent the four chest icons (" + (chestPng[0].Length + chestPng[1].Length + chestPng[2].Length + chestPng[3].Length) + " bytes)");
        }

        // The same sums as the hero's spot (GUIMapTownAndDungeon.SetCursorTown/SetCursorDungeon) for a chest's position.
        private static bool ChestTownPoint(int mode, Vector3 pos, out float x, out float y)
        {
            x = y = 0f;
            Type gm = GameApi.Find("guidmap");
            if (mode == 2)
            {
                object info = GameApi.Invoke(null, gm, "get_GetTownMapInfo");
                if (!Exists(info) || conv == null) return false;
                conv.fieldOfView = Convert.ToSingle(GameApi.GetField(info, null, "TownDebugFov"));
                conv.nearClipPlane = 1f;
                conv.farClipPlane = 5000f;
                conv.aspect = 1.333333f;
                conv.transform.position = (Vector3)GameApi.GetField(info, null, "TownCamPos") * 20f;
                conv.transform.LookAt((Vector3)GameApi.GetField(info, null, "TownCamRef") * 20f);
                Vector3 v = conv.WorldToViewportPoint(pos);
                x = -(v.x - 0.5f) * 640f;
                y = (v.y - 0.5f) * 510f + 38f;
                return true;
            }
            if (mode == 1)
            {
                object info = GameApi.Invoke(null, gm, "GetNowActiveDngBaseInfo", pos);
                if (!Exists(info)) return false;
                object[] args = { pos, Vector3.zero };
                GameApi.Invoke(null, gm, "SetActiveHosei", args);
                pos = (Vector3)args[0];
                float[] offset = (float[])GameApi.GetField(info, null, "center_offset");
                float[] scale = (float[])GameApi.GetField(info, null, "scale");
                float ax = (pos.x - offset[0]) * scale[0], ay = (pos.z - offset[1]) * scale[1];
                float r = Convert.ToSingle(GameApi.Invoke(null, gm, "get_DngCurRotOffset"));
                float bx = ax * Mathf.Cos(r) - ax * Mathf.Sin(r);
                float by = ay * Mathf.Sin(r) + ay * Mathf.Cos(r);
                x = bx * 1.25f;
                y = (-by + 38f) * 0.9960938f;
                return true;
            }
            return false;
        }
    }
}
