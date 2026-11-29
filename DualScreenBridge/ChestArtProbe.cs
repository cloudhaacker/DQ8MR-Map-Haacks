using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    // One-off search for chest art the live map could use: sprite names in every loaded NGUI atlas, and loaded texture names,
    // that look like a treasure chest. Logs only; runs once per place it is asked from.
    internal static class ChestArtProbe
    {
        private static readonly HashSet<string> done = new HashSet<string>();
        private static readonly Regex Chest = new Regex("box|chest|takara|treasure|hako|tbox|kiste|coffre", RegexOptions.IgnoreCase);

        public static void Run(string where)
        {
            if (!done.Add(where)) return;
            try
            {
                Type atlasType = GameApi.Find("UIAtlas");
                int atlases = 0, sprites = 0;
                var names = new List<string>();
                if (atlasType != null)
                {
                    foreach (UnityEngine.Object o in Resources.FindObjectsOfTypeAll(atlasType))
                    {
                        atlases++;
                        IList list = GameApi.GetField(o, atlasType, "sprites") as IList;
                        if (list == null) continue;
                        var hits = new List<string>();
                        foreach (object s in list)
                        {
                            sprites++;
                            string n = GameApi.GetField(s, null, "name") as string;
                            if (n != null && Chest.IsMatch(n)) hits.Add(n);
                        }
                        names.Add(o.name + " (" + list.Count + ")");
                        if (hits.Count > 0) MelonLogger.Msg("chest art: atlas " + o.name + ": " + string.Join(", ", hits.ToArray()));
                    }
                }
                MelonLogger.Msg("chest art (" + where + "): " + atlases + " atlases, " + sprites + " sprites: " + string.Join(", ", names.ToArray()));
                var textures = new List<string>();
                foreach (Texture2D t in Resources.FindObjectsOfTypeAll<Texture2D>())
                    if (t != null && Chest.IsMatch(t.name)) textures.Add(t.name + " " + t.width + "x" + t.height);
                if (textures.Count > 0) MelonLogger.Msg("chest art: textures " + string.Join(", ", textures.ToArray()));
            }
            catch (Exception e)
            {
                MelonLogger.Warning("chest art search failed: " + e.Message);
            }
        }
    }
}
