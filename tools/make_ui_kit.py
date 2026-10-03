#!/usr/bin/env python3
"""Draws the interface sprite kit: every button, card, panel, ribbon, badge
and counter surface, at 3x (1 px = 1 reference pixel of the 1080-wide UI),
from vector shapes.

Each sprite is drawn SS times larger and box-filtered down, which is exact
anti-aliasing. Gradients, bevels (lit from a distance field), inner
highlights, soft drop shadows and outlines are all computed here, so the
PNGs under Resources/Carrom/UI/Kit are outputs: change this file and rerun,
never edit a PNG.

kit.json records, per sprite, its size, its 9-slice borders and the padding
the drop shadow needs outside the shape ("pad"), all in texture pixels. Kit.cs
lays the shape box out like any element and lets the shadow spill past it.

  python3 tools/make_ui_kit.py [--preview sheet.png] [--only name,name] [--resvg DIR]

Needs Pillow, numpy and scipy (a venv is fine). The story scenes are SVG
illustrations rendered by resvg, the build-time package make_portraits.mjs
uses too: pass the node_modules directory holding @resvg/resvg-js as --resvg
(npm install --prefix <dir> @resvg/resvg-js; node must be on PATH). Without it
the scenes already in the kit are left as they are.
"""
import argparse
import json
import math
import os

import numpy as np
from PIL import Image, ImageDraw, ImageFont
from scipy import ndimage

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "unity/Assets/Carrom/Resources/Carrom/UI/Kit")
FONTS = os.path.join(ROOT, "unity/Assets/Carrom/Resources/Carrom/UI/Fonts")

SPRITES = {}


def sprite(name):
    def register(fn):
        SPRITES[name] = fn
        return fn
    return register


def C(hexstr, a=None):
    h = hexstr.lstrip("#")
    return np.array([int(h[i:i + 2], 16) / 255.0 for i in (0, 2, 4)], np.float32)


WHITE = C("#ffffff")
BLACK = C("#000000")


class Canvas:
    """A premultiplied RGBA layer stack at SS x the output resolution."""

    def __init__(self, w, h, ss=4):
        self.w, self.h, self.ss = w, h, ss
        self.W, self.H = w * ss, h * ss
        self.rgb = np.zeros((self.H, self.W, 3), np.float32)
        self.a = np.zeros((self.H, self.W), np.float32)
        ys = (np.arange(self.H, dtype=np.float32) + 0.5) / ss
        xs = (np.arange(self.W, dtype=np.float32) + 0.5) / ss
        self.y = ys[:, None]
        self.x = xs[None, :]

    # ---- painting -------------------------------------------------------
    def paint(self, mask, color, opacity=1.0):
        m = np.clip(mask * opacity, 0, 1).astype(np.float32)
        col = np.asarray(color, np.float32)
        if col.ndim == 1:
            col = col[None, None, :]
        self.rgb = col * m[..., None] + self.rgb * (1 - m[..., None])
        self.a = m + self.a * (1 - m)

    def erase(self, mask):
        keep = 1 - np.clip(mask, 0, 1)
        self.rgb *= keep[..., None]
        self.a *= keep

    # ---- resolution helpers ------------------------------------------------
    def down(self, m):
        return m.reshape(self.h, self.ss, self.w, self.ss).mean((1, 3))

    def up(self, m):
        return np.repeat(np.repeat(m, self.ss, 0), self.ss, 1)

    def blur(self, m, sigma):
        """Blur at output resolution (sigma in output px), returned at SS resolution."""
        if sigma <= 0:
            return m
        return self.up(ndimage.gaussian_filter(self.down(m), sigma))

    def shift(self, m, dx, dy):
        dx, dy = int(round(dx * self.ss)), int(round(dy * self.ss))
        out = np.zeros_like(m)
        H, W = m.shape
        ys, yd = (slice(0, H - dy), slice(dy, H)) if dy >= 0 else (slice(-dy, H), slice(0, H + dy))
        xs, xd = (slice(0, W - dx), slice(dx, W)) if dx >= 0 else (slice(-dx, W), slice(0, W + dx))
        out[yd, xd] = m[ys, xs]
        return out

    # ---- shapes (coordinates in output px) ------------------------------------
    def _draw(self, fn):
        im = Image.new("L", (self.W, self.H), 0)
        fn(ImageDraw.Draw(im), self.ss)
        return np.asarray(im, np.float32) / 255.0

    def rrect(self, x0, y0, x1, y1, r):
        r = max(0, min(r, (x1 - x0) / 2, (y1 - y0) / 2))
        return self._draw(lambda d, s: d.rounded_rectangle(
            [x0 * s, y0 * s, x1 * s - 1, y1 * s - 1], radius=r * s, fill=255))

    def ellipse(self, x0, y0, x1, y1):
        return self._draw(lambda d, s: d.ellipse([x0 * s, y0 * s, x1 * s - 1, y1 * s - 1], fill=255))

    def circle(self, cx, cy, r):
        return self.ellipse(cx - r, cy - r, cx + r, cy + r)

    def ring(self, cx, cy, r_out, r_in):
        return np.clip(self.circle(cx, cy, r_out) - self.circle(cx, cy, r_in), 0, 1)

    def oval(self, cx, cy, a, b, angle_deg, steps=64):
        """An ellipse with semi-axes a (along angle) and b, rotated by angle_deg."""
        t = math.radians(angle_deg)
        pts = []
        for i in range(steps):
            u = 2 * math.pi * i / steps
            x, y = a * math.cos(u), b * math.sin(u)
            pts.append((cx + x * math.cos(t) - y * math.sin(t), cy + x * math.sin(t) + y * math.cos(t)))
        return self.poly(pts)

    def poly(self, pts):
        return self._draw(lambda d, s: d.polygon([(x * s, y * s) for x, y in pts], fill=255))

    def soften(self, m, radius):
        """Round every corner of a shape by about radius output px."""
        g = ndimage.gaussian_filter(m, radius * self.ss * 0.5)
        return np.clip((g - 0.5) * 6 + 0.5, 0, 1)

    # ---- fills -------------------------------------------------------------------
    def vgrad(self, y0, y1, stops):
        t = np.clip((self.y - y0) / max(1e-6, (y1 - y0)), 0, 1)
        return ramp(t, stops)

    def hgrad(self, x0, x1, stops):
        t = np.clip((self.x - x0) / max(1e-6, (x1 - x0)), 0, 1)
        return ramp(t, stops)

    def radial(self, cx, cy, r, stops, sy=1.0):
        d = np.sqrt((self.x - cx) ** 2 + ((self.y - cy) / sy) ** 2) / r
        return ramp(np.clip(d, 0, 1), stops)

    def alpha_v(self, y0, y1, a0, a1):
        t = np.clip((self.y - y0) / max(1e-6, (y1 - y0)), 0, 1)
        return np.broadcast_to(a0 + (a1 - a0) * t, (self.H, self.W))

    # ---- effects --------------------------------------------------------------------
    def shadow(self, mask, dy=8, blur=10, opacity=0.45, dx=0, color=BLACK):
        m = self.blur(self.shift(mask, dx, dy), blur)
        self.paint(m, color, opacity)

    def glow(self, mask, blur, color, opacity=0.8):
        self.paint(self.blur(mask, blur), color, opacity)

    def bevel(self, mask, width, strength=0.55, light=(-0.35, -1.0), dark=0.45, color_hi=WHITE, color_lo=BLACK):
        """Light the rim of a shape as if its edge were rounded over `width` px."""
        inside = mask > 0.5
        d = ndimage.distance_transform_edt(inside) / self.ss
        h = np.clip(d / width, 0, 1)
        h = 1 - (1 - h) ** 2
        gy, gx = np.gradient(h)
        lx, ly = light
        n = math.hypot(lx, ly)
        lx, ly = lx / n, ly / n
        shade = -(gx * lx + gy * ly) * width * self.ss
        shade = np.clip(shade, -1, 1) * mask
        self.paint(np.clip(shade, 0, 1), color_hi, strength)
        self.paint(np.clip(-shade, 0, 1), color_lo, dark)

    def inner_shadow(self, mask, dy=6, blur=6, opacity=0.6, color=BLACK):
        outside = 1 - mask
        m = self.blur(self.shift(outside, 0, dy), blur) * mask
        self.paint(m, color, opacity)

    def gloss(self, x0, y0, x1, y1, r, a0=0.5, a1=0.04):
        m = self.rrect(x0, y0, x1, y1, r)
        self.paint(m * self.alpha_v(y0, y1, a0, a1), WHITE)

    def noise(self, mask, amount=0.04, sigma=0.6, seed=1):
        rng = np.random.default_rng(seed)
        n = ndimage.gaussian_filter(rng.standard_normal((self.h, self.w)).astype(np.float32), sigma)
        n = self.up(n / (n.std() + 1e-6))
        self.paint(np.clip(n, 0, None) * mask, WHITE, amount)
        self.paint(np.clip(-n, 0, None) * mask, BLACK, amount)

    # ---- output ------------------------------------------------------------------
    def image(self):
        rgb = self.rgb.reshape(self.h, self.ss, self.w, self.ss, 3).mean((1, 3))
        a = self.a.reshape(self.h, self.ss, self.w, self.ss).mean((1, 3))
        out = np.zeros((self.h, self.w, 4), np.float32)
        nz = a > 1e-5
        out[..., :3][nz] = rgb[nz] / a[nz][:, None]
        out[..., 3] = a
        return Image.fromarray(np.clip(out * 255 + 0.5, 0, 255).astype(np.uint8), "RGBA")


def ramp(t, stops):
    """Piecewise-linear colour ramp; stops are (position 0..1, colour)."""
    pos = np.array([p for p, _ in stops], np.float32)
    cols = np.array([c for _, c in stops], np.float32)
    shape = t.shape
    flat = t.reshape(-1)
    out = np.stack([np.interp(flat, pos, cols[:, i]) for i in range(3)], -1)
    return out.reshape(shape + (3,)).astype(np.float32)


def spec(c, slice_=(0, 0, 0, 0), pad=(0, 0, 0, 0)):
    return c, list(map(int, slice_)), list(map(int, pad))


def font(name, size):
    return ImageFont.truetype(os.path.join(FONTS, name), size)


# =====================================================================================
# Shared builders
# =====================================================================================

def raised(c, box, r, face, lip_col, outline_col, lip=14, outline=5, gloss=0.45, bevel=0.5, shadow=(8, 10, 0.45)):
    """A pressable slab: outline, darker bottom lip, gradient face, rim light and top gloss."""
    x0, y0, x1, y1 = box
    full = c.rrect(x0, y0, x1, y1, r)
    if shadow:
        c.shadow(full, dy=shadow[0], blur=shadow[1], opacity=shadow[2])
    c.paint(full, outline_col)
    o = outline
    c.paint(c.rrect(x0 + o, y0 + o, x1 - o, y1 - o, r - o), lip_col)
    fy1 = y1 - o - lip
    f = c.rrect(x0 + o, y0 + o, x1 - o, fy1, r - o)
    c.paint(f, c.vgrad(y0 + o, fy1, face) if isinstance(face, list) else face)
    if bevel:
        c.bevel(f, 7, strength=bevel, dark=0.18)
    if gloss:
        gi = o + 6
        c.gloss(x0 + gi, y0 + gi * 0.7, x1 - gi, y0 + o + (fy1 - y0 - o) * 0.5, r - gi, gloss, 0.06)
    return f


def wood_grain(c, dark, light, seed=3, stretch=60.0, rings=0.22):
    rng = np.random.default_rng(seed)
    n = rng.standard_normal((c.h, c.w)).astype(np.float32)
    streaks = ndimage.gaussian_filter(n, (0.9, stretch))
    streaks /= streaks.std() + 1e-6
    low = ndimage.gaussian_filter(rng.standard_normal((c.h, c.w)).astype(np.float32), (12, 90))
    low /= low.std() + 1e-6
    y = np.arange(c.h, dtype=np.float32)[:, None]
    bands = np.sin(y * rings + low * 3.2)
    t = 0.5 + 0.18 * bands + 0.16 * streaks
    t = np.clip(t, 0, 1)
    col = dark[None, None, :] + (light - dark)[None, None, :] * t[..., None]
    return np.repeat(np.repeat(col, c.ss, 0), c.ss, 1)


def star_points(cx, cy, R, r, n=5, rot=-90):
    pts = []
    for k in range(n * 2):
        ang = math.radians(rot + k * 180 / n)
        rad = R if k % 2 == 0 else r
        pts.append((cx + rad * math.cos(ang), cy + rad * math.sin(ang)))
    return pts


def shield_points(x0, y0, x1, y1, dip=0.05, shoulder=0.42, steps=40):
    w, h = x1 - x0, y1 - y0
    cx = (x0 + x1) / 2
    pts = []
    # top edge with a shallow dip in the middle
    for i in range(steps + 1):
        t = i / steps
        x = x0 + w * t
        y = y0 + h * dip * (1 - abs(2 * t - 1)) ** 1.5
        pts.append((x, y))
    # right side down to the point
    sy = y0 + h * shoulder
    pts.append((x1, sy))
    for i in range(1, steps + 1):
        t = i / steps
        # quadratic bezier from (x1, sy) via (x1, y0 + 0.86h) to (cx, y1)
        bx = (1 - t) ** 2 * x1 + 2 * (1 - t) * t * x1 + t * t * cx
        by = (1 - t) ** 2 * sy + 2 * (1 - t) * t * (y0 + h * 0.86) + t * t * y1
        pts.append((bx, by))
    for i in range(steps - 1, -1, -1):
        t = i / steps
        bx = (1 - t) ** 2 * x0 + 2 * (1 - t) * t * x0 + t * t * cx
        by = (1 - t) ** 2 * sy + 2 * (1 - t) * t * (y0 + h * 0.86) + t * t * y1
        pts.append((bx, by))
    pts.append((x0, sy))
    return pts


# =====================================================================================
# Palette
# =====================================================================================

BUTTONS = {
    #            face stops (top, middle, bottom)                lip         outline
    "primary": ([(0, C("#ffe066")), (0.45, C("#ffb627")), (1, C("#f2861a"))], C("#b8520c"), C("#5e2503")),
    "secondary": ([(0, C("#7fd3ff")), (0.45, C("#3a9cf2")), (1, C("#1f6fd6"))], C("#134c97"), C("#0a2753")),
    "danger": ([(0, C("#ff8a78")), (0.45, C("#ec4434")), (1, C("#c7261b"))], C("#80140b"), C("#430703")),
    "claim": ([(0, C("#b4f05a")), (0.45, C("#5cc832")), (1, C("#2f9c22"))], C("#1c6614"), C("#0c3807")),
    "disabled": ([(0, C("#c2b8ae")), (0.5, C("#a1968b")), (1, C("#857a70"))], C("#5f564f"), C("#37302b")),
    "cream": ([(0, C("#fff8e8")), (0.5, C("#f8e6c4")), (1, C("#ecd0a0"))], C("#b98e5c"), C("#5a3816")),
}

TILES = {
    "blue": ([(0, C("#5fc8ff")), (1, C("#1d6fd9"))], C("#124a9a"), C("#0a2553")),
    "green": ([(0, C("#8fe25a")), (1, C("#2c9a2a"))], C("#1b6417"), C("#0b3507")),
    "purple": ([(0, C("#c08cff")), (1, C("#6a36d4"))], C("#46208f"), C("#220c4d")),
    "orange": ([(0, C("#ffc35a")), (1, C("#ef6a1c"))], C("#a8430b"), C("#4f1d03")),
    "teal": ([(0, C("#55e6d2")), (1, C("#12958b"))], C("#0b625b"), C("#05332f")),
    "red": ([(0, C("#ff7f86")), (1, C("#cb2a40"))], C("#86152a"), C("#470713")),
}

WOOD_DARK = C("#3b1f0f")
WOOD_MID = C("#6e3f20")
WOOD_LIGHT = C("#9a6136")
GOLD = [(0, C("#fff2a8")), (0.35, C("#ffd257")), (0.7, C("#e9a12b")), (1, C("#b8701a"))]
GOLD_RIM = C("#6a3a08")


# =====================================================================================
# Buttons and discs
# =====================================================================================

def make_button(kind):
    face, lip, outline = BUTTONS[kind]
    W, H, P, PB = 360, 150, 18, 28
    c = Canvas(W + 2 * P, H + P + PB)
    raised(c, (P, P, P + W, P + H), 46, face, lip, outline, lip=14, outline=5,
           gloss=0.5 if kind != "disabled" else 0.25)
    return spec(c, (P + 62, P + 58, P + 62, PB + 62), (P, P, P, PB))


for _k in BUTTONS:
    sprite(f"btn_{_k}")(lambda k=_k: make_button(k))


def make_disc(kind, size=120):
    face, lip, outline = BUTTONS[kind] if kind in BUTTONS else DISCS[kind]
    P, PB = 16, 24
    c = Canvas(size + 2 * P, size + P + PB)
    raised(c, (P, P, P + size, P + size), size / 2, face, lip, outline, lip=10, outline=5, gloss=0.5)
    return spec(c, (0, 0, 0, 0), (P, P, P, PB))


DISCS = {
    "wood": ([(0, C("#a8703f")), (1, C("#5e3218"))], C("#3a1c0b"), C("#1c0c04")),
}

for _k in ("primary", "secondary", "danger", "claim", "cream", "wood"):
    sprite(f"disc_{_k}")(lambda k=_k: make_disc(k))


# =====================================================================================
# Cards, panels, tiles, wells
# =====================================================================================

@sprite("panel")
def panel():
    """Dialog panel: a gold-rimmed frame around a lacquered dark-wood body."""
    S, P, PB = 320, 40, 56
    c = Canvas(S + 2 * P, S + P + PB)
    x0, y0, x1, y1 = P, P, P + S, P + S
    full = c.rrect(x0, y0, x1, y1, 60)
    c.shadow(full, dy=18, blur=22, opacity=0.6)
    c.paint(full, C("#2a1206"))
    rim = c.rrect(x0 + 4, y0 + 4, x1 - 4, y1 - 4, 56)
    c.paint(rim, c.vgrad(y0, y1, [(0, C("#ffe39a")), (0.25, C("#e2a54a")), (0.75, C("#a8641f")), (1, C("#7a420f"))]))
    c.bevel(rim, 6, strength=0.5, dark=0.3)
    body = c.rrect(x0 + 14, y0 + 14, x1 - 14, y1 - 14, 46)
    c.paint(body, C("#2c1408"))
    inner = c.rrect(x0 + 17, y0 + 17, x1 - 17, y1 - 17, 43)
    c.paint(inner, c.vgrad(y0, y1, [(0, C("#7a4524")), (0.5, C("#5d321a")), (1, C("#432210"))]))
    c.noise(inner, 0.025, seed=11)
    c.inner_shadow(inner, dy=5, blur=7, opacity=0.45)
    c.paint(c.rrect(x0 + 17, y0 + 17, x1 - 17, y0 + 60, 43) * c.alpha_v(y0 + 17, y0 + 60, 0.10, 0), WHITE)
    return spec(c, (P + 96, P + 96, P + 96, PB + 96), (P, P, P, PB))


@sprite("sheet")
def sheet():
    """Bottom sheet: square bottom, rounded top with a gold lip."""
    S, P = 320, 40
    c = Canvas(S + 2 * P, S + P)
    x0, y0, x1, y1 = P, P, P + S, P + S + 80  # runs off the bottom edge
    full = c.rrect(x0, y0, x1, y1, 64)
    c.shadow(full, dy=-6, blur=20, opacity=0.55)
    c.paint(full, C("#2a1206"))
    rim = c.rrect(x0 + 3, y0 + 3, x1 - 3, y1, 61)
    c.paint(rim, c.vgrad(y0, y0 + 40, [(0, C("#ffe39a")), (0.6, C("#d99a40")), (1, C("#9a5a1a"))]))
    body = c.rrect(x0 + 3, y0 + 12, x1 - 3, y1, 54)
    c.paint(body, c.vgrad(y0, y0 + S, [(0, C("#6e3d20")), (0.4, C("#55301a")), (1, C("#3e200e"))]))
    c.noise(body, 0.025, seed=12)
    c.inner_shadow(body, dy=5, blur=8, opacity=0.4)
    c.erase(c.rrect(0, P + S, P * 2 + S, P * 2 + S, 0))
    return spec(c, (P + 100, P + 100, P + 100, 60), (P, P, P, 0))


@sprite("card")
def card():
    """A dark lacquered wood card for grouped content."""
    S, P, PB = 300, 28, 40
    c = Canvas(S + 2 * P, S + P + PB)
    x0, y0, x1, y1 = P, P, P + S, P + S
    full = c.rrect(x0, y0, x1, y1, 44)
    c.shadow(full, dy=10, blur=14, opacity=0.5)
    c.paint(full, C("#1f0e05"))
    face = c.rrect(x0 + 4, y0 + 4, x1 - 4, y1 - 4, 40)
    c.paint(face, c.vgrad(y0, y1, [(0, C("#7d4826")), (0.5, C("#61361b")), (1, C("#4a2812"))]))
    c.noise(face, 0.025, seed=5)
    c.bevel(face, 6, strength=0.35, dark=0.25)
    c.gloss(x0 + 10, y0 + 8, x1 - 10, y0 + 90, 34, 0.12, 0)
    return spec(c, (P + 70, P + 70, P + 70, PB + 70), (P, P, P, PB))


@sprite("card_cream")
def card_cream():
    """A light paper card with a brown rim and a lip: text-heavy content."""
    S, P, PB = 300, 28, 40
    c = Canvas(S + 2 * P, S + P + PB)
    raised(c, (P, P, P + S, P + S), 44,
           [(0, C("#fffaf0")), (0.6, C("#f9ead0")), (1, C("#efd7ae"))], C("#c49766"), C("#5a3816"),
           lip=12, outline=5, gloss=0.0, bevel=0.3, shadow=(10, 14, 0.45))
    return spec(c, (P + 70, P + 70, P + 70, PB + 70), (P, P, P, PB))


def make_tile(kind):
    face, lip, outline = TILES[kind]
    S, P, PB = 300, 28, 44
    c = Canvas(S + 2 * P, S + P + PB)
    x0, y0, x1, y1 = P, P, P + S, P + S
    f = raised(c, (x0, y0, x1, y1), 46, face, lip, outline, lip=14, outline=5, gloss=0.0, bevel=0.4,
               shadow=(12, 16, 0.5))
    # a soft light pool top-left, like a lit lacquered surface
    pool = c.radial(x0 + S * 0.3, y0 + S * 0.15, S * 0.7, [(0, WHITE), (1, WHITE)])
    c.paint(f * np.clip(1 - np.sqrt((c.x - x0 - S * 0.3) ** 2 + (c.y - y0 - S * 0.12) ** 2) / (S * 0.75), 0, 1) ** 1.6, pool, 0.35)
    c.gloss(x0 + 12, y0 + 9, x1 - 12, y0 + 70, 36, 0.32, 0.0)
    return spec(c, (P + 70, P + 70, P + 70, PB + 70), (P, P, P, PB))


for _k in TILES:
    sprite(f"tile_{_k}")(lambda k=_k: make_tile(k))


@sprite("well")
def well():
    """A dark inset: track, counter or stat box."""
    W, H, P = 200, 100, 6
    c = Canvas(W + 2 * P, H + 2 * P)
    x0, y0, x1, y1 = P, P, P + W, P + H
    c.paint(c.rrect(x0, y0 + 2, x1, y1 + 2, 34), C("#ffffff"), 0.10)  # light lip below
    m = c.rrect(x0, y0, x1, y1, 34)
    c.paint(m, C("#1b0c05"), 0.86)
    c.inner_shadow(m, dy=5, blur=5, opacity=0.7)
    return spec(c, (P + 40, P + 40, P + 40, P + 40), (P, P, P, P))


@sprite("well_light")
def well_light():
    """An inset on cream cards."""
    W, H, P = 200, 100, 6
    c = Canvas(W + 2 * P, H + 2 * P)
    x0, y0, x1, y1 = P, P, P + W, P + H
    c.paint(c.rrect(x0, y0 + 2, x1, y1 + 2, 30), WHITE, 0.6)
    m = c.rrect(x0, y0, x1, y1, 30)
    c.paint(m, C("#e3c99d"))
    c.inner_shadow(m, dy=4, blur=4, opacity=0.35, color=C("#5a3816"))
    return spec(c, (P + 36, P + 36, P + 36, P + 36), (P, P, P, P))


@sprite("hud_panel")
def hud_panel():
    return make_hud_panel(False)


@sprite("hud_panel_active")
def hud_panel_active():
    return make_hud_panel(True)


def make_hud_panel(active):
    W, H, P = 320, 160, 30
    c = Canvas(W + 2 * P, H + 2 * P)
    x0, y0, x1, y1 = P, P, P + W, P + H
    full = c.rrect(x0, y0, x1, y1, 40)
    if active:
        c.glow(full, 12, C("#ffb02e"), 0.9)
    else:
        c.shadow(full, dy=6, blur=10, opacity=0.45)
    c.paint(full, C("#ffcf5a") if active else C("#0e0603"))
    face = c.rrect(x0 + 4, y0 + 4, x1 - 4, y1 - 4, 36)
    c.paint(face, c.vgrad(y0, y1, [(0, C("#3d2112")), (1, C("#1e0e06"))]))
    c.paint(c.rrect(x0 + 4, y0 + 4, x1 - 4, y0 + 50, 36) * c.alpha_v(y0, y0 + 50, 0.12, 0), WHITE)
    return spec(c, (P + 50, P + 50, P + 50, P + 50), (P, P, P, P))


@sprite("toast")
def toast():
    W, H, P = 300, 110, 26
    c = Canvas(W + 2 * P, H + 2 * P)
    x0, y0, x1, y1 = P, P, P + W, P + H
    full = c.rrect(x0, y0, x1, y1, 55)
    c.shadow(full, dy=8, blur=12, opacity=0.5)
    c.paint(full, c.vgrad(y0, y1, [(0, C("#ffe08a")), (1, C("#c2801f"))]))
    face = c.rrect(x0 + 4, y0 + 4, x1 - 4, y1 - 4, 51)
    c.paint(face, c.vgrad(y0, y1, [(0, C("#3f2312")), (1, C("#1d0d05"))]), 0.96)
    return spec(c, (P + 56, P + 50, P + 56, P + 50), (P, P, P, P))


# =====================================================================================
# Header plate, ribbons, nav
# =====================================================================================

@sprite("plate")
def plate():
    """A wood-grain header plate with a gold rim."""
    W, H, P, PB = 640, 140, 26, 36
    c = Canvas(W + 2 * P, H + P + PB)
    x0, y0, x1, y1 = P, P, P + W, P + H
    full = c.rrect(x0, y0, x1, y1, 40)
    c.shadow(full, dy=10, blur=12, opacity=0.55)
    c.paint(full, C("#2a1206"))
    rim = c.rrect(x0 + 3, y0 + 3, x1 - 3, y1 - 3, 37)
    c.paint(rim, c.vgrad(y0, y1, [(0, C("#ffe7a3")), (0.5, C("#d79b45")), (1, C("#8a4e16"))]))
    face = c.rrect(x0 + 11, y0 + 11, x1 - 11, y1 - 11, 30)
    c.paint(face, wood_grain(c, C("#5a2f15"), C("#a0623a"), seed=7))
    c.paint(face, c.vgrad(y0, y1, [(0, C("#ffffff")), (1, C("#000000"))]), 0.0)
    c.paint(face * c.alpha_v(y0 + 11, y1 - 11, 0.0, 0.35), BLACK)
    c.bevel(face, 8, strength=0.35, dark=0.35)
    c.gloss(x0 + 16, y0 + 13, x1 - 16, y0 + 55, 26, 0.22, 0.0)
    return spec(c, (P + 80, P + 60, P + 80, PB + 60), (P, P, P, PB))


def make_ribbon(top, bottom, end_top, end_bottom, edge):
    W, H, P = 900, 170, 24
    c = Canvas(W + 2 * P, H + 2 * P)
    x0, y0 = P, P
    band_y0, band_y1 = y0 + 6, y0 + 126
    # tails: behind the band, lower, with a V notch
    for side in (0, 1):
        if side == 0:
            pts = [(x0 + 150, y0 + 44), (x0, y0 + 44), (x0 + 52, y0 + 100), (x0, y0 + 156), (x0 + 150, y0 + 156)]
        else:
            pts = [(x0 + W - 150, y0 + 44), (x0 + W, y0 + 44), (x0 + W - 52, y0 + 100), (x0 + W, y0 + 156), (x0 + W - 150, y0 + 156)]
        tail = c.soften(c.poly(pts), 3)
        c.shadow(tail, dy=8, blur=8, opacity=0.4)
        c.paint(tail, edge)
        inner = c.soften(c.poly([(x + (6 if side == 0 and x < x0 + 100 else -6 if side == 1 and x > x0 + W - 100 else 0), y + (5 if y < y0 + 100 else -5 if y > y0 + 100 else 0)) for x, y in pts]), 2)
        c.paint(inner, c.vgrad(y0 + 44, y0 + 156, [(0, end_top), (1, end_bottom)]))
        # the fold: a dark triangle where the band turns back
        fx = x0 + 110 if side == 0 else x0 + W - 110
        fold = c.poly([(fx, band_y1 - 2), (fx + (40 if side == 0 else -40), band_y1 - 2), (fx + (40 if side == 0 else -40), y0 + 156)])
        c.paint(fold, BLACK, 0.45)
    band = c.rrect(x0 + 100, band_y0, x0 + W - 100, band_y1, 10)
    c.shadow(band, dy=8, blur=10, opacity=0.45)
    c.paint(band, edge)
    face = c.rrect(x0 + 104, band_y0 + 5, x0 + W - 104, band_y1 - 5, 7)
    c.paint(face, c.vgrad(band_y0, band_y1, [(0, top), (1, bottom)]))
    c.bevel(face, 6, strength=0.35, dark=0.25)
    c.gloss(x0 + 108, band_y0 + 7, x0 + W - 108, band_y0 + 52, 6, 0.3, 0.0)
    # stitched lines along the band
    for yy in (band_y0 + 16, band_y1 - 18):
        for xx in range(int(x0 + 124), int(x0 + W - 124), 22):
            c.paint(c.rrect(xx, yy, xx + 12, yy + 3, 1.5), WHITE, 0.28)
    return spec(c, (P + 200, 0, P + 200, 0), (P, P, P, P))


@sprite("ribbon_red")
def ribbon_red():
    return make_ribbon(C("#ff6150"), C("#c21d1d"), C("#d63a2c"), C("#8f1212"), C("#4e0606"))


@sprite("ribbon_gold")
def ribbon_gold():
    # A deep amber band, so a white title with a brown outline reads on it.
    return make_ribbon(C("#ffc43d"), C("#d47a0a"), C("#d88a1c"), C("#8e4a06"), C("#4a2202"))


@sprite("ribbon_blue")
def ribbon_blue():
    return make_ribbon(C("#6ec6ff"), C("#2264c8"), C("#3a86d8"), C("#16448c"), C("#0b2250"))


@sprite("ribbon_grey")
def ribbon_grey():
    return make_ribbon(C("#a7aab4"), C("#5c616e"), C("#7d818c"), C("#454953"), C("#1f2228"))


@sprite("navbar")
def navbar():
    W, H, P = 400, 220, 30
    c = Canvas(W + 2 * P, H + P)
    x0, y0, x1, y1 = P, P, P + W, P + H + 60
    full = c.rrect(x0, y0, x1, y1, 56)
    c.shadow(full, dy=-8, blur=18, opacity=0.6)
    c.paint(full, c.vgrad(y0, y0 + 10, [(0, C("#ffd77a")), (1, C("#a66a26"))]))
    face = c.rrect(x0, y0 + 6, x1, y1, 50)
    c.paint(face, c.vgrad(y0, y0 + H, [(0, C("#4a2713")), (1, C("#241107"))]))
    c.paint(face, wood_grain(c, C("#3a1d0d"), C("#6a3c1f"), seed=21), 0.35)
    c.paint(c.rrect(x0, y0 + 6, x1, y0 + 50, 50) * c.alpha_v(y0 + 6, y0 + 50, 0.12, 0), WHITE)
    c.erase(c.rrect(0, P + H, 2 * P + W, P + H + 200, 0))
    return spec(c, (P + 70, P + 70, P + 70, 40), (P, P, P, 0))


@sprite("topbar")
def topbar():
    """A screen's header band: dark lacquered wood with a gold lip along the bottom edge."""
    W, H, PB = 400, 176, 34
    c = Canvas(W, H + PB)
    band = c.rrect(-40, -40, W + 40, H, 0)
    c.shadow(band, dy=10, blur=12, opacity=0.6)
    c.paint(band, wood_grain(c, C("#2c150a"), C("#4a2614"), seed=61, stretch=90, rings=0.15))
    c.noise(band, 0.02, seed=62)
    c.paint(band * c.alpha_v(0, H, 0.0, 0.18), BLACK)
    lip = c.rrect(-40, H - 9, W + 40, H, 0)
    c.paint(lip, c.vgrad(H - 9, H, [(0, C("#ffe39a")), (0.5, C("#e2a54a")), (1, C("#8a4a12"))]))
    c.paint(c.rrect(-40, H - 11, W + 40, H - 9, 0), BLACK, 0.45)
    return spec(c, (60, 20, 60, PB + 30), (0, 0, 0, PB))


@sprite("nav_active")
def nav_active():
    W, H, P = 190, 170, 20
    c = Canvas(W + 2 * P, H + 2 * P)
    x0, y0, x1, y1 = P, P, P + W, P + H
    c.glow(c.rrect(x0, y0, x1, y1, 44), 10, C("#ffb02e"), 0.55)
    raised(c, (x0, y0, x1, y1), 44, BUTTONS["primary"][0], BUTTONS["primary"][1], BUTTONS["primary"][2],
           lip=10, outline=4, gloss=0.45, shadow=None)
    return spec(c, (P + 50, P + 50, P + 50, P + 50), (P, P, P, P))


@sprite("seg_track")
def seg_track():
    W, H, P = 300, 104, 6
    c = Canvas(W + 2 * P, H + 2 * P)
    x0, y0, x1, y1 = P, P, P + W, P + H
    c.paint(c.rrect(x0, y0 + 2, x1, y1 + 2, 40), WHITE, 0.08)
    m = c.rrect(x0, y0, x1, y1, 40)
    c.paint(m, C("#1b0c05"), 0.9)
    c.inner_shadow(m, dy=5, blur=5, opacity=0.65)
    return spec(c, (P + 44, P + 44, P + 44, P + 44), (P, P, P, P))


@sprite("seg_on")
def seg_on():
    """The selected segment: a cream pill in a gold rim, raised a little. Never orange: one primary per screen."""
    W, H, P, PB = 200, 88, 10, 14
    c = Canvas(W + 2 * P, H + P + PB)
    raised(c, (P, P, P + W, P + H), 34, BUTTONS["cream"][0], C("#c8902e"), C("#7a4a10"),
           lip=6, outline=5, gloss=0.5, shadow=(4, 5, 0.4))
    return spec(c, (P + 40, P + 38, P + 40, PB + 38), (P, P, P, PB))


@sprite("toggle_on")
def toggle_on():
    return make_toggle(True)


@sprite("toggle_off")
def toggle_off():
    return make_toggle(False)


def make_toggle(on):
    W, H, P = 150, 84, 12
    c = Canvas(W + 2 * P, H + 2 * P)
    x0, y0, x1, y1 = P, P, P + W, P + H
    m = c.rrect(x0, y0, x1, y1, H / 2)
    c.paint(m, C("#0e0603"))
    inner = c.rrect(x0 + 4, y0 + 4, x1 - 4, y1 - 4, H / 2 - 4)
    c.paint(inner, c.vgrad(y0, y1, [(0, C("#3d9b22")), (1, C("#6cd23a"))] if on else [(0, C("#22120a")), (1, C("#4a3020"))]))
    c.inner_shadow(inner, dy=4, blur=4, opacity=0.5)
    kx = x1 - H / 2 if on else x0 + H / 2
    knob = c.circle(kx, y0 + H / 2, H / 2 - 8)
    c.shadow(knob, dy=4, blur=4, opacity=0.5)
    c.paint(knob, c.vgrad(y0, y1, [(0, C("#ffffff")), (1, C("#dcd2c4"))]))
    c.bevel(knob, 5, strength=0.4, dark=0.25)
    return spec(c, (0, 0, 0, 0), (P, P, P, P))


# =====================================================================================
# Counters and progress
# =====================================================================================

