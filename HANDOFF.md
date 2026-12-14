# DualScreenBridge: project state and handoff

> **Moved 2026-11-30.** The mod, the Windows viewer, MapCamera and this file now live in [cloudhaacker/DQ8MR-Map-Haacks](https://github.com/cloudhaacker/DQ8MR-Map-Haacks) (history kept): `DualScreenBridge/` is the mod (renamed to Map Haacks after Phase 1 is tested), `viewer/` the Windows viewer, `MapCamera/` the photo tool, `docs/` the bridge protocol. The Android app (DroidDeck DS) stays in [cloudhaacker/DroidDeck-DualScreen](https://github.com/cloudhaacker/DroidDeck-DualScreen), branch `dual-screen-map`, where APKs are built by CI. Paths in older entries below that start with `mods/DualScreenBridge/` now start at the repo root. Roadmap: https://claude.ai/artifact/N5gwX9JJwRPUvWqmPrR2b8


Read this first when picking the project up in a new session.

## Current state (2026-11-19; read this block first)
- Repo `cloudhaacker/DroidDeck-DualScreen`, branch `dual-screen-map`, now DroidDeck 0.7.1 merged with all fork features (see the 0.7.1 merge section at the end). `main` is plain upstream (GitHub's Sync fork only updates `main`); never install its APK.
- App builds: CI "Build APK" (`gh workflow run "Build APK" --ref dual-screen-map`) is the only compile check; the APK is the `droiddeck-apk` artifact (about 188 MB, carries its own add-on packs). Package `com.droiddeck.dualscreen`, repo test key, so it installs beside official DroidDeck. The red sign/packs/publish jobs need upstream secrets and always fail in the fork; only "Compile APK and Android tests" matters.
- Mod: latest DLL v0.7.6 (Phase 1: mod draws the chest icons, star at the arrow's scale, app lists the town art it keeps), needs the new APK and viewer, built, untested. v0.7.5 with the chest-icon APK 257be4f tested 2026-11-29 on the Thor and Windows: both fine. v0.7.4 tested 2026-11-29 on Windows: art shows in the viewer, chests show and turn grey; still a jump to the map centre entering Kalderasha's house and the well (same map number). v0.7.3 (sharp town art) tested 2026-11-29 on the Thor: sharp; the Windows viewer showed no town art (art name had '/' in it). v0.7.2 (live towns and dungeons) tested 2026-11-29: hero spot matches the game's own marker to a pixel in Farebury, buildings and Waterfall Cave levels 1-2; art too blurry (fixed in 0.7.3); entering a building briefly shows the map centre with a north arrow before the star; star too small; MR chest markers not shown. v0.7.1 (place dots) tested 2026-11-29 on the Thor and Windows: dots right, no flicker; could not zoom out past about a continent (fixed in the 0.7.2 APK/viewer). v0.7.0 (live field map v1) tested 2026-11-29 on the Thor and the Windows viewer: works. v0.6.58 (live pos probe) tested 2026-11-28: works. v0.6.57: live map probe off. v0.6.56 tested 2026-11-28: probe worked; world map flash still there. v0.6.55 tested 2026-11-28: world map icons correct in town (brief flash of all icons when the copy opens); probe found no picture. v0.6.53 did not hide anything in town (filter inverted). v0.6.52 confirmed 2026-11-28: the World view knows where the hero is from the start and follows death warps and teleports. v0.6.51's field-memory approach is replaced by v0.6.53. v0.6.50 confirmed: full scrollable area map in the field, zoom kept, follows the hero. Earlier releases (town/area/world maps, Icons button, idle screens, boot credit, auto-open, per-game bottom screen) all tested and working.
- Screen zoom (app only, any game, no mod) confirmed working on the Thor in Dragon Quest III HD-2D Remake: no slowdown, smooth pinch and drag, settings kept per game.
- Steam: Steam client ARM64 is the setting to use generally. x86-64 (FEX) broke on 2026-11-19 because Valve's x86 beta client updated to a build the arm64 client did not have yet, so DroidDeck could not borrow the arm64 web helper and the x86 one crashed its GPU process (menus blank, stuck on "Checking Steam"). John finds x86-64 smoother for DQ8MR; wishlist: per-game Steam client choice (the choice is per session, and each client keeps its own installed games, so a per-game choice means a per-game session start with that client).
- Hard rule: `SettleSeconds` stays 2.5 s for boot, save loads and fights (1.0 s once broke input).
- Open mod items, in order: (1) v0.6.56 test (icon flash, live map probe); nicer volume indicator (DroidDeck look, maybe the DroidDeck icon); (2) scrolled view jumps when a re-layout happens while scrolled away from the hero; (3) in-game options menu; (4) icons for unvisited places on the area map (check a town with an unfound shop). Restoring upstream's default bottom screen with the game map opt-in per game is done.
- Working agreements: one fix per release (small bundles only if John agrees); DLL named `DualScreenBridge-verX.Y.Z.dll`; each release updates this file, commits, pushes and states at the top whether it is DLL only or also needs a new APK. John tests on the Ayn Thor and sends `MelonLoader/Latest.log` plus screenshots; read logs in full before diagnosing. John is not a coder: plain language, one opening sentence saying what comes next.

## Goal
A persistent, live area or world map on the Ayn Thor's bottom screen for Dragon Quest VIII Masterpiece Reborn
(DQ8MR, Unity 2017.4.8 Mono, MelonLoader 0.5.7 under Proton), through a "Dual screen" mode in the
DroidDeck Dual Screen fork. John (the owner) is not a coder: Claude writes the code, John tests on the device and
sends `MelonLoader/Latest.log` plus screenshots.

## Pieces
- App (this repo): `MapBridge.kt`, `SecondScreenPresentation.kt`, docs in `docs/dual-screen-map-bridge.md`.
  Bridge protocol on 127.0.0.1:47200 (u32 length, u8 type, payload; 1 image, 2 title, 3 command).
- Mod (this folder): `BridgeClient.cs` (socket), `GameApi.cs` (reflection helpers, auto map mode),
  `HeadlessMap.cs` (a private copy of the game's map window drawn by its own camera into a RenderTexture),
  `DualScreenBridge.cs` (Harmony hooks, pump, back-off). Build: `build.sh MANAGED_DIR MELONLOADER_DIR OUT_DIR`.
- The game's own toolkit class `DQ8MR.Mods.Toolkit.MapUi` takes over every `GUIMap`; the copy must keep clear of it.

## What the copy must never do to the real game (each one was a real bug)
1. Run `MapUi.Attach` / `MapUi.Release` (black full-width map with controller hints on the top screen; Release also
   runs from `GUIMap.OnDestroyInner` after the copy is gone, so the copy's map window is remembered by reference).
2. Run `GUIMap.StartMap/EndMap/FieldOff/FieldOn` (HUD hiding, field camera shutoff).
3. Push or pop `UICamera` interfaces, or lock/unlock input (controller stops responding). Locks also happen in
   `GUIMapWorld.OnExchangeWorldLocal/AlphaFadeUpdate`, so those run inside an "own call" depth counter.
4. Use `CapturedBgNGUI` (captures the menu camera and ORs a layer into its culling mask): its Enable/Disable/
   set_RenderCamera/SetLocalPosition are no-ops during own calls, the menu camera mask is held to its original value
   while the copy exists, and the stray captured-background object is hidden.
5. Leave any part on the game's menu layer 8: all parts are moved back to the copy's own layer (30 or lower since v0.6.18; 31 belongs to the toolkit minimap camera) just before each camera culls.
6. Rebuild itself in a loop: it starts only after an Area or World tap and backs off after 4 quick closes.

## v0.6.4 log findings (first log with leak and camera logging)
- Leak found: `StateFlowBase.Update > GUIMap.UpdateStatus > GUIMapCommon.OnUpdate > GUIMapTownAndDungeon.OnUpdate >
  GUIDelayWindow.MoveWindow > UITweener.Play > TweenPosition.ChangeEnabled > UICamera.LockInput` ran for real, because
  the copy's per-frame update was not inside an own call. v0.6.5 wraps `StateFlowBase.Update` as an own call.
- About 1s after the copy was created the game's `m1 menuBg` camera (full screen, depth 30) went from mask 0x80000 /
  clear Depth to mask 0x0 / clear Color. A full-screen camera clearing to a colour over the field camera would give a
  black top screen; the call that changed it is not attributed yet. Check whether it still happens in v0.6.5.
- Later in that run `CapturedTexture` came on, then `a main` and `m2 menu` went off; unknown whether that was the game
  reacting to something John pressed.
- The game's own `CapturedBGNGUI(Clone)` (parent AppSystem) exists before the copy; v0.6.3 deactivated it as a "stray".

## Cause of the black top screen (found from the IL, v0.6.6 fix)
- `BackGroundUI` is the game's single menu-background object (the `m1 menuBg` camera). `GUIMapTownAndDungeon` and
  `GUIMapWorld` `SetMapDrawItem` call `BackGroundUI.DispStart` and `SetSolidColor` (mask 0, clear Color, full screen
  black over the field); `ResetMapDrawItem` calls `DispEnd` to restore it. The copy ran the first and never the second
  on the real object. v0.6.6 makes both `SetMapDrawItem`/`ResetMapDrawItem` own calls and skips those three
  `BackGroundUI` methods during own calls.
- The game's item-menu world map command (`fldcmd_item._EVM_FIELD_CMD_WORLD_MAP`) sets `GUIMap.gMapMode` directly, so a
  World tap in a town now uses mode 1 without the `CheckOpenFieldMap` check (untested; watch dungeons).
- The v0.6.5 test log was actually still v0.6.4 (same file hash), so the `StateFlowBase.Update` fix is untested alone.
- Tool: a small Mono.Cecil search (`IlFind`, types/calls modes) built with `mcs` against MelonLoader's Mono.Cecil.dll
  reads the game's Assembly-CSharp.dll.

## v0.6.6 result and v0.6.7
- v0.6.6 confirmed on device: no leak lines, `m1 menuBg` untouched, map stays on the bottom screen, area and world both
  work, game playable. Remaining: a brief fade to black with the slime loading icon when a view starts or switches.
- Cause: `GUIMapTownAndDungeon.OnUpdate` and `GUIMapWorld.OnUpdate` call `mloop.GetMainScene().FadeOut`, wait on
  `FadeCheck`, then `FadeIn` on the real main scene. v0.6.7 skips `dqCScene.FadeOut/FadeIn` during own calls and makes
  `FadeCheck` return true so the copy's state machine does not stall.
- `GUIMapWorld.OnUpdate` also calls `CCameraControl.applyCameraDistance` on the real scene camera; untouched so far.
- One fix per release, tested on device each time. Order agreed with John: 1 fade (v0.6.7), 2 auto-start the map on
  game load (set `Armed` once connected), 3 app-side default for Game map second-screen mode (`SessionActivity`,
  `SessionPrefs`), 4 map features (icons on/off, touch pan and zoom, hide unvisited places).
- Possible later cleanup: for the world copy the stray hider deactivates the game's shared `CapturedBGNGUI(Clone)`.

## v0.6.7 result and v0.6.8
- v0.6.7 on device: the fade and slime icon are gone. New problems John reported: a small camera jump behind the hero
  and a hiccup when switching between Area and World; after closing the real map opened from the item menu, the bottom
  map goes black for about a second while the copy is rebuilt; after the real world map had run once the bottom world
  map showed only the visited icons (before that it showed every icon, even unvisited places).
- Bug in v0.6.7: the copy's state machine sat in `WaitOpenFadeIn` forever (log: `world=False / WaitOpenFadeIn`) because
  `FadeCheck` always reported "finished". The game waits for finished after `FadeOut`, but after the open-time `FadeIn`
  it waits for one unfinished frame (`FadeCheck` false) and then moves on; the close path waits for finished.
  v0.6.8 records the frame of a skipped own `FadeIn` and reports unfinished for that frame and the next.
- The `FadeCheck(int)` overload fails to patch (IL compile error); the map windows only call the parameterless one, so it
  is no longer hooked.
- Ideas for the jump and hiccup (unconfirmed): the rebuild frame is large (destroy, instantiate 84 to 366 transforms,
  new RenderTexture) and the field camera follow may overshoot after a long frame; keep both copies built and only
  switch which one is active; hold the last frame instead of sending the black first frames of a new copy.
- Icons: `GUIMap.StartMap` is skipped for the copy (`SkipOwn`), so whatever it sets up for the visited-place data may not
  run; the real world map filling in the data suggests static state is set there or in `guidmap.InitGuidMap`.
- `worldview_2.resetCameraFlag` is set by `FieldGUIMenu.Open` and by the close path of `GUIMapWorld.OnUpdate`.

## v0.6.8 result and v0.6.9
- v0.6.8 on device: the world copy reaches `UpdateSmallMap`, no warnings, no leak lines. The camera jump happens only
  with World (the world copy is much heavier: 366 transforms against 84, a big map texture, a screen-capture fade) and
  is probably the long frame while it builds; no camera call was found in the world startup code. John uses Lossless
  Scaling frame generation (may amplify a long frame; test with it off).
- v0.6.9: `Armed` starts true, so the copy builds by itself once the bridge is connected and the player is in the
  field (the app's bridge listens all session, and the mod only connects when `BL_MAP_BRIDGE` is there, so users without
  the app are unaffected; the app does not yet tell the mod whether Game map mode is selected). Frames are not sent
  until `HeadlessMap.Ready` (first window re-layer plus 0.4s, or 3s), so the second screen keeps the previous picture
  instead of showing the black first frames of a rebuilt copy.
- Next: build both copies once and only switch which one renders (fixes the hiccup and jump; the copies share the
  static `GUIMap.mapMode`, which `GUIMap.UpdateStatus` reads every frame, so each copy's update needs its own mode),
  ideally while the game loads. Then the app default (needs an app build), then map features.
- Launch options go through DroidDeck; John will try `--melonloader.hideconsole` (documented for current
  MelonLoader, untested on 0.5.7). A loading message on the second screen can wait.

## v0.6.9 result and v0.6.10
- v0.6.9 on device: auto-start broke loads. Church and inn save loads hang on a black screen with the slime icon and a
  message that cannot be advanced; entering a town leaves the top screen black until the item-menu map is opened and
  closed; stutter in town; slowdown on the way to field and dungeon. Cause (partly unconfirmed): the copy was built while
  the game was loading, changing maps or showing a message window.
- v0.6.10: the copy is only built after the game's own "player free" test (`GameApi.PlayerFree`: walking loop, control
  mode 1/5/8, no message window) has been true for 4s on the same map; a map change destroys the copy. The mode values
  are inferred; the log prints "player free: ..." with the values on every change. If it never turns true, check there.
- Timing log every 15s while a copy exists: "perf ms: poll ...; tick ...; capture ..." (avg and max per piece) to find
  the stutter. Camera diagnostics now only run for the first 30s of a copy.
- Next: read those logs, then build both copies once (hiccup/jump), app default, map features.

## v0.6.10 result and v0.6.11
- v0.6.10 on device: church saves load now. The copy is built 4s after "player free: True" and nothing hangs.
- Cutscene (king, on leaving town): John sees roughly 10s pauses between text prompts. In both field logs the copy is
  gone for the whole cutscene (no perf lines; removed silently by a map change, no player, or no map, which v0.6.10 did
  not log) and the mod's own measured work stays tiny (poll max 6.7ms, tick max 5ms, capture max 61ms). The poll counter
  shows the main thread not running Update for about half of those windows: 64 polls in 119s and 37 in 86s, against
  14 or 15 per 15s in normal play. So the stalls overlap time with no copy and are not explained by the measured work.
  Unresolved; the A/B test is the same cutscene and fight with Game map mode off (mod idle).
- Battle: the copy survives the fight (perf lines and captures continue), and nothing rebuilds it. About 1.2s before the
  fight the game removes the `m1 menuBg`, `BalloonCamera` and `ConvMapPosCamera` cameras, then renames the main camera
  from `a main` to `a battle` (it is `a main` again by 51:19 in the second log). After the fight the bottom picture is
  gone while the copy is still Alive; tapping Area or World, or opening the item-menu map, rebuilds it and fixes it.
  The top-screen flash is probably the copy drawn by a freshly created camera until `Isolate` (every 1s) strips its
  layer; unconfirmed.
- v0.6.11: `GameApi.InBattle` (a camera named `a battle`) destroys the copy as soon as a fight starts; the normal 4s
  settle rebuilds it afterwards, and the second screen keeps the last picture meanwhile.
- v0.6.11 logging: `map copy removed: <reason> (age)`, `battle: true/false`, and `frame hitch: Ns, the mod used Mms of
  it; copy ...; battle ...; player free ...` for frames over 0.75s after the field was first reached (40 lines at most).
  A hitch line with the mod near 0ms points at the game or the device, not the mod.
- Next: read the hitch lines. If the top screen still flashes, strip the copy's layer from every camera in `OnPreCull`
  instead of once a second. If the copy turns out to cost frames, render its camera on demand (a few times a second,
  when a capture is due) instead of every frame.

## v0.6.11 result and v0.6.12 (trace build)
- v0.6.11 on device: the fight fix works in the log (`battle: True`, `map copy removed: battle`, `battle: False`, copy
  rebuilt 4s later). John's visual check of the bottom map after a fight is still to confirm.
- The pauses are not the mod. Hitch lines in the king cutscene: 11 frames of 9 to 12.7s (about 115 of 146s) with no copy
  and the mod at about 1ms; the fight start has four 2s frames with the copy already gone. John also saw the same
  slowdowns and freezes with no mod DLL, in official DroidDeck, and with lower resolution and graphics quality, so not
  the fork, not the mod and not gpu fill. The stall lengths cluster near 9.5s and 12.5s, which looks like a timed wait.
- With the copy up there are runs of 2s frames (town and field); that part is probably the copy's per-frame render and
  readback and is a separate, smaller cost. Idea still open: render the copy camera on demand instead of every frame.
- John reports that near the waterfall by the next dungeon the game almost stops and speeds up again toward town.
- v0.6.12 adds no behavior change except the `DualScreenBridge.nocopy` flag file (next to the game's exe), which keeps
  the copy from ever being built so a run measures the game alone. It adds measurement that also runs with no bridge
  connected (official DroidDeck, GameNative, plain Wine), once the field has been reached:
  - `FrameTrace` (Camera.onPreCull/onPreRender/onPostRender plus Update, LateUpdate and end of frame) splits each frame
    into update, late-update, render, after-render and present; every 3s it logs `trace:` with map number, main camera
    position, fps, those phases, GC counts, heap, rss and swap, pressure-stall numbers, sensors and the three costliest
    cameras. A frame over 0.75s adds its phases and GC counts to the `frame hitch:` line. When the 3s average is under
    20 fps (at most every 10s) `trace detail:` lists the main camera target size, post effects, visible and transparent
    renderers by shader, lights, particles and quality settings.
  - `StallProbe` (background thread, `ProcInfo` reads the host's /proc through Z:) watches the main thread's heartbeat.
    During a stall of a second or more it logs `stall probe:` with the main thread's state, kernel wait function and
    syscall number every 1.5s, the busiest threads by cpu time (their names show shader compile, audio or gfx threads),
    memory, pressure-stall and sensor numbers. A main thread asleep (S, futex or ppoll) with no busy thread means a wait or
    timeout; a main thread running (R) or a busy thread means real work (emulation overhead, shader compile, GC).
  - The startup `system:` line gives the gpu, graphics API, cpu, ram, vsync and quality; the `sensors:` line says whether
    temperature, cpu clock and gpu load are readable and how many threads /proc shows (0 means /proc is not readable).
- Parser and probe were tested locally on Linux with a fake stall (`ProcInfo.ParseStat` handles names with spaces and
  brackets). Exited threads drop out of /proc, so their cpu is not counted. Whether Wine can read /proc, /sys and
  the Adreno gpu files on the Thor is untested.
- Next: read the traces from the cutscene and the waterfall in DroidDeck, then in GameNative.

## Status (v0.6.6, v0.6.4 and v0.6.5 changes included)
- v0.6.1 and v0.6.3 logs were clean but John still lost the top screen and controller after opening the map below.
  The v0.6.3 log shows no blocked or leaked calls at all, so it cannot say which call reaches the real game.
- v0.6.4 (source only until built): the prefab is instantiated under the copy's root inside an own call, so Awake and
  OnEnable are owned (before, ownership only existed after Instantiate returned); the copy is removed with
  DestroyImmediate inside an own call, so its OnDestroy cleanup (input unlock, captured background) no longer runs for
  real at end of frame; the camera is disabled before its RenderTexture is released; the stray captured-background hider
  skips objects that existed before the copy.
- v0.6.4 logging to read first: "reached the real game from the map copy" (hooked calls with the stack),
  "before/after/changed camera" dumps (enabled state, mask, depth, clear flags), "controller focus" (NGUI selected object).
- World tap inside a town uses the world map (mode 1) when `CheckOpenFieldMap` allows it (v0.6.2).
- Icons now appear on the bottom map.

## v0.6.12 trace result (John's test: voices off, 3DS options off, top 60 fps, game 30 fps, frame gen on)
- Normal play: ~25 fps, update ~10 ms, render ~3 ms, present ~21 ms, gpu busy ~23 %, GC ~0, no memory pressure, 74-83 C.
- Stalls (1.5-2.2 s frames) sit in the **present** phase. During them gpu busy drops to 1-5 % and cpu PSI drops too, so
  the game is waiting on something outside it (swapchain/driver/compositor), not computing. Max stall is always about 2 s,
  which looks like a timeout.
- Stalls happen with the copy gone (fights) and without the mod DLL, so the mod is not the cause. Temperature is the same
  during stalls as during smooth play, so not throttling.
- Waterfall: a 50 s collapse (~2 fps) at world pos about (-1514,34,-1073) to (-1489,32,-1044), repeatable by position.
- Renderer is OpenGLCore via Zink on Turnip (Vulkan). Ideas: force DX11 (DXVK) with -force-d3d11, other Turnip/Mesa, A/B frame gen.
- Per-thread probe is blind on his Wine (/proc/self/task unreadable).
- Candidates for v0.6.13: render the copy camera on demand; strip layer 31 in OnPreCull.

## v0.6.13: capture off the main thread
- John fixed the freezes with default GPU drivers, CachyOS proton, game 30 fps, screen 60 fps, no frame gen. With the map mod on he still sees micro stutters.
- Cause found in the old logs: `capture` averaged 26 ms (max 37) every 0.25 s on the main thread (ReadPixels + EncodeToJPG).
- v0.6.13: main thread only does ReadPixels + GetRawTextureData; a worker encodes with `JpegEncoder.cs` (baseline 4:4:4, checked against PIL). A busy worker drops the new frame. `perf ms:` line now shows `capture` (main), `encode (worker)`, `dropped`.
- Next if stutter remains: ReadPixels is a GPU sync, so lower the capture rate or size; Relayer() allocates every frame and could be throttled.

## v0.6.13 result and v0.6.14
- v0.6.13 log: freezes gone (one 1.1 s hitch). Main-thread capture dropped from 26 ms to about 9 ms. The worker encode took about 390 ms under Wine, so more than half the pictures were dropped (about 2.5 fps on the second screen).
- Every 3 s trace window still showed one frame of about 200 ms, even with no copy, so the trace itself (the /proc and /sys reads plus the log write) is the suspect.
- v0.6.14: encoder uses a flat-table DCT and 4:2:0 chroma (about 4x faster in a local test); healthy trace windows are logged only every 30 s, and windows with average over 45 ms or a frame over 500 ms are logged in full.

## v0.6.14 result
- John: plays very smoothly. Log: no hitch over 0.75 s after the first scene load (copy none); fights start without a stall; fps 26-29 (game capped at 30); `capture` on the main thread avg 9 ms (max 15-30) every 0.25 s; `encode (worker)` avg about 103 ms (max 172), `dropped` 0, so the bottom screen gets all 4 pictures a second.
- Only the Latest.log was created this time (no MelonLoader folder log); not a problem.
- Remaining cost is the 9 ms main-thread readback four times a second: roadmap item 2 (capture less when nothing changes).

## v0.6.14 second result and v0.6.15
- John: still smooth. Pink map at every fight in the waterfall dungeon (town/dungeon map, mode 2), not on the world/field map; settles after the fight.
- Log timeline (every fight): `player free: False (walking=False mode=1)` then `camera state changed` about 1 s before `battle: True`; the copy is removed at `battle: True`. So the copy keeps drawing for up to a second while the game starts the encounter, and the bottom screen shows the last (pink) picture.
- v0.6.15: the worker samples a grid of pixels; if 20 % or more is magenta the picture is not sent (the last good one stays) and `skipped a pink map picture (mean rgb ...)` is logged (12 at most). `perf ms:` shows `pink skipped`. Each `player free:` line shows the mean colour of the last picture, to tune the test if pink slips through.
- John also finds the 4 s settle delay long now that the game is faster; candidate for the next release (try 2.5 s).

## v0.6.15 result (two saves: waterfall cave "a", first town to waterfall "b")
- John: both run well, no pink map seen. Log: `skipped a pink map picture (mean rgb 144,10,142 magenta 52%)` fires 2-8 times at each dungeon (town/dungeon map) fight, starting when the camera state changes, before `player free: False`; field-map fights show no pink. Filter works. `perf ms:`: capture avg 9 ms main thread, encode (worker) 100-142 ms, dropped 0.
- Only first scene loads hitch (0.8-1.6 s, no copy): the game loading.
- New small bug: after a fight the game's own minimap comes back on the top screen until the copy is rebuilt (4 s settle), then it disappears. The mod has no minimap code, so something the game does when the copy exists hides it.
- IL notes (Assembly-CSharp): in-game minimap is `ButtonPanelWindow.miniMap` (`MiniMap`, tweened, static `guidmap.isMiniMapOpen`); the DQ8MR toolkit class `DQ8MR.Mods.Toolkit.FieldHud` (Tick/LateTick/ToggleMiniMap/HitMinimap, `Hidden` list, `Visible`) also manages it. Not yet found what hides it while the copy exists.
- Plan, one release at a time: (1) v0.6.16 settle delay 4 s -> about 2.5 s plus a log line with `guidmap.isMiniMapOpen` and `FieldHud.Visible` at copy create, copy remove and battle end, to find the minimap trigger; (2) fix the minimap flash; (3) adaptive capture rate (roadmap item 2); (4) strip layer 31 in OnPreCull; then the playable features list below.
- IL tools: `tools/IlDump.cs` (dump a method), `tools/IlFind.cs` (find types/references); build with mcs against MelonLoader's Mono.Cecil.dll.

## v0.6.16: shorter settle and minimap logging (built, untested on device)
- `SettleSeconds` 4 -> 2.5. No other behavior change.
- `GameApi.MiniMapState()` is appended to three log lines: `showing: ...` (copy created), `map copy removed: ...`, and `battle: True/False`. It prints `guidmap.isMiniMapOpen` and the toolkit `FieldHud` statics `Visible`, `_xHidden`, `_noMapHidden`, `MinimapSettling` and `Hidden.Count`. Each value falls back to `?(ExceptionName)` if reflection fails.
- `FieldHud` also has `HitMinimap`, `ToggleMiniMap`, `MinimapCorner`; `_noMapHidden` and `MinimapSettling` are the first suspects for the post-fight flash.
- To read: compare the line at `battle: False` (flash visible) with the one at `showing:` (flash gone). The field that flips there is the trigger. Also check `player free` and `showing` timing with 2.5 s: any hang on save load or in the king cutscene means the delay is too short.
- Test saves: waterfall cave and first town to waterfall, plus a church save.
- Next: fix the minimap flash from that log, then adaptive capture rate, then strip layer 31 in `OnPreCull`.

## v0.6.16 result and v0.6.17 (HUD watch build)
- v0.6.16 on device (church save with king cutscene and two fights, waterfall cave and a fight, then a cave save): 2.5 s settle works, nothing hangs, only one hitch (1.4 s, first scene load, no copy). Copy is rebuilt about 3 s after `battle: False`. Pink filter fine (7 and 11 skipped at the dungeon fights).
- Minimap flash is not caused by the copy: `isMiniMapOpen=True`, `Visible=False`, `_xHidden=True`, `_noMapHidden=True`, `MinimapSettling=False` are identical with and without the copy. Only `FieldHud.Hidden.Count` changes: 15 when the HUD is hidden (already 15 in the same frame the copy is created, so the toolkit hid it first), 0 at `battle: True` (FieldGUIManager gone, list cleared), 8 at `battle: False` (flash), 15 again by the time the copy exists.
- IL (`FieldHud.Tick`): the toolkit hides the HUD under `panelList[2]` (`HideUnder`) only while `Visible` is false and `Replace.On && FieldGUIManager.IsControl && MainLoopMode==1 && MainViewMode==0 && !OverlayGate.CursorBlocked/DialogBlocked && !GameBridge.MenuOpen && !MessageWindowManager.IsOpened && !LoadingSlime.IsRender && !UICamera.IsBlockInput && !FreeCamera.Active && !ScriptFunc.IsPartyTalkMode`; otherwise it restores (`Restore`) when `Hidden.Count > 0`. So after a fight the game's HUD, minimap included, is shown until all of those hold again. Likely the same without the mod; A/B test: `DualScreenBridge.nocopy` flag file, fight, look at the top screen.
- v0.6.17 logs `hud watch start: battle start|battle end|map N` and then every change of `hidden=N` plus each of those inputs (`GameApi.HudInputs`), polled every 0.1 s for 15 s (200 lines at most). Battle edge is detected every 0.25 s in `BridgePump.WatchHud`. No behavior change.
- Next: read which input is false while `hidden` is 8 after a fight. If it is a game or toolkit state we cannot or should not touch, hide nothing and accept it (or hold the settle delay shorter); only act on the minimap if the mod itself causes it.

## v0.6.17 result and v0.6.18 (minimap fix)
- Correction: the v0.6.16 conclusion that the copy does not cause the minimap flash was wrong. John ran v0.6.17 with and without the `DualScreenBridge.nocopy` flag: with no copy the game's minimap on the top screen is never removed. `FieldHud.Hidden` counts (15) and every `HudInputs` value are the same in both runs, so they say nothing about the minimap.
- Cause: the toolkit draws the minimap with its own camera `DQ8MR minimap camera` (`FieldHud.EnsureOwnCamera`, depth 35.99, culling mask `1 << _ownLayer`). `FieldHud.FindFreeLayer` and `HeadlessMap.FreeLayer` both took the highest unnamed layer, 31. `HeadlessMap.Isolate` then cleared bit 31 from every other camera, so the minimap camera's mask became 0x0 (visible in the `before camera` dump). After a fight the game rebuilds its HUD and the toolkit builds a fresh camera with a correct mask, which shows the minimap until the next copy is created and `Isolate` strips it again (about 3 s). Same after a map change.
- v0.6.18: `FreeLayer` starts at 30 and skips layers any camera explicitly draws (mask not -1), mirroring the toolkit's rule. Layer 31 is never touched. Expected in the log: `map copy created: ... layer=30`, and `DQ8MR minimap camera` keeps `mask=0x80000000` in the camera dumps.
- Not checked: whether the toolkit's minimap object (parked on its layer) was also being drawn into the bottom picture; look at the bottom screen for a stray minimap graphic.
- HUD watch logging from v0.6.17 is still in (200 lines at most); drop it once the flash is confirmed gone.
- Next: adaptive capture rate (capture only when something changed), then the roadmap features.

## v0.6.18 result and v0.6.19
- v0.6.18 on device: broke the mod. Every create attempt logged `map: no free layer` and nothing showed on the second screen. Layers 8 to 30 are all named or used by the game; 31 is the only unnamed layer, which is why both the toolkit and the copy took it. Assuming 30 and below were free was wrong and was not checked against the game's layer names.
- v0.6.19: `HeadlessMap.FreeLayer` scans once per copy (retry at most every 15 s): counts scene `GameObject`s per layer and cameras that explicitly draw each layer (mask not -1), and picks the highest layer from 30 down with no objects and no explicit camera. Layer 31 is never used by the copy. Logs `layer scan: picked N 'name'`, or `layer scan: none free (layer:name:objects:cameras ...)` with a table for 8 to 31.
- Risk: the game may put objects on the picked layer later; `Isolate` would then hide them from cameras that draw it while the copy exists. Battle destroys the copy anyway. Check the bottom picture for stray objects.
- If the scan finds nothing, the table in the log shows what uses each layer; the next option is to share layer 31 and make `Isolate` skip `DQ8MR minimap camera`, which needs another way to keep the toolkit camera from drawing the copy on the top screen.
- Expected on device: `layer scan: picked ...`, `map copy created: ... layer=<N>` with N below 31, the toolkit minimap camera keeps `mask=0x80000000`, and no minimap flash after fights.

## v0.6.19 result and v0.6.20 (minimap closed by default)
- v0.6.19 on device: same failure as v0.6.18, `layer scan: none free`. The scan counted every camera whose mask is not -1 as drawing a layer, but several cameras (for example `CloneCamera`, 0x7FFFFFFF) include nearly all layers, so no layer ever passed. Layers 9, 11-18, 20, 21, 23, 25-27 and 30 had 0 scene objects at the time; layer 31 held 227 to 314 objects (the toolkit's minimap parts) and one camera. A smarter filter (ignore cameras with 28 or more bits set, since `Isolate` strips them anyway) is possible but was shelved.
- John's call: minimap on the back burner. v0.6.20 reverts `HeadlessMap` to the v0.6.17 layer code (highest unnamed layer, 31; identical to the v0.6.17 file) and closes the game's minimap once instead.
- The toolkit's d-pad right toggle (`FieldHud.ToggleMiniMap`, `InputBindings` action 17) reflects `ButtonPanelWindow.PressMap` and `PressCloseDirectMap`: if `guidmap.isMiniMapOpen` it invokes `PressCloseDirectMap` on the HUD's button panel, else `PressMap`; it only acts when `dispObjPatturn & 8194 != 0`, and plays system SE 41.
- `GameApi.CloseMiniMap` does the close branch (no sound). `Poll` calls it once per load, after `player free` has held for `SettleSeconds`, and retries every poll while the result is a `no ...` one (HUD not ready, or no minimap in this view). Log: `minimap close: closed | already closed | no field gui | no controller | no button panel | no minimap in this view (display pattern N) | failed: ...`. `miniMapDone` resets when the player disappears (title screen, new load).
- Opt-out: a file named `DualScreenBridge.keepminimap` next to the game's exe leaves the minimap alone.
- Unknown until tested: whether the game reopens the minimap after a fight or map change (`isMiniMapOpen` is static and `ButtonPanelWindow.PostCreate` reads it, so it should stay closed). The existing `battle: False` log lines print `minimap: open=...`.
- With the minimap closed the toolkit minimap camera has nothing to draw, so the layer clash with `Isolate` no longer shows. If John reopens it with d-pad right while the copy exists it stays invisible; that is the old behavior.

## v0.6.20 result and v0.6.21 (hide the minimap camera, keep the minimap open)
- v0.6.20 on device: `minimap close: closed` once after the load, `isMiniMapOpen` stayed False through map changes and three fights, no minimap on the top screen, layer 31 as in v0.6.17. Regression: entering the waterfall cave (map 5, key 5/2/-1) the copy showed Farebury's label and icons on a black background (`last map picture rgb 11,11,11`; v0.6.17 had 96,77,53 for the same map). Farebury, the field map and the world map were fine.
- Cause: `MiniMap.StatusChangeMapInit` calls `guidmap.InitGuidMapEach`, which loads the per-area map data the copy reads (`GUIMap.EndMap` does the same for the real map). With the minimap closed that init does not run on an area change, so the copy read the previous town's data. Closing the minimap logically is therefore wrong while the copy is in use.
- v0.6.21: removed `GameApi.CloseMiniMap` and its poll block. New `MiniMapHider` sets the culling mask of `DQ8MR minimap camera` to 0 in `Camera.onPreCull` (looked up once per camera instance), only while the bridge is connected and neither `nocopy` nor `keepminimap` files exist. The minimap stays open in the game, so its init keeps loading map data, and the toolkit's camera rebuilds after fights or map changes cannot flash it because the mask is cleared before every cull. The mask-0 camera still clears depth, as the mask-0 camera did in v0.6.17.
- `DualScreenBridge.keepminimap` now means: leave the minimap camera alone (minimap visible on the main screen, but the copy still strips layer 31 from it while the copy exists, as before).
- Expected on device: no minimap on the top screen at any time (including right after fights and in the cave), the cave map shows the cave, layer=31 in `map copy created`, `DQ8MR minimap camera` mask 0x0 in camera dumps.
- Open: the game's d-pad right toggle still changes `isMiniMapOpen`; if John closes it by hand the cave-data problem returns. HUD watch logging is still in.

## v0.6.21 result and v0.6.22 (cleanup)
- v0.6.21 on device: minimap never seen on the top screen, correct maps in Farebury, the field and the waterfall cave. `DQ8MR minimap camera` kept mask 0x0, `isMiniMapOpen` stayed True. Flash fixed.
- v0.6.22: removed the HUD watch (`WatchHud`, `StartHudWatch`, `GameApi.HudInputs` and their fields). `GameApi.MiniMapState` stays; it is still appended to the `showing:`, `map copy removed:` and `battle:` lines. No behavior change.
- Next, in order: capture only when the picture changed (stutters), default the Game map option on and auto-start it, then icons on/off, touch pan and zoom, hide icons for unvisited places.

## v0.6.23 (skip unchanged pictures; built, untested on device)
- Why: v0.6.21 logs show about 4 captures per second, each JPEG encode on the worker averaging 140 ms (about half a core all the time) and each capture a 9 ms main-thread read (max 15 to 44 ms), even when the map was not changing. Likely the remaining micro stutters.
- `Fingerprint` hashes every 6th pixel of the raw picture in the worker. If it equals the last sent picture's hash the encode and send are skipped (`unchanged skipped N` in the `perf ms:` line). After 3 unchanged results in a row the capture interval goes from 0.25 s to 0.5 s; any changed picture or app command (`unchangedRuns = 0`) goes back to 0.25 s. `lastSentHash` is reset when the app reconnects so a new connection gets a picture.
- Limits: an animated map cursor or icons keep the picture changing, so the saving may be small while one is on screen; the first change after a still period can take up to 0.5 s to show. Pink pictures are still dropped before the hash check.
- To read in the log: `capture` count per window (expect about half while standing still), `encode (worker)` count, `unchanged skipped`, and the trace lines' `fps` and `max` frame time while standing still and while walking.
- If the saving is small: next options are a lower capture resolution, a cheaper encoder setting, or encoding only the changed rows.

## Roadmap (updated after v0.6.14; John's rule: get it playable first, experiment later; one fix per release, tested on the Thor)
Setup that plays well for John: default GPU drivers, CachyOS proton, game 30 fps, screen 60 fps, no frame gen. The big freezes were the emulation stack, not the mod.

### Now: make it smooth and reliable
1. Test v0.6.14 (faster worker encode, quieter trace). Check `perf ms:` shows `encode (worker)` under about 250 ms and low `dropped`.
2. Capture only when something changed (hero moved, map scrolled, icon toggled, touch) instead of 4 snapshots a second. Standing still then costs nothing. If stutter remains, also throttle `Relayer()` (allocates every frame) and look at the GPU readback.
3. Pink map at fight start: the last snapshots were taken while the game was already unloading the map background; the bottom screen keeps its last picture. Hold back the last half second of snapshots, or show a clean placeholder when a fight starts.
4. Strip layer 31 in `OnPreCull` so a new copy can never flash on the top screen (the post-fight flash).

### Next: playable features
5. DONE (app, tested 2026-11-07): the game map opens on the bottom screen as soon as the mod connects (`MapFeed.onConnect`, `SessionActivity.gameMapConnected`); picking another panel by hand turns it off for that session.
6. Live hero marker: confirm the game moves it inside the copy; town/field auto-switch check; minimap-off check.
7. Crop the picture to just the map; hide the zoom, Icons Off and close buttons.
8. Name the views the way the game does (area map, world map); read the game's own labels.
9. Touch pan and zoom, icons on/off, hide icons for unvisited places.
10. Poll John's Discord for wishes before v1.0.

### App features John asked for (fork only, no mod change)
- A. Start page setting: choose which tab DroidDeck opens on (default Steam; John wants Library, because opening Steam makes the game start behind it and slows launch). The tab is `selected` in `FrontEndScreen.kt` (starts as "steam", or "games" for the shortcut picker); add a stored preference and a Setup row. Library tab key is "games".
- B. Quit DroidDeck: a Quit button in settings (and maybe back at the root screen). Must not kill a running game session silently; confirm first, then `finishAffinity()` plus stop the session service.
- Both are app-only; ship them in one APK.

### Later: expand the mod
- Modular options: map only, item menu, party status, battle menus on the bottom screen.
- Move the mod to its own repo for Nexus and rebase this branch onto the new fork `main`; add an AI-authorship note to the fork README (upstream rejects AI-authored commits).
- Backburner: hide the MelonLoader startup console or show a splash while the game loads.
- GameNative second-screen question (not researched yet).

### Experiments (only if we need more speed or want to expand)
- A: raw pictures instead of JPEG over shared memory/files (removes the encode, keeps the GPU readback).
- B: second Unity display. Write a tiny test mod that logs `Display.displays.Length` and tries `Display.displays[1].Activate()` with a camera on `targetDisplay = 1`. If Wine reports a second display, the game could draw the map into its own second window and the DroidDeck compositor could put that window on the bottom screen: no snapshots. Unknown whether Wine reports a second monitor.
- C: share the GPU image directly (dma-buf / hardware buffer) between the game's compositor path and the second screen. Needs a read of the app's graphics code first.

## Tooling notes
Game DLLs are user supplied (not in the repo). IL was read with a small Mono.Cecil dumper (`IlDump`, `IlCallers`)
because `monodis` crashes on Assembly-CSharp. Stop-hook messages about unpushed commits refer to a different clone
(the upstream scratch copy), not this fork.

## Upstream sync and setup lessons (2026-11-06/07)
- The fork was synced to upstream 0.6.9 on branch `sync-upstream-2026-11-06` (not yet merged into `dual-screen-map`). CI "Build APK" passed; John installed it and the Game map mode works with the new bottom bar.
- After the update the bottom screen waited on 127.0.0.1:47200 and `Latest.log` stopped changing: MelonLoader no longer loaded because the `WINEDLLOVERRIDES=version=n,b` setting was gone. Put it in Game environment, profile **All Proton games** (shared values are merged with the Windows-component overrides). A per-game `WINEDLLOVERRIDES` REPLACES the merged value, which also drops the .NET and Media Foundation overrides.
- Videos failed and the new-game intro hung: CachyOS Proton's GStreamer libav plugin could not load (`libvpx.so.9`, `libspeex.so.1`, `libjpeg.so.62` missing), so there was no H.264 decoder. Nothing to do with the mod. John reset his profiles to defaults and the videos play again; the stutters went away at the same time (cause not isolated, likely the Proton/profile state).
- v0.6.23 tested after the reset: connects, map copies in town, field and the cave map, minimap never shown, no big hitches, world map ~28 fps, unchanged-picture skipping works (`unchanged skipped` counts rise).
- Next: merge the sync branch into `dual-screen-map`, then roadmap item 5 (Game map default and auto-start).

### More requests from John (2026-11-07)
- Start page and Quit tile shipped and tested (app only, `dual-screen-map`, build 42399178800).
- C. Per-game bottom-screen choice (app): remember the bottom-screen panel per game (game map, keyboard/trackpad, none) instead of one global choice, so DQ8 defaults to the game map and other games do not. `SessionState.gameId` identifies the game; the global `secondScreenPanel` pref is what is used today. The map auto-open (`gameMapConnected`) already only fires for games whose mod connects, so other games are safe now.
- D. Idle picture on the bottom screen (mod + app): show something while there is no map (boot, new game before Farebury, settling, areas without a map). Ideas: MelonLoader credit on boot; then the current location name from the game. DQ8 has no named chapters. Do not ship the Square Enix logo or other game art in the mod; use text, or what the game itself shows.
- Order: crop and polish first, then D, then C, then touch pan and zoom and icons on/off.

## v0.6.24 (crop and polish, step 1: inventory)
- Diagnostic only. `HeadlessMap.DumpWidgets()` logs every visible NGUI widget of the copy once per copy (first four copies per session) as `widget: parent/name [UISprite|UILabel|UITexture] x0,y0 - x1,y1 depth=N sprite=... / text=...` in pixels of the 720-wide bottom picture, from the top left. Header line `widgets: N in the copy, picture WxH`.
- Plan: from that list pick the crop rectangle (map only) and the widgets to hide (close button, zoom, Icons Off, arrows). John to send the log plus bottom-screen screenshots of the area map, the world map and the field map.

## v0.6.24 result and v0.6.25 (crop)
- v0.6.24 log: `widgets: N in the copy` printed but no `widget:` lines. This NGUI is old (UIWidget has `relativeSize`, `pivotOffset`, no `worldCorners`), so every widget threw and was skipped silently. v0.6.25 rewrites `DumpWidgets` for it (centre from the transform, size = lossyScale x relativeSize) and counts failures.
- Screenshots (area map Waterfall Cave and Farebury, field map) fit the picture 720x1080 at scale 0.861. Map paper spans about y 226-764 and x 9-711 of the picture; zoom buttons about y 795-865; the Icons Off / World Map / close bar y 970-1080.
- v0.6.25: `ReadRaw` keeps rows 0.19 to 0.727 of the picture height (full width, about 720x580) so the buttons are cropped out without touching the widgets. `DualScreenBridge.nocrop` next to the exe turns the crop off.
- App: Area and World buttons use icons (Map, Public) because the upstream bottom bar draws icon-only buttons (the text-only ones showed as empty circles).
- Next: John's wish for a default zoom close to the minimap (follows the hero, icons uncovered as you go), user zoom, and later an in-game options menu (return to minimap zoom after idle, or keep the zoom). That belongs to touch pan and zoom.

## v0.6.25 result and v0.6.26 (zoom and pan)
- v0.6.25 on device: crop good, Area/World icons good, no clipping on the 3 known maps. Widget inventory worked (see log): area map paper is `T&D_Map(Clone)/map/Sprite_map` (0,210 size 720x574 in picture px), name label `map/Label_name` (the "Farebury" / "Waterfall Cave: Level 1" text is part of the picture and stays), buttons `Map_Top(Clone)/btn_02` (Icons Off, `_buttonPillowEnboss`), `btn_Plus`/`btn_Minus` (zoom), bottom bar `_bar02`, close `CloseButton/Close_Btn(Clone)`, hero marker `icon/icon_cursor/map_cursor` (pivot Bottom; parked at x=1148 or y=-22000 when not shown), visited-place icons `map/icon/<name>(Clone)`.
- App's own title text ("DQ8MR | field map") overlapped the map; removed in the app.
- v0.6.26: the copy's camera zooms and pans (`HeadlessMap.ApplyView`). Start view zoom 2 following the hero (`map_cursor`), clamped inside the sent rows; zoom 1..4. Commands from the app: `zoom:<factor>`, `pan:<dx>,<dy>` (fractions of the picture), `view:reset`. Gesture commands are not logged. `DualScreenBridge.zoom1` next to the exe starts at zoom 1.
- App: `SessionMapView` handles drag (pan), pinch (zoom), double tap (reset); sends at most about every 70 ms.
- Unknowns for the test: whether the picture really follows the hero in towns and on the field map, how laggy it feels (pictures arrive about 4 per second), and whether the hero marker is found in every view.
- Later: idle behaviour options (return to the start view after a while, or keep the user's zoom), in-game options menu, hide icons for unvisited places.


## v0.6.26 result and v0.6.27 (follow the hero, faster touch, change-driven pictures)
- v0.6.26 result: touch pan/zoom works but the view stayed centred (the copy never placed `map_cursor`, parked off-picture) and touch felt slow (0.25 s capture, encodes dropped).
- v0.6.27: `HeadlessMap.PlaceCursor` runs every 0.2 s: `GetPlayerInfo`, store `playerPos/playerRot` (static for GUIMapTownAndDungeon, instance for GUIMapWorld), then `SetCursorDungeon`/`SetCursorTown` (guidmap mode 1/2) or `SetWorldCursor`, inside OwnDepth. Logs "hero marker: ..." up to 6 times per copy. Untested: check that the position lands inside the picture.
- Pictures are change-driven: `HeadlessMap.dirty` is set on creation, gestures, view changes and hero marker movement; a dirty flag restarts a 0.12 s capture burst until 3 identical reads, then one keep-alive read every 1.5 s.
- `FieldHud.ToggleMiniMap` is blocked while the bridge is connected (prefix `KeepMiniMapOpen`).

## v0.6.27 result and v0.6.28 (hero marker offset)
- v0.6.27 log: PlaceCursor works (marker moves with the hero, e.g. 62,177 -> 37,181) but the game sets world positions as if the map sat at the origin, so the marker landed near (0,0), nowhere near the copy at (20000,20000). v0.6.28 shifts the active marker's parent (icon_cursor, or icon_star when interior) by the root position, picks map_star for interiors, and uses the world path when the copy mode is 1 (v0.6.27 wrongly ran the town path on the field map). Logs "hero at picture x,y" up to 8 times.

## v0.6.28 result and v0.6.29
- v0.6.28 log: town and dungeon follow works. The field map is the game's "local map" (isLocalMap=True, status UpdateLocalMap), so the marker needs `SetLocalCursor` on `bigMapIcon`, not `SetWorldCursor` on `smallMapIcon`; the marker was stuck at the centre.
- v0.6.29: local map uses SetLocalCursor and scans the marker under bigMapIcon; SettleSeconds 2.5 -> 1.0; two JPEG encoders run in parallel (encode averaged 82 ms, which capped the rate near 12 fps and dropped frames), with a sequence guard so older frames never replace newer ones.

## v0.6.29 result and v0.6.30
- v0.6.29 with SettleSeconds 1.0 broke loading a save inside a church: the copy was created 1.25 s after the player first counted as free, the priest's dialogue started about 1 s later (player free False, mode=2) and input never came back. The settle wait is a real guard against building the copy just before a scripted scene; v0.6.30 restores 2.5 s. Do not shorten it without a better signal (for example, wait until the game has been free and no scene has started for N seconds, or until a save-load flag clears).

## v0.6.30 result and v0.6.31 (field map follows the hero)
- v0.6.30 log: on the field map the game's `SetLocalCursor` always puts the marker at (0,0), the centre of the local map; the map tiles are laid out around the hero once, when the window opens (OnUpdate init: GetPlayerInfo, SetSpecificPlayerPos, GetLocalMapSize, GetLocalMapInfo, SetMapDrawItem). So the marker only turned and never moved.
- v0.6.31: RefreshLocalMap repeats that init sequence on the copy when the hero has moved 60+ units (at most every 0.4 s). Untested; watch for flicker, wrong icons, or a log warning "could not place the hero marker". If SetMapDrawItem is too heavy or resets things, fall back to rebuilding the copy after the hero moves a long way, or scale the marker by the hero's offset.

## v0.6.31 result and v0.6.32 (run the game's layout code with the copy at the origin)
- v0.6.31 log: the re-layout ran (positions changed as the hero walked) but the picture did not scroll. `GUIMapWorld.SetLocalMapPos` sets tile and icon positions with `Transform.set_position` (world space) assuming the menu sits at the origin; the copy sits at (20000,20000), so tiles land about 20000 away from the copy camera (the widget dump shows tiles at about -44000 px). `MapUi.Stitch` returns false for the copy, so the stock path runs.
- v0.6.32: `PlaceCursor` moves the copy's root to the origin while the game's layout and cursor calls run, then moves it back, so every world position the game computes ends up right. The old per-marker shift remains as a fallback (it no longer triggers). Untested.

## v0.6.32 result and v0.6.33 (idle picture)
- v0.6.32 on the Thor: the field map scrolls with the hero, town and dungeon maps still follow. Log: `local map re-laid out` lines appear as the hero walks, no warnings.
- v0.6.33 protocol: new message type 4 (mod to app), payload is the place name in UTF-8 and may be empty; it means "nothing to show". The app draws a text picture itself (place name, or "DualScreenBridge" when the name is empty, and "Made with MelonLoader" at the bottom; no logos or game art). Any image message (type 1) turns it off. Older apps ignore type 4. The old dark placeholder picture sent on connect is gone.
- When the mod sends it (resent every poll, about 1 s, so a picture still in flight cannot undo it): no player yet and no map ever shown (boot); `AutoMode` 0 (no map for this area); settling after a map change, but only when the map number differs from the last map shown (after a fight the old picture stays). Battle, the copy itself and the in-game map window do not send it.
- Place name comes from `dq_mapinfo.GetMapTitle(GetMainMapNo())` (the string the game lists for the Lura spell destinations), control characters removed, 60 characters at most. Unverified: it may be empty for some maps or not match the dungeon floor label ("Waterfall Cave: Level 1"). The log prints `place name for map N: '...'` on every map change and `idle picture: place '...'` when the idle text changes. If names are empty or odd, the alternative is `guidmap.DngTitleInfo.DisplayName` (what the map window label uses), which only holds a value after the map window has run for that map.
- App files: `MapBridge.kt` (`MapFeed.idle`, `MapFeed.place`), `SessionMapView.kt` (`drawIdle`), strings `second_idle_mod`, `second_idle_credit`.

## v0.6.34 (title probe and boot-only credit; built, untested on device)
- John's wishes: "Made with MelonLoader" only at boot until the main menu is up; after that an idle picture, ideally the game's own menu background (the brick background or the map behind the main menu), taken live from the installed game and never shipped in the mod or app (nothing from the game in the repo).
- App: the credit ("Made with MelonLoader", with "DualScreenBridge" under it) is only drawn while the place name is empty; with a place name the screen shows just the name.
- Mod: `TitleProbe` (new file) logs, from 8 s after start every 6 s while no player exists, up to 12 changed dumps: active scene and loaded scenes, active root objects, cameras, NGUI widgets of 200+ units or any UITexture (sprite name, texture name and size), up to 30 label texts (to spot the main menu), and renderers with textures of 256+ px. Lines start with `title probe N`.
- To read: which widget or renderer is the brick or the map behind the menu, which texture it uses, and which label texts or scene name appear only on the main menu (the signal for "main menu is up"). Next release: show that picture (probably copied once with Graphics.Blit to a RenderTexture and sent as a background image, or drawn as an original brick pattern in the app if it cannot be reached) under the place name.

## v0.6.34 result and v0.6.35 (brick backdrop; built, untested on device)
- v0.6.34 title probe findings (removed again in v0.6.35): scenes go `Download` (boot, about 18 s) then `DQTitle`, and `TitleNGUI` loads on top about 24 s in; the title screen's map is `BGPanel/TitleBG_wmapA/B` (UISprite `wmap_title`, atlas `title_wmapAtlas` 1536x512, layer 19); the brick background is the `screenBg` camera (depth -100, culling mask 0x20000000 = layer 29) drawing a `_UIDrawCall` with `screen_bg_Atlas` 512x512 (bounds 2.8 x 2.8); that camera still exists during gameplay (seen in the camera logs). The video player draws over it, which is why only the brick sides show during the intro.
- v0.6.35: `Backdrop` renders the `screenBg` camera once into a 720x1080 picture (cleared first; the camera's own target is restored), sends it as message type 5 (JPEG), and the client resends it to every new connection. If the camera is missing for about 30 s or renders black, it falls back to copying the `screen_bg_Atlas` texture. PNG samples are written to `<game folder>/UserData/DualScreenBridge-backdrop-camera.png` (or `-texture.png`) and `-texture.png`; John sends them back if the picture looks wrong. Log lines: `backdrop grabbed from the camera|texture (WxH, brightness N)`.
- Idle message payloads (type 4): `boot` while the game is still booting (title scene not loaded yet), then `place:` plus the place name (empty on the title screen and main menu). The app draws the credit only for `boot`; otherwise the backdrop dimmed with the place name over it (a shadowed white text); no backdrop yet means a plain dark screen.
- `GameApi.LocationName` strips a name wrapped in parentheses: the field map's '(Field)' shows as 'Field'.
- Open: no signal yet for "main menu is open" (the title is treated as up as soon as `TitleNGUI` is loaded); fine for now because the title and the menu both show the backdrop without text.

## v0.6.36 (map freezes inside some buildings; DLL only, built, untested)
- Log evidence (v0.6.35, Farebury): entering houses that stay on map number 1 (and the well) made the copy's picture magenta (87-97%) and it stayed pink until the map number changed (church, pub), so the pink pictures were skipped and the bottom screen kept the last good (frozen) map. `pink skipped` in the perf lines kept climbing meanwhile (32 to 329, then 329 to 671, then to 1121).
- Fix: `pinkSinceTick` marks the first pink picture of a run (worker thread; cleared by any fine picture and when a copy is created). If the copy has been pink for 3 s and 20 s have passed since the last such rebuild, `Poll` destroys it ('pink picture'), restarts the settle wait and clears `shownMapNo`, so the idle screen (brick and place name) shows until the rebuilt map arrives. Log: `the map copy has drawn pink for N s; building it again`.
- Not verified: whether a copy built inside a house stays fine (the church and pub rebuilds did). If it comes out pink again the 20 s cooldown keeps it from rebuilding in a loop; then look at what the game unloads on entering those buildings.

## v0.6.37 (faster rebuild inside and outside buildings; DLL only, built, untested)
- v0.6.36 log timeline per building trip: `player free: False` for about 3 s (the game's own transition), pink copy already; then 3 to 11 s before the rebuild (the 20 s cooldown after the previous rebuild stretched the pink wait: 'drawn pink for 5 s / 11 s / 9 s'); then a 3.1 s settle restart; then create. The copy also goes pink on leaving a building, so every enter and every exit costs a rebuild. Poll ran once a second, so every wait was rounded up to a whole second.
- Changes: Poll every 0.25 s (`PollSeconds`; poll costs about 0.5 ms); pink rule needs the player free and 1 s of continuous pink (fights draw pink for up to about 1 s before `battle: True`, and the player is not free then); the settle timer is no longer restarted by a pink rebuild (the free flip already started it), so the new copy is created 2.5 s after the player became free; the 20 s cooldown is replaced by a loop guard (3 pink copies in a row, each within 8 s of being built, stops rebuilding for 30 s: `rebuilt copies keep drawing pink; not rebuilding for 30 s`).
- Expected: after the game's own transition, the copy is created about 2.5 s later instead of about 6 s; then the usual 0.4 s ready delay and first picture.
- `SettleSeconds` stays 2.5 s (a shorter one broke input when loading a save inside a church). Idea if more speed is wanted: keep 2.5 s after boot, save loads and battles, but about 1.2 s for map changes and pink rebuilds while the player has been in the game all along; risk is a cutscene or message window starting right after arriving. Needs its own release and an input test (arrive in a house where a conversation starts by itself).

## v0.6.38 (map no longer pops to the middle during scene changes; DLL only, built, untested)
- Cause: `HeadlessMap.ApplyView` set the view to the middle of the map whenever `HeroPixel` found no marker (the game parks or swaps `map_cursor`/`map_star` while it changes scenes, and the marker swap clears `cursor`), and those frames were still sent because they are not pink yet.
- Fix: `heroSeen` (reset when a copy is created); with no marker the view keeps its last position, and only a copy that has never seen the hero starts in the middle.
- To check: enter and leave the buildings that used to freeze the map; the picture should hold the old view until the brick screen shows.

## v0.6.39 (hold the picture when the hero marker swaps; DLL only, built, untested)
- v0.6.38 log: pink pictures only begin when the player is free again (`player free: True` then 9 `skipped a pink map picture` lines), but entering takes about 3 s with the player not free, and during that time the old copy keeps being sent. The game flips `GUIMapTownAndDungeon`'s `Interior` flag at that moment, so `PlaceCursor` swaps `map_cursor` to `map_star`; the star on a copy built outside sits at the wrong spot (near the middle) and the view follows it. v0.6.38's view-hold only covered a missing marker, not a misplaced one.
- Fix: `HeadlessMap.MarkerSwapped` becomes true when the wanted marker differs from the first one chosen after the copy was created (log: `hero marker changed from X to Y; holding the picture ...`). The capture loop sends nothing while it is true, so the bottom screen keeps the last good picture; `Poll` rebuilds the copy as soon as the player is free (no 1 s pink wait), same loop guard (3 copies out of date within 8 s of creation stops rebuilding for 30 s). Log: `the map copy is out of date (its hero marker changed | it drew pink for N s); building it again`.
- Kept from v0.6.38: the view stays put when the marker is missing (`heroSeen`).
- To check: enter the buildings and the well: the old picture should stay (no middle), then the brick, then the map with the star. If the middle still shows, the jump happens before `Interior` flips: then freeze on `player free: False` for town maps instead.

## v0.6.40 (hold the picture while the player is not free; DLL only, built, untested)
- Entering a building: `player free: False (walking=True mode=2 message=0)` for about 3 s, then `True (walking=True mode=1 ...)`; the marker swap and the pink pictures only start at the free flip, so the picture sent during the 3 s window (the wrong view near the middle) is not covered by the pink or marker rules.
- Fix: `CaptureLoop` calls `GameApi.PlayerFree` before each capture (about 8 per second, a few reflection reads) and skips the capture while it is false; the previous picture stays on the second screen. Side effect: the map does not follow the hero during scripted walks and message windows (nothing to follow in most of them); it resumes at once when the player is free.
- Kept: v0.6.39 marker-swap rebuild and v0.6.38 view-hold.
- If the middle still shows: the picture is wrong while the player is still free (before `mode=2`), or the jump is not in the picture; then log the first hero positions around the door (the `hero at picture` log shows only the first 8).

## v0.6.41 (loop guard no longer blocks real trips; DLL only, built, untested)
- v0.6.40 log: after exiting the well at 18:18:51 the log said `rebuilt copies are out of date again right away; not rebuilding for 30 s`, so the map stayed stale until 18:19:21 (matches the report). John was making quick back-to-back trips (building, well, building), each rebuilt copy was replaced within 8 s, and three of those tripped the guard.
- Fix: `leftFreeSinceCreate` is set whenever the player is not free and cleared when a copy is created. A rebuild only counts toward the loop guard when no not-free period happened since the copy was built (a real runaway loop has none); a walk through a door resets the streak.
- Known and left alone (own release): the new copy shows centered for a split second before the star; idea is to hold its first frames until the hero marker is placed.
- Next queued: idle-screen fixes (credit flash after Continue, brick when returning to the main menu), shorter settle experiment.

## v0.6.41 result
- John: tested rapid in/out of the well and buildings without letting the map populate; no hang, map caught up afterwards. Log: 9 rebuilds, no loop-guard block, no errors.

## v0.6.42 (idle screen: credit only at first boot, brick on return to the menu; DLL only, built, untested)
- v0.6.41 log: `idle picture: 'boot'` appeared again at 18:37:16, after the title was up (18:36:55 `place:`), because Continue unloads TitleNGUI and `TitleUp()` went false: that was the credit flash after Continue.
- Fix 1: `titleSeen` latches once `TitleUp()` has been true; after that the no-player idle is always `place:` (brick), never `boot`.
- Fix 2: in the no-player branch, if a copy was active or a map number was known, `shownMapNo` is reset so the idle picture is sent again; returning to the main menu now shows the brick instead of the last map picture.
- Bundled two small changes in the same branch; if either misbehaves, they are separate lines in Poll.
- Next queued: hold the first frames of a new copy until the hero marker is placed (centered flash), shorter settle experiment.

## v0.6.42 result and app fix (APK only; DLL stays 0.6.42)
- John: no credit flash after Continue; brick shows after returning to the main menu. Quitting from the main menu flashed the last map for a second before closing.
- Log: the mod sent `idle picture: 'place:'` correctly at 18:47:31 and nothing after, so the flash is app side: on disconnect `MapFeed.connected` goes false while `idle` stays true, and `SessionMapView.onDraw` only draws the idle picture when `idle && connected`, so it fell through to the stale `bitmap`.
- Fix in `MapBridge.kt` (disconnect `finally`): clear `bitmap` and `idle` so the waiting screen shows. Needs a new APK (`gh workflow run "Build APK" --ref dual-screen-map`).
- Next queued: centered flash on new copy (hold first frames until the star is placed), shorter settle experiment.

## v0.6.43 (two changes, John agreed to bundle: no centered flash; shorter settle for map changes; DLL only, built, untested)
- Centered flash: `HeadlessMap.Ready` now also needs `heroSeen` (or `!follow`), so no picture goes out before the star/cursor has been found; the 3 s `Age` fallback still applies. v0.6.42 log: create at 18:47:23.66, first `hero at picture` 24.52, so pictures were sendable 0.4 s after create, before the marker was found.
- Shorter settle: `QuickSettleSeconds` = 1.2 s is used when `settledOnce` (a copy was built since the last boot, save load or fight); `SettleSeconds` 2.5 s stays for boot, save loads (no player) and after battles (`settledOnce` reset in those branches).
- Test: king cutscene when leaving Farebury toward the waterfall cave; any conversation that starts on arriving in a house. If input breaks or the screen goes black, set `QuickSettleSeconds` back to 2.5 (the two changes are independent).
- Next queued: per-game bottom-screen choice in the app, icons on/off / hide unvisited, in-game options menu.

## v0.6.43 result and per-game bottom screen choice (APK only; DLL stays 0.6.43)
- John: tiny centered flash still occasionally, accepted as too minor; king cutscene fine (screen showed field until the map arrived). Log clean (9 copies, no warnings).
- App: new per-game setting "Bottom screen at start" in the in-session drawer, Games page, "Game settings" group (below "Start without Steam"). Choices: Use Default, Dual screen (game map), Keyboard + trackpad, Terminal, Dashboard. Stored in SessionPrefs as `bottomStart:<appId>` (`gameBottomStart` / `setGameBottomStart`), keyed by the selected game profile (same id as the other per-game rows).
- `SessionActivity.openingSecondScreenMode()` now checks the running game's choice (`SessionState.gameId`) first; a non-map choice sets `gameMapDeclined` so the map does not take over when the mod connects; with no choice it falls through to `generalOpeningSecondScreenMode()` (the old behaviour). Dashboard falls back to the general rule when no dashboard pages exist.
- Only affects the screen the session opens with; switching during play works as before. Existing global `secondScreenPanel` memory is unchanged.
- Not compiled locally (no Android SDK here); CI build is the check.
- Next queued: icons on/off + hide icons for unvisited places, in-game options menu.

## Roadmap note (from John, after the per-game bottom screen test)
- Per-game "Bottom screen at start" works. Open item for the next APK change: the general default still opens on Dual screen (game map) whenever a mod connects, which is how this fork behaved before. Most games do not need the second screen, so restore whatever upstream DroidDeck opens with by default (find it in `SecondScreenMode.opening` / `generalOpeningSecondScreenMode` and `gameMapConnected`); the game map should then be opt-in per game via the new row. Not urgent: do it with the next APK-touching feature. Check upstream's behaviour first.
- Next mod feature: icons on/off and hide icons for places not visited yet; then the in-game options menu.

## v0.6.44 (Icons button on the bottom screen; DLL and new APK; built, untested)
- John's choices: a button on the Thor's bottom screen; "hide icons the game itself hides" means copy what the game shows (nothing extra to build; verify in a town with an unvisited shop whether the game's own copy already omits it).
- App: new "Icons" button in the game-map bar (`bottom-map-icons`, active = icons shown) next to Area/World. State `MapFeed.iconsHidden` (Compose state), stored in `SessionPrefs.mapIconsHidden`, sent as `icons:0` (hide) / `icons:1` (show) on click and again on every mod connect (`SessionActivity` onConnect). Needs a new APK.
- Mod: command `icons:0|1` goes through `HeadlessMap.Gesture` and sets static `IconsHidden`. `ApplyIcons` (every 0.5 s in `Tick`) disables UIWidget sprites named map_Well, map_Tool, map_Protector, map_INN, map_G, map_Chrch, map_Bar, map_Arms in the copy and remembers which it disabled to re-enable them. The hero marker (map_cursor/map_star) is not in the list. The static flag survives copy rebuilds.
- To check: tap Icons on a town map: icons vanish within about a second and the button dims; tap again, they return; the choice should survive entering buildings and restarts. World map and dungeons use other sprite names or none, so nothing hides there (expected).
- v0.6.44 APK build 42547409190 failed: `MapBridge.kt` used `by mutableStateOf` without importing `getValue`/`setValue`. Fixed by adding the imports (no behaviour change). Lesson: no Android SDK here, so the CI build is the only compile check for app changes; read the log with `gh run view <id> --log-failed | grep "e: "`.

## v0.6.44 result and v0.6.45 (zoom kept across rebuilds; world cursor in towns; DLL only, built, untested)
- v0.6.44 log (1478 lines, read in full): Icons button works. John's four findings: (1) zoom resets to default when the copy is rebuilt (building, fight); (2) world map opened in a town puts the hero cursor in the middle (log: `hero at picture -20223,22313 (map_cursor)`, marker pos (19997.6, 20061.8, -7.5) in every town world copy, correct in the field); (3) first world map opened after loading in town shows all icons; after a trip to the field it shows only revealed ones; (4) the field "Area" map is only the surroundings and cannot be scrolled or zoomed out; the world map has the whole map.
- Fix 1: `SavedZoom` (static, keyed by `mode/DesiredView` e.g. 2/1 town, 1/1 area, 1/0 world) remembers the zoom per view kind; double-tap reset clears the slot. Pan is not kept (the view follows the hero after a rebuild).
- Fix 2: `PlaceCursor` world branch: `GetPlayerInfo` in a town returns small town coordinates (trace: `pos (-2,2,5)`), in the field about 32000. If max(|x|,|z|) > 2000 the position and rotation are cached in `lastFieldPos/Rot`; otherwise the cached field position is used. No cache exists if the game was loaded straight into a town and the field was never visited this session (cursor stays centered then).
- Still open: (3) world icons showing everything until a field visit (idea: snapshot the active icon widgets of a field world copy and hide the rest in a town world copy, or call the game's `SetMapDrawItem` reset); (4) area map in the field: option to make "Area" show the world map zoomed in on the hero (different look; the local map is a live render around the player).

## v0.6.45 result and v0.6.46 (world view zooms in closer; DLL only, built, untested)
- John: v0.6.45 (zoom kept, world cursor in towns) works as intended. His screenshots of the item-menu map: one fully zoomed in (very close, pixelated texture, star centred), one fully zoomed out (the whole world map). So the game's item-menu map IS the world map texture with a large zoom range, not the local terrain tile map; our World view was capped at 4x (`MaxZoom`).
- Fix: `WorldMaxZoom` = 10 for the world slot (`zoomSlot == "1/0"`); town and area keep 4x. Pinch and drag already work in World, and the zoom is remembered per view.
- The small spot in the black area top right of his zoomed-out screenshot is almost certainly the ship icon (`GUIMapWorld.SetShipPosition`), parked off the map when the ship is not available; not part of what we send.
- Open: option to make field "Area" open the World view zoomed in on the hero (replacing the local tile map, which only shows the surroundings and cannot scroll); world icons showing everything until a field visit.

## v0.6.46 result and v0.6.47 (full scrollable terrain map for the field Area view; DLL only, built, untested)
- John: World zoom-in fine. Correction from him: the item-menu map is NOT the world (parchment) view; it is the same terrain-tile map as our field Area view, but the whole map, scrollable and zoomable. He wants the full area map in the field (and wonders about large towns later).
- Found by disassembling the game (Mono.Cecil from MelonLoader folder; see /tmp/il tools, rebuild with mcs): the game contains a Toolkit mod `DQ8MR.Mods.Toolkit.MapUi` (hint bar "Stick/D-pad: Move, R1: Icons, R2/L2: Zoom, B: Back") that replaces the item-menu map. `GUIMapWorld.SetLocalMapPos` first calls `MapUi.Stitch(GUIMapWorld)`, which for the Toolkit's own window lays out ALL tiles: `Sprite (a00)`..`Sprite (f06)` under `bigMapAll` (letter = row a-f, number = column 00-06), position x = TileSize.x*(col - MapTexPutIndex[0]) + MapTexPutPos[0], y = -TileSize.y*(row - MapTexPutIndex[1]) + MapTexPutPos[1], scale = localMapSize (x,y,1), `Sprite (sea)` hidden, `bigMapIcon` placed at calc_offset with scale 1.5; panel clipping set to None; bounds from `NGUIMath.CalculateAbsoluteWidgetBounds`. It returns false for any other window (ours), so our copy only ever got the vanilla 3x3 block layout.
- Fix: `HeadlessMap.StitchTiles()` repeats that layout in our copy (root moved to the origin while placing, as PlaceCursor does), clears `UIPanel.clipping` once, measures the bounds into picture pixels (`stitchMin/Max X/Y`) and logs `full area map: N tiles missing, bounds ...`. Called after each `RefreshLocalMap` and every 0.5 s in `Tick` (the game's own SetMapDrawItem would put the 3x3 layout back). Only for slot `1/1` (field Area). `ApplyView` then clamps scrolling to those bounds (centred if the view is larger); `ZoomFloor()` lets the zoom go down to fit the whole map; `AreaMaxZoom` 8.
- Towns and dungeons are not affected: those are single full-size artwork (`Sprite_map`), so the whole map is already reachable by pan and zoom there.
- Open risks to check in the log: tile pivot (bounds may be half a tile off), whether all 42 tiles exist (`tiles missing` count), resolution when fully zoomed out (720 px wide picture), clipping removal side effects.
- Still open: world icons showing everything until a field visit; in-game options menu.

## v0.6.47 result and v0.6.48 (full area map placement fixed; DLL only, built, untested)
- v0.6.47 test: at first the field Area map would not zoom out; after a town trip it did, looked right for a moment, then as soon as the hero moved it zoomed in enormously and was off course; the Map_Top buttons (Icons Off / World Map / close, normally outside the crop) showed up in the picture. Log: `full area map: 0 tiles missing, bounds x -27018..-20970 y 22263..26799` (about 6000 x 4500 px and centred about 24000 px from the picture: far too big and too far).
- Causes: (1) the tile positions were set with world `position` (the Toolkit's own screen has an unscaled window; our copy sits under the scaled UI root, so world units came out hundreds of times too large). Now `localPosition` for the tiles and for `bigMapIcon`, no root move. (2) the game's default field view is `DesiredView = -1` (area map) and the slot was `1/-1`, so the full-map logic (slot `1/1`) only started after an explicit `view:area` (hence the zoom out only worked after going to town and back). The slot now maps -1 to 1.
- To check in the next log: the `full area map: ... bounds` line should show a width of a few thousand px centred near the picture (x around 360, y around 540), not tens of thousands.

## v0.6.48 result and v0.6.49 (bounds measured from the tiles; DLL only, built, untested)
- v0.6.48 test: the full area map did not show the hero's location and kept zooming in as he ran, ending pixelated. Log: `full area map: 0 tiles missing, bounds x -26263..-20215 y 22249..26785` (6048 x 4536 = exactly 7 x 864 by 6 x 756, so the tile grid itself was right) but centred about -23200 / +24500 px from the picture: the bounds were in the origin frame while `basePos` is in the parked frame (offset 20000 world units = about 22500 px at unit 0.889). The camera view was clamped into that far-away box.
- Cause: `NGUIMath.CalculateAbsoluteWidgetBounds` returns stale (origin-frame) widget corners right after the root is moved back. v0.6.48's local-position placement did not help (root scale is 1 here: the menu camera is orthographic with size 480, so world units are picture pixels).
- Fix: tile placement goes back to the game's own way (world `position` with the root at the origin, as in v0.6.47) and the bounds are measured from the tile transforms (`position` +/- `lossyScale`/2, assumes centre pivot) after the root is restored. The log line now also prints the tile size and `MapTexPutIndex`.
- Expected next log: bounds roughly x -2000..4000 and y -1500..3000 around the picture, hero near the picture centre (vanilla layout puts the hero's block at the origin).
- Known limit: while scrolled away from the hero (follow off) a re-layout (every 60+ units walked) re-centres the grid on the hero, so the scrolled view can jump. Double-tap returns to follow.

## v0.6.49 result and v0.6.50 (zoom creep while moving fixed; window buttons hidden; DLL only, built, untested)
- v0.6.49 test: the map starts in the right place and looks right, zoom out and double-tap fine, but it zooms in more and more as he moves. Zoomed out, the window's own buttons (Icons Off / World Map / close) show up in the middle of the map.
- Cause of the creep: `RefreshLocalMap` sets `localMapSize` from `GUIMapWorld.GetLocalMapSize()`, which reads tile a00's current scale times 1.5. The full layout rescales a00 to `localMapSize` every time, so each re-layout (every 60+ units walked) made the tiles 1.5x bigger. The vanilla nine-tile layout only touches a00 when the hero is in a corner block. Fix: the size is read once per copy (`baseTileSize`).
- Second bug: `StitchTiles` measures bounds from the tiles, but `RefreshLocalMap` calls it while the root is moved to the origin for the game's calls, so those bounds were in the wrong frame (log still showed x -27450..-21402 although tile size 768x672 and index 5,1 were right). Bounds are now taken relative to the root's parked place (`shiftX/shiftY`).
- `HideWindowChrome` disables the widgets under `Map_Top*` and `CloseButton*` (buttons, bars, the 1440x2556 black backdrop) that are not part of the tiles or icons.
- Check next log: the `full area map:` bounds should be near the picture (x about -2500..3500) and the tile size should stay 768x672 over a walk.

## v0.6.50 result (confirmed working)
- John: the full area map in the field works: no more zoom creep, stays on the hero, zoom is remembered. Log (998 lines): `full area map: 0 tiles missing, tile 768x672, index 5,1, bounds x -4950..1098 y -615..3921` on every copy (size constant, bounds near the picture), no warnings or errors.
- Open items, in order of value: (1) world icons show everything until a field visit (town world map); (2) restore upstream's default bottom screen in the APK (game map opt-in per game); (3) the scrolled view jumping when a re-layout happens while scrolled away from the hero (follow off); (4) in-game options menu; (5) hide icons for unvisited places on the area map if the game does not already (verify in a town with an unfound shop).

## v0.6.51 (world map icons in towns limited to what the field showed; DLL only, built, untested)
- Problem (John): the world map opened in a town shows every icon until a field visit; in the field only revealed places show.
- Fix: while a world copy is built in the field (`inFieldNow`, the same player-position test as the cached hero position) `ApplyReveal` remembers every active icon widget under `smallMapIcon` (key = widget name + rounded local position, static `revealedIcons`, cursor and star sprites skipped). A world copy built in a town disables (enabled=false) icon widgets that are not in that set. Runs every 0.5 s with `ApplyIcons`.
- Limit: the set only fills when the world view has been opened in the field at least once since the game started; before that the town still shows everything. Log line `world map: N revealed icons remembered` marks progress (every 25).
- Idea if that limit bothers him: also fill the set from the first world copy after loading a save in the field, or find the game's own reveal flags (SetMapDrawItem / ResetMapDrawItem on GUIMapWorld).

## Upstream test build (branch upstream-test; app only)
- Purpose: tell upstream regressions from fork ones. Plain upstream main (f180d98, newer than the 0.7.1 release) plus only the fork's build fixes (bundled packs in app/build.gradle, authorship check skipped, Debian image mirror). None of the dual-screen features.
- Uses the fork's app ID (`com.droiddeck.dualscreen`) and is named "DroidDeck Upstream Test", so it installs over the Dual Screen app and keeps its runtime, Steam login and games (all CI builds share the committed testkey). Switch back by installing a `dual-screen-map` APK over it. A separate ID (`com.droiddeck.upstreamtest`, first try) needed a fresh setup, and Steam never got past "waiting for first frame" (ARM64) or the Steam tools check (x86-64) there.
- Result 2026-11-25: the upstream test build (installed over the Dual Screen app, so same app data) shows the same volume lag. Our features are ruled out. Left: upstream's changes after 0.7.1, or something kept in the app's data (stock 0.7.1 was a separate fresh install). Suspects after 0.7.1: `PulseAudioComponent` host lifecycle and auto-restart (#2821, started through the system linker since dc98b6b9) and the volume receiver now `RECEIVER_NOT_EXPORTED`. The volume bridge (`tools/aaudio-sink/android-volume.h`, `DeviceControlsComponent`) logs almost nothing; session "Share logs" has `audio.log` and the app's logcat.
- Session log 2026-11-25 (upstream test build, DQ8MR without Steam, DirectAudio for games on): no audio host restarts, no errors; game sound goes through the DirectAudio relay (AAudio usage GAME, shared, performance mode none since "Android output is not low-latency"). Nothing in the log shows volume. John, with DirectAudio off (Steam setting): mute reaches the game, steps in between do not; going up from mute jumps back to the old loudness; only pressing past mute lowers it. So the sound follows a second level that moves only past the indicator's ends.
- Volume diagnostic build (app only, `dual-screen-map`): logs each volume key (Steam path or system, media volume before and 150 ms after), each published Android volume change, each request from the Linux side (`DeviceControlsComponent`), and in `audio.log` each change the sink takes from Android and each volume or mute the Linux side sets (`android-volume.h`). No behaviour change.
- Diagnostic log 2026-11-26 (a82739c, DQ8MR without Steam, DirectAudio for games on): the whole chain works. Each key moves Android's media volume one step (12 -> 0, then 0 -> 15; extra presses at the ends change nothing in Android), the sink follows within about 0.1 s, mute goes both ways, the Linux side never sets a volume of its own. So Android changes its media volume but does not apply it to our audio, and the loudness John hears moves on something outside DroidDeck. Stream: usage GAME, shared, performance mode none, relay and sink code unchanged since 0.7.1 except the stall restart (never fired).
- Lead: 0.7.1 targets SDK 28; upstream dc98b6b9 (2026-11-16) moved to SDK 34, which our builds include. Test branch `volume-test-sdk28` = `dual-screen-map` with `targetSdkVersion 28` (plus `lint { disable 'ExpiredTargetSdkVersion' }`, which dc98b6b9 removed, and Unit tests allowed to fail). If the volume works there, the cause is target 34 on the Thor's Android 13.
- Target SDK 28 build (2026-11-27): same lag, so target 34 is ruled out.
- adb capture 2026-11-27 (scripts `volume-capture.bat` and `game-settings-capture.bat` in John's platform-tools folder, results in its `volume-capture` folder): Android's speaker media volume moves normally (AudioFlinger stream 3: 0, -24 dB, -inf), but our two AAudio tracks (uid 10183, usage GAME, stream 3) keep a final gain of 0 dB at every media step. Their gain changes only on presses past the ends (-7.4 dB after five presses past mute, 0 dB after the presses past max). The Thor has a per-screen volume, `settings system secondary_screen_volume_level` (0-15, "Bottom Screen" slider in the AYN-button menu); it read 15 after the presses past max. So the AYN ROM applies the bottom-screen volume to our app, not the media volume. Stock (`com.droiddeck.launcher`, no bottom-screen window) is unaffected. JamesDSP v4.01 is installed as a global effect (session 0, disabled, no volume control): not involved. The ROM logs nothing about how it picks an app's screen.
- Confirmed by John 2026-11-27: the Bottom Screen volume slider changes the game's loudness, and holding a volume key runs the Top Screen volume to its end first, then moves the Bottom Screen volume.
- Candidate fix (app only, `dual-screen-map`): `SecondScreenPresentation.applyFocusability()` sets `FLAG_NOT_FOCUSABLE` on the bottom-screen window while it shows GAME_MAP or SCREEN_ZOOM with no menu open (touch still works; those modes never take keys). Theory: the ROM assigns an app to the bottom screen when it holds input focus there (the capture shows focus entering our Presentation window right after SessionActivity). Untested. If it fails, next ideas: the Thor may decide when the audio stream opens, or by any visible window on display 1; fallback is applying the media volume in our own sink and relay.
- Result 2026-11-27 (a947568): the focus change did not fix it. The rule is likely "any window of the app on the bottom display". Next: apply the media volume ourselves, in the sink (`android-volume.h`, soft volume) and in the relay (single C file built by `tools/directaudio/build-relay.sh`, add a patch beside `microphone-toggle.patch`), switched on for the AYN Thor. Reading `secondary_screen_volume_level` is not an option at target 34 (non-public Settings.System key).
- Fix (app only, `dual-screen-map`): DroidDeck applies the media volume itself where Android does not. Setting "Game volume follows the volume keys" (Settings, dual-screen group; `SessionPrefs.ownVolume`, default on when Build.MANUFACTURER is AYN and MODEL contains Thor). When on, `DeviceControlsComponent` adds a fourth field to `volume.state`: the linear gain for the current media step from `AudioManager.getStreamVolumeDb` (speaker, or the connected headset/BT type), 0 when muted. The sink bridge (`android-volume.h`) applies it as the sink's soft volume (field absent: soft volume unity, as before; tested in `tools/tests/test_android_volume.py`). The relay gets `--volume-control <volume.state>` from `DirectAudioRelayComponent` and a new `tools/directaudio/volume-control.patch` (applied after `microphone-toggle.patch` in `build-relay.sh`): its housekeeping thread rereads the file every 100 ms and `out_cb` scales each block, ramping per callback. The Thor's bottom-screen volume still applies on top (normally 15 = unity). The unfocusable bottom window from a947568 stays (harmless). Relay log line: `volume gain 0.xxxx`.
- Result 2026-11-28 (2f13aaa): the volume keys now work in DQ8MR and Steam games. Two leftovers. (1) The lowest steps sounded silent: the Thor's speaker curve is -51/-42/-37 dB at steps 1-3. Fix: `ownGain` keeps each step at least on a ramp from -30 dB at step 1 to 0 dB (`OWN_VOLUME_FLOOR_DB`); steps 7-15 unchanged. (2) Presses past mute still lower the Thor's Bottom Screen volume, which multiplies on top of ours like a master volume. The ROM does that itself (`com.odin.settings`, from the key before it reaches us), and the setting is not readable or writable at target 34. Possible full fix, not built: in sessions on the Thor, DroidDeck consumes the volume keys and keeps its own game volume with its own indicator, leaving Android's media index off its ends so the ROM never moves the Bottom Screen volume.
- Flaky "Unit tests" failures (CI): the "List failed unit tests" step showed the cause on 2026-11-28: Robolectric fails to fetch `org.robolectric:android-all-instrumented` jars from Maven during the run ("Failed to fetch maven artifact"), so whole test classes fail at classMethod. Network, not code: rerun the failed job (`gh run rerun <id> --failed`). A durable fix would prefetch those jars with retries before the tests.
- The branch's workflow lets the Unit tests step fail without losing the APK (two runs on 2026-11-25 failed in unit tests, then the same commits passed). To refresh it later: reset the branch to the fork's synced main, re-apply its commits, run Build APK with `--ref upstream-test`.
- First use (2026-11-20): volume keys in our build lag behind the indicator (the indicator reaches max or mute while the sound is unchanged; further presses then change it). Stock 0.7.1 works. Our volume and audio code equals upstream main; between 0.7.1 and main upstream switched to target SDK 34 (dc98b6b9, which also starts PulseAudio through the system linker), changed the volume broadcast receiver to RECEIVER_NOT_EXPORTED, and added DirectAudio host restarts (cdecd09e, d94906bd). If the test build shows the same lag, it is upstream's; bisect those commits.

## v0.6.52 (world map cursor in towns and dungeons from the game's own table; DLL only, built, untested)
- Problem (John): he died in the Waterfall Cave and was revived in the Farebury church; the World view kept the hero at the cave until he walked out of town.
- Cause: since v0.6.45 the World view in a town used the last field position we had seen (`lastFieldPos`). A warp (death, Zoom, Chimaera Wing) never passes through the field, so that memory went stale.
- Found in the IL: the game's own `GUIMapWorld.OnUpdate` calls `GetPlayerInfo` and then `guidmap.SetSpecificPlayerPos(ref playerPos, ref GUIMapWorld.interior)`. Outside the world field that looks up the current map's name (`dq_mapjump.GetNowMapNo` -> `dq_mapinfo.GetMapName`) in `WORLDPOS_INFO` (each town/dungeon's world x/z), falls back to (32109, -25634) if not listed, has special cases (c04i01, s50i02) and sets `interior` = 1 (star icon); in the field it leaves the position alone and sets `interior` = 0. The field Area path (`RefreshLocalMap`) already called it; the World path did not.
- Fix: `PlaceCursor` World branch (not local) now calls `SetSpecificPlayerPos` after `GetPlayerInfo` and writes `interior` back (reflection returns ref results in the argument array). `lastFieldPos` is kept only as a fallback if that call throws (logged once as a warning, then not retried). `inFieldNow` (used by v0.6.51's icon reveal) still comes from the raw reported position. This also fixes the cursor staying centred when a save is loaded straight into a town.
- Log line per copy: `world cursor: reported (...) placed (...) interior N`. In a town expect a small reported position, a large placed one (tens of thousands) and interior 1.

## Screen zoom (separate app feature, no mod; APK only; built, untested on device)
- John's side project: a bottom-screen magnifier for any game (first target Dragon Quest III HD-2D Remake's minimap), replacing the Pocket DS Magnifier app and the Thor's own zoom (which leaves a finger icon on the top screen and has a lower zoom limit). Lives beside the DQ8 game map; the mod is not involved.
- New `SecondScreenMode.SCREEN_ZOOM` ("Screen zoom"), listed in the drawer's bottom-screen modes and in the per-game "Bottom screen at start" row.
- `ui/ScreenZoomView.kt`: `PixelCopy.request(SurfaceView, srcRect, bitmap)` from `SessionActivity.zoomSource()` (the game's own surface, or the glasses surface; none while the game is on the bottom screen) at 30 or 60 fps, one copy in flight at a time, two bitmaps swapped. The copy is the source rectangle at its own size (shrunk only if larger than the bottom screen); the canvas enlarges it to fill the bottom screen (no black bars: the source rectangle has the bottom screen's shape).
- John's choices: fill the screen; pick the area by pinch and drag (no box drawing); double tap shows the whole game screen and a second double tap goes back; Sharp/Smooth pixels toggle and 30/60 fps toggle as text buttons in the bar. All of it (centre, zoom up to 16x, sharp, fps) saved per game in `SessionPrefs.screenZoom("screenZoom:<gameId|general>")` via `ScreenZoom.save`.
- `BarExtra` gained `label` (text button) for those toggles.
- To check on the Thor: speed cost at 30 vs 60 fps; picture lag while pinching (the zoom only changes on the next copy); that settings stick per game after a restart.

## Merge of DroidDeck 0.7.1 (branch dual-screen-0.7.1, APK only)
- John used GitHub's Sync fork, which only updates `main` (plain upstream, package `com.droiddeck.launcher`). Its APK clashes with the official DroidDeck install (different signing key) and has none of the fork's features; upstream's sign/packs/publish jobs always fail in the fork because they need upstream secrets. Our builds use package `com.droiddeck.dualscreen` and the repo test key, so they install beside the official app and update each other.
- `main` (0.7.1, 374 commits) merged into a copy of `dual-screen-map`; 15 conflict spots in 10 files resolved by keeping both sides:
  - `SecondScreenMode`: upstream's `bindings` and new `CUSTOM_CONTROLS`, plus `GAME_MAP` and `SCREEN_ZOOM`.
  - `SessionPrefs`: the remembered panel is now per session kind (`secondScreenPanel(context, desktop)`); ours (map icons, screen zoom, per-game bottom start, start page) kept.
  - `SessionActivity`: upstream's new `openingPanel()` is the general default; `openingSecondScreenMode()` puts the per-game choice and the auto-opened game map in front of it. Upstream renamed the screenshot copy to `copyGameFrame`; `zoomSource()` kept beside it.
  - `SecondScreenPresentation`: upstream moved bars to `barModel(mode)`; a `bar(mode, extras)` overload keeps the map and zoom buttons.
  - Quit tile appended to upstream's new bottom-screen tab list (which now has a More tab); Start page falls back to upstream's choice when the saved tab is hidden.
  - `SessionService`: upstream renamed `BL_WIDTH/HEIGHT` to `DD_`; `BL_MAP_BRIDGE` kept as is (the mod does not read it, so the DLL is unchanged).
- Watch: upstream notes PixelCopy returns black every other refresh with black frame insertion on, and holds the picture around its own copies (`withPictureFrame`). Screen zoom does not do that yet; if the zoom flickers black with that setting on, use the same hold.
- After John's Thor test passes, `dual-screen-map` moves to this merge.
- First 0.7.1 build installed but could not install the Linux runtime: 0.7.1 fetches add-on packs (proot is required for the runtime; also directaudio, tracking, xbox, ...) from `Droid-Deck/DroidDeck-Components` releases by the digest of the pack the build itself made (tag `pack-<name>-<sha16>`). The fork's CI-built proot pack (681489…) differs from upstream's published one (5a2b…, the `tools/packs/proot/release.env` pin) and is never published, so the download 404s. Fix: `app/build.gradle` stages `build/packs/*.tar.zst` into the APK assets for CI builds too; `AddonPack.install` already tries the bundled copy first. The APK grows by roughly the packs' size.
- 2026-11-19: John tested the 0.7.1 build: installs over the old one, DQ8MR launches, Steam works on the ARM64 client. `dual-screen-map` fast-forwarded to this merge.

## v0.6.52 result and v0.6.53 (world map icons from the save's visit flags; DLL only, built, untested)
- John 2026-11-28: v0.6.52 works (World view knows where he is from the start, follows death warps and teleports). Still open: a world map opened in a town shows every place icon until he goes out to the field.
- Cause (IL): `GUIMapWorld.SetMapDrawItem` -> `SetFieldIconPos` walks `guidmap.GetSaveWorldPoint()` and, for each entry, enables or disables the sprites of the matching `mSmallMapIcon`/`mBigMapIcon` (`MapIcon.mapNo`, 43 slots) with `dq_main.SaveData.GetVisitMap(map_no)`. That list (`guidmap.save_world_point`) is only built by `guidmap.SetSaveWorldPoint`, called from `InitGuidMapEach` when `DQMapMode` is 0 or 3 (world field). After loading a save in a town it is empty, so nothing is hidden. The source table `guidmap.p_world_position_info_header` is loaded at boot by `dq_menu.LoadMenuBasicData`, and the visit flags are in the save, so both are there in a town.
- Fix: `ApplyReveal` (world copies only, every 0.5 s) builds the place set once from the header with the game's filter (`flag > 0`, corrected in v0.6.54, and `dq_mapinfo.GetMapName(map_no) != null`), then disables the UISprites of each `mSmallMapIcon` whose place is listed and `GetVisitMap` is false. It only switches icons off, never on, and writes nothing to the game's statics. The v0.6.51 remembered-icons set (`revealedIcons`, `IconKey`) is gone; `inFieldNow` stays for the cursor fallback. Any exception logs one warning and turns the check off.
- Log lines: `world map: N places in the game's table` once, then `world map: hid N icons of places not visited yet` (first four copies that hide something).
- To check: load a save in a town, open World without visiting the field: only visited places show; same picture as in the field.

## v0.6.53 result and v0.6.54 (place filter fixed; DLL only, built, untested)
- John 2026-11-28: loaded a save in Farebury, World view still showed every place (should be only the waterfall cave and the town star). His log zip arrived empty (0 bytes).
- Cause: the filter was copied backwards. In `SetSaveWorldPoint` the IL is `ldc.i4.0; <flag>; bge skip`, i.e. skip when 0 >= flag, so the game keeps places with flag > 0. v0.6.53 kept flag < 0 (probably none), so nothing was hidden.
- Fix: keep flag > 0. Log line changed to `world map: N icon slots, hid M sprites of places not visited yet` (first four checks, logged even when M is 0), next to `world map: N places in the game's table`.
- If it still shows everything, those two lines tell which step is empty (table, icon slots or visit flags).

## Live map plan and v0.6.55 (step 1: artwork probe; DLL only, built, untested; tested together with the volume test APK)
- John wants the "Live Map": the map following the hero smoothly. Plan agreed earlier: the mod sends an area's map artwork to the app once, then only small updates many times a second (hero position and facing, icons shown); the app draws and scrolls the map itself (smooth like Screen zoom). Built beside the current picture map with a per-game switch; field area map first, then towns and world, then party status over the same path.
- Unknown to prove first: getting the artwork out cleanly. `LiveMapProbe.Run` (once per game run, 3 s after the full field area map is laid out in `Tick`) finds each tile `Sprite (a00)`..`(f06)` under `bigMapAll`, reads its picture from the NGUI component (UI2DSprite `sprite2D.textureRect`, UISprite atlas `GetAtlasSprite` x/y/width/height, or UITexture `mainTexture`/`uvRect`), blits that part into a temporary RenderTexture at native size and copies it into one 7x6 sheet (row a at the top), saved as `MelonLoader/LiveMap/area-map.jpg` (quality 92). Nothing goes to the app.
- Log lines: `live map probe: tiles are <component> '<texture>' WxH, uv ..., readable ...` and `live map probe: N of 42 tiles copied into a WxH picture, saved ...`; if the tile component is unknown, a warning lists its components.
- Check: the saved picture should look like the whole field map, seams lined up, no black tiles. Next step after that: send the sheet to the app once per area and draw it there.

## Thor volume takeover test (APK only, commit 94898fa, CI run 46176607975 compiled OK; untested)
- Goal (John): holding a volume key past either end must never move the Thor's Bottom Screen volume, for users of DroidDeck DS.
- `input/OwnVolumeKeys.kt`: when "Game volume follows the volume keys" is on and the device is a Thor (`SessionPrefs.ownVolumeDefault`), `SessionActivity.dispatchKeyEvent` hands volume keys in a running session (not ended, not picture-in-picture) to it before the Steam path. It keeps its own level 0..media max (`SessionPrefs.gameVolume`, starts from the media level the first time), up raises (or unmutes), down lowers, mute toggles; keys are consumed (down and up). Android's media volume is parked at max/2 when found at an end or muted.
- `DeviceControlsComponent.publishVolume` publishes that level/mute in `volume.state` and computes the gain from it (same `ownGain` curve with the -30 dB floor); `OwnVolumeKeys.listener` republishes at once.
- Indicator: a text bar at the top centre of the session window (`showGameVolume`), hidden 1.5 s after the last press.
- Logs (app logcat in Share logs): `OwnVolumeKeys: game volume N/15 ...` per key, `own volume check: Android media volume N/15 300 ms after the key` (if this changes, the firmware still moves the media volume itself before the key reaches us), `media volume was ... parked at ...`.
- To check: hold up and down past the ends in DQ8MR; the Bottom Screen slider in the AYN menu must stay where it was; game loudness follows the bar.

## v0.6.55 and volume test results, v0.6.56 (DLL only, built, untested)
- John 2026-11-28 with v0.6.55 and the volume test APK (94898fa):
  - World map icons: correct in Farebury (only the town star and the Cascade Cave dot). On a second load all icons showed for a split second, then hid.
  - Volume: works. Holding the keys never moves the Thor's Bottom Screen volume; app log shows the media volume stayed at 10 (later 7) and was never parked. Lowering the Bottom Screen slider by hand still scales DroidDeck's audio (expected: master). Wish: a nicer indicator in DroidDeck's style, maybe with the DroidDeck icon. He asked whether moving focus or delaying the bottom screen could avoid the takeover: no, the unfocusable bottom window (a947568) was already tried; the ROM seems to go by any window of the app on the bottom display, which exists all through the game.
  - Live map probe: `tile a00 has no picture this probe understands; components: Transform TweenColor UISlicedSprite`. No file written.
- Fix 1 (flash): `ApplyReveal` no longer waits 1.5 s after the copy is made, and runs every tick for the copy's first 2 s, then every 0.5 s as before.
- Fix 2 (probe): `UISlicedSprite : UISprite`; the probe walks base types. This NGUI is old: no `GetAtlasSprite`; it reads `UISprite.atlas` (UIAtlas), `atlas.texture` and `UISprite.sprite` (UIAtlas.Sprite) `.outer`, in pixels from the top (uv = xMin/w, 1 - yMax/h, w/w, h/h, as `itemicon.GetItemIconTexXYWH` does), or as UVs when `atlas.coordinates` is TexCoords. Field tiles are 768x672 UI units each (`full area map: ... tile 768x672`).

## Game volume panel (APK only, untested)
- John 2026-11-28 picked from four mock-ups: a panel on the right edge with 15 stacked steps, the DroidDeck logo in a round badge on top, and at the bottom a speaker whose waves grow with the level (1, 2 or 3 waves by thirds); a red crossed speaker when muted or at 0; the word "Max" at the top level. No numbers, so the panel never changes width.
- `ui/GameVolumeView.kt` (a plain View drawn on a Canvas, sized in dp) replaces the text box in `SessionActivity.showGameVolume`. Colours follow the user's theme (`Themes.current`: surfaceVariant panel, primary steps, badge and edge, error red for mute, line2 for empty steps). Logo is `R.drawable.ic_stat_session` tinted onPrimary. Fades in in 120 ms, out 180 ms, 1.5 s after the last press.

## v0.6.56 result and v0.6.57 (DLL only, built, untested)
- Live map probe WORKS (John 2026-11-28): `tiles are UISlicedSprite (atlas Pixels) 'map_a0Atlas' 1024x1024, uv 0,0 1x1, readable False`; `42 of 42 tiles copied into a 7168x6144 picture` (9.5 MB JPEG). John: looks great, seams clean. Each field tile is a whole 1024x1024 atlas texture (not readable from the CPU; the blit path works). Cost: `frame hitch: 1.5s, the mod used 1412ms` (EncodeToJPG of the sheet on the main thread) — the real feature must encode per tile, smaller, or off the main thread (the worker JpegEncoder), and cache.
- World map in town still flashes all icons, a little worse than v0.6.55, and the hero marker also takes a moment (log: copy created 00:42:03.9, `world cursor: ... placed` 00:42:07.1). The first frames of a new copy go out before the copy has its icons hidden and cursor placed. Not fixed: the live map (app draws map, icons and hero from data) replaces this path; a stopgap would be holding a new copy's frames until the first reveal and cursor placement (old picture stays meanwhile).
- v0.6.57: `LiveMapProbe.Enabled = false` (code kept for the next step).
- John's wishes for the live map: maps appear almost instantly and, if possible, no settle pause. Idea: once an area's artwork is cached on the device, the app can draw it at once; the mod then only needs to send hero position/facing and revealed icons, which needs no copy of the game's map window, so the copy (the cause of the input trouble and the 2.5 s settle wait) would not be needed for live-map areas. To verify: can hero position and reveal state be read without building a copy, and can the artwork be read from the atlases without instantiating the map window.
- Repo/README (John 2026-11-28): Claude may write and push the README feature list when it fits; present DQ8MR as what prompted the Game map mode (like DQ3 HD-2D for Screen zoom), not as part of the fork; John is considering moving the mod to its own repo / NexusMods.

## Volume panel result; Steam overlay fix (APK only, untested)
- John 2026-11-28: the panel looks good. Outside a game DroidDeck leaves the keys to Android (intended: the takeover is only for running sessions). In a Steam game he saw our panel and Steam's own volume overlay together.
- Cause: `volume.state` carried our level, so the sinks (`android-volume.h`) set the PulseAudio sink volume to it and Steam showed its overlay. Fix: with the keys taken (`OwnVolumeKeys.active` and a gain present), `publishVolume` writes `max max 0 gain`: Linux always sees full volume and unmuted, and the gain (0 when muted) carries the level, which the sinks and relay already apply. Linux-side requests (Steam's slider) go to `OwnVolumeKeys.setFromLinux` (level or mute) instead of Android's media volume.

## v0.6.58: live pos probe (DLL only, built, untested)
- Goal: follow the hero without a copy of the map window (the copy is what needs the settle wait and causes the flashes).
- `LivePosProbe.Tick` (from `BridgePump.Update` once the player has been seen, every 0.5 s): `mloop.GetMainScene().GetControlChara()`, `CppClass.op_Implicit` as the exists check (GUIMapWorld.GetPlayerInfo would assert), then `GetPosition`/`GetRotation`. Facing = rot.y in degrees - 180 (as SetLocalCursor).
- Field formula (IL of GUIMapWorld.GetLocalMapInfo): wx = x + 58000, wz = z + 42000; tile = floor(w / 16000), 7 columns x 6 rows, row a at the smallest z (top); map units 0.032 per world unit across, 0.028 down (512x448 per tile; the copy shows 768x672 = 1.5x). Check against the v0.6.56 log: hero (32346, -25529) -> tile 5,1, matching `full area map: ... index 5,1`.
- The probe sheet (v0.6.56) put each 1024x1024 tile texture in a square; the map shows tiles at 512:448, so the real sheet is 1024x896 per tile (7168x5376).
- Logs `live pos: map N pos (x, y, z) facing d | field map: tile c,r sheet px u,v of 7168x5376; reads, misses, avg ms` on map change, on moves over 400 units, or every 5 s while moving. Towns/dungeons show "small coordinates" (their own formula, GUIMapTownAndDungeon, still to read).

## v0.6.58 result (John 2026-11-28: Farebury, field, two fights, Waterfall Cave with three fights, new game prologue in the Woods)
- 1566 reads, 70 misses, all during the new-game opening (no control character yet); no errors, no effect on play. Average cost 0.46 ms per read after the first (9.8 ms cold), almost all reflection lookups; cache the MethodInfos before reading 10x a second.
- Field positions equal the copy's own (`local map re-laid out around` matches `live pos` to the unit); tile 5,1 near Farebury as expected; walking moves the sheet spot smoothly in the walked direction.
- Fights: the map number stays (27 or 5) but the position becomes the battle arena's (near 0,0); freeze the marker while `battle` is true. Map changes: the first read with the new map number can still carry the old field position (00:43:19.7, map 5 with field coords); use the field formula only for map 27 and skip one read after a map change.
- Towns, dungeons and interiors give local coordinates (Farebury about -760..90 x -1100..515; Waterfall Cave about -1740..90). Next to read: GUIMapTownAndDungeon's formula from those to its map sprite.
- Conclusion: the hero can be followed with no copy of the map window. Next: live field map v1 (field area map only, behind a per-game switch): the mod sends each field tile's artwork once (app caches it on the device) and the hero position/facing about 10x a second; the app draws and scrolls. Needs DLL and APK.

## Save Manager (separate mod, new chat)
- John wants a separate in-game Save Manager mod for DQ8MR (delete, copy, move; later more slots, named saves). Starter brief written 2026-11-28 (sent to John as DQ8MR-SaveManager-starter.md). Key find: Assembly-CSharp contains Masterpiece Reborn's own `DQ8MR.Mods.Toolkit` (about 238 types) with SaveScreen, TitleLoadScreen, SaveLocationRules, ModOptions, MenuHooks/MenuOverlay, Feature, ChoiceDialogScreen, NameEntryScreen; the original game has SaveDataAccessor, CDqSaveData and CloudWrapper.

## v0.7.0 + APK: live field map v1 (DLL and APK, built, untested)
- John 2026-11-28: keep the game's own red arrow as the hero marker (feels part of the game). Roadmap wishes: pan and zoom the map while the game is paused (the live map does this by design: gestures are handled in the app); show chests on the map like Masterpiece Reborn's new chest option (to investigate: where the toolkit keeps chest spots and opened state).
- Protocol (both sides): type 6 live state, UTF-8 "field x y facing" (sheet pixels of a 7x6 grid of 1024x896 tiles, degrees) or "off"; type 7 tile (row byte, column byte, JPEG 1024x896); type 8 cursor (PNG). App to mod: "live:on" / "live:off", "live:need:<indices>[;cursor]" (index = row*7+col). Sent on connect and when the Live button is pressed.
- Mod (`LiveMap.cs`): off until "live:on". Every 0.1 s, if the state string changed, sends it: "off" unless map 27, not in battle, a hero read succeeds, and not within two reads after a map change. Position read is `LivePosProbe.Read`, now with cached MethodInfos (the probe's own logging is off). Art: while a GUIMapWorld copy exists (`HeadlessMap.LiveTiles/LiveIcons`), one needed tile per 0.15 s: blit the tile's atlas texture (via `LiveMapProbe.Source`) into a 1024x896 RenderTexture (squashes the 1024x1024 texture to the map's 512:448 shape), ReadPixels RGB24, JPEG on a worker with its own JpegEncoder (one at a time). Cursor: map_cursor_base then map_cursor, each tinted with its widget colour, composited, PNG. `BridgeClient` got `SetLive` (latest only) and `Enqueue` (tiles/cursor; cleared on disconnect, the app asks again).
- App: `MapFeed` keeps tiles in `filesDir/livemap/field/<index>.jpg` and `cursor.png`, decodes visible tiles on a worker (RGB_565, LRU of 12). `SessionMapView` draws live when Live is on, the Area view is selected, and the mod says "field"; otherwise the usual picture. Hero glides toward each update (10/s, eased), snaps on jumps over 1500 px; arrow drawn 30 dp wide with its bottom at the hero spot, turned by -facing. Drag pans, pinch zooms (0.2x to 5x of a view about 1100 sheet px wide), double tap re-centres; all local, so it works while the game is paused. Live button (NearMe icon) on the Game map bar, saved in `SessionPrefs.liveMap`.
- Not yet in v1: place icons (town/cave dots) on the live map, towns and dungeons, skipping the copy (the copy still runs, used for the art and as the fallback picture).

## Game update (John 2026-11-28, new Managed zip; MelonLoader unchanged so far)
- Assembly-CSharp changed (md5 d6eac4fa...); the Masterpiece Reborn toolkit grew from about 238 to 769 types. Every game type and member the mod uses is still there (GUIMapWorld bigMapAll/bigMapIcon/mSmallMapIcon/isLocalMap/SetFieldIconPos/GetLocalMapInfo/GetPlayerInfo, guidmap.p_world_position_info_header, mloop, CppClass, DQ8MR.Mods.Toolkit.FieldHud/MapUi, ...). The mod compiles against it with no errors.
- Chests: new `DQ8MR.Mods.Toolkit.TreasureMarkers` (+ `/Marker`, `TreasureMarkersOption : Feature`). It clones town/dungeon map icons (`TandDIcon`, `Add` -> `Clone`) for chests, with `FieldChest`/`FieldChestBuilt`/`Listed`, dungeon floors (`Floors`, `DngBaseInfo`, `FloorByName`), and `MapPos` via a conversion camera. To check on the device: whether chest markers already appear on our map copy when the option is on. For the live map, read its marker list instead of drawing our own.
- John asked about testing the mod on his Windows laptop (the game runs natively there): idea is a small Windows viewer that listens on 127.0.0.1:47200 like the app does (the mod is the TCP client) and shows the pictures, place names and live map, with Area/World/Icons/Live buttons.

## Windows viewer (viewer/, built 2026-11-28, untested)
- `DualScreenViewer.exe`: a WinForms stand-in for the bottom screen, for trying the mod with the game on a Windows PC. Built with `viewer/build.sh` (mcs -target:winexe -sdk:4.5, System.Drawing/Windows.Forms; runs on the .NET Framework that ships with Windows 10/11). Output in `viewer/out/` (ignored by git).
- Listens on 127.0.0.1:47200 like the app, same framing; handles types 1, 2, 4, 5, 6, 7, 8 and sends type 3 commands. On connect sends icons state and the live commands. Buttons Area/World/Icons/Live; mouse drag = pan, wheel = zoom, double click = reset (live map locally, pictures via pan:/zoom:/view:reset commands with the app's units). Live tiles and cursor are kept in %LOCALAPPDATA%\DualScreenViewer\field; settings (icons, live) in settings.txt there. Status line shows connection, picture count, live position and the mod's status text.
- Not Thor-faithful: performance, Wine, input freezes and the 2.5 s settle wait must still be tested on the Thor. The mod's /proc and /sys reads fail quietly on Windows (ProcInfo.Read catches).

## Live map v1 result (John 2026-11-29) and fixes (APK + viewer, untested)
- Works on the Thor and in the Windows viewer: smooth, faster, pan/zoom work while the game is paused. First time the 42 tiles arrive in about 8 s (log 05:55:06 to 05:55:14), then "app needs 0 tiles" in later sessions.
- Problems: arrow turns look rough (snaps between 10/s updates); default zoom too far out (old map matched the in-game minimap; wants in between); arrow a bit small; Thor: zoomed out, a third to a half of the tiles flicker dark, also small flickers while panning (cause: LRU of 12 full tiles; more than 12 visible -> decode/evict thrash); Windows viewer: thin lines between tiles (GDI+ bilinear samples outside the image at its edges).
- APK: `MapFeed` also keeps a quarter-size copy of every tile (inSampleSize 4, RGB_565, about 5 MB for all 42) in a map that never evicts; `tile(index, full)` returns the full tile when asked and decoded, else the small copy, and queues what is missing; the view asks for full only when a tile is over 400 screen px wide. Arrow facing eases the short way round (12/s), arrow 40 dp, start view 700 sheet px across (was 1100).
- Viewer: same easing/zoom/size; tiles drawn to whole-pixel rectangles with ImageAttributes WrapMode.TileFlipXY and PixelOffsetMode.HighQuality, which removes the seams.
- Wishes for later (in-game mod options menu): arrow size; arrow styles, maybe from in-game images or user files in a folder (John may poll the Discord).

## Live map fix result (Windows, John 2026-11-29) and v0.7.1 place dots (DLL + APK + viewer, untested)
- Windows viewer with the fixes: smooth up close, fast, map back right after a fight. Zoomed far out the arrow moves less smoothly (expected: a few pixels per update). Thor test of the flicker fix still to do. Windows "frame hitch" lines with present 1.4-3.2 s and the mod at 0 ms are the game pausing while the viewer window has focus, not the mod.
- Dot positions (IL): `GUIMapWorld.SetLocalMapPos` sets bigMapIcon's position to calc_offset (= -hero map units x 1.5, y flipped) and its localScale to 1.5, so a point's position in bigMapIcon space is in plain map units (512x448 per tile, y up). Sheet pixels = (x * 2, -y * 2). `SetFieldIconPos` only enables/disables the `mBigMapIcon`/`mSmallMapIcon` sprites (GetVisitMap for listed world places); it does not place them.
- Mod: `LiveMap.Places()` reads every `mBigMapIcon` (mapNo, gameObject; the `tenmetu` child is the dot) with `bigMapIcon.InverseTransformPoint`, kind 1 if the name has "Red" (dungeons) else 0 (towns), and sends type 9 lines "mapNo kind x y". `Seen()` (every 1 s, sent as type 10 when changed): listed world places only when `GetVisitMap`, others always (as the game). `Mark(kind)` composites all UISprites of the first icon of that kind (tenmetu, hi_light) with their placement and tint into one PNG at 3 px per UI unit, type 11 (kind byte + PNG). The app asks for ";places" every session (the mod needs the list for Seen) and ";marks" when missing.
- App and viewer: places/seen/marks kept (marks as `field/mark0.png`, `mark1.png`); dots drawn 20 dp wide, centred, under the arrow, hidden while Icons is off (Icons now also redraws the live view).

## v0.7.2: live town and dungeon maps (DLL + new APK + new viewer)
- When a town/dungeon map copy is ready (Age > 1.5 s), LiveMapTowns measures `T&D_Map(Clone)/map/Sprite_map` (TopLeft pivot: corners TransformPoint(0,0) and (rel.x, -rel.y), minus the copy root) and stores the rect per art name (`GUIMapTownAndDungeon.textureName`) and map number.
- Art the app lacks this live session is photographed with the copy's own camera, aimed at that rect: window widgets outside `map` and the hero marker off, panel clipping off, icons on (variant 0), then the shop/inn/church/well icons off too (variant 1). HeadlessMap.CaptureBusy stops ApplyIcons fighting it. Sent as type 12 "name variant\n" + JPEG. The interior star goes as mark kind 2.
- Hero spot: the game's SetCursorTown/SetCursorDungeon sums done on the scene each 0.1 s (own disabled camera for the town projection; dungeon via GetNowActiveDngBaseInfo, SetActiveHosei, DngCurRotOffset with the game's x-twice quirk), then mapped to art pixels. State "td name x y facing arrow|star".
- The log line "live map: <art> hero ours x,y copy's x,y" compares our sums with the copy's own marker for the first 6 reads: the two should match.
- App/viewer: cache town/<name>_<variant>.jpg, ask "live:td:<name>" once per session when missing; start view two thirds of the map width (townZoom, 0.5 to 5); field zoom minimum 0.08 (whole sheet).
- Known limit: the art name is read when the copy is built, so a dungeon with several floors on one map number may keep the first floor's art until the copy is rebuilt.

## CI: Robolectric downloads (2026-11-29)
- The unit tests fetch one large android-all-instrumented jar per SDK level from Maven Central at test time (outside Gradle's cache). Maven Central started answering GitHub runners with HTTP 429, failing whole test classes and blocking the APK; a plain rerun sometimes got through. A same-run retry against Maven Central did not help (still 429).
- Fix in build.yml: Robolectric downloads from Google's mirror (`-Drobolectric.dependency.repo.url=https://maven-central.storage-download.googleapis.com/maven2`, forwarded to the test JVM in app/build.gradle), Maven Central only as a one-time retry; the jars are kept in the Actions cache (key `robolectric-<version>`, saved after a passing run). First run with the mirror (run 46296760554) passed on the first try.

## v0.7.2 results and v0.7.3 (DLL only)
- 0.7.2 log: our town/dungeon sums equal the copy's own marker (e.g. "hero ours 161.6,154.0 copy's 161.6,154.0"); small differences only while walking (the two are read at different moments).
- Blur: the town map's UIAtlas reports navi_m01Atlas as 256x256, so the art was photographed at 256x204, while the camera draws much finer art. 0.7.3 sizes the photo from the map's menu size (3.2 px per unit, 2048x1634 for a 640x510 map). The mod still re-sends a town's art on every live:on, so the app's old blurry copies are replaced without a new APK.
- Next, one per release unless John bundles: hold the last hero spot after a map change until the new map is measured and the hero is free (no jump to the map centre on entering a building); bigger star (APK); MR chest markers.
- MR's TreasureMarkers works on the field MiniMap (which the mod hides), not on the town/dungeon map window: static `_markers` (Marker: World, Floor, Chest, Unopened/Opened GameObjects). Live chests would read that list and place each with the same town/dungeon sums, drawing opened/unopened in the app.
- Height: the hero position has a height (y) but the map art has none. Dimming under bridges would need a test for something above the hero (e.g. a ray up against the scene, if the game has colliders); not investigated yet.

## v0.7.4: three separate changes (DLL + APK + viewer)
- Map-change hold (LiveMap.State only): after the map number changes, the last state is resent until the hero is free (GameApi.PlayerFree) and, for a town/dungeon, the new map has been measured; 10 s at most. Undo by removing the holdSince block.
- Art names (LiveMapTowns.StartCapture only): the name is the last part of textureName ("navi_m01Atlas"), not the resource path, which broke the viewer's file paths. The viewer also replaces '/' in names.
- Chests (LiveMapChests.cs, type 13, marks 3 closed / 4 opened): reads TreasureMarkers._markers; a marker is shown when MR shows its Unopened or Opened icon (activeSelf); position from TreasureMarkers.Where(Marker), placed with the field sum or the town/dungeon sums. If MR's minimap updates stop while our mod hides the minimap, all icons stay inactive: the log line "live map: N of M chest markers shown" tells.
- Star (APK/viewer only): drawn 44 dp (was 28).

## v0.7.5 (DLL only)
- Hold: houses inside a town's own map change no map number, so the hold now also starts when GameApi.PlayerFree goes from true to false (door transitions), and ends once the hero has been free for 0.5 s (and the map is measured), 10 s at most. Edge-triggered so a long not-free stretch (talking, other modes) holds at most 10 s.
- ChestArtProbe: once in town and once in the field (first chest tick with markers) it logs every loaded NGUI atlas with its sprite count and any sprite or texture whose name looks like a chest (box/chest/takara/treasure/hako...). John wants real chest icons (solid closed, greyed opened) instead of MR's dots; next step depends on what this finds.

## v0.7.5 results and viewer fix (2026-11-29)
- 0.7.5 on Windows: no jump entering houses (incl. Kalderasha's house, the well). Chest markers vanish inside houses: MR's list is empty there ("0 of 0").
- Chest art search: no chest-like sprite in the 12 loaded atlases (alphaAtlas 221, alpha02Atlas 95, map_alphaAtlas 29, ...); only textures named "box" (12x12) and "ibox" (512x512, field only). Unknown what ibox shows; next step is either dumping it to a PNG to look at, or the app drawing its own chest icon (solid closed, faded opened).
- Viewer: town/cave dots jiggled while running on the field because tiles snap to whole pixels (seam fix) and dots did not. The viewer now snaps the whole view to a whole-pixel origin. Android draws everything unrounded and was not reported to jiggle.
- Ideas logged: day/night tint (game has MAPTIME morning/noon/evening/night; NPCs tagged FLDNPC_PLTIME noon/night/every), optional, for the future options menu; dimming shops closed at night would need mapping shop icons to their shopkeeper NPCs (research).

## Chest icons (APK + viewer, 2026-11-29)
- The game's loaded menu art has no chest picture, so the app and viewer draw their own (ChestIcon.kt / DualScreenViewer.DrawChest, same 32-unit design): style C, a wooden chest with gold bands and lock; opened = lid up, grey, ~60% opacity. Style A+C (chest inside a navy, gold-rimmed shop-style tile) is kept behind MapFeed.chestBadge (false) for the future map options; the viewer has a "Chest: plain/badge" button so John can screenshot both for Discord.
- The mod's chest marks (kinds 3/4) are still sent but no longer drawn.

## Rule: commit numbers
- When telling John which APK to download, copy the commit hash from `gh run view <id> --json headSha` or `git log`, never from memory (two wrong hashes were given on 2026-11-29; the chest-icon APK is 257be4f, the 0.7.4 APK 00b04113).
- Roadmap doc: https://claude.ai/artifact/N5gwX9JJwRPUvWqmPrR2b8 (Phase 1 next: DLL draws chest icons, star matches arrow, app reports which town pictures it has).

## v0.7.6: Phase 1 of the roadmap, the app becomes a plain screen (DLL + APK + viewer, built, untested)
- APK: CI run 46324991518 on 2435854 (compiled and tested OK).
- John 2026-11-29: the chest-icon APK (257be4f) and DLL 0.7.5 work on Android and Windows.
- Chests: `ChestArt.cs` (plain C#, no Unity) draws the old ChestIcon.kt design with 4x4 supersampling into 160x160 RGBA; the picture stands for 32 dp, the plain chest's 32-unit box fills 26 dp of it, the badge 24 dp (as before). Kinds sent as type 11 marks: 5 closed, 6 opened, 7 closed badge, 8 opened badge; opened is faded to alpha 150. Drawing costs about 0.2 s each on a PC, so all four are drawn once on a worker; the PNG encode runs on the main thread. Sent once per live session from `ChestTick` (`SendChestMarks`). New kinds (not 3/4) so old 3/4 files from MR's dots are never drawn as chests. `ChestArtProbe` removed (its finding is in the v0.7.5 results). App `ChestIcon.kt` and viewer `DrawChest` removed: both draw the marks at 32 dp/px, badge via `MapFeed.chestBadge` / the viewer's Chest button.
- Star: `StarPixels` measures the town copy's `icon_cursor/map_cursor` (relativeSize x scale, relative to the star's scale) against the cursor picture's pixel width and composites the star at that many pixels per unit (fallback 3). App and viewer draw the star 40 dp x star width / cursor width, so it keeps its in-game size next to the 40 dp arrow. The star is now sent from `SendStar` once per session as soon as a town or dungeon copy is measured, even if no photo is taken. Log: `live map: arrow is N units (W px picture), star drawn at P px per unit`.
- Town art list: after live:on and live:need the app and viewer send `live:have:name=WxH,...` (art kept with both variants; size of variant 0 read from the JPEG header). The mod skips photographing a town whose measured picture size matches (log `the app already has <name> at this size; not photographed`) and photographs again when the size differs (old blurry copies) or the app asks with `live:td:`. Before, every live:on re-photographed every town once. This is what Phase 2 needs to skip building the copy.
- To check on the device: chests look as before (plain style), star size against the arrow inside buildings, town maps appear without a new photo on the second session (`not photographed` lines).


## MapCamera 0.1.0: side tool for map pictures (MapCamera/, Windows, built, untested)
- John 2026-11-30 asked for the best copy of the maps we already get, and a straight-down free camera to photograph towns, the field and rooms, to paint HD maps from. Separate DLL so the main mod is untouched while Phase 1 is tested. README in `MapCamera/`.
- F8: saves textures behind every `Sprite_map` (widget `mainTexture` and `material.mainTexture`), the `Resources.Load` of `GUIMapTownAndDungeon.textureName`, and every loaded texture named navi*, at native size via Blit; logs all loaded textures with map/navi in the name. Purpose: find where the fine town art lives (the atlas reports a 256x256 stand-in for Farebury).
- F9/F10: hero = `CScene.GetControlChara().unityCharacter.transform` (CCharacter.get_unityCharacter, a MonoBehaviour). Area = bounds of all enabled renderers the main camera ("a main") can see, dropping any 4x bigger than the 95th-percentile size (sky domes). Own orthographic camera (CopyFrom main, layerCullDistances cleared, no occlusion culling), looking down, +Z at the top of the picture, 2048 tiles, fog off, LOD bias 100, shadow distance raised, all restored after. Characters (UnityCharacter, CharacterShadow renderers) hidden by default. F10 puts the camera at hero feet + 1.6 hero heights and leaves out renderers starting above that. Own streaming PNG writer (DeflateStream), so pictures can exceed Unity's texture size; encode runs on a worker.
- Unknowns for the first test: whether game shaders write odd alpha (background forced opaque by default), whether far parts of a town are hidden by the game's own scripts, orientation against the in-game map, and how the field streams.

## Planned: Phase 9 fly-away map (John 2026-11-30)
- A dedicated map button lifts the game camera from the hero into a bird's-eye view that fades into the map (arrow exactly on the hero's spot), and swoops back to the same spot and facing on exit. In towns: swoop to the area map; a button pulls out to the world map centred on the town. Windows first; optional on the Thor.
- Needs: Harmony patch on pad input for a chosen button; pause like the menu; own camera animation (perspective flattening as it rises, short flight to hide streaming edges, fog and draw distance); the live map drawn in game (port of the viewer's drawing into the DLL, with controller pan and zoom).
- Step one is a test with no map: the button flies the camera up and back, to see how the world looks from above. After Phases 1 to 3.
- Sharing: keep tools and any art packs in separate releases; art packs off John's main GitHub (DMCA strikes land on the account).

## Planned: rebrand as Map Haacks (John 2026-11-30)
- The mod becomes Map Haacks in its own repo (John is creating it; ask him for the name), part of a Haacks suite: Mod Haacks (in-game Mods menu hub), Save Haacks (the Save Manager). Tagline "Get Haacked!". DroidDeck DS stays the Android app repo.
- Rename after Phase 1 is tested, not during: the new DLL reads the old settings and marker files; app and viewer accept both names for a while.
- Descriptions keep the game's name for search ("Map Haacks: live map, chest markers and second screen for Dragon Quest VIII (Masterpiece Reborn)"). README states John has the ideas, designs and tests; Claude writes the code.

## MapCamera 0.1.0 results and 0.1.1 (John 2026-11-30, Windows, Farebury)
- 0.1.0 works. F9 in Farebury: 393 objects, area 115.6 x 125.8 units (hero height 1.76), 3763x4096 in 4 tiles, 91 ms render, 1.7 s save. Clean overhead picture: no fog, no characters, opaque. Left out as too big: back0 (1150), FarthestPlate (704), m01g01-m (116x176, a ground piece; maybe keep later). F10 in Kalderasha's house ground floor (cut at 2.8): ceiling gone, clean room. F9 inside the house shows roof beams and the upper floor over the ground floor.
- F8 found only navi_m01Atlas 256x256 (the tilted parchment picture); no Sprite_map window existed (DualScreenBridge not installed that run, no map open), so the finer art the live map shows is still unaccounted for.
- Orientation of photos against the game's map art not settled: the navi art is a tilted painting; line it up with the live map's town transform instead.
- 0.1.1: F10 also clips everything below the hero's floor (camera depth ends 0.25 hero heights under the feet; renderers wholly below are left out), so upper floors show alone. Each photo gets a .txt beside it with its world bounds, pixels per unit, camera height and hero position. F8 logs how many map windows it found and says to open the town map from the item menu when none.
- John's idea: switch interior pictures per floor by the hero's height (the game shows no arrow indoors, only our star).

## MapCamera 0.1.1 results and 0.1.2 (John 2026-11-30)
- 0.1.1 with DualScreenBridge 0.7.6 loaded: F8 found 2 map windows; the window's texture (widget and material) is the same navi_m01Atlas 256x256 object (resource Texture/GUIMap/navi_m01Atlas). Upstairs F10 in Kalderasha's house worked (35 objects, hero height read 2.30, cut 7.9). DualScreenBridge 0.7.6 on Windows: town art skipped as already kept ("not photographed"), arrow measured 26 units / 26 px so the star is drawn at 1 px per unit, four chest icons sent (12 KB).
- Since the live map's 2048 photo of the 256 atlas looks sharp, the GPU texture may be bigger than reported. 0.1.2's F8 also saves each map-window texture blitted at ArtScale x (default 16, max 8192) to check.
- 0.1.2: John asked for several views per press. F9/F10 now also take four angled orthographic views (TiltDegrees 35 from straight down, looking north from the south = fromS, then fromW, fromN, fromE); setting Angles. Views are tiled over the area's corners projected onto the camera plane. Room views hide renderers starting above the cut or lying wholly under the floor (walls that span the cut stay, giving a cut-away look); the straight-down room view still uses the near/far plane cut. Files: area|room_mapN_stamp_view_WxH.png, each with a .txt (view axes, edges, px per unit, area, hero). Saving all views runs on one worker.

## MapCamera 0.1.2 results and 0.1.3 (John 2026-11-30)
- F8 enlarged copy (navi_m01Atlas at 4096): blurry, so the 256x256 painting is all the art there is; the live map's 2048 town pictures are enlargements of it. HD maps must come from our own photos ("modern"), or a redrawn "classic".
- Angled Farebury views look good. The game's town map (navi_m01) matches our fromN view (rotated 180 from fromS): its painting is the town seen from the north, tilted.
- Angled room views showed the upper floor's beams, banners and stairs (objects that start below the cut). 0.1.3 clips angled room views at the cut height with an oblique near plane (Camera.CalculateObliqueMatrix, plane y = cut, normal down; far plane pushed back x8). Untested whether the oblique matrix behaves with an orthographic camera.
- The Farebury well photo works (top and angled); its light shaft is the well opening.
- Naming: the game has dq_mapjump.get_NowInterior (interior file name), GetNowMapName, GetSubMapNo, and dq_mapinfo.GetMapTitle (place title). Rooms have no display names. 0.1.3 files photos in photos/<title> - <interior or outside>/ with map/interior/sub tags in file names and the .txt, and reads UserData/MapCamera/names.txt ("interior = name", created with a comment header) for room names. John wants to build HD room maps over time, release as he goes, maybe crowd-source.

## MapCamera 0.1.3 results and 0.1.4 (John 2026-11-30)
- 0.1.3 worked: photos filed by place. Kalderasha's house = map 1, interior m01i07, sub map 15. The church is its own map (10, "Farebury: Church", file m01i02, no interior). Field = map 27 "Field" (file f_22). Waterfall Cave level 1 = map 5 (file d01).
- Oblique cut works with the orthographic camera: Kalderasha's angled views lost the upper floor. Left: banners hung just under the cut (cut was 3.6 because the hero height read 2.30 from a held item; body is 1.76).
- Field: the loaded land is a high-detail square around the hero and low-detail stand-ins beyond (visible patchwork), 2.7 px per unit at 4096. Cave and town crops missed their main ground mesh (d01_01-m 257x324, m01g01-m 116x176) because of the "too big" rule.
- 0.1.4: hero height from SkinnedMeshRenderers only; cut setting renamed CutHeights1, default 1.35 (old 1.6 values in John's cfg would otherwise stick); big objects join the area if they grow it by at most 60% per axis (sky, backdrops and the sea still left out); field photos (map file f_*) default to FieldRadiusHeroHeights 120; folders are "<title>" or "<title> - <interior or room name>" (no "outside").
- Idea for later: a stitcher that places field photos by their world coordinates (in each .txt) into one big field map, preferring the photo taken nearest each spot.

## MapCamera 0.2.0: photo mode (John 2026-11-30, built, untested)
- John asked for a steerable camera instead of fixed shots. F7 toggles photo mode: Time.timeScale 0, the game's pad locked (mloop.GetMainGamePad().KeyLock(true); MR's keyboard bindings feed that pad, unconfirmed), characters hidden, fog off, LOD bias 100, our orthographic camera at depth 90 over everything (the game's "a main" renders to a texture). Keys: WASD/arrows pan (relative to the turn), Shift x3, Ctrl x0.25, wheel or Z/X zoom, Q/E turn, N snap to 45, R/F tilt 0-75, C ceiling cut (oblique near plane at y = cut, every frame), T/G move it, V hide renderers wholly below a floor height, Y/B move it, Backspace reset over the hero, H help, U HUD, F9 save. Save renders the framed rectangle in 2048 tiles at Resolution on the long side, with the same camera and cut, into photos/<place>/..._photo_turnNNN_tiltNN[_cut]_WxH.png plus .txt. HUD via OnGUI (needs UnityEngine.IMGUIModule in build.sh). F8/F9/F10 still work outside photo mode.
- John will switch off Masterpiece Reborn's roaming (3DS-style) monsters while taking photos; random encounters need movement.
- To check: whether the hero moves when WASD is pressed in photo mode (if so, patch DQ8MR.Mods.Toolkit.InputBindings reads while photo mode is on); controller support (CGamePad sticks or MR InputBindings.Axis) after that.

## MapCamera 0.2.0 results and 0.2.1 (John 2026-11-30)
- Photo mode works and the pictures look like dioramas (Farebury at turn 190 tilt 42; Kalderasha's house ground floor and upstairs cut away at tilt 66-68; the well; m01i10 = a Farebury interior, sub map 208). John named m01i07 "Kalderasha's House" in names.txt and the folder followed.
- Problems: the hero still walked under the camera (his shadow moved; he ended up elsewhere on exit) and V opened the game menu: CGamePad.KeyLock does not stop Masterpiece Reborn's keyboard path. Lowering the ceiling cut slices the well's water surface (expected; the cut removes it). Angled town photos show the sky/backdrop plate and fog plane around the town.
- 0.2.1: InputBlock (Harmony) makes every bool/float/int read on DQ8MR.Mods.Toolkit.InputBindings and CGamePad return nothing while photo mode is on (skips getters and setup calls); Projectors (blob shadows) switched off with the characters; J hides backdrops (names back*, *farthest*, *sky*, sea*, or wider than 400 hero heights). Hero height still reads 2.30 from skinned meshes (likely a cape or hat), harmless.
- John's view: the photo maps are true to scale while the game's own map is a cute caricature, so photo maps stay an option, never required.

## MapCamera 0.3.0: controller in photo mode, field survey and stitcher (2026-12-01, built, untested; 0.2.1 also still untested)
- Controller (Pad.cs): read from Masterpiece Reborn's SDL reader `DQ8MR.Mods.Toolkit.SdlController` (static Tick/get_Available/Button(int button, int phase 0 held 1 down 2 up)/Axis(int)), which InputBlock does not patch; we call Tick ourselves (it polls once per frame). SDL buttons: 0 A, 1 B, 2 X, 3 Y, 4 Back, 5 Guide, 6 Start, 7 L3, 8 R3, 9 L1, 10 R1, 11-14 D-pad up/down/left/right. Axes: 0 LX, 1 LY (up +), 2 RX, 3 RY (down +), 4/5 triggers 0..1, dead zone 0.19 already applied. Fallback without SDL: Unity JoystickButton0-9 in XInput order and the stock axes "Horizontal", "Vertical", "Camera Horizontal", "Camera Vertical" (sign of Camera Vertical unverified). Log says which path: `controller read through SDL|Unity joystick input`.
- Photo mode pad map: LS pan, RS turn/tilt, RT/LT zoom, L3 fast toggle, R3 snap 45, A save, B leave, Y cut toggle with D-pad up/down, X floor hide with L1/R1, Back reset, Start help, D-pad left backdrop, D-pad right HUD; L3+R3 together enters/leaves. On leaving, InputBlock stays on until every pad button is released (so B is not seen by the game).
- Survey (Survey.cs): F6 toggles. Every 0.2 s while walking (dq_main.IsWalkLoop, no "a battle" camera, timeScale > 0) the hero's grid cell (size SurveyCellHeroHeights 30 x hero height, rounded, fixed per place on first use) and its 8 neighbours are queued; one cell rendered per tick, straight down, orthographic, at SurveyPixelsPerUnit 12 (cap 2048 px), characters, blob shadows and sky/back*/farthest renderers hidden (sea kept), fog off, LOD bias 100. Quality 2 = taken standing in the cell, 1 = from next door; a kept cell is only replaced by a higher quality or, for the hero's own cell, when it is darker than 0.75 x the place's median brightness and the new shot is brighter (night shots get retaken by day). Black shots (light < 0.02) are skipped. Cut above the hero (CutHeights1) for interiors and maps whose file starts with "d"; none for towns and the field. Files: survey/<place folder>/cells/c_X_Z.png, survey.txt (`grid cell C ppu P cut 0|1 heights H`, then `c X Z quality light`; lines whose picture is missing are dropped on load). Place switch keyed on main map number + interior (sub map ignored, in case it changes while walking the field).
- Stitch: F11 joins the current place's cells, 4 per frame (no freeze), box-filtered down so the long side fits StitchMaxSide (8192), north up, transparent where unsurveyed; writes <place>_stitched_<time>_WxH.png plus .txt with left edge x, top edge z and px per unit (for lining up with the live map later).
- To check: SDL path works on John's controller and the sticks go the right way; survey hitch per cell (one 828 px render); whether field sub map or map number changes while walking (would split the book; log line `survey of ...` shows each switch); how the stitched field looks at night/day seams; whether F11 does anything else in MR.

## v0.7.7: Phase 2 test switch, live map cache and timing (DLL only, built, untested; test after 0.7.6)
- LiveMapCache.cs: what the copy taught the live map (town art frames `art name L T R B W H`, `map number name`, field `place` lines) is saved to UserData/DualScreenBridge/livecache.txt whenever learned and read at live:on. Delete the file to measure everything again.
- Switch file `DualScreenBridge.fast` next to the exe: in Poll, before the settle wait, `LiveMap.SkipCopy(map)` says whether the copy is needed. Field: not needed when the app needs no tiles, cursor or marks, and places come from the cache. Town/dungeon: not needed when the cache knows the map's art and the app keeps it at that size. Then any copy is destroyed ("not needed: ..."), status "live map, no copy", log `fast: no map copy for map N (...)` or `fast: map N needs a copy (...)` once per map. Places are sent from the cache when there is no copy.
- Safety: a skipped map that shows no live state 5 s after the change (outside fights) is put on a per-session list and gets the copy again (`fast: map N not shown 5 s after the change without a copy; building copies there again this session`).
- Timing in both modes: `live map: map N shown X s after the map changed (fast, no copy | with the copy)`. That is the speed test number: compare the same doors with and without the switch file.
- Side effect without the switch: on a second session the town state can show before the copy is measured (from the cache), which is earlier than in 0.7.6.
- Unknown: whether guidmap's town info (get_GetDQMapMode, get_GetTownMapInfo, GetNowActiveDngBaseInfo) is filled without a copy ever being built in that town. If not, the 5 s fallback kicks in and the log says so.

## MapCamera 0.3.1: Phase 9 fly test (2026-12-01, built, untested)
- FlyTest.cs: F5 (FlyTestKey) pauses like photo mode (timeScale 0, pad lock, InputBlock) and puts a perspective camera at depth 90 on the game camera's spot, rotation and fov; over FlySeconds (1.5) it eases to straight down over the hero's feet, yaw to 0 if FlyNorthUp, fov to 20, height chosen so the ground shown matches a 60-degree lens at FlyHeightHeroHeights (150) x hero height; far plane raised, layer cull distances cleared. At the top: wheel/Z/X height, O fog. F5 flies back the same path and restores everything; log `slowest frame in flight N ms`.
- What to learn: how the world looks from above (loading edges, low-detail land, fog, sky), whether the flight stutters, and whether the camera ends exactly where it started.

## Test results 2026-12-05 (John, Thor and Windows) and what followed
- DualScreenBridge 0.7.6 on Windows: chests, star and "the app already has navi_m01Atlas at this size; not photographed" all fine. On the Thor the log never shows `live:have:` at all: the Thor still runs an app from before Phase 1 (257be4f, which draws its own chests at 32 dp), so town art is sent again every session. Needs the new APK.
- John: chest icons look small next to the arrow on the Thor (screenshot: chest about half the arrow's width). App and viewer now draw the chest picture at 44 dp/px (was 32); the chest inside fills about 36, near the 40 dp arrow. APK build from 7295fa6.
- 0.7.7 fast mode, same route church > Kalderasha's > pub > weapon shop (Windows also out to the field and back): no lockups on either. Windows first visits 3.3-7.6 s with the copy vs 0.9-1.8 s without (4.4 s for the first map after loading the save); Thor 6.4-10.5 s vs 2.1-3.0 s. John saw maybe a flicker at the start on the Thor in fast mode. Field: 1.6 s both ways once the tiles are kept.
- John's decisions: chest style C (bare chest); HD maps released as photo sets as he goes (crowd-source only if it gets traction); NexusMods only once it's good and stable for Windows and the Thor, including a hotkey that brings up the map on Windows (usable on the Thor too), with options so Android users without dual screens get the features too.

## v0.7.8: fast mode on by default (DLL only, built, untested)
- `BridgeMod.Fast` defaults to true; a `DualScreenBridge.slow` file next to the exe turns it off. `DualScreenBridge.fast` no longer does anything.
- `live map: the app keeps N ...` now lists the names and sizes; if no `live:have:` arrives 5 s after live:on, a warning says the app is older than the Phase 1 APK.

## MapCamera 0.3.2 (built, untested)
- Test results 0.3.1 (2026-12-05, Windows): photo mode, controller, survey (no stutter), stitch and fly test all work. Bugs: after photo mode far from the hero, the hero's camera came back zoomed far out; V only hid the floor while its key was held (the game switches renderers back on each frame); stitch only does the place you are in. Interiors with a cut got 0 survey cells (the light test averaged in the black around a small room).
- Keepers.cs CameraKeeper: on photo mode / fly test entry, copies every field of `mloop.GetMainScene().GetActiveCamera()` (CCameraControl) and its plain-class fields one level down (CameraParam etc.), `CCameraControl.cameraZoomSetting`, and the main camera's position, rotation and fov; writes them back on exit and logs which had changed (`game camera put back; it had changed: ...`). Tells us the cause next time.
- InputBlock also blocks `DQ8MR.Mods.Toolkit.Clicks` (Masterpiece Reborn's mouse wheel/click helper; its Wheel() feeds its screens and photo mode).
- KeepHidden() every photo-mode frame: re-disables what floor hide, backdrop hide and character hide took away; every 30 frames adds newly shown renderers under the floor line.
- Survey: light measured over non-black pixels only; a cell is skipped only when under 1% of it is lit. SurveyDaylight (on): `dqCScene.TimeStepEnable(false)` and `SetTime((xmap.NOON_TIME + EVENING_TIME) / 2)` while survey is on, re-applied each tick and when the scene object changes; survey off puts the old time back and starts the clock. SurveyNoFights (on): Harmony prefix on `btl_cmn.RandomEncount` answers false. Shift+F11 stitches every folder under survey/ that has a survey.txt, one after another (`SurveyBook.OpenDir`).
- Research for John's "survey walker" idea (an automatic survey that walks a grid, also where the hero can't go): clock and fights are solved above; still unknown is moving the hero by code (set `unityCharacter` position vs the game's own warp) and whether the field loads detail around the hero or around the camera. Next step: a test key that moves the hero N cells and logs whether full detail loads.

## Dec 6 Windows results, v0.7.9 and MapCamera 0.3.3 (2026-12-09, built, untested)
- 0.7.8 Windows log (Church Save, 0.7.8 Fast Mode): have-list and "not photographed" work; field and pub fast (1.7 s). Bug: after loading the save in the church the hero is held in the priest's talk (player free False, mode 2), and the 5 s fallback counted that time, so map 10 and then map 1 were put on the copy list for the session (map 10 "shown 26 s", timed from the title screen). Fix in LiveMapCache.Timing: only seconds with GameApi.PlayerFree() and no battle count toward the 5 s (`freeWaited`); the log line gives both numbers.
- Dec 6 MapCamera session logs rotated out of MelonLoader/Logs (it keeps 10). From the files: room surveys now get cells (m01i07: 4, m01i10: 2); a fresh field survey of 139 cells taken with the midday clock is much more even (quality 1 avg light 0.41, quality 2 0.44; a few next-door cells slightly darker). The hole in the middle of the field survey is Farebury (survey pauses inside the town map). Earlier stitch had one stray far sea cell that doubled the picture.
- MapCamera 0.3.3: stitch leaves out cells with no other cell within 2 cells (logged). Survey also blocks Masterpiece Reborn's rare roaming monsters: Harmony postfix on static `DQ8MR.Mods.Toolkit.Ds3RareMonsters.TakePending(out ENCOUNT_MONSTER_LIST)` turns true into false while survey is on (log "a rare monster fight was skipped"). John met a sword-carrying dragon that still started a fight in 0.3.2; regular roaming monsters (3DS-style option) did not.
- Still unconfirmed (no log): whether CameraKeeper fixed the zoomed-out hero camera and whether V now holds.

## Dec 9 Windows results; v0.7.10 and MapCamera 0.3.4 (built, untested)
- 0.7.9 log: church after the save load 3.7 s, doors 1.1-1.8 s, field 1.4-2 s, no false fallbacks in town. Waterfall Cave L1 (new this session): copy needed, built; when its art got cached the 5 s fallback fired on it (5.8 s free) and put it on the copy list. 0.7.10: only the map whose copy was skipped on arrival (`LiveMap.SkippedMap`, set in Poll) can fall back.
- Two long freezes (18 s, 11 s, all in "present") line up with John's Snipping Tool screenshots at 23:28:22 and 23:30:51; not the mod. Short hitches after doors (150-250 ms) coincide with DQ8MR Fixes mipmapping batches; untested whether they go away with that mod off.
- Photo mode: CameraKeeper put back FollowPos, NowPos, NextPos, Pose and CameraParam.min_dist/max_dist/height_offset (and userStop, old_camera_ref): photo mode does move the game camera's distances; now restored. During photo mode at 23:30:21 the game left "free" (mode 2) for ~6 s and townsfolk/hero reappeared half drawn: cause unknown (a key reaching the game? DQ8MR Fixes reads interaction input itself). 0.3.4 re-hides characters every half second and re-disables hidden renderers in Camera.onPreCull right before the photo camera draws.
- Survey: the sword dragon is a placed monster: dq_main loop calls place_mons.CheckPlaceMonsterBattle then btl_cmn.ScoutEncount (also used after DebugBattle/Ds3RareMonsters.TakePending). 0.3.4 prefixes both to false while survey is on, except when dq_ctrl_ext.IsRunEventBattle() (story fights never blocked); log "a monster touch fight was skipped". John: touching 3DS-style roaming monsters with survey on makes them all vanish and respawn a second later (MR's spawner reacting to the refused fight); harmless.
- Survey cut depth for caves raised from cut+8 to cut+30 hero heights (Waterfall Cave L1 lower parts came out black). Stitches Dec 9: Farebury full town, field strip, cave L1/L2, Kalderasha's house; all stitched with Shift+F11.
- MoveTest.cs (F4, Shift+F4 back to start): hero = mloop.GetMainScene().GetControlChara() (CCharacter2 : ... : mgCModel); move with mgCModel.SetPosition(Vector3) plus unityCharacter transform; ground from move.UnityCheckHitVertical(COL_SELECT 1, UNITY_COL_FLAG 1, p + up*400, -20000, out CCPoly, out Vector3 cp, COLATR_CHARA_PASS 17), exactly as Ds3RareMonsters.Ground does. Logs position at 0.5/2/5 s ("stayed where we put him" or how far it moved) and enabled renderers within 2 cells, before and after.

## Map Haacks 0.8.0: the map button, fly-away, rename (2026-12-13, built, untested)
- Rename: MelonInfo name "Map Haacks", version 0.8.0, DLL MapHaacks.dll (build.sh -out). Namespace, UserData\DualScreenBridge folder and DualScreenBridge.* switch files unchanged (MapHaacks.slow also accepted). The app and viewer never check the mod's name, so no APK change was needed. Old DualScreenBridge.dll must be removed (both would bind port 47200).
- MapKey.cs: MelonPreferences category [MapHaacks]: MapKey "M", MapButton "Select" (Select/L3/R3/None), MapButtonHidesUi false, FlyAway true, FlySeconds 0.7, FlyHeightHeroHeights 60. BridgeMod.OnUpdate calls MapKey.Update (new override).
- Opening: the phone version's on-screen Map button: FieldGUIManager.TopToMap() sets TryOpenMap; dq_main then calls FieldGUIManager.OpenMap(mode, entrance) and guidmap.InitGuidMap -> GUIMap.Create, so the game picks town/dungeon/world itself. Allowed only when GameApi.PlayerFree, not in battle, map not already open and a FieldGUIManager exists. Closing with the button: GUIMap.CloseButton() on the real (not our copy's) GUIMap. Open/closed state from the existing AfterMapStart/AfterMapEnd hooks (BridgeMod.RealMapOpen).
- Fly-away: timeScale 0, our perspective camera at depth 30 (over the game view, under menus 30-36 and fadeCamera 36.1) copied from "a main", eased to straight down over the hero, yaw to 0 (north), fov to 20, then timeScale back and TopToMap; camera removed when RealMapOpen (or after 4 s: "the game did not open its map"). After the map closes and the player is free again (or 6 s), the camera starts at the top pose and swoops back to the game camera's current pose, timeScale 0 meanwhile.
- Select: Masterpiece Reborn's DefaultPad maps InputBindings.Action.HideShow (3) to SDL button 4 (Back/Select); Minimap (17) is D-pad right. Prefix on InputBindings.Read/ReadMasked/ReadRaw/Held/Down: action 3 answers false while Back is held and Select is the map button (unless MapButtonHidesUi).
- Pad (SDL through SdlController, Unity JoystickButton6/8/9 fallback) copied into the mod.
- Unknown until tested: whether TopToMap works on the PC build (the phone button panel may be inactive there); the log says "map key: opening the map" and then "in-game map opened", or "the game did not open its map".

## Map Haacks 0.8.1: fly-away redone (2026-12-13, built, untested)
- John on 0.8.0: Select opened the map almost at once (the flight was invisible: our camera at depth 30 was under whatever shows the game's picture), and closing looked "crazy" (we waited for the field to come back, then jumped to the sky and dropped). Wanted: rise, crossfade quickly into the map once the camera has settled, map matching the camera's view; the reverse on closing.
- Now: our camera is disabled and rendered by hand into a screen-sized RenderTexture, drawn by BridgeMod.OnGUI (new override, needs UnityEngine.IMGUIModule; build.sh also references ParticleSystemModule) over everything with an alpha. States: Rising (paused) -> Opening (game time running, TopToMap, top view held at alpha 1 while the game fades and builds its map) -> MapSettleSeconds (0.7) after AfterMapStart -> FadingIn (alpha 1->0 in 0.25 s) -> Open. Close by our button or the map's own CloseButton/OnClickPhysicalBackButton (Harmony prefix, skipped while we close it ourselves): FadingOut (top view alpha 0->1 over the map) -> CloseButton -> Closing (held until the map is gone and the player is free, max 6 s) -> Falling (paused) back to the game camera's current pose -> overlay removed. A close we did not catch (another path) shows the top view at once and falls from there.
- Framing: towns/dungeons (map number not 27) centre on the bounds of renderers within 200 hero heights (no sky/back/farthest/sea, nothing over 150 hero heights, no particles), sized to 1.1 x the area; field: centred on the hero, FlyHeightHeroHeights x hero height of ground. Top lens fov 20.

## Map Haacks 0.8.2 (2026-12-13, built, untested)
- 0.8.1 video + log: "opening the map" then "in-game map opened" 0.03 s later, three times: the flight never ran. GameApi.HeroTransform only looked for a field named unityCharacter; it is a property on CCharacter2, so StartTopView returned false and the map opened straight away (the game's own fades made it look smooth). Now property or field; a failed top view logs "map key: no fly-away (...)", a started one "map key: flying up (...)".

## Map Haacks 0.8.3: fly-away lands exactly on the map (2026-12-13, DLL only, built, untested)
- John's 0.8.2 video (Farebury, then the field): the flight now runs, but the top view never matched the map. Farebury's map is a painting from a tilted camera at its own angle, so north-up straight-down was the wrong direction and much smaller (the bounds also caught field slabs around the town); on the field the map came in 180 degrees turned (field map north is -Z, east -X) and zoomed far out; the crossfade waited for the flight, then the map, then 0.7 s. Also found: Masterpiece Reborn draws its map in OnGUI at depth -1100, above our overlay at -1000, so our crossfades were hidden; now -1200.
- FlyAway.cs (new): MapGeo works out what the map shows of the place from the game's own sums. Towns: guidmap TownMapInfo TownCamPos/TownCamRef/TownDebugFov (the painting's camera; in Unity space x negated, which is the game's mirrored projection undone), 640x510 menu units, hero spot as SetCursorTown. Field: 512x448 map units per 16000 game units (LiveMap constants). Dungeons: GetNowActiveDngBaseInfo + SetActiveHosei sums (as LiveMapTowns). Straight-down maps get their north and scale from the sums one metre east and north of the hero; a mirrored map gives no fly-away. Indoors (town Interior) gives no fly-away. Checked offline: our camera puts points on screen where the map does to 1e-13.
- MrMap: DQ8MR.Mods.Toolkit.MapUi through Features.Get<MapUi>(): ready = _map, _prepared, !_closing, _texture, _camera, view object and PlayerCursor; Drive sets _zoom/_center then ClampCenter(ViewSize()) and UpdateCamera (MR's TickMap keeps our values: zoom x exp(0), pan 0). Read turns MR's camera into a map-unit view anchored on the hero marker (town/dungeon: the marker's parent is in map units; world: GUIMapWorld.bigMapIcon). Statics _townZoom/_worldZoom (the player's zoom) are never written. Active() = Replace.On.
- The camera ends with a projection that shows exactly MR's picture area (top share of the screen, MR's hint bar below), built from the map view (CamPose.Meet: painted = art camera with an off-centre lens; straight down = above the hero, lens near 20 degrees, height follows the zoom).
- New flow: press -> TopToMap at once (game time runs, no pause) and the camera rises over FlySeconds towards our guess of the map's view; when MR's map is up we set it to the meeting zoom (towns/dungeons TownZoomIn 1.8 x its normal zoom; field the zoom showing FlyHeightHeroHeights of ground, never less than normal) and follow its real view; then MapZoomSeconds (0.6): the map pulls back to its normal zoom while the 3D view, still lined up, fades out. Close (Select/M/B): the map closes in on the hero from wherever the player left it while the 3D fades in, CloseButton, then the swoop down while the game closes its map (paused once the player is free, until the camera is home). Without MR's full-width map (option off) or with a view that does not fit the place: plain crossfade after MapSettleSeconds as before.
- Log lines: "flying up (town|field|dungeon)", "town map camera ... hero on the painting x,y (check x,y)" (the two must agree), "<kind> map north points x,z ...", "the map is up N s after the press (normal zoom, meeting at)", "map shows ... (our guess ...)", "the map takes over N s after the press, zooming out a -> b", "closing in from zoom a to b", "no fly-away (why)", "no full-width map to line up with; crossfading".
- New prefs in [MapHaacks]: MapZoomSeconds 0.6, TownZoomIn 1.8. FlyHeightHeroHeights now only sets the field meeting zoom.

## Map Haacks 0.8.4: the fade shows, closing finds the camera, flight climbs (2026-12-13, DLL only, built, untested)
- 0.8.3 Windows log + video (field twice, Farebury twice): the line-up numbers are right (town "hero on the painting" and its check agree to 0.1; MR's real view equals our guess in town; field meets at the 12x cap, MR showing +-149 map units where we guessed +-56/73). The map came up 0.37-0.46 s after the press and took over at 0.71 s. But no fade was ever seen: our picture showed during the flight, then one black frame, then MR's map at the meeting zoom for ~0.5 s, then the zoom-out. Cause: MelonLoader calls every mod's OnGUI from one component, and GUI.depth is per component, so another mod's GUI.depth (set later in the same OnGUI) replaced our -1200 and MR's map (-1100, its own component) drew over us. Fix: FlyOverlay, our own MonoBehaviour (DontDestroyOnLoad "MapHaacksOverlay"), draws the picture at GUI.depth -2000; BridgeMod.OnGUI no longer draws it.
- Closing: "no fly-away (no game camera)" every time: the game switches "a main" off while its map is open, so Camera.allCameras misses it. The camera found at the press is now kept (and Resources.FindObjectsOfTypeAll as a fallback). The video showed the uncaught-close path (camera back on, fall from the meeting pose): its first frame matched the map's 1.8x view of the south gate, a good sign for the line-up.
- Town flight went through the arena wall and gate (straight line from behind the hero to the painting's camera at 29,84,56). CamPose.Fly: height eases out fast (1-(1-t)^3), sideways travel starts at t 0.15, plus a lift of 10% of the sideways distance at mid-flight; lens and turn keep the plain ease. The fall runs the same path backwards.

## Map Haacks 0.8.5: no black between the 3D view and the map (2026-12-13, DLL only, built, untested)
- 0.8.4 video + log (Farebury x4, field x2): the fades now show and closing finds the camera ("closing in from zoom 1.00 to 1.80" etc.). But the 3D picture went black just before the map faded in, and the closing fade faded the map to black before the swoop. Cause: GUIMap.FieldOff (run when the map opens from the field, mapEntrance 1) switches the game's camera off and sets MAIN_DRAW_INFO bit 4, which stops the field being drawn, so our camera filmed nothing.
- Fix: Harmony prefix MapKey.HoldFieldOff skips the real map's FieldOff while Rising/Meeting/Blending/FadingIn (log "the game's field stays drawn until the map has taken over") and runs it (ReleaseField) when the map has taken over. Before the closing fade (Gathering/FadingOut) FieldBackOn runs the real map's FieldOn; the game runs FieldOn again itself on closing (same two calls, harmless twice).
- John's 0.8.4 notes: opening from other spots in Farebury shows mostly blue around the town (the town scene has nothing beyond its walls). His wish: once HD/survey maps exist, fill the outside of towns with the field around them. Idea for later: draw the field survey (MapCamera stitch) as a ground picture under the town during the flight, placed by where the town sits on the field map; or the parchment/field art as the backdrop. Needs the town-to-field placement (town entrance on the field vs town coordinates).

## Map Haacks 0.8.6: B closes like Select, a little slower (2026-12-13, DLL only, built, untested)
- 0.8.5 test (John: "MUCH better"; log 15:34): no black any more. Closing with B looked off: the log has "closing the map" with no "closing in from zoom" for those closes. MR's MapUi.Close (its B) sets _closing and turns its camera off before calling CloseButton, so our CloseButton prefix found MR not ready and popped the meeting view over a map that had already gone. Now a prefix on MapUi.Close starts our closing instead (MR still drawing) and plays MR's close sound (GUISound.PlaySystemSe 42) since its close does not run; our closing then calls the game's CloseButton as the Select close does.
- Feel (John: a little fast): FlySeconds 0.8 -> 1.1, MapZoomSeconds 0.6 -> 0.8. Hidden [MapHaacks] SettingsVersion (1) moves settings still at the old defaults to the new ones once; changed values are kept.
- Indoors the map opens without the flight (log "no fly-away (indoors)"), as planned. Cave (dungeon) still untested.
- Next agreed: an in-game way to switch the fly-away (and later other features) on/off, likely a Map Haacks page through Mod Haacks (Save Manager already registers a page there).
- John 2026-12-13, plan after 0.8.6: (1) cave check + Thor check, (2) Map Haacks options page in Mod Haacks, (3) chests on the game's own map (Phase 6), (4) polish: outside-of-town fill starts with a map-art fallback (parchment / painted map behind the town), survey photos later as a bigger project; town -> World view (A) transition: the town map zooms out while the World view fades in over it at the same pace as the open zoom; closing from the World view while in a town: slightly faster zoom back into the town map, fade to it, then the fly down, all one move. (5) README + first Nexus trial.
- John: the fly-away must also run on the Thor's top screen with the dual screen running (single-screen Android players, and dual-screen players who use the bottom screen for something else). Same DLL; test on the Thor after Windows is settled.

## Map Haacks 0.8.7: speed, distance-timed zoom, painted map behind the 3D (2026-12-13, DLL only, built, untested)
- 0.8.6 Windows (120 fps) + Thor logs: B closes run our closing; cave (Waterfall Cave, dungeon) works: north +Z, 1.375 x 1.245 map units per metre; our guess of the dungeon view was off (guess assumes 640-unit art) but MR's real view took over in time. Thor: flight, fades and bottom screen all fine (map up ~0.8-1.0 s after the press there). Windows takeover still at 0.71 s: John's FlySeconds was 0.7 (0.8.0's default), which the 0.8.6 update (only 0.8) missed. SettingsVersion 2 moves 0.7 or 0.8 to 1.1.
- John: field zoom still a little abrupt at 120 fps; asked for fps-aware timing. Timing is already by the clock; the field zoom is ~5x in 0.8 s vs ~1.8x in town. ZoomTime: MapZoomSeconds x clamp(0.55 + 0.65 x |ln ratio|, 0.6, 1.6): town 1.8x ~0.74 s, field 5x ~1.28 s.
- Painted map fill: while our camera is lined up with MR's map (Meeting once exact, Blending, Gathering), MR's _texture is blitted into our picture (top _height share of the screen) and our camera clears depth only, so empty sky/void (blue outside towns, black below cave floors) shows the painted map. One frame behind MR's zoom (it is MR's last frame).
- John's idea for later: use the fly-away's 3D town view (from the painting camera) as the bottom-screen live-map art, captured once per place, painted map behind, characters hidden; the current live map stays as the fallback.

## Map Haacks 0.8.8: painted ground under the scene, field zoom cap (2026-12-13, DLL only, built, untested)
- 0.8.7 test (John + video 16:39): fly speed now 1.1 s (takeover 1.11 s). Field still "funny": the field meeting zoom was MR's 12x cap, where the painted field art is a heavy blur, so the fade landed on a smear. Field meeting zoom now at most 2.5 x the normal zoom (~5.8). The 0.8.7 fill showed nowhere: the blue/black is mostly seen during the flight, and the fill only ran in the short lined-up moments (it stays for Meeting/Blending/Gathering).
- Painted ground: 4 frames after MR's map is up at the meeting zoom, MR's picture is copied (ReadPixels into an RGB24 Texture2D) and laid on a 24x24 grid mesh ("MapHaacksBackdrop", layer 0, Unlit/Transparent, both sides) on a level plane just under the hero's feet (dungeons 2 hero heights under): straight-down maps through MapGeo's north/scale, the town painting by casting each grid point's ray from the painting camera onto the plane (undoes its perspective; squares whose rays miss the plane are left out). Drawn after the scene's opaque geometry and only where nothing is in front, so it fills the void outside towns, below cave floors and beyond the field's draw distance for the whole flight. Rebuilt at the end of the closing zoom (map at the meeting zoom) for the fall; removed when the flight ends. Log: "painted ground laid (n of 576 squares, WxH picture, shader ...)".

## Map Haacks 0.8.9: whole-map painted ground, drawn under everything, a table, a parchment veil (2026-12-13, DLL only, built, untested)
- 0.8.8 test (John, video 17:01): the painted ground shows (Sprites/Default is the shader found), but only over the meeting view's area; on the field it flickered through the live ground (plane just under the hero's feet vs uneven terrain); in Waterfall Cave the parchment colours clash with the dark cave. John asked about a tabletop under the map, tinting the view toward the map, and loading the field around a town.
- Whole picture: ready frame 3 drives MR to a wide view for one frame (towns/dungeons min(normal, 0.75): the whole painting with margin; field: its normal zoom) under our picture; frame 4 photographs it (wideView) as the ground; frame 5 on back to the meeting zoom (Meeting waits for readyFrames >= 5). The ground is kept (hidden while the map is open) for the closing flight instead of being rebuilt at the meeting zoom; replaced at the next opening.
- No flicker: the ground (queue 999) and a table (queue 998, plain dark wood colour 0.22,0.15,0.09, 12x the ground's size) are drawn before everything and write no depth, so the whole scene covers them at any height; the plane now sits at the hero's height (exact for the town painting's projection). While the ground is up our camera clears to the table colour instead of the skybox. A real wood/table texture from the game can replace the plain colour later.
- MapTint (new pref, 0.3): a parchment-coloured veil over our picture that grows with the rise (full during meeting/zoom, shrinks on the fall), so dark places move toward the map's colours before the map fades in.
- Loading the field around a town: not practical (the town and the field are separate maps with their own data; the game streams field tiles only on the field map). The plan instead: field survey photos (MapCamera) laid as ground around towns, same mechanism as the painted ground.

## Survey plan addition: time of day (John 2026-12-13, for when the survey work starts)
- Every survey (field, towns, the land outside towns seen from the field, caves where light differs) must be taken at each time of day, so whatever the clock says when the map opens, the photos around the 3D view (and the World view from a town) match the scene's lighting.
- The game has four time bands (xmap: MORNING_TIME 6, NOON_TIME 9, EVENING_TIME 17, NIGHT_TIME 19, CHANGE_TIME 1 hour of change between bands; xmap.SetTimeBandTime/GetTimeBandTime; MapCamera's SurveyDaylight already sets the clock with dqCScene.SetTime and TimeStepEnable). So four survey sets per area: morning, noon, evening, night; during the one-hour change between bands, crossfade the two neighbouring sets by the clock.
- Build it into MapCamera's survey: a time-band setting (or "all four" running the survey once per band), the band in the survey folder and survey.txt, the stitcher keeping one stitch per band, and the mod picking the set for the current band (and blending during changes). Check interiors and caves: some may not change with the clock (then one set is enough); night may also turn on lamps and window lights.
- Order agreed: first clean up the map features and get a release out; surveys after.

## Map Haacks 0.8.10: sky left out from high up, parchment fog in caves (2026-12-13, DLL only, built, untested)
- 0.8.9 test (John, video 17:40): the whole-map ground and the table work; the veil works well in Farebury and on the field. Still: deep blue over the ground when looking down from high on the field and in Farebury = the sky dome (Map/Sky/* shaders; its lower half wraps the land and draws over our ground, which writes no depth). Caves still look off (dark walls against the parchment map).
- Sky: at each flight opening the renderers with a Map/Sky shader (or "sky" in the name) are listed; for our camera's render only they are switched off, and only while the painted ground is up and the top edge of our view points below the horizon (ViewportPointToRay at the top-left/centre/right, y < -0.02), so the sky is never seen disappearing. Switched back on straight after our render.
- Caves (dungeon maps): for our render only, Unity fog (the game's shaders use it; MapCamera had to switch it off) set to linear, paper colour (0.78,0.66,0.46), start/end from 4x/8x down to 0.6x/1.5x the camera-to-hero distance as the flight goes (TintProgress), restored after. The painted ground and table (Sprites/Default, no fog) stay sharp. Cave table colour = the same paper colour. New pref CaveFog (1; 0 = off).
- Watch for: a brief all-parchment frame seen on some field opens/closes in the 0.8.9 video (one frame at 4 fps sampling); cause not found yet.
- John (after 0.8.10): a small jump near the top of the flight up, never on the way down. Likely cause: the rise heads for our guess of the map's view, and when Masterpiece Reborn's map comes up (~0.4 s on PC, ~1 s on the Thor) the target switches to its real view, which on the field and in caves is far off the guess (field guess +-73 vs real +-307 map units because of the 2.5x zoom cap; cave guess assumes 640-unit art). The fall has a fixed start, so no jump. Planned fix for the next version: (1) remember each place's real view per map (zoom-normalised size, the picture's bounds in map units, the meeting zoom) in a small cache file in UserData, so from the second flight on the guess is exact; (2) until the real view is known, the rise holds below about half way, so a first-time correction happens early and gently instead of near the top.

## Map Haacks 0.8.11: sky gone while the painted map is down, stronger veil in caves (2026-12-13, DLL only, built, untested)
- 0.8.10 test (John, screenshots + video 18:02): the sky plate (blue with clouds) still showed in front of the painted map and table in Farebury and on the field; the cave fog did nothing (the game's shaders evidently ignore Unity's fog, or their fog variants are stripped).
- Sky: now left out of our render for as long as the painted map is down (no horizon test; John prefers the sky popping off to the map vanishing). Sky search widened: shader or name containing sky/cloud, "farthest", a parent named sky, names starting with "back"; the log lists the first 8 with their shaders ("n sky pieces left out while the painted map is down: ...").
- Caves: fog dropped; the parchment veil goes to max(MapTint, 0.65 x CaveFog) in dungeons.

## Map Haacks 0.9.0: places remembered, painted map ready from the press, no table in caves (2026-12-13, DLL only, built, untested)
- 0.8.11 test (John, log + video 18:27 + screenshot): log shows the sky pieces found: back0 (Map/Sky/SkyCloudsWishTintColor) and FarthestPlate (Map/Sky/SkyFarthestPlate); the sky still showed early in the flight (before the painted ground existed, ~0.4 s in) and popped off. Cave: veil better, but the table looks wrong there, and the captured picture's black margins showed as a black frame. John: things pop in during the rise; the first guess of the map's view jars (worst on the field/caves, and when the hero faces south and the camera has to turn); wants everything ready on arrival, so weak PCs don't show hesitation.
- PlaceMemory.cs: per place key (field / town<map> / dungeon<map>_<centre offset> per floor) it remembers, on disk in UserData/DualScreenBridge/flyaway.txt, the meeting view's size times the meeting zoom (KW, KH), the picture share G and the artwork bounds in map units (MrMap.BoundsMu). Guess() then does MR's own sums (zoom, field ground cap, centre clamped to the bounds), so from the second visit (even after a restart) the camera aims at the exact view from the press; no correction. First visit to a field/cave view: the rise holds at half way (max 3 s) until the real view is known.
- The painted-ground picture (now RGBA, with the black outside the artwork made see-through) is kept in memory per place for the session (last 8). On a later press in the same place it is laid before the first frame (field: while the hero is within the middle half of the remembered picture), so the ground and the sky's removal are there from frame one. A picture laid during a first flight fades in over 0.3 s (Sprites/Default colour alpha, table too); the sky is left out once the ground is fully in.
- Caves: no table; the clear colour is black (the cave's own dark), with the veil.
- Not possible: preparing before the first press in a place. The painted map comes from the game's map, which only exists while it is open (opening it hidden on arrival would lock input and hide the HUD).

## Map Haacks 0.9.1: painted maps saved to disk (opt-in), cleared on request (2026-12-13, DLL only, built, untested)
- 0.9.0 test (John, log 19:45): works and "looks really good after the first map open in each place"; second opens log "place known, painted map ready", guesses equal MR's views exactly in town, field and cave.
- SaveMapPictures (off by default; John wants it opt-in with a space warning, to live on the Map Haacks options page with a "this may use about X MB, enable?" confirmation): each painted-map picture is saved half size (Blit to a temporary RT, ReadPixels, raw RGBA), gzip-compressed on a worker thread, to UserData/DualScreenBridge/flyaway/<key>.map (header: magic PFHM, w, h, view C/HalfW/HalfH/G). Field pictures are keyed per 250-map-unit square (field_<x>_<y>); towns town<map>; caves dungeon<map>_<offset>.
- On arrival (twice a second while the hero can walk, MapGeo.PictureKeyNow) the place's file is read on a worker thread and turned into a texture on the main thread (PlaceMemory.Pump), so the painted map is ready before the first press after a restart; a press before that reads it at once (LoadNow).
- ClearSavedMaps: set true, and at the next start everything saved (pictures and flyaway.txt) is deleted and the setting turns itself off; the options page will get a button. Log: "saving painted maps is on (n MB saved so far)", "painted map for <key> ready from disk", "cleared the fly-away's saved data (n pictures, n MB)".
- Next (agreed): the Map Haacks options page in Mod Haacks (fly-away on/off, map button, speeds, MapTint, CaveFog, SaveMapPictures with the space warning, clear saved data), then chests on the game's map.

## Map Haacks 0.10.0: options page on the Mods screen (2026-12-13, DLL only, built, untested)
- 0.9.1 test (John, logs 20:11 and 20:15): saving works. First run saved town1, field_12_-2 and dungeon5_140_200 (4.0 MB for three places, about 1.3 MB each); after a restart all three logged "ready from disk" on arrival and the first press in each was already "place known, painted map ready". A new field square (field_11_-3) was captured and saved as expected. Pictures from disk are half size (1280x676); watch whether the painted ground looks softer than a fresh capture. A 6.8 s "present" stall at 20:17:38 was outside the mod (0 ms ours, menu open; same kind as Mod Haacks noted for screenshots/background).
- Noticed: when the player has left the map at a zoom at or above the meeting zoom (e.g. 12), the map takes over with no pull-back ("zooming out 12.00 -> 12.00"); only the fade shows. Fine for now.
- OptionsScreen.cs (toolkit ISubScreen, drawn like the Save Manager's screen with the toolkit's skin) registered with Mod Haacks (ModsMenu.Register, owner and label "Map Haacks"); without Mod Haacks it adds a "Map Haacks" row to the Misc menu instead. Rows: Fly-away, Map button (Select/L3/R3/None), Select also hides the UI, Flight speed (FlySeconds 1.5/1.3/1.1/0.9/0.7 = Slow..Fast), Map zoom speed (MapZoomSeconds 1.1/0.95/0.8/0.65/0.5), Map colour fade (MapTint 0/0.15/0.3/0.5), Cave fade (CaveFog 0/0.5/1), Save painted maps (switching on asks "This may use up to about 300 MB of space. Enable it?"; on also saves the pictures already held this session, PlaceMemory.SaveHeld), Clear saved maps (shows MB, asks, starts on No). A value set by hand in MelonPreferences.cfg shows as "Custom (x)". Every change is saved at once and logged ("options: <row> -> <value>"); it applies from the next press.
- Build: build.sh now publicizes Assembly-CSharp into out/ref (build-only, as the Save Manager does) so OptionsScreen can implement ISubScreen; adds UnityEngine.TextRenderingModule.
- Next (agreed): chests on the game's own map (Phase 6), then the polish list (town<->world transitions, painted-map fallback around towns, bottom-screen 3D town pictures), then README and the first Nexus trial.

## Map Haacks 0.10.1: full-size saved pictures, cave water left out (2026-12-13, DLL only, built, untested)
- John: always full size ("sharp, crisp, bold and beautiful"). PlaceMemory.Save now writes the picture at its captured size (about 4x the space of 0.9.1's half size, so roughly 4-6 MB per place; the options page's "up to about 300 MB" estimate may need raising once real numbers come in). A saved picture narrower than 3/4 of the screen (the old half-size ones) is deleted on load and marked missing, so the next press there captures and saves a full-size one.
- John: in the Waterfall Cave the waterfalls and pools around the walkable floors make shapes the map doesn't have. In dungeons only, FindWaters (at each flight opening) lists renderers whose shader, material, object or parent name has a water word (water, wtr, fall, taki, mizu, river, kawa, wave, splash, spray, foam, flow, mist, suimen, pool), plus non-particle renderers with render queue >= 2900 (see-through: in caves water, mist, light shafts). They are switched off for our render only once TintProgress >= 0.4 (behind the parchment veil), and back on straight after, so the game itself never loses them. Log: "n water pieces left out once the flight is under way: name (shader, queue) ...", and once per cave per session a census "cave <key> is drawn with: shader xN, ..." so other caves' water can be recognised from John's logs if the name rule misses it.

## Map Haacks 0.10.2: cave water by name only (2026-12-13, DLL only, built, untested)
- 0.10.1 test (John, log 20:59 + video 21:01): full-size pictures work (old half-size ones dropped and recaptured at 2560x1353; 6.5 MB for the old three + new). Options page registered with Mod Haacks. Cave: "87 water pieces" were hidden, i.e. the whole cave, hero, shadows and UI draw calls, because this game draws everything at render queues 3100-15000; the frames show only black and the painted ground from about 40% of the climb. The census shows the real water: shader Anim_d/d01_Waterfall_bf01_12__a1_n1 x6. The queue rule is removed; names only. Other cave shaders seen: FlagComb/* (walls, floors, characters), Custom/FireShader(2) and LightRingShader(2) (torches), Touch/* (UI, shadows), Unlit/Transparent x1.
- John wants only the waterfall walls at the entrance gone; if the 6 waterfall pieces include pools he wants kept, the next log's names will show which to spare.
- Next: chests on the game's own map (Phase 6).

## Map Haacks 0.10.3: cave water per material, plus a cave census (2026-12-13, DLL only, built, untested)
- 0.10.2 test (John, log 21:09 + screenshots at 10.18 s and 10.58 s): only "sibuki-m0" x6 (sibuki = splash, shader Anim_d/d01_Waterfall_bf01_12__a1_n1, q3005) were left out, i.e. only the spray. The waterfall walls, the blue water channels and a large dark angular area around them still show over the painted map in the climb; they are drawn with the cave's ordinary FlagComb shaders, so they are parts (materials/submeshes) of the cave's big models, not separate pieces.
- Now: water found per material by shader, material name and main texture name (+ sibuki, shibuki, suiro, numa, aqua); a piece with some water materials gets them swapped for an invisible Sprites/Default material (alpha 0) during our render only and restored right after; an all-water piece is switched off as before. Log: "water left out ...: n whole pieces, n pieces with water parts: material [texture] ...".
- Census, once per cave per session at the first press: every piece, biggest first (up to 120): parent/name, bounds size, y range relative to the hero's feet, and each material [texture|shader]. Purpose: name the waterfall walls, the channels and the dark ground in the Waterfall Cave from John's next log if the water words still miss them (then match by material/texture name, or by height below the walkways).

## Map Haacks 0.10.4: the game's water code (2026-12-13, DLL only, built, untested)
- 0.10.3 test (John, log 21:21 + screenshots, Waterfall Cave levels 1 and 2): water words caught 4 materials of the main cave piece (d01w06 WaterfallS, e01w01_04 WaterEdge, d01w01 Water, bf01_12 Waterfall) plus the sibuki pieces; still showing: blue sheen on the channel walls and a large dark angular see-through shape. Census of the main piece d01_01-m0 (about 30 materials) shows the rest of the water: d01w01 with shader Anim_d/d01_Reflection_* (texture d01w02; the water's reflection painted on the walls = the blue), d01w01 with FlagComb_a4_n1 (the water body = the dark shape, most likely), d00a01 with Anim_d/d01_Ripple2 and d01w11 with d01w11_Ripple. Level 2 (dungeon101) has the same set.
- Now also water: material or texture name matching area code + "w" + two digits (regex (^|[^a-z0-9])[a-z]\d\dw\d\d: d01w01, d01w06, d01w11, e01w01), and shaders containing Reflection or Ripple. Not touched: Custom/Trnsp_s1_vc1_n1 (d01_02), unknown purpose.
- Dropped idea: clipping everything below the water line with an oblique near plane; on level 2 monsters and torches sit below the splash level (-5.5 vs -4.2), so walkways would be cut.

## Map Haacks 0.10.5: cave floor cut (2026-12-13, DLL only, built, untested)
- 0.10.4 test (John, log 21:31 + screenshots): water code works: 7-10 water materials hidden per cave level, the dark water body is gone, level 2's pool is clean. Still showing: the blue-grey channel beds and lower walls at the Waterfall Cave entrance (level 1). They are the cave's ordinary stone materials (d01_0x, ZON/FlagComb shaders with vertex colour), so names cannot tell them from walkways. Options page seen in game ("options: opened (14.1 MB of saved maps)"), opened from Settings > Mods.
- Height separates them: walkway markers (torches, chests, monster shadows) go down to about -16 m from the hero on level 1, the channel beds and water to about -31 m. FindWaters now sets caveCutY = lowest marker (flame/torch/taimatu/ibox*/CharacterShadow bounds.min.y, and the hero's feet) - 2 m, and places a 4000 m black plane there (Unlit/Color, else Unlit/Texture, Legacy Diffuse, Mobile Unlit, Standard; queue 997, depth on), switched on only for our render in caves once TintProgress >= 0.4 and the painted ground is up. The painted ground (queue 999, at the hero's height) draws over it; cave geometry below the plane fails the depth test. Log: "cave floor cut n m below the hero's feet" and which shader.
- Also: shaders containing "trnsp" (Custom/Trnsp_s1_vc1_n1, d01_02, likely the pale streak along the channels) count as water.
- Limits: a walkway lower than every torch/chest/monster in the loaded cave would be cut too; on level 2 the water sits at -4 m and the lowest marker at -5.4 m, so the cut there is about -7.4 m.

## Map Haacks 0.10.6: painted-map pictures without the hero's arrow (2026-12-13, DLL only, built, untested)
- 0.10.5 test (John, log 21:48 + screenshots): "a win". Cave floor cut drawn with Legacy Shaders/Diffuse; 17.5-18.4 m below the hero on level 1, 7.8 m on level 2. Channel beds and lower walls gone; only a few thin dark lines remain (top edges of the channel walls). Cave work done.
- John: the hero's arrow was photographed into the painted-map picture and could show under the live view. Now the arrow (MrMap.Cursor's transform: its Renderers and NGUI UIWidgets) is hidden from the frame before the wide capture until the photo is read (readyFrames 2-4), restored right after and in EndFlight. Saved pictures get a new header magic "MFH2"; old "PFHM" files (with the arrow) are deleted on load and recaptured at the next press.
- Next: chests on the game's own map (Phase 6). Plan: read TreasureMarkers._markers as LiveMapChests does (position via TreasureMarkers.Where, opened state from the Unopened/Opened icons), convert to map units with the same town/field/dungeon sums, place on screen with the MapView read from MR's map every frame (C, HalfW, HalfH, picture share G), draw the style C chest picture (ChestArt.cs: solid closed, grey faded opened) in our own overlay above MR's map, following zoom and pan. Respect MR's own chest option on/off.
