#!/usr/bin/env python3
"""Localization catalog of ADB Phone Explorer.

The translation key is the original Russian string (it is also the fallback when no translation exists).
Data:
  docs/i18n/keys.json    — the full list of keys (accumulated automatically)
  docs/i18n/strings.json — Russian → English
  docs/i18n/de.json      — Russian → German
  docs/i18n/el.json      — Russian → Greek
  docs/i18n/es.json      — Russian → Spanish
  docs/i18n/fr.json      — Russian → French
  docs/i18n/it.json      — Russian → Italian
  docs/i18n/kk.json      — Russian → Kazakh
  docs/i18n/sr.json      — Russian → Serbian

Commands:
  python3 tools/i18n.py sync      # collect keys from the code, update keys.json, report the gaps
  python3 tools/i18n.py generate  # generate StringCatalog.g.cs (+ rewrite XAML literals)
  python3 tools/i18n.py new       # print a JSON list of keys without an English translation
"""

from __future__ import annotations

import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
APP = ROOT / "src" / "ADBPhoneExplorer.App"
CORE = ROOT / "src" / "ADBPhoneExplorer.Core"
VIEWS = APP / "Views"
I18N = ROOT / "docs" / "i18n"
KEYS_FILE = I18N / "keys.json"
CATALOG_OUT = CORE / "Localization" / "StringCatalog.g.cs"

CYRILLIC = re.compile(r"[А-Яа-яЁё]")
# XAML attributes that may still contain Russian literals.
XAML_ATTR = re.compile(
    r'(?P<pre>\b(?P<attr>Text|Header|Content|Watermark|ToolTip\.Tip|Title))="(?P<val>[^"{][^"]*)"'
)
# Usages in XAML after the rewrite.
XAML_TR = re.compile(r"loc:Tr\s+'(?P<val>(?:[^'\\]|\\.)*)'")
# Calls in C#.
CS_TR = re.compile(r'Loc\.T\(\s*"(?P<val>(?:[^"\\]|\\.)*)"')


def unescape(value: str) -> str:
    """Decodes C# escape sequences so the key matches the runtime string."""
    result = []
    i = 0
    mapping = {"n": "\n", "r": "\r", "t": "\t", "\\": "\\", '"': '"', "'": "'", "0": "\0"}
    while i < len(value):
        char = value[i]
        if char == "\\" and i + 1 < len(value):
            nxt = value[i + 1]
            result.append(mapping.get(nxt, nxt))
            i += 2
            continue
        result.append(char)
        i += 1
    return "".join(result)


def xaml_files() -> list[Path]:
    return sorted(VIEWS.glob("*.axaml"))


def cs_files() -> list[Path]:
    result = []
    for base in (APP, CORE):
        for path in base.rglob("*.cs"):
            if "obj" in path.parts or "bin" in path.parts:
                continue
            result.append(path)
    return sorted(result)


def load_keys() -> list[str]:
    if not KEYS_FILE.exists():
        return []
    return json.loads(KEYS_FILE.read_text())


def load_json(name: str) -> dict[str, str]:
    path = I18N / name
    return json.loads(path.read_text()) if path.exists() else {}


def scan_code() -> tuple[set[str], list[str]]:
    """Returns (keys found in the code, non-localized XAML literals)."""
    keys: set[str] = set()
    leftovers: list[str] = []

    for path in xaml_files():
        text = path.read_text()
        for match in XAML_TR.finditer(text):
            keys.add(unescape(match.group("val")))
        for match in XAML_ATTR.finditer(text):
            if CYRILLIC.search(match.group("val")):
                leftovers.append(f"{path.name}: {match.group('attr')}=\"{match.group('val')}\"")

    for path in cs_files():
        for line in path.read_text().split("\n"):
            stripped = line.lstrip()
            if stripped.startswith("//") or stripped.startswith("*"):
                continue  # comments are not UI strings
            for match in CS_TR.finditer(line):
                keys.add(unescape(match.group("val")))

    return keys, leftovers


def cmd_sync() -> int:
    code_keys, leftovers = scan_code()
    known = set(load_keys())
    all_keys = sorted(known | code_keys, key=str.lower)

    KEYS_FILE.write_text(json.dumps(all_keys, ensure_ascii=False, indent=1) + "\n")
    en = load_json("strings.json")
    de = load_json("de.json")
    el = load_json("el.json")
    es = load_json("es.json")
    fr = load_json("fr.json")
    it = load_json("it.json")
    kk = load_json("kk.json")
    sr = load_json("sr.json")

    print(f"Keys in the catalog: {len(all_keys)} (new from the code: {len(code_keys - known)})")
    print(f"  English:    {len(set(all_keys) & set(en))}/{len(all_keys)}")
    print(f"  German:     {len(set(all_keys) & set(de))}/{len(all_keys)}")
    print(f"  Greek:      {len(set(all_keys) & set(el))}/{len(all_keys)}")
    print(f"  Spanish:    {len(set(all_keys) & set(es))}/{len(all_keys)}")
    print(f"  French:     {len(set(all_keys) & set(fr))}/{len(all_keys)}")
    print(f"  Italian:    {len(set(all_keys) & set(it))}/{len(all_keys)}")
    print(f"  Kazakh:     {len(set(all_keys) & set(kk))}/{len(all_keys)}")
    print(f"  Serbian:    {len(set(all_keys) & set(sr))}/{len(all_keys)}")

    if leftovers:
        print(f"\nNon-localized XAML literals ({len(leftovers)}):")
        for item in leftovers:
            print("  " + item)

    return 0


