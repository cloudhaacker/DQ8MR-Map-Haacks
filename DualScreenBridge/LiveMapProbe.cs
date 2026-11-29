using System;
using System.IO;
using System.Reflection;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    // Live map, step 1: can the field map's artwork be taken out of the game cleanly? Once per game run, the 42 terrain
    // tiles of the area map are copied from their own textures (not from a camera picture) into one image, saved as
    // MelonLoader/LiveMap/area-map.jpg. Nothing is sent to the app yet.
    internal static class LiveMapProbe
    {
        // Proved 2026-11-28 (42/42 tiles, clean seams); off because encoding the 7168x6144 sheet stalls the game ~1.4 s.
        public const bool Enabled = false;
        private static bool done;

        public static void Run(GameObject all)
        {
            if (done || all == null) return;
            done = true;
            try
            {
                Texture2D sheet = null;
                int tileW = 0, tileH = 0, copied = 0;
                for (int row = 0; row < 6; row++)
                {
                    for (int col = 0; col < 7; col++)
                    {
                        string name = string.Format("Sprite ({0}{1:D2})", (char)(97 + row), col);
                        Transform tile = all.transform.Find(name);
                        if (tile == null) continue;
                        Texture tex; Rect uv; string kind;
                        if (!Source(tile, out tex, out uv, out kind))
                        {
                            if (copied == 0 && row == 0 && col == 0) LogComponents(tile);
                            continue;
                        }
                        if (sheet == null)
                        {
                            tileW = Mathf.Max(1, Mathf.RoundToInt(uv.width * tex.width));
                            tileH = Mathf.Max(1, Mathf.RoundToInt(uv.height * tex.height));
                            sheet = new Texture2D(tileW * 7, tileH * 6, TextureFormat.RGB24, false);
                            MelonLogger.Msg(string.Format("live map probe: tiles are {0} '{1}' {2}x{3}, uv {4:0.###},{5:0.###} {6:0.###}x{7:0.###}, readable {8}",
                                kind, tex.name, tex.width, tex.height, uv.x, uv.y, uv.width, uv.height, IsReadable(tex)));
                        }
                        RenderTexture rt = RenderTexture.GetTemporary(tileW, tileH, 0, RenderTextureFormat.ARGB32);
                        RenderTexture previous = RenderTexture.active;
                        try
                        {
                            Graphics.Blit(tex, rt, new Vector2(uv.width, uv.height), new Vector2(uv.x, uv.y));
                            RenderTexture.active = rt;
                            sheet.ReadPixels(new Rect(0, 0, tileW, tileH), col * tileW, (5 - row) * tileH);
                            copied++;
                        }
                        finally
                        {
                            RenderTexture.active = previous;
                            RenderTexture.ReleaseTemporary(rt);
                        }
                    }
                }
                if (sheet == null) { MelonLogger.Warning("live map probe: no tile texture found"); return; }
                sheet.Apply();
                string dir = Path.Combine(Path.Combine(MelonUtils.GameDirectory, "MelonLoader"), "LiveMap");
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, "area-map.jpg");
                byte[] jpg = ImageConversion.EncodeToJPG(sheet, 92);
                File.WriteAllBytes(file, jpg);
                MelonLogger.Msg(string.Format("live map probe: {0} of 42 tiles copied into a {1}x{2} picture, saved {3} ({4} KB)",
                    copied, sheet.width, sheet.height, file, jpg.Length / 1024));
                UnityEngine.Object.Destroy(sheet);
            }
            catch (Exception e)
            {
                MelonLogger.Warning("live map probe failed: " + (e.InnerException ?? e));
            }
        }

        // The tile's picture and the part of it the tile shows (0..1 texture coordinates), for NGUI's UITexture, UI2DSprite or UISprite.
        internal static bool Source(Transform tile, out Texture tex, out Rect uv, out string kind)
        {
            tex = null; uv = new Rect(0, 0, 1, 1); kind = null;
            foreach (Component c in tile.GetComponents<Component>())
            {
                if (c == null) continue;
                Type t = c.GetType();
                kind = c.GetType().Name;
                while (t.BaseType != null && t.Name != "UI2DSprite" && t.Name != "UISprite" && t.Name != "UITexture") t = t.BaseType;
                if (t.Name == "UI2DSprite")
                {
                    Sprite s = Get(c, "sprite2D") as Sprite;
                    if (s == null || s.texture == null) continue;
                    tex = s.texture;
                    Rect r = s.textureRect;
                    uv = new Rect(r.x / tex.width, r.y / tex.height, r.width / tex.width, r.height / tex.height);
                    return true;
                }
                if (t.Name == "UISprite")
                {
                    // Old NGUI (as itemicon.GetItemIconTexXYWH reads it): UIAtlas.Sprite.outer, in pixels from the top unless the atlas uses TexCoords.
                    object atlas = Get(c, "atlas");
                    object sprite = Get(c, "sprite");
                    tex = atlas != null ? Get(atlas, "texture") as Texture : null;
                    if (tex == null || sprite == null) continue;
                    Rect o = (Rect)Get(sprite, "outer");
                    object coords = Get(atlas, "coordinates");
                    if (coords != null && coords.ToString() == "TexCoords") uv = o;
                    else uv = new Rect(o.xMin / tex.width, 1f - o.yMax / tex.height, o.width / tex.width, o.height / tex.height);
                    kind += " (atlas " + coords + ")";
                    return true;
                }
                if (t.Name == "UITexture")
                {
                    tex = Get(c, "mainTexture") as Texture;
                    object r = Get(c, "uvRect");
                    if (tex == null) continue;
                    if (r is Rect) uv = (Rect)r;
                    return true;
                }
            }
            return false;
        }

        private static void LogComponents(Transform tile)
        {
            string list = "";
            foreach (Component c in tile.GetComponents<Component>()) list += (c == null ? "null" : c.GetType().Name) + " ";
            MelonLogger.Warning("live map probe: tile a00 has no picture this probe understands; components: " + list);
        }

        private static bool IsReadable(Texture tex)
        {
            Texture2D t2 = tex as Texture2D;
            if (t2 == null) return false;
            try { t2.GetPixel(0, 0); return true; } catch { return false; }
        }

        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        private static object Get(object o, string name)
        {
            for (Type t = o.GetType(); t != null; t = t.BaseType)
            {
                PropertyInfo p = t.GetProperty(name, Any | BindingFlags.DeclaredOnly);
                if (p != null && p.GetIndexParameters().Length == 0) return p.GetValue(o, null);
                FieldInfo f = t.GetField(name, Any | BindingFlags.DeclaredOnly);
                if (f != null) return f.GetValue(o);
            }
            return null;
        }

        private static object Call(object o, string name)
        {
            MethodInfo m = o.GetType().GetMethod(name, Any, null, Type.EmptyTypes, null);
            return m != null ? m.Invoke(o, null) : null;
        }
    }
}
