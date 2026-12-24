#!/usr/bin/env python3
"""Fill the marked spots of a stitched survey map with real ground taken from the same map.

cloudhaacker paints the spots on the fill marker page (tools/fillmarker): grass / land, coast / beach, water, rock / cliff.
This tool replaces each painted spot with ground of that kind, made from small patches of the real survey photos
(grass, forest, sand, rock, sea), and puts trees where the game's own painted map has trees (from the game map layer).
Edges are blended so nothing looks pasted on. Written by Claude for cloudhaacker's Map Haacks.

Give it the "_land" stitch (MapCamera 0.6.3+, sea see-through) and the sea stays see-through: spots marked water are cut
out instead of painted, and land painted out over the sea gets a clean soft edge.

usage: fill.py stitch.png marks.png game_layer.jpg out.png [--seed N] [--patches patches.png]
  --patches       also save ONLY the painted spots, see-through everywhere else (to lay under the models in the 3D field)
  stitch.png      the turned Field stitch (MapCamera 0.6.1+), e.g. 8192x6226
  marks.png       the fill marker page's saved marks (any size; scaled to the stitch)
  game_layer.jpg  the game map lined up with the stitch (Field_game_map_layer.jpg), any size
"""
import sys, argparse
import numpy as np
import cv2
from PIL import Image

Image.MAX_IMAGE_PIXELS = None

LABELS = {  # marks colour (RGB) -> material
    (60, 180, 75): "grass",
    (240, 196, 25): "sand",
    (47, 127, 255): "sea",
    (170, 170, 170): "rock",
}
PATCH = 128      # patch size at full resolution
STEP = 88        # patch spacing (overlap = PATCH - STEP)


def load_rgba(path):
    return np.array(Image.open(path).convert("RGBA"))


