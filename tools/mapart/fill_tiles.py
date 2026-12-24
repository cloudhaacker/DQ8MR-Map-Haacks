#!/usr/bin/env python3
"""Cut fill.py's --patches picture into tiles Map Haacks can lay on the 3D field (UserData/DualScreenBridge/fieldfill).

cloudhaacker has the ideas, design and testing; Claude wrote this script. The tiles are made from game captures: personal use,
never committed.

usage: fill_tiles.py patches.png out_dir --left X --top Z --ppu P [--height 20]
  --left, --top, --ppu   from the .txt beside the stitch (world x = left - px / ppu, world z = top + py / ppu)
  --height               the flat base ground's height on the field
"""
import argparse, os
import numpy as np, cv2

TILE, PAD = 512, 8     # tile size with its border; the border repeats the neighbour's pixels so no seams show


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("patches"); ap.add_argument("out")
    ap.add_argument("--left", type=float, required=True); ap.add_argument("--top", type=float, required=True)
    ap.add_argument("--ppu", type=float, required=True); ap.add_argument("--height", type=float, default=20.0)
    a = ap.parse_args()
    s = cv2.imread(a.patches, cv2.IMREAD_UNCHANGED)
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
    os.makedirs(a.out, exist_ok=True)
    lines = ["# Map Haacks field fill: file, world x and z of the picture's left/top edge and right/bottom edge (without the border)",
             "height %g" % a.height, "border %d %d" % (PAD, TILE)]
    for y in range(0, H, step):
        for x in range(0, W, step):
            t = s[y:y + TILE, x:x + TILE]
            if t[PAD:-PAD, PAD:-PAD, 3].max() == 0: continue
            name = "fill_%d_%d.png" % (x // step, y // step)
            cv2.imwrite(os.path.join(a.out, name), t)
            lines.append("tile %s %.4f %.4f %.4f %.4f" % (name, a.left - x / a.ppu, a.top + y / a.ppu,
                                                         a.left - (x + step) / a.ppu, a.top + (y + step) / a.ppu))
    open(os.path.join(a.out, "fieldfill.txt"), "w").write("\r\n".join(lines) + "\r\n")
    print(len(lines) - 3, "tiles")


if __name__ == "__main__":
    main()
