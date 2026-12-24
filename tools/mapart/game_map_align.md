# Lining up the game's field map with the survey stitch (2026-12-23)

The field map is 6 x 7 NGUI atlases map_a0Atlas .. map_f6Atlas (rows a-f top to bottom, columns 0-6), each one sprite of
1024x1024 shown in game at 768x672 (World_Map/big_wmap/change_panel/map_all/Sprite (a00) ...; tile step 768 x 672).
Assembled at 1024x1024 per tile (7168x6144) the scale is the same in x and z.

Fit (land-mask template match, CCOEFF 0.57, checked by eye: coast, ridges and desert line up):
on the square assembly, game px = 0.5579 * stitch px + (3246.2, -193.0), where stitch px is in the Field stitch
8192x6226 turned 180 degrees (MapCamera 0.6.1 default orientation; the 0.6.0 north-up stitch flipped both ways).
That is about 1.344 game-map px per world unit (stitch: 2.409 px per unit).

Field_game_map_layer.jpg (4096x3113) = the game map warped into the turned stitch's frame; the fill marker page loads it
as a see-through layer.

**Corrected 2026-12-24:** this fit is about 5% too big and drifts toward the edges. The game's own formula matches the coast almost exactly:
px = 3712 - 1.28 * world x, py = 2688 + 1.28 * world z on the 1024-per-tile assembly. Use that.
