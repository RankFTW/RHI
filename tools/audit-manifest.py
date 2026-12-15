#!/usr/bin/env python3
"""Audits manifest-v2.json (or a specified manifest path) for redundant entries:
  - normalized duplicates (trademark symbols, curly apostrophes, dashes, casing)
  - boilerplate WIP Luma installWarnings (now derived in code)
  - boilerplate UE-Extended / RE Framework gameNotes (now derived in code)
  - entry counts per top-level field

Usage:
    python tools/audit-manifest.py [manifest-v2.json]
"""

import collections
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent


def norm(s: str) -> str:
    s = re.sub(r"[\u2122\u00ae\u00a9]", "", s)
    s = s.replace("\u2019", "'").replace("\u2018", "'").replace("\u2013", "-").replace("\u2014", "-")
    return re.sub(r"\s+", " ", s).strip().lower()


def audit(path: Path) -> int:
    data = json.loads(path.read_text(encoding="utf-8"))
    issues = 0
    total_entries = 0
    counts = []

    for k, v in data.items():
        if k.startswith("_"):
            continue
        if isinstance(v, dict):
            counts.append((len(v), k))
            total_entries += len(v)
            g = collections.defaultdict(list)
            for kk in v:
                g[norm(kk)].append(kk)
            for nk, ks in g.items():
                if len(ks) > 1:
                    print(f"[DUP] {k}: {ks}")
                    issues += len(ks) - 1
        elif isinstance(v, list):
            counts.append((len(v), k))
            total_entries += len(v)
            if v and isinstance(v[0], str):
                g = collections.defaultdict(list)
                for kk in v:
                    g[norm(kk)].append(kk)
                for nk, ks in g.items():
                    if len(ks) > 1:
                        print(f"[DUP] {k}: {ks}")
                        issues += len(ks) - 1

    for g, warns in data.get("installWarnings", {}).items():
        if isinstance(warns, dict) and "luma" in warns and "unreleased" in warns["luma"].lower():
            print(f"[BOILERPLATE] installWarnings.{g}.luma (WIP Luma warning is now derived in code)")
            issues += 1

    for g, entry in data.get("gameNotes", {}).items():
        if isinstance(entry, dict) and not entry.get("notesUrl"):
            txt = entry.get("notes", "")
            if "Uses UE-Extended for HDR" in txt or "RE Framework" in txt:
                print(f"[BOILERPLATE] gameNotes.{g} (now derived in code)")
                issues += 1

    print(f"\n{path.name}: {total_entries} total entries across {len(counts)} fields, {issues} redundant item(s) flagged.")
    print("Top 15 largest fields:")
    for n, k in sorted(counts, reverse=True)[:15]:
        print(f"  {n:4d}  {k}")
    return 1 if issues > 0 else 0


if __name__ == "__main__":
    target = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "manifest-v2.json"
    sys.exit(audit(target))
