# Метрология направления носа на кадрах тикета 69.
# Нос — жёлтый (#ffd166-подобные) треугольник-иконка корабля; подпись «корабль» тоже жёлтая,
# поэтому текст отделяем: текстовые пиксели лежат правее/выше иконки и образуют узкие строки.
# Подход: все жёлтые пиксели -> кластеры по связности -> выбираем кластер с наибольшей площадью
# компактности (иконка), у текста плотность строк ниже. Направление — PCA главного луча
# от центроида к самому дальнему жёлтому пикселю кластера-иконки.
import sys
import math
from PIL import Image

def yellow_mask(img):
    px = img.load()
    w, h = img.size
    pts = []
    for y in range(h):
        for x in range(w):
            r, g, b = px[x, y][:3]
            if r > 200 and 170 < g < 230 and b < 140:  # #ffd166 и рядом
                pts.append((x, y))
    return pts

def clusters(pts, dist=6):
    cl = []
    for p in pts:
        for c in cl:
            if any(abs(p[0]-q[0]) <= dist and abs(p[1]-q[1]) <= dist for q in c[-40:]):
                c.append(p)
                break
        else:
            cl.append([p])
    # сливаем пересекающиеся
    return cl

def nose_angle(path):
    img = Image.open(path).convert('RGB')
    pts = yellow_mask(img)
    cls = clusters(pts)
    cls.sort(key=len, reverse=True)
    # иконка: компактный кластер; текст: много пикселей в широком bounding box
    def bbox(c):
        xs = [p[0] for p in c]; ys = [p[1] for p in c]
        return min(xs), min(ys), max(xs), max(ys)
    icon = None
    for c in cls[:20]:
        x0, y0, x1, y1 = bbox(c)
        w, h = x1-x0, y1-y0
        if w == 0 or h == 0:
            continue
        cx0 = (x0+x1)/2
        cy0 = (y0+y1)/2
        # иконка корабля около места старта (700,430); подпись «корабль» шире и выше
        if abs(cx0-700) > 45 or abs(cy0-430) > 25:
            continue
        fill = len(c) / (w*h)
        if 0.15 < fill < 0.98 and max(w, h) < 40:
            icon = c
            break
    if icon is None:
        return None, 'иконка не найдена'
    cx = sum(p[0] for p in icon)/len(icon)
    cy = sum(p[1] for p in icon)/len(icon)
    far = max(icon, key=lambda p: (p[0]-cx)**2 + (p[1]-cy)**2)
    ang = math.degrees(math.atan2(-(far[1]-cy), far[0]-cx))  # математическая: 0 вправо, 90 вверх
    return ang, f'{len(icon)} px, bbox {bbox(icon)}, centroid ({cx:.0f},{cy:.0f})'

for path in sys.argv[1:]:
    ang, info = nose_angle(path)
    print(f'{path}: нос {ang:.1f}° ({info})' if ang is not None else f'{path}: {info}')