def label_maps(marks, W, H):
    m = cv2.resize(marks, (W // 4, H // 4), interpolation=cv2.INTER_NEAREST)
    out = {}
    for rgb, mat in LABELS.items():
        hit = (np.abs(m[:, :, 0].astype(int) - rgb[0]) < 20) & (np.abs(m[:, :, 1].astype(int) - rgb[1]) < 20) & \
              (np.abs(m[:, :, 2].astype(int) - rgb[2]) < 20) & (m[:, :, 3] > 127)
        out[mat] = out.get(mat, np.zeros(hit.shape, bool)) | hit
    return out  # quarter resolution boolean maps


def material_classes(small_bgr, small_alpha, marked):
    """Quarter-res masks of where each material really is in the survey photos (outside the marked spots)."""
    hsv = cv2.cvtColor(small_bgr, cv2.COLOR_BGR2HSV).astype(int)
    h, s, v = hsv[:, :, 0], hsv[:, :, 1], hsv[:, :, 2]
    gray = cv2.cvtColor(small_bgr, cv2.COLOR_BGR2GRAY).astype(np.float32)
    detail = cv2.blur(np.abs(cv2.Laplacian(gray, cv2.CV_32F)), (9, 9))
    ok = (small_alpha > 250) & ~marked
    cls = {
        "grass": ok & (h >= 38) & (h <= 62) & (s > 110) & (v > 110) & (detail < 26),
        "forest": ok & (h >= 38) & (h <= 75) & (s > 120) & (v > 40) & (v < 135) & (detail > 32),
        "sand": ok & (h >= 15) & (h <= 32) & (s > 80) & (s < 180) & (v > 130) & (detail < 36),
        "rock": ok & (s < 70) & (v > 85) & (v < 215),
        "sea": ok & (h >= 100) & (h <= 128) & (s > 110) & (detail < 10),
    }
    return cls


def candidates(mask_small, need=0.97, rng=None, keep=400):
    k = PATCH // 4
    frac = cv2.blur(mask_small.astype(np.float32), (k, k), borderType=cv2.BORDER_CONSTANT)
    ys, xs = np.where(frac >= need)
    if len(ys) == 0:
        ys, xs = np.where(frac >= 0.85)
    if len(ys) == 0:
        return []
    idx = rng.choice(len(ys), size=min(keep, len(ys)), replace=False)
    # centre (quarter res) -> top-left (full res)
    return [(int(xs[i]) * 4 - PATCH // 2, int(ys[i]) * 4 - PATCH // 2) for i in idx]


def window():
    w = np.hanning(PATCH + 2)[1:-1].astype(np.float32)
    w = np.outer(w, w)
    return (w + 0.02)[:, :, None]


def synth(stitch, cands, x0, y0, w, h, rng):
    """Texture of size h x w made of overlapping random patches from cands, blended with a Hann window."""
    acc = np.zeros((h + 2 * PATCH, w + 2 * PATCH, 3), np.float32)
    wsum = np.zeros((h + 2 * PATCH, w + 2 * PATCH, 1), np.float32)
    win = window()
    Hs, Ws = stitch.shape[:2]
    for yy in range(-PATCH // 2, h, STEP):
        for xx in range(-PATCH // 2, w, STEP):
            cx, cy = cands[rng.integers(len(cands))]
            cx = min(max(cx, 0), Ws - PATCH); cy = min(max(cy, 0), Hs - PATCH)
            p = stitch[cy:cy + PATCH, cx:cx + PATCH, :3].astype(np.float32)
            if rng.random() < 0.5: p = p[:, ::-1]
            if rng.random() < 0.5: p = p[::-1]
            ty, tx = yy + PATCH // 2, xx + PATCH // 2
            acc[ty:ty + PATCH, tx:tx + PATCH] += p * win
            wsum[ty:ty + PATCH, tx:tx + PATCH] += win
    out = acc / np.maximum(wsum, 1e-6)
    return out[PATCH // 2:PATCH // 2 + h, PATCH // 2:PATCH // 2 + w]


def close_pinholes(rgb, alpha, biggest=1500):
    """Tiny see-through spots enclosed by land (slivers between the game's pieces) are painted from what is around them;
    the open sea, its coast and larger inlets stay as they are."""
    n, lab, stats, _ = cv2.connectedComponentsWithStats((alpha < 128).astype(np.uint8), 8)
    sea = np.isin(lab, [i for i in range(1, n) if stats[i, cv2.CC_STAT_AREA] > biggest])
    coast = cv2.dilate(sea.astype(np.uint8), np.ones((25, 25), np.uint8)) > 0
    inland = ~coast & (alpha < 255)
    bad = (~coast & (alpha < 235)).astype(np.uint8)
    count, bl, bs, _ = cv2.connectedComponentsWithStats(cv2.dilate(bad, np.ones((3, 3), np.uint8)), 8)
    rgb, alpha = rgb.copy(), alpha.copy()
    for i in range(1, count):
        x, y, w, h, _a = bs[i]
        y0, y1, x0, x1 = max(0, y - 8), y + h + 8, max(0, x - 8), x + w + 8
        part = np.ascontiguousarray(rgb[y0:y1, x0:x1])
        rgb[y0:y1, x0:x1] = cv2.inpaint(part, (bl[y0:y1, x0:x1] == i).astype(np.uint8), 4, cv2.INPAINT_TELEA)
    alpha[inland] = 255
    print("closed", count - 1, "pinholes")
    return rgb, alpha


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("stitch"); ap.add_argument("marks"); ap.add_argument("layer"); ap.add_argument("out")
    ap.add_argument("--seed", type=int, default=8)
    ap.add_argument("--preview", default=None, help="also save a small JPEG preview here")
    ap.add_argument("--patches", default=None, help="also save only the painted spots here")
    ap.add_argument("--live-sea", action="store_true", help="the picture has no colours stored under the sea (block picture)")
    a = ap.parse_args()
    rng = np.random.default_rng(a.seed)

    st = load_rgba(a.stitch)
    H, W = st.shape[:2]
    rgb = st[:, :, :3]
    alpha = st[:, :, 3]
    # "_land" stitch: the sea is see-through but its colours are still stored under the zero alpha (unsurveyed cells are black)
    live_sea = a.live_sea or bool(((alpha[::8, ::8] < 128) & (rgb[::8, ::8].sum(axis=2, dtype=np.int32) > 60)).mean() > 0.002)
    print("stitch", W, "x", H, "- sea is see-through" if live_sea else "- sea is in the picture")

    labels = label_maps(load_rgba(a.marks), W, H)
    marked = np.zeros_like(next(iter(labels.values())))
    for m in labels.values(): marked |= m
    small = cv2.resize(rgb[:, :, ::-1], (W // 4, H // 4), interpolation=cv2.INTER_AREA)
    small_alpha = cv2.resize(alpha, (W // 4, H // 4), interpolation=cv2.INTER_NEAREST)
    cls = material_classes(small, small_alpha, cv2.dilate(marked.astype(np.uint8), np.ones((9, 9), np.uint8)) > 0)
    cands = {k: candidates(v, rng=rng) for k, v in cls.items()}
    for k, v in cands.items(): print("patches of", k, len(v))

    # trees from the game's painted map: olive-green blobs (Lab a < 126, b > 160)
    layer = cv2.resize(cv2.imread(a.layer), (W // 4, H // 4), interpolation=cv2.INTER_AREA)
    lab = cv2.cvtColor(cv2.GaussianBlur(layer, (0, 0), 1.5), cv2.COLOR_BGR2LAB).astype(int)
    trees = ((lab[:, :, 1] < 126) & (lab[:, :, 2] > 160) & (lab[:, :, 0] > 60)).astype(np.uint8) * 255
    trees = cv2.morphologyEx(trees, cv2.MORPH_CLOSE, np.ones((5, 5), np.uint8))
    trees = cv2.morphologyEx(trees, cv2.MORPH_OPEN, np.ones((3, 3), np.uint8))
    # gentle relief from the game map's light and shade
    lum = cv2.cvtColor(layer, cv2.COLOR_BGR2GRAY).astype(np.float32)
    relief = cv2.GaussianBlur(lum, (0, 0), 2) - cv2.GaussianBlur(lum, (0, 0), 12)

    out = rgb.astype(np.float32)
    out_alpha = alpha.copy()
    patches = np.zeros((H, W, 4), np.uint8) if a.patches else None
    for mat, m in labels.items():
        if not m.any(): continue
        n, lab_img, stats, _ = cv2.connectedComponentsWithStats(m.astype(np.uint8), 8)
        for i in range(1, n):
            x, y, w, h, area = stats[i]
            pad = 6
            x0, y0 = max(0, (x - pad) * 4), max(0, (y - pad) * 4)
            x1, y1 = min(W, (x + w + pad) * 4), min(H, (y + h + pad) * 4)
            bw, bh = x1 - x0, y1 - y0
            mask = (lab_img[y0 // 4:y1 // 4, x0 // 4:x1 // 4] == i).astype(np.float32)
            mask = cv2.resize(mask, (bw, bh), interpolation=cv2.INTER_LINEAR)
            mask = np.clip(cv2.GaussianBlur(mask, (0, 0), 7) * 1.15, 0, 1)[:, :, None]
            if mat == "sea" and live_sea:      # cut a hole: the game's own sea shows there
                out_alpha[y0:y1, x0:x1] = (out_alpha[y0:y1, x0:x1] * (1 - mask[:, :, 0])).astype(np.uint8)
                if patches is not None:
                    patches[y0:y1, x0:x1, 3] = (patches[y0:y1, x0:x1, 3] * (1 - mask[:, :, 0])).astype(np.uint8)
                continue
            if mat == "grass":
                tex = synth(rgb, cands["grass"] or cands["forest"], x0, y0, bw, bh, rng)
                if cands["forest"]:
                    forest = synth(rgb, cands["forest"], x0, y0, bw, bh, rng)
                    t = cv2.resize(trees[y0 // 4:y1 // 4, x0 // 4:x1 // 4], (bw, bh), interpolation=cv2.INTER_LINEAR).astype(np.float32) / 255
                    t = cv2.GaussianBlur(t, (0, 0), 6)[:, :, None]
                    tex = tex * (1 - t) + forest * t
            else:
                src = cands[mat] or cands["grass"]
                tex = synth(rgb, src, x0, y0, bw, bh, rng)
            if mat != "sea":
                r = cv2.resize(relief[y0 // 4:y1 // 4, x0 // 4:x1 // 4], (bw, bh), interpolation=cv2.INTER_LINEAR)[:, :, None]
                tex = tex * (1 + np.clip(r, -40, 40) / 320)
            # laid over what is there: see-through ground (sea, unsurveyed) adds no colour of its own to the edge
            old = out_alpha[y0:y1, x0:x1].astype(np.float32)[:, :, None] / 255 * (1 - mask)
            total = old + mask
            out[y0:y1, x0:x1] = np.where(total > 1e-3, (out[y0:y1, x0:x1] * old + tex * mask) / np.maximum(total, 1e-3), out[y0:y1, x0:x1])
            out_alpha[y0:y1, x0:x1] = np.clip(total[:, :, 0] * 255 + 0.5, 0, 255).astype(np.uint8)
            if patches is not None:
                hit = mask[:, :, 0] * 255 > patches[y0:y1, x0:x1, 3]
                patches[y0:y1, x0:x1][hit] = np.dstack([np.clip(tex, 0, 255), mask * 255]).astype(np.uint8)[hit]
        print("filled", mat, n - 1, "spots")

    out = np.clip(out, 0, 255).astype(np.uint8)
    if live_sea: out, out_alpha = close_pinholes(out, out_alpha)
    res = np.dstack([out, out_alpha])
    Image.fromarray(res, "RGBA").save(a.out, compress_level=6)
    print("saved", a.out)
    if patches is not None:
        Image.fromarray(patches, "RGBA").save(a.patches, compress_level=6)
        print("saved", a.patches)
    if a.preview:
        p = cv2.resize(res[:, :, 2::-1], (W // 4, H // 4), interpolation=cv2.INTER_AREA)
        cv2.imwrite(a.preview, p, [cv2.IMWRITE_JPEG_QUALITY, 88])


if __name__ == "__main__":
    main()
