// The hero looking at his map, held there: the first piece of cloudhaacker's third way to open the map. Map Haacks 0.19.0.
// Design: cloudhaacker; code: Claude (AI).
//
// The same way in as the photo scene (HeroLook), but it stops over the map: his hands stay in the picture with the ground under them, and
// nothing turns white. For now it is a try-out and the place to set his hands: only with MapCamera installed, Ctrl+F2 opens and closes it.
// The keys change HandPose, which the photo scene uses too.
using System;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    internal static class HeroMap
    {
        private enum Part { Off, In, Stay, Out }
        private static Part part;
        private static float since, from;                   // from: how far the way in had come when it turned back
        private static RenderTexture page;
        private static bool failed;

        internal static bool On { get { return part != Part.Off; } }

        private static readonly KeyCode[] more = { KeyCode.UpArrow, KeyCode.RightArrow, KeyCode.W, KeyCode.E, KeyCode.T, KeyCode.Y, KeyCode.X };
        private static readonly KeyCode[] less = { KeyCode.DownArrow, KeyCode.LeftArrow, KeyCode.S, KeyCode.Q, KeyCode.G, KeyCode.H, KeyCode.Z };
        private static readonly string[] keys = { "Up / Down", "Right / Left", "W / S", "E / Q", "T / G", "Y / H", "X / Z" };
        private static readonly float[] pace = { 0.02f, 0.03f, 0.03f, 30f, 30f, 30f, 0.15f };      // a second, while the key is down
        private static readonly float[] least = { -0.12f, 0.15f, -0.15f, -180f, -90f, -90f, 0.4f }, most = { 0.12f, 0.36f, 0.2f, 180f, 90f, 90f, 1.2f };

        internal static void Tick()
        {
            if (failed) return;
            try
            {
                bool key = MapKey.DevTools && Input.GetKeyDown(KeyCode.F2) && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl));
                if (part == Part.Off)
                {
                    if (key && MapKey.CanOpen()) Begin();
                    return;
                }
                float t = Time.unscaledTime - since, k;
                // A story scene, a fight or another place: give everything back at once.
                if (GameApi.HeroTransform() == null || GameApi.InBattle()) { End(); return; }
                if (part == Part.In && t >= HeroLook.There) { part = Part.Stay; since = Time.unscaledTime; t = 0f; }
                if (part != Part.Out && (key || Input.GetKeyDown(KeyCode.Escape)))
                {
                    from = part == Part.In ? t : HeroLook.There;
                    HandPose.Save();
                    part = Part.Out; since = Time.unscaledTime; t = 0f;
                }
                if (part == Part.Out)
                {
                    k = from - t * HeroLook.There / 2.4f;
                    if (k <= 0f) { End(); return; }
                }
                else k = part == Part.In ? t : HeroLook.There;
                if (part == Part.Stay) Tune();
                HeroLook.HoldStill();
                HeroLook.Show(k, page, Where());
            }
            catch (Exception e)
            {
                failed = true;
                MelonLogger.Msg("hero's map: the view is switched off: " + (e.InnerException ?? e).Message);
                End();
            }
        }

        private static void Begin()
        {
            // The painted map of where he is, as last photographed; a 4:3 piece out of its middle, the shape of the map in the photo scene.
            PlaceMemory.Picture pic = PlaceMemory.LoadNow(MapGeo.PictureKeyNow());
            page = new RenderTexture(1440, 1080, 0, RenderTextureFormat.ARGB32) { hideFlags = HideFlags.HideAndDontSave };
            page.Create();
            RenderTexture was = RenderTexture.active;
            RenderTexture.active = page;
            GL.Clear(false, true, new Color(0.87f, 0.77f, 0.56f, 1f));
            RenderTexture.active = was;
            if (pic != null && pic.Tex != null)
            {
                float shape = pic.Tex.width / (float)pic.Tex.height * 3f / 4f, x = shape > 1f ? 1f / shape : 1f, y = shape > 1f ? 1f : shape;
                Graphics.Blit(pic.Tex, page, new Vector2(x, y), new Vector2((1f - x) / 2f, (1f - y) / 2f));
                RenderTexture.active = was;
            }
            else MelonLogger.Msg("hero's map: no painted map kept for this place yet (open the map once here); a bare sheet for now");
            FieldKeep.BlockFights();
            FieldKeep.NoFights = true;
            KeyHold.Set(true);
            FieldScene.Hud(false);
            HeroLook.Begin();
            part = Part.In;
            since = Time.unscaledTime;
        }

        private static void End()
        {
            part = Part.Off;
            HeroLook.Done();
            KeyHold.Set(false);
            FieldScene.Hud(true);
            if (page != null) { page.Release(); UnityEngine.Object.Destroy(page); }
            page = null;
        }

        // Where the map lies on the screen.
        private static Rect Where()
        {
            float h = Screen.height * HandPose.V[6], w = h * 4f / 3f;
            return new Rect((Screen.width - w) / 2f, (Screen.height - h) / 2f, w, h);
        }

        private static void Tune()
        {
            if (Input.GetKeyDown(KeyCode.Alpha0)) HandPose.Reset();
            float[] v = HandPose.V;
            for (int i = 0; i < v.Length; i++)
            {
                float d = (Input.GetKey(more[i]) ? 1f : 0f) - (Input.GetKey(less[i]) ? 1f : 0f);
                if (d != 0f) v[i] = Mathf.Clamp(v[i] + d * pace[i] * Time.unscaledDeltaTime, least[i], most[i]);
            }
        }

        internal static void OnGUI()
        {
            if (part != Part.Stay || Event.current.type != EventType.Repaint) return;
            var style = new GUIStyle(GUI.skin.label) { fontSize = Mathf.Max(11, Screen.height / 60), alignment = TextAnchor.UpperLeft, wordWrap = false };
            style.normal.textColor = Color.white;
            string s = "HERO'S MAP   Ctrl+F2 or Esc: close and keep   0: standard\n";
            for (int i = 0; i < keys.Length; i++)
                s += "\n" + keys[i] + ":  " + HandPose.Names[i] + "  " + (i >= 3 && i <= 5 ? HandPose.V[i].ToString("0") + " degrees" : i == 6 ? (HandPose.V[i] * 100f).ToString("0") + "%" : (HandPose.V[i] * 100f).ToString("0.0") + " cm");
            Vector2 size = style.CalcSize(new GUIContent(s));
            Color old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.6f);
            GUI.DrawTexture(new Rect(8, 8, size.x + 20, size.y + 14), Texture2D.whiteTexture);
            GUI.color = old;
            GUI.Label(new Rect(18, 14, size.x + 4, size.y + 4), s, style);
        }
    }
}
