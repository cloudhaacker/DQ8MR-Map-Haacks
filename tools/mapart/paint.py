import cv2, numpy as np, sys
src = cv2.imread(sys.argv[1], cv2.IMREAD_UNCHANGED)[:, :, :3]
img = cv2.resize(src, (2048, 1152), interpolation=cv2.INTER_AREA)
H, W = img.shape[:2]

# background: black void and navy sky -> parchment, so we judge the town itself
b, g, r = [img[:, :, i].astype(int) for i in range(3)]
v = np.maximum(np.maximum(r, g), b)
bg = ((v < 40) | ((b > r + 40) & (b > g + 30) & (r < 40))).astype(np.uint8) * 255
bg = cv2.morphologyEx(bg, cv2.MORPH_OPEN, np.ones((5, 5), np.uint8))
n, lab_, st, _ = cv2.connectedComponentsWithStats(bg, 8)
keep = np.zeros(n, bool)
for i in range(1, n):
    x, y, w_, h_, a_ = st[i]
    if x == 0 or y == 0 or x + w_ >= W or y + h_ >= H: keep[i] = True
bg = (keep[lab_] * 255).astype(np.uint8)
bgs = cv2.GaussianBlur(bg, (0, 0), 3).astype(np.float32)[..., None] / 255

rng = np.random.default_rng(1)
def paper():
    n = rng.normal(0, 1, (H // 4, W // 4)).astype(np.float32)
    n = cv2.resize(cv2.GaussianBlur(n, (0, 0), 1.5), (W, H))
    f = cv2.resize(rng.normal(0, 1, (H, W)).astype(np.float32), (W, H))
    t = 0.6 * n / n.std() + 0.4 * cv2.GaussianBlur(f, (0, 0), 0.8)
    return t / t.std()
PAPER = paper()
PARCH = np.array([150, 200, 228], np.float32)  # BGR parchment

def finish(x, grain=6.0, warm=0.0, bgfill=True):
    x = x.astype(np.float32)
    if warm:
        x = x * (1 - warm) + (x.mean(axis=2, keepdims=True) * 0.35 + PARCH * 0.65 * x.mean(axis=2, keepdims=True) / 180) * warm
    if bgfill:
        x = x * (1 - bgs) + PARCH * bgs
    x += PAPER[..., None] * grain
    return np.clip(x, 0, 255).astype(np.uint8)

def edges(x, thick=1):
    gr = cv2.cvtColor(x, cv2.COLOR_BGR2GRAY)
    for _ in range(4): gr = cv2.bilateralFilter(gr, 9, 30, 9)
    gr = cv2.medianBlur(gr, 7)
    e = cv2.Canny(gr, 70, 160)
    n2, l2, st2, _ = cv2.connectedComponentsWithStats(e, 8)
    e = ((st2[l2, 4] >= 40) & (l2 > 0)).astype(np.uint8) * 255
    e[bg > 0] = 0
    if thick > 1:
        e = cv2.dilate(e, np.ones((thick, thick), np.uint8))
    return cv2.GaussianBlur(e, (0, 0), 0.8).astype(np.float32)[..., None] / 255

out = {}
# A oil paint
a = cv2.xphoto.oilPainting(img, 4, 2)
out['A_oil'] = finish(a, grain=4, warm=0.12)

# B watercolour
w = cv2.edgePreservingFilter(img, flags=cv2.RECURS_FILTER, sigma_s=40, sigma_r=0.35)
w = cv2.pyrMeanShiftFiltering(w, 8, 18)
wf = w.astype(np.float32)
# pigment pooling: darken near colour edges
lap = np.abs(cv2.Laplacian(cv2.GaussianBlur(cv2.cvtColor(w, cv2.COLOR_BGR2GRAY), (0, 0), 1.2), cv2.CV_32F))
wf *= 1 - np.clip(lap / 40, 0, 0.35)[..., None]
wf = wf * 0.85 + 255 * 0.15  # lighter washes
wf *= (1 + PAPER[..., None] * 0.05)
out['B_watercolour'] = finish(wf, grain=3, warm=0.2)

# C parchment map: flatter colours, warm grade, ink lines
c = cv2.bilateralFilter(img, 9, 60, 9)
c = cv2.bilateralFilter(c, 9, 60, 9)
Z = c.reshape(-1, 3).astype(np.float32)
_, lab, cent = cv2.kmeans(Z[::7], 18, None, (cv2.TERM_CRITERIA_MAX_ITER, 20, 1), 2, cv2.KMEANS_PP_CENTERS)
d = ((Z[:, None, :] - cent[None]) ** 2).sum(-1)
c = cent[d.argmin(1)].reshape(c.shape)
c = cv2.GaussianBlur(c, (0, 0), 0.7)
e = edges(img, 2)
cc = finish(c, grain=7, warm=0.35).astype(np.float32)
cc = cc * (1 - e * 0.65) + np.array([30, 45, 60], np.float32) * e * 0.65
out['C_parchment'] = cc.astype(np.uint8)

# D soft painterly (cleaner HD, light brush + outlines)
dd = cv2.stylization(img, sigma_s=30, sigma_r=0.25)
dd = cv2.addWeighted(dd, 0.75, img, 0.25, 0)
e = edges(img, 1)
df = finish(dd, grain=3, warm=0.08).astype(np.float32)
df = df * (1 - e * 0.35) + np.array([25, 35, 45], np.float32) * e * 0.35
out['D_soft'] = df.astype(np.uint8)

# E game-map style: texture noise smoothed away, soft colours, gentle outline
ee = img.copy()
for _ in range(3): ee = cv2.bilateralFilter(ee, 9, 45, 9)
ee = cv2.edgePreservingFilter(ee, flags=cv2.RECURS_FILTER, sigma_s=25, sigma_r=0.2)
hsv = cv2.cvtColor(ee, cv2.COLOR_BGR2HSV).astype(np.float32)
hsv[..., 1] *= 1.15; hsv[..., 2] = hsv[..., 2] * 0.9 + 28
ee = cv2.cvtColor(np.clip(hsv, 0, 255).astype(np.uint8), cv2.COLOR_HSV2BGR)
ef = finish(ee, grain=3.5, warm=0.12).astype(np.float32)
e = edges(img, 2)
ef = ef * (1 - e * 0.5) + np.array([30, 42, 55], np.float32) * e * 0.5
out['E_game_map'] = ef.astype(np.uint8)

orig = finish(img, grain=0, bgfill=True)
cv2.imwrite('orig.png', orig)
for k, x in out.items():
    cv2.imwrite(k + '.png', x)

# sheet: 2x3 at half size with labels, plus crops
def lbl(x, t):
    x = cv2.resize(x, (1024, 576), interpolation=cv2.INTER_AREA)
    cv2.rectangle(x, (0, 0), (360, 44), (20, 20, 20), -1)
    cv2.putText(x, t, (12, 32), cv2.FONT_HERSHEY_SIMPLEX, 0.95, (240, 240, 240), 2, cv2.LINE_AA)
    return x
tiles = [lbl(orig, 'Original')] + [lbl(out[k], k.replace('_', ' ')) for k in out]
sheet = np.vstack([np.hstack(tiles[0:2]), np.hstack(tiles[2:4]), np.hstack(tiles[4:6])])
cv2.imwrite('sheet.jpg', sheet[: 576 * 3 - 0, :], [cv2.IMWRITE_JPEG_QUALITY, 88])

# detail crop around the arena/inn area at working res
y0, x0 = 560, 480
crops = [lbl(orig[y0:y0+460, x0:x0+820], 'Original')] + [lbl(out[k][y0:y0+460, x0:x0+820], k.replace('_', ' ')) for k in out]
cs = np.vstack([np.hstack(crops[0:2]), np.hstack(crops[2:4]), np.hstack(crops[4:6])])
cv2.imwrite('crops.jpg', cs, [cv2.IMWRITE_JPEG_QUALITY, 88])
