#!/usr/bin/env python3
"""Generates the application icon set (PNG sizes for the hicolor theme, .ico for Windows).

The drawing mirrors Services/AppIcons.cs: a rounded green square with a white phone outline,
so the launcher icon, the taskbar icon and the tray icon look the same.

Usage:
    python3 tools/make_icons.py            # writes packaging/icons/*.png and packaging/icons/app.ico
"""

from __future__ import annotations

import sys
from pathlib import Path

from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "packaging" / "icons"

# Colors of the default skin accent (Linux Mint green) as used by AppIcons.Colored.
BACKGROUND = (0x6B, 0xAF, 0x32, 255)
GLYPH = (255, 255, 255, 255)

SIZES = (16, 22, 24, 32, 48, 64, 96, 128, 256, 512)


def draw(size: int) -> Image.Image:
    """Draws the icon at the given size, in 24×24 units scaled to the canvas."""
    # Supersampling: draw 4× larger, then downsample for smooth edges.
    scale = size / 24.0
    canvas = int(size * 4)
    unit = canvas / 24.0

    image = Image.new("RGBA", (canvas, canvas), (0, 0, 0, 0))
    draw_ctx = ImageDraw.Draw(image)

    # Rounded background: inset 2 units, corner radius 12 units (as in AppIcons.Create).
    inset = 2 * unit
    radius = 12 * unit
    draw_ctx.rounded_rectangle(
        (inset, inset, canvas - inset, canvas - inset),
        radius=radius,
        fill=BACKGROUND,
    )

    # Phone body: rounded rectangle 8..16 × 3..21 with radius 2.
    stroke = max(1, int(round(1.6 * unit)))
    draw_ctx.rounded_rectangle(
        (8 * unit, 3 * unit, 16 * unit, 21 * unit),
        radius=2 * unit,
        outline=GLYPH,
        width=stroke,
    )

    # Screen: rounded rectangle 8..16 × 5..17.
    draw_ctx.rounded_rectangle(
        (8 * unit, 5 * unit, 16 * unit, 17 * unit),
        radius=1 * unit,
        outline=GLYPH,
        width=stroke,
    )

    # Home button: small square 11.5..12.5 × 19.5..20.5.
    draw_ctx.rectangle(
        (11.5 * unit, 19.5 * unit, 12.5 * unit, 20.5 * unit),
        fill=GLYPH,
    )

    return image.resize((size, size), Image.LANCZOS)


def main() -> int:
    OUT.mkdir(parents=True, exist_ok=True)

    for size in SIZES:
        path = OUT / f"adb-phone-explorer-{size}.png"
        draw(size).save(path)
        print(f"wrote {path.relative_to(ROOT)}")

    # Windows icon: all sizes in one .ico file.
    frames = [draw(size) for size in (16, 24, 32, 48, 64, 128, 256)]
    ico = OUT / "adb-phone-explorer.ico"
    frames[-1].save(ico, format="ICO", sizes=[(s, s) for s in (16, 24, 32, 48, 64, 128, 256)])
    print(f"wrote {ico.relative_to(ROOT)}")

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
