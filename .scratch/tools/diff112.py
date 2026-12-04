# Pixel diff of frame pairs: diff112.py a.png b.png [c.png d.png ...]
from PIL import Image, ImageChops
import sys

for i in range(1, len(sys.argv), 2):
    a = Image.open(sys.argv[i]).convert('RGB')
    b = Image.open(sys.argv[i + 1]).convert('RGB')
    d = ImageChops.difference(a, b).convert('L').point(lambda v: 255 if v > 18 else 0)
    bbox = d.getbbox()
    n = sum(1 for v in d.getdata() if v)
    print('%s vs %s: diff=%d bbox=%s' % (sys.argv[i].split('\\')[-1].split('/')[-1],
                                         sys.argv[i + 1].split('\\')[-1].split('/')[-1], n, bbox))
