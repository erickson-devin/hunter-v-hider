"""Draws the combat effect, trap and cover art for Hunter v Hider.

Run from the repo root:  python Tools/Art/generate_gameplay_sprites.py

Output:
  Assets/_Project/Resources/Sprites/Effects/*.png   muzzle_flash, tracer, slash_arc, hit_spark,
                                                    wall_spark, ping_ring (white, tinted in code)
  Assets/_Project/Resources/Sprites/Traps/*.png     alarm, snare, snare_sprung
  Assets/_Project/Resources/Tiles/crate_top.png     texture for the movable cover

Sprites import at 320 px per unit, so a 256 px sprite is 0.8 m at scale 1. Anything with a direction
points image-up. Shapes are drawn at 4x and downsampled; glows are blurred copies. Seeded, so re-running
gives identical files. Edit here and re-run; don't hand-edit the PNGs.
"""
import math
import random
from pathlib import Path
from PIL import Image, ImageChops, ImageDraw, ImageFilter

SS = 4
ROOT = Path(__file__).resolve().parents[2] / "Assets/_Project/Resources"
EFFECTS = ROOT / "Sprites/Effects"
TRAPS = ROOT / "Sprites/Traps"
TILES = ROOT / "Tiles"


def canvas(w, h):
    img = Image.new("RGBA", (w * SS, h * SS), (0, 0, 0, 0))
    return img, ImageDraw.Draw(img)


def s(v):
    return int(round(v * SS))


def pts(points):
    return [(s(x), s(y)) for x, y in points]


def finish(img, w, h, glow=0.0, glow_strength=1.0):
    """Downsample, optionally laying a blurred copy underneath as a glow."""
    if glow > 0:
        halo = img.filter(ImageFilter.GaussianBlur(glow * SS))
        if glow_strength != 1.0:
            a = halo.getchannel("A").point(lambda v: min(255, int(v * glow_strength)))
            halo.putalpha(a)
        img = Image.alpha_composite(halo, img)
    return img.resize((w, h), Image.LANCZOS)


def save(img, folder, name):
    folder.mkdir(parents=True, exist_ok=True)
    img.save(folder / name)
    print("wrote", (folder / name).relative_to(ROOT.parents[2]))


def star(cx, cy, spikes, r_outer, r_inner, rng=None, jitter=0.0, rotation=0.0):
    out = []
    for i in range(spikes * 2):
        r = r_outer if i % 2 == 0 else r_inner
        if rng and i % 2 == 0:
            r *= 1.0 + rng.uniform(-jitter, jitter)
        a = rotation + math.pi * i / spikes
        out.append((cx + math.sin(a) * r, cy - math.cos(a) * r))
    return out


# ───────────────────────────── Effects ─────────────────────────────

def muzzle_flash():
    """A flame tongue from the image centre toward the top, with two side jets."""
    w = h = 256
    img, d = canvas(w, h)
    cx, cy = w / 2, h / 2 + 70
    d.polygon(pts([(cx, cy - 190), (cx + 34, cy - 60), (cx + 80, cy - 40), (cx + 30, cy - 14),
                   (cx + 16, cy + 20), (cx, cy + 4), (cx - 16, cy + 20), (cx - 30, cy - 14),
                   (cx - 80, cy - 40), (cx - 34, cy - 60)]), fill=(255, 176, 60, 235))
    d.polygon(pts([(cx, cy - 150), (cx + 18, cy - 50), (cx + 38, cy - 34), (cx + 12, cy - 16),
                   (cx, cy - 4), (cx - 12, cy - 16), (cx - 38, cy - 34), (cx - 18, cy - 50)]),
              fill=(255, 244, 200, 255))
    return finish(img, w, h, glow=7, glow_strength=0.9)


def tracer():
    """A streak along image-up that fills the canvas height: bright core, soft edge."""
    w, h = 32, 256
    img, d = canvas(w, h)
    cx = w / 2
    d.polygon(pts([(cx, 0), (cx + 5, 40), (cx + 3, h), (cx - 3, h), (cx - 5, 40)]), fill=(255, 214, 130, 150))
    d.polygon(pts([(cx, 0), (cx + 2, 30), (cx + 1, h), (cx - 1, h), (cx - 2, 30)]), fill=(255, 250, 225, 255))
    out = finish(img, w, h, glow=2.5)
    # Fade the tail (image bottom = the muzzle end) so a tracer looks like it is moving away.
    fade = Image.linear_gradient("L").resize((w, h)).point(lambda v: int(255 - v * 0.75))
    out.putalpha(ImageChops.multiply(out.getchannel("A"), fade))
    return out


