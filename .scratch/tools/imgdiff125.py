import sys, itertools
from PIL import Image, ImageChops

def main(before, after):
    im1 = Image.open(before).convert("RGB")
    im2 = Image.open(after).convert("RGB")
    if im1.size != im2.size:
        print(f"{after}: SIZE DIFFERS {im1.size} vs {im2.size}")
        return
    diff = ImageChops.difference(im1, im2)
    bbox = diff.getbbox()
    n = sum(1 for p in diff.getdata() if p != (0, 0, 0))
    print(f"{after}: differing_pixels={n} bbox={bbox}")

main(sys.argv[1], sys.argv[2])
