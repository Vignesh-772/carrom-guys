#!/usr/bin/env python3
"""Play Store art for Carrom Guys, composed from renders of the real game.

Inputs (from Unity):
  build/store/board-raw.png   tool/unity.sh capture (Tests/Play/CaptureMarketing.cs)
  build/screens/ui-*.png      the interface captures (Tests/Play/CaptureInterface.cs)
Outputs (committed, uploaded to Play by hand or by the listing tool):
  store/icon-512.png            512x512, full bleed (Play rounds the corners)
  store/feature-1024x500.png    the feature graphic
  store/screens/NN-*.png        1080x1920 phone screenshots (Play refuses taller than 2:1)
"""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter, ImageFont

ROOT = Path(__file__).resolve().parents[1]
FONTS = ROOT / "unity/Assets/Carrom/Resources/Carrom/UI/Fonts"
OUT = ROOT / "store"
TITLE = str(FONTS / "Baloo2-ExtraBold.ttf")
BODY = str(FONTS / "Poppins-SemiBold.ttf")


def radial(size, inner, outer, centre=(0.5, 0.42), reach=0.75):
    w, h = size
    img = Image.new("RGB", size, outer)
    px = img.load()
    cx, cy, r = centre[0] * w, centre[1] * h, reach * max(w, h)
    for y in range(h):
        for x in range(w):
            t = min(1.0, ((x - cx) ** 2 + (y - cy) ** 2) ** 0.5 / r)
            t = t * t * (3 - 2 * t)
            px[x, y] = tuple(int(inner[i] + (outer[i] - inner[i]) * t) for i in range(3))
    return img


def vignette(img, strength=0.55, reach=0.0):
    w, h = img.size
    mask = Image.new("L", (w, h), 0)
    d = ImageDraw.Draw(mask)
    d.ellipse((w * reach, h * reach, w * (1 - reach), h * (1 - reach)), fill=255)
    mask = mask.filter(ImageFilter.GaussianBlur(w * 0.14))
    dark = Image.new("RGB", (w, h), (20, 8, 4))
    return Image.composite(img, Image.blend(img, dark, strength), mask)


def text(draw, xy, s, font, fill, stroke=0, stroke_fill=None, anchor="la", shadow=None):
    if shadow:
        draw.text((xy[0] + shadow[0], xy[1] + shadow[1]), s, font=font, fill=shadow[2], anchor=anchor,
                  stroke_width=stroke, stroke_fill=shadow[2])
    draw.text(xy, s, font=font, fill=fill, anchor=anchor, stroke_width=stroke, stroke_fill=stroke_fill)


