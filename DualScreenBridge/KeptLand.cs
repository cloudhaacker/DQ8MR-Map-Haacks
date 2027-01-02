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
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    internal static partial class TownOnField
    {
        internal static partial class Kept
        {
            private sealed class Piece { public GameObject Go; public int Cord; public Bounds Box; public string Town = "", Name = ""; public bool Glued; public Material[] Mats, Hard; public List<GameObject> Layers; }
            private sealed class Job { public int Cord; public List<Renderer> Todo; public int Next, From; public bool Self; public Bounds[] Boxes; public string Name; }

            private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
            // The field's ground lies up to half a metre above the town's in its hollows (measured in the game's files), so the land goes this
            // much lower and the walls are stretched down to it. Up to 0.23.3 a second copy of the walls stood there, lower and a touch
            // smaller: from afar the two took turns, and the walls seemed to jump up and down (cloudhaacker).
            private const float Lower = 0.65f;
            private static readonly Transform[] group = new Transform[3];       // the land, the gates, the land under a town's own version of it
            private static PropertyInfo glueRoot;
            private static Material nothing;                    // for the parts of a model that are not to show
            private static readonly Regex effects = new Regex("smork|kemuri|^fire|flame|lightling|lightring", RegexOptions.IgnoreCase);
            private static readonly Regex townModel = new Regex(@"^p01_f01(m\d\d)");
            // The town's model on the field holds walls, gates, houses and roofs in one; of Farebury's nine parts the first five are the walls.
            private static readonly Dictionary<string, int> wallParts = new Dictionary<string, int> { { "f01m01_01-m0", 5 } };      // the last of them is the ring
            // 0.24.0: a gate is one model cut in two. The field has its outside, the town its inside, and each alone is open at the back. Farebury's
            // stand up to a metre apart and its south gate is turned 5 degrees more on the field (measured at the towers' tops, both halves fit
            // to a millimetre). The field's two gates are one model and move as one; the town's halves are copied and turned to meet them.
            private sealed class Half { public string Name, Bridge; public Vector3 From, To; public float Turn; }
            private sealed class Gates { public float Turn; public Vector3 Shift; public Half[] Halves = new Half[0]; public string Ground = ""; public string[] Gone = new string[0], Back = new string[0]; public Regex Hide; public float Under = Lower; public int Map; public Lift[] Lifts = new Lift[0]; }
            // 0.33.0: a layer of the town's ground that is lifted a little. Parent: only under that one (two pieces share a name).
            private sealed class Lift { public string Name, Parent; public float Up; }
            private static readonly Dictionary<string, Gates> gateFit = new Dictionary<string, Gates>
            {
                { "m01", new Gates { Map = 1, Turn = -0.542f, Shift = new Vector3(0.4354f, 0f, 0.5322f), Ground = "m01g01-m", Gone = new[] { "m1_02____n1", "m1_12____n1" }, Halves = new[] {
                    new Half { Name = "p01_m01g02-1", Bridge = "m01g10-m-1", From = new Vector3(0f, 0f, 28.276f), To = new Vector3(0.193f, 0f, 27.834f), Turn = -0.542f },
                    new Half { Name = "p01_m01g02-0", Bridge = "m01g10-m-0", From = new Vector3(38.042f, 0f, -58.865f), To = new Vector3(37.849f, 0f, -58.423f), Turn = -5.542f } } } },
                // 0.29.0: an open village, one way in, no gate cut in two. Its file brings its surroundings along: the same land as the field's
                // blocks g_24 and g_25 (same corners to a centimetre, which also gives its exact place), but with room made for the village: the
                // pond, the stream, the sunken paths. So those two stand in for the field's own, which goes 4 m down and only fills what
                // the village's version lacks at the edges. Its far mountains, its piece of f_25 and its signpost are the field's anyway.
                { "m02", new Gates { Map = 25, Under = 0.1f, Back = new[] { "g24_01-m1", "sakug24", "g25_01-m1" }, Hide = new Regex("^(null29|f_11|p01_m02g03)$"),
                    // The game's own slip: left of the gate as he comes in, the grass and the shade on it lie at exactly the same height
                    // (0.000 over 3800 square metres) and take turns as the camera moves; on the right the shade is 1 cm up. Nothing else in the
                    // town has these materials, so the layers can be moved without tearing others along.
                    Lifts = new[] {
                        new Lift { Name = "g24_jikasa", Up = 0.02f }, new Lift { Name = "g25_jikasa", Up = 0.02f },
                        new Lift { Name = "michig24", Up = 0.04f }, new Lift { Name = "michi2_4", Up = 0.04f }, new Lift { Name = "michi2_6", Up = 0.04f },
                        new Lift { Name = "g24kage", Up = 0.06f }, new Lift { Name = "g25_ji", Parent = "g25_jikasa", Up = 0.06f } } } },
            };
            private const float BackDown = 4f;
            // 0.33.0: most of it lies 7 m deeper still: 4 m down it stood up to 5.5 m above the village's own hollows.
            private const float DeepDown = 7f;
            private static Transform deep;

            // 0.34.0: left of the village its own file has no ground at all over some 90 m, so the lowered land is what shows there, and lowering
            // its grass had opened a gap. What never comes up through the village (measured, layer by layer) stands at its true height now: the
            // cliff, its rim, the river's edge. The flat sheets under the hills stay 4 m down, as up to 0.32.0. The grass on that cliff belongs to
            // the layer that does come up elsewhere, so it stays deep and a patch of our own lies there instead (Patch).
            private static readonly Regex near = new Regex(@"^f01g01_(21____n1|38____n1|37____n1__z0__t__c0)$");
            private const string Flat = "f01g01_01____n1", Cliff = "g24_01-m1";

            private static Transform LevelOf(string piece, string material)
            {
                if (piece == Cliff && near.IsMatch(material)) return group[0];
                // 0.35.0: the other cliffs too. At 4 m they came up through the village's grass in places, and next to the grass 7 m below them one
                // could look right through.
                return material == Flat ? group[2] : deep;
            }

            private static void PutBack(Piece q)
            {
                if (q.Layers == null && q.Glued)
                {
                    q.Layers = new List<GameObject>();
                    q.Hard = (Material[])q.Mats.Clone();
                    foreach (Transform level in new[] { deep, group[0] })
                    {
                        var mats = new Material[q.Mats.Length];
                        int n = 0;
                        for (int i = 0; i < mats.Length; i++)
                        {
                            Material m = q.Mats[i];
                            if (m == null || LevelOf(q.Name, Plain(m.name)) != level) { mats[i] = Nothing(); continue; }
                            // Glued pieces that share model and material are drawn in one go, at the first one's place: materials of their own.
                            string key = (level == deep ? "deep|" : "near|") + m.GetInstanceID();
                            Material c;
                            if (!copies.TryGetValue(key, out c) || c == null) copies[key] = c = new Material(m) { hideFlags = HideFlags.HideAndDontSave, renderQueue = m.renderQueue };
                            mats[i] = c; q.Hard[i] = Nothing(); n++;
                        }
                        if (n == 0) continue;
                        GameObject go = UnityEngine.Object.Instantiate(q.Go);
                        go.name = "MapHaacksLayer_" + q.Name;
                        MeshRenderer r = go.GetComponent<MeshRenderer>();
                        glueRoot.SetValue(r, level, null);
                        r.sharedMaterials = mats;
                        r.sortingOrder = q.Go.GetComponent<MeshRenderer>().sortingOrder;
                        q.Layers.Add(go);
                    }
                    foreach (GameObject go in q.Layers)
                    {
                        go.transform.SetParent(q.Go.transform, false);
                        go.transform.localPosition = Vector3.zero; go.transform.localRotation = Quaternion.identity; go.transform.localScale = Vector3.one;
                    }
                }
                if (q.Layers != null) foreach (GameObject go in q.Layers) go.SetActive(true);
                Put(q.Go, group[2], q.Hard != null ? q.Hard : q.Mats, q.Glued);
                if (q.Name == Cliff) Patch(q);
            }

            // Ground of our own where the village's has holes (patches.bin, written by tools/offline/patches.py; in the field's metres, with the
            // game's own grass and rock on it): the cliff's grass left of the village, the gaps along the fence, and a rock face under the edge where
            // the village's land runs out over the river (0.35.0, cloudhaacker). File: how many; each: material's name, how many corners and
            // indices, each corner x y z u v and its colour (3 bytes), the indices.
            // 0.36.0: with colours that run on from the ground around (tools/offline/mend2.py), and a back for the big house: its front set against
            // its back, with the house's own materials ("piece/material").
            private static List<GameObject> patches;
            private static void Patch(Piece q)
            {
                MeshRenderer like = q.Go.GetComponent<MeshRenderer>();
                if (patches == null || patches.Count > 0 && patches[0] == null)
                {
                    patches = new List<GameObject>();
                    using (var s = new System.IO.BinaryReader(System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("patches.bin")))
                        for (int left = s.ReadInt32(); left > 0; left--)
                        {
                            string rock = System.Text.Encoding.ASCII.GetString(s.ReadBytes(s.ReadByte()));
                            int n = s.ReadInt32(), m = s.ReadInt32();
                            var at = new Vector3[n]; var uv = new Vector2[n]; var tone = new Color[n]; var of = new int[m];
                            for (int i = 0; i < n; i++)
                            {
                                at[i] = new Vector3(s.ReadSingle(), s.ReadSingle(), s.ReadSingle()); uv[i] = new Vector2(s.ReadSingle(), s.ReadSingle());
                            }
                            for (int i = 0; i < n; i++) { float a = s.ReadByte() / 255f, b = s.ReadByte() / 255f, c = s.ReadByte() / 255f; tone[i] = new Color(a, b, c, 1f); }
                            for (int i = 0; i < m; i++) of[i] = s.ReadUInt16();
                            var mesh = new Mesh { name = "MapHaacksPatch", vertices = at, uv = uv, colors = tone, triangles = of };
                            mesh.RecalculateNormals(); mesh.RecalculateBounds();
                            var go = new GameObject("MapHaacksPatch " + rock);
                            go.transform.SetParent(group[0], false);
                            go.AddComponent<MeshFilter>().sharedMesh = mesh;
                            MeshRenderer r = go.AddComponent<MeshRenderer>();
                            r.shadowCastingMode = like.shadowCastingMode; r.receiveShadows = like.receiveShadows;
                            r.lightProbeUsage = like.lightProbeUsage; r.reflectionProbeUsage = like.reflectionProbeUsage;
                            r.sortingOrder = like.sortingOrder;
                            patches.Add(go);
                        }
                    Say(patches.Count + " patches of ground laid where the village's own has holes");
                }
                foreach (GameObject go in patches)
                {
                    string name = go.name.Substring(go.name.IndexOf(' ') + 1);
                    Material mat = null;
                    Material[] from = q.Mats;
                    int cut = name.IndexOf('/');
                    if (cut > 0) { from = Of(name.Substring(0, cut)); name = name.Substring(cut + 1); }
                    foreach (Material m in from) if (m != null && Plain(m.name) == name) { mat = m; break; }
                    go.layer = q.Go.layer;
                    go.GetComponent<MeshRenderer>().sharedMaterial = mat;
                    go.SetActive(mat != null);
                }
            }

            // The materials of a piece of the town itself.
            private static string ofName; private static MeshRenderer ofPiece;
            private static Material[] Of(string piece)
            {
                if (ofName != piece || ofPiece == null)
                {
                    ofName = piece; ofPiece = null;
                    foreach (MeshRenderer r in UnityEngine.Object.FindObjectsOfType<MeshRenderer>()) if (r.name == piece) { ofPiece = r; break; }
                    if (ofPiece == null) Say("no " + piece + " in the town: its patch stays out");
                }
                return ofPiece != null ? ofPiece.sharedMaterials : new Material[0];
            }

            private static void PatchesOn(bool on) { if (patches != null) foreach (GameObject go in patches) if (go != null && go.activeSelf != on && (!on || go.GetComponent<MeshRenderer>().sharedMaterial != null)) go.SetActive(on); }

            private static float Up(Gates fit, Renderer r)
            {
                if (fit != null) foreach (Lift l in fit.Lifts) if (r.name == l.Name && (l.Parent == null || r.transform.parent != null && r.transform.parent.name == l.Parent)) return l.Up;
                return 0f;
            }

            // The same in the town itself, once it is all there. Gone with the town's own models when he leaves.
            private static readonly Dictionary<float, Transform> liftRoots = new Dictionary<float, Transform>();
            private static Renderer lifted;
            private static float liftAt;
            private static void LiftTown(int here)
            {
                Gates fit;
                if (lifted != null || Time.unscaledTime < liftAt) return;
                liftAt = Time.unscaledTime + 1f;
                if (!gateFit.TryGetValue(Code(here) ?? "", out fit) || fit.Lifts.Length == 0) return;
                Ready();
                if (glueRoot == null) return;
                var found = new List<Renderer>();
                foreach (MeshRenderer r in UnityEngine.Object.FindObjectsOfType<MeshRenderer>())
                    if (r.isPartOfStaticBatch && !r.name.StartsWith("MapHaacks") && Up(fit, r) > 0f) found.Add(r);
                if (found.Count < fit.Lifts.Length) return;
                foreach (Renderer r in found)
                {
                    float up = Up(fit, r);
                    Transform t, was = glueRoot.GetValue(r, null) as Transform;
                    if (!liftRoots.TryGetValue(up, out t) || t == null)
                    {
                        liftRoots[up] = t = new GameObject("MapHaacksLift").transform;
                        UnityEngine.Object.DontDestroyOnLoad(t.gameObject);
                    }
                    if (was != null) { t.position = was.position; t.rotation = was.rotation; t.localScale = was.lossyScale; }
                    t.position = (was != null ? was.position : Vector3.zero) + Vector3.up * up;
                    glueRoot.SetValue(r, t, null);
                }
                lifted = found[0];
                Say(found.Count + " layers of the town's ground lifted 2 to 6 cm, so they don't flicker");
            }
            private static readonly HashSet<string> backs = Backs();
            private static HashSet<string> Backs() { var all = new HashSet<string>(); foreach (Gates g in gateFit.Values) foreach (string n in g.Back) all.Add(n); return all; }

            private static bool Within(Transform t, Regex names)
            {
                if (names != null) for (; t != null; t = t.parent) if (names.IsMatch(t.name)) return true;
                return false;
            }
            // 0.26.0: the town's lawn and river banks go altogether while the land is there. They reach past the walls and lay over the field's
            // paths to the bridges (cloudhaacker); the field has its own grass under all of it, the gardens inside included.
            // 0.24.1: the bridges go with the town's gates; the field's own, a few degrees off and half a metre lower, showed beside them. They
            // are two parts of a piece that also has the lamps, which stay.
            private const string FieldBridges = "d22_04-m";
            private static readonly HashSet<string> bridgeParts = new HashSet<string> { "f01m01_04____n1__s1", "f01m01_04____n1__zp1" };
            private static readonly List<GameObject> halves = new List<GameObject>();
            private static readonly List<KeyValuePair<Renderer, Material[]>> lawns = new List<KeyValuePair<Renderer, Material[]>>();
            private static readonly List<Piece> pieces = new List<Piece>();
            private static readonly List<int> kept = new List<int>();
            private static readonly Dictionary<int, float> seen = new Dictionary<int, float>();
            private static readonly List<object> held = new List<object>();
            private static readonly Dictionary<string, Material> copies = new Dictionary<string, Material>();
            private static MaterialPropertyBlock block;
            private static readonly Regex farTree = new Regex(@"^tree\w*_[1-9]\d*(-m\d*)?$", RegexOptions.IgnoreCase);
            private static GameObject root;
            private static Job job;
            private static List<int> all = new List<int>();
            private static float next, listAt, sum;
            private static int mode = 2, setFor = int.MinValue, setMode = -1, first, frames, logs, flights;
            private static bool failed, patched, shown, told, world, said, relay, lent;      // relay: a town has arrived during the flight
            private static float lendAt, tintAt, walkSum;
            private static bool outside;            // 0.32.0: laid round the town while he walks about in it
            private static int walkFrames;
            private static long before;

            // The land sheets give way to it.
            internal static bool Shown { get { return shown; } }
            internal static bool Outside { get { return outside; } }
            internal static bool ShowsAll { get { return shown && setMode == 2; } }
            internal static bool WantsAll { get { return !failed && Now == 2 && MapKey.DevTools; } }
            // All the land only when all of it is there, or there would be holes round the town.
            private static bool Whole { get { return world && all.Count > 0 && kept.Count >= all.Count; } }
            // 0.30.0: or when it is on its way by itself, the nearest first: what isn't there yet is painted meanwhile.
            private static bool Enough { get { return Whole || world && names.Count > 0 && !selfOff && kept.Count >= 9; } }
            private static int Now { get { return mode == 2 && !Enough ? 1 : mode; } }

            internal static int Mode { get { return mode; } }
            internal static void SetMode(int m) { if (m == mode) return; Hide(); mode = m; }

            private static void Say(string s) { MelonLogger.Msg("kept land: " + s); }

            // From BridgeMod.OnUpdate, every frame.
            internal static void Tick()
            {
                if (failed || !MapKey.DevTools) return;
                try
                {
                    int here = GameApi.MapNo();
                    if (here != selfHere) Leave();
                    if (here == MapGeo.FieldMap) { Hide(); Field(); Collect(); SelfLoad(here); return; }
                    OffField();
                    if (job != null && !job.Self) Abandon();
                    seen.Clear();
                    Place p;
                    bool town = here > 0 && Exact(here, out p);
                    if (town && Input.GetKeyDown(KeyCode.F1) && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) && !MapKey.Busy)
                    {
                        mode = (mode + 1) % 3;
                        string what = mode == 0 ? "off" : mode == 1 ? "the town's outer walls" : "all the land";
                        FieldPhoto.Say("Kept land: " + what + "  (" + kept.Count + " of the field's pieces here; Ctrl+F1 changes)" + (!Whole ? "\nWalk about on the field until it says that all are kept" : ""), 6f);
                        Say("mode " + mode + ", " + what);
                    }
                    if (town) { LiftTown(here); CollectTown(here); }
                    if (town || Home1(here)) SelfLoad(here);
                    bool fly = MapKey.TownFlight && MapKey.FlyCamera != null;
                    bool walk = !fly && !MapKey.Busy && mode == 2 && Enough && MapKey.townLandPref.Value && !FieldPhoto.UsingLand && GameApi.HeroTransform() != null;
                    if (!town || mode == 0 || pieces.Count == 0 || !fly && !walk) { Hide(); return; }
                    if (walk) { if (shown) Hide(); Walk(here); return; }
                    if (outside) { outside = false; Part(); }
                    if (!shown || setFor != here || setMode != Now || relay)
                    {
                        bool begins = !shown;
                        if (!begins) { FieldFill.Return(); Part(); }
                        if (setFor != here || setMode != Now || relay) SetDown(here);
                        relay = false;
                        root.SetActive(true);
                        if (begins) { shown = true; sum = 0f; frames = 0; flights++; }
                        Tint();
                        Join(here);
                        lent = false; lendAt = 0f;
                    }
                    else if (joinAgain && Time.unscaledTime >= joinAt) Join(here);
                    if (setMode == 2 && !lent && Time.unscaledTime >= lendAt)
                    {
                        lendAt = Time.unscaledTime + 0.5f;
                        lent = FieldFill.Lend(group[0].position, group[0].rotation, group[0].localScale.x);
                        if (flights < 8) Say("the field's painted gaps " + (lent ? "filled here too" : "can't be filled yet: its picture isn't all loaded"));
                    }
                    FieldFill.InTown(MapKey.FlyCamera, MapKey.FlyCamera.transform.position.y, here);
                    sum += Time.unscaledDeltaTime; frames++;
                }
                catch (Exception e)
                {
                    failed = true;
                    Say("switched off: " + (e.InnerException ?? e));
                    try { Drop(); } catch (Exception) { }
                }
            }

            // 0.32.0 (cloudhaacker: nothing stood outside the new town): the same land as in the flight, all the time. The town itself stays as the
            // game has it; only its own far mountains and the like give way, where the field has the real ones.
            private static void Walk(int here)
            {
                float now = Time.unscaledTime;
                if (!outside || setFor != here || setMode != Walking || relay)
                {
                    Part();
                    outside = true;
                    SetDown(here);
                    relay = false;
                    root.SetActive(true);
                    Tint(); tintAt = now + 15f;
                    if (layFit != null && layFit.Halves.Length == 0) Join(here);
                }
                else if (joinAgain && now >= joinAt) Join(here);
                else if (now >= tintAt) { tintAt = now + 15f; Tint(); }              // the day goes on
                if (walkFrames < 0) return;
                walkSum += Time.unscaledDeltaTime; walkFrames++;
                if (walkSum > 30f) { Say(string.Format(CultureInfo.InvariantCulture, "walking in town with the land outside: {0:0.0} ms a frame", walkSum * 1000f / walkFrames)); walkFrames = -1; }
            }
            private const int Walking = 3;

            internal static void Hide()
            {
                if (outside) { outside = false; Part(); if (root != null) root.SetActive(false); }
                if (!shown) return;
                shown = false;
                FieldFill.Return();
                Part();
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
                if (!world)
                {
                    // First of all the continent's own file and its shared one (world01, world01res): the blocks' grass, trees and shaders live
                    // there, and the sea and the far peaks. 0.23.2 let it close, and the land stood there black and grey (0.23.3).
                    Transform area = World();
                    if (area == null) { if (!said && now > 60f) { said = true; Say("waiting for the continent's own file"); } return; }
                    List<Renderer> sea = Pick(area);
                    if (sea == null || sea.Count == 0) return;
                    if (before == 0) before = Memory();
                    Component c = area.GetComponent("UnityWorldArea");
                    worldName = Convert.ToString(c.GetType().GetProperty("mapName").GetValue(c, null));
                    if (!HoldFile(Get(Get(c, "resourceAccessor"), "loader")) || !HoldFile(Get(Get(c, "accessor"), "loader"))) throw new Exception("the continent's shared file can't be kept open");
                    job = new Job { Cord = Sea, Todo = sea, From = pieces.Count };
                    return;
                }
                foreach (int cord in all)
                {
                    Transform from;
                    if (kept.Contains(cord) && verified.Contains(cord)) continue;
                    if (!FieldBlocks.Built(cord, out from)) continue;
                    string name = BlockName(from), was;
                    if (kept.Contains(cord))
                    {
                        if (!keptNames.TryGetValue(cord, out was) || was == name) { keptNames[cord] = name; verified.Add(cord); continue; }
                        Say("the story has changed " + was + " to " + name);
                        Forget(cord);
                    }
                    // A moment for the game to finish it: it fades new blocks in.
                    float since;
                    if (!seen.TryGetValue(cord, out since)) { seen[cord] = now; continue; }
                    if (now - since < 2.5f) continue;
                    List<Renderer> todo = Pick(from);
                    if (todo == null) { seen[cord] = now; continue; }
                    if (before == 0) before = Memory();
                    if (!Hold(from)) throw new Exception("the block's file can't be kept open");
                    job = new Job { Cord = cord, Todo = todo, From = pieces.Count, Name = name };
                    return;
                }
                if (!told && kept.Count == all.Count && verified.Count >= all.Count) { Report("all of this continent kept"); told = true; WriteList(); }
            }

            private static string BlockName(Transform block)
            {
                Component c = block.GetComponent("UnityMap");
                return c != null ? Path.GetFileName(Convert.ToString(c.GetType().GetProperty("mapName").GetValue(c, null))) : "";
            }

            private const int Sea = -7;
            private static Transform World()
            {
                Type t = GameApi.Find("UnityWorldArea");
                if (t == null) return null;
                foreach (UnityEngine.Object o in UnityEngine.Object.FindObjectsOfType(t))
                    if (Convert.ToString(t.GetProperty("state").GetValue(o, null)) == "Done") return ((Component)o).transform;
                return null;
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
                    for (Transform t = r.transform; t != null && t != from; t = t.parent) if (!t.gameObject.activeSelf || effects.IsMatch(t.name)) { on = false; break; }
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

            private const int OnTheField = int.MinValue + 1;        // setFor: laid out by KeptTown

            private static void Ready()
            {
                if (root == null)
                {
                    root = new GameObject("MapHaacksKeptLand");
                    UnityEngine.Object.DontDestroyOnLoad(root);
                    root.SetActive(false);
                    for (int i = 0; i < 3; i++) { group[i] = new GameObject("MapHaacksKept" + i).transform; group[i].SetParent(root.transform, false); }
                    deep = new GameObject("MapHaacksKeptDeep").transform; deep.SetParent(group[2], false); deep.localPosition = new Vector3(0f, -DeepDown, 0f);
                    glueRoot = typeof(Renderer).GetProperty("staticBatchRootTransform", Any);
                    if (glueRoot == null) Say("Unity's switch for moving glued models is missing; they are left out");
                }
            }

            private static void Copy()
            {
                Ready();
                bool flying = (shown || outside) && setFor == selfHere;          // 0.30.0: straight into the picture
                if (setFor != int.MinValue && !flying) Home();
                for (int done = 0; done < 30 && job.Next < job.Todo.Count; job.Next++)
                {
                    Piece q = Clone(job.Todo[job.Next], group[0], "");
                    if (q == null) continue;
                    done++;
                    q.Cord = job.Cord;
                    if (job.Boxes != null) q.Box = job.Boxes[job.Next];
                    pieces.Add(q);
                    if (flying) LayOne(q);
                }
                if (job.Next < job.Todo.Count) return;
                if (!flying) { setFor = int.MinValue; setMode = -1; }
                if (job.Cord == Sea) { world = true; Say("the continent's shared file, sea and far peaks kept: " + (pieces.Count - job.From) + " pieces"); job = null; return; }
                kept.Add(job.Cord);
                keptNames[job.Cord] = job.Name;
                if (!job.Self) verified.Add(job.Cord);
                bool self = job.Self;
                job = null;
                if (flying && !relay) foreach (KeptPlace t in towns.Values) if (t.Done && !t.On && t.Code != layCode && CanStand(t)) relay = true;
                if (flying && Whole) relay = true;                  // the castle's clouds are looked for again, and all of it laid down once more
                if (kept.Count == 9) { Report("nine blocks kept"); if (!self) FieldPhoto.Say("Kept land: 9 pieces of the field kept, enough for the town's walls", 4f); }
                else if (kept.Count == all.Count) FieldPhoto.Say("Kept land: all " + all.Count + " pieces of this continent kept", 4f);
            }

            // A plain copy of one piece: model and materials. set: pieces that are laid down apart from the rest need materials of their own.
            // Unity draws glued pieces of one model and one material in one go, all with the first one's root: the north bridge stood with
            // the south bridge's turn, 10 m off (0.25.0), and that is probably where the second gate tops came from.
            private static Piece Clone(Renderer r, Transform into, string set)
            {
                MeshFilter f = r != null ? r.GetComponent<MeshFilter>() : null;
                if (f == null || f.sharedMesh == null) return null;
                var q = new Piece { Box = r.bounds, Name = r.name, Glued = r.isPartOfStaticBatch };
                for (Transform t = r.transform; t != null; t = t.parent) { Match m = townModel.Match(t.name); if (m.Success) { q.Town = m.Groups[1].Value; break; } }
                if (q.Glued)
                {
                    // 0.23.1: most of a block is glued into one big model. Which part of it a piece is can't be read, but a copy of the piece
                    // itself knows it, and the whole can be moved by the root it is given (0.23.0 left these out: black round the town).
                    if (glueRoot == null) return null;
                    q.Go = UnityEngine.Object.Instantiate(r.gameObject, into, false);
                    Strip(q.Go);
                    glueRoot.SetValue(q.Go.GetComponent<MeshRenderer>(), into, null);
                }
                else
                {
                    q.Go = new GameObject();
                    q.Go.AddComponent<MeshFilter>().sharedMesh = f.sharedMesh;
                    q.Go.AddComponent<MeshRenderer>();
                    q.Go.transform.SetParent(into, false);
                    q.Go.layer = r.gameObject.layer;
                }
                q.Go.name = "MapHaacks_" + r.name;
                Transform at = q.Go.transform;
                at.localPosition = r.transform.position; at.localRotation = r.transform.rotation; at.localScale = r.transform.lossyScale;
                MeshRenderer own = q.Go.GetComponent<MeshRenderer>();
                if (q.Town.Length > 0) set = q.Town; else if (set.Length == 0 && backs.Contains(r.name)) set = "back";
                Material[] mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null) continue;
                    // The game has an own material for every piece; the same ones share a copy here, which draws faster.
                    Material c, m = mats[i];
                    int queue;
                    if (queues == null || !queues.TryGetValue(Plain(m.name), out queue)) queue = m.renderQueue;
                    string key = m.name.Replace(" (Instance)", "") + "|" + (m.shader != null ? m.shader.GetInstanceID() : 0) + "|" + (m.HasProperty("_MainTex") && m.mainTexture != null ? m.mainTexture.GetInstanceID() : 0) + "|" + queue + "|" + set;
                    if (!copies.TryGetValue(key, out c) || c == null) { copies[key] = c = new Material(m) { hideFlags = HideFlags.HideAndDontSave, renderQueue = queue }; if (shown || outside || onField) TintOne(c); }
                    mats[i] = c;
                }
                q.Mats = mats;
                own.sharedMaterials = mats;
                own.enabled = true;
                own.SetPropertyBlock(null);                 // the tint of that hour; Tint sets the town's
                own.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                own.receiveShadows = false;
                own.sortingOrder = r.sortingOrder;
                return q;
            }

            // Only the model stays: no scripts (they never ran: the copy is made switched off), no collision, no children.
            private static void Strip(GameObject go)
            {
                for (int i = go.transform.childCount - 1; i >= 0; i--) UnityEngine.Object.DestroyImmediate(go.transform.GetChild(i).gameObject);
                Component[] all = go.GetComponents<Component>();
                for (int i = all.Length - 1; i >= 0; i--)
                    if (all[i] != null && !(all[i] is Transform) && !(all[i] is MeshFilter) && !(all[i] is MeshRenderer)) UnityEngine.Object.DestroyImmediate(all[i]);
                go.SetActive(true);
            }

            // ---- in the town ----

            private static void Home()
            {
                foreach (KeptPlace t in towns.Values) { t.On = false; if (t.Root != null) t.Root.SetActive(false); }
                foreach (Transform g in group) { g.localPosition = Vector3.zero; g.localRotation = Quaternion.identity; g.localScale = Vector3.one; }
                PatchesOn(false);
                foreach (Piece q in pieces) { if (q.Layers != null) foreach (GameObject go in q.Layers) go.SetActive(false); Put(q.Go, group[0], q.Mats, q.Glued); }
                setFor = int.MinValue; setMode = -1;
            }

            // The town's halves of the gates meet the field's, and its lawn outside the walls gets the field's grass. Part puts all back.
            private static bool joinAgain;
            private static float joinAt;
            private static void Join(int here)
            {
                Gates fit;
                if (!gateFit.TryGetValue(Code(here) ?? "", out fit)) return;
                Part();
                int copied = 0, lawn = 0, hidden = 0;
                joinAt = Time.unscaledTime + 1f;
                if (block == null) block = new MaterialPropertyBlock();
                foreach (MeshRenderer r in UnityEngine.Object.FindObjectsOfType<MeshRenderer>())
                {
                    if (r == null || r.name.StartsWith("MapHaacks")) continue;                 // switched off too: TownOutside does that to the bridges
                    if (setMode >= 2 && Within(r.transform, fit.Hide))
                    {
                        Mask(r); hidden++;
                        continue;
                    }
                    Transform up = r.transform.parent;
                    foreach (Half h in fit.Halves)
                    {
                        bool bridge = r.name == h.Bridge;
                        if (up == null || up.name != h.Name && !bridge || r.isPartOfStaticBatch && glueRoot == null) continue;
                        // A touch smaller than the field's half, or their side walls lie in one plane and flicker.
                        var at = new GameObject("MapHaacksGate").transform;
                        at.SetParent(root.transform, false);
                        Quaternion turn = Quaternion.Euler(0f, h.Turn, 0f);
                        Vector3 size = bridge ? Vector3.one : new Vector3(0.985f, 1f, 0.985f);
                        GameObject go = UnityEngine.Object.Instantiate(r.gameObject, at, false);
                        halves.Add(at.gameObject);
                        Strip(go);
                        go.name = "MapHaacks_gate";
                        go.transform.localPosition = r.transform.position; go.transform.localRotation = r.transform.rotation; go.transform.localScale = r.transform.lossyScale;
                        MeshRenderer own = go.GetComponent<MeshRenderer>();
                        if (r.isPartOfStaticBatch) glueRoot.SetValue(own, at, null);
                        own.sharedMaterials = r.sharedMaterials;
                        r.GetPropertyBlock(block);
                        own.SetPropertyBlock(block.isEmpty ? null : block);
                        own.enabled = true;
                        at.localScale = size; at.localRotation = turn; at.localPosition = h.To - turn * Vector3.Scale(size, h.From);
                        // The town's own gets a see-through material. Switched off (0.24.0) it came back, most likely by the game's own check of
                        // what is in view, and the two took turns: his flickering gates.
                        Mask(r); copied++;
                        break;
                    }
                    if (setMode != 2 || r.name != fit.Ground) continue;
                    Material[] before = r.sharedMaterials, mats = (Material[])before.Clone();
                    int n = NoGround(fit, r.name, mats);
                    if (n == 0) continue;
                    lawn += n;
                    lawns.Add(new KeyValuePair<Renderer, Material[]>(r, before));
                    r.sharedMaterials = mats;
                }
                joinAgain = setMode >= 2 && fit.Hide != null && hidden == 0;          // 0.32.0: he came back and they weren't loaded yet
                if (flights < 8 && !joinAgain) Say(copied + " pieces of the town's gates and bridges turned to meet the field's (" + fit.Halves.Length * 4 + " expected); " + lawn + " parts of its own lawn and banks and " + hidden + " pieces of its own far surroundings left out");
            }

            private static void Mask(Renderer r)
            {
                Material[] own = r.sharedMaterials;
                lawns.Add(new KeyValuePair<Renderer, Material[]>(r, own));
                var none = new Material[own.Length];
                for (int i = 0; i < none.Length; i++) none[i] = Nothing();
                r.sharedMaterials = none;
            }

            private static void Part()
            {
                foreach (GameObject g in halves) if (g != null) UnityEngine.Object.Destroy(g);
                halves.Clear();
                foreach (var kv in lawns) if (kv.Key != null) kv.Key.sharedMaterials = kv.Value;
                lawns.Clear();
            }

            // 0.25.0: only the gates of the field's town model. The ring of walls (the fifth part) had a copy of its own since 0.23.4; in the game
            // that copy never drew the walls but the gates' wooden tops a second time, 1.4 m too high (his screenshots, matched offline; why is
            // not known). The town's own walls are whole from outside.
            private static Material[] GateParts(Material[] own, int walls)
            {
                var gates = new Material[Mathf.Min(walls - 1, own.Length)];
                Array.Copy(own, gates, gates.Length);
                return gates;
            }

            private static Material[] NoBridges(Material[] own)
            {
                var rest = (Material[])own.Clone();
                for (int i = 0; i < rest.Length; i++) if (rest[i] != null && bridgeParts.Contains(Plain(rest[i].name))) rest[i] = Nothing();
                return rest;
            }

            private static int NoGround(Gates fit, string piece, Material[] mats)
            {
                int n = 0;
                if (piece == fit.Ground) for (int i = 0; i < mats.Length; i++) if (mats[i] != null && Array.IndexOf(fit.Gone, Plain(mats[i].name)) >= 0) { mats[i] = Nothing(); n++; }
                return n;
            }

            private static Material Nothing()
            {
                if (nothing == null) nothing = new Material(Shader.Find("Sprites/Default")) { name = "MapHaacksNothing", hideFlags = HideFlags.HideAndDontSave, color = new Color(0f, 0f, 0f, 0f), renderQueue = 4990 };
                return nothing;
            }

            private static string Plain(string material) { return material.Replace(" (Instance)", ""); }

            // Where a kept piece stood on the field (CastleMist).
            internal static bool FieldBox(Renderer r, out Bounds box)
            {
                foreach (Piece q in pieces) if (q.Go != null && q.Go == r.gameObject) { box = q.Box; return true; }
                box = new Bounds();
                return false;
            }

            private static void Put(GameObject go, Transform into, Material[] mats, bool glued)
            {
                if (go.transform.parent != into) go.transform.SetParent(into, false);
                MeshRenderer r = go.GetComponent<MeshRenderer>();
                if (glued) glueRoot.SetValue(r, into, null);
                r.sharedMaterials = mats;
            }

            // Which copies show round this town, and where they go: the town's place on the field the other way round.
            private static Place layPlace; private static Pic layPic; private static Gates layFit; private static string layCode = ""; private static int layMode, layLand, layWalls, layInside;

            private static void SetDown(int here)
            {
                Exact(here, out layPlace);
                if (!pics.TryGetValue(here, out layPic) || layPic == null) layPic = Load(here);
                if (setFor != int.MinValue) Home();
                var watch = System.Diagnostics.Stopwatch.StartNew();
                layCode = Code(here) ?? "";
                if (!gateFit.TryGetValue(layCode, out layFit)) layFit = null;
                layMode = outside ? Walking : Now; layLand = layWalls = layInside = 0;
                int noShader = 0, noPicture = 0;
                foreach (var kv in copies)
                {
                    if (kv.Value == null || kv.Value.shader == null || !kv.Value.shader.isSupported) noShader++;
                    else if (!kv.Key.Contains("|0|") && kv.Value.HasProperty("_MainTex") && kv.Value.mainTexture == null) noPicture++;
                }
                // 0.30.0: the other towns stand out there too, as on the field; until now the field's small models did (cloudhaacker).
                string others = "";
                if (layMode >= 2) foreach (KeptPlace t in towns.Values) if (t.Code != layCode && CanStand(t)) { Stand(t); others += " " + t.Code; }
                foreach (Piece q in pieces) LayOne(q);
                // Farebury's ring is 10 high and the town's own wall 10.75; the gates' fronts go up to 11.75. A touch wider than the town, or
                // faces of both lie in one plane and flicker.
                float under = layFit != null ? layFit.Under : Lower;
                Lay(group[0], layPlace, 1f, 1f, under);
                Lay(group[2], layPlace, 1f, 1f, under + BackDown);
                if (layFit != null) LayGates(group[1], layPlace, layFit);
                else Lay(group[1], layPlace, 1.003f, (11.75f + Lower) / 11.75f);
                setFor = here; setMode = layMode;
                if (flights < 30) Say(string.Format(CultureInfo.InvariantCulture, "town {0}, mode {1}: {2} wall pieces and {3} land pieces of {4} from {5} blocks set down in {6} ms; {7} inside the town left out; {8} materials, {9} without a shader, {10} without a picture; other towns:{11}", here, layMode, layWalls, layLand, pieces.Count, kept.Count, watch.ElapsedMilliseconds, layInside, copies.Count, noShader, noPicture, others.Length > 0 ? others : " none"));
            }

            private static void LayOne(Piece q)
            {
                bool show;
                if (q.Town.Length > 0 && q.Town == layCode)
                {
                    // Where the town is whole by itself the field's small model of it stays away.
                    show = layMode != Walking && (layFit == null || layFit.Halves.Length > 0);
                    if (show) layWalls++;
                    int n;
                    Put(q.Go, group[1], wallParts.TryGetValue(q.Name, out n) ? GateParts(q.Mats, n) : q.Mats, q.Glued);
                }
                else if (ByTown(q)) { layLand++; return; }
                else
                {
                    int hits = 0;
                    if (layMode >= 2 && layPic != null)
                        for (int k = 0; k < 9; k++)
                            if (InTown(layPic, layPlace, Mathf.Lerp(q.Box.min.x, q.Box.max.x, (k % 3) * 0.5f), Mathf.Lerp(q.Box.min.z, q.Box.max.z, (k / 3) * 0.5f))) hits++;
                    if (hits == 9) layInside++;
                    show = layMode >= 2 && hits < 9;
                    if (show) layLand++;
                    if (layFit != null && layFit.Halves.Length > 0 && q.Name == FieldBridges) Put(q.Go, group[0], NoBridges(q.Mats), q.Glued);
                    if (layFit != null && Array.IndexOf(layFit.Back, q.Name) >= 0) PutBack(q);
                }
                if (q.Go.activeSelf != show) q.Go.SetActive(show);
                if (q.Name == Cliff && layFit != null && Array.IndexOf(layFit.Back, q.Name) >= 0) PatchesOn(show);
            }

            // The gates stand on the town's own ground at its height: no stretching, or the halves don't meet.
            private static void LayGates(Transform g, Place p, Gates fit)
            {
                Quaternion more = Quaternion.Euler(0f, fit.Turn, 0f), turn = Quaternion.Euler(0f, p.R, 0f);
                g.localScale = Vector3.one / p.S;
                g.localRotation = more * turn;
                g.localPosition = more * (turn * new Vector3(-p.Tx, -p.Ty, -p.Tz) / p.S) + fit.Shift;
            }

            // The field's coordinates into the town's: less the offset, turned by R, shrunk by S. Wider from the town's middle, taller from the
            // ground, and all of it Lower down.
            private static void Lay(Transform g, Place p, float wider, float taller, float under = Lower)
            {
                Quaternion turn = Quaternion.Euler(0f, p.R, 0f);
                Vector3 mid = new Vector3(8f, 0f, -30f);
                g.localScale = new Vector3(wider, taller, wider) / p.S;
                g.localRotation = turn;
                Vector3 at = mid * (1f - wider) + turn * new Vector3(-p.Tx, 0f, -p.Tz) * (wider / p.S);
                at.y = -p.Ty * taller / p.S - under;
                g.localPosition = at;
            }

            // The game gives its map models a tint by the hour, one of three by the material's name. Ours get the ones the town has now.
            private static int Kind(string material) { return material.IndexOf("__c0") >= 0 ? 1 : material.IndexOf("__t") >= 0 ? 2 : 0; }

            private static Color[] tintNow;
            private static void TintOne(Material m)
            {
                if (tintNow == null || m == null || !m.HasProperty("_TintColor")) return;
                Color c = tintNow[Kind(m.name)];
                c.a = m.GetColor("_TintColor").a;
                m.SetColor("_TintColor", c);
            }

            private static void Tint()
            {
                if (block == null) block = new MaterialPropertyBlock();
                var votes = new[] { new Dictionary<Color32, int>(), new Dictionary<Color32, int>(), new Dictionary<Color32, int>() };
                foreach (MeshRenderer r in UnityEngine.Object.FindObjectsOfType<MeshRenderer>())
                {
                    if (!r.enabled || r.name.StartsWith("MapHaacks")) continue;
                    Material m = r.sharedMaterial;
                    if (m == null || m.shader == null || !m.shader.name.StartsWith("FlagComb/") || !m.HasProperty("_TintColor")) continue;
                    r.GetPropertyBlock(block);
                    Color c = block.isEmpty ? m.GetColor("_TintColor") : block.GetColor("_TintColor");
                    if (c.a <= 0f) c = m.GetColor("_TintColor");
                    c.a = 1f;
                    Color32 key = c;
                    int n;
                    Dictionary<Color32, int> v = votes[Kind(m.name)];
                    v.TryGetValue(key, out n); v[key] = n + 1;
                }
                var tint = new Color[3];
                string said = "";
                for (int k = 0; k < 3; k++)
                {
                    int best = 0;
                    tint[k] = k > 0 ? tint[0] : new Color(0.5f, 0.5f, 0.5f, 1f);
                    foreach (var kv in votes[k]) if (kv.Value > best) { best = kv.Value; tint[k] = kv.Key; }
                    said += string.Format(CultureInfo.InvariantCulture, " {0:0.00},{1:0.00},{2:0.00} (x{3})", tint[k].r, tint[k].g, tint[k].b, best);
                }
                tintNow = tint;
                foreach (Material m in copies.Values) TintOne(m);
                if (flights < 8) Say("tint of the town now:" + said);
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

            private static bool Hold(Transform from) { return HoldFile(Get(Get(from.GetComponent("UnityMap"), "accessor"), "loader")); }

            private static bool HoldFile(object loader)
            {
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
                FieldFill.Return(); Part(); ClearTowns();
                LetGo();
                shown = outside = false; job = null; told = world = relay = false;
                if (root != null) UnityEngine.Object.Destroy(root);
                root = null;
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
