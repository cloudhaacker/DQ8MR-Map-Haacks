# Map Haacks for Dragon Quest VIII

**A map that flies. Chests on the map, towns in place on the field, and second-screen maps for Dragon Quest VIII (Masterpiece Reborn).** Part of the Haacks suite of mods. Get Haacked!

**How it's made:** cloudhaacker has the ideas, does the design and tests every release on Windows and on an Ayn Thor. Claude, Anthropic's AI, writes the code.

## What it does

- **Fly-away map.** Press **Select** on a controller (or **N** on the keyboard) and the camera flies up out of the world into the map; press it again and it flies back down to your hero. Works on the field, in towns and in dungeons.
- **Town and World views that belong together.** Switching between a town's map and the World view zooms smoothly between them, centred on the town.
- **Towns in place on the field.** On the field fly-up, towns Map Haacks has placed are shown as a real overhead photo of the town, cut neatly along its walls. The photo is taken from your own game the first time you open the map in that town. (Placed so far: Farebury. More towns are added as testing reaches them.)
- **Chests.** Chests on the full map (all, unopened only, or off), and chest pictures on Masterpiece Reborn's minimap.
- **Second screen.** The live map on the bottom screen of a dual-screen handheld through DroidDeck DS, or in a window on Windows (`viewer/`).
- **Options in game.** Every setting is on the Map Haacks page of the Mods menu (with Mod Haacks) or the Misc menu.

No game art is shipped. Every picture the mod shows comes from your own copy of the game.

## Needs

- Dragon Quest VIII on PC with **Masterpiece Reborn** installed.
- **MelonLoader 0.5.7**, the version Masterpiece Reborn runs on.
- Optional: **Mod Haacks** for the in-game Mods menu, and DroidDeck DS for the second screen on a handheld.

## Install

1. Download `MapHaacks-X.Y.Z.zip`.
2. Put `MapHaacks.dll` in the game's `Mods` folder (next to `DQ8MR.exe`). Updating? Just replace the old file; the name never changes.
3. Start the game. The MelonLoader log says `Map Haacks vX.Y.Z` when it has loaded.

To remove it, delete `Mods/MapHaacks.dll`. Its saved pictures and settings live in `UserData/DualScreenBridge` and `UserData/MelonPreferences.cfg` (section `MapHaacks`); delete them too for a clean removal.

## Good to know

- **Each area is mapped the first time you open the map there.** In a town or a cave your hero takes out his map and it draws itself (about 3 seconds). On the first continent's field he maps the whole land from your own game (about 20 seconds). It happens once per area; the map button or Esc skips it.
- **Save painted maps** (on by default) keeps each place's map picture on disk so the fly-away is smooth from the very first press, even after a restart. It can use up to a few hundred MB over a whole playthrough; **Clear saved maps** deletes them.
- **Town photos** can be switched off on the options page; the field map is then the game's own.
- Masterpiece Reborn's options (minimap, chest markers, its full-width map) still decide what the game itself shows; Map Haacks works alongside them.

## Reporting a problem

Switch on **Debug log** on the Map Haacks options page, do the thing that goes wrong, then send `MelonLoader/Latest.log` (and a screenshot or short video if you can). With Debug log on, the mod also writes test pictures for each town to `UserData/DualScreenBridge/towns`. Switch it off again afterwards.

## What's in this repo

- `DualScreenBridge/`: the mod itself (the folder keeps its old name; the mod is Map Haacks).
- `viewer/`: the Windows second-screen viewer.
- `MapCamera/`: a developer tool for lining up new towns and taking map pictures. Not part of the release.
- `tools/`: experiments for later map styles.
- `HANDOFF.md`: the running development notes, version by version.

## License

MIT, see [LICENSE](LICENSE). This covers the code in this repo only. Dragon Quest VIII and its art belong to Square Enix; nothing from the game is included here.
