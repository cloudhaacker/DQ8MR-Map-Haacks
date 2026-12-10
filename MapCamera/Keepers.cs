using System;
using System.Collections.Generic;
using System.Reflection;
using MelonLoader;
using UnityEngine;

namespace MapCamera
{
    // Puts the game's own camera back exactly as it was when photo mode or the fly test started. In 0.3.1 the hero's camera came
    // back zoomed far out after the photo camera had gone far away. The game's camera controller is CScene.GetActiveCamera()
    // (CCameraControl, with its CameraParam objects); every field of it, and of its plain-class fields one level down, is copied
    // on entry and written back on exit, and the fields that had changed are logged so we learn what moved it.
    internal class CameraKeeper
    {
        private object control;
        private readonly List<KeyValuePair<FieldInfo, object>> fields = new List<KeyValuePair<FieldInfo, object>>();
        private readonly List<KeyValuePair<object, List<KeyValuePair<FieldInfo, object>>>> inner = new List<KeyValuePair<object, List<KeyValuePair<FieldInfo, object>>>>();
        private int zoomSetting;
        private FieldInfo zoomField;
        private Transform mainT;
        private Vector3 mainPos;
        private Quaternion mainRot;
        private float mainFov;
        private Camera mainCam;

        public static CameraKeeper Take(Camera main)
        {
            var k = new CameraKeeper();
            try
            {
                if (main != null) { k.mainT = main.transform; k.mainPos = main.transform.position; k.mainRot = main.transform.rotation; k.mainFov = main.fieldOfView; k.mainCam = main; }
                Type loop = Game.Find("mloop");
                object scene = loop != null ? Game.Invoke(null, loop, "GetMainScene") : null;
                MethodInfo active = scene != null ? scene.GetType().GetMethod("GetActiveCamera", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, Type.EmptyTypes, null) : null;
                k.control = active != null ? active.Invoke(scene, null) : null;
                if (k.control != null)
                {
                    Copy(k.control, k.fields);
                    foreach (KeyValuePair<FieldInfo, object> f in k.fields)
                    {
                        object v = f.Value;
                        if (v == null || v is UnityEngine.Object || v is string || v.GetType().IsValueType || v is Array || v is Delegate) continue;
                        if (v.GetType().Assembly != k.control.GetType().Assembly) continue;
                        var list = new List<KeyValuePair<FieldInfo, object>>();
                        Copy(v, list);
                        k.inner.Add(new KeyValuePair<object, List<KeyValuePair<FieldInfo, object>>>(v, list));
                    }
                }
                Type ccc = Game.Find("CCameraControl");
                k.zoomField = ccc != null ? ccc.GetField("cameraZoomSetting", BindingFlags.Public | BindingFlags.Static) : null;
                if (k.zoomField != null) k.zoomSetting = (int)k.zoomField.GetValue(null);
            }
            catch (Exception e) { MelonLogger.Msg("MapCamera: game camera not recorded: " + e.Message); }
            return k;
        }

        public void Restore()
        {
            try
            {
                var changed = new List<string>();
                if (control != null)
                {
                    Put(control, fields, changed, "");
                    foreach (var p in inner) Put(p.Key, p.Value, changed, p.Key.GetType().Name + ".");
                }
                if (zoomField != null && (int)zoomField.GetValue(null) != zoomSetting) { changed.Add("cameraZoomSetting"); zoomField.SetValue(null, zoomSetting); }
                if (mainT != null && (mainT.position - mainPos).sqrMagnitude > 0.0001f) changed.Add("game camera position");
                if (mainT != null) { mainT.position = mainPos; mainT.rotation = mainRot; }
                if (mainCam != null) mainCam.fieldOfView = mainFov;
                MelonLogger.Msg("MapCamera: game camera put back" + (changed.Count > 0 ? "; it had changed: " + string.Join(", ", changed.ToArray()) : " (nothing had changed)"));
            }
            catch (Exception e) { MelonLogger.Msg("MapCamera: game camera not put back: " + e.Message); }
        }

        private static void Copy(object o, List<KeyValuePair<FieldInfo, object>> into)
        {
            for (Type t = o.GetType(); t != null && t != typeof(object) && t != typeof(MonoBehaviour); t = t.BaseType)
                foreach (FieldInfo f in t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                    if (!f.IsInitOnly && !f.IsLiteral) into.Add(new KeyValuePair<FieldInfo, object>(f, f.GetValue(o)));
        }

        private static void Put(object o, List<KeyValuePair<FieldInfo, object>> from, List<string> changed, string prefix)
        {
            foreach (KeyValuePair<FieldInfo, object> f in from)
            {
                object now = f.Key.GetValue(o);
                if (!Equals(now, f.Value)) { changed.Add(prefix + f.Key.Name); f.Key.SetValue(o, f.Value); }
            }
        }
    }

