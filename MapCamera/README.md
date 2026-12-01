# MapCamera

A small MelonLoader tool for Dragon Quest VIII (Masterpiece Reborn) on Windows that makes map pictures from your own copy of the game. It is a research tool for the DualScreenBridge live map, kept separate so it never touches the main mod.

John has the ideas, designs and tests; Claude writes the code.

| Key | What it does |
| --- | --- |
| F7 | Photo mode: the game holds still, the hero and townsfolk vanish, and you steer the overhead camera yourself (WASD/arrows move, mouse wheel or Z/X zoom, Q/E turn, N snaps to 45 degrees, R/F tilt, C ceiling cut with T/G to move it, V hides everything below the floor with Y/B to move it, J hides the sky, sea and far scenery, Backspace resets, H help, U hides the text). F9 saves exactly the framed view at full size; F7 leaves. |
| F8 | Saves the map art the game has loaded (town and dungeon maps, area map tiles) as PNG at full size, and lists every loaded texture with "map" or "navi" in its name, with its size, in the MelonLoader log. |
| F9 | Photographs everything loaded around you straight from above, with no perspective, as one big PNG, plus four angled views (from the south, west, north and east). |
| F10 | The same for the room you are in: everything above about head height and everything below your floor is left out, so each floor of a house gets its own pictures. |

Pictures go to `UserData/MapCamera/art` and `UserData/MapCamera/photos` in the game folder. Photos are filed in a folder per place and room (for example `Farebury`, `Farebury - m01i07`, `Farebury: Church`, `Field`). The game has no names for rooms, only file names like `m01i03`, so `UserData/MapCamera/names.txt` lets you name them (`m01i03 = Kalderasha's house`); the names are used from then on. The game pauses for a moment while a photo is taken; saving happens in the background and the log says when it is done.

Settings are in `UserData/MelonPreferences.cfg` under `[MapCamera]`, created on first run: the three keys, `Resolution` (long side of a photo, default 4096, up to 16384), `AntiAliasing`, `Angles` (the four angled views, on by default), `TiltDegrees` (how far they lean, default 35), `ArtScale` (F8 also saves map art this many times bigger, default 16), `HideCharacters`, `TransparentBackground`, `CutHeights1` (where F10 cuts, in hero heights above the hero's feet, default 1.35) `RadiusHeroHeights` (0 photographs everything loaded) and `FieldRadiusHeroHeights` (on the field, only this far around you, default 120, because farther land is a low-detail stand-in).

The pictures come from the game you own. Keep them for your own use; sharing them means sharing Square Enix's art.

Build: `./build.sh <DQ8MR_Data/Managed> <MelonLoader folder> [out]` (needs Mono's `mcs`).
