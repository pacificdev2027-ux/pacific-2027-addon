"""Diff JSON-bound public fields of the campaign data classes between the fork and the core.

Usage: python -I class_diff.py <fork Core.Data dir> <core Core.Data dir>
Only lowercase public fields count (the campaign.json binding style); properties in PascalCase are computed.
"""
import os
import re
import sys

FIELD = re.compile(r"^\s*public\s+(?!static|const|override)([\w<>\[\],\.\? ]+?)\s+([a-z]\w*)\s*(?:;|=)", re.M)
CLASS = re.compile(r"\b(?:class|struct)\s+(\w+)")


def scan(folder):
    out = {}
    for name in os.listdir(folder):
        if not name.endswith(".cs"):
            continue
        text = open(os.path.join(folder, name), encoding="utf-8", errors="replace").read()
        m = CLASS.search(text)
        if m:
            out[m.group(1)] = {f: t.strip() for t, f in FIELD.findall(text)}
    return out


fork, core = scan(sys.argv[1]), scan(sys.argv[2])
print("Classes only in fork:", ", ".join(sorted(set(fork) - set(core))))
print()
for cls in sorted(set(fork) & set(core)):
    f, c = fork[cls], core[cls]
    only_f = sorted(set(f) - set(c))
    only_c = sorted(set(c) - set(f))
    retyped = sorted(k for k in set(f) & set(c) if f[k] != c[k])
    if only_f or only_c or retyped:
        print(f"## {cls}")
        if only_f:
            print("  fork only:", ", ".join(f"{k}:{f[k]}" for k in only_f))
        if only_c:
            print("  core only:", ", ".join(f"{k}:{c[k]}" for k in only_c))
        for k in retyped:
            print(f"  type: {k} fork {f[k]} / core {c[k]}")
