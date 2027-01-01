"""Makes the launcher's fonts from the originals (needs fonttools):
  python make_fonts.py <original ctmkf.ttf> <folder with the original Inter 3.19 files> <output folder>

Symbols: the game's symbols, the font CTMKF drawn by Chadderz (2016), as Wheel Wizard ships it. Changed here:
  - "re" and "???" have the numbers the game uses (E069 and F100). The original has them at E067 and F107, which are in none of the game's
    fonts. What the game shows for those two is a "?" in a box and "???", so that is what they are here.
  - A color table (COLR/CPAL 0): the symbols that have colors in the game have them here too. Without it the three trophies, the silver and
    golden wheels and the five colors of the players' lights look alike. The layers are made from the font's own outlines; only the lights and
    the black squares behind "?" and "???" are drawn new, from rectangles and circles. Nothing is taken from the game's files. A program that
    knows no color tables shows the old outlines.
  - No gap between lines, so that a name with a symbol is as high as one without.
  - The same outlines once more as a bold font. Without one, the symbols in bold names were thickened until buttons and faces were blots.
Inter: the same files, with no outline of its own changed. Changed here:
  - The private-use characters and the circled digits and letters are out. The game has its symbols at those numbers, and Inter comes first in
    the launcher, so its own letters were shown in their place.
  - The timer's digits and signs (2460 to 246E) are in, the same in all four weights. After a Japanese, Chinese or Korean letter the launcher
    stays with the system's font for that letter as long as it has the next character, and such a font has circled digits at these numbers.
    Only Inter is asked before it. They are drawn new, from straight bars, as large as CTMKF's and in the same places. Nothing is taken from
    CTMKF or from the game."""
import math
import os
import sys
from array import array

from fontTools.colorLib.builder import buildCOLR, buildCPAL
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.ttLib import TTFont
from fontTools.ttLib.tables import ttProgram
from fontTools.ttLib.tables._g_l_y_f import Glyph, GlyphCoordinates

# ---------------------------------------------------------------- the colors, as in the game
COLORS = {
    "white": "FFFFFF", "black": "0A0A0C", "edge": "6E7480", "unlit": "3A3D44", "lit": "1EB4F5", "ring": "C9CCD2",
    "face": "F1F2F4", "rim": "9EA3AC", "letter": "7B808A",
    "green face": "18D65C", "green rim": "0B8A3A", "green letter": "06602A",
    "red face": "F2304A", "red rim": "A0112A", "red letter": "7A0A1E",
    "star": "FFD93B", "star rim": "B98A12",
    "wheel": "F4F5F7", "wheel rim": "8E939D", "gold wheel": "D9BC2E", "gold wheel rim": "86700F", "hub": "4FB6F2",
    "coin": "F7BE1E", "coin rim": "A8780A", "coin mark": "C98F0C",
    "string": "A98A68", "balloon red": "F0283A", "balloon blue": "2F7BF6",
    "gold": "EDBE1A", "gold deep": "93710A", "silver": "DADBD6", "silver deep": "8B8D8A", "bronze": "CC7429", "bronze deep": "7C4212",
    "crown": "F8CB35", "crown rim": "9A7410", "gem": "E5304A",
    "band": "F3E226", "band letter": "1F7FD6", "question": "FF2A2A",
    # the players' lights: a Wii Remote's frame, a GameCube port's plate and its lit light
    "orange frame": "FFA21F", "orange plate": "E9B10C", "orange light": "FFA02E",
    "blue frame": "4A78F0", "blue plate": "2468DC", "blue light": "58D0FF",
    "pink frame": "F0608E", "pink plate": "E5259C", "pink light": "FF7FA8",
    "green frame": "63E22E", "green plate": "8BE019", "green light": "37F05A",
    "white frame": "FFFFFF", "white plate": "DDDDD6", "white light": "FFFFFF",
}
INDEX = {name: i for i, name in enumerate(COLORS)}


