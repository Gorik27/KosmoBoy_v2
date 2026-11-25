from PIL import Image, ImageDraw
import math
im = Image.open(r'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\kosmo-boy\issues\frames\81\user_trunc.png').convert('RGB')
d = ImageDraw.Draw(im)
cx, cy, r = 625, 540, 333
d.ellipse((cx - r, cy - r, cx + r, cy + r), outline=(0, 255, 120), width=3)
for box in ((40, 45, 1900, 245), (40, 250, 520, 600), (40, 615, 520, 1005)):
    d.rectangle(box, outline=(255, 80, 80), width=3)
for (x, y) in ((781, 246), (522, 857)):
    d.ellipse((x - 9, y - 9, x + 9, y + 9), outline=(255, 255, 0), width=3)
im.save(r'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\kosmo-boy\issues\frames\81\user_trunc_proof.png')
print('saved')
