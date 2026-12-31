// The field's real land round a town. Trial, Map Haacks 0.23.0. Idea and design: cloudhaacker; code: Claude (AI).
//
// His idea: Farebury's outer walls and gates only exist on the field, so set that piece of the field down round the town. The field is
// made of blocks of 200 x 200 m, each a Unity scene in a file (asset bundle) of its own. When the hero leaves the field the game closes
// those files, and with them go the models. So while he is on the field this keeps the files of the loaded blocks open (the game finds
// them open and uses them again when he comes back) and makes plain copies of their pieces, models only: no scripts, no collision. In
// a town with a known place on the field the copies are set down round it, only during the map's flight.
//
// Only with MapCamera installed for now. Ctrl+F1 in a town: off / the town's outer walls / all the land that was kept.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    internal static partial class TownOnField
    {
        internal static class Kept
        {
            private sealed class Piece { public GameObject Go; public Bounds Box; public Mesh Mesh; public bool Tree; public string Shaders; public Mesh Cut; }
            private sealed class Job { public int Cord; public List<Renderer> Todo; public int Next, From; }

            private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
            private const float Lower = 0.15f;                  // under the town's own ground where both have some
            private static readonly List<Piece> pieces = new List<Piece>();
            private static readonly List<int> kept = new List<int>();
            private static readonly Dictionary<int, float> seen = new Dictionary<int, float>();
            private static readonly List<object> held = new List<object>();
            private static readonly Dictionary<Material, Material> copies = new Dictionary<Material, Material>();
            private static readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
            private static readonly Regex farTree = new Regex(@"^tree\w*_[1-9]\d*(-m\d*)?$", RegexOptions.IgnoreCase);
            private static GameObject root;
            private static Job job;
            private static List<int> all = new List<int>();
            private static float next, listAt, sum;
            private static int mode = 1, setFor = int.MinValue, setMode = -1, first, frames, logs, flights;
            private static bool failed, patched, shown, told;
            private static long before;

            // The land sheets give way to it.
            internal static bool ShowsAll { get { return shown && setMode == 2; } }
            internal static bool WantsAll { get { return !failed && mode == 2 && kept.Count > 0 && MapKey.DevTools; } }

            private static void Say(string s) { MelonLogger.Msg("kept land: " + s); }

            // From BridgeMod.OnUpdate, every frame.
            internal static void Tick()
            {
                if (failed || !MapKey.DevTools) return;
                try
                {
                    int here = GameApi.MapNo();
                    if (here == MapGeo.FieldMap) { Hide(); Collect(); return; }
                    Abandon(); seen.Clear();
                    Place p;
                    bool town = here > 0 && Places().TryGetValue(here, out p);
                    if (town && Input.GetKeyDown(KeyCode.F1) && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) && !MapKey.Busy)
                    {
                        mode = (mode + 1) % 3;
                        string what = mode == 0 ? "off" : mode == 1 ? "the town's outer walls" : "all the land";
                        FieldPhoto.Say("Kept land: " + what + "  (" + kept.Count + " of the field's pieces here; Ctrl+F1 changes)" + (kept.Count == 0 ? "\nWalk out to the field for a few seconds first" : ""), 6f);
                        Say("mode " + mode + ", " + what);
                    }
                    if (!town || mode == 0 || pieces.Count == 0 || !MapKey.TownFlight || MapKey.FlyCamera == null) { Hide(); return; }
                    if (!shown)
                    {
                        if (setFor != here || setMode != mode) SetDown(here);
                        root.SetActive(true);
                        shown = true; sum = 0f; frames = 0; flights++;
                    }
                    sum += Time.unscaledDeltaTime; frames++;
                }
                catch (Exception e)
                {
                    failed = true;
                    Say("switched off: " + (e.InnerException ?? e));
                    try { Drop(); } catch (Exception) { }
                }
            }

            internal static void Hide()
            {
                if (!shown) return;
                shown = false;
                if (root != null) root.SetActive(false);
                if (flights <= 12) Say(string.Format(CultureInfo.InvariantCulture, "that flight: mode {0}, {1:0.0} ms a frame", setMode, sum * 1000f / Mathf.Max(1, frames)));
            }

            // ---- on the field ----

            private static void Collect()
            {
                string detail;
                if (!FieldBlocks.On || FieldPhoto.UsingLand || MapKey.Busy || GameApi.InBattle() || !GameApi.PlayerFree(out detail)) return;
                float now = Time.unscaledTime;
                if (job != null) { Copy(); return; }
                if (now < next) return;
                next = now + 0.2f;
                if (now >= listAt)
                {
                    listAt = now + 10f;
                    all = FieldBlocks.All();
                    if (all.Count > 0 && first != 0 && all[0] != first) { Say("another continent, the old land is let go"); Drop(); }
                    if (all.Count > 0) first = all[0];
                }
                if (all.Count == 0) return;
                if (!patched) Patch();
                foreach (int cord in all)
                {
                    Transform from;
                    if (kept.Contains(cord) || !FieldBlocks.Built(cord, out from)) continue;
                    // A moment for the game to finish it: it fades new blocks in.
                    float since;
                    if (!seen.TryGetValue(cord, out since)) { seen[cord] = now; continue; }
                    if (now - since < 2.5f) continue;
                    List<Renderer> todo = Pick(from);
                    if (todo == null) { seen[cord] = now; continue; }
                    if (before == 0) before = Memory();
                    if (!Hold(from)) throw new Exception("the block's file can't be kept open");
                    job = new Job { Cord = cord, Todo = todo, From = pieces.Count };
                    return;
                }
                if (!told && kept.Count == all.Count) { told = true; Report("all of this continent kept"); }
            }

            private static long Memory() { return UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong() / (1024 * 1024); }

            private static void Report(string what)
            {
                Say(string.Format(CultureInfo.InvariantCulture, "{0}: {1} of {2} blocks, {3} pieces, {4} materials; Unity's memory {5} MB (before the first {6} MB)", what, kept.Count, all.Count, pieces.Count, copies.Count, Memory(), before));
            }

            // What a block draws, without the far versions of trees. Null while the game is still fading it in.
            private static List<Renderer> Pick(Transform from)
            {
                var skip = new List<Renderer>();
                foreach (LODGroup g in from.GetComponentsInChildren<LODGroup>(true))
                {
                    LOD[] l = g.GetLODs();
                    for (int i = 1; i < l.Length; i++)
                        foreach (Renderer r in l[i].renderers) if (r != null && Array.IndexOf(l[0].renderers, r) < 0) skip.Add(r);
                }
                var list = new List<Renderer>();
                foreach (MeshRenderer r in from.GetComponentsInChildren<MeshRenderer>(true))
                {
                    MeshFilter f = r.GetComponent<MeshFilter>();
                    if (f == null || f.sharedMesh == null || r.name.StartsWith("MapHaacks") || farTree.IsMatch(r.name) || skip.Contains(r)) continue;
                    bool on = true;
                    for (Transform t = r.transform; t != null && t != from; t = t.parent) if (!t.gameObject.activeSelf) { on = false; break; }
                    if (!on) continue;
                    foreach (Material m in r.sharedMaterials) if (m != null && m.shader != null && m.shader.name.EndsWith("_trans")) return null;
                    list.Add(r);
                }
                return list;
            }

            // He left the field in the middle of a block: what was copied of it goes, or it would be there twice next time.
            private static void Abandon()
            {
                if (job == null) return;
                for (int i = job.From; i < pieces.Count; i++) if (pieces[i].Go != null) UnityEngine.Object.Destroy(pieces[i].Go);
                pieces.RemoveRange(job.From, pieces.Count - job.From);
                job = null;
            }

            private static void Copy()
            {
                if (root == null)
                {
                    root = new GameObject("MapHaacksKeptLand");
                    UnityEngine.Object.DontDestroyOnLoad(root);
                    root.SetActive(false);
                }
                if (setFor != int.MinValue) Home();
                for (int done = 0; done < 30 && job.Next < job.Todo.Count; job.Next++)
                {
                    Renderer r = job.Todo[job.Next];
                    MeshFilter f = r != null ? r.GetComponent<MeshFilter>() : null;
                    if (f == null || f.sharedMesh == null) continue;
                    done++;
                    if (r.isPartOfStaticBatch) { if (logs++ < 5) Say("glued together with others, left out: " + r.name); continue; }
                    var go = new GameObject("MapHaacks_" + r.name) { layer = r.gameObject.layer };
                    Transform t = go.transform;
                    t.SetParent(root.transform, false);
                    t.localPosition = r.transform.position; t.localRotation = r.transform.rotation; t.localScale = r.transform.lossyScale;
                    go.AddComponent<MeshFilter>().sharedMesh = f.sharedMesh;
                    MeshRenderer own = go.AddComponent<MeshRenderer>();
                    Material[] mats = r.sharedMaterials;
                    string shaders = "";
                    for (int i = 0; i < mats.Length; i++)
                    {
                        if (mats[i] == null) continue;
                        Material c;
                        if (!copies.TryGetValue(mats[i], out c) || c == null) copies[mats[i]] = c = new Material(mats[i]) { hideFlags = HideFlags.HideAndDontSave };
                        if (c.shader != null) shaders += (shaders.Length > 0 ? ", " : "") + c.shader.name;
                        mats[i] = c;
                    }
                    own.sharedMaterials = mats;
                    own.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    own.receiveShadows = r.receiveShadows;
                    own.sortingOrder = r.sortingOrder;
                    r.GetPropertyBlock(block);
                    if (!block.isEmpty) own.SetPropertyBlock(block);
                    pieces.Add(new Piece { Go = go, Box = r.bounds, Mesh = f.sharedMesh, Tree = shaders.IndexOf("Tree/", StringComparison.OrdinalIgnoreCase) >= 0, Shaders = shaders });
                }
                if (job.Next < job.Todo.Count) return;
                kept.Add(job.Cord);
                job = null;
                setFor = int.MinValue; setMode = -1;
                if (kept.Count == 9) { Report("nine blocks kept"); FieldPhoto.Say("Kept land: 9 pieces of the field kept, enough for the town's walls", 4f); }
                else if (kept.Count == all.Count) FieldPhoto.Say("Kept land: all " + all.Count + " pieces of this continent kept", 4f);
            }

            // ---- in the town ----

            private static void Home()
            {
                root.transform.position = Vector3.zero; root.transform.rotation = Quaternion.identity; root.transform.localScale = Vector3.one;
                foreach (Piece q in pieces) if (q.Cut != null) { q.Go.GetComponent<MeshFilter>().sharedMesh = q.Mesh; UnityEngine.Object.Destroy(q.Cut); q.Cut = null; }
                setFor = int.MinValue; setMode = -1;
            }

            // Which copies show round this town, and where they go: the town's place on the field the other way round.
            private static void SetDown(int here)
            {
                Place p = Places()[here];
                Pic pic;
                if (!pics.TryGetValue(here, out pic) || pic == null) pic = Load(here);
                if (setFor != int.MinValue) Home();
                var watch = System.Diagnostics.Stopwatch.StartNew();
                int on = 0, inside = 0, walls = 0, locked = 0, cut = 0, listed = 0;
                bool list = logs < 200;
                foreach (Piece q in pieces)
                {
                    Bounds b = q.Box;
                    int hits = 0;
                    if (pic != null)
                        for (int k = 0; k < 9; k++)
                            if (InTown(pic, p, Mathf.Lerp(b.min.x, b.max.x, (k % 3) * 0.5f), Mathf.Lerp(b.min.z, b.max.z, (k / 3) * 0.5f))) hits++;
                    bool town = hits > 0 && b.size.x < 180f && b.size.z < 180f, whole = hits == 9;
                    bool show = !whole && (mode == 2 || town && !q.Tree);
                    if (whole) inside++;
                    if (town && !whole) walls++;
                    if (show && town && !q.Tree)
                    {
                        if (!q.Mesh.isReadable) locked++;
                        else if (CutTown(q, pic, p)) cut++;
                    }
                    if (list && hits > 0 && listed++ < 60)
                    {
                        logs++;
                        Say(string.Format(CultureInfo.InvariantCulture, "  {0} at {1:0},{2:0} size {3:0}x{4:0}, height {5:0.0}..{6:0.0}, in town {7}/9, {8} corners, {9}{10} [{11}]", q.Go.name.Substring(10), b.center.x, b.center.z, b.size.x, b.size.z, b.min.y, b.max.y, hits, q.Mesh.vertexCount, q.Mesh.isReadable ? "open" : "locked", show ? "" : ", not shown", q.Shaders));
                    }
                    if (q.Go.activeSelf != show) q.Go.SetActive(show);
                    if (show) on++;
                }
                // town = turned by R and shrunk by S, after taking off the offset. Farebury's gates: 0.0 in the town, 30.3 on the field.
                Quaternion turn = Quaternion.Euler(0f, p.R, 0f);
                root.transform.localScale = Vector3.one / p.S;
                root.transform.rotation = turn;
                root.transform.position = turn * new Vector3(-p.Tx / p.S, 0f, -p.Tz / p.S) + Vector3.up * (-GateHeight(here) / p.S - Lower);
                setFor = here; setMode = mode;
                Vector2 f = ToField(p, 10f, 20f);
                Vector3 back = root.transform.TransformPoint(new Vector3(f.x, GateHeight(here), f.y));
                Say(string.Format(CultureInfo.InvariantCulture, "town {0}, mode {1}: {2} of {3} pieces from {4} blocks set down in {5} ms; {6} partly over the town ({7} locked, {8} cut to outside it), {9} wholly inside left out; check 10,20 -> {10:0.0},{11:0.0}", here, mode, on, pieces.Count, kept.Count, watch.ElapsedMilliseconds, walls, locked, cut, inside, back.x, back.z));
            }

            private static float GateHeight(int here) { return 30.3f; }          // the trial is for Farebury

            // Leaves the triangles over the town's own streets and houses out. Only models the game lets us read.
            private static bool CutTown(Piece q, Pic pic, Place p)
            {
                Vector3[] v = q.Mesh.vertices;
                Matrix4x4 to = Matrix4x4.TRS(q.Go.transform.localPosition, q.Go.transform.localRotation, q.Go.transform.localScale);
                var over = new bool[v.Length];
                for (int i = 0; i < v.Length; i++) { Vector3 w = to.MultiplyPoint3x4(v[i]); over[i] = InTown(pic, p, w.x, w.z); }
                Mesh own = UnityEngine.Object.Instantiate(q.Mesh);
                own.hideFlags = HideFlags.HideAndDontSave;
                int gone = 0;
                for (int s = 0; s < q.Mesh.subMeshCount; s++)
                {
                    if (q.Mesh.GetTopology(s) != MeshTopology.Triangles) continue;
                    int[] t = q.Mesh.GetTriangles(s);
                    var stay = new List<int>(t.Length);
                    for (int i = 0; i + 2 < t.Length; i += 3)
                    {
                        if (over[t[i]] && over[t[i + 1]] && over[t[i + 2]]) { gone++; continue; }
                        stay.Add(t[i]); stay.Add(t[i + 1]); stay.Add(t[i + 2]);
                    }
                    own.SetTriangles(stay, s);
                }
                if (gone == 0) { UnityEngine.Object.Destroy(own); return false; }
                q.Cut = own;
                q.Go.GetComponent<MeshFilter>().sharedMesh = own;
                return true;
            }

            // ---- the game's files ----

            private static object Get(object o, string name)
            {
                for (Type t = o != null ? o.GetType() : null; t != null; t = t.BaseType)
                {
                    FieldInfo f = t.GetField(name, Any | BindingFlags.DeclaredOnly);
                    if (f != null) return f.GetValue(f.IsStatic ? null : o);
                }
                return null;
            }

            private static void Patch()
            {
                Type manager = GameApi.Find("AssetManager"), loader = GameApi.Find("AssetLoader");
                MethodInfo m = manager != null && loader != null ? manager.GetMethod("RemoveAsset", Any, null, new[] { loader }, null) : null;
                if (m == null || loader.GetField("groupId", Any) == null || loader.GetField("counter", Any) == null) throw new Exception("this game version handles its files differently");
                new HarmonyLib.Harmony("maphaacks.keptland").Patch(m, new HarmonyLib.HarmonyMethod(typeof(Kept).GetMethod("BeforeRemove", Any)));
                patched = true;
            }

            // The game closes a file nobody uses any more; ours stay open until Drop.
            private static bool BeforeRemove(object __0) { return !held.Contains(__0); }

            private const int OurGroup = 7300;                  // the game also closes files by group: ours are moved out of theirs
            private static readonly Dictionary<object, int> groups = new Dictionary<object, int>();

            private static bool Hold(Transform from)
            {
                object loader = Get(Get(from.GetComponent("UnityMap"), "accessor"), "loader");
                if (loader == null) return false;
                if (held.Contains(loader)) return true;
                FieldInfo group = loader.GetType().GetField("groupId", Any);
                groups[loader] = (int)group.GetValue(loader);
                group.SetValue(loader, OurGroup);
                held.Add(loader);
                return true;
            }

            private static void Drop()
            {
                shown = false; job = null; told = false;
                if (root != null) UnityEngine.Object.Destroy(root);
                root = null;
                foreach (Piece q in pieces) if (q.Cut != null) UnityEngine.Object.Destroy(q.Cut);
                foreach (Material m in copies.Values) if (m != null) UnityEngine.Object.Destroy(m);
                pieces.Clear(); copies.Clear(); kept.Clear(); seen.Clear();
                setFor = int.MinValue; setMode = -1;
                var old = new List<object>(held);
                held.Clear();
                foreach (object l in old)
                {
                    l.GetType().GetField("groupId", Any).SetValue(l, groups[l]);
                    if ((int)l.GetType().GetField("counter", Any).GetValue(l) > 0) continue;         // the game uses it now and closes it itself
                    object manager = GameApi.Invoke(null, GameApi.Find("App"), "get_assetManager");
                    if (manager != null) manager.GetType().GetMethod("RemoveAsset", Any, null, new[] { l.GetType() }, null).Invoke(manager, new[] { l });
                }
                groups.Clear();
            }
        }
    }
}
