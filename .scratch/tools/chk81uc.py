from PIL import Image
import math
import numpy as np
im = Image.open(r'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\kosmo-boy\issues\frames\81\user_trunc.png').convert('RGB')
w, h = im.size
px = im.load()
def close(c, t, tol):
    return all(abs(a - b) <= tol for a, b in zip(c, t))
pts = np.array([(x, y) for y in range(0, h, 2) for x in range(2, w - 2, 2) if close(px[x, y], (0x4f, 0x9b, 0xd9), 6)], dtype=float)
print('total line-colored:', len(pts))
rng = np.random.default_rng(7)
def ransac(pts, iters=4000, tol=2.5):
    best = None; best_n = 0
    n = len(pts)
    for _ in range(iters):
        i, j, k = rng.choice(n, 3, replace=False)
        (x1, y1), (x2, y2), (x3, y3) = pts[i], pts[j], pts[k]
        d = 2 * (x1*(y2-y3) + x2*(y3-y1) + x3*(y1-y2))
        if abs(d) < 1e-6: continue
        ux = ((x1*x1+y1*y1)*(y2-y3) + (x2*x2+y2*y2)*(y3-y1) + (x3*x3+y3*y3)*(y1-y2)) / d
        uy = ((x1*x1+y1*y1)*(x3-x2) + (x2*x2+y2*y2)*(x1-x3) + (x3*x3+y3*y3)*(x2-x1)) / d
        r = math.hypot(x1-ux, y1-uy)
        if r < 50 or r > 900: continue
        dd = np.abs(np.hypot(pts[:,0]-ux, pts[:,1]-uy) - r)
        inl = dd < tol
        if inl.sum() > best_n:
            best_n = int(inl.sum()); best = (ux, uy, r, inl)
    return best, best_n
(b1, n1) = ransac(pts)
print('circle1: center (%.0f,%.0f) r %.0f inliers %d' % (b1[0], b1[1], b1[2], n1))
rest = pts[~b1[3]]
(b2, n2) = ransac(rest, iters=4000)
print('circle2: center (%.0f,%.0f) r %.0f inliers %d' % (b2[0], b2[1], b2[2], n2))
for label, b in (('circle1', b1), ('circle2', b2)):
    ux, uy, r, inl = b
    P = pts[inl]
    ang = np.degrees(np.arctan2(uy - P[:,1], P[:,0] - ux)) % 360
    ang.sort()
    # largest angular gap
    gaps = np.diff(np.concatenate([ang, [ang[0]+360]]))
    gmax = gaps.max()
    print(label, 'coverage: %d deg, max gap %.0f deg, count %d' % (360 - gmax, gmax, len(P)))
