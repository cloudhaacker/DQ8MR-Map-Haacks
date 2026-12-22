using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using MelonLoader;
using UnityEngine;

namespace MapCamera
{
    // First step toward the survey walker: can the hero be moved by code, onto the ground, and does the field then load full
    // detail around him? F4 moves the hero one cell (the survey cell size) the way the game camera faces, onto the ground the game
    // itself finds there (move.UnityCheckHitVertical, the check Masterpiece Reborn uses to stand its rare monsters on hills), so
    // slopes, paths and steps are fine. Shift + F4 puts him back where the first move started. The log says where he landed,
    // whether the game kept him there, and how many nearby objects were drawn before and after, so we can see if detail loads.
    // Don't save the game in a spot you could not have walked to.
    public partial class MapCameraMod
    {
        private MelonPreferences_Entry<string> moveKey;
        private bool moveHasHome;
        private Vector3 moveHome, moveTarget;
        private readonly List<KeyValuePair<float, string>> moveChecks = new List<KeyValuePair<float, string>>();

        private void MovePrefs(MelonPreferences_Category cat)
        {
            moveKey = cat.CreateEntry("MoveTestKey", "F4", null, "Move test: hero one cell ahead onto the ground (Shift: back to the start)", false, false, null);
        }

        private void MoveUpdate()
        {
            if (moveChecks.Count > 0 && Time.unscaledTime >= moveChecks[0].Key)
            {
                string label = moveChecks[0].Value;
                moveChecks.RemoveAt(0);
                MoveReport(label);
            }
            if (!Pressed(moveKey.Value)) return;
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) return;   // Ctrl + F4 is the edge look
            bool back = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            if (Time.timeScale == 0f || InBattle() || !Walking()) { MelonLogger.Msg("MapCamera: move test only works while you can walk"); return; }
            Camera main = MainCamera();
            object chara = ControlChara();
            if (main == null || chara == null) { MelonLogger.Msg("MapCamera: move test found no hero"); return; }
            Vector3 at; float feet, h;
            HeroBody(main, out at, out feet, out h);
            // 0.4.0: work in world (Unity) space; the hero's own Get/SetPosition may use the game's DQ8 space, where x is flipped
            // and units are 20x (Conversion.TODQ8POS). The old test mixed the two, so the hero went the mirrored way (cloudhaacker).
            Transform ht = Hero();
            Vector3 now = ht != null ? ht.position : HeroPosition(chara);

            Vector3 target;
            if (back)
            {
                if (!moveHasHome) { MelonLogger.Msg("MapCamera: move test has no start spot yet"); return; }
                target = moveHome;
            }
            else
            {
                float cell = book != null && book.Cell > 0f ? book.Cell : Mathf.Round(surveyCell.Value * h);
                Vector3 ahead = main.transform.forward; ahead.y = 0f;
                if (ahead.sqrMagnitude < 0.0001f) ahead = Vector3.forward;
                ahead.Normalize();
                Vector3 wanted = now + ahead * cell;
                // Walkable floor first; past the invisible walls there is none, so then any surface at all (cliffs, roofs,
                // scenery with colliders); with nothing below, he keeps his height (Shift + F4 brings him back).
                Vector3 ground; string how;
                RaycastHit rh;
                if (GroundAt(wanted, out ground)) how = "walkable ground";
                else if (Physics.Raycast(new Vector3(wanted.x, wanted.y + 400f, wanted.z), Vector3.down, out rh, 2000f, ~0, QueryTriggerInteraction.Ignore)) { ground = rh.point; how = "a surface (" + rh.collider.name + ", layer " + rh.collider.gameObject.layer + ") but no walkable ground: out of bounds"; }
                else { ground = wanted; how = "nothing below: out of bounds, kept his height"; }
                MelonLogger.Msg("MapCamera: move test: target has " + how);
                target = ground;
                if (!moveHasHome) { moveHasHome = true; moveHome = now; }
            }

