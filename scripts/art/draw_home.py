"""Render the original 40-pixel-per-unit residential set. Run with uv run python scripts/art/draw_home.py."""

import json
import random
from pathlib import Path

from PIL import Image, ImageColor, ImageDraw

ROOT = Path(__file__).resolve().parents[2]
DEST = ROOT / "apps/unity/Assets/Resources/Worlds/HomeArt"
INK = "#493c36"
WOOD = "#82533d"
TEAK = "#ab7550"
OAK = "#c89965"
GOLD = "#e1b875"
CREAM = "#f3dfaf"
MOSS = "#68806c"
PINE = "#425b52"
HONEY = "#d59d56"
BRICK = "#aa604e"
RUST = "#bf7559"
NAVY = "#445d63"


def canvas(width, height):
    im = Image.new("RGBA", (width, height))
    return im, ImageDraw.Draw(im)


def box(d, x, y, w, h, color, edge=None, width=1):
    d.rectangle((x, y, x + w - 1, y + h - 1), fill=color, outline=edge, width=width)


def oval(d, x, y, w, h, color, edge=None, width=1):
    d.ellipse((x, y, x + w - 1, y + h - 1), fill=color, outline=edge, width=width)


def line(d, xy, color, width=1):
    d.line(xy, fill=color, width=width)


def poly(d, xy, fill, edge=None, width=1):
    d.polygon(xy, fill=fill)
    if edge:
        line(d, [*xy, xy[0]], edge, width)


def diamond(d, x, y, rx, ry, fill, edge=None):
    poly(d, [(x - rx, y), (x, y - ry), (x + rx, y), (x, y + ry)], fill, edge)


def frame(d, x, y, w, h, rim=7):
    box(d, x + 3, y + 4, w, h, "#746d58")
    box(d, x, y, w, h, WOOD, INK, 2)
    box(d, x + 2, y + 2, w - 4, 2, GOLD)
    box(d, x + 2, y + 4, 2, h - 8, OAK)
    box(d, x + rim - 2, y + rim - 2, w - rim * 2 + 4, h - rim * 2 + 4, INK)


def shelf(d, x, y, w):
    for at in (x + 10, x + w - 15):
        poly(d, [(at, y + 4), (at + 10, y + 4), (at + 3, y + 15), (at, y + 15)], TEAK, WOOD)
    box(d, x, y, w, 7, TEAK, INK)
    box(d, x + 1, y + 1, w - 2, 2, GOLD)


def plant(d, x, base, scale=1, seed=1, flowers=False):
    """Small painted leaves grow from a clay pot. Coordinates refer to the bottom center."""
    rand = random.Random(seed)
    s = scale
    for i in range(12):
        dx = rand.randint(-14, 14) * s
        dy = rand.randint(9, 29) * s
        a, b = x + dx, base - 13 * s - dy
        line(d, [(x, base - 10 * s), (a, b)], PINE, s)
        side = -1 if dx < 0 else 1
        poly(
            d,
            [
                (a, b + 5 * s),
                (a - side * 4 * s, b),
                (a + side * 3 * s, b - 5 * s),
                (a + side * 8 * s, b - 7 * s),
                (a + side * 7 * s, b - s),
            ],
            [MOSS, "#8b9b67", "#55765e"][i % 3],
        )
        if flowers and i % 3 == 0:
            oval(d, a - 3 * s, b - 6 * s, 6 * s, 5 * s, [RUST, "#e6ad7c"][i % 2])
            box(d, a, b - 4 * s, 2 * s, 2 * s, GOLD)
    poly(
        d,
        [(x - 9 * s, base - 13 * s), (x + 9 * s, base - 13 * s), (x + 6 * s, base), (x - 6 * s, base)],
        RUST,
        WOOD,
        s,
    )
    box(d, x - 10 * s, base - 15 * s, 20 * s, 4 * s, "#ce9264", WOOD, s)
    box(d, x - 6 * s, base - 8 * s, 2 * s, 5 * s, "#dda979")


def books(d, x, y, heights):
    colors = [PINE, BRICK, "#cbab6e", NAVY, "#978073", MOSS]
    for i, h in enumerate(heights):
        w = 6 + i % 3
        box(d, x, y - h, w, h, colors[i % len(colors)], INK)
        box(d, x + 1, y - h + 4, w - 2, 1, GOLD)
        if h > 18:
            box(d, x + 2, y - 6, w - 4, 2, CREAM)
        x += w


