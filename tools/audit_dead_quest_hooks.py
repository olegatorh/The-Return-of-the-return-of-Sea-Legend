"""Quest triggers the scripts set (win_condition, DoQuestCheckDelay, DoQuestReloadToLocation, DoQuestFunctionDelay, SetTimerCondition, .function) whose handler
exists nowhere (no case label, no comparison, no function of that name), comments stripped. Names ending with "_" are built with a city suffix (false positives).
Usage: python tools/audit_dead_quest_hooks.py"""
import re, os, collections, sys
root = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'addon', 'merged', 'PROGRAM')

def strip(t):
    t = re.sub(r'/\*.*?\*/', '', t, flags=re.S)
    t = re.sub(r'//[^\n]*', '', t)
    return t

texts = {}
for d, _, fs in os.walk(root):
    for f in fs:
        if f.endswith(('.c', '.h')):
            p = os.path.join(d, f)
            texts[p] = strip(open(p, encoding='cp1251', errors='replace').read())
allt = '\n'.join(texts.values())
cases = set(m.group(1).lower() for m in re.finditer(r'case\s+"([^"]+)"\s*:', allt)) | set(m.group(1).lower() for m in re.finditer(r'==\s*"([^"]+)"', allt))
funcs = set(m.group(1).lower() for m in re.finditer(r'^\s*(?:void|int|float|string|bool|ref|object|aref)\s+(\w+)\s*\(', allt, re.M))
pats = [r'win_condition\s*=\s*"([^"]+)"', r'DoQuestCheckDelay\(\s*"([^"]+)"', r'DoQuestReloadToLocation\([^;]*?,\s*"([^"]+)"\s*\)',
        r'DoQuestFunctionDelay\(\s*"([^"]+)"', r'SetTimerCondition\(\s*"([^"]+)"', r'\.function\s*=\s*"([^"]+)"']
refs = collections.defaultdict(set)
for p, t in texts.items():
    for pat in pats:
        for m in re.finditer(pat, t, re.I):
            n = m.group(1)
            if n.lower() in funcs or n.lower() in cases:
                continue
            refs[n].add(os.path.relpath(p, root).replace(chr(92), '/'))
out = [f"{n} <- {sorted(fs)[0]}" for n, fs in sorted(refs.items(), key=lambda x: x[0].lower())]
print(len(out))
print('\n'.join(out))