@sprite("pill")
def pill():
    W, H, P, PB = 260, 84, 10, 18
    c = Canvas(W + 2 * P, H + P + PB)
    x0, y0, x1, y1 = P, P, P + W, P + H
    c.shadow(c.rrect(x0, y0, x1, y1, H / 2), dy=4, blur=5, opacity=0.4)
    m = c.rrect(x0, y0, x1, y1, H / 2)
    c.paint(m, C("#0c0502"))
    inner = c.rrect(x0 + 4, y0 + 4, x1 - 4, y1 - 4, H / 2 - 4)
    c.paint(inner, c.vgrad(y0, y1, [(0, C("#1c0d05")), (1, C("#3a1f10"))]))
    c.inner_shadow(inner, dy=4, blur=4, opacity=0.6)
    c.paint(c.rrect(x0 + 18, y1 - 10, x1 - 18, y1 - 6, 2), WHITE, 0.07)
    return spec(c, (P + 44, P + 42, P + 44, PB + 42), (P, P, P, PB))


@sprite("bar_track")
def bar_track():
    W, H, P = 300, 40, 6
    c = Canvas(W + 2 * P, H + 2 * P)
    x0, y0, x1, y1 = P, P, P + W, P + H
    c.paint(c.rrect(x0, y0 + 2, x1, y1 + 2, H / 2), WHITE, 0.10)
    m = c.rrect(x0, y0, x1, y1, H / 2)
    c.paint(m, C("#0f0703"))
    c.inner_shadow(m, dy=4, blur=3, opacity=0.6)
    return spec(c, (P + 22, P + 20, P + 22, P + 20), (P, P, P, P))


def make_fill(stops, edge):
    W, H, P = 300, 40, 2
    c = Canvas(W + 2 * P, H + 2 * P)
    x0, y0, x1, y1 = P, P, P + W, P + H
    m = c.rrect(x0, y0, x1, y1, H / 2)
    c.paint(m, edge)
    inner = c.rrect(x0 + 3, y0 + 3, x1 - 3, y1 - 3, H / 2 - 3)
    c.paint(inner, c.vgrad(y0, y1, stops))
    c.gloss(x0 + 10, y0 + 5, x1 - 10, y0 + H * 0.45, 8, 0.55, 0.1)
    return spec(c, (P + 22, P + 20, P + 22, P + 20), (P, P, P, P))


@sprite("fill_gold")
def fill_gold():
    return make_fill([(0, C("#ffe680")), (0.5, C("#ffb627")), (1, C("#e07a12"))], C("#7a3a06"))


@sprite("fill_green")
def fill_green():
    return make_fill([(0, C("#c4f56a")), (0.5, C("#5fcf33")), (1, C("#2f9b22"))], C("#13470b"))


@sprite("fill_blue")
def fill_blue():
    return make_fill([(0, C("#9be2ff")), (0.5, C("#36a8f5")), (1, C("#1b6ad4"))], C("#0b2a5a"))


@sprite("level_star")
def level_star():
    """A fat gold star; the level number is drawn over it in code."""
    S, P = 150, 14
    c = Canvas(S + 2 * P, S + 2 * P + 6)
    cx, cy = P + S / 2, P + S / 2 + 6
    outer = c.soften(c.poly(star_points(cx, cy, S / 2 + 4, S * 0.33)), 9)
    c.shadow(outer, dy=6, blur=6, opacity=0.5)
    c.paint(outer, C("#5e2503"))
    face = c.soften(c.poly(star_points(cx, cy, S / 2 - 3, S * 0.33 - 5)), 8)
    c.paint(face, c.vgrad(cy - S / 2, cy + S / 2, [(0, C("#fff3a0")), (0.45, C("#ffc12e")), (1, C("#e87c10"))]))
    c.bevel(face, 11, strength=0.6, dark=0.35)
    inner = c.soften(c.poly(star_points(cx, cy + 2, S * 0.33, S * 0.22)), 6)
    c.paint(inner, C("#c76a0c"), 0.35)
    c.inner_shadow(inner, dy=3, blur=3, opacity=0.35)
    return spec(c, (0, 0, 0, 0), (P, P, P, P + 6))


# =====================================================================================
# Badges, trophies, map
# =====================================================================================

DIVISIONS = {
    "bronze": ([(0, C("#ffd2a1")), (0.4, C("#d98a4b")), (1, C("#7c3c14"))], C("#3d1a06"), 1),
    "silver": ([(0, C("#ffffff")), (0.4, C("#e2ebf6")), (1, C("#8aa2c2"))], C("#26384f"), 2),
    "gold": ([(0, C("#fff3a6")), (0.45, C("#ffc93a")), (1, C("#c0700a"))], C("#5a2d02"), 3),
    "platinum": ([(0, C("#ffffff")), (0.45, C("#d2eef6")), (1, C("#6ea2b8"))], C("#143444"), 4),
    "diamond": ([(0, C("#eef8ff")), (0.45, C("#7cc6ff")), (1, C("#2556d9"))], C("#0d2160"), 5),
    "champion": ([(0, C("#ffc4ec")), (0.45, C("#d655d8")), (1, C("#5d1c96"))], C("#2a0846"), 6),
}


def make_division(kind):
    field, rim_dark, tier = DIVISIONS[kind]
    W, H, P = 220, 250, 20
    top_extra = 84 if kind == "champion" else 0  # the crown's gems stand ~70 px above the shield
    side_extra = 70 if kind in ("diamond", "champion") else 0
    bottom_extra = 16  # room for the drop shadow to fade out
    c = Canvas(W + 2 * P + 2 * side_extra, H + 2 * P + top_extra + bottom_extra)
    x0, y0 = P + side_extra, P + top_extra
    x1, y1 = x0 + W, y0 + H
    cx = (x0 + x1) / 2
    if kind in ("diamond", "champion"):
        # feathered wings fanning out behind the shield
        feather = [(0, C("#ffffff")), (1, C("#b9c8dd"))] if kind == "diamond" else GOLD
        for side in (-1, 1):
            for i in range(4):
                fx = cx + side * (W * 0.40 + i * 4)
                fy = y0 + H * 0.20 + i * 30
                length = 74 - i * 12
                ang = -35 + i * 22
                ang = ang if side > 0 else 180 - ang
                ox = fx + math.cos(math.radians(ang)) * length * 0.55
                oy = fy + math.sin(math.radians(ang)) * length * 0.55
                f_out = c.oval(ox, oy, length * 0.62, 17 - i * 1.5, ang)
                c.shadow(f_out, dy=4, blur=4, opacity=0.35)
                c.paint(f_out, rim_dark)
                f_in = c.oval(ox, oy, length * 0.62 - 4, 13 - i * 1.5, ang)
                c.paint(f_in, c.vgrad(oy - 20, oy + 20, feather))
                c.bevel(f_in, 5, strength=0.35, dark=0.25)
    outer = c.soften(c.poly(shield_points(x0, y0, x1, y1)), 6)
    c.shadow(outer, dy=10, blur=10, opacity=0.5)
    c.paint(outer, rim_dark)
    rim = c.soften(c.poly(shield_points(x0 + 5, y0 + 5, x1 - 5, y1 - 7)), 5)
    c.paint(rim, c.vgrad(y0, y1, field))
    c.bevel(rim, 10, strength=0.55, dark=0.35)
    inner = c.soften(c.poly(shield_points(x0 + 24, y0 + 26, x1 - 24, y1 - 34, shoulder=0.4)), 5)
    c.paint(inner, rim_dark, 0.55)
    inner2 = c.soften(c.poly(shield_points(x0 + 28, y0 + 30, x1 - 28, y1 - 40, shoulder=0.4)), 5)
    c.paint(inner2, c.vgrad(y0, y1, [(0, field[2][1] * 0.75), (1, field[1][1] * 0.9)]))
    c.inner_shadow(inner2, dy=6, blur=6, opacity=0.45)
    # emblem: a star for the upper divisions, a carrom coin for the lower
    ecy = y0 + H * 0.43
    if tier >= 3:
        star = c.soften(c.poly(star_points(cx, ecy, W * 0.24, W * 0.105)), 4)
        c.shadow(star, dy=4, blur=4, opacity=0.4)
        c.paint(star, c.vgrad(ecy - 50, ecy + 50, [(0, WHITE), (1, field[0][1])]))
        c.bevel(star, 6, strength=0.4, dark=0.3)
    else:
        coin = c.circle(cx, ecy, W * 0.2)
        c.shadow(coin, dy=4, blur=4, opacity=0.4)
        c.paint(coin, c.vgrad(ecy - 45, ecy + 45, [(0, WHITE), (1, field[1][1])]))
        c.bevel(coin, 6, strength=0.4, dark=0.3)
        c.paint(c.ring(cx, ecy, W * 0.14, W * 0.12), rim_dark, 0.5)
        c.paint(c.ring(cx, ecy, W * 0.08, W * 0.065), rim_dark, 0.5)
    # pips: one per tier along the bottom
    pips = min(tier, 3)
    for i in range(pips):
        px = cx + (i - (pips - 1) / 2) * 30
        pip = c.soften(c.poly(star_points(px, y0 + H * 0.73, 12, 5.5)), 1.5)
        c.paint(pip, WHITE, 0.95)
    if kind == "champion":
        crown_y = y0 - 18
        pts = [(cx - 62, crown_y + 34), (cx - 70, crown_y - 22), (cx - 34, crown_y + 6), (cx, crown_y - 44),
               (cx + 34, crown_y + 6), (cx + 70, crown_y - 22), (cx + 62, crown_y + 34)]
        crown = c.soften(c.poly(pts), 4)
        c.shadow(crown, dy=5, blur=5, opacity=0.4)
        c.paint(crown, C("#5a2d02"))
        crown_in = c.soften(c.poly([(x + (4 if x < cx else -4 if x > cx else 0), y + 5) for x, y in pts]), 3)
        c.paint(crown_in, c.vgrad(crown_y - 44, crown_y + 34, GOLD))
        c.bevel(crown_in, 5, strength=0.5, dark=0.3)
        for gx, gy in ((cx - 70, crown_y - 22), (cx, crown_y - 44), (cx + 70, crown_y - 22)):
            c.paint(c.circle(gx, gy, 9), C("#ff3b6b"))
            c.paint(c.circle(gx - 2, gy - 3, 3.5), WHITE, 0.8)
    c.gloss(x0 + 30, y0 + 12, x1 - 30, y0 + H * 0.3, 30, 0.22, 0.0)
    if kind in ("silver", "platinum", "diamond"):
        # a glint on the polished metal
        gx, gy = x1 - 52, y0 + 40
        c.glow(c.circle(gx, gy, 10), 10, WHITE, 0.8)
        c.paint(c.soften(c.poly(star_points(gx, gy, 26, 4.5, n=4, rot=-90)), 0.8), WHITE)
    return spec(c, (0, 0, 0, 0), (P + side_extra, P + top_extra, P + side_extra, P + bottom_extra))


for _k in DIVISIONS:
    sprite(f"div_{_k}")(lambda k=_k: make_division(k))


def grey_twin(src):
    """A sprite struck in warm grey and a little darker: how anything locked looks, everywhere."""
    def make():
        c, sl, pad = SPRITES[src]()
        lum = c.rgb[..., 0] * 0.3 + c.rgb[..., 1] * 0.59 + c.rgb[..., 2] * 0.11
        c.rgb = np.stack([lum * 0.86, lum * 0.82, lum * 0.79], -1).astype(np.float32)
        return c, sl, pad
    return make


for _k in DIVISIONS:
    sprite(f"div_{_k}_off")(grey_twin(f"div_{_k}"))


def make_trophy(metal):
    W, H, P = 200, 240, 16
    c = Canvas(W + 2 * P, H + 2 * P)
    x0, y0 = P, P
    cx = x0 + W / 2
    if metal == "empty":
        hi, lo, mid, rim = C("#5a3a26"), C("#2a160b"), C("#3f2717"), C("#1a0c05")
    elif metal == "silver":
        hi, lo, mid, rim = C("#ffffff"), C("#7a8796"), C("#c5ced8"), C("#2a323d")
    else:
        hi, lo, mid, rim = C("#fff4b0"), C("#b8680f"), C("#ffc23a"), C("#5a2d02")
    metal_x = lambda a, b: c.hgrad(a, b, [(0, lo), (0.22, mid), (0.38, hi), (0.6, mid), (1, lo)])
    # handles
    for side in (-1, 1):
        hx = cx + side * 66
        handle = c.ring(hx, y0 + 70, 40, 24) * (c.x * side > (cx + side * 40) * side)
        c.paint(handle, rim)
        c.paint(c.ring(hx, y0 + 70, 36, 28) * (c.x * side > (cx + side * 42) * side), mid)
    cup_pts = []
    for i in range(41):
        t = i / 40
        ang = math.pi * t
        cup_pts.append((cx - 74 * math.cos(ang), y0 + 18 + 104 * math.sin(ang) ** 1.3))
    cup = c.soften(c.poly([(cx - 78, y0 + 10), (cx + 78, y0 + 10)] + cup_pts[::-1]), 4)
    c.shadow(cup, dy=6, blur=6, opacity=0.4 if metal != "empty" else 0)
    c.paint(cup, rim)
    cup_in = c.soften(c.poly([(cx - 72, y0 + 15), (cx + 72, y0 + 15)] + [(x * 0.94 + cx * 0.06, y - 4) for x, y in cup_pts[::-1]]), 3)
    c.paint(cup_in, metal_x(cx - 74, cx + 74))
    c.paint(c.ellipse(cx - 70, y0 + 8, cx + 70, y0 + 28), lo, 0.9)
    stem = c.rrect(cx - 13, y0 + 118, cx + 13, y0 + 176, 6)
    c.paint(stem, rim)
    c.paint(c.rrect(cx - 9, y0 + 118, cx + 9, y0 + 176, 4), metal_x(cx - 10, cx + 10))
    knot = c.ellipse(cx - 26, y0 + 136, cx + 26, y0 + 156)
    c.paint(knot, rim)
    c.paint(c.ellipse(cx - 22, y0 + 139, cx + 22, y0 + 153), metal_x(cx - 22, cx + 22))
    base = c.rrect(cx - 60, y0 + 174, cx + 60, y0 + 196, 8)
    c.paint(base, rim)
    c.paint(c.rrect(cx - 56, y0 + 177, cx + 56, y0 + 193, 6), metal_x(cx - 56, cx + 56))
    block = c.rrect(cx - 74, y0 + 192, cx + 74, y0 + 236, 10)
    c.paint(block, C("#1a0c05"))
    c.paint(c.rrect(cx - 70, y0 + 195, cx + 70, y0 + 232, 8), c.vgrad(y0 + 192, y0 + 236, [(0, C("#6e3d20")), (1, C("#3a1d0d"))]))
    if metal != "empty":
        c.paint(c.rrect(cx - 34, y0 + 205, cx + 34, y0 + 222, 4), metal_x(cx - 34, cx + 34))
        star = c.soften(c.poly(star_points(cx, y0 + 64, 26, 11)), 2)
        c.paint(star, hi, 0.85)
        c.bevel(cup_in, 6, strength=0.35, dark=0.2)
    return spec(c, (0, 0, 0, 0), (P, P, P, P))


@sprite("trophy_gold")
def trophy_gold():
    return make_trophy("gold")


@sprite("trophy_silver")
def trophy_silver():
    return make_trophy("silver")


@sprite("trophy_empty")
def trophy_empty():
    return make_trophy("empty")


@sprite("plinth")
def plinth():
    W, H, P, PB = 260, 80, 16, 34
    c = Canvas(W + 2 * P, H + P + PB)
    x0, y0, x1, y1 = P, P, P + W, P + H
    top = c.ellipse(x0, y0, x1, y0 + 34)
    body = c.rrect(x0, y0 + 17, x1, y1, 14)
    c.shadow(np.clip(top + body, 0, 1), dy=8, blur=8, opacity=0.5)
    c.paint(body, c.hgrad(x0, x1, [(0, C("#2a1408")), (0.3, C("#7a4524")), (0.5, C("#8e5430")), (1, C("#2a1408"))]))
    c.paint(c.rrect(x0 + 70, y0 + 40, x1 - 70, y0 + 62, 5), c.vgrad(y0 + 40, y0 + 62, GOLD))
    c.paint(top, c.vgrad(y0, y0 + 34, [(0, C("#a8703f")), (1, C("#6a3c1f"))]))
    c.paint(c.ellipse(x0 + 4, y0 + 3, x1 - 4, y0 + 31), wood_grain(c, C("#5a2f15"), C("#9a6136"), seed=9))
    c.paint(c.ellipse(x0 + 4, y0 + 3, x1 - 4, y0 + 31) * c.alpha_v(y0, y0 + 34, 0.25, 0), WHITE)
    return spec(c, (60, 0, 60, 0), (P, P, P, PB))


def make_node(face, ring, size=150):
    P = 22
    c = Canvas(size + 2 * P, size + 2 * P + 10)
    cx, cy, R = P + size / 2, P + size / 2, size / 2
    base = c.circle(cx, cy + 8, R)
    c.shadow(base, dy=6, blur=8, opacity=0.5)
    c.paint(base, C("#1a0c05"))
    c.paint(c.circle(cx, cy + 8, R - 4), face[-1][1] * 0.55)
    top = c.circle(cx, cy, R)
    c.paint(top, ring)
    disc = c.circle(cx, cy, R - 7)
    c.paint(disc, c.vgrad(cy - R, cy + R, face))
    c.bevel(disc, 10, strength=0.5, dark=0.3)
    c.paint(c.ring(cx, cy, R - 18, R - 23), WHITE, 0.35)
    c.gloss(cx - R * 0.6, cy - R + 12, cx + R * 0.6, cy - R * 0.1, R * 0.5, 0.4, 0.0)
    return spec(c, (0, 0, 0, 0), (P, P, P, P + 10))


@sprite("node_open")
def node_open():
    return make_node(GOLD, C("#5e2503"))


@sprite("node_done")
def node_done():
    return make_node([(0, C("#c4f56a")), (0.5, C("#5fcf33")), (1, C("#2f9b22"))], C("#0c3807"))


@sprite("node_locked")
def node_locked():
    return make_node([(0, C("#9a8e84")), (1, C("#55493f"))], C("#241c16"))


@sprite("node_current")
def node_current():
    c, s, p = make_node([(0, C("#ffe3a0")), (0.5, C("#ff9a2e")), (1, C("#e5530f"))], C("#5e1e03"))
    return c, s, p


@sprite("lock_badge")
def lock_badge():
    S, P = 110, 12
    c = Canvas(S + 2 * P, S + 2 * P + 6)
    cx, cy = P + S / 2, P + S / 2
    disc = c.circle(cx, cy, S / 2)
    c.shadow(disc, dy=5, blur=5, opacity=0.5)
    c.paint(disc, C("#1b1410"))
    c.paint(c.circle(cx, cy, S / 2 - 5), c.vgrad(cy - S / 2, cy + S / 2, [(0, C("#8a8a94")), (1, C("#3e3f48"))]))
    c.bevel(c.circle(cx, cy, S / 2 - 5), 6, strength=0.4, dark=0.3)
    shackle = c.ring(cx, cy - 8, 20, 12) * (c.y < cy - 6)
    shackle += c.rrect(cx - 20, cy - 10, cx - 12, cy + 4, 2) + c.rrect(cx + 12, cy - 10, cx + 20, cy + 4, 2)
    c.paint(np.clip(shackle, 0, 1), C("#e8e8ee"))
    body = c.rrect(cx - 27, cy - 2, cx + 27, cy + 34, 8)
    c.paint(body, c.vgrad(cy - 2, cy + 34, GOLD))
    c.bevel(body, 4, strength=0.5, dark=0.3)
    c.paint(c.circle(cx, cy + 12, 6), C("#5a2d02"))
    c.paint(c.rrect(cx - 3, cy + 12, cx + 3, cy + 25, 2), C("#5a2d02"))
    return spec(c, (0, 0, 0, 0), (P, P, P, P + 6))


@sprite("chest")
def chest():
    W, H, P, PB = 240, 200, 20, 36
    c = Canvas(W + 2 * P, H + P + PB)
    x0, y0 = P, P
    x1, y1 = x0 + W, y0 + H
    body = c.rrect(x0 + 6, y0 + 86, x1 - 6, y1, 18)
    lid = np.clip(c.rrect(x0, y0, x1, y0 + 110, 60) * (c.y < y0 + 100) + c.rrect(x0, y0 + 50, x1, y0 + 100, 8), 0, 1)
    allm = np.clip(body + lid, 0, 1)
    c.shadow(allm, dy=10, blur=10, opacity=0.55)
    c.paint(allm, C("#1e0d04"))
    c.paint(c.rrect(x0 + 12, y0 + 92, x1 - 12, y1 - 6, 14), wood_grain(c, C("#6a3415"), C("#b06a35"), seed=31, stretch=30))
    lid_in = np.clip(c.rrect(x0 + 6, y0 + 6, x1 - 6, y0 + 110, 54) * (c.y < y0 + 94) + c.rrect(x0 + 6, y0 + 50, x1 - 6, y0 + 94, 6), 0, 1)
    c.paint(lid_in, wood_grain(c, C("#74391a"), C("#c27a40"), seed=32, stretch=30))
    c.paint(lid_in * c.alpha_v(y0, y0 + 94, 0.3, 0.0), WHITE)
    c.paint(c.rrect(x0 + 12, y0 + 92, x1 - 12, y1 - 6, 14) * c.alpha_v(y0 + 92, y1, 0.0, 0.4), BLACK)
    for bx in (x0 + 40, x1 - 64):
        band = c.rrect(bx, y0 + 4, bx + 24, y1 - 2, 6)
        c.paint(band, C("#5a2d02"))
        c.paint(c.rrect(bx + 3, y0 + 7, bx + 21, y1 - 5, 4), c.hgrad(bx, bx + 24, [(0, C("#b8701a")), (0.4, C("#fff2a8")), (1, C("#c98b25"))]))
    rim = c.rrect(x0 + 2, y0 + 92, x1 - 2, y0 + 106, 5)
    c.paint(rim, C("#5a2d02"))
    c.paint(c.rrect(x0 + 4, y0 + 94, x1 - 4, y0 + 104, 4), c.vgrad(y0 + 92, y0 + 106, GOLD))
    plate_ = c.rrect(x0 + W / 2 - 28, y0 + 82, x0 + W / 2 + 28, y0 + 140, 10)
    c.paint(plate_, C("#5a2d02"))
    c.paint(c.rrect(x0 + W / 2 - 24, y0 + 86, x0 + W / 2 + 24, y0 + 136, 8), c.vgrad(y0 + 82, y0 + 140, GOLD))
    c.bevel(c.rrect(x0 + W / 2 - 24, y0 + 86, x0 + W / 2 + 24, y0 + 136, 8), 4, strength=0.5, dark=0.3)
    c.paint(c.circle(x0 + W / 2, y0 + 104, 7), C("#3a1a02"))
    c.paint(c.poly([(x0 + W / 2 - 4, y0 + 106), (x0 + W / 2 + 4, y0 + 106), (x0 + W / 2 + 6, y0 + 124), (x0 + W / 2 - 6, y0 + 124)]), C("#3a1a02"))
    return spec(c, (0, 0, 0, 0), (P, P, P, PB))


@sprite("chest_open")
def chest_open():
    """The chest thrown open: lid tipped back, light and coins spilling from inside."""
    W, H, P = 240, 250, 64  # wide padding: the inner glow must fade out inside the texture
    c = Canvas(W + 2 * P, H + 2 * P)
    x0, y0 = P, P
    x1, y1 = x0 + W, y0 + H
    by0 = y0 + 136  # top of the body (its rim)
    body = c.rrect(x0 + 6, by0, x1 - 6, y1, 18)
    # lid tipped back: a shallow slab seen from inside, above and behind the rim
    lid_out = c.poly([(x0 + 4, by0 + 4), (x1 - 4, by0 + 4), (x1 - 22, y0 + 40), (x0 + 22, y0 + 40)])
    lid_out = np.clip(lid_out + c.rrect(x0 + 22, y0 + 18, x1 - 22, y0 + 60, 26), 0, 1)
    c.shadow(np.clip(body + lid_out, 0, 1), dy=10, blur=10, opacity=0.55)
    c.paint(lid_out, C("#1e0d04"))
    lid_in = c.poly([(x0 + 14, by0 + 2), (x1 - 14, by0 + 2), (x1 - 30, y0 + 46), (x0 + 30, y0 + 46)])
    lid_in = np.clip(lid_in + c.rrect(x0 + 30, y0 + 26, x1 - 30, y0 + 58, 20), 0, 1)
    c.paint(lid_in, wood_grain(c, C("#3e1e0c"), C("#7a4422"), seed=33, stretch=30))
    c.paint(lid_in * c.alpha_v(y0 + 26, by0, 0.0, 0.45), BLACK)
    for bx in (x0 + 46, x1 - 70):
        band = c.poly([(bx - 4, by0 + 2), (bx + 22, by0 + 2), (bx + 18 + (bx - x0 - W / 2) * -0.08, y0 + 30), (bx + 2 + (bx - x0 - W / 2) * -0.08, y0 + 30)])
        c.paint(band, c.vgrad(y0 + 30, by0, [(0, C("#fff2a8")), (1, C("#b8701a"))]), 0.9)
    # light from inside, washing up over the lid
    mouth = c.ellipse(x0 + 14, by0 - 20, x1 - 14, by0 + 22)
    beam = c.radial(x0 + W / 2, by0, W * 0.62, [(0, WHITE), (1, WHITE)])
    fall = np.clip(1 - np.sqrt(((c.x - x0 - W / 2) / (W * 0.55)) ** 2 + ((c.y - by0) / (H * 0.62)) ** 2), 0, 1) ** 1.5
    c.paint(lid_in * fall, C("#ffcf5a"), 0.75)
    c.glow(mouth, 22, C("#ffe27a"), 1.0)
    c.paint(fall * (c.y < by0), C("#fff1b0"), 0.25)
    c.paint(mouth, c.radial(x0 + W / 2, by0, W * 0.5, [(0, C("#fff8d0")), (0.6, C("#ffd257")), (1, C("#e9a12b"))], sy=0.4))
    # coins heaped in the mouth
    rng = np.random.default_rng(5)
    for i in range(9):
        cx = x0 + 44 + i * 19 + rng.uniform(-4, 4)
        cy = by0 - 6 - 10 * math.sin(math.pi * i / 8) + rng.uniform(-3, 3)
        coin = c.ellipse(cx - 17, cy - 9, cx + 17, cy + 9)
        c.paint(coin, C("#8a4a06"))
        c.paint(c.ellipse(cx - 15, cy - 8, cx + 15, cy + 6), c.vgrad(cy - 8, cy + 6, [(0, C("#fff3a0")), (1, C("#e9a12b"))]))
    # the body, as on the closed chest
    c.paint(body, C("#1e0d04"))
    c.paint(c.rrect(x0 + 12, by0 + 6, x1 - 12, y1 - 6, 14), wood_grain(c, C("#6a3415"), C("#b06a35"), seed=31, stretch=30))
    c.paint(c.rrect(x0 + 12, by0 + 6, x1 - 12, y1 - 6, 14) * c.alpha_v(by0, y1, 0.0, 0.4), BLACK)
    for bx in (x0 + 40, x1 - 64):
        band = c.rrect(bx, by0, bx + 24, y1 - 2, 6)
        c.paint(band, C("#5a2d02"))
        c.paint(c.rrect(bx + 3, by0 + 3, bx + 21, y1 - 5, 4), c.hgrad(bx, bx + 24, [(0, C("#b8701a")), (0.4, C("#fff2a8")), (1, C("#c98b25"))]))
    rim = c.rrect(x0 + 2, by0 - 4, x1 - 2, by0 + 12, 5)
    c.paint(rim, C("#5a2d02"))
    c.paint(c.rrect(x0 + 4, by0 - 2, x1 - 4, by0 + 10, 4), c.vgrad(by0 - 4, by0 + 12, GOLD))
    plate_ = c.rrect(x0 + W / 2 - 28, by0 + 6, x0 + W / 2 + 28, by0 + 56, 10)
    c.paint(plate_, C("#5a2d02"))
    inner = c.rrect(x0 + W / 2 - 24, by0 + 10, x0 + W / 2 + 24, by0 + 52, 8)
    c.paint(inner, c.vgrad(by0 + 6, by0 + 56, GOLD))
    c.bevel(inner, 4, strength=0.5, dark=0.3)
    # sparkles
    for (sx, sy, r) in ((x0 + 40, y0 + 92, 9), (x1 - 36, y0 + 76, 11), (x0 + W / 2 + 6, y0 + 70, 7)):
        c.paint(c.soften(c.poly(star_points(sx, sy, r, r * 0.25, n=4, rot=-90)), 0.8), C("#fffbe0"))
    return spec(c, (0, 0, 0, 0), (P, P, P, P))


def make_star(filled, S=120):
    P = 14
    c = Canvas(S + 2 * P, S + 2 * P + 6)
    cx, cy = P + S / 2, P + S / 2 + 4
    outer = c.soften(c.poly(star_points(cx, cy, S / 2, S * 0.26)), 6)
    if filled:
        c.shadow(outer, dy=5, blur=5, opacity=0.5)
        c.paint(outer, C("#6a2e04"))
        face = c.soften(c.poly(star_points(cx, cy, S / 2 - 6, S * 0.26 - 4)), 5)
        c.paint(face, c.vgrad(cy - S / 2, cy + S / 2, [(0, C("#fff6b0")), (0.4, C("#ffd236")), (1, C("#f08c12"))]))
        c.bevel(face, 9, strength=0.6, dark=0.3)
        c.gloss(cx - S * 0.25, cy - S * 0.42, cx + S * 0.25, cy - S * 0.02, 10, 0.0, 0.0)
        c.paint(c.soften(c.poly(star_points(cx - 4, cy - 6, S * 0.17, S * 0.07)), 2), WHITE, 0.35)
    else:
        c.paint(c.shift(outer, 0, 2), WHITE, 0.12)
        c.paint(outer, C("#1a0c05"), 0.85)
        c.inner_shadow(outer, dy=4, blur=4, opacity=0.7)
    return spec(c, (0, 0, 0, 0), (P, P, P, P + 6))


@sprite("star_on")
def star_on():
    return make_star(True)


@sprite("star_off")
def star_off():
    return make_star(False)


def make_frame(stops, rim, S=220, ring=16):
    P = 18
    c = Canvas(S + 2 * P, S + 2 * P + 6)
    cx, cy, R = P + S / 2, P + S / 2, S / 2
    outer = c.circle(cx, cy, R)
    c.shadow(c.ring(cx, cy, R, R - ring - 4), dy=6, blur=7, opacity=0.5)
    band = c.ring(cx, cy, R, R - ring - 4)
    c.paint(band, rim)
    face = c.ring(cx, cy, R - 3, R - ring - 1)
    c.paint(face, c.vgrad(cy - R, cy + R, stops))
    c.bevel(np.clip(c.circle(cx, cy, R - 3), 0, 1), ring * 0.5, strength=0.55, dark=0.35)
    # the bevel pass also tinted the hole; clear it so a portrait shows through
    c.erase(c.circle(cx, cy, R - ring - 1))
    c.paint(c.ring(cx, cy, R - ring - 1, R - ring - 4), rim, 0.9)
    return spec(c, (0, 0, 0, 0), (P, P, P, P + 6))


@sprite("frame_gold")
def frame_gold():
    return make_frame(GOLD, C("#4a2202"))


@sprite("frame_silver")
def frame_silver():
    return make_frame([(0, C("#ffffff")), (0.5, C("#c6d0dc")), (1, C("#6e7d8f"))], C("#232a33"))


@sprite("frame_wood")
def frame_wood():
    return make_frame([(0, C("#c28552")), (0.5, C("#8a5230")), (1, C("#4e2a14"))], C("#1e0d04"))


@sprite("frame_blue")
def frame_blue():
    return make_frame([(0, C("#a9e3ff")), (0.5, C("#3a9cf2")), (1, C("#1b4fa8"))], C("#0a2250"))


@sprite("ring_track")
def ring_track():
    S, P = 240, 4
    c = Canvas(S + 2 * P, S + 2 * P)
    cx, cy, R = P + S / 2, P + S / 2, S / 2
    c.paint(c.ring(cx, cy, R, R - 16), C("#0c0502"), 0.85)
    c.inner_shadow(c.ring(cx, cy, R, R - 16), dy=3, blur=3, opacity=0.5)
    return spec(c, (0, 0, 0, 0), (P, P, P, P))


@sprite("dialogue")
def dialogue():
    """A cream speech box; its tail sits in the top-left corner so slicing never stretches it."""
    W, H, P, PB = 600, 260, 60, 48
    c = Canvas(W + 2 * P, H + P + PB)
    x0, y0, x1, y1 = P, P, P + W, P + H
    tail = c.soften(c.poly([(x0 + 4, y0 + 46), (x0 - 34, y0 + 62), (x0 + 4, y0 + 96)]), 3)
    body = c.rrect(x0, y0, x1, y1, 40)
    allm = np.clip(body + tail, 0, 1)
    c.shadow(allm, dy=10, blur=14, opacity=0.5)
    c.paint(allm, C("#5a3816"))
    lip = c.rrect(x0 + 5, y0 + 5, x1 - 5, y1 - 5, 35)
    c.paint(lip, C("#c49766"))
    face = np.clip(c.rrect(x0 + 5, y0 + 5, x1 - 5, y1 - 15, 35) + c.soften(c.poly([(x0 + 10, y0 + 51), (x0 - 25, y0 + 63), (x0 + 10, y0 + 91)]), 2), 0, 1)
    c.paint(face, c.vgrad(y0, y1, [(0, C("#fffaf0")), (0.7, C("#f9ead0")), (1, C("#efd7ae"))]))
    c.bevel(face, 5, strength=0.3, dark=0.15)
    return spec(c, (P + 60, P + 110, P + 60, PB + 60), (P, P, P, PB))


# =====================================================================================
# Medals (badges, tier emblems), the trophy shelf and a miniature board
# =====================================================================================

MEDALS = {
    #          face stops                                                   ribbon            ribbon dark      rim
    "gold": ([(0, C("#fff3a6")), (0.5, C("#ffc93a")), (1, C("#d08414"))], C("#e0452b"), C("#8a1c0e"), GOLD),
    "blue": ([(0, C("#9fe0ff")), (0.5, C("#3a9cf2")), (1, C("#1b55b8"))], C("#ffb627"), C("#a8540c"), GOLD),
    "red": ([(0, C("#ffa094")), (0.5, C("#ec4434")), (1, C("#a8180f"))], C("#3a9cf2"), C("#134c97"), GOLD),
    "purple": ([(0, C("#dcb8ff")), (0.5, C("#9a5cf0")), (1, C("#5a24b8"))], C("#ffb627"), C("#a8540c"), GOLD),
    "green": ([(0, C("#c8f58a")), (0.5, C("#5cc832")), (1, C("#24871c"))], C("#e0452b"), C("#8a1c0e"), GOLD),
    "teal": ([(0, C("#a8f5ea")), (0.5, C("#2ec9b6")), (1, C("#0e7d74"))], C("#ffb627"), C("#a8540c"), GOLD),
    "orange": ([(0, C("#ffe0a0")), (0.5, C("#ff9a2e")), (1, C("#d0500c"))], C("#3a9cf2"), C("#134c97"), GOLD),
    "off": ([(0, C("#8a8078")), (0.5, C("#5f5650")), (1, C("#3f3833"))], C("#4a423c"), C("#2a2420"),
            [(0, C("#b5aca4")), (0.5, C("#8a8078")), (1, C("#4f4741"))]),
}


