using System;
using System.Diagnostics;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    // Live map, step 2: can the hero be followed without a copy of the game's map window? Twice a second the hero's
    // position and facing are read straight from the scene (as GUIMapWorld.GetPlayerInfo does) and, on the field,
    // turned into a spot on the area map with the formula of GUIMapWorld.GetLocalMapInfo. Log only; nothing is sent.
    internal static class LivePosProbe
    {
        public const bool Enabled = true;
        // GetLocalMapInfo: x - (-56000) + 2000, z - (-40000) + 2000; 16000 world units per tile; 0.032 / 0.028 map units per world unit.
        private const float OriginX = 58000f, OriginZ = 42000f, TileWorld = 16000f;
        // One tile of the saved sheet: 1024 wide, shown at the map's 512:448 shape.
        private const float SheetTileW = 1024f, SheetTileH = 896f;

        private static float nextAt;
        private static int lastMap = int.MinValue;
        private static Vector3 lastPos;
        private static float lastLogAt;
        private static bool broken;
        private static int misses, reads;
        private static double readMs;
        private static readonly Stopwatch Watch = new Stopwatch();

        public static void Tick()
        {
            if (!Enabled || broken || Time.realtimeSinceStartup < nextAt) return;
            nextAt = Time.realtimeSinceStartup + 0.5f;
            try
            {
                Watch.Reset();
                Watch.Start();
                Vector3 pos, rot;
                bool have = Read(out pos, out rot);
                int map = -1;
                try { map = GameApi.MapNo(); } catch (Exception) { }
                Watch.Stop();
                reads++;
                readMs += Watch.Elapsed.TotalMilliseconds;
                if (!have) { misses++; return; }

                bool mapChanged = map != lastMap;
                bool moved = (pos - lastPos).magnitude > 400f;
                bool due = Time.realtimeSinceStartup - lastLogAt > 5f && (pos - lastPos).magnitude > 1f;
                if (!mapChanged && !moved && !due) return;
                lastMap = map; lastPos = pos; lastLogAt = Time.realtimeSinceStartup;

                float facing = rot.y * Mathf.Rad2Deg - 180f;
                string spot = "";
                if (Mathf.Max(Mathf.Abs(pos.x), Mathf.Abs(pos.z)) > 2000f)
                {
                    float wx = pos.x + OriginX, wz = pos.z + OriginZ;
                    spot = string.Format(" | field map: tile {0},{1} sheet px {2:0},{3:0} of {4:0}x{5:0}",
                        Mathf.FloorToInt(wx / TileWorld), Mathf.FloorToInt(wz / TileWorld),
                        wx / TileWorld * SheetTileW, wz / TileWorld * SheetTileH, SheetTileW * 7, SheetTileH * 6);
                }
                else spot = " | small coordinates (town, dungeon or interior map)";
                MelonLogger.Msg(string.Format("live pos: map {0} pos ({1:0.0}, {2:0.0}, {3:0.0}) facing {4:0}{5}; reads {6} misses {7} avg {8:0.000} ms",
                    map, pos.x, pos.y, pos.z, facing, spot, reads, misses, readMs / Math.Max(1, reads)));
            }
            catch (Exception e)
            {
                broken = true;
                MelonLogger.Warning("live pos probe stopped: " + (e.InnerException ?? e).Message);
            }
        }

        // mloop.GetMainScene().GetControlChara(), then mgCModel.GetPosition / GetRotation. CppClass's implicit bool says whether
        // the character really exists (no hero during loads and some scenes); GetPlayerInfo itself would assert there.
        private static bool Read(out Vector3 pos, out Vector3 rot)
        {
            pos = rot = Vector3.zero;
            object scene = GameApi.Invoke(null, GameApi.Find("mloop"), "GetMainScene");
            if (scene == null) return false;
            object chara = GameApi.Invoke(scene, null, "GetControlChara");
            if (chara == null) return false;
            object exists = GameApi.Invoke(null, GameApi.Find("CppClass"), "op_Implicit", chara);
            if (exists is bool && !(bool)exists) return false;
            object p = GameApi.Invoke(chara, null, "GetPosition");
            object r = GameApi.Invoke(chara, null, "GetRotation");
            if (!(p is Vector3) || !(r is Vector3)) return false;
            pos = (Vector3)p; rot = (Vector3)r;
            return true;
        }
    }
}
