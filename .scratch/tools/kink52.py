# Ticket 52 verification reducer: kink metric on the forecast line pixels.
# Collects pixels of the prediction pen color (#4f9bd9), chains them into a polyline
# ordered by nearest-neighbor walk from the ship end, and reports turn angles.
# Pass: python kink52.py shot1.png [shot2.png ...]
# For the stability check, pass two shots 1 game-second apart: identical pixel sets
# => same line shape.
import sys, math
from PIL import Image

TARGET = (0x4f, 0x9b, 0xd9)
BG = (15, 23, 40)  # screenshot background the 1.5px pen is antialiased against
VV = tuple(TARGET[i] - BG[i] for i in range(3))
VN = sum(v * v for v in VV)

def collect(path):
    im = Image.open(path).convert('RGB')
    px, (w, h) = im.load(), im.size
    pts = []
    for y in range(h):
        for x in range(w):
            r, g, b = px[x, y]
            # antialiased pen pixel = bg + alpha*(pen-bg); project onto that segment
            d = tuple((r, g, b)[i] - BG[i] for i in range(3))
            alpha = sum(d[i] * VV[i] for i in range(3)) / VN
            if alpha < 0.25 or alpha > 1.15:
                continue
            resid = sum((d[i] - alpha * VV[i]) ** 2 for i in range(3))
            if resid < 900:
                pts.append((x, y))
    return pts

def order_points(pts):
    # nearest-neighbor chain: start from an extreme endpoint (min x+y), greedy walk;
    # when stuck (antialiasing gap), jump to the nearest remaining point within 12 px.
    remaining = set(pts)
    start = min(remaining, key=lambda p: p[0] + p[1])
    chain = [start]
    remaining.discard(start)
    cur = start
    while remaining:
        best = None
        bd = 1e9
        for cand in remaining:
            d = (cand[0]-cur[0])**2 + (cand[1]-cur[1])**2
            if d < bd:
                bd = d
                best = cand
        if bd > 12*12:
            break
        chain.append(best)
        remaining.discard(best)
        cur = best
    return chain

def thin(chain, step=4):
    # subsample to suppress pixel-scale noise before angle computation
    out = [chain[0]]
    for i in range(step, len(chain), step):
        out.append(chain[i])
    if out[-1] != chain[-1]:
        out.append(chain[-1])
    return out

def angles(pts):
    res = []
    for k in range(1, len(pts)-1):
        a, b, c = pts[k-1], pts[k], pts[k+1]
        v1 = (b[0]-a[0], b[1]-a[1])
        v2 = (c[0]-b[0], c[1]-b[1])
        l1 = math.hypot(*v1); l2 = math.hypot(*v2)
        if l1 < 1e-9 or l2 < 1e-9:
            continue
        cos = (v1[0]*v2[0]+v1[1]*v2[1])/(l1*l2)
        res.append(math.degrees(math.acos(max(-1, min(1, cos)))))
    return res

for p in sys.argv[1:]:
    pts = collect(p)
    name = p.replace('\\', '/').split('/')[-1]
    if len(pts) < 10:
        print(f'{name}: no forecast pixels ({len(pts)})')
        continue
    chain = order_points(pts)
    sub = thin(chain)
    a = angles(sub)
    if not a:
        print(f'{name}: chain too short')
        continue
    over60 = sum(1 for v in a if v > 60)
    print(f'{name}: pixels={len(pts)} chained={len(chain)} sampled={len(sub)} '
          f'maxAngle={max(a):.1f} meanAngle={sum(a)/len(a):.2f} count>60={over60} frac>60={over60/len(a):.4f}')