def cmd_generate() -> int:
    code_keys, leftovers = scan_code()
    known = set(load_keys())
    all_keys = sorted(known | code_keys, key=str.lower)

    en = load_json("strings.json")
    de = load_json("de.json")
    el = load_json("el.json")
    es = load_json("es.json")
    fr = load_json("fr.json")
    it = load_json("it.json")
    kk = load_json("kk.json")
    sr = load_json("sr.json")

    lines = [
        "// <auto-generated>",
        "// Generated by python3 tools/i18n.py generate. Do not edit by hand:",
        "// change docs/i18n/*.json and regenerate the file.",
        "// </auto-generated>",
        "",
        "namespace ADBPhoneExplorer.Core.Localization;",
        "",
        "internal static class StringCatalog",
        "{",
        "    /// <summary>Catalog entries: the key (Russian text) and the translations.</summary>",
        "    internal static readonly (string Ru, string En, string De, string El, string Es, string Fr, string It, string Kk, string Sr)[] Entries =",
        "    {",
    ]

    def cs_string(value: str) -> str:
        return json.dumps(value, ensure_ascii=False)

    def translated(dictionary: dict[str, str], key: str, english: str) -> str:
        value = dictionary.get(key)
        return english if not value else value

    for key in all_keys:
        english = en.get(key, key)
        lines.append(
            f"        ({cs_string(key)}, {cs_string(english)}, "
            f"{cs_string(translated(de, key, english))}, {cs_string(translated(el, key, english))}, "
            f"{cs_string(translated(es, key, english))}, {cs_string(translated(fr, key, english))}, "
            f"{cs_string(translated(it, key, english))}, {cs_string(translated(kk, key, english))}, "
            f"{cs_string(translated(sr, key, english))}),"
        )

    lines += ["    };", "}", ""]
    CATALOG_OUT.parent.mkdir(parents=True, exist_ok=True)
    CATALOG_OUT.write_text("\n".join(lines))
    print(f"Catalog written: {CATALOG_OUT.relative_to(ROOT)} ({len(all_keys)} rows)")

    # Rewrite the remaining XAML literals (idempotent).
    replaced = 0
    for path in xaml_files():
        text = path.read_text()
        original = text
        quote = chr(39)
        escaped = chr(92) + quote

        def repl(match: re.Match[str]) -> str:
            nonlocal replaced
            value = match.group("val")
            if not CYRILLIC.search(value):
                return match.group(0)
            replaced += 1
            return f"{match.group('pre')}=\"{{loc:Tr '{value.replace(quote, escaped)}'}}\""

        text = XAML_ATTR.sub(repl, text)
        if text != original:
            path.write_text(text)

    print(f"XAML literals replaced: {replaced}")

    missing_en = [key for key in all_keys if key not in en]
    if missing_en:
        print(f"Warning: no English translation for {len(missing_en)} keys "
              "(the Russian text is used in the catalog):")
        for key in missing_en:
            print("  " + json.dumps(key, ensure_ascii=False))

    for name, dictionary in (("de", de), ("el", el), ("es", es), ("fr", fr),
                             ("it", it), ("kk", kk), ("sr", sr)):
        missing = [key for key in all_keys if key not in dictionary]
        if missing:
            print(f"Missing translations: {name} {len(missing)} (English is used)")

    if leftovers:
        print(f"Non-localized XAML literals: {len(leftovers)}")

    return 0


def cmd_new() -> int:
    """Prints a JSON list of keys that have no English translation."""
    code_keys, _ = scan_code()
    known = set(load_keys())
    all_keys = sorted(known | code_keys, key=str.lower)
    en = load_json("strings.json")
    print(json.dumps([key for key in all_keys if key not in en], ensure_ascii=False, indent=1))
    return 0


def main() -> int:
    command = sys.argv[1] if len(sys.argv) > 1 else "sync"
    if command == "sync":
        return cmd_sync()
    if command == "generate":
        return cmd_generate()
    if command == "new":
        return cmd_new()
    print("Commands: sync | generate | new", file=sys.stderr)
    return 2


if __name__ == "__main__":
    raise SystemExit(main())