    // Survey helpers: the game's clock held at midday (dqCScene.SetTime / TimeStepEnable; xmap's NOON_TIME and EVENING_TIME bound
    // midday), and random fights off (btl_cmn.RandomEncount answers "no"). Both undone when survey stops.
    internal static class SurveyWorld
    {
        public static volatile bool NoFights;
        private static bool patched;
        private static object scene;
        private static float savedTime, midday = -1f;
        private static bool holding;

        public static void BlockFights()
        {
            if (patched) return;
            patched = true;
            try
            {
                Type btl = Game.Find("btl_cmn");
                MethodInfo m = btl != null ? btl.GetMethod("RandomEncount", BindingFlags.Public | BindingFlags.Static) : null;
                if (m == null) { MelonLogger.Msg("MapCamera: random fight check not found"); return; }
                var harmony = new HarmonyLib.Harmony("mapcamera.survey.fights");
                harmony.Patch(m, new HarmonyLib.HarmonyMethod(typeof(SurveyWorld).GetMethod("NoFight", BindingFlags.Static | BindingFlags.NonPublic)));
                // Masterpiece Reborn's rare roaming monsters (the sword-carrying dragon on Dec 6) start their fights through their own
                // pending list, not the random check; a fight they hand over while survey is on is dropped.
                Type rare = Game.Find("DQ8MR.Mods.Toolkit.Ds3RareMonsters");
                MethodInfo take = rare != null ? rare.GetMethod("TakePending", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static) : null;
                if (take != null) harmony.Patch(take, null, new HarmonyLib.HarmonyMethod(typeof(SurveyWorld).GetMethod("NoRareFight", BindingFlags.Static | BindingFlags.NonPublic)));
                MelonLogger.Msg("MapCamera: random fights" + (take != null ? " and rare monster fights" : "") + " are off while survey is on");
            }
            catch (Exception e) { MelonLogger.Msg("MapCamera: could not stop random fights: " + e.Message); }
        }

        private static bool NoFight(ref bool __result) { if (!NoFights) return true; __result = false; return false; }

        private static void NoRareFight(ref bool __result)
        {
            if (!NoFights || !__result) return;
            __result = false;
            MelonLogger.Msg("MapCamera: a rare monster fight was skipped (survey is on)");
        }

        private static object Scene()
        {
            Type loop = Game.Find("mloop");
            return loop != null ? Game.Invoke(null, loop, "GetMainScene") : null;
        }

        private static float Time(object s) { return Convert.ToSingle(s.GetType().GetMethod("GetTime", Type.EmptyTypes).Invoke(s, null)); }
        private static void SetTime(object s, float t) { s.GetType().GetMethod("SetTime", new[] { typeof(float) }).Invoke(s, new object[] { t }); }
        private static void Step(object s, bool on) { s.GetType().GetMethod("TimeStepEnable", new[] { typeof(bool) }).Invoke(s, new object[] { on }); }

        public static void HoldMidday()
        {
            if (float.IsNaN(midday)) return;
            try
            {
                object s = Scene();
                if (s == null) return;
                if (midday < 0f)
                {
                    Type xmap = Game.Find("xmap");
                    float noon = Convert.ToSingle(xmap.GetField("NOON_TIME", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).GetValue(null));
                    float evening = Convert.ToSingle(xmap.GetField("EVENING_TIME", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).GetValue(null));
                    midday = (noon + evening) / 2f;
                }
                if (!holding || s != scene)
                {
                    if (!holding) savedTime = Time(s);
                    scene = s;
                    holding = true;
                    Step(s, false);
                    MelonLogger.Msg(string.Format("MapCamera: clock held at midday ({0:0.###}, was {1:0.###})", midday, savedTime));
                }
                if (Mathf.Abs(Time(s) - midday) > 0.0001f) SetTime(s, midday);
            }
            catch (Exception e) { MelonLogger.Msg("MapCamera: clock not held: " + e.Message); midday = float.NaN; }
        }

        public static void ReleaseClock()
        {
            if (!holding) return;
            holding = false;
            try
            {
                object s = Scene();
                if (s == null) return;
                SetTime(s, savedTime);
                Step(s, true);
                MelonLogger.Msg("MapCamera: clock running again from " + savedTime.ToString("0.###"));
            }
            catch (Exception e) { MelonLogger.Msg("MapCamera: clock not released: " + e.Message); }
        }
    }
}
