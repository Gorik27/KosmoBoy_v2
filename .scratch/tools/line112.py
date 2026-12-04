# Find forecast-line pixels (#4f9bd9) in a live frame; print sampled coordinates.
from PIL import Image
import sys

path = sys.argv[1]
im = Image.open(path).convert('RGB')
w, h = im.size
px = im.load()
pts = [(x, y) for y in range(60, h - 40) for x in range(240, w - 30)
       if all(abs(a - b) <= 12 for a, b in zip(px[x, y], (0x4f, 0x9b, 0xd9)))]
pts.sort()
if not pts:
    print('LINE NONE')
else:
    # sample ~24 points spread along x
    step = max(1, len(pts) // 24)
    sel = pts[::step][:24]
    print('LINE ' + ';'.join('%d,%d' % p for p in sel) + ' total=%d' % len(pts))
