"""Exports the location textures worth upscaling (the .tx files lying directly in RESOURCE/Textures) to PNG for tools/hd_textures.ps1.

Kept: 128..512 px (bigger ones are sharp enough already and doubling them costs gigabytes of video memory), not bump/detail maps,
sky, water, light effects or baked shadows (smooth by nature: upscaling adds nothing).
usage: python -I tools/hd_select.py <RESOURCE/Textures> <out dir>
"""
import os
import re
import struct
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import tx2png  # noqa: E402

SKIP = re.compile(r'bump|caust|corona|glow|sky|water|sea|foam|spark|fire|smoke|flare|light|shadow|lightning|sun|moon|star|cloud|reflect|env', re.I)


def main():
    src, dst = sys.argv[1], sys.argv[2]
    lo = int(sys.argv[3]) if len(sys.argv) > 3 else 128          # size range (largest side, px); default the small textures
    hi = int(sys.argv[4]) if len(sys.argv) > 4 else 512
    os.makedirs(dst, exist_ok=True)
    jobs = []
    for f in os.listdir(src):
        p = os.path.join(src, f)
        if not f.lower().endswith('.tx') or not os.path.isfile(p) or SKIP.search(f):
            continue
        with open(p, 'rb') as fh:
            _, w, h, _, _, _ = struct.unpack('<IIII4sI', fh.read(24))
        if lo <= max(w, h) <= hi:
            jobs.append((p, os.path.join(dst, f[:-3] + ('' if f[:-3].lower().endswith('.png') else '.png'))))
    from multiprocessing import Pool
    with Pool() as pool:
        res = pool.starmap(tx2png._safe, jobs, chunksize=8)
    bad = [j[0] for j, r in zip(jobs, res) if r is not True]
    print(f'{len(jobs) - len(bad)}/{len(jobs)} exported')
    for b in bad[:20]:
        print('FAIL', b)


if __name__ == '__main__':
    main()
