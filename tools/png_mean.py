"""Mean luminance (0..255) of PNG files (8-bit RGB/RGBA, stdlib only), optionally of a region: png_mean.py file.png [x0 y0 x1 y1]"""
import sys, zlib, struct
def load(p):
    b = open(p, 'rb').read(); pos = 8; idat = b''; w = h = ct = 0
    while pos < len(b):
        l, = struct.unpack('>I', b[pos:pos + 4]); t = b[pos + 4:pos + 8]; d = b[pos + 8:pos + 8 + l]
        if t == b'IHDR': w, h, bd, ct = struct.unpack('>IIBB', d[:10])[:4]
        if t == b'IDAT': idat += d
        pos += 12 + l
    bpp = {2: 3, 6: 4}[ct]; raw = zlib.decompress(idat); stride = w * bpp; rows = []; prev = bytearray(stride); o = 0
    for y in range(h):
        f = raw[o]; line = bytearray(raw[o + 1:o + 1 + stride]); o += 1 + stride
        for i in range(stride):
            a = line[i - bpp] if i >= bpp else 0; up = prev[i]; c = prev[i - bpp] if i >= bpp else 0
            if f == 1: line[i] = (line[i] + a) & 255
            elif f == 2: line[i] = (line[i] + up) & 255
            elif f == 3: line[i] = (line[i] + (a + up) // 2) & 255
            elif f == 4:
                p = a + up - c; pa = abs(p - a); pb = abs(p - up); pc = abs(p - c)
                pr = a if pa <= pb and pa <= pc else (up if pb <= pc else c); line[i] = (line[i] + pr) & 255
        rows.append(line); prev = line
    return w, h, bpp, rows
def mean(p, box=None):
    w, h, bpp, rows = load(p); x0, y0, x1, y1 = box or (0, 0, w, h); s = 0; n = 0
    for y in range(y0, y1, 2):
        r = rows[y]
        for x in range(x0, x1, 2):
            s += 0.2126 * r[x * bpp] + 0.7152 * r[x * bpp + 1] + 0.0722 * r[x * bpp + 2]; n += 1
    return s / max(n, 1)
if __name__ == '__main__':
    box = tuple(int(v) for v in sys.argv[2:6]) if len(sys.argv) >= 6 else None
    for p in sys.argv[1:2]: print(f'{mean(p, box):.1f}')
