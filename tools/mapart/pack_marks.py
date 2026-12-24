#!/usr/bin/env python3
"""Pack cloudhaacker's marks picture (labels only, his own paint, no game art) into the small file built into MapHaacks.dll.
usage: pack_marks.py marks/field_marks.png ../../DualScreenBridge/field_marks.bin
gzip of: width, height (int32), then one byte per pixel: 0 nothing, 1 grass, 2 beach, 3 water, 4 rock. Written by Claude."""
import sys, gzip, struct
import numpy as np
from PIL import Image
m = np.array(Image.open(sys.argv[1]).convert("RGBA")).astype(int)
out = np.zeros(m.shape[:2], np.uint8)
for i, c in enumerate([(60, 180, 75), (240, 196, 25), (47, 127, 255), (170, 170, 170)], 1):
    out[(abs(m[:, :, :3] - np.array(c)) < 20).all(axis=2) & (m[:, :, 3] > 127)] = i
with open(sys.argv[2], "wb") as raw, gzip.GzipFile("", "wb", 9, raw, 0) as f:
    f.write(struct.pack("<ii", out.shape[1], out.shape[0]) + out.tobytes())
print(out.shape, [int((out == i).sum()) for i in range(5)])
