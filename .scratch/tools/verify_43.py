# Ticket 43 verification reducer.
# Convention: visual/math angles in degrees, 0 = right (+X), 90 = up.
# Pixel Y grows DOWN, so visual angle = atan2(-dy, dx) % 360.
# For each frame prints: ship centroid, arrow angle, earth dir/dist, nose dir.
# Decisive criteria (ProgradeUp, circular CCW orbit, hull fixed phi=0):
#   no-bug:  arrow ~= 90 const; earthDir ~= 180 const; nose sweeps = 90 - theta_v.
#   bug:     arrow/earth rotate at 2x/1x orbital rate, nothing pinned.
import sys, math
from PIL import Image

def load(path):
    im = Image.open(path).convert('RGB')
    return im.load(), im.size

def collect(px, w, h, target, tol):
    tr, tg, tb = target
    pts = []
    for y in range(h):
        for x in range(w):
            r, g, b = px[x, y]
            if abs(r-tr) <= tol[0] and abs(g-tg) <= tol[1] and abs(b-tb) <= tol[2]:
                pts.append((x, y))
    return pts

def circle_fit(pts):
    import numpy as np
    n = len(pts)
    sx = sum(p[0] for p in pts); sy = sum(p[1] for p in pts)
    sxx = sum(p[0]*p[0] for p in pts); syy = sum(p[1]*p[1] for p in pts)
    sxy = sum(p[0]*p[1] for p in pts)
    sxz = sum(p[0]*(p[0]*p[0]+p[1]*p[1]) for p in pts)
    syz = sum(p[1]*(p[0]*p[0]+p[1]*p[1]) for p in pts)
    sz = sum(p[0]*p[0]+p[1]*p[1] for p in pts)
    A = np.array([[sxx, sxy, sx], [sxy, syy, sy], [sx, sy, n]], dtype=float)
    B = np.array([sxz, syz, sz], dtype=float)
    a, b, c = np.linalg.solve(A, B)
    cx, cy = a/2, b/2
    r = math.sqrt(c + cx*cx + cy*cy)
    return cx, cy, r

def ang(dx, dy):
    return math.degrees(math.atan2(-dy, dx)) % 360

def analyze(path):
    px, (w, h) = load(path)
    name = path.replace('\\', '/').split('/')[-1]
    yel = collect(px, w, h, (0xff, 0xd1, 0x66), (24, 24, 24))
    if not yel:
        print(f'{name}: no ship pixels'); return
    from collections import Counter
    c = Counter((p[0]//14, p[1]//14) for p in yel)
    (bx, by), _ = c.most_common(1)[0]
    sel = [p for p in yel if abs(p[0]//14-bx) <= 1 and abs(p[1]//14-by) <= 1]
    sx = sum(p[0] for p in sel)/len(sel); sy = sum(p[1] for p in sel)/len(sel)

    # nose: farthest ship-symbol pixel within 14 px of centroid (triangle tip)
    near = [p for p in sel if math.hypot(p[0]-sx, p[1]-sy) <= 14] or sel
    far = max(near, key=lambda p: (p[0]-sx)**2 + (p[1]-sy)**2)
    nose = ang(far[0]-sx, far[1]-sy)

    # arrow: circular mean over top 10-deg bin of green pixels 8..110 px away
    grn = collect(px, w, h, (0x7e, 0xe7, 0x87), (26, 26, 26))
    hist = {}
    for (x, y) in grn:
        dx, dy = x-sx, y-sy
        d = math.hypot(dx, dy)
        if 8 <= d <= 110:
            a = ang(dx, dy)
            hist.setdefault(int(a // 10), []).append(a)
    arrow = None
    if hist:
        bb = max(hist, key=lambda k: len(hist[k]))
        s = sum(math.cos(math.radians(a)) for a in hist[bb])
        t = sum(math.sin(math.radians(a)) for a in hist[bb])
        arrow = math.degrees(math.atan2(t, s)) % 360

    # earth disc
    blue = collect(px, w, h, (0x4a, 0x90, 0xd9), (14, 14, 14))
    earth = None
    if len(blue) > 500:
        cx, cy, r = circle_fit(blue)
        earth = (ang(cx-sx, cy-sy), math.hypot(cx-sx, cy-sy))

    print(f'{name}: ship=({sx:.0f},{sy:.0f}) nose={nose:.1f} arrow={arrow if arrow is None else round(arrow,1)}'
          + (f' earthDir={earth[0]:.1f} earthDist={earth[1]:.0f}' if earth else ' earth=none'))

for p in sys.argv[1:]:
    analyze(p)
