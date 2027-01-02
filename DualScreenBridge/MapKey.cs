using System;
using System.Reflection;
using MelonLoader;
using UnityEngine;

namespace DualScreenBridge
{
    // The map button (Phase 9, first part). Select on the controller or M on the keyboard opens the game's own map, the same way
    // the phone version's on-screen Map button does (FieldGUIManager.TopToMap), so the game picks the right map (town, dungeon or
    // field) and closes it again with B as usual; the button again closes it too (GUIMap.CloseButton). With the fly-away on, the
    // camera lifts from the hero to exactly the view the map shows (FlyAway.cs), the map takes over and pulls back to its normal
    // view, and on closing it closes in again before the camera swoops back down to exactly where it was. Works without the viewer or a second screen; the same DLL runs on the Thor.
    // Masterpiece Reborn uses Select for Hide/Show UI by default; while Select is the map button, that one action is ignored
    // when it comes from Select (MapButtonHidesUi = true gives it back).
    internal static class MapKey
    {
        internal static MelonPreferences_Entry<string> keyPref, buttonPref;
        // 0.35.0 (cloudhaacker): how the map opens: 0 it simply does, 1 over the hero's shoulder at the map in his hands, 2 the fly-up.
        internal static MelonPreferences_Entry<int> opensPref;
        internal static int Opens { get { return opensPref == null ? 2 : Mathf.Clamp(opensPref.Value, 0, 2); } }
        internal static MelonPreferences_Entry<bool> flyPref, hideUiPref, townPhotosPref, debugPref;
        // 0.14.0: diagnostics only with DebugLog on; town photos switchable; the placement keys only with MapCamera (our dev tool).
        internal static bool Debug { get { return debugPref != null && debugPref.Value; } }
        internal static bool TownPhotos { get { return townPhotosPref == null || townPhotosPref.Value; } }
        private static int devTools = -1;
        internal static bool DevTools
        {
            get
            {
                if (devTools < 0)
                {
                    devTools = 0;
                    foreach (System.Reflection.Assembly a in System.AppDomain.CurrentDomain.GetAssemblies())
                        if (a.GetName().Name == "MapCamera") { devTools = 1; break; }
                }
                return devTools == 1;
            }
        }
        internal static MelonPreferences_Entry<float> secondsPref, heightPref;

        private enum State { Idle, Rising, Meeting, Blending, FadingIn, Open, Gathering, FadingOut, Falling, Hover, Mapping, HoverOut, HandsClosing, HandsOut }
        private static State state = State.Idle;
        internal static bool IsRising { get { return state == State.Rising || state == State.Mapping; } }
        internal static bool KeyPressed { get { return Pressed(); } }
        internal static bool Busy { get { return state != State.Idle; } }
        internal static bool TownFlight { get { return state != State.Idle && geo != null && geo.Kind == "town"; } }
        internal static Camera FlyCamera { get { return flyCam != null && flyGo != null && flyGo.activeInHierarchy ? flyCam : null; } }
        private static float t, k, alpha, stamp, openDeadline, savedTimeScale = 1f, heroH = 2.3f, mainNear = 0.3f, mainFar = 1000f;
        private static GameObject flyGo;
        private static Camera flyCam;
        private static RenderTexture flyRt;
        private static bool hideShowPatched, closeOwn, paused;
        private const float FadeSeconds = 0.25f;
        internal static MelonPreferences_Entry<bool> realLandPref, townLandPref;
        internal static MelonPreferences_Entry<float> liveChestSizePref, liveShopSizePref;
        internal static MelonPreferences_Entry<bool> liveShopsPref;
        internal static MelonPreferences_Entry<int> mapShowsPref;      // 0 the painted map, 1 the live land
        internal static MelonPreferences_Entry<float> settlePref, zoomSecondsPref, zoomInPref;

        // The flight: where it started (the game's camera), what it shows now, and where it meets the map.
        private static MapGeo geo;
        private static CamPose gamePose, cur, fallFrom, lastMeet;
        private static bool haveLastMeet;
        // Masterpiece Reborn's map while we line up with it: zoom it opened with (z0), zoom we meet it at (zs).
        private static MapView shown, shownExact, wideView;
        private static bool haveShown, exact;
        private static float z0, zs, exactSince, mapSince, unitsPerMu = 1f, gatherZ;
        private static Vector2 gatherC;
        private static int readyFrames;

        public static void Init()
        {
            var cat = MelonPreferences.CreateCategory("MapHaacks", "Map Haacks");
            keyPref = cat.CreateEntry("MapKey", "N", null, "Keyboard key that opens and closes the map (M is Masterpiece Reborn's minimap key)", false, false, null);
            buttonPref = cat.CreateEntry("MapButton", "Select", null, "Controller button for the map: Select, L3, R3 or None", false, false, null);
            hideUiPref = cat.CreateEntry("MapButtonHidesUi", false, null, "Let Select also do Masterpiece Reborn's Hide/Show UI (off: Select only opens the map)", false, false, null);
            flyPref = cat.CreateEntry("FlyAway", true, null, "Up to 0.34.0; now MapOpensWith", true, false, null);
            opensPref = cat.CreateEntry("MapOpensWith", 2, null, "How the map opens and closes: 0 standard (it simply opens), 1 the hero's map (over his shoulder, at the map in his hands), 2 fly-up", false, false, null);
            secondsPref = cat.CreateEntry("FlySeconds", 1.1f, null, "How long the flight up (and back down) takes", false, false, null);
            heightPref = cat.CreateEntry("FlyHeightHeroHeights", 60f, null, "On the field, how much ground the camera shows when the map takes over, in hero heights", false, false, null);
            settlePref = cat.CreateEntry("MapSettleSeconds", 0.7f, null, "Only without Masterpiece Reborn's full-width map: how long the game's map gets to appear before the crossfade", false, false, null);
            zoomSecondsPref = cat.CreateEntry("MapZoomSeconds", 0.8f, null, "How long the map takes to pull back from the camera's view to its normal view (and to close in again when closing)", false, false, null);
            tintPref = cat.CreateEntry("MapTint", 0.3f, null, "How strongly the view takes on the map's parchment colour as the camera rises (0 = off, 1 = solid)", false, false, null);
            caveFogPref = cat.CreateEntry("CaveFog", 1f, null, "In caves, how far the view fades into the map's paper colour as the camera rises (1 = about two thirds; 0 = only MapTint)", false, false, null);
            zoomInPref = cat.CreateEntry("TownZoomIn", 1.8f, null, "In towns and dungeons, how much closer than its normal view the map starts before it pulls back", false, false, null);
            // Settings still at an older release's default move to the current one (a changed value is the player's and stays).
            var feel = cat.CreateEntry("SettingsVersion", 0, null, "Used by Map Haacks to update untouched settings to new defaults; leave as is", true, false, null);
            if (feel.Value < 1)
            {
                if (Mathf.Approximately(secondsPref.Value, 0.8f)) secondsPref.Value = 1.1f;
                if (Mathf.Approximately(zoomSecondsPref.Value, 0.6f)) zoomSecondsPref.Value = 0.8f;
                feel.Value = 1;
                MelonPreferences.Save();
            }
            if (feel.Value < 2)
            {
                // 0.8.0 shipped 0.7 s, which 0.8.6 missed.
                if (Mathf.Approximately(secondsPref.Value, 0.7f) || Mathf.Approximately(secondsPref.Value, 0.8f)) secondsPref.Value = 1.1f;
                feel.Value = 2;
                MelonPreferences.Save();
            }
            if (feel.Value < 3)
            {
                // 0.10.12: M is Masterpiece Reborn's own minimap key, so the map key moves to N (free in MR and in our other mods).
                if (string.Equals((keyPref.Value ?? "").Trim(), "M", StringComparison.OrdinalIgnoreCase))
                {
                    keyPref.Value = "N";
                    MelonLogger.Msg("map key: moved from M (Masterpiece Reborn's minimap key) to N");
                }
                feel.Value = 3;
                MelonPreferences.Save();
            }
            realLandPref = cat.CreateEntry("RealLand", true, null, "Load the whole continent as real 3D land for the field fly-away (a piece at a time while you walk, only with Masterpiece Reborn's view distance on Far). Off: the flat field picture shows further away", false, false, null);
            townLandPref = cat.CreateEntry("LandRoundTowns", true, null, "The field picture your game made laid round the towns Map Haacks has placed, in their fly-up and while walking about in them. Needs the field picture", false, false, null);
            mapShowsPref = cat.CreateEntry("MapShows", 0, null, "What the map key opens on the field and in towns: 0 the painted map, 1 the live land seen from above (with chests and shops; caves always open the painted map)", false, false, null);
            savePicsPref = cat.CreateEntry("SaveMapPictures", true, null, "Keep each place's painted map on disk (about 1-2 MB per place, up to a few hundred MB for the whole game) so the fly-away is ready from the first press, even after a restart", false, false, null);
            liveChestSizePref = cat.CreateEntry("LiveMapChestSize", 1f, null, "Size of the chests on the live map, 0.4 to 3", false, false, null);
            liveShopsPref = cat.CreateEntry("LiveMapShops", true, null, "Show the shops, inn, church and well of the towns you have been to on the live map", false, false, null);
            liveShopSizePref = cat.CreateEntry("LiveMapShopSize", 1f, null, "Size of the shops on the live map, 0.4 to 3", false, false, null);
            viewZoomPref = cat.CreateEntry("ViewSwitchZoom", 1f, null, "1: switching between the town/dungeon map and the World view (A), and closing from the World view, zooms between them; 0: plain switch", false, false, null);
            townWorldPref = cat.CreateEntry("TownWorldScale", 48f, null, "How many times the World view's normal zoom a town's spot needs to look as big as the town map (48 fits Farebury)", false, false, null);
            miniChestStylePref = cat.CreateEntry("MinimapChestStyle", 1, null, "Chests on Masterpiece Reborn's minimap: 1 Map Haacks chest pictures, 0 the game's own markers (whether chests show at all is Masterpiece Reborn's minimap chest option)", false, false, null);
            miniChestSizePref = cat.CreateEntry("MinimapChestSize", 2.6f, null, "Size of our chest pictures on the minimap (fixed on screen, whatever the zoom; 2.6 = about 9% of the minimap's height)", false, false, null);
            if (feel.Value < 4)
            {
                // 0.12.2: the minimap chests were too small at 1.6; 2.6 is close to the town icons' size.
                if (Mathf.Approximately(miniChestSizePref.Value, 1.6f)) miniChestSizePref.Value = 2.6f;
                feel.Value = 4;
                MelonPreferences.Save();
            }
            if (feel.Value < 5)
            {
                if (!flyPref.Value) opensPref.Value = 0;
                feel.Value = 5;
                MelonPreferences.Save();
            }
            townPhotosPref = cat.CreateEntry("TownPhotos", true, null, "Each town's photo shown in place on the field during the fly-up (towns that have a placement), and what lies outside the walls left out of the town fly-up", false, false, null);
            debugPref = cat.CreateEntry("DebugLog", false, null, "Extra lines in the MelonLoader log and test files (town outline pictures, gates.txt), for bug reports and for lining up new towns", false, false, null);
            chestsPref = cat.CreateEntry("MapChests", 2, null, "Chests on the full-width map: 0 off, 1 unopened only, 2 all (opened ones grey). Separate from Masterpiece Reborn's minimap chests", false, false, null);
            clearSavedPref = cat.CreateEntry("ClearSavedMaps", false, null, "Set to true to delete everything the fly-away saved (pictures and remembered views) at the next start; it turns itself back off", false, false, null);
            if (clearSavedPref.Value) { PlaceMemory.ClearSaved(); clearSavedPref.Value = false; MelonPreferences.Save(); }
            PlaceMemory.SaveEnabled = savePicsPref.Value;
            if (PlaceMemory.SaveEnabled) MelonLogger.Msg(string.Format("map key: saving painted maps is on ({0:0.0} MB saved so far)", PlaceMemory.SavedMegabytes()));
            PatchHideShow();
            PatchClose();
            EnsureOverlay();   // also draws the chests on the map when the fly-away is off
            MelonLogger.Msg("map key: " + keyPref.Value + " / " + buttonPref.Value + ", opens with " + new[] { "standard", "the hero's map", "the fly-up" }[Opens]);
        }

        private static int ButtonIndex()
        {
            switch ((buttonPref.Value ?? "").Trim().ToLowerInvariant())
            {
                case "select": case "back": case "view": case "share": return Pad.Back;
                case "l3": return Pad.L3;
                case "r3": return Pad.R3;
                default: return -1;
            }
        }

        private static bool Pressed()
        {
            try
            {
                KeyCode key = (KeyCode)Enum.Parse(typeof(KeyCode), keyPref.Value, true);
                if (Input.GetKeyDown(key)) return true;
            }
            catch (Exception) { }
            int b = ButtonIndex();
            return b >= 0 && Pad.Pressed(b);
        }

        // The zoom takes longer the further it goes: MapZoomSeconds is the time for a 2x zoom (a town), a 5x field zoom takes
        // about 1.4 times that, a tiny one no less than 0.6 times. Timed by the clock, so the frame rate never changes it.
        private static float ZoomTime(float from, float to)
        {
            float ratio = Mathf.Abs(Mathf.Log(Mathf.Max(0.01f, from) / Mathf.Max(0.01f, to)));
            return Mathf.Max(0.1f, zoomSecondsPref.Value) * Mathf.Clamp(0.55f + 0.65f * ratio, 0.6f, 1.6f);
        }

        private static float Ease(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }

        // Open:  the game starts opening its map at once, behind the picture of the flight; the camera rises to exactly what the
        //        map will show, zoomed in on the hero; the map takes over and pulls back to its normal view as the 3D view fades.
        // Close: the map closes in on the hero as the 3D view fades back in over it; the game closes its map behind it; the
        //        camera swoops back down to where it was.
        public static void Update()
        {
            Pad.Update();
            MapChests.Tick();
            MiniChests.Tick();
            GateLog.Tick();
            TownOnField.Tick();
            float dt = Time.unscaledDeltaTime, fly = Mathf.Max(0.1f, secondsPref.Value);
            float now = Time.unscaledTime;
            stillAlpha = Mathf.MoveTowards(stillAlpha, stillTo, dt / StillFade);
            switch (state)
            {
                case State.Idle:
                    PlaceMemory.Pump();
                    WatchArrival(now);
                    if (DevTools && Input.GetKeyDown(KeyCode.F3) && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))) { scenesAgain = true; FieldPhoto.Say("The hero maps the next town or cave again, once  (Ctrl+F3)", 4f); }
                    if (Pressed() && CanOpen()) Begin();
                    break;

                case State.Mapping:
                    Track(dt);
                    if (live && Gone()) { stillTo = 0f; EndFlight(); state = State.Idle; break; }
                    if (!TickMapping(dt))
                    {
                        if (byHands) IntoTheMap(); else { riseFrom = cur; state = State.Rising; t = 0f; }
                    }
                    break;

                case State.HoverOut:                        // standard: the live map fades away
                    alpha -= dt / 0.25f;
                    if (alpha <= 0f || Gone()) { EndFlight(); state = State.Idle; }
                    break;

                case State.HandsClosing:
                    if (live && Gone()) { stillTo = stillAlpha = 0f; EndFlight(); state = State.Idle; break; }
                    if (stillAlpha >= 1f) OutOfTheMap();
                    break;

                case State.HandsOut:
                    TickHandsOut(dt);
                    break;

                case State.Rising:
                    t = Mathf.Min(1f, t + dt / fly);
                    if (holding && t > 0.3f) EndMapping();
                    // First visit to a place whose view cannot be worked out in advance: wait about half way up for the real view,
                    // so any correction happens early and gently, not near the top.
                    if (!live && !exact && !geo.Painted && !knownPlace && Time.unscaledTime - openStamp < 3f) t = Mathf.Min(t, 0.5f);
                    Track(dt);
                    Show(CamPose.Fly(riseFrom, live ? Hover(0f) : geo.Meet(shown), t));
                    if (t >= 1f) { state = live ? State.Hover : State.Meeting; stamp = now; }
                    if (live && Gone()) { EndFlight(); state = State.Idle; }
                    break;

                case State.Hover:
                    TickTour();
                    if (Gone()) { EndFlight(); state = State.Idle; break; }
                    if (homing >= 0f)
                    {
                        homing = Mathf.Min(1f, homing + dt / homeTime);
                        HomeLive(Ease(homing));
                        Show(Hover(0f));
                        if (homing >= 1f) { homing = -1f; stillTo = 1f; state = State.HandsClosing; }
                        break;
                    }
                    if (Pressed() || Input.GetKeyDown(KeyCode.Escape) || Pad.Pressed(Pad.B))
                    {
                        if (tourAt < 0 && byHands && stillRt != null) { if (!StartHomeLive()) { stillTo = 1f; state = State.HandsClosing; } }
                        else if (tourAt < 0 && Opens == 0) state = State.HoverOut;
                        else StartFall(false);
                        break;
                    }
                    alpha = Mathf.Min(1f, alpha + dt / 0.25f);
                    Show(Hover(dt));
                    break;

                case State.Meeting:
                    Track(dt);
                    fillMr = exact ? MrMap.Instance() : null;
                    Show(geo.Meet(shown));
                    fillMr = null;
                    if (exact && now - exactSince > 0.12f && readyFrames >= 5)
                    {
                        lastMeet = cur; haveLastMeet = true;
                        k = 0f; state = State.Blending;
                        MelonLogger.Msg(string.Format("map key: the map takes over {0:0.00} s after the press, zooming out {1:0.00} -> {2:0.00}", now - openStamp, zs, z0));
                    }
                    else if (BridgeMod.RealMapOpen)
                    {
                        if (mapSince < 0f) mapSince = now;
                        object other; bool otherWorld;
                        bool mismatch = MrMap.Ready(out other, out otherWorld) && otherWorld != geo.World;   // e.g. the World view in a town
                        bool mrOff = mismatch || !MrMap.Active() && now - mapSince > Mathf.Max(0f, settlePref.Value);
                        if (mrOff || now - mapSince > 6f)
                        {
                            MelonLogger.Msg("map key: no full-width map to line up with" + (mrOff ? "" : " (it did not get ready in 6 s)") + "; crossfading");
                            lastMeet = cur; haveLastMeet = true;
                            state = State.FadingIn;
                        }
                    }
                    else if (now > openDeadline)
                    {
                        MelonLogger.Msg("map key: the game did not open its map");
                        StartFall(false);
                    }
                    break;