def make_medal(kind):
    """A round medal on two ribbon tails. The shape box is the disc; the tails hang into the padding."""
    face, ribbon, ribbon_dark, rim = MEDALS[kind]
    S, P, PB = 200, 20, 96
    c = Canvas(S + 2 * P, S + P + PB)
    cx, cy, R = P + S / 2, P + S / 2, S / 2
    tails = np.zeros((c.H, c.W), np.float32)
    for side in (-1, 1):
        x_top = cx + side * 34
        x_bot = cx + side * 62
        y_top, y_bot = cy + R * 0.45, cy + R + 78
        notch = 22
        pts = [(x_top - 26, y_top), (x_top + 26, y_top), (x_bot + 27, y_bot), (x_bot, y_bot - notch), (x_bot - 27, y_bot)]
        t = c.soften(c.poly(pts), 2)
        tails = np.clip(tails + t, 0, 1)
        c.shadow(t, dy=5, blur=5, opacity=0.4)
        c.paint(t, ribbon_dark)
        inner = c.soften(c.poly([(x + (4 if x < (x_top + x_bot) / 2 else -4), y + (3 if y < y_bot - 1 else -4)) for x, y in pts]), 2)
        c.paint(inner, c.hgrad(min(x_top, x_bot) - 30, max(x_top, x_bot) + 30, [(0, ribbon_dark), (0.35, ribbon), (0.65, ribbon), (1, ribbon_dark)]))
        c.paint(inner * c.alpha_v(y_top, y_bot, 0.25, 0.0), WHITE)
    disc = c.circle(cx, cy, R)
    c.shadow(disc, dy=8, blur=9, opacity=0.5)
    c.paint(disc, C("#2a1606") if kind != "off" else C("#1e1a17"))
    band = c.circle(cx, cy, R - 4)
    c.paint(band, c.vgrad(cy - R, cy + R, rim))
    c.bevel(band, 9, strength=0.55, dark=0.35)
    # a ring of small beads around the rim, like a struck medal
    for k in range(28):
        a = 2 * math.pi * k / 28
        c.paint(c.circle(cx + (R - 12) * math.cos(a), cy + (R - 12) * math.sin(a), 2.6), WHITE, 0.45 if kind != "off" else 0.2)
    c.paint(c.circle(cx, cy, R - 22), C("#2a1606") if kind != "off" else C("#1e1a17"), 0.85)
    f = c.circle(cx, cy, R - 25)
    c.paint(f, c.vgrad(cy - R, cy + R, face))
    c.inner_shadow(f, dy=5, blur=6, opacity=0.4)
    c.paint(c.ring(cx, cy, R - 36, R - 39), WHITE, 0.25)
    c.gloss(cx - R * 0.55, cy - R + 28, cx + R * 0.55, cy - R * 0.05, R * 0.45, 0.32, 0.0)
    return spec(c, (0, 0, 0, 0), (P, P, P, PB))


for _k in MEDALS:
    sprite(f"medal_{_k}")(lambda k=_k: make_medal(k))


@sprite("mini_board")
def mini_board():
    """A carrom board seen from above: frame, maple surface, pockets and the printed lines."""
    S, P, PB = 200, 14, 24
    c = Canvas(S + 2 * P, S + P + PB)
    x0, y0, x1, y1 = P, P, P + S, P + S
    frame = c.rrect(x0, y0, x1, y1, 18)
    c.shadow(frame, dy=8, blur=8, opacity=0.5)
    c.paint(frame, C("#1e0d04"))
    c.paint(c.rrect(x0 + 3, y0 + 3, x1 - 3, y1 - 3, 15), wood_grain(c, C("#5a2c12"), C("#9a5a2c"), seed=41, stretch=20))
    c.bevel(c.rrect(x0 + 3, y0 + 3, x1 - 3, y1 - 3, 15), 6, strength=0.4, dark=0.3)
    b = 24
    surf = c.rrect(x0 + b, y0 + b, x1 - b, y1 - b, 4)
    c.paint(surf, c.radial((x0 + x1) / 2, (y0 + y1) / 2, S * 0.7, [(0, C("#f8e2b4")), (1, C("#d8b47a"))]))
    c.noise(surf, 0.03, seed=42)
    c.inner_shadow(surf, dy=3, blur=3, opacity=0.5)
    ink = C("#5a2a10")
    cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
    for r_out, r_in in ((26, 24), (11, 9.5)):
        c.paint(c.ring(cx, cy, r_out, r_in), ink, 0.75)
    inner = 42
    for (ax, ay, bx, by) in ((x0 + inner, y0 + inner, x1 - inner, y0 + inner + 7), (x0 + inner, y1 - inner - 7, x1 - inner, y1 - inner),
                             (x0 + inner, y0 + inner, x0 + inner + 7, y1 - inner), (x1 - inner - 7, y0 + inner, x1 - inner, y1 - inner)):
        c.paint(c.rrect(ax, ay, bx, by, 3) - c.rrect(ax + 1.5, ay + 1.5, bx - 1.5, by - 1.5, 2), ink, 0.75)
    for px, py in ((x0 + inner + 3.5, y0 + inner + 3.5), (x1 - inner - 3.5, y0 + inner + 3.5), (x0 + inner + 3.5, y1 - inner - 3.5), (x1 - inner - 3.5, y1 - inner - 3.5)):
        c.paint(c.circle(px, py, 4.5), C("#c8102e"), 0.9)
    for px, py in ((x0 + b + 9, y0 + b + 9), (x1 - b - 9, y0 + b + 9), (x0 + b + 9, y1 - b - 9), (x1 - b - 9, y1 - b - 9)):
        c.paint(c.circle(px, py, 10), C("#0b0503"))
        c.paint(c.ring(px, py, 10, 8.5), C("#c99a4a"), 0.8)
    for k, (dx, dy) in enumerate(((0, 0), (-7, -6), (7, -6), (-7, 6), (7, 6), (0, -12), (0, 12))):
        col = C("#c8102e") if k == 0 else (C("#f2e8d5") if k % 2 else C("#2b2522"))
        c.paint(c.circle(cx + dx, cy + dy, 4.2), col)
    c.gloss(x0 + 6, y0 + 4, x1 - 6, y0 + 60, 14, 0.18, 0.0)
    return spec(c, (0, 0, 0, 0), (P, P, P, PB))


@sprite("shelf")
def shelf():
    """A wooden shelf plank that trophies stand on; stretches sideways."""
    W, H, P, PB = 400, 64, 16, 40
    c = Canvas(W + 2 * P, H + P + PB)
    x0, y0, x1, y1 = P, P, P + W, P + H
    plank = c.rrect(x0, y0, x1, y1, 10)
    c.shadow(plank, dy=16, blur=14, opacity=0.6)
    c.paint(plank, C("#1a0b04"))
    top = c.rrect(x0 + 3, y0 + 3, x1 - 3, y0 + 24, 8)
    c.paint(top, wood_grain(c, C("#8a5230"), C("#c48a52"), seed=51, stretch=60, rings=0.4))
    c.paint(top * c.alpha_v(y0, y0 + 24, 0.25, 0.0), WHITE)
    front = c.rrect(x0 + 3, y0 + 22, x1 - 3, y1 - 3, 8)
    c.paint(front, wood_grain(c, C("#4a2410"), C("#7a4422"), seed=52, stretch=60, rings=0.3))
    c.paint(c.rrect(x0 + 3, y0 + 22, x1 - 3, y0 + 25, 1), C("#1a0b04"), 0.6)
    c.paint(front * c.alpha_v(y0 + 22, y1, 0.0, 0.35), BLACK)
    return spec(c, (40, 0, 40, 0), (P, P, P, PB))


# =====================================================================================
# Currency and reward icons
# =====================================================================================

@sprite("icon_coin")
def icon_coin():
    S, P = 96, 8
    c = Canvas(S + 2 * P, S + 2 * P + 4)
    cx, cy, R = P + S / 2, P + S / 2, S / 2
    edge = c.circle(cx, cy + 4, R - 1)
    c.shadow(edge, dy=3, blur=3, opacity=0.45)
    c.paint(edge, C("#8a4a06"))
    top = c.circle(cx, cy, R - 1)
    c.paint(top, C("#5e2c02"))
    face = c.circle(cx, cy, R - 4)
    c.paint(face, c.vgrad(cy - R, cy + R, [(0, C("#fff3a0")), (0.45, C("#ffc93a")), (1, C("#d6820f"))]))
    c.bevel(face, 7, strength=0.55, dark=0.35)
    inner = c.circle(cx, cy, R * 0.66)
    c.paint(c.ring(cx, cy, R * 0.68, R * 0.62), C("#b8680f"), 0.8)
    c.paint(inner, c.vgrad(cy - R * 0.66, cy + R * 0.66, [(0, C("#ffcf45")), (1, C("#ffe27a"))]))
    star = c.soften(c.poly(star_points(cx, cy + 1, R * 0.42, R * 0.18)), 1.5)
    c.paint(c.shift(star, 0, 1.5), C("#a85a08"), 0.8)
    c.paint(star, C("#fff6c8"))
    return spec(c, (0, 0, 0, 0), (P, P, P, P + 4))


@sprite("icon_card")
def icon_card():
    S, P = 96, 8
    c = Canvas(S + 2 * P, S + 2 * P + 4)
    x0, y0 = P + 10, P + 2
    x1, y1 = P + S - 10, P + S - 2
    back = c.rrect(x0 + 8, y0 + 2, x1 + 8, y1 - 4, 10)
    c.paint(back, C("#2a0a52"))
    c.paint(c.rrect(x0 + 11, y0 + 5, x1 + 5, y1 - 7, 8), C("#7d4fe0"))
    card_ = c.rrect(x0, y0 + 6, x1, y1, 10)
    c.shadow(card_, dy=3, blur=3, opacity=0.45)
    c.paint(card_, C("#22084a"))
    face = c.rrect(x0 + 3, y0 + 9, x1 - 3, y1 - 3, 8)
    c.paint(face, c.vgrad(y0, y1, [(0, C("#c8a4ff")), (0.5, C("#8b55f0")), (1, C("#5a26c4"))]))
    c.paint(c.rrect(x0 + 8, y0 + 14, x1 - 8, y1 - 8, 5), WHITE, 0.0)
    c.paint(np.clip(c.rrect(x0 + 8, y0 + 14, x1 - 8, y1 - 8, 5) - c.rrect(x0 + 11, y0 + 17, x1 - 11, y1 - 11, 3), 0, 1), WHITE, 0.6)
    star = c.soften(c.poly(star_points((x0 + x1) / 2, (y0 + y1) / 2 + 4, 17, 7.5)), 1.2)
    c.paint(star, C("#ffe27a"))
    c.bevel(face, 5, strength=0.4, dark=0.25)
    return spec(c, (0, 0, 0, 0), (P, P, P, P + 4))


@sprite("icon_xp")
def icon_xp():
    S, P = 96, 8
    c = Canvas(S + 2 * P, S + 2 * P + 4)
    cx, cy, R = P + S / 2, P + S / 2, S / 2
    pts = [(cx + R * math.cos(math.radians(a)), cy + R * math.sin(math.radians(a))) for a in range(-90, 270, 60)]
    hexm = c.soften(c.poly(pts), 4)
    c.shadow(hexm, dy=3, blur=3, opacity=0.45)
    c.paint(hexm, C("#0a2553"))
    inner = c.soften(c.poly([(cx + (R - 5) * math.cos(math.radians(a)), cy + (R - 5) * math.sin(math.radians(a))) for a in range(-90, 270, 60)]), 3)
    c.paint(inner, c.vgrad(cy - R, cy + R, [(0, C("#a8e8ff")), (0.5, C("#3aa4f5")), (1, C("#1b5fd0"))]))
    c.bevel(inner, 7, strength=0.55, dark=0.3)
    im = Image.new("L", (c.W, c.H), 0)
    d = ImageDraw.Draw(im)
    f = font("Baloo2-ExtraBold.ttf", int(40 * c.ss))
    d.text((cx * c.ss, (cy + 3) * c.ss), "XP", font=f, fill=255, anchor="mm")
    txt = np.asarray(im, np.float32) / 255
    c.paint(c.shift(txt, 0, 2), C("#0a2553"), 0.8)
    c.paint(txt, WHITE)
    return spec(c, (0, 0, 0, 0), (P, P, P, P + 4))


# =====================================================================================
# Table pieces for the HUD
# =====================================================================================

STRIKER_SKINS = {
    # ring, inner ring, star
    "classic": ([(0, C("#e8463c")), (1, C("#a3141b"))], C("#1d4fa8"), [(0, C("#ffd65a")), (1, C("#e08a12"))]),
    "emerald": ([(0, C("#4fd27a")), (1, C("#127a3c"))], C("#f2b52a"), [(0, C("#fff3b0")), (1, C("#f0b020"))]),
}


def draw_striker(c, cx, cy, R, skin="classic", shadow=True):
    """The striker seen from above: an acrylic disc with a printed ring and star."""
    ring_cols, inner_col, star_cols = STRIKER_SKINS[skin]
    disc = c.circle(cx, cy, R)
    if shadow:
        c.shadow(disc, dy=R * 0.09, blur=R * 0.09, opacity=0.55)
    c.paint(disc, C("#2b2016"))
    face = c.circle(cx, cy, R - max(2, R * 0.04))
    c.paint(face, c.radial(cx - R * 0.2, cy - R * 0.25, R * 1.3, [(0, C("#fffdf6")), (0.6, C("#f1e8d6")), (1, C("#cbbca2"))]))
    c.paint(c.ring(cx, cy, R * 0.80, R * 0.62), c.vgrad(cy - R, cy + R, ring_cols))
    c.paint(c.ring(cx, cy, R * 0.60, R * 0.56), inner_col)
    st = c.soften(c.poly(star_points(cx, cy, R * 0.46, R * 0.2, n=8, rot=-90)), max(0.8, R * 0.02))
    c.paint(st, c.vgrad(cy - R * 0.5, cy + R * 0.5, star_cols))
    c.paint(c.circle(cx, cy, R * 0.13), ring_cols[-1][1])
    c.paint(c.circle(cx, cy, R * 0.07), C("#fff3c4"))
    c.bevel(face, R * 0.12, strength=0.5, dark=0.3)
    gl = c.ellipse(cx - R * 0.62, cy - R * 0.85, cx + R * 0.35, cy - R * 0.1)
    c.paint(gl * c.alpha_v(cy - R * 0.85, cy - R * 0.1, 0.55, 0.0) * face, WHITE)
    return disc


COIN_LOOKS = {
    #          highlight          body               shade              rim
    "white": (C("#fffbf2"), C("#f2e8d5"), C("#c4b08c"), C("#7d6a4a")),
    "black": (C("#7a6b64"), C("#2b2522"), C("#120e0c"), C("#3a302a")),
    "queen": (C("#ff7880"), C("#c8102e"), C("#76061a"), C("#330209")),
}


def draw_coin(c, cx, cy, R, kind, shadow=True):
    """A lacquered carrom coin from above: turned grooves, a rim bevel and a soft highlight."""
    hi, body, shade, rim = COIN_LOOKS[kind]
    disc = c.circle(cx, cy, R)
    if shadow:
        c.shadow(disc, dy=R * 0.16, blur=R * 0.18, opacity=0.55)
    c.paint(disc, rim)
    face = c.circle(cx, cy, R * 0.93)
    c.paint(face, c.radial(cx - R * 0.32, cy - R * 0.38, R * 1.6, [(0, hi), (0.45, body), (1, shade)]))
    for ro, ri in ((0.80, 0.74), (0.55, 0.50), (0.28, 0.24)):
        groove = c.ring(cx, cy, R * ro, R * ri)
        c.paint(groove, shade, 0.5)
        c.paint(c.shift(groove, 0, R * 0.035) * (1 - groove), hi, 0.22)
    if kind == "queen":
        c.paint(c.ring(cx, cy, R * 0.69, R * 0.62), c.vgrad(cy - R, cy + R, GOLD), 0.95)
    c.bevel(face, R * 0.16, strength=0.45, dark=0.35)
    gl = c.ellipse(cx - R * 0.66, cy - R * 0.82, cx + R * 0.24, cy - R * 0.18)
    c.paint(gl * c.alpha_v(cy - R * 0.82, cy - R * 0.18, 0.45, 0.0) * face, WHITE)
    return disc


def streaks(c, x0, y0, x1, y1, width, opacity=0.5):
    """A motion trail: a tapered white stroke from (x0, y0) fading out by (x1, y1)."""
    n = 48
    for i in range(n):
        t = i / (n - 1)
        x, y = x0 + (x1 - x0) * t, y0 + (y1 - y0) * t
        r = width * (1 - t * 0.85) / 2
        c.paint(c.circle(x, y, r), WHITE, opacity * (1 - t) ** 1.5 / 6)


@sprite("striker")
def striker():
    S, P = 150, 16
    c = Canvas(S + 2 * P, S + 2 * P + 8)
    draw_striker(c, P + S / 2, P + S / 2, S / 2)
    return spec(c, (0, 0, 0, 0), (P, P, P, P + 8))


def make_coin(kind):
    S, P, PB = 80, 16, 30
    c = Canvas(S + 2 * P, S + P + PB)
    draw_coin(c, P + S / 2, P + S / 2, S / 2, kind)
    return spec(c, (0, 0, 0, 0), (P, P, P, PB))


for _k in COIN_LOOKS:
    sprite(f"coin_{_k}")(lambda k=_k: make_coin(k))


# =====================================================================================
# Tile art: small illustrations for the lobby's mode tiles
# =====================================================================================

@sprite("art_break")
def art_break():
    """Versus the computer: the striker flying into a racked cluster around the queen."""
    W, H, P = 270, 226, 16
    c = Canvas(W + 2 * P, H + 2 * P)
    qx, qy, R = P + 176, P + 78, 25
    spots = [(0, "white"), (60, "black"), (120, "white"), (180, "black"), (240, "white"), (300, "black")]
    for ang, kind in sorted(spots, key=lambda s: math.sin(math.radians(s[0]))):
        a = math.radians(ang)
        draw_coin(c, qx + 2 * R * 1.02 * math.cos(a), qy + 2 * R * 1.02 * math.sin(a), R, kind)
    draw_coin(c, qx, qy, R, "queen")
    sx, sy, SR = P + 84, P + 160, 40
    streaks(c, sx - 14, sy + 14, sx - 74, sy + 74, 62, 0.9)
    draw_striker(c, sx, sy, SR)
    return spec(c, (0, 0, 0, 0), (P, P, P, P))


@sprite("art_duo")
def art_duo():
    """Pass and play: two players' strikers, side by side."""
    W, H, P = 250, 200, 16
    c = Canvas(W + 2 * P, H + 2 * P)
    draw_coin(c, P + 196, P + 46, 24, "white")
    draw_coin(c, P + 40, P + 40, 22, "black")
    draw_striker(c, P + 86, P + 118, 70, "emerald")
    draw_striker(c, P + 166, P + 104, 70, "classic")
    return spec(c, (0, 0, 0, 0), (P, P, P, P))


@sprite("art_target")
def art_target():
    """Training: a coin settled on the bullseye, with its aim line."""
    W, H, P = 250, 210, 16
    c = Canvas(W + 2 * P, H + 2 * P)
    cx, cy, R = P + 140, P + 100, 92
    board = c.circle(cx, cy, R)
    c.shadow(board, dy=9, blur=10, opacity=0.55)
    c.paint(board, C("#3a0a06"))
    rings = [(1.0, "#fff3dc"), (0.82, "#e23a2e"), (0.64, "#fff3dc"), (0.46, "#e23a2e"), (0.28, "#ffd257")]
    for k, (f, col) in enumerate(rings):
        m = c.circle(cx, cy, R * f - 5)
        c.paint(m, c.radial(cx - R * 0.3, cy - R * 0.35, R * 1.6, [(0, C(col) * 1.0), (1, C(col) * 0.72)]))
    c.bevel(c.circle(cx, cy, R - 5), 12, strength=0.45, dark=0.35)
    for i in range(6):
        t = i / 5
        x, y = P + 22 + (cx - 30 - P - 22) * t, P + 196 + (cy + 22 - P - 196) * t
        c.paint(c.circle(x, y, 5.5 - t * 1.5), WHITE, 0.85)
    draw_coin(c, cx + 6, cy - 4, 30, "black")
    return spec(c, (0, 0, 0, 0), (P, P, P, P))


@sprite("slider_track")
def slider_track():
    W, H, P = 600, 70, 12
    c = Canvas(W + 2 * P, H + 2 * P)
    x0, y0, x1, y1 = P, P, P + W, P + H
    outer = c.rrect(x0, y0, x1, y1, H / 2)
    c.shadow(outer, dy=4, blur=6, opacity=0.4)
    c.paint(outer, c.vgrad(y0, y1, [(0, C("#ffe39a")), (0.5, C("#c98a35")), (1, C("#7a420f"))]))
    inner = c.rrect(x0 + 6, y0 + 6, x1 - 6, y1 - 6, H / 2 - 6)
    c.paint(inner, c.vgrad(y0, y1, [(0, C("#140903")), (1, C("#3a1f10"))]))
    c.inner_shadow(inner, dy=4, blur=4, opacity=0.7)
    c.paint(c.rrect(x0 + 30, y0 + H / 2 - 2, x1 - 30, y0 + H / 2 + 2, 2), C("#ffd06a"), 0.25)
    return spec(c, (P + 40, P + 34, P + 40, P + 34), (P, P, P, P))


# =====================================================================================
# Light and backdrop
# =====================================================================================

@sprite("glow")
def glow():
    S = 256
    c = Canvas(S, S, ss=1)
    d = np.sqrt((c.x - S / 2) ** 2 + (c.y - S / 2) ** 2) / (S / 2)
    a = np.clip(1 - d, 0, 1) ** 2.2
    c.paint(a, WHITE)
    return spec(c)


@sprite("rays")
def rays():
    """Feathered light rays fanning from a soft core: no hard wedge edges, fading out with distance."""
    S = 512
    c = Canvas(S, S, ss=2)
    ang = np.arctan2(c.y - S / 2, c.x - S / 2)
    d = np.sqrt((c.x - S / 2) ** 2 + (c.y - S / 2) ** 2) / (S / 2)
    # 12 rays, alternately long and short, each a smooth lobe (no hard edge)
    lobes = np.clip(np.cos(ang * 12), 0, 1) ** 2.5
    lengths = 0.78 + 0.22 * (np.cos(ang * 6) > 0)
    ray = lobes * np.clip(1 - d / lengths, 0, 1) ** 1.6 * np.clip(d * 3, 0, 1)
    core = np.clip(1 - d / 0.55, 0, 1) ** 2.0
    a = np.clip(ray * 0.85 + core * 0.75, 0, 1)
    c.paint(a, WHITE)
    return spec(c)


@sprite("fade_down")
def fade_down():
    """Dark at the top, clear at the bottom: sits behind top bars over the table."""
    c = Canvas(8, 256, ss=1)
    c.paint(np.broadcast_to(np.clip(1 - c.y / 256, 0, 1) ** 1.4, (256, 8)).copy(), C("#120803"), 0.92)
    return spec(c)


@sprite("fade_up")
def fade_up():
    c = Canvas(8, 256, ss=1)
    c.paint(np.broadcast_to(np.clip(c.y / 256, 0, 1) ** 1.4, (256, 8)).copy(), C("#120803"), 0.92)
    return spec(c)


@sprite("backdrop")
def backdrop():
    """The lobby wall: warm lacquered brown with a faint carrom rosette and a soft vignette."""
    W, H = 540, 1200
    c = Canvas(W, H, ss=2)
    full = np.ones((c.H, c.W), np.float32)
    c.paint(full, c.radial(W / 2, H * 0.36, H * 0.75, [(0, C("#6b3a1c")), (0.45, C("#4a2512")), (1, C("#1f0d05"))], sy=1.25))
    # faint board markings: a rosette and two circles, like a carrom board's centre
    cx, cy = W / 2, H * 0.40
    for r_out, r_in in ((205, 201), (190, 188), (62, 59)):
        c.paint(c.ring(cx, cy, r_out, r_in), C("#ffd9a0"), 0.06)
    for k in range(8):
        a = math.radians(k * 45)
        tip = (cx + 180 * math.cos(a), cy + 180 * math.sin(a))
        l = (cx + 64 * math.cos(a + 0.22), cy + 64 * math.sin(a + 0.22))
        r = (cx + 64 * math.cos(a - 0.22), cy + 64 * math.sin(a - 0.22))
        c.paint(c.poly([l, tip, r]), C("#ffd9a0"), 0.05)
    # diagonal light streaks
    streak = np.clip(np.sin((c.x * 0.8 + c.y) / 60.0), 0, 1) ** 8
    c.paint(streak * np.clip(1 - c.y / H, 0, 1), C("#ffcf8a"), 0.035)
    c.noise(full, 0.035, sigma=0.7, seed=99)
    v = np.sqrt(((c.x - W / 2) / (W * 0.7)) ** 2 + ((c.y - H * 0.45) / (H * 0.65)) ** 2)
    c.paint(np.clip(v - 0.55, 0, 1) * 1.4, BLACK, 0.6)
    return spec(c)


# =====================================================================================
# Shop art: a thumbnail per board theme, striker skin and coin set
# =====================================================================================
#
# The palettes mirror the Visuals workstream's themes (Game/Art/BoardThemes.cs and
# Skins.cs), so a thumbnail shows what the item really looks like on the table:
# the surface tint, the frame's stain, the colour of the printed lines, the pocket
# rims, the coins. A theme added there gets a thumbnail by adding it here.

def H(x):
    return C("#%06x" % x)


def mix(a, b, t):
    return a * (1 - t) + b * t


def lighten(col, t):
    return mix(col, WHITE, t)


def darken(col, t):
    return mix(col, BLACK, t)


#          surface    frame   stain     gain  ink       accent    accent2   motif      rim       brass  band      bband  inlay  coins
BOARD_THEMES = {
    "classic": (0xFADEAA, "dark", 0xE8C8B8, 1.5, 0x1E140C, 0xB8141E, 0xD9A441, "rosette", 0x2A1A12, False, 0x1C0F09, False, False, "classic"),
    "chennai": (0xF5C978, "dark", 0xF0C8B0, 1.5, 0x5A0E12, 0xA8101A, 0xD9A441, "kolam", 0x3A1210, False, 0x220C08, False, False, "temple"),
    "tamilnadu": (0xE2AE6E, "maple", 0x9A6232, 1.0, 0x2B160A, 0xB0341A, 0x2E6B3A, "kolam", 0x24140A, False, 0x2A1408, False, False, "sandalwood"),
    "india": (0xFFF1D4, "dark", 0xC8B0A8, 1.5, 0x1C2A6E, 0xE07020, 0x1C2F86, "chakra", 0x141C3C, False, 0x120E10, False, False, "national"),
    "mumbai": (0xF2DCB0, "dark", 0xC7A69C, 1.5, 0x14203A, 0x1F5FA8, 0xE0A030, "sun", 0x101828, False, 0x140C0A, False, False, "classic"),
    "kolkata": (0xF2D2A2, "dark", 0xE6B8A0, 1.5, 0x2A0E0A, 0x9E1B1B, 0xE8C27A, "mandala", 0x220C08, False, 0x1E0A06, False, False, "classic"),
    "goa": (0xFFF6E6, "maple", 0xC9A47E, 1.0, 0x0E4A50, 0x14898A, 0xF07A42, "sun", 0x0F2E30, False, 0x3A2614, False, False, "coastal"),
    "jaipur": (0xF8D6BC, "dark", 0xF2B8B0, 1.5, 0x3A1020, 0xC2185B, 0xF4A6C0, "lotus", 0x2A0C18, False, 0x200A0C, False, False, "classic"),
    "kerala": (0xF0D492, "dark", 0xB89C78, 1.5, 0x1A2A10, 0x1E7A3A, 0xE2B54A, "lotus", 0x12200C, False, 0x160E08, False, False, "sandalwood"),
    "teak": (0xE6B47A, "maple", 0x8E5426, 1.0, 0x2A160A, 0xA8281A, 0xD9A441, "rosette", 0x20120A, False, 0x1E0E06, False, False, "classic"),
    "rosewood": (0xF2C99A, "dark", 0xF0A898, 1.5, 0x24100A, 0x8E1020, 0xD9A441, "rosette", 0x1E0A08, False, 0x1A0806, False, False, "classic"),
    "ebony": (0x9A6640, "dark", 0x5A5050, 1.0, 0xE2BC62, 0xC9962E, 0xF4DFA2, "rosette", 0xD8B05C, True, 0xD8B05C, True, True, "gilded"),
    "royal": (0xF4D8A8, "dark", 0x9A6A7E, 1.5, 0x3A2408, 0x6B1A7A, 0xC9A040, "mandala", 0xD8B05C, True, 0xD8B05C, True, True, "marble"),
    "midnight": (0xDCD2BE, "dark", 0x707890, 1.5, 0x0C1430, 0x2850A8, 0xD9A441, "rosette", 0x080C18, False, 0x0A0C14, False, False, "classic"),
}

#           white     groove    black     groove    queen     ring      inlay
COIN_SETS = {
    "classic": (0xF2E8D5, 0xC9B796, 0x2B2522, 0x8E7E6E, 0xC8102E, 0xE2B54A, None),
    "sandalwood": (0xE6C596, 0xB08250, 0x4A2414, 0x8C5732, 0xA3122A, 0xE2B54A, None),
    "marble": (0xEFEEEA, 0xA9A7A2, 0x1F1F24, 0x8C8C96, 0xB3122E, 0xE8C25A, None),
    "temple": (0xF4E2C2, 0xBE9A6A, 0x2A1E1A, 0x8E6E50, 0xC8102E, 0xE2B54A, 0xC4281E),
    "national": (0xF6F0E2, 0x3A4C9A, 0x23211F, 0xD07A34, 0xC8102E, 0xE2B54A, None),
    "coastal": (0xF8F4EA, 0x6FB6AE, 0x123A40, 0x5AAEA6, 0xE0483A, 0xF2C14E, None),
    "gilded": (0xF2E8D5, 0xC9B796, 0x1C1816, 0x6A5A4A, 0xB80C26, 0xE2B54A, 0xE2B54A),
    "neon": (0xEAFBF6, 0x14D6C4, 0x1C1733, 0xFF3FA4, 0xFF2E4C, 0xFFD23F, None),
}

#            body      print     accent    rim       pattern      foil   foil_rim
STRIKERS = {
    "classic": (0xF4F1EA, 0x1E3C78, 0xD4A23A, 0x1E3C78, "petals", False, False),
    "copper": (0x6E3416, 0xE08A50, 0xF6D2B0, 0xC8703A, "rings", True, True),
    "ruby": (0x8E0C22, 0xE23A58, 0xFFD6DE, 0xF1E4E6, "gem", False, False),
    "sapphire": (0x0E2F7A, 0x3C7BE0, 0xD6E6FF, 0xE6EDF7, "gem", False, False),
    "gold": (0x3A250C, 0xE0AE36, 0xFFF0C0, 0xE0AE36, "sunburst", True, True),
    "diamond": (0xF4F8FC, 0xBFD0E2, 0x3E8FD6, 0xBFD0E2, "brilliant", True, True),
    "district": (0xF4F0E8, 0xA9692E, 0x23364F, 0x23364F, "laurel", True, False),
    "state": (0x15264E, 0xC9D2DC, 0xF2F5FA, 0xC9D2DC, "laurel", True, True),
    "national": (0xFBF8F1, 0x1C2F86, 0xCFA23A, 0xE8741C, "chakra", False, False),
    "champion": (0x17140F, 0xD9AE48, 0x8C6A1E, 0xD9AE48, "crown", True, True),
    "ember": (0x2A0E06, 0xF06A1C, 0xFFD040, 0xE2541A, "flame", False, False),
    "frost": (0xF2F9FF, 0x3F95D0, 0xBFE4FF, 0x1F5F94, "frost", False, False),
    "royal": (0x3A1458, 0xE0B048, 0xE85A9A, 0xE0B048, "mandala", True, True),
    "wave": (0xEAF8F6, 0x0F8A8A, 0x7FD8D0, 0x0B5A5A, "wave", False, False),
}

FRAME_WOODS = {
    "dark": (C("#3a1a0c"), C("#7a4022")),
    "maple": (C("#d8b078"), C("#f6e0b4")),
}


def draw_motif(c, cx, cy, R, kind, accent, accent2, ink):
    """The centre design of a board, small: rosette, kolam, chakra, sun, lotus or mandala."""
    if kind == "kolam":
        for rot in (0, 45):
            sq = [(cx + R * math.cos(math.radians(rot + 45 + 90 * k)), cy + R * math.sin(math.radians(rot + 45 + 90 * k))) for k in range(4)]
            m = c.poly(sq)
            inner = c.poly([(cx + (x - cx) * 0.8, cy + (y - cy) * 0.8) for x, y in sq])
            c.paint(np.clip(m - inner, 0, 1), accent, 0.9)
        for k in range(8):
            a = math.radians(k * 45)
            c.paint(c.circle(cx + R * 1.08 * math.cos(a), cy + R * 1.08 * math.sin(a), R * 0.1), accent2)
    elif kind == "chakra":
        c.paint(c.ring(cx, cy, R, R * 0.86), accent2)
        for k in range(24):
            a = math.radians(k * 15)
            pts = [(cx + R * 0.2 * math.cos(a - 0.08), cy + R * 0.2 * math.sin(a - 0.08)),
                   (cx + R * 0.88 * math.cos(a), cy + R * 0.88 * math.sin(a)),
                   (cx + R * 0.2 * math.cos(a + 0.08), cy + R * 0.2 * math.sin(a + 0.08))]
            c.paint(c.poly(pts), accent2, 0.9)
        c.paint(c.circle(cx, cy, R * 0.2), accent)
    elif kind == "sun":
        for k in range(16):
            a = math.radians(k * 22.5)
            L = R * (1.05 if k % 2 == 0 else 0.75)
            pts = [(cx + R * 0.3 * math.cos(a - 0.12), cy + R * 0.3 * math.sin(a - 0.12)),
                   (cx + L * math.cos(a), cy + L * math.sin(a)),
                   (cx + R * 0.3 * math.cos(a + 0.12), cy + R * 0.3 * math.sin(a + 0.12))]
            c.paint(c.poly(pts), accent2 if k % 2 == 0 else accent, 0.95)
        c.paint(c.circle(cx, cy, R * 0.32), accent)
    elif kind in ("lotus", "mandala"):
        n = 8 if kind == "lotus" else 12
        for ring_r, cnt, col in ((R * 0.62, n, accent), (R * 0.95, n * 2 if kind == "mandala" else n, accent2)):
            for k in range(cnt):
                a = math.radians(k * 360 / cnt + (180 / cnt if ring_r > R * 0.7 else 0))
                c.paint(c.oval(cx + ring_r * 0.6 * math.cos(a), cy + ring_r * 0.6 * math.sin(a), ring_r * 0.42, ring_r * 0.16, math.degrees(a)), col, 0.95)
        c.paint(c.circle(cx, cy, R * 0.22), accent)
    else:  # rosette
        c.paint(c.poly(star_points(cx, cy, R, R * 0.42, n=8, rot=-90)), accent, 0.95)
        c.paint(c.poly(star_points(cx, cy, R * 0.55, R * 0.25, n=8, rot=-67.5)), accent2, 0.95)
    c.paint(c.ring(cx, cy, R * 1.25, R * 1.18), ink, 0.75)


def draw_set_coin(c, cx, cy, R, body, groove, inlay=None, queen_ring=None, shadow=True):
    """A carrom coin from above in a coin set's colours."""
    hi = lighten(body, 0.45)
    shade = mix(body, groove, 0.65)
    rim = darken(groove, 0.35)
    disc = c.circle(cx, cy, R)
    if shadow:
        c.shadow(disc, dy=R * 0.16, blur=R * 0.18, opacity=0.55)
    c.paint(disc, rim)
    face = c.circle(cx, cy, R * 0.93)
    c.paint(face, c.radial(cx - R * 0.32, cy - R * 0.38, R * 1.6, [(0, hi), (0.45, body), (1, shade)]))
    for ro, ri in ((0.80, 0.74), (0.55, 0.50), (0.28, 0.24)):
        g = c.ring(cx, cy, R * ro, R * ri)
        c.paint(g, groove, 0.75)
        c.paint(c.shift(g, 0, R * 0.035) * (1 - g), hi, 0.22)
    if inlay is not None:
        c.paint(c.ring(cx, cy, R * 0.68, R * 0.61), inlay, 0.95)
    if queen_ring is not None:
        c.paint(c.ring(cx, cy, R * 0.69, R * 0.62), c.vgrad(cy - R, cy + R, GOLD), 0.95)
    c.bevel(face, R * 0.16, strength=0.45, dark=0.35)
    gl = c.ellipse(cx - R * 0.66, cy - R * 0.82, cx + R * 0.24, cy - R * 0.18)
    c.paint(gl * c.alpha_v(cy - R * 0.82, cy - R * 0.18, 0.45, 0.0) * face, WHITE)


