// The characters' light and shadows in our own pictures of the game. Map Haacks 0.36.0. Design: cloudhaacker; code: Claude (AI).
//
// He saw the hero's light change as soon as our camera took over. The game sets every character's tint to white while it updates and gives
// it the place's light only afterwards; our picture is drawn in between, so the characters were in it without their light. And Masterpiece
// Reborn hangs the characters' shadows on the game's cameras, so ours had none.
using System;
using System.Collections.Generic;
using System.Reflection;
using MelonLoader;
using UnityEngine;
using UnityEngine.Rendering;

namespace DualScreenBridge
{
    internal static class CharaLight
    {
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private static Type chara;
        private static FieldInfo light, ambient, env, off;
        private static PropertyInfo models;
        private static bool tried, said;
        private static float listed = -10f;
        private static UnityEngine.Object[] all = new UnityEngine.Object[0];
        private static readonly List<Material> lit = new List<Material>();
        private static readonly HashSet<int> seen = new HashSet<int>();

        private static bool Find()
        {
            if (tried) return models != null;
            tried = true;
            chara = GameApi.Find("UnityCharacter");
            if (chara == null) return false;
            light = chara.GetField("unityLightColor", Any);
            if (light == null) return false;
            ambient = light.FieldType.GetField("ambient", Any); env = light.FieldType.GetField("env_col", Any); off = light.FieldType.GetField("loff_col", Any);
            if (ambient != null && env != null && off != null) models = chara.GetProperty("modelRenderers", Any);
            return models != null;
        }

        // Just before our picture: what is white now gets the light it will have in the game's own picture of this moment.
        internal static void On()
        {
            lit.Clear();
            try
            {
                if (!Find()) return;
                if (Time.unscaledTime - listed > 1f) { listed = Time.unscaledTime; all = UnityEngine.Object.FindObjectsOfType(chara); }
                seen.Clear();
                foreach (UnityEngine.Object o in all)
                {
                    if (o == null) continue;
                    var rs = models.GetValue(o, null) as Renderer[];
                    if (rs == null) continue;
                    object l = light.GetValue(o);
                    foreach (Renderer r in rs)
                    {
                        if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                        foreach (Material m in r.sharedMaterials)
                        {
                            if (m == null || !m.HasProperty("_TintColor") || !seen.Add(m.GetInstanceID()) || m.GetColor("_TintColor") != Color.white) continue;
                            // The game's own rule (UnityCharacter.LateUpdate).
                            string n = m.name;
                            Color c = (Color)(n.IndexOf("__c0", StringComparison.Ordinal) >= 0 ? off : n.IndexOf("__t", StringComparison.Ordinal) >= 0 ? ambient : env).GetValue(l);
                            if (c.r + c.g + c.b < 0.01f) continue;      // no light known yet
                            m.SetColor("_TintColor", c);
                            lit.Add(m);
                        }
                    }
                }
                if (!said && lit.Count > 0) { said = true; MelonLogger.Msg("map key: the characters' light: " + lit.Count + " materials lit in our picture"); }
            }
            catch (Exception e) { if (!said) { said = true; MelonLogger.Msg("map key: the characters' light: " + (e.InnerException ?? e).Message); } models = null; }
        }

        internal static void Off()
        {
            foreach (Material m in lit) if (m != null) m.SetColor("_TintColor", Color.white);
            lit.Clear();
        }

        internal static void Shadows(Camera from, Camera to)
        {
            try
            {
                to.RemoveAllCommandBuffers();
                foreach (CameraEvent e in new[] { CameraEvent.AfterForwardOpaque, CameraEvent.BeforeForwardAlpha, CameraEvent.AfterForwardAlpha, CameraEvent.BeforeImageEffects, CameraEvent.AfterSkybox, CameraEvent.BeforeSkybox, CameraEvent.AfterEverything })
                    foreach (CommandBuffer b in from.GetCommandBuffers(e))
                        if (b.name != null && b.name.ToLowerInvariant().Contains("shadow")) to.AddCommandBuffer(e, b);
            }
            catch (Exception e) { MelonLogger.Msg("map key: no character shadows in our picture: " + e.Message); }
        }
    }
}
