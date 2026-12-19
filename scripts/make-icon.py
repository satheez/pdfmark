# Draws assets/AppIcon.png, the Pdfmark logo: a white page with lines of text and a folded corner,
# a second page behind it, and a ribbon bookmark (the "mark") on a crimson-to-amber tile.
# Needs Pillow and NumPy.
#   python3 scripts/make-icon.py assets/AppIcon.png
import sys

import numpy as np
from PIL import Image, ImageChops, ImageDraw, ImageFilter

K = 4
S = 1024 * K
STOPS = [(0, (136, 19, 55)), (0.42, (225, 29, 72)), (0.78, (249, 115, 22)), (1, (251, 191, 36))]


def grad(size, ax=0.5, ay=0.5, stops=STOPS):
    w, h = size
    y, x = np.mgrid[0:h, 0:w].astype(np.float32)
    t = x / w * ax + y / h * ay
    out = np.zeros((h, w, 3), np.float32)
    for j in range(len(stops) - 1):
        t0, c0 = stops[j]
        t1, c1 = stops[j + 1]
        u = np.clip((t - t0) / (t1 - t0), 0, 1)[..., None]
        sel = ((t >= t0) & (t <= t1))[..., None]
        out = np.where(sel, np.array(c0) + (np.array(c1) - np.array(c0)) * u, out)
    return Image.fromarray(out.astype(np.uint8), "RGB")


def solid(mask, color, alpha=255):
    layer = Image.new("RGBA", (S, S), color + (255,))
    layer.putalpha(mask.point(lambda v: v * alpha // 255))
    return layer


def shadow(mask, blur, dy, strength, color=(60, 0, 20)):
    layer = Image.new("RGBA", (S, S), color + (0,))
    layer.putalpha(mask.point(lambda v: int(v * strength)))
    return ImageChops.offset(layer.filter(ImageFilter.GaussianBlur(blur)), 0, dy)


def page_mask(x0, y0, x1, y1, fold, radius):
    """A page with rounded corners and the top-right corner cut off for the fold."""
    m = Image.new("L", (S, S), 0)
    d = ImageDraw.Draw(m)
    d.rounded_rectangle([x0, y0, x1, y1], radius=radius, fill=255)
    d.polygon([(x1 - fold, y0 - 2), (x1 + 2, y0 - 2), (x1 + 2, y0 + fold)], fill=0)
    return m


# The tile: a rounded square with a soft light at the top.
m, R = 100 * K, 186 * K
tile = Image.new("L", (S, S), 0)
ImageDraw.Draw(tile).rounded_rectangle([m, m, S - m, S - m], radius=R, fill=255)
icon = Image.new("RGBA", (S, S), (0, 0, 0, 0))
icon.alpha_composite(shadow(tile, 26 * K, 18 * K, 0.42))
icon.paste(grad((S, S), 0.4, 0.6), (0, 0), tile)
light = Image.new("L", (S, S), 0)
ImageDraw.Draw(light).ellipse([m - 260 * K, m - 620 * K, S - m + 260 * K, S // 2 - 20 * K], fill=50)
light = ImageChops.multiply(light.filter(ImageFilter.GaussianBlur(70 * K)), tile)
icon.alpha_composite(solid(light, (255, 255, 255)))

# The page behind, turned a little.
pw, ph, fold, rad = 470 * K, 600 * K, 120 * K, 34 * K
cx, cy = S // 2 + 20 * K, S // 2 + 10 * K
x0, y0 = cx - pw // 2, cy - ph // 2
back = page_mask(x0, y0, x0 + pw, y0 + ph, fold, rad).rotate(-9, resample=Image.BICUBIC, center=(cx, cy))
back = ImageChops.offset(back, 56 * K, -14 * K)
icon.alpha_composite(shadow(back, 18 * K, 12 * K, 0.35))
icon.alpha_composite(solid(back, (255, 228, 230), 215))

# The front page.
x0, y0 = cx - pw // 2 - 40 * K, cy - ph // 2
front = page_mask(x0, y0, x0 + pw, y0 + ph, fold, rad)
icon.alpha_composite(shadow(front, 22 * K, 16 * K, 0.45))
icon.alpha_composite(solid(front, (255, 255, 255)))

# The folded corner.
x1 = x0 + pw
corner = Image.new("L", (S, S), 0)
ImageDraw.Draw(corner).polygon([(x1 - fold, y0), (x1 - fold, y0 + fold), (x1, y0 + fold)], fill=255)
icon.alpha_composite(shadow(corner, 8 * K, 6 * K, 0.25))
icon.alpha_composite(solid(corner, (254, 205, 211)))

# Lines of text.
lines = Image.new("L", (S, S), 0)
d = ImageDraw.Draw(lines)
lx, lw, lh = x0 + 70 * K, pw - 140 * K, 26 * K
for i, frac in enumerate([0.55, 0.95, 0.8, 0.95, 0.6, 0.85]):
    y = y0 + 190 * K + i * 62 * K
    w = lw * frac if i else lw * 0.5
    d.rounded_rectangle([lx, y, lx + w, y + lh], radius=lh // 2, fill=255)
icon.alpha_composite(solid(lines, (226, 232, 240)))
title = Image.new("L", (S, S), 0)
ImageDraw.Draw(title).rounded_rectangle([lx, y0 + 100 * K, lx + lw * 0.55, y0 + 100 * K + 44 * K], radius=22 * K, fill=255)
icon.paste(grad((S, S), 1.0, 0.0), (0, 0), title)

# The ribbon bookmark hanging from the top of the page.
bw, bh = 120 * K, 300 * K
bx = x0 + pw - fold - bw - 40 * K
by = y0 - 34 * K
ribbon = Image.new("L", (S, S), 0)
ImageDraw.Draw(ribbon).polygon(
    [(bx, by), (bx + bw, by), (bx + bw, by + bh), (bx + bw // 2, by + bh - 70 * K), (bx, by + bh)], fill=255
)
icon.alpha_composite(shadow(ribbon, 14 * K, 10 * K, 0.45))
icon.paste(grad((S, S), 0.0, 1.0, [(0, (251, 191, 36)), (0.5, (249, 115, 22)), (1, (225, 29, 72))]), (0, 0), ribbon)

out = icon.resize((1024, 1024), Image.LANCZOS)
out.save(sys.argv[1] if len(sys.argv) > 1 else "assets/AppIcon.png")
