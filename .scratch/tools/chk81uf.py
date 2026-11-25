from PIL import Image
import math
import numpy as np
d = r'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\kosmo-boy\issues\frames\81'
# planned gray line over black ~ (0x47,0x4e,0x5a); find its circle via RANSAC on gray px
im = Image.open(d + '\\exec_t1.png').convert('RGB')
w, h = im.size
px = im.load()
def close(c, t, tol):
    return all(abs(a - b) <= tol for a, b in zip(c, t))
pts = np.array([(x, y) for y in range(246, h) for x in range(521, w) if close(px[x, y], (0x47, 0x4e, 0x5a), 10)], dtype=float)
print('gray px:', len(pts))
if len(pts) > 30:
    rng = np.random.default_rng(3)
    n = len(pts); best = None; bn = 0
    for _ in range(5000):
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
    print('planned circle center (%.0f,%.0f) r %.0f inl %d coverage %.0f deg maxgap %.0f' % (ux, uy, r, bn, 360 - gaps.max(), gaps.max()))
    # where is the max gap (its start angle)
    gi = int(np.argmax(gaps))
    print('gap from %.0f to %.0f deg' % (ang[gi], ang[gi] + gaps.max()))
