import cv2, numpy as np, sys
rng = np.random.default_rng(7)
W, H = 2048, 1152

def fbm(h, w, base, octaves=5, seed=0):
    r = np.random.default_rng(seed)
    acc = np.zeros((h, w), np.float32); amp = 1.0; tot = 0
    for o in range(octaves):
        s = base * 2 ** o
        n = r.normal(0, 1, (max(2, int(h / w * s)), s)).astype(np.float32)
        acc += cv2.resize(n, (w, h), interpolation=cv2.INTER_CUBIC) * amp
        tot += amp; amp *= 0.5
    acc /= tot
    return (acc - acc.mean()) / acc.std()

# ---------------- town picture with misty edges ----------------
src = cv2.imread(sys.argv[1])[:, :, :3]
src = cv2.resize(src, (W, H), interpolation=cv2.INTER_AREA)
F2 = cv2.imread('F2_more_detail.png').astype(np.float32)
hsv = cv2.cvtColor(src, cv2.COLOR_BGR2HSV)
b, g, r = [src[:, :, i].astype(int) for i in range(3)]
v = hsv[..., 2].astype(int); s = hsv[..., 1].astype(int)
bgc = (v < 40) | ((b > r + 40) & (b > g + 30) & (r < 40))
bgc = cv2.morphologyEx(bgc.astype(np.uint8) * 255, cv2.MORPH_OPEN, np.ones((5, 5), np.uint8))
n, lab, st, _ = cv2.connectedComponentsWithStats(bgc, 8)
keep = np.zeros(n, bool)
for i in range(1, n):
    x, y, w_, h_, a_ = st[i]
    if x == 0 or y == 0 or x + w_ >= W or y + h_ >= H: keep[i] = True
town = (~keep[lab]).astype(np.uint8)
# keep only the big town piece(s); fill holes
n, lab, st, _ = cv2.connectedComponentsWithStats(town, 8)
big = [1 + int(np.argmax(st[1:, 4]))]
town = np.isin(lab, big).astype(np.uint8) * 255
town = cv2.morphologyEx(town, cv2.MORPH_CLOSE, np.ones((25, 25), np.uint8))
inv = (town == 0).astype(np.uint8)
n3, l3, st3, _ = cv2.connectedComponentsWithStats(inv, 8)
for i in range(1, n3):
    x, y, w_, h_, a_ = st3[i]
    if not (x == 0 or y == 0 or x + w_ >= W or y + h_ >= H) and a_ < 40000: town[l3 == i] = 255

# misty alpha: distance inside the town, warped by noise so the edge is wispy
dist = cv2.distanceTransform(town, cv2.DIST_L2, 5)
wisp = fbm(H, W, 6, 5, seed=3)
MIST = 110.0  # px of fade
alpha = np.clip((dist + wisp * 45 - 10) / MIST, 0, 1)
alpha = alpha * alpha * (3 - 2 * alpha)
# cloud wisps drifting over the outer band
cloud = np.clip(fbm(H, W, 4, 6, seed=11) * 0.6 + 0.2, 0, 1)
band = cv2.GaussianBlur((np.clip(1 - dist / 260, 0, 1) * (dist > 0)).astype(np.float32), (0, 0), 30)
mistcol = np.array([215, 232, 240], np.float32)  # pale parchment-white (BGR)

# ---------------- parchment sheet ----------------
PW, PH = 1900, 1060
px0, py0 = (W - PW) // 2, (H - PH) // 2 + 6
base = np.array([140, 196, 226], np.float32)  # BGR warm parchment
blot = fbm(PH, PW, 3, 5, seed=1)
fib = fbm(PH, PW, 120, 3, seed=2)
paper = base[None, None] * (1 + blot[..., None] * 0.06) + fib[..., None] * 5
# darker, burnt-ish edges
yy, xx = np.mgrid[0:PH, 0:PW].astype(np.float32)
ed = np.minimum(np.minimum(xx, PW - 1 - xx), np.minimum(yy, PH - 1 - yy))
edn = ed + fbm(PH, PW, 8, 4, seed=5) * 14
burn = np.clip(1 - edn / 70, 0, 1) ** 1.6
paper *= (1 - burn[..., None] * np.array([0.55, 0.45, 0.35]))
# stains
for k in range(3):
    cx, cy, rad = rng.uniform(0.1, 0.9) * PW, rng.uniform(0.1, 0.9) * PH, rng.uniform(60, 160)
    d = np.sqrt((xx - cx) ** 2 + (yy - cy) ** 2) + fbm(PH, PW, 10, 3, seed=20 + k) * 12
    ring = (np.exp(-((d - rad) / 7) ** 2) * 0.05 + cv2.GaussianBlur((d < rad).astype(np.float32), (0, 0), 25) * 0.03) * np.clip(fbm(PH, PW, 5, 3, seed=80 + k) * 0.6 + 0.6, 0, 1)
    paper *= (1 - ring[..., None] * np.array([0.9, 0.6, 0.3]))

# folds: 3 columns x 2 rows, each fold a light/dark ridge plus a thin crease
shade = np.zeros((PH, PW), np.float32)
def fold_line(coord, pos, sign):
    d = coord - pos
    ridge = np.tanh(d / 22) * 0.09 * sign  # one side lit, other side shaded
    ridge -= np.exp(-(d / 2.0) ** 2) * 0.16  # crease line
    ridge += np.exp(-((d - 4) / 3) ** 2) * 0.05  # highlight on the lip
    return ridge
