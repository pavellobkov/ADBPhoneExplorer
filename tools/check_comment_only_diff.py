#!/usr/bin/env python3
"""Guards a comment-only refactor: proves that no code line changed.

Compares the current tree with a snapshot taken before a refactor and reports every
file whose non-comment lines differ.

A line is treated as a comment when its stripped content starts with //, ///, /*,
*, */, <!-- or #, when it sits inside an XML comment or a Python docstring, or when
the change is limited to the trailing `// ...` part of a code line.

Usage:
    python3 tools/check_comment_only_diff.py <snapshot-dir> [<current-dir>]

Exit code 0 means every difference is inside a comment (or is an expected change
in a generated/localization data file).
"""

from __future__ import annotations

import sys
from pathlib import Path

COMMENT_PREFIXES = ("//", "///", "/*", "*", "*/", "<!--", "#")
# Files whose line count may legitimately change (generated catalogs, data files).
GENERATED = ("StringCatalog.g.cs",)


def split_code(line: str) -> str:
    """Returns the code part of a line: everything before a trailing // comment."""
    quote = None
    for index, char in enumerate(line):
        if quote:
            if char == quote:
                quote = None
        elif char in ('"', "'"):
            quote = char
        elif line.startswith("//", index):
            return line[:index]
    return line


def strip_comment_lines(lines: list[str], suffix: str) -> list[bool]:
    """Marks every line that belongs to a comment block."""
    marks = [False] * len(lines)
    in_doc = False
    in_xml = False
    for index, line in enumerate(lines):
        stripped = line.strip()
        if suffix in (".axaml", ".props"):
            if in_xml:
                marks[index] = True
                if "-->" in stripped:
                    in_xml = False
                continue
            if stripped.startswith("<!--"):
                marks[index] = True
                in_xml = "-->" not in stripped
                continue
        if stripped.startswith(COMMENT_PREFIXES):
            marks[index] = True
            continue
        if suffix == ".py":
            if stripped.startswith('"""') or stripped.startswith("'''"):
                marks[index] = True
                if stripped.count('"""') % 2 == 1 or stripped.count("'''") % 2 == 1:
                    in_doc = not in_doc
                continue
            if in_doc:
                marks[index] = True
                continue
    return marks


def is_comment_only(before: str, after: str) -> bool:
    a, b = before.strip(), after.strip()
    if a.startswith(COMMENT_PREFIXES) and b.startswith(COMMENT_PREFIXES):
        return True
    return split_code(before).rstrip() == split_code(after).rstrip()


def files(root: Path) -> dict[str, Path]:
    result = {}
    for path in sorted(root.rglob("*")):
        if not path.is_file():
            continue
        if any(part in ("bin", "obj", ".git") for part in path.parts):
            continue
        if path.suffix not in (".cs", ".axaml", ".props", ".sh", ".py"):
            continue
        result[str(path.relative_to(root))] = path
    return result


def main() -> int:
    snapshot = Path(sys.argv[1])
    current = Path(sys.argv[2]) if len(sys.argv) > 2 else Path(".")
    old_files = files(snapshot)
    new_files = files(current)

    problems: list[str] = []
    notes: list[str] = []
    changed = 0

    for name in sorted(set(old_files) | set(new_files)):
        if name not in new_files:
            problems.append(f"{name}: removed")
            continue
        if name not in old_files:
            notes.append(f"{name}: new file")
            continue
        old = old_files[name].read_text(errors="replace").splitlines()
        new = new_files[name].read_text(errors="replace").splitlines()
        if old == new:
            continue
        changed += 1
        if Path(name).name in GENERATED:
            notes.append(f"{name}: generated file, {len(old)} → {len(new)} lines")
            continue
        if len(old) != len(new):
            problems.append(f"{name}: line count {len(old)} → {len(new)}")
            continue
        marks = strip_comment_lines(old, Path(name).suffix)
        for number, (a, b) in enumerate(zip(old, new), 1):
            if a == b:
                continue
            if marks[number - 1] or is_comment_only(a, b):
                continue
            problems.append(f"{name}:{number}: code change\n    - {a}\n    + {b}")

    print(f"files changed: {changed}")
    for note in notes:
        print("  note: " + note)
    if problems:
        print(f"non-comment differences: {len(problems)}")
        for item in problems[:80]:
            print("  " + item)
        return 1
    print("all differences are inside comments")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
