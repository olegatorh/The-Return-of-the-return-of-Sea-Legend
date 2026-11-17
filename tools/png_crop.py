"""Crop and magnify a PNG region: png_crop.py in.png out.png x0 y0 x1 y1 [scale]"""
import sys, zlib, struct
sys.path.insert(0, __file__.rsplit('/', 1)[0] if '/' in __file__ else '.')
from png_mean import load
w, h, bpp, rows = load(sys.argv[1])
x0, y0, x1, y1 = [int(v) for v in sys.argv[3:7]]; sc = int(sys.argv[7]) if len(sys.argv) > 7 else 4
raw = bytearray()
for y in range(y0, y1):
    line = bytearray()
    for x in range(x0, x1):
        px = bytes(rows[y][x * bpp:x * bpp + 3]) * sc
        line += px
    for _ in range(sc): raw += b'\0' + line
def chunk(t, d): return struct.pack('>I', len(d)) + t + d + struct.pack('>I', zlib.crc32(t + d) & 0xffffffff)
png = b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', (x1 - x0) * sc, (y1 - y0) * sc, 8, 2, 0, 0, 0)) + chunk(b'IDAT', zlib.compress(bytes(raw))) + chunk(b'IEND', b'')
open(sys.argv[2], 'wb').write(png)
