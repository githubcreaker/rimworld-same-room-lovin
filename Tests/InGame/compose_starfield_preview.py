# /// script
# requires-python = ">=3.14"
# dependencies = ["pillow"]
# ///
"""Compose the Workshop preview, About/Preview.png: the title on the left and a bedroom on the right, over stars.

    uv run Tests/InGame/compose_starfield_preview.py "Assets/Previews/Preview Room.png" TITLE_FONT.ttf OUT.png

The room is cut out of a screenshot of the game along its walls. The stars, the font and the shading of the title are
those of the previews of Old Wounds and More or Less Rebuff. One --seed always gives the same stars.
"""

import argparse
import math
import random
import sys

from PIL import (  # ty: ignore[import-not-found]  # `uv run` installs it from the header above.
    Image,
    ImageDraw,
    ImageFilter,
    ImageFont,
)

WIDTH, HEIGHT = 1280, 720
MARGIN = 44
# The screenshot's size, and in it the outside of the room's walls and of the door below them, as left, top, right and
# bottom.
SHOT_SIZE = (2560, 1600)
ROOM = (317, 131, 2244, 1355)
DOOR = (1166, 1355, 1394, 1451)
# Points on the black line inside each wall: left, top, right and bottom.
WALL_LINES = ((353, 700), (500, 193), (2205, 700), (500, 1334))
# How wide the room is drawn.
ROOM_WIDTH = 740

# Chosen from a few thousand: its bright stars keep clear of the title.
SEED = 2593
STARS = 815
NIGHT = (0, 1, 19)
STAR_COLOR = (255, 255, 255)
# A star's radius and the strength of its center, from the faintest to the brightest. Most are near the faintest.
RADIUS = (0.85, 1.6)
STRENGTH = (0.4, 1.5)
FAINTNESS = 3

# In lowercase, as the font's capital O is a badge, except for the A, whose lowercase form has a piece cut out.
TITLE = ("sAme", "room", "lovin'")
TITLE_SIZE = 107
LINE_GAP = 18
# Each line fades from the first color at its top to the second at its foot, as RimWorld's own titles do.
TITLE_COLORS = ((250, 250, 250), (165, 165, 168))
# The title's edge and the glow behind it, each darker than the background.
EDGE_COLOR = (0, 0, 6)
GLOW_COLOR = (0, 0, 8)


def mix(first, second, share):
    """The color this share of the way from the first to the second."""
    return tuple(round(a + (b - a) * share) for a, b in zip(first, second, strict=True))


def stars(seed):
    """Each star's place, radius and strength.

    Only random() is used: of the generator's methods, it is the one Python promises to keep the same for a seed.
    """
    draw = random.Random(seed).random
    for _ in range(STARS):
        x, y = draw() * WIDTH, draw() * HEIGHT
        size = draw() ** FAINTNESS
        yield (
            x,
            y,
            RADIUS[0] + (RADIUS[1] - RADIUS[0]) * size,
            STRENGTH[0] + (STRENGTH[1] - STRENGTH[0]) * size,
        )


def add_stars(image, seed):
    """Light each star on the image: solid at the center if it is bright, and soft at the edge."""
    pixels = image.load()
    for x, y, radius, strength in stars(seed):
        reach = math.ceil(radius * 3)
        for py in range(max(0, int(y) - reach), min(HEIGHT, int(y) + reach + 1)):
            for px in range(max(0, int(x) - reach), min(WIDTH, int(x) + reach + 1)):
                distance = math.hypot(px + 0.5 - x, py + 0.5 - y)
                light = min(1.0, strength * math.exp(-((distance / radius) ** 2)))
                pixels[px, py] = mix(pixels[px, py], STAR_COLOR, light)


def cut_out_room(path):
    """The room with its walls and door, at the size it is drawn, on a transparent layer."""
    shot = Image.open(path).convert("RGB")
    if shot.size != SHOT_SIZE:
        sys.exit(
            f"The screenshot is {shot.width} x {shot.height}, not {SHOT_SIZE[0]} x {SHOT_SIZE[1]}."
        )
    if any(max(shot.getpixel(point)) > 16 for point in WALL_LINES):
        sys.exit(
            "The walls aren't where they were: check the screenshot, ROOM, DOOR and WALL_LINES."
        )
    shape = Image.new("L", shot.size, 0)
    for box in (ROOM, DOOR):
        shape.paste(255, box)
    box = shape.getbbox()
    size = (ROOM_WIDTH, round((box[3] - box[1]) * ROOM_WIDTH / (box[2] - box[0])))
    room = shot.crop(box).resize(size, Image.Resampling.LANCZOS)
    room.putalpha(shape.crop(box).resize(size, Image.Resampling.LANCZOS))
    return room


def add_room(image, room):
    """The room on the right, with a shadow. Returns its left edge."""
    x, y = WIDTH - MARGIN - room.width, (HEIGHT - room.height) // 2
    shadow = Image.new("L", image.size, 0)
    shadow.paste(room.getchannel("A"), (x + 6, y + 10))
    shadow = shadow.filter(ImageFilter.GaussianBlur(14))
    image.paste((4, 4, 4), mask=shadow.point([round(a * 0.7) for a in range(256)]))
    image.paste(room, (x, y), room)
    return x


def add_title(image, font_path, right):
    """The title on the left, ending before right, each line shaded from top to foot."""
    font = ImageFont.truetype(font_path, TITLE_SIZE)
    boxes = [font.getbbox(line) for line in TITLE]
    if MARGIN + max(box[2] - box[0] for box in boxes) > right:
        sys.exit("The title runs into the room: make TITLE_SIZE or ROOM_WIDTH smaller.")
    height = sum(box[3] - box[1] for box in boxes) + LINE_GAP * (len(boxes) - 1)
    top = (HEIGHT - height) // 2
    letters = Image.new("L", image.size, 0)
    edges = Image.new("L", image.size, 0)
    colors = Image.new("RGB", image.size)
    for line, box in zip(TITLE, boxes, strict=True):
        place, line_height = (MARGIN - box[0], top - box[1]), box[3] - box[1]
        ImageDraw.Draw(letters).text(place, line, font=font, fill=255)
        ImageDraw.Draw(edges).text(place, line, font=font, fill=255, stroke_width=4)
        for row in range(line_height):
            color = mix(*TITLE_COLORS, row / (line_height - 1))
            ImageDraw.Draw(colors).line((0, top + row, WIDTH, top + row), fill=color)
        top += line_height + LINE_GAP
    halo = letters.filter(ImageFilter.MaxFilter(11)).filter(ImageFilter.GaussianBlur(8))
    image.paste(GLOW_COLOR, mask=halo.point([round(a * 0.85) for a in range(256)]))
    image.paste(EDGE_COLOR, mask=edges)
    image.paste(colors, mask=letters)


def main():
    parser = argparse.ArgumentParser(
        description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter
    )
    parser.add_argument("shot")
    parser.add_argument("font")
    parser.add_argument("out")
    parser.add_argument("--seed", type=int, default=SEED)
    options = parser.parse_args()

    room = cut_out_room(options.shot)
    image = Image.new("RGB", (WIDTH, HEIGHT), NIGHT)
    add_stars(image, options.seed)
    left = add_room(image, room)
    add_title(image, options.font, left - MARGIN)
    image.save(options.out, optimize=True)


if __name__ == "__main__":
    main()
