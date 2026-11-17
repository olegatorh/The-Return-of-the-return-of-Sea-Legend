"""Mean R,G,B and saturation (HSV, 0..1) of a PNG region: png_rgb.py file.png x0 y0 x1 y1"""
import sys, colorsys
sys.path.insert(0, __file__.rsplit('/', 1)[0] if '/' in __file__ else '.')
from png_mean import load
w, h, bpp, rows = load(sys.argv[1])
x0, y0, x1, y1 = [int(v) for v in sys.argv[2:6]] if len(sys.argv) > 5 else (0, 0, w, h)
r = g = b = n = 0
for y in range(y0, min(y1, h)):
    row = rows[y]
    for x in range(x0, min(x1, w)):
        r += row[x * bpp]; g += row[x * bpp + 1]; b += row[x * bpp + 2]; n += 1
r /= n; g /= n; b /= n
hh, ss, vv = colorsys.rgb_to_hsv(r / 255, g / 255, b / 255)
print(f'rgb {r:.0f} {g:.0f} {b:.0f}  hue {hh*360:.0f} sat {ss:.2f} val {vv:.2f}')
