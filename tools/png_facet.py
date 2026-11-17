"""Facet / banding measure of a PNG region: png_facet.py file.png x0 y0 x1 y1
 mean luminance, coefficient of variation of the luminance (std / mean) and the share of 'hard edges' (neighbouring pixels differing by > 12 % of the mean luminance)."""
import sys, math
sys.path.insert(0, __file__.rsplit('/', 1)[0] if '/' in __file__ else '.')
from png_mean import load
w, h, bpp, rows = load(sys.argv[1])
x0, y0, x1, y1 = [int(v) for v in sys.argv[2:6]]
lum = [[0.2126 * rows[y][x * bpp] + 0.7152 * rows[y][x * bpp + 1] + 0.0722 * rows[y][x * bpp + 2] for x in range(x0, x1)] for y in range(y0, y1)]
n = sum(len(r) for r in lum); m = sum(sum(r) for r in lum) / n
sd = math.sqrt(sum((v - m) ** 2 for r in lum for v in r) / n)
thr = max(2.0, 0.12 * m); hard = tot = 0
for r in lum:
    for i in range(1, len(r)): tot += 1; hard += abs(r[i] - r[i - 1]) > thr
print(f'mean {m:.1f} cv {sd / max(m, 1e-3):.2f} hard-edge share {hard / max(tot, 1):.3f}')
