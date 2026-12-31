// Looking over the hero's head at the map in his hands. Map Haacks 0.18.1 / 0.18.2. Design: cloudhaacker; code: Claude (AI).
//
// The order, as he set it after trying it through the hero's eyes (0.18.1, where his face showed from inside): the camera glides up
// behind his head, goes up and over it, looks down from just above him at the map he has taken out, and zooms down to the map while
// everything round it fades to white. Out is the same the other way round. The hero never turns: his facing is noted and held.
//
// It only needs a picture of a map and the spot on the screen where that map will lie, so it can also open the ordinary map later on.
using System;
using System.Collections.Generic;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    internal static class HeroLook
    {
        // Seconds. The steps overlap a little, so the camera slows between them but never stands still.
        private const float Near = 1.35f, OverFrom = 1.2f, Over = 1.15f, ZoomFrom = 2.2f, Zoom = 1.05f, WhiteFrom = 2.95f, White = 0.6f;
        internal const float In = WhiteFrom + White, Out = 2.9f;
        private const float Body = 1.76f;                   // the hero without what he holds
        private const float Lens = 50f;

        private static Camera cam;
        private static GameObject held;                     // the map as a sheet in the world, where the screen's map will be
        private static Material heldMat;
        private static bool ready, pose, bonesLogged, turnLogged, haveAim, looked, skyLogged;
        private static Vector3 face, gameRot, aim;          // aim: where he holds the map, from his feet
        private static float wide, poseAt;                  // how wide the map in his hands is; when the pose began
        private static bool haveRot;
        private static Transform left, right;

        internal static void Begin()
        {
            ready = pose = haveAim = turnLogged = looked = false;
            left = right = null;
            Transform hero = GameApi.HeroTransform();
            if (hero == null) return;
            face = hero.forward;                            // the game stores his turn mirrored; the model itself is right
            face.y = 0f;
            if (face.sqrMagnitude < 0.01f) return;
            face.Normalize();
            Vector3 pos;
            haveRot = LivePosProbe.Read(out pos, out gameRot);
            ready = true;
        }

        // Every frame until Done: nothing may turn him.
        internal static void HoldStill()
        {
            if (!ready || !haveRot) return;
            Vector3 pos, now;
            if (!LivePosProbe.Read(out pos, out now)) return;
            if (Mathf.Abs(Mathf.DeltaAngle(now.y * Mathf.Rad2Deg, gameRot.y * Mathf.Rad2Deg)) < 0.5f) return;
            if (!turnLogged) { turnLogged = true; MelonLogger.Msg("hero's map: something turned him by " + Mathf.DeltaAngle(gameRot.y * Mathf.Rad2Deg, now.y * Mathf.Rad2Deg).ToString("0") + " degrees, turned back"); }
            object chara = GameApi.Invoke(GameApi.Invoke(null, GameApi.Find("mloop"), "GetMainScene"), null, "GetControlChara");
            GameApi.Invoke(chara, null, "SetRotation", gameRot);
        }

        // How far the white and the screen's own map are in, k seconds into the way in.
        internal static float WhiteAt(float k) { return Ease((k - WhiteFrom) / White); }

        internal static void Done()
        {
            Drop();
            if (pose) Pose(false);
            ready = false;
        }

        internal static void Drop()
        {
            if (cam != null) UnityEngine.Object.Destroy(cam.gameObject);
            if (held != null) UnityEngine.Object.Destroy(held);
            cam = null; held = null;
        }

        private static float Ease(float t) { t = Mathf.Clamp01(t); return t * t * (3f - 2f * t); }

        // k: seconds into the way in (counted back on the way out). map: the picture on the sheet. at: where the map lies on the screen.
        internal static void Show(float k, Texture map, Rect at)
        {
            Camera main = null;
            foreach (Camera c in Camera.allCameras) if (c.name == "a main") main = c;
            Transform hero = GameApi.HeroTransform();
            if (!ready || main == null || hero == null) { Drop(); return; }
            if (cam == null)
            {
                cam = new GameObject("MapHaacksScene").AddComponent<Camera>();
                cam.CopyFrom(main);
                cam.depth = main.depth + 0.1f;
            }
            // Never black: where the game draws no sky (it only draws what its own camera sees) the haze's colour shows.
            cam.clearFlags = CameraClearFlags.SolidColor;
            Color haze = RenderSettings.fogColor; haze.a = 1f;
            cam.backgroundColor = haze;
            LogSky(main, k);

            bool mapOut = k > Near * 0.45f;                 // he reaches for it as the camera comes up behind him
            if (mapOut != pose) Pose(mapOut);
            float near = Ease(k / Near), over = Ease((k - OverFrom) / Over), zoom = Ease((k - ZoomFrom) / Zoom), rise = Ease((k - Near * 0.6f) / (Near * 0.4f + Over * 0.6f));
            Vector3 feet = hero.position, head = feet + Vector3.up * Body * 0.92f;

            // Where he holds the map, and how wide his hands are apart.
            if (pose && !looked && Time.unscaledTime - poseAt > 0.45f) { looked = true; FindHands(hero, feet); }
            Vector3 want = Vector3.up * Body * 0.66f + face * Body * 0.34f;
            float span = 0.5f;
            if (left != null && right != null)
            {
                want = (left.position + right.position) / 2f - feet;
                span = Mathf.Clamp((left.position - right.position).magnitude + 0.04f, 0.4f, 0.62f);
            }
            float soft = haveAim ? 1f - Mathf.Exp(-Time.unscaledDeltaTime * 6f) : 1f;
            aim = Vector3.Lerp(aim, want, soft); wide = Mathf.Lerp(wide, span, soft);
            haveAim = true;

            // The last spot, over the map, where it fills just the part of the screen it has afterwards.
            float sh = Screen.height, sw = Screen.width, tall = wide * sh / at.width, away = tall / 2f / Mathf.Tan(Lens / 2f * Mathf.Deg2Rad);
            Vector3 dir = (face * 0.44f - Vector3.up * 0.9f).normalized;
            Quaternion down = Quaternion.LookRotation(dir, Vector3.up);
            Vector3 sheet = feet + aim + dir * 0.03f;       // a touch under his hands, so his fingers lie on it
            Vector3 last = sheet - dir * away - down * new Vector3((at.center.x - sw / 2f) / sh * tall, (sh / 2f - at.center.y) / sh * tall, 0f);

            // Up behind his head. From in front of him the way swings round his side.
            Vector3 behind = head - face * 1.35f + Vector3.up * 0.4f, from = main.transform.position, off = from - head, side = Vector3.Cross(Vector3.up, face);
            float ahead = Mathf.Clamp01(Vector3.Dot(off.normalized, face) + 0.35f);
            Vector3 bend = behind - face * ahead + side * (Vector3.Dot(off, side) >= 0f ? 1f : -1f) * ahead * Mathf.Max(3f, off.magnitude);
            Vector3 p = (1f - near) * (1f - near) * from + 2f * near * (1f - near) * bend + near * near * behind;
            // Over it, then down to the map.
            Vector3 above = feet + Vector3.up * Body * 1.55f + face * 0.15f;
            p = Vector3.Lerp(Vector3.Lerp(p, above, over), last, zoom);
            Quaternion atHead = Quaternion.LookRotation(head + face * 0.5f - p, Vector3.up), atMap = Quaternion.LookRotation(sheet - p, Vector3.up);
            Quaternion turn = Quaternion.Slerp(main.transform.rotation, atHead, Ease(k / Near / 0.65f));
            cam.transform.position = p;
            cam.transform.rotation = Quaternion.Slerp(Quaternion.Slerp(turn, atMap, over), down, zoom);
            cam.fieldOfView = Mathf.Lerp(main.fieldOfView, Lens, over);
            cam.nearClipPlane = 0.05f;

            // The sheet: comes up into his hands, and ends exactly where the screen's map takes over.
            if (rise <= 0f) { if (held != null) held.SetActive(false); return; }
            if (held == null) MakeSheet();
            held.SetActive(true);
            if (heldMat.mainTexture != map) heldMat.mainTexture = map;
            Renderer skin = hero.GetComponentInChildren<SkinnedMeshRenderer>();
            held.layer = skin != null ? skin.gameObject.layer : hero.gameObject.layer;       // a layer the game's camera draws
            held.transform.rotation = down;
            held.transform.position = sheet - Vector3.up * (1f - rise) * Body * 0.35f;
            held.transform.localScale = new Vector3(wide, wide * at.height / at.width, 1f);
        }

        // Once, on the way out: what the sky is doing (0.18.1 showed it black there).
        private static void LogSky(Camera main, float k)
        {
            if (skyLogged || k < 0.2f || FieldScene.Coming) return;
            skyLogged = true;
            string all = "";
            foreach (Renderer r in Resources.FindObjectsOfTypeAll<Renderer>())
            {
                string n = r.name.ToLowerInvariant();
                if (!r.gameObject.scene.IsValid() || !(n.Contains("sky") || n.Contains("farthest") || n.StartsWith("back"))) continue;
                all += " " + r.name + (r.enabled ? "" : " (off)") + (r.gameObject.activeInHierarchy ? "" : " (inactive)");
                if (all.Length > 400) break;
            }
            MelonLogger.Msg("hero's map: on the way out the game's camera clears with " + main.clearFlags + ", haze " + RenderSettings.fogColor + "; sky:" + all);
        }

        private static void MakeSheet()
        {
            held = GameObject.CreatePrimitive(PrimitiveType.Quad);
            held.name = "MapHaacksHeldMap";
            Collider touch = held.GetComponent<Collider>();
            if (touch != null) UnityEngine.Object.Destroy(touch);
            if (heldMat == null) heldMat = new Material(Shader.Find("Sprites/Default")) { hideFlags = HideFlags.HideAndDontSave };
            heldMat.renderQueue = 5000;
            Renderer r = held.GetComponent<Renderer>();
            r.sharedMaterial = heldMat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.sortingOrder = 50;
        }

        // The game's own "looking at the map" pose (does nothing while riding or flying).
        private static void Pose(bool on)
        {
            pose = on;
            poseAt = Time.unscaledTime;
            try { GameApi.Invoke(null, GameApi.Find("guidmap"), on ? "SetMapMotion" : "ResetMapMotion"); }
            catch (Exception e) { MelonLogger.Msg("hero's map: pose " + (on ? "not set: " : "not ended: ") + (e.InnerException ?? e).Message); }
        }

        // His bones only have numbers (L1__r, R1__r ...): the hands are the left-right pair furthest out in front of him.
        private static void FindHands(Transform hero, Vector3 feet)
        {
            left = right = null;
            var bones = new Dictionary<string, Transform>();
            foreach (SkinnedMeshRenderer r in hero.GetComponentsInChildren<SkinnedMeshRenderer>())
                foreach (Transform b in r.bones) if (b != null && !bones.ContainsKey(b.name)) bones[b.name] = b;
            float best = Body * 0.12f;
            string list = "", which = "none";
            foreach (KeyValuePair<string, Transform> l in bones)
            {
                Transform o;
                if (!l.Key.StartsWith("L") || !bones.TryGetValue("R" + l.Key.Substring(1), out o)) continue;
                Vector3 mid = (l.Value.position + o.position) / 2f - feet;
                float front = Vector3.Dot(mid, face), apart = (l.Value.position - o.position).magnitude;
                list += string.Format(System.Globalization.CultureInfo.InvariantCulture, " {0} {1:0.00}/{2:0.00}/{3:0.00}", l.Key, front, mid.y, apart);
                if (front <= best || mid.y < Body * 0.35f || mid.y > Body * 0.9f || apart > Body * 0.6f) continue;
                best = front; left = l.Value; right = o; which = l.Key;
            }
            if (bonesLogged) return;
            bonesLogged = true;
            MelonLogger.Msg("hero's map: hands " + which + "; pairs (in front/height/apart):" + list);
        }
    }
}
