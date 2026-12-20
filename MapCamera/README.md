# MapCamera

A small MelonLoader tool for Dragon Quest VIII (Masterpiece Reborn) on Windows that makes map pictures from your own copy of the game. It is a research tool for the DualScreenBridge live map, kept separate so it never touches the main mod.

cloudhaacker has the ideas, designs and tests; Claude writes the code.

| Key | What it does |
| --- | --- |
| F7 | Photo mode: the game holds still, the hero and townsfolk vanish, and you steer the overhead camera yourself (WASD/arrows move, mouse wheel or Z/X zoom, Q/E turn, N snaps to 45 degrees, R/F tilt, C ceiling cut with T/G to move it, V hides everything below the floor with Y/B to move it, J hides the sky, sea and far scenery, Backspace resets, H help, U hides the text). F9 saves exactly the framed view at full size; F7 leaves. |
| Controller in photo mode | Left stick moves, right stick turns and tilts, triggers zoom, L3 fast on/off, R3 snaps the turn. A takes the picture, B leaves, Y ceiling cut on/off (D-pad up/down moves it), X floor hide on/off (L1/R1 move it), Back resets, Start help, D-pad left hides the backdrop, D-pad right hides the text. Clicking both sticks together enters or leaves photo mode. |
| F6 | Survey on/off. Play normally and the ground around you is photographed straight down in square cells as you walk, keeping the best shot of each spot (the one taken standing in it, in daylight). Nothing happens in fights, cutscenes or menus. A small line at the top left counts the cells. While survey is on, the game's clock is held at midday (so every cell has the same light) and random fights are off; both come back when you turn survey off. |
| F11 | Stitches every surveyed cell of the place you are in into one map picture (north up), with a .txt saying where it sits in the world. Shift + F11 stitches every place surveyed so far, one after another. |
| F5 | Fly-away test for the future map button (no map yet): the camera lifts from where the game's camera is up over the hero until it looks straight down, north up, and F5 flies it back to the same spot and facing. The game holds still meanwhile. At the top, the mouse wheel or Z/X changes the height and O turns fog on or off. The log gives the slowest frame of each flight. |
| F4 | Move test (first step toward an automatic survey): moves the hero one survey cell the way the camera faces, onto the ground the game itself finds there, so hills and slopes are fine. Shift + F4 puts him back where the first move started. The log says where he landed, whether the game kept him there, and how many nearby objects are drawn. Don't save in a spot you could not have walked to. |
| F8 | Saves the map art the game has loaded (town and dungeon maps, area map tiles) as PNG at full size, and lists every loaded texture with "map" or "navi" in its name, with its size, in the MelonLoader log. |
| F9 | Photographs everything loaded around you straight from above, with no perspective, as one big PNG, plus four angled views (from the south, west, north and east). |
| F10 | The same for the room you are in: everything above about head height and everything below your floor is left out, so each floor of a house gets its own pictures. |

Pictures go to `UserData/MapCamera/art` and `UserData/MapCamera/photos` in the game folder. Photos are filed in a folder per place and room (for example `Farebury`, `Farebury - m01i07`, `Farebury: Church`, `Field`). The game has no names for rooms, only file names like `m01i03`, so `UserData/MapCamera/names.txt` lets you name them (`m01i03 = Kalderasha's house`); the names are used from then on. The game pauses for a moment while a photo is taken; saving happens in the background and the log says when it is done.

Survey cells go to `UserData/MapCamera/survey/<place>/cells`, with `survey.txt` listing the grid and every cell kept; stitched maps go beside them. Delete a cell's picture to have it taken again next time you walk there. Towns and the field are seen with their roofs and trees; rooms and dungeons are cut above the hero's head.

Settings are in `UserData/MelonPreferences.cfg` under `[MapCamera]`, created on first run: the three keys, `Resolution` (long side of a photo, default 4096, up to 16384), `AntiAliasing`, `Angles` (the four angled views, on by default), `TiltDegrees` (how far they lean, default 35), `ArtScale` (F8 also saves map art this many times bigger, default 16), `HideCharacters`, `TransparentBackground`, `CutHeights1` (where F10 cuts, in hero heights above the hero's feet, default 1.35) `RadiusHeroHeights` (0 photographs everything loaded) `FieldRadiusHeroHeights` (on the field, only this far around you, default 120, because farther land is a low-detail stand-in), `SurveyKey` and `StitchKey`, `SurveyCellHeroHeights` (cell size, default 30), `SurveyPixelsPerUnit` (cell detail, default 12), `SurveyDaylight` and `SurveyNoFights` (both on) and `StitchMaxSide` (longest side of a stitched map, default 8192, up to 16384), `FlyTestKey`, `FlyHeightHeroHeights` (default 150), `FlySeconds` (default 1.5) and `FlyNorthUp`.

The pictures come from the game you own. Keep them for your own use; sharing them means sharing Square Enix's art.

Build: `./build.sh <DQ8MR_Data/Managed> <MelonLoader folder> [out]` (needs Mono's `mcs`).