def slash_arc():
    """A crescent in the upper half, curving around the image centre (the attacker)."""
    w = h = 512
    img, d = canvas(w, h)
    cx = cy = w / 2
    outer, sweep = 240.0, math.radians(58)
    poly = []
    steps = 40
    for i in range(steps + 1):                       # outer edge, left to right
        a = -sweep + 2 * sweep * i / steps
        poly.append((cx + math.sin(a) * outer, cy - math.cos(a) * outer))
    for i in range(steps + 1):                       # inner edge back: thick in the middle, pointed tips
        a = sweep - 2 * sweep * i / steps
        thickness = 62.0 * (1.0 - (abs(a) / sweep) ** 2)
        r = outer - thickness
        poly.append((cx + math.sin(a) * r, cy - math.cos(a) * r))
    d.polygon(pts(poly), fill=(236, 240, 250, 235))
    core = []
    for i in range(steps + 1):
        a = -sweep * 0.9 + 2 * sweep * 0.9 * i / steps
        core.append((cx + math.sin(a) * (outer - 6), cy - math.cos(a) * (outer - 6)))
    d.line(pts(core), fill=(255, 255, 255, 255), width=s(7), joint="curve")
    return finish(img, w, h, glow=6, glow_strength=0.8)


def burst(colour_outer, colour_inner, seed, spikes=9):
    w = h = 256
    rng = random.Random(seed)
    img, d = canvas(w, h)
    cx = cy = w / 2
    rot = rng.uniform(0, math.pi)
    d.polygon(pts(star(cx, cy, spikes, 112, 34, rng, 0.28, rot)), fill=colour_outer)
    d.polygon(pts(star(cx, cy, spikes, 62, 22, rng, 0.2, rot + 0.3)), fill=colour_inner)
    for _ in range(10):                               # flying flecks
        a, r = rng.uniform(0, math.tau), rng.uniform(70, 118)
        x, y, rad = cx + math.sin(a) * r, cy - math.cos(a) * r, rng.uniform(3, 7)
        d.ellipse([s(x - rad), s(y - rad), s(x + rad), s(y + rad)], fill=colour_outer)
    return finish(img, w, h, glow=5, glow_strength=0.8)


def ping_ring():
    """White ring with a centre dot and four ticks. PingOverlay tints it."""
    w = h = 256
    img, d = canvas(w, h)
    cx = cy = w / 2
    white = (255, 255, 255, 255)
    d.ellipse([s(cx - 96), s(cy - 96), s(cx + 96), s(cy + 96)], outline=white, width=s(11))
    d.ellipse([s(cx - 58), s(cy - 58), s(cx + 58), s(cy + 58)], outline=(255, 255, 255, 150), width=s(5))
    d.ellipse([s(cx - 15), s(cy - 15), s(cx + 15), s(cy + 15)], fill=white)
    for dx, dy in ((0, -1), (1, 0), (0, 1), (-1, 0)):
        d.line([(s(cx + dx * 100), s(cy + dy * 100)), (s(cx + dx * 124), s(cy + dy * 124))], fill=white, width=s(11))
    return finish(img, w, h, glow=4, glow_strength=0.7)


# ───────────────────────────── Traps ─────────────────────────────

OUTLINE = (10, 12, 16, 255)
METAL = (96, 102, 116, 255)
METAL_DARK = (52, 56, 66, 255)


def alarm():
    """Tripwire: two small emitters with a thin red beam between them."""
    w = h = 256
    img, d = canvas(w, h)
    cy = h / 2
    d.line([(s(40), s(cy)), (s(216), s(cy))], fill=(255, 70, 60, 90), width=s(14))
    d.line([(s(40), s(cy)), (s(216), s(cy))], fill=(255, 120, 100, 255), width=s(4))
    for x in (34, 222):
        d.rounded_rectangle([s(x - 22), s(cy - 30), s(x + 22), s(cy + 30)], radius=s(8), fill=METAL_DARK,
                            outline=OUTLINE, width=s(5))
        d.ellipse([s(x - 9), s(cy - 9), s(x + 9), s(cy + 9)], fill=(255, 90, 70, 255), outline=OUTLINE, width=s(3))
    return finish(img, w, h)


