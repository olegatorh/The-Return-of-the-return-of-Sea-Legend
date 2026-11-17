"""Vertical stripe score of a PNG region (sky): png_stripes.py file.png x0 y0 x1 y1
 column means of the luminance minus their moving average (61 px) -> std in 0..255 units, and the peak. Smooth sky < ~0.6, a striped sky several units."""
import sys, math
sys.path.insert(0, __file__.rsplit('/', 1)[0] if '/' in __file__ else '.')
from png_mean import load
w, h, bpp, rows = load(sys.argv[1])
x0, y0, x1, y1 = [int(v) for v in sys.argv[2:6]]
cols = []
for x in range(x0, x1):
    s = 0.0
    for y in range(y0, y1): s += 0.2126 * rows[y][x * bpp] + 0.7152 * rows[y][x * bpp + 1] + 0.0722 * rows[y][x * bpp + 2]
    cols.append(s / (y1 - y0))
k = 30; dev = []
for i in range(len(cols)):
    a = max(0, i - k); b = min(len(cols), i + k + 1)
    dev.append(cols[i] - sum(cols[a:b]) / (b - a))
sd = math.sqrt(sum(d * d for d in dev) / len(dev))
print(f'stripe score {sd:.2f} peak {max(abs(d) for d in dev):.2f} (column mean luminance {sum(cols)/len(cols):.1f})')
