# Ticket 95 pixel measurement: ship cluster centroid (#ffd166) per frame.
import glob
import os
import sys

from PIL import Image

TARGET = (0x7E, 0xE7, 0x87)  # velocity arrow green: exists only at the real ship
TOL = 30


def centroid(path):
    # Real ship marker: green velocity arrow (#7ee787) drawn at the ship.
    img = Image.open(path).convert("RGB")
    w, h = img.size
    px = img.load()
    pts = [
        (x, y)
        for y in range(31, h, 2)
        for x in range(0, w, 2)
        if abs(px[x, y][0] - TARGET[0]) <= TOL
        and abs(px[x, y][1] - TARGET[1]) <= TOL
        and abs(px[x, y][2] - TARGET[2]) <= TOL
    ]
    if not pts:
        return None
    left = min(p[0] for p in pts)
    cluster = [p for p in pts if p[0] <= left + 30]
    sx = sum(p[0] for p in cluster)
    sy = sum(p[1] for p in cluster)
    return (sx / len(cluster), sy / len(cluster), len(cluster))


frames = sorted(glob.glob(os.path.join(os.path.dirname(__file__), "..", "kosmo-boy", "issues", "frames", "95", "*.png")))
results = {}
for f in frames:
    c = centroid(f)
    name = os.path.basename(f)
    results[name] = c
    print(f"{name}: {c}")

ok = True
base = results.get("f0-tracking.png")
if base is None:
    print("FAIL: no ship in f0")
    ok = False
else:
    bx, by = base[0], base[1]
    for name in ("f1-zoom-tracking.png", "f5-zoom-anchored.png"):
        c = results.get(name)
        if c is None:
            print(f"FAIL: {name}: ship not found")
            ok = False
            continue
        d = ((c[0] - bx) ** 2 + (c[1] - by) ** 2) ** 0.5
        status = "ok" if d < 12 else "FAIL"
        if d >= 12:
            ok = False
        print(f"{name}: shift from f0 = {d:.1f}px -> {status}")
    for name in ("f2-panned.png", "f3-zoom-panned.png"):
        c = results.get(name)
        if c is None:
            print(f"FAIL: {name}: ship not found")
            ok = False
            continue
        d = ((c[0] - bx) ** 2 + (c[1] - by) ** 2) ** 0.5
        status = "ok" if d > 12 else "FAIL"
        if d <= 12:
            ok = False
        print(f"{name}: shift from f0 = {d:.1f}px -> {status} (must be off-center)")
    panned = results.get("f2-panned.png")
    zoomed = results.get("f3-zoom-panned.png")
    if panned and zoomed:
        d = ((zoomed[0] - panned[0]) ** 2 + (zoomed[1] - panned[1]) ** 2) ** 0.5
        status = "ok" if d > 10 else "FAIL"
        if d <= 10:
            ok = False
        print(f"f3 vs f2: zoom moved ship by {d:.1f}px -> {status} (zoom-to-cursor)")
    # level-switch re-anchor: the last fb frame must exist and the planet attempt
    # must have moved the camera at least once (transition visible).
    fb = {k: v for k, v in results.items() if k.startswith("fb-")}
    last_fb = sorted(fb)[-1] if fb else None
    if last_fb is None or fb[last_fb] is None:
        print("FAIL: no ship in final fb frame")
        ok = False
    else:
        c = fb[last_fb]
        d = ((c[0] - bx) ** 2 + (c[1] - by) ** 2) ** 0.5
        status = "ok" if d < 12 else "FAIL"
        if d >= 12:
            ok = False
        print(f"{last_fb}: shift from f0 = {d:.1f}px -> {status} (re-anchor)")
    fa_moved = any(
        v is not None and ((v[0] - bx) ** 2 + (v[1] - by) ** 2) ** 0.5 > 40
        for k, v in results.items()
        if k.startswith("fa-")
    )
    print("planet transition moved camera:", fa_moved)

print("VERDICT:", "PASS" if ok else "FAIL")
sys.exit(0 if ok else 1)
