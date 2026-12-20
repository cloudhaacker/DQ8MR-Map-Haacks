# Map art experiments (parked, Dec 15 2026)

Quick Python + OpenCV tests for the future HD map pictures. These aren't part of the mod.
cloudhaacker has the ideas, design and testing; Claude wrote these scripts.

Run in order on a MapCamera capture (for example a Farebury overhead PNG):

    python3 paint.py capture.png        # looks A-E (orig.png, A_oil.png ... E_game_map.png, sheet.jpg, crops.jpg)
    python3 blend.py capture.png        # mixes F1-F3 (needs paint.py's output in the same folder)
    python3 parchment.py capture.png    # flat parchment mockup (needs F2_more_detail.png)
    python3 parchment3d.py capture.png  # 3D-lit parchment on a table (needs F2_more_detail.png)

- paint.py: A oil, B watercolour, C parchment (flat colours + ink), D soft, E game-map style.
- blend.py: make(detail, wash, ink): B's watercolour + C's ink edges + E's brightness/colour.
  cloudhaacker's pick: **F2** (detail 0.75, wash 0.25, ink 0.6); F1 is the runner-up.
- parchment.py: made-from-scratch paper (no game art): blotches, fibres, burnt edges, stains,
  flat-shaded folds, torn edge, folded corner; town faded in with misty edges and cloud wisps.
- parchment3d.py: the paper as a height map lit by a lamp (crease + soft shoulder per fold,
  bowed panels, small creases, curled edges, lifted corner), parallax, perspective tilt, table
  shadow that grows with lift. cloudhaacker liked the direction; this replaced the flat-shaded folds.

Images made from game captures aren't committed (no game art in the repo).