class Symbols:
    def __init__(self, path):
        self.font = TTFont(path, recalcTimestamp=False)
        self.glyf = self.font["glyf"]
        self.names = dict(self.font.getBestCmap())
        self.order = list(self.font.getGlyphOrder())
        self.layers = {}
        self.made = {}

    # ------------------------------------------------ outlines
    def contours(self, code):
        """[(points, flags, area)]; a filled outline's area is negative, a hole's positive."""
        glyph = self.glyf[self.names[code]]
        points, ends, flags = glyph.getCoordinates(self.glyf)
        result, start = [], 0
        for end in ends:
            p, f = list(points[start : end + 1]), list(flags[start : end + 1])
            start = end + 1
            area = sum(a[0] * b[1] - b[0] * a[1] for a, b in zip(p, p[1:] + p[:1])) / 2
            if len(p) > 2 and abs(area) > 500:
                result.append((p, f, area))
        return result

    @staticmethod
    def turned(contour):
        p, f, area = contour
        return p[:1] + p[:0:-1], f[:1] + f[:0:-1], -area

    def filled(self, contour):
        return contour if contour[2] < 0 else self.turned(contour)

    def hole(self, contour):
        return contour if contour[2] > 0 else self.turned(contour)

    def glyph(self, contours):
        g = Glyph()
        g.numberOfContours = len(contours)
        points = [q for p, _, _ in contours for q in p]
        g.coordinates = GlyphCoordinates(points)
        g.flags = array("B", [x & 1 for _, f, _ in contours for x in f])
        ends, n = [], -1
        for p, _, _ in contours:
            n += len(p)
            ends.append(n)
        g.endPtsOfContours = ends
        g.program = ttProgram.Program()
        g.program.fromBytecode(b"")
        g.recalcBounds(self.glyf)
        return g

    # ------------------------------------------------ layers
    def add(self, code, color, shape):
        """One more layer on top of that symbol: contours, or a glyph that is already drawn."""
        glyph = shape if isinstance(shape, Glyph) else self.glyph(shape)
        glyph.recalcBounds(self.glyf)
        base = self.names[code]
        key = (self.font["hmtx"][base][0], tuple(glyph.coordinates), tuple(glyph.endPtsOfContours))
        name = self.made.get(key)
        if name is None:
            name = self.made[key] = "layer%03d" % len(self.made)
            self.order.append(name)
            self.glyf.glyphs[name] = glyph
            self.font["hmtx"].metrics[name] = (key[0], glyph.xMin)
        self.layers.setdefault(base, []).append((name, INDEX[color]))

    def save(self, regular, bold):
        self.font.setGlyphOrder(self.order)
        self.glyf.glyphOrder = self.order
        self.font["COLR"] = buildCOLR(self.layers, version=0, glyphMap={n: i for i, n in enumerate(self.order)})
        self.font["CPAL"] = buildCPAL([[tuple(int(c[i : i + 2], 16) / 255 for i in (0, 2, 4)) + (1.0,) for c in COLORS.values()]])
        self.font["post"].formatType = 3.0  # no names of glyphs: nothing asks for them
        self.font["hhea"].lineGap = self.font["OS/2"].sTypoLineGap = 0  # with it a line with a symbol was a little taller than the others
        names = self.font["name"].names
        for record in names:
            if record.nameID == 5:
                record.string = "Version 001.000; colors and the numbers of re and ??? added for the Luminous & Classic Launcher"
        self.font.save(regular)
        for record in names:
            if record.nameID == 2:
                record.string = "Bold"
            elif record.nameID in (3, 4, 6):
                record.string = record.toUnicode() + ("-Bold" if record.nameID == 6 else " Bold")
        self.font["OS/2"].usWeightClass = 700
        self.font["OS/2"].fsSelection = self.font["OS/2"].fsSelection & ~0x40 | 0x20
        self.font["head"].macStyle |= 1
        self.font.save(bold)


def polygon(pen, points):
    pen.moveTo(points[0])
    for p in points[1:]:
        pen.lineTo(p)
    pen.closePath()


def box(pen, x0, y0, x1, y1, hole=False):
    points = [(x0, y0), (x0, y1), (x1, y1), (x1, y0)]
    polygon(pen, points[::-1] if hole else points)


def circle(pen, x, y, r, hole=False):
    n, k = 8, 1 / math.cos(math.pi / 8)
    turn = 1 if hole else -1
    at = lambda i, q: (round(x + q * math.cos(turn * i * math.pi / n)), round(y + q * math.sin(turn * i * math.pi / n)))
    pen.moveTo(at(0, r))
    for i in range(n):
        pen.qCurveTo(at(2 * i + 1, r * k), at(2 * i + 2, r))
    pen.closePath()


