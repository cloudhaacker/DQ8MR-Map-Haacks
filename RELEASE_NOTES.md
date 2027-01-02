# Map Haacks release notes

Map Haacks is made by cloudhaacker, who has the ideas, does the design and tests every release, and Claude (Anthropic's AI), who writes the code.

## 0.37.0 (test build)

- Towns and caves always open with their whole map in view, painted or live.
- Hero's map on the field: his page shows the whole world; the map opens on it and then goes to where you are by itself.
- Closing the hero's map: whatever you zoomed or moved to, the map goes back to the whole view first, then he puts it away.
- His hands stay at the sides of the map.
- New emblems: a wing for the item shop, a trident on the church.
- The fence of the second town goes on behind the big house and can be seen from outside.

## 0.36.0 (test build)

- The hero keeps his lighting and his shadow while he looks at his map and during the fly-up.
- The page in his hands shows the whole map, and turns into it without a jump.
- The live map always opens the same way: a town just like its painted map, the field as a view of the country around you. R3 / C goes back to it.
- The land by the second town: the ground outside its fence blends in, and the big house has a back.
- No more pink patches low in the sky.

## 0.35.0 (test build)

- New option "Map opens with": Standard (it simply opens), Hero's map (over the hero's shoulder, at the map in his hands, and into it) or Fly-up. Each closes the same way.
- Shops and chests on the live map have a white outline, and the shops are a little bigger.
- The land by the second town: no more gaps along its fence, and a proper cliff where its land ended in the air over the river.

## 0.34.0 (test build)

- Shops, inns, churches, bars and wells stand on the live map now, by their doors, in every town you have been to. They fade away when you zoom far out. Options > Chests and shops switches them off.
- The gap in the land left of the second town is closed.

## 0.33.0 (test build)

- Chests on the live map are about twice as big from far and a little smaller close up. Their size is an option in the settings file (LiveMapChestSize).
- The land trial: the ground left of the town after Farebury no longer flickers, and the land laid under it no longer stands above its hollows.

## 0.32.0 (test build)

- Chests on the live map are bigger and stay on their spot when you turn or tip the view.
- Chests show only on continents you have been to, on the live map and the painted one.
- The land trial: the real land stands round the towns while you walk about in them too.
- The live map zooms in closer.
- If you open the live map while the land is still loading, the hero draws his map meanwhile (a few seconds at most, the map key skips it), and a line says how much is there.

## 0.31.0 (test build)

- Chests on the live map: a small chest floats over each one, grey and open once you have opened it. From a town you also see those out on the land, and the other way round for towns you have visited. The chest option (off, unopened only, all) applies here too.

## 0.30.0 (test build)

- Caves: the hero no longer vanishes while he maps a cave for the first time.
- The land trial: from one town's live map you now see the real other towns you have visited, not small models of them.
- The land trial: loading after a restart is quicker, starts with what is nearest, and goes on while the live map is open.
- The live map no longer stops for a few seconds in those towns when the time of day has changed.

## 0.29.0 (test build)

- The land trial: the town after Farebury gets the same treatment, in its own live map and on the field's. Both towns can stand on the field at once.
- After a restart, only towns you have visited come back on the field's live map.

## 0.28.0 (test build)

- The land trial: the land and the town load by themselves after a restart, once you have been on the field with this version and all of it was kept.

## 0.27.0 (test build)

- The live map's camera: free up close, and looking more from above the further out you zoom. Your own angle comes back when you zoom in. It can't wander off over the sea any more.

## 0.26.0 (test build)

- The live map opens at a set height the first time and after that at the height you left it, on the field and in towns separately, even after a restart. R3 or C goes back to the set height.
- The live map zooms out to the whole continent from Farebury too (with Map Haacks Camera installed).
- The land trial: Farebury's north bridge is in its place, and the paths reach both bridges.

## 0.25.0 (test build)

- Trial, only with Map Haacks Camera installed: after a visit, the real Farebury stands on the field's live map instead of its picture, and the real land shows all over the continent. Ctrl+F1 on the field switches it off and on.
- The tops of Farebury's gates are no longer doubled.

## 0.24.1 (test build)

- The land trial: Farebury's gates should no longer flicker, each has one straight bridge, and the castle's purple fog shows from town too.

## 0.24.0 (test build)

- The land trial: Farebury's gates close up into whole towers, the painted gaps of the field are filled round the town too, and the dark grass by the gates matches the field.