def board_square(board):
    """The board itself (frame included) out of the full render."""
    # Measured on the render: the board (frame and caps) is centred at (0.501, 0.527)
    # of the square and spans 0.50 of its width.
    w, h = board.size
    side = int(w * 0.505)
    cx, cy = int(w * 0.501), int(h * 0.527)
    return board.crop((cx - side // 2, cy - side // 2, cx + side // 2, cy + side // 2))


def icon(board):
    w, h = board.size
    # Centred on the board's centre (the queen), wide enough that the four arrows
    # toward the pockets show alike: the crop is symmetric about the centre.
    side = int(w * 0.455)
    cx, cy = int(w * 0.501), int(h * 0.528)
    crop = board.crop((cx - side // 2, cy - side // 2, cx + side // 2, cy + side // 2)).resize((1024, 1024), Image.LANCZOS)
    # A warm light on the queen and a darker rim: the eye goes to the centre at any size.
    glow = Image.new("RGB", crop.size, (255, 214, 140))
    mask = Image.new("L", crop.size, 0)
    ImageDraw.Draw(mask).ellipse((292, 292, 732, 732), fill=70)
    crop = Image.composite(glow, crop, mask.filter(ImageFilter.GaussianBlur(90)))
    crop = vignette(crop, 0.78, reach=0.06)
    return crop.resize((512, 512), Image.LANCZOS)


def feature(board):
    img = radial((1024, 500), (190, 52, 40), (52, 14, 10), centre=(0.68, 0.45), reach=0.9)
    sq = board_square(board).resize((440, 440), Image.LANCZOS)
    shadow = Image.new("L", (540, 540), 0)
    ImageDraw.Draw(shadow).rectangle((50, 62, 490, 502), fill=150)
    shadow = shadow.filter(ImageFilter.GaussianBlur(24))
    img.paste((18, 6, 3), (528, -20), shadow)
    img.paste(sq, (578, 30))
    d = ImageDraw.Draw(img)
    big = ImageFont.truetype(TITLE, 104)
    tag = ImageFont.truetype(BODY, 27)
    text(d, (52, 118), "CARROM", big, (255, 216, 90), stroke=5, stroke_fill=(92, 34, 8), shadow=(0, 7, (40, 10, 4)))
    text(d, (52, 218), "GUYS", big, (255, 255, 255), stroke=5, stroke_fill=(92, 34, 8), shadow=(0, 7, (40, 10, 4)))
    text(d, (56, 352), "From the streets of Chennai", tag, (255, 236, 206))
    text(d, (56, 390), "to the national title.", tag, (255, 236, 206))
    return img


SCREENS = [
    ("ui-01-home.png", "A real carrom board", "in your pocket"),
    ("ui-03-hud-career.png", "Flick, aim, pocket", "true carrom physics"),
    ("ui-10-career-ladder.png", "Rise from the street", "to the national title"),
    ("ui-16-story-mentor.png", "A story set in", "North Chennai"),
    ("ui-14-opponent-intro.png", "Beat rivals with", "their own styles"),
    ("ui-18-journey-map.png", "72 trick-shot", "training stages"),
    ("ui-20-rewards.png", "Daily rewards,", "missions and chests"),
    ("ui-22b-profile-badges.png", "Win trophies", "and badges"),
]


def rounded(img, radius):
    mask = Image.new("L", img.size, 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, img.size[0], img.size[1]), radius, fill=255)
    out = Image.new("RGBA", img.size)
    out.paste(img, (0, 0), mask)
    return out


def screenshot(capture, line1, line2):
    canvas = radial((1080, 1920), (176, 48, 36), (44, 12, 8), centre=(0.5, 0.18), reach=1.0).convert("RGBA")
    d = ImageDraw.Draw(canvas)
    f1 = ImageFont.truetype(TITLE, 92)
    text(d, (540, 132), line1, f1, (255, 255, 255), stroke=3, stroke_fill=(80, 26, 8), anchor="mm", shadow=(0, 6, (36, 10, 4)))
    text(d, (540, 236), line2, f1, (255, 214, 90), stroke=3, stroke_fill=(80, 26, 8), anchor="mm", shadow=(0, 6, (36, 10, 4)))
    shot = capture.convert("RGB")
    scale = 1560 / shot.size[1]
    shot = shot.resize((int(shot.size[0] * scale), 1560), Image.LANCZOS)
    shot = rounded(shot, 44)
    x, y = (1080 - shot.size[0]) // 2, 330
    shadow = Image.new("L", (shot.size[0] + 80, shot.size[1] + 80), 0)
    ImageDraw.Draw(shadow).rounded_rectangle((40, 50, shot.size[0] + 40, shot.size[1] + 50), 44, fill=200)
    canvas.paste((10, 3, 2, 255), (x - 40, y - 40), shadow.filter(ImageFilter.GaussianBlur(26)))
    rim = Image.new("RGBA", (shot.size[0] + 16, shot.size[1] + 16), (0, 0, 0, 0))
    ImageDraw.Draw(rim).rounded_rectangle((0, 0, rim.size[0] - 1, rim.size[1] - 1), 52, fill=(240, 179, 27, 255))
    canvas.alpha_composite(rim, (x - 8, y - 8))
    canvas.alpha_composite(shot, (x, y))
    return canvas.convert("RGB")


def main():
    board = Image.open(ROOT / "build/store/board-raw.png").convert("RGB")
    OUT.mkdir(exist_ok=True)
    (OUT / "screens").mkdir(exist_ok=True)
    icon(board).save(OUT / "icon-512.png", optimize=True)
    feature(board).save(OUT / "feature-1024x500.png", optimize=True)
    for n, (name, a, b) in enumerate(SCREENS, 1):
        cap = ROOT / "build/screens" / name
        if cap.exists():
            screenshot(Image.open(cap), a, b).save(OUT / "screens" / f"{n:02d}-{name[3:]}", optimize=True)
    print("store art written to", OUT)


if __name__ == "__main__":
    main()