def jar(d, x, y, w, h, shade):
    poly(
        d,
        [
            (x + w // 3, y - h),
            (x + w * 2 // 3, y - h),
            (x + w * 2 // 3, y - h + 4),
            (x + w - 2, y - h + 7),
            (x + w, y - 4),
            (x + w - 3, y),
            (x + 3, y),
            (x, y - 4),
            (x + 2, y - h + 7),
            (x + w // 3, y - h + 4),
        ],
        shade,
        INK,
    )
    box(d, x + w // 3 - 1, y - h - 1, w // 3 + 2, 3, GOLD, WOOD)
    box(d, x + 4, y - h + 9, 2, max(2, h // 4), CREAM)


def window(image, x, y, w, h, night):
    d = ImageDraw.Draw(image)
    frame(d, x, y, w, h, 9)
    ix, iy = x + 8, y + 8
    iw, ih = w - 16, h - 16
    # Draw the view on a clipped pane so foliage never crosses the timber frame.
    sky, p = canvas(iw, ih)
    for i, color in enumerate(["#9bbcc2", "#aecacc", "#c2d5ca", "#d8dfc6"]):
        box(p, 0, i * ih // 4, iw, ih // 4 + 2, color)
    for cx, cy, ww in [(11, 19, 33), (iw - 32, 12, 40), (iw // 2, 32, 31)]:
        box(p, cx, cy, ww, 4, "#e8e7c9")
        box(p, cx + 7, cy - 3, ww // 2, 3, "#e8e7c9")
    poly(
        p,
        [
            (0, ih),
            (0, int(ih * 0.64)),
            (iw // 5, int(ih * 0.40)),
            (iw // 3, int(ih * 0.56)),
            (iw * 2 // 3, int(ih * 0.30)),
            (iw, int(ih * 0.55)),
            (iw, ih),
        ],
        "#8fae9a",
    )
    poly(
        p,
        [
            (0, ih),
            (0, int(ih * 0.76)),
            (iw // 4, int(ih * 0.55)),
            (iw // 2, int(ih * 0.77)),
            (iw * 3 // 4, int(ih * 0.45)),
            (iw, int(ih * 0.67)),
            (iw, ih),
        ],
        "#739783",
    )
    rnd = random.Random(313 + x)
    for j in range(31):
        cx = rnd.randrange(-10, iw + 10)
        cy = rnd.randrange(int(ih * 0.69), ih + 2)
        oval(p, cx - 11, cy - 7, 25, 18, ["#7f986d", "#91a271", "#647f63"][j % 3])
        box(p, cx - 4, cy - 6, 6, 1, "#a5b27d")
    for cx, cy in [(iw // 4, int(ih * 0.66)), (iw * 3 // 4, int(ih * 0.75))]:
        box(p, cx, cy, 16, 10, "#e2c696", WOOD)
        poly(p, [(cx - 3, cy), (cx + 7, cy - 10), (cx + 19, cy)], "#a9715f")
        box(p, cx + 7, cy + 4, 3, 5, NAVY)
    for cx in range(-3, iw, 13):
        box(p, cx, ih - 8 + (cx % 3), 4, 2, "#aaba80")
    if night:
        swatches = {
            "#9bbcc2": "#28384f",
            "#aecacc": "#324258",
            "#c2d5ca": "#435165",
            "#d8dfc6": "#596777",
            "#e8e7c9": "#516175",
            "#8fae9a": "#485b6a",
            "#739783": "#394f58",
            "#7f986d": "#334d4d",
            "#91a271": "#435a53",
            "#647f63": "#2c4143",
            "#a5b27d": "#53695d",
            "#aaba80": "#596d61",
            "#e2c696": "#66716a",
            "#a9715f": "#4e524e",
            WOOD: "#364142",
            NAVY: "#ffce76",
        }
        mapped = {ImageColor.getcolor(a, "RGBA"): ImageColor.getcolor(b, "RGBA") for a, b in swatches.items()}
        pixels = sky.load()
        for sy in range(ih):
            for sx in range(iw):
                pixels[sx, sy] = mapped.get(pixels[sx, sy], pixels[sx, sy])
        for j in range(14):
            sx, sy = rnd.randrange(3, iw - 3), rnd.randrange(3, max(6, ih // 4))
            box(p, sx, sy, 2 if j % 4 == 0 else 1, 1, "#ebe2bc")
        if w > 120:
            oval(p, iw * 3 // 5, 5, 12, 12, "#f4dc9f")
            oval(p, iw * 3 // 5 + 4, 3, 10, 11, "#28384f")
    image.paste(sky, (ix, iy))
    for j in range(1, 4):
        mx = ix + j * iw // 4
        box(d, mx - 2, iy, 5, ih, WOOD)
        box(d, mx - 2, iy, 1, ih, GOLD)
    box(d, ix, iy + int(ih * 0.53), iw, 5, WOOD)
    box(d, ix, iy + int(ih * 0.53), iw, 1, GOLD)
    shelf(d, x - 7, y + h - 1, w + 14)
    rod_y = y - 8
    box(d, x - 8, rod_y, w + 16, 4, WOOD, INK)
    for xx in [x - 11, x + w + 5]:
        oval(d, xx, rod_y - 2, 7, 7, GOLD, WOOD)
    for right in (False, True):

        def xx(n, right=right):
            return x + w - n if right else x + n

        poly(
            d,
            [
                (xx(-1), y - 4),
                (xx(31), y - 4),
                (xx(30), y + 10),
                (xx(25), y + 34),
                (xx(13), y + h // 2),
                (xx(21), y + h - 7),
                (xx(-3), y + h - 3),
            ],
            "#be795a",
            WOOD,
            2,
        )
        for c, offset in [(GOLD, 3), ("#d69465", 11), ("#9c654e", 20)]:
            line(d, [(xx(offset), y - 2), (xx(offset - 1), y + 19), (xx(6 + offset // 4), y + h // 2)], c, 2)
        line(d, [(xx(0), y + h // 2 + 1), (xx(15), y + h // 2 - 4)], GOLD, 3)
        box(d, xx(8), y + h // 2 + 2, 2, 8, GOLD)


def painting(d, x, y, w, h, night=False):
    frame(d, x, y, w, h, 5)
    a, b = x + 5, y + 5
    box(d, a, b, w - 10, h - 10, "#859e9c" if night else "#d7bd8a")
    oval(d, a + w // 2, b + 3, 7, 7, CREAM)
    for dx, dy, c in [(0, 0.48, "#8aa188"), (0, 0.66, "#6d8870"), (0, 0.81, PINE)]:
        yy = b + int((h - 10) * dy)
        poly(
            d,
            [
                (a, yy + 3),
                (a + w // 4, yy - 5),
                (a + w // 2, yy + 3),
                (a + w * 3 // 4, yy - 8),
                (x + w - 6, yy),
                (x + w - 6, y + h - 6),
                (a, y + h - 6),
            ],
            c,
        )


def front_door(d, night):
    x, y, w, h = 86, 78, 88, 170
    frame(d, x - 6, y - 6, w + 12, h + 8, 7)
    box(d, x, y, w, h, "#647f71", PINE, 2)
    box(d, x + 4, y + 2, 3, h - 5, "#a0ab84")
    for px in [x + 10, x + 35, x + 60]:
        box(d, px, y + 13, 18, 42, PINE, INK, 2)
        box(d, px + 3, y + 16, 12, 35, "#495c6a" if night else "#b6ccc0")
        poly(
            d,
            [(px + 3, y + 38), (px + 15, y + 24), (px + 15, y + 33), (px + 3, y + 48)],
            "#718083" if night else "#d4debe",
        )
    for px in (x + 10, x + 46):
        for py, ph in [(y + 69, 42), (y + 118, 31)]:
            box(d, px, py, 29, ph, "#91a088", PINE, 2)
            box(d, px + 3, py + 3, 23, ph - 6, "#6f8876", MOSS)
    box(d, x + 70, y + 85, 9, 18, WOOD, INK)
    oval(d, x + 69, y + 86, 10, 7, GOLD, WOOD)
    box(d, x + 73, y + 98, 2, 3, INK)
    box(d, x - 9, y + h - 1, w + 18, 6, TEAK, WOOD)
    # Peg rail, satchel, and a pair of boots by the threshold.
    shelf(d, 18, 128, 55)
    for peg in (27, 47, 62):
        oval(d, peg, 132, 4, 5, GOLD, WOOD)
    line(d, [(26, 137), (21, 157), (33, 157), (27, 137)], WOOD, 2)
    poly(d, [(18, 154), (36, 154), (39, 175), (16, 175)], BRICK, INK, 2)
    box(d, 20, 156, 13, 4, RUST)
    line(d, [(55, 139), (53, 190), (62, 191)], PINE, 3)
    poly(d, [(53, 145), (49, 181), (63, 181)], NAVY, INK)
    for sx in (33, 47):
        poly(
            d,
            [(sx, 234), (sx + 10, 234), (sx + 8, 246), (sx + 15, 249), (sx + 15, 252), (sx - 1, 252)],
            TEAK,
            INK,
        )
        box(d, sx + 1, 235, 8, 2, OAK)


def kitchen(d):
    # A built-in walnut dresser, embossed panels, brass pulls and glazed earthenware.
    x, y, w = 455, 175, 180
    box(d, x + 4, y + 7, w, 72, "#676859")
    box(d, x, y, w, 68, "#738477", INK, 2)
    for cx in (x + 5, x + w - 12):
        box(d, cx, y + 62, 8, 11, WOOD, INK)
    for col in range(4):
        cx = x + 5 + col * 43
        box(d, cx, y + 9, 39, 20, "#8b9884", PINE)
        box(d, cx + 2, y + 11, 35, 2, "#b4b08c")
        box(d, cx + 14, y + 16, 11, 4, GOLD, WOOD)
        box(d, cx, y + 32, 39, 29, "#8b9884", PINE)
        box(d, cx + 4, y + 36, 31, 20, "#748978", PINE)
        box(d, cx + 7, y + 39, 25, 2, "#99a58a")
    shelf(d, x - 4, y, w + 8)
    shelf(d, 477, 116, 140)
    for cx, h, wid, c in [
        (485, 19, 16, "#a9b8a4"),
        (505, 25, 19, "#c7a173"),
        (535, 16, 17, "#a3b5aa"),
        (579, 23, 15, BRICK),
        (600, 17, 10, "#dfc394"),
    ]:
        jar(d, cx, 115, wid, h, c)
    for cx in (551, 570, 592):
        line(d, [(cx, 123), (cx, 130)], WOOD, 1)
        oval(d, cx + 6, 134, 7, 7, None, WOOD)
        box(d, cx - 3, 130, 12, 13, [CREAM, "#afb6a1", GOLD][(cx % 5) % 3], WOOD)
    # Bread board, folded towels, and a ceramic teapot.
    for cx, top, ww in [(473, 141, 18), (483, 149, 19)]:
        box(d, cx + ww // 2 - 2, top - 6, 5, 9, OAK, WOOD)
        box(d, cx, top, ww, 172 - top, OAK, WOOD, 2)
        line(d, [(cx + 4, top + 5), (cx + 4, 168)], TEAK)
    for j in range(3):
        box(d, 509, 169 - j * 3, 27, 3, ["#b2b8a4", CREAM, NAVY][j])
    oval(d, 557, 148, 26, 22, "#b3b69a", WOOD, 2)
    oval(d, 576, 149, 14, 15, None, WOOD, 3)
    poly(d, [(557, 157), (548, 151), (547, 148), (553, 149), (562, 155)], "#b3b69a", WOOD)
    oval(d, 561, 145, 19, 5, "#91a38c", WOOD)
    oval(d, 568, 142, 5, 5, GOLD, WOOD)
    plant(d, 618, 174, 1, 3)


def rug(d, x, y, w, h, large=False):
    # Hand-knotted stepped medallions, border leaves and exposed warp.
    for xx in range(x + 3, x + w - 3, 4):
        line(d, [(xx, y - 3), (xx - 1, y + 2)], "#ddc393")
        line(d, [(xx, y + h - 2), (xx - 1, y + h + 2)], "#dfc797")
    box(d, x, y, w, h, WOOD)
    box(d, x + 2, y + 2, w - 4, h - 4, CREAM)
    box(d, x + 4, y + 4, w - 8, h - 8, BRICK)
    if not large:
        box(d, x + 7, y + 6, w - 14, h - 12, NAVY)
        for xx in range(x + 13, x + w - 8, 12):
            diamond(d, xx, y + h // 2, 4, 3, GOLD)
        return
    box(d, x + 8, y + 7, w - 16, h - 14, "#526b68")
    box(d, x + 21, y + 17, w - 42, h - 34, "#c69875")
    box(d, x + 24, y + 20, w - 48, h - 40, "#9d6757")
    for xx in range(x + 16, x + w - 11, 12):
        for yy in (y + 11, y + h - 11):
            diamond(d, xx, yy, 4, 2, "#c9b28c")
            box(d, xx + 5, yy, 2, 2, RUST)
    for yy in range(y + 18, y + h - 14, 11):
        for xx in (x + 13, x + w - 13):
            diamond(d, xx, yy, 3, 3, GOLD)
    for rx in range(x + 39, x + w - 27, 21):
        for ry in range(y + 29, y + h - 22, 16):
            diamond(d, rx, ry, 2, 1, "#c08468")
    for cx in (x + w // 4, x + w // 2, x + 3 * w // 4):
        cy = y + h // 2
        for a, b, col in [
            (49, 36, "#d2b389"),
            (45, 33, NAVY),
            (34, 25, "#9ba188"),
            (30, 22, "#d9bd91"),
            (21, 16, RUST),
            (12, 9, "#586e66"),
            (5, 4, CREAM),
        ]:
            diamond(d, cx, cy, a, b, col)
        for sx in (-1, 1):
            for sy in (-1, 1):
                for n in range(4):
                    xx, yy = cx + sx * (22 - n * 5), cy + sy * (7 + n * 4)
                    box(d, xx, yy, 4, 2, GOLD)
        for sx in (-1, 1):
            diamond(d, cx + sx * 52, cy, 6, 4, "#c9ae82")
    for dx in (-1, 1):
        for dy in (-1, 1):
            cx = x + w // 2 + dx * (w // 2 - 29)
            cy = y + h // 2 + dy * (h // 2 - 24)
            poly(d, [(cx, cy), (cx - dx * 36, cy), (cx, cy - dy * 21)], NAVY)


def resting_textiles(d):
    # This thin throw continues out of the wicker nest. Its tapered outline and
    # fringe leave the floorboards visible between the throw and the doormat.
    edge = [
        (198, 284),
        (225, 283),
        (226, 289),
        (234, 298),
        (232, 303),
        (238, 308),
        (233, 312),
        (218, 313),
        (206, 311),
        (192, 314),
        (186, 311),
        (193, 303),
        (194, 295),
    ]
    poly(d, [(x + 1, y + 1) for x, y in edge], "#ab8864")
    poly(d, edge, "#85988d", "#667b70")
    line(d, [(191, 308), (201, 306), (208, 307), (218, 309), (234, 307)], CREAM, 2)
    line(d, [(195, 301), (202, 299), (211, 301), (222, 303), (231, 301)], "#bdc4a4", 2)
    line(d, [(222, 289), (218, 294), (219, 299)], "#657d76", 2)
    for x, y in [
        (189, 312),
        (194, 313),
        (199, 312),
        (205, 311),
        (212, 312),
        (218, 313),
        (225, 313),
        (232, 312),
    ]:
        line(d, [(x, y), (x - 2, y + 3)], "#e1c99f", 2)
    # The reading corner has its own piped, button-tufted cushion. Keep clear
    # floor between its silhouette and the front-room rug border at x=272.
    oval(d, 223, 379, 43, 20, "#ae8865")
    oval(d, 221, 376, 44, 21, "#748681", PINE)
    oval(d, 222, 373, 42, 20, "#b19276", WOOD)
    oval(d, 225, 374, 36, 15, "#bb9a7b")
    line(d, [(223, 384), (228, 389), (237, 392), (249, 392), (258, 389), (262, 385)], "#ddba8d", 2)
    for x, y in [(234, 381), (250, 381)]:
        line(d, [(x - 3, y - 2), (x, y), (x + 4, y - 1)], "#a78065")
        box(d, x, y, 2, 2, WOOD)


def feeding_mat(d):
    poly(
        d,
        [(470, 295), (482, 290), (598, 290), (611, 297), (611, 314), (598, 321), (479, 321), (467, 314)],
        "#a57e62",
    )
    poly(
        d,
        [(468, 293), (480, 288), (599, 288), (610, 295), (609, 312), (596, 318), (478, 318), (465, 312)],
        "#8f9b85",
        PINE,
    )
    line(d, [(469, 295), (481, 290), (598, 290), (606, 295)], "#c1bfa0", 2)
    for xx in range(477, 600, 5):
        box(d, xx, 314, 2, 1, "#d6c9a6")
    # Simple stitched botanical sprig between the two ceramic dishes.
    line(d, [(539, 307), (550, 300), (557, 300)], "#606f5d")
    for xx, yy in [(542, 305), (548, 301), (553, 300)]:
        poly(d, [(xx, yy), (xx - 4, yy - 4), (xx - 1, yy - 4)], "#b6bc99")
        box(d, xx + 1, yy + 1, 4, 2, "#b6bc99")


def room(night=False):
    im, d = canvas(960, 560)
    box(d, 0, 0, 960, 245, "#d3bd95")
    # A woven wallpaper with tiny climbing leaves.
    for x in range(0, 960, 16):
        line(d, [(x, 49), (x, 206)], "#ceba92")
        for y in range(64 + (x % 32) // 2, 202, 31):
            line(d, [(x + 5, y + 6), (x + 9, y)], "#bdaf88")
            box(d, x + 3, y + 1, 4, 2, "#c3ad86")
            box(d, x + 8, y + 1, 3, 2, "#c3ad86")
    for yy, hh, c in [
        (0, 39, "#564d43"),
        (39, 9, WOOD),
        (48, 4, "#845f46"),
        (52, 3, GOLD),
        (55, 7, TEAK),
        (62, 4, "#ac8864"),
        (66, 3, "#c3a87f"),
    ]:
        box(d, 0, yy, 960, hh, c)
    for x in range(7, 960, 15):
        box(d, x, 51, 3, 4, "#a17c53")
    for x in range(-7, 960, 43):
        poly(d, [(x, 0), (x + 37, 0), (x + 57, 37), (x + 19, 37)], "#5f5246")
        line(d, [(x + 37, 0), (x + 57, 37)], "#725c48", 2)
        box(d, x + 21, 29, 9, 1, "#695745")
    box(d, 0, 196, 960, 52, "#869081")
    for x in range(0, 960, 38):
        box(d, x + 2, 202, 31, 41, "#758575", PINE)
        box(d, x + 4, 204, 27, 36, "#8c9984")
        box(d, x + 6, 206, 23, 31, "#82927e")
    for yy, hh, c in [
        (194, 3, WOOD),
        (197, 4, "#a7a58c"),
        (201, 2, PINE),
        (240, 3, "#596b5c"),
        (243, 7, TEAK),
        (250, 2, WOOD),
    ]:
        box(d, 0, yy, 960, hh, c)
    # Vary each board as one piece, preserving joints, knots and reflected grain.
    rng = random.Random(859)
    box(d, 0, 252, 960, 308, "#a17b58")
    for row, y in enumerate(range(252, 560, 19)):
        x = -rng.randint(0, 135)
        while x < 960:
            w = rng.randrange(100, 190)
            col = rng.choice(["#caa378", "#c9a077", "#d0a77b", "#c59a70", "#cda479", "#d1aa7f"])
            box(d, x, y, w - 1, 18, col)
            box(d, x + 1, y + 1, w - 3, 1, "#dfb88b")
            for _ in range(w // 15):
                gx = x + rng.randrange(3, w - 10)
                gy = y + rng.randrange(4, 17)
                ln = rng.randrange(4, 25)
                line(
                    d, [(gx, gy), (min(gx + ln, x + w - 2), gy)], rng.choice(["#b68f69", "#d6af83", "#d9b388"])
                )
            if (row + x) % 4 == 0:
                k = x + w // 2
                ky = y + 10
                line(d, [(k - 12, ky), (k - 5, ky), (k - 2, ky - 2), (k + 5, ky - 2), (k + 8, ky)], "#ad8662")
                box(d, k, ky, 4, 1, "#ae8662")
            x += w
    # The back wall casts a shallow ambient shadow across the floorboards.
    shade = Image.new("RGBA", im.size)
    sd = ImageDraw.Draw(shade)
    for yy in range(252, 264):
        box(sd, 0, yy, 960, 1, (86, 71, 48, (264 - yy) * 3))
    im = Image.alpha_composite(im, shade)
    d = ImageDraw.Draw(im)
    front_door(d, night)
    painting(d, 193, 112, 44, 50)
    painting(d, 205, 171, 28, 24, True)
    window(im, 261, 85, 147, 102, night)
    plant(d, 385, 186, 1, 13, True)
    kitchen(d)
    # A little print above the feeding station and a scallop-shade wall lamp.
    painting(d, 650, 103, 46, 56, True)
    line(d, [(437, 134), (437, 120), (431, 113)], WOOD, 3)
    oval(d, 432, 130, 11, 10, TEAK, WOOD)
    poly(
        d,
        [
            (420, 100),
            (435, 100),
            (443, 114),
            (439, 117),
            (435, 115),
            (431, 118),
            (426, 115),
            (418, 117),
            (414, 114),
        ],
        GOLD,
        WOOD,
    )
    box(d, 420, 113, 18, 2, CREAM)
    # Open cubbies and a box of folded linens above the secluded litter corner.
    shelf(d, 706, 149, 113)
    books(d, 714, 148, [18, 25, 22, 15, 21])
    jar(d, 758, 148, 15, 23, "#97aca0")
    plant(d, 799, 148, 1, 33)
    shelf(d, 731, 205, 109)
    for i in range(3):
        box(d, 739 + i, 199 - 4 * i, 32 - i * 2, 4, ["#bb9b7d", "#8e9f90", CREAM][i], WOOD)
    box(d, 783, 184, 43, 20, "#b58e66", WOOD, 2)
    for xx in range(786, 823, 5):
        line(d, [(xx, 187), (xx + 2, 200)], GOLD, 1)
    # Return wall at far right, with one smaller garden window.
    window(im, 854, 96, 88, 86, night)
    rug(d, 80, 283, 104, 34)
    rug(d, 618, 284, 87, 32)
    rug(d, 272, 364, 410, 117, True)
    resting_textiles(d)
    feeding_mat(d)
    # Frayed teal mouse toy with a tail, beside the carpet.
    line(d, [(707, 423), (712, 420), (719, 421), (725, 417), (728, 417)], "#86694f", 2)
    oval(d, 695, 420, 17, 6, "#ae8666")
    poly(d, [(694, 420), (699, 416), (706, 415), (711, 420), (706, 423), (698, 423)], "#76938b", PINE)
    oval(d, 699, 412, 5, 6, "#a1b09a", PINE)
    box(d, 697, 419, 1, 1, INK)
    # Slant light from the open window, broken by mullions. The original weave shows through.
    light = Image.new("RGBA", im.size)
    ld = ImageDraw.Draw(light)
    for col in range(3):
        for row in range(2):
            xx = 286 + col * 35 + row * 25
            yy = 253 + row * 31
            poly(
                ld,
                [(xx, yy), (xx + 29, yy), (xx + 48, yy + 25), (xx + 19, yy + 25)],
                (140, 167, 177, 22) if night else (255, 231, 168, 56),
            )
    im = Image.alpha_composite(im, light)
    d = ImageDraw.Draw(im)
    # Large pots frame the two outer edges of the room.
    for x in (21, 918):
        plant(d, x, 258, 2, 16 + x)
    if night:
        im = Image.blend(im, Image.new("RGBA", im.size, "#4c4c5f"), 0.17)
        glow = Image.new("RGBA", im.size)
        lamps = ImageDraw.Draw(glow)
        for cx, cy, spread in [(429, 119, 56), (256, 445, 43)]:
            for radius in range(spread, 1, -2):
                strength = (1 - radius / spread) ** 2
                oval(
                    lamps,
                    cx - radius,
                    cy - radius,
                    radius * 2,
                    radius * 2,
                    (255, 215, 127, round(strength * 127)),
                )
        im = Image.alpha_composite(im, glow)
        lamp = ImageDraw.Draw(im)
        poly(
            lamp,
            [(420, 101), (435, 101), (441, 113), (436, 115), (432, 113), (427, 116), (422, 113), (417, 115)],
            "#ffe1a1",
            WOOD,
        )
        box(lamp, 423, 112, 13, 2, "#fff1ba")
    return im


def basket_bed():
    im, d = canvas(104, 45)
    oval(d, 5, 35, 94, 9, (74, 55, 44, 59))
    oval(d, 3, 9, 98, 33, "#ad8154", WOOD, 2)
    oval(d, 6, 4, 92, 31, "#c99c69", WOOD, 2)
    oval(d, 11, 7, 82, 25, "#ad7257", WOOD, 2)
    # A padded green quilt with alternating patches and visible running stitches.
    oval(d, 15, 9, 74, 22, "#83939a", PINE)
    quilt, qd = canvas(74, 22)
    for j in range(3):
        for i in range(7):
            box(qd, i * 12, j * 8, 12, 8, ["#9aa798", "#cdb685", "#b88370", "#718d8c"][(i + j * 2) % 4])
            line(qd, [(i * 12 + 2, j * 8 + 6), (i * 12 + 7, j * 8 + 6)], "#d8c59c")
    mask = Image.new("L", quilt.size)
    ImageDraw.Draw(mask).ellipse((0, 0, 73, 21), fill=255)
    im.paste(quilt, (15, 9), mask)
    poly(
        d,
        [
            (5, 24),
            (13, 30),
            (26, 33),
            (43, 35),
            (60, 35),
            (79, 32),
            (93, 27),
            (98, 22),
            (97, 31),
            (83, 37),
            (63, 41),
            (39, 41),
            (21, 38),
            (9, 33),
        ],
        "#bc8c5c",
        WOOD,
    )
    for xx in range(14, 91, 6):
        curve = int(6 * (1 - ((xx - 51) / 40) ** 2))
        line(d, [(xx, 30 + curve), (xx + 3, 26 + curve)], "#dfad72", 2)
        box(d, xx, 32 + curve, 4, 1, WOOD)
    oval(d, 20, 9, 22, 10, CREAM, "#aa9274")
    line(d, [(23, 12), (32, 11), (37, 12)], "#d9c59c")
    return im


def window_seat():
    im, d = canvas(90, 45)
    oval(d, 3, 35, 84, 10, (74, 55, 44, 52))
    for x, y in [(9, 21), (73, 21), (15, 28), (67, 28)]:
        box(d, x, y, 6, 41 - y, TEAK, WOOD)
        box(d, x + 1, y + 1, 2, 36 - y, OAK)
    box(d, 7, 22, 74, 9, TEAK, WOOD, 2)
    box(d, 9, 23, 70, 2, GOLD)
    poly(d, [(3, 13), (9, 6), (77, 6), (85, 12), (83, 24), (7, 24)], MOSS, PINE, 2)
    poly(d, [(6, 13), (10, 8), (75, 8), (82, 12), (76, 16), (11, 16)], "#a4b09b")
    for xx in range(12, 76, 8):
        box(d, xx, 17, 3, 1, "#d5d3aa")
    # Knitted runner falling over the front edge.
    poly(d, [(50, 6), (64, 6), (69, 13), (68, 29), (54, 29), (54, 16)], BRICK, WOOD)
    for xx in (56, 62, 66):
        box(d, xx, 17, 1, 13, "#dfb785")
        box(d, xx, 29, 2, 3, CREAM)
    return im


def sisal_post():
    im, d = canvas(52, 67)
    oval(d, 5, 55, 46, 10, (74, 55, 44, 55))
    poly(d, [(3, 51), (13, 46), (45, 47), (50, 51), (49, 59), (8, 62), (3, 58)], BRICK, WOOD, 2)
    poly(d, [(5, 51), (13, 48), (44, 49), (47, 51), (39, 54), (11, 55)], "#c18e71")
    box(d, 19, 13, 16, 39, TEAK, WOOD, 2)
    for yy in range(14, 50, 4):
        line(d, [(21, yy + 2), (32, yy)], GOLD, 2)
        box(d, 22, yy + 1, 4, 1, CREAM)
    oval(d, 15, 6, 24, 10, "#9cb2a0", PINE, 2)
    oval(d, 17, 5, 19, 5, "#b5c4ab", PINE)
    line(d, [(34, 12), (41, 15), (41, 31)], WOOD, 2)
    oval(d, 36, 29, 11, 11, RUST, WOOD, 2)
    line(d, [(38, 32), (42, 34), (45, 34)], GOLD, 2)
    return im


def dish(food):
    im, d = canvas(34, 20)
    oval(d, 2, 13, 31, 6, (74, 55, 44, 67))
    color, lit = (BRICK, "#e0aa81") if food else ("#497e91", "#a7c8c5")
    poly(d, [(4, 7), (28, 7), (31, 15), (26, 18), (8, 18), (2, 15)], color, INK)
    line(d, [(4, 14), (11, 16), (24, 16), (29, 14)], lit, 2)
    oval(d, 4, 3, 25, 10, lit, INK)
    oval(d, 7, 5, 19, 6, WOOD if food else "#548b9e")
    if food:
        for i, (x, y) in enumerate([(8, 7), (12, 5), (15, 6), (20, 4), (24, 6), (16, 3), (10, 4), (19, 8)]):
            box(d, x, y, 3, 2, [HONEY, "#966142", "#bb8351", GOLD][i % 4])
    else:
        line(d, [(9, 7), (15, 7), (17, 6)], CREAM)
        box(d, 21, 7, 3, 1, "#cee1cf")
    return im


def sand_tray():
    im, d = canvas(84, 44)
    oval(d, 4, 33, 77, 10, (74, 55, 44, 50))
    poly(d, [(3, 13), (14, 6), (81, 8), (77, 34), (68, 40), (12, 38)], "#869b92", PINE, 2)
    poly(d, [(5, 16), (16, 8), (77, 10), (70, 25), (13, 24)], "#d4c6a5", PINE, 2)
    rng = random.Random(703)
    for i in range(79):
        x = rng.randint(16, 69)
        y = rng.randrange(11, 23)
        box(d, x, y, 2, 1, ["#b9a98d", "#e7d8b5", "#b09d85"][i % 3])
    poly(
        d,
        [
            (5, 18),
            (13, 22),
            (24, 23),
            (29, 28),
            (51, 29),
            (58, 24),
            (71, 24),
            (76, 19),
            (73, 34),
            (67, 37),
            (13, 35),
        ],
        "#8fa49b",
        PINE,
        2,
    )
    line(d, [(9, 23), (14, 26), (23, 26)], "#c0c9ae", 2)
    # Slotted scoop resting vertically in the back corner.
    line(d, [(68, 13), (75, 0)], WOOD, 3)
    poly(d, [(64, 11), (71, 14), (67, 22), (61, 20)], OAK, WOOD)
    line(d, [(66, 14), (64, 18)], WOOD)
    return im


def daybed():
    im, d = canvas(164, 98)
    oval(d, 5, 81, 157, 15, (74, 55, 44, 58))
    for x in [15, 137]:
        box(d, x, 72, 8, 21, TEAK, WOOD, 2)
        box(d, x + 2, 77, 2, 13, OAK)
    poly(d, [(11, 47), (18, 23), (27, 16), (135, 16), (146, 23), (150, 49)], "#54736b", PINE, 2)
    box(d, 23, 20, 111, 24, "#80968a", PINE, 2)
    box(d, 27, 22, 102, 2, "#a3af94")
    for x in (35, 62, 89, 116):
        oval(d, x, 30, 3, 3, PINE)
    poly(d, [(10, 45), (23, 39), (137, 39), (151, 47), (149, 73), (16, 77)], MOSS, PINE, 2)
    poly(d, [(18, 49), (27, 43), (129, 43), (142, 48), (136, 58), (25, 59)], "#9aa997", PINE, 2)
    box(d, 24, 60, 113, 8, "#789288", PINE)
    for x in [5, 138]:
        oval(d, x, 37, 21, 29, "#96a798", PINE, 2)
        box(d, x + 2, 52, 16, 24, "#748d7f", PINE)
        line(d, [(x + 3, 46), (x + 6, 42), (x + 12, 42)], "#c4c5a6", 2)
    box(d, 12, 72, 138, 8, TEAK, WOOD, 2)
    box(d, 15, 73, 132, 2, OAK)
    poly(d, [(35, 38), (41, 24), (57, 26), (61, 41), (50, 47)], "#dab989", WOOD, 2)
    diamond(d, 48, 36, 5, 4, RUST)
    # A folded striped blanket hangs naturally across seat and apron.
    poly(
        d, [(93, 40), (116, 40), (126, 47), (120, 59), (120, 80), (91, 80), (93, 58), (97, 49)], BRICK, WOOD, 2
    )
    for n in (0, 7, 14, 21):
        line(d, [(95 + n, 42), (100 + n, 47), (95 + n, 58), (94 + n, 77)], "#d1a477", 2)
        line(d, [(92 + n, 79), (92 + n, 83)], CREAM, 2)
    return im


def fern_stand():
    im, d = canvas(78, 105)
    oval(d, 14, 94, 53, 10, (74, 55, 44, 55))
    for x in [23, 51]:
        box(d, x, 74, 6, 25, TEAK, WOOD, 2)
        box(d, x + 1, 75, 2, 19, OAK)
    line(d, [(24, 89), (53, 89)], WOOD, 3)
    oval(d, 14, 69, 52, 12, OAK, WOOD, 2)
    poly(d, [(23, 50), (57, 50), (54, 68), (49, 74), (32, 74), (26, 68)], "#c8966c", WOOD, 2)
    box(d, 22, 48, 37, 6, GOLD, WOOD)
    for x in range(29, 53, 4):
        line(d, [(x, 56), (x + 2, 67)], OAK, 2)
    for i, (endx, endy) in enumerate(
        [(4, 36), (7, 22), (16, 13), (22, 23), (33, 4), (42, 16), (54, 7), (67, 18), (74, 35), (62, 42)]
    ):
        startx, starty = 40, 50
        midx, midy = (startx + endx) // 2, min(endy + 3, 32)
        line(d, [(startx, starty), (midx, midy), (endx, endy)], PINE, 2)
        for j in range(1, 6):
            x = int(midx + (endx - midx) * j / 6)
            y = int(midy + (endy - midy) * j / 6)
            dx = 4 if endx >= 40 else -4
            poly(d, [(x, y), (x + dx - 1, y - 4), (x + dx, y - 7), (x + 1, y - 3)], ["#7f9a70", MOSS][i % 2])
            poly(
                d,
                [(x, y), (x + dx + 2, y + 2), (x + dx * 2, y + 4), (x + dx, y)],
                ["#91a678", "#6b8967"][j % 2],
            )
    return im


def book_table():
    im, d = canvas(55, 58)
    oval(d, 4, 49, 49, 8, (74, 55, 44, 56))
    for x, base in [(11, 53), (39, 53), (24, 49)]:
        box(d, x, 31, 4, base - 31, TEAK, WOOD)
        box(d, x + 1, 33, 1, base - 35, OAK)
    oval(d, 2, 23, 51, 14, TEAK, WOOD, 2)
    oval(d, 3, 21, 49, 11, OAK, WOOD)
    for j, c in enumerate([NAVY, CREAM, BRICK]):
        box(d, 9 + j, 23 - j * 2, 18, 3, c, WOOD)
    box(d, 35, 20, 7, 3, GOLD, WOOD)
    line(d, [(38, 11), (38, 21)], WOOD, 2)
    poly(d, [(32, 3), (43, 3), (48, 14), (28, 14)], GOLD, WOOD)
    box(d, 31, 12, 14, 2, CREAM)
    return im


def main():
    DEST.mkdir(exist_ok=True)
    assets = {
        "room": room(),
        "evening": room(night=True),
        "basket_bed": basket_bed(),
        "window_seat": window_seat(),
        "sisal_post": sisal_post(),
        "food_dish": dish(True),
        "water_dish": dish(False),
        "sand_tray": sand_tray(),
        "daybed": daybed(),
        "fern_stand": fern_stand(),
        "book_table": book_table(),
    }
    for name, image in assets.items():
        image.save(DEST / f"{name}.png", optimize=True)
    scene = json.loads((DEST.parent / "home.json").read_text(encoding="utf-8"))
    cover = assets["room"].copy()
    for obj in sorted(scene["objects"], key=lambda item: -item["y"]):
        prop = assets[obj["kind"]]
        x = round(cover.width / 2 + obj["x"] * scene["pixelsPerUnit"] - prop.width / 2)
        y = round(cover.height / 2 - obj["y"] * scene["pixelsPerUnit"] - prop.height)
        cover.alpha_composite(prop, (x, y))
    cover.convert("RGB").save(ROOT / "apps/web/home.webp", lossless=True, method=6)


if __name__ == "__main__":
    main()