def snare(sprung):
    """A toothed ring on the floor. Open and armed, or snapped shut."""
    w = h = 256
    img, d = canvas(w, h)
    cx = cy = w / 2
    plate = (150, 44, 40, 255) if not sprung else (70, 72, 80, 255)
    if not sprung:
        d.polygon(pts(star(cx, cy, 14, 112, 86)), fill=METAL, outline=OUTLINE)
        d.ellipse([s(cx - 88), s(cy - 88), s(cx + 88), s(cy + 88)], fill=METAL_DARK, outline=OUTLINE, width=s(5))
        d.ellipse([s(cx - 60), s(cy - 60), s(cx + 60), s(cy + 60)], fill=(0, 0, 0, 0), outline=OUTLINE, width=s(5))
        d.ellipse([s(cx - 30), s(cy - 30), s(cx + 30), s(cy + 30)], fill=plate, outline=OUTLINE, width=s(5))
    else:
        # Jaws closed: two toothed halves meeting on the centre line.
        d.ellipse([s(cx - 100), s(cy - 46), s(cx + 100), s(cy + 46)], fill=METAL_DARK, outline=OUTLINE, width=s(5))
        teeth = []
        for i in range(13):
            x = cx - 90 + i * 15
            teeth.append((x, cy - 12 if i % 2 == 0 else cy + 12))
        d.line(pts(teeth), fill=METAL, width=s(9), joint="curve")
        d.line(pts(teeth), fill=OUTLINE, width=s(3), joint="curve")
        d.ellipse([s(cx - 16), s(cy - 16), s(cx + 16), s(cy + 16)], fill=plate, outline=OUTLINE, width=s(4))
    return finish(img, w, h)


# ───────────────────────────── Cover ─────────────────────────────

def crate_top():
    """Wooden crate lid: planks, a frame and a cross brace. Opaque, one crate per image."""
    size = 512
    rng = random.Random(71)
    img = Image.new("RGB", (size, size), (128, 92, 56))
    d = ImageDraw.Draw(img)
    planks = 6
    pw = size / planks
    for i in range(planks):
        t = rng.randint(-12, 12)
        d.rectangle([int(i * pw), 0, int((i + 1) * pw), size], fill=(128 + t, 92 + t, 56 + t))
        d.rectangle([int(i * pw), 0, int(i * pw) + 3, size], fill=(74, 50, 30))
    noise = Image.new("L", (size, size))
    noise.putdata([rng.randrange(96, 160) for _ in range(size * size)])
    noise = noise.filter(ImageFilter.GaussianBlur(1.2))
    img = ImageChops.multiply(img, Image.merge("RGB", [noise.point(lambda v: min(255, v * 2))] * 3))
    d = ImageDraw.Draw(img)
    frame, dark = (150, 110, 68), (58, 38, 22)
    d.line([(40, 40), (size - 40, size - 40)], fill=dark, width=58)
    d.line([(40, 40), (size - 40, size - 40)], fill=frame, width=46)
    d.line([(size - 40, 40), (40, size - 40)], fill=dark, width=58)
    d.line([(size - 40, 40), (40, size - 40)], fill=frame, width=46)
    d.rectangle([0, 0, size - 1, size - 1], outline=dark, width=54)
    d.rectangle([6, 6, size - 7, size - 7], outline=frame, width=42)
    for x in (27, size - 27):
        for y in (27, size - 27):
            d.ellipse([x - 8, y - 8, x + 8, y + 8], fill=(40, 42, 48))
    return img


if __name__ == "__main__":
    save(muzzle_flash(), EFFECTS, "muzzle_flash.png")
    save(tracer(), EFFECTS, "tracer.png")
    save(slash_arc(), EFFECTS, "slash_arc.png")
    save(burst((225, 40, 40, 235), (255, 170, 150, 255), seed=3), EFFECTS, "hit_spark.png")
    save(burst((255, 214, 150, 225), (255, 255, 240, 255), seed=8, spikes=7), EFFECTS, "wall_spark.png")
    save(ping_ring(), EFFECTS, "ping_ring.png")
    save(alarm(), TRAPS, "alarm.png")
    save(snare(False), TRAPS, "snare.png")
    save(snare(True), TRAPS, "snare_sprung.png")
    save(crate_top(), TILES, "crate_top.png")
