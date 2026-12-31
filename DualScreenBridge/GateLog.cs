// Map Haacks 0.12.6: where towns sit on the field (measuring build).
//
// To lay a town's picture on the field map (and the field around a town during the fly-away) we need each town's place on
// the field: offset, turn and size between the town's own coordinates and the field's. The game keeps no table of that (the
// hero's arrival spot comes from each map's own script), so we measure it: every time the hero goes from one map to
// another, we note where he stood last on the old map and where he stands, settled, on the new one. A town with two gates
// (Farebury) gives two pairs, which is enough for offset, turn and size. Each pair is logged and appended to
// UserData/DualScreenBridge/gates.txt (one line per crossing) so the placements build up as the game is played.
using System;
using System.IO;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    internal static class GateLog
    {
        private static int lastMap = int.MinValue, fromMap = int.MinValue, logs;
        private static Vector3 lastPos, fromPos;
        private static float lastYaw, fromYaw, nextSample, settleAt;
        private static string lastName = "", fromName = "";
        private static bool waiting;

        // From MapKey.Update, every frame; samples 5 times a second.
        public static void Tick()
        {
            if (!MapKey.Debug && !MapKey.DevTools) return;   // 0.14.0: a tool for lining up new towns: with DebugLog on, or (0.22.1) with MapCamera installed
            float now = Time.unscaledTime;
            if (now < nextSample) return;
            nextSample = now + 0.2f;
            try
            {
                int map = GameApi.MapNo();
                Transform hero = GameApi.HeroTransform();
                string d;
                bool free = hero != null && GameApi.HasPlayer() && GameApi.PlayerFree(out d) && !GameApi.InBattle();
                if (map != lastMap && lastMap != int.MinValue && map > 0)
                {
                    // A new map: remember the last good spot on the old one; wait for the hero to settle on the new one.
                    if (!waiting) { fromMap = lastMap; fromPos = lastPos; fromYaw = lastYaw; fromName = lastName; }
                    waiting = true;
                    settleAt = now + 0.6f;
                }
                if (map > 0) lastMap = map;
                if (!free) { if (waiting) settleAt = now + 0.6f; return; }
                if (waiting && now >= settleAt)
                {
                    waiting = false;
                    Write(fromMap, fromName, fromPos, fromYaw, map, GameApi.LocationName(), hero.position, hero.eulerAngles.y);
                }
                if (!waiting) { lastPos = hero.position; lastYaw = hero.eulerAngles.y; lastName = GameApi.LocationName() ?? ""; }
            }
            catch (Exception e)
            {
                if (logs < 50) { logs++; MelonLogger.Msg("gates: " + (e.InnerException ?? e).Message); }
                nextSample = now + 5f;
            }
        }

        private static void Write(int a, string an, Vector3 ap, float ay, int b, string bn, Vector3 bp, float by)
        {
            if (a == b || a <= 0) return;
            string line = "map " + a + " (" + an + ") at " + V(ap) + " facing " + ay.ToString("0") + " -> map " + b + " (" + bn + ") at " + V(bp) + " facing " + by.ToString("0");
            if (logs < 50) { logs++; MelonLogger.Msg("gates: " + line); }
            try
            {
                string dir = Path.Combine(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "UserData"), "DualScreenBridge");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "gates.txt"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + line + Environment.NewLine);
            }
            catch (Exception) { }
        }

        private static string V(Vector3 v) { return v.x.ToString("0.00") + "," + v.y.ToString("0.00") + "," + v.z.ToString("0.00"); }
    }
}
