#!/usr/bin/env python3
"""Generate the resource overlay for the repackaged "bee" client.

Outputs into  overlay/res (merged over the apktool-decoded resources):
  - new app icons (monoline bee)
  - dark variants (drawable-night) of the bitmap assets used by the UI
  - new splash wordmark
"""
import os
import shutil
import numpy as np
from PIL import Image, ImageDraw, ImageFont, ImageFilter
import cairosvg

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.abspath(os.path.join(HERE, "..", "overlay", "res"))
SRC_RES = os.environ.get("BEE_SRC_RES", "")  # decoded original res dir (for recolouring sources)

NAVY = (2, 0, 72)
WHITE = (255, 255, 255)
NIGHT_STROKE = (233, 236, 255)

BEE_PATHS = """
    <circle cx="54" cy="34.5" r="7.5"/>
    <path d="M 49 28.2 C 47 24.6 44.8 22.4 42.4 20.6"/>
    <circle cx="41" cy="19.6" r="1.5"/>
    <path d="M 59 28.2 C 61 24.6 63.2 22.4 65.6 20.6"/>
    <circle cx="67" cy="19.6" r="1.5"/>
    <path d="M 46.5 41.0 C 41 33.5 30 25.0 23.5 27.5 C 18.5 29.5 22.5 41.5 31 45.0 C 37 47.5 43 45.5 46.5 41.0 Z"/>
    <path d="M 61.5 41.0 C 67 33.5 78 25.0 84.5 27.5 C 89.5 29.5 85.5 41.5 77 45.0 C 71 47.5 65 45.5 61.5 41.0 Z"/>
    <path d="M 54 44.5 C 64 44.5 70 52 70 62 C 70 73 64 81 54 81 C 44 81 38 73 38 62 C 38 52 44 44.5 54 44.5 Z"/>
    <path d="M 39.6 58.5 C 45.5 63 62.5 63 68.4 58.5"/>
    <path d="M 41.2 68.5 C 47 73.5 61 73.5 66.8 68.5"/>
    <path d="M 54 81 L 54 85.5"/>
"""

# monoline variant (used on splash, stroke only)
BEE_SVG = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 108 108" width="{w}" height="{w}">
  <g transform="translate(54 53) scale({scale}) translate(-54 -53)" fill="none" stroke="{color}" stroke-width="2.8" stroke-linecap="round" stroke-linejoin="round">
    <circle cx="54" cy="34.5" r="7.5"/>
    <path d="M 49 28.2 C 47 24.6 44.8 22.4 42.4 20.6"/>
    <circle cx="41" cy="19.6" r="1.5"/>
    <path d="M 59 28.2 C 61 24.6 63.2 22.4 65.6 20.6"/>
    <circle cx="67" cy="19.6" r="1.5"/>
    <path d="M 46.5 41.0 C 41 33.5 30 25.0 23.5 27.5 C 18.5 29.5 22.5 41.5 31 45.0 C 37 47.5 43 45.5 46.5 41.0 Z"/>
    <path d="M 61.5 41.0 C 67 33.5 78 25.0 84.5 27.5 C 89.5 29.5 85.5 41.5 77 45.0 C 71 47.5 65 45.5 61.5 41.0 Z"/>
    <path d="M 54 44.5 C 64 44.5 70 52 70 62 C 70 73 64 81 54 81 C 44 81 38 73 38 62 C 38 52 44 44.5 54 44.5 Z"/>
    <path d="M 39.6 58.5 C 45.5 63 62.5 63 68.4 58.5"/>
    <path d="M 41.2 68.5 C 47 73.5 61 73.5 66.8 68.5"/>
    <path d="M 54 81 L 54 85.5"/>
  </g>
</svg>"""

# filled variant: brand colours restored (navy lines + yellow fills), used for the app icon / splash mark
BEE_FILLED_SVG = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 108 108" width="{w}" height="{w}">
  <g transform="translate(54 53) scale({scale}) translate(-54 -53)" stroke="{line}" stroke-width="2.8" stroke-linejoin="round" stroke-linecap="round">
    <path d="M 46.5 41.0 C 41 33.5 30 25.0 23.5 27.5 C 18.5 29.5 22.5 41.5 31 45.0 C 37 47.5 43 45.5 46.5 41.0 Z" fill="{wing}"/>
    <path d="M 61.5 41.0 C 67 33.5 78 25.0 84.5 27.5 C 89.5 29.5 85.5 41.5 77 45.0 C 71 47.5 65 45.5 61.5 41.0 Z" fill="{wing}"/>
    <path d="M 54 44.5 C 64 44.5 70 52 70 62 C 70 73 64 81 54 81 C 44 81 38 73 38 62 C 38 52 44 44.5 54 44.5 Z" fill="{fill}"/>
    <path d="M 39.6 58.5 C 45.5 63 62.5 63 68.4 58.5" fill="none"/>
    <path d="M 41.2 68.5 C 47 73.5 61 73.5 66.8 68.5" fill="none"/>
    <path d="M 54 81 L 54 85.5" fill="none"/>
    <circle cx="54" cy="34.5" r="7.5" fill="{fill}"/>
    <circle cx="41" cy="19.6" r="1.9" fill="{fill}" stroke-width="2.2"/>
    <circle cx="67" cy="19.6" r="1.9" fill="{fill}" stroke-width="2.2"/>
    <path d="M 49 28.2 C 47 24.6 44.8 22.4 42.4 20.6" fill="none"/>
    <path d="M 59 28.2 C 61 24.6 63.2 22.4 65.6 20.6" fill="none"/>
  </g>
</svg>"""


