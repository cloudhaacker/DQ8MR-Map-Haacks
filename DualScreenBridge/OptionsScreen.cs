using System;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    // The Map Haacks options page: a row on the Mod Haacks "Mods" screen (or the Misc menu without Mod Haacks).
    //
    //   Fly-away                 On / Off
    //   Map button               Select / L3 / R3 / None
    //   Select also hides the UI Off / On      (Masterpiece Reborn's Hide/Show UI on the same button)
    //   Flight speed             Slow ... Fast (FlySeconds)
    //   Map zoom speed           Slow ... Fast (MapZoomSeconds)
    //   Map colour fade          Off / Light / Normal / Strong (MapTint)
    //   Cave fade                Off / Light / Normal (CaveFog)
    //   Chests on map            Off / Unopened / All (MapChests)
    //   Minimap chests           Game markers / Map Haacks (MiniChests: our pictures on MR's minimap chest markers)
    //   Town photos              On / Off (TownPhotos)
    //   Field picture            Not made / Made; Confirm asks, then your own game makes it (FieldPhoto)
    //   Debug log                Off / On (DebugLog: extra log lines and test files, for bug reports)
    //   Save painted maps        Off / On; switching on asks first, with the space it may use
    //   Clear saved maps (X MB)  asks first
    //
    // Up/down picks a row, left/right changes it, Confirm on the two "ask first" rows, Back closes. Every change is
    // written to MelonPreferences.cfg straight away and takes effect on the next map press.
    internal class OptionsScreen : DQ8MR.Mods.Toolkit.ISubScreen
    {
        private const int Rows = 14;
        private const int ChestRow = 7, MiniChestRow = 8, TownRow = 9, PictureRow = 10, DebugRow = 11, SaveRow = 12, ClearRow = 13;
        private const int PopupClickBase = 100;
        private const float PanelX = 260f, PanelY = 43f, PanelW = 760f, PanelH = 634f;
        private const float RowX = PanelX + 40f, RowW = 680f, RowH = 33f, RowStep = 37f, RowTop = PanelY + 66f;
        private const float PopW = 520f, PopItemH = 56f, PopItemStep = 64f;
        // What a whole playthrough of saved pictures may come to (about 1-2 MB per place).
        private const int SpaceEstimateMb = 300;

        private static readonly string[] Labels =
        {
            "Fly-away", "Map button", "Select also hides the UI", "Flight speed", "Map zoom speed",
            "Map colour fade", "Cave fade", "Chests on map", "Minimap chests", "Town photos", "Field picture", "Debug log", "Save painted maps", "Clear saved maps",
        };

        private static readonly string[] Hints =
        {
            "The camera flies up into the map and back down. Off: the map simply opens.",
            "The controller button that opens and closes the map (the N key on the keyboard always works).",
            "On: Select also does Masterpiece Reborn's Hide/Show UI. Off: Select only opens the map.",
            "How long the camera takes to fly up to the map, and back down to the hero.",
            "How long the map takes to pull back to its normal view, and to close in again.",
            "How much the view takes on the map's parchment colour as the camera rises.",
            "In caves, how far the dark areas fade into the map's paper colour as the camera rises.",
            "Chests on the full map: all (opened ones grey), unopened only, or none. Separate from the minimap's chests.",
            "How chests look on the minimap: Map Haacks chest pictures, or the game's own markers. Which chests show is the game's minimap chest option.",
            "Towns shown as a photo in place on the field during the fly-up (towns Map Haacks has placed), and the town fly-up without what lies outside the walls.",
            "The land seen from high up during the field fly-up, made by your own game from its own land. Confirm to make it (about 20 seconds, once).",
            "Extra lines in the MelonLoader log and test pictures in UserData. Only needed for bug reports.",
            "Keep each place's painted map on disk, so the fly-away is smooth from the first press.",
            "Deletes the saved painted maps and remembered views. Each place is learned again.",
        };

        private static readonly string[] Buttons = { "Select", "L3", "R3", "None" };
        private static readonly string[] SpeedNames = { "Slow", "Relaxed", "Normal", "Quick", "Fast" };
        private static readonly float[] FlySeconds = { 1.5f, 1.3f, 1.1f, 0.9f, 0.7f };
        private static readonly float[] ZoomSeconds = { 1.1f, 0.95f, 0.8f, 0.65f, 0.5f };
        private static readonly string[] TintNames = { "Off", "Light", "Normal", "Strong" };
        private static readonly float[] Tints = { 0f, 0.15f, 0.3f, 0.5f };
        private static readonly string[] CaveNames = { "Off", "Light", "Normal" };
        private static readonly string[] ChestNames = { "Off", "Unopened", "All" };
        private static readonly string[] MiniChestNames = { "Game markers", "Map Haacks" };
        private static readonly float[] Caves = { 0f, 0.5f, 1f };

        private enum Ask { None, EnableSaving, Clear, Picture, Done }

        private object _nav, _clicks;
        private int _cursor;
        private bool _failed;
        private float _savedMb;
        private Ask _ask;
        private string _askText;
        private string[] _askItems;
        private int _askCursor;
        private GUIStyle _left, _right, _leftDark, _rightDark, _leftOff, _center, _centerDark, _hint, _popText, _popItem, _popItemDark;

        public void Enter()
        {
            try
            {
                if (_nav == null) _nav = OptionsUi.NewNav();
                if (_clicks == null) _clicks = OptionsUi.NewClicks();
                OptionsUi.ResetNav(_nav);
                OptionsUi.TakeClick(_clicks);
                _cursor = 0;
                _failed = false;
                _ask = Ask.None;
                _savedMb = PlaceMemory.SavedMegabytes();
                MelonLogger.Msg(string.Format(CultureInfo.InvariantCulture, "options: opened ({0:0.0} MB of saved maps)", _savedMb));
            }
            catch (Exception e)
            {
                Fail("enter", e);
            }
        }

        public bool Tick()
        {
            if (_failed) return false;
            try
            {
                int dx, dy;
                bool confirm, cancel;
                OptionsUi.ReadNav(_nav, out dx, out dy, out confirm, out cancel);
                int click = OptionsUi.TakeClick(_clicks);
                if (_ask != Ask.None) { TickAsk(dy, confirm, cancel, click); return true; }
                if (cancel)
                {
                    MelonLogger.Msg("options: closed");
                    return false;
                }
                if (click >= 0 && click < Rows)
                {
                    if (click == _cursor) { if (click >= SaveRow || click == PictureRow) confirm = true; else dx = 1; }
                    _cursor = click;
                }
                if (dy != 0) _cursor = (_cursor + dy + Rows) % Rows;
                if (dx != 0) Change(_cursor, dx);
                else if (confirm) Press(_cursor);
                return true;
            }
            catch (Exception e)
            {
                Fail("tick", e);
                return false;
            }
        }

        public void Draw(DQ8MR.Mods.Toolkit.OverlaySkin k)
        {
            if (_failed) return;
            try
            {
                DrawInner(k);
            }
            catch (Exception e)
            {
                Fail("draw", e);
            }
        }

        // ---- values ----

        private static int Nearest(float v, float[] steps)
        {
            int best = 0;
            for (int i = 1; i < steps.Length; i++)
            {
                if (Mathf.Abs(steps[i] - v) < Mathf.Abs(steps[best] - v)) best = i;
            }
            return best;
        }

        // A named step, or the exact number when the player set something else in MelonPreferences.cfg.
        private static string Named(float v, float[] steps, string[] names, string unit)
        {
            int i = Nearest(v, steps);
            if (Mathf.Abs(steps[i] - v) < 0.01f) return names[i];
            return "Custom (" + v.ToString("0.##", CultureInfo.InvariantCulture) + unit + ")";
        }

        private static int ButtonIndex()
        {
            string b = (MapKey.buttonPref.Value ?? "").Trim();
            for (int i = 0; i < Buttons.Length; i++)
            {
                if (string.Equals(Buttons[i], b, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return 0;
        }

        private string Value(int row)
        {
            switch (row)
            {
                case 0: return MapKey.flyPref.Value ? "On" : "Off";
                case 1: return Buttons[ButtonIndex()];
                case 2: return MapKey.hideUiPref.Value ? "On" : "Off";
                case 3: return Named(MapKey.secondsPref.Value, FlySeconds, SpeedNames, " s");
                case 4: return Named(MapKey.zoomSecondsPref.Value, ZoomSeconds, SpeedNames, " s");
                case 5: return Named(MapKey.tintPref.Value, Tints, TintNames, "");
                case 6: return Named(MapKey.caveFogPref.Value, Caves, CaveNames, "");
                case ChestRow: return ChestNames[Mathf.Clamp(MapKey.chestsPref.Value, 0, 2)];
                case MiniChestRow: return MiniChestNames[MapKey.miniChestStylePref.Value != 0 ? 1 : 0];
                case TownRow: return MapKey.townPhotosPref.Value ? "On" : "Off";
                case PictureRow: return FieldPhoto.State();
                case DebugRow: return MapKey.debugPref.Value ? "On" : "Off";
                case SaveRow: return MapKey.savePicsPref.Value ? "On" : "Off";
                default: return "";
            }
        }

        private static float Step(float v, float[] steps, int dx)
        {
            int i = Mathf.Clamp(Nearest(v, steps) + dx, 0, steps.Length - 1);
            return steps[i];
        }

        private void Change(int row, int dx)
        {
            switch (row)
            {
                case 0: MapKey.flyPref.Value = !MapKey.flyPref.Value; break;
                case 1: MapKey.buttonPref.Value = Buttons[(ButtonIndex() + dx + Buttons.Length) % Buttons.Length]; break;
                case 2: MapKey.hideUiPref.Value = !MapKey.hideUiPref.Value; break;
                case 3: MapKey.secondsPref.Value = Step(MapKey.secondsPref.Value, FlySeconds, dx); break;
                case 4: MapKey.zoomSecondsPref.Value = Step(MapKey.zoomSecondsPref.Value, ZoomSeconds, dx); break;
                case 5: MapKey.tintPref.Value = Step(MapKey.tintPref.Value, Tints, dx); break;
                case 6: MapKey.caveFogPref.Value = Step(MapKey.caveFogPref.Value, Caves, dx); break;
                case ChestRow: MapKey.chestsPref.Value = (Mathf.Clamp(MapKey.chestsPref.Value, 0, 2) + dx + 3) % 3; break;
                case MiniChestRow: MapKey.miniChestStylePref.Value = MapKey.miniChestStylePref.Value != 0 ? 0 : 1; break;
                case TownRow: MapKey.townPhotosPref.Value = !MapKey.townPhotosPref.Value; break;
                case PictureRow: Press(row); return;
                case DebugRow: MapKey.debugPref.Value = !MapKey.debugPref.Value; break;
                case SaveRow: Press(row); return;
                default: return;
            }
            Saved(row);
        }

        private void Press(int row)
        {
            if (row == SaveRow)
            {
                if (MapKey.savePicsPref.Value)
                {
                    SetSaving(false);
                    return;
                }
                Open(Ask.EnableSaving,
                    "Saving painted maps keeps a picture of each place where you open the map, so the fly-away is smooth from the very first press, even after restarting the game.\n\nThis may use up to about " + SpaceEstimateMb + " MB of space. Enable it?",
                    new[] { "Yes, save them", "No" }, 0);
            }
            else if (row == PictureRow)
            {
                if (FieldPhoto.Working)
                {
                    FieldPhoto.Cancel();
                    if (FieldPhoto.Working) Open(Ask.Done, "The field picture is being painted. You can play on meanwhile.", new[] { "OK" }, 0);
                    return;
                }
                Open(Ask.Picture,
                    (FieldPhoto.Made ? "Make the field picture again?" : "Make the field picture?") + "\n\nBack on the field the hero takes out his map and watches it being drawn from your game's own land, about 20 seconds. You only do this once. It uses about 40 MB.",
                    new[] { "Yes, make it", "No" }, 0);
            }
            else if (row == ClearRow)
            {
                Open(Ask.Clear,
                    string.Format(CultureInfo.InvariantCulture, "Delete the saved painted maps and remembered views ({0:0.0} MB)?\n\nEach place is learned again the first time you open the map there.", _savedMb),
                    new[] { "Yes, delete them", "No" }, 1);
            }
            else
            {
                Change(row, 1);
            }
        }

        private void SetSaving(bool on)
        {
            MapKey.savePicsPref.Value = on;
            PlaceMemory.SaveEnabled = on;
            if (on) PlaceMemory.SaveHeld();
            Saved(SaveRow);
        }

        private void Saved(int row)
        {
            MelonPreferences.Save();
            MelonLogger.Msg("options: " + Labels[row] + " -> " + Value(row));
        }

        // ---- the two questions ----

        private void Open(Ask ask, string text, string[] items, int cursor)
        {
            _ask = ask;
            _askText = text;
            _askItems = items;
            _askCursor = cursor;
        }

        private void TickAsk(int dy, bool confirm, bool cancel, int click)
        {
            if (cancel) { _ask = Ask.None; return; }
            if (click >= PopupClickBase && click < PopupClickBase + _askItems.Length)
            {
                _askCursor = click - PopupClickBase;
                confirm = true;
            }
            if (dy != 0) _askCursor = (_askCursor + dy + _askItems.Length) % _askItems.Length;
            if (!confirm) return;
            Ask was = _ask;
            _ask = Ask.None;
            if (_askCursor != 0) return; // "No" (or OK on the message)
            if (was == Ask.EnableSaving)
            {
                SetSaving(true);
            }
            else if (was == Ask.Picture) FieldPhoto.Request();
            else if (was == Ask.Clear)
            {
                float before = _savedMb;
                PlaceMemory.ClearSaved();
                _savedMb = PlaceMemory.SavedMegabytes();
                MelonLogger.Msg(string.Format(CultureInfo.InvariantCulture, "options: cleared saved maps ({0:0.0} MB)", before));
                Open(Ask.Done, string.Format(CultureInfo.InvariantCulture, "Deleted {0:0.0} MB of saved maps.", before), new[] { "OK" }, 0);
            }
        }

        // ---- drawing ----

        private void DrawInner(object skin)
        {
            EnsureStyles(skin);
            bool popup = _ask != Ask.None;
            OptionsUi.DrawTexture(skin, new Rect(PanelX, PanelY, PanelW, PanelH), OptionsUi.Texture(skin, "Panel"));
            GUI.Label(new Rect(PanelX, PanelY + 14f, PanelW, 32f), "MAP HAACKS", OptionsUi.Style(skin, "Title"));

            Texture2D cell = OptionsUi.Texture(skin, "Cell");
            Texture2D focusCell = OptionsUi.Texture(skin, "CellFocus");
            for (int i = 0; i < Rows; i++)
            {
                Rect r = new Rect(RowX, RowTop + i * RowStep, RowW, RowH);
                if (!popup) OptionsUi.AddClick(_clicks, r, i);
                bool focus = !popup && i == _cursor;
                OptionsUi.DrawTexture(skin, r, focus ? focusCell : cell);
                if (i == ClearRow)
                {
                    string label = string.Format(CultureInfo.InvariantCulture, "Clear saved maps ({0:0.0} MB)", _savedMb);
                    GUI.Label(r, label, focus ? _centerDark : _center);
                    continue;
                }
                bool dim = !MapKey.flyPref.Value && i >= 3 && i <= 6; // the flight's own settings do nothing while it is off
                GUI.Label(new Rect(r.x + 18f, r.y, r.width * 0.55f, r.height), Labels[i], dim ? _leftOff : focus ? _leftDark : _left);
                GUI.Label(new Rect(r.x + r.width * 0.5f, r.y, r.width * 0.5f - 18f, r.height), i == PictureRow ? Value(i) : "<   " + Value(i) + "   >", focus ? _rightDark : _right);
            }
            GUI.Label(new Rect(RowX, PanelY + PanelH - 50f, RowW, 40f), Hints[_cursor] + "     Back: done", _hint);
            if (popup) DrawPopup(skin);
        }

        private void DrawPopup(object skin)
        {
            float textH = _popText.CalcHeight(new GUIContent(_askText), PopW - 60f) + 16f;
            float h = 40f + textH + _askItems.Length * PopItemStep + 16f;
            float x = (1280f - PopW) / 2f;
            float y = (720f - h) / 2f;
            OptionsUi.DrawTexture(skin, new Rect(-200f, -200f, 1680f, 1120f), OptionsUi.Texture(skin, "Dim"));
            OptionsUi.DrawTexture(skin, new Rect(x, y, PopW, h), OptionsUi.Texture(skin, "Panel"));
            GUI.Label(new Rect(x + 30f, y + 28f, PopW - 60f, textH), _askText, _popText);
            Texture2D cell = OptionsUi.Texture(skin, "Cell");
            Texture2D focusCell = OptionsUi.Texture(skin, "CellFocus");
            float iy = y + 28f + textH;
            for (int i = 0; i < _askItems.Length; i++)
            {
                Rect r = new Rect(x + 40f, iy + i * PopItemStep, PopW - 80f, PopItemH);
                OptionsUi.AddClick(_clicks, r, PopupClickBase + i);
                bool focus = i == _askCursor;
                OptionsUi.DrawTexture(skin, r, focus ? focusCell : cell);
                GUI.Label(r, _askItems[i], focus ? _popItemDark : _popItem);
            }
        }

        // The toolkit's own text styles (the Save Manager's sizes), so the page sits with the game's other pages.
        private void EnsureStyles(object skin)
        {
            if (_left != null) return;
            _left = Sized(OptionsUi.Style(skin, "TextLeft"), 18, TextAnchor.MiddleLeft);
            _leftDark = Sized(OptionsUi.Style(skin, "TextLeftDark"), 18, TextAnchor.MiddleLeft);
            _leftOff = Sized(OptionsUi.Style(skin, "TextLeftOff"), 18, TextAnchor.MiddleLeft);
            _right = Sized(OptionsUi.Style(skin, "TextRight"), 18, TextAnchor.MiddleRight);
            _rightDark = Sized(OptionsUi.Style(skin, "TextRightDark"), 18, TextAnchor.MiddleRight);
            _center = Sized(OptionsUi.Style(skin, "TextLeft"), 18, TextAnchor.MiddleCenter);
            _centerDark = Sized(OptionsUi.Style(skin, "TextLeftDark"), 18, TextAnchor.MiddleCenter);
            _hint = Sized(OptionsUi.Style(skin, "Hint"), 15, TextAnchor.MiddleCenter);
            _hint.wordWrap = true;
            _popText = Sized(OptionsUi.Style(skin, "TextLeft"), 19, TextAnchor.UpperCenter);
            _popText.wordWrap = true;
            _popItem = Sized(OptionsUi.Style(skin, "TextLeft"), 22, TextAnchor.MiddleCenter);
            _popItemDark = Sized(OptionsUi.Style(skin, "TextLeftDark"), 22, TextAnchor.MiddleCenter);
        }

        private static GUIStyle Sized(GUIStyle s, int size, TextAnchor anchor)
        {
            GUIStyle copy = new GUIStyle(s);
            copy.fontSize = size;
            copy.alignment = anchor;
            return copy;
        }

        private void Fail(string where, Exception e)
        {
            if (_failed) return;
            _failed = true;
            Exception inner = e is TargetInvocationException && e.InnerException != null ? e.InnerException : e;
            MelonLogger.Warning("options: " + where + " failed, closing the page: " + inner.GetType().Name + ": " + inner.Message);
        }
    }

    // Puts the options page on the Mod Haacks screen, or in the Misc menu when Mod Haacks isn't installed.
    internal static class OptionsHook
    {
        private static OptionsScreen screen;
        private static bool onModsScreen, loggedAdd;

        public static void Install(HarmonyLib.Harmony harmony)
        {
            try
            {
                string problem;
                if (!OptionsUi.Init(out problem))
                {
                    MelonLogger.Warning("options page unavailable (" + problem + "); MelonPreferences.cfg still works");
                    return;
                }
                screen = new OptionsScreen();
                if (ModHaacksLink.Register("Map Haacks", "Map Haacks", screen))
                {
                    onModsScreen = true;
                    MelonLogger.Msg("Mod Haacks found: the Map Haacks options are on its Mods screen");
                    return;
                }
                Type misc = GameApi.Find("DQ8MR.Mods.Toolkit.MiscScreen");
                MethodInfo build = misc == null ? null : misc.GetMethod("BuildOptions", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (build == null) { MelonLogger.Warning("options page: MiscScreen.BuildOptions not found"); return; }
                harmony.Patch(build, null, new HarmonyMethod(typeof(OptionsHook).GetMethod("AfterBuildOptions", BindingFlags.Static | BindingFlags.NonPublic)));
                MelonLogger.Msg("hooked MiscScreen.BuildOptions (Map Haacks row in the Misc menu; Mod Haacks not installed)");
            }
            catch (Exception e)
            {
                Exception inner = e.InnerException ?? e;
                MelonLogger.Warning("options page unavailable: " + inner.GetType().Name + ": " + inner.Message);
            }
        }

        private static void AfterBuildOptions(object __instance)
        {
            if (onModsScreen || screen == null) return;
            try
            {
                OptionsUi.AddMiscRow(__instance, "Map Haacks", screen);
                if (!loggedAdd) MelonLogger.Msg("added Map Haacks to the Misc menu");
                loggedAdd = true;
            }
            catch (Exception e)
            {
                MelonLogger.Warning("could not add Map Haacks to the Misc menu: " + e.Message);
            }
        }
    }
}
