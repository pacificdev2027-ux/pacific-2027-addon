"""Compare JSON key paths between the core's campaigns (union) and the Pacific 2027 fork campaign.

Usage: python -I schema_diff.py <fork campaign.json> <core campaign.json> [<core campaign.json> ...]
List items are merged, so a path like forces[].ships[].key covers every element.
"""
import json
import sys
from collections import defaultdict


def paths(node, prefix, out, sample):
    if isinstance(node, dict):
        for k, v in node.items():
            p = f"{prefix}.{k}" if prefix else k
            out[p].add(type(v).__name__)
            sample.setdefault(p, v)
            paths(v, p, out, sample)
    elif isinstance(node, list):
        for v in node:
            paths(v, prefix + "[]", out, sample)


def load(path):
    with open(path, encoding="utf-8-sig") as f:
        return json.load(f)


def short(v):
    s = json.dumps(v, ensure_ascii=False)
    return s if len(s) <= 70 else s[:67] + "..."


def main():
    fork_path, core_paths = sys.argv[1], sys.argv[2:]
    fork, fork_s = defaultdict(set), {}
    paths(load(fork_path), "", fork, fork_s)
    core, core_s = defaultdict(set), {}
    for p in core_paths:
        paths(load(p), "", core, core_s)

    shared_tops = sorted({p.split(".")[0].split("[")[0] for p in fork} & {p.split(".")[0].split("[")[0] for p in core})
    print("### Shared sections: sub-key differences")
    for top in shared_tops:
        f = {p for p in fork if p.split(".")[0].split("[")[0] == top}
        c = {p for p in core if p.split(".")[0].split("[")[0] == top}
        # ignore dictionary-keyed maps (ids as keys) by collapsing paths deeper than 4 levels
        only_f, only_c = sorted(f - c), sorted(c - f)
        typed = sorted(p for p in f & c if fork[p] != core[p] and not ({"int", "float"} >= (fork[p] | core[p])))
        if not (only_f or only_c or typed):
            continue
        print(f"\n## {top}")
        for p in only_f[:40]:
            print(f"  FORK ONLY  {p} = {short(fork_s[p])}")
        if len(only_f) > 40:
            print(f"  ... {len(only_f) - 40} more fork-only paths")
        for p in only_c[:40]:
            print(f"  CORE ONLY  {p} = {short(core_s[p])}")
        if len(only_c) > 40:
            print(f"  ... {len(only_c) - 40} more core-only paths")
        for p in typed:
            print(f"  TYPE       {p}: fork {sorted(fork[p])} core {sorted(core[p])}")


if __name__ == "__main__":
    main()