def ensure(path):
    os.makedirs(path, exist_ok=True)


def svg_png(svg, out, w, h=None, bg=None):
    ensure(os.path.dirname(out))
    cairosvg.svg2png(bytestring=svg.encode("utf-8"), write_to=out, output_width=w, output_height=h or w,
                     background_color=bg)


def rounded_mask(size, radius):
    m = Image.new("L", (size * 4, size * 4), 0)
    d = ImageDraw.Draw(m)
    d.rounded_rectangle([0, 0, size * 4 - 1, size * 4 - 1], radius=radius * 4, fill=255)
    return m.resize((size, size), Image.LANCZOS)


def circle_mask(size):
    m = Image.new("L", (size * 4, size * 4), 0)
    d = ImageDraw.Draw(m)
    d.ellipse([0, 0, size * 4 - 1, size * 4 - 1], fill=255)
    return m.resize((size, size), Image.LANCZOS)


ART_DIR = os.path.abspath(os.path.join(HERE, "..", "art"))


def load_i(name):
    return Image.open(os.path.join(ART_DIR, name)).convert("RGB")


def make_icons():
    """App icon: the big portrait artwork (head.png)."""
    head = load_i("head.png")
    # adaptive icon foreground: full-bleed portrait, system mask crops the centre
    for dens, px in (("mdpi", 108), ("hdpi", 162), ("xhdpi", 216), ("xxhdpi", 324), ("xxxhdpi", 432)):
        head.resize((px, px), Image.LANCZOS).convert("RGBA").save(
            os.path.join(OUT, "mipmap-%s" % dens, "ic_launcher_foreground.png"))
    # legacy icons: rounded-square / round portrait
    for dens, px in (("mdpi", 48), ("hdpi", 72), ("xhdpi", 96), ("xxhdpi", 144), ("xxxhdpi", 192)):
        big = px * 4
        im = head.resize((big, big), Image.LANCZOS).convert("RGBA")
        sq = im.copy()
        sq.putalpha(rounded_mask(big, big * 0.22))
        sq.resize((px, px), Image.LANCZOS).save(os.path.join(OUT, "mipmap-%s" % dens, "ic_launcher.png"))
        rd = im.copy()
        rd.putalpha(circle_mask(big))
        rd.resize((px, px), Image.LANCZOS).save(os.path.join(OUT, "mipmap-%s" % dens, "ic_launcher_round.png"))


def make_logos():
    """In-app artwork stays the original coloured bee logo (night = indigo lift)."""
    for stale in ("drawable/logo.png", "drawable-night/honeybee.png"):
        p = os.path.join(OUT, stale)
        if os.path.exists(p):
            os.remove(p)


def make_bee_bg():
    """Main-page hero background: full-body light / dark artwork with soft
    feathered borders (padded by edge replication) so it melts into the page."""
    pad = 130
    for src_name, out_rel in (("full_light.png", "drawable/bee_bg.png"), ("full_dark.png", "drawable-night/bee_bg.png")):
        im = load_i(src_name)
        arr = np.array(im)
        arrp = np.pad(arr, ((pad, pad), (pad, pad), (0, 0)), mode="edge")
        h, w, _ = arrp.shape
        yy, xx = np.mgrid[0:h, 0:w].astype(np.float32)
        d = np.minimum(np.minimum(yy, h - 1 - yy), np.minimum(xx, w - 1 - xx))
        t = np.clip(d / pad, 0.0, 1.0)
        alpha = t * t * (3.0 - 2.0 * t)
        rgba = np.dstack([arrp, (alpha * 255).astype(np.uint8)])
        dst = os.path.join(OUT, out_rel)
        ensure(os.path.dirname(dst))
        Image.fromarray(rgba, "RGBA").save(dst)


def load_rgba(path):
    return np.array(Image.open(path).convert("RGBA"), dtype=np.float32)


def save_arr(arr, path):
    ensure(os.path.dirname(path))
    Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), "RGBA").save(path)


