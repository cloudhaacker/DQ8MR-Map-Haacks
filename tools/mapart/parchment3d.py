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

# ---------------- town + mist mask (as before) ----------------
src = cv2.imread(sys.argv[1])[:, :, :3]
src = cv2.resize(src, (W, H), interpolation=cv2.INTER_AREA)
F2 = cv2.imread('F2_more_detail.png').astype(np.float32)
b, g, r = [src[:, :, i].astype(int) for i in range(3)]
v = np.maximum(np.maximum(r, g), b)
bgc = (v < 40) | ((b > r + 40) & (b > g + 30) & (r < 40))
bgc = cv2.morphologyEx(bgc.astype(np.uint8) * 255, cv2.MORPH_OPEN, np.ones((5, 5), np.uint8))
n, lab, st, _ = cv2.connectedComponentsWithStats(bgc, 8)
keep = np.zeros(n, bool)
for i in range(1, n):
    x, y, w_, h_, a_ = st[i]
    if x == 0 or y == 0 or x + w_ >= W or y + h_ >= H: keep[i] = True
town = (~keep[lab]).astype(np.uint8)
n, lab, st, _ = cv2.connectedComponentsWithStats(town, 8)
town = (lab == 1 + int(np.argmax(st[1:, 4]))).astype(np.uint8) * 255
town = cv2.morphologyEx(town, cv2.MORPH_CLOSE, np.ones((25, 25), np.uint8))
inv = (town == 0).astype(np.uint8)
n3, l3, st3, _ = cv2.connectedComponentsWithStats(inv, 8)
for i in range(1, n3):
    x, y, w_, h_, a_ = st3[i]
    if not (x == 0 or y == 0 or x + w_ >= W or y + h_ >= H) and a_ < 40000: town[l3 == i] = 255
dist = cv2.distanceTransform(town, cv2.DIST_L2, 5)
alpha = np.clip((dist + fbm(H, W, 6, 5, seed=3) * 30 - 6) / 70.0, 0, 1)
alpha = alpha * alpha * (3 - 2 * alpha)
cloud = np.clip(fbm(H, W, 4, 6, seed=11) * 0.6 + 0.2, 0, 1)
band = cv2.GaussianBlur((np.clip(1 - dist / 170, 0, 1) * (dist > 0)).astype(np.float32), (0, 0), 25)

# ---------------- flat sheet colour (no lighting yet) ----------------
PW, PH = 1880, 1040
px0, py0 = (W - PW) // 2, (H - PH) // 2
base = np.array([138, 192, 222], np.float32)
yy, xx = np.mgrid[0:PH, 0:PW].astype(np.float32)
paper = base * (1 + fbm(PH, PW, 3, 5, seed=1)[..., None] * 0.06) + fbm(PH, PW, 120, 3, seed=2)[..., None] * 5
ed = np.minimum(np.minimum(xx, PW - 1 - xx), np.minimum(yy, PH - 1 - yy))
edn = ed + fbm(PH, PW, 8, 4, seed=5) * 14
burn = np.clip(1 - edn / 75, 0, 1) ** 1.6
paper *= (1 - burn[..., None] * np.array([0.55, 0.45, 0.35]))
for k in range(2):
    cx, cy, rad = rng.uniform(0.15, 0.85) * PW, rng.uniform(0.15, 0.85) * PH, rng.uniform(60, 140)
    d = np.sqrt((xx - cx) ** 2 + (yy - cy) ** 2) + fbm(PH, PW, 10, 3, seed=20 + k) * 14
    ring = (np.exp(-((d - rad) / 7) ** 2) * 0.05 + cv2.GaussianBlur((d < rad).astype(np.float32), (0, 0), 25) * 0.03)
    ring *= np.clip(fbm(PH, PW, 5, 3, seed=80 + k) * 0.6 + 0.6, 0, 1)
    paper *= (1 - ring[..., None] * np.array([0.9, 0.6, 0.3]))
tx = slice(px0, px0 + PW); ty = slice(py0, py0 + PH)
t_a = (alpha[ty, tx] * 0.97)[..., None]
lum = paper.mean(axis=2, keepdims=True) / base.mean()
inked = F2[ty, tx] * np.clip(lum, 0.6, 1.15)
sheet = paper * (1 - t_a) + inked * t_a
tb = (band[ty, tx] * cloud[ty, tx])[..., None] * 0.5
sheet = sheet * (1 - tb) + (np.array([212, 230, 240], np.float32) * lum) * tb

# ---------------- height map: folds, creases, bowed panels, curled edges ----------------
h = np.zeros((PH, PW), np.float32)
def fold(d, amp, sharp=3.0, soft=60.0):
    # a crease: sharp peak plus a soft shoulder that dies away from the fold
    return amp * (np.exp(-np.abs(d) / sharp) * 0.35 + np.exp(-(d / soft) ** 2) * 0.65)
