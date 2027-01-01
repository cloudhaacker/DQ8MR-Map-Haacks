// The real town on the field's live map. Map Haacks 0.25.0. Idea: cloudhaacker; code: Claude (AI).
//
// KeptLand.cs the other way round: while he is in the town its file is kept open and plain copies are made of its pieces (models only).
// On the field's flight they stand in the town's exact place, in step with the land just as in the town's own flight: the field's gates
// closed by the town's halves, one bridge per gate, the town's own lawn left out. The field's own small model of the town gives way, and
// so does the photo that used to lie there (it stays for towns not visited yet). The kept land shows wherever the game has none loaded.
//
// Only with MapCamera installed for now, and only for towns whose gates have been measured (gateFit).
using System;
using System.Collections.Generic;
using System.Globalization;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    internal static partial class TownOnField
    {
        internal static partial class Kept
        {
            private sealed class KeptPlace
            {
                public string Code; public Gates Fit; public GameObject Root; public Transform Gates; public bool Done, Raw, On;
                public readonly List<Piece> Pieces = new List<Piece>(); public List<Renderer> Todo; public int Next;
            }
            private static readonly Dictionary<string, KeptPlace> towns = new Dictionary<string, KeptPlace>();
            private static KeptPlace copying;
            private static HashSet<string> been;
            private static readonly List<KeyValuePair<Renderer, Material[]>> natives = new List<KeyValuePair<Renderer, Material[]>>();
            private static readonly Dictionary<int, float> builtSince = new Dictionary<int, float>();
            private static string townWait = "";
            private static int fieldFlights, fieldFrames, landOn, plainFrames;
            private static float townAt, nativeAt, builtAt, fieldSum, plainSum;
            private static bool onField, fieldOff, firstFill;
            // Splashes and sparkles are many little frames that a script shows one at a time.
            private static readonly System.Text.RegularExpressions.Regex townEffects = new System.Text.RegularExpressions.Regex("^p_mizu|^p_purple");

            internal static bool ShowsTown(int map) { if (onField) foreach (KeptPlace t in towns.Values) if (t.On && t.Fit.Map == map) return true; return false; }
            // The real town stands there by itself or will in a moment: no photo of it is needed.
            internal static bool Stands(int map) { string c = Code(map); return !failed && !selfOff && MapKey.DevTools && mode == 2 && !string.IsNullOrEmpty(c) && gateFit.ContainsKey(c); }
            internal static bool Coming(int map)
            {
                if (failed || selfOff || fieldOff || !MapKey.DevTools) return false;
                foreach (var kv in gateFit) if (kv.Value.Map == map) return Been(kv.Key);
                return false;
            }
            // ---- for the chests on the live map (LiveChests) ----
            // Under which name the chests of this map are written down: a continent's, or a town's whose place on it is known.
            internal static string PlaceName(int map, bool town, bool field)
            {
                if (field) return GameApi.MapNo() == MapGeo.FieldMap ? Continent() : null;
                if (!town || !OutdoorTown()) return null;
                string c = Code(map);
                return string.IsNullOrEmpty(c) || c.Contains(" ") ? null : c;
            }

            // The continent he walks on, from the game itself: the kept land's name can be the last one's for a while.
            private static string continent;
            private static float continentAt;
            private static string Continent()
            {
                if (continent != null && Time.unscaledTime < continentAt) return continent;
                continentAt = Time.unscaledTime + 3f;
                Transform area = World();
                Component c = area != null ? area.GetComponent("UnityWorldArea") : null;
                return continent = c != null ? Convert.ToString(c.GetType().GetProperty("mapName").GetValue(c, null)) : null;
            }

            // The blocks of the continent he is on; empty while the game doesn't say.
            private static readonly List<int> blocks = new List<int>();
            private static float blocksAt;
            internal static List<int> Blocks()
            {
                if (Time.unscaledTime < blocksAt) return blocks;
                blocksAt = Time.unscaledTime + 3f;
                blocks.Clear();
                try { if (GameApi.MapNo() == MapGeo.FieldMap) blocks.AddRange(FieldBlocks.All()); } catch (Exception) { }
                return blocks;
            }

            // ---- how much of the land is there (0.32.0), for the scene with his hands and the line on the live map ----
            private static float countAt;
            private static int have, total;
            internal static bool Arriving(out int there, out int of)
            {
                if (Time.unscaledTime >= countAt)
                {
                    countAt = Time.unscaledTime + 0.25f;
                    have = total = 0;
                    try
                    {
                        if (GameApi.MapNo() == MapGeo.FieldMap)
                        {
                            Transform t;
                            if (FieldBlocks.On) foreach (int c in Blocks()) { total++; if (kept.Contains(c) && !fieldOff && towns.Count > 0 || FieldBlocks.Built(c, out t)) have++; }
                        }
                        else if (!failed && MapKey.DevTools && mode == 2 && (Whole || names.Count > 0 && !selfOff)) { total = all.Count; have = Mathf.Min(kept.Count, total); }
                    }
                    catch (Exception) { total = 0; }
                }
                there = have; of = total;
                return total > 0 && have < total;
            }
            // Enough of it to look at: in a town what lies round it, on the field (the game loads that itself) half.
            internal static bool Waiting
            {
                get { int h, n; return Arriving(out h, out n) && h < (GameApi.MapNo() == MapGeo.FieldMap ? n / 2 : Mathf.Min(16, n)); }
            }

            // Where a place's own metres lie in the view that is open now. False: that place isn't in this view.
            internal static bool PlaceOf(string place, out Matrix4x4 to)
            {
                to = Matrix4x4.identity;
                int here = GameApi.MapNo();
                bool field = here == MapGeo.FieldMap;
                string code = field ? null : Code(here);
                if (place == (field ? Continent() : code)) return true;
                if (root == null || !(field ? onField : ShowsAll)) return false;
                if (!field && place == worldName) { to = group[0].localToWorldMatrix; return true; }
                KeptPlace t;
                if (!towns.TryGetValue(place, out t) || !t.On) return false;
                to = t.Root.transform.localToWorldMatrix;
                return true;
            }

            internal static bool LandOnField { get { return onField && landOn > 0; } }

            // ---- in the town ----

            private static string BeenFile { get { return System.IO.Path.Combine(System.IO.Path.GetDirectoryName(FieldPhoto.Dir), "towns_seen.txt"); } }
            private static bool Been(string code)
            {
                if (been == null)
                {
                    been = new HashSet<string> { "m01" };
                    if (System.IO.File.Exists(BeenFile)) foreach (string line in System.IO.File.ReadAllLines(BeenFile)) if (line.Trim().Length > 0) been.Add(line.Trim());
                }
                return been.Contains(code);
            }

            private static void CollectTown(int here)
            {
                string detail, code = Code(here);
                KeptPlace old;
                if (string.IsNullOrEmpty(code) || !gateFit.ContainsKey(code) || MapKey.Busy || shown) return;
                if (copying != null && step == Step.Idle) { if (copying.Code == code) CopyTown(); else ClearTown(copying.Code); return; }
                if (copying != null) return;
                if (step != Step.Idle && sceneCord == Town) return;
                if (towns.TryGetValue(code, out old) && old.Done && !old.Raw) return;
                float now = Time.unscaledTime;
                if (now < townAt) return;
                townAt = now + 1f;
                if (GameApi.InBattle() || !GameApi.PlayerFree(out detail) || !OutdoorTown()) return;
                Transform from = TownMap(code);
                if (from == null) { if (townWait != code) { townWait = code; Say("the town's own file isn't ready yet"); } return; }
                List<Renderer> todo = Pick(from);
                if (todo == null || todo.Count == 0) return;
                if (!patched) Patch();
                if (!Hold(from)) throw new Exception("the town's file can't be kept open");
                StartTown(code, from, todo);
                if (!Been(code)) { been.Add(code); System.IO.File.WriteAllLines(BeenFile, new List<string>(been).ToArray()); }
            }

            private static void StartTown(string code, Transform from, List<Renderer> todo)
            {
                Ready();
                ClearTown(code);
                var t = new KeptPlace { Code = code, Fit = gateFit[code], Todo = todo };
                t.Root = new GameObject("MapHaacksKeptTown " + code);
                t.Root.transform.SetParent(group[0], false);        // in the field's coordinates, wherever the land is laid
                t.Root.SetActive(false);
                todo.RemoveAll(r => Within(r.transform, townEffects) || Within(r.transform, t.Fit.Hide));
                // The same places as in the town's flight (Join): one for the town, one for each half of a gate, one for each bridge.
                Node(t, "town", Vector3.zero, Vector3.zero, 0f, 1f);
                foreach (Half h in t.Fit.Halves) { Node(t, h.Name, h.From, h.To, h.Turn, 0.985f); Node(t, h.Bridge, h.From, h.To, h.Turn, 1f); }
                foreach (Lift l in t.Fit.Lifts) if (t.Root.transform.Find("MapHaacksNode " + LiftName(l.Up)) == null) Node(t, LiftName(l.Up), Vector3.zero, Vector3.up * l.Up, 0f, 1f);
                t.Gates = new GameObject("MapHaacksGates").transform;
                t.Gates.SetParent(t.Root.transform, false);
                towns[code] = copying = t;
            }

            private static string LiftName(float up) { return "up" + Mathf.RoundToInt(up * 100f); }

            private static void Node(KeptPlace town, string name, Vector3 from, Vector3 to, float turned, float size)
            {
                Transform n = new GameObject("MapHaacksNode " + name).transform;
                n.SetParent(town.Root.transform, false);
                Quaternion turn = Quaternion.Euler(0f, turned, 0f);
                Vector3 s = new Vector3(size, 1f, size);
                n.localScale = s; n.localRotation = turn; n.localPosition = to - turn * Vector3.Scale(s, from);
            }

            private static Transform TownMap(string code)
            {
                Type t = GameApi.Find("UnityMap");
                if (t == null) return null;
                foreach (UnityEngine.Object o in UnityEngine.Object.FindObjectsOfType(t))
                {
                    string kind = Convert.ToString(t.GetProperty("mapType").GetValue(o, null)), name = Convert.ToString(t.GetProperty("mapName").GetValue(o, null));
                    if (kind == "Main" && !string.IsNullOrEmpty(name) && System.IO.Path.GetFileName(name) == code) return ((Component)o).transform;
                }
                return null;
            }

            private static void CopyTown()
            {
                KeptPlace t = copying;
                for (int done = 0; done < 30 && t.Next < t.Todo.Count; t.Next++)
                {
                    Renderer r = t.Todo[t.Next];
                    if (r == null) { Say("he left before the town was copied; next time"); ClearTown(t.Code); return; }
                    string node = "town";
                    foreach (Half h in t.Fit.Halves)
                        if (r.name == h.Bridge) node = h.Bridge; else if (r.transform.parent != null && r.transform.parent.name == h.Name) node = h.Name;
                    float up = Up(t.Fit, r);
                    if (up > 0f) node = LiftName(up);
                    Piece q = Clone(r, t.Root.transform.Find("MapHaacksNode " + node), t.Code + " " + node);
                    done++;
                    if (q == null) continue;
                    q.Go.name = "MapHaacksTown_" + r.name;              // not looked at for the castle's clouds or the light
                    if (NoGround(t.Fit, r.name, q.Mats) > 0) q.Go.GetComponent<MeshRenderer>().sharedMaterials = q.Mats;
                    t.Pieces.Add(q);
                }
                if (t.Next < t.Todo.Count) return;
                t.Todo = null; t.Done = true; copying = null; relay = true;
                Say(t.Code + " kept for the field: " + t.Pieces.Count + " pieces; Unity's memory " + Memory() + " MB");
                FieldPhoto.Say("Kept town: the real town will stand on the field's live map", 4f);
            }

            private static void ClearTown(string code)
            {
                KeptPlace t;
                if (!towns.TryGetValue(code, out t)) return;
                OffField();
                if (t.On) { Home(); relay = true; }                // pieces of the field's gates hang on it
                if (t.Root != null) UnityEngine.Object.Destroy(t.Root);
                towns.Remove(code);
                if (copying == t) copying = null;
            }

            private static void ClearTowns() { foreach (string code in new List<string>(towns.Keys)) ClearTown(code); }

            // ---- on the field ----

            // Every frame on the field.
            private static void Field()
            {
                if (Input.GetKeyDown(KeyCode.F1) && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) && !MapKey.Busy)
                {
                    fieldOff = !fieldOff;
                    FieldPhoto.Say("Kept town and land on the field's live map: " + (fieldOff ? "off" : "on") + (towns.Count > 0 ? "" : "\nVisit a town first") + "  (Ctrl+F1)", 5f);
                }
                if (copying != null && step == Step.Idle) ClearTown(copying.Code);          // he left the town before it was all copied
                bool want = !fieldOff && towns.Count > 0 && MapKey.Busy && MapKey.FlyCamera != null && !FieldPhoto.UsingLand;
                if (!want)
                {
                    OffField();
                    // For comparison: the same flight without the kept town.
                    if (MapKey.Busy && MapKey.FlyCamera != null) { plainSum += Time.unscaledDeltaTime; plainFrames++; }
                    else if (plainFrames > 0) { if (plainFrames > 60) Say(string.Format(CultureInfo.InvariantCulture, "a flight over the field without it: {0:0.0} ms a frame", plainSum * 1000f / plainFrames)); plainSum = 0f; plainFrames = 0; }
                    return;
                }
                float now = Time.unscaledTime;
                if (onField && relay) OffField();                   // a town has arrived: all set down once more, in the same frame
                relay = false;
                if (!onField)
                {
                    if (job != null || !SetOnField()) return;
                    onField = true; fieldSum = 0f; fieldFrames = 0; fieldFlights++; nativeAt = builtAt = 0f;
                }
                if (now >= nativeAt) { HideNatives(); nativeAt = now + (natives.Count > 0 ? 4f : 1f); }
                if (now >= builtAt) { FillLand(now); builtAt = now + (landOn > 0 ? 0.3f : 4f); }
                fieldSum += Time.unscaledDeltaTime; fieldFrames++;
            }

            private static bool SetOnField()
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                int any = 0;
                foreach (KeptPlace t in towns.Values) if (CanStand(t)) any++;
                if (any == 0) return false;
                Home();
                setFor = OnTheField;
                group[2].localPosition = new Vector3(0f, -BackDown, 0f);
                string said0 = "";
                foreach (KeptPlace t in towns.Values) if (CanStand(t)) { Stand(t); said0 += " " + t.Code + " (" + t.Pieces.Count + " pieces)"; }
                foreach (Piece q in pieces) if (!ByTown(q)) q.Go.SetActive(false);
                builtSince.Clear(); landOn = 0; firstFill = true;
                Tint();
                root.SetActive(true);
                if (fieldFlights < 8) Say("set down on the field:" + said0 + ", " + watch.ElapsedMilliseconds + " ms");
                return true;
            }

            // Without the blocks round the town its gates would be half open, or there would be a hole round it.
            private static bool CanStand(KeptPlace t)
            {
                if (!t.Done || t.Root == null || !exact.ContainsKey(t.Code)) return false;
                int gates = 0, back = 0;
                foreach (Piece q in pieces) { if (q.Town == t.Code) gates++; if (Array.IndexOf(t.Fit.Back, q.Name) >= 0) back++; }
                return (t.Fit.Halves.Length == 0 || gates > 0) && back >= t.Fit.Back.Length;
            }

            // The way back of Lay(land): the town stands as much above the land as the land lies below it in the town's own flight.
            private static void Stand(KeptPlace t)
            {
                Place p = exact[t.Code];
                t.Root.transform.localScale = Vector3.one * p.S;
                t.Root.transform.localRotation = Quaternion.Inverse(Quaternion.Euler(0f, p.R, 0f));
                t.Root.transform.localPosition = new Vector3(p.Tx, p.Ty + t.Fit.Under * p.S, p.Tz);
                LayGates(t.Gates, p, t.Fit);
                t.Root.SetActive(true);
                t.On = true;
            }

            // True: a town that stands there decides about this piece of the field: its gates, its small model, the land under it.
            private static bool ByTown(Piece q)
            {
                foreach (KeptPlace t in towns.Values)
                {
                    if (!t.On) continue;
                    if (q.Town.Length > 0 && q.Town == t.Code)
                    {
                        int n;
                        bool gates = t.Fit.Halves.Length > 0;
                        if (gates) Put(q.Go, t.Gates, wallParts.TryGetValue(q.Name, out n) ? GateParts(q.Mats, n) : q.Mats, q.Glued);
                        q.Go.SetActive(gates);
                        return true;
                    }
                    if (t.Fit.Halves.Length > 0 && q.Name == FieldBridges) Put(q.Go, group[0], NoBridges(q.Mats), q.Glued);
                    if (Array.IndexOf(t.Fit.Back, q.Name) >= 0) { PutBack(q); q.Go.SetActive(true); return true; }
                }
                return false;
            }

            private static KeptPlace OnWith(string code) { KeptPlace t; return towns.TryGetValue(code, out t) && t.On ? t : null; }
            private static bool BackOn(string name) { if (backs.Contains(name)) foreach (KeptPlace t in towns.Values) if (t.On && Array.IndexOf(t.Fit.Back, name) >= 0) return true; return false; }

            // The field's own small town and its bridges. Looked for again every second: the game may load that block during the flight.
            private static void HideNatives()
            {
                int found = 0;
                foreach (MeshRenderer r in UnityEngine.Object.FindObjectsOfType<MeshRenderer>())
                {
                    if (r.name.StartsWith("MapHaacks")) continue;
                    bool bridges = r.name == FieldBridges && OnWith("m01") != null, town = !bridges && BackOn(r.name);
                    for (Transform t = r.transform; t != null && !town && !bridges; t = t.parent)
                    {
                        var m = townModel.Match(t.name);
                        if (!m.Success) continue;
                        // Farebury's smoke and fire are the field's; a town's turning sails would stand beside the real ones.
                        town = OnWith(m.Groups[1].Value) != null && !Within(r.transform, effects);
                        break;
                    }
                    if (!bridges && !town) continue;
                    Material[] own = r.sharedMaterials;
                    bool busy = false;
                    foreach (Material m in own) if (m != null && (m.name == "MapHaacksNothing" || m.shader != null && m.shader.name.EndsWith("_trans"))) busy = true;      // done already, or still fading in
                    if (busy) continue;
                    natives.Add(new KeyValuePair<Renderer, Material[]>(r, own));
                    var none = new Material[own.Length];
                    for (int i = 0; i < none.Length; i++) none[i] = Nothing();
                    r.sharedMaterials = bridges ? NoBridges(own) : none;
                    found++;
                }
                if (found > 0 && fieldFlights <= 8) Say("the field's own models of the towns hidden: " + found + " pieces");
            }

            // The kept land where the game has none. A block that has just been loaded fades in first.
            private static void FillLand(float now)
            {
                var gone = new HashSet<int>();
                foreach (int cord in kept)
                {
                    Transform from;
                    if (!FieldBlocks.Built(cord, out from)) { builtSince.Remove(cord); continue; }
                    float since;
                    if (!builtSince.TryGetValue(cord, out since)) builtSince[cord] = since = firstFill ? now - 10f : now;
                    if (now - since > 2.5f) gone.Add(cord);
                }
                landOn = 0;
                foreach (Piece q in pieces)
                {
                    if (BackOn(q.Name)) continue;
                    KeptPlace its = q.Town.Length > 0 ? OnWith(q.Town) : null;
                    if (its != null && its.Fit.Halves.Length > 0) continue;
                    bool show = q.Cord != Sea && !gone.Contains(q.Cord) && its == null;
                    if (show) landOn++;
                    if (q.Go.activeSelf != show) q.Go.SetActive(show);
                }
                if (firstFill && fieldFlights <= 8) Say("kept land where the game has none: " + landOn + " pieces; " + gone.Count + " blocks are the game's own");
                firstFill = false;
            }

            internal static void OffField()
            {
                if (!onField) return;
                onField = false; landOn = 0;
                foreach (var kv in natives)
                {
                    if (kv.Key == null) continue;
                    bool ours = false;
                    foreach (Material m in kv.Key.sharedMaterials) if (m != null && m.name == "MapHaacksNothing") ours = true;
                    if (ours) kv.Key.sharedMaterials = kv.Value;            // else the game has changed it meanwhile
                }
                natives.Clear();
                foreach (KeptPlace t in towns.Values) { t.On = false; if (t.Root != null) t.Root.SetActive(false); }
                if (root != null) root.SetActive(false);
                Home();
                if (fieldFlights <= 12) Say(string.Format(CultureInfo.InvariantCulture, "that flight over the field: {0:0.0} ms a frame", fieldSum * 1000f / Mathf.Max(1, fieldFrames)));
            }
        }
    }
}
