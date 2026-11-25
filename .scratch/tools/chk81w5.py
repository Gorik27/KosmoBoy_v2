import os
from PIL import Image

d = r'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\kosmo-boy\issues\frames\81'
names = ['w5_dv3000.png', 'w5_eye_on.png', 'w5_eye_off.png', 'w5_escape_ship.png', 'w5_escape_helio.png', 'w5_escape_back_ship.png']

def near(c, t, tol):
    return all(abs(c[i] - t[i]) <= tol for i in range(3))

imgs = {}
for n in names:
    p = os.path.join(d, n)
    if os.path.exists(p):
        imgs[n] = Image.open(p).convert('RGB')

for n, im in imgs.items():
    px = im.load()
    cnt = {'handles_purple': 0, 'handles_teal': 0, 'handles_red': 0,
           'preview_dash': 0, 'blue_solid': 0, 'ghost_dash': 0}
    for x in range(im.width):
        for y in range(im.height):
            c = px[x, y]
            if near(c, (176, 107, 217), 30): cnt['handles_purple'] += 1
            elif near(c, (107, 217, 196), 30): cnt['handles_teal'] += 1
            elif near(c, (217, 106, 79), 30): cnt['handles_red'] += 1
            elif near(c, (79, 155, 217), 22): cnt['blue_solid'] += 1
            elif near(c, (42, 82, 113), 14): cnt['ghost_dash'] += 1
    print(n, cnt)

# diff of eye pair
if 'w5_eye_on.png' in imgs and 'w5_eye_off.png' in imgs:
    a, b = imgs['w5_eye_on.png'].load(), imgs['w5_eye_off.png'].load()
    ia, ib = imgs['w5_eye_on.png'], imgs['w5_eye_off.png']
    diff = []
    for x in range(0, ia.width, 2):
        for y in range(0, ia.height, 2):
            ca, cb = a[x, y], b[x, y]
            if sum(abs(ca[i] - cb[i]) for i in range(3)) > 60:
                diff.append((x, y, ca, cb))
    print('diff px (sampled):', len(diff) * 4)
    # bucket the diff by color of the ON frame
    from collections import Counter
    cc = Counter()
    for x, y, ca, cb in diff:
        cc[(ca[0] // 32 * 32, ca[1] // 32 * 32, ca[2] // 32 * 32)] += 4
    print('diff colors (ON):', cc.most_common(8))
    if diff:
        xs = [p[0] for p in diff]; ys = [p[1] for p in diff]
        print('diff bbox', min(xs), min(ys), max(xs), max(ys))
