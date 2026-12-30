// Looking through the hero's eyes at the map in his hands. Map Haacks 0.18.1. Design: cloudhaacker; code: Claude (AI).
//
// The order, as he set it: the camera glides from where the game has it up into the hero's head, whichever way he faces; a moment
// looking out of his eyes; he looks down at the map he is taking out; round the map everything fades to white. Out is the same the
// other way round. The hero never turns: his facing is noted at the start and held.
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
        // Seconds of each step on the way in.
        private const float Glide = 1.6f, Beat = 0.45f, Down = 0.95f, White = 0.6f;
        internal const float In = Glide + Beat + Down + White, Out = 2.7f;
        private const float Body = 1.76f;                   // the hero without what he holds
        private const float Lens = 50f;

        private static Camera cam;
        private static GameObject held;                     // the map as a sheet in the world, where the screen's map will be
        private static Material heldMat;
        private static bool ready, pose, bonesLogged, turnLogged, haveAim;
        private static Vector3 face, gameRot, aim;          // aim: where he holds the map, from the eyes
        private static bool haveRot;
        private static Transform left, right;

        internal static void Begin()
        {
            ready = pose = haveAim = turnLogged = false;
            Transform hero = GameApi.HeroTransform();
            if (hero == null) return;
            face = hero.forward;                            // the game stores his turn mirrored; the model itself is right
            face.y = 0f;
            if (face.sqrMagnitude < 0.01f) return;
            face.Normalize();
            Vector3 pos;
            haveRot = LivePosProbe.Read(out pos, out gameRot);
            FindHands(hero);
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
        internal static float WhiteAt(float k) { return Ease((k - Glide - Beat - Down) / White); }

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
            bool mapOut = k > Glide * 0.8f;                 // he reaches for it as the camera comes in
            if (mapOut != pose) Pose(mapOut);

            float g = Ease(k / Glide), d = Ease((k - Glide - Beat) / Down), rise = Ease((k - Glide * 0.9f) / (Beat + Down * 0.75f));
            Vector3 eyes = hero.position + Vector3.up * Body * 0.92f + face * Body * 0.12f;

            // Into the head from behind. From in front of him it swings round his side instead of through his face.
            Vector3 from = main.transform.position, off = from - eyes, side = Vector3.Cross(Vector3.up, face);
            float ahead = Mathf.Clamp01(Vector3.Dot(off.normalized, face) + 0.35f);
            Vector3 over = eyes - face * Body * (0.9f + ahead) + Vector3.up * Body * 0.22f + side * (Vector3.Dot(off, side) >= 0f ? 1f : -1f) * ahead * Mathf.Max(3f, off.magnitude);
            Vector3 p = (1f - g) * (1f - g) * from + 2f * g * (1f - g) * over + g * g * eyes;
            // The eyes stay on him, then run on ahead to what he sees.
            Vector3 see = eyes + face * Mathf.Lerp(0.4f, 12f, g * g) - p;
            Quaternion level = Quaternion.LookRotation(face, Vector3.up);
            Quaternion toward = see.sqrMagnitude > 0.01f ? Quaternion.LookRotation(see, Vector3.up) : level;
            Quaternion way = Quaternion.Slerp(Quaternion.Slerp(main.transform.rotation, toward, Ease(k / Glide / 0.6f)), level, Ease((g - 0.8f) / 0.2f));

            // Down to the map in his hands.
            Vector3 want = -Vector3.up * Body * 0.26f + face * Body * 0.22f;
            if (pose && left != null && right != null)
            {
                Vector3 mid = (left.position + right.position) / 2f + Vector3.up * 0.04f, o = mid - hero.position;
                // Only when both hands really are up in front of him.
                if (Vector3.Dot(o, face) > Body * 0.17f && o.y > Body * 0.4f && o.y < Body * 0.85f && (left.position - right.position).magnitude < Body * 0.6f) want = mid - eyes;
            }
            aim = haveAim ? Vector3.Lerp(aim, want, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 6f)) : want;
            haveAim = true;
            Quaternion down = Quaternion.LookRotation(aim, Vector3.up);
            cam.transform.position = p;
            cam.transform.rotation = Quaternion.Slerp(way, down, d);
            cam.fieldOfView = Mathf.Lerp(main.fieldOfView, Lens, d);
            // Close to him the view is cut just past his face, so the inside of his head never shows.
            float dist = (p - eyes).magnitude;
            cam.nearClipPlane = Mathf.Max(0.05f, (dist + 0.1f) * Mathf.InverseLerp(1.3f, 0.6f, dist));

            // The sheet: comes up into his hands, and ends exactly where the screen's map takes over.
            if (rise <= 0f) { if (held != null) held.SetActive(false); return; }
            if (held == null) MakeSheet();
            held.SetActive(true);
            if (heldMat.mainTexture != map) heldMat.mainTexture = map;
            Renderer skin = hero.GetComponentInChildren<SkinnedMeshRenderer>();
            held.layer = skin != null ? skin.gameObject.layer : hero.gameObject.layer;       // a layer the game's camera draws
            float sh = Screen.height, sw = Screen.width, tall = 2f * aim.magnitude * Mathf.Tan(Lens / 2f * Mathf.Deg2Rad);
            held.transform.rotation = down;
            held.transform.position = eyes + aim + down * new Vector3((at.center.x - sw / 2f) / sh * tall, (sh / 2f - at.center.y) / sh * tall, 0f) - Vector3.up * (1f - rise) * Body * 0.45f;
            held.transform.localScale = new Vector3(at.width / sh * tall, at.height / sh * tall, 1f);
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
            try { GameApi.Invoke(null, GameApi.Find("guidmap"), on ? "SetMapMotion" : "ResetMapMotion"); }
            catch (Exception e) { MelonLogger.Msg("hero's map: pose " + (on ? "not set: " : "not ended: ") + (e.InnerException ?? e).Message); }
        }

        private static void FindHands(Transform hero)
        {
            left = right = null;
            var names = new List<string>();
            foreach (SkinnedMeshRenderer r in hero.GetComponentsInChildren<SkinnedMeshRenderer>())
                foreach (Transform b in r.bones)
                {
                    if (b == null || names.Contains(b.name)) continue;
                    names.Add(b.name);
                    string n = b.name.ToLowerInvariant();
                    if (!n.Contains("hand") && !n.Contains("wrist")) continue;
                    bool l = n.Contains("left") || n.EndsWith("l") || n.StartsWith("l_") || n.Contains("_l_") || n.StartsWith("lhand");
                    if (l) { if (left == null) left = b; } else if (right == null) right = b;
                }
            if (bonesLogged) return;
            bonesLogged = true;
            MelonLogger.Msg("hero's map: hands " + (left != null && right != null ? left.name + ", " + right.name : "not found by name") + "; bones: " + string.Join(" ", names.ToArray()));
        }
    }
}
