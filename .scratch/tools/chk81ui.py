from PIL import Image
import math
import numpy as np
d = r'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\kosmo-boy\issues\frames\81'
targets = {'planned': (0x48, 0x4e, 0x5b), 'stale': (0x4a, 0x56, 0x68), 'blue': (0x4f, 0x9b, 0xd9)}
for name in ('exec_t2.png', 'exec_t4.png', 'exec_t5.png', 'exec_t6.png', 'exec_t8.png', 'exec_t10.png', 'exec_final.png', 'exec_tail2.png'):
    im = Image.open(d + '\\' + name).convert('RGB')
    w, h = im.size
    px = im.load()
    def close(c, t, tol):
        return all(abs(a - b) <= tol for a, b in zip(c, t))
    counts = {}
    for label, t in targets.items():
        counts[label] = sum(1 for y in range(246, h, 2) for x in range(521, w, 2) if close(px[x, y], t, 8))
    print(name, counts)