def make_board_thumb(theme):
    surface, wood, stain, gain, ink, accent, accent2, motif, rim, brass, band, bband, inlay, coins = BOARD_THEMES[theme]
    surface, stain, ink, accent, accent2, rim, band = map(H, (surface, stain, ink, accent, accent2, rim, band))
    S, P, PB = 200, 14, 24
    c = Canvas(S + 2 * P, S + P + PB)
    x0, y0, x1, y1 = P, P, P + S, P + S
    frame = c.rrect(x0, y0, x1, y1, 18)
    c.shadow(frame, dy=8, blur=8, opacity=0.5)
    c.paint(frame, C("#140803"))
    lo, hi = FRAME_WOODS[wood]
    fd = np.clip(lo * stain * gain, 0, 1)
    fl = np.clip(hi * stain * gain, 0, 1)
    rail = c.rrect(x0 + 3, y0 + 3, x1 - 3, y1 - 3, 15)
    c.paint(rail, wood_grain(c, fd, fl, seed=41 + len(theme), stretch=20))
    c.bevel(rail, 6, strength=0.45, dark=0.3)
    if inlay:
        for qx, qy in ((x0 + 12, y0 + 12), (x1 - 12, y0 + 12), (x0 + 12, y1 - 12), (x1 - 12, y1 - 12)):
            c.paint(c.circle(qx, qy, 5), c.vgrad(qy - 5, qy + 5, GOLD))
    b = 24
    if bband:
        c.paint(c.rrect(x0 + b - 3, y0 + b - 3, x1 - b + 3, y1 - b + 3, 6), c.vgrad(y0, y1, GOLD))
    else:
        c.paint(c.rrect(x0 + b - 2, y0 + b - 2, x1 - b + 2, y1 - b + 2, 5), band)
    surf = c.rrect(x0 + b, y0 + b, x1 - b, y1 - b, 4)
    veneer = C("#fdf3e2") * surface
    c.paint(surf, c.radial((x0 + x1) / 2, (y0 + y1) / 2, S * 0.75, [(0, lighten(veneer, 0.12)), (1, darken(veneer, 0.14))]))
    grain = wood_grain(c, darken(veneer, 0.1), lighten(veneer, 0.06), seed=7, stretch=40, rings=0.5)
    c.paint(surf, grain, 0.35 if theme != "ebony" else 0.6)
    c.inner_shadow(surf, dy=3, blur=3, opacity=0.5)
    cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
    inner = 42
    for (ax, ay, bx, by) in ((x0 + inner, y0 + inner, x1 - inner, y0 + inner + 7), (x0 + inner, y1 - inner - 7, x1 - inner, y1 - inner),
                             (x0 + inner, y0 + inner, x0 + inner + 7, y1 - inner), (x1 - inner - 7, y0 + inner, x1 - inner, y1 - inner)):
        c.paint(np.clip(c.rrect(ax, ay, bx, by, 3) - c.rrect(ax + 1.5, ay + 1.5, bx - 1.5, by - 1.5, 2), 0, 1), ink, 0.85)
    for px, py in ((x0 + inner + 3.5, y0 + inner + 3.5), (x1 - inner - 3.5, y0 + inner + 3.5), (x0 + inner + 3.5, y1 - inner - 3.5), (x1 - inner - 3.5, y1 - inner - 3.5)):
        c.paint(c.circle(px, py, 4.5), accent, 0.95)
    # diagonal arrows toward the pockets
    for sx, sy in ((-1, -1), (1, -1), (-1, 1), (1, 1)):
        ax, ay = cx + sx * 34, cy + sy * 34
        bx_, by_ = cx + sx * 58, cy + sy * 58
        c.paint(c.poly([(ax - sy * 1, ay + sx * 1), (bx_, by_), (ax + sy * 1, ay - sx * 1)]), ink, 0.6)
    draw_motif(c, cx, cy, 20, motif, accent, accent2, ink)
    for px, py in ((x0 + b + 9, y0 + b + 9), (x1 - b - 9, y0 + b + 9), (x0 + b + 9, y1 - b - 9), (x1 - b - 9, y1 - b - 9)):
        c.paint(c.circle(px, py, 10.5), C("#0b0503"))
        if brass:
            c.paint(c.ring(px, py, 10.5, 8.5), c.vgrad(py - 10, py + 10, GOLD))
        else:
            c.paint(c.ring(px, py, 10.5, 8.5), lighten(rim, 0.25), 0.9)
    w, wg, bk, bg, q, qr, ci = COIN_SETS[coins]
    for k, (dx, dy) in enumerate(((0, -11), (-9, 5), (9, 5))):
        col, grv = (H(w), H(wg)) if k != 1 else (H(bk), H(bg))
        draw_set_coin(c, cx + dx, cy + dy, 5.2, col, grv, shadow=False)
    draw_set_coin(c, cx, cy, 5.2, H(q), darken(H(q), 0.3), queen_ring=True, shadow=False)
    c.gloss(x0 + 6, y0 + 4, x1 - 6, y0 + 60, 14, 0.16, 0.0)
    return spec(c, (0, 0, 0, 0), (P, P, P, PB))


for _k in BOARD_THEMES:
    sprite(f"board_{_k}")(lambda k=_k: make_board_thumb(k))


def draw_skin(c, cx, cy, R, skin, shadow=True):
    """A striker skin from above: a rim (metallic when foiled), the body and its printed pattern."""
    body, prnt, accent, rim, pattern, foil, foil_rim = STRIKERS[skin]
    body, prnt, accent, rim = map(H, (body, prnt, accent, rim))
    disc = c.circle(cx, cy, R)
    if shadow:
        c.shadow(disc, dy=R * 0.09, blur=R * 0.1, opacity=0.55)
    c.paint(disc, darken(rim, 0.6))
    band = c.circle(cx, cy, R - R * 0.03)
    if foil_rim:
        c.paint(band, c.radial(cx - R * 0.45, cy - R * 0.5, R * 1.9, [(0, lighten(rim, 0.75)), (0.35, rim), (0.7, darken(rim, 0.35)), (1, lighten(rim, 0.2))]))
    else:
        c.paint(band, c.vgrad(cy - R, cy + R, [(0, lighten(rim, 0.25)), (1, darken(rim, 0.2))]))
    c.bevel(band, R * 0.08, strength=0.5, dark=0.3)
    face = c.circle(cx, cy, R * 0.86)
    c.paint(face, darken(body, 0.5))
    face2 = c.circle(cx, cy, R * 0.84)
    c.paint(face2, c.radial(cx - R * 0.25, cy - R * 0.3, R * 1.4, [(0, lighten(body, 0.25)), (0.6, body), (1, darken(body, 0.2))]))
    pr = lambda m, col, op=1.0: c.paint(np.clip(m, 0, 1) * face2, col, op)
    if foil:
        metal = c.radial(cx - R * 0.35, cy - R * 0.45, R * 1.6, [(0, lighten(prnt, 0.7)), (0.4, prnt), (1, darken(prnt, 0.3))])
    else:
        metal = prnt
    if pattern == "rings":
        for ro, ri in ((0.74, 0.64), (0.5, 0.42), (0.26, 0.18)):
            pr(c.ring(cx, cy, R * ro, R * ri), metal)
        pr(c.circle(cx, cy, R * 0.1), accent)
    elif pattern in ("gem", "brilliant"):
        n = 8 if pattern == "gem" else 12
        outer = [(cx + R * 0.7 * math.cos(math.radians(360 * k / n - 90)), cy + R * 0.7 * math.sin(math.radians(360 * k / n - 90))) for k in range(n)]
        table = [(cx + R * 0.36 * math.cos(math.radians(360 * k / n - 90 + 180 / n)), cy + R * 0.36 * math.sin(math.radians(360 * k / n - 90 + 180 / n))) for k in range(n)]
        for k in range(n):
            tri = [outer[k], outer[(k + 1) % n], table[k]]
            shade = 0.35 * math.cos(math.radians(360 * k / n - 140))
            col = lighten(prnt, shade) if shade > 0 else darken(prnt, -shade)
            pr(c.poly(tri), col)
            tri2 = [table[k], table[(k + 1) % n], outer[(k + 1) % n]]
            pr(c.poly(tri2), darken(col, 0.18))
        pr(c.poly(table), c.radial(cx - R * 0.1, cy - R * 0.15, R * 0.5, [(0, lighten(accent, 0.3)), (1, lighten(prnt, 0.2))]))
        if pattern == "brilliant":
            pr(c.ring(cx, cy, R * 0.72, R * 0.68), accent, 0.8)
    elif pattern == "sunburst":
        for k in range(16):
            a = math.radians(k * 22.5)
            L = R * (0.74 if k % 2 == 0 else 0.56)
            pr(c.poly([(cx + R * 0.16 * math.cos(a - 0.2), cy + R * 0.16 * math.sin(a - 0.2)), (cx + L * math.cos(a), cy + L * math.sin(a)),
                       (cx + R * 0.16 * math.cos(a + 0.2), cy + R * 0.16 * math.sin(a + 0.2))]), metal)
        pr(c.circle(cx, cy, R * 0.18), accent)
    elif pattern == "laurel":
        for side in (-1, 1):
            for k in range(7):
                a = math.radians(90 + side * (28 + k * 20))
                lx, ly = cx + R * 0.55 * math.cos(a), cy + R * 0.55 * math.sin(a)
                pr(c.oval(lx, ly, R * 0.14, R * 0.06, math.degrees(a) + side * 60), metal)
        pr(c.poly(star_points(cx, cy - R * 0.02, R * 0.28, R * 0.12)), accent)
    elif pattern == "chakra":
        pr(c.ring(cx, cy, R * 0.66, R * 0.58), prnt)
        for k in range(24):
            a = math.radians(k * 15)
            pr(c.poly([(cx + R * 0.12 * math.cos(a - 0.1), cy + R * 0.12 * math.sin(a - 0.1)), (cx + R * 0.6 * math.cos(a), cy + R * 0.6 * math.sin(a)),
                       (cx + R * 0.12 * math.cos(a + 0.1), cy + R * 0.12 * math.sin(a + 0.1))]), prnt, 0.9)
        pr(c.circle(cx, cy, R * 0.12), accent)
        pr(c.ring(cx, cy, R * 0.8, R * 0.74), accent, 0.9)
    elif pattern == "crown":
        pts = [(cx - R * 0.42, cy + R * 0.22), (cx - R * 0.48, cy - R * 0.26), (cx - R * 0.22, cy - R * 0.04), (cx, cy - R * 0.4),
               (cx + R * 0.22, cy - R * 0.04), (cx + R * 0.48, cy - R * 0.26), (cx + R * 0.42, cy + R * 0.22)]
        pr(c.poly(pts), metal)
        pr(c.rrect(cx - R * 0.42, cy + R * 0.24, cx + R * 0.42, cy + R * 0.36, R * 0.04), metal)
        pr(c.ring(cx, cy, R * 0.74, R * 0.68), metal, 0.9)
    elif pattern == "flame":
        for k in range(6):
            a = math.radians(k * 60 - 90)
            fx, fy = cx + R * 0.42 * math.cos(a), cy + R * 0.42 * math.sin(a)
            pr(c.oval(fx, fy, R * 0.3, R * 0.12, math.degrees(a)), prnt)
            pr(c.oval(fx, fy, R * 0.18, R * 0.06, math.degrees(a)), accent)
        pr(c.circle(cx, cy, R * 0.16), accent)
    elif pattern == "frost":
        for k in range(6):
            a = math.radians(k * 60)
            pr(c.oval(cx + R * 0.34 * math.cos(a), cy + R * 0.34 * math.sin(a), R * 0.36, R * 0.04, math.degrees(a)), prnt)
            for t in (0.45, 0.6):
                bx, by = cx + R * t * math.cos(a), cy + R * t * math.sin(a)
                for s in (-1, 1):
                    pr(c.oval(bx + R * 0.07 * math.cos(a + s * 0.9), by + R * 0.07 * math.sin(a + s * 0.9), R * 0.09, R * 0.025, math.degrees(a + s * 0.9)), prnt)
        pr(c.circle(cx, cy, R * 0.1), accent)
    elif pattern == "wave":
        ang = np.arctan2(c.y - cy, c.x - cx)
        d = np.sqrt((c.x - cx) ** 2 + (c.y - cy) ** 2) / R
        for base in (0.32, 0.5, 0.68):
            r_w = base + 0.04 * np.sin(ang * 8)
            pr((np.abs(d - r_w) < 0.035).astype(np.float32), prnt)
        pr(c.circle(cx, cy, R * 0.12), accent)
    elif pattern == "mandala":
        for k in range(12):
            a = math.radians(k * 30)
            pr(c.oval(cx + R * 0.42 * math.cos(a), cy + R * 0.42 * math.sin(a), R * 0.22, R * 0.08, math.degrees(a)), metal)
        for k in range(24):
            a = math.radians(k * 15)
            pr(c.circle(cx + R * 0.72 * math.cos(a), cy + R * 0.72 * math.sin(a), R * 0.03), accent)
        pr(c.circle(cx, cy, R * 0.14), accent)
    else:  # petals
        for k in range(8):
            a = math.radians(k * 45 - 90)
            pr(c.oval(cx + R * 0.38 * math.cos(a), cy + R * 0.38 * math.sin(a), R * 0.26, R * 0.1, math.degrees(a)), prnt)
        pr(c.ring(cx, cy, R * 0.74, R * 0.69), accent)
        pr(c.circle(cx, cy, R * 0.12), accent)
    c.bevel(face2, R * 0.1, strength=0.35, dark=0.25)
    gl = c.ellipse(cx - R * 0.62, cy - R * 0.85, cx + R * 0.35, cy - R * 0.1)
    c.paint(gl * c.alpha_v(cy - R * 0.85, cy - R * 0.1, 0.5, 0.0) * face2, WHITE)


def make_striker_thumb(skin):
    S, P = 150, 16
    c = Canvas(S + 2 * P, S + 2 * P + 8)
    draw_skin(c, P + S / 2, P + S / 2, S / 2, skin)
    return spec(c, (0, 0, 0, 0), (P, P, P, P + 8))


for _k in STRIKERS:
    sprite(f"striker_{_k}")(lambda k=_k: make_striker_thumb(k))


def make_coins_thumb(name):
    w, wg, bk, bg, q, qr, inlay = COIN_SETS[name]
    W, Hh, P, PB = 200, 170, 14, 22
    c = Canvas(W + 2 * P, Hh + P + PB)
    ix = H(inlay) if inlay else None
    draw_set_coin(c, P + 64, P + 62, 54, H(w), H(wg), inlay=ix)
    draw_set_coin(c, P + 138, P + 108, 54, H(bk), H(bg), inlay=ix)
    draw_set_coin(c, P + 150, P + 34, 30, H(q), darken(H(q), 0.35), queen_ring=True)
    return spec(c, (0, 0, 0, 0), (P, P, P, PB))


for _k in COIN_SETS:
    sprite(f"coins_{_k}")(lambda k=_k: make_coins_thumb(k))


# =====================================================================================
# Coin pack art: a stack, a pile, a sack and a chest of gold
# =====================================================================================

def gold_coin_flat(c, cx, cy, rx, ry, depth):
    """A gold coin lying flat, seen from a little above: its milled edge, then the face."""
    edge = np.clip(c.ellipse(cx - rx, cy - ry + depth, cx + rx, cy + ry + depth) + c.rrect(cx - rx, cy, cx + rx, cy + depth, 0), 0, 1)
    c.paint(edge, C("#4a2202"))
    edge_in = np.clip(c.ellipse(cx - rx + 2, cy - ry + depth - 1.5, cx + rx - 2, cy + ry + depth - 2) + c.rrect(cx - rx + 2, cy, cx + rx - 2, cy + depth - 1, 0), 0, 1)
    c.paint(edge_in, c.hgrad(cx - rx, cx + rx, [(0, C("#7a3e04")), (0.3, C("#d08414")), (0.5, C("#ffd257")), (0.75, C("#c07010")), (1, C("#6a3404"))]))
    top = c.ellipse(cx - rx, cy - ry, cx + rx, cy + ry)
    c.paint(top, C("#5e2c02"))
    face = c.ellipse(cx - rx + 2.5, cy - ry + 2, cx + rx - 2.5, cy + ry - 2)
    c.paint(face, c.vgrad(cy - ry, cy + ry, [(0, C("#fff6b8")), (0.45, C("#ffcd3e")), (1, C("#e08a12"))]))
    ring = np.clip(c.ellipse(cx - rx * 0.66, cy - ry * 0.66, cx + rx * 0.66, cy + ry * 0.66) - c.ellipse(cx - rx * 0.58, cy - ry * 0.58, cx + rx * 0.58, cy + ry * 0.58), 0, 1)
    c.paint(ring, C("#b8680f"), 0.75)
    st = [(cx + (x - cx), cy + (y - cy) * ry / rx) for x, y in star_points(cx, cy, rx * 0.38, rx * 0.16)]
    c.paint(c.poly(st), C("#fff6c8"), 0.9)


def gold_coin_face(c, cx, cy, R, tilt=0):
    """A gold coin standing up, facing the viewer (leaning against the heap)."""
    edge = c.circle(cx + 3, cy + 3, R)
    c.paint(edge, C("#7a3e04"))
    top = c.circle(cx, cy, R)
    c.paint(top, C("#5e2c02"))
    face = c.circle(cx, cy, R - 3)
    c.paint(face, c.vgrad(cy - R, cy + R, [(0, C("#fff3a0")), (0.45, C("#ffc93a")), (1, C("#d6820f"))]))
    c.bevel(face, R * 0.14, strength=0.55, dark=0.35)
    c.paint(c.ring(cx, cy, R * 0.68, R * 0.6), C("#b8680f"), 0.8)
    c.paint(c.poly(star_points(cx, cy + 1, R * 0.4, R * 0.17, rot=-90 + tilt)), C("#fff6c8"))


def sparkle(c, x, y, r, op=1.0):
    c.paint(c.soften(c.poly(star_points(x, y, r, r * 0.22, n=4, rot=-90)), 0.6), C("#fffbe0"), op)


@sprite("pack_stack")
def pack_stack():
    W, Hh, P = 260, 200, 24
    c = Canvas(W + 2 * P, Hh + 2 * P)
    base = np.zeros((c.H, c.W), np.float32)
    base = c.ellipse(P + 40, P + 160, P + 230, P + 196)
    c.paint(c.blur(base, 6), BLACK, 0.45)
    for i in range(6):
        gold_coin_flat(c, P + 112, P + 166 - i * 14, 62, 22, 12)
    for i in range(3):
        gold_coin_flat(c, P + 196, P + 172 - i * 14, 48, 17, 10)
    gold_coin_face(c, P + 60, P + 140, 42, tilt=12)
    sparkle(c, P + 160, P + 58, 12)
    sparkle(c, P + 50, P + 70, 8, 0.8)
    return spec(c, (0, 0, 0, 0), (P, P, P, P))


@sprite("pack_pile")
def pack_pile():
    W, Hh, P = 260, 200, 24
    c = Canvas(W + 2 * P, Hh + 2 * P)
    c.paint(c.blur(c.ellipse(P + 10, P + 156, P + 250, P + 198), 7), BLACK, 0.45)
    rng = np.random.default_rng(12)
    # a mound: rows from the back (high, narrow) to the front (low, wide)
    rows = [(96, 3, 70), (118, 5, 92), (140, 7, 112), (162, 8, 124)]
    for y, n, half in rows:
        for k in range(n):
            x = P + 130 + (k - (n - 1) / 2) * (2 * half / max(1, n - 1)) * 0.9 + rng.uniform(-6, 6)
            gold_coin_flat(c, x, P + y + rng.uniform(-4, 4), 34, 12, 7)
    for i in range(5):
        gold_coin_flat(c, P + 130, P + 92 - i * 10, 40, 14, 8)
    gold_coin_face(c, P + 64, P + 132, 36, tilt=-10)
    gold_coin_face(c, P + 200, P + 128, 32, tilt=15)
    sparkle(c, P + 172, P + 44, 13)
    sparkle(c, P + 84, P + 60, 9, 0.85)
    return spec(c, (0, 0, 0, 0), (P, P, P, P))


@sprite("pack_sack")
def pack_sack():
    W, Hh, P = 260, 220, 24
    c = Canvas(W + 2 * P, Hh + 2 * P)
    c.paint(c.blur(c.ellipse(P + 10, P + 180, P + 250, P + 218), 7), BLACK, 0.5)
    cx = P + 120
    # the sack: a fat body pinched into a tied neck with a flared mouth
    body_pts = []
    for i in range(61):
        t = i / 60
        a = math.pi * (0.5 + t * 2)  # full loop
        rx = 92 + 6 * math.sin(a * 3)
        ry = 70
        body_pts.append((cx + rx * math.cos(a), P + 138 + ry * math.sin(a) * (1.1 if math.sin(a) > 0 else 1)))
    body = c.soften(c.poly(body_pts), 6)
    neck = c.poly([(cx - 30, P + 78), (cx + 30, P + 78), (cx + 22, P + 52), (cx - 22, P + 52)])
    mouth = c.soften(c.poly([(cx - 22, P + 54), (cx - 52, P + 22), (cx - 18, P + 34), (cx, P + 16), (cx + 18, P + 34), (cx + 52, P + 22), (cx + 22, P + 54)]), 3)
    allm = np.clip(body + neck + mouth, 0, 1)
    c.shadow(allm, dy=6, blur=6, opacity=0.4)
    c.paint(allm, C("#3a1d08"))
    cloth = [(0, C("#e8c48a")), (0.5, C("#c8955a")), (1, C("#7a4e24"))]
    inner = c.soften(c.poly([(cx + (x - cx) * 0.96, P + 138 + (y - P - 138) * 0.95) for x, y in body_pts]), 5)
    c.paint(np.clip(inner + c.poly([(cx - 26, P + 78), (cx + 26, P + 78), (cx + 19, P + 54), (cx - 19, P + 54)]), 0, 1), c.radial(cx - 30, P + 100, 150, cloth))
    c.noise(inner, 0.06, sigma=0.5, seed=21)
    m_in = c.soften(c.poly([(cx - 19, P + 54), (cx - 46, P + 26), (cx - 16, P + 37), (cx, P + 21), (cx + 16, P + 37), (cx + 46, P + 26), (cx + 19, P + 54)]), 2)
    c.paint(m_in, c.vgrad(P + 16, P + 56, [(0, C("#f0d09a")), (1, C("#a87440"))]))
    # coins peeking from the mouth
    for dx in (-22, 0, 22):
        gold_coin_flat(c, cx + dx, P + 30 + abs(dx) * 0.3, 16, 6, 4)
    # rope tie
    rope = c.rrect(cx - 34, P + 62, cx + 34, P + 76, 7)
    c.paint(rope, C("#5a2d08"))
    c.paint(c.rrect(cx - 31, P + 64, cx + 31, P + 73, 5), c.vgrad(P + 62, P + 76, [(0, C("#e8b060")), (1, C("#9a5a20"))]))
    # a gold coin stamped on the cloth
    gold_coin_face(c, cx + 4, P + 142, 38)
    c.bevel(inner, 14, strength=0.35, dark=0.35)
    # spilled coins at the base
    for x, y, rx in ((P + 200, P + 196, 30), (P + 228, P + 186, 22), (P + 38, P + 198, 26)):
        gold_coin_flat(c, x, y, rx, rx * 0.36, rx * 0.2)
    gold_coin_face(c, P + 214, P + 160, 26, tilt=20)
    sparkle(c, P + 196, P + 48, 12)
    sparkle(c, P + 40, P + 90, 8, 0.8)
    return spec(c, (0, 0, 0, 0), (P, P, P, P))


@sprite("pack_chest")
def pack_chest():
    """The open chest heaped high with gold, for the biggest pack."""
    c, sl, pad = chest_open()
    P = pad[0]
    W = c.w - 2 * P
    by0 = P + 136
    rng = np.random.default_rng(9)
    for row, (y, n) in enumerate(((by0 - 20, 7), (by0 - 36, 5), (by0 - 50, 3))):
        for k in range(n):
            x = P + W / 2 + (k - (n - 1) / 2) * 26 + rng.uniform(-3, 3)
            gold_coin_flat(c, x, y + rng.uniform(-3, 3), 20, 7, 5)
    gold_coin_face(c, P + W / 2 - 54, by0 - 46, 22, tilt=-14)
    gold_coin_face(c, P + W / 2 + 60, by0 - 40, 20, tilt=18)
    for x, y, rx in ((P + 18, P + 238, 26), (P + W - 6, P + 232, 22)):
        gold_coin_flat(c, x, y, rx, rx * 0.36, rx * 0.2)
    sparkle(c, P + W / 2 + 10, by0 - 92, 14)
    return c, sl, pad


# =====================================================================================
# Stars, chests, trophies
# =====================================================================================

@sprite("star_empty")
def star_empty():
    """A star still to win: a light outline round a dark, see-through middle."""
    S, P = 120, 14
    c = Canvas(S + 2 * P, S + 2 * P + 6)
    cx, cy = P + S / 2, P + S / 2 + 4
    outer = c.soften(c.poly(star_points(cx, cy, S / 2, S * 0.26)), 6)
    inner = c.soften(c.poly(star_points(cx, cy + 1, S / 2 - 13, S * 0.26 - 8)), 4)
    c.shadow(outer, dy=4, blur=4, opacity=0.45)
    c.paint(outer, C("#fff0cf"))
    c.paint(outer, c.vgrad(cy - S / 2, cy + S / 2, [(0, C("#fff6e0")), (1, C("#e0c08a"))]))
    c.erase(inner)
    c.paint(inner, C("#1a0c05"), 0.55)
    c.inner_shadow(inner, dy=3, blur=3, opacity=0.6)
    return spec(c, (0, 0, 0, 0), (P, P, P, P + 6))


@sprite("chest_ready")
def chest_ready():
    """A free chest that can be opened: no padlock, light leaking from under the lid."""
    W, Hh, P, PB = 240, 200, 44, 56
    c = Canvas(W + 2 * P, Hh + P + PB)
    x0, y0 = P, P
    x1, y1 = x0 + W, y0 + Hh
    # a halo behind, so the chest reads as glowing
    c.paint(c.blur(c.ellipse(x0 - 10, y0 + 20, x1 + 10, y1), 26), C("#ffcf5a"), 0.55)
    body = c.rrect(x0 + 6, y0 + 92, x1 - 6, y1, 18)
    lid = np.clip(c.rrect(x0, y0, x1, y0 + 104, 60) * (c.y < y0 + 94) + c.rrect(x0, y0 + 44, x1, y0 + 94, 8), 0, 1)
    lid = c.shift(lid, 0, -6)
    allm = np.clip(body + lid, 0, 1)
    c.shadow(allm, dy=10, blur=10, opacity=0.55)
    c.paint(allm, C("#1e0d04"))
    c.paint(c.rrect(x0 + 12, y0 + 98, x1 - 12, y1 - 6, 14), wood_grain(c, C("#6a3415"), C("#b06a35"), seed=31, stretch=30))
    lid_in = np.clip(c.rrect(x0 + 6, y0 + 6, x1 - 6, y0 + 104, 54) * (c.y < y0 + 88) + c.rrect(x0 + 6, y0 + 44, x1 - 6, y0 + 88, 6), 0, 1)
    lid_in = c.shift(lid_in, 0, -6)
    c.paint(lid_in, wood_grain(c, C("#74391a"), C("#c27a40"), seed=32, stretch=30))
    c.paint(lid_in * c.alpha_v(y0 - 6, y0 + 88, 0.3, 0.0), WHITE)
    c.paint(c.rrect(x0 + 12, y0 + 98, x1 - 12, y1 - 6, 14) * c.alpha_v(y0 + 98, y1, 0.0, 0.4), BLACK)
    for bx in (x0 + 40, x1 - 64):
        for (a, b) in ((y0 - 2, y0 + 86), (y0 + 98, y1 - 2)):
            band = c.rrect(bx, a, bx + 24, b, 6)
            c.paint(band, C("#5a2d02"))
            c.paint(c.rrect(bx + 3, a + 3, bx + 21, b - 3, 4), c.hgrad(bx, bx + 24, [(0, C("#b8701a")), (0.4, C("#fff2a8")), (1, C("#c98b25"))]))
    # the glowing seam between lid and body
    seam = c.rrect(x0 + 8, y0 + 86, x1 - 8, y0 + 98, 4)
    c.glow(seam, 10, C("#ffd257"), 0.9)
    c.paint(seam, c.vgrad(y0 + 86, y0 + 98, [(0, C("#fffbe0")), (1, C("#ffcf5a"))]))
    rim = c.rrect(x0 + 2, y0 + 96, x1 - 2, y0 + 110, 5)
    c.paint(rim, C("#5a2d02"))
    c.paint(c.rrect(x0 + 4, y0 + 98, x1 - 4, y0 + 108, 4), c.vgrad(y0 + 96, y0 + 110, GOLD))
    # a gold boss with a star instead of a lock
    gem = c.circle(x0 + W / 2, y0 + 118, 22)
    c.paint(gem, C("#5a2d02"))
    c.paint(c.circle(x0 + W / 2, y0 + 118, 19), c.vgrad(y0 + 98, y0 + 138, GOLD))
    c.bevel(c.circle(x0 + W / 2, y0 + 118, 19), 4, strength=0.5, dark=0.3)
    c.paint(c.poly(star_points(x0 + W / 2, y0 + 119, 11, 5)), C("#fff6c8"))
    for (sx, sy, r) in ((x0 + 22, y0 + 66, 10), (x1 - 18, y0 + 50, 13), (x0 + W / 2 + 30, y0 + 20, 8)):
        sparkle(c, sx, sy, r)
    return spec(c, (0, 0, 0, 0), (P, P, P, PB))


def trophy_base(c, cx, top, metal_x):
    block = c.rrect(cx - 74, top, cx + 74, top + 44, 10)
    c.paint(block, C("#1a0c05"))
    c.paint(c.rrect(cx - 70, top + 3, cx + 70, top + 40, 8), c.vgrad(top, top + 44, [(0, C("#6e3d20")), (1, C("#3a1d0d"))]))
    c.paint(c.rrect(cx - 34, top + 13, cx + 34, top + 30, 4), metal_x(cx - 34, cx + 34))


GOLD_METAL = (C("#fff4b0"), C("#b8680f"), C("#ffc23a"), C("#5a2d02"))


@sprite("trophy_shield")
def trophy_shield():
    """A state title: a gold shield with a star, on a wooden block."""
    W, Hh, P = 200, 240, 16
    c = Canvas(W + 2 * P, Hh + 2 * P)
    hi, lo, mid, rim = GOLD_METAL
    cx = P + W / 2
    metal_x = lambda a, b: c.hgrad(a, b, [(0, lo), (0.22, mid), (0.38, hi), (0.6, mid), (1, lo)])
    outer = c.soften(c.poly(shield_points(cx - 74, P + 6, cx + 74, P + 186)), 5)
    c.shadow(outer, dy=6, blur=6, opacity=0.45)
    c.paint(outer, rim)
    face = c.soften(c.poly(shield_points(cx - 68, P + 11, cx + 68, P + 179)), 4)
    c.paint(face, metal_x(cx - 70, cx + 70))
    c.bevel(face, 9, strength=0.5, dark=0.3)
    inner = c.soften(c.poly(shield_points(cx - 46, P + 32, cx + 46, P + 150)), 4)
    c.paint(inner, C("#b0341a"))
    c.paint(inner, c.vgrad(P + 32, P + 150, [(0, C("#e8553a")), (1, C("#8a1c0e"))]))
    c.inner_shadow(inner, dy=4, blur=4, opacity=0.45)
    c.paint(c.soften(c.poly(star_points(cx, P + 82, 30, 13)), 2), c.vgrad(P + 52, P + 112, GOLD))
    c.paint(c.rrect(cx - 12, P + 176, cx + 12, P + 196, 4), rim)
    c.paint(c.rrect(cx - 8, P + 176, cx + 8, P + 196, 3), metal_x(cx - 8, cx + 8))
    trophy_base(c, cx, P + 192, metal_x)
    return spec(c, (0, 0, 0, 0), (P, P, P, P))


@sprite("trophy_plate")
def trophy_plate():
    """A national title: a round gold salver on a stand."""
    W, Hh, P = 200, 240, 16
    c = Canvas(W + 2 * P, Hh + 2 * P)
    hi, lo, mid, rim = GOLD_METAL
    cx, cy, R = P + W / 2, P + 96, 88
    metal_x = lambda a, b: c.hgrad(a, b, [(0, lo), (0.22, mid), (0.38, hi), (0.6, mid), (1, lo)])
    plate = c.circle(cx, cy, R)
    c.shadow(plate, dy=6, blur=6, opacity=0.45)
    c.paint(plate, rim)
    c.paint(c.circle(cx, cy, R - 4), c.radial(cx - 30, cy - 34, R * 1.6, [(0, hi), (0.4, mid), (1, lo)]))
    c.bevel(c.circle(cx, cy, R - 4), 10, strength=0.5, dark=0.3)
    for k in range(32):
        a = 2 * math.pi * k / 32
        c.paint(c.circle(cx + (R - 12) * math.cos(a), cy + (R - 12) * math.sin(a), 2.4), WHITE, 0.5)
    c.paint(c.circle(cx, cy, R - 22), rim, 0.5)
    c.paint(c.circle(cx, cy, R - 25), c.radial(cx + 20, cy + 24, R, [(0, mid), (0.6, lo), (1, mid)]))
    c.paint(c.ring(cx, cy, R * 0.46, R * 0.42), hi, 0.7)
    c.paint(c.soften(c.poly(star_points(cx, cy + 2, 30, 13)), 2), hi, 0.95)
    c.paint(c.rrect(cx - 12, cy + R - 4, cx + 12, P + 196, 4), rim)
    c.paint(c.rrect(cx - 8, cy + R - 4, cx + 8, P + 196, 3), metal_x(cx - 8, cx + 8))
    trophy_base(c, cx, P + 192, metal_x)
    return spec(c, (0, 0, 0, 0), (P, P, P, P))


# =====================================================================================
# Frames: the championship hero, the boss card, brass plaques, the cabinet's back
# =====================================================================================

def make_framed(rim_stops, body_stops, studs, outer_col, accent_line=None):
    S, P, PB = 320, 44, 60
    c = Canvas(S + 2 * P, S + P + PB)
    x0, y0, x1, y1 = P, P, P + S, P + S
    full = c.rrect(x0, y0, x1, y1, 60)
    c.shadow(full, dy=18, blur=24, opacity=0.65)
    c.glow(full, 16, C("#ffcf5a"), 0.35) if studs else None
    c.paint(full, outer_col)
    rim = c.rrect(x0 + 4, y0 + 4, x1 - 4, y1 - 4, 56)
    c.paint(rim, c.vgrad(y0, y1, rim_stops))
    c.bevel(rim, 8, strength=0.6, dark=0.35)
    if accent_line is not None:
        c.paint(np.clip(c.rrect(x0 + 11, y0 + 11, x1 - 11, y1 - 11, 49) - c.rrect(x0 + 14, y0 + 14, x1 - 14, y1 - 14, 46), 0, 1), accent_line, 0.9)
    body = c.rrect(x0 + 20, y0 + 20, x1 - 20, y1 - 20, 40)
    c.paint(body, C("#1e0a04"))
    inner = c.rrect(x0 + 23, y0 + 23, x1 - 23, y1 - 23, 37)
    c.paint(inner, c.vgrad(y0, y1, body_stops))
    c.noise(inner, 0.025, seed=13)
    c.inner_shadow(inner, dy=6, blur=8, opacity=0.5)
    c.paint(c.rrect(x0 + 23, y0 + 23, x1 - 23, y0 + 70, 37) * c.alpha_v(y0 + 23, y0 + 70, 0.12, 0), WHITE)
    if studs:
        for sx, sy in ((x0 + 30, y0 + 30), (x1 - 30, y0 + 30), (x0 + 30, y1 - 30), (x1 - 30, y1 - 30)):
            stud = c.soften(c.poly(star_points(sx, sy, 15, 6, n=4, rot=-90)), 1)
            c.shadow(stud, dy=2, blur=2, opacity=0.5)
            c.paint(stud, c.vgrad(sy - 15, sy + 15, [(0, C("#fffbe0")), (1, C("#e9a12b"))]))
    return spec(c, (P + 100, P + 100, P + 100, PB + 100), (P, P, P, PB))


@sprite("panel_gold")
def panel_gold():
    """The goal of a tier: a bright double gold frame with star studs round a deep plum body."""
    return make_framed([(0, C("#fff6c0")), (0.2, C("#ffd257")), (0.55, C("#e09a2a")), (0.8, C("#b8701a")), (1, C("#fff0a8"))],
                       [(0, C("#6a2a5a")), (0.5, C("#4a1a44")), (1, C("#2c0c2a"))], True, C("#3a1a02"), C("#fff3c0"))


@sprite("panel_boss")
def panel_boss():
    """The boss card: gold round red lacquer."""
    return make_framed([(0, C("#ffe9a0")), (0.3, C("#ffc93a")), (0.75, C("#c07010")), (1, C("#7a420f"))],
                       [(0, C("#a8221a")), (0.5, C("#7a120c")), (1, C("#4a0806"))], False, C("#2a0603"))


