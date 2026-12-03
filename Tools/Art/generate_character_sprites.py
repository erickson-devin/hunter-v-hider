"""Draws the top-down character sprites for Hunter v Hider.

Run from the repo root:  python Tools/Art/generate_character_sprites.py

Output: Assets/_Project/Resources/Sprites/Characters/*.png (512x512, transparent).
Every figure faces image-up, which PlayerSpriteVisual maps to the player's forward.
Shapes are drawn at 4x and downsampled for antialiasing. Edit the palettes or the
draw functions here and re-run; don't hand-edit the PNGs.
"""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter

SIZE = 512
SS = 4  # supersampling factor
OUT = Path(__file__).resolve().parents[2] / "Assets/_Project/Resources/Sprites/Characters"

OUTLINE = (14, 16, 22, 255)
SKIN = (224, 184, 150, 255)

POLICE = dict(
    body=(38, 66, 120, 255), body_light=(58, 94, 160, 255), limb=(30, 52, 96, 255),
    head=(24, 38, 70, 255), head_light=(52, 78, 128, 255), accent=(236, 240, 248, 255),
    glove=(20, 24, 32, 255),
)
ASSASSIN = dict(
    body=(44, 44, 52, 255), body_light=(66, 66, 78, 255), limb=(34, 34, 40, 255),
    head=(26, 26, 32, 255), head_light=(54, 54, 64, 255), accent=(196, 40, 48, 255),
    glove=(20, 20, 24, 255),
)
NEUTRAL = dict(
    body=(120, 126, 136, 255), body_light=(150, 156, 166, 255), limb=(98, 104, 114, 255),
    head=(84, 90, 100, 255), head_light=(124, 130, 140, 255), accent=(210, 214, 220, 255),
    glove=(60, 64, 72, 255),
)


def s(v):
    return int(round(v * SS))


class Canvas:
    def __init__(self):
        self.img = Image.new("RGBA", (SIZE * SS, SIZE * SS), (0, 0, 0, 0))
        self.d = ImageDraw.Draw(self.img)

    def ellipse(self, cx, cy, rx, ry, fill, outline=OUTLINE, width=5):
        self.d.ellipse([s(cx - rx), s(cy - ry), s(cx + rx), s(cy + ry)], fill=fill,
                       outline=outline, width=s(width) if outline else 0)

    def poly(self, pts, fill, outline=OUTLINE, width=5):
        p = [(s(x), s(y)) for x, y in pts]
        self.d.polygon(p, fill=fill)
        if outline:
            self.d.line(p + [p[0]], fill=outline, width=s(width), joint="curve")

    def limb(self, x0, y0, x1, y1, thickness, fill):
        """A rounded limb: outline pass then fill pass."""
        for extra, colour in ((5, OUTLINE), (0, fill)):
            w = s(thickness + extra * 2)
            self.d.line([(s(x0), s(y0)), (s(x1), s(y1))], fill=colour, width=w)
            r = (thickness / 2) + extra
            for x, y in ((x0, y0), (x1, y1)):
                self.d.ellipse([s(x - r), s(y - r), s(x + r), s(y + r)], fill=colour)

    def rrect(self, x0, y0, x1, y1, radius, fill, outline=None, width=4):
        self.d.rounded_rectangle([s(x0), s(y0), s(x1), s(y1)], radius=s(radius), fill=fill,
                                 outline=outline, width=s(width) if outline else 0)

    def shadow(self, cx, cy, rx, ry):
        layer = Image.new("RGBA", self.img.size, (0, 0, 0, 0))
        ImageDraw.Draw(layer).ellipse([s(cx - rx), s(cy - ry), s(cx + rx), s(cy + ry)], fill=(0, 0, 0, 110))
        layer = layer.filter(ImageFilter.GaussianBlur(s(14)))
        self.img = Image.alpha_composite(layer, self.img)
        self.d = ImageDraw.Draw(self.img)

    def save(self, name):
        OUT.mkdir(parents=True, exist_ok=True)
        self.img.resize((SIZE, SIZE), Image.LANCZOS).save(OUT / name)
        print("wrote", (OUT / name).relative_to(OUT.parents[4]))


def arms_ready(c, p):
    """Both arms forward, hands meeting where the 3D weapon sits."""
    c.limb(150, 262, 196, 168, 46, p["limb"])
    c.limb(196, 168, 238, 108, 40, p["limb"])
    c.limb(362, 262, 316, 168, 46, p["limb"])
    c.limb(316, 168, 274, 108, 40, p["limb"])
    c.ellipse(238, 104, 22, 22, p["glove"])
    c.ellipse(274, 104, 22, 22, p["glove"])


