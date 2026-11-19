# Ticket 51 acceptance check (strict colors to separate earth #4a90d9 from prediction #4f9bd9).
import sys
from PIL import Image

def collect(px, w, h, target, tol):
    tr, tg, tb = target
    return [
        (x, y)
        for y in range(h)
        for x in range(w)
        for r, g, b in [px[x, y]]
        if abs(r - tr) <= tol[0] and abs(g - tg) <= tol[1] and abs(b - tb) <= tol[2]
    ]

EARTH = (0x4A, 0x90, 0xD9)
PRED = (0x4F, 0x9B, 0xD9)
SHIP = (0xFF, 0xD1, 0x66)

for path in sys.argv[1:]:
    im = Image.open(path).convert("RGB")
    px, (w, h) = im.load(), im.size
    earth = collect(px, w, h, EARTH, (2, 4, 1))
    ship = collect(px, w, h, SHIP, (6, 6, 6))
    pred = collect(px, w, h, PRED, (2, 4, 1))
    print(f"{path}: earthPx={len(earth)} shipPx={len(ship)} predictionPx={len(pred)}")
    for name, pts in [("earth", earth), ("ship", ship), ("pred", pred)]:
        if pts:
            xs = [p[0] for p in pts]
            ys = [p[1] for p in pts]
            print(f"  {name}: bbox=({min(xs)},{min(ys)})-({max(xs)},{max(ys)})")
    ok = len(earth) > 2000 and len(ship) > 20 and len(pred) > 20
    print("  PASS" if ok else "  FAIL")