@sprite("plaque")
def plaque():
    """A brass name plate, bevelled, for engraved text."""
    W, Hh, P, PB = 240, 64, 8, 14
    c = Canvas(W + 2 * P, Hh + P + PB)
    x0, y0, x1, y1 = P, P, P + W, P + Hh
    full = c.rrect(x0, y0, x1, y1, 12)
    c.shadow(full, dy=4, blur=4, opacity=0.55)
    c.paint(full, C("#4a2a06"))
    face = c.rrect(x0 + 3, y0 + 3, x1 - 3, y1 - 3, 10)
    c.paint(face, c.vgrad(y0, y1, [(0, C("#fff0b0")), (0.25, C("#f0c060")), (0.7, C("#c88a2a")), (1, C("#9a6214"))]))
    c.bevel(face, 5, strength=0.55, dark=0.35)
    c.paint(np.clip(c.rrect(x0 + 8, y0 + 8, x1 - 8, y1 - 8, 6) - c.rrect(x0 + 9.5, y0 + 9.5, x1 - 9.5, y1 - 9.5, 5), 0, 1), C("#6a3a08"), 0.45)
    for sx in (x0 + 15, x1 - 15):
        c.paint(c.circle(sx, (y0 + y1) / 2, 4), C("#6a3a08"))
        c.paint(c.circle(sx - 1, (y0 + y1) / 2 - 1, 2.5), C("#fff0b0"))
    return spec(c, (P + 30, P + 24, P + 30, PB + 24), (P, P, P, PB))


@sprite("cabinet_back")
def cabinet_back():
    """The inside of a trophy cabinet: dark felt in a wooden surround."""
    S, P, PB = 320, 30, 44
    c = Canvas(S + 2 * P, S + P + PB)
    x0, y0, x1, y1 = P, P, P + S, P + S
    full = c.rrect(x0, y0, x1, y1, 44)
    c.shadow(full, dy=14, blur=18, opacity=0.6)
    c.paint(full, C("#140802"))
    surround = c.rrect(x0 + 4, y0 + 4, x1 - 4, y1 - 4, 40)
    c.paint(surround, wood_grain(c, C("#4a2410"), C("#8a5230"), seed=61, stretch=40, rings=0.3))
    c.bevel(surround, 7, strength=0.45, dark=0.35)
    felt = c.rrect(x0 + 22, y0 + 22, x1 - 22, y1 - 22, 26)
    c.paint(felt, C("#0e0503"))
    f2 = c.rrect(x0 + 25, y0 + 25, x1 - 25, y1 - 25, 23)
    c.paint(f2, c.radial((x0 + x1) / 2, y0 + S * 0.25, S * 0.9, [(0, C("#4a1e22")), (0.6, C("#2c0e12")), (1, C("#170608"))]))
    c.noise(f2, 0.05, sigma=0.5, seed=62)
    c.inner_shadow(f2, dy=10, blur=12, opacity=0.75)
    return spec(c, (P + 80, P + 80, P + 80, PB + 80), (P, P, P, PB))


def make_band(top, bottom):
    """A card's coloured header: rounded top corners, square bottom, a gloss and a dark lower rule."""
    W, Hh = 300, 120
    c = Canvas(W, Hh)
    m = c.rrect(0, 0, W, Hh + 60, 40)
    m = m * (c.y < Hh)
    c.paint(m, c.vgrad(0, Hh, [(0, top), (1, bottom)]))
    c.paint(m * c.alpha_v(0, Hh * 0.5, 0.28, 0.0), WHITE)
    c.paint(c.rrect(0, Hh - 5, W, Hh, 0), BLACK, 0.35)
    return spec(c, (60, 50, 60, 20), (0, 0, 0, 0))


@sprite("band_light")
def band_light():
    # light so a tint (multiply) gives the venue's colour
    return make_band(C("#ffffff"), C("#bdbdbd"))


def make_sash(top, bottom, edge):
    """A ribbon across a card's top-right corner, its ends folding behind the card."""
    S = 240
    c = Canvas(S, S)
    # the band runs at 45 degrees from the top edge to the right edge
    w = 64
    pts = [(S - 180, 0), (S - 180 + w * 1.414, 0), (S, 180 - w * 1.414), (S, 180)]
    band = c.poly(pts)
    c.shadow(band, dy=6, blur=6, opacity=0.5)
    c.paint(band, edge)
    inner = c.poly([(S - 180 + 6, 0), (S - 180 + w * 1.414 - 6, 0), (S, 180 - w * 1.414 + 6), (S, 180 - 6)])
    # shade across the band (light on its upper edge)
    d = ((c.x - c.y) - (S - 180)) / (w * 1.414)  # 0 on the edge toward the card, 1 on the corner's side
    c.paint(inner, ramp(np.clip(d, 0, 1), [(0, bottom), (0.5, top), (1, bottom)]))
    for dd in (0.12, 0.88):
        line = (np.abs(d - dd) < 0.02).astype(np.float32) * inner
        c.paint(line, WHITE, 0.55)
    # the folded ends behind the card: dark triangles at the top and right
    c.paint(c.poly([(S - 180 - 10, 0), (S - 180, 0), (S - 180, 10)]), darken(edge, 0.3))
    c.paint(c.poly([(S, 180 + 10), (S, 180), (S - 10, 180)]), darken(edge, 0.3))
    return spec(c, (0, 0, 0, 0), (0, 0, 0, 0))


@sprite("sash_green")
def sash_green():
    return make_sash(C("#8fe25a"), C("#2c9a2a"), C("#0c3807"))


@sprite("sash_red")
def sash_red():
    return make_sash(C("#ff8a78"), C("#c7261b"), C("#430703"))


@sprite("sash_gold")
def sash_gold():
    return make_sash(C("#fff2a8"), C("#e9a12b"), C("#5a2d02"))


@sprite("burst")
def burst():
    """A starburst badge for a bonus ("+20%")."""
    S, P = 150, 12
    c = Canvas(S + 2 * P, S + 2 * P + 6)
    cx, cy = P + S / 2, P + S / 2
    outer = c.soften(c.poly(star_points(cx, cy, S / 2, S / 2 * 0.8, n=14)), 3)
    c.shadow(outer, dy=5, blur=5, opacity=0.5)
    c.paint(outer, C("#6a0c06"))
    face = c.soften(c.poly(star_points(cx, cy, S / 2 - 5, S / 2 * 0.8 - 5, n=14)), 2)
    c.paint(face, c.vgrad(cy - S / 2, cy + S / 2, [(0, C("#ff7a5a")), (0.5, C("#e8261b")), (1, C("#a80c0c"))]))
    c.bevel(face, 7, strength=0.5, dark=0.3)
    c.paint(c.ring(cx, cy, S * 0.33, S * 0.31), C("#ffd257"), 0.8)
    return spec(c, (0, 0, 0, 0), (P, P, P, P + 6))


# =====================================================================================
# Tier medals: muted faces for tiers still locked, and emblems to strike on them
# =====================================================================================

def muted(stops, t=0.62, dim=0.18):
    out = []
    for p, col in stops:
        g = float(col[0] * 0.3 + col[1] * 0.59 + col[2] * 0.11)
        grey = np.array([g, g, g], np.float32)
        out.append((p, darken(mix(col, grey, t), dim)))
    return out


for _k in ("teal", "orange", "red", "purple"):
    _face, _rib, _rib_dark, _rim = MEDALS[_k]
    MEDALS[_k + "_muted"] = (muted(_face), darken(mix(_rib, C("#7a6e66"), 0.6), 0.2), darken(mix(_rib_dark, C("#3a322c"), 0.6), 0.2),
                             muted(_rim, 0.5, 0.15))
    sprite(f"medal_{_k}_muted")(lambda k=_k + "_muted": make_medal(k))


# India and Tamil Nadu as (longitude, latitude), simplified for an emblem the size of a coin.
INDIA = [(74.5, 37.0), (77.5, 35.5), (79.0, 34.0), (78.5, 32.5), (79.5, 30.9), (81.0, 30.2), (80.1, 28.8), (82.5, 27.5),
         (84.5, 27.0), (88.0, 26.4), (88.1, 27.2), (88.9, 27.3), (89.8, 26.7), (92.0, 26.9), (92.5, 27.8), (94.5, 29.2),
         (96.1, 29.4), (97.4, 28.2), (96.0, 27.3), (95.2, 26.6), (94.6, 25.2), (94.2, 23.9), (93.4, 23.0), (92.6, 21.9),
         (92.2, 23.6), (91.4, 24.1), (90.0, 25.2), (89.8, 25.9), (88.6, 26.2), (88.0, 25.0), (88.7, 24.2), (88.9, 22.0),
         (87.0, 21.5), (86.4, 20.0), (85.0, 19.3), (84.1, 18.3), (82.3, 16.6), (81.2, 15.8), (80.3, 15.0), (80.1, 13.4),
         (79.9, 11.8), (79.8, 10.3), (79.3, 9.2), (78.2, 8.9), (77.5, 8.1), (76.6, 8.9), (76.2, 10.0), (75.7, 11.5),
         (74.8, 12.9), (74.4, 14.5), (73.7, 15.8), (73.3, 17.0), (72.9, 18.9), (72.8, 20.4), (72.6, 21.1), (72.2, 21.6),
         (70.9, 20.7), (69.3, 21.9), (70.0, 22.7), (68.9, 23.0), (68.4, 23.6), (70.0, 24.4), (70.9, 25.8), (70.1, 27.0),
         (72.0, 28.4), (73.4, 29.9), (74.5, 31.0), (75.0, 32.4), (74.0, 33.5), (73.8, 34.6)]
def map_shape(c, pts, box, lat_scale=True):
    """Fit a lon/lat outline into box (x0, y0, x1, y1), keeping its proportions."""
    xs = [p[0] for p in pts]
    ys = [p[1] for p in pts]
    mid_lat = math.radians((min(ys) + max(ys)) / 2)
    kx = math.cos(mid_lat) if lat_scale else 1
    w = (max(xs) - min(xs)) * kx
    h = max(ys) - min(ys)
    x0, y0, x1, y1 = box
    s = min((x1 - x0) / w, (y1 - y0) / h)
    ox = x0 + ((x1 - x0) - w * s) / 2
    oy = y0 + ((y1 - y0) - h * s) / 2
    return c.poly([(ox + (x - min(xs)) * kx * s, oy + (max(ys) - y) * s) for x, y in pts])


def emblem(draw):
    S, P = 120, 6
    c = Canvas(S + 2 * P, S + 2 * P)
    m = np.clip(draw(c, P, P, P + S, P + S), 0, 1)
    c.paint(c.shift(m, 0, 3), BLACK, 0.4)
    c.paint(m, WHITE)
    c.paint(m * c.alpha_v(P, P + S, 0.0, 0.18), C("#3a2a20"))
    return spec(c, (0, 0, 0, 0), (P, P, P, P))


@sprite("emblem_india")
def emblem_india():
    return emblem(lambda c, x0, y0, x1, y1: c.soften(map_shape(c, INDIA, (x0 + 4, y0, x1 - 4, y1)), 1.2))


@sprite("emblem_gopuram")
def emblem_gopuram():
    """A temple gateway tower, as on Tamil Nadu's emblem: tiers narrowing to a vaulted crown."""
    def draw(c, x0, y0, x1, y1):
        cx = (x0 + x1) / 2
        base = y1 - 4
        m = c.rrect(cx - 46, base - 12, cx + 46, base, 2)
        tiers = 7
        for k in range(tiers):
            w = 78 - k * 8.5
            top = base - 12 - (k + 1) * 11.5
            m = m + c.rrect(cx - w / 2, top, cx + w / 2, top + 12, 1)
        crown_y = base - 12 - tiers * 11.5
        m = m + c.ellipse(cx - 20, crown_y - 14, cx + 20, crown_y + 4)
        for dx in (-12, 0, 12):
            m = m + c.rrect(cx + dx - 2, crown_y - 24, cx + dx + 2, crown_y - 8, 1)
            m = m + c.circle(cx + dx, crown_y - 25, 3)
        # the doorway and the ledges between tiers
        holes = c.rrect(cx - 9, base - 34, cx + 9, base, 8)
        for k in range(1, tiers):
            top = base - 12 - k * 11.5
            w = 78 - k * 8.5
            holes = holes + c.rrect(cx - w / 2 + 6, top + 4, cx + w / 2 - 6, top + 6, 0) * 0.6
        return np.clip(np.clip(m, 0, 1) - holes, 0, 1)
    return emblem(draw)


@sprite("emblem_city")
def emblem_city():
    """A Chennai skyline: a temple tower, a domed hall, a tall tower and blocks."""
    def draw(c, x0, y0, x1, y1):
        base = y1 - 10
        m = c.rrect(x0, base, x1, y1, 2)
        # gopuram: stacked tiers narrowing upward
        gx = x0 + 28
        for k in range(6):
            w = 38 - k * 5
            m = m + c.rrect(gx - w / 2, base - 18 - k * 13, gx + w / 2, base - k * 13, 1)
        m = m + c.circle(gx, base - 96, 4)
        # domed hall
        hx = x0 + 66
        m = m + c.rrect(hx - 20, base - 40, hx + 20, base, 1)
        m = m + c.circle(hx, base - 42, 13) * (c.y < base - 40)
        m = m + c.rrect(hx - 1.5, base - 66, hx + 1.5, base - 52, 1)
        # a tall tower, its spire, and low blocks either side
        m = m + c.rrect(x1 - 30, base - 84, x1 - 12, base, 1)
        m = m + c.rrect(x1 - 26, base - 94, x1 - 16, base - 84, 1)
        m = m + c.rrect(x1 - 12, base - 46, x1, base, 1)
        m = m + c.rrect(x0, base - 30, x0 + 10, base, 1)
        # windows cut out of the tower
        holes = np.zeros_like(m)
        for wx in range(int(x1 - 27), int(x1 - 14), 6):
            for wy in range(int(base - 78), int(base - 6), 10):
                holes = holes + c.rrect(wx, wy, wx + 3, wy + 5, 0.5)
        return np.clip(np.clip(m, 0, 1) - holes, 0, 1)
    return emblem(draw)


# =====================================================================================
# Scenery for the Journey map
# =====================================================================================

def outlined(c, mask, fill, outline=C("#1a0c05"), width=3):
    grown = c.blur(mask, width * 0.5)
    grown = np.clip(grown * 3, 0, 1)
    c.paint(grown, outline)
    c.paint(mask, fill)


@sprite("prop_palm")
def prop_palm():
    W, Hh, P = 170, 240, 12
    c = Canvas(W + 2 * P, Hh + 2 * P)
    bx, by = P + 70, P + 236
    c.paint(c.blur(c.ellipse(bx - 40, by - 10, bx + 50, by + 6), 4), BLACK, 0.4)
    trunk = np.zeros((c.H, c.W), np.float32)
    pts = []
    for i in range(21):
        t = i / 20
        x = bx + 30 * math.sin(t * 1.4) + 6 * t
        y = by - t * 170
        pts.append((x, y))
    left = [(x - (12 - 5 * i / 20), y) for i, (x, y) in enumerate(pts)]
    right = [(x + (12 - 5 * i / 20), y) for i, (x, y) in enumerate(pts)]
    trunk = c.poly(left + right[::-1])
    outlined(c, trunk, c.hgrad(bx - 20, bx + 50, [(0, C("#6a4020")), (0.5, C("#a8763f")), (1, C("#5a3418"))]))
    for i in range(1, 20, 2):
        x, y = pts[i]
        c.paint(c.oval(x, y, 10, 2, -8), C("#3a1d08"), 0.6)
    tx, ty = pts[-1]
    for k, (ang, L) in enumerate(((-160, 80), (-125, 86), (-90, 70), (-55, 86), (-20, 80), (15, 70), (-195, 66))):
        a = math.radians(ang)
        fx, fy = tx + L * 0.5 * math.cos(a), ty + L * 0.5 * math.sin(a) + 10
        frond = c.oval(fx, fy, L * 0.55, 13, ang + (12 if math.cos(a) > 0 else -12))
        outlined(c, frond, c.vgrad(ty - 50, ty + 40, [(0, C("#8fe25a")), (1, C("#2c7a26"))]))
        c.paint(c.oval(fx, fy, L * 0.5, 2.5, ang + (12 if math.cos(a) > 0 else -12)), C("#1b5a17"), 0.6)
    for dx, dy in ((-8, 8), (6, 10), (0, 2)):
        c.paint(c.circle(tx + dx, ty + dy, 8), C("#5a3418"))
        c.paint(c.circle(tx + dx - 2, ty + dy - 2, 4), C("#8a5a2c"))
    return spec(c, (0, 0, 0, 0), (P, P, P, P))


@sprite("prop_boat")
def prop_boat():
    W, Hh, P = 220, 170, 12
    c = Canvas(W + 2 * P, Hh + 2 * P)
    cx, wl = P + 110, P + 140
    c.paint(c.blur(c.ellipse(cx - 100, wl - 4, cx + 100, wl + 20), 5), C("#2a6aa8"), 0.5)
    hull = c.poly([(cx - 100, wl - 36), (cx + 104, wl - 44), (cx + 70, wl + 10), (cx - 74, wl + 10)])
    outlined(c, hull, c.vgrad(wl - 44, wl + 10, [(0, C("#3fae62")), (0.45, C("#1f7038")), (0.5, C("#f2e6c8")), (1, C("#c8b48a"))]))
    c.paint(c.poly([(cx - 96, wl - 32), (cx + 98, wl - 40), (cx + 94, wl - 34), (cx - 92, wl - 26)]), C("#e8453a"))
    mast = c.rrect(cx - 4, P + 10, cx + 4, wl - 36, 2)
    outlined(c, mast, C("#7a4a22"))
    sail = c.poly([(cx + 6, P + 18), (cx + 76, wl - 52), (cx + 6, wl - 50)])
    outlined(c, sail, c.hgrad(cx, cx + 80, [(0, C("#fff6e6")), (1, C("#e6d0a8"))]))
    c.paint(c.poly([(cx + 6, P + 18), (cx + 30, wl - 80), (cx + 6, wl - 78)]), C("#ffb627"), 0.9)
    flag = c.poly([(cx - 4, P + 10), (cx - 36, P + 18), (cx - 4, P + 26)])
    outlined(c, flag, C("#e8453a"))
    for k in range(3):
        c.paint(c.oval(cx - 70 + k * 60, wl + 16, 22, 2.5, 0), WHITE, 0.5)
    return spec(c, (0, 0, 0, 0), (P, P, P, P))


@sprite("prop_lamp")
def prop_lamp():
    W, Hh, P = 120, 260, 24
    c = Canvas(W + 2 * P, Hh + 2 * P)
    cx = P + 60
    c.paint(c.blur(c.circle(cx, P + 52, 46), 12), C("#ffcf5a"), 0.7)
    c.paint(c.blur(c.ellipse(cx - 34, P + 246, cx + 34, P + 260), 3), BLACK, 0.4)
    pole = c.rrect(cx - 6, P + 70, cx + 6, P + 250, 3)
    outlined(c, pole, c.hgrad(cx - 6, cx + 6, [(0, C("#2a2a30")), (0.5, C("#6a6a78")), (1, C("#202026"))]))
    base = c.rrect(cx - 18, P + 228, cx + 18, P + 252, 5)
    outlined(c, base, C("#3a3a44"))
    cap = c.poly([(cx - 26, P + 30), (cx + 26, P + 30), (cx + 14, P + 14), (cx - 14, P + 14)])
    outlined(c, cap, C("#2a2a30"))
    glass = c.rrect(cx - 20, P + 30, cx + 20, P + 70, 4)
    outlined(c, glass, c.radial(cx, P + 50, 30, [(0, C("#fffbe0")), (0.6, C("#ffd257")), (1, C("#e9a12b"))]))
    c.paint(c.rrect(cx - 1.5, P + 30, cx + 1.5, P + 70, 0), C("#2a2a30"), 0.8)
    c.paint(c.circle(cx, P + 10, 5), C("#2a2a30"))
    return spec(c, (0, 0, 0, 0), (P, P, P, P))


@sprite("prop_bunting")
def prop_bunting():
    W, Hh, P = 260, 110, 10
    c = Canvas(W + 2 * P, Hh + 2 * P)
    cols = [C("#e8453a"), C("#ffb627"), C("#3fae62"), C("#3a9cf2"), C("#9466e0"), C("#ff7ab0")]
    pts = [(P + W * t / 20, P + 12 + 40 * math.sin(math.pi * t / 20)) for t in range(21)]
    for i in range(20):
        a, b = pts[i], pts[i + 1]
        c.paint(c.poly([(a[0], a[1] - 1.5), (b[0], b[1] - 1.5), (b[0], b[1] + 1.5), (a[0], a[1] + 1.5)]), C("#3a1d08"))
    for k in range(6):
        i = 1 + k * 3
        a, b = pts[i], pts[i + 2]
        mid = ((a[0] + b[0]) / 2, (a[1] + b[1]) / 2 + 42)
        flag = c.poly([a, b, mid])
        outlined(c, flag, c.vgrad(a[1], mid[1], [(0, lighten(cols[k % 6], 0.25)), (1, cols[k % 6])]), width=2)
    return spec(c, (0, 0, 0, 0), (P, P, P, P))




@sprite("rope")
def rope():
    """A twisted rope, tiling downward: the climb between two tiers."""
    W, Hh = 34, 96
    c = Canvas(W, Hh, ss=4)
    body = np.ones((c.H, c.W), np.float32) * (np.abs(c.x - W / 2) < 13)
    c.paint(body, c.hgrad(W / 2 - 13, W / 2 + 13, [(0, C("#7a4a1a")), (0.45, C("#e8b860")), (1, C("#6a3a12"))]))
    for k in range(-1, 5):
        y = k * 24
        strand = c.poly([(W / 2 - 13, y + 4), (W / 2 + 13, y - 10), (W / 2 + 13, y + 2), (W / 2 - 13, y + 16)])
        c.paint(strand * body, C("#3a1e08"), 0.55)
        hi = c.poly([(W / 2 - 9, y + 20), (W / 2 + 9, y + 10), (W / 2 + 9, y + 13), (W / 2 - 9, y + 23)])
        c.paint(hi * body, C("#fff0c0"), 0.35)
    return spec(c)


@sprite("bar_track_soft")
def bar_track_soft():
    """An empty progress track that does not shout: translucent brown, sunk, with a faint lit rim."""
    W, Hh, P = 300, 40, 6
    c = Canvas(W + 2 * P, Hh + 2 * P)
    x0, y0, x1, y1 = P, P, P + W, P + Hh
    c.paint(c.rrect(x0, y0 + 2, x1, y1 + 2, Hh / 2), C("#ffd9a0"), 0.12)
    m = c.rrect(x0, y0, x1, y1, Hh / 2)
    c.paint(m, C("#2a1408"), 0.45)
    c.inner_shadow(m, dy=3, blur=3, opacity=0.35)
    return spec(c, (P + 22, P + 20, P + 22, P + 20), (P, P, P, P))


@sprite("panel_velvet")
def panel_velvet():
    """A coin pack's frame: gold-rimmed deep velvet, one look for every pack."""
    return make_framed([(0, C("#fff2b0")), (0.3, C("#ffcf4a")), (0.7, C("#c8861a")), (1, C("#8a5410"))],
                       [(0, C("#7a1838")), (0.55, C("#4e0c26")), (1, C("#2a0614"))], False, C("#2a1002"), C("#ffe9a0"))


@sprite("glass_case")
def glass_case():
    """A display case: a wooden plinth, glass walls catching the light, a gold-trimmed lid."""
    W, Hh, P = 300, 360, 16
    c = Canvas(W + 2 * P, Hh + 2 * P)
    x0, y0, x1, y1 = P, P, P + W, P + Hh
    base = c.rrect(x0, y1 - 64, x1, y1, 10)
    c.shadow(base, dy=8, blur=10, opacity=0.5)
    c.paint(base, c.vgrad(y1 - 64, y1, [(0, C("#8a4a22")), (1, C("#3a1a08"))]))
    c.bevel(base, 5, strength=0.4, dark=0.3)
    c.paint(c.rrect(x0 + 6, y1 - 64, x1 - 6, y1 - 54, 3), C("#ffd257"), 0.9)
    glass = c.rrect(x0 + 14, y0 + 40, x1 - 14, y1 - 64, 6)
    c.paint(glass, C("#cfe8ff"), 0.10)
    c.paint(np.clip(glass - c.rrect(x0 + 20, y0 + 46, x1 - 20, y1 - 70, 4), 0, 1), C("#e8f6ff"), 0.55)
    for x in (x0 + 52, x0 + 70):
        c.paint(c.poly([(x, y0 + 50), (x + 14, y0 + 50), (x - 30, y1 - 72), (x - 44, y1 - 72)]), WHITE, 0.16 if x == x0 + 52 else 0.08)
    c.paint(c.poly([(x1 - 60, y0 + 50), (x1 - 50, y0 + 50), (x1 - 80, y0 + 170), (x1 - 90, y0 + 170)]), WHITE, 0.12)
    lid = c.rrect(x0 + 4, y0 + 20, x1 - 4, y0 + 46, 6)
    c.paint(lid, c.vgrad(y0 + 20, y0 + 46, GOLD))
    c.bevel(lid, 4, strength=0.5, dark=0.3)
    c.paint(c.rrect(x0 + 40, y0 + 6, x1 - 40, y0 + 24, 6), c.vgrad(y0 + 6, y0 + 24, GOLD))
    return spec(c, (0, 0, 0, 0), (P, P, P, P))


@sprite("fx_sparkle")
def fx_sparkle():
    """A four-point sparkle with a soft halo, for celebrations."""
    S = 96
    c = Canvas(S, S)
    m = c.circle(S / 2, S / 2, 10)
    c.glow(m, 12, WHITE, 0.7)
    c.paint(c.soften(c.poly(star_points(S / 2, S / 2, 44, 7, n=4, rot=-90)), 0.8), WHITE)
    return spec(c)


# =====================================================================================
# Story scenes: sharp illustrations, one per place, drawn as SVG and rendered by resvg
# =====================================================================================
#
# The story's places are drawn as vector illustrations (paths, gradients, glows) and
# rendered at full phone resolution by resvg, the renderer make_portraits.mjs already
# uses (build-time only: --resvg <node_modules dir>). A fine noise layer dithers every
# gradient so skies never band, and only the farthest layer is softened.

RESVG = None  # the directory holding node_modules/@resvg/resvg-js, from --resvg

RENDER_JS = r"""
import fs from 'node:fs'; import path from 'node:path';
import { createRequire } from 'node:module'; import { pathToFileURL } from 'node:url';
const [modules, svgPath, pngPath] = process.argv.slice(1);
const req = createRequire(path.join(path.resolve(modules), 'package.json'));
const { Resvg } = await import(pathToFileURL(req.resolve('@resvg/resvg-js')).href);
const r = new Resvg(fs.readFileSync(svgPath), { fitTo: { mode: 'original' }, font: { loadSystemFonts: false } });
fs.writeFileSync(pngPath, r.render().asPng());
"""


def fmt(v):
    if isinstance(v, float):
        s = f"{v:.2f}".rstrip("0").rstrip(".")
        return s if s not in ("", "-0") else "0"
    return str(v)


def smooth(pts, closed=False, t=0.5):
    """A Catmull-Rom curve through pts as an SVG path."""
    if len(pts) < 3:
        return "M" + " L".join(f"{fmt(x)},{fmt(y)}" for x, y in pts)
    P = list(pts)
    if closed:
        P = [P[-1]] + P + [P[0], P[1]]
    else:
        P = [P[0]] + P + [P[-1]]
    d = f"M{fmt(P[1][0])},{fmt(P[1][1])}"
    for i in range(1, len(P) - 2):
        p0, p1, p2, p3 = P[i - 1], P[i], P[i + 1], P[i + 2]
        c1 = (p1[0] + (p2[0] - p0[0]) * t / 3, p1[1] + (p2[1] - p0[1]) * t / 3)
        c2 = (p2[0] - (p3[0] - p1[0]) * t / 3, p2[1] - (p3[1] - p1[1]) * t / 3)
        d += f" C{fmt(c1[0])},{fmt(c1[1])} {fmt(c2[0])},{fmt(c2[1])} {fmt(p2[0])},{fmt(p2[1])}"
    return d + (" Z" if closed else "")


class Svg:
    def __init__(self, w, h, seed=1):
        self.w, self.h = w, h
        self.defs, self.parts = [], []
        self.n = 0
        self.rng = np.random.default_rng(seed)
        self._blurs = {}

    def uid(self, p):
        self.n += 1
        return f"{p}{self.n}"

    @staticmethod
    def attrs(kw):
        out = []
        for k, v in kw.items():
            if v is None:
                continue
            k = k.rstrip("_").replace("_", "-")
            out.append(f'{k}="{fmt(v)}"')
        return " ".join(out)

    def add(self, tag, **kw):
        self.parts.append(f"<{tag} {self.attrs(kw)}/>")

    def open(self, **kw):
        self.parts.append(f"<g {self.attrs(kw)}>")

    def close(self):
        self.parts.append("</g>")

    # ---- paint servers ----------------------------------------------------------------
    @staticmethod
    def stops(stops):
        out = []
        for s in stops:
            off, col = s[0], s[1]
            op = s[2] if len(s) > 2 else 1
            out.append(f'<stop offset="{fmt(float(off))}" stop-color="{col}" stop-opacity="{fmt(float(op))}"/>')
        return "".join(out)

    def lin(self, stops, x1=0, y1=0, x2=0, y2=1, user=False):
        i = self.uid("l")
        units = ' gradientUnits="userSpaceOnUse"' if user else ""
        self.defs.append(f'<linearGradient id="{i}" x1="{fmt(x1)}" y1="{fmt(y1)}" x2="{fmt(x2)}" y2="{fmt(y2)}"{units}>{self.stops(stops)}</linearGradient>')
        return f"url(#{i})"

    def vlin(self, y0, y1, stops):
        return self.lin(stops, 0, y0, 0, y1, user=True)

    def rad(self, stops, cx=0.5, cy=0.5, r=0.5, fx=None, fy=None, user=False, transform=None):
        i = self.uid("r")
        a = f'cx="{fmt(cx)}" cy="{fmt(cy)}" r="{fmt(r)}"'
        if fx is not None:
            a += f' fx="{fmt(fx)}" fy="{fmt(fy)}"'
        if user:
            a += ' gradientUnits="userSpaceOnUse"'
        if transform:
            a += f' gradientTransform="{transform}"'
        self.defs.append(f'<radialGradient id="{i}" {a}>{self.stops(stops)}</radialGradient>')
        return f"url(#{i})"

    def blur(self, sd):
        key = round(sd, 2)
        if key not in self._blurs:
            i = self.uid("b")
            self.defs.append(f'<filter id="{i}" x="-60%" y="-60%" width="220%" height="220%"><feGaussianBlur stdDeviation="{fmt(float(sd))}"/></filter>')
            self._blurs[key] = f"url(#{i})"
        return self._blurs[key]

    def clip(self, inner):
        i = self.uid("c")
        self.defs.append(f'<clipPath id="{i}">{inner}</clipPath>')
        return f"url(#{i})"

    # ---- shapes ----------------------------------------------------------------------------
    def rect(self, x, y, w, h, fill, rx=None, **kw):
        self.add("rect", x=x, y=y, width=w, height=h, rx=rx, fill=fill, **kw)

    def circle(self, cx, cy, r, fill, **kw):
        self.add("circle", cx=cx, cy=cy, r=r, fill=fill, **kw)

    def ellipse(self, cx, cy, rx, ry, fill, **kw):
        self.add("ellipse", cx=cx, cy=cy, rx=rx, ry=ry, fill=fill, **kw)

    def path(self, d, fill, **kw):
        self.add("path", d=d, fill=fill, **kw)

    def poly(self, pts, fill, **kw):
        self.add("polygon", points=" ".join(f"{fmt(float(x))},{fmt(float(y))}" for x, y in pts), fill=fill, **kw)

    def line(self, x1, y1, x2, y2, stroke, width, **kw):
        self.add("line", x1=x1, y1=y1, x2=x2, y2=y2, stroke=stroke, stroke_width=width, stroke_linecap="round", **kw)

    def curve(self, d, stroke, width, **kw):
        self.add("path", d=d, fill="none", stroke=stroke, stroke_width=width, stroke_linecap="round", stroke_linejoin="round", **kw)

    # ---- light -------------------------------------------------------------------------------
    def glow(self, cx, cy, r, color, opacity=1.0, sy=1.0):
        fill = self.rad([(0, color, 1), (0.35, color, 0.45), (1, color, 0)])
        self.ellipse(cx, cy, r, r * sy, fill, opacity=opacity)

    def cone(self, x, y, top_w, bottom_w, h, color, opacity=0.3):
        """A soft beam of light falling from (x, y)."""
        fill = self.lin([(0, color, 1), (1, color, 0)])
        pts = [(x - top_w / 2, y), (x + top_w / 2, y), (x + bottom_w / 2, y + h), (x - bottom_w / 2, y + h)]
        self.poly(pts, fill, opacity=opacity, filter=self.blur(10))

    def bulb(self, x, y, wire_top, r=13, color="#ffd98a", glow=320, opacity=0.85):
        self.line(x, wire_top, x, y - r, "#140c10", 3)
        self.glow(x, y, glow, color, opacity * 0.55)
        self.glow(x, y, glow * 0.3, "#fff2c8", opacity)
        self.rect(x - r * 0.5, y - r * 1.5, r, r * 0.8, "#3a3030")
        self.circle(x, y, r, "#fff8e0")

    def stars(self, n, y0, y1, seed=3):
        rng = np.random.default_rng(seed)
        for _ in range(n):
            x, y = rng.uniform(0, self.w), rng.uniform(y0, y1)
            fade = 1 - (y - y0) / max(1, (y1 - y0))
            r = rng.uniform(1.2, 3.2)
            op = rng.uniform(0.35, 0.95) * (0.3 + 0.7 * fade)
            self.circle(x, y, r, "#fff6e6", opacity=op)
            if r > 2.8:
                self.glow(x, y, r * 6, "#cfe0ff", op * 0.5)

    def grain(self, opacity=0.07, freq=0.9, seed=7):
        i = self.uid("g")
        self.defs.append(f'<filter id="{i}" x="0" y="0" width="100%" height="100%"><feTurbulence type="fractalNoise" baseFrequency="{freq}" numOctaves="2" seed="{seed}"/><feColorMatrix type="saturate" values="0"/></filter>')
        self.rect(0, 0, self.w, self.h, "#808080", filter=f"url(#{i})", opacity=opacity, style="mix-blend-mode:overlay")

    def vignette(self, opacity=0.6, cy=0.42):
        fill = self.rad([(0, "#000", 0), (0.55, "#000", 0), (1, "#000", 1)], cx=0.5, cy=cy, r=0.75)
        self.rect(0, 0, self.w, self.h, fill, opacity=opacity)

    def svg(self):
        return (f'<svg xmlns="http://www.w3.org/2000/svg" width="{self.w}" height="{self.h}" viewBox="0 0 {self.w} {self.h}">'
                f'<defs>{"".join(self.defs)}</defs>{"".join(self.parts)}</svg>')

    def render(self):
        import subprocess
        import tempfile
        with tempfile.TemporaryDirectory() as tmp:
            src, dst = os.path.join(tmp, "s.svg"), os.path.join(tmp, "s.png")
            with open(src, "w") as f:
                f.write(self.svg())
            subprocess.run(["node", "--input-type=module", "-e", RENDER_JS, RESVG, src, dst], check=True)
            return Image.open(dst).convert("RGBA").copy()


SW, SH = 1200, 2600  # a scene covers the story's frame (the screen plus 60 px each side) at 1:1
SCENES = set()


def scene(name):
    """Register an SVG scene as a kit sprite: rendered by resvg, saved as JPEG (opaque) or PNG."""
    def reg(fn):
        SCENES.add(name)
        SPRITES[name] = lambda: (fn().render(), [0, 0, 0, 0], [0, 0, 0, 0])
        return fn
    return reg


# ---- shared props -----------------------------------------------------------------------

