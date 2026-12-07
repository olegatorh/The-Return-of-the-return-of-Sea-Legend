"""Sum up the [textaudit] lines (game/TextAudit.cs, SEADOGS_TEXTAUDIT=1) of the tools/capture_ui.ps1 logs.
usage: python -I tools/text_audit.py [ui_shots folder] [--small 12]
Writes <folder>/text_audit.md: per view the font sizes in screen pixels (at the capture resolution), the texts smaller than --small px,
and every text that runs out of its box (W wider than its box, H more lines than fit, C cut by the label itself, S scrolls).
Prints a short summary."""
import os, re, sys, collections

args = [a for a in sys.argv[1:] if not a.startswith("--")]
folder = args[0] if args else os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "ui_shots")
small = 12.0
if "--small" in sys.argv:
    small = float(sys.argv[sys.argv.index("--small") + 1])

line_re = re.compile(r'^\[textaudit\] (\w+) \| (.*?) \| (\d+) \| ([\d.]+) \| (\d+)x(\d+) \| (\d+)x(\d+) \| (\S+) \| "(.*)"$')
order = []
idx = os.path.join(folder, "index.tsv")
if os.path.exists(idx):
    with open(idx, encoding="utf-8-sig") as f:
        for row in f.read().splitlines()[1:]:
            order.append(row.split("\t")[0])
logs = os.path.join(folder, "logs")
views = order or sorted(x[:-4] for x in os.listdir(logs) if x.endswith(".log"))

out = ["# Text audit", "", f"Screen pixels at the capture resolution; small = under {small:g} px. Flags: W wider than its box, H more lines than fit, "
       "C cut by the label, S taller but scrolls.", ""]
total_over = 0
hist = collections.Counter()
for v in views:
    p = os.path.join(logs, v + ".log")
    if not os.path.exists(p):
        continue
    items = []
    overlaps = []
    with open(p, encoding="utf-8", errors="replace") as f:
        for ln in f:
            if ln.startswith("[textaudit] overlap | "):
                overlaps.append(ln[len("[textaudit] overlap | "):].rstrip("\n"))
                continue
            m = line_re.match(ln.rstrip("\n"))
            if m:
                kind, path, px, spx, bw, bh, nw, nh, flags, text = m.groups()
                items.append((kind, path, int(px), float(spx), int(bw), int(bh), int(nw), int(nh), flags, text))
    if not items:
        continue
    sizes = collections.Counter(round(i[3]) for i in items)
    hist.update(sizes)
    over = [i for i in items if i[8] not in ("-", "S")]
    tiny = [i for i in items if i[3] < small]
    total_over += len(over) + len(overlaps)
    out.append(f"## {v}: {len(items)} texts, sizes " + ", ".join(f"{s}px x{c}" for s, c in sorted(sizes.items())))
    for i in over:
        out.append(f"* **{i[8]}** {i[0]} `{i[1]}` {i[3]:.0f}px box {i[4]}x{i[5]} needs {i[6]}x{i[7]}: \"{i[9]}\"")
    for o in overlaps:
        out.append(f"* **overlap** {o}")
    for i in tiny:
        out.append(f"* small {i[3]:.1f}px {i[0]} `{i[1]}`: \"{i[9]}\"")
    out.append("")
    print(f"{v:16} texts {len(items):3}  sizes {min(sizes)}..{max(sizes)} px  overflow {len(over):2}  overlap {len(overlaps):2}  small {len(tiny):2}")
out.insert(4, "All views, texts per size: " + ", ".join(f"{s}px x{c}" for s, c in sorted(hist.items())) + "\n")
with open(os.path.join(folder, "text_audit.md"), "w", encoding="utf-8") as f:
    f.write("\n".join(out) + "\n")
print(f"overflowing texts: {total_over}; report {os.path.join(folder, 'text_audit.md')}")
