# Geometric pick for the ship-level view: the forecast line is the circle through the ship
# around the Earth disc centre. Prints the grab point P (40 px ahead along the orbit) and the
# drag target Q (95 px ahead). "Ahead" = towards the green velocity arrow (#7ee787).
# Usage: pick112b.py <frame.png>
from PIL import Image
import sys, math

im = Image.open(sys.argv[1]).convert('RGB')
w, h = im.size
px = im.load()


def near(c, t, tol):
    return all(abs(a - b) <= tol for a, b in zip(c, t))


disc = [(x, y) for y in range(40, h - 30, 2) for x in range(0, w, 2) if near(px[x, y], (0x4a, 0x90, 0xd9), 8)]
if not disc:
    print('PICK NONE disc')
    sys.exit(0)
dxs = [p[0] for p in disc]; dys = [p[1] for p in disc]
cx = (min(dxs) + max(dxs)) / 2; cy = (min(dys) + max(dys)) / 2
yellow = [(x, y) for y in range(40, h - 30) for x in range(0, w) if near(px[x, y], (0xff, 0xd1, 0x66), 14)]
green = [(x, y) for y in range(40, h - 30) for x in range(0, w) if near(px[x, y], (0x7e, 0xe7, 0x87), 24)]
if not yellow or not green:
    print('PICK NONE ship=%d green=%d' % (len(yellow), len(green)))
    sys.exit(0)
xmin = min(p[0] for p in yellow)
glyph = [p for p in yellow if p[0] <= xmin + 16]
sx = sum(p[0] for p in glyph) / len(glyph); sy = sum(p[1] for p in glyph) / len(glyph)
gx = sum(p[0] for p in green) / len(green); gy = sum(p[1] for p in green) / len(green)
R = math.hypot(sx - cx, sy - cy)
th = math.atan2(sy - cy, sx - cx)


def pt(angle):
    return (cx + R * math.cos(angle), cy + R * math.sin(angle))


a = pt(th + 40 / R); b = pt(th - 40 / R)
da = math.hypot(a[0] - gx, a[1] - gy); db = math.hypot(b[0] - gx, b[1] - gy)
s = 1 if da < db else -1
P = pt(th + s * 40 / R); Q = pt(th + s * 95 / R)
print('disc centre %d,%d  ship %d,%d  green %d,%d  R=%.0f  dir=%s' % (cx, cy, sx, sy, gx, gy, R, '+' if s > 0 else '-'))
print('PICK P=%d,%d Q=%d,%d d=%.0f' % (round(P[0]), round(P[1]), round(Q[0]), round(Q[1]), 55))
