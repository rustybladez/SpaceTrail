"""Draws the SpaceTrail UFO icon at every size and writes Assets/spacetrail.ico + logo PNGs.

Large sizes get the full drawing (dome, saucer, lights, tractor beam lifting a little drive).
Small sizes (16-24 px) get a simplified, bolder version so the tray icon stays readable.
"""
import math
import os
import sys

import cairocffi as cairo
from PIL import Image

OUT = sys.argv[1] if len(sys.argv) > 1 else "src/SpaceTrail/Assets"

CYAN = (0.31, 0.82, 1.0)
VIOLET = (0.61, 0.48, 1.0)
SILVER_HI = (0.93, 0.95, 1.0)
SILVER_LO = (0.55, 0.60, 0.78)
AMBER = (1.0, 0.71, 0.28)


def draw(size: int, simple: bool) -> Image.Image:
    surf = cairo.ImageSurface(cairo.FORMAT_ARGB32, size, size)
    c = cairo.Context(surf)
    c.scale(size / 256.0, size / 256.0)

    cx = 128
    saucer_y = 104 if not simple else 112

    # Tractor beam (cone below the saucer)
    beam = cairo.LinearGradient(0, saucer_y, 0, 250)
    beam.add_color_stop_rgba(0, *CYAN, 0.95 if simple else 0.85)
    beam.add_color_stop_rgba(1, *CYAN, 0.30 if not simple else 0.55)
    c.move_to(cx - 30, saucer_y + 14)
    c.line_to(cx + 30, saucer_y + 14)
    c.line_to(cx + (92 if not simple else 80), 246)
    c.line_to(cx - (92 if not simple else 80), 246)
    c.close_path()
    c.set_source(beam)
    c.fill()

    if not simple:
        # Little drive being lifted by the beam
        dx, dy, dw, dh = cx - 36, 186, 72, 42
        r = 9
        c.new_sub_path()
        c.arc(dx + dw - r, dy + r, r, -math.pi / 2, 0)
        c.arc(dx + dw - r, dy + dh - r, r, 0, math.pi / 2)
        c.arc(dx + r, dy + dh - r, r, math.pi / 2, math.pi)
        c.arc(dx + r, dy + r, r, math.pi, 3 * math.pi / 2)
        c.close_path()
        g = cairo.LinearGradient(0, dy, 0, dy + dh)
        g.add_color_stop_rgb(0, 0.86, 0.89, 1.0)
        g.add_color_stop_rgb(1, 0.52, 0.57, 0.76)
        c.set_source(g)
        c.fill_preserve()
        c.set_source_rgba(0.08, 0.10, 0.20, 0.9)
        c.set_line_width(3)
        c.stroke()
        # drive activity light + slot
        c.arc(dx + dw - 15, dy + dh - 13, 5, 0, 2 * math.pi)
        c.set_source_rgb(*AMBER)
        c.fill()
        c.rectangle(dx + 12, dy + dh - 15, 30, 4)
        c.set_source_rgba(0.08, 0.10, 0.20, 0.6)
        c.fill()

    # Dome (glass)
    dome_r = 50 if not simple else 54
    c.save()
    c.translate(cx, saucer_y - 14)
    c.scale(1.0, 0.92)
    c.arc(0, 0, dome_r, math.pi, 2 * math.pi)
    c.close_path()
    c.restore()
    dg = cairo.LinearGradient(cx - dome_r, saucer_y - dome_r, cx + dome_r, saucer_y)
    dg.add_color_stop_rgba(0, 0.70, 0.94, 1.0, 0.95)
    dg.add_color_stop_rgba(1, 0.20, 0.55, 0.95, 0.95)
    c.set_source(dg)
    c.fill_preserve()
    c.set_source_rgba(0.05, 0.08, 0.18, 1)
    c.set_line_width(5 if not simple else 9)
    c.stroke()
    if not simple:
        # glass highlight
        c.save()
        c.translate(cx - 18, saucer_y - 44)
        c.scale(1.0, 0.6)
        c.arc(0, 0, 11, 0, 2 * math.pi)
        c.restore()
        c.set_source_rgba(1, 1, 1, 0.55)
        c.fill()

    # Saucer body
    body_rx = 108 if not simple else 118
    body_ry = 30 if not simple else 36
    c.save()
    c.translate(cx, saucer_y + 6)
    c.scale(body_rx, body_ry)
    c.arc(0, 0, 1, 0, 2 * math.pi)
    c.restore()
    bg = cairo.LinearGradient(0, saucer_y - body_ry, 0, saucer_y + body_ry + 6)
    bg.add_color_stop_rgb(0, *SILVER_HI)
    bg.add_color_stop_rgb(0.55, *SILVER_LO)
    bg.add_color_stop_rgb(1, *VIOLET)
    c.set_source(bg)
    c.fill_preserve()
    c.set_source_rgba(0.05, 0.08, 0.18, 1)
    c.set_line_width(6 if not simple else 12)
    c.stroke()

    # Rim lights
    count = 5 if not simple else 3
    for i in range(count):
        t = (i - (count - 1) / 2) / ((count - 1) / 2)
        lx = cx + t * (body_rx * 0.68)
        ly = saucer_y + 10 + (1 - t * t) * 6
        c.arc(lx, ly, 8 if not simple else 13, 0, 2 * math.pi)
        c.set_source_rgb(*(AMBER if i % 2 == 0 else CYAN))
        c.fill()

    buf = surf.get_data()
    img = Image.frombuffer("RGBA", (size, size), bytes(buf), "raw", "BGRA", 0, 1)
    # cairo uses premultiplied alpha; un-premultiply for PIL
    px = img.load()
    for y in range(size):
        for x in range(size):
            r, g, b, a = px[x, y]
            if 0 < a < 255:
                px[x, y] = (min(255, r * 255 // a), min(255, g * 255 // a), min(255, b * 255 // a), a)
    return img


def main():
    os.makedirs(OUT, exist_ok=True)
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    images = [draw(s, simple=s <= 24) for s in sizes]
    big = images[-1]
    big.save(os.path.join(OUT, "spacetrail.ico"), format="ICO",
             sizes=[(s, s) for s in sizes], append_images=images[:-1])
    draw(128, simple=False).save(os.path.join(OUT, "logo.png"))
    draw(512, simple=False).save(os.path.join(OUT, "..", "..", "..", "docs", "logo-512.png")) if os.path.isdir(os.path.join(OUT, "..", "..", "..", "docs")) else None
    print("wrote icon with sizes", sizes)


if __name__ == "__main__":
    main()