def recolor_line_art(src, dst, stroke_to):
    """Navy line colour -> light, keep the yellow fills."""
    a = load_rgba(src)
    r, g, b, al = a[..., 0], a[..., 1], a[..., 2], a[..., 3]
    mx = np.maximum(np.maximum(r, g), b)
    mn = np.minimum(np.minimum(r, g), b)
    is_navy = (b >= r) & (mx < 150) & (mx - mn < 140) & (al > 0)
    # keep yellow (high r,g, low b)
    is_yellow = (r > 170) & (g > 150) & (b < 140)
    m = is_navy & (~is_yellow)
    a[m, 0] = stroke_to[0]
    a[m, 1] = stroke_to[1]
    a[m, 2] = stroke_to[2]
    save_arr(a, dst)


def darken_pill(src, dst):
    """start.png: white/grey toggle -> dark toggle."""
    a = load_rgba(src)
    lum = (0.299 * a[..., 0] + 0.587 * a[..., 1] + 0.114 * a[..., 2]) / 255.0
    # source lum is ~0.88..1.0; map to 0.16..0.30
    t = np.clip((lum - 0.86) / 0.14, 0, 1)
    v = 0.155 + 0.135 * t
    a[..., 0] = v * 255 * 0.86
    a[..., 1] = v * 255 * 0.92
    a[..., 2] = v * 255 * 1.12
    # keep the soft drop shadow dark
    save_arr(a, dst)


def darken_paper(src, dst):
    """notice_bg.png / update_bg.png: bright kraft paper cards -> dark cards."""
    a = load_rgba(src)
    img = a[..., :3] / 255.0
    mx = img.max(axis=2)
    mn = img.min(axis=2)
    s = np.where(mx > 0, (mx - mn) / np.maximum(mx, 1e-4), 0)
    # hue
    r, g, b = img[..., 0], img[..., 1], img[..., 2]
    hue = np.zeros_like(mx)
    delta = np.maximum(mx - mn, 1e-4)
    hue = np.where(mx == r, ((g - b) / delta) % 6, np.where(mx == g, (b - r) / delta + 2, (r - g) / delta + 4)) * 60
    out = np.zeros_like(img)
    # white paper area -> deep neutral
    white = (mx > 0.80) & (s < 0.16)
    nv = 0.085 + np.clip((mx - 0.80) / 0.20, 0, 1) * 0.085
    out[..., 0] = np.where(white, nv * 0.92, out[..., 0])
    out[..., 1] = np.where(white, nv * 0.96, out[..., 1])
    out[..., 2] = np.where(white, nv * 1.12, out[..., 2])
    # bright yellow accents (emblems) keep a warm glow
    yellow = (s > 0.55) & (mx > 0.72) & (hue >= 35) & (hue <= 70)
    out[..., 0] = np.where(~white & ~yellow, r * 0.42 + 0.012, out[..., 0])
    out[..., 1] = np.where(~white & ~yellow, g * 0.40 + 0.012, out[..., 1])
    out[..., 2] = np.where(~white & ~yellow, b * 0.36 + 0.016, out[..., 2])
    out[..., 0] = np.where(yellow, r * 0.92, out[..., 0])
    out[..., 1] = np.where(yellow, g * 0.90, out[..., 1])
    out[..., 2] = np.where(yellow, b * 0.85, out[..., 2])
    a[..., :3] = out * 255.0
    save_arr(a, dst)


def darken_share_bg(src, dst):
    """share_bg.png: full screen yellow -> deep blue-grey gradient, keep pattern."""
    a = load_rgba(src)
    lum = (0.299 * a[..., 0] + 0.587 * a[..., 1] + 0.114 * a[..., 2]) / 255.0
    h, w = lum.shape
    yy = np.linspace(0, 1, h)[:, None]
    base = 0.075 + 0.055 * yy  # vertical gradient
    # subtle pattern from luminance differences
    dev = (lum - 0.80) * 0.22
    v = np.clip(base + dev, 0.04, 0.30)
    a[..., 0] = v * 255 * 0.86
    a[..., 1] = v * 255 * 0.92
    a[..., 2] = v * 255 * 1.14
    save_arr(a, dst)


def recolor_bee_night(src, dst):
    """Keep the original coloured bee artwork (yellow fills stay):
    lift the deep navy silhouette to a visible indigo so the filled logo still
    reads well on the dark page."""
    a = load_rgba(src)
    r, g, b, al = a[..., 0], a[..., 1], a[..., 2], a[..., 3]
    mx = np.maximum(np.maximum(r, g), b)
    mn = np.minimum(np.minimum(r, g), b)
    is_navy = (b >= r) & (mx < 160) & ((mx - mn) < 150) & (al > 0)
    is_yellow = (r > 170) & (g > 150) & (b < 140)
    m = is_navy & (~is_yellow)
    a[m, 0] = 0x4D
    a[m, 1] = 0x5F
    a[m, 2] = 0xE6
    save_arr(a, dst)


