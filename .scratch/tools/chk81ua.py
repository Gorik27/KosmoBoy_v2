from PIL import Image
import math
import numpy as np
im = Image.open(r'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\kosmo-boy\issues\frames\81\user_trunc.png').convert('RGB')
w, h = im.size
px = im.load()
def close(c, t, tol):
    return all(abs(a - b) <= tol for a, b in zip(c, t))
# disc fit: bright earth-blue #4a90d9-ish edge scan
edge = []
for y in range(250, h - 2, 3):
    xs = [x for x in range(530, 1400, 2) if close(px[x, y], (0x4a, 0x90, 0xd9), 18)]
    if xs:
        x = max(xs)
        if x + 2 < w and not close(px[x + 2, y], (0x4a, 0x90, 0xd9), 18):
            edge.append((x, y))
for x in range(530, 1400, 3):
    ys = [y for y in range(250, h - 2, 2) if close(px[x, y], (0x4a, 0x90, 0xd9), 18)]
    if ys:
        y = max(ys)
        if y + 2 < h and not close(px[x, y + 2], (0x4a, 0x90, 0xd9), 18):
            edge.append((x, y))
E = np.array(sorted(set(edge)), dtype=float)
sel = E
for it in range(6):
    A = np.c_[2*sel[:,0], 2*sel[:,1], np.ones(len(sel))]
    b = (sel[:,0]**2 + sel[:,1]**2)
    sol, *_ = np.linalg.lstsq(A, b, rcond=None)
    cx, cy = sol[0], sol[1]; r = math.sqrt(sol[2] + cx*cx + cy*cy)
    dres = np.abs(np.hypot(sel[:,0]-cx, sel[:,1]-cy) - r)
    sel = sel[dres < max(8, np.percentile(dres, 70))]
print('DISC center (%.0f, %.0f) r %.0f (n=%d of %d)' % (cx, cy, r, len(sel), len(E)))
# ship: yellow arrow cluster near (965,512)
ys_ = [(x, y) for y in range(460, 560) for x in range(900, 1030) if close(px[x, y], (0xff, 0xd1, 0x66), 40)]
print('ship-yellow px:', len(ys_), 'mean', tuple(np.mean(np.array(ys_), 0).astype(int)) if ys_ else None)
# line pixels: orbit-line blue (#4f9bd9 tol 8) at radius r+10..r+40
pts = []
for y in range(0, h, 2):
    for x in range(2, w - 2, 2):
        if close(px[x, y], (0x4f, 0x9b, 0xd9), 8):
            rr = math.hypot(x - cx, y - cy)
            if r + 5 < rr < r + 45:
                pts.append((x, y))
print('line px near orbit:', len(pts))
bins = {}
for (x, y) in pts:
    a = int((math.degrees(math.atan2(cy - y, x - cx)) % 360) // 5) * 5
    bins[a] = bins.get(a, 0) + 1
ks = sorted(bins)
print('bins(5deg):', ' '.join('%d:%d' % (k, bins[k]) for k in ks))
# dashed preview arc: same color but dashed — count all line-colored px anywhere
allp = [(x, y) for y in range(0, h, 2) for x in range(2, w - 2, 2) if close(px[x, y], (0x4f, 0x9b, 0xd9), 8) and math.hypot(x - cx, y - cy) > r + 45]
print('line px far outside orbit:', len(allp), allp[:8])
