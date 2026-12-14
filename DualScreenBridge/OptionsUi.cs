using System;
using System.Collections;
using System.Reflection;
using UnityEngine;

namespace DualScreenBridge
{
    // The Masterpiece Reborn toolkit pieces the options page borrows (input reader, click tracker, drawing skin, Misc
    // menu list), so it looks and behaves like the toolkit's own pages. They are "internal", so they are looked up by
    // name once and called through reflection (the Save Manager's ToolkitUi, trimmed).
    internal static class OptionsUi
    {
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        public static bool Ready;
        private static Type navType, clicksType, skinType;
        private static MethodInfo navRead, navReset, clicksAdd, clicksTake, skinDraw;
        private static FieldInfo optionsField, optionMethod;
        private static ConstructorInfo optionCtor;

        public static bool Init(out string problem)
        {
            problem = null;
            try
            {
                navType = Need("DQ8MR.Mods.Toolkit.NavInput");
                clicksType = Need("DQ8MR.Mods.Toolkit.Clicks");
                skinType = Need("DQ8MR.Mods.Toolkit.OverlaySkin");
                Type misc = Need("DQ8MR.Mods.Toolkit.MiscScreen");
                Type option = Need("DQ8MR.Mods.Toolkit.MiscScreen+Option");
                navRead = Method(navType, "Read", 4);
                navReset = Method(navType, "Reset", 0);
                clicksAdd = Method(clicksType, "Add", 2);
                clicksTake = Method(clicksType, "Take", 0);
                skinDraw = skinType.GetMethod("Draw", All, null, new[] { typeof(Rect), typeof(Texture2D) }, null);
                if (skinDraw == null) throw new Exception("OverlaySkin.Draw missing");
                optionsField = misc.GetField("_options", All);
                optionMethod = option.GetField("Method", All);
                foreach (ConstructorInfo c in option.GetConstructors(All))
                {
                    if (c.GetParameters().Length == 3) optionCtor = c;
                }
                Ready = true;
            }
            catch (Exception e)
            {
                problem = e.Message;
            }
            return Ready;
        }

        private static Type Need(string name)
        {
            Type t = GameApi.Find(name);
            if (t == null) throw new Exception(name + " missing");
            return t;
        }

        private static MethodInfo Method(Type t, string name, int args)
        {
            foreach (MethodInfo m in t.GetMethods(All))
            {
                if (m.Name == name && m.GetParameters().Length == args) return m;
            }
            throw new Exception(t.Name + "." + name + " missing");
        }

        public static object NewNav() { return Activator.CreateInstance(navType, true); }
        public static object NewClicks() { return Activator.CreateInstance(clicksType, true); }

        public static void ReadNav(object nav, out int dx, out int dy, out bool confirm, out bool cancel)
        {
            object[] args = { 0, 0, false, false };
            navRead.Invoke(nav, args);
            dx = (int)args[0];
            dy = (int)args[1];
            confirm = (bool)args[2];
            cancel = (bool)args[3];
        }

        public static void ResetNav(object nav) { navReset.Invoke(nav, null); }
        public static void AddClick(object clicks, Rect r, int id) { clicksAdd.Invoke(clicks, new object[] { r, id }); }
        public static int TakeClick(object clicks) { return (int)clicksTake.Invoke(clicks, null); }
        public static void DrawTexture(object skin, Rect r, Texture2D t) { if (t != null) skinDraw.Invoke(skin, new object[] { r, t }); }
        public static Texture2D Texture(object skin, string name) { return (Texture2D)skinType.GetField(name, All).GetValue(skin); }
        public static GUIStyle Style(object skin, string name) { return (GUIStyle)skinType.GetField(name, All).GetValue(skin); }

        // Puts a row into the Misc menu just before "Quit to Title" (only used when Mod Haacks isn't installed).
        public static void AddMiscRow(object miscScreen, string label, object screen)
        {
            if (optionsField == null || optionMethod == null || optionCtor == null) throw new Exception("MiscScreen options missing");
            IList options = (IList)optionsField.GetValue(miscScreen);
            int at = options.Count;
            for (int i = 0; i < options.Count; i++)
            {
                if ((string)optionMethod.GetValue(options[i]) == "PressReturnToTitle") { at = i; break; }
            }
            options.Insert(at, optionCtor.Invoke(new object[] { label, null, screen }));
        }
    }

    // Joins the Mod Haacks "Mods" screen when Mod Haacks is installed (its docs/joining-the-mods-screen.md, API version 1).
    // Found by name, so Map Haacks never needs Mod Haacks: without it, the page gets a Misc menu row instead.
    internal static class ModHaacksLink
    {
        public static Type Api()
        {
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t;
                try { t = asm.GetType("ModHaacks.ModsMenu"); }
                catch (Exception) { continue; }
                if (t != null) return t;
            }
            return null;
        }

        public static bool Register(string owner, string label, object screen)
        {
            Type api = Api();
            if (api == null) return false;
            try
            {
                MethodInfo m = api.GetMethod("Register", BindingFlags.Public | BindingFlags.Static, null,
                    new[] { typeof(string), typeof(string), typeof(object) }, null);
                return m != null && (bool)m.Invoke(null, new object[] { owner, label, screen });
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
