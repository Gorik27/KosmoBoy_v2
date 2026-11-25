from PIL import Image
import math
import numpy as np
d = r'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\kosmo-boy\issues\frames\81'
for name in ('exec_t1.png', 'exec_committed.png', 'exec_t3.png'):
    im = Image.open(d + '\\' + name).convert('RGB')
    w, h = im.size
    px = im.load()
    def close(c, t, tol):
        return all(abs(a - b) <= tol for a, b in zip(c, t))
    pts = np.array([(x, y) for y in range(0, h) for x in range(0, w) if close(px[x, y], (0x4a, 0x56, 0x68), 8)], dtype=float)
    print(name, 'stale-gray px:', len(pts))
    if len(pts) < 30:
        continue
    rng = np.random.default_rng(3)
    n = len(pts); best = None; bn = 0
    for _ in range(6000):
        i, j, k = rng.choice(n, 3, replace=False)
        (x1, y1), (x2, y2), (x3, y3) = pts[i], pts[j], pts[k]
        den = 2 * (x1*(y2-y3) + x2*(y3-y1) + x3*(y1-y2))
        if abs(den) < 1e-6: continue
        ux = ((x1*x1+y1*y1)*(y2-y3) + (x2*x2+y2*y2)*(y3-y1) + (x3*x3+y3*y3)*(y1-y2)) / den
        uy = ((x1*x1+y1*y1)*(x3-x2) + (x2*x2+y2*y2)*(x1-x3) + (x3*x3+y3*y3)*(x2-x1)) / den
        r = math.hypot(x1-ux, y1-uy)
        if r < 80 or r > 700: continue
        dd = np.abs(np.hypot(pts[:,0]-ux, pts[:,1]-uy) - r)
        inl = dd < 2.5
        if inl.sum() > bn: bn = int(inl.sum()); best = (ux, uy, r, inl)
    ux, uy, r, inl = best
    P = pts[inl]
    ang = np.sort(np.degrees(np.arctan2(uy - P[:,1], P[:,0] - ux)) % 360)
    gaps = np.diff(np.concatenate([ang, [ang[0]+360]]))
    gi = int(np.argmax(gaps))
    print('  circle center (%.0f,%.0f) r %.0f inl %d coverage %.0f deg, gap %.0f deg from %.0f' % (ux, uy, r, bn, 360 - gaps.max(), gaps.max(), ang[gi]))
