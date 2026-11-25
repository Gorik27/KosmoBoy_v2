# Node acceptance analysis (ticket 81). Usage:
#   python node81_analyze.py <png> ship          -> ship X Y (yellow cluster center)
#   python node81_analyze.py <png> node X Y R    -> count of #4f9bd9 marker pixels within R of (X,Y)
#   python node81_analyze.py <png> panel X0 Y0 X1 Y1 -> border pixels #3c5574 count in rect
#   python node81_analyze.py <png> slider X0 Y0 X1 Y1 -> #78dce8 fill pixels count in rect
from PIL import Image
import sys


def close(c, t, tol):
    return all(abs(a - b) <= tol for a, b in zip(c, t))


def main():
    path, mode = sys.argv[1], sys.argv[2]
    im = Image.open(path).convert('RGB')
    w, h = im.size
    px = im.load()

    if mode == 'ship':
        pts = [(x, y) for y in range(h) for x in range(w)
               if close(px[x, y], (0xff, 0xd1, 0x66), 12)]
        if not pts:
            print('SHIP NONE')
            return
        print('SHIP %d %d %d' % (
            round(sum(p[0] for p in pts) / len(pts)),
            round(sum(p[1] for p in pts) / len(pts)),
            len(pts)))
        return

    if mode == 'node':
        x0, y0, r = int(sys.argv[3]), int(sys.argv[4]), int(sys.argv[5])
        n = sum(1 for y in range(max(0, y0 - r), min(h, y0 + r))
                for x in range(max(0, x0 - r), min(w, x0 + r))
                if close(px[x, y], (0x4f, 0x9b, 0xd9), 8))
        print('NODE %d' % n)
        return

    if mode == 'mcenter':
        x0, y0, r = int(sys.argv[3]), int(sys.argv[4]), int(sys.argv[5])
        pts = [(x, y) for y in range(max(0, y0 - r), min(h, y0 + r))
               for x in range(max(0, x0 - r), min(w, x0 + r))
               if close(px[x, y], (0x4f, 0x9b, 0xd9), 8)]
        if not pts:
            print('MCENTER NONE')
            return
        print('MCENTER %d %d %d' % (
            round(sum(p[0] for p in pts) / len(pts)),
            round(sum(p[1] for p in pts) / len(pts)),
            len(pts)))
        return

    if mode == 'ghost':
        x0, y0, r = int(sys.argv[3]), int(sys.argv[4]), int(sys.argv[5])
        n = sum(1 for y in range(max(0, y0 - r), min(h, y0 + r))
                for x in range(max(0, x0 - r), min(w, x0 + r))
                if close(px[x, y], (0x2a, 0x4e, 0x6a), 14))
        print('GHOST %d' % n)
        return

    if mode == 'panel':
        x0, y0, x1, y1 = map(int, sys.argv[3:7])
        n = sum(1 for y in range(y0, y1, 2) for x in range(x0, x1, 2)
                if close(px[x, y], (0x3c, 0x55, 0x74), 10))
        print('PANEL %d' % n)
        return

    if mode == 'slider':
        x0, y0, x1, y1 = map(int, sys.argv[3:7])
        n = sum(1 for y in range(y0, y1) for x in range(x0, x1)
                if close(px[x, y], (0x78, 0xdc, 0xe8), 20))
        print('SLIDER %d' % n)
        return

    print('MODE?')


main()
