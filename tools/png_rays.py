"""Radial ray score of a PNG (sunburst / z-fight fan): png_rays.py file.png cx cy r0 r1
 luminance on rings between r0 and r1 around (cx, cy), high-frequency part along the ring (minus a 9-sample moving average), std in 0..255 units."""
import sys, math
sys.path.insert(0, __file__.rsplit('/', 1)[0] if '/' in __file__ else '.')
from png_mean import load
w, h, bpp, rows = load(sys.argv[1]); cx, cy, r0, r1 = [float(v) for v in sys.argv[2:6]]
tot = n = 0.0
for ri in range(5):
    r = r0 + (r1 - r0) * ri / 4; N = 720; ring = []
    for i in range(N):
        a = i / N * 2 * math.pi; x = int(cx + r * math.cos(a)); y = int(cy + r * math.sin(a))
        ring.append(0.2126 * rows[y][x * bpp] + 0.7152 * rows[y][x * bpp + 1] + 0.0722 * rows[y][x * bpp + 2] if 0 <= x < w and 0 <= y < h else None)
    for i in range(N):
        win = [ring[(i + k) % N] for k in range(-4, 5)]
        if ring[i] is None or any(v is None for v in win): continue
        tot += (ring[i] - sum(win) / 9) ** 2; n += 1
print(f'ray score {math.sqrt(tot / max(n, 1)):.2f} (samples {int(n)})')