                case State.Blending:
                {
                    object mr; bool world;
                    if (!MrMap.Ready(out mr, out world)) { EndFlight(); state = State.Open; ReleaseField(); break; }
                    k = Mathf.Min(1f, k + dt / ZoomTime(zs, z0));
                    float e = Ease(k);
                    MrMap.Drive(mr, Mathf.Exp(Mathf.Lerp(Mathf.Log(zs), Mathf.Log(z0), e)), MarkerXY(mr, world));
                    MapView v; float upm;
                    fillMr = mr;
                    if (MrMap.Read(mr, world, geo.HeroMu, out v, out upm)) Show(geo.Meet(v)); else Show(cur);
                    fillMr = null;
                    alpha = 1f - Ease(k / 0.75f);
                    if (k >= 1f)
                    {
                        MrMap.Drive(mr, z0, MarkerXY(mr, world));
                        EndFlight();
                        state = State.Open;
                        ReleaseField();
                    }
                    break;
                }

                case State.FadingIn:
                    Show(cur);
                    alpha -= dt / FadeSeconds;
                    if (alpha <= 0f) { EndFlight(); state = State.Open; ReleaseField(); }
                    break;

                case State.Open:
                    TickViews(dt);
                    if (!BridgeMod.RealMapOpen)
                    {
                        settle = homing = -1f;
                        switching = false; snapOn = false;
                        // Closed some way we did not catch: show where the map met the camera at once and come down from there.
                        if (byHands && stillRt != null && geo != null) { stillAlpha = stillTo = 1f; OutOfTheMap(); }
                        else if (Opens == 2 && haveLastMeet && MakeCamera()) { cur = lastMeet; alpha = 1f; StartFall(true); }
                        else state = State.Idle;
                        break;
                    }
                    if (homing >= 0f) { TickHome(dt); break; }
                    if (settle >= 0f) TickSettle(dt);
                    if (Pressed() && !(switching && swCloseAfter)) BeginClose();
                    break;

                case State.Gathering:
                {
                    object mr; bool world;
                    if (!MrMap.Ready(out mr, out world)) { snapOn = false; alpha = 1f; lastMeet = cur; CloseGameMap(); StartFall(true); break; }
                    k = Mathf.Min(1f, k + dt / (ZoomTime(gatherZ, zs) * gatherPace));
                    float e = Ease(k);
                    float gz = Mathf.Exp(Mathf.Lerp(Mathf.Log(gatherZ), Mathf.Log(zs), e));
                    MrMap.Drive(mr, gz, Vector2.Lerp(gatherC, MarkerXY(mr, world), e));
                    TickSnapFade();
                    MapView v; float upm;
                    fillMr = mr;
                    if (MrMap.Read(mr, world, geo.HeroMu, out v, out upm)) Show(geo.Meet(v)); else Show(cur);
                    fillMr = null;
                    alpha = Ease((k - 0.2f) / 0.8f);
                    if (k >= 1f)
                    {
                        alpha = 1f; lastMeet = cur; haveLastMeet = true;
                        CloseGameMap(); StartFall(true);
                    }
                    break;
                }

                case State.FadingOut:
                    Show(cur);
                    alpha += dt / FadeSeconds;
                    if (alpha >= 1f) { alpha = 1f; CloseGameMap(); StartFall(true); }
                    break;

