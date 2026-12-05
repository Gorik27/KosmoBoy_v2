import sys
from PIL import Image

im = Image.open(sys.argv[1]).convert("RGB")
w, h = im.size
px = im.load()
for x in (800, 900, 1000, 1100, 1200, 1300):
    ys = [y for y in range(120, h - 80) if sum(px[x, y]) > 90]
    print(x, ys[:20])
