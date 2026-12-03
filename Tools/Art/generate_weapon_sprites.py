"""Draws the top-down weapon sprites for Hunter v Hider.

Run from the repo root:  python Tools/Art/generate_weapon_sprites.py

Output: Assets/_Project/Resources/Sprites/Weapons/*.png (160x512, transparent).
Every weapon points image-up (muzzle / blade tip at the top) and fills the full
height of the canvas, so PlayerSpriteVisual can scale each one to a length in metres.
Shapes are drawn at 4x and downsampled. Edit here and re-run; don't hand-edit the PNGs.
"""
from pathlib import Path
from PIL import Image, ImageDraw

W, H = 160, 512
SS = 4
OUT = Path(__file__).resolve().parents[2] / "Assets/_Project/Resources/Sprites/Weapons"

OUTLINE = (10, 12, 16, 255)
GUNMETAL = (58, 62, 72, 255)
GUNMETAL_LIGHT = (96, 102, 116, 255)
POLYMER = (30, 32, 38, 255)
WOOD = (122, 82, 48, 255)
WOOD_LIGHT = (156, 108, 66, 255)
STEEL = (206, 212, 222, 255)
STEEL_DARK = (140, 148, 160, 255)
WRAP = (120, 30, 36, 255)
BLACK_STEEL = (52, 54, 62, 255)
BLACK_STEEL_LIGHT = (92, 96, 108, 255)


def s(v):
    return int(round(v * SS))


class Canvas:
    def __init__(self):
        self.img = Image.new("RGBA", (W * SS, H * SS), (0, 0, 0, 0))
        self.d = ImageDraw.Draw(self.img)

    def rrect(self, x0, y0, x1, y1, radius, fill, outline=OUTLINE, width=5):
        self.d.rounded_rectangle([s(x0), s(y0), s(x1), s(y1)], radius=s(radius), fill=fill,
                                 outline=outline, width=s(width) if outline else 0)

    def poly(self, pts, fill, outline=OUTLINE, width=5):
        p = [(s(x), s(y)) for x, y in pts]
        self.d.polygon(p, fill=fill)
        if outline:
            self.d.line(p + [p[0]], fill=outline, width=s(width), joint="curve")

    def line(self, x0, y0, x1, y1, fill, width):
        self.d.line([(s(x0), s(y0)), (s(x1), s(y1))], fill=fill, width=s(width))

    def save(self, name):
        OUT.mkdir(parents=True, exist_ok=True)
        self.img.resize((W, H), Image.LANCZOS).save(OUT / name)
        print("wrote", (OUT / name).relative_to(OUT.parents[4]))


def rifle(c):
    cx = W / 2
    c.rrect(cx - 9, 4, cx + 9, 150, 5, GUNMETAL)                 # barrel
    c.rrect(cx - 13, 4, cx + 13, 34, 5, POLYMER)                 # muzzle device
    c.rrect(cx - 24, 120, cx + 24, 270, 8, POLYMER)              # handguard
    for y in range(140, 260, 24):
        c.line(cx - 14, y, cx + 14, y, GUNMETAL_LIGHT, 5)        # rail slots
    c.rrect(cx - 28, 262, cx + 28, 400, 8, GUNMETAL)             # receiver
    c.rrect(cx - 12, 276, cx + 12, 360, 6, POLYMER)              # optic
    c.rrect(cx - 8, 284, cx + 8, 300, 3, (90, 170, 220, 255), None)  # optic lens
    c.rrect(cx + 26, 300, cx + 62, 366, 6, POLYMER)              # magazine, sticking out to the side
    c.rrect(cx - 20, 396, cx + 20, 508, 8, POLYMER)              # stock
    c.rrect(cx - 26, 478, cx + 26, 508, 6, GUNMETAL)             # butt pad


