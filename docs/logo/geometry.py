#!/usr/bin/env python3
"""HubWarden "Guardian shield" logo: point lists and SVG generator.

Run `python3 docs/logo/geometry.py` to rewrite the SVGs of this folder.
The points use the pixel space of the reference drawing; pt() maps them to a
64-unit grid. The right half mirrors the left half.
"""
from pathlib import Path

AXIS = 627
SCALE = 56 / 829


def pt(x, y):
    return f"{(x - AXIS) * SCALE + 32:.2f} {(y - 191) * SCALE + 4:.2f}"


def path(cmds, mirrored=False):
    out = []
    for op, *points in cmds:
        out.append(op + " ".join(pt(2 * AXIS - x if mirrored else x, y) for x, y in points))
    return "".join(out) + "Z"


def both(cmds):
    return path(cmds) + path(cmds, True)


def poly(*points):
    return [("M", points[0])] + [("L", p) for p in points[1:]]


# Full cut (32 px and up)
TOP = poly((627, 191), (266, 332), (266, 608), (319, 573), (319, 367), (627, 248))
# Same band, running a little under the right one so that no seam shows
TOP_LEFT = poly((627, 191), (266, 332), (266, 608), (319, 573), (319, 367), (627, 248), (633, 250), (633, 193.5))
LOW = [("M", (266, 640)), ("C", (266, 770), (400, 890), (615, 1020)), ("L", (615, 962)),
       ("C", (430, 850), (319, 755), (319, 672)), ("L", (319, 605))]
BAR = [("M", (370, 398)), ("L", (516, 338)), ("L", (516, 512)), ("L", (400, 573)), ("L", (506, 617)),
       ("L", (506, 770)), ("L", (583, 833)), ("L", (583, 899)), ("C", (480, 833), (410, 765), (370, 703))]
LID = poly((627, 473), (427, 573), (446, 583), (627, 513), (808, 583), (827, 573))
SMILE = poly((506, 617), (627, 668), (748, 617), (764, 610), (764, 642), (748, 650), (627, 708),
             (506, 650), (490, 642), (490, 610))
PUPIL = '<circle cx="32" cy="30.95" r="3.1" fill="{}"/>'

# Small cut (24 px and below): closed ring, wider strokes, solid eye
S_TOP = poly((627, 191), (262, 330), (262, 640), (340, 640), (340, 384), (627, 276))
S_LOW = [("M", (262, 640)), ("C", (262, 790), (420, 910), (627, 1020)), ("L", (627, 925)),
         ("C", (450, 825), (340, 745), (340, 640))]
S_BAR = [("M", (400, 440)), ("L", (530, 388)), ("L", (530, 512)), ("L", (432, 592)), ("L", (530, 672)),
         ("L", (530, 838)), ("C", (474, 802), (426, 752), (400, 708))]
S_EYE = poly((627, 482), (484, 592), (627, 702), (770, 592))

# shield (light, base, deep), bars (top, middle, bottom), eye (light, base), small cut (ring, bars, eye)
PALETTES = {
    "dark": (("#86D2F5", "#52A9D6", "#2E7DB3"), ("#FFFFFF", "#D2DAE5", "#AEBBCF"), ("#A6E3FF", "#6CC3EE"),
             ("#5FB6E3", "#F4F5F7", "#7CCDF5")),
    "light": (("#4A9ACB", "#286C9A", "#1B4F75"), ("#3D434E", "#2E333C", "#22262D"), ("#3F93C7", "#286C9A"),
              ("#286C9A", "#30343C", "#286C9A")),
}


def gradient(name, colors, x1, y1, x2, y2):
    stops = "".join(f'<stop offset="{i / (len(colors) - 1):g}" stop-color="{c}"/>' for i, c in enumerate(colors))
    return (f'<linearGradient id="{name}" gradientUnits="userSpaceOnUse" x1="{x1}" y1="{y1}" '
            f'x2="{x2}" y2="{y2}">{stops}</linearGradient>')


def shape(d, fill):
    return f'<path fill="{fill}" d="{d}"/>'


def full(theme):
    (light, base, deep), (top, middle, bottom), (glow, eye), _ = PALETTES[theme]
    defs = "".join([
        gradient("a", (light, base, deep), 8, 8, 14, 34),
        gradient("b", (light, base, deep), 32, 4, 58, 34),
        gradient("c", (base, deep), 8, 34, 31, 60),
        gradient("d", (light, base, deep), 57, 34, 33, 60),
        gradient("h", (top, bottom), 32, 14, 32, 52),
        gradient("e", (eye, glow, eye), 18, 30, 46, 30),
        gradient("m", (middle, glow, middle), 23.8, 34, 40.2, 34),
    ])
    return (f"<defs>{defs}</defs>" + shape(path(TOP_LEFT), "url(#a)") + shape(path(TOP, True), "url(#b)")
            + shape(path(LOW), "url(#c)") + shape(path(LOW, True), "url(#d)") + shape(path(SMILE), "url(#m)")
            + shape(both(BAR), "url(#h)") + shape(path(LID), "url(#e)") + PUPIL.format(glow))


def small(theme):
    ring, bars, eye = PALETTES[theme][3]
    return shape(both(S_TOP) + both(S_LOW), ring) + shape(both(S_BAR), bars) + shape(path(S_EYE), eye)


def mono():
    c = "#000000"
    # The lower lid overlaps the bars: its own path, or the opposite windings would cut holes
    return shape(both(TOP) + both(LOW) + both(BAR) + path(LID), c) + shape(path(SMILE), c) + PUPIL.format(c)


def tile(inner, scale):
    return ('<rect width="64" height="64" rx="14" fill="#17191D"/>'
            f'<g transform="translate(32 32) scale({scale}) translate(-32 -32)">{inner}</g>')


def svg(inner):
    return f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64" width="64" height="64">{inner}</svg>\n'


FILES = {
    "hubwarden-dark.svg": full("dark"),
    "hubwarden-light.svg": full("light"),
    "hubwarden-dark-small.svg": small("dark"),
    "hubwarden-light-small.svg": small("light"),
    "hubwarden-mono.svg": mono(),
    "hubwarden-icon.svg": tile(full("dark"), 0.88),
    "hubwarden-icon-small.svg": tile(small("dark"), 0.98),
}

if __name__ == "__main__":
    for name, inner in FILES.items():
        (Path(__file__).parent / name).write_text(svg(inner), encoding="utf-8", newline="\n")
