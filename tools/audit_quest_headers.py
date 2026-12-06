r"""Quest-book headers: for every SetQuestHeader id lists the script that opens it, whether CloseQuestHeader exists, how many AddQuestRecord steps are used
and whether the NPC dialog that opens it belongs to a character that is ever created (Dialog.Filename in Characters init / script code, or id in AddCharacter).
Usage: python tools/audit_quest_headers.py"""
import os, re, collections
root = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'addon', 'merged', 'PROGRAM')
def strip(t):
    t = re.sub(r'/\*.*?\*/', '', t, flags=re.S)
    return re.sub(r'//[^\n]*', '', t)
texts = {}
for d, _, fs in os.walk(root):
    for f in fs:
        if f.endswith(('.c', '.h')):
            p = os.path.join(d, f)
            texts[os.path.relpath(p, root).replace(chr(92), '/')] = strip(open(p, encoding='cp1251', errors='replace').read())
alltext = '\n'.join(v for k, v in texts.items() if not k.startswith('DIALOGS/'))
hdr = collections.defaultdict(set); close = set(); rec = collections.defaultdict(set)
for k, t in texts.items():
    for m in re.finditer(r'SetQuestHeader\(\s*"([^"]+)"', t): hdr[m.group(1)].add(k)
    for m in re.finditer(r'CloseQuestHeader\(\s*"([^"]+)"', t): close.add(m.group(1).lower())
    for m in re.finditer(r'AddQuestRecord\(\s*"([^"]+)"\s*,\s*"([^"]+)"', t): rec[m.group(1).lower()].add(m.group(2))
rows = []
for h, files in sorted(hdr.items(), key=lambda x: x[0].lower()):
    f = sorted(files)[0]
    npc = ''
    if f.startswith('DIALOGS/'):
        base = os.path.basename(f)
        # a character is created when some script gives it the id (the dialog file defaults to <id>_dialog.c)
        npcid = re.sub(r'_dialog\.c$', '', base)
        used = (re.search(r'\.id\s*=\s*"' + re.escape(npcid) + '"', alltext, re.I) is not None
                or re.search(re.escape(base), alltext, re.I) is not None
                or re.search(r'GetCharacterIndex\(\s*"' + re.escape(npcid) + '"', alltext, re.I) is not None)
        npc = 'NPC dialog ' + base + (' (character exists)' if used else ' (NO CHARACTER CREATED)')
    rows.append('%-34s %-8s steps:%-3d %s' % (h, 'closed' if h.lower() in close else 'OPEN', len(rec[h.lower()]), f if not npc else npc))
print('\n'.join(rows))