def shape(draw):
    pen = TTGlyphPen(None)
    draw(pen)
    return pen.glyph()


def biggest(contours, filled=True):
    return max((c for c in contours if (c[2] < 0) == filled), key=lambda c: abs(c[2]))


def inside(contour, outer):
    xs, ys = [p[0] for p in contour[0]], [p[1] for p in contour[0]]
    ox, oy = [p[0] for p in outer[0]], [p[1] for p in outer[0]]
    return min(xs) >= min(ox) and max(xs) <= max(ox) and min(ys) >= min(oy) and max(ys) <= max(oy)


def color_symbols(s):
    # ---------------------------- the controllers' buttons: a round face on its rim, and the letter
    buttons = {c: "" for c in (0xF030, 0xF031, 0xF034, 0xF035, 0xF038, 0xF039, 0xF041, 0xF043, 0xF044, 0xF047, 0xF050, 0xF05E, 0xF05F)}
    buttons.update({0xF03C: "green ", 0xF03D: "green ", 0xF058: "red "})
    for code, color in buttons.items():
        c = s.contours(code)
        outer, face = biggest(c), biggest(c, False)
        s.add(code, color + "rim", [outer])
        s.add(code, color + "face", [s.filled(face)])
        s.add(code, color + "letter", [x for x in c if x is not outer and x is not face])

    # ---------------------------- stars
    for code, stars in ((0xF061, 1), (0xF062, 2), (0xF063, 3)):
        c = s.contours(code)
        outer = biggest(c)
        inner = sorted((x for x in c if x[2] > 0), key=lambda x: -x[2])
        s.add(code, "star rim", [outer] + inner[stars:])
        s.add(code, "star", [s.filled(x) for x in inner[:stars]])

    # ---------------------------- steering wheels, silver and golden, with up to three stars
    for first, color in ((0xF064, "wheel"), (0xF074, "gold wheel")):
        for stars in range(4):
            code = first + stars
            c = s.contours(code)
            outer = biggest(c)
            lines = [x for x in c if x[2] < 0 and x is not outer]  # around the openings and the hub
            holes = sorted((x for x in c if x[2] > 0), key=lambda x: -x[2])
            body = holes[0]
            in_line = [x for x in holes[1:] if any(inside(x, line) for line in lines)]
            tops = [x for x in holes[1:] if not any(x is y for y in in_line) and min(p[1] for p in x[0]) > 590 and x[2] > 60000]
            hub = min(lines, key=lambda x: abs(sum(p[1] for p in x[0]) / len(x[0]) - (515 if stars == 0 else 325)))
            openings = [x for x in lines if x is not hub]
            s.add(code, color + " rim", [outer] + [s.hole(x) for x in openings])
            s.add(code, color, [s.filled(body)] + [s.hole(x) for x in openings])
            s.add(code, "hub", [hub] + [x for x in in_line if inside(x, hub)])
            if tops:
                s.add(code, "star", [s.filled(x) for x in tops])

    # ---------------------------- the coin
    c = s.contours(0xF068)
    outer, face = biggest(c), biggest(c, False)
    rest = [x for x in c if x is not outer and x is not face]
    s.add(0xF068, "coin rim", [outer])
    s.add(0xF068, "coin", [s.filled(face)])
    s.add(0xF068, "coin mark", rest)

    # ---------------------------- balloons
    c = s.contours(0xF069)
    red, blue = sorted((x for x in c if x[2] > 0), key=lambda x: min(p[0] for p in x[0]))[:2]
    s.add(0xF069, "string", [biggest(c)])
    s.add(0xF069, "balloon blue", [s.filled(blue)])
    s.add(0xF069, "balloon red", [s.filled(red)])

    # ---------------------------- trophies
    for code, metal in ((0xF06A, "gold"), (0xF06B, "silver"), (0xF06C, "bronze")):
        c = s.contours(code)
        s.add(code, metal, [biggest(c)])
        s.add(code, metal + " deep", [s.filled(biggest(c, False))])

    # ---------------------------- the crown
    c = s.contours(0xF06D)
    outer = biggest(c)
    s.add(0xF06D, "crown rim", [outer])
    s.add(0xF06D, "crown", [s.filled(biggest(c, False))])
    s.add(0xF06D, "gem", [x for x in c if x[2] < 0 and x is not outer])

    # ---------------------------- the ranks A to E
    for code in range(0xF078, 0xF07D):
        c = s.contours(code)
        outer, band = biggest(c), biggest(c, False)
        s.add(code, "band", [outer])
        s.add(code, "band letter", [x for x in c if x is not outer and x is not band])

    # ---------------------------- ? and ??? on their black squares, with a thin edge so that the square shows on a dark page
    for code, color in ((0xF000, "white"), (0xF100, "question")):
        c = s.contours(code)
        outer = biggest(c)
        xs, ys = [p[0] for p in outer[0]], [p[1] for p in outer[0]]
        x0, x1, y0, y1 = min(xs), max(xs), min(ys), max(ys)
        s.add(code, "edge", shape(lambda p: box(p, x0, y0, x1, y1)))
        s.add(code, "black", shape(lambda p: box(p, x0 + 55, y0 + 55, x1 - 55, y1 - 55)))
        marks = [x for x in c if x is not outer]
        s.add(code, color, [s.filled(x) for x in marks])

    # ---------------------------- the players' lights
    left, right, low, high = 50, 3654, 41, 1187  # as large as the font's own
    middle = (low + high) // 2
    side = 650  # one light's square
    gap = (right - left - 4 * side) / 5
    squares = [(round(left + gap + i * (side + gap)), middle - side // 2) for i in range(4)]
    centers = [round(left + 520 + i * (right - left - 1040) / 3) for i in range(4)]

    def remote(code, frame, lit):
        thick = 95
        s.add(code, "black", shape(lambda p: box(p, left, low, right, high)))

        def draw_frame(p):
            box(p, left + 25, low + 25, right - 25, high - 25)
            for i in range(4):
                x0 = left + 25 + thick if i == 0 else round((squares[i - 1][0] + side + squares[i][0]) / 2 + thick * 0.4)
                x1 = right - 25 - thick if i == 3 else round((squares[i][0] + side + squares[i + 1][0]) / 2 - thick * 0.4)
                box(p, x0, low + 25 + thick, x1, high - 25 - thick, hole=True)

        s.add(code, frame, shape(draw_frame))
        dark = [q for i, q in enumerate(squares) if i != lit]
        s.add(code, "unlit", shape(lambda p: [box(p, x, y, x + side, y + side) for x, y in dark]))
        if lit is not None:
            x, y = squares[lit]
            s.add(code, "lit", shape(lambda p: box(p, x - 20, y - 20, x + side + 20, y + side + 20)))

    def port(code, color, lit):
        s.add(code, color + " plate", shape(lambda p: box(p, left, low, right, high)))
        s.add(code, "ring", shape(lambda p: [circle(p, x, middle, 385) for x in centers]))
        s.add(code, "black", shape(lambda p: [circle(p, x, middle, 300) for i, x in enumerate(centers) if i != lit]))
        s.add(code, color + " light", shape(lambda p: circle(p, centers[lit], middle, 300)))
        if color == "white":  # its light would not stand out from the ring
            s.add(code, "edge", shape(lambda p: (circle(p, centers[lit], middle, 330), circle(p, centers[lit], middle, 270, hole=True))))

    remote(0xF103, "white frame", None)
    for i, color in enumerate(("orange", "blue", "pink", "green", "white")):
        for lit in range(4):
            remote(0xF108 + 8 * i + lit, color + " frame", lit)
            port(0xF10C + 8 * i + lit, color, lit)


def make_symbols(source, regular, bold):
    s = Symbols(source)
    numbers = {0xE069: s.names[0xE067], 0xE067: s.names[0xE06B], 0xF100: s.names[0xF107]}
    for table in s.font["cmap"].tables:
        if table.isUnicode():
            table.cmap.update(numbers)
    s.names = dict(s.font.getBestCmap())
    color_symbols(s)
    s.save(regular, bold)


# ---------------------------------------------------------------- the timer's digits and signs for Inter
def bar(half, x0, y0, x1, y1):
    """The corners of a bar from one point to the other. Both ends are pointed, so that two bars at a right angle fit together."""
    scale = half / math.hypot(x1 - x0, y1 - y0)
    x, y = (x1 - x0) * scale, (y1 - y0) * scale
    points = [(x0, y0), (x0 + x - y, y0 + y + x), (x1 - x - y, y1 - y + x), (x1, y1), (x1 - x + y, y1 - y - x), (x0 + x + y, y0 + y - x)]
    return [(round(px), round(py)) for px, py in points]


def joined(bars):
    """The bars as one outline: an edge that two of them share is left out, or it could show as a thin line."""
    edges = [edge for points in bars for edge in zip(points, points[1:] + points[:1])]
    edges = [(a, b) for a, b in edges if (b, a) not in edges]
    outlines = []
    while edges:
        points = list(edges.pop(0))
        while points[-1] != points[0]:
            points.append(edges.pop([a for a, _ in edges].index(points[-1]))[1])
        around = zip(points[-2:-1] + points, points, points[1:])  # only real corners stay, no points on a straight line
        outlines.append([b for a, b, c in around if (b[0] - a[0]) * (c[1] - b[1]) != (b[1] - a[1]) * (c[0] - b[0])])
    return outlines


def timer_characters():
    """0 to 9 : , / - + as (width, half a bar's thickness, bars), in Inter's units: CTMKF's sizes and places times 2816 / 2048."""
    left, right, low, middle, high = 453, 1425, 252, 940, 1656
    top, center, bottom = ((left, y, right, y) for y in (high, middle, low))
    upper_left, upper_right = ((x, high, x, middle) for x in (left, right))
    lower_left, lower_right = ((x, middle, x, low) for x in (left, right))
    digits = (
        (top, upper_left, upper_right, lower_left, lower_right, bottom),
        ((484, high, 484, middle), (484, middle, 484, low)),  # the 1 stands on the left
        (top, upper_right, center, lower_left, bottom),
        (top, upper_right, center, lower_right, bottom),
        (upper_left, upper_right, center, lower_right),
        (top, upper_left, center, lower_right, bottom),
        (top, upper_left, center, lower_left, lower_right, bottom),
        (top, upper_left, upper_right, lower_right),
        (top, upper_left, upper_right, center, lower_left, lower_right, bottom),
        (top, upper_left, upper_right, center, lower_right, bottom),
    )
    yield from ((1886, 170, bars) for bars in digits)
    yield 753, 212, ((347, 1130, 347, 1858), (347, 62, 347, 790))
    yield 753, 200, ((342, 62, 342, 790),)
    yield 1886, 180, ((480, 146, 929, 860), (929, 860, 1378, 1574))
    yield 1886, 182, ((301, 1014, 1049, 1014), (1049, 1014, 1797, 1014))
    yield 1886, 170, ((301, 1014, 1001, 1014), (1097, 1014, 1797, 1014), (1049, 1062, 1049, 1762), (1049, 266, 1049, 966))


def make_inter(source, target):
    font = TTFont(source, recalcTimestamp=False, recalcBBoxes=False)  # no new boxes around Inter's own letters: some would change by a unit
    maps = [table.cmap for table in font["cmap"].tables if table.isUnicode()]
    for numbers in maps:
        for code in [c for c in numbers if 0xE000 <= c <= 0xF8FF or 0x2460 <= c <= 0x24FF]:
            del numbers[code]
    glyf = font["glyf"]
    for code, (width, half, bars) in enumerate(timer_characters(), 0x2460):
        name = "uni%04X.timer" % code  # "uni2460" is Inter's circled 1
        outlines = joined([bar(half, *ends) for ends in bars])
        glyf[name] = glyph = shape(lambda pen: [polygon(pen, points) for points in outlines])
        glyph.recalcBounds(glyf)
        font["hmtx"][name] = (width, glyph.xMin)
        for numbers in maps:
            numbers[code] = name
    font.setGlyphOrder(glyf.glyphOrder)
    font.save(target)


if __name__ == "__main__":
    symbols, inter, out = sys.argv[1:4]
    for folder in ("Symbols", "Inter"):
        os.makedirs(os.path.join(out, folder), exist_ok=True)
    make_symbols(symbols, os.path.join(out, "Symbols", "CTMKF-Regular.ttf"), os.path.join(out, "Symbols", "CTMKF-Bold.ttf"))
    for name in sorted(os.listdir(inter)):
        if name.lower().endswith(".ttf"):
            make_inter(os.path.join(inter, name), os.path.join(out, "Inter", name))
