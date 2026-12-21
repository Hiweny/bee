#!/usr/bin/env python3
"""Generate the resource overlay for the repackaged "bee" client (v4).

Inputs:  art/head.png (portrait for icon/logo), art/full_body.png (transparent art)
         + decoded original res dir in $BEE_SRC_RES (for night variants of stock bitmaps)
Outputs: overlay/res (merged over the apktool-decoded resources)
"""
import os
import numpy as np
from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.abspath(os.path.join(HERE, "..", "overlay", "res"))
ART = os.path.abspath(os.path.join(HERE, "..", "art"))
SRC_RES = os.environ.get("BEE_SRC_RES", "")

NIGHT_STROKE = (233, 236, 255)


def ensure(path):
    if path and not os.path.isdir(path):
        os.makedirs(path, exist_ok=True)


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


def head_square():
    """Portrait cropped so the face sits in the centre of a square."""
    im = Image.open(os.path.join(ART, "head.png")).convert("RGB")
    w, h = im.size
    if (w, h) != (768, 768):
        im = im.resize((768, 768), Image.LANCZOS)
    # measured face centre (394, 340): same centre, tighter crop (was 680px)
    # so the portrait fills the icon slightly more without shifting the face
    return im.crop((94, 40, 694, 640))


def make_icons():
    sq = head_square()  # 680x680, face centred
    # adaptive icon foreground: the launcher masks the centre 72dp, so draw the
    # portrait at 72/108 of the canvas to keep the whole face inside the mask
    for dens, px in (("mdpi", 108), ("hdpi", 162), ("xhdpi", 216), ("xxhdpi", 324), ("xxxhdpi", 432)):
        canvas = Image.new("RGBA", (px, px), (0, 0, 0, 0))
        p = int(round(px * 2.0 / 3.0))
        canvas.paste(sq.resize((p, p), Image.LANCZOS).convert("RGBA"), ((px - p) // 2, (px - p) // 2))
        ensure(os.path.join(OUT, "mipmap-%s" % dens))
        canvas.save(os.path.join(OUT, "mipmap-%s" % dens, "ic_launcher_foreground.png"))
    # legacy icons: full-bleed rounded square / circle
    for dens, px in (("mdpi", 48), ("hdpi", 72), ("xhdpi", 96), ("xxhdpi", 144), ("xxxhdpi", 192)):
        big = px * 4
        im = sq.resize((big, big), Image.LANCZOS).convert("RGBA")
        ensure(os.path.join(OUT, "mipmap-%s" % dens))
        sqi = im.copy()
        sqi.putalpha(rounded_mask(big, big * 0.22))
        sqi.resize((px, px), Image.LANCZOS).save(os.path.join(OUT, "mipmap-%s" % dens, "ic_launcher.png"))
        rdi = im.copy()
        rdi.putalpha(circle_mask(big))
        rdi.resize((px, px), Image.LANCZOS).save(os.path.join(OUT, "mipmap-%s" % dens, "ic_launcher_round.png"))


def make_logo():
    """Rounded-square avatar logo replacing the old bee logos in-app."""
    sq = head_square().resize((512, 512), Image.LANCZOS).convert("RGBA")
    sq.putalpha(rounded_mask(512, 112))
    dst = os.path.join(OUT, "drawable", "logo.png")
    ensure(os.path.dirname(dst))
    sq.save(dst)
    for stale in ("drawable-night/logo.png", "drawable-night/honeybee.png", "drawable-night/bee_bg.png"):
        p = os.path.join(OUT, stale)
        if os.path.exists(p):
            os.remove(p)


def make_bee_bg():
    """Main-page background: transparent full-body artwork (same image for light & dark)."""
    im = Image.open(os.path.join(ART, "full_body.png")).convert("RGBA")
    dst = os.path.join(OUT, "drawable", "bee_bg.png")
    ensure(os.path.dirname(dst))
    im.save(dst)


def make_splash_wordmark():
    """Splash/label wordmark: rounded avatar + 'bee'."""
    W, H = 358 * 4, 70 * 4
    img = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    sq = head_square().resize((H - 16, H - 16), Image.LANCZOS).convert("RGBA")
    sq.putalpha(rounded_mask(H - 16, int((H - 16) * 0.24)))
    d = ImageDraw.Draw(img)
    font = None
    try:
        font = ImageFont.truetype("/usr/share/fonts/truetype/liberation/LiberationSans-Bold.ttf", 156)
    except Exception:
        pass
    gap = 26
    tw = d.textlength("bee", font=font) if font is not None else 0
    total = sq.size[0] + (gap + tw if font is not None else 0)
    start = (W - total) / 2.0
    img.alpha_composite(sq, (int(start), 8))
    if font is not None:
        bbox = d.textbbox((0, 0), "bee", font=font)
        th = bbox[3] - bbox[1]
        d.text((start + sq.size[0] + gap - bbox[0], (H - th) / 2 - bbox[1]), "bee", font=font, fill=(255, 255, 255, 255))
    img = img.resize((358, 70), Image.LANCZOS)
    for sub in ("drawable", "drawable-night"):
        ensure(os.path.join(OUT, sub))
        img.save(os.path.join(OUT, sub, "splash_text.png"))


def load_rgba(path):
    return np.array(Image.open(path).convert("RGBA"), dtype=np.float32)


def save_arr(arr, path):
    ensure(os.path.dirname(path))
    Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), "RGBA").save(path)


