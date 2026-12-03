"""Render the plugin icon as a PNG with Pillow (no SVG rasterizer available).

Reproduces icon.svg at 512x512: ladder-logic rails, one normally-open
contact rung, one coil rung. Run once from the repository root when the mark
changes:  python scripts/render-icon.py
"""

from pathlib import Path

from PIL import Image, ImageDraw

OUT = Path(__file__).resolve().parent.parent / "assets" / "icon.png"

S = 512
SCALE = S / 36.0


def p(x: float, y: float) -> tuple[float, float]:
    return (x * SCALE, y * SCALE)


img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
d = ImageDraw.Draw(img)

NAVY = (31, 58, 95, 255)
ORANGE = (194, 65, 12, 255)
W = round(2 * SCALE)

# Two power rails.
d.line([p(7, 7), p(7, 29)], fill=NAVY, width=W)
d.line([p(29, 7), p(29, 29)], fill=NAVY, width=W)

# Rung 1: normally-open contact (two vertical plates) between the rails.
d.line([p(7, 13.5), p(12, 13.5)], fill=NAVY, width=W)
d.line([p(12, 10.5), p(12, 16.5)], fill=NAVY, width=W)
d.line([p(16, 10.5), p(16, 16.5)], fill=NAVY, width=W)
d.line([p(16, 13.5), p(29, 13.5)], fill=NAVY, width=W)

# Rung 2: coil (the open arc pair ladder diagrams use).
d.line([p(7, 22.5), p(14, 22.5)], fill=NAVY, width=W)
d.line([p(22, 22.5), p(29, 22.5)], fill=NAVY, width=W)

r = 4 * SCALE
cx_left, cx_right = 14 * SCALE, 22 * SCALE
cy = 22.5 * SCALE
d.arc([cx_left - r, cy - r, cx_left + r, cy + r], start=90, end=270, fill=ORANGE, width=W)
d.arc([cx_right - r, cy - r, cx_right + r, cy + r], start=270, end=90, fill=ORANGE, width=W)

OUT.parent.mkdir(parents=True, exist_ok=True)
img.save(OUT, "PNG")
print(f"wrote {OUT.relative_to(OUT.parent.parent)} ({img.size[0]}x{img.size[1]})")
