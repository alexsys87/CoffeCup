#!/usr/bin/env python3
"""Draws the CoffeCup icons (a cup of hot coffee) with Pillow.

  python3 tools/make_icons.py

Writes into src/CoffeCup.App/Assets:
  app.ico, app.png       hot cup with steam (application, installer, window)
  tray-on.ico            hot cup: the computer is kept awake
  tray-off.ico           empty grey cup without steam: sleep is allowed
  cup-on.png, cup-off.png  large versions for the main page
"""
import io
import os
import struct
from PIL import Image, ImageDraw

S = 1024  # drawing size; every icon size is downscaled from it
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "src", "CoffeCup.App", "Assets")


def bezier(points, steps=60):
    """Cubic Bezier through 4 points as a polyline."""
    (x0, y0), (x1, y1), (x2, y2), (x3, y3) = points
    out = []
    for i in range(steps + 1):
        t = i / steps
        a, b, c, d = (1 - t) ** 3, 3 * (1 - t) ** 2 * t, 3 * (1 - t) * t ** 2, t ** 3
        out.append((a * x0 + b * x1 + c * x2 + d * x3, a * y0 + b * y1 + c * y2 + d * y3))
    return out


def thick_line(draw, pts, width, fill):
    """Round-capped thick polyline drawn as densely stamped discs (no seams between segments)."""
    r = width / 2
    for (x0, y0), (x1, y1) in zip(pts, pts[1:]):
        steps = max(1, int(((x1 - x0) ** 2 + (y1 - y0) ** 2) ** 0.5 / 2))
        for k in range(steps + 1):
            x = x0 + (x1 - x0) * k / steps
            y = y0 + (y1 - y0) * k / steps
            draw.ellipse((x - r, y - r, x + r, y + r), fill=fill)


def cup(hot: bool, steam: bool) -> Image.Image:
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)

    outline = (74, 44, 22, 255) if hot else (90, 90, 90, 255)
    body = (250, 244, 236, 255) if hot else (205, 205, 205, 255)
    saucer = (200, 116, 44, 255) if hot else (150, 150, 150, 255)
    coffee = (111, 62, 28, 255) if hot else (170, 170, 170, 255)
    crema = (176, 108, 52, 255) if hot else (185, 185, 185, 255)
    steam_color = (168, 168, 168, 255)
    o = 34  # outline width

    # Saucer.
    d.ellipse((90, 800, 934, 960), fill=outline)
    d.ellipse((90 + o, 800 + o * 0.6, 934 - o, 960 - o * 0.6), fill=saucer)

    # Handle: a ring on the right (outline, body, transparent hole).
    d.ellipse((650, 470, 930, 750), fill=outline)
    d.ellipse((650 + o, 470 + o, 930 - o, 750 - o), fill=body)
    d.ellipse((720 - o, 540 - o, 860 + o, 680 + o), fill=outline)
    hole = Image.new("L", (S, S), 0)
    ImageDraw.Draw(hole).ellipse((720, 540, 860, 680), fill=255)
    img.paste((0, 0, 0, 0), mask=hole)
    d = ImageDraw.Draw(img)

    # Cup body: wide top, rounded bottom.
    top, bottom, left, right = 400, 880, 170, 770
    shape = [(left, top)] + bezier([(left, top), (left + 10, bottom - 40), (left + 120, bottom), ((left + right) / 2, bottom)]) \
        + bezier([((left + right) / 2, bottom), (right - 120, bottom), (right - 10, bottom - 40), (right, top)]) + [(right, top)]
    d.polygon(shape, fill=outline)
    inset = []
    cx = (left + right) / 2
    for x, y in shape:
        # Shrink towards the centre line for the inner fill.
        nx = x + (o if x < cx else -o) * (1 if abs(x - cx) > 5 else 0)
        ny = y - o if y > top + 5 else y
        inset.append((nx, ny))
    d.polygon(inset, fill=body)

    # Rim and coffee surface.
    d.ellipse((left - 6, top - 60, right + 6, top + 60), fill=outline)
    d.ellipse((left - 6 + o, top - 60 + o * 0.7, right + 6 - o, top + 60 - o * 0.7), fill=body)
    d.ellipse((left + 40, top - 34, right - 40, top + 40), fill=coffee)
    if hot:
        d.ellipse((left + 150, top - 18, right - 220, top + 18), fill=crema)

    # Steam.
    if steam:
        for i, x in enumerate((330, 470, 610)):
            y0 = 300 if i != 1 else 270
            pts = bezier([(x, y0), (x - 70, y0 - 70), (x + 70, y0 - 150), (x, y0 - 230)])
            thick_line(d, pts, 64, steam_color)

    return img


def bmp_entry(frame: Image.Image) -> bytes:
    """32-bit BGRA DIB (bottom-up) + empty AND mask: the classic format every Windows API reads."""
    w, h = frame.size
    header = struct.pack("<IiiHHIIiiII", 40, w, h * 2, 1, 32, 0, 0, 0, 0, 0, 0)
    pixels = bytearray()
    for y in range(h - 1, -1, -1):
        for x in range(w):
            r, g, b, a = frame.getpixel((x, y))
            pixels += bytes((b, g, r, a))
    return header + bytes(pixels) + bytes(((w + 31) // 32) * 4 * h)


def png_entry(frame: Image.Image) -> bytes:
    buffer = io.BytesIO()
    frame.save(buffer, format="PNG")
    return buffer.getvalue()


def save_ico(img: Image.Image, path: str, sizes):
    """BMP frames up to 64 px (tray, shortcuts), PNG frames above (Vista+ large icons)."""
    images = []
    for s in sizes:
        frame = img.resize((s, s), Image.LANCZOS).convert("RGBA")
        images.append((s, bmp_entry(frame) if s <= 64 else png_entry(frame)))
    offset = 6 + 16 * len(images)
    entries, data = b"", b""
    for s, blob in images:
        entries += struct.pack("<BBBBHHII", s % 256, s % 256, 0, 0, 1, 32, len(blob), offset)
        offset += len(blob)
        data += blob
    with open(path, "wb") as f:
        f.write(struct.pack("<HHH", 0, 1, len(images)) + entries + data)


def main():
    os.makedirs(OUT, exist_ok=True)
    hot = cup(hot=True, steam=True)
    cold = cup(hot=False, steam=False)
    app_sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    save_ico(hot, os.path.join(OUT, "app.ico"), app_sizes)
    save_ico(hot, os.path.join(OUT, "tray-on.ico"), [16, 20, 24, 32, 40, 48, 64])
    save_ico(cold, os.path.join(OUT, "tray-off.ico"), [16, 20, 24, 32, 40, 48, 64])
    hot.resize((256, 256), Image.LANCZOS).save(os.path.join(OUT, "app.png"))
    hot.resize((256, 256), Image.LANCZOS).save(os.path.join(OUT, "cup-on.png"))
    cold.resize((256, 256), Image.LANCZOS).save(os.path.join(OUT, "cup-off.png"))
    print("icons written to", os.path.normpath(OUT))


if __name__ == "__main__":
    main()
