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

  python3 tools/make_ui_kit.py [--preview sheet.png] [--only name,name]

Needs Pillow, numpy and scipy (a venv is fine).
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
    return make_ribbon(C("#ffe680"), C("#f0a21c"), C("#e5a43a"), C("#a8650c"), C("#5a2d02"))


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
    W, H, P, PB = 200, 88, 10, 14
    c = Canvas(W + 2 * P, H + P + PB)
    raised(c, (P, P, P + W, P + H), 34, BUTTONS["primary"][0], BUTTONS["primary"][1], BUTTONS["primary"][2],
           lip=8, outline=4, gloss=0.45, shadow=(4, 5, 0.4))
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
    "silver": ([(0, C("#ffffff")), (0.45, C("#c6d0dc")), (1, C("#6e7d8f"))], C("#2a323d"), 2),
    "gold": ([(0, C("#fff3a6")), (0.45, C("#ffc93a")), (1, C("#c0700a"))], C("#5a2d02"), 3),
    "platinum": ([(0, C("#ecfffb")), (0.45, C("#8ee6d8")), (1, C("#24857f"))], C("#0d3b38"), 4),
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
    return spec(c, (0, 0, 0, 0), (P + side_extra, P + top_extra, P + side_extra, P + bottom_extra))


for _k in DIVISIONS:
    sprite(f"div_{_k}")(lambda k=_k: make_division(k))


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
    S = 512
    c = Canvas(S, S, ss=2)
    ang = np.arctan2(c.y - S / 2, c.x - S / 2)
    d = np.sqrt((c.x - S / 2) ** 2 + (c.y - S / 2) ** 2) / (S / 2)
    wedge = (np.sin(ang * 12) > 0.15).astype(np.float32)
    fade = np.clip(1 - d, 0, 1) ** 1.3 * np.clip(d * 4, 0, 1)
    c.paint(wedge * fade, WHITE, 0.9)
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

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--preview", help="also write a contact sheet of every sprite here")
    ap.add_argument("--only", help="comma-separated sprite names")
    args = ap.parse_args()
    os.makedirs(OUT, exist_ok=True)
    meta_path = os.path.join(OUT, "kit.json")
    meta = {}
    if os.path.exists(meta_path):
        meta = json.load(open(meta_path)).get("sprites", {})
    names = args.only.split(",") if args.only else list(SPRITES)
    images = {}
    for name in names:
        c, sl, pad = SPRITES[name]()
        im = c.image()
        im.save(os.path.join(OUT, name + ".png"), optimize=True)
        images[name] = im
        meta[name] = {"w": im.width, "h": im.height, "slice": sl, "pad": pad}
        print(f"{name:18s} {im.width}x{im.height} slice={sl} pad={pad}")
    if not args.only:
        meta = {k: v for k, v in meta.items() if k in SPRITES}
        for f in os.listdir(OUT):
            if f.endswith(".png") and f[:-4] not in SPRITES:
                os.remove(os.path.join(OUT, f))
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
