from PIL import Image
import math
import numpy as np
im = Image.open(r'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\kosmo-boy\issues\frames\81\user_trunc.png').convert('RGB')
w, h = im.size
px = im.load()
def close(c, t, tol):
    return all(abs(a - b) <= tol for a, b in zip(c, t))
cx0, cy0 = 957, 555
# ray-march from center to find the outer edge of the blue disc
edge = []
for adeg in range(0, 360, 2):
    a = math.radians(adeg)
    for rr in range(200, 620):
        x = int(cx0 + rr * math.cos(a)); y = int(cy0 - rr * math.sin(a))
        if not (0 <= x < w and 0 <= y < h):
            break
        if not close(px[x, y], (0x4a, 0x90, 0xd9), 26):
            edge.append((x, y)); break
E = np.array(edge, dtype=float)
sel = E
for it in range(6):
    A = np.c_[2*sel[:,0], 2*sel[:,1], np.ones(len(sel))]
    b = (sel[:,0]**2 + sel[:,1]**2)
    sol, *_ = np.linalg.lstsq(A, b, rcond=None)
    cx, cy = sol[0], sol[1]; r = math.sqrt(sol[2] + cx*cx + cy*cy)
    dres = np.abs(np.hypot(sel[:,0]-cx, sel[:,1]-cy) - r)
    sel = sel[dres < max(8, np.percentile(dres, 70))]
print('DISC center (%.0f, %.0f) r %.0f (n=%d of %d)' % (cx, cy, r, len(sel), len(E)))
pts = []
for y in range(0, h, 2):
    for x in range(2, w - 2, 2):
        if close(px[x, y], (0x4f, 0x9b, 0xd9), 8):
            rr = math.hypot(x - cx, y - cy)
            if r + 8 < rr < r + 45:
                pts.append((x, y))
print('line px near orbit:', len(pts))
bins = {}
for (x, y) in pts:
    a = int((math.degrees(math.atan2(cy - y, x - cx)) % 360) // 5) * 5
    bins[a] = bins.get(a, 0) + 1
ks = sorted(bins)
print('bins(5deg):', ' '.join('%d:%d' % (k, bins[k]) for k in ks))
# far pixels (dashed preview)
far = [(x, y) for y in range(0, h, 2) for x in range(2, w - 2, 2) if close(px[x, y], (0x4f, 0x9b, 0xd9), 8) and math.hypot(x - cx, y - cy) > r + 45]
fb = {}
for (x, y) in far:
    rr = math.hypot(x - cx, y - cy)
    a = int((math.degrees(math.atan2(cy - y, x - cx)) % 360) // 10) * 10
    fb[a] = (fb.get(a, 0) + 1, int(rr))
print('far bins(10deg, count, radius):', ' '.join('%d:%d@%d' % (k, v[0], v[1]) for k, v in sorted(fb.items())))
