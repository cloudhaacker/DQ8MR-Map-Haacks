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
    // 0.20.0 (cloudhaacker: it was getting very full): a short front page, the rest on four pages of its own.
    //   Map shows                Painted map / Live land (MapShows)
    //   Opening the map  >       fly-away, map button, Select also hides the UI, flight speed, zoom speed, colour fade, cave fade
    //   Chests  >                on the map, on the minimap
    //   Land and towns  >        town photos, land round towns, field picture
    //   Saved maps and help  >   save painted maps, clear them, debug log
    //
    // Up/down picks a row, left/right changes it, Confirm opens a page or an "ask first" row, Back goes back. Every change is
    // written to MelonPreferences.cfg straight away and takes effect on the next map press.
    internal class OptionsScreen : DQ8MR.Mods.Toolkit.ISubScreen
    {
        private const int ChestRow = 7, MiniChestRow = 8, TownRow = 9, PictureRow = 10, DebugRow = 11, SaveRow = 12, ClearRow = 13, ShowsRow = 14, LandRow = 15, ShopRow = 16, PageRow = 20;
        private const int PopupClickBase = 100;
        private const float PanelX = 260f, PanelY = 90f, PanelW = 760f, PanelH = 540f;
        private const float RowX = PanelX + 40f, RowW = 680f, RowH = 46f, RowStep = 54f, RowTop = PanelY + 72f;
        private const float PopW = 520f, PopItemH = 56f, PopItemStep = 64f;
        // What a whole playthrough of saved pictures may come to (about 1-2 MB per place).
        private const int SpaceEstimateMb = 300;

        private static readonly string[] Titles = { "MAP HAACKS", "OPENING THE MAP", "CHESTS AND SHOPS", "LAND AND TOWNS", "SAVED MAPS AND HELP" };
        private static readonly int[][] Pages =
        {
            new[] { ShowsRow, PageRow + 1, PageRow + 2, PageRow + 3, PageRow + 4 },
            new[] { 0, 1, 2, 3, 4, 5, 6 },
            new[] { ChestRow, MiniChestRow, ShopRow },
            new[] { TownRow, LandRow, PictureRow },
            new[] { SaveRow, ClearRow, DebugRow },
        };
        private static readonly string[] PageLabels = { "", "Opening the map", "Chests and shops", "Land and towns", "Saved maps and help" };
        private static readonly string[] PageHints =
        {
            "", "Standard, the hero's map or the fly-up; the map button, speeds and colours.", "Chests on the full map and on the minimap, and the shops on the live map.",
            "What the fly-away shows of the land: town photos, land round towns, and the field picture your game makes.",
            "Painted maps kept on disk, and the debug log for bug reports.",
        };

        private static readonly string[] Labels =
        {
            "Map opens with", "Map button", "Select also hides the UI", "Flight speed", "Map zoom speed",
            "Map colour fade", "Cave fade", "Chests on map", "Minimap chests", "Town photos", "Field picture", "Debug log", "Save painted maps", "Clear saved maps",
            "Map shows", "Land round towns", "Shops on live map",
        };

        private static readonly string[] Hints =
        {
            "Standard: the map simply opens. Hero's map: a look over the hero's shoulder at the map in his hands, and into it. Fly-up: the camera flies up into the map. Each closes the same way.",
            "The controller button that opens and closes the map (the N key on the keyboard always works).",
            "On: Select also does Masterpiece Reborn's Hide/Show UI. Off: Select only opens the map.",
            "How long the camera takes to get to the map and back: the fly-up, and the look over the hero's shoulder.",
            "How long the map takes to pull back to its normal view, and to close in again.",
            "How much the view takes on the map's parchment colour as the camera rises.",
            "In caves, how far the dark areas fade into the map's paper colour as the camera rises.",
            "Chests on the full map: all (opened ones grey), unopened only, or none. Separate from the minimap's chests.",
            "How chests look on the minimap: Map Haacks chest pictures, or the game's own markers. Which chests show is the game's minimap chest option.",
            "Towns shown as a photo in place on the field during the fly-up (towns Map Haacks has placed), and the town fly-up without what lies outside the walls.",
            "The land seen from high up during the field fly-up, made by your own game from its own land. It is made the first time you open the map on the field; Confirm to make it again (about 20 seconds).",
            "Extra lines in the MelonLoader log and test pictures in UserData. Only needed for bug reports.",
            "Keep each place's painted map on disk, so the fly-away is smooth from the first press.",
            "Deletes the saved painted maps and remembered views. Each place is learned again.",
            "Painted map: the game's own map, with its icons. Live land: the camera stays up over the real land; move and zoom there (field and towns, with chests and shops).",
            "The land outside a town's walls, from your field picture: in the town's fly-away and when the camera looks over the walls. Needs the field picture.",
            "Inns, shops, churches and wells on the live land, by their doors, in the towns you have been to. They fade away when you zoom far out.",
        };

        private static readonly string[] Buttons = { "Select", "L3", "R3", "None" };
        private static readonly string[] SpeedNames = { "Slow", "Relaxed", "Normal", "Quick", "Fast" };
        private static readonly float[] FlySeconds = { 1.5f, 1.3f, 1.1f, 0.9f, 0.7f };
        private static readonly float[] ZoomSeconds = { 1.1f, 0.95f, 0.8f, 0.65f, 0.5f };
        private static readonly string[] TintNames = { "Off", "Light", "Normal", "Strong" };
        private static readonly float[] Tints = { 0f, 0.15f, 0.3f, 0.5f };
        private static readonly string[] CaveNames = { "Off", "Light", "Normal" };
        private static readonly string[] OpenNames = { "Standard", "Hero's map", "Fly-up" };
        private static readonly string[] ChestNames = { "Off", "Unopened", "All" };
        private static readonly string[] MiniChestNames = { "Game markers", "Map Haacks" };
        private static readonly float[] Caves = { 0f, 0.5f, 1f };

        private enum Ask { None, EnableSaving, Clear, Picture, Done }

        private object _nav, _clicks;
        private int _cursor, _page;
        private int[] Page { get { return Pages[_page]; } }
        private int Row { get { return Page[_cursor]; } }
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
                _cursor = _page = 0;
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
                    if (_page != 0) { int from = _page; _page = 0; _cursor = Mathf.Max(0, Array.IndexOf(Page, PageRow + from)); return true; }
                    MelonLogger.Msg("options: closed");
                    return false;
                }
                int rows = Page.Length;
                if (click >= 0 && click < rows)
                {
                    int hit = Page[click];
                    if (hit >= PageRow || click == _cursor) { if (hit >= PageRow || hit == SaveRow || hit == ClearRow || hit == PictureRow) confirm = true; else dx = 1; }
                    _cursor = click;
                }
                if (dy != 0) _cursor = (_cursor + dy + rows) % rows;
                if (Row >= PageRow) { if (confirm || dx > 0) { _page = Row - PageRow; _cursor = 0; } }
                else if (dx != 0) Change(Row, dx);
                else if (confirm) Press(Row);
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
                case 0: return OpenNames[MapKey.Opens];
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
                case ShowsRow: return MapKey.mapShowsPref.Value == 1 ? "Live land" : "Painted map";
                case LandRow: return MapKey.townLandPref.Value ? "On" : "Off";
                case ShopRow: return MapKey.liveShopsPref.Value ? "On" : "Off";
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
                case 0: MapKey.opensPref.Value = (MapKey.Opens + dx + 3) % 3; break;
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
                case ShowsRow: MapKey.mapShowsPref.Value = MapKey.mapShowsPref.Value == 1 ? 0 : 1; break;
                case LandRow: MapKey.townLandPref.Value = !MapKey.townLandPref.Value; break;
                case ShopRow: MapKey.liveShopsPref.Value = !MapKey.liveShopsPref.Value; break;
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
            GUI.Label(new Rect(PanelX, PanelY + 14f, PanelW, 32f), Titles[_page], OptionsUi.Style(skin, "Title"));

            Texture2D cell = OptionsUi.Texture(skin, "Cell");
            Texture2D focusCell = OptionsUi.Texture(skin, "CellFocus");
            for (int at = 0; at < Page.Length; at++)
            {
                int i = Page[at];
                Rect r = new Rect(RowX, RowTop + at * RowStep, RowW, RowH);
                if (!popup) OptionsUi.AddClick(_clicks, r, at);
                bool focus = !popup && at == _cursor;
                OptionsUi.DrawTexture(skin, r, focus ? focusCell : cell);
                var left = new Rect(r.x + 18f, r.y, r.width * 0.55f, r.height);
                var right = new Rect(r.x + r.width * 0.5f, r.y, r.width * 0.5f - 18f, r.height);
                if (i >= PageRow)
                {
                    GUI.Label(left, PageLabels[i - PageRow], focus ? _leftDark : _left);
                    GUI.Label(right, ">", focus ? _rightDark : _right);
                    continue;
                }
                if (i == ClearRow)
                {
                    string label = string.Format(CultureInfo.InvariantCulture, "Clear saved maps ({0:0.0} MB)", _savedMb);
                    GUI.Label(r, label, focus ? _centerDark : _center);
                    continue;
                }
                bool dim = i == 3 && MapKey.Opens == 0 || i >= 4 && i <= 6 && MapKey.Opens != 2; // the flight's own settings do nothing without it
                GUI.Label(left, Labels[i], dim ? _leftOff : focus ? _leftDark : _left);
                GUI.Label(right, i == PictureRow ? Value(i) : "<   " + Value(i) + "   >", focus ? _rightDark : _right);
            }
            GUI.Label(new Rect(RowX, PanelY + PanelH - 62f, RowW, 50f), (Row >= PageRow ? PageHints[Row - PageRow] : Hints[Row]) + (_page == 0 ? "     Back: done" : "     Back: Map Haacks page"), _hint);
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
            _left = Sized(OptionsUi.Style(skin, "TextLeft"), 20, TextAnchor.MiddleLeft);
            _leftDark = Sized(OptionsUi.Style(skin, "TextLeftDark"), 20, TextAnchor.MiddleLeft);
            _leftOff = Sized(OptionsUi.Style(skin, "TextLeftOff"), 20, TextAnchor.MiddleLeft);
            _right = Sized(OptionsUi.Style(skin, "TextRight"), 20, TextAnchor.MiddleRight);
            _rightDark = Sized(OptionsUi.Style(skin, "TextRightDark"), 20, TextAnchor.MiddleRight);
            _center = Sized(OptionsUi.Style(skin, "TextLeft"), 20, TextAnchor.MiddleCenter);
            _centerDark = Sized(OptionsUi.Style(skin, "TextLeftDark"), 20, TextAnchor.MiddleCenter);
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
