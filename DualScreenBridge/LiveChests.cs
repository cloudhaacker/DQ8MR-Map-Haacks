// Chests on the live map. Map Haacks 0.31.0. Design: cloudhaacker; code: Claude (AI).
//
// Like small emblems floating over their spot, with a soft shadow on the ground under them, always facing the camera. They are drawn over the
// flight's picture, so no tree or roof hides one. MapChests finds the chests of the place he is in; they are written down with the number of
// their flag in the save (chests_seen.txt), so a town's view can show the land's chests and the field's view those of the towns he has been to,
// and each turns grey as soon as the save says it is open.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    internal static class LiveChests
    {
        internal struct Chest { public Vector3 At; public int Flag; public bool Open; }
        private struct Mark { public Vector3 Screen; public bool Open; public Texture2D Shop; public float Alpha; }

        private static Dictionary<string, List<Chest>> places;
        private static readonly List<Mark> marks = new List<Mark>();
        private static Texture2D shut, open, shadow;
        private static volatile byte[][] drawn;
        private static bool drawing, failed;
        private static float alpha, nextFlags;
        private static int said;

        private static string ListFile { get { return Path.Combine(Path.GetDirectoryName(FieldPhoto.Dir), "chests_seen.txt"); } }

        private static void Load()
        {
            if (places != null) return;
            places = new Dictionary<string, List<Chest>>();
            if (!File.Exists(ListFile)) return;
            string[] lines = File.ReadAllLines(ListFile);
            if (lines.Length == 0 || lines[0] != Head) return;      // 0.31.0's held the chests of the whole world
            foreach (string line in lines)
            {
                string[] p = line.Trim().Split(' ');
                float x, y, z; int flag;
                if (p.Length != 5 || p[0].StartsWith("#") || !int.TryParse(p[1], out flag) || !Number(p[2], out x) || !Number(p[3], out y) || !Number(p[4], out z)) continue;
                List<Chest> list;
                if (!places.TryGetValue(p[0], out list)) places[p[0]] = list = new List<Chest>();
                { list.Add(new Chest { Flag = flag, At = new Vector3(x, y, z) }); flags.Add(flag); }
            }
        }

        private const string Head = "# 2: place, number of the chest's flag in the save, where it stands (Map Haacks writes this)";
        private static readonly HashSet<int> flags = new HashSet<int>();
        internal static bool Knows(int flag) { try { Load(); } catch (Exception e) { Fail(e); } return flags.Contains(flag); }

        // The game knows how high a field chest stands only once its block is loaded near him; until then its list says 0, and the emblem slid
        // about over the land as the camera turned (0.31.0, cloudhaacker). These are measured on the first continent's own land, by flag. What
        // the game says when he comes near counts for more, here and on the other continents.
        private static readonly Dictionary<int, float> heights = new Dictionary<int, float>
        {
            { 1900, 29.93f }, { 1901, 30.16f }, { 1902, 33.10f }, { 1903, 35.74f }, { 1904, 35.53f }, { 1905, 27.08f }, { 1907, 35.89f },
            { 1934, 28.45f }, { 1935, 11.44f }, { 1936, 25.05f }, { 1937, 30.23f }, { 1938, 21.61f }, { 1939, 2.96f },
        };

        private static bool Number(string s, out float f) { return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out f); }

        // From MapChests, twice a second: the chests of the place he is in, in the scene's own metres.
        internal static void Learn(string place, List<Chest> found)
        {
            if (failed || string.IsNullOrEmpty(place) || found.Count == 0) return;
            try
            {
                Load();
                List<Chest> list;
                if (!places.TryGetValue(place, out list)) places[place] = list = new List<Chest>();
                int added = 0, moved = 0;
                foreach (Chest c0 in found)
                {
                    Chest c = c0;
                    bool told = Mathf.Abs(c.At.y) > 0.01f;
                    float y;
                    if (!told && heights.TryGetValue(c.Flag, out y)) c.At.y = y;
                    int i = list.FindIndex(o => o.Flag == c.Flag);
                    // Never fewer: some of a place's parts come in late, and a chest can be away for a part of the story.
                    if (i < 0) { list.Add(c); flags.Add(c.Flag); added++; }
                    else if (told && (list[i].At - c.At).sqrMagnitude > 0.1f) { list[i] = c; moved++; }
                }
                if (added + moved == 0) return;
                nextFlags = 0f;
                var lines = new List<string> { Head };
                foreach (var kv in places) foreach (Chest c in kv.Value) lines.Add(string.Format(CultureInfo.InvariantCulture, "{0} {1} {2:0.00} {3:0.00} {4:0.00}", kv.Key, c.Flag, c.At.x, c.At.y, c.At.z));
                File.WriteAllLines(ListFile, lines.ToArray());
                MelonLogger.Msg("live chests: " + place + ": " + added + " new, " + moved + " put right, " + list.Count + " in all");
            }
            catch (Exception e) { Fail(e); }
        }

        private static void Fail(Exception e) { failed = true; marks.Clear(); MelonLogger.Msg("live chests: switched off: " + (e.InnerException ?? e)); }

        private static void ReadFlags()
        {
            if (Time.unscaledTime < nextFlags) return;
            nextFlags = Time.unscaledTime + 0.5f;
            object save = GameApi.Invoke(null, GameApi.Find("dq_main"), "get_SaveData"), scenario = save != null ? GameApi.Invoke(save, null, "get_Scenario") : null;
            if (scenario == null) return;
            foreach (List<Chest> list in places.Values)
                for (int i = 0; i < list.Count; i++)
                {
                    Chest c = list[i];
                    c.Open = c.Flag >= 0 && (bool)GameApi.Invoke(scenario, null, "GetTreasureFlag", c.Flag);
                    list[i] = c;
                }
        }

        // Every frame, after the flight's camera has moved.
        internal static void Tick()
        {
            if (failed) return;
            try
            {
                if (!Pictures()) return;
                LiveShops.Picture(0);
                if (MapKey.Hovering && MapKey.DevTools && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)))
                {
                    // 0.35.0: plus and minus as well; "Ctrl+Shift+." was read as plus (cloudhaacker).
                    int step = Input.GetKeyDown(KeyCode.Period) || Input.GetKeyDown(KeyCode.Equals) || Input.GetKeyDown(KeyCode.KeypadPlus) || Input.GetKeyDown(KeyCode.Plus) ? 1 : Input.GetKeyDown(KeyCode.Comma) || Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus) ? -1 : 0;
                    if (step != 0)
                    {
                        bool shop = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                        var size = shop ? MapKey.liveShopSizePref : MapKey.liveChestSizePref;
                        float to = Mathf.Clamp(Mathf.Round(size.Value * 10f + step) / 10f, 0.4f, 3f);
                        size.Value = to;
                        MelonPreferences.Save();
                        string text = (shop ? "Shops" : "Chests") + " on the live map: size " + to.ToString("0.0", CultureInfo.InvariantCulture);
                        MelonLogger.Msg(text); FieldPhoto.Say(text + "  (Ctrl and plus or minus; with Shift: the shops)", 3f);
                    }
                }
                bool show = MapKey.Hovering && (MapChests.ModePref() != 0 || MapKey.liveShopsPref.Value) && MapKey.FlyCamera != null;
                alpha = Mathf.MoveTowards(alpha, show ? 1f : 0f, Time.unscaledDeltaTime * (show ? 3f : 8f));
                marks.Clear();
                if (alpha <= 0f || MapKey.FlyCamera == null) return;
                Load();
                ReadFlags();
                Camera cam = MapKey.FlyCamera;
                int known = 0, shops = 0;
                if (MapChests.ModePref() != 0) foreach (var kv in places)
                {
                    Matrix4x4 to;
                    if (!TownOnField.Kept.PlaceOf(kv.Key, out to)) continue;
                    foreach (Chest c in kv.Value)
                    {
                        if (c.Open && MapChests.ModePref() == 1) continue;
                        known++;
                        Vector3 v = cam.WorldToViewportPoint(to.MultiplyPoint3x4(c.At));
                        if (v.z < 1f || v.x < -0.1f || v.x > 1.1f || v.y < -0.1f || v.y > 1.1f) continue;
                        marks.Add(new Mark { Screen = v, Open = c.Open, Alpha = 1f });
                    }
                }
                // Shops: gone from so far up that a town's would lie in one heap.
                if (MapKey.liveShopsPref.Value) foreach (var kv in LiveShops.Places())
                {
                    Matrix4x4 to;
                    if (!TownOnField.Kept.PlaceOf(kv.Key, out to)) continue;
                    foreach (LiveShops.Shop s in kv.Value)
                    {
                        Vector3 v = cam.WorldToViewportPoint(to.MultiplyPoint3x4(s.At));
                        if (v.z < 1f || v.x < -0.1f || v.x > 1.1f || v.y < -0.1f || v.y > 1.1f) continue;
                        float tall = cam.orthographic ? 2f * cam.orthographicSize : 2f * v.z * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad), there = Mathf.InverseLerp(ShopsGone, ShopsFull, tall);
                        Texture2D pic = there > 0f ? LiveShops.Picture(s.Kind) : null;
                        if (pic != null) { marks.Add(new Mark { Screen = v, Shop = pic, Alpha = there }); shops++; }
                    }
                }
                marks.Sort((a, b) => b.Screen.z.CompareTo(a.Screen.z));         // the nearest last, on top
                if (alpha >= 1f && said < 12 && known != lastKnown) { said++; lastKnown = known; MelonLogger.Msg("live chests: " + known + " on this view's land, " + (marks.Count - shops) + " in the picture, and " + shops + " shops"); }
            }
            catch (Exception e) { Fail(e); }
        }
        private static int lastKnown = -1;
        private const float ShopsFull = 260f, ShopsGone = 420f;             // metres from the picture's bottom to its top

        // From the overlay, over the flight's picture.
        internal static void Draw()
        {
            if (failed || marks.Count == 0 || alpha <= 0f || MapKey.FlyCamera == null || Event.current.type != EventType.Repaint) return;
            float w = Screen.width, h = Screen.height, down = Mathf.Abs(MapKey.FlyCamera.transform.forward.y);
            Color was = GUI.color;
            foreach (Mark m in marks)
            {
                // 0.33.0 (cloudhaacker): nearly as big as on the painted map when the whole land is in view, and a little smaller close up. The
                // picture has a margin: the chest itself is about two thirds of this.
                float far = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(Mathf.Log(40f), Mathf.Log(500f), Mathf.Log(Mathf.Max(1f, m.Screen.z))));
                float size = h * Mathf.Lerp(0.056f, 0.074f, far) * Mathf.Clamp(m.Shop != null ? MapKey.liveShopSizePref.Value * 1.1f : MapKey.liveChestSizePref.Value, 0.4f, 3f), a = alpha * m.Alpha;
                float x = m.Screen.x * w, y = (1f - m.Screen.y) * h, wide = size * 0.95f, flat = wide * Mathf.Lerp(0.22f, 0.8f, down);
                GUI.color = new Color(1f, 1f, 1f, a * (m.Open ? 0.3f : 0.5f));
                GUI.DrawTexture(new Rect(x - wide / 2f, y - flat / 2f, wide, flat), shadow, ScaleMode.StretchToFill, true);
                GUI.color = new Color(1f, 1f, 1f, a);
                float room = size * Halo.Room / ChestModel.Size;
                GUI.DrawTexture(new Rect(x - size / 2f - room, y - size * 1.02f - room, size + 2f * room, size + 2f * room), m.Shop != null ? m.Shop : m.Open ? open : shut, ScaleMode.StretchToFill, true);
            }
            GUI.color = was;
        }

        private static bool Pictures()
        {
            if (shut != null) return true;
            if (drawn == null)
            {
                if (drawing) return false;
                drawing = true;
                new System.Threading.Thread(delegate ()
                {
                    try { drawn = new[] { Halo.Add(ChestModel.Rgba(false), ChestModel.Size, 0.95f), Halo.Add(ChestModel.Rgba(true), ChestModel.Size, 0.45f) }; }
                    catch (Exception e) { MelonLogger.Msg("live chests: drawing the chest failed: " + e.Message); }
                }) { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal }.Start();
                return false;
            }
            open = Make(drawn[1], ChestModel.Size + 2 * Halo.Room);
            const int n = 64;
            var soft = new byte[n * n * 4];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f, a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    soft[(y * n + x) * 4 + 3] = (byte)(255f * a * a * (3f - 2f * a));
                }
            shadow = Make(soft, n);
            shut = Make(drawn[0], ChestModel.Size + 2 * Halo.Room);
            return true;
        }

        internal static Texture2D Make(byte[] rows, int n)
        {
            var px = new Color32[n * n];                        // rows go top down here, bottom up in Unity
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { int o = (y * n + x) * 4; px[(n - 1 - y) * n + x] = new Color32(rows[o], rows[o + 1], rows[o + 2], rows[o + 3]); }
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
            tex.SetPixels32(px);
            tex.Apply(true, true);
            return tex;
        }
    }
}
