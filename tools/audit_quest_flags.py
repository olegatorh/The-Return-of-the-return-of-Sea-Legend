r"""Per quest flag (quest.<name> / questTemp.<name> with a string value) lists the values the scripts set and the values they read, for flags whose name matches a regex.
A flag that is set and never read (or read and never set) marks a broken or unfinished step. Comments are stripped.
Usage: python tools/audit_quest_flags.py [name-regex]   (default: Story_\w+)"""
import os, re, sys, collections
root = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'addon', 'merged', 'PROGRAM')
pat = sys.argv[1] if len(sys.argv) > 1 else r'Story_\w+'
def strip(t):
    t = re.sub(r'/\*.*?\*/', '', t, flags=re.S)
    return re.sub(r'//[^\n]*', '', t)
sets = collections.defaultdict(lambda: collections.defaultdict(set)); reads = collections.defaultdict(lambda: collections.defaultdict(set))
for d, _, fs in os.walk(root):
    for f in fs:
        if not f.endswith(('.c', '.h')): continue
        p = os.path.join(d, f)
        t = strip(open(p, encoding='cp1251', errors='replace').read())
        rel = os.path.basename(p)
        for m in re.finditer(r'(?i)\bquest(?:Temp)?\.(' + pat + r')\s*=\s*"([^"]*)"', t): sets[m.group(1).lower()][m.group(2)].add(rel)
        for m in re.finditer(r'(?i)\bquest(?:Temp)?\.(' + pat + r')\s*[!=]=\s*"([^"]*)"', t): reads[m.group(1).lower()][m.group(2)].add(rel)
        for m in re.finditer(r'(?i)CheckAttribute\([^;]*?quest(?:Temp)?\.(' + pat + r')\s*"', t): reads[m.group(1).lower()]['<exists>'].add(rel)
for n in sorted(set(sets) | set(reads)):
    s, r = sets[n], reads[n]
    bad = [v for v in s if v not in r and '<exists>' not in r]
    bad2 = [v for v in r if v != '<exists>' and v not in s]
    flag = ('  SET-NEVER-READ: ' + ','.join(bad) if bad else '') + ('  READ-NEVER-SET: ' + ','.join(bad2) if bad2 else '')
    print('%-34s set:%s read:%s%s' % (n, '/'.join('%s@%s' % (v, ','.join(sorted(fs))[:30]) for v, fs in s.items()) or '-', '/'.join(r) or '-', flag))