def make_dark_variants():
    if not SRC_RES:
        print("BEE_SRC_RES not set, skipping bitmap night variants")
        return
    d = os.path.join(SRC_RES, "drawable")
    n = os.path.join(OUT, "drawable-night")
    ensure(n)
    recolor_bee_night(os.path.join(d, "logo.png"), os.path.join(n, "logo.png"))
    # plain navy glyph icons (back arrow, share arrow)
    for name in ("back.png", "share_icon.png", "yes_black.png"):
        recolor_line_art(os.path.join(d, name), os.path.join(n, name), NIGHT_STROKE)
    # white loading card with orange header -> dark card
    a = load_rgba(os.path.join(d, "progress_tip.png"))
    mx = a[..., :3].max(axis=2)
    mn = a[..., :3].min(axis=2)
    white = (mx > 195) & ((mx - mn) < 40)
    a[white, 0] = 0x18
    a[white, 1] = 0x1C
    a[white, 2] = 0x25
    save_arr(a, os.path.join(n, "progress_tip.png"))
    # grey "cancel" button -> dark button
    a = load_rgba(os.path.join(d, "cancel.png"))
    a[..., 0] = 0x2B
    a[..., 1] = 0x32
    a[..., 2] = 0x42
    save_arr(a, os.path.join(n, "cancel.png"))
    # top tab strip: slightly lift the navy so it still separates from the dark page
    a = load_rgba(os.path.join(d, "tabs_bg.png"))
    a[..., 0] = np.clip(a[..., 0] * 1.30 + 4, 0, 255)
    a[..., 1] = np.clip(a[..., 1] * 1.30 + 5, 0, 255)
    a[..., 2] = np.clip(a[..., 2] * 1.32 + 8, 0, 255)
    save_arr(a, os.path.join(n, "tabs_bg.png"))
    darken_pill(os.path.join(d, "start.png"), os.path.join(n, "start.png"))
    darken_paper(os.path.join(d, "notice_bg.png"), os.path.join(n, "notice_bg.png"))
    darken_paper(os.path.join(d, "update_bg.png"), os.path.join(n, "update_bg.png"))
    darken_share_bg(os.path.join(d, "share_bg.png"), os.path.join(n, "share_bg.png"))

    # splash background: warm orange -> deep night gradient
    w, h = 750, 1334
    yy = np.linspace(0, 1, h)[:, None]
    xx = np.linspace(-1, 1, w)[None, :]
    glow = np.exp(-((xx * 0.9) ** 2 + ((yy - 0.30) * 1.6) ** 2) * 2.2)
    r = 15 + 12 * yy + 10 * glow
    g = 18 + 16 * yy + 12 * glow
    b = 26 + 26 * yy + 20 * glow
    arr = np.dstack([r, g, b, np.full_like(r, 255)])
    Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), "RGBA").save(os.path.join(n, "splash_bg.png"))
    # the launcher window background (@drawable/splash = layer-list) also references splash_bg
    shutil.copy(os.path.join(n, "splash_bg.png"), os.path.join(n, "splash_bg_window.png")) if False else None


def make_splash_wordmark():
    """Replace the old '雷霆加速器' splash wordmark with the new bee mark."""
    W, H = 358 * 4, 70 * 4
    img = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    bee_size = H - 16
    bee_png = "/tmp/_splash_bee.png"
    svg_png(BEE_FILLED_SVG.format(w=bee_size, scale=0.98, line="#FFFFFF", fill="#F5E400", wing="#FFF0A0"), bee_png, bee_size)
    bee = Image.open(bee_png).convert("RGBA")
    d = ImageDraw.Draw(img)
    font = None
    try:
        font = ImageFont.truetype("/usr/share/fonts/truetype/liberation/LiberationSans-Bold.ttf", 156)
    except Exception:
        pass
    gap = 26
    tw = d.textlength("bee", font=font) if font is not None else 0
    total = bee_size + (gap + tw if font is not None else 0)
    start = (W - total) / 2.0
    img.alpha_composite(bee, (int(start), 8))
    if font is not None:
        bbox = d.textbbox((0, 0), "bee", font=font)
        th = bbox[3] - bbox[1]
        d.text((start + bee_size + gap - bbox[0], (H - th) / 2 - bbox[1]), "bee", font=font, fill=(255, 255, 255, 255))
    img = img.resize((358, 70), Image.LANCZOS)
    for sub in ("drawable", "drawable-night"):
        ensure(os.path.join(OUT, sub))
        img.save(os.path.join(OUT, sub, "splash_text.png"))


if __name__ == "__main__":
    make_icons()
    make_logos()
    make_bee_bg()
    make_splash_wordmark()
    make_dark_variants()
    print("assets generated into", OUT)
