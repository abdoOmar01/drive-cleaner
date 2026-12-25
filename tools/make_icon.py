"""Draws the app icon: a drive with a sparkle. Usage: python make_icon.py <output.ico> [preview.png]"""
import io, struct, sys
from PIL import Image, ImageDraw

S = 1024  # drawn large, then scaled down


def sparkle(d, cx, cy, r, fill, waist=0.16):
    k = r * waist
    d.polygon([(cx, cy - r), (cx + k, cy - k), (cx + r, cy), (cx + k, cy + k),
               (cx, cy + r), (cx - k, cy + k), (cx - r, cy), (cx - k, cy - k)], fill=fill)


def draw(size):
    small = size <= 32
    # Diagonal teal to blue background, clipped to a rounded square.
    ramp = Image.new("RGB", (S, S))
    a, b = (20, 184, 166), (37, 78, 196)
    strip = Image.linear_gradient("L").resize((S, S))
    mix = Image.blend(strip, strip.rotate(90), 0.5)
    ramp = Image.composite(Image.new("RGB", (S, S), b), Image.new("RGB", (S, S), a), mix)
    mask = Image.new("L", (S, S), 0)
    m = 0 if small else 40
    ImageDraw.Draw(mask).rounded_rectangle((m, m, S - 1 - m, S - 1 - m), 210, fill=255)
    icon = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    icon.paste(ramp, (0, 0), mask)

    d = ImageDraw.Draw(icon)
    white, ink = (255, 255, 255, 255), (30, 64, 160, 255)
    if small:  # fewer, heavier shapes stay readable at 16 pixels
        d.rounded_rectangle((130, 590, 894, 870), 90, fill=white)
        d.ellipse((690, 675, 800, 785), fill=ink)
        sparkle(d, 512, 315, 265, white, 0.24)
    else:
        d.rounded_rectangle((190, 580, 834, 810), 70, fill=white)
        d.rounded_rectangle((260, 672, 560, 718), 23, fill=(190, 205, 240, 255))
        d.rounded_rectangle((260, 672, 350, 718), 23, fill=(20, 184, 166, 255))
        d.ellipse((690, 660, 760, 730), fill=ink)
        sparkle(d, 470, 365, 190, white)
        sparkle(d, 700, 255, 95, white)
        sparkle(d, 715, 470, 60, white)
    return icon.resize((size, size), Image.LANCZOS)


sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
images = {n: draw(n) for n in sizes}

# Written by hand so every size keeps its own drawing.
blobs = []
for n in sizes:
    buffer = io.BytesIO()
    images[n].save(buffer, "PNG")
    blobs.append(buffer.getvalue())
offset = 6 + 16 * len(sizes)
with open(sys.argv[1], "wb") as f:
    f.write(struct.pack("<HHH", 0, 1, len(sizes)))
    for n, blob in zip(sizes, blobs):
        f.write(struct.pack("<BBBBHHII", n % 256, n % 256, 0, 0, 1, 32, len(blob), offset))
        offset += len(blob)
    for blob in blobs:
        f.write(blob)

if len(sys.argv) > 2:  # every size on light and dark, small ones also enlarged
    sheet = Image.new("RGB", (900, 620), "white")
    ImageDraw.Draw(sheet).rectangle((0, 310, 900, 620), fill=(32, 32, 32))
    for y in (20, 330):
        x = 20
        for n in (256, 64, 48, 32, 24, 16):
            sheet.paste(images[n], (x, y), images[n])
            x += n + 16
        x = 300
        for n in (16, 24, 32):
            big = images[n].resize((160, 160), Image.NEAREST)
            sheet.paste(big, (x, y + 100), big)
            x += 176
    sheet.save(sys.argv[2])