def recolor_line_art(src, dst, stroke_to):
    a = load_rgba(src)
    r, g, b, al = a[..., 0], a[..., 1], a[..., 2], a[..., 3]
    mx = np.maximum(np.maximum(r, g), b)
    mn = np.minimum(np.minimum(r, g), b)
    is_navy = (b >= r) & (mx < 150) & (mx - mn < 140) & (al > 0)
    is_yellow = (r > 170) & (g > 150) & (b < 140)
    m = is_navy & (~is_yellow)
    a[m, 0] = stroke_to[0]
    a[m, 1] = stroke_to[1]
    a[m, 2] = stroke_to[2]
    save_arr(a, dst)


def darken_pill(src, dst):
    a = load_rgba(src)
    lum = (0.299 * a[..., 0] + 0.587 * a[..., 1] + 0.114 * a[..., 2]) / 255.0
    t = np.clip((lum - 0.86) / 0.14, 0, 1)
    v = 0.155 + 0.135 * t
    a[..., 0] = v * 255 * 0.86
    a[..., 1] = v * 255 * 0.92
    a[..., 2] = v * 255 * 1.12
    save_arr(a, dst)


def darken_paper(src, dst):
    a = load_rgba(src)
    img = a[..., :3] / 255.0
    mx = img.max(axis=2)
    mn = img.min(axis=2)
    s = np.where(mx > 0, (mx - mn) / np.maximum(mx, 1e-4), 0)
    r, g, b = img[..., 0], img[..., 1], img[..., 2]
    delta = np.maximum(mx - mn, 1e-4)
    hue = np.where(mx == r, ((g - b) / delta) % 6, np.where(mx == g, (b - r) / delta + 2, (r - g) / delta + 4)) * 60
    out = np.zeros_like(img)
    white = (mx > 0.80) & (s < 0.16)
    nv = 0.085 + np.clip((mx - 0.80) / 0.20, 0, 1) * 0.085
    out[..., 0] = np.where(white, nv * 0.92, out[..., 0])
    out[..., 1] = np.where(white, nv * 0.96, out[..., 1])
    out[..., 2] = np.where(white, nv * 1.12, out[..., 2])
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
    a = load_rgba(src)
    lum = (0.299 * a[..., 0] + 0.587 * a[..., 1] + 0.114 * a[..., 2]) / 255.0
    h, w = lum.shape
    yy = np.linspace(0, 1, h)[:, None]
    base = 0.075 + 0.055 * yy
    dev = (lum - 0.80) * 0.22
    v = np.clip(base + dev, 0.04, 0.30)
    a[..., 0] = v * 255 * 0.86
    a[..., 1] = v * 255 * 0.92
    a[..., 2] = v * 255 * 1.14
    save_arr(a, dst)


def make_dark_variants():
    if not SRC_RES:
        print("BEE_SRC_RES not set, skipping stock night variants")
        return
    d = os.path.join(SRC_RES, "drawable")
    n = os.path.join(OUT, "drawable-night")
    ensure(n)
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
    # top tab strip: slightly lift so it separates from the navy page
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


if __name__ == "__main__":
    make_icons()
    make_logo()
    make_bee_bg()
    make_splash_wordmark()
    make_dark_variants()
    print("assets generated into", OUT)
