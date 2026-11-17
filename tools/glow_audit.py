"""Audit of the glowing surfaces of a log written with SEADOGS_GLOWLIST=1: every '[glowlist] ... -> GLOW' line must be a glass window of the door/window atlas (row 2-3, column 2-4: the window row; never the door / gate / plank / shutter cells) of window size
(h 0.25-2.4 m, w 0.25-3.8 m, aspect <= 3.4). Prints one line per location: number of glowing windows, rejected pieces, violations. exit 1 on a violation."""
import re, sys
bad = 0; per = {}
for ln in open(sys.argv[1], encoding='utf-8', errors='replace'):
    m = re.search(r'\[glowlist\] (\S+) (\S+) (\S+) cell\(row (\d+),col (\d+)\) ([\d,.]+)x([\d,.]+) m tris (\d+) at .* -> (GLOW|no)', ln)
    if not m: continue
    loc, obj, tex, row, col, w, h, tris, res = m.groups(); w = float(w.replace(',', '.')); h = float(h.replace(',', '.')); row = int(row); col = int(col)
    d = per.setdefault(loc, [0, 0, 0])
    if res == 'no': d[1] += 1; continue
    d[0] += 1
    asp = max(w, h) / max(min(w, h), 0.01)
    if not (row in (2, 3) and 2 <= col <= 4 and 0.25 <= h <= 2.4 and 0.25 <= w <= 3.8 and asp <= 3.4):
        d[2] += 1; bad += 1; print(f'VIOLATION {loc} {obj} {tex} cell({row},{col}) {w:.2f}x{h:.2f} m')
for loc, (g, r, v) in per.items(): print(f'glow_audit {loc}: {g} lit windows, {r} rejected pieces, {v} violations')
if not per: print('glow_audit: no [glowlist] lines'); sys.exit(1)
sys.exit(1 if bad else 0)
