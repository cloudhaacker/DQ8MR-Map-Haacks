// The kept land and town loaded by the mod itself. Map Haacks 0.28.0. Design: cloudhaacker; code: Claude (AI).
//
// Until 0.27.0 he had to walk about outside and visit the town after every start of the game. Now, in a town whose place on the field is
// known, the files of the land are opened one after the other, and on the field the file of the town, each through the game's own list of
// open files: the game finds them there when it needs them itself (opening one file twice is an error in Unity).
//
// One file holds one scene. It is loaded beside the game's, switched off in the same moment it arrives (before anything of it is drawn, has
// run its first step or can be bumped into), copied piece by piece, and emptied. Nothing happens in fights, in scenes or while the
// game changes places. Since 0.30.0 it goes on while the live map is open, the nearest land first, and starts inside houses too.
//
// Which files make up a continent the game knows only after the field was loaded once, and some change with the story. So the list is written
// down on the field (land_world01.txt) each time all of it has been kept.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using MelonLoader;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DualScreenBridge
{
    internal static partial class TownOnField
    {
        internal static partial class Kept
        {
            private enum Step { Idle, Opening, Building, Copying, Closing }
            private const int Town = -8;                                    // like Sea: not a block but a town's file
            private static Step step;
            private static readonly Dictionary<string, object> opened = new Dictionary<string, object>();        // the game's accessors, by path
            private static readonly List<string> opening = new List<string>();
            private static readonly Dictionary<int, string> names = new Dictionary<int, string>();               // block: its scene's name, from the list
            private static readonly Dictionary<int, string> keptNames = new Dictionary<int, string>();
            private static Dictionary<string, int> queues, sceneQueues;                  // what the scene's own scripts would set; queues: only while its pieces are copied
            private static readonly HashSet<int> verified = new HashSet<int>();      // blocks seen on the field itself, under this name
            private static string worldName = "", sceneName = "", townFile = "";
            private static int sceneCord, selfHere = int.MinValue;
            private static Scene scene;
            private static bool selfOff, hooked, unwanted, listRead, listTold;
            private static float stepAt, freeSince, nextAt, selfBegan, worst;
            private static int selfBlocks;

            // The field's picture may load its tiles here too.
            internal static bool FillHere { get { return !failed && !selfOff && MapKey.DevTools && mode == 2 && names.Count > 0 && selfHere == GameApi.MapNo(); } }

            private static string ListFile(string world) { return Path.Combine(Path.GetDirectoryName(FieldPhoto.Dir), "land_" + world + ".txt"); }

            private static void WriteList()
            {
                if (worldName.Length == 0) return;
                var lines = new List<string> { "# the land's files of this continent, in the game's order (Map Haacks writes this on the field)" };
                foreach (int cord in all) { string n; if (!keptNames.TryGetValue(cord, out n)) return; lines.Add(cord + " " + n); }
                string file = ListFile(worldName), text = string.Join("\r\n", lines.ToArray()) + "\r\n";
                if (File.Exists(file) && File.ReadAllText(file) == text) return;
                File.WriteAllText(file, text);
                Say("list of the land's files written: " + all.Count + " blocks of " + worldName);
            }

            private static bool ReadList(string world)
            {
                if (listRead) return names.Count > 0;
                listRead = true;
                string file = ListFile(world);
                if (!File.Exists(file)) return false;
                var order = new List<int>();
                foreach (string line in File.ReadAllLines(file))
                {
                    string[] p = line.Trim().Split(' ');
                    int cord;
                    if (p.Length != 2 || !int.TryParse(p[0], out cord) || order.Contains(cord)) continue;
                    order.Add(cord); names[cord] = p[1];
                }
                if (order.Count == 0) return false;
                worldName = world;
                if (all.Count == 0) { all = order; first = order[0]; }
                return true;
            }

            // Every frame, in a known town and on the field.
            private static void SelfLoad(int here)
            {
                if (selfOff) return;
                try { SelfStep(here); }
                catch (Exception e)
                {
                    selfOff = true;
                    Say("loading by itself switched off: " + (e.InnerException ?? e));
                    try { Leave(); } catch (Exception) { }
                }
            }

            private static void SelfStep(int here)
            {
                float now = Time.unscaledTime;
                string detail;
                // 0.30.0: also while the live map is open, so a wait there isn't a wait for nothing.
                bool free = !FieldPhoto.UsingLand && !GameApi.InBattle() && (MapKey.Live && !MapKey.IsRising || !MapKey.Busy && !shown && !onField && GameApi.PlayerFree(out detail));
                if (!free) freeSince = now;
                if (step != Step.Idle && free) worst = Mathf.Max(worst, Time.unscaledDeltaTime);
                switch (step)
                {
                    case Step.Idle:
                        if (!free || now - freeSince < 0.5f || now < nextAt) return;
                        selfHere = here;
                        if (!Next(here)) nextAt = now + 2f;
                        return;
                    case Step.Opening:
                        foreach (string path in opening) if (!(bool)opened[path].GetType().GetMethod("get_isLoaded").Invoke(opened[path], null)) { if (now - stepAt > 60f) throw new Exception("not opened in a minute: " + path); return; }
                        if (!free) return;
                        Build();
                        return;
                    case Step.Building:
                        if (now - stepAt > 60f) throw new Exception("the scene " + sceneName + " did not come");
                        return;
                    case Step.Copying:
                        if (!free) return;
                        queues = sceneQueues;
                        try
                        {
                            if (sceneCord == Town) { if (copying != null) CopyTown(); }
                            else if (job != null) Copy();
                        }
                        finally { queues = null; }
                        if (sceneCord == Town) { if (copying != null) return; KeptPlace t; if (towns.TryGetValue(townFile, out t)) t.Raw = true; }
                        else { if (job != null) return; selfBlocks++; }
                        Close();
                        if (sceneCord != Town && Whole)
                            Say(string.Format(CultureInfo.InvariantCulture, "the land loaded by itself: {0} files in {1:0} s, longest frame meanwhile {2:0} ms; Unity's memory {3} MB", selfBlocks, now - selfBegan, worst * 1000f, Memory()));
                        return;
                    case Step.Closing:
                        step = Step.Idle; nextAt = 0f;
                        if (free && !Next(here)) nextAt = now + 2f;
                        return;
                }
            }

            // The places on the first continent that aren't towns with a known spot: the houses' insides and the first cave. All towns with
            // a known place lie on that continent too. Anywhere else the land would load for nothing.
            private static readonly Regex firstLand = new Regex(@"^(m0[123]|d01)");
            private static bool Home1(int here) { string c = here > 0 ? Code(here) : null; return !string.IsNullOrEmpty(c) && firstLand.IsMatch(c); }

            // What is still missing here. False: nothing.
            private static bool Next(int here)
            {
                if (job != null || copying != null) return false;
                if (here == MapGeo.FieldMap) return world && !fieldOff && NextTown("");     // the land there comes from the game itself (Collect)
                if (mode != 2) return false;
                if (Whole) return NextTown(Code(here));
                if (!ReadList("world01"))
                {
                    if (!listTold) { listTold = true; Say("the land isn't known yet: it loads by itself once he has been on the field and all of it was kept"); }
                    return false;
                }
                if (selfBegan == 0f)
                {
                    selfBegan = Time.unscaledTime; worst = 0f;
                    FieldPhoto.Say("Loading the land by itself", 4f);
                }
                if (!world) return Begin(Sea, worldName, "map/f01/" + worldName + "res.unity3d", "map/f01/" + worldName + ".unity3d");
                // The nearest first; the towns he knows once the land round him is there.
                if (kept.Count >= 16 && NextTown(Code(here))) return true;
                var left = new List<KeyValuePair<float, int>>();
                Place p;
                bool near = Exact(here, out p);
                for (int i = 0; i < all.Count; i++)
                {
                    string n;
                    if (!kept.Contains(all[i]) && names.TryGetValue(all[i], out n)) left.Add(new KeyValuePair<float, int>(near ? Far(n, p) : i, all[i]));
                }
                if (left.Count == 0) return false;
                left.Sort((a, b) => a.Key.CompareTo(b.Key));
                // The next few files are opened meanwhile.
                for (int i = 1; i < left.Count && i < 5; i++) Open("map/f01/" + names[left[i].Value] + "_f.unity3d");
                string name = names[left[0].Value];
                return Begin(left[0].Value, name, "map/f01/" + name + "_f.unity3d");
            }

            private static bool NextTown(string own)
            {
                foreach (var kv in gateFit)
                {
                    // Only towns he has been to: the map must not show more than he knows.
                    if (kv.Key == own || towns.ContainsKey(kv.Key) || !exact.ContainsKey(kv.Key) || !Been(kv.Key)) continue;
                    townFile = kv.Key;
                    return Begin(Town, kv.Key, "map/" + kv.Key + "/" + kv.Key + ".unity3d");
                }
                return false;
            }

            // A block's name says where it is: g_24 lies round -2000,-800, 200 m for each letter and number.
            private static readonly Regex blockAt = new Regex(@"^([a-z])_(\d+)");
            private static float Far(string name, Place p)
            {
                Match m = blockAt.Match(name);
                if (!m.Success) return 1e9f;
                float x = 2800f - 200f * int.Parse(m.Groups[2].Value), z = -2000f + 200f * (m.Groups[1].Value[0] - 'a');
                return (new Vector2(x, z) - new Vector2(p.Tx, p.Tz)).sqrMagnitude;
            }

            private static bool Open(string path)
            {
                if (opened.ContainsKey(path)) return true;
                object manager = GameApi.Invoke(null, GameApi.Find("App"), "get_assetManager");
                if (manager == null) return false;
                MethodInfo open = manager.GetType().GetMethod(path.EndsWith("res.unity3d") ? "LoadDataAsync" : "LoadSceneAsync", Any, null, new[] { typeof(string), typeof(bool) }, null);
                object file = open != null ? open.Invoke(manager, new object[] { path, false }) : null;
                if (file == null || !HoldFile(Get(file, "loader"))) throw new Exception("can't open " + path);
                opened[path] = file;
                return true;
            }

            private static bool Begin(int cord, string name, params string[] paths)
            {
                if (!patched) Patch();              // before anything is opened
                if (before == 0) before = Memory();
                opening.Clear();
                foreach (string path in paths)
                {
                    opening.Add(path);
                    if (!Open(path)) return false;
                }
                sceneCord = cord; sceneName = name; unwanted = false;
                step = Step.Opening; stepAt = Time.unscaledTime;
                return true;
            }

            private static void Build()
            {
                if (!hooked) { hooked = true; SceneManager.sceneLoaded += Arrived; }        // after the game's own, which mends shaders first
                step = Step.Building; stepAt = Time.unscaledTime;
                SceneManager.LoadSceneAsync(sceneName, LoadSceneMode.Additive);
                scene = SceneManager.GetSceneAt(SceneManager.sceneCount - 1);
                // Never touch a scene that could be the game's own.
                if (scene.name != sceneName || scene.isLoaded) { scene = new Scene(); throw new Exception("the scene " + sceneName + " can't be told from the game's own"); }
            }

            private static void Arrived(Scene s, LoadSceneMode how)
            {
                if (step != Step.Building || s != scene) return;
                GameObject[] roots = s.GetRootGameObjects();
                try
                {
                    if (!unwanted && roots.Length > 0) Receive(roots[0].transform);
                }
                catch (Exception e)
                {
                    selfOff = true; unwanted = true;
                    Say("loading by itself switched off: " + (e.InnerException ?? e));
                }
                finally { foreach (GameObject g in roots) g.SetActive(false); }
                if (unwanted || roots.Length == 0) { Leave(); return; }
                step = Step.Copying; stepAt = Time.unscaledTime;
            }

            private static void Receive(Transform from)
            {
                sceneQueues = Queues(from);
                List<Renderer> todo = Pick(from);
                if (todo == null) todo = new List<Renderer>();
                if (sceneCord == Town) { StartTown(townFile, from, todo); return; }
                // Where they stand is read now: switched off, they may not know it any more.
                var boxes = new Bounds[todo.Count];
                for (int i = 0; i < boxes.Length; i++) boxes[i] = todo[i].bounds;
                job = new Job { Cord = sceneCord, Todo = todo, From = pieces.Count, Self = true, Boxes = boxes, Name = sceneName };
            }

            // RenderQueueChanger and RenderQueueSetter set these in their first step, which never comes.
            private static Dictionary<string, int> Queues(Transform from)
            {
                var found = new Dictionary<string, int>();
                Type changer = GameApi.Find("RenderQueueChanger"), setter = GameApi.Find("RenderQueueSetter");
                if (changer != null) foreach (Component c in from.GetComponentsInChildren(changer, true)) Each(Get(c, "queueSettings") as Array, "queue", (m, q) => found[Plain(m.name)] = q);
                if (setter != null)
                    foreach (Component c in from.GetComponentsInChildren(setter, true))
                    {
                        Each(Get(c, "offsets") as Array, "offset", (m, q) => { int b; found[Plain(m.name)] = (found.TryGetValue(Plain(m.name), out b) ? b : m.renderQueue) + q; });
                        object gone = Get(c, "to_disable_after_set");
                        if (gone is bool && (bool)gone && c.transform != from) c.gameObject.SetActive(false);
                    }
                return found;
            }

            private static void Each(Array list, string number, Action<Material, int> act)
            {
                if (list == null) return;
                foreach (object o in list) { Material m = Get(o, "material") as Material; if (m != null) act(m, Convert.ToInt32(Get(o, number))); }
            }

            private static void Close()
            {
                // Emptied, not unloaded: the big glued model of a block is stored in the scene itself, not in the file's shared part, and might go
                // with it. The game does the same with its own blocks, and what was copied from those has lasted (0.23.1).
                step = Step.Closing; stepAt = Time.unscaledTime; sceneQueues = null;
                if (scene.IsValid() && scene.isLoaded) foreach (GameObject g in scene.GetRootGameObjects()) UnityEngine.Object.Destroy(g);
                scene = new Scene();
            }

            // He left the place in the middle of it, or the land is let go.
            private static void Leave()
            {
                if (step == Step.Idle || step == Step.Closing) return;
                if (step == Step.Opening) { step = Step.Idle; return; }     // the files stay open for next time
                if (step == Step.Building && !(scene.IsValid() && scene.isLoaded)) { unwanted = true; return; }         // it is put away when it arrives
                if (job != null && job.Self) Abandon();
                if (sceneCord == Town && copying != null) ClearTown(copying.Code);
                Close();
            }

            private static void LetGo()
            {
                Leave();
                foreach (object file in opened.Values) try { file.GetType().GetMethod("Dispose", Any, null, Type.EmptyTypes, null).Invoke(file, null); } catch (Exception) { }
                opened.Clear(); names.Clear(); keptNames.Clear(); verified.Clear(); listRead = false; selfBegan = 0f; selfBlocks = 0;
            }

            // The story can change a block: its old pieces go, the new ones are copied.
            private static void Forget(int cord)
            {
                for (int i = pieces.Count - 1; i >= 0; i--) if (pieces[i].Cord == cord) { if (pieces[i].Go != null) UnityEngine.Object.Destroy(pieces[i].Go); pieces.RemoveAt(i); }
                kept.Remove(cord); keptNames.Remove(cord); verified.Remove(cord); told = false;
                setFor = int.MinValue; setMode = -1;
            }
        }
    }
}
