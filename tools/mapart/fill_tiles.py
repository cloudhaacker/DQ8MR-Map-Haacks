#!/usr/bin/env python3
"""Cut fill.py's filled map and its --patches picture into tiles Map Haacks can lay on the 3D field (UserData/DualScreenBridge/fieldfill).

cloudhaacker has the ideas, design and testing; Claude wrote this script. The tiles are made from game captures: personal use,
never committed.

usage: fill_tiles.py filled.png patches.png out_dir --left X --top Z --ppu P [--height 20]
  --left, --top, --ppu   from the .txt beside the stitch (world x = left - px / ppu, world z = top + py / ppu)
Two layers: "under" is the whole filled land, shown just above the sea where the game has no land loaded (it only loads blocks
near the hero); "patch" is only the painted spots, shown just above the flat base ground where it is loaded.
  --height               the flat base ground's height on the field
"""
import argparse, os
import numpy as np, cv2

TILE, PAD = 512, 8     # tile size with its border; the border repeats the neighbour's pixels so no seams show


def cut(path, layer, a, lines):
    s = cv2.imread(path, cv2.IMREAD_UNCHANGED)
    # colour spread outward under the see-through part, so soft edges don't turn dark
    rgb, al = s[:, :, :3].copy(), s[:, :, 3]
    known = (al > 0).astype(np.uint8)
    for _ in range(12):
        k = cv2.blur(known.astype(np.float32), (3, 3))
        c = cv2.blur(np.where(known[:, :, None] > 0, rgb, 0).astype(np.float32), (3, 3))
        new = (known == 0) & (k > 0)
        rgb[new] = np.clip(c[new] / k[new][:, None], 0, 255).astype(np.uint8)
        known[new] = 1
    s = np.dstack([rgb, al])
    H, W = al.shape
    step = TILE - 2 * PAD
    s = cv2.copyMakeBorder(s, PAD, TILE + PAD, PAD, TILE + PAD, cv2.BORDER_CONSTANT, value=(0, 0, 0, 0))
    n = 0
    for y in range(0, H, step):
        for x in range(0, W, step):
            t = s[y:y + TILE, x:x + TILE]
            if t[PAD:-PAD, PAD:-PAD, 3].max() == 0: continue
            solid = t[:, :, 3].min() == 255
            name = "%s_%d_%d.%s" % (layer, x // step, y // step, "jpg" if solid else "png")
            if solid: cv2.imwrite(os.path.join(a.out, name), t[:, :, :3], [cv2.IMWRITE_JPEG_QUALITY, 92])
            else: cv2.imwrite(os.path.join(a.out, name), t)
            n += 1
            lines.append(layer + " %s %.4f %.4f %.4f %.4f" % (name, a.left - x / a.ppu, a.top + y / a.ppu,
                                                         a.left - (x + step) / a.ppu, a.top + (y + step) / a.ppu))
    print(layer, n, "tiles")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("filled"); ap.add_argument("patches"); ap.add_argument("out")
    ap.add_argument("--left", type=float, required=True); ap.add_argument("--top", type=float, required=True)
    ap.add_argument("--ppu", type=float, required=True); ap.add_argument("--height", type=float, default=20.0)
    a = ap.parse_args()
    os.makedirs(a.out, exist_ok=True)
    lines = ["# Map Haacks field fill: file, world x and z of the picture's left/top edge and right/bottom edge (without the border)",
             "height %g" % a.height, "border %d %d" % (PAD, TILE)]
    cut(a.filled, "under", a, lines)
    cut(a.patches, "patch", a, lines)
    # where there is land, coarse (4 units a pixel): the mod switches off flat ground pieces that stick out over the sea
    al = cv2.imread(a.filled, cv2.IMREAD_UNCHANGED)[:, :, 3]
    w, h = round(al.shape[1] / a.ppu / 4), round(al.shape[0] / a.ppu / 4)
    cv2.imwrite(os.path.join(a.out, "land.png"), cv2.resize(al, (w, h), interpolation=cv2.INTER_AREA))
    lines.append("land land.png %.4f %.4f 4" % (a.left, a.top))
    open(os.path.join(a.out, "fieldfill.txt"), "w").write("\r\n".join(lines) + "\r\n")


if __name__ == "__main__":
    main()