                case State.Falling:
                {
                    t = Mathf.Max(0f, t - dt / fly);
                    Show(CamPose.Fly(gamePose, fallFrom, t));
                    string detail;
                    bool back = !BridgeMod.RealMapOpen && (live || GameApi.PlayerFree(out detail) || now - stamp > 6f);
                    if (back && !live && t > 0f) Pause(true);   // the hero stays put until the camera is home
                    if (back && t <= 0f) { EndFlight(); state = State.Idle; }
                    else if (BridgeMod.RealMapOpen && closing && now - stamp > 4f) { MelonLogger.Msg("map key: the map did not close"); EndFlight(); state = State.Open; }
                    break;
                }
            }
        }

        private static float openStamp, arrivalCheck;
        private static string arrivalKey;

        // Arriving in a place (or a new part of the field): read its saved painted map in the background, so it is ready
        // before the first press. Checked twice a second while the hero can walk.
        private static void WatchArrival(float now)
        {
            if (!PlaceMemory.SaveEnabled || now < arrivalCheck) return;
            arrivalCheck = now + 0.5f;
            try
            {
                string detail;
                if (!GameApi.PlayerFree(out detail) || GameApi.InBattle()) return;
                string key = MapGeo.PictureKeyNow();
                if (key == null || key == arrivalKey) return;
                arrivalKey = key;
                PlaceMemory.Preload(key);
            }
            catch (Exception) { }
        }
        private static bool closing;

        // Only while the hero could walk: not in a fight, a menu, a talk or a cutscene.
        internal static bool CanOpen()
        {
            string detail;
            if (FieldPhoto.Running || TownOnField.FlyTestOn || BridgeMod.RealMapOpen || GameApi.InBattle() || !GameApi.PlayerFree(out detail)) return false;
            return FieldGui() != null;
        }

        private static UnityEngine.Object FieldGui()
        {
            Type t2 = GameApi.Find("FieldGUIManager");
            return t2 != null ? UnityEngine.Object.FindObjectOfType(t2) : null;
        }

        private static void Begin()
        {
            townIconsChecked = false; lastTownVp = new Vector2(0.5f, 0.5f); townSnapValid = false; swFadeIn = false;
            openStamp = Time.unscaledTime;
            haveLastMeet = false;
            geo = null;
            DropBackdrop();
            DropShot();
            live = false;
            byHands = Opens == 1; quick = false; stillAlpha = stillTo = 0f;
            if (Opens != 0 || mapShowsPref.Value == 1)
            {
                string why = null;
                try { geo = MapGeo.Build(out why); } catch (Exception e) { why = (e.InnerException ?? e).Message; }
                if (geo == null) MelonLogger.Msg("map key: no fly-away (" + why + ")");
            }
            live = geo != null && mapShowsPref.Value == 1 && geo.Kind != "dungeon";
            settle = homing = -1f;
            MrMap.SetTownZoom(WholeTown());
            if (geo != null && geo.World && (Opens != 0 || live) && FieldPhoto.ShouldMap())
            {
                MelonLogger.Msg("map key: this land isn't mapped yet: the hero maps it first");
                geo = null; live = false;
                FieldPhoto.Request();
                FieldPhoto.Say("New land: mapping it for the first time. This happens once.", 5f);
                return;
            }
            if (geo == null || Opens == 0 && !live || !MakeCamera()) { geo = null; live = false; byHands = false; OpenGameMap(); return; }
            Transform h = GameApi.HeroTransform();
            if (h != null) heroH = HeroHeight(h);
            haveShown = exact = false;
            readyFrames = 0;
            mapSince = -1f;
            t = 0f;
            alpha = 1f;
            state = State.Rising;
            groundFromMemory = false;
            knownPlace = PlaceMemory.Get(geo.Key) != null;
            PlaceMemory.Picture pic = PlaceMemory.LoadNow(geo.PictureKey);
            // 0.37.0: up to now this picture was taken a little too close and lacked the painting's top or bottom. The map opens behind us: again.
            if (pic != null && !live && !geo.World && MrMap.Active() && !HoldsAll(pic)) { PlaceMemory.Forget(geo.PictureKey); pic = null; }
            // The live map has the land itself; the painted map only where there is none to show.
            bool land = live && (geo.World ? FieldPhoto.Made : TownOnField.LandReady);
            if (pic != null && !land && PictureCovers(pic))
            {
                groundFromMemory = LayGround(pic.Tex, pic.View, true);
            }
            MelonLogger.Msg("map key: flying up (" + geo.Kind + (PlaceMemory.Get(geo.Key) != null ? ", place known" : ", first visit") + (groundFromMemory ? ", painted map ready" : "") + ")");
            if (geo.Kind != "dungeon") SkyAll.Take(MainCamera());
            if (geo.Kind == "town") FieldBlocks.Prepare();       // so nothing of the town is left out behind the game's camera
            try { FindSkies(); } catch (Exception) { skies.Clear(); }
            try { FindWaters(); } catch (Exception e) { waters.Clear(); MelonLogger.Msg("map key: water search failed: " + e.Message); }
            if (live)
            {
                // The game's map stays shut and the world goes on; only the hero stands still and no fight starts.
                if (tourAt >= 0) EndTour();             // he closed the map in the middle of one
                hoverPan = Vector3.zero; hoverTurn = hoverTurnWant = hoverTip = hoverTipWant = 0f; hoverSet = false; hoverMap = GameApi.MapNo();
                KeyHold.Set(true);
                FieldKeep.BlockFights();
                FieldKeep.NoFights = true;
            }
            riseFrom = gamePose;
            Show(gamePose);
            string area = geo.Kind == "dungeon" ? "dungeon" + GameApi.MapNo() : geo.Key;      // a cave once, whatever the floor
            // 0.32.0 (cloudhaacker): also when the live map is asked for before the land is there. He draws until it is, or for a few seconds.
            waitLand = live && TownOnField.Kept.Waiting;
            bool firstTime = !geo.World && (scenesAgain || !PlaceMemory.Mapped(area));
            if (Opens == 0)
            {
                // Standard with the live map: no flight and no scene, it fades in.
                Track(0f);
                Show(Hover(0f));
                state = State.Hover; t = 1f; alpha = 0f; stamp = Time.unscaledTime;
                return;
            }
            if (firstTime || waitLand || byHands)
            {
                if (!geo.World && firstTime) scenesAgain = false;
                mappingNew = firstTime; quick = byHands && !firstTime && !waitLand;
                BeginMapping(area);
            }
            if (!live) OpenGameMap();   // the game builds its map while we fly
        }

        // ---- the first time in a town or cave (0.21.0, cloudhaacker's idea): the hero takes out his map, it draws itself, and the
        // flight goes up from there. The game opens its map behind our picture meanwhile, as in every flight, and that is where the
        // drawing comes from. The map key or Esc goes straight up. ----
        private const float MapPace = 1.45f, DrawTime = 1f, MapMost = 7f;
        private static CamPose riseFrom;
        private static bool scenesAgain;                    // Ctrl+F3, with MapCamera installed: to look at the scene again
        private static bool holding, waitLand, mappingNew, byHands, quick, skipped;
        private static float mapK, mapBegan, drawFrom;
        private static RenderTexture page;
        private static Material pageInk;

        private static void BeginMapping(string area)
        {
            if (!geo.World && !quick) PlaceMemory.SetMapped(area);
            skipped = false;
            try
            {
                HeroLook.Begin();
                mapK = 0f; mapBegan = Time.unscaledTime; drawFrom = -1f; holding = true;
                state = State.Mapping;
                if (quick) MelonLogger.Msg("map key: over his shoulder at the map in his hands");
                else MelonLogger.Msg("map key: " + area + " " + (mappingNew ? "isn't mapped yet: the hero maps it first" : "is still loading: the hero draws until it is there"));
            }
            catch (Exception e) { EndMapping(); MelonLogger.Msg("map key: no mapping scene: " + (e.InnerException ?? e).Message); }
        }

        // False when it is time to fly.
        private static bool TickMapping(float dt)
        {
            float now = Time.unscaledTime;
            if (now - mapBegan > 0.3f && (Pressed() || Input.GetKeyDown(KeyCode.Escape))) skipped = true;
            // Into the map itself only once there is one behind the picture.
            bool up = !byHands || MapThere(now);
            if (up && (skipped || now - mapBegan > MapMost)) return false;
            try
            {
                mapK = Mathf.Min(HeroLook.There, mapK + dt * (quick ? HandsPace : MapPace));
                TakeShot();
                Rect uv, at;
                Texture draw = PagePicture(out uv, out at);
                if (live && liveShot == null && shotFrames < 60 && !(waitLand && TownOnField.Kept.Waiting)) draw = null;      // it comes in a moment
                if ((draw != null || waitLand) && drawFrom < 0f && mapK >= HeroLook.There * 0.8f) drawFrom = now;
                bool still = waitLand && TownOnField.Kept.Waiting;
                float drawnSoFar = drawFrom < 0f ? 0f : (now - drawFrom) / DrawTime;
                if (still) { drawFrom = drawFrom < 0f ? drawFrom : Mathf.Max(drawFrom, now - DrawTime * 0.7f); drawnSoFar = Mathf.Min(drawnSoFar, 0.7f); }      // the last part when it is there
                if (quick && draw != null) drawnSoFar = 1f;             // he has this one already
                DrawPage(draw, uv, at.width / at.height, drawnSoFar);
                HeroLook.HoldStill();
                HeroLook.Show(mapK, page, at, flyCam, gamePose);
                RenderOurs(backdropGo != null && backdropGo.activeSelf);
                cur = CamPose.Of(flyCam);
                if (quick) return mapK < HeroLook.There || !up || draw == null && now - mapBegan < 2.5f;
                return !up || mapK < HeroLook.There || drawFrom < 0f || still || now - drawFrom < DrawTime + 0.35f;
            }
            catch (Exception e) { MelonLogger.Msg("map key: mapping scene: " + (e.InnerException ?? e).Message); return false; }
        }

        // ---- the hero's map (0.35.0, cloudhaacker's second way to open it): the same scene, short, on his finished map; from there straight
        // into the map that opens, and on closing the same way out again. A still of the page lies over the change. ----
        private const float StillFade = 0.35f;
        private static float HandsPace { get { return 2.6f * 1.1f / Mathf.Clamp(secondsPref.Value, 0.5f, 2.5f); } }
        private static RenderTexture stillRt;
        private static float stillAlpha, stillTo;

        // The game's map is up behind our picture (with Masterpiece Reborn's: and read, which also takes its picture for the page).
        private static bool MapThere(float now)
        {
            if (live) return true;
            if (!BridgeMod.RealMapOpen)
            {
                if (now <= openDeadline) return false;
                MelonLogger.Msg("map key: the game did not open its map");
                return true;
            }
            return readyFrames >= (geo.World ? 8 : 5) || now - openStamp > 3f;
        }

        private static void IntoTheMap()
        {
            if (!live && !BridgeMod.RealMapOpen) { stillTo = 0f; EndFlight(); state = State.Idle; return; }
            if (stillRt == null || stillRt.width != flyRt.width || stillRt.height != flyRt.height)
            {
                if (stillRt != null) { stillRt.Release(); UnityEngine.Object.Destroy(stillRt); }
                stillRt = new RenderTexture(flyRt.width, flyRt.height, 0, RenderTextureFormat.ARGB32) { hideFlags = HideFlags.HideAndDontSave };
            }
            Graphics.Blit(flyRt, stillRt);
            stillAlpha = 1f; stillTo = 0f;
            EndMapping();
            stamp = Time.unscaledTime;
            MelonLogger.Msg(string.Format("map key: into the map {0:0.00} s after the press", Time.unscaledTime - openStamp));
            if (live) { t = 1f; alpha = 1f; Show(Hover(0f)); state = State.Hover; return; }
            object mr; bool world;
            if (readyFrames > 0 && MrMap.Ready(out mr, out world) && world == geo.World)
            {
                if (world && worldShot != null) { MrMap.Drive(mr, zFull, cFull); settle = 0f; }
                else MrMap.Drive(mr, z0, MarkerXY(mr, world));
            }
            lastMeet = geo.Meet(shown); haveLastMeet = haveShown;
            EndFlight();
            state = State.Open;
            ReleaseField();
        }

        // The page lies over the map again: behind it the game's map closes, and the camera goes back the way it came.
        private static void OutOfTheMap()
        {
            try
            {
                if (flyCam == null && !MakeCamera()) throw new Exception("no camera");
                if (!live) FieldBackOn();
                HeroLook.Begin();
                holding = true; mapK = HeroLook.There; stamp = Time.unscaledTime;
                state = State.HandsOut;
                DrawHandsOut();
                alpha = 1f; stillTo = 0f;
            }
            catch (Exception e)
            {
                MelonLogger.Msg("map key: no way out over his shoulder: " + (e.InnerException ?? e).Message);
                stillTo = 0f; EndFlight(); state = State.Idle;
            }
            if (!live && BridgeMod.RealMapOpen) CloseGameMap();
        }

        // What is on his page: the painted map; with the live map the town's photo from above. One of the two if the other is missing.
        // 0.36.0: with uv, the part of it that the map will show when it has settled, and at, where that will be on the screen, so that the page
        // holds all of the map and turns into it without a jump.
        private static Texture PagePicture(out Rect uv, out Rect at)
        {
            if (!live && geo.World && MrMap.Active())
            {
                // 0.37.0 (cloudhaacker): on the field the whole world is on his page; the map shows it all and then goes to him by itself.
                uv = new Rect(0f, 0f, 1f, 1f);
                at = PaintedAt(1f);
                if (worldShot != null) Crop(worldView, worldView, worldMin, worldMax, out uv, out at);
                return worldShot;
            }
            uv = new Rect(0f, 0f, 1f, 1f);
            at = new Rect(0f, 0f, Screen.width, Screen.height);
            if (live) { if (liveShot != null) return liveShot; }
            else at = PaintedAt(geo.Painted ? 640f / 510f : 4f / 3f);
            PlaceMemory.Picture pic = PlaceMemory.GetPicture(geo.PictureKey);
            if (pic == null || pic.Tex == null)
            {
                Texture photo = geo.Kind == "town" ? TownOnField.PhotoOf(GameApi.MapNo()) : null;
                if (photo != null) uv = Middle(photo, at.width / at.height);
                return photo;
            }
            if (live) { uv = Middle(pic.Tex, at.width / at.height); return pic.Tex; }
            PlaceMemory.Memo m = PlaceMemory.Get(geo.Key);
            Vector2 min = new Vector2(-1e6f, -1e6f), max = -min;
            if (m != null && m.HasBounds) { min = m.BMin; max = m.BMax; }
            if (!Crop(Guess(1f, true), pic.View, min, max, out uv, out at)) uv = Middle(pic.Tex, at.width / at.height);
            return pic.Tex;
        }

        // Of the picture h, what the view v shows of the painting between min and max (uv), and where on the screen that is (at).
        private static bool Crop(MapView v, MapView h, Vector2 min, Vector2 max, out Rect uv, out Rect at)
        {
            uv = new Rect(0f, 0f, 1f, 1f);
            at = PaintedAt(4f / 3f);
            float x0 = Mathf.Max(v.C.x - v.HalfW, h.C.x - h.HalfW), x1 = Mathf.Min(v.C.x + v.HalfW, h.C.x + h.HalfW), y0 = Mathf.Max(v.C.y - v.HalfH, h.C.y - h.HalfH), y1 = Mathf.Min(v.C.y + v.HalfH, h.C.y + h.HalfH);
            x0 = Mathf.Max(x0, min.x); x1 = Mathf.Min(x1, max.x); y0 = Mathf.Max(y0, min.y); y1 = Mathf.Min(y1, max.y);
            if (x1 - x0 < v.HalfW * 0.1f || y1 - y0 < v.HalfH * 0.1f) return false;
            uv = Rect.MinMaxRect((x0 - h.C.x) / (2f * h.HalfW) + 0.5f, (y0 - h.C.y) / (2f * h.HalfH) + 0.5f, (x1 - h.C.x) / (2f * h.HalfW) + 0.5f, (y1 - h.C.y) / (2f * h.HalfH) + 0.5f);
            float tall = Screen.height * v.G, top = tall * (0.5f - (y1 - v.C.y) / (2f * v.HalfH)), low = tall * (0.5f - (y0 - v.C.y) / (2f * v.HalfH));
            at = Rect.MinMaxRect(Screen.width * (0.5f + (x0 - v.C.x) / (2f * v.HalfW)), top, Screen.width * (0.5f + (x1 - v.C.x) / (2f * v.HalfW)), low);
            return true;
        }

        // ---- 0.37.0 (cloudhaacker): always the whole town or cave, in every way of opening; from his hands on the field the whole world
        // first, then to him by itself. Closing goes back to that view before he puts the map away. ----
        private static RenderTexture worldShot;             // kept for the next time, and taken again each time
        private static MapView worldView;
        private static Vector2 worldMin, worldMax, cFull, homeC;
        private static float zFull = 1f, settle = -1f, homing = -1f, homeZ, homeTime;
        private static Vector3 homePan;
        private static float homeTurn, homeTip, homeRise;
        private const float SettleHold = 0.9f, SettleTime = 1.6f;

        // The zoom at which the whole painting fits in the picture.
        private static float WholeTown()
        {
            float w = 640f, h = 510f, aspect = Screen.width / Mathf.Max(1f, Screen.height * (1f - MapGeo.FooterShare()));
            PlaceMemory.Memo m = geo != null && !geo.World ? PlaceMemory.Get(geo.Key) : null;
            if (m != null && m.HasBounds) { w = m.BMax.x - m.BMin.x; h = m.BMax.y - m.BMin.y; aspect = m.KW / m.KH; }
            return Mathf.Clamp(Mathf.Min(1f, w / (aspect * h)), 0.5f, 12f);
        }

        private static bool HoldsAll(PlaceMemory.Picture pic)
        {
            PlaceMemory.Memo m = PlaceMemory.Get(geo.Key);
            if (m == null || !m.HasBounds) return true;
            MapView v = pic.View;
            return v.C.y + v.HalfH > m.BMax.y - 3f && v.C.y - v.HalfH < m.BMin.y + 3f && v.C.x + v.HalfW > m.BMax.x - 3f && v.C.x - v.HalfW < m.BMin.x + 3f;
        }

        private static void TakeWorld(object mr)
        {
            try
            {
                Texture pic = MrMap.Picture(mr);
                if (pic == null || worldView.HalfW <= 0f || !MrMap.BoundsMu(mr, true, geo.HeroMu, out worldMin, out worldMax)) return;
                if (worldShot != null && (worldShot.width != pic.width || worldShot.height != pic.height)) { worldShot.Release(); UnityEngine.Object.Destroy(worldShot); worldShot = null; }
                if (worldShot == null) worldShot = new RenderTexture(pic.width, pic.height, 0, RenderTextureFormat.ARGB32) { hideFlags = HideFlags.HideAndDontSave };
                Graphics.Blit(pic, worldShot);
            }
            catch (Exception e) { MelonLogger.Msg("map key: no picture of the whole world: " + (e.InnerException ?? e).Message); }
        }

        // From one view to another so that the spot in the middle neither runs ahead nor lags: it moves as the view's size does.
        private static float Along(float za, float zb, float z, float k) { float d = 1f / zb - 1f / za; return Mathf.Abs(d) < 0.02f / za ? k : Mathf.Clamp01((1f / z - 1f / za) / d); }
        private static void DriveBetween(object mr, float za, Vector2 ca, float zb, Vector2 cb, float k)
        {
            float z = Mathf.Exp(Mathf.Lerp(Mathf.Log(za), Mathf.Log(zb), k));
            MrMap.Drive(mr, z, Vector2.Lerp(ca, cb, Along(za, zb, z, k)));
        }

        private static void TickSettle(float dt)
        {
            object mr; bool world;
            if (switching || !MrMap.Ready(out mr, out world) || world != geo.World) { settle = -1f; return; }
            settle += dt;
            float k = Ease((settle - SettleHold) / SettleTime);
            DriveBetween(mr, zFull, cFull, z0, MarkerXY(mr, world), k);
            if (k >= 1f) settle = -1f;
        }

        private static bool StartHome(object mr)
        {
            if (!exact || geo.World && worldShot == null) return false;
            homeZ = MrMap.Zoom(mr); homeC = MrMap.Center(mr);
            Bounds b = MrMap.ArtBounds(mr);
            if (!geo.World) { zFull = z0; cFull = new Vector2(b.center.x, b.center.y); }
            if (Mathf.Abs(Mathf.Log(homeZ / zFull)) < 0.02f && (homeC - cFull).magnitude < b.size.x * 0.01f) return false;
            homing = 0f; homeTime = ZoomTime(homeZ, zFull) * 0.9f;
            MelonLogger.Msg(string.Format("map key: back to the whole map first, {0:0.00} -> {1:0.00}", homeZ, zFull));
            return true;
        }

        private static void TickHome(float dt)
        {
            object mr; bool world;
            bool there = MrMap.Ready(out mr, out world) && world == geo.World;
            homing = Mathf.Min(1f, homing + dt / homeTime);
            if (there) DriveBetween(mr, homeZ, homeC, zFull, cFull, Ease(homing));
            if (there && homing < 1f) return;
            homing = -1f; stillTo = 1f; state = State.HandsClosing;
        }

        private static bool StartHomeLive()
        {
            hoverTurn = Mathf.DeltaAngle(0f, hoverTurn);
            homePan = hoverPan; homeZ = hoverZoom; homeTurn = hoverTurn; homeTip = hoverTip; homeRise = hoverRise;
            float turned = Mathf.Max(Mathf.Abs(homeTurn), Mathf.Abs(homeTip));
            if (Mathf.Abs(Mathf.Log(homeZ / hoverFirst)) < 0.02f && homePan.magnitude < 1f && turned < 1f) return false;
            homing = 0f; homeTime = Mathf.Max(ZoomTime(homeZ, hoverFirst) * 0.9f, 0.4f + turned / 180f * 0.6f);
            return true;
        }

        private static void HomeLive(float k)
        {
            hoverZoom = hoverWant = Mathf.Exp(Mathf.Lerp(Mathf.Log(homeZ), Mathf.Log(hoverFirst), k));
            hoverPan = Vector3.Lerp(homePan, Vector3.zero, Along(1f / homeZ, 1f / hoverFirst, 1f / hoverZoom, k));
            hoverTurn = hoverTurnWant = Mathf.Lerp(homeTurn, 0f, k); hoverTip = hoverTipWant = Mathf.Lerp(homeTip, 0f, k);
            hoverRise = Mathf.Lerp(homeRise, 0f, k);
        }

        private static Rect PaintedAt(float shape)
        {
            float h = Screen.height * (1f - MapGeo.FooterShare()), w = Mathf.Min(h * shape, Screen.width);
            return new Rect((Screen.width - w) / 2f, (h - w / shape) / 2f, w, w / shape);
        }

        // The middle of a picture, in this shape.
        private static Rect Middle(Texture t, float shape)
        {
            float own = t.width / (float)t.height, w = Mathf.Min(1f, shape / own), h = Mathf.Min(1f, own / shape);
            return new Rect((1f - w) / 2f, (1f - h) / 2f, w, h);
        }

        // The live map exactly as it opens, photographed once while the camera is still on its way to his hands.
        private static RenderTexture liveShot;
        private static int shotFrames;
        private static void DropShot() { if (liveShot != null) { liveShot.Release(); UnityEngine.Object.Destroy(liveShot); liveShot = null; } shotFrames = 0; }
        private static void TakeShot()
        {
            if (!live || liveShot != null || waitLand && TownOnField.Kept.Waiting || ++shotFrames < 5) return;      // the land is laid out first
            State was = state;
            try
            {
                hoverRise = 0f;
                CamPose p = Hover(0f);
                state = State.Hover;
                Show(p);
                liveShot = new RenderTexture(flyRt.width, flyRt.height, 0, RenderTextureFormat.ARGB32) { hideFlags = HideFlags.HideAndDontSave };
                Graphics.Blit(flyRt, liveShot);
            }
            finally { state = was; }
        }

        private static void DrawHandsOut()
        {
            Rect uv, at;
            Texture draw = PagePicture(out uv, out at);
            DrawPage(draw, uv, at.width / at.height, 1f);
            HeroLook.HoldStill();
            HeroLook.Show(mapK, page, at, flyCam, gamePose);
            RenderOurs(false);
            cur = CamPose.Of(flyCam);
        }

        private static void TickHandsOut(float dt)
        {
            try
            {
                string detail;
                bool back = !BridgeMod.RealMapOpen && (live || GameApi.PlayerFree(out detail) || Time.unscaledTime - stamp > 6f);
                if (live && Gone()) { stillTo = stillAlpha = 0f; EndFlight(); state = State.Idle; return; }
                if (BridgeMod.RealMapOpen && Time.unscaledTime - stamp > 4f) { MelonLogger.Msg("map key: the map did not close"); EndFlight(); state = State.Open; return; }
                if (back && !live && mapK > 0f) Pause(true);        // he stays put until the camera is home
                mapK = Mathf.Max(0f, mapK - dt * HandsPace * 1.1f);
                DrawHandsOut();
                if (back && mapK <= 0f) { EndFlight(); state = State.Idle; }
            }
            catch (Exception e)
            {
                MelonLogger.Msg("map key: the way out over his shoulder: " + (e.InnerException ?? e).Message);
                stillTo = stillAlpha = 0f; EndFlight(); state = State.Idle;
            }
        }

        // 0.36.0: the page ends exactly where the map lies, so the one turns into the other.
        private static void DrawStill()
        {
            if (stillRt == null || stillAlpha <= 0f || Event.current.type != EventType.Repaint) return;
            GUI.color = new Color(1f, 1f, 1f, Ease(stillAlpha));
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), stillRt, ScaleMode.StretchToFill, false);
            GUI.color = Color.white;
        }

        // Bare paper on which the place appears piece by piece.
        private static void DrawPage(Texture draw, Rect uv, float shape, float done)
        {
            int tall = Mathf.Clamp(Mathf.RoundToInt(1920f / shape), 480, 1920);
            if (page == null || !page.IsCreated() || Mathf.Abs(page.height - tall) > 2)
            {
                if (page != null) { page.Release(); UnityEngine.Object.Destroy(page); }
                page = new RenderTexture(1920, tall, 0, RenderTextureFormat.ARGB32) { hideFlags = HideFlags.HideAndDontSave };
                page.Create();
            }
            if (pageInk == null) pageInk = new Material(Shader.Find("Sprites/Default")) { hideFlags = HideFlags.HideAndDontSave };
            RenderTexture was = RenderTexture.active;
            RenderTexture.active = page;
            GL.PushMatrix();
            try
            {
                GL.Clear(false, true, new Color(0.87f, 0.77f, 0.56f, 1f));
                if (draw == null || done <= 0f) return;
                GL.LoadPixelMatrix(0, 1, 0, 1);
                const int Across = 8, Down = 6;
                pageInk.mainTexture = draw;
                pageInk.SetPass(0);
                GL.Begin(GL.QUADS);
                for (int j = 0; j < Down; j++)
                    for (int i = 0; i < Across; i++)
                    {
                        float turn = (i + Down - 1 - j) / (float)(Across + Down - 2) * 0.7f + (i * 7 + j * 5) % 6 * 0.02f, a = Mathf.Clamp01((done - turn) / 0.2f);
                        if (a <= 0f) continue;
                        float x0 = i / (float)Across, x1 = (i + 1f) / Across, y0 = j / (float)Down, y1 = (j + 1f) / Down;
                        GL.Color(new Color(1f, 1f, 1f, a));
                        GL.TexCoord2(uv.x + x0 * uv.width, uv.y + y0 * uv.height); GL.Vertex3(x0, y0, 0f);
                        GL.TexCoord2(uv.x + x0 * uv.width, uv.y + y1 * uv.height); GL.Vertex3(x0, y1, 0f);
                        GL.TexCoord2(uv.x + x1 * uv.width, uv.y + y1 * uv.height); GL.Vertex3(x1, y1, 0f);
                        GL.TexCoord2(uv.x + x1 * uv.width, uv.y + y0 * uv.height); GL.Vertex3(x1, y0, 0f);
                    }
                GL.End();
            }
            finally { GL.PopMatrix(); RenderTexture.active = was; }
        }

        // He puts the map away; also from every other way out.
        private static void EndMapping()
        {
            if (!holding) return;
            holding = false;
            try { HeroLook.Done(); } catch (Exception) { }
            if (page != null) { page.Release(); UnityEngine.Object.Destroy(page); page = null; }
        }

        // ---- the live map (0.20.0): the flight stays up, looking down the way the painted map does; move and zoom from there ----
        private static bool live;
        internal static bool Live { get { return live && state != State.Idle; } }
        internal static bool Hovering { get { return live && state == State.Hover; } }
        private static Vector3 hoverPan;
        private static float hoverZoom = 1f, hoverWant = 1f, hoverTurn, hoverTurnWant, hoverTip, hoverTipWant, hoverRise;
        private static int hoverMap;

        // Something went wrong: the game gets its keys and its view back.
        internal static void Abort() { if (!live && state != State.Mapping) return; EndFlight(); state = State.Idle; }

        // A story scene, a fight or another place took over.
        private static bool Gone() { return GameApi.HeroTransform() == null || GameApi.MapNo() != hoverMap || GameApi.InBattle(); }

        // P in the live map, only with MapCamera installed (0.23.2): looks round from set spots by itself and saves a picture at each in
        // UserData/DualScreenBridge/tour, so Claude can see on a picture what cloudhaacker sees in the game.
        private static readonly float[][] tourSpots =      // kept land (0 as it is), zoom, turn, tip
        {
            new[] { 1f, 1f, 0f, 0f }, new[] { 1f, 0.5f, 0f, -30f }, new[] { 1f, 0.5f, 120f, -35f }, new[] { 1f, 0.5f, 240f, -35f },
            new[] { 2f, 1f, 0f, 0f }, new[] { 2f, 0.5f, 0f, -30f }, new[] { 2f, 1f, 180f, -20f }, new[] { 2f, 2f, 0f, -35f }, new[] { 2f, 2f, 180f, -35f }, new[] { 2f, 5f, 0f, 0f }, new[] { 2f, 11f, 0f, 0f }
        };
        private static int tourAt = -1, tourMode;
        private static float tourNext;
        private static bool tourShot;
        private static string tourName = "";

        private static void TickTour()
        {
            if (!DevTools) return;
            float now = Time.unscaledTime;
            if (tourAt < 0)
            {
                if (!Input.GetKeyDown(KeyCode.P)) return;
                tourAt = 0; tourShot = true; tourNext = now; tourMode = TownOnField.Kept.Mode;
                tourName = "map" + GameApi.MapNo() + "-" + DateTime.Now.ToString("HHmmss");
            }
            if (now < tourNext) return;
            if (!tourShot)
            {
                try
                {
                    string dir = System.IO.Path.Combine(System.IO.Path.Combine(System.IO.Path.Combine(System.IO.Directory.GetParent(Application.dataPath).FullName, "UserData"), "DualScreenBridge"), "tour");
                    System.IO.Directory.CreateDirectory(dir);
                    ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(dir, tourName + "-" + (tourAt + 1).ToString("00") + "-land" + (int)tourSpots[tourAt][0] + ".png"));
                }
                catch (Exception e) { MelonLogger.Msg("tour: " + (e.InnerException ?? e).Message); EndTour(); return; }
                tourShot = true; tourNext = now + 0.35f; tourAt++;
                return;
            }
            bool town = geo != null && geo.Kind == "town";
            while (tourAt < tourSpots.Length && !town && tourSpots[tourAt][0] == 1f) tourAt++;      // the field: one round is enough
            if (tourAt >= tourSpots.Length)
            {
                EndTour();
                MelonLogger.Msg("tour: done, pictures in UserData/DualScreenBridge/tour/" + tourName);
                FieldPhoto.Say("Tour done, pictures saved", 4f);
                return;
            }
            float[] s = tourSpots[tourAt];
            if (town) TownOnField.Kept.SetMode((int)s[0]);
            hoverPan = Vector3.zero;
            hoverSet = true; hoverZoom = hoverWant = s[1]; hoverTurn = hoverTurnWant = s[2]; hoverTip = hoverTipWant = s[3];
            tourShot = false; tourNext = now + 0.8f;
        }

        private static void EndTour()
        {
            if (tourAt < 0) return;
            tourAt = -1;
            TownOnField.Kept.SetMode(tourMode);
            hoverPan = Vector3.zero;
            hoverSet = false; hoverTurn = hoverTurnWant = hoverTip = hoverTipWant = 0f;
        }

        // 0.36.0 (cloudhaacker): the live map always opens the same way, whatever he did with it last time: a town exactly as its painted map
        // shows it, the field as a view of the country around him. R3 / C goes back to that.
        private const float WholeContinent = 1600f, Around = 260f;      // half the picture's height on the ground, in metres
        private static bool hoverSet;
        private static float hoverFirst = 1f;

        // 0.27.0 (agreed with cloudhaacker): free up close, more and more from above the further out, where a flat look shows the field's
        // flaws (trees standing in the air, filled spots, the edge of the sea). half: half the picture's height on the ground, in metres.
        private static float Flattest(float half)
        {
            float k = Mathf.Clamp01(Mathf.Log(Mathf.Max(1f, half) / 130f) / Mathf.Log(900f / 130f));
            return Mathf.Lerp(18f, 70f, k * k * (3f - 2f * k));
        }

        private static CamPose Hover(float dt)
        {
            CamPose p = geo.Meet(shown);
            if (dt <= 0f && state != State.Hover) hoverRise = 0f;
            // The spot of the ground in the middle of the picture, and how far off it is.
            Vector3 way = p.Rot * new Vector3(p.M02 / p.M00, p.M12 / p.M11, 1f);
            float along = way.y < -0.05f ? (geo.Hero.y - p.Pos.y) / way.y : 100f;
            Vector3 mid = p.Pos + way * along;
            if (!hoverSet)
            {
                hoverSet = true;
                hoverFirst = geo.World ? Mathf.Clamp(Around * p.M11 / Mathf.Max(1f, along), 0.05f, 50f) : 1f;
                hoverZoom = hoverWant = hoverFirst;
            }
            Vector3 right = p.Rot * Vector3.right, up = p.Rot * Vector3.up;
            right.y = up.y = 0f;
            right.Normalize(); up.Normalize();
            float down = Mathf.Asin(Mathf.Clamp(-way.normalized.y, 0f, 1f)) * Mathf.Rad2Deg;       // how steeply it looks down by itself
            if (dt > 0f)
            {
                float x = Pad.Axis(0) + (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow) ? 1f : 0f) - (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow) ? 1f : 0f);
                float y = Pad.Axis(1) + (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow) ? 1f : 0f) - (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow) ? 1f : 0f);
                bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);      // with Ctrl: the emblems' size (LiveChests)
                float closer = Pad.Axis(5) - Pad.Axis(4) + (Input.GetKey(KeyCode.X) || Input.GetKey(KeyCode.Equals) && !ctrl ? 1f : 0f) - (Input.GetKey(KeyCode.Z) || Input.GetKey(KeyCode.Minus) && !ctrl ? 1f : 0f) + Input.mouseScrollDelta.y * 0.12f / Mathf.Max(0.004f, dt);
                // Turning and tipping (0.22.0): right stick, Q/E and R/F, or the mouse with its right button held.
                float turn = Pad.Axis(2) + (Input.GetKey(KeyCode.E) ? 1f : 0f) - (Input.GetKey(KeyCode.Q) ? 1f : 0f), tip = Pad.Axis(3) + (Input.GetKey(KeyCode.F) ? 1f : 0f) - (Input.GetKey(KeyCode.R) ? 1f : 0f);
                hoverTurnWant += turn * 90f * dt;
                float tipped = -tip * 60f * dt;
                if (Input.GetMouseButton(1)) { hoverTurnWant += Input.GetAxisRaw("Mouse X") * 3f; tipped += -Input.GetAxisRaw("Mouse Y") * 2f; }
                float flattest = Flattest(along * hoverZoom / Mathf.Max(0.1f, p.M11)) - down, steepest = 89f - Mathf.Min(89f, down);
                // Tipping starts from what he sees; zooming alone leaves his own angle alone, so it comes back when he zooms in again.
                if (tipped != 0f) hoverTipWant = Mathf.Clamp(Mathf.Max(hoverTipWant, flattest) + tipped, flattest, steepest);
                // 0.26.0: out to the whole continent from the field and from a town alike (half the picture's height, in metres).
                float most = Mathf.Max(2f, WholeContinent * p.M11 / Mathf.Max(1f, along));
                hoverWant = Mathf.Clamp(hoverWant * Mathf.Exp(-closer * 1.1f * dt), Mathf.Max(5f * p.M11, 24f) / Mathf.Max(1f, along), geo.World || TownOnField.Kept.WantsAll ? most : 1.05f);       // a town alone: no further out than its picture holds
                if (Input.GetKeyDown(KeyCode.C) || Pad.Pressed(Pad.R3) && ButtonIndex() != Pad.R3)
                {
                    hoverPan = Vector3.zero; hoverWant = hoverFirst; hoverTipWant = 0f;
                    hoverTurnWant = Mathf.Round(hoverTurnWant / 360f) * 360f;
                }
                float ease = 1f - Mathf.Exp(-dt * 9f);
                hoverZoom = Mathf.Exp(Mathf.Lerp(Mathf.Log(hoverZoom), Mathf.Log(hoverWant), ease));
                hoverTurn = Mathf.Lerp(hoverTurn, hoverTurnWant, ease); hoverTip = Mathf.Lerp(hoverTip, tourAt < 0 ? Mathf.Clamp(hoverTipWant, flattest, Mathf.Max(flattest, steepest)) : hoverTipWant, ease);
                // As fast as the picture is wide, whatever the zoom.
                Vector2 move = Vector2.ClampMagnitude(new Vector2(x, y), 1f) * (along * hoverZoom / Mathf.Max(0.1f, p.M11)) * 1.1f * dt;
                Quaternion round = Quaternion.AngleAxis(hoverTurn, Vector3.up);
                hoverPan += round * (right * move.x + up * move.y);
                Bounds town;
                Vector3 kept = mid + hoverPan;
                if (geo.World || TownOnField.Kept.WantsAll)
                {
                    // 0.27.0: the middle of the picture stays on the continent, or he could lose it out at sea.
                    if (FieldFill.OnLand(mid, ref kept)) hoverPan = new Vector3(kept.x - mid.x, 0f, kept.z - mid.z);
                    else hoverPan = Vector3.ClampMagnitude(hoverPan, 2500f);
                }
                else if (TownOnField.TownBounds(hoverMap, out town))
                {
                    Vector3 to = mid + hoverPan;
                    to.x = Mathf.Clamp(to.x, town.min.x - 15f, town.max.x + 15f); to.z = Mathf.Clamp(to.z, town.min.z - 15f, town.max.z + 15f);
                    hoverPan = new Vector3(to.x - mid.x, 0f, to.z - mid.z);
                }
                else hoverPan = Vector3.ClampMagnitude(hoverPan, 120f);
                // 0.32.0 (cloudhaacker: closer to the towns): close up the middle of the picture lies on the land there, not at his own height, or
                // the camera would end up inside a hill. From further out it doesn't matter.
                Vector3 ground = mid + hoverPan;
                float rise = 0f;
                if (FieldFill.GroundAt(ref ground)) { rise = ground.y - mid.y; rise = Mathf.Sign(rise) * Mathf.Max(0f, Mathf.Abs(rise) - 3f); }
                hoverRise = Mathf.Lerp(hoverRise, rise * Mathf.Clamp01((450f - along * hoverZoom) / 250f), 1f - Mathf.Exp(-dt * 4f));
            }
            mid.y += hoverRise;
            Quaternion all = Quaternion.AngleAxis(hoverTurn, Vector3.up) * Quaternion.AngleAxis(hoverTip, right);
            p.Rot = all * p.Rot;
            p.Pos = mid + hoverPan - all * way * along * hoverZoom;
            p.Pos.y = Mathf.Max(p.Pos.y, mid.y + 6f);
            return p;
        }

        // Follows Masterpiece Reborn's map once it is up: sets it to our meeting zoom on the hero and reads back exactly what it
        // shows; until then, our guess of it.
        private static void Track(float dt)
        {
            float groundHalf = Mathf.Max(10f, heightPref.Value) * heroH * 0.5f;
            MapView target;
            object mr; bool world;
            if (BridgeMod.RealMapOpen && MrMap.Ready(out mr, out world) && world == geo.World)
            {
                MapView v; float upm;
                if (readyFrames == 0)
                {
                    z0 = geo.World ? MrMap.Zoom(mr) : MrMap.Fit(mr);
                    if (geo.World && byHands) { zFull = MrMap.Fit(mr); cFull = MrMap.ArtBounds(mr).center; z0 = Mathf.Max(z0, 2.333333f); }
                    if (MrMap.Read(mr, world, geo.HeroMu, out v, out upm)) unitsPerMu = upm;
                    // The field's painted art turns to a blur past about 2.5x its normal zoom, so the meeting never goes closer than that.
                    zs = geo.World ? Mathf.Max(z0, Mathf.Min(MrMap.ZoomFor(mr, groundHalf * geo.Dy, unitsPerMu), z0 * 2.5f)) : z0 * Mathf.Max(1f, zoomInPref.Value);
                    zs = Mathf.Clamp(zs, 0.5f, 12f);
                    MelonLogger.Msg(string.Format("map key: the map is up {0:0.00} s after the press (normal zoom {1:0.00}, meeting at {2:0.00})", Time.unscaledTime - openStamp, z0, zs));
                }
                readyFrames++;
                if (readyFrames == 2 && !groundFromMemory) HideArrow(MrMap.Cursor(mr, world));
                if (readyFrames == 3 && !groundFromMemory)
                {
                    // One frame of a wide view (the whole town or cave picture; the field at its normal zoom) under our picture,
                    // photographed next frame as the painted ground, so it covers far more than the meeting view.
                    float wide = geo.World ? z0 : Mathf.Min(z0, 0.75f);
                    MrMap.Drive(mr, wide, MarkerXY(mr, world));
                    MrMap.Read(mr, world, geo.HeroMu, out wideView, out upm);
                    target = haveShown ? shown : Guess();
                    goto Eased;
                }
                if (readyFrames == 4 && !groundFromMemory) { BuildBackdrop(mr, wideView); ShowArrow(); }
                if (readyFrames == 5 && geo.World && byHands)
                {
                    MrMap.Drive(mr, zFull, cFull);
                    if (!MrMap.Read(mr, world, geo.HeroMu, out worldView, out upm)) worldView = new MapView();
                    target = haveShown ? shown : Guess();
                    goto Eased;
                }
                if (readyFrames == 6 && geo.World && byHands) TakeWorld(mr);
                MrMap.Drive(mr, zs, MarkerXY(mr, world));
                if (MrMap.Read(mr, world, geo.HeroMu, out v, out upm))
                {
                    target = v;
                    shownExact = v;
                    if (!exact)
                    {
                        exact = true; exactSince = Time.unscaledTime;
                        try
                        {
                            var memo = new PlaceMemory.Memo { KW = v.HalfW * zs, KH = v.HalfH * zs, G = v.G };
                            memo.HasBounds = !geo.World && MrMap.BoundsMu(mr, world, geo.HeroMu, out memo.BMin, out memo.BMax);
                            PlaceMemory.Put(geo.Key, memo);
                        }
                        catch (Exception) { }
                        MapView g = Guess();
                        MelonLogger.Msg(string.Format("map key: map shows {0:0.0},{1:0.0} +-{2:0.0}x{3:0.0} (our guess {4:0.0},{5:0.0} +-{6:0.0}x{7:0.0}), picture {8:0.00} of the screen",
                            v.C.x, v.C.y, v.HalfW, v.HalfH, g.C.x, g.C.y, g.HalfW, g.HalfH, v.G));
                    }
                }
                else target = haveShown ? shown : Guess();
            }
            else target = Guess();
            Eased:
            if (!haveShown) { shown = target; haveShown = true; return; }
            float a = 1f - Mathf.Exp(-dt * 14f);
            shown.C = Vector2.Lerp(shown.C, target.C, a);
            shown.HalfW = Mathf.Exp(Mathf.Lerp(Mathf.Log(shown.HalfW), Mathf.Log(target.HalfW), a));
            shown.HalfH = Mathf.Exp(Mathf.Lerp(Mathf.Log(shown.HalfH), Mathf.Log(target.HalfH), a));
            shown.G = Mathf.Lerp(shown.G, target.G, a);
        }

        // How much closer than its normal view the map is met in towns and caves; the live map isn't met, it is the normal view (0.36.0).
        private static float Closer { get { return live ? 1f : Mathf.Max(1f, zoomInPref.Value); } }

        private static MapView Guess() { return Guess(Closer, false); }

        // normal: what the map shows when it has settled, for the page in his hands.
        private static MapView Guess(float closer, bool normal)
        {
            float groundHalf = Mathf.Max(10f, heightPref.Value) * heroH * 0.5f;
            float zoom = geo.World ? MrMap.DefaultZoom(true) : MrMap.DefaultZoom(false) * closer;
            PlaceMemory.Memo m = PlaceMemory.Get(geo.Key);
            if (m == null) return geo.Guess(zoom, groundHalf);
            // Known place: the same sums Masterpiece Reborn's map will do, so this is its exact view.
            float z0g = MrMap.DefaultZoom(geo.World);
            float zsg = geo.World ? Mathf.Max(z0g, Mathf.Min(m.KH / Mathf.Max(1e-3f, groundHalf * geo.Dy), z0g * 2.5f)) : z0g * closer;
            if (normal) zsg = exact ? z0 : z0g;
            zsg = Mathf.Clamp(zsg, 0.5f, 12f);
            var v = new MapView { HalfW = m.KW / zsg, HalfH = m.KH / zsg, G = m.G, C = geo.HeroMu };
            if (m.HasBounds)
            {
                Vector2 mid = (m.BMin + m.BMax) * 0.5f;
                v.C.x = 2f * v.HalfW >= m.BMax.x - m.BMin.x ? mid.x : Mathf.Clamp(v.C.x, m.BMin.x + v.HalfW, m.BMax.x - v.HalfW);
                v.C.y = 2f * v.HalfH >= m.BMax.y - m.BMin.y ? mid.y : Mathf.Clamp(v.C.y, m.BMin.y + v.HalfH, m.BMax.y - v.HalfH);
            }
            return v;
        }

        private static Vector2 MarkerXY(object mr, bool world)
        {
            Transform m = MrMap.Cursor(mr, world);
            return m != null ? new Vector2(m.position.x, m.position.y) : MrMap.Center(mr);
        }

        // Our camera, drawn over everything (OnGUI) from a picture, so it can fade over the game's map.
        private static bool MakeCamera()
        {
            Camera main = MainCamera();
            if (main == null) { MelonLogger.Msg("map key: no fly-away (no game camera)"); return false; }
            if (state == State.Idle) { gamePose = CamPose.Of(main); mainNear = main.nearClipPlane; mainFar = main.farClipPlane; }
            EnsureOverlay();
            if (flyGo == null)
            {
                flyGo = new GameObject("MapHaacksFlyAway");
                flyCam = flyGo.AddComponent<Camera>();
            }
            flyCam.CopyFrom(main);
            ownClear = main.clearFlags;
            CharaLight.Shadows(main, flyCam);
            flyCam.rect = new Rect(0, 0, 1, 1);
            flyCam.orthographic = false;
            flyCam.layerCullDistances = new float[32];
            flyCam.depth = -50f;
            flyCam.enabled = false;   // drawn by hand into flyRt, shown by OnGUI
            int w = Mathf.Max(64, Screen.width), hgt = Mathf.Max(64, Screen.height);
            if (flyRt == null || flyRt.width != w || flyRt.height != hgt)
            {
                if (flyRt != null) { flyRt.Release(); UnityEngine.Object.Destroy(flyRt); }
                flyRt = new RenderTexture(w, hgt, 24, RenderTextureFormat.ARGB32);
                flyRt.antiAliasing = 2;
            }
            flyCam.targetTexture = flyRt;
            return true;
        }

        // The map's picture laid flat on the ground under the scene (a grid, so the town painting's perspective is undone
        // properly), so wherever the scene has nothing (outside a town, below a cave floor, beyond the field's draw distance)
        // the camera sees the painted map, for the whole flight and fall. Taken from Masterpiece Reborn's map picture at the
        // meeting zoom; opaque geometry covers it, since it is drawn after it and only where nothing is in front.
        private static GameObject backdropGo;
        private static Texture2D backdropTex;
        private static Material backdropMat, tableMat;
        private static readonly Color TableColor = new Color(0.22f, 0.15f, 0.09f, 1f);

        private static bool groundFromMemory, knownPlace;
        private static float groundAlpha = 1f, groundSince;

        // The field picture covers only the land around where it was taken; it is used again while the hero is well inside it.
        private static bool PictureCovers(PlaceMemory.Picture pic)
        {
            if (!geo.World) return true;
            Vector2 d = geo.HeroMu - pic.View.C;
            return Mathf.Abs(d.x) < pic.View.HalfW * 0.5f && Mathf.Abs(d.y) < pic.View.HalfH * 0.5f;
        }

        // 0.10.6: the hero's arrow is hidden on Masterpiece Reborn's map for the two frames around the painted-map photo, so the
        // saved picture is the map alone (our view covers MR's map then, so the arrow never visibly blinks).
        private static readonly System.Collections.Generic.List<Behaviour> arrowOff = new System.Collections.Generic.List<Behaviour>();
        private static readonly System.Collections.Generic.List<Renderer> arrowROff = new System.Collections.Generic.List<Renderer>();

        private static void HideArrow(Transform mark)
        {
            ShowArrow();
            if (mark == null) return;
            try
            {
                foreach (Renderer r in mark.GetComponentsInChildren<Renderer>(false)) if (r.enabled) { r.enabled = false; arrowROff.Add(r); }
                foreach (Behaviour b in mark.GetComponentsInChildren<Behaviour>(false))
                {
                    for (Type t = b.GetType(); t != null; t = t.BaseType)
                        if (t.Name == "UIWidget") { if (b.enabled) { b.enabled = false; arrowOff.Add(b); } break; }
                }
            }
            catch (Exception) { }
        }

        private static void ShowArrow()
        {
            foreach (Behaviour b in arrowOff) if (b != null) b.enabled = true;
            foreach (Renderer r in arrowROff) if (r != null) r.enabled = true;
            arrowOff.Clear();
            arrowROff.Clear();
        }

        private static void BuildBackdrop(object mr, MapView v)
        {
            try
            {
                RenderTexture rt = MrMap.Picture(mr) as RenderTexture;
                if (rt == null || geo == null) return;
                RenderTexture was = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
                RenderTexture.active = was;
                // The black around the map picture (outside the artwork) is made see-through, so the table (or the cave's dark)
                // shows there instead of a black frame.
                Color32[] px = tex.GetPixels32();
                for (int i = 0; i < px.Length; i++)
                {
                    Color32 c = px[i];
                    c.a = (byte)(c.r + c.g + c.b < 24 ? 0 : 255);
                    px[i] = c;
                }
                tex.SetPixels32(px);
                tex.Apply(false, false);
                tex.wrapMode = TextureWrapMode.Clamp;
                PlaceMemory.PutPicture(geo.PictureKey, tex, v);
                PlaceMemory.Save(geo.PictureKey, tex, v);
                LayGround(tex, v, false);
            }
            catch (Exception e) { MelonLogger.Msg("map key: painted ground failed: " + (e.InnerException ?? e).Message); }
        }

        // Lays a map picture on the ground; at once (from memory, before the flight shows) or fading in over a quarter second.
        private static bool LayGround(Texture2D tex, MapView v, bool atOnce)
        {
            try
            {
                DropBackdrop();
                backdropTex = tex;
                groundAlpha = atOnce ? 1f : 0f;
                groundSince = Time.unscaledTime;

                float y = geo.Hero.y;
                const int N = 24;
                var verts = new Vector3[(N + 1) * (N + 1)];
                var uvs = new Vector2[verts.Length];
                var ok = new bool[verts.Length];
                for (int j = 0; j <= N; j++)
                    for (int i = 0; i <= N; i++)
                    {
                        float u = i / (float)N, w = j / (float)N;
                        int n = j * (N + 1) + i;
                        Vector2 mu = new Vector2(v.C.x + (2f * u - 1f) * v.HalfW, v.C.y + (2f * w - 1f) * v.HalfH);
                        ok[n] = geo.Ground(mu, y, out verts[n]);
                        uvs[n] = new Vector2(u, w);
                    }
                var tris = new System.Collections.Generic.List<int>();
                for (int j = 0; j < N; j++)
                    for (int i = 0; i < N; i++)
                    {
                        int a = j * (N + 1) + i, b = a + 1, c = a + N + 1, d = c + 1;
                        if (!ok[a] || !ok[b] || !ok[c] || !ok[d]) continue;
                        tris.AddRange(new[] { a, c, b, b, c, d, a, b, c, b, d, c });   // both sides
                    }
                if (tris.Count == 0) { MelonLogger.Msg("map key: no painted ground (the picture never meets the ground)"); return false; }
                var mesh = new Mesh();
                mesh.vertices = verts; mesh.uv = uvs; mesh.triangles = tris.ToArray();
                mesh.RecalculateBounds();
                if (backdropMat == null)
                {
                    Shader sh = Shader.Find("Unlit/Transparent") ?? Shader.Find("Unlit/Texture") ?? Shader.Find("Sprites/Default");
                    if (sh == null) { MelonLogger.Msg("map key: no shader for the painted ground"); return false; }
                    backdropMat = new Material(sh);
                }
                backdropMat.mainTexture = backdropTex;
                if (tableMat != null) tableMat.color = Table();
                // Drawn before anything else and writing no depth, so every bit of the scene covers it whatever its height
                // (no flicker where the ground dips below it); the table is drawn first of all.
                backdropMat.renderQueue = 999;
                backdropGo = new GameObject("MapHaacksBackdrop");
                backdropGo.layer = 0;
                backdropGo.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr2 = backdropGo.AddComponent<MeshRenderer>();
                mr2.sharedMaterial = backdropMat;
                mr2.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr2.receiveShadows = false;
                // The table the map lies on: a wide plain board under it, so nothing past the picture's edge is empty (not in caves,
                // where the cave's own dark is kept around the map).
                if (geo.Kind != "dungeon")
                {
                if (tableMat == null)
                {
                    tableMat = new Material(backdropMat.shader);
                    tableMat.mainTexture = Texture2D.whiteTexture;
                    tableMat.color = Table();
                    tableMat.renderQueue = 998;
                }
                Bounds bb = mesh.bounds;
                float half = Mathf.Max(bb.extents.x, bb.extents.z) * 12f + 500f;
                var tmesh = new Mesh();
                Vector3 c0 = new Vector3(bb.center.x, y, bb.center.z);
                tmesh.vertices = new[] { c0 + new Vector3(-half, 0, -half), c0 + new Vector3(half, 0, -half), c0 + new Vector3(-half, 0, half), c0 + new Vector3(half, 0, half) };
                tmesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one };
                tmesh.triangles = new[] { 0, 2, 1, 1, 2, 3, 0, 1, 2, 1, 3, 2 };
                tmesh.RecalculateBounds();
                var table = new GameObject("MapHaacksTable");
                table.layer = 0;
                table.transform.SetParent(backdropGo.transform, false);
                table.AddComponent<MeshFilter>().sharedMesh = tmesh;
                var tr = table.AddComponent<MeshRenderer>();
                tr.sharedMaterial = tableMat;
                tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                tr.receiveShadows = false;
                }
                MelonLogger.Msg(string.Format("map key: painted ground laid ({0} of {1} squares, {2}x{3} picture{4})",
                    tris.Count / 12, N * N, tex.width, tex.height, atOnce ? ", from memory" : ""));
                ApplyGroundAlpha();
                return true;
            }
            catch (Exception e) { MelonLogger.Msg("map key: painted ground failed: " + (e.InnerException ?? e).Message); return false; }
        }

        private static void ApplyGroundAlpha()
        {
            if (backdropGo == null) return;
            if (groundAlpha < 1f) groundAlpha = Mathf.Clamp01((Time.unscaledTime - groundSince) / 0.3f);
            // With land laid out all round there is nothing to fill: the painting's corners stuck out past the sea, and the board under
            // it hid the sky (0.22.0).
            bool land = SkyOn && (geo.Kind == "town" ? TownOnField.LandReady : geo.World && FieldFill.HasAll);
            foreach (MeshRenderer r in backdropGo.GetComponentsInChildren<MeshRenderer>()) r.enabled = r.gameObject == backdropGo ? !land : !SkyOn;
            Color c = Color.white; c.a = groundAlpha;
            if (backdropMat != null) backdropMat.color = c;
            if (tableMat != null) { Color t = Table(); t.a = groundAlpha; tableMat.color = t; }
        }

        private static void DropBackdrop()
        {
            if (backdropGo != null)
            {
                foreach (MeshFilter m in backdropGo.GetComponentsInChildren<MeshFilter>(true)) UnityEngine.Object.Destroy(m.sharedMesh);
                UnityEngine.Object.Destroy(backdropGo);
                backdropGo = null;
            }
            if (backdropTex != null && !PlaceMemory.Holds(backdropTex)) UnityEngine.Object.Destroy(backdropTex);
            backdropTex = null;
        }

        // While our camera is lined up with Masterpiece Reborn's map, the map's own picture is laid down first and the 3D
        // view drawn over it, so whatever the scene does not have (the blue outside a town, the black below a cave floor)
        // shows the painted map instead.
        private static object fillMr;
        private static CameraClearFlags ownClear = CameraClearFlags.Skybox;

        private static void Show(CamPose p)
        {
            cur = p;
            if (flyCam == null) return;
            float far = mainFar;
            if (geo != null) far = Mathf.Max(far, Vector3.Distance(p.Pos, geo.Hero) * 4f + 1000f);
            float near = Mathf.Max(0.05f, mainNear);
            if (geo != null && (geo.Kind == "field" || TownOnField.Kept.Shown)) near = FieldFill.Near(near, p.Pos.y - geo.Hero.y);
            p.Apply(flyCam, near, far);
            bool filled = false;
            if (fillMr != null)
            {
                try
                {
                    Texture tex = MrMap.Picture(fillMr);
                    float g = Mathf.Clamp(MrMap.PictureShare(fillMr), 0.5f, 1f);
                    if (tex != null)
                    {
                        Graphics.Blit(tex, flyRt, new Vector2(1f, 1f / g), new Vector2(0f, -(1f - g) / g));
                        flyCam.clearFlags = CameraClearFlags.Depth;
                        filled = true;
                    }
                }
                catch (Exception) { }
            }
            bool ground = backdropGo != null && backdropGo.activeSelf;
            if (!filled)
            {
                if (ground) { flyCam.clearFlags = CameraClearFlags.SolidColor; flyCam.backgroundColor = Table(); }
                else if (live && HorizonOutOfView()) { flyCam.clearFlags = CameraClearFlags.SolidColor; flyCam.backgroundColor = DeepSea; }
                else flyCam.clearFlags = ownClear;
            }
            RenderOurs(ground);
        }

        // The sky dome hides the painted ground once the camera looks down from high up (the dome's lower half wraps the land),
        // so it is left out of our picture, but only when the horizon is out of view and it could not be seen anyway.
        private static readonly System.Collections.Generic.List<Renderer> skies = new System.Collections.Generic.List<Renderer>();
        private static readonly System.Collections.Generic.List<Renderer> skiesOff = new System.Collections.Generic.List<Renderer>();

        private static void FindSkies()
        {
            skies.Clear();
            foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (r is ParticleSystemRenderer) continue;
                Material m = r.sharedMaterial;
                string sh = (m != null && m.shader != null ? m.shader.name : "").ToLowerInvariant();
                string n = r.name.ToLowerInvariant();
                string parent = r.transform.parent != null ? r.transform.parent.name.ToLowerInvariant() : "";
                if (sh.Contains("sky") || sh.Contains("cloud") || n.Contains("sky") || n.Contains("cloud") || n.Contains("farthest")
                    || parent.Contains("sky") || n.StartsWith("back")) skies.Add(r);
            }
            var names = new System.Text.StringBuilder();
            for (int i = 0; i < skies.Count && i < 8; i++)
            {
                Material m = skies[i].sharedMaterial;
                names.Append(i > 0 ? ", " : "").Append(skies[i].name).Append(" (").Append(m != null && m.shader != null ? m.shader.name : "-").Append(")");
            }
            if (Debug) MelonLogger.Msg("map key: " + skies.Count + " sky pieces left out while the painted map is down" + (skies.Count > 0 ? ": " + names : ""));
        }

        // Caves (0.10.1): the game's map shows only the floors you can walk on, so waterfalls, pools and their spray make
        // shapes that don't match it. In dungeons, water is left out of our picture once the flight is under way (it pops
        // off behind the parchment veil, like the sky). Found by name only: shader, material or object containing water words
        // (0.10.2: the render-queue rule is gone; this game draws walls, floors and characters at queues 11000-15000, so it
        // hid the whole cave). Waterfall Cave: shader Anim_d/d01_Waterfall_bf01_12__a1_n1, 6 pieces.
        // 0.10.3: water is looked for per material, not per piece. The Waterfall Cave's walls, channels and falls are painted
        // parts of the cave's big models (same FlagComb shaders as the floors), so a piece can hold floor and water together.
        // A material whose shader, material name or texture name has a water word is swapped for an invisible one in our
        // render only (restored straight after); a piece that is all water is switched off as before.
        private sealed class WaterHit { public Renderer R; public Material[] Orig, Swap; public bool Whole; }
        private static readonly System.Collections.Generic.List<WaterHit> waters = new System.Collections.Generic.List<WaterHit>();
        private static readonly System.Collections.Generic.List<WaterHit> watersSwapped = new System.Collections.Generic.List<WaterHit>();
        private static readonly string[] WaterWords = { "water", "wtr", "fall", "taki", "mizu", "river", "kawa", "wave", "splash", "spray", "foam", "flow", "mist", "suimen", "pool", "sibuki", "shibuki", "suiro", "numa", "aqua" };
        private static readonly System.Collections.Generic.HashSet<string> censused = new System.Collections.Generic.HashSet<string>();
        private static Material invisibleMat;

        private static string TexName(Material m)
        {
            try { return m != null && m.HasProperty("_MainTex") && m.mainTexture != null ? m.mainTexture.name : ""; }
            catch (Exception) { return ""; }
        }

        // The game's own water code (0.10.4, from the Waterfall Cave census): area code + "w" + number, as in d01w01, d01w06,
        // d01w11, e01w01, on the material or its texture; and the water effect shaders (Reflection paints the water's blue
        // sheen onto the walls, Ripple the rings on the surface).
        private static readonly System.Text.RegularExpressions.Regex WaterCode =
            new System.Text.RegularExpressions.Regex(@"(^|[^a-z0-9])[a-z]\d\dw\d\d", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        private static readonly string[] WaterShaderWords = { "reflection", "ripple", "trnsp" };

        private static bool IsWater(Material m)
        {
            if (m == null) return false;
            string shader = m.shader != null ? m.shader.name : "";
            string all = (shader + " " + m.name + " " + TexName(m)).ToLowerInvariant();
            foreach (string w in WaterWords) if (all.Contains(w)) return true;
            string sh = shader.ToLowerInvariant();
            foreach (string w in WaterShaderWords) if (sh.Contains(w)) return true;
            return WaterCode.IsMatch(m.name) || WaterCode.IsMatch(TexName(m));
        }

        private static void FindWaters()
        {
            waters.Clear();
            haveCaveCut = false;
            if (geo == null || geo.Kind != "dungeon") return;
            if (invisibleMat == null)
            {
                Shader sh = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent");
                if (sh != null) { invisibleMat = new Material(sh); invisibleMat.color = new Color(0f, 0f, 0f, 0f); invisibleMat.name = "MapHaacksInvisible"; }
            }
            var found = new System.Collections.Generic.List<Renderer>();
            var hidden = new System.Collections.Generic.Dictionary<string, int>();
            int swapped = 0, whole = 0;
            foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || skies.Contains(r) || r is ParticleSystemRenderer) continue;
                if (flyGo != null && r.transform.IsChildOf(flyGo.transform)) continue;
                if (backdropGo != null && r.transform.IsChildOf(backdropGo.transform)) continue;
                found.Add(r);
                Material[] mats = r.sharedMaterials;
                if (mats == null || mats.Length == 0) continue;
                string n = (r.name + " " + (r.transform.parent != null ? r.transform.parent.name : "")).ToLowerInvariant();
                bool byName = false;
                foreach (string w in WaterWords) if (n.Contains(w)) { byName = true; break; }
                int wet = 0;
                var swap = new Material[mats.Length];
                for (int i = 0; i < mats.Length; i++)
                {
                    bool w = byName || IsWater(mats[i]);
                    if (w) { wet++; string label = (mats[i] != null ? mats[i].name : "-") + " [" + TexName(mats[i]) + "]"; int c; hidden.TryGetValue(label, out c); hidden[label] = c + 1; }
                    swap[i] = w ? invisibleMat : mats[i];
                }
                if (wet == 0) continue;
                bool all = wet == mats.Length || invisibleMat == null;
                waters.Add(new WaterHit { R = r, Orig = mats, Swap = swap, Whole = all });
                if (all) whole++; else swapped++;
            }
            var hb = new System.Text.StringBuilder();
            int k = 0;
            foreach (var kv in hidden) { if (k++ >= 16) { hb.Append(", ..."); break; } hb.Append(k > 1 ? ", " : "").Append(kv.Key).Append(kv.Value > 1 ? " x" + kv.Value : ""); }
            if (Debug) MelonLogger.Msg("map key: water left out once the flight is under way: " + whole + " whole pieces, " + swapped + " pieces with water parts" + (hidden.Count > 0 ? ": " + hb : ""));
            if (Debug && censused.Add(geo.Key)) Census(found);
            // 0.10.5: what sits far below every walkway (channel beds and the lower walls the water ran between) is cut away
            // by an invisible floor a little below the lowest thing that stands on a walkway: torches, chests, monsters' shadows.
            float low = geo.Hero.y;
            foreach (Renderer r in found)
            {
                string n = r.name.ToLowerInvariant();
                if (n.Contains("flame") || n.Contains("torch") || n.Contains("taimatu") || n.StartsWith("ibox") || n.Contains("charactershadow"))
                    low = Mathf.Min(low, r.bounds.min.y);
            }
            caveCutY = low - CaveCutMargin;
            haveCaveCut = MakeCaveCut();
            MelonLogger.Msg(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "map key: cave floor cut {0:0.0} m below the hero's feet{1}", geo.Hero.y - caveCutY, haveCaveCut ? "" : " (no depth shader found, cut off)"));
        }

        private const float CaveCutMargin = 2f;
        private static float caveCutY;
        private static bool haveCaveCut;
        private static GameObject caveCutGo;
        private static Renderer caveCutR;

        // A big flat black plane, drawn before the cave with depth on, so everything under it is hidden behind it (and the painted
        // map, drawn above it, shows instead). Only switched on for our own render.
        private static bool MakeCaveCut()
        {
            if (caveCutGo == null)
            {
                Shader sh = null;
                foreach (string name in new[] { "Unlit/Color", "Unlit/Texture", "Legacy Shaders/Diffuse", "Mobile/Unlit (Supports Lightmap)", "Standard" })
                {
                    sh = Shader.Find(name);
                    if (sh != null) { MelonLogger.Msg("map key: cave floor cut drawn with " + name); break; }
                }
                if (sh == null) return false;
                var mesh = new Mesh();
                mesh.vertices = new[] { new Vector3(-1f, 0f, -1f), new Vector3(-1f, 0f, 1f), new Vector3(1f, 0f, 1f), new Vector3(1f, 0f, -1f) };
                mesh.uv = new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right };
                mesh.triangles = new[] { 0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2 };
                mesh.RecalculateBounds();
                caveCutGo = new GameObject("MapHaacksCaveCut");
                UnityEngine.Object.DontDestroyOnLoad(caveCutGo);
                caveCutGo.layer = 0;
                caveCutGo.AddComponent<MeshFilter>().sharedMesh = mesh;
                caveCutR = caveCutGo.AddComponent<MeshRenderer>();
                var mat = new Material(sh) { name = "MapHaacksCaveCut", color = Color.black, renderQueue = 997 };
                if (mat.HasProperty("_MainTex")) mat.mainTexture = Texture2D.blackTexture;
                caveCutR.sharedMaterial = mat;
                caveCutR.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                caveCutR.receiveShadows = false;
                caveCutR.enabled = false;
            }
            caveCutGo.transform.position = new Vector3(geo.Hero.x, caveCutY, geo.Hero.z);
            caveCutGo.transform.rotation = Quaternion.identity;
            caveCutGo.transform.localScale = new Vector3(2000f, 1f, 2000f);
            return true;
        }

        // Once per cave per session: every piece the cave is drawn with, biggest first, with its materials and textures and
        // its height range against the hero's feet, so water and the dark ground around it can be named in the next build.
        private static void Census(System.Collections.Generic.List<Renderer> found)
        {
            found.Sort((a, b) => b.bounds.size.sqrMagnitude.CompareTo(a.bounds.size.sqrMagnitude));
            float foot = geo.Hero.y;
            MelonLogger.Msg("map key: cave " + geo.Key + " census: " + found.Count + " pieces (biggest first; y relative to the hero's feet)");
            for (int i = 0; i < found.Count && i < 120; i++)
            {
                Renderer r = found[i];
                Bounds bb = r.bounds;
                var sb = new System.Text.StringBuilder();
                sb.AppendFormat(System.Globalization.CultureInfo.InvariantCulture, "  {0}/{1} size {2:0}x{3:0}x{4:0} y {5:0.0}..{6:0.0}:",
                    r.transform.parent != null ? r.transform.parent.name : "-", r.name, bb.size.x, bb.size.y, bb.size.z, bb.min.y - foot, bb.max.y - foot);
                foreach (Material m in r.sharedMaterials)
                    sb.Append(" ").Append(m != null ? m.name : "-").Append("[").Append(TexName(m)).Append("|").Append(m != null && m.shader != null ? m.shader.name : "-").Append("]");
                MelonLogger.Msg(sb.ToString());
            }
        }

        private static bool HorizonOutOfView()
        {
            foreach (float x in new[] { 0f, 0.5f, 1f })
                if (flyCam.ViewportPointToRay(new Vector3(x, 1f, 0f)).direction.y > -0.02f) return false;
            return true;
        }

        private static readonly Color CaveTable = new Color(0.78f, 0.66f, 0.46f, 1f);
        internal static readonly Color DeepSea = new Color(0.05f, 0.10f, 0.20f, 1f);      // past the land's own sea
        private static Color Table() { return geo != null && geo.Kind == "dungeon" ? Color.black : TableColor; }

        // Sky all round (SkyAll) instead of the game's piece of it; not in caves.
        private static bool SkyOn { get { return SkyAll.Ready && geo != null && geo.Kind != "dungeon"; } }

        private static void RenderOurs(bool ground)
        {
            skiesOff.Clear();
            bool sky = SkyOn;
            if (sky) SkyAll.On(flyCam);
            ApplyGroundAlpha();
            if (!sky && skies.Count > 0 && (ground && groundAlpha >= 0.99f || live && HorizonOutOfView()))
                foreach (Renderer r in skies) if (r != null && r.enabled) { r.enabled = false; skiesOff.Add(r); }
            watersSwapped.Clear();
            bool cut = haveCaveCut && caveCutR != null && ground && geo != null && geo.Kind == "dungeon" && TintProgress() >= 0.4f;
            if (cut) caveCutR.enabled = true;
            if (waters.Count > 0 && TintProgress() >= 0.4f)
                foreach (WaterHit w in waters)
                {
                    if (w.R == null || !w.R.enabled) continue;
                    if (w.Whole) { w.R.enabled = false; skiesOff.Add(w.R); }
                    else { w.R.sharedMaterials = w.Swap; watersSwapped.Add(w); }
                }
            // Caves: a parchment fog thickening as the camera rises, so the dark walls and the black below melt into the map's
            // colour before it fades in (the painted ground under it takes no fog and stays sharp). CaveFog 0 turns it off.
            bool fog = false;
            bool oFog = RenderSettings.fog; Color oCol = RenderSettings.fogColor; FogMode oMode = RenderSettings.fogMode;
            float oStart = RenderSettings.fogStartDistance, oEnd = RenderSettings.fogEndDistance;
            if (fog)
            {
                float k2 = Mathf.Clamp01(caveFogPref.Value) * TintProgress();
                float d = Vector3.Distance(cur.Pos, geo.Hero);
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.Linear;
                RenderSettings.fogColor = CaveTable;
                RenderSettings.fogStartDistance = d * Mathf.Lerp(4f, 0.6f, k2);
                RenderSettings.fogEndDistance = d * Mathf.Lerp(8f, 1.5f, k2);
            }
            // The game leaves out trees that look small; from high up that is all of them (0.22.0).
            float bias = QualitySettings.lodBias;
            QualitySettings.lodBias = 1000f;
            CharaLight.On();
            try { flyCam.Render(); }
            finally
            {
                CharaLight.Off();
                QualitySettings.lodBias = bias;
                if (fog)
                {
                    RenderSettings.fog = oFog; RenderSettings.fogColor = oCol; RenderSettings.fogMode = oMode;
                    RenderSettings.fogStartDistance = oStart; RenderSettings.fogEndDistance = oEnd;
                }
                foreach (Renderer r in skiesOff) if (r != null) r.enabled = true;
                skiesOff.Clear();
                foreach (WaterHit w in watersSwapped) if (w.R != null) w.R.sharedMaterials = w.Orig;
                watersSwapped.Clear();
                if (caveCutR != null) caveCutR.enabled = false;
            }
        }

        private static void Pause(bool on)
        {
            if (on == paused) return;
            paused = on;
            if (on) { savedTimeScale = Time.timeScale; Time.timeScale = 0f; }
            else Time.timeScale = savedTimeScale <= 0f ? 1f : savedTimeScale;
        }

        private static void OpenGameMap()
        {
            try
            {
                UnityEngine.Object gui = FieldGui();
                if (gui == null) throw new Exception("no field screen");
                GameApi.Invoke(gui, null, "TopToMap");
                if (flyGo == null) state = State.Open;
                stamp = -1f;
                openDeadline = Time.unscaledTime + 4f;
                MelonLogger.Msg("map key: opening the map");
            }
            catch (Exception e)
            {
                MelonLogger.Msg("map key: could not open the map: " + (e.InnerException ?? e).Message);
                EndFlight();
                state = State.Idle;
            }
        }

        private static void BeginClose()
        {
            if (byHands && geo != null && stillRt != null)
            {
                // 0.37.0: from the World view into the town first, and from any zoom back to the whole map; then he puts it away.
                if (homing >= 0f || switching && swCloseAfter) return;
                settle = -1f;
                object mr1; bool w1, up = MrMap.Ready(out mr1, out w1);
                if (up && w1 && !geo.World && SwitchOn())
                {
                    float z1 = switching ? swEff : MrMap.Zoom(mr1);
                    switching = false;
                    StartToTown(mr1, z1, true);
                    return;
                }
                switching = false; nextGatherPace = 1f;
                if (up && w1 == geo.World && StartHome(mr1)) return;
                snapOn = false;
                stillTo = 1f; state = State.HandsClosing;
                return;
            }
            if (Opens != 2 || geo == null || !MakeCamera()) { CloseGameMap(); return; }
            object mr; bool world;
            float pace = nextGatherPace; nextGatherPace = 1f;
            if (switching && swCloseAfter) return;
            if (MrMap.Ready(out mr, out world) && world && !geo.World && SwitchOn())
            {
                // Closing from the World view in a town or cave: zoom in to the town first (TickSwitch closes after).
                float zNow = switching ? swEff : MrMap.Zoom(mr);
                switching = false;
                StartToTown(mr, zNow, true);
                FieldBackOn();
                return;
            }
            if (switching) { switching = false; snapOn = false; }
            gatherPace = pace;
            if (MrMap.Ready(out mr, out world) && world == geo.World)
            {
                FieldBackOn();
                if (backdropGo != null) backdropGo.SetActive(true);
                gatherZ = MrMap.Zoom(mr);
                gatherC = MrMap.Center(mr);
                k = 0f; alpha = 0f;
                state = State.Gathering;
                MapView v; float upm;
                if (MrMap.Read(mr, world, geo.HeroMu, out v, out upm)) Show(geo.Meet(v));
                MelonLogger.Msg(string.Format("map key: closing in from zoom {0:0.00} to {1:0.00}", gatherZ, zs));
                return;
            }
            if (backdropGo != null) backdropGo.SetActive(true);
            if (haveLastMeet) { FieldBackOn(); cur = lastMeet; alpha = 0f; state = State.FadingOut; Show(cur); return; }
            EndFlight();
            CloseGameMap();
        }

        // The game's own map (not our copy for the second screen).
        private static UnityEngine.Object RealGuiMap()
        {
            Type guiMap = GameApi.Find("GUIMap");
            if (guiMap == null) return null;
            foreach (UnityEngine.Object o in UnityEngine.Object.FindObjectsOfType(guiMap))
                if (!BridgeMod.Map.Owns(o)) return o;
            return null;
        }

        // When its map opens the game turns the field off (GUIMap.FieldOff: its camera off, MAIN_DRAW_INFO bit 4 on), which
        // left our camera filming nothing, so the 3D picture went black just as the map faded in. FieldOff is held back
        // while we fly and fade, and run once the map has taken over; before the closing fade the field is turned back on
        // (FieldOn, which the game runs again itself when the map closes).
        private static UnityEngine.Object heldField;
        private static bool fieldPass;

        private static bool HoldFieldOff(object __instance)
        {
            if (fieldPass || BridgeMod.Map.Owns(__instance)) return true;
            // 0.30.0: Mapping too. In a cave the game's map opens behind the hands scene and took the hero and the cave away (cloudhaacker).
            if (state != State.Mapping && state != State.Rising && state != State.Meeting && state != State.Blending && state != State.FadingIn) return true;
            heldField = __instance as UnityEngine.Object;
            MelonLogger.Msg("map key: the game's field stays drawn until the map has taken over");
            return false;
        }

        private static void ReleaseField()
        {
            if (heldField == null) return;
            fieldPass = true;
            try { GameApi.Invoke(heldField, null, "FieldOff"); }
            catch (Exception e) { MelonLogger.Msg("map key: could not turn the field off: " + (e.InnerException ?? e).Message); }
            finally { fieldPass = false; heldField = null; }
        }

        private static void FieldBackOn()
        {
            heldField = null;
            UnityEngine.Object m = RealGuiMap();
            if (m == null) return;
            fieldPass = true;
            try { GameApi.Invoke(m, null, "FieldOn"); }
            catch (Exception e) { MelonLogger.Msg("map key: could not turn the field back on: " + (e.InnerException ?? e).Message); }
            finally { fieldPass = false; }
        }

        private static void CloseGameMap()
        {
            try
            {
                Type guiMap = GameApi.Find("GUIMap");
                foreach (UnityEngine.Object o in UnityEngine.Object.FindObjectsOfType(guiMap))
                {
                    if (BridgeMod.Map.Owns(o)) continue;
                    closeOwn = true;
                    try { GameApi.Invoke(o, null, "CloseButton"); } finally { closeOwn = false; }
                    MelonLogger.Msg("map key: closing the map");
                    return;
                }
            }
            catch (Exception e) { MelonLogger.Msg("map key: could not close the map: " + (e.InnerException ?? e).Message); }
        }

        // Swoop down from what is shown now to the game's camera; the game keeps running (it is closing its map) until it is
        // back, then waits for the camera.
        private static void StartFall(bool afterClose)
        {
            switching = false; snapOn = false;
            if (backdropGo != null) backdropGo.SetActive(true);
            heldField = null;
            if (flyCam == null) { EndFlight(); state = State.Idle; return; }
            fallFrom = cur;
            closing = afterClose;
            t = 1f;
            EndMapping();
            stamp = Time.unscaledTime;
            alpha = 1f;
            state = State.Falling;
        }

        private static void EndFlight()
        {
            EndMapping();
            if (live) { live = false; KeyHold.Set(false); }
            ShowArrow();
            if (backdropGo != null) backdropGo.SetActive(false);   // kept for the closing flight; replaced at the next opening
            alpha = 0f;
            if (flyGo != null) { UnityEngine.Object.Destroy(flyGo); flyGo = null; flyCam = null; }
            Pause(false);
        }

        // MelonLoader draws every mod's OnGUI from one component, whose GUI.depth is whatever the last mod set, so the picture is
        // drawn from a component of its own, at a depth above Masterpiece Reborn's map (GUI depth -1100).
        public static void OnGUI() { }

        private static GameObject overlayGo;
        private static void EnsureOverlay()
        {
            if (overlayGo != null) return;
            overlayGo = new GameObject("MapHaacksOverlay");
            UnityEngine.Object.DontDestroyOnLoad(overlayGo);
            overlayGo.AddComponent<FlyOverlay>();
        }

        private static readonly Color Parchment = new Color(0.85f, 0.74f, 0.52f, 1f);
        internal static MelonPreferences_Entry<float> tintPref, caveFogPref, viewZoomPref, townWorldPref;
        internal static MelonPreferences_Entry<bool> savePicsPref, clearSavedPref;
        internal static MelonPreferences_Entry<int> chestsPref, miniChestStylePref;
        internal static MelonPreferences_Entry<float> miniChestSizePref;

        private static float TintProgress()
        {
            switch (state)
            {
                case State.Rising: case State.Falling: return Ease(t);
                case State.Idle: case State.Open: case State.Mapping: case State.HandsClosing: case State.HandsOut: case State.HoverOut: return 0f;
                default: return 1f;
            }
        }

        // Chests show on the map itself only: never while the camera flies up to it or back down (the preview).
        internal static bool ChestsAllowed()
        {
            return state != State.Rising && state != State.Meeting && state != State.Falling && state != State.Hover && state != State.Mapping && state != State.HoverOut && state != State.HandsOut;
        }

        public static void DrawOverlay()
        {
            GUI.depth = -2000;
            DrawFlight();
            DrawStill();
        }

        private static void DrawFlight()
        {
            try { MiniChests.Draw(); } catch (Exception) { }
            try { TownOnField.Draw(); } catch (Exception) { }
            try { MapChests.Draw(); } catch (Exception) { }
            try { DrawSnapshot(); } catch (Exception) { }
            if (flyRt == null || flyGo == null || alpha <= 0f || Event.current.type != EventType.Repaint) return;
            GUI.color = new Color(1f, 1f, 1f, Mathf.Clamp01(alpha));
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), flyRt, ScaleMode.StretchToFill, false);
            // A parchment veil that grows as the camera rises, so the 3D view moves toward the map's colours before the map
            // fades in (MapTint 0 turns it off).
            float strength = live ? 0f : Mathf.Clamp01(tintPref != null ? tintPref.Value : 0f);
            // Caves: the dark walls do not take the map's colours by themselves, so the veil goes much further there.
            if (geo != null && geo.Kind == "dungeon" && caveFogPref != null) strength = Mathf.Max(strength, 0.65f * Mathf.Clamp01(caveFogPref.Value));
            float veil = strength * TintProgress();
            if (veil > 0f)
            {
                GUI.color = new Color(Parchment.r, Parchment.g, Parchment.b, Mathf.Clamp01(alpha) * veil);
                GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture, ScaleMode.StretchToFill, true);
            }
            GUI.color = Color.white;
            LiveChests.Draw();
            if (state == State.Hover && tourAt < 0 || state == State.Mapping && !quick)
            {
                var style = new GUIStyle(GUI.skin.label) { fontSize = Mathf.Max(11, Screen.height / 55), alignment = TextAnchor.LowerCenter };
                int landHere = 0, landAll = 0;
                bool coming = live && TownOnField.Kept.Arriving(out landHere, out landAll);
                string say = state == State.Mapping ? (mappingNew ? "New area: mapping it for the first time. This happens once in each area." : "Drawing the map while the land loads.") + "     " + keyPref.Value + " / " + buttonPref.Value + ": skip" : "Left stick / WASD: move     Right stick / QE RF / right mouse: look round     Triggers / wheel: zoom     R3 / C: as at first     " + keyPref.Value + " / " + buttonPref.Value + ": close";
                if (coming) say = "Land still loading: " + landHere + " of " + landAll + "     " + say;
                var line = new Rect(0f, 0f, Screen.width, Screen.height * 0.985f);
                GUI.color = Color.white;
                style.normal.textColor = new Color(0f, 0f, 0f, 0.8f);
                foreach (Vector2 o in new[] { new Vector2(-1.5f, 0f), new Vector2(1.5f, 0f), new Vector2(0f, -1.5f), new Vector2(0f, 1.5f) }) GUI.Label(new Rect(line.x + o.x, line.y + o.y, line.width, line.height), say, style);
                style.normal.textColor = Color.white;
                GUI.Label(line, say, style);
            }
            GUI.color = Color.white;
        }

        // 0.11.1: the switch between the town/dungeon map and the World view (MR's A, MapUi.SelectView), and closing from the
        // World view. MR's switch is a hard cut and the two views have very different scales (Farebury's ring on the World view
        // is about 1/20 of the town map's size). So the World view is driven to the zoom where the place's spot matches the town
        // map's size (TownWorldScale x the town zoom; past MR's 12x we enlarge MR's picture ourselves, pixelated) and zooms from
        // or to there on a log scale:
        //   town -> World: MR switches at once; the town picture (snapshot, black made see-through) sits on the hero's arrow at the
        //                  same scale as the World view under it and fades over the first third while both zoom out together.
        //   World -> town: MR's switch is held back; the World view zooms in to the matched size, then MR switches to the town
        //                  map and the last World picture, at the same size, dissolves into it (SnapFade).
        //   closing from the World view: the same zoom in (a little faster), then the usual closing (closing in, 3D fade, fall).
        private static Texture snapTex;              // the snapshot drawn over the live view
        private static Texture2D snapTown;           // town picture with see-through margins
        private static RenderTexture snapWorld;      // World picture
        private static bool snapBlend;
        private static Vector2 snapAnchor;           // the arrow on the snapshot, viewport units (0..1, y up)
        private static float snapZ = 1f;             // the live view's zoom at which the snapshot is shown 1:1
        private static bool snapOn, switching, swToWorld, swCloseAfter, switchOwn;
        private static float snapAlpha, snapFadeStart = -1f, swK, swFrom, swTo, swTime, swEff, gatherPace = 1f, nextGatherPace = 1f, revealAt;
        private const float SnapFade = 0.3f, MrMaxZoom = 12f;
        // 0.11.2: where the arrow sits on screen moves smoothly from the old view's spot to the new view's, so the town picture
        // no longer jumps sideways at the switch (MR centres a zoomed-out town on the artwork, the World view on the arrow).
        private static Vector2 swVpFrom = new Vector2(0.5f, 0.5f), swVpTo = new Vector2(0.5f, 0.5f), lastTownVp = new Vector2(0.5f, 0.5f);
        // 0.11.3: the town picture taken when leaving the town map is kept for the way back, so the town fades in while the
        // World view zooms in (cloudhaacker: fade and zoom together, both ways).
        private static bool townSnapValid, swFadeIn;
        // 0.11.4: the World view darkens to black as it zooms in to the town (the town map sits on black), and comes up from
        // black as it zooms out, so the black beside the town map never pops to World map or back in one frame.
        private static float swDark;
        private static Texture2D blackTex;
        private static float townSnapZ;                  // the World zoom at which the town picture is shown 1:1
        private static Vector2 townSnapAnchor;

        // Drives MR's view to a zoom with the arrow at the given viewport spot (MR still keeps the view on the picture).
        private static void DriveAt(object mr, bool world, float zoom, Vector2 vp)
        {
            Vector2 arrow = MarkerXY(mr, world);
            MrMap.Drive(mr, zoom, arrow);
            Camera cam = MrMap.Cam(mr);
            if (cam == null || !cam.orthographic) return;
            float h = cam.orthographicSize * 2f, w = h * cam.aspect;
            MrMap.Drive(mr, zoom, arrow - new Vector2((vp.x - 0.5f) * w, (vp.y - 0.5f) * h));
        }

        // The town map with its artwork's middle at a spot of the screen: where the zoom in from the World view ends.
        private static void PlaceTown(object mr, float zoom, Vector2 vp)
        {
            Vector2 c = MrMap.ArtBounds(mr).center;
            MrMap.Drive(mr, zoom, c);
            Camera cam = MrMap.Cam(mr);
            if (cam == null || !cam.orthographic) return;
            float h = cam.orthographicSize * 2f, w = h * cam.aspect;
            MrMap.Drive(mr, zoom, c - new Vector2((vp.x - 0.5f) * w, (vp.y - 0.5f) * h));
        }

        private static bool SwitchOn() { return viewZoomPref == null || viewZoomPref.Value > 0.5f; }
        private static float TownWorldScale() { return townWorldPref != null ? Mathf.Clamp(townWorldPref.Value, 1f, 200f) : 48f; }

        private static float SwitchTime(float from, float to)
        {
            float ratio = Mathf.Abs(Mathf.Log(Mathf.Max(0.01f, from) / Mathf.Max(0.01f, to)));
            return Mathf.Max(0.1f, zoomSecondsPref.Value) * Mathf.Clamp(0.6f + 0.45f * ratio, 0.6f, 2.4f);
        }

        // 0.13.2 (cloudhaacker's video): the World view has one star for the town, so the town map is matched to it by the artwork's
        // centre, not by where the hero stands in town (that put the town map too far up and left of where it belongs).
        private static Vector2 ArtCentreViewport(object mr)
        {
            Camera cam = MrMap.Cam(mr);
            Transform mark = MrMap.Cursor(mr, false);
            if (cam == null) return new Vector2(0.5f, 0.5f);
            try
            {
                Bounds b = MrMap.ArtBounds(mr);
                if (b.size.x < 0.01f || b.size.y < 0.01f) return ArrowViewport(mr, false);
                Vector3 p = cam.WorldToViewportPoint(new Vector3(b.center.x, b.center.y, mark != null ? mark.position.z : b.center.z));
                return new Vector2(p.x, p.y);
            }
            catch (Exception) { return ArrowViewport(mr, false); }
        }

        private static Vector2 ArrowViewport(object mr, bool world)
        {
            Camera cam = MrMap.Cam(mr);
            Transform mark = MrMap.Cursor(mr, world);
            if (cam == null || mark == null) return new Vector2(0.5f, 0.5f);
            Vector3 p = cam.WorldToViewportPoint(mark.position);
            return new Vector2(p.x, p.y);
        }

        // The town picture as it is now, its black margins (outside the artwork) see-through.
        // 0.11.5: the town picture holds the whole artwork (cloudhaacker: the shrinking town map was cut at the screen's edges, since at
        // zoom 1 the parchment is larger than the screen). If it does not fit, MR's town view is zoomed out to fit and rendered
        // once for the picture, then put back, all within this frame. snapTownZoom is the zoom the picture was taken at.
        private static float snapTownZoom = 1f;
        private static bool SnapTown(object mr)
        {
            RenderTexture rt = MrMap.Picture(mr) as RenderTexture;
            if (rt == null) return false;
            lastTownVp = ArtCentreViewport(mr);
            Camera cam = MrMap.Cam(mr);
            float z0 = MrMap.Zoom(mr);
            Vector2 c0 = MrMap.Center(mr);
            snapTownZoom = z0;
            bool refit = false;
            try
            {
                Bounds b = MrMap.ArtBounds(mr);
                if (cam != null && cam.orthographic && b.size.x > 0.01f && b.size.y > 0.01f)
                {
                    float h0 = cam.orthographicSize;
                    float fit = z0 * Mathf.Min(h0 / (b.size.y * 0.5f), h0 * cam.aspect / (b.size.x * 0.5f));
                    if (fit < z0 * 0.999f)
                    {
                        snapTownZoom = Mathf.Max(0.5f, fit * 0.98f);
                        MrMap.Drive(mr, snapTownZoom, new Vector2(b.center.x, b.center.y));
                        snapTownZoom = MrMap.Zoom(mr);
                        cam.Render();
                        refit = true;
                    }
                }
            }
            catch (Exception e) { MelonLogger.Msg("map key: whole-town picture failed, using the screen's: " + (e.InnerException ?? e).Message); }
            if (snapTown == null || snapTown.width != rt.width || snapTown.height != rt.height)
            {
                if (snapTown != null) UnityEngine.Object.Destroy(snapTown);
                snapTown = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            }
            RenderTexture was = RenderTexture.active;
            RenderTexture.active = rt;
            snapTown.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
            RenderTexture.active = was;
            Color32[] px = snapTown.GetPixels32();
            for (int i = 0; i < px.Length; i++) { Color32 c = px[i]; c.a = (byte)(c.r + c.g + c.b < 24 ? 0 : 255); px[i] = c; }
            snapTown.SetPixels32(px);
            snapTown.Apply(false, false);
            snapTex = snapTown; snapBlend = true;
            snapAnchor = ArtCentreViewport(mr);
            if (refit) { MrMap.Drive(mr, z0, c0); cam.Render(); }
            return true;
        }

        private static bool SnapWorld(object mr)
        {
            Texture tex = MrMap.Picture(mr);
            if (tex == null) return false;
            if (snapWorld == null || snapWorld.width != tex.width || snapWorld.height != tex.height)
            {
                if (snapWorld != null) { snapWorld.Release(); UnityEngine.Object.Destroy(snapWorld); }
                snapWorld = new RenderTexture(tex.width, tex.height, 0, RenderTextureFormat.ARGB32);
                snapWorld.Create();
            }
            Graphics.Blit(tex, snapWorld);
            snapTex = snapWorld; snapBlend = false;
            snapAnchor = ArrowViewport(mr, true);
            return true;
        }

        // Only in towns and dungeons (the field's view switch is left as MR makes it).
        private static bool SwitchPlace() { return SwitchOn() && geo != null && !geo.World; }

        private static bool BeforeSelectView(object __instance, object[] __args)
        {
            if (homing >= 0f && !switchOwn) return false;      // on its way out
            if (switchOwn || state != State.Open || !SwitchPlace()) return true;
            try
            {
                bool to = (bool)__args[0];
                object mr; bool world;
                if (!MrMap.Ready(out mr, out world) || !ReferenceEquals(mr, __instance) || to == world) return true;
                float zNow = switching ? swEff : MrMap.Zoom(mr);
                switching = false;
                if (to)
                {
                    // town -> World: let MR switch; the town picture goes on top.
                    if (!SnapTown(mr)) return true;
                    snapZ = TownWorldScale() * snapTownZoom;  // in World zoom terms
                    swFrom = TownWorldScale() * zNow;
                    townSnapZ = snapZ; townSnapAnchor = snapAnchor; townSnapValid = true;
                    swPendingWorld = true;
                    return true;
                }
                // World -> town: MR waits until the World view has zoomed in to the town's size.
                StartToTown(mr, zNow, false);
                return false;
            }
            catch (Exception e) { MelonLogger.Msg("map key: view switch failed: " + (e.InnerException ?? e).Message); switching = false; snapOn = false; return true; }
        }

        private static bool swPendingWorld;

        private static void AfterSelectView()
        {
            if (!swPendingWorld) return;
            swPendingWorld = false;
            try
            {
                object mr; bool world;
                if (!MrMap.Ready(out mr, out world) || !world) { snapOn = false; return; }
                RevealPlaces(mr, true);
                swToWorld = true; swCloseAfter = false;
                swTo = MrMap.Zoom(mr);                     // the player's World zoom
                swTime = SwitchTime(swFrom, swTo);
                swK = 0f; swEff = swFrom;
                swVpFrom = lastTownVp; swVpTo = new Vector2(0.5f, 0.5f);
                DriveAt(mr, true, Mathf.Min(MrMaxZoom, swEff), swVpFrom);
                snapOn = true; snapAlpha = 1f; snapFadeStart = -1f;
                switching = true;
                MelonLogger.Msg(string.Format("map key: World view, zooming {0:0.0} -> {1:0.00} over {2:0.00} s (town picture fades on top)", swFrom, swTo, swTime));
            }
            catch (Exception e) { switching = false; snapOn = false; MelonLogger.Msg("map key: view switch failed: " + (e.InnerException ?? e).Message); }
        }

        private static void StartToTown(object mr, float zWorldNow, bool closeAfter)
        {
            swToWorld = false; swCloseAfter = closeAfter;
            swFrom = zWorldNow;
            swTo = TownWorldScale() * MrMap.DefaultZoom(false);
            // cloudhaacker (0.11.1): the zoom back in went too fast to follow; slower now, the closing one a little quicker than A's.
            swTime = SwitchTime(swFrom, swTo) * (closeAfter ? 1.15f : 1.4f);
            swK = 0f; swEff = swFrom;
            swVpFrom = ArrowViewport(mr, true); swVpTo = lastTownVp;
            snapOn = false; snapFadeStart = -1f; swFadeIn = false;
            if (townSnapValid && snapTown != null)
            {
                // The town picture from the way out, fading in at the town's size on the World view as it zooms in.
                snapTex = snapTown; snapBlend = true; snapAnchor = townSnapAnchor; snapZ = townSnapZ;
                snapOn = true; snapAlpha = 0f; swFadeIn = true;
            }
            switching = true;
            MelonLogger.Msg(string.Format("map key: {0}: World view zooming {1:0.00} -> {2:0.0} over {3:0.00} s, then the town map", closeAfter ? "closing from the World view" : "back to the town map", swFrom, swTo, swTime));
        }

        private static void TickSwitch(float dt)
        {
            object mr; bool world;
            if (!MrMap.Ready(out mr, out world) || !world) { switching = false; snapOn = false; return; }
            swK = Mathf.Min(1f, swK + dt / Mathf.Max(0.05f, swTime));
            swEff = Mathf.Exp(Mathf.Lerp(Mathf.Log(swFrom), Mathf.Log(swTo), Ease(swK)));
            DriveAt(mr, true, Mathf.Min(MrMaxZoom, swEff), Vector2.Lerp(swVpFrom, swVpTo, Ease(swK)));
            if (swToWorld) { snapAlpha = 1f - Ease(swK / 0.85f); swDark = 1f - Ease(swK / 0.45f); }
            else if (swFadeIn) { snapAlpha = Ease((swK - 0.1f) / 0.9f); swDark = Ease((swK - 0.55f) / 0.45f); }
            else swDark = 0f;
            if (swK < 1f) return;
            switching = false;
            if (swToWorld) { snapOn = false; DriveAt(mr, true, swTo, swVpTo); return; }
            // Zoomed in to the town's size. With the town picture already faded in on top, MR switches to the town map under it
            // and the picture hands over (same size and spot, short fade). Without one, the World picture dissolves instead.
            float shot = Mathf.Min(MrMaxZoom, swEff);
            bool fadedIn = swFadeIn;
            swFadeIn = false;
            bool snapped = fadedIn || SnapWorld(mr);
            switchOwn = true;
            try { MrMap.SelectView(mr, false); } finally { switchOwn = false; }
            object mr2; bool w2;
            if (!MrMap.Ready(out mr2, out w2) || w2) { snapOn = false; return; }
            PlaceTown(mr2, MrMap.DefaultZoom(false), lastTownVp);
            if (fadedIn) { snapZ = townSnapZ / TownWorldScale(); snapOn = true; snapAlpha = 1f; snapFadeStart = Time.unscaledTime; }
            else if (snapped) { snapZ = shot / TownWorldScale(); snapOn = true; snapAlpha = 1f; snapFadeStart = Time.unscaledTime; }
            if (swCloseAfter) { swCloseAfter = false; nextGatherPace = 0.8f; BeginClose(); }
        }

        // The snapshot's own fade after the switch to the town map (runs in any state, the closing included).
        private static void TickSnapFade()
        {
            if (!snapOn || snapFadeStart < 0f) return;
            snapAlpha = 1f - Ease((Time.unscaledTime - snapFadeStart) / SnapFade);
            if (snapAlpha <= 0f) { snapOn = false; snapFadeStart = -1f; }
        }

        // Places not visited yet keep no icon on the World view (the game's own rule, GUIMapWorld.SetFieldIconPos with
        // GetVisitMap; its place list is only built in the field, so in towns and caves every icon showed). Same as the
        // dual-screen map (HeadlessMap.ApplyReveal): switches icon sprites off, never on.
        private static bool revealFailed;
        private static int revealLogs;
        private static void RevealPlaces(object mr, bool now)
        {
            if (revealFailed || geo == null || geo.World) return;
            float t0 = Time.unscaledTime;
            if (!now && t0 < revealAt) return;
            revealAt = t0 + 0.25f;
            try
            {
                Type worldType = GameApi.Find("GUIMapWorld"), sprite = GameApi.Find("UISprite");
                Transform root = MrMap.WorldRoot(mr);
                if (worldType == null || sprite == null || root == null) return;
                var places = HeadlessMap.WorldPlaces();
                object save = GameApi.Invoke(null, GameApi.Find("dq_main"), "get_SaveData");
                if (places == null || save == null) return;
                var worlds = new System.Collections.Generic.List<Component>(root.GetComponentsInChildren(worldType, true));
                Component up = root.GetComponentInParent(worldType);
                if (up != null && !worlds.Contains(up)) worlds.Add(up);
                int hidden = 0;
                foreach (Component w in worlds)
                    foreach (string field in new[] { "mSmallMapIcon", "mBigMapIcon" })
                    {
                        Array icons = GameApi.GetField(w, worldType, field) as Array;
                        if (icons == null) continue;
                        foreach (object icon in icons)
                        {
                            if (icon == null) continue;
                            int mapNo = Convert.ToInt32(GameApi.GetField(icon, null, "mapNo"));
                            GameObject go = GameApi.GetField(icon, null, "gameObject") as GameObject;
                            if (go == null || !places.Contains(mapNo) || Convert.ToBoolean(GameApi.Invoke(save, null, "GetVisitMap", mapNo))) continue;
                            foreach (Component c in go.GetComponentsInChildren(sprite, true))
                            {
                                Behaviour b = c as Behaviour;
                                if (b != null && b.enabled) { b.enabled = false; hidden++; }
                            }
                        }
                    }
                if (hidden > 0 && revealLogs < 6) { revealLogs++; MelonLogger.Msg("map key: World view: hid " + hidden + " icon sprites of places not visited yet (" + worlds.Count + " world map)"); }
            }
            catch (Exception e) { revealFailed = true; MelonLogger.Msg("map key: World view place check failed: " + (e.InnerException ?? e).Message); }
        }

        // Each frame the map is up: the switch, the snapshot fade and the visited-places rule.
        private static void TickViews(float dt)
        {
            if (switching) TickSwitch(dt);
            TickSnapFade();
            object mr; bool world;
            if (!MrMap.Ready(out mr, out world)) return;
            if (world) RevealPlaces(mr, false);
            else if (geo != null && geo.Kind == "town") { ShowTownIcons(mr); TownIcons(mr); }
        }

        // 0.11.2: cloudhaacker: the town map shows no church/inn/shop icons. The game adds them under T&D_Map(Clone)/map/icon
        // (GUIMapTownAndDungeon.SetTownIconPos, from guidmap's town marks), the same parent as the arrow, which MR draws (its
        // _townIcons). Not known yet why they do not show: this lists what is there once per opening and moves anything not on
        // MR's drawing layer onto it (NGUI only copies the parent's layer when a child is added).
        // 0.11.5: the game's copies of the town's place icons (inn(Clone), church(Clone), ... under map/icon, already placed)
        // sit at alpha 0 in MR's map: the game's own fade-in never runs there (log 0.11.4). They are set to full alpha here,
        // a few times a second while a town map is shown. MR's Icons button (R1) still hides the whole icon layer.
        private static float townIconsFixAt;
        private static int townIconsShown;
        private static void ShowTownIcons(object mr)
        {
            float now = Time.unscaledTime;
            if (now < townIconsFixAt) return;
            townIconsFixAt = now + 0.1f;
            try
            {
                Transform icons = MrMap.Field(mr, "_townIcons") as Transform;
                Type widget = GameApi.Find("UIWidget");
                if (icons == null || widget == null) return;
                int n = 0;
                foreach (Component c in icons.GetComponentsInChildren(widget, false))
                {
                    if (!c.name.EndsWith("(Clone)")) continue;
                    if (!HeadlessMap.IsPlaceSprite(GameApi.GetField(c, null, "mSpriteName") as string)) continue;
                    object a = GameApi.Invoke(c, null, "get_alpha");
                    if (a is float && (float)a < 0.99f) { GameApi.Invoke(c, null, "set_alpha", 1f); n++; }
                }
                if (n > 0 && townIconsShown < 4 && Debug) { townIconsShown++; MelonLogger.Msg("map key: town icons: showed " + n + " place icons the game left invisible"); }
            }
            catch (Exception e) { townIconsFixAt = now + 30f; MelonLogger.Msg("map key: town icon show failed: " + (e.InnerException ?? e).Message); }
        }

        private static float townIconsAt;
        private static string townIconsLog;
        private static int townIconsLogs;
        internal static bool townIconsChecked;
        private static bool townIconsDetailed;

        private static object Safe(object o, string getter)
        {
            try { return GameApi.Invoke(o, null, getter); } catch (Exception) { return "?"; }
        }

        // Once per game session: every NGUI widget under map/icon with what decides whether it is drawn (0.11.3 diagnosis of
        // the missing church/inn/shop icons: their objects are on and on MR's layer, yet not seen).
        private static void TownIconDetails(object mr, Transform icons)
        {
            Type widget = GameApi.Find("UIWidget");
            Camera cam = MrMap.Cam(mr);
            if (widget == null) return;
            int lines = 0;
            foreach (Component c in icons.GetComponentsInChildren(widget, true))
            {
                if (lines++ >= 45) break;
                Behaviour b = c as Behaviour;
                Vector3 vp = cam != null ? cam.WorldToViewportPoint(c.transform.position) : Vector3.zero;
                object panel = Safe(c, "get_panel");
                if (Debug) MelonLogger.Msg(string.Format("map key:   icon widget {0} sprite '{1}' {2}{3} depth {4} alpha {5} color {6} visible {7} local {8} scale {9} on screen {10:0.00},{11:0.00} panel {12} (depth {13})",
                    c.name, GameApi.GetField(c, null, "mSpriteName"), c.gameObject.activeInHierarchy ? "on" : "OFF", b != null && b.enabled ? "" : " (widget disabled)",
                    Safe(c, "get_depth"), Safe(c, "get_alpha"), Safe(c, "get_color"), Safe(c, "get_isVisible"),
                    c.transform.localPosition, c.transform.lossyScale, vp.x, vp.y,
                    panel is Component ? ((Component)panel).name : "none", panel != null ? Safe(panel, "get_depth") : null));
            }
        }
        private static void TownIcons(object mr)
        {
            float now = Time.unscaledTime;
            if (now < townIconsAt) return;
            townIconsAt = now + 0.5f;
            try
            {
                Transform icons = MrMap.Field(mr, "_townIcons") as Transform;
                int layer = Convert.ToInt32(MrMap.Field(mr, "_layer"));
                if (icons == null) return;
                int n = 0, inactive = 0, moved = 0;
                var names = new System.Text.StringBuilder();
                foreach (Transform t in icons.GetComponentsInChildren<Transform>(true))
                {
                    if (t == icons) continue;
                    n++;
                    if (!t.gameObject.activeInHierarchy) inactive++;
                    if (t.gameObject.layer != layer) { t.gameObject.layer = layer; moved++; }
                    if (n <= 24) names.Append(n > 1 ? ", " : "").Append(t.name).Append(t.gameObject.activeSelf ? "" : " (off)");
                }
                object marks = GameApi.Invoke(null, GameApi.Find("guidmap"), "get_GetTownMarkNum");
                string line = string.Format("map key: town icons: {0} objects under map/icon ({1} not showing, {2} moved to MR's layer {3}), the game lists {4} town marks: {5}",
                    n, inactive, moved, layer, marks, names);
                if (Debug && (!townIconsChecked || moved > 0) && line != townIconsLog && townIconsLogs < 8) { townIconsLogs++; townIconsLog = line; MelonLogger.Msg(line); }
                townIconsChecked = true;
                if (Debug && !townIconsDetailed) { townIconsDetailed = true; TownIconDetails(mr, icons); }
            }
            catch (Exception e) { if (townIconsLogs < 8) { townIconsLogs++; MelonLogger.Msg("map key: town icon check failed: " + (e.InnerException ?? e).Message); } }
        }

        // The World view enlarged past MR's 12x around the arrow, then the snapshot pinned on the arrow, both over MR's picture
        // and under the fly-away's 3D view.
        private static void DrawSnapshot()
        {
            if (Event.current.type != EventType.Repaint) return;
            bool magnify = switching && swEff > MrMaxZoom;
            bool snap = snapOn && snapTex != null && snapAlpha > 0f;
            bool dark = switching && swDark > 0.001f;
            if (!magnify && !snap && !dark) return;
            object mr; bool world;
            if (!MrMap.Ready(out mr, out world)) return;
            // The town's picture is held by the artwork's middle (0.13.2), so on the town map it goes there too. Pinned on the hero's arrow it
            // jumped to a corner for a moment (0.22.0, cloudhaacker).
            Vector2 p = world ? ArrowViewport(mr, true) : ArtCentreViewport(mr);
            float W = Screen.width, picH = Screen.height * Mathf.Clamp01(MrMap.PictureShare(mr));
            float ax = p.x * W, ay = (1f - p.y) * picH;
            float live = switching ? swEff : MrMap.Zoom(mr);
            GUI.BeginGroup(new Rect(0f, 0f, W, picH));
            if (magnify && world)
            {
                Texture pic = MrMap.Picture(mr);
                float m = swEff / MrMaxZoom;
                GUI.color = Color.white;
                if (pic != null) GUI.DrawTexture(new Rect(ax - ax * m, ay - ay * m, W * m, picH * m), pic, ScaleMode.StretchToFill, false);
            }
            if (dark && world)
            {
                if (blackTex == null) { blackTex = new Texture2D(1, 1); blackTex.SetPixel(0, 0, Color.black); blackTex.Apply(); }
                GUI.color = new Color(1f, 1f, 1f, Mathf.Clamp01(swDark));
                GUI.DrawTexture(new Rect(0f, 0f, W, picH), blackTex, ScaleMode.StretchToFill, true);
            }
            if (snap)
            {
                float s = live / Mathf.Max(0.001f, snapZ);
                float ox = snapAnchor.x * W * s, oy = (1f - snapAnchor.y) * picH * s;
                GUI.color = new Color(1f, 1f, 1f, Mathf.Clamp01(snapAlpha));
                GUI.DrawTexture(new Rect(ax - ox, ay - oy, W * s, picH * s), snapTex, ScaleMode.StretchToFill, snapBlend);
            }
            GUI.color = Color.white;
            GUI.EndGroup();
        }

        // The map's own close (its button, B) runs our closing first, then the close.
        private static void PatchClose()
        {
            try
            {
                Type guiMap = GameApi.Find("GUIMap");
                if (guiMap == null) return;
                var harmony = new HarmonyLib.Harmony("maphaacks.mapclose");
                HarmonyLib.HarmonyMethod pre = new HarmonyLib.HarmonyMethod(typeof(MapKey).GetMethod("BeforeClose", BindingFlags.Static | BindingFlags.NonPublic));
                foreach (string name in new[] { "CloseButton", "OnClickPhysicalBackButton" })
                {
                    MethodInfo m = guiMap.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (m != null) harmony.Patch(m, pre);
                }
                // Masterpiece Reborn's own close (B on its full-width map) stops drawing the map before it asks the game to close,
                // so it is caught first; our closing then closes the map itself.
                Type mrType = GameApi.Find("DQ8MR.Mods.Toolkit.MapUi");
                MethodInfo mrClose = mrType != null ? mrType.GetMethod("Close", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null) : null;
                if (mrClose != null) harmony.Patch(mrClose, new HarmonyLib.HarmonyMethod(typeof(MapKey).GetMethod("BeforeMrClose", BindingFlags.Static | BindingFlags.NonPublic)));
                MethodInfo select = mrType != null ? mrType.GetMethod("SelectView", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) : null;
                if (select != null)
                    harmony.Patch(select, new HarmonyLib.HarmonyMethod(typeof(MapKey).GetMethod("BeforeSelectView", BindingFlags.Static | BindingFlags.NonPublic)),
                        new HarmonyLib.HarmonyMethod(typeof(MapKey).GetMethod("AfterSelectView", BindingFlags.Static | BindingFlags.NonPublic)));
                else MelonLogger.Msg("map key: Masterpiece Reborn's view switch not found; the town/World switch stays a plain cut");
                MethodInfo off = guiMap.GetMethod("FieldOff", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (off != null) harmony.Patch(off, new HarmonyLib.HarmonyMethod(typeof(MapKey).GetMethod("HoldFieldOff", BindingFlags.Static | BindingFlags.NonPublic)));
            }
            catch (Exception e) { MelonLogger.Msg("map key: map close not hooked: " + e.Message); }
        }

        private static bool BeforeMrClose()
        {
            if (closeOwn || state != State.Open || geo == null || Opens != 2 && !byHands) return true;
            BeginClose();
            if (state != State.Gathering && state != State.FadingOut && state != State.HandsClosing && homing < 0f && !(switching && swCloseAfter)) return true;
            PlayCloseSound();
            return false;
        }

        // The sound Masterpiece Reborn's close plays (GUISound.PlaySystemSe 42), since its close does not run.
        private static void PlayCloseSound()
        {
            try
            {
                Type snd = GameApi.Find("GUISound");
                MethodInfo play = snd != null ? snd.GetMethod("PlaySystemSe", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) : null;
                if (play == null) return;
                Type id = play.GetParameters()[0].ParameterType;
                play.Invoke(null, new object[] { Enum.ToObject(id, 42) });
            }
            catch (Exception) { }
        }

        private static bool BeforeClose(object __instance)
        {
            if (closeOwn || state != State.Open || Opens != 2 && !byHands || BridgeMod.Map.Owns(__instance)) return true;
            BeginClose();
            return state != State.Gathering && state != State.FadingOut && state != State.HandsClosing && homing < 0f && !(switching && swCloseAfter);   // our closing runs first and closes the map itself
        }

        // The game's field camera. The game switches it off while its map is open (so Camera.allCameras no longer lists it),
        // so the one found when the map was opened is kept for closing.
        private static Camera gameCam;
        private static Camera MainCamera()
        {
            if (state == State.Idle || gameCam == null)
            {
                Camera found = null;
                foreach (Camera c in Camera.allCameras) if (c.name == "a main") { found = c; break; }
                if (found == null)
                    foreach (Camera c in Resources.FindObjectsOfTypeAll<Camera>()) if (c != null && c.name == "a main" && c.gameObject.scene.IsValid()) { found = c; break; }
                if (found == null) found = Camera.main;
                if (found != null) gameCam = found;
            }
            return gameCam;
        }

        private static float HeroHeight(Transform h)
        {
            Bounds b = new Bounds(h.position, Vector3.zero);
            bool any = false;
            foreach (SkinnedMeshRenderer r in h.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            return any && b.size.y > 0.5f ? b.size.y : 2.3f;
        }

        // Masterpiece Reborn's Hide/Show UI (action 3) answers "not pressed" while it comes from the map button.
        private static void PatchHideShow()
        {
            if (hideShowPatched) return;
            hideShowPatched = true;
            try
            {
                Type ib = GameApi.Find("DQ8MR.Mods.Toolkit.InputBindings");
                if (ib == null) return;
                var harmony = new HarmonyLib.Harmony("maphaacks.mapkey");
                HarmonyLib.HarmonyMethod pre = new HarmonyLib.HarmonyMethod(typeof(MapKey).GetMethod("NoHideShow", BindingFlags.Static | BindingFlags.NonPublic));
                int n = 0;
                foreach (MethodInfo m in ib.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (m.ReturnType != typeof(bool)) continue;
                    if (m.Name != "Read" && m.Name != "ReadMasked" && m.Name != "ReadRaw" && m.Name != "Held" && m.Name != "Down") continue;
                    ParameterInfo[] ps = m.GetParameters();
                    if (ps.Length == 0 || !ps[0].ParameterType.IsEnum) continue;
                    harmony.Patch(m, pre);
                    n++;
                }
                MelonLogger.Msg("map key: watching " + n + " Masterpiece Reborn button checks for Hide/Show UI");
            }
            catch (Exception e) { MelonLogger.Msg("map key: Hide/Show UI not taken over: " + e.Message); }
        }

        private static bool NoHideShow(object[] __args, ref bool __result)
        {
            if (hideUiPref == null || hideUiPref.Value || __args == null || __args.Length == 0) return true;
            if (Convert.ToInt32(__args[0]) != 3 || ButtonIndex() != Pad.Back) return true;
            if (!Pad.Held(Pad.Back)) return true;
            __result = false;
            return false;
        }
    }

    // Draws the fly-away picture; its own component so its GUI depth is its own.
    internal class FlyOverlay : MonoBehaviour
    {
        private void OnGUI()
        {
            try { MapKey.DrawOverlay(); } catch (Exception) { }
        }
    }

    // The controller through Masterpiece Reborn's SDL reader (it polls once per frame), Unity's joystick buttons without it.
    internal static class Pad
    {
        public const int B = 1, Back = 4, L3 = 7, R3 = 8;
        private static bool tried;
        private static MethodInfo tick, available, button, axis;
        private static readonly object[] one = new object[1], two = new object[2];

        public static void Update()
        {
            if (!tried)
            {
                tried = true;
                Type sdl = GameApi.Find("DQ8MR.Mods.Toolkit.SdlController");
                if (sdl != null)
                {
                    const BindingFlags S = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
                    tick = sdl.GetMethod("Tick", S);
                    available = sdl.GetMethod("get_Available", S);
                    button = sdl.GetMethod("Button", S, null, new[] { typeof(int), typeof(int) }, null);
                    axis = sdl.GetMethod("Axis", S, null, new[] { typeof(int) }, null);
                }
            }
            try { if (tick != null) tick.Invoke(null, null); } catch (Exception) { tick = null; }
        }

        private static bool Sdl
        {
            get { try { return available != null && button != null && (bool)available.Invoke(null, null); } catch (Exception) { return false; } }
        }

        // 0 left X, 1 left Y (up is +), 2 right X, 3 right Y (down is +), 4 and 5 the triggers. Without SDL only the stick, through Unity's own axes.
        public static float Axis(int i)
        {
            float v = 0f;
            try
            {
                if (Sdl && axis != null) { one[0] = i; v = (float)axis.Invoke(null, one); }
                else if (i < 2 && !Input.GetKey(KeyCode.W) && !Input.GetKey(KeyCode.A) && !Input.GetKey(KeyCode.S) && !Input.GetKey(KeyCode.D)
                    && !Input.GetKey(KeyCode.UpArrow) && !Input.GetKey(KeyCode.DownArrow) && !Input.GetKey(KeyCode.LeftArrow) && !Input.GetKey(KeyCode.RightArrow))
                    v = Input.GetAxisRaw(i == 0 ? "Horizontal" : "Vertical");
            }
            catch (Exception) { }
            return Mathf.Abs(v) < 0.2f ? 0f : v;
        }

        public static bool Held(int b) { return Read(b, 0); }
        public static bool Pressed(int b) { return Read(b, 1); }

        private static bool Read(int b, int phase)
        {
            if (Sdl)
            {
                two[0] = b; two[1] = phase;
                try { return (bool)button.Invoke(null, two); } catch (Exception) { return false; }
            }
            int unity = b == B ? 1 : b == Back ? 6 : b == L3 ? 8 : b == R3 ? 9 : -1;
            if (unity < 0) return false;
            KeyCode k = KeyCode.JoystickButton0 + unity;
            return phase == 1 ? Input.GetKeyDown(k) : Input.GetKey(k);
        }
    }
}
