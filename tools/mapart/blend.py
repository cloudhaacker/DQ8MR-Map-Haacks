import cv2, numpy as np, sys
exec(open('paint.py').read().split("out = {}")[0])  # reuse loading, bg mask, paper, finish, edges

def make(detail, wash_r, ink, name):
    # watercolour wash base (lighter smoothing than B)
    w = cv2.edgePreservingFilter(img, flags=cv2.RECURS_FILTER, sigma_s=25, sigma_r=wash_r)
    w = cv2.pyrMeanShiftFiltering(w, 5, 14)
    wf = w.astype(np.float32)
    # put fine detail back from the original
    base = cv2.GaussianBlur(img, (0, 0), 2.0).astype(np.float32)
    wf += (img.astype(np.float32) - base) * detail
    # pigment pooling at colour edges (B)
    lap = np.abs(cv2.Laplacian(cv2.GaussianBlur(cv2.cvtColor(w, cv2.COLOR_BGR2GRAY), (0, 0), 1.2), cv2.CV_32F))
    wf *= 1 - np.clip(lap / 45, 0, 0.28)[..., None]
    # E brightness and colour
    hsv = cv2.cvtColor(np.clip(wf, 0, 255).astype(np.uint8), cv2.COLOR_BGR2HSV).astype(np.float32)
    hsv[..., 1] *= 1.18; hsv[..., 2] = hsv[..., 2] * 0.9 + 30
    wf = cv2.cvtColor(np.clip(hsv, 0, 255).astype(np.uint8), cv2.COLOR_HSV2BGR).astype(np.float32)
    wf *= (1 + PAPER[..., None] * 0.04)  # paper soaking into the wash
    f = finish(wf, grain=4, warm=0.1).astype(np.float32)
    # C's crisp ink edges
    e = edges(img, 2)
    f = f * (1 - e * ink) + np.array([30, 42, 55], np.float32) * e * ink
    # slight overall sharpen (C's bite)
    bl = cv2.GaussianBlur(f, (0, 0), 1.0)
    f = f + (f - bl) * 0.6
    out = np.clip(f, 0, 255).astype(np.uint8)
    cv2.imwrite(name + '.png', out)
    return out

F1 = make(0.45, 0.30, 0.5, 'F1_watercolour_crisp')
F2 = make(0.75, 0.25, 0.6, 'F2_more_detail')
F3 = make(0.25, 0.45, 0.45, 'F3_more_wash')

def lbl(x, t, size=(1024, 576)):
    x = cv2.resize(x, size, interpolation=cv2.INTER_AREA) if size else x.copy()
    cv2.rectangle(x, (0, 0), (420, 44), (20, 20, 20), -1)
    cv2.putText(x, t, (12, 32), cv2.FONT_HERSHEY_SIMPLEX, 0.95, (240, 240, 240), 2, cv2.LINE_AA)
    return x
orig = cv2.imread('orig.png'); B = cv2.imread('B_watercolour.png'); C = cv2.imread('C_parchment.png'); E = cv2.imread('E_game_map.png')
y0, x0 = 560, 480
cr = lambda x: x[y0:y0+460, x0:x0+820]
row1 = np.hstack([lbl(cr(B), 'B watercolour', None), lbl(cr(C), 'C parchment', None)])
row2 = np.hstack([lbl(cr(F1), 'F1 mix', None), lbl(cr(F3), 'F3 mix, more watercolour', None)])
cv2.imwrite('mix_crops.jpg', np.vstack([row1, row2]), [cv2.IMWRITE_JPEG_QUALITY, 90])
y1, x1 = 40, 980  # houses and inn, north
cr2 = lambda x: x[y1:y1+460, x1:x1+820]
cv2.imwrite('mix_houses.jpg', np.vstack([np.hstack([lbl(cr2(orig),'Original',None), lbl(cr2(E),'E game map',None)]),
    np.hstack([lbl(cr2(F1),'F1 mix',None), lbl(cr2(F3),'F3 mix, more watercolour',None)])]), [cv2.IMWRITE_JPEG_QUALITY, 90])
cv2.imwrite('mix_full.jpg', np.vstack([np.hstack([lbl(cv2.imread('orig.png'),'Original'), lbl(F1,'F1 mix')]), np.hstack([lbl(F2,'F2 more detail'), lbl(F3,'F3 more watercolour')])]), [cv2.IMWRITE_JPEG_QUALITY, 90])
