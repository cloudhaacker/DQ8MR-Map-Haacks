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
            private static readonly List<Piece> townPieces = new List<Piece>();
            private static readonly List<KeyValuePair<Renderer, Material[]>> natives = new List<KeyValuePair<Renderer, Material[]>>();
            private static readonly Dictionary<int, float> builtSince = new Dictionary<int, float>();
            private static GameObject townRoot;
            private static Transform gatesNode;
            private static List<Renderer> townTodo;
            private static string townCode = "", townWait = "";
            private static int townMap = int.MinValue, townNext, fieldFlights, fieldFrames, landOn;
            private static float townAt, nativeAt, builtAt, fieldSum;
            private static bool townDone, onField, fieldOff, firstFill;
            private static float plainSum;
            private static int plainFrames;
            // Splashes and sparkles are many little frames that a script shows one at a time.
            private static readonly System.Text.RegularExpressions.Regex townEffects = new System.Text.RegularExpressions.Regex("^p_mizu|^p_purple");

            internal static bool ShowsTown(int map) { return onField && map == townMap; }
            internal static bool LandOnField { get { return onField && landOn > 0; } }

            // ---- in the town ----

            private static void CollectTown(int here)
            {
                string detail, code = Code(here);
                Gates fit;
                if (townDone && townCode == code && !townRaw || !gateFit.TryGetValue(code ?? "", out fit) || MapKey.Busy || shown) return;
                float now = Time.unscaledTime;
                if (townTodo != null) { CopyTown(fit); return; }
                if (now < townAt) return;
                townAt = now + 1f;
                if (GameApi.InBattle() || !GameApi.PlayerFree(out detail) || !OutdoorTown()) return;
                Transform from = TownMap(code);
                if (from == null) { if (townWait != code) { townWait = code; Say("the town's own file isn't ready yet"); } return; }
                List<Renderer> todo = Pick(from);
                if (todo == null || todo.Count == 0) return;
                if (!patched) Patch();
                if (!Hold(from)) throw new Exception("the town's file can't be kept open");
                StartTown(code, here, from, todo, fit);
            }

            private static void StartTown(string code, int map, Transform from, List<Renderer> todo, Gates fit)
            {
                Ready();
                ClearTown();
                townRoot = new GameObject("MapHaacksKeptTown");
                UnityEngine.Object.DontDestroyOnLoad(townRoot);
                townRoot.SetActive(false);
                townTodo = todo; townNext = 0; townCode = code; townMap = map;
                townTodo.RemoveAll(r => { for (Transform t = r.transform; t != null && t != from; t = t.parent) if (townEffects.IsMatch(t.name)) return true; return false; });
                // The same places as in the town's flight (Join): one for the town, one for each half of a gate, one for each bridge.
                Node("town", Vector3.zero, Vector3.zero, 0f, 1f);
                foreach (Half h in fit.Halves) { Node(h.Name, h.From, h.To, h.Turn, 0.985f); Node(h.Bridge, h.From, h.To, h.Turn, 1f); }
                gatesNode = new GameObject("MapHaacksGates").transform;
                gatesNode.SetParent(townRoot.transform, false);
            }

            private static void Node(string name, Vector3 from, Vector3 to, float turned, float size)
            {
                Transform n = new GameObject("MapHaacksNode " + name).transform;
                n.SetParent(townRoot.transform, false);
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

            private static void CopyTown(Gates fit)
            {
                for (int done = 0; done < 30 && townNext < townTodo.Count; townNext++)
                {
                    Renderer r = townTodo[townNext];
                    if (r == null) { Say("he left before the town was copied; next time"); ClearTown(); return; }
                    string node = "town";
                    foreach (Half h in fit.Halves)
                        if (r.name == h.Bridge) node = h.Bridge; else if (r.transform.parent != null && r.transform.parent.name == h.Name) node = h.Name;
                    Piece q = Clone(r, townRoot.transform.Find("MapHaacksNode " + node), "town " + node);
                    done++;
                    if (q == null) continue;
                    q.Go.name = "MapHaacksTown_" + r.name;              // not looked at for the castle's clouds or the light
                    if (NoGround(fit, r.name, q.Mats) > 0) q.Go.GetComponent<MeshRenderer>().sharedMaterials = q.Mats;
                    townPieces.Add(q);
                }
                if (townNext < townTodo.Count) return;
                townTodo = null; townDone = true;
                Say(townCode + " kept for the field: " + townPieces.Count + " pieces; Unity's memory " + Memory() + " MB");
                FieldPhoto.Say("Kept town: the real town will stand on the field's live map", 4f);
            }

            private static void ClearTown()
            {
                OffField();
                if (townRoot != null) UnityEngine.Object.Destroy(townRoot);
                townRoot = null; gatesNode = null; townTodo = null; townDone = townRaw = false; townCode = ""; townMap = int.MinValue;
                townPieces.Clear();
            }

            // ---- on the field ----

            // Every frame on the field.
            private static void Field()
            {
                if (Input.GetKeyDown(KeyCode.F1) && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) && !MapKey.Busy)
                {
                    fieldOff = !fieldOff;
                    FieldPhoto.Say("Kept town and land on the field's live map: " + (fieldOff ? "off" : "on") + (townDone ? "" : "\nVisit the town first") + "  (Ctrl+F1)", 5f);
                }
                bool want = !fieldOff && townDone && townRoot != null && MapKey.Busy && MapKey.FlyCamera != null && !FieldPhoto.UsingLand;
                if (!want)
                {
                    OffField();
                    // For comparison: the same flight without the kept town.
                    if (MapKey.Busy && MapKey.FlyCamera != null) { plainSum += Time.unscaledDeltaTime; plainFrames++; }
                    else if (plainFrames > 0) { if (plainFrames > 60) Say(string.Format(CultureInfo.InvariantCulture, "a flight over the field without it: {0:0.0} ms a frame", plainSum * 1000f / plainFrames)); plainSum = 0f; plainFrames = 0; }
                    return;
                }
                float now = Time.unscaledTime;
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
                Place p;
                Gates fit;
                if (!exact.TryGetValue(townCode, out p) || !gateFit.TryGetValue(townCode, out fit)) return false;
                int gates = 0;
                foreach (Piece q in pieces) if (q.Town == townCode) gates++;
                if (gates == 0) return false;                           // the blocks round the town aren't kept: its gates would be half open
                var watch = System.Diagnostics.Stopwatch.StartNew();
                Home();
                setFor = OnTheField;
                // The way back of Lay(land): the town stands as much above the land as the land lies below it in the town's flight.
                Quaternion turn = Quaternion.Euler(0f, p.R, 0f);
                townRoot.transform.localScale = Vector3.one * p.S;
                townRoot.transform.rotation = Quaternion.Inverse(turn);
                townRoot.transform.position = new Vector3(p.Tx, p.Ty + Lower * p.S, p.Tz);
                LayGates(gatesNode, p, fit);
                foreach (Piece q in pieces)
                {
                    int n;
                    if (q.Town == townCode) { Put(q.Go, gatesNode, wallParts.TryGetValue(q.Name, out n) ? GateParts(q.Mats, n) : q.Mats, q.Glued); q.Go.SetActive(true); }
                    else { if (q.Name == FieldBridges) Put(q.Go, group[0], NoBridges(q.Mats), q.Glued); q.Go.SetActive(false); }
                }
                builtSince.Clear(); landOn = 0; firstFill = true;
                Tint();
                root.SetActive(true);
                townRoot.SetActive(true);
                if (fieldFlights < 8) Say(string.Format(CultureInfo.InvariantCulture, "{0} set down on the field: {1} pieces, {2} pieces of its gates, {3} ms", townCode, townPieces.Count, gates, watch.ElapsedMilliseconds));
                return true;
            }

            // The field's own small town and its bridges. Looked for again every second: the game may load that block during the flight.
            private static void HideNatives()
            {
                int found = 0;
                foreach (MeshRenderer r in UnityEngine.Object.FindObjectsOfType<MeshRenderer>())
                {
                    if (r.name.StartsWith("MapHaacks")) continue;
                    bool bridges = r.name == FieldBridges, town = false;
                    if (!bridges && r.name.StartsWith("f01" + townCode)) for (Transform t = r.transform; t != null && !town; t = t.parent) { var m = townModel.Match(t.name); town = m.Success && m.Groups[1].Value == townCode; }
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
                if (found > 0 && fieldFlights <= 8) Say("the field's own model of the town hidden: " + found + " pieces");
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
                    if (q.Town == townCode) continue;
                    bool show = q.Cord != Sea && !gone.Contains(q.Cord);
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
                if (townRoot != null) townRoot.SetActive(false);
                if (root != null) root.SetActive(false);
                Home();
                if (fieldFlights <= 12) Say(string.Format(CultureInfo.InvariantCulture, "that flight over the field: {0:0.0} ms a frame", fieldSum * 1000f / Mathf.Max(1, fieldFrames)));
            }
        }
    }
}
