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
        // Proved 2026-11-28 (v0.6.58); its reads now serve LiveMap, the log lines are off.
        public const bool Enabled = false;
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
        private static System.Reflection.MethodInfo mainScene, controlChara, exists, getPos, getRot;
        private static Type sceneType, charaType;

        public static bool Read(out Vector3 pos, out Vector3 rot)
        {
            pos = rot = Vector3.zero;
            if (mainScene == null)
            {
                mainScene = Method(GameApi.Find("mloop"), "GetMainScene", 0);
                Type cpp = GameApi.Find("CppClass");
                foreach (System.Reflection.MethodInfo m in cpp.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
                    if (m.Name == "op_Implicit" && m.ReturnType == typeof(bool)) exists = m;
            }
            object scene = mainScene.Invoke(null, null);
            if (scene == null) return false;
            if (scene.GetType() != sceneType) { sceneType = scene.GetType(); controlChara = Method(sceneType, "GetControlChara", 0); }
            object chara = controlChara.Invoke(scene, null);
            if (chara == null) return false;
            if (exists != null && !(bool)exists.Invoke(null, new object[] { chara })) return false;
            if (chara.GetType() != charaType)
            {
                charaType = chara.GetType();
                getPos = Method(charaType, "GetPosition", 0);
                getRot = Method(charaType, "GetRotation", 0);
            }
            pos = (Vector3)getPos.Invoke(chara, null);
            rot = (Vector3)getRot.Invoke(chara, null);
            return true;
        }

        private static System.Reflection.MethodInfo Method(Type type, string name, int args)
        {
            for (Type t = type; t != null; t = t.BaseType)
                foreach (System.Reflection.MethodInfo m in t.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly))
                    if (m.Name == name && m.GetParameters().Length == args) return m;
            throw new MissingMethodException(type.Name + "." + name);
        }
    }
}