            int before = NearbyDrawn(target, h);
            Vector3 cpos = HeroPosition(chara);
            bool dq8 = (cpos - now).magnitude > 1f && (new Vector3(now.x * -20f, now.y * 20f, now.z * 20f) - cpos).magnitude < (cpos - now).magnitude;
            Vector3 send = dq8 ? new Vector3(target.x * -20f, target.y * 20f, target.z * 20f) : target;
            if (!SetHeroPosition(chara, send)) return;
            if (ht != null) ht.position = target;
            moveTarget = target;
            MelonLogger.Msg(string.Format(CultureInfo.InvariantCulture,
                "MapCamera: move test: hero moved {0} from {1:0.0},{2:0.0},{3:0.0} to {4:0.0},{5:0.0},{6:0.0} ({7:0} units; {8} objects drawn near the new spot before the move)",
                back ? "back to the start" : "one cell ahead", now.x, now.y, now.z, target.x, target.y, target.z, Vector3.Distance(now, target), before)
                + (dq8 ? "; the hero's own position is in DQ8 space (x flipped, x20), converted" : ""));
            moveChecks.Clear();
            moveChecks.Add(new KeyValuePair<float, string>(Time.unscaledTime + 0.5f, "0.5 s"));
            moveChecks.Add(new KeyValuePair<float, string>(Time.unscaledTime + 2f, "2 s"));
            moveChecks.Add(new KeyValuePair<float, string>(Time.unscaledTime + 5f, "5 s"));
        }

        private void MoveReport(string label)
        {
            Camera main = MainCamera();
            object chara = ControlChara();
            if (main == null || chara == null) return;
            Vector3 at; float feet, h;
            HeroBody(main, out at, out feet, out h);
            Transform ht = Hero();
            Vector3 now = ht != null ? ht.position : HeroPosition(chara);
            float off = Vector3.Distance(new Vector3(now.x, 0, now.z), new Vector3(moveTarget.x, 0, moveTarget.z));
            MelonLogger.Msg(string.Format(CultureInfo.InvariantCulture,
                "MapCamera: move test after {0}: hero at {1:0.0},{2:0.0},{3:0.0} ({4}), {5} objects drawn near him",
                label, now.x, now.y, now.z, off < h ? "stayed where we put him" : "moved " + off.ToString("0") + " units from where we put him", NearbyDrawn(now, h)));
        }

        // Renderers switched on within two survey cells of a spot: a rough count of how much the field has loaded there.
        private int NearbyDrawn(Vector3 spot, float heroHeight)
        {
            float r = Mathf.Max(20f, (book != null ? book.Cell : 30f * heroHeight) * 2f);
            int n = 0;
            foreach (Renderer rd in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (!rd.enabled || !rd.gameObject.activeInHierarchy) continue;
                Vector3 c = rd.bounds.center;
                if ((c.x - spot.x) * (c.x - spot.x) + (c.z - spot.z) * (c.z - spot.z) < r * r) n++;
            }
            return n;
        }

        private static object ControlChara()
        {
            try
            {
                object scene = Game.Invoke(null, Game.Find("mloop"), "GetMainScene");
                return scene != null ? Game.Invoke(scene, null, "GetControlChara") : null;
            }
            catch (Exception) { return null; }
        }

        private static Vector3 HeroPosition(object chara)
        {
            try
            {
                MethodInfo get = chara.GetType().GetMethod("GetPosition", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                if (get != null) return (Vector3)get.Invoke(chara, null);
            }
            catch (Exception) { }
            Transform t = Hero();
            return t != null ? t.position : Vector3.zero;
        }

        private static bool SetHeroPosition(object chara, Vector3 p)
        {
            try
            {
                MethodInfo set = chara.GetType().GetMethod("SetPosition", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(Vector3) }, null);
                if (set == null) { MelonLogger.Msg("MapCamera: move test: the hero has no SetPosition"); return false; }
                set.Invoke(chara, new object[] { p });
                return true;
            }
            catch (Exception e) { MelonLogger.Msg("MapCamera: move test failed: " + (e.InnerException ?? e).Message); return false; }
        }

        // The game's own ground check, straight down from well above the spot.
        private static MethodInfo hitVertical;
        internal static bool GroundAt(Vector3 spot, out Vector3 ground)
        {
            ground = spot;
            try
            {
                if (hitVertical == null)
                {
                    Type move = Game.Find("move");
                    if (move == null) return false;
                    foreach (MethodInfo m in move.GetMethods(BindingFlags.Public | BindingFlags.Static))
                        if (m.Name == "UnityCheckHitVertical" && m.GetParameters().Length == 7) { hitVertical = m; break; }
                    if (hitVertical == null) return false;
                }
                ParameterInfo[] ps = hitVertical.GetParameters();
                object[] args =
                {
                    Enum.ToObject(ps[0].ParameterType, 1), Enum.ToObject(ps[1].ParameterType, 1),
                    new Vector3(spot.x, spot.y + 400f, spot.z), -20000f, null, Vector3.zero,
                    Enum.ToObject(ps[6].ParameterType, 17),
                };
                if (!(bool)hitVertical.Invoke(null, args)) return false;
                ground = (Vector3)args[5];
                return true;
            }
            catch (Exception e) { MelonLogger.Msg("MapCamera: ground check failed: " + (e.InnerException ?? e).Message); return false; }
        }
    }
}
