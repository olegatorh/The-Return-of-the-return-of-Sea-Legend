r"""Static chain check of the English quest line (no game start, seconds).
For every step N (2..12) the governor script moves `questTemp.CurQuestNumber` to a next number; the check lists, per step, which `-Quests` scenario of
run_tests.ps1 asserts that end number (`CurQuestNumber = "k"`) or the end state, so a step that no scenario proves to the end shows up as a gap.
Exit code 1 when a step has no scenario at all. Usage: python tools/test_quest_chain.py"""
import os, re, sys
here = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
rt = open(os.path.join(here, 'run_tests.ps1'), encoding='utf-8', errors='replace').read()
scen = {}
for m in re.finditer(r"Invoke-Godot\s+'(q_\w+)'(.*?)(?=\n\s*\$fail \+= Invoke-Godot|\Z)", rt, re.S):
    scen[m.group(1)] = m.group(2)
# scenarios generated in a foreach loop (name "q_eng6_$(...)"): the text of the loop up to the next comment line stands for the whole family
for m in re.finditer(r'"(q_\w+_)\$\(', rt):
    blk = rt[m.start():]
    cut = re.search(r'\n\s*#', blk)
    scen[m.group(1) + '*'] = blk[:cut.start()] if cut else blk
# step -> scenarios that drive it (by the scenario names of the step) and the number the step must hand over
steps = {1: ('q_albermal', 'q_engsea', 'q_eng1end_*'), 2: ('q_eng2',), 3: ('q_eng3', 'q_eng3late'), 4: ('q_eng4',), 5: ('q_eng5',), 6: ('q_eng6', 'q_eng6_*'), 7: ('q_eng7',),
         8: ('q_eng8', 'q_eng8sea'), 9: ('q_eng9', 'q_eng9sea'), 10: ('q_eng10',), 11: ('q_eng11',), 12: ('q_eng12',)}
handover = {1: 'empty', 2: '3', 3: '4', 4: '5', 5: '6', 6: '7', 7: '8', 8: '9', 9: '10', 10: '11', 11: '12', 12: '13'}
bad = 0
for n, names in steps.items():
    found = [s for s in names if s in scen]
    if not found:
        print('step %2d: NO SCENARIO %s' % (n, names)); bad += 1; continue
    want = handover[n]
    pat = 'State = "empty"' if want == 'empty' else 'CurQuestNumber = "%s"' % want
    proves = [s for s in found if pat in scen[s]]
    print('step %2d: scenarios %-22s end proof (%s): %s' % (n, ','.join(found), pat, ','.join(proves) if proves else 'MISSING (the scenario stops before the end of the step)'))
sys.exit(1 if bad else 0)