## 0.23.4 (test build)

- Farebury's outer walls and gates should no longer jump up and down, and they reach the top of the town's own wall.

## 0.23.3 (test build)

- The land trial: the land and gates should no longer be black and grey, and the real sea and far mountains come along. It now starts with all the land.

## 0.23.2 (test build)

- The next two towns' places on the field are known, for the land trial.
- For testing, with Map Haacks Camera installed: P in the live map takes a round of pictures by itself (UserData/DualScreenBridge/tour).

## 0.23.1 (test build)

- The land trial, put right: Farebury's outer walls and gates now stand in their exact place, without the field's copies of the houses, and the land round the town is complete. Both take the town's light of the hour.

## 0.23.0 (test build)

- Trial, only with Map Haacks Camera installed: the real outer walls and land round Farebury in the town's fly-up, taken from the field. Walk about outside first, then go in. Ctrl+F1 in town switches between the outer walls, all the land, and off.

## 0.22.1 (test build)

- Farebury's picture on the field map should no longer look see-through or have a light square in it.
- For testing, with Map Haacks Camera installed: walking in and out of towns is recorded again, for lining up new towns.

## 0.22.0 (test build)

- Live land: look round freely. Right stick, Q/E and R/F, or the mouse with its right button held; R3 or C goes back to the first view. In a town the camera stays round the town.
- The sky is now all round in every flight and map scene, except in caves.
- The land round Farebury should no longer climb over the walls by the front gate.
- Trees should stay when you zoom out.
- The town map should no longer flash in the corner when you go back from the world map.
- Chests on the full map are about a third smaller.
- Towns seen from the field match the time of day. Each time's photo is taken the first time you open the map in the town at that time.

## 0.21.0 (test build)

- New: each area is mapped the first time you open the map there. In a town or a cave the hero takes out his map, it draws itself, and the camera flies up from it, about 3 seconds, once per town and once per cave. On the field (first continent) he makes the field picture, about 20 seconds, once; it no longer has to be started from the options. The map button or Esc skips it.
- Chests on the full map grow and shrink with the zoom, as big as the town's shop icons. Minimap chests follow the minimap's zoom too, within limits.
- Painted maps are now kept on disk by default (new installations; your own setting stays).
- Farebury's place on the field map is cloudhaacker's final one.

## 0.20.0 (test build)

- New: "Map shows: Painted map / Live land" on the options page. With Live land the camera stays up over the real land instead of opening the painted map: move with the left stick or WASD, zoom with the triggers or the wheel, the map button closes it. On the field and in towns; no icons yet, and caves still open the painted map.
- The land round Farebury now shows the whole time you are in town, out to the horizon, so it is there when the camera looks over the walls. It follows the light of the hour. It can be switched off (Land round towns).
- The options page is split up: a short front page, and four small pages behind it.
- The hero's hands on the map are set by cloudhaacker's own eye.

## 0.19.0 (test build)

- New: the land round a town in the town's own fly-away. The field picture your game made now lies round Farebury, following the height of the land and the light of the hour, where there used to be only the painted map. It needs a field picture made with 0.18.4 or later.
- The map lies a little higher in the hero's hands and his hands are slightly further apart, so his thumbs should no longer come through it.
- For testing, with Map Haacks Camera installed: Ctrl+F2 shows the hero holding his map, seen from just above with his hands and the ground in view. Keys there move the map and his hands; the result is kept.

## 0.18.5 (test build)

- The castle's purple clouds are now a bank of fog in three soft layers that hides most of the castle in the fly-away, instead of flat streaks. The field picture doesn't have to be made again.

## 0.18.4 (test build)

- The filled spots now follow the land: the heights were measured correctly before, but thrown away by a wrong check, and the mountains were higher than the scale. Make the field picture again to get this.
- The castle's purple clouds can be seen from above in the fly-away, drifting in layers, instead of thin purple lines.
- Fixed: a black shape on the north-west coast where a corner of land is covered with sea.
- Fixed: the hero's boots vanished in the map scene.

## 0.18.3 (test build)

- The hero now lifts both hands to the map in the map scene.
- The height of the land is measured a new way, so the filled spots should finally follow the ground round them. Make the field picture again to get this.
- Filled-in rock takes the tone of the real mountains next to it, so it no longer stands out pale.

## 0.18.2 (test build)