def police(c, p, badge=True):
    arms_ready(c, p)
    c.ellipse(256, 276, 152, 92, p["body"])                      # shoulders
    c.rrect(176, 222, 336, 342, 34, p["body_light"], OUTLINE)     # vest
    if badge:
        c.rrect(196, 300, 316, 326, 8, p["accent"])               # back panel stripe
        c.rrect(140, 250, 168, 300, 10, p["accent"])              # shoulder patches
        c.rrect(344, 250, 372, 300, 10, p["accent"])
    c.ellipse(256, 244, 74, 78, p["head"])                        # helmet
    c.ellipse(256, 236, 50, 50, p["head_light"], outline=None)    # helmet crown highlight
    c.rrect(204, 176, 308, 198, 10, (90, 170, 220, 255), OUTLINE)  # visor at the front


def assassin(c, p):
    # scarf tails trailing behind
    c.poly([(236, 330), (206, 440), (238, 452), (262, 344)], p["accent"])
    c.poly([(268, 336), (290, 426), (318, 412), (294, 326)], p["accent"])
    # arms: left forward, right drawn back with the blade
    c.limb(168, 266, 204, 178, 40, p["limb"])
    c.limb(204, 178, 232, 122, 34, p["limb"])
    c.ellipse(232, 118, 20, 20, p["glove"])
    c.limb(344, 266, 372, 196, 40, p["limb"])
    c.limb(372, 196, 356, 136, 34, p["limb"])
    c.ellipse(356, 132, 20, 20, p["glove"])
    c.poly([(350, 116), (356, 48), (366, 116)], (214, 220, 228, 255), OUTLINE, 4)  # blade
    c.ellipse(256, 280, 128, 84, p["body"])                       # shoulders, narrower than police
    c.poly([(176, 262), (256, 232), (336, 262), (300, 340), (212, 340)], p["body_light"], OUTLINE)  # cloak back
    # hood: teardrop pointing forward
    c.poly([(256, 150), (318, 214), (326, 262), (296, 312), (256, 326), (216, 312), (186, 262), (194, 214)],
           p["head"])
    c.ellipse(256, 256, 44, 48, p["head_light"], outline=None)
    c.rrect(232, 166, 280, 182, 8, p["accent"])                   # red brow mark, shows facing


def down(c, p, hooded):
    """Eliminated: flat on the ground, limbs splayed, head turned."""
    c.limb(206, 330, 176, 440, 44, p["limb"])                     # legs
    c.limb(306, 330, 350, 432, 44, p["limb"])
    c.limb(150, 262, 70, 212, 42, p["limb"])                      # arms out
    c.limb(362, 262, 446, 300, 42, p["limb"])
    c.ellipse(64, 208, 20, 20, p["glove"])
    c.ellipse(452, 304, 20, 20, p["glove"])
    c.ellipse(256, 280, 140, 92, p["body"])
    c.rrect(184, 226, 328, 344, 34, p["body_light"], OUTLINE)
    if hooded:
        c.poly([(236, 140), (300, 176), (322, 232), (290, 272), (240, 276), (204, 240), (200, 186)], p["head"])
        c.rrect(246, 158, 290, 172, 7, p["accent"])
    else:
        c.rrect(204, 304, 308, 326, 8, p["accent"])
        c.ellipse(268, 206, 70, 72, p["head"])
        c.ellipse(274, 200, 46, 46, p["head_light"], outline=None)
    # an X over the body reads as "out" even when dimmed
    for a, b in (((214, 244), (298, 328)), ((298, 244), (214, 328))):
        c.d.line([(s(a[0]), s(a[1])), (s(b[0]), s(b[1]))], fill=(232, 60, 60, 255), width=s(12))


def build(name, draw):
    c = Canvas()
    draw(c)
    c.shadow(256, 292, 170, 120)
    c.save(name)


if __name__ == "__main__":
    build("police.png", lambda c: police(c, POLICE))
    build("assassin.png", lambda c: assassin(c, ASSASSIN))
    build("unassigned.png", lambda c: police(c, NEUTRAL, badge=False))
    build("police_down.png", lambda c: down(c, POLICE, hooded=False))
    build("assassin_down.png", lambda c: down(c, ASSASSIN, hooded=True))
