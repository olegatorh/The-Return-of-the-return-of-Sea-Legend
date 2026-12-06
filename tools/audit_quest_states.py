r"""State-machine audit of the quest lines: for every state-like attribute (questTemp.State, questTemp.<flag>, quest.<id> string values, main_line ...)
lists the values that are SET but never READ (a dead end: nothing waits for it) and the values that are READ but never SET (unreachable branch).
Comments are stripped. Usage: python tools/audit_quest_states.py [attribute-regex]   (default: questTemp\\.State)
Heuristic: a value counts as read when it appears in a comparison (== / !=) with that attribute, or in a case label next to a switch over it."""
import os, re, sys, collections

root = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'addon', 'merged', 'PROGRAM')
attr = sys.argv[1] if len(sys.argv) > 1 else r'questTemp\.State'


def strip(t):
    t = re.sub(r'/\*.*?\*/', '', t, flags=re.S)
    return re.sub(r'//[^\n]*', '', t)


sets = collections.defaultdict(set)
reads = collections.defaultdict(set)
cases = collections.defaultdict(set)   # case labels of a switch over the attribute (also dialog node names: used only to decide that a SET value is read)
for d, _, fs in os.walk(root):
    for f in fs:
        if not f.endswith(('.c', '.h')):
            continue
        p = os.path.join(d, f)
        t = strip(open(p, encoding='cp1251', errors='replace').read())
        rel = os.path.relpath(p, root).replace(chr(92), '/')
        for m in re.finditer(r'(?i)\b(?:\w+\.)*' + attr + r'\s*=\s*"([^"]*)"', t):
            sets[m.group(1)].add(rel)
        for m in re.finditer(r'(?i)\b(?:\w+\.)*' + attr + r'\s*[!=]=\s*"([^"]*)"', t):
            reads[m.group(1)].add(rel)
        for m in re.finditer(r'(?i)"([^"]*)"\s*[!=]=\s*(?:\w+\.)*' + attr + r'\b', t):
            reads[m.group(1)].add(rel)
        if re.search(r'(?i)switch\s*\(\s*(?:\w+\.)*' + attr + r'\s*\)', t):   # the case labels of a switch over the attribute are reads too
            for m in re.finditer(r'case\s+"([^"]*)"\s*:', t):
                cases[m.group(1)].add(rel)

print('attribute:', attr)
print('values set:', len(sets), ' values read:', len(reads))
print()
print('SET but never READ (nothing waits for the value):')
for v in sorted(sets, key=str.lower):
    if v not in reads and v not in cases:
        print('  %-48s set in %s' % (v, sorted(sets[v])[0]))
print()
print('READ but never SET (the branch is unreachable):')
for v in sorted(reads, key=str.lower):
    if v not in sets:
        print('  %-48s read in %s' % (v, sorted(reads[v])[0]))
