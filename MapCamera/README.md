# MapCamera

A small MelonLoader tool for Dragon Quest VIII (Masterpiece Reborn) on Windows that makes map pictures from your own copy of the game. It is a research tool for the DualScreenBridge live map, kept separate so it never touches the main mod.

John has the ideas, designs and tests; Claude writes the code.

| Key | What it does |
| --- | --- |
| F8 | Saves the map art the game has loaded (town and dungeon maps, area map tiles) as PNG at full size, and lists every loaded texture with "map" or "navi" in its name, with its size, in the MelonLoader log. |
| F9 | Photographs everything loaded around you straight from above, with no perspective, as one big PNG. |
| F10 | The same, with everything above about head height cut away, for rooms with a ceiling. |

Pictures go to `UserData/MapCamera/art` and `UserData/MapCamera/photos` in the game folder. The game pauses for a moment while a photo is taken; saving happens in the background and the log says when it is done.

Settings are in `UserData/MelonPreferences.cfg` under `[MapCamera]`, created on first run: the three keys, `Resolution` (long side of a photo, default 4096, up to 16384), `AntiAliasing`, `HideCharacters`, `TransparentBackground`, `CutHeights` (where F10 cuts, in hero heights above the hero's feet) and `RadiusHeroHeights` (0 photographs everything loaded).

The pictures come from the game you own. Keep them for your own use; sharing them means sharing Square Enix's art.

Build: `./build.sh <DQ8MR_Data/Managed> <MelonLoader folder> [out]` (needs Mono's `mcs`).