def shotgun(c):
    cx = W / 2
    c.rrect(cx - 13, 4, cx + 13, 250, 6, GUNMETAL)               # barrel
    c.rrect(cx - 9, 4, cx + 9, 20, 3, OUTLINE, None)             # bore
    c.rrect(cx - 26, 150, cx + 26, 250, 10, WOOD)                # pump fore-end
    for y in range(168, 240, 18):
        c.line(cx - 18, y, cx + 18, y, WOOD_LIGHT, 5)
    c.rrect(cx - 28, 244, cx + 28, 370, 8, GUNMETAL)             # receiver
    c.rrect(cx + 10, 270, cx + 24, 320, 4, GUNMETAL_LIGHT, None)  # ejection port
    c.poly([(cx - 22, 364), (cx + 22, 364), (cx + 30, 508), (cx - 30, 508)], WOOD)  # stock
    c.line(cx, 384, cx, 494, WOOD_LIGHT, 6)


def pistol(c):
    cx = W / 2
    c.rrect(cx - 40, 8, cx + 40, 330, 16, GUNMETAL)              # slide
    c.rrect(cx - 18, 8, cx + 18, 44, 6, OUTLINE, None)           # muzzle
    c.rrect(cx - 26, 70, cx + 26, 170, 8, GUNMETAL_LIGHT, None)  # ejection port
    for y in range(230, 320, 22):
        c.line(cx - 30, y, cx + 30, y, POLYMER, 8)               # serrations
    c.rrect(cx - 44, 310, cx + 44, 508, 22, POLYMER)             # grip
    c.rrect(cx - 16, 20, cx + 16, 36, 4, (236, 240, 248, 255), None)  # front sight dot


def knife(c):
    cx = W / 2
    c.poly([(cx, 4), (cx + 34, 120), (cx + 30, 310), (cx - 30, 310), (cx - 34, 120)], STEEL)  # blade
    c.poly([(cx, 20), (cx + 4, 300), (cx - 26, 300), (cx - 26, 124)], STEEL_DARK, None)      # shaded half
    c.rrect(cx - 60, 300, cx + 60, 334, 10, GUNMETAL)            # guard
    c.rrect(cx - 26, 328, cx + 26, 490, 14, POLYMER)             # handle
    for y in range(352, 480, 26):
        c.line(cx - 22, y, cx + 22, y + 10, WRAP, 10)            # red wrap
    c.rrect(cx - 30, 478, cx + 30, 508, 10, GUNMETAL)            # pommel


def throwing_knife(c):
    cx = W / 2
    c.poly([(cx, 4), (cx + 44, 170), (cx + 16, 300), (cx - 16, 300), (cx - 44, 170)], BLACK_STEEL)  # leaf blade
    c.line(cx, 30, cx, 290, BLACK_STEEL_LIGHT, 7)                # spine
    c.rrect(cx - 18, 290, cx + 18, 440, 8, BLACK_STEEL)          # skeleton handle
    for y in (322, 366, 410):
        c.d.ellipse([s(cx - 8), s(y - 8), s(cx + 8), s(y + 8)], fill=(0, 0, 0, 0))
        c.d.ellipse([s(cx - 8), s(y - 8), s(cx + 8), s(y + 8)], outline=OUTLINE, width=s(4))
    c.d.ellipse([s(cx - 34), s(440), s(cx + 34), s(508)], fill=BLACK_STEEL, outline=OUTLINE, width=s(5))  # ring
    c.d.ellipse([s(cx - 16), s(458), s(cx + 16), s(490)], fill=(0, 0, 0, 0), outline=OUTLINE, width=s(5))
    c.line(cx - 12, 300, cx + 12, 300, WRAP, 12)                 # red band, matches the Assassin


def build(name, draw):
    c = Canvas()
    draw(c)
    c.save(name)


if __name__ == "__main__":
    build("rifle.png", rifle)
    build("shotgun.png", shotgun)
    build("pistol.png", pistol)
    build("knife.png", knife)
    build("throwing_knife.png", throwing_knife)
