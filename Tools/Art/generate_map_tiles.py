"""Draws the seamless map tile textures for Hunter v Hider.

Run from the repo root:  python Tools/Art/generate_map_tiles.py

Output: Assets/_Project/Resources/Tiles/*.png (512x512, opaque, tileable).
MapTileVisuals maps one image onto TILE_METRES of world space (see MapTileVisuals.TileSize),
so a 512 px tile holding a 2x2 grid of slabs gives 1 m slabs when TileSize is 2.
Noise is seeded, so re-running gives identical files. Edit here and re-run.
"""
import random
from pathlib import Path
from PIL import Image, ImageChops, ImageDraw, ImageFilter

SIZE = 512
OUT = Path(__file__).resolve().parents[2] / "Assets/_Project/Resources/Tiles"


def tileable_noise(seed, blur, size=SIZE):
    """Greyscale noise (mean ~128) that wraps cleanly at the edges."""
    rng = random.Random(seed)
    base = Image.new("L", (size, size))
    base.putdata([rng.randrange(256) for _ in range(size * size)])
    big = Image.new("L", (size * 3, size * 3))
    for ix in range(3):
        for iy in range(3):
            big.paste(base, (ix * size, iy * size))
    big = big.filter(ImageFilter.GaussianBlur(blur))
    return big.crop((size, size, size * 2, size * 2))


def stretch(img, strength):
    """Recentre blurred noise on 128 and scale its contrast."""
    return img.point(lambda v: max(0, min(255, int(128 + (v - 128) * strength))))


def shade(colour, noise, amount):
    """A flat colour modulated by noise: amount is the +- range in 0..255 units."""
    layers = []
    for ch in colour:
        layers.append(noise.point(lambda v, ch=ch: max(0, min(255, int(ch + (v - 128) / 128.0 * amount)))))
    return Image.merge("RGB", layers)


def surface(colour, seed, grain=10, blotch=12):
    fine = stretch(tileable_noise(seed, 0.8), 3.0)
    coarse = stretch(tileable_noise(seed + 1, 18), 14.0)
    mixed = ImageChops.add(fine, coarse, scale=2.0)
    return shade(colour, mixed, grain + blotch)


def grid_lines(img, cells_x, cells_y, colour, width, highlight=None):
    """Seams on a wrapping grid: half of each edge seam is drawn on both sides."""
    d = ImageDraw.Draw(img)
    for i in range(cells_x + 1):
        x = round(i * SIZE / cells_x)
        d.rectangle([x - width // 2, 0, x + width // 2 - 1 + width % 2, SIZE], fill=colour)
        if highlight:
            d.rectangle([x + width // 2 + 1, 0, x + width // 2 + 1, SIZE], fill=highlight)
    for j in range(cells_y + 1):
        y = round(j * SIZE / cells_y)
        d.rectangle([0, y - width // 2, SIZE, y + width // 2 - 1 + width % 2], fill=colour)
        if highlight:
            d.rectangle([0, y + width // 2 + 1, SIZE, y + width // 2 + 1], fill=highlight)


def floor_concrete():
    """Corridors and open ground: dark blue-grey 1 m slabs."""
    img = surface((40, 45, 56), seed=11)
    grid_lines(img, 2, 2, (22, 25, 32), 6, highlight=(52, 58, 70))
    return img


def floor_room():
    """Inside rooms: warm dark planks, so a room reads differently from a corridor."""
    img = surface((66, 50, 38), seed=23, grain=8, blotch=10)
    d = ImageDraw.Draw(img)
    planks = 8
    pw = SIZE // planks
    rng = random.Random(5)
    for i in range(planks):
        tint = rng.randint(-9, 9)
        overlay = Image.new("RGB", (pw, SIZE), (128 + tint, 128 + tint, 128 + tint))
        strip = img.crop((i * pw, 0, (i + 1) * pw, SIZE))
        img.paste(ImageChops.add(strip, overlay, offset=-128), (i * pw, 0))
        d.rectangle([i * pw, 0, i * pw + 2, SIZE], fill=(34, 25, 19))            # plank seam
        joint = (i * 197) % SIZE                                                   # staggered end joints
        d.rectangle([i * pw, joint, (i + 1) * pw, joint + 2], fill=(34, 25, 19))
    return img


def floor_staging():
    """Lobby and Police staging pads: neutral grey with a painted grid."""
    img = surface((50, 52, 56), seed=37)
    grid_lines(img, 1, 1, (86, 90, 96), 4)
    return img


def wall_top():
    """Top of a wall, the face the camera sees most: light plaster so walls stand out."""
    return surface((150, 152, 158), seed=41, grain=8, blotch=8)


def wall_side():
    """Wall faces: mid-grey blocks in a running bond."""
    img = surface((112, 114, 122), seed=53, grain=8, blotch=8)
    d = ImageDraw.Draw(img)
    rows, cols = 4, 2
    rh, cw = SIZE // rows, SIZE // cols
    mortar = (70, 72, 80)
    for r in range(rows + 1):
        d.rectangle([0, r * rh - 2, SIZE, r * rh + 1], fill=mortar)
    for r in range(rows):
        offset = (cw // 2) if r % 2 else 0
        for c in range(cols + 1):
            x = (c * cw + offset) % SIZE
            d.rectangle([x - 2, r * rh, x + 1, (r + 1) * rh], fill=mortar)
    return img


def save(img, name):
    OUT.mkdir(parents=True, exist_ok=True)
    img.save(OUT / name)
    print("wrote", (OUT / name).relative_to(OUT.parents[2]))


if __name__ == "__main__":
    save(floor_concrete(), "floor_concrete.png")
    save(floor_room(), "floor_room.png")
    save(floor_staging(), "floor_staging.png")
    save(wall_top(), "wall_top.png")
    save(wall_side(), "wall_side.png")