for i, p in enumerate([PW / 3, 2 * PW / 3]):
    jitter = fbm(PH, 1, 2, 2, seed=30 + i)[:, :1] * 3
    shade += fold_line(xx - jitter, p, 1 if i == 0 else -1)
jitter = fbm(1, PW, 2, 2, seed=40)[:1, :] * 3
shade += fold_line(yy - jitter, PH / 2, 1)
# small random creases
for k in range(9):
    ang = rng.uniform(0, np.pi); cx, cy = rng.uniform(0, PW), rng.uniform(0, PH)
    L = rng.uniform(80, 260)
    nx, ny = -np.sin(ang), np.cos(ang)
    d = (xx - cx) * nx + (yy - cy) * ny
    along = np.abs((xx - cx) * ny - (yy - cy) * nx)
    m = np.clip(1 - along / L, 0, 1)
    shade += (-np.exp(-(d / 1.3) ** 2) * 0.07 + np.tanh(d / 6) * 0.015) * m
# soft overall lighting (lamp from top-left) and sheet warp shading
light = 1 + 0.05 * (1 - (xx / PW + yy / PH))
paper *= (light * (1 + shade))[..., None]

# torn/rough outline alpha
rough = fbm(PH, PW, 30, 3, seed=50) * 5 + fbm(PH, PW, 6, 2, seed=51) * 6
sheet_a = np.clip((ed + rough - 6) / 3, 0, 1)
# a torn notch on the right edge
nd = np.sqrt((xx - PW) ** 2 + ((yy - PH * 0.72) * 1.8) ** 2) + fbm(PH, PW, 14, 3, seed=60) * 10
sheet_a *= np.clip((nd - 55) / 3, 0, 1)
# dog-eared corner (top-left folded back)
corner = (xx + yy) < 95
sheet_a[corner] = 0
flap = ((xx + yy) >= 95) & ((xx + yy) < 95) # placeholder (fold drawn below)

# ---------------- put the town on the sheet ----------------
tx = slice(px0, px0 + PW); ty = slice(py0, py0 + PH)
t_img = F2[ty, tx]; t_a = alpha[ty, tx][..., None]
t_band = (band[ty, tx] * cloud[ty, tx])[..., None]
# ink soaks into paper: multiply-ish blend so folds and blots show through
lum = paper.mean(axis=2, keepdims=True) / base.mean()
inked = t_img * np.clip(lum, 0.6, 1.15) * (1 + shade[..., None] * 1.3)
comp = paper * (1 - t_a * 0.97) + inked * (t_a * 0.97)
comp = comp * (1 - t_band * 0.55) + (mistcol * lum) * (t_band * 0.55)
comp = np.clip(comp, 0, 255)

# ---------------- table + shadow ----------------
grain = fbm(H, W, 3, 4, seed=70)
plank = np.sin((np.mgrid[0:H, 0:W][0] / H * 6 + fbm(H, W, 2, 2, seed=71) * 0.15) * np.pi * 2)
wood = np.array([28, 44, 70], np.float32)[None, None] * (1 + grain[..., None] * 0.18 + 0.06 * plank[..., None])
streak = fbm(H, W * 1, 200, 2, seed=72)
wood *= (1 + cv2.resize(fbm(H, 40, 3, 3, seed=73), (W, H))[..., None] * 0.12 + streak[..., None] * 0.04)
vy, vx = np.mgrid[0:H, 0:W].astype(np.float32)
vig = 1 - 0.45 * (((vx - W / 2) / (W / 2)) ** 2 + ((vy - H / 2) / (H / 2)) ** 2)
wood *= np.clip(vig, 0.3, 1)[..., None]
full_a = np.zeros((H, W), np.float32); full_a[ty, tx] = sheet_a
sh = cv2.GaussianBlur(np.roll(np.roll(full_a, 14, 0), 18, 1), (0, 0), 14)
out = wood * (1 - sh[..., None] * 0.65)
full = np.zeros((H, W, 3), np.float32); full[ty, tx] = comp
out = out * (1 - full_a[..., None]) + full * full_a[..., None]
# folded-back corner flap (back of the paper, a bit darker), with its own shadow
cy0, cx0 = py0, px0
tri = np.array([[cx0, cy0 + 95], [cx0 + 95, cy0], [cx0 + 95, cy0 + 95]], np.int32)
fl = np.zeros((H, W), np.uint8); cv2.fillConvexPoly(fl, tri, 255, cv2.LINE_AA)
fla = fl.astype(np.float32) / 255
fsh = cv2.GaussianBlur(np.roll(np.roll(fla, 6, 0), 6, 1), (0, 0), 5)
out *= (1 - fsh[..., None] * 0.35)
back = np.array([120, 172, 204], np.float32)
gradc = (vx - cx0 + vy - cy0) / 190.0
out = out * (1 - fla[..., None]) + (back * (0.85 + 0.2 * np.clip(gradc, 0, 1))[..., None]) * fla[..., None]
cv2.imwrite('parchment_mock.png', np.clip(out, 0, 255).astype(np.uint8))
cv2.imwrite('parchment_mock.jpg', np.clip(out, 0, 255).astype(np.uint8), [cv2.IMWRITE_JPEG_QUALITY, 92])
# close-up
cv2.imwrite('parchment_close.jpg', np.clip(out, 0, 255).astype(np.uint8)[620:1152, 300:1250], [cv2.IMWRITE_JPEG_QUALITY, 92])
