"""Reads the [poolaudit] lines (SEADOGS_POOLAUDIT=1) and asserts that every night light pool has a real source (lights.ini light of a locator group / window glass pane);
prints per location: pools, pools with back faces / hidden surfaces in their radius, unknown origins. exit 1 on an unknown origin or when there are no lines."""
import re, sys
n = 0; bad = 0
for log in sys.argv[1:]:
    pools = 0; back = 0; behind = 0; unk = 0; loc = '?'
    for ln in open(log, encoding='utf-8', errors='replace'):
        m = re.search(r"\[poolaudit\] (\S+) (street|indoor|window) origin='([^']*)'.* backfaces=(\d+) behindwall=(\d+)", ln)
        if m:
            loc = m[1]; pools += 1; back += int(m[4]) > 0; behind += int(m[5]) > 0
            if not m[3] or m[3].startswith('?'): unk += 1
    if pools: n += 1; print(f'pool_audit {loc}: {pools} pools, {back} with wall back faces in range (dark by the facing test), {behind} with surfaces behind a wall (hidden by the line-of-sight test), {unk} without a real source'); bad += unk
    else: print(f'pool_audit {log}: no pools'); 
sys.exit(1 if bad or not n else 0)
