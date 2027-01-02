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
    // How he holds the map: small corrections on top of the built-in pose, tuned in HeroMap's view and kept in handpose.txt.
    internal static class HandPose
    {
        // Metres: the map off his hands (toward the camera), each hand out from the middle, both hands along the map. Degrees: each hand
        // about the way it points, tipped up, turned in; left and right mirrored. Then how much of the screen's height the map takes.
        internal static readonly string[] Names = { "map above the hands", "hands apart", "hands up the map", "hands rolled", "hands tipped", "hands turned in", "map size on screen" };
        // cloudhaacker's own setting, by eye in HeroMap's view (0.19.0, 2026-12-31): the map lies under his thumbs.
        private static readonly float[] standard = { -0.046f, 0.249f, 0f, -1.4f, -2.6f, -2.1f, 0.969f };
        private static float[] v;

        private static string Where { get { return System.IO.Path.Combine(System.IO.Path.GetDirectoryName(FieldPhoto.Dir), "handpose.txt"); } }

        internal static float[] V
        {
            get
            {
                if (v != null) return v;
                v = (float[])standard.Clone();
                try
                {
                    if (System.IO.File.Exists(Where))
                    {
                        string[] p = System.IO.File.ReadAllText(Where).Split(new[] { ' ', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                        if (p.Length == v.Length) for (int i = 0; i < v.Length; i++) v[i] = float.Parse(p[i], System.Globalization.CultureInfo.InvariantCulture);
                    }
                }
                catch (Exception e) { v = (float[])standard.Clone(); MelonLogger.Msg("hero's map: handpose.txt: " + e.Message); }
                return v;
            }
        }

        internal static void Reset() { v = (float[])standard.Clone(); }
        internal static string Text(string between)
        {
            var parts = new string[V.Length];
            for (int i = 0; i < parts.Length; i++) parts[i] = V[i].ToString(i == 3 || i == 4 || i == 5 ? "0.0" : "0.000", System.Globalization.CultureInfo.InvariantCulture);
            return string.Join(between, parts);
        }
        internal static void Save()
        {
            try { System.IO.File.WriteAllText(Where, Text(" ")); } catch (Exception e) { MelonLogger.Msg("hero's map: handpose.txt not saved: " + e.Message); }
            MelonLogger.Msg("hero's map: hand pose " + Text(" ") + " (" + string.Join(", ", Names) + ")");
        }
    }

    internal static class HeroLook
    {
        // Seconds. The steps overlap a little, so the camera slows between them but never stands still.
        private const float Near = 1.35f, OverFrom = 1.2f, Over = 1.15f, ZoomFrom = 2.2f, Zoom = 1.05f, WhiteFrom = 2.95f, White = 0.6f;
        internal const float In = WhiteFrom + White, Out = 2.9f, There = ZoomFrom + Zoom;       // There: over the map, before any white
        private const float Body = 1.76f;                   // the hero without what he holds
        private const float Lens = 50f;

        private static Camera cam;
        private static GameObject held;                     // the map as a sheet in the world, where the screen's map will be
        private static Material heldMat;
        private static bool ready, pose, turnLogged, armsLogged;
        private static Vector3 face, gameRot;
        private static float lift;                          // how far his arms are up to the map, 0 to 1
        private static bool haveRot;

        internal static void Begin()
        {
            ready = pose = turnLogged = false;
            lift = 0f;
            Transform hero = GameApi.HeroTransform();
            if (hero == null) return;
            face = hero.forward;                            // the game stores his turn mirrored; the model itself is right
            face.y = 0f;
            if (face.sqrMagnitude < 0.01f) return;
            face.Normalize();
            Vector3 pos;
            haveRot = LivePosProbe.Read(out pos, out gameRot);
            FindArms(hero);
            if (!MapKey.Busy) foreach (Camera c in Camera.allCameras) if (c.name == "a main") SkyAll.Take(c);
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
            LowerArms();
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
        internal static void Show(float k, Texture map, Rect at) { Show(k, map, at, null, new CamPose()); }

        // use: the flight's own camera (drawn by hand, so it also shows while the game's map opens behind it), starting out from start.
        internal static void Show(float k, Texture map, Rect at, Camera use, CamPose start)
        {
            Camera main = null;
            if (use == null) foreach (Camera c in Camera.allCameras) if (c.name == "a main") main = c;
            Transform hero = GameApi.HeroTransform();
            if (!ready || main == null && use == null || hero == null) { Drop(); return; }
            Vector3 startPos = use != null ? start.Pos : main.transform.position;
            Quaternion startRot = use != null ? start.Rot : main.transform.rotation;
            float startLens = use != null ? 2f * Mathf.Atan(1f / Mathf.Max(0.1f, start.M11)) * Mathf.Rad2Deg : main.fieldOfView, startFar = use != null ? 3000f : main.farClipPlane;
            if (use != null) { use.ResetProjectionMatrix(); use.aspect = Screen.width / (float)Screen.height; }
            else if (cam == null)
            {
                cam = new GameObject("MapHaacksScene").AddComponent<Camera>();
                cam.CopyFrom(main);
                cam.depth = main.depth + 0.1f;
                SkyAll.On(cam);
            }
            Camera eye = use != null ? use : cam;
            // Never black: where the game draws no sky (it only draws what its own camera sees) the haze's colour shows.
            eye.clearFlags = CameraClearFlags.SolidColor;
            Color haze = RenderSettings.fogColor; haze.a = 1f;
            eye.backgroundColor = haze;

            bool mapOut = k > Near * 0.45f;                 // he reaches for it as the camera comes up behind him
            if (use == null && mapOut != pose) Pose(mapOut);     // the game sets its own while its map is open
            float near = Ease(k / Near), over = Ease((k - OverFrom) / Over), zoom = Ease((k - ZoomFrom) / Zoom), rise = Ease((k - Near * 0.6f) / (Near * 0.4f + Over * 0.6f));
            Vector3 feet = hero.position, head = feet + Vector3.up * Body * 0.92f;

            lift = rise;                                    // Arms() brings his hands to it

            wide = Mathf.Min(Widest, Tallest * at.width / Mathf.Max(1f, at.height));
            // The last spot, over the map, where it fills just the part of the screen it has afterwards.
            float sh = Screen.height, sw = Screen.width, tall = wide * sh / at.width, away = tall / 2f / Mathf.Tan(Lens / 2f * Mathf.Deg2Rad);
            Vector3 dir = Look();
            Quaternion down = Quaternion.LookRotation(dir, Vector3.up);
            Vector3 sheet = feet + Held() - dir * HandPose.V[0];
            Vector3 last = sheet - dir * away - down * new Vector3((at.center.x - sw / 2f) / sh * tall, (sh / 2f - at.center.y) / sh * tall, 0f);

            // Up behind his head. From in front of him the way swings round his side.
            Vector3 behind = head - face * 1.35f + Vector3.up * 0.4f, from = startPos, off = from - head, side = Vector3.Cross(Vector3.up, face);
            float ahead = Mathf.Clamp01(Vector3.Dot(off.normalized, face) + 0.35f);
            Vector3 bend = behind - face * ahead + side * (Vector3.Dot(off, side) >= 0f ? 1f : -1f) * ahead * Mathf.Max(3f, off.magnitude);
            Vector3 p = (1f - near) * (1f - near) * from + 2f * near * (1f - near) * bend + near * near * behind;
            // Over it, then down to the map.
            Vector3 above = feet + Vector3.up * Body * 1.55f + face * 0.25f;
            p = Vector3.Lerp(Vector3.Lerp(p, above, over), last, zoom);
            Quaternion atHead = Quaternion.LookRotation(head + face * 0.5f - p, Vector3.up), atMap = Quaternion.LookRotation(sheet - p, Vector3.up);
            Quaternion turn = Quaternion.Slerp(startRot, atHead, Ease(k / Near / 0.65f));
            eye.transform.position = p;
            eye.transform.rotation = Quaternion.Slerp(Quaternion.Slerp(turn, atMap, over), down, zoom);
            eye.fieldOfView = Mathf.Lerp(startLens, Lens, over);
            // As far out as his head allows: too close a near plane leaves too little depth to tell his boots from the ground (0.18.3).
            eye.nearClipPlane = Mathf.Clamp(((p - head).magnitude - 0.3f) * 0.4f, 0.05f, 0.5f);
            eye.farClipPlane = Mathf.Min(startFar, 3000f);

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

        // ---- his arms ----
        // The game's pose for this never shows on the field (0.18.2's log: both hands hanging at his sides), so his arms are moved
        // here, after the game has animated him: shoulder and elbow are turned so that his hands reach the sides of the map.
        private const float Widest = 0.44f, Tallest = 0.40f;      // the map in his hands
        private static float wide = Widest;                 // a square one (the whole world) a little narrower, and his hands with it
        private const float Fore = 0.31f, High = 1.06f;      // his wrists: in front of him, above his feet

        private static Vector3 Look() { return (face * 0.25f - Vector3.up * 0.97f).normalized; }

        // The middle of the map from his feet: a little past his wrists, along the map.
        private static Vector3 Held() { return face * Fore + Vector3.up * High + Along() * 0.1f; }

        // Along the map, away from him.
        private static Vector3 Along() { return Vector3.Cross(Look(), Vector3.Cross(Vector3.up, face)).normalized; }

        private sealed class Arm { public Transform Upper, Lower, Hand; public Quaternion UpperWas, LowerWas, HandWas, UpperSet, LowerSet, HandSet, UpperStill, LowerStill, HandStill; public float Side; }
        private static readonly List<Arm> arms = new List<Arm>();

        // 0.37.0 (cloudhaacker: now and then his hands folded in). His wrists and fingers followed whatever the game was playing: his idling, or the
        // motion it starts when its map opens. Now they come from one fixed moment, the start of his standing motion, looked up once per scene.
        private sealed class Bone { public Transform T; public Quaternion Was, Set, Still; }
        private static readonly List<Bone> small = new List<Bone>();       // everything from his hands on
        private static bool stillKnown, stillSaid, stillTried;

        private static void FindStill(Transform hero)
        {
            stillKnown = false;
            small.Clear();
            string how = "";
            Transform[] all = hero.GetComponentsInChildren<Transform>(true);
            var pos = new Vector3[all.Length]; var rot = new Quaternion[all.Length]; var size = new Vector3[all.Length];
            for (int i = 0; i < all.Length; i++) { pos[i] = all[i].localPosition; rot[i] = all[i].localRotation; size[i] = all[i].localScale; }
            try
            {
                Type chara = GameApi.Find("UnityCharacter");
                Component c = hero.GetComponentInChildren(chara) ?? hero.GetComponentInParent(chara);
                object scene = GameApi.Invoke(null, GameApi.Find("mloop"), "GetMainScene");
                string stand = GameApi.Invoke(null, GameApi.Find("dq_ctrl"), "GetStandMotion", scene) as string;
                var motion = c != null && stand != null ? GameApi.Invoke(c, null, "SearchAnimationState", stand) as AnimationState : null;
                var anime = c != null ? GameApi.GetField(c, null, "modelAnime") as Animation : null;
                if (motion != null && motion.clip != null && anime != null) { motion.clip.SampleAnimation(anime.gameObject, 0f); how = "from his standing motion"; }
                else how = "as they are now (no standing motion found)";
                foreach (Arm a in arms)
                {
                    a.UpperStill = a.Upper.localRotation; a.LowerStill = a.Lower.localRotation;
                    foreach (Transform t in a.Hand.GetComponentsInChildren<Transform>(true)) if (t != a.Hand) small.Add(new Bone { T = t, Still = t.localRotation });
                }
                // Where that leaves his hands at the map, seen from the way he faces.
                foreach (Arm a in arms) { Reach(a, hero, 1f); a.HandStill = Quaternion.Inverse(Quaternion.LookRotation(face)) * a.Hand.rotation; }
                stillKnown = arms.Count > 0;
            }
            catch (Exception e) { how = "not held still: " + (e.InnerException ?? e).Message; }
            finally { for (int i = 0; i < all.Length; i++) { all[i].localPosition = pos[i]; all[i].localRotation = rot[i]; all[i].localScale = size[i]; } }
            if (!stillSaid) { stillSaid = true; MelonLogger.Msg("hero's map: his hands " + how); }
        }
        private static bool lifted;

        // His bones only have numbers. By their places in 0.18.2's log: 2 shoulder, 3 elbow, 4 wrist, 5 to 7 fingers.
        private static void FindArms(Transform hero)
        {
            arms.Clear();
            small.Clear();
            lifted = false; stillTried = stillKnown = false;
            var seen = new List<Transform>();
            string said = "";
            foreach (SkinnedMeshRenderer r in hero.GetComponentsInChildren<SkinnedMeshRenderer>())
                foreach (Transform b in r.bones)
                {
                    if (b == null || (b.name != "L4__r" && b.name != "R4__r") || seen.Contains(b)) continue;
                    seen.Add(b);
                    string s = b.name.Substring(0, 1);
                    Transform low = b, up;
                    while (low != null && low.name != s + "3__r") low = low.parent;
                    up = low;
                    while (up != null && up.name != s + "2__r") up = up.parent;
                    if (up == null) { said += " " + b.name + " has no elbow and shoulder above it (parent " + (b.parent != null ? b.parent.name : "none") + ")"; continue; }
                    Vector3 right = Vector3.Cross(Vector3.up, face);
                    arms.Add(new Arm { Upper = up, Lower = low, Hand = b, Side = Mathf.Sign(Vector3.Dot(up.position - hero.position, right)) });
                    said += string.Format(System.Globalization.CultureInfo.InvariantCulture, " {0} reach {1:0.00}+{2:0.00}", b.name, (up.position - low.position).magnitude, (low.position - b.position).magnitude);
                }
            if (!armsLogged) MelonLogger.Msg("hero's map: arms:" + (said.Length > 0 ? said : " no L4__r / R4__r bones"));
        }

        // From OnLateUpdate, after the game's animation of this frame.
        internal static void Arms()
        {
            if (!ready || arms.Count == 0) return;
            if (lift <= 0f) { LowerArms(); return; }
            Transform hero = GameApi.HeroTransform();
            if (hero == null) return;
            // From the game's own pose every frame. If it didn't move him since (paused), ours is taken off first, so nothing adds up.
            foreach (Arm a in arms)
            {
                if (a.Upper == null || a.Lower == null || a.Hand == null) continue;
                a.UpperWas = Own(a.Upper, a.UpperWas, a.UpperSet); a.LowerWas = Own(a.Lower, a.LowerWas, a.LowerSet); a.HandWas = Own(a.Hand, a.HandWas, a.HandSet);
            }
            if (!stillTried) { stillTried = true; FindStill(hero); }
            foreach (Bone b in small) if (b.T != null) b.Was = Own(b.T, b.Was, b.Set);
            lifted = true;
            Vector3 right = Vector3.Cross(Vector3.up, face), along = Along(), up3 = -Look();
            float[] pose = HandPose.V;
            float miss = 0f;
            foreach (Arm a in arms)
            {
                if (a.Upper == null || a.Lower == null || a.Hand == null) continue;
                if (stillKnown) { a.Upper.localRotation = Quaternion.Slerp(a.Upper.localRotation, a.UpperStill, lift); a.Lower.localRotation = Quaternion.Slerp(a.Lower.localRotation, a.LowerStill, lift); }
                Vector3 goal = Reach(a, hero, lift);
                if (stillKnown) a.Hand.rotation = Quaternion.Slerp(a.Hand.rotation, Quaternion.LookRotation(face) * a.HandStill, lift);
                a.Hand.rotation = Quaternion.AngleAxis(-a.Side * pose[5] * lift, up3) * Quaternion.AngleAxis(-pose[4] * lift, right) * Quaternion.AngleAxis(a.Side * pose[3] * lift, along) * a.Hand.rotation;
                a.UpperSet = a.Upper.localRotation; a.LowerSet = a.Lower.localRotation; a.HandSet = a.Hand.localRotation;
                miss = Mathf.Max(miss, (a.Hand.position - goal).magnitude);
            }
            foreach (Bone b in small)
            {
                if (b.T == null) continue;
                if (stillKnown) b.T.localRotation = Quaternion.Slerp(b.T.localRotation, b.Still, lift);
                b.Set = b.T.localRotation;
            }
            if (lift >= 1f && !armsLogged) { armsLogged = true; MelonLogger.Msg("hero's map: hands at the map, off by " + miss.ToString("0.00")); }
        }

        // Shoulder and elbow so that this hand comes to its side of the map, k of the way. Returns where that is.
        private static Vector3 Reach(Arm a, Transform hero, float k)
        {
            Vector3 right = Vector3.Cross(Vector3.up, face);
            Vector3 s = a.Upper.position, e = a.Lower.position, h = a.Hand.position;
            Vector3 goal = Vector3.Lerp(h, hero.position + face * Fore + Vector3.up * High + right * a.Side * (HandPose.V[1] - (Widest - wide) / 2f) + Along() * HandPose.V[2], k);
            float up = (e - s).magnitude, low = (h - e).magnitude, far = Mathf.Clamp((goal - s).magnitude, Mathf.Abs(up - low) + 0.01f, up + low - 0.002f);
            Vector3 to = (goal - s).normalized, bend = -Vector3.up * 0.8f + right * a.Side * 0.5f - face * 0.3f;      // the elbow: down and out
            bend = (bend - to * Vector3.Dot(bend, to)).normalized;
            float cos = Mathf.Clamp((up * up + far * far - low * low) / (2f * up * far), -1f, 1f);
            Vector3 elbow = s + (to * cos + bend * Mathf.Sqrt(1f - cos * cos)) * up;
            Vector3 way = Vector3.Slerp((e - s).normalized, (elbow - s).normalized, k);
            a.Upper.rotation = Quaternion.FromToRotation(e - s, way) * a.Upper.rotation;
            a.Lower.rotation = Quaternion.FromToRotation(a.Hand.position - a.Lower.position, goal - a.Lower.position) * a.Lower.rotation;
            return goal;
        }

        private static Quaternion Own(Transform bone, Quaternion was, Quaternion set)
        {
            Quaternion now = bone.localRotation;
            if (!lifted || Mathf.Abs(now.x - set.x) + Mathf.Abs(now.y - set.y) + Mathf.Abs(now.z - set.z) + Mathf.Abs(now.w - set.w) > 1e-4f) return now;
            bone.localRotation = was;
            return was;
        }

        private static void LowerArms()
        {
            if (!lifted) return;
            lifted = false;
            foreach (Arm a in arms)
                if (a.Upper != null && a.Lower != null && a.Hand != null) { a.Upper.localRotation = a.UpperWas; a.Lower.localRotation = a.LowerWas; a.Hand.localRotation = a.HandWas; }
            foreach (Bone b in small) if (b.T != null) b.T.localRotation = b.Was;
        }
    }
}
