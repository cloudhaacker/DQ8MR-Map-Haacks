// Shops on the live map. Map Haacks 0.34.0. Design: cloudhaacker; code: Claude (AI).
//
// The game lists each town's shops for its painted map: what kind, and where on the painting. Where they stand in the real town comes from the
// town's own doors: the nearest one in front of the mark; for a well the way down into it; a stall has none, so the ground under its mark is
// taken, through the painting's own camera. Written down for each town he has been in (shops_seen.txt), so the field and other towns show them too.
// LiveChests draws them along with the chests.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    internal static class LiveShops
    {
        internal struct Shop { public int Kind; public Vector3 At; }

        internal static Dictionary<string, List<Shop>> places;
        private static readonly Texture2D[] pics = new Texture2D[ShopModel.Kinds];
        private static readonly byte[][] drawn = new byte[ShopModel.Kinds][];
        private static bool drawing, failed;
        private static float nextLook;
        private static int learnt, tries, triesFor, waited;

        private static string ListFile { get { return Path.Combine(Path.GetDirectoryName(FieldPhoto.Dir), "shops_seen.txt"); } }

        internal static Dictionary<string, List<Shop>> Places()
        {
            if (places != null) return places;
            places = new Dictionary<string, List<Shop>>();
            if (!File.Exists(ListFile)) return places;
            foreach (string line in File.ReadAllLines(ListFile))
            {
                string[] p = line.Trim().Split(' ');
                float x, y, z; int kind;
                if (p.Length != 5 || p[0].StartsWith("#") || !int.TryParse(p[1], out kind) || kind < 0 || kind >= ShopModel.Kinds || !Number(p[2], out x) || !Number(p[3], out y) || !Number(p[4], out z)) continue;
                List<Shop> list;
                if (!places.TryGetValue(p[0], out list)) places[p[0]] = list = new List<Shop>();
                list.Add(new Shop { Kind = kind, At = new Vector3(x, y, z) });
            }
            return places;
        }
        private static bool Number(string s, out float f) { return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out f); }

        // Once a second while he walks about in a town, until its shops are found; again on the next visit, as the story can change a town.
        internal static void Tick()
        {
            if (failed || MapKey.Busy || Time.unscaledTime < nextLook) return;
            nextLook = Time.unscaledTime + 1f;
            try
            {
                int map = GameApi.MapNo();
                if (map != triesFor) { triesFor = map; tries = 0; learnt = 0; waited = 0; }
                if (map <= 0 || map == MapGeo.FieldMap || learnt == map || tries >= 20 || GameApi.InBattle()) return;
                Type gm = GameApi.Find("guidmap");
                if (Convert.ToInt32(GameApi.Invoke(null, gm, "get_GetDQMapMode")) != 2) return;
                string place = TownOnField.Kept.PlaceName(map, true, false);
                if (place == null) return;
                // The list is the last town's until the game has read this one's.
                if (Convert.ToInt32(GameApi.GetField(null, gm, "mInfoReadFinishedMapNo")) != map)
                {
                    if (++waited == 30) MelonLogger.Msg("live shops: the game hasn't read this town's marks yet (" + place + ")");
                    return;
                }
                tries++;
                Learn(map, place, gm);
            }
            catch (Exception e) { failed = true; MelonLogger.Msg("live shops: switched off: " + (e.InnerException ?? e)); }
        }

        private static void Learn(int map, string place, Type gm)
        {
            int marks = Convert.ToInt32(GameApi.Invoke(null, gm, "get_GetTownMarkNum"));
            List<TownOnField.Way> ways = TownOnField.WaysIn();
            if (ways.Count == 0 && tries < 5) return;                     // the town isn't all there yet
            MapGeo.Painting art = MapGeo.PaintingNow();
            if (art == null) return;
            Vector3 hero, rot;
            if (!LivePosProbe.Read(out hero, out rot)) return;
            float low = hero.y * 0.05f;
            foreach (TownOnField.Way w in ways) low = Mathf.Min(low, w.At.y);
            var list = new List<Shop>();
            var say = new System.Text.StringBuilder();
            for (int i = 0; i < marks; i++)
            {
                object mark = GameApi.Invoke(null, gm, "GetTownMarkInfo", i);
                if (mark == null) continue;
                int kind = Convert.ToInt32(GameApi.GetField(mark, null, "id"));
                if (kind < 0 || kind >= ShopModel.Kinds) continue;
                int[] xy = (int[])GameApi.GetField(mark, null, "xy");
                short[] tex = (short[])GameApi.GetField(GameApi.Invoke(null, gm, "GetTownNaviMarkInfo", kind), null, "tex");
                // GUIMapTownAndDungeon.SetTownIconPos
                var mu = new Vector2((xy[0] + tex[2] * 0.5f) * 1.25f, -(xy[1] + tex[3] * 0.5f) * 1.13f + 38f);
                float off;
                Vector3 at;
                TownOnField.Way door;
                string how;
                if (Door(art, mu, kind == Well, ways, out door, out off)) { at = door.At; how = string.Format(CultureInfo.InvariantCulture, "door to {0}, {1:0.0} m", door.To, off); }
                else if (TownOnField.GroundOn(art.RayAt(mu), low - 3f, out at)) how = "the ground under its mark";
                else { say.Append(" ").Append(ShopModel.Names[kind]).Append(" (no place found);"); continue; }
                list.Add(new Shop { Kind = kind, At = at });
                say.AppendFormat(CultureInfo.InvariantCulture, " {0} at {1:0.0},{2:0.0},{3:0.0} ({4});", ShopModel.Names[kind], at.x, at.y, at.z, how);
            }
            if (list.Count == 0 && marks > 0 && tries < 20) return;
            learnt = map;
            MelonLogger.Msg("live shops: " + place + ": " + list.Count + " of " + marks + ", " + ways.Count + " doors:" + say);
            Places()[place] = list;
            var lines = new List<string> { "# place, kind (0 inn, 1 bank, 2 armour, 3 weapons, 4 bar, 5 items, 6 church, 7 well), where it stands (Map Haacks writes this)" };
            foreach (var kv in places) foreach (Shop s in kv.Value) lines.Add(string.Format(CultureInfo.InvariantCulture, "{0} {1} {2:0.00} {3:0.00} {4:0.00}", kv.Key, s.Kind, s.At.x, s.At.y, s.At.z));
            File.WriteAllLines(ListFile, lines.ToArray());
        }

        private const int Well = 7;

        // Checked against the files of three towns: the shop's own door is within 12 m of the spot under its mark, at the door's height, and on the
        // painting it never stands above the mark, which sits on the house. A door further up belongs to the house behind a stall.
        private static bool Door(MapGeo.Painting art, Vector2 mu, bool well, List<TownOnField.Way> ways, out TownOnField.Way best, out float off)
        {
            best = default(TownOnField.Way); off = 12f;
            bool any = false;
            foreach (TownOnField.Way w in ways)
            {
                if (w.Well != well) continue;
                Vector3 under;
                if (!Under(art.RayAt(mu), w.At.y, out under)) continue;
                float d = Mathf.Sqrt((under.x - w.At.x) * (under.x - w.At.x) + (under.z - w.At.z) * (under.z - w.At.z));
                if (d >= off || !well && art.MuOf(w.At).y - mu.y > 12f) continue;
                off = d; best = w; any = true;
            }
            return any;
        }

        private static bool Under(Ray r, float y, out Vector3 p)
        {
            p = Vector3.zero;
            if (r.direction.y > -1e-3f) return false;
            float t = (y - r.origin.y) / r.direction.y;
            p = r.origin + r.direction * t;
            return t > 0f;
        }

        // The picture of a kind once it is drawn; they come one by one in the first seconds after the start.
        internal static Texture2D Picture(int kind)
        {
            if (pics[kind] != null) return pics[kind];
            if (!drawing)
            {
                drawing = true;
                new System.Threading.Thread(delegate ()
                {
                    try { for (int i = 0; i < ShopModel.Kinds; i++) { byte[] b = Halo.Add(ShopModel.Rgba(i), ShopModel.Size, 0.95f); lock (drawn) drawn[i] = b; } }
                    catch (Exception e) { MelonLogger.Msg("live shops: drawing the emblems failed: " + e.Message); }
                }) { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal }.Start();
                return null;
            }
            byte[] done;
            lock (drawn) { done = drawn[kind]; drawn[kind] = null; }
            return done == null ? null : pics[kind] = LiveChests.Make(done, ShopModel.Size + 2 * Halo.Room);
        }
    }
}
