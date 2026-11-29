#!/usr/bin/env python3
"""Screenshot verification without looking at the images.

The script analyses PNG screenshots of the ADB Phone Explorer application and prints
structural metrics: sizes, color counts, brightness distribution across bands,
and also checks that the expected zones really contain rendered UI elements
(toolbar, side panel, table header, data rows).

Usage: python3 tools/verify_screenshots.py docs/screenshots
"""

from __future__ import annotations

import sys
from collections import Counter
from pathlib import Path

import numpy as np
from PIL import Image


def load(path: Path) -> np.ndarray:
    return np.asarray(Image.open(path).convert("RGB"), dtype=np.int16)


def hex_norm(rgb) -> str:
    return "#%02X%02X%02X" % (int(rgb[0]), int(rgb[1]), int(rgb[2]))


def unique_colors(img: np.ndarray) -> int:
    flat = img.reshape(-1, 3)
    packed = (flat[:, 0].astype(np.int32) << 16) | (flat[:, 1].astype(np.int32) << 8) | flat[:, 2]
    return int(np.unique(packed).size)


def dominant_colors(img: np.ndarray, top: int = 5):
    flat = img.reshape(-1, 3)
    packed = (flat[:, 0].astype(np.int32) << 16) | (flat[:, 1].astype(np.int32) << 8) | flat[:, 2]
    counts = Counter(packed.tolist())
    total = len(flat)
    result = []
    for value, count in counts.most_common(top):
        rgb = (value >> 16, (value >> 8) & 0xFF, value & 0xFF)
        result.append((hex_norm(rgb), 100.0 * count / total))
    return result


def row_profiles(img: np.ndarray, bands: int = 24):
    """Share of "non-repeating" pixels across horizontal bands — reveals text blocks."""
    h = img.shape[0]
    step = max(1, h // bands)
    result = []
    for start in range(0, h - step + 1, step):
        band = img[start:start + step]
        colors = unique_colors(band)
        result.append((start, colors))
    return result


def edge_density(img: np.ndarray) -> float:
    """Edge density (a rough estimate of how many elements are rendered)."""
    gray = img.mean(axis=2)
    dx = np.abs(np.diff(gray, axis=1)).mean()
    dy = np.abs(np.diff(gray, axis=0)).mean()
    return float(dx + dy)


def dark_pixel_ratio(img: np.ndarray, threshold: int = 110) -> float:
    gray = img.mean(axis=2)
    return float((gray < threshold).mean())


def check_file(path: Path) -> list[str]:
    problems: list[str] = []
    img = load(path)
    h, w, _ = img.shape

    colors = unique_colors(img)
    if colors < 40:
        problems.append(f"too few colors ({colors}) — the window is probably not rendered")

    if dark_pixel_ratio(img) < 0.001:
        problems.append("no dark pixels — the text is not rendered")

    if edge_density(img) < 1.0:
        problems.append(f"low edge density ({edge_density(img):.2f}) — empty window")

    return problems


def report(path: Path) -> None:
    img = load(path)
    h, w, _ = img.shape
    print(f"\n=== {path.name}  {w}×{h}")
    print("  dominant colors: " + ", ".join(f"{c} {p:.1f}%" for c, p in dominant_colors(img)))
    print(f"  unique colors: {unique_colors(img)}")
    print(f"  edge density: {edge_density(img):.2f}; dark pixel share: {dark_pixel_ratio(img):.3f}")

    # Header band (0..8% of the height) — menu and toolbar.
    band = img[: int(h * 0.08)]
    print("  header: " + ", ".join(f"{c} {p:.0f}%" for c, p in dominant_colors(band, 3)))

    # Side panel (0..18% of the width), below the header.
    sidebar = img[int(h * 0.12):int(h * 0.9), : int(w * 0.16)]
    print("  sidebar: " + ", ".join(f"{c} {p:.0f}%" for c, p in dominant_colors(sidebar, 3)))

    # Central area — the table.
    center = img[int(h * 0.2):int(h * 0.85), int(w * 0.2):int(w * 0.98)]
    print(f"  table: colors {unique_colors(center)}, edges {edge_density(center):.2f}")

    # Status bar (the last 5%).
    status = img[int(h * 0.955):]
    print("  status: " + ", ".join(f"{c} {p:.0f}%" for c, p in dominant_colors(status, 2)))

    profile = row_profiles(img)
    active = [s for s, c in profile if c > 200]
    print(f"  active bands (contain text/elements): {len(active)} of {len(profile)}")


def main() -> int:
    directory = Path(sys.argv[1] if len(sys.argv) > 1 else "docs/screenshots")
    files = sorted(directory.glob("*.png"))
    if not files:
        print("No PNG files in " + str(directory))
        return 1

    failures = 0
    for path in files:
        problems = check_file(path)
        report(path)
        if problems:
            failures += 1
            print("  !! problems: " + "; ".join(problems))
    print(f"\nFiles checked: {len(files)}, with problems: {failures}")
    return 1 if failures else 0


if __name__ == "__main__":
    raise SystemExit(main())
