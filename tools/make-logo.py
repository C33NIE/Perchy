"""
Draws the Perchy logo: a bold cream P with an amber dot in its bowl, on a deep ink tile.

  python tools/make-logo.py            (from the repo root; needs Pillow)

Writes Assets/logo.png (512 px), Assets/logo.ico (16-256 px), Assets/logo.svg,
and Perchy.Desktop/Assets/tray.png (a black silhouette for the Mac menu bar).
Everything is drawn on a 256-unit grid, rendered 4x larger and scaled down so edges stay clean.
"""
import os
from PIL import Image, ImageDraw

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
INK_TOP, INK_BOTTOM = (38, 42, 58), (20, 22, 31)
CREAM = (244, 239, 228)
AMBER = (240, 176, 84)

# ── geometry, in 256 units ─────────────────────────────────────────────
TILE = (16, 16, 240, 240, 58)        # x0, y0, x1, y1, corner radius
STROKE = 27                          # weight of the P
STEM_X, TOP, BOTTOM = 77, 63, 197    # left edge of the stem, top of the P, bottom of the stem
BOWL = 110                           # outer diameter of the bowl
DOT_R = 12.5                         # the amber dot in the bowl


def draw(size, tile=True, silhouette=None):
    """silhouette=(r,g,b,a) draws the mark in one colour with no tile (the Mac menu-bar icon)."""
    S = size * 4
    k = S / 256
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))

    if tile:
        x0, y0, x1, y1, r = TILE
        grad = Image.new("RGBA", (S, S))
        gd = ImageDraw.Draw(grad)
        for y in range(S):
            f = y / S
            gd.line([(0, y), (S, y)], fill=tuple(int(INK_TOP[i] * (1 - f) + INK_BOTTOM[i] * f) for i in range(3)) + (255,))
        mask = Image.new("L", (S, S), 0)
        ImageDraw.Draw(mask).rounded_rectangle([x0 * k, y0 * k, x1 * k, y1 * k], r * k, fill=255)
        img.paste(grad, (0, 0), mask)

    fg = silhouette or CREAM + (255,)
    dot = silhouette or AMBER + (255,)
    # the P is drawn as one mask so its overlapping parts join without seams
    m = Image.new("L", (S, S), 0)
    md = ImageDraw.Draw(m)
    bx0, by0 = STEM_X, TOP
    bx1, by1 = STEM_X + BOWL, TOP + BOWL
    md.ellipse([bx0 * k, by0 * k, bx1 * k, by1 * k], fill=255)
    md.ellipse([(bx0 + STROKE) * k, (by0 + STROKE) * k, (bx1 - STROKE) * k, (by1 - STROKE) * k], fill=0)
    md.rectangle([STEM_X * k, TOP * k, (STEM_X + STROKE) * k, (BOTTOM - STROKE / 2) * k], fill=255)   # stem, square at the top
    md.ellipse([STEM_X * k, (BOTTOM - STROKE) * k, (STEM_X + STROKE) * k, BOTTOM * k], fill=255)     # rounded foot
    img.paste(Image.new("RGBA", (S, S), fg), (0, 0), m)

    cx, cy = STEM_X + BOWL / 2, TOP + BOWL / 2
    ImageDraw.Draw(img).ellipse([(cx - DOT_R) * k, (cy - DOT_R) * k, (cx + DOT_R) * k, (cy + DOT_R) * k], fill=dot)
    return img.resize((size, size), Image.LANCZOS)


def svg():
    x0, y0, x1, y1, r = TILE
    hexc = lambda c: "#%02X%02X%02X" % c
    cx, cy, R = STEM_X + BOWL / 2, TOP + BOWL / 2, BOWL / 2 - STROKE / 2
    sx = STEM_X + STROKE / 2
    return f'''<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256" width="256" height="256">
  <defs>
    <linearGradient id="ink" x1="0" y1="0" x2="0" y2="1">
      <stop offset="0" stop-color="{hexc(INK_TOP)}"/><stop offset="1" stop-color="{hexc(INK_BOTTOM)}"/>
    </linearGradient>
  </defs>
  <rect x="{x0}" y="{y0}" width="{x1 - x0}" height="{y1 - y0}" rx="{r}" fill="url(#ink)"/>
  <circle cx="{cx}" cy="{cy}" r="{R}" fill="none" stroke="{hexc(CREAM)}" stroke-width="{STROKE}"/>
  <rect x="{STEM_X}" y="{TOP}" width="{STROKE}" height="{BOTTOM - TOP - STROKE / 2}" fill="{hexc(CREAM)}"/>
  <circle cx="{sx}" cy="{BOTTOM - STROKE / 2}" r="{STROKE / 2}" fill="{hexc(CREAM)}"/>
  <circle cx="{cx}" cy="{cy}" r="{DOT_R}" fill="{hexc(AMBER)}"/>
</svg>
'''


if __name__ == "__main__":
    assets = os.path.join(ROOT, "Assets")
    draw(512).save(os.path.join(assets, "logo.png"))
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    frames = {s: draw(s) for s in sizes}
    frames[256].save(os.path.join(assets, "logo.ico"), sizes=[(s, s) for s in sizes],
                     append_images=[frames[s] for s in sizes if s != 256])
    with open(os.path.join(assets, "logo.svg"), "w", encoding="utf-8") as f:
        f.write(svg())
    draw(44, tile=False, silhouette=(0, 0, 0, 255)).save(os.path.join(ROOT, "Perchy.Desktop", "Assets", "tray.png"))
    print("wrote Assets/logo.png, logo.ico, logo.svg and Perchy.Desktop/Assets/tray.png")