- The map scene's camera now goes up behind the hero's head and over it, looks down from just above him, and zooms to the map in his hands. It no longer goes through his head.
- The minimap and its chests are hidden during the scene, and the sky should no longer turn black on the way out.
- Fixed: the filled spots never got their heights, so they still lay flat. Make the field picture again to get this.
- Fixed: four pieces of real land in the south-east were switched off during the fly-away.

## 0.18.1 (test build)

- The map scene again, step by step: the camera glides up into the hero's head whichever way he is facing, looks out of his eyes for a moment, looks down as the map comes up into his hands, and everything round the map fades to white. Leaving goes the same way back.
- Fixed: the camera could swing to the wrong side, so the hero seemed to turn first.

## 0.18.0 (test build)

- Making the field picture no longer asks you to open the map first.
- The scene is now seen through the hero's eyes: he takes out his map, the camera looks down at it in his hands, and you stay there until it is done. At the end the squares turn from the painted map into the real land, and the camera pulls back out. The map button or Esc leaves early; the painting then finishes while you play.
- The field fly-away shows real 3D land over the whole continent. It is loaded a piece at a time while you walk. This needs Masterpiece Reborn's view distance on Far; `RealLand` in MelonPreferences.cfg turns it off.
- The filled-in spots no longer lie flat: they follow the height of the land around them, so the gaps in the north-east mountains and north of the big red tree should look like ground instead of holes. Make the field picture again to get this.

## 0.17.0 (test build)

- Making the field picture is now a small scene: the camera moves in on the hero and a map is drawn square by square while your game photographs its land, so the change of light and the land popping in can't be seen.
- Test, only with MapCamera's F5 view: L loads the whole continent as real 3D land instead of the flat picture.

## 0.16.2 (test build)

- The sand at the beaches now lies under the water, not on top of it. The field picture doesn't have to be made again.
- The land near the hero and the rest of the field match more closely in brightness.

## 0.16.1 (test build)

- The field picture now has the shallow water at beaches: sand that goes on under the sea. Make the field picture again on the options page to get it.
- Land near the hero no longer looks darker than the rest of the field from high up.

## 0.16.0 (test build)

- **Field picture** on the options page: your own game photographs its whole land and fills in the bare spots, so the fly-away on the field shows the full land. It takes under a minute, is made once and is kept on your computer. Nothing from the game is in the download. First continent only for now.

## 0.15.4 (test build)

- The fly-away map on the field can show the whole land, also where the game hasn't loaded it, with its bare spots filled in, if the fill pictures are installed. They aren't part of the download yet.

## 0.14.2

- Chest pictures on the minimap now stay one size on screen when you zoom the minimap in or out, the same as the town icons. **Minimap chest size** in the options still sets how big they are.

## 0.14.1

- Fixed: after a battle, Map Haacks' chest pictures could fill the whole screen. Masterpiece Reborn rebuilds its minimap after a fight, and Map Haacks lost track of the minimap's edges, so every chest on the field map was drawn at once. Now it finds the edges again, and if it ever can't, the game's own markers show instead.

## 0.14.0: first public test

The first build for testers. Please report what you see (switch on **Debug log** first, see the README).

**What's in it**
- Fly-away map on Select / N: the camera flies up into the map and back down, on the field, in towns and in dungeons.
- Town map and World view zoom into each other, centred on the town.
- Farebury shown as an overhead photo in place on the field during the fly-up, cut along its walls (gates and stairs included, bridges and the countryside around it left out). The photo is taken from your own game the first time you open the map in Farebury.
- Chests on the full map (all / unopened / off) and chest pictures on Masterpiece Reborn's minimap.
- Second-screen map for DroidDeck DS and the Windows viewer.
- Options page: fly-away, map button, speeds, map colour fade, cave fade, chests, minimap chests, **Town photos**, **Debug log**, save/clear painted maps.

**New in this build**
- The log stays quiet unless **Debug log** is on (it used to write performance traces and long diagnostic lists for every map).
- **Town photos** can be switched off.
- Town photos from earlier test builds are deleted automatically; each town is photographed again once.
- The town-lining-up keys only work with the developer tool installed, so they can't be pressed by accident.

**Known**
- A short pause (about half a second) the first time you open the map in each town, while it's photographed.
- Only Farebury has a place on the field so far; other towns show the game's normal field map until they're added.
- A little of the wall around Farebury's upper fountain plaza is trimmed off the photo.
