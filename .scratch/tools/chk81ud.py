from PIL import Image
import math
import numpy as np
im = Image.open(r'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\kosmo-boy\issues\frames\81\user_trunc.png').convert('RGB')
w, h = im.size
px = im.load()
def close(c, t, tol):
    return all(abs(a - b) <= tol for a, b in zip(c, t))
cx, cy, r = 625.0, 540.0, 333.0
pts = np.array([(x, y) for y in range(0, h) for x in range(0, w) if close(px[x, y], (0x4f, 0x9b, 0xd9), 6)], dtype=float)
print('total:', len(pts))
near = pts[np.abs(np.hypot(pts[:,0]-cx, pts[:,1]-cy) - r) < 4]
far  = pts[np.abs(np.hypot(pts[:,0]-cx, pts[:,1]-cy) - r) >= 4]
print('near-orbit:', len(near), ' else:', len(far))
bins = np.zeros(72, int)
for (x, y) in near:
    bins[int((math.degrees(math.atan2(cy - y, x - cx)) % 360) // 5)] += 1
print('near bins 0=E,90=N:')
print(''.join('X' if b > 1 else ('x' if b else '.') for b in bins))
fbins = np.zeros(72, int); frr = {}
for (x, y) in far:
    a = int((math.degrees(math.atan2(cy - y, x - cx)) % 360) // 5)
    fbins[a] += 1; frr.setdefault(a, []).append(int(math.hypot(x-cx, y-cy)))
print('far bins:')
print(''.join('X' if b > 1 else ('x' if b else '.') for b in fbins))
for a in sorted(frr):
    rr = frr[a]
    print(' bin %d: n=%d r=%d..%d' % (a*5, len(rr), min(rr), max(rr)))