wob = lambda seed, n: cv2.resize(np.random.default_rng(seed).normal(0, 1, (1, 7)).astype(np.float32), (n, 1), interpolation=cv2.INTER_CUBIC)[0] * 4
h += fold(xx - PW / 3 - wob(30, PH)[:, None], -9)      # valley fold
h += fold(xx - 2 * PW / 3 - wob(31, PH)[:, None], 8)   # mountain fold
h += fold(yy - PH / 2 - wob(32, PW)[None, :], 7)       # mountain fold
# each panel bows a little (so no flat squares)
cw, ch = PW / 3, PH / 2
u = (xx % cw) / cw; vv = (yy % ch) / ch
h += (np.sin(u * np.pi) * np.sin(vv * np.pi)) * 6 * (fbm(2, 3, 3, 1, seed=33)[((yy // ch).astype(int)) % 2, ((xx // cw).astype(int)) % 3] * 0.5 + 1)
# small creases fading along their length
for k in range(10):
    ang = rng.uniform(0, np.pi); cx, cy = rng.uniform(0, PW), rng.uniform(0, PH); L = rng.uniform(70, 240)
    nx, ny = -np.sin(ang), np.cos(ang)
    d = (xx - cx) * nx + (yy - cy) * ny
    along = np.abs((xx - cx) * ny - (yy - cy) * nx)
    h += fold(d, rng.choice([-1, 1]) * 2.2, 1.5, 14) * np.clip(1 - along / L, 0, 1) ** 1.5
# gentle wrinkles
h += fbm(PH, PW, 5, 4, seed=41) * 1.6
# curled edges and a lifted top-left corner
for e_ in (xx, PW - 1 - xx, yy, PH - 1 - yy):
    h += (np.clip(1 - e_ / 130, 0, 1) ** 2) * 9
cd = np.sqrt(xx ** 2 + yy ** 2)
h += np.clip(1 - cd / 300, 0, 1) ** 2.2 * 32

# lighting from the height map
gy, gx = np.gradient(h)
nrm = np.dstack([-gx * 1.0, -gy * 1.0, np.ones_like(h)])
nrm /= np.linalg.norm(nrm, axis=2, keepdims=True)
L = np.array([-0.45, -0.55, 0.70]); L /= np.linalg.norm(L)
diff = (nrm @ L) / L[2]
Hv = L + np.array([0, 0, 1.0]); Hv /= np.linalg.norm(Hv)
spec = np.clip(nrm @ Hv, 0, 1) ** 60
ao = 1 - np.clip(-cv2.Laplacian(cv2.GaussianBlur(h, (0, 0), 6), cv2.CV_32F) * 0.6, 0, 0.12)
lit = sheet * (diff * ao)[..., None] + spec[..., None] * 60

# torn outline
rough = fbm(PH, PW, 30, 3, seed=50) * 5 + fbm(PH, PW, 6, 2, seed=51) * 6
sa = np.clip((ed + rough - 6) / 3, 0, 1)
nd = np.sqrt((xx - PW) ** 2 + ((yy - PH * 0.72) * 1.8) ** 2) + fbm(PH, PW, 14, 3, seed=60) * 10
sa *= np.clip((nd - 50) / 3, 0, 1)

# raise the sheet by its height (parallax), then tilt in perspective
mapx = xx.copy(); mapy = (yy + h * 0.9).astype(np.float32)
lit = cv2.remap(lit.astype(np.float32), mapx, mapy, cv2.INTER_LINEAR, borderValue=0)
sa = cv2.remap(sa.astype(np.float32), mapx, mapy, cv2.INTER_LINEAR, borderValue=0)
hh = cv2.remap(h, mapx, mapy, cv2.INTER_LINEAR, borderValue=0)
srcq = np.float32([[0, 0], [PW, 0], [PW, PH], [0, PH]])
inset = 0.055 * W
dstq = np.float32([[px0 + inset, py0 + 30], [px0 + PW - inset, py0 + 30], [px0 + PW + 40, py0 + PH + 10], [px0 - 40, py0 + PH + 10]])
M = cv2.getPerspectiveTransform(srcq, dstq)
litw = cv2.warpPerspective(lit, M, (W, H), flags=cv2.INTER_LINEAR)
saw = cv2.warpPerspective(sa, M, (W, H), flags=cv2.INTER_LINEAR)
hw = cv2.warpPerspective(hh, M, (W, H), flags=cv2.INTER_LINEAR)

# ---------------- table, contact shadow, lifted-part shadow ----------------
vy, vx = np.mgrid[0:H, 0:W].astype(np.float32)
grain = fbm(H, W, 3, 4, seed=70)
plank = np.sin((vy / H * 6 + fbm(H, W, 2, 2, seed=71) * 0.15) * np.pi * 2)
wood = np.array([28, 44, 70], np.float32) * (1 + grain[..., None] * 0.18 + 0.06 * plank[..., None])
wood *= (1 + cv2.resize(fbm(H, 40, 3, 3, seed=73), (W, H))[..., None] * 0.12)
# warm lamp pool on the table
pool = np.exp(-(((vx - W * 0.42) / (W * 0.55)) ** 2 + ((vy - H * 0.4) / (H * 0.7)) ** 2))
wood *= (0.45 + 0.75 * pool)[..., None]
contact = cv2.GaussianBlur(np.roll(np.roll(saw, 6, 0), 8, 1), (0, 0), 5)
# higher parts cast a longer, softer shadow
lift = cv2.GaussianBlur(saw * np.clip(hw / 20, 0, 1), (0, 0), 10)
far = cv2.GaussianBlur(np.roll(np.roll(saw, 22, 0), 26, 1), (0, 0), 22)
shadow = np.clip(contact * 0.45 + far * 0.35 + cv2.GaussianBlur(np.roll(np.roll(lift, 30, 0), 34, 1), (0, 0), 14) * 0.25, 0, 0.8)
out = wood * (1 - shadow[..., None]) * (1 - saw[..., None]) + litw * saw[..., None]
out = np.clip(out, 0, 255).astype(np.uint8)
cv2.imwrite('parchment3d.png', out)
cv2.imwrite('parchment3d.jpg', out, [cv2.IMWRITE_JPEG_QUALITY, 92])
cv2.imwrite('parchment3d_close.jpg', out[0:640, 0:1100], [cv2.IMWRITE_JPEG_QUALITY, 92])
