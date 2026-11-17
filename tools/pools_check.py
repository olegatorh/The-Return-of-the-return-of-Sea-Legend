"""No-pop check of the night lights: reads the [pools] lines of a log (SEADOGS_POOLLOG=1) and reports the largest frame-to-frame change in the number of lit pools and in their summed steady strength, and how far the camera travelled.
 usage: pools_check.py log [max_dn=0] [max_dbase=0.35] [min_travel=15]   (exit code 1 = a pop or too little walking)"""
import re, sys, math
log = sys.argv[1]; max_dn = int(sys.argv[2]) if len(sys.argv) > 2 else 0; max_db = float(sys.argv[3]) if len(sys.argv) > 3 else 0.35; min_travel = float(sys.argv[4]) if len(sys.argv) > 4 else 15
rows = []
for ln in open(log, encoding='utf-8', errors='replace'):
    m = re.search(r'\[pools\] f=(\d+) n=(\d+) base=([\d.]+) win=(\d+) lamps=(\d+) coronas=(\d+) cam=([-\d.]+),([-\d.]+)', ln)
    if m: rows.append((int(m[1]), int(m[2]), float(m[3]), float(m[7]), float(m[8])))
if len(rows) < 20: print(f'pools_check: only {len(rows)} [pools] lines'); sys.exit(1)
# skip the fade-in at the start (the lamps / windows come on with the clock) and look at the steady part
rows = rows[len(rows) // 5:]
dn = max(abs(b[1] - a[1]) for a, b in zip(rows, rows[1:])); db = max(abs(b[2] - a[2]) for a, b in zip(rows, rows[1:]))
travel = math.hypot(rows[-1][3] - rows[0][3], rows[-1][4] - rows[0][4]); path = sum(math.hypot(b[3] - a[3], b[4] - a[4]) for a, b in zip(rows, rows[1:]))
print(f'pools_check: {len(rows)} frames, pools n {min(r[1] for r in rows)}..{max(r[1] for r in rows)}, strength {min(r[2] for r in rows):.2f}..{max(r[2] for r in rows):.2f}, max jump n {dn}, strength {db:.3f}, camera path {path:.1f} m')
ok = dn <= max_dn and db <= max_db and path >= min_travel
if not ok: print('pools_check: FAILED (a pop, or the camera did not walk far enough)')
sys.exit(0 if ok else 1)
