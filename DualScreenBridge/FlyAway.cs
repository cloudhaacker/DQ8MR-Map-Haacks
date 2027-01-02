using System;
using System.Reflection;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    // Where the fly-away has to end so the 3D view lines up with the map picture, pixel for pixel.
    //
    // Town maps are paintings of the town taken from a fixed, tilted camera (guidmap TownMapInfo: TownCamPos, TownCamRef,
    // TownDebugFov, 640x510 menu units, the same sums GUIMapTownAndDungeon.SetCursorTown uses), so the camera flies to that
    // exact camera. Field and dungeon maps are drawn straight down, each turned and stretched its own way (field: 512x448 map
    // units per 16000 game units, map north = -Z; dungeons: GetNowActiveDngBaseInfo and SetActiveHosei), so the camera
    // goes straight down above the hero, turned to match. Masterpiece Reborn's full-width map (DQ8MR.Mods.Toolkit.MapUi)
    // shows the picture through its own camera with a zoom and a centre we can set, so the map can start at the camera's
    // zoom and pull back to its normal view while the 3D view fades out, and the reverse on closing.
    internal struct MapView
    {
        public Vector2 C;          // centre of what the map shows, in map units
        public float HalfW, HalfH; // half of what it shows across and down, in map units
        public float G;            // share of the screen height the map picture takes (the rest is MR's hint bar)
    }

    internal struct CamPose
    {
        public Vector3 Pos;
        public Quaternion Rot;
        public float M00, M11, M02, M12;

        public static CamPose Blend(CamPose a, CamPose b, float e)
        {
            return new CamPose
            {
                Pos = Vector3.Lerp(a.Pos, b.Pos, e),
                Rot = Quaternion.Slerp(a.Rot, b.Rot, Mathf.Clamp01(e * 1.3f)),
                M00 = Mathf.Lerp(a.M00, b.M00, e), M11 = Mathf.Lerp(a.M11, b.M11, e),
                M02 = Mathf.Lerp(a.M02, b.M02, e), M12 = Mathf.Lerp(a.M12, b.M12, e),
            };
        }

        // The flight: rises first and travels across after, so it climbs over walls instead of through them on the way to a
        // town painting's camera; the lens and turn follow the plain ease. t 0 = a, 1 = b (the fall runs it backwards).
        public static CamPose Fly(CamPose a, CamPose b, float t)
        {
            t = Mathf.Clamp01(t);
            float e = t * t * (3f - 2f * t);
            CamPose p = Blend(a, b, e);
            float up = 1f - (1f - t) * (1f - t) * (1f - t);
            float across = Mathf.Clamp01((t - 0.15f) / 0.85f);
            across = across * across * (3f - 2f * across);
            Vector3 flat = Vector3.Lerp(new Vector3(a.Pos.x, 0f, a.Pos.z), new Vector3(b.Pos.x, 0f, b.Pos.z), across);
            float dist = Vector2.Distance(new Vector2(a.Pos.x, a.Pos.z), new Vector2(b.Pos.x, b.Pos.z));
            float y = Mathf.Lerp(a.Pos.y, b.Pos.y, up) + Mathf.Sin(t * Mathf.PI) * dist * 0.1f;
            p.Pos = new Vector3(flat.x, y, flat.z);
            return p;
        }

        public static CamPose Of(Camera c)
        {
            Matrix4x4 p = c.projectionMatrix;
            return new CamPose { Pos = c.transform.position, Rot = c.transform.rotation, M00 = p.m00, M11 = p.m11, M02 = p.m02, M12 = p.m12 };
        }

        public void Apply(Camera c, float near, float far)
        {
            c.transform.position = Pos;
            c.transform.rotation = Rot;
            Matrix4x4 p = Matrix4x4.zero;
            p.m00 = M00; p.m02 = M02; p.m11 = M11; p.m12 = M12;
            p.m22 = -(far + near) / (far - near);
            p.m23 = -2f * far * near / (far - near);
            p.m32 = -1f;
            c.nearClipPlane = near;
            c.farClipPlane = far;
            c.projectionMatrix = p;
        }
    }

    internal sealed class MapGeo
    {
        public const int FieldMap = 27;
        public string Kind;            // "town", "dungeon", "field"
        public string Key;             // the place, for PlaceMemory (map number, and the floor's map for dungeons)
        public bool Painted;           // town: perspective painting; otherwise straight down
        public bool World;             // MR shows its world view here (the field)
        public Vector3 Hero;           // hero's feet, Unity space
        public Vector2 HeroMu;         // hero's spot on the map, map units
        public Vector3 ArtPos; public Quaternion ArtRot; public float ArtFov;  // painted
        public Vector3 Right, Up; public float Dx, Dy; public Quaternion DownRot; // straight down: map x/y directions on the ground, units per metre

        private static Camera conv;
        private const float ArtW = 640f, ArtH = 510f, ArtLift = 38f;

        // What the map shows of this place, from the game's own map sums. Null (with a reason) where the fly-away should not run.
        public static MapGeo Build(out string why)
        {
            why = null;
            Vector3 pos, rot;
            if (!LivePosProbe.Read(out pos, out rot)) { why = "hero not found"; return null; }
            var g = new MapGeo { Hero = new Vector3(-pos.x * 0.05f, pos.y * 0.05f, pos.z * 0.05f) };
            if (GameApi.MapNo() == FieldMap)
            {
                g.Kind = "field"; g.World = true; g.Key = "field";
                g.HeroMu = FieldMu(pos);
                return g.Down(p => FieldMu(p), pos, out why) ? g : null;
            }
            Type gm = GameApi.Find("guidmap");
            int mode = Convert.ToInt32(GameApi.Invoke(null, gm, "get_GetDQMapMode"));
            if (mode == 2)
            {
                object info = GameApi.Invoke(null, gm, "get_GetTownMapInfo");
                if (info == null) { why = "no town map info"; return null; }
                if (Convert.ToInt32(GameApi.GetField(info, null, "Interior")) != 0) { why = "indoors"; return null; }
                g.Kind = "town"; g.Painted = true; g.Key = "town" + GameApi.MapNo();
                Vector3 cp = (Vector3)GameApi.GetField(info, null, "TownCamPos"), cr = (Vector3)GameApi.GetField(info, null, "TownCamRef");
                g.ArtFov = Convert.ToSingle(GameApi.GetField(info, null, "TownDebugFov"));
                // The game projects in its own (mirrored) space and negates x; in Unity space that is the same camera mirrored back.
                g.ArtPos = new Vector3(-cp.x, cp.y, cp.z);
                Vector3 look = new Vector3(-cr.x, cr.y, cr.z) - g.ArtPos;
                if (look.sqrMagnitude < 1e-4f || g.ArtFov < 1f) { why = "town map camera unknown"; return null; }
                g.ArtRot = Quaternion.LookRotation(look, Vector3.up);
                // The hero's spot exactly as the game works it out (GUIMapTownAndDungeon.SetCursorTown).
                if (conv == null)
                {
                    GameObject go = new GameObject("MapHaacksTownConv");
                    UnityEngine.Object.DontDestroyOnLoad(go);
                    conv = go.AddComponent<Camera>();
                    conv.enabled = false;
                }
                conv.fieldOfView = g.ArtFov; conv.nearClipPlane = 1f; conv.farClipPlane = 5000f; conv.aspect = 4f / 3f;
                conv.transform.position = cp * 20f;
                conv.transform.LookAt(cr * 20f);
                Vector3 v = conv.WorldToViewportPoint(pos);
                g.HeroMu = new Vector2(-(v.x - 0.5f) * ArtW, (v.y - 0.5f) * ArtH + ArtLift);
                // The same spot from the Unity-space camera we will fly to; the two should agree.
                conv.transform.position = g.ArtPos;
                conv.transform.rotation = g.ArtRot;
                Vector3 u = conv.WorldToViewportPoint(g.Hero);
                MelonLogger.Msg(string.Format("map key: town map camera {0:0.0},{1:0.0},{2:0.0} fov {3:0.0}; hero on the painting {4:0.0},{5:0.0} (check {6:0.0},{7:0.0})",
                    g.ArtPos.x, g.ArtPos.y, g.ArtPos.z, g.ArtFov, g.HeroMu.x, g.HeroMu.y, (u.x - 0.5f) * ArtW, (u.y - 0.5f) * ArtH + ArtLift));
                return g;
            }
            if (mode == 1)
            {
                object info = GameApi.Invoke(null, gm, "GetNowActiveDngBaseInfo", pos);
                if (info == null) { why = "no dungeon map info"; return null; }
                g.Kind = "dungeon";
                float[] off = (float[])GameApi.GetField(info, null, "center_offset");
                g.Key = string.Format(System.Globalization.CultureInfo.InvariantCulture, "dungeon{0}_{1:0}_{2:0}", GameApi.MapNo(), off[0], off[1]);
                Func<Vector3, Vector2> mu = p => DungeonMu(gm, info, p);
                g.HeroMu = mu(pos);
                return g.Down(mu, pos, out why) ? g : null;
            }
            why = "no map here (mode " + mode + ")";
            return null;
        }

        // 0.10.7: a game-space point (the hero, a chest) on the map of the place the hero is in now, with the same sums as the
        // hero's own spot; world = the place uses MR's world view (the field). False indoors or where there is no map.
        public static bool MuNow(Vector3 game, Vector3 heroGame, out Vector2 mu, out bool world)
        {
            mu = Vector2.zero; world = false;
            if (GameApi.MapNo() == FieldMap) { world = true; mu = FieldMu(game); return true; }
            Type gm = GameApi.Find("guidmap");
            int mode = Convert.ToInt32(GameApi.Invoke(null, gm, "get_GetDQMapMode"));
            if (mode == 2)
            {
                object info = GameApi.Invoke(null, gm, "get_GetTownMapInfo");
                if (info == null || Convert.ToInt32(GameApi.GetField(info, null, "Interior")) != 0) return false;
                Vector3 cp = (Vector3)GameApi.GetField(info, null, "TownCamPos"), cr = (Vector3)GameApi.GetField(info, null, "TownCamRef");
                if (conv == null)
                {
                    GameObject go = new GameObject("MapHaacksTownConv");
                    UnityEngine.Object.DontDestroyOnLoad(go);
                    conv = go.AddComponent<Camera>();
                    conv.enabled = false;
                }
                conv.fieldOfView = Convert.ToSingle(GameApi.GetField(info, null, "TownDebugFov"));
                conv.nearClipPlane = 1f; conv.farClipPlane = 5000f; conv.aspect = 4f / 3f;
                conv.transform.position = cp * 20f;
                conv.transform.LookAt(cr * 20f);
                Vector3 v = conv.WorldToViewportPoint(game);
                if (v.z <= 0f) return false;
                mu = new Vector2(-(v.x - 0.5f) * ArtW, (v.y - 0.5f) * ArtH + ArtLift);
                return true;
            }
            if (mode == 1)
            {
                // The floor the hero is on; a chest on another floor of the same map does not belong on this picture.
                object info = GameApi.Invoke(null, gm, "GetNowActiveDngBaseInfo", heroGame);
                object here = GameApi.Invoke(null, gm, "GetNowActiveDngBaseInfo", game);
                if (info == null || here == null) return false;
                float[] a = (float[])GameApi.GetField(info, null, "center_offset"), b = (float[])GameApi.GetField(here, null, "center_offset");
                if (Mathf.Abs(a[0] - b[0]) > 0.5f || Mathf.Abs(a[1] - b[1]) > 0.5f) return false;
                mu = DungeonMu(gm, info, game);
                return true;
            }
            return false;
        }

        // The place key of where the hero stands now, without logging (for reading saved pictures on arrival); the field gives
        // its picture key for the hero's area. Null where there is no map.
        public static string PictureKeyNow()
        {
            Vector3 pos, rot;
            if (!LivePosProbe.Read(out pos, out rot)) return null;
            if (GameApi.MapNo() == FieldMap) return FieldCell(FieldMu(pos));
            Type gm = GameApi.Find("guidmap");
            int mode = Convert.ToInt32(GameApi.Invoke(null, gm, "get_GetDQMapMode"));
            if (mode == 2)
            {
                object info = GameApi.Invoke(null, gm, "get_GetTownMapInfo");
                if (info == null || Convert.ToInt32(GameApi.GetField(info, null, "Interior")) != 0) return null;
                return "town" + GameApi.MapNo();
            }
            if (mode == 1)
            {
                object info = GameApi.Invoke(null, gm, "GetNowActiveDngBaseInfo", pos);
                if (info == null) return null;
                float[] off = (float[])GameApi.GetField(info, null, "center_offset");
                return string.Format(System.Globalization.CultureInfo.InvariantCulture, "dungeon{0}_{1:0}_{2:0}", GameApi.MapNo(), off[0], off[1]);
            }
            return null;
        }

        // Field pictures are kept per 250-map-unit square of the field (each covers about 1500 across).
        public static string FieldCell(Vector2 mu)
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "field_{0}_{1}", Mathf.RoundToInt(mu.x / 250f), Mathf.RoundToInt(mu.y / 250f));
        }

        public string PictureKey { get { return World ? FieldCell(HeroMu) : Key; } }

        internal static Vector2 FieldMuOf(Vector3 p) { return FieldMu(p); }

        private static Vector2 FieldMu(Vector3 p)
        {
            return new Vector2((p.x + 58000f) / 16000f * 512f, -(p.z + 42000f) / 16000f * 448f);
        }

        // GUIMapTownAndDungeon.SetCursorDungeon, as the live map has it (x uses x twice, y uses y twice, as in the game).
        private static Vector2 DungeonMu(Type gm, object info, Vector3 p)
        {
            object[] args = { p, Vector3.zero };
            GameApi.Invoke(null, gm, "SetActiveHosei", args);
            p = (Vector3)args[0];
            float[] off = (float[])GameApi.GetField(info, null, "center_offset");
            float[] sc = (float[])GameApi.GetField(info, null, "scale");
            float ax = (p.x - off[0]) * sc[0], ay = (p.z - off[1]) * sc[1];
            float r = Convert.ToSingle(GameApi.Invoke(null, gm, "get_DngCurRotOffset"));
            float bx = ax * Mathf.Cos(r) - ax * Mathf.Sin(r), by = ay * Mathf.Sin(r) + ay * Mathf.Cos(r);
            return new Vector2(bx * 1.25f, (-by + 38f) * 0.9960938f);
        }

        // Straight-down maps: which way map x and map y run on the ground, and how many map units a metre is, from the map sums
        // one metre east and one metre north of the hero.
        private bool Down(Func<Vector3, Vector2> mu, Vector3 game, out string why)
        {
            why = null;
            Vector2 h = mu(game), ex = mu(game + new Vector3(-20f, 0f, 0f)), ez = mu(game + new Vector3(0f, 0f, 20f));
            Vector2 colX = ex - h, colZ = ez - h;                       // map change per Unity metre along +X and +Z
            Vector2 rowX = new Vector2(colX.x, colZ.x), rowY = new Vector2(colX.y, colZ.y);
            Dx = rowX.magnitude; Dy = rowY.magnitude;
            if (Dx < 1e-5f || Dy < 1e-5f) { why = "map scale unknown"; return false; }
            Right = new Vector3(rowX.x, 0f, rowX.y) / Dx;
            Up = new Vector3(rowY.x, 0f, rowY.y) / Dy;
            DownRot = Quaternion.LookRotation(Vector3.down, Up);
            Vector3 camRight = DownRot * Vector3.right;
            if (Vector3.Dot(camRight, Right) < 0.5f) { why = "map is mirrored"; return false; }
            MelonLogger.Msg(string.Format("map key: {0} map north points {1:0.00},{2:0.00} on the ground, {3:0.000} x {4:0.000} map units per metre",
                Kind, Up.x, Up.z, Dx, Dy));
            return true;
        }

        // The ground point under a map spot, on a level plane at height y: straight-down maps by their scale and north, the town
        // painting by the ray from its camera through that spot of the picture. False where the ray never meets the plane.
        public bool Ground(Vector2 mu, float y, out Vector3 p)
        {
            p = Vector3.zero;
            if (!Painted)
            {
                p = Hero + Right * ((mu.x - HeroMu.x) / Dx) + Up * ((mu.y - HeroMu.y) / Dy);
                p.y = y;
                return true;
            }
            if (conv == null) return false;
            conv.fieldOfView = ArtFov; conv.aspect = 4f / 3f;
            conv.transform.position = ArtPos; conv.transform.rotation = ArtRot;
            Ray r = conv.ViewportPointToRay(new Vector3(mu.x / ArtW + 0.5f, (mu.y - ArtLift) / ArtH + 0.5f, 0f));
            if (r.direction.y > -1e-3f) return false;
            float t = (y - r.origin.y) / r.direction.y;
            if (t <= 0f || t > 20000f) return false;
            p = r.origin + r.direction * t;
            return true;
        }

        // The town painting's own camera, in the scene's metres: from a spot of the painting into the town and back. Null where there is none.
        internal sealed class Painting
        {
            private Vector3 at, ahead, right, up; private float k;
            public Painting(Vector3 pos, Vector3 look, float fov)
            {
                at = pos; ahead = (look - pos).normalized;
                right = Vector3.Cross(Vector3.up, ahead).normalized; up = Vector3.Cross(ahead, right);
                k = 1f / Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
            }
            public Ray RayAt(Vector2 mu) { return new Ray(at, ahead + right * (mu.x / ArtW * 2f * (4f / 3f) / k) + up * ((mu.y - ArtLift) / ArtH * 2f / k)); }
            public Vector2 MuOf(Vector3 p)
            {
                Vector3 d = p - at; float z = Mathf.Max(0.01f, Vector3.Dot(d, ahead));
                return new Vector2(Vector3.Dot(d, right) / z * k / (4f / 3f) * 0.5f * ArtW, Vector3.Dot(d, up) / z * k * 0.5f * ArtH + ArtLift);
            }
        }

        public static Painting PaintingNow()
        {
            object info = GameApi.Invoke(null, GameApi.Find("guidmap"), "get_GetTownMapInfo");
            if (info == null || Convert.ToInt32(GameApi.GetField(info, null, "Interior")) != 0) return null;
            Vector3 cp = (Vector3)GameApi.GetField(info, null, "TownCamPos"), cr = (Vector3)GameApi.GetField(info, null, "TownCamRef");
            float fov = Convert.ToSingle(GameApi.GetField(info, null, "TownDebugFov"));
            if (fov < 1f || (cr - cp).sqrMagnitude < 1e-4f) return null;
            return new Painting(new Vector3(-cp.x, cp.y, cp.z), new Vector3(-cr.x, cr.y, cr.z), fov);
        }

        public static float FooterShare()
        {
            int h = Mathf.Max(1, Screen.height);
            return Mathf.CeilToInt(Mathf.Max(32f, h * 0.06f)) / (float)h;
        }

        // Our best guess before Masterpiece Reborn's map has opened: its usual layout at the given zoom.
        public MapView Guess(float zoom, float groundHalf)
        {
            float g = 1f - FooterShare();
            float aspect = Screen.width / Mathf.Max(1f, Screen.height * g);
            var v = new MapView { G = g };
            if (Painted)
            {
                v.HalfW = ArtW * 0.5f / Mathf.Max(0.5f, zoom);
                v.HalfH = v.HalfW / aspect;
                v.C.x = v.HalfW * 2f >= ArtW ? 0f : Mathf.Clamp(HeroMu.x, -ArtW * 0.5f + v.HalfW, ArtW * 0.5f - v.HalfW);
                v.C.y = v.HalfH * 2f >= ArtH ? ArtLift : Mathf.Clamp(HeroMu.y, ArtLift - ArtH * 0.5f + v.HalfH, ArtLift + ArtH * 0.5f - v.HalfH);
            }
            else
            {
                v.HalfH = groundHalf * Dy;
                v.HalfW = v.HalfH * aspect;
                v.C = HeroMu;
            }
            return v;
        }

        // The camera that shows exactly what the map shows.
        public CamPose Meet(MapView v)
        {
            var p = new CamPose();
            if (Painted)
            {
                float t = Mathf.Tan(ArtFov * 0.5f * Mathf.Deg2Rad), a = 4f / 3f;
                float bx = ArtW * 0.5f / v.HalfW, ax = 0.5f + (-ArtW * 0.5f - v.C.x) / (2f * v.HalfW);
                float by = v.G * ArtH * 0.5f / v.HalfH, ay = (1f - v.G) + v.G * (0.5f + (ArtLift - ArtH * 0.5f - v.C.y) / (2f * v.HalfH));
                p.Pos = ArtPos; p.Rot = ArtRot;
                p.M00 = bx / (a * t); p.M02 = -(2f * ax + bx - 1f);
                p.M11 = by / t; p.M12 = -(2f * ay + by - 1f);
            }
            else
            {
                // High enough that the lens stays near 20 degrees whatever the zoom.
                float h = v.HalfH / (v.G * Dy * Mathf.Tan(10f * Mathf.Deg2Rad));
                p.Pos = Hero + Vector3.up * h; p.Rot = DownRot;
                p.M00 = Dx * h / v.HalfW; p.M02 = -(HeroMu.x - v.C.x) / v.HalfW;
                p.M11 = v.G * Dy * h / v.HalfH; p.M12 = -((1f - v.G) + v.G * (HeroMu.y - v.C.y) / v.HalfH);
            }
            return p;
        }
    }

    // Masterpiece Reborn's full-width map, reached by reflection (it may be switched off or missing).
    internal static class MrMap
    {
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        private static Type type;
        private static MethodInfo get, viewSize, clamp, update, cursor;
        private static bool tried;

        private static bool Load()
        {
            if (tried) return type != null && get != null;
            tried = true;
            type = GameApi.Find("DQ8MR.Mods.Toolkit.MapUi");
            Type features = GameApi.Find("DQ8MR.Mods.Toolkit.Features");
            if (type == null || features == null) return false;
            MethodInfo g = features.GetMethod("Get", All);
            if (g != null && g.IsGenericMethodDefinition) get = g.MakeGenericMethod(type);
            viewSize = type.GetMethod("ViewSize", All);
            clamp = type.GetMethod("ClampCenter", All);
            update = type.GetMethod("UpdateCamera", All);
            cursor = type.GetMethod("PlayerCursor", All);
            return get != null;
        }

        private static object F(object o, string name) { return type.GetField(name, All).GetValue(o); }

        public static object Instance()
        {
            if (!Load()) return null;
            try { return get.Invoke(null, null); } catch (Exception) { return null; }
        }

        // Switched on in Masterpiece Reborn's options (UiMode menu "Replace"), so it will take over the game's map.
        public static bool Active()
        {
            if (Instance() == null) return false;
            try
            {
                object menu = type.GetField("Replace", All).GetValue(null);
                return menu != null && (bool)menu.GetType().GetProperty("On", All).GetValue(menu, null);
            }
            catch (Exception) { return false; }
        }

        // Open, prepared, drawing, and showing the town (world false) or world (world true) view with the hero on it.
        public static bool Ready(out object mr, out bool world)
        {
            world = false;
            mr = Instance();
            if (mr == null) return false;
            try
            {
                if (F(mr, "_map") as UnityEngine.Object == null || !(bool)F(mr, "_prepared") || (bool)F(mr, "_closing")) return false;
                if (F(mr, "_texture") as UnityEngine.Object == null || F(mr, "_camera") as Camera == null) return false;
                world = (bool)F(mr, "_showWorld");
                if (F(mr, world ? "_world" : "_town") as UnityEngine.Object == null) return false;
                return Cursor(mr, world) != null;
            }
            catch (Exception) { return false; }
        }

        public static Transform Cursor(object mr, bool world)
        {
            try { return cursor.Invoke(mr, new object[] { world }) as Transform; } catch (Exception) { return null; }
        }

        public static Texture Picture(object mr) { return F(mr, "_texture") as Texture; }
        public static Camera Cam(object mr) { return F(mr, "_camera") as Camera; }
        public static Bounds ArtBounds(object mr) { return (Bounds)F(mr, "_bounds"); }
        public static Transform WorldRoot(object mr) { return F(mr, "_world") as Transform; }
        public static object Field(object mr, string name) { return F(mr, name); }
        public static bool IconsOn(object mr) { try { return (bool)F(mr, "_icons"); } catch (Exception) { return true; } }

        // MR's own switch between the town/dungeon view and the World view (what its A button calls).
        public static bool SelectView(object mr, bool world)
        {
            MethodInfo m = type != null ? type.GetMethod("SelectView", All) : null;
            if (m == null) return false;
            m.Invoke(mr, new object[] { world });
            return true;
        }
        public static float PictureShare(object mr) { return (int)F(mr, "_height") / (float)Mathf.Max(1, Screen.height); }

        public static float Zoom(object mr) { return (float)F(mr, "_zoom"); }
        public static Vector2 Center(object mr) { return (Vector2)F(mr, "_center"); }

        public static float DefaultZoom(bool world)
        {
            if (!Load()) return world ? 2.333333f : 1f;
            float z = (float)type.GetField(world ? "_worldZoom" : "_townZoom", All).GetValue(null);
            return z > 0f ? z : (world ? 2.333333f : 1f);
        }

        // What Masterpiece Reborn opens a town's or cave's map with (it keeps the last zoom there).
        public static void SetTownZoom(float zoom) { try { if (Load()) type.GetField("_townZoom", All).SetValue(null, zoom); } catch (Exception) { } }

        // The zoom that shows all of the picture, its top and bottom too (1 is as wide as the picture).
        public static float Fit(object mr)
        {
            Camera cam = (Camera)F(mr, "_camera");
            Bounds b = (Bounds)F(mr, "_bounds");
            return b.size.y > 0f ? Mathf.Clamp(Mathf.Min(1f, b.size.x / (cam.aspect * b.size.y)), 0.5f, 12f) : 1f;
        }

        // Sets the zoom and centre and points MR's camera there now (MR clamps the centre to the picture, as it always does).
        public static void Drive(object mr, float zoom, Vector2 center)
        {
            type.GetField("_zoom", All).SetValue(mr, Mathf.Clamp(zoom, 0.5f, 12f));
            type.GetField("_center", All).SetValue(mr, center);
            float v = (float)viewSize.Invoke(mr, null);
            clamp.Invoke(mr, new object[] { v });
            update.Invoke(mr, new object[] { v });
        }

        // The zoom at which the map shows groundHalfMu map units above and below its centre.
        public static float ZoomFor(object mr, float halfHMu, float unitsPerMu)
        {
            Camera cam = (Camera)F(mr, "_camera");
            Bounds b = (Bounds)F(mr, "_bounds");
            float ortho = halfHMu * unitsPerMu;
            return ortho > 0f ? b.size.x / (2f * cam.aspect * ortho) : 1f;
        }

        // The map units layer (whose local x/y are map units) and the world point of the hero's marker.
        public static Transform UnitsLayer(object mr, bool world, Transform mark)
        {
            if (!world) return mark.parent;
            Type w = GameApi.Find("GUIMapWorld");
            foreach (UnityEngine.Object o in UnityEngine.Object.FindObjectsOfType(w))
            {
                if (BridgeMod.Map.Owns(o)) continue;
                GameObject layer = GameApi.GetField(o, w, "bigMapIcon") as GameObject;
                if (layer != null) return layer.transform;
            }
            return null;
        }

        // The map picture's bounds (MR's _bounds, the artwork) in map units.
        public static bool BoundsMu(object mr, bool world, Vector2 heroMu, out Vector2 min, out Vector2 max)
        {
            min = max = Vector2.zero;
            Transform mark = Cursor(mr, world);
            if (mark == null) return false;
            Transform layer = UnitsLayer(mr, world, mark);
            if (layer == null) return false;
            Vector3 fix = mark.position - layer.TransformPoint(new Vector3(heroMu.x, heroMu.y, 0f));
            Bounds b = (Bounds)F(mr, "_bounds");
            Vector3 a = layer.InverseTransformPoint(new Vector3(b.min.x, b.min.y, mark.position.z) - fix);
            Vector3 c = layer.InverseTransformPoint(new Vector3(b.max.x, b.max.y, mark.position.z) - fix);
            min = new Vector2(Mathf.Min(a.x, c.x), Mathf.Min(a.y, c.y));
            max = new Vector2(Mathf.Max(a.x, c.x), Mathf.Max(a.y, c.y));
            return max.x - min.x > 1f && max.y - min.y > 1f;
        }

        // What MR's camera shows now, in map units, anchored on the hero's marker.
        public static bool Read(object mr, bool world, Vector2 heroMu, out MapView v, out float unitsPerMu)
        {
            v = new MapView(); unitsPerMu = 1f;
            Transform mark = Cursor(mr, world);
            if (mark == null) return false;
            Transform layer = UnitsLayer(mr, world, mark);
            if (layer == null) return false;
            Camera cam = (Camera)F(mr, "_camera");
            Vector3 fix = mark.position - layer.TransformPoint(new Vector3(heroMu.x, heroMu.y, 0f));
            Func<Vector2, Vector3> vp = m => cam.WorldToViewportPoint(layer.TransformPoint(new Vector3(m.x, m.y, 0f)) + fix);
            Vector3 t0 = vp(heroMu), tx = vp(heroMu + Vector2.right), ty = vp(heroMu + Vector2.up);
            float ax = tx.x - t0.x, ay = ty.y - t0.y;
            if (ax <= 1e-7f || ay <= 1e-7f) return false;
            v.HalfW = 0.5f / ax; v.HalfH = 0.5f / ay;
            v.C = new Vector2(heroMu.x + (0.5f - t0.x) / ax, heroMu.y + (0.5f - t0.y) / ay);
            v.G = Mathf.Clamp01((int)F(mr, "_height") / (float)Mathf.Max(1, Screen.height));
            unitsPerMu = layer.TransformVector(Vector3.up).y;
            return true;
        }
    }
}
