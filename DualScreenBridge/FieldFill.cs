// Map Haacks 0.15.0: the painted ground (tools/mapart/fill.py) laid on the 3D field where the game has only flat filler or nothing.
//
// cloudhaacker's idea: the picture lies under the modelled field, so everything real still shows. Tiles in
// UserData/DualScreenBridge/fieldfill (fieldfill.txt says where each one goes; no folder, no fill), in two layers (0.15.1):
// - "under": the whole filled land just above the sea. The game only loads 200 m blocks of land near the hero; everywhere else
//   this shows instead of bare sea.
// - "patch": only the painted spots, just above the flat base ground (height 20), where that ground is loaded.
// Shown during the fly-up and MapCamera's F5 fly test, never while walking.
// - Depth-tested and drawn after every other piece of the field, so taller ground, trees and rocks cover it.
// - The flight's camera leaves out more of what is right in front of it the higher it is, so far-off depths stay exact (no flicker).
// - One tile is loaded every other frame, on the field only.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    internal static class FieldFill
    {
        private struct Tile { public string File; public float X0, Z0, X1, Z1; public bool Under; }
        private static readonly List<Tile> tiles = new List<Tile>();
        private static readonly List<Texture2D> textures = new List<Texture2D>();
        private static bool read, failed, hiddenByKey, queueSet;
        private static int next;
        private static Camera testCam;
        private static float testNear;
        private static float height = 20f, underY = 1f, extra, border = 8f, size = 512f;
        private static GameObject root, under, patch;
        private static Material mat;

        // From TownOnField.Tick, every frame. seen = the flight's camera while it runs.
        public static void Tick(bool want, Camera seen)
        {
            if (failed) return;
            try
            {
                if (!read) Read();
                if (tiles.Count == 0) return;
                if (GameApi.MapNo() == MapGeo.FieldMap && next < tiles.Count && (Time.frameCount & 1) == 0) LoadOne();
                if (root == null) return;
                if (want && MapKey.DevTools) Keys();
                bool show = want && !hiddenByKey && seen != null;
                if (show)
                {
                    float up = seen.transform.position.y - height;
                    float a = Mathf.Clamp01((up - 25f) / 55f);
                    a = a * a * (3f - 2f * a);
                    if (!queueSet) { SetQueue(); FindSea(); }
                    if (seen.name == "MapCameraFlyTest")
                    {
                        if (testCam != seen) { testCam = seen; testNear = seen.nearClipPlane; }   // the test's own value, for the way down
                        seen.nearClipPlane = Near(testNear, up);
                    }
                    mat.color = new Color(1f, 1f, 1f, a);
                    under.transform.position = new Vector3(0f, underY, 0f);
                    patch.transform.position = new Vector3(0f, height + extra + 0.5f, 0f);
                    if (a <= 0f) show = false;
                }
                else if (!want) queueSet = false;
                if (root.activeSelf != show) root.SetActive(show);
            }
            catch (Exception e)
            {
                failed = true;
                if (root != null) root.SetActive(false);
                MelonLogger.Msg("field fill: switched off (" + (e.InnerException ?? e).Message + ")");
            }
        }

        // Near clip for a camera "up" units above the ground (also used by the map key's own flight on the field).
        internal static float Near(float near, float up) { return Mathf.Max(near, Mathf.Min(0.1f * (up - 20f), 500f)); }

        private static void FindSea()
        {
            foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                Transform p = r.transform.parent;
                if (p == null || !p.name.StartsWith("world") || !r.name.ToLowerInvariant().StartsWith("sea")) continue;
                float y = Mathf.Min(r.bounds.max.y + 0.8f, height - 0.5f);
                if (Mathf.Abs(y - underY) > 0.01f)
                    MelonLogger.Msg(string.Format(CultureInfo.InvariantCulture, "field fill: sea at height {0:0.0}..{1:0.0}, land picture at {2:0.0}, patches at {3:0.0}", r.bounds.min.y, r.bounds.max.y, y, height + extra + 0.5f));
                underY = y;
                return;
            }
        }

        private static void Read()
        {
            read = true;
            string dir = Path.Combine(Path.Combine(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "UserData"), "DualScreenBridge"), "fieldfill");
            string list = Path.Combine(dir, "fieldfill.txt");
            if (!File.Exists(list)) return;
            CultureInfo c = CultureInfo.InvariantCulture;
            foreach (string line in File.ReadAllLines(list))
            {
                string[] p = line.Trim().Split(' ');
                if (p[0] == "height" && p.Length > 1) height = float.Parse(p[1], c);
                else if (p[0] == "border" && p.Length > 2) { border = float.Parse(p[1], c); size = float.Parse(p[2], c); }
                else if ((p[0] == "under" || p[0] == "patch") && p.Length > 5)
                {
                    var t = new Tile { File = Path.Combine(dir, p[1]), X0 = float.Parse(p[2], c), Z0 = float.Parse(p[3], c), X1 = float.Parse(p[4], c), Z1 = float.Parse(p[5], c), Under = p[0] == "under" };
                    if (File.Exists(t.File)) tiles.Add(t);
                }
            }
            MelonLogger.Msg("field fill: " + tiles.Count + " tiles, ground height " + height.ToString("0.0", c));
        }

        private static void LoadOne()
        {
            if (mat == null)
            {
                Shader sh = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent");
                if (sh == null) { failed = true; MelonLogger.Msg("field fill: no shader to draw with"); return; }
                mat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
                MelonLogger.Msg("field fill: drawn with " + sh.name);
            }
            if (root == null)
            {
                root = new GameObject("MapHaacksFieldFill");
                UnityEngine.Object.DontDestroyOnLoad(root);
                root.SetActive(false);
                under = new GameObject("MapHaacksFillUnder");
                under.transform.SetParent(root.transform, false);
                patch = new GameObject("MapHaacksFillPatch");
                patch.transform.SetParent(root.transform, false);
            }
            Tile t = tiles[next++];
            // Loading into a DXT texture keeps it compressed: a quarter of the video memory.
            bool dxt = SystemInfo.SupportsTextureFormat(TextureFormat.DXT5);
            var tex = new Texture2D(4, 4, dxt ? TextureFormat.DXT5 : TextureFormat.RGBA32, true) { hideFlags = HideFlags.HideAndDontSave };
            if (!ImageConversion.LoadImage(tex, File.ReadAllBytes(t.File), true)) { MelonLogger.Msg("field fill: can't read " + Path.GetFileName(t.File)); return; }
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            textures.Add(tex);

            float u0 = border / size, u1 = 1f - u0;
            var mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            // picture top left, top right, bottom right, bottom left
            mesh.vertices = new[] { new Vector3(t.X0, 0, t.Z0), new Vector3(t.X1, 0, t.Z0), new Vector3(t.X1, 0, t.Z1), new Vector3(t.X0, 0, t.Z1) };
            mesh.uv = new[] { new Vector2(u0, u1), new Vector2(u1, u1), new Vector2(u1, u0), new Vector2(u0, u0) };
            mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateBounds();
            var go = new GameObject("MapHaacksFill" + next);
            go.transform.SetParent((t.Under ? under : patch).transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.sortingOrder = t.Under ? 0 : 1;   // patches after the land picture
            var block = new MaterialPropertyBlock();
            block.SetTexture("_MainTex", tex);
            r.SetPropertyBlock(block);
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            if (next == tiles.Count) MelonLogger.Msg("field fill: all " + textures.Count + " tiles ready (" + tex.width + "x" + tex.height + " " + tex.format + ")");
        }

        // After everything else in the field. The fill writes no depth, so whatever is drawn later (the sea under it) would paint over it.
        private static void SetQueue()
        {
            queueSet = true;
            int top = 3000, pieces = 0;
            string name = "";
            foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (r == null || !r.enabled || r is ParticleSystemRenderer || r.gameObject.layer == 5 || r.gameObject.layer >= 30) continue;
                if (r.name.StartsWith("MapHaacks") || r.name.StartsWith("_UIDrawCall")) continue;
                foreach (Material m in r.sharedMaterials)
                    if (m != null) { pieces++; if (m.renderQueue > top) { top = m.renderQueue; name = r.name; } }
            }
            if (mat.renderQueue == top + 1) return;
            mat.renderQueue = top + 1;
            MelonLogger.Msg("field fill: drawn at queue " + (top + 1) + " (after " + pieces + " materials" + (name.Length > 0 ? ", last is " + name : "") + ")");
        }

        // Only with MapCamera installed: Ctrl+G fill on/off, Ctrl+T / Ctrl+B up / down 0.5 m (Shift 5 m).
        private static void Keys()
        {
            if (!Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl)) return;
            if (Input.GetKeyDown(KeyCode.G)) { hiddenByKey = !hiddenByKey; MelonLogger.Msg("field fill: " + (hiddenByKey ? "off" : "on")); }
            float d = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) ? 5f : 0.5f;
            float move = Input.GetKeyDown(KeyCode.T) ? d : Input.GetKeyDown(KeyCode.B) ? -d : 0f;
            if (move == 0f) return;
            extra += move;
            MelonLogger.Msg("field fill: height " + (height + extra).ToString("0.0", CultureInfo.InvariantCulture));
        }
    }
}