def awning(s, x0, x1, y_back, y_front, colors=("#d8322a", "#f6efe2"), stripes=9):
    """A striped tin awning sloping toward the viewer, with a scalloped fringe."""
    w = (x1 - x0) / stripes
    for k in range(stripes):
        col = colors[k % 2]
        a, b = x0 + k * w, x0 + (k + 1) * w
        s.poly([(a + 6, y_back), (b + 6, y_back), (b, y_front), (a, y_front)], col)
    # shading toward the back and a lit front lip
    s.poly([(x0 + 6, y_back), (x1 + 6, y_back), (x1, y_front), (x0, y_front)], s.vlin(y_back, y_front, [(0, "#000", 0.45), (1, "#000", 0)]))
    for k in range(stripes * 2):
        cx = x0 + (k + 0.5) * w / 2
        s.path(f"M{cx - w / 4},{y_front} A{w / 4},{w / 5} 0 0 0 {cx + w / 4},{y_front} Z", colors[(k // 2) % 2])
    s.rect(x0 - 4, y_front - 6, x1 - x0 + 8, 8, "#000", opacity=0.25)
    # its shadow on the wall below
    s.rect(x0, y_front + 4, x1 - x0, 60, s.vlin(y_front, y_front + 64, [(0, "#000", 0.5), (1, "#000", 0)]))


def sachets(s, x, y, n, seed=1, w=34, h=40):
    """A hanging strip of snack and shampoo sachets, the petty shop's bunting."""
    rng = np.random.default_rng(seed)
    cols = ["#e8453a", "#2f86e0", "#ffcf3a", "#3fae62", "#9a5ae0", "#ff7a2a", "#f2f2f2"]
    s.line(x, y - 20, x, y + n * (h + 3), "#2a1a12", 2)
    for i in range(n):
        c = cols[rng.integers(len(cols))]
        yy = y + i * (h + 3)
        s.rect(x - w / 2, yy, w, h, c, rx=3)
        s.rect(x - w / 2, yy, w, h * 0.35, "#fff", opacity=0.25, rx=3)
        s.rect(x - w / 2 + 6, yy + h * 0.45, w - 12, 6, "#fff", opacity=0.55, rx=2)


def jar(s, x, y, w, h, fill_col, lid="#d8322a"):
    s.rect(x, y, w, h, "#bfe0ff", rx=10, opacity=0.35)
    s.rect(x + 4, y + h * 0.3, w - 8, h * 0.66, fill_col, rx=7)
    for k in range(3):
        s.circle(x + w * (0.3 + 0.2 * k), y + h * 0.42, w * 0.11, "#fff", opacity=0.25)
    s.rect(x + 6, y + 6, 5, h - 14, "#fff", opacity=0.45, rx=2)
    s.rect(x - 2, y - 12, w + 4, 16, lid, rx=4)


def tea_glass(s, x, y, h=46, lit=0.6):
    w0, w1 = h * 0.62, h * 0.48
    s.poly([(x - w0 / 2, y - h), (x + w0 / 2, y - h), (x + w1 / 2, y), (x - w1 / 2, y)], "#e8f2ff", opacity=0.35)
    s.poly([(x - w0 / 2 + 3, y - h * 0.7), (x + w0 / 2 - 3, y - h * 0.7), (x + w1 / 2 - 2, y - 2), (x - w1 / 2 + 2, y - 2)], "#b8742e")
    s.rect(x - w0 / 2 + 3, y - h * 0.74, w0 - 6, h * 0.12, "#f2d6a8", opacity=0.9)
    s.rect(x - w0 / 2 + 5, y - h + 4, 4, h - 8, "#fff", opacity=lit)


def kettle(s, x, y, r=78):
    """The big aluminium tea boiler on a stove, steam rising."""
    s.rect(x - r * 0.9, y + r * 0.62, r * 1.8, r * 0.36, "#2a2a30", rx=6)
    s.ellipse(x, y + r * 0.62, r * 0.72, r * 0.12, "#3a8cff", opacity=0.9)
    s.glow(x, y + r * 0.62, r * 0.9, "#4aa0ff", 0.5, sy=0.3)
    body = s.lin([(0, "#5a6270"), (0.35, "#e6ebf2"), (0.55, "#b8c0cc"), (1, "#4a525e")], 0, 0, 1, 0)
    s.path(f"M{x - r},{y + r * 0.6} C{x - r * 1.1},{y - r * 0.2} {x - r * 0.7},{y - r * 0.85} {x},{y - r * 0.85} "
           f"C{x + r * 0.7},{y - r * 0.85} {x + r * 1.1},{y - r * 0.2} {x + r},{y + r * 0.6} Z", body)
    s.path(f"M{x + r * 0.9},{y} L{x + r * 1.55},{y - r * 0.55} L{x + r * 1.62},{y - r * 0.45} L{x + r * 0.98},{y + r * 0.28} Z", "#9aa2ae")
    s.rect(x - r * 0.3, y - r * 1.02, r * 0.6, r * 0.2, "#6a727e", rx=6)
    s.ellipse(x, y - r * 1.06, r * 0.14, r * 0.08, "#2a2a30")
    s.curve(f"M{x - r * 0.75},{y - r * 0.5} Q{x},{y - r * 1.6} {x + r * 0.75},{y - r * 0.5}", "#3a3a44", 6)
    s.ellipse(x - r * 0.35, y - r * 0.35, r * 0.12, r * 0.35, "#fff", opacity=0.55)
    for k, (dx, h) in enumerate(((-10, 260), (25, 320), (-30, 220))):
        d = smooth([(x + dx, y - r * 1.1), (x + dx + 30, y - r * 1.1 - h * 0.3), (x + dx - 20, y - r * 1.1 - h * 0.6), (x + dx + 25, y - r * 1.1 - h)])
        s.curve(d, "#ffffff", 30 - k * 5, opacity=0.32, filter=s.blur(8))


def board_face(s, outer, frame="#4a2210", surface=("#f6dcaa", "#e8c088"), coins=True, sheen=True, lw=2.5):
    """The top of a carrom board given its four projected corners (far-left, far-right, near-right, near-left)."""
    tl, tr, br, bl = outer

    def lerp(a, b, t):
        return (a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t)

    def P(u, v):
        return lerp(lerp(tl, tr, u), lerp(bl, br, u), v)

    s.poly(outer, s.lin([(0, "#7a4020"), (0.5, frame), (1, "#2a1206")], 0, 0, 1, 1))
    inner = [P(0.07, 0.07), P(0.93, 0.07), P(0.93, 0.93), P(0.07, 0.93)]
    s.poly(inner, s.lin([(0, surface[0]), (1, surface[1])], 0, 0, 0.3, 1))
    ink = "#7a2a14"
    for v0, v1 in ((0.2, 0.235), (0.765, 0.8)):
        s.poly([P(0.2, v0), P(0.8, v0), P(0.8, v1), P(0.2, v1)], "none", stroke=ink, stroke_width=lw, opacity=0.8)
    for u0, u1 in ((0.2, 0.235), (0.765, 0.8)):
        s.poly([P(u0, 0.2), P(u1, 0.2), P(u1, 0.8), P(u0, 0.8)], "none", stroke=ink, stroke_width=lw, opacity=0.8)
    c = P(0.5, 0.5)
    sx = abs(P(1, 0.5)[0] - P(0, 0.5)[0])
    sy = abs(P(0.5, 1)[1] - P(0.5, 0)[1])
    s.ellipse(c[0], c[1], sx * 0.13, sy * 0.13, "none", stroke=ink, stroke_width=lw, opacity=0.8)
    s.ellipse(c[0], c[1], sx * 0.035, sy * 0.035, "#c8102e")
    for u, v in ((0.075, 0.075), (0.925, 0.075), (0.925, 0.925), (0.075, 0.925)):
        p = P(u, v)
        s.ellipse(p[0], p[1], sx * 0.045, sy * 0.05, "#0c0604")
    if coins:
        for k in range(9):
            a = k / 9 * math.tau
            p = P(0.5 + 0.075 * math.cos(a), 0.5 + 0.075 * math.sin(a))
            col = "#f2e8d5" if k % 2 == 0 else "#2b2522"
            s.ellipse(p[0], p[1] + sy * 0.006, sx * 0.024, sy * 0.024, "#000", opacity=0.3)
            s.ellipse(p[0], p[1], sx * 0.024, sy * 0.024, col)
        st = P(0.5, 0.79)
        s.ellipse(st[0], st[1] + sy * 0.006, sx * 0.034, sy * 0.034, "#000", opacity=0.3)
        s.ellipse(st[0], st[1], sx * 0.034, sy * 0.034, "#f4f1ea")
        s.ellipse(st[0], st[1], sx * 0.02, sy * 0.02, "none", stroke="#1e3c78", stroke_width=lw * 0.8)
    if sheen:
        s.poly([P(0.1, 0.1), P(0.6, 0.1), P(0.35, 0.6), P(0.1, 0.6)], "#fff", opacity=0.12, filter=s.blur(max(2, sx * 0.03)))
    return P


def board_persp(s, cx, top, w_top, w_bot, depth, frame="#4a2210", surface=("#f6dcaa", "#e8c088"), legs=True, floor=None):
    """A carrom board on its stand, seen from the front and a little above."""
    yb = top + depth
    if legs and floor:
        for lx, ang in ((cx - w_bot * 0.38, -0.04), (cx + w_bot * 0.38, 0.04)):
            s.poly([(lx - 10, yb + 30), (lx + 10, yb + 30), (lx + 10 + ang * 300, floor), (lx - 10 + ang * 300, floor)], "#5a3418")
        s.rect(cx - w_bot * 0.4, yb + 120, w_bot * 0.8, 14, "#4a2810")
        s.ellipse(cx, floor, w_bot * 0.55, 18, "#000", opacity=0.45, filter=s.blur(8))
    s.poly([(cx - w_bot / 2, yb), (cx + w_bot / 2, yb), (cx + w_bot / 2 - 4, yb + 34), (cx - w_bot / 2 + 4, yb + 34)],
           s.vlin(yb, yb + 34, [(0, "#6a3418"), (1, "#2a1206")]))
    board_face(s, [(cx - w_top / 2, top), (cx + w_top / 2, top), (cx + w_bot / 2, yb), (cx - w_bot / 2, yb)], frame, surface)


def stool(s, x, floor, col, h=120, w=110):
    """A moulded plastic stool: a round seat, splayed sides and an arch cut between the legs."""
    dark = "#000"
    s.ellipse(x, floor, w * 0.6, 12, dark, opacity=0.4, filter=s.blur(6))
    body = (f"M{x - w * 0.46},{floor - h} L{x + w * 0.46},{floor - h} L{x + w * 0.56},{floor} L{x + w * 0.3},{floor} "
            f"A{w * 0.3},{h * 0.42} 0 0 0 {x - w * 0.3},{floor} L{x - w * 0.56},{floor} Z")
    s.path(body, col)
    s.path(body, s.lin([(0, "#fff", 0.18), (0.4, "#fff", 0), (1, dark, 0.35)], 0, 0, 1, 0))
    s.path(body, s.vlin(floor - h, floor, [(0, dark, 0), (1, dark, 0.3)]))
    s.ellipse(x, floor - h, w * 0.52, 15, col)
    s.ellipse(x, floor - h - 2, w * 0.44, 10, "#fff", opacity=0.28)


def crates(s, x, floor, n, col="#1f6fd0"):
    for i in range(n):
        y = floor - (i + 1) * 64
        s.rect(x, y, 150, 62, col, rx=4)
        s.rect(x, y, 150, 14, "#fff", opacity=0.18, rx=4)
        for k in range(4):
            s.rect(x + 14 + k * 34, y + 22, 22, 28, "#000", opacity=0.3, rx=3)


def pole(s, x, top, floor, col="#1a1a2a"):
    s.rect(x - 7, top, 14, floor - top, col)
    s.rect(x - 46, top + 30, 92, 9, col)
    for dx in (-38, -12, 12, 38):
        s.rect(x + dx - 3, top + 18, 6, 14, "#b8b8c8", opacity=0.6)


def wires(s, pts_list, col="#0c0c18", width=3):
    for (x0, y0), (x1, y1), sag in pts_list:
        s.curve(f"M{x0},{y0} Q{(x0 + x1) / 2},{max(y0, y1) + sag} {x1},{y1}", col, width)


def boat(s, x, y, sc, col, sail=None, light=None, mast=True):
    s.path(f"M{x - 90 * sc},{y - 18 * sc} L{x + 96 * sc},{y - 26 * sc} L{x + 66 * sc},{y + 12 * sc} L{x - 66 * sc},{y + 12 * sc} Z", col)
    if mast:
        s.rect(x - 2 * sc, y - 130 * sc, 4 * sc, 112 * sc, col)
        s.line(x, y - 128 * sc, x + 80 * sc, y - 24 * sc, col, 1.5 * sc)
        s.line(x, y - 128 * sc, x - 80 * sc, y - 18 * sc, col, 1.5 * sc)
    if sail:
        s.path(f"M{x + 4 * sc},{y - 120 * sc} L{x + 60 * sc},{y - 34 * sc} L{x + 4 * sc},{y - 30 * sc} Z", sail)
    if light:
        s.glow(x, y - 132 * sc, 26 * sc, light, 0.9)
        s.circle(x, y - 132 * sc, 3.5 * sc, "#fff6d8")


def lighthouse(s, x, base, h, col, band, lamp="#fff3c4", beam_to=-1):
    s.poly([(x - 34, base), (x + 34, base), (x + 20, base - h), (x - 20, base - h)], col)
    for k in range(3):
        y0 = base - h * (0.2 + 0.25 * k)
        s.poly([(x - 30 + k * 4, y0), (x + 30 - k * 4, y0), (x + 28 - k * 4, y0 - h * 0.1), (x - 28 + k * 4, y0 - h * 0.1)], band)
    s.rect(x - 24, base - h - 14, 48, 14, col)
    s.rect(x - 16, base - h - 50, 32, 38, lamp)
    s.path(f"M{x - 22},{base - h - 50} L{x},{base - h - 74} L{x + 22},{base - h - 50} Z", col)
    s.glow(x, base - h - 32, 110, lamp, 0.8)
    beam = s.lin([(0, lamp, 0.55), (1, lamp, 0)], 1 if beam_to < 0 else 0, 0, 0 if beam_to < 0 else 1, 0)
    bx = x + beam_to * 700
    s.poly([(x, base - h - 38), (bx, base - h - 120), (bx, base - h + 50), (x, base - h - 26)], beam, filter=s.blur(6))


def crane(s, x, base, h, col):
    s.rect(x - 8, base - h, 16, h, col)
    for k in range(int(h // 40)):
        y = base - k * 40
        s.line(x - 8, y, x + 8, y - 40, col, 3)
    s.poly([(x - 120, base - h - 10), (x + 260, base - h - 22), (x + 260, base - h - 10), (x - 120, base - h + 4)], col)
    s.line(x, base - h - 70, x + 250, base - h - 18, col, 3)
    s.line(x, base - h - 70, x - 110, base - h - 6, col, 3)
    s.rect(x - 6, base - h - 74, 12, 64, col)
    s.line(x + 200, base - h - 14, x + 200, base - h + 140, col, 2)
    s.rect(x + 186, base - h + 140, 28, 22, col)


def sheds(s, x0, x1, base, h, col, windows="#ffcf7a", seed=2, lit=0.35):
    rng = np.random.default_rng(seed)
    x = x0
    while x < x1:
        w = rng.uniform(160, 280)
        hh = h * rng.uniform(0.75, 1.15)
        s.poly([(x, base), (x, base - hh), (x + w * 0.5, base - hh - 46), (x + w, base - hh), (x + w, base)], col)
        for k in range(int(w // 60)):
            if rng.random() < lit:
                wx = x + 22 + k * 58
                s.rect(wx, base - hh * 0.62, 26, 30, windows, opacity=0.85)
                s.glow(wx + 13, base - hh * 0.62 + 15, 50, windows, 0.25)
        x += w + rng.uniform(-30, 10)


def bicycle(s, x, y, sc, col, rim=None):
    """A parked bicycle in silhouette, its near edges caught by the light."""
    r = 70 * sc
    for wx in (x - 95 * sc, x + 95 * sc):
        s.circle(wx, y, r, "none", stroke=col, stroke_width=9 * sc)
        s.circle(wx, y, 8 * sc, col)
        if rim:
            s.path(f"M{wx - r * 0.7},{y - r * 0.7} A{r},{r} 0 0 1 {wx + r * 0.7},{y - r * 0.7}", "none", stroke=rim, stroke_width=3 * sc, opacity=0.7)
    pts = [(x - 95 * sc, y), (x - 10 * sc, y - 4 * sc), (x + 40 * sc, y - 100 * sc), (x - 50 * sc, y - 100 * sc), (x - 95 * sc, y)]
    s.curve("M" + " L".join(f"{fmt(a)},{fmt(b)}" for a, b in pts), col, 10 * sc)
    s.curve(f"M{x - 10 * sc},{y - 4 * sc} L{x - 60 * sc},{y - 120 * sc}", col, 10 * sc)
    s.curve(f"M{x + 40 * sc},{y - 100 * sc} L{x + 95 * sc},{y} M{x + 40 * sc},{y - 100 * sc} L{x + 30 * sc},{y - 140 * sc} L{x + 70 * sc},{y - 150 * sc}", col, 10 * sc)
    s.rect(x - 90 * sc, y - 132 * sc, 60 * sc, 14 * sc, col, rx=6 * sc)
    s.rect(x - 150 * sc, y - 110 * sc, 70 * sc, 12 * sc, col, rx=4 * sc)


def baskets(s, x, y, sc, col, rim=None):
    for k, (dx, dy, w) in enumerate(((0, 0, 1.0), (40, -70, 0.9), (-30, -130, 0.8))):
        cx, cy, rr = x + dx * sc, y + dy * sc, 90 * sc * w
        s.path(f"M{cx - rr},{cy - 50 * sc * w} L{cx + rr},{cy - 50 * sc * w} L{cx + rr * 0.8},{cy + 20 * sc * w} L{cx - rr * 0.8},{cy + 20 * sc * w} Z", col)
        s.ellipse(cx, cy - 50 * sc * w, rr, 16 * sc * w, col)
        if rim:
            s.ellipse(cx, cy - 52 * sc * w, rr * 0.96, 13 * sc * w, "none", stroke=rim, stroke_width=3 * sc, opacity=0.6)


def finish(s, floor_dark=1950, vignette=0.55):
    """The bottom of every scene darkens into the dialogue box; edges vignette; grain dithers."""
    s.rect(0, floor_dark - 300, s.w, s.h - floor_dark + 300, s.vlin(floor_dark - 300, s.h, [(0, "#06030a", 0), (0.45, "#06030a", 0.55), (1, "#06030a", 0.96)]))
    s.vignette(vignette)
    s.grain(0.08)


# ---- the places -------------------------------------------------------------------------

def teashop(dawn=False):
    """Kasimedu tea shop: the stall's bulbs, the kettle on the boil, a board under its own light."""
    s = Svg(SW, SH, seed=11)
    W, H = SW, SH
    horizon = 1330
    floor = 1720
    if dawn:
        sky = [(0, "#2a3a7a"), (0.35, "#5a6aa8"), (0.62, "#e89a8a"), (0.82, "#ffc488"), (1, "#ffe2a8")]
    else:
        sky = [(0, "#060a20"), (0.3, "#0f1a46"), (0.55, "#26386e"), (0.75, "#58568e"), (0.88, "#b0708a"), (1, "#f0a888")]
    s.rect(0, 0, W, horizon + 10, s.vlin(0, horizon, sky))
    s.open(transform="translate(0,-110)")
    if not dawn:
        s.stars(110, 30, 900, seed=4)
        # a thin moon, setting
        m = s.uid("m")
        s.defs.append(f'<mask id="{m}"><rect width="{W}" height="{H}" fill="black"/><circle cx="230" cy="420" r="50" fill="white"/><circle cx="252" cy="404" r="46" fill="black"/></mask>')
        s.glow(222, 424, 150, "#cfdcff", 0.35)
        s.circle(230, 420, 50, "#f6f0dc", mask=f"url(#{m})")
    s.glow(760, horizon, 820, "#ffb08a" if not dawn else "#fff0b8", 0.55, sy=0.42)
    if dawn:
        s.glow(760, horizon - 40, 140, "#fff6d0", 0.95)
        s.circle(760, horizon - 30, 70, "#fff6dc")
    # long low clouds lit from below
    for cx, cy, rx, ry in ((300, 980, 420, 26), (900, 1060, 380, 22), (620, 1150, 520, 18), (140, 1210, 300, 14)):
        s.ellipse(cx, cy, rx, ry, s.vlin(cy - ry, cy + ry, [(0, "#3a3a6e" if not dawn else "#8a7ab0"), (1, "#e09a96" if not dawn else "#ffd0a0")]), opacity=0.7)
    # the sea and the far harbour
    s.rect(0, horizon, W, 180, s.vlin(horizon, horizon + 180, [(0, "#3a406e" if not dawn else "#8a90c0"), (1, "#141a38" if not dawn else "#3a4a7a")]))
    s.rect(0, horizon - 1, W, 3, "#ffcf9a", opacity=0.6)
    for k in range(14):
        y = horizon + 12 + k * 12
        w = 60 + k * 26
        s.ellipse(760, y, w, 2.2, "#ffc89a", opacity=0.5 * (1 - k / 14))
    far = "#1c2148" if not dawn else "#4a4a7a"
    crane(s, 120, horizon + 4, 300, far)
    crane(s, 420, horizon + 4, 240, far)
    lighthouse(s, 1080, horizon + 6, 260, far, "#3a2a4a" if not dawn else "#c86a6a", beam_to=-1)
    for x, y, sc in ((560, horizon + 40, 0.55), (690, horizon + 70, 0.75), (930, horizon + 56, 0.62)):
        boat(s, x, y, sc, "#0e1028" if not dawn else "#2a2a4a", light="#ffd68a" if not dawn else None)
    # the fish market's roofs behind the street
    sheds(s, -40, W + 40, horizon + 190, 150, "#120f26" if not dawn else "#3a3050", seed=5, lit=0.45 if not dawn else 0.1)
    s.rect(0, horizon + 186, W, floor - horizon - 180, s.vlin(horizon + 186, floor, [(0, "#100c1e"), (1, "#1a1424")]))
    # poles and wires across the sky
    pole(s, 1150, 860, floor + 20)
    pole(s, 40, 820, floor)
    wires(s, [((40, 860), (1150, 900), 120), ((40, 880), (1150, 920), 150), ((-40, 700), (1150, 880), 60)])

    # the wet street: pools of bulb light, the sky in the puddles
    s.rect(0, floor, W, H - floor + 200, s.vlin(floor, floor + 700, [(0, "#2e2436" if not dawn else "#6a5060"), (1, "#0c0810")]))
    s.ellipse(360, floor + 40, 520, 120, "#ffc870", opacity=0.28, filter=s.blur(30))
    s.ellipse(900, floor + 30, 360, 90, "#fff0c0", opacity=0.24, filter=s.blur(26))
    for x in (360, 900):
        s.ellipse(x, floor + 220, 40, 190, "#ffd98a", opacity=0.2, filter=s.blur(16))
    for cx, cy, rx in ((240, floor + 170, 170), (720, floor + 300, 240), (1060, floor + 150, 130)):
        s.ellipse(cx, cy, rx, rx * 0.11, "#6a6aa8" if not dawn else "#ffc890", opacity=0.4)

    # ---- the stall ----------------------------------------------------------------------
    wall = s.vlin(960, 1650, [(0, "#2f5e9e"), (1, "#1c3a68")])
    s.rect(50, 950, 600, 700, wall)
    s.rect(50, 950, 600, 700, s.rad([(0, "#ffcf7a", 0.45), (1, "#ffcf7a", 0)], cx=0.55, cy=0.15, r=0.7))
    # the painted sign
    s.rect(60, 690, 580, 150, "#2a1a10", rx=8)
    s.rect(70, 700, 560, 130, s.vlin(700, 830, [(0, "#ffd84a"), (1, "#f2b42a")]), rx=6)
    s.rect(82, 712, 536, 106, "none", stroke="#c8202a", stroke_width=6, rx=4)
    # a cup with steam, then 'lettering' in the sign-painter's strokes
    s.path("M118,770 h66 v18 q0,26 -33,26 q-33,0 -33,-26 Z", "#c8202a")
    s.curve("M184,778 q20,2 14,18 q-4,10 -14,8", "#c8202a", 7)
    for dx in (0, 22, 44):
        s.curve(f"M{132 + dx},752 q-10,-14 0,-26", "#c8202a", 5)
    # a painted tea glass, a striker and the sign-painter's flourishes
    s.poly([(262, 722), (318, 722), (310, 806), (270, 806)], "#fff6e6")
    s.poly([(266, 748), (314, 748), (310, 804), (270, 804)], "#b8742e")
    s.rect(266, 744, 48, 8, "#f6dcaa")
    s.circle(560, 765, 38, "#fff6e6")
    s.circle(560, 765, 38, "none", stroke="#1a3a8a", stroke_width=6)
    s.path("M560,737 l8,20 l20,8 l-20,8 l-8,20 l-8,-20 l-20,-8 l20,-8 Z", "#c8202a")
    for k, y in enumerate((742, 788)):
        s.curve(f"M350,{y} q40,-26 80,0 t80,0", "#1a3a8a" if k == 0 else "#c8202a", 9)
    s.circle(345, 765, 7, "#c8202a")
    s.circle(515, 765, 7, "#1a3a8a")
    for x in (90, 610):
        s.rect(x - 5, 830, 10, 130, "#2a1a10")
    # shelves of jars and tins
    s.rect(70, 1080, 560, 14, "#5a3416")
    s.rect(70, 1230, 560, 14, "#5a3416")
    for k, (col, lid) in enumerate((("#e8902a", "#d8322a"), ("#f2c84a", "#2f86e0"), ("#d8452a", "#3fae62"), ("#f4e0b0", "#d8322a"), ("#e8902a", "#ffcf3a"))):
        jar(s, 96 + k * 108, 1000, 74, 80, col, lid)
    for k in range(7):
        col = ["#c8202a", "#2f86e0", "#3fae62", "#ffcf3a"][k % 4]
        s.rect(92 + k * 76, 1160, 60, 70, col, rx=6)
        s.rect(92 + k * 76, 1172, 60, 22, "#fff", opacity=0.6)
    # the counter, a glass box of snacks, glasses and the kettle
    s.rect(30, 1420, 640, 40, s.vlin(1420, 1460, [(0, "#b07a44"), (1, "#7a4a22")]))
    s.rect(44, 1460, 612, 230, s.vlin(1460, 1690, [(0, "#6a3a1a"), (1, "#3a1e0c")]))
    for k in range(5):
        s.rect(44, 1500 + k * 40, 612, 3, "#2a1206", opacity=0.6)
    s.rect(44, 1470, 612, 30, "#c8202a", opacity=0.85)
    s.rect(44, 1470, 612, 8, "#fff", opacity=0.2)
    s.rect(360, 1290, 260, 130, "#cfe6ff", opacity=0.22, rx=8)
    s.rect(360, 1290, 260, 130, "none", stroke="#e8f4ff", stroke_width=3, opacity=0.6, rx=8)
    for k in range(4):
        s.path(f"M{385 + k * 58},1400 l24,-44 l24,44 Z", "#e09a3a")
        s.path(f"M{385 + k * 58},1400 l24,-44 l6,11 l-14,33 Z", "#fff", opacity=0.25)
    for k in range(3):
        s.ellipse(410 + k * 80, 1336, 30, 18, "#c8782e")
    s.rect(368, 1300, 10, 110, "#fff", opacity=0.35)
    kettle(s, 190, 1330, 82)
    for k in range(5):
        tea_glass(s, 112 + k * 46 + (300 if k > 2 else 0), 1420, 46)
    for x, n, seed in ((120, 6, 1), (176, 5, 2), (560, 6, 3), (612, 4, 4)):
        sachets(s, x, 972, n, seed)
    # a hand of bananas
    for k in range(5):
        s.path(f"M{462 + k * 12},970 q-30,40 -6,92 q10,4 12,-4 q-14,-46 8,-88 Z", "#f2c42a")
    s.rect(484, 952, 12, 22, "#5a3a10")
    awning(s, 20, 700, 850, 960)
    s.bulb(360, 1012, 960, glow=420)
    s.cone(360, 1020, 60, 760, 700, "#ffd98a", 0.22)

    # ---- the board under its own light -------------------------------------------------
    s.line(900, 900, 900, 1120, "#140c10", 3)
    s.cone(900, 1140, 50, 640, 600, "#fff0c0", 0.26)
    board_persp(s, 900, 1400, 400, 500, 170, floor=floor + 10)
    s.bulb(900, 1140, 1100, r=14, glow=380)
    # powder in the light
    rng = np.random.default_rng(9)
    for _ in range(40):
        px, py = rng.normal(900, 90), rng.uniform(1260, 1420)
        s.circle(px, py, rng.uniform(1.5, 4), "#fffaf0", opacity=rng.uniform(0.2, 0.7))
    s.ellipse(900, 1440, 160, 40, "#fffaf0", opacity=0.18, filter=s.blur(16))
    stool(s, 640, floor + 40, "#d8322a")
    stool(s, 1150, floor + 30, "#2f6ad8")
    crates(s, 1060, floor - 20, 2)
    # nearer things on the street, in silhouette
    bicycle(s, 190, floor + 330, 1.25, "#07050c", rim="#ffcf8a")

    s.close()
    finish(s)
    return s


@scene("scene_teashop")
def scene_teashop():
    return teashop()


@scene("scene_sunrise")
def scene_sunrise():
    return teashop(dawn=True)


def hanging_lamp(s, x, y, wire_top, color="#ffe2a0", cone_h=640, cone_w=700, opacity=0.3):
    """An enamel shade on a wire, pouring a cone of light."""
    s.line(x, wire_top, x, y - 40, "#0a0a12", 4)
    s.cone(x, y + 6, 120, cone_w, cone_h, color, opacity)
    s.glow(x, y + 10, 260, color, 0.5)
    s.path(f"M{x - 70},{y + 8} Q{x},{y - 70} {x + 70},{y + 8} Z", "#1f5a4a")
    s.path(f"M{x - 70},{y + 8} Q{x},{y - 70} {x + 70},{y + 8} Z", s.lin([(0, "#000", 0.4), (0.5, "#fff", 0.15), (1, "#000", 0.5)], 0, 0, 1, 0))
    s.ellipse(x, y + 8, 70, 12, "#fff6d8")
    s.circle(x, y + 12, 16, "#ffffff")


def net(s, x0, y0, x1, y1, sag, col="#2a8a7a", rows=9, opacity=0.8):
    """A fishing net draped from a beam: hanging folds with a mesh."""
    w = x1 - x0
    for k in range(rows + 1):
        u = k / rows
        x = x0 + w * u
        drop = (y1 - y0) * (0.6 + 0.4 * math.sin(u * math.pi))
        s.curve(f"M{x},{y0} Q{x + 18 * math.sin(k)},{y0 + drop * 0.6} {x + 6},{y0 + drop}", col, 3, opacity=opacity)
    for j in range(1, 8):
        v = j / 8
        pts = []
        for k in range(rows + 1):
            u = k / rows
            drop = (y1 - y0) * (0.6 + 0.4 * math.sin(u * math.pi))
            pts.append((x0 + w * u + 6 * v, y0 + drop * v + sag * math.sin(u * math.pi) * v))
        s.curve(smooth(pts), col, 2, opacity=opacity * 0.8)
    for k in range(rows + 1):
        u = k / rows
        drop = (y1 - y0) * (0.6 + 0.4 * math.sin(u * math.pi))
        s.circle(x0 + w * u + 6, y0 + drop, 6, "#e8a43a")


def lantern(s, x, y, glow=200):
    s.line(x, y - 70, x, y - 40, "#0a0a12", 3)
    s.glow(x, y, glow, "#ffb85a", 0.6)
    s.path(f"M{x - 26},{y - 40} L{x + 26},{y - 40} L{x + 20},{y - 30} L{x - 20},{y - 30} Z", "#3a2a20")
    s.ellipse(x, y, 22, 32, "#ffe2a0", opacity=0.9)
    s.ellipse(x, y + 2, 8, 14, "#ffffff")
    s.rect(x - 24, y + 28, 48, 12, "#3a2a20", rx=4)
    for dx in (-22, 22):
        s.line(x + dx, y - 32, x + dx, y + 30, "#3a2a20", 3)


@scene("scene_harbour")
def scene_harbour():
    """Kasimedu harbour shed at night: one lamp over the board, nets and crates, boats under the moon."""
    s = Svg(SW, SH, seed=21)
    W, H = SW, SH
    horizon, floor = 1240, 1600
    s.rect(0, 0, W, horizon + 10, s.vlin(0, horizon, [(0, "#04081a"), (0.5, "#0c1838"), (1, "#24305e")]))
    s.stars(90, 20, 700, seed=8)
    s.glow(920, 300, 380, "#9ab4ff", 0.35)
    s.circle(920, 300, 70, "#f4f2e6")
    s.circle(900, 285, 16, "#d8d6cc", opacity=0.6)
    s.circle(945, 320, 10, "#d8d6cc", opacity=0.5)
    s.rect(0, horizon, W, floor - horizon, s.vlin(horizon, floor, [(0, "#1c2650"), (1, "#0a0e24")]))
    for k in range(22):
        y = horizon + 8 + k * 14
        s.ellipse(920, y, 30 + k * 10, 2.5, "#dfe6ff", opacity=0.55 * (1 - k / 22))
    # moored boats, their masts against the sky
    for x, y, sc, col, sail in ((240, horizon + 120, 1.0, "#123a2a", None), (560, horizon + 90, 0.8, "#4a1414", None),
                                (860, horizon + 150, 1.15, "#0e2a4a", None), (1110, horizon + 80, 0.7, "#2a2a12", None)):
        boat(s, x, y, sc, col, light="#ffd68a")
        s.path(f"M{x - 80 * sc},{y - 14 * sc} L{x + 86 * sc},{y - 22 * sc} L{x + 84 * sc},{y - 14 * sc} L{x - 78 * sc},{y - 6 * sc} Z", "#e8453a", opacity=0.7)
    # the shed: a corrugated roof on steel posts, open to the sea
    s.open(transform="translate(0,-60)")
    roof = s.vlin(560, 820, [(0, "#3a4252"), (1, "#1a1e28")])
    s.poly([(-20, 560), (W + 20, 700), (W + 20, 830), (-20, 760)], roof)
    for k in range(26):
        x = -20 + k * 50
        s.line(x, 560 + k * 5.6, x, 760 + k * 2.7, "#0a0c12", 3, opacity=0.6)
    s.poly([(-20, 760), (W + 20, 830), (W + 20, 850), (-20, 782)], "#0a0c12")
    for x in (60, 1140):
        s.rect(x - 16, 770, 32, floor + 60 - 770, s.lin([(0, "#2a3040"), (0.5, "#4a5468"), (1, "#1a1e28")], 0, 0, 1, 0))
    s.line(-20, 900, W + 20, 960, "#14161e", 14)
    net(s, 90, 905, 470, 1240, 60, "#2a9a8a")
    lantern(s, 1000, 1080)
    s.close()
    # the floor: wet concrete, lamp light pooling
    s.rect(0, floor, W, H - floor, s.vlin(floor, floor + 800, [(0, "#2a2c38"), (1, "#0a0a10")]))
    s.ellipse(600, floor + 80, 560, 150, "#ffe2a0", opacity=0.25, filter=s.blur(30))
    crates(s, 860, floor + 40, 3, "#1f6fd0")
    crates(s, 1010, floor + 40, 2, "#d8322a")
    s.rect(70, floor - 140, 220, 160, "#e8eef4", rx=10)
    s.rect(70, floor - 140, 220, 40, "#2f86e0", rx=10)
    s.rect(90, floor - 90, 180, 8, "#000", opacity=0.15)
    for k in range(3):
        s.ellipse(110 + k * 20, floor - 150, 60, 18, "#d8a43a" if k % 2 else "#c8902a", opacity=0.9)
    # the lamp and the board under it
    hanging_lamp(s, 600, 930, 560, cone_h=560, cone_w=760, opacity=0.34)
    board_persp(s, 600, 1330, 420, 520, 170, floor=floor + 70)
    stool(s, 330, floor + 90, "#2f6ad8")
    stool(s, 880, floor + 100, "#3fae62")
    rng = np.random.default_rng(3)
    for _ in range(14):
        a = rng.uniform(0, math.tau)
        rr = rng.uniform(40, 160)
        s.circle(600 + rr * math.cos(a), 960 + rr * 0.6 * math.sin(a), 2.5, "#fff6d8", opacity=0.8)
    for x in (600,):
        s.ellipse(x, floor + 260, 50, 220, "#ffe2a0", opacity=0.14, filter=s.blur(18))
    s.curve(smooth([(150, floor + 300), (260, floor + 260), (380, floor + 320), (260, floor + 360), (170, floor + 330)], closed=True), "#c8a060", 10, opacity=0.6)
    finish(s)
    return s


@scene("scene_lane")
def scene_lane():
    """A North Chennai lane at dusk: painted houses closing in, washing on the lines, a kolam at a door."""
    s = Svg(SW, SH, seed=31)
    W, H = SW, SH
    vx, vy, f, cam = 600.0, 1180.0, 900.0, 1.6

    def P(X, Y, Z):
        return (vx + X * f / Z, vy - (Y - cam) * f / Z)

    s.rect(0, 0, W, H, s.vlin(0, vy + 40, [(0, "#2a2058"), (0.35, "#7a3a6a"), (0.7, "#f07a4a"), (1, "#ffc070")]))
    s.glow(600, vy - 60, 520, "#ffd08a", 0.6, sy=0.6)
    for cx, cy, rx in ((280, 520, 380), (860, 640, 300), (520, 800, 420)):
        s.ellipse(cx, cy, rx, 20, s.vlin(cy - 20, cy + 20, [(0, "#5a2a5a"), (1, "#ff9a6a")]), opacity=0.6)
    # the road, darkening toward us
    near, far = 0.55, 60.0
    road = [P(-3, 0, far), P(3, 0, far), P(3, 0, near), P(-3, 0, near)]
    s.poly(road, s.vlin(vy, H, [(0, "#8a6a6a"), (0.25, "#4a3640"), (1, "#140c12")]))
    # a drain along each side and the edge of the step
    rng = np.random.default_rng(4)
    palette = ["#e86a8a", "#3ab0a8", "#f2c84a", "#8ac24a", "#5a8ae0", "#f08a3a", "#c87ad8", "#e8e0c8"]

    def wall(side, z0, z1, h, col, seed):
        r = np.random.default_rng(seed)
        X = -3 if side < 0 else 3
        quad = [P(X, 0, z0), P(X, h, z0), P(X, h, z1), P(X, 0, z1)]
        shade = 0.25 if side < 0 else 0.42
        s.poly(quad, col)
        s.poly(quad, "#1a0a20", opacity=shade)
        # weathering: a damp plinth and streaks under the sills
        plinth = [P(X, 0, z0), P(X, 0.7, z0), P(X, 0.7, z1), P(X, 0, z1)]
        s.poly(plinth, "#1a0a14", opacity=0.35)
        # floors: windows, a balcony rail, a tube light on one
        for fl, y0 in enumerate((0.9, 3.6, 6.3)):
            if y0 + 2 > h:
                break
            n = max(1, int((z1 - z0) / 2.4))
            for k in range(n):
                za = z0 + (k + 0.3) * (z1 - z0) / n
                zb = za + (z1 - z0) / n * 0.4
                frame = [P(X, y0 + 0.2, za - 0.12), P(X, y0 + 1.9, za - 0.12), P(X, y0 + 1.9, zb + 0.12), P(X, y0 + 0.2, zb + 0.12)]
                s.poly(frame, "#fff6e6", opacity=0.55)
                win = [P(X, y0 + 0.3, za), P(X, y0 + 1.8, za), P(X, y0 + 1.8, zb), P(X, y0 + 0.3, zb)]
                lit = r.random() < 0.45
                s.poly(win, "#ffc864" if lit else "#24182a", opacity=0.92)
                mid = (za + zb) / 2
                a_, b_ = P(X, y0 + 0.3, mid), P(X, y0 + 1.8, mid)
                s.line(a_[0], a_[1], b_[0], b_[1], "#3a2a2a", max(1, 5 / mid))
                if not lit and r.random() < 0.6:
                    sh = "#2f8a5a" if r.random() < 0.5 else "#2a6aa8"
                    for zz0, zz1 in ((za - 0.45, za - 0.1), (zb + 0.1, zb + 0.45)):
                        s.poly([P(X, y0 + 0.3, zz0), P(X, y0 + 1.8, zz0), P(X, y0 + 1.8, zz1), P(X, y0 + 0.3, zz1)], sh, opacity=0.9)
                if fl == 0 and r.random() < 0.4:
                    # a door with its step
                    door = [P(X, 0, za), P(X, 2.1, za), P(X, 2.1, zb), P(X, 0, zb)]
                    s.poly(door, "#3a1e14")
            if fl > 0:
                rail = [P(X, y0 - 0.1, z0), P(X, y0 + 0.9, z0), P(X, y0 + 0.9, z1), P(X, y0 - 0.1, z1)]
                s.poly(rail, "none", stroke="#1a1018", stroke_width=max(1.5, 8 / ((z0 + z1) / 2) * 3))
                for k in range(int((z1 - z0) * 3)):
                    z = z0 + k / 3
                    a, b = P(X, y0 - 0.1, z), P(X, y0 + 0.9, z)
                    s.line(a[0], a[1], b[0], b[1], "#1a1018", max(1, 6 / z))
        # the roofline parapet
        top = [P(X, h, z0), P(X, h + 0.35, z0), P(X, h + 0.35, z1), P(X, h, z1)]
        s.poly(top, "#fff", opacity=0.25)

    for side in (-1, 1):
        z = near
        k = 0
        while z < far:
            length = rng.uniform(4, 9)
            h = rng.uniform(5.5, 9.5)
            wall(side, z, min(far, z + length), h, palette[(k * 3 + (2 if side > 0 else 0)) % len(palette)], k * 7 + side + 2)
            z += length
            k += 1
    # washing lines across the lane
    cloth = ["#e8453a", "#ffcf3a", "#2f86e0", "#f2f2f2", "#3fae62", "#e86ab0"]
    for zl, yl in ((6, 5.2), (11, 6.0), (18, 5.4)):
        a, b = P(-3, yl, zl), P(3, yl, zl)
        sag = 120 / zl * 3
        s.curve(f"M{a[0]},{a[1]} Q{(a[0] + b[0]) / 2},{a[1] + sag} {b[0]},{b[1]}", "#1a1018", max(1.5, 10 / zl))
        n = 9
        for i in range(1, n):
            u = i / n
            x = a[0] + (b[0] - a[0]) * u
            y = a[1] + (b[1] - a[1]) * u + sag * 2 * u * (1 - u) * 2 * 0.5
            w = 160 / zl * rng.uniform(0.7, 1.2)
            hh = 260 / zl * rng.uniform(0.7, 1.3)
            s.rect(x - w / 2, y, w, hh, cloth[(i + zl) % len(cloth)], rx=2)
            s.rect(x - w / 2, y, w, hh * 0.2, "#fff", opacity=0.25)
    # power lines
    for zl, yl in ((4, 7.2), (9, 7.6), (16, 7.8), (26, 8.2)):
        a, b = P(-3.2, yl, zl), P(3.2, yl - 0.4, zl + 3)
        s.curve(f"M{a[0]},{a[1]} Q{(a[0] + b[0]) / 2},{(a[1] + b[1]) / 2 + 60 / zl * 4} {b[0]},{b[1]}", "#120a14", max(1.5, 8 / zl))
    # a tube light on the right wall, the kolam at a doorstep, the board on the step
    a, b = P(3, 3.0, 5.0), P(3, 3.0, 6.4)
    s.line(a[0], a[1], b[0], b[1], "#f4fbff", 12)
    s.glow((a[0] + b[0]) / 2, (a[1] + b[1]) / 2, 260, "#cfe8ff", 0.55)
    KX, KZ = -1.3, 6.2
    kc = P(KX, 0, KZ)
    for ring_r, n in ((0.5, 12), (1.05, 24)):
        for i in range(n):
            ang = i / n * math.tau
            p = P(KX + ring_r * math.cos(ang), 0, KZ + ring_r * math.sin(ang))
            s.circle(p[0], p[1], 4, "#fff8ec", opacity=0.85)
    # eight lotus petals lying on the road, each an ellipse in the ground's own plane
    for i in range(8):
        ang = i / 8 * math.tau
        cxp, czp = KX + 0.72 * math.cos(ang), KZ + 0.72 * math.sin(ang)
        pts = []
        for k in range(16):
            u = k / 16 * math.tau
            lx, lz = 0.42 * math.cos(u), 0.17 * math.sin(u)
            pts.append(P(cxp + lx * math.cos(ang) - lz * math.sin(ang), 0, czp + (lx * math.sin(ang) + lz * math.cos(ang))))
        s.path(smooth(pts, closed=True), ["#e8453a", "#ffcf3a", "#3fae62", "#ff7ab0"][i % 4], opacity=0.55)
        s.curve(smooth(pts, closed=True), "#fff8ec", 3, opacity=0.85)
    s.circle(kc[0], kc[1], 10, "#e8453a")
    s.glow(P(-3, 2.2, 8)[0] + 40, P(-3, 2.2, 8)[1], 300, "#ffcf7a", 0.35)
    board_persp(s, 780, 1290, 300, 380, 130, floor=1560)
    stool(s, 980, 1570, "#e8453a", h=100, w=96)
    # the sun just gone: warm light down the far end
    s.glow(600, vy, 260, "#fff0c0", 0.5, sy=0.5)
    finish(s)
    return s


class Cam:
    """A pinhole camera: world metres (X right, Y up, Z ahead) to scene pixels."""

    def __init__(self, vx, vy, f, height):
        self.vx, self.vy, self.f, self.h = vx, vy, f, height

    def __call__(self, X, Y, Z):
        return (self.vx + X * self.f / Z, self.vy - (Y - self.h) * self.f / Z)

    def quad(self, pts):
        return [self(*p) for p in pts]


def table_board(s, cam, X, Z, size=0.95, top=0.8, frame="#4a2210", chairs=("#d8322a", "#2f6ad8"), lit=True):
    """A carrom table in the room: legs, the board's edge and face, a chair at two sides."""
    h = size / 2
    for dx, dz in ((-h + 0.06, -h + 0.06), (h - 0.06, -h + 0.06), (h - 0.06, h - 0.06), (-h + 0.06, h - 0.06)):
        a, b = cam(X + dx, top, Z + dz), cam(X + dx, 0, Z + dz)
        s.line(a[0], a[1], b[0], b[1], "#2a140a", max(2, 60 / Z))
    sh = [cam(X - h * 1.2, 0, Z - h * 1.2), cam(X + h * 1.2, 0, Z - h * 1.2), cam(X + h * 1.2, 0, Z + h * 1.2), cam(X - h * 1.2, 0, Z + h * 1.2)]
    s.poly(sh, "#000", opacity=0.3, filter=s.blur(max(2, 30 / Z)))
    if lit:
        c = cam(X, 0, Z)
        s.ellipse(c[0], c[1], 900 / Z, 200 / Z, "#fff4d0", opacity=0.18, filter=s.blur(max(3, 40 / Z)))
    edge = [cam(X - h, top, Z - h), cam(X + h, top, Z - h), cam(X + h, top - 0.05, Z - h), cam(X - h, top - 0.05, Z - h)]
    near = [cam(X - h, top, Z - h), cam(X + h, top, Z - h), cam(X + h, top - 0.06, Z - h), cam(X - h, top - 0.06, Z - h)]
    s.poly(near, "#2a1206")
    face = [cam(X - h, top, Z + h), cam(X + h, top, Z + h), cam(X + h, top, Z - h), cam(X - h, top, Z - h)]
    board_face(s, face, frame, coins=Z < 14, sheen=True, lw=max(0.8, 18 / Z))
    for k, (cx_, cz_) in enumerate(((X - h - 0.35, Z), (X + h + 0.35, Z))):
        col = chairs[k % len(chairs)]
        seat = [cam(cx_ - 0.22, 0.45, cz_ + 0.22), cam(cx_ + 0.22, 0.45, cz_ + 0.22), cam(cx_ + 0.22, 0.45, cz_ - 0.22), cam(cx_ - 0.22, 0.45, cz_ - 0.22)]
        back_x = cx_ - 0.22 if k == 0 else cx_ + 0.22
        back = [cam(back_x, 0.45, cz_ + 0.22), cam(back_x, 0.95, cz_ + 0.22), cam(back_x, 0.95, cz_ - 0.22), cam(back_x, 0.45, cz_ - 0.22)]
        for dx, dz in ((-0.2, -0.2), (0.2, -0.2), (0.2, 0.2), (-0.2, 0.2)):
            a, b = cam(cx_ + dx, 0.45, cz_ + dz), cam(cx_ + dx, 0, cz_ + dz)
            s.line(a[0], a[1], b[0], b[1], col, max(1.5, 30 / Z))
        s.poly(back, col)
        s.poly(back, "#000", opacity=0.25)
        s.poly(seat, col)


def tube(s, a, b, width, glow=True):
    s.line(a[0], a[1], b[0], b[1], "#f6fbff", width)
    if glow:
        cx, cy = (a[0] + b[0]) / 2, (a[1] + b[1]) / 2
        s.glow(cx, cy, abs(b[0] - a[0]) * 0.9 + 60, "#dff0ff", 0.35, sy=0.6)


def fan(s, cam, X, Y, Z):
    c = cam(X, Y, Z)
    top = cam(X, Y + 0.6, Z)
    s.line(top[0], top[1], c[0], c[1], "#2a2a30", max(2, 30 / Z))
    r = 1.1 * cam.f / Z
    for k in range(3):
        a = k / 3 * math.tau + 0.4
        s.ellipse(c[0] + math.cos(a) * r * 0.5, c[1] + math.sin(a) * r * 0.08, r * 0.5, r * 0.06, "#3a3a44",
                  transform=f"rotate({fmt(math.degrees(math.atan2(math.sin(a) * 0.16, math.cos(a))))} {fmt(c[0] + math.cos(a) * r * 0.5)} {fmt(c[1] + math.sin(a) * r * 0.08)})")
    s.ellipse(c[0], c[1], r * 0.12, r * 0.06, "#4a4a54")


def bunting(s, a, b, sag, n, cols=("#e8453a", "#ffcf3a", "#3fae62", "#2f86e0", "#e86ab0", "#ff8a2a"), size=1.0, opacity=1.0):
    s.curve(f"M{a[0]},{a[1]} Q{(a[0] + b[0]) / 2},{(a[1] + b[1]) / 2 + sag * 2} {b[0]},{b[1]}", "#2a1a12", max(1.2, 3 * size), opacity=opacity)
    for i in range(1, n):
        u0, u1 = (i - 0.4) / n, (i + 0.4) / n

        def at(u):
            x = (1 - u) ** 2 * a[0] + 2 * u * (1 - u) * (a[0] + b[0]) / 2 + u * u * b[0]
            y = (1 - u) ** 2 * a[1] + 2 * u * (1 - u) * ((a[1] + b[1]) / 2 + sag * 2) + u * u * b[1]
            return x, y
        p0, p1 = at(u0), at(u1)
        mid = ((p0[0] + p1[0]) / 2, (p0[1] + p1[1]) / 2 + abs(p1[0] - p0[0]) * 1.1)
        s.poly([p0, p1, mid], cols[i % len(cols)], opacity=opacity)


@scene("scene_hall")
def scene_hall():
    """A Chennai community hall on tournament night: tube lights, fans, rows of boards, a banner."""
    s = Svg(SW, SH, seed=41)
    W, H = SW, SH
    cam = Cam(600, 880, 900, 2.7)
    Zb, Xw, Yc = 13.0, 5.0, 4.6
    # back wall, side walls, ceiling and floor as one room
    s.rect(0, 0, W, H, "#1a2a24")
    ceil = cam.quad([(-Xw, Yc, 1.0), (Xw, Yc, 1.0), (Xw, Yc, Zb), (-Xw, Yc, Zb)])
    s.poly(ceil, s.vlin(0, cam(0, Yc, Zb)[1], [(0, "#3a4a44"), (1, "#7a8a7e")]))
    for side in (-1, 1):
        wall = cam.quad([(side * Xw, 0, 1.0), (side * Xw, Yc, 1.0), (side * Xw, Yc, Zb), (side * Xw, 0, Zb)])
        s.poly(wall, s.lin([(0, "#6a9a82"), (1, "#a8c8b0")], 0 if side < 0 else 1, 0, 1 if side < 0 else 0, 0))
        dado = cam.quad([(side * Xw, 0, 1.0), (side * Xw, 1.3, 1.0), (side * Xw, 1.3, Zb), (side * Xw, 0, Zb)])
        s.poly(dado, "#2e5a46")
        # tall windows onto the evening
        for z in (2.5, 5.5, 8.5):
            win = cam.quad([(side * Xw, 1.8, z), (side * Xw, 4.2, z), (side * Xw, 4.2, z + 1.6), (side * Xw, 1.8, z + 1.6)])
            s.poly(win, s.vlin(min(p[1] for p in win), max(p[1] for p in win), [(0, "#1c2a6a"), (1, "#e08a6a")]))
            s.poly(win, "none", stroke="#e8efe6", stroke_width=max(2, 40 / z))
            m0, m1 = cam(side * Xw, 3.0, z), cam(side * Xw, 3.0, z + 1.6)
            s.line(m0[0], m0[1], m1[0], m1[1], "#e8efe6", max(1.5, 24 / z))
            c0, c1 = cam(side * Xw, 1.8, z + 0.8), cam(side * Xw, 4.2, z + 0.8)
            s.line(c0[0], c0[1], c1[0], c1[1], "#e8efe6", max(1.5, 24 / z))
    back = cam.quad([(-Xw, 0, Zb), (Xw, 0, Zb), (Xw, Yc, Zb), (-Xw, Yc, Zb)])
    s.poly(back, "#b4d0b8")
    bd = cam.quad([(-Xw, 0, Zb), (Xw, 0, Zb), (Xw, 1.3, Zb), (-Xw, 1.3, Zb)])
    s.poly(bd, "#2e5a46")
    # the banner: maroon cloth, a gold border, the carrom rosette
    bn = cam.quad([(-3.2, 2.2, Zb - 0.05), (3.2, 2.2, Zb - 0.05), (3.2, 3.9, Zb - 0.05), (-3.2, 3.9, Zb - 0.05)])
    s.poly(bn, s.vlin(bn[2][1], bn[0][1], [(0, "#a81a2a"), (1, "#6a0c18")]))
    s.poly(bn, "none", stroke="#e8b84a", stroke_width=6)
    c = cam(0, 3.05, Zb - 0.06)
    s.circle(c[0], c[1], 40, "#f6dcaa")
    s.circle(c[0], c[1], 40, "none", stroke="#e8b84a", stroke_width=5)
    s.path(f"M{c[0]},{c[1] - 30} l7,22 l23,8 l-23,8 l-7,22 l-7,-22 l-23,-8 l23,-8 Z", "#c8102e")
    for side in (-1, 1):
        for k in range(3):
            x0 = c[0] + side * (70 + k * 40)
            s.rect(min(x0, x0 + side * 26), c[1] - 14, 26, 28, "#e8b84a", rx=13, opacity=0.9 - k * 0.2)
    # the floor: red oxide, polished
    fl = cam.quad([(-Xw, 0, 1.0), (Xw, 0, 1.0), (Xw, 0, Zb), (-Xw, 0, Zb)])
    s.poly(fl, s.vlin(cam(0, 0, Zb)[1], H, [(0, "#a85a3a"), (0.3, "#7a3420"), (1, "#2a0e08")]))
    for z in np.arange(2.0, Zb, 1.0):
        a, b = cam(-Xw, 0, z), cam(Xw, 0, z)
        s.line(a[0], a[1], b[0], b[1], "#000", 1.2, opacity=0.18)
    # tube lights in rows on the ceiling, fans between
    for z in (2.4, 5.0, 8.0, 11.5):
        for x in (-2.4, 0.0, 2.4):
            tube(s, cam(x - 0.6, Yc - 0.05, z), cam(x + 0.6, Yc - 0.05, z), max(3, 70 / z))
    for z in (6.5, 10.0):
        for x in (-2.0, 2.0):
            fan(s, cam, x, Yc - 0.6, z)
    bunting(s, cam(-Xw, 4.0, 4.2), cam(Xw, 4.0, 4.2), 50, 14)
    bunting(s, cam(-Xw, 4.1, 9), cam(Xw, 4.1, 9), 24, 18, size=0.6)
    # reflections of the tubes on the floor
    for z in (2.4, 5.0, 8.0):
        for x in (-2.4, 0.0, 2.4):
            p = cam(x, 0, z + 1.2)
            s.ellipse(p[0], p[1], 90 / z * 3, 14 / z * 3, "#fff", opacity=0.12, filter=s.blur(4))
    # a trophy table up front
    tt = cam.quad([(-1.4, 0.85, 12.4), (1.4, 0.85, 12.4), (1.4, 0.85, 11.6), (-1.4, 0.85, 11.6)])
    front = cam.quad([(-1.4, 0.85, 11.6), (1.4, 0.85, 11.6), (1.4, 0.0, 11.6), (-1.4, 0.0, 11.6)])
    s.poly(front, s.vlin(front[0][1], front[2][1], [(0, "#1f6a3a"), (1, "#0e3a1e")]))
    s.poly(tt, "#2f8a4a")
    for k, (x, h) in enumerate(((-0.8, 0.5), (0.0, 0.75), (0.8, 0.5))):
        base = cam(x, 0.85, 12.0)
        top = cam(x, 0.85 + h, 12.0)
        hh = base[1] - top[1]
        w = hh * 0.55
        s.rect(base[0] - w * 0.35, base[1] - hh * 0.18, w * 0.7, hh * 0.18, "#3a2414")
        s.rect(base[0] - w * 0.08, base[1] - hh * 0.45, w * 0.16, hh * 0.3, "#d8a432")
        s.path(f"M{base[0] - w / 2},{top[1]} L{base[0] + w / 2},{top[1]} Q{base[0] + w * 0.45},{top[1] + hh * 0.5} {base[0]},{top[1] + hh * 0.56} Q{base[0] - w * 0.45},{top[1] + hh * 0.5} {base[0] - w / 2},{top[1]} Z",
               s.lin([(0, "#8a5a10"), (0.4, "#ffe08a"), (0.6, "#f2b82a"), (1, "#8a5a10")], 0, 0, 1, 0))
        s.circle(base[0] - w * 0.18, top[1] + hh * 0.15, hh * 0.05, "#fff", opacity=0.8)
        s.glow(base[0], top[1] + hh * 0.2, hh * 0.9, "#ffd257", 0.35)
    # the boards, far rows first
    for z in (10.0, 7.0, 4.4):
        for x in (-1.7, 1.7):
            table_board(s, cam, x, z, chairs=("#d8322a", "#2f6ad8") if x < 0 else ("#3fae62", "#ffcf3a"))
    finish(s, floor_dark=2050)
    return s


def trophy_cup(s, x, base, h, glow=True):
    """A tall gold cup on a plinth, lit."""
    w = h * 0.55
    if glow:
        s.glow(x, base - h * 0.6, h * 1.2, "#ffd257", 0.45)
    s.rect(x - w * 0.42, base - h * 0.16, w * 0.84, h * 0.16, "#2a1608", rx=4)
    s.rect(x - w * 0.36, base - h * 0.2, w * 0.72, h * 0.05, "#d8a432")
    s.path(f"M{x - w * 0.1},{base - h * 0.2} L{x + w * 0.1},{base - h * 0.2} L{x + w * 0.05},{base - h * 0.42} L{x - w * 0.05},{base - h * 0.42} Z", "#c89428")
    gold = s.lin([(0, "#7a4a08"), (0.35, "#ffe9a0"), (0.5, "#f6c23a"), (1, "#7a4a08")], 0, 0, 1, 0)
    top = base - h
    s.path(f"M{x - w / 2},{top} L{x + w / 2},{top} Q{x + w * 0.48},{top + h * 0.48} {x},{top + h * 0.58} Q{x - w * 0.48},{top + h * 0.48} {x - w / 2},{top} Z", gold)
    for side in (-1, 1):
        s.curve(f"M{x + side * w * 0.46},{top + h * 0.08} q{side * w * 0.36},{h * 0.02} {side * w * 0.18},{h * 0.3} q-{side * w * 0.08},{h * 0.08} -{side * w * 0.24},{h * 0.06}", "#d8a432", max(3, h * 0.035))
    s.ellipse(x, top, w / 2, h * 0.05, "#ffe9a0")
    s.ellipse(x, top + 2, w * 0.42, h * 0.035, "#8a5a10")
    s.path(f"M{x - w * 0.3},{top + h * 0.08} Q{x - w * 0.32},{top + h * 0.35} {x - w * 0.12},{top + h * 0.48}", "none", stroke="#fff", stroke_width=max(2, h * 0.03), opacity=0.7)
    # a glint
    gx, gy = x + w * 0.22, top + h * 0.14
    s.path(f"M{gx},{gy - h * 0.12} L{gx + h * 0.02},{gy - h * 0.02} L{gx + h * 0.12},{gy} L{gx + h * 0.02},{gy + h * 0.02} L{gx},{gy + h * 0.12} L{gx - h * 0.02},{gy + h * 0.02} L{gx - h * 0.12},{gy} L{gx - h * 0.02},{gy - h * 0.02} Z", "#fffbe8")


def crowd(s, y0, rows, rng, col="#08050a", rim="#ffcf8a", scale=1.0, rim_op=0.5):
    """Rows of heads and shoulders in silhouette, the nearest largest."""
    for r in range(rows):
        y = y0 + r * 120 * scale
        sz = (0.8 + r * 0.25) * scale
        x = -40 + rng.uniform(0, 60)
        while x < SW + 60:
            hw = 34 * sz
            s.path(f"M{x - hw * 2.2},{y + 160 * sz} Q{x - hw * 2},{y + 60 * sz} {x},{y + 50 * sz} Q{x + hw * 2},{y + 60 * sz} {x + hw * 2.2},{y + 160 * sz} Z", col)
            s.ellipse(x, y, hw, hw * 1.15, col)
            if rim:
                s.path(f"M{x - hw * 0.8},{y - hw * 0.8} A{hw},{hw * 1.15} 0 0 1 {x + hw * 0.8},{y - hw * 0.8}", "none", stroke=rim, stroke_width=3 * sz, opacity=rim_op)
            x += hw * 3.4 * rng.uniform(0.9, 1.25)


def beam(s, x0, y0, x1, y1, w0, w1, color, opacity):
    dx, dy = x1 - x0, y1 - y0
    L = math.hypot(dx, dy)
    nx, ny = -dy / L, dx / L
    pts = [(x0 + nx * w0 / 2, y0 + ny * w0 / 2), (x1 + nx * w1 / 2, y1 + ny * w1 / 2), (x1 - nx * w1 / 2, y1 - ny * w1 / 2), (x0 - nx * w0 / 2, y0 - ny * w0 / 2)]
    s.poly(pts, s.lin([(0, color, 1), (1, color, 0.1)], x0, y0, x1, y1, user=True), opacity=opacity, filter=s.blur(14))


@scene("scene_final")
def scene_final():
    """A championship final: a red-curtained stage, spotlights on one board, the cup waiting, the crowd."""
    s = Svg(SW, SH, seed=51)
    W, H = SW, SH
    s.rect(0, 0, W, H, "#0a0406")
    # the curtain: deep red folds, darker at the edges
    for k in range(16):
        x = k * W / 15 - 40
        s.rect(x, 0, W / 15 + 2, 1500, s.lin([(0, "#3a0610"), (0.5, "#9a1424"), (1, "#3a0610")], 0, 0, 1, 0))
    s.rect(0, 0, W, 1500, s.rad([(0, "#000", 0), (0.6, "#000", 0.35), (1, "#000", 0.85)], cx=0.5, cy=0.65, r=0.7))
    # the valance with its gold fringe
    s.rect(0, 0, W, 190, s.vlin(0, 190, [(0, "#4a0810"), (1, "#8a1020")]))
    for k in range(20):
        cx = k * W / 19
        s.path(f"M{cx - 34},190 Q{cx},250 {cx + 34},190 Z", "#8a1020")
    s.rect(0, 186, W, 8, "#e8b84a")
    for k in range(60):
        s.line(k * 20 + 6, 194, k * 20 + 6, 222, "#e8b84a", 3, opacity=0.9)
    # the emblem on the backdrop
    ex, ey = 600, 820
    s.glow(ex, ey, 420, "#ffcf6a", 0.4)
    s.circle(ex, ey, 210, "none", stroke="#e8b84a", stroke_width=14)
    s.circle(ex, ey, 180, "#3a0810", opacity=0.7)
    s.circle(ex, ey, 170, "none", stroke="#e8b84a", stroke_width=4)
    for k in range(8):
        a = k / 8 * math.tau
        tip = (ex + 150 * math.cos(a), ey + 150 * math.sin(a))
        l = (ex + 48 * math.cos(a + 0.35), ey + 48 * math.sin(a + 0.35))
        r = (ex + 48 * math.cos(a - 0.35), ey + 48 * math.sin(a - 0.35))
        s.poly([l, tip, r, (ex, ey)], "#e8b84a" if k % 2 == 0 else "#c8102e")
    s.circle(ex, ey, 40, "#f6dcaa")
    s.circle(ex, ey, 16, "#c8102e")
    # laurels either side
    for side in (-1, 1):
        for k in range(7):
            a = math.radians(110 + k * 18) if side < 0 else math.radians(70 - k * 18)
            lx, ly = ex + 250 * math.cos(a), ey + 250 * math.sin(a) * 0.95
            s.ellipse(lx, ly, 26, 11, "#e8b84a", transform=f"rotate({fmt(math.degrees(a) + 90)} {fmt(lx)} {fmt(ly)})")
    # the stage
    stage_y = 1420
    s.rect(0, stage_y, W, 260, s.vlin(stage_y, stage_y + 260, [(0, "#3a1a10"), (1, "#140806")]))
    for k in range(12):
        s.line(0, stage_y + 10 + k * 20 * (1 + k * 0.1), W, stage_y + 10 + k * 20 * (1 + k * 0.1), "#000", 2, opacity=0.25)
    s.rect(0, stage_y + 250, W, 22, "#e8b84a")
    s.rect(0, stage_y + 272, W, 60, "#2a0a08")
    # spotlights converging on the board
    for x0, op in ((-80, 0.32), (1280, 0.32), (600, 0.24)):
        beam(s, x0, -40, 600, 1380, 60, 560, "#fff4d8", op)
    s.ellipse(600, 1470, 420, 90, "#fff4d8", opacity=0.3, filter=s.blur(24))
    board_persp(s, 600, 1240, 380, 470, 150, floor=1500)
    for x, col in ((330, "#c8102e"), (870, "#c8102e")):
        s.rect(x - 60, 1270, 120, 150, s.vlin(1270, 1420, [(0, col), (1, "#4a0610")]), rx=14)
        s.rect(x - 70, 1400, 140, 26, "#3a0610", rx=8)
    trophy_cup(s, 1010, 1440, 230)
    s.rect(930, 1440, 160, 120, s.vlin(1440, 1560, [(0, "#4a1a14"), (1, "#1a0806")]))
    s.rect(930, 1440, 160, 12, "#e8b84a")
    rng = np.random.default_rng(6)
    for _ in range(50):
        s.circle(rng.uniform(100, 1100), rng.uniform(300, 1400), rng.uniform(1, 3), "#fff6d8", opacity=rng.uniform(0.2, 0.6))
    crowd(s, 1790, 3, rng, rim="#ffcf8a", scale=1.1, rim_op=0.45)
    finish(s, floor_dark=2100, vignette=0.5)
    return s


@scene("scene_arena")
def scene_arena():
    """The national final's arena: stands of phone lights, a screen overhead, beams on one board."""
    s = Svg(SW, SH, seed=61)
    W, H = SW, SH
    s.rect(0, 0, W, H, s.vlin(0, 1500, [(0, "#04040e"), (1, "#0e0a2a")]))
    rng = np.random.default_rng(12)
    # the stands: curved tiers, thousands of lights
    for tier in range(7):
        y = 620 + tier * 110
        rx = 900 + tier * 120
        s.path(f"M{600 - rx},{y + 160} Q600,{y - 70} {600 + rx},{y + 160} L{600 + rx},{y + 220} Q600,{y - 10} {600 - rx},{y + 220} Z",
               "#120e2e" if tier % 2 else "#18123a")
        for _ in range(140):
            u = rng.uniform(-1, 1)
            x = 600 + u * rx
            yy = y + 160 - (1 - u * u) * 230 + rng.uniform(0, 50)
            col = ["#ffffff", "#ffd257", "#7cc6ff", "#ff6aa8", "#ffa64a"][rng.integers(5)]
            s.circle(x, yy, rng.uniform(1.2, 3.2), col, opacity=rng.uniform(0.3, 0.95))
    # the screen cube overhead
    s.rect(400, 170, 400, 250, "#0a0a14", rx=10)
    s.rect(414, 184, 372, 222, s.vlin(184, 406, [(0, "#1c3a8a"), (1, "#3a1a6a")]), rx=6)
    board_face(s, [(520, 210), (680, 210), (700, 380), (500, 380)], coins=True, lw=1.5)
    s.glow(600, 300, 360, "#5a7aff", 0.35)
    s.line(600, 0, 600, 170, "#1a1a2a", 8)
    # the truss with its lamps
    s.rect(0, 470, W, 26, "#14141e")
    for k in range(13):
        x = 40 + k * 94
        s.line(x, 470, x + 47, 496, "#2a2a3a", 3)
        s.line(x + 47, 470, x + 94, 496, "#2a2a3a", 3)
    beams = [(150, "#7cc6ff", -0.25), (380, "#ff6aa8", 0.15), (820, "#ffd257", -0.12), (1050, "#a07aff", 0.25)]
    for x, col, lean in beams:
        s.circle(x, 506, 16, col)
        s.glow(x, 506, 70, col, 0.8)
        beam(s, x, 510, x + lean * 1600 + (600 - x) * 0.6, 1600, 30, 420, col, 0.22)
    # the floor and the round stage in the middle
    s.rect(0, 1380, W, H - 1380, s.vlin(1380, 2200, [(0, "#1a1440"), (1, "#06040e")]))
    s.ellipse(600, 1470, 520, 130, "#2a2060")
    s.ellipse(600, 1470, 520, 130, "none", stroke="#7cc6ff", stroke_width=6, opacity=0.9)
    s.glow(600, 1470, 560, "#7cc6ff", 0.25, sy=0.3)
    s.ellipse(600, 1490, 520, 130, "none", stroke="#1a1440", stroke_width=30, opacity=0.6)
    beam(s, 600, -40, 600, 1400, 60, 520, "#ffffff", 0.3)
    s.ellipse(600, 1450, 360, 80, "#ffffff", opacity=0.25, filter=s.blur(24))
    board_persp(s, 600, 1250, 360, 440, 140, floor=1470)
    # confetti in the air
    cols = ["#ffd257", "#ff6aa8", "#7cc6ff", "#7ae07a", "#ffffff"]
    for _ in range(90):
        x, y = rng.uniform(0, W), rng.uniform(250, 1500)
        w = rng.uniform(6, 14)
        s.rect(x, y, w, w * 0.45, cols[rng.integers(5)], opacity=rng.uniform(0.5, 0.95), transform=f"rotate({fmt(float(rng.uniform(0, 180)))} {fmt(x)} {fmt(y)})")
    crowd(s, 1830, 3, rng, col="#05040c", rim="#7cc6ff", scale=1.1, rim_op=0.4)
    finish(s, floor_dark=2100, vignette=0.5)
    return s


def gopuram(s, x, base, w, tiers, h_tier, body="#c87a4a", shade="#7a3a2a", seed=1, detail=True, op=1.0):
    """A temple gateway tower: tiers of painted figures narrowing to a vaulted crown and finials."""
    rng = np.random.default_rng(seed)
    cols = ["#e8453a", "#2f86e0", "#3fae62", "#ffcf3a", "#e86ab0", "#f2f2f2", "#ff8a2a"]
    s.open(opacity=op)
    s.rect(x - w / 2, base - h_tier * 1.6, w, h_tier * 1.6, body)
    s.rect(x - w * 0.12, base - h_tier * 1.3, w * 0.24, h_tier * 1.3, "#2a1008")
    s.path(f"M{x - w * 0.12},{base - h_tier * 1.3} Q{x},{base - h_tier * 1.6} {x + w * 0.12},{base - h_tier * 1.3} Z", "#2a1008")
    y = base - h_tier * 1.6
    for k in range(tiers):
        ww = w * (1 - 0.62 * k / tiers)
        wn = w * (1 - 0.62 * (k + 1) / tiers)
        s.poly([(x - ww / 2, y), (x + ww / 2, y), (x + wn / 2, y - h_tier), (x - wn / 2, y - h_tier)], body)
        s.poly([(x, y), (x + ww / 2, y), (x + wn / 2, y - h_tier), (x, y - h_tier)], shade, opacity=0.45)
        s.rect(x - ww / 2 - 4, y - 8, ww + 8, 10, "#f2d6a0", opacity=0.9)
        if detail:
            n = max(3, int(ww / 30))
            for i in range(n):
                fx = x - wn / 2 + (i + 0.5) * wn / n
                c = cols[rng.integers(len(cols))]
                s.rect(fx - 7, y - h_tier * 0.8, 14, h_tier * 0.55, c, rx=6)
                s.circle(fx, y - h_tier * 0.85, 6, "#f2c89a")
        y -= h_tier
    crown_w = w * 0.38
    s.path(f"M{x - crown_w / 2},{y} Q{x - crown_w / 2},{y - h_tier * 1.4} {x},{y - h_tier * 1.4} Q{x + crown_w / 2},{y - h_tier * 1.4} {x + crown_w / 2},{y} Z", body)
    s.path(f"M{x},{y} L{x + crown_w / 2},{y} Q{x + crown_w / 2},{y - h_tier * 1.4} {x},{y - h_tier * 1.4} Z", shade, opacity=0.4)
    for dx in (-0.3, -0.1, 0.1, 0.3):
        fx = x + dx * crown_w
        s.rect(fx - 3, y - h_tier * 1.75, 6, h_tier * 0.45, "#e8b84a")
        s.circle(fx, y - h_tier * 1.78, 7, "#ffd257")
    s.close()


@scene("scene_temple")
def scene_temple():
    """Madurai at golden hour: the temple's towers over a street of flower stalls and a board under a neem."""
    s = Svg(SW, SH, seed=71)
    W, H = SW, SH
    s.rect(0, 0, W, 1500, s.vlin(0, 1400, [(0, "#3a3a7a"), (0.35, "#a85a6a"), (0.7, "#ffa860"), (1, "#ffdca0")]))
    s.glow(250, 1000, 520, "#fff0b0", 0.7, sy=0.8)
    s.circle(250, 1000, 70, "#fff6d8")
    for cx, cy, rx in ((780, 420, 420), (300, 600, 360), (900, 760, 300)):
        s.ellipse(cx, cy, rx, 24, s.vlin(cy - 24, cy + 24, [(0, "#8a4a6a"), (1, "#ffc890")]), opacity=0.7)
    # far towers in haze, the great tower near
    gopuram(s, 180, 1260, 260, 7, 62, body="#c88a7a", shade="#8a5a6a", seed=2, detail=False, op=0.55)
    gopuram(s, 1080, 1240, 220, 6, 58, body="#c88a7a", shade="#8a5a6a", seed=3, detail=False, op=0.5)
    s.rect(0, 1150, W, 200, s.vlin(1150, 1350, [(0, "#ffd8a0", 0), (1, "#ffd8a0", 0.6)]))
    gopuram(s, 720, 1330, 420, 9, 78, body="#d88a52", shade="#7a3a2a", seed=4)
    # the street: shop fronts and a flower stall in front of the wall
    s.rect(0, 1250, W, 120, "#e8c89a")
    for k in range(8):
        s.rect(k * 160, 1250, 80, 120, "#c8102e" if k % 2 == 0 else "#f6efe2", opacity=0.9)
    s.rect(0, 1360, W, H - 1360, s.vlin(1360, 2200, [(0, "#8a5a3a"), (1, "#1a0c08")]))
    for x0, col in ((0, "#2f86e0"), (300, "#3fae62"), (820, "#e8453a")):
        awning(s, x0 + 20, x0 + 340, 1290, 1370, colors=(col, "#f6efe2"), stripes=6)
    # jasmine strings and marigold heaps
    for k in range(10):
        s.curve(f"M{360 + k * 22},1380 q-6,60 4,120", "#fffaf0", 6, opacity=0.9)
    for k, (x, col) in enumerate(((340, "#ff9a1a"), (430, "#ffcf3a"), (520, "#ff7a1a"))):
        s.ellipse(x, 1560, 60, 34, col)
        for _ in range(12):
            s.circle(x + np.random.default_rng(k * 9 + _).uniform(-48, 48), 1550 + np.random.default_rng(k * 7 + _).uniform(-20, 14), 7, "#ffd84a" if col != "#ffcf3a" else "#ffa31a")
    s.rect(300, 1580, 280, 70, "#5a3418")
    # a neem's shade, a bulb and the board
    for cx, cy, r in ((980, 1080, 200), (860, 1160, 160), (1100, 1180, 170), (980, 1220, 150)):
        s.circle(cx, cy, r, "#2a4a1a")
        s.circle(cx - r * 0.3, cy - r * 0.3, r * 0.6, "#4a7a2a", opacity=0.8)
    s.rect(960, 1200, 40, 450, "#3a2414")
    s.bulb(900, 1330, 1240, glow=300)
    board_persp(s, 880, 1480, 330, 410, 140, floor=1730)
    stool(s, 640, 1740, "#2f6ad8", h=110, w=100)
    finish(s)
    return s



@scene("scene_front")
def scene_front():
    """What sits in front of the speakers: a teak table with tea glasses, coins, the striker and the powder tin."""
    s = Svg(SW, 360, seed=81)
    W, H = SW, 360
    top, edge = 170, 262
    s.rect(0, top, W, edge - top, s.vlin(top, edge, [(0, "#6a3818"), (1, "#9a5a2c")]))
    for k in range(6):
        y = top + 8 + k * 15
        s.curve(f"M0,{y} C300,{y - 5} 800,{y + 6} {W},{y - 2}", "#3a1a08", 2, opacity=0.3)
    s.rect(0, top, W, edge - top, s.rad([(0, "#ffd9a0", 0.35), (1, "#ffd9a0", 0)], cx=0.5, cy=0.2, r=0.6))
    s.rect(0, edge, W, H - edge, s.vlin(edge, H, [(0, "#4a220c"), (1, "#140804")]))
    s.rect(0, edge - 2, W, 8, "#d8985a", opacity=0.7)
    # the powder tin, coins and the striker
    s.ellipse(210, 230, 70, 16, "#000", opacity=0.35)
    s.rect(150, 168, 120, 60, s.lin([(0, "#8a8a96"), (0.4, "#e6e8f0"), (1, "#6a6a76")], 0, 0, 1, 0))
    s.ellipse(210, 168, 60, 14, "#c8ccd8")
    s.ellipse(210, 166, 46, 9, "#f6f6fa")
    s.rect(160, 186, 100, 24, "#2f6ad8")
    s.rect(160, 186, 100, 6, "#fff", opacity=0.3)
    for x, y, col in ((420, 228, "#f2e8d5"), (480, 214, "#2b2522"), (370, 206, "#c8102e"), (530, 236, "#f2e8d5")):
        s.ellipse(x, y + 6, 30, 9, "#000", opacity=0.35)
        s.ellipse(x, y, 30, 10, col)
        s.ellipse(x, y - 4, 30, 10, col)
        s.ellipse(x, y - 5, 22, 6, "#fff", opacity=0.2)
    s.ellipse(650, 230, 44, 12, "#000", opacity=0.35)
    s.ellipse(650, 222, 44, 13, "#f4f1ea")
    s.ellipse(650, 217, 44, 13, "#f4f1ea")
    s.ellipse(650, 217, 26, 7, "none", stroke="#1e3c78", stroke_width=3)
    s.ellipse(650, 217, 8, 2.5, "#c8102e")
    # tea glasses on the right
    for x, y, hh in ((900, 236, 124), (1040, 226, 116)):
        s.ellipse(x, y + 2, 46, 11, "#000", opacity=0.4)
        tea_glass(s, x, y, hh, lit=0.7)
    return s




# =====================================================================================
# The Journey map: a ground per chapter (tiling down the screen), props beside the road
# =====================================================================================
#
# Each chapter is a place, and its stretch of the map is that place's ground seen from
# above: a Chennai terrace's pressed tiles and kolam, a Mumbai chawl's stone corridor,
# a Kolkata para's brick lane, Goa's sand, a Jaipur courtyard, Kerala's paddy banks.
# The tiles repeat vertically (what leaves the bottom comes back at the top), and the
# props (tanks, washing, a taxi, a houseboat...) are separate sprites with their shadows,
# placed beside the road by JourneyScreen.

TW, TH = 1080, 1080
OUTLINE = "#1a0c05"


def wrap(fn, *a, **k):
    for dy in (-TH, 0, TH):
        fn(dy, *a, **k)


def ground_terrace():
    """A Chennai terrace: weathered red pressed tiles, lime-washed parapets, kolam, a drain."""
    s = Svg(TW, TH, seed=101)
    rng = np.random.default_rng(101)
    s.rect(0, 0, TW, TH, "#a35a3a")
    n = 9
    t = TW / n
    for i in range(n):
        for j in range(n):
            v = rng.uniform(-0.06, 0.06)
            col = ["#ad6240", "#a45a3a", "#b46a46", "#9c5434"][rng.integers(4)]
            s.rect(i * t + 3, j * t + 3, t - 6, t - 6, col, rx=4)
            s.rect(i * t + 3, j * t + 3, t - 6, 10, "#fff", opacity=0.06, rx=4)
            if rng.random() < 0.3:
                s.ellipse(i * t + rng.uniform(20, t - 20), j * t + rng.uniform(20, t - 20), rng.uniform(16, 40), rng.uniform(8, 20), "#5a2a18", opacity=0.18)
    # grout lines
    for i in range(n + 1):
        s.rect(i * t - 3, 0, 6, TH, "#d89a72", opacity=0.55)
        s.rect(0, i * t - 3, TW, 6, "#d89a72", opacity=0.55)
    # lime-washed parapets at both edges
    for x0 in (0, TW - 46):
        s.rect(x0, 0, 46, TH, s.lin([(0, "#e8e2d4"), (1, "#bdb4a2")], 0, 0, 1, 0))
        s.rect(x0 + (46 if x0 == 0 else -14), 0, 14, TH, "#000", opacity=0.22)
        for k in range(4):
            s.rect(x0 + 6, k * TH / 4 + 40, 34, 6, "#9a8e7a", opacity=0.5)

    def kolam(dy, cx, cy, r, seed):
        rr = np.random.default_rng(seed)
        for ring_r, cnt in ((r * 0.35, 6), (r * 0.7, 12), (r, 18)):
            for i in range(cnt):
                a = i / cnt * math.tau
                s.circle(cx + ring_r * math.cos(a), cy + dy + ring_r * math.sin(a), 4, "#fff8ec", opacity=0.85)
        for i in range(8):
            a = i / 8 * math.tau
            pts = [(cx + r * 0.85 * math.cos(a + d), cy + dy + r * 0.85 * math.sin(a + d)) for d in np.linspace(-0.35, 0.35, 6)]
            pts.append((cx + r * 0.25 * math.cos(a), cy + dy + r * 0.25 * math.sin(a)))
            s.curve(smooth(pts, closed=True), "#fff8ec", 3.5, opacity=0.75)
        s.circle(cx, cy + dy, r * 0.12, "#e8453a", opacity=0.9)
        s.circle(cx, cy + dy, r * 0.06, "#ffcf3a")

    wrap(kolam, 380, 300, 90, 1)
    wrap(kolam, 700, 820, 80, 2)
    # a rainwater drain and old water stains
    s.rect(TW - 46 - 70, 560, 70, 40, "#3a2a24", rx=6)
    for k in range(5):
        s.rect(TW - 46 - 64 + k * 13, 566, 6, 28, "#120a08", rx=2)
    s.ellipse(TW - 140, 590, 120, 50, "#3a1a10", opacity=0.15)
    s.grain(0.06)
    return s


def ground_chawl():
    """A Mumbai chawl corridor: grey-blue Kota stone slabs, a drain channel, rangoli by a door."""
    s = Svg(TW, TH, seed=102)
    rng = np.random.default_rng(102)
    s.rect(0, 0, TW, TH, "#56646e")
    rows = 8
    h = TH / rows
    for j in range(rows):
        x = -rng.uniform(0, 160)
        while x < TW:
            w = rng.uniform(150, 260)
            col = ["#64727c", "#5c6a74", "#6c7a82", "#58666f"][rng.integers(4)]
            s.rect(x + 3, j * h + 3, w - 6, h - 6, col, rx=3)
            s.rect(x + 3, j * h + 3, w - 6, 8, "#fff", opacity=0.07, rx=3)
            x += w
    for j in range(rows + 1):
        s.rect(0, j * h - 2, TW, 4, "#2e3940", opacity=0.6)
    # yellow and green painted walls at the edges with doors
    for x0, col in ((0, "#d8b04a"), (TW - 54, "#5aa86a")):
        s.rect(x0, 0, 54, TH, col)
        s.rect(x0 + (54 if x0 == 0 else -16), 0, 16, TH, "#000", opacity=0.25)
        for k in range(3):
            s.rect(x0 + 8, k * TH / 3 + 60, 38, 160, "#6a3a1e", rx=4)

    def rangoli(dy, cx, cy, r):
        cols = ["#e8453a", "#ffcf3a", "#2f86e0", "#3fae62", "#e86ab0"]
        for k in range(8):
            a = k / 8 * math.tau
            s.ellipse(cx + r * 0.55 * math.cos(a), cy + dy + r * 0.55 * math.sin(a), r * 0.42, r * 0.2, cols[k % 5],
                      transform=f"rotate({fmt(math.degrees(a))} {fmt(cx + r * 0.55 * math.cos(a))} {fmt(cy + dy + r * 0.55 * math.sin(a))})")
        s.circle(cx, cy + dy, r * 0.3, "#ffcf3a")
        s.circle(cx, cy + dy, r * 0.15, "#e8453a")
        s.circle(cx, cy + dy, r * 1.05, "none", stroke="#fff8ec", stroke_width=4, stroke_dasharray="2 10", opacity=0.9)

    wrap(rangoli, 400, 260, 70)
    wrap(rangoli, 680, 780, 64)
    for k in range(6):
        s.ellipse(rng.uniform(150, TW - 150), rng.uniform(0, TH), rng.uniform(40, 90), rng.uniform(14, 26), "#8aa0b0", opacity=0.25)
    s.grain(0.06)
    return s


def ground_para():
    """A Kolkata para: old red-brick paving in herringbone, a manhole, chalk wickets."""
    s = Svg(TW, TH, seed=103)
    rng = np.random.default_rng(103)
    s.rect(0, 0, TW, TH, "#6a2c22")
    bw, bh = 72, 36
    for j in range(int(TH / bh) + 1):
        off = (j % 2) * bw / 2
        for i in range(-1, int(TW / bw) + 2):
            col = ["#8a3a2a", "#7e3426", "#94402e", "#7a3022", "#8e4430"][rng.integers(5)]
            s.rect(i * bw + off + 2, j * bh + 2, bw - 4, bh - 4, col, rx=3)
            s.rect(i * bw + off + 2, j * bh + 2, bw - 4, 6, "#fff", opacity=0.07, rx=3)
    for x0 in (0, TW - 50):
        s.rect(x0, 0, 50, TH, s.lin([(0, "#c8b89a"), (1, "#a89a7e")], 0, 0, 1, 0))
        s.rect(x0 + (50 if x0 == 0 else -14), 0, 14, TH, "#000", opacity=0.25)

    def manhole(dy, cx, cy):
        s.circle(cx, cy + dy, 56, "#2a2a2e")
        s.circle(cx, cy + dy, 48, "#46464e")
        for k in range(-3, 4):
            s.rect(cx - 40, cy + dy + k * 12 - 2, 80, 4, "#2a2a2e")

    def wickets(dy, cx, cy):
        for k in range(3):
            s.rect(cx - 26 + k * 22, cy + dy, 7, 90, "#fff8ec", opacity=0.85)
        s.rect(cx - 30, cy + dy - 6, 60, 6, "#fff8ec", opacity=0.85)

    wrap(manhole, 420, 300)
    wrap(wickets, 640, 760)
    s.grain(0.06)
    return s


def ground_sand():
    """Goa: warm sand with wind ripples, shells and a starfish."""
    s = Svg(TW, TH, seed=104)
    rng = np.random.default_rng(104)
    s.rect(0, 0, TW, TH, "#e2c08a")
    for k in range(40):
        y = k * TH / 40
        def ripple(dy, y=y, k=k):
            pts = [(x, y + dy + 8 * math.sin(x / 90 + k)) for x in range(-20, TW + 40, 60)]
            s.curve(smooth(pts), "#c8a06a", 3, opacity=0.35)
        wrap(ripple)
    for _ in range(14):
        x, y = rng.uniform(80, TW - 80), rng.uniform(0, TH)
        def shell(dy, x=x, y=y):
            s.path(f"M{x - 14},{y + dy + 8} Q{x},{y + dy - 18} {x + 14},{y + dy + 8} Z", "#fff2e0")
            for d in (-6, 0, 6):
                s.line(x, y + dy - 6, x + d, y + dy + 7, "#d8b48a", 1.5)
        wrap(shell)
    s.grain(0.06)
    return s


def ground_courtyard():
    """Jaipur: pink sandstone slabs with an inlaid star pattern."""
    s = Svg(TW, TH, seed=105)
    rng = np.random.default_rng(105)
    s.rect(0, 0, TW, TH, "#c98478")
    t = 180
    for i in range(6):
        for j in range(6):
            col = ["#d08c80", "#c6827a", "#d6948a"][rng.integers(3)]
            s.rect(i * t + 3, j * t + 3, t - 6, t - 6, col, rx=2)
    for i in range(7):
        s.rect(i * t - 2, 0, 4, TH, "#a86a60", opacity=0.6)
        s.rect(0, i * t - 2, TW, 4, "#a86a60", opacity=0.6)
    for (cx, cy) in ((360, 180), (720, 720)):
        def star(dy, cx=cx, cy=cy):
            s.path(" ".join(f"{'M' if k == 0 else 'L'}{fmt(cx + (80 if k % 2 == 0 else 34) * math.cos(k * math.pi / 8))},{fmt(cy + dy + (80 if k % 2 == 0 else 34) * math.sin(k * math.pi / 8))}" for k in range(16)) + " Z", "#f2e6d6", opacity=0.85)
            s.circle(cx, cy + dy, 26, "#3a8a8a")
        wrap(star)
    s.grain(0.06)
    return s


def ground_paddy():
    """Kerala: green paddy in rows, a canal's bank of red earth."""
    s = Svg(TW, TH, seed=106)
    s.rect(0, 0, TW, TH, "#4a8a36")
    for k in range(54):
        y = k * TH / 54
        s.rect(0, y, TW, 6, "#6aaa46" if k % 2 else "#3a7a2a", opacity=0.6)
    for x0 in (0, TW - 70):
        s.rect(x0, 0, 70, TH, "#a8603a")
        s.rect(x0 + (70 if x0 == 0 else -12), 0, 12, TH, "#000", opacity=0.2)
    s.grain(0.06)
    return s


GROUNDS = {"terrace": ground_terrace, "chawl": ground_chawl, "para": ground_para,
           "sand": ground_sand, "courtyard": ground_courtyard, "paddy": ground_paddy}


# ---- props beside the road --------------------------------------------------------------

def prop_canvas(w, h):
    return Svg(w, h, seed=7)


def shadow(s, cx, cy, rx, ry, op=0.35):
    s.ellipse(cx, cy, rx, ry, "#000", opacity=op, filter=s.blur(6))


def prop_tank():
    """A black rooftop water tank on its stand."""
    s = prop_canvas(200, 230)
    shadow(s, 108, 214, 86, 16)
    s.rect(30, 170, 140, 40, "#7a6a5a", stroke=OUTLINE, stroke_width=4, rx=4)
    body = s.lin([(0, "#1a1a1e"), (0.35, "#4a4a54"), (0.55, "#2a2a30"), (1, "#0e0e12")], 0, 0, 1, 0)
    s.path("M36,64 L36,170 Q100,190 164,170 L164,64 Z", body, stroke=OUTLINE, stroke_width=4)
    for y in (90, 118, 146):
        s.path(f"M36,{y} Q100,{y + 18} 164,{y}", "none", stroke="#5a5a64", stroke_width=4)
    s.ellipse(100, 64, 64, 18, "#3a3a42", stroke=OUTLINE, stroke_width=4)
    s.ellipse(100, 58, 30, 9, "#1a1a1e", stroke=OUTLINE, stroke_width=3)
    s.rect(54, 70, 10, 90, "#fff", opacity=0.22, rx=4)
    s.path("M160,150 q24,6 26,40", "none", stroke="#d8d8e0", stroke_width=6)
    return s


def prop_clothesline():
    """Washing on a line between two poles."""
    s = prop_canvas(300, 220)
    shadow(s, 150, 206, 130, 12, 0.3)
    for x in (24, 276):
        s.rect(x - 5, 30, 10, 176, "#6a4a2a", stroke=OUTLINE, stroke_width=3, rx=3)
    s.curve("M24,46 Q150,90 276,46", "#2a1a12", 3)
    cloth = [("#e8453a", 52, 60), ("#ffcf3a", 44, 74), ("#2f86e0", 58, 56), ("#f6efe2", 40, 80), ("#3fae62", 50, 64)]
    x = 44
    for col, w, h in cloth:
        y = 46 + 44 * (1 - ((x + w / 2 - 150) / 126) ** 2) * 0.95
        s.rect(x, y, w, h, col, stroke=OUTLINE, stroke_width=3, rx=4)
        s.rect(x, y, w, h * 0.25, "#fff", opacity=0.25, rx=4)
        s.line(x + 8, y - 4, x + 8, y + 8, "#8a5a2a", 4)
        x += w + 4
    return s


def prop_pot():
    """A tulsi plant in its painted pot."""
    s = prop_canvas(150, 200)
    shadow(s, 78, 186, 56, 12)
    s.path("M30,110 L120,110 L108,184 L42,184 Z", s.lin([(0, "#c85a2a"), (0.5, "#e8844a"), (1, "#a8441e")], 0, 0, 1, 0), stroke=OUTLINE, stroke_width=4)
    s.rect(26, 102, 98, 18, "#f2c84a", stroke=OUTLINE, stroke_width=4, rx=4)
    for k in range(3):
        s.circle(52 + k * 24, 146, 7, "#fff8ec")
    for a, L in ((-100, 70), (-70, 80), (-130, 64), (-40, 60), (-150, 50)):
        r = math.radians(a)
        ex, ey = 75 + L * math.cos(r), 104 + L * math.sin(r)
        s.curve(f"M75,104 Q{(75 + ex) / 2 + 6},{(104 + ey) / 2} {ex},{ey}", "#2a6a1e", 5)
        s.ellipse(ex, ey, 16, 9, "#4aa03a", stroke=OUTLINE, stroke_width=2.5, transform=f"rotate({a} {fmt(ex)} {fmt(ey)})")
    return s


def prop_kite():
    """A paper kite caught on its string, tail fluttering."""
    s = prop_canvas(170, 230)
    shadow(s, 90, 214, 40, 8, 0.25)
    s.poly([(85, 14), (150, 80), (85, 150), (20, 80)], "#e8453a", stroke=OUTLINE, stroke_width=4)
    s.poly([(85, 14), (150, 80), (85, 80)], "#ffcf3a")
    s.poly([(85, 80), (20, 80), (85, 150)], "#ffcf3a")
    s.poly([(85, 14), (150, 80), (85, 150), (20, 80)], "none", stroke=OUTLINE, stroke_width=4)
    s.line(85, 14, 85, 150, "#5a3a1a", 3)
    s.line(20, 80, 150, 80, "#5a3a1a", 3)
    s.curve("M85,150 q-20,20 0,36 q20,16 -4,34", "#2a1a12", 3)
    for k, (x, y) in enumerate(((78, 170), (90, 196))):
        s.poly([(x - 10, y - 8), (x + 10, y - 8), (x, y + 8)], ["#2f86e0", "#3fae62"][k], stroke=OUTLINE, stroke_width=2)
    return s


def prop_dish():
    """A TV dish on the parapet."""
    s = prop_canvas(170, 190)
    shadow(s, 86, 176, 50, 10)
    s.rect(78, 100, 12, 74, "#8a8a96", stroke=OUTLINE, stroke_width=3)
    s.rect(52, 166, 64, 12, "#5a5a64", stroke=OUTLINE, stroke_width=3, rx=3)
    s.ellipse(84, 78, 66, 60, s.rad([(0, "#f4f6fa"), (1, "#b8bcc8")], cx=0.4, cy=0.4, r=0.7), stroke=OUTLINE, stroke_width=4,
              transform="rotate(-25 84 78)")
    s.line(84, 78, 126, 40, "#4a4a54", 4)
    s.circle(126, 40, 8, "#2a2a30", stroke=OUTLINE, stroke_width=2)
    return s


def prop_bucket():
    """A bucket at a tap with a brass pot."""
    s = prop_canvas(190, 170)
    shadow(s, 96, 156, 80, 12)
    s.path("M30,70 L100,70 L92,150 L38,150 Z", s.lin([(0, "#1f6fd0"), (0.5, "#5aa0f0"), (1, "#1a5ab0")], 0, 0, 1, 0), stroke=OUTLINE, stroke_width=4)
    s.ellipse(65, 70, 35, 9, "#8ac0ff", stroke=OUTLINE, stroke_width=3)
    s.curve("M32,70 Q65,20 98,70", "#2a2a30", 3)
    s.path("M120,96 Q118,70 140,70 Q162,70 160,96 Q176,118 160,146 L120,146 Q104,118 120,96 Z",
           s.lin([(0, "#a8701a"), (0.4, "#ffd46a"), (1, "#8a5a10")], 0, 0, 1, 0), stroke=OUTLINE, stroke_width=4)
    s.ellipse(140, 70, 16, 5, "#5a3a10")
    return s


def prop_scooter():
    """A parked scooter."""
    s = prop_canvas(250, 170)
    shadow(s, 125, 156, 110, 12)
    for x in (54, 196):
        s.circle(x, 132, 24, "#1a1a1e", stroke=OUTLINE, stroke_width=4)
        s.circle(x, 132, 9, "#b8b8c0")
    s.path("M40,120 Q40,80 90,80 L150,80 Q160,60 186,56 L196,56 L212,120 Z", s.lin([(0, "#2f86e0"), (1, "#1a5ab0")], 0, 0, 0, 1), stroke=OUTLINE, stroke_width=4)
    s.rect(90, 66, 64, 18, "#2a2a30", stroke=OUTLINE, stroke_width=3, rx=8)
    s.line(196, 56, 186, 22, "#4a4a54", 6)
    s.line(172, 22, 204, 18, "#2a2a30", 7)
    s.circle(214, 64, 9, "#fff6c8", stroke=OUTLINE, stroke_width=2)
    s.path("M60,96 L130,96", "none", stroke="#fff", stroke_width=5, opacity=0.4)
    return s


def prop_taxi():
    """A yellow Ambassador taxi, seen from above at an angle."""
    s = prop_canvas(280, 180)
    shadow(s, 140, 160, 124, 16)
    for x in (66, 214):
        s.ellipse(x, 140, 26, 22, "#1a1a1e", stroke=OUTLINE, stroke_width=4)
    s.path("M20,130 Q16,96 46,90 L80,58 Q90,46 110,46 L180,46 Q198,46 210,58 L240,90 Q266,96 262,130 Z",
           s.lin([(0, "#ffd84a"), (1, "#e8a81a")], 0, 0, 0, 1), stroke=OUTLINE, stroke_width=4)
    s.path("M90,62 L110,56 L172,56 L196,62 L218,90 L72,90 Z", "#9ad0ff", stroke=OUTLINE, stroke_width=3)
    s.line(142, 56, 142, 90, OUTLINE, 3)
    s.rect(20, 104, 242, 12, "#1a1a1e", opacity=0.85)
    s.rect(120, 30, 44, 18, "#1a1a1e", stroke=OUTLINE, stroke_width=3, rx=3)
    s.circle(28, 100, 7, "#fff6c8")
    s.rect(40, 92, 200, 6, "#fff", opacity=0.35, rx=3)
    return s


def prop_football():
    s = prop_canvas(110, 110)
    shadow(s, 58, 98, 40, 8)
    s.circle(55, 52, 40, "#f6f6f2", stroke=OUTLINE, stroke_width=4)
    s.path("M55,34 L72,46 L66,66 L44,66 L38,46 Z", "#1a1a1e")
    for a in range(5):
        r = math.radians(a * 72 - 90)
        s.line(55 + 22 * math.cos(r), 52 + 22 * math.sin(r), 55 + 40 * math.cos(r), 52 + 40 * math.sin(r), "#1a1a1e", 3)
    s.ellipse(42, 36, 10, 6, "#fff", opacity=0.8)
    return s


def prop_chai():
    """Kolkata's clay cups and a kettle on a little stove."""
    s = prop_canvas(220, 180)
    shadow(s, 110, 164, 96, 12)
    s.rect(30, 110, 160, 56, "#6a3a1e", stroke=OUTLINE, stroke_width=4, rx=6)
    s.ellipse(80, 108, 40, 8, "#3a8cff", opacity=0.8)
    s.path("M50,104 C46,60 66,40 80,40 C94,40 114,60 110,104 Z", s.lin([(0, "#6a727e"), (0.4, "#e6ebf2"), (1, "#4a525e")], 0, 0, 1, 0), stroke=OUTLINE, stroke_width=4)
    s.path("M108,78 L136,56 L140,62 L112,88 Z", "#9aa2ae", stroke=OUTLINE, stroke_width=2)
    for k, x in enumerate((140, 166, 152)):
        y = 108 if k < 2 else 84
        s.path(f"M{x - 12},{y - 22} L{x + 12},{y - 22} L{x + 8},{y} L{x - 8},{y} Z", "#b8603a", stroke=OUTLINE, stroke_width=3)
    return s


def prop_umbrella():
    """A striped beach umbrella and a deck chair."""
    s = prop_canvas(240, 230)
    shadow(s, 120, 210, 100, 16)
    s.path("M150,204 L196,150 L214,156 L170,208 Z", "#2f86e0", stroke=OUTLINE, stroke_width=3)
    s.line(150, 204, 140, 214, "#6a4a2a", 4)
    s.line(118, 70, 128, 214, "#6a4a2a", 6)
    canopy = "M12,104 Q120,-4 228,104 Z"
    clip = s.clip(f'<path d="{canopy}"/>')
    s.open(clip_path=clip)
    for k in range(6):
        x0, x1 = 12 + k * 36, 12 + (k + 1) * 36
        s.poly([(120, 40), (x0, 110), (x1, 110)], "#e8453a" if k % 2 == 0 else "#f6efe2")
    s.close()
    s.path(canopy, "none", stroke=OUTLINE, stroke_width=4)
    for k in range(6):
        cx = 12 + (k + 0.5) * 36
        s.path(f"M{cx - 18},104 Q{cx},120 {cx + 18},104 Z", "#e8453a" if k % 2 == 0 else "#f6efe2", stroke=OUTLINE, stroke_width=3)
    s.circle(120, 44, 7, "#ffd257", stroke=OUTLINE, stroke_width=2)
    return s


def prop_houseboat():
    """A Kerala houseboat with its woven roof."""
    s = prop_canvas(320, 170)
    s.ellipse(160, 150, 150, 16, "#2a6a9a", opacity=0.5, filter=s.blur(5))
    s.path("M10,110 Q40,140 160,142 Q280,140 310,104 L290,120 Q160,128 30,120 Z", "#5a3418", stroke=OUTLINE, stroke_width=4)
    s.path("M50,118 Q60,56 160,48 Q260,56 270,116 Z", s.lin([(0, "#e8c27a"), (1, "#a8783a")], 0, 0, 0, 1), stroke=OUTLINE, stroke_width=4)
    for k in range(9):
        x = 70 + k * 22
        s.curve(f"M{x},{60 + abs(k - 4) * 3} L{x - 6},116", "#8a5a2a", 2, opacity=0.6)
    s.rect(120, 86, 80, 30, "#2a1a10", rx=4)
    return s


def prop_elephant():
    """A painted elephant statue, as at a haveli gate."""
    s = prop_canvas(220, 200)
    shadow(s, 110, 186, 90, 12)
    s.rect(40, 150, 140, 36, "#d8b08a", stroke=OUTLINE, stroke_width=4, rx=4)
    s.path("M60,150 L60,110 Q60,60 110,58 Q160,56 170,90 Q190,96 186,130 L176,130 Q174,108 164,104 L164,150 L146,150 L146,128 L84,128 L84,150 Z",
           "#9a9aa8", stroke=OUTLINE, stroke_width=4)
    s.path("M80,70 Q100,60 130,70 L126,100 Q100,106 84,96 Z", "#e8453a", stroke=OUTLINE, stroke_width=3)
    s.circle(152, 80, 5, OUTLINE)
    s.path("M168,84 q14,-2 10,14", "none", stroke="#fff8ec", stroke_width=4)
    return s


PROPS_SVG = {"prop_tank": prop_tank, "prop_clothesline": prop_clothesline, "prop_pot": prop_pot, "prop_kite": prop_kite,
             "prop_dish": prop_dish, "prop_bucket": prop_bucket, "prop_scooter": prop_scooter, "prop_taxi": prop_taxi,
             "prop_football": prop_football, "prop_chai": prop_chai, "prop_umbrella": prop_umbrella,
             "prop_houseboat": prop_houseboat, "prop_elephant": prop_elephant}


def gate():
    """A chapter's gateway: two lime-washed pillars, a toran of mango leaves and marigolds across."""
    s = Svg(1080, 260, seed=9)
    for x in (40, 1040):
        s.ellipse(x, 246, 50, 10, "#000", opacity=0.35, filter=s.blur(4))
        s.rect(x - 30, 70, 60, 176, s.lin([(0, "#f2ece0"), (1, "#c8bea8")], 0, 0, 1, 0), stroke=OUTLINE, stroke_width=4)
        s.rect(x - 38, 56, 76, 20, "#e8e0d0", stroke=OUTLINE, stroke_width=4, rx=3)
        s.path(f"M{x - 26},56 Q{x},18 {x + 26},56 Z", "#e8b84a", stroke=OUTLINE, stroke_width=4)
        s.circle(x, 22, 8, "#ffd257", stroke=OUTLINE, stroke_width=3)
        s.rect(x - 22, 110, 44, 6, "#c8102e")
        s.rect(x - 22, 190, 44, 6, "#c8102e")
    pts = [(40 + 1000 * u, 76 + 60 * math.sin(math.pi * u)) for u in np.linspace(0, 1, 40)]
    s.curve(smooth(pts), "#3a5a1a", 6)
    for k in range(1, 39):
        x, y = pts[k]
        if k % 2:
            s.path(f"M{x - 9},{y} Q{x},{y + 40} {x + 9},{y} Z", "#3a8a2a", stroke=OUTLINE, stroke_width=2)
        else:
            s.circle(x, y + 10, 11, "#ff9a1a", stroke=OUTLINE, stroke_width=2)
            s.circle(x, y + 10, 5, "#ffd257")
    return s


for _k, _fn in GROUNDS.items():
    scene("ground_" + _k)(_fn)
for _k, _fn in PROPS_SVG.items():
    scene(_k)(_fn)
scene("map_gate")(gate)


# =====================================================================================

def remove_asset(path):
    for f in (path, path + ".meta"):
        if os.path.exists(f):
            os.remove(f)


def main():
    global RESVG
    ap = argparse.ArgumentParser()
    ap.add_argument("--preview", help="also write a contact sheet of every sprite here")
    ap.add_argument("--only", help="comma-separated sprite names")
    ap.add_argument("--resvg", help="node_modules dir with @resvg/resvg-js, for the story scenes (skipped without it)")
    args = ap.parse_args()
    RESVG = os.path.abspath(args.resvg) if args.resvg else None
    os.makedirs(OUT, exist_ok=True)
    meta_path = os.path.join(OUT, "kit.json")
    meta = {}
    if os.path.exists(meta_path):
        meta = json.load(open(meta_path)).get("sprites", {})
    names = args.only.split(",") if args.only else list(SPRITES)
    images = {}
    for name in names:
        if name in SCENES and not RESVG:
            print(f"{name:18s} skipped (needs --resvg)")
            continue
        c, sl, pad = SPRITES[name]()
        im = c.image() if isinstance(c, Canvas) else c
        # Scenes are opaque paintings: JPEG keeps them small. Everything else keeps its alpha.
        opaque = name in SCENES and im.getextrema()[3][0] == 255
        ext, other = (".jpg", ".png") if opaque else (".png", ".jpg")
        if opaque:
            im.convert("RGB").save(os.path.join(OUT, name + ext), quality=90, optimize=True)
        else:
            im.save(os.path.join(OUT, name + ext), optimize=True)
        remove_asset(os.path.join(OUT, name + other))
        images[name] = im
        meta[name] = {"w": im.width, "h": im.height, "slice": sl, "pad": pad}
        print(f"{name:18s} {im.width}x{im.height} slice={sl} pad={pad}")
    if not args.only:
        meta = {k: v for k, v in meta.items() if k in SPRITES}
        for f in os.listdir(OUT):
            stem, ext = os.path.splitext(f)
            if ext in (".png", ".jpg") and stem not in SPRITES:
                remove_asset(os.path.join(OUT, f))
    with open(meta_path, "w") as f:
        json.dump({"scale": 3, "note": "Generated by tools/make_ui_kit.py. Sizes, 9-slice borders [l,t,r,b] and shadow padding [l,t,r,b] in texture pixels.",
                   "sprites": dict(sorted(meta.items()))}, f, indent=1)
        f.write("\n")
    if args.preview:
        cols, cell = 6, 300
        rows = (len(images) + cols - 1) // cols
        sheet = Image.new("RGBA", (cols * cell, rows * (cell + 30)), (58, 34, 20, 255))
        d = ImageDraw.Draw(sheet)
        for i, (name, im) in enumerate(images.items()):
            x, y = (i % cols) * cell, (i // cols) * (cell + 30)
            t = im.copy()
            t.thumbnail((cell - 10, cell - 10))
            sheet.alpha_composite(t, (x + (cell - t.width) // 2, y + (cell - t.height) // 2))
            d.text((x + 6, y + cell + 4), name, fill=(255, 230, 190, 255))
        sheet.save(args.preview)


if __name__ == "__main__":
    main()
