# Draws disk-image.png and disk-image@2x.png, the background of the disk image's window. Run it again after changing
# the text (needs Pillow): python3 macos/disk-image-picture.py
import os.path

from PIL import Image, ImageDraw, ImageFont

FOLDER = os.path.dirname(os.path.abspath(__file__))
FONT = os.path.join(FOLDER, "..", "WheelWizard", "Resources", "Fonts", "Roboto-Regular.ttf")
# Taller than the window, whose height includes its title bar on some systems and not on others.
SIZE = (660, 480)

# The launcher's own colors (LuminousTheme.axaml: Neutral950, 900, 500 and 200).
BACKGROUND, PANEL, PLATE, TEXT = "#0B0E18", "#151A28", "#6B7690", "#CED6E4"
STEPS = [
    "Drag the launcher to Applications and open it there.",
    "macOS blocks it, because it can't check the app. Press Done, not Move to Trash.",
    "Open System Settings > Privacy & Security, scroll down and press Open Anyway.",
    "Press Open Anyway in the next question too, not Move to Trash. Then enter your password.",
]


def draw(scale):
    picture = Image.new("RGB", [side * scale for side in SIZE], BACKGROUND)
    pen = ImageDraw.Draw(picture)

    def box(left, top, right, bottom, radius, color):
        pen.rounded_rectangle([left * scale, top * scale, right * scale - 1, bottom * scale - 1], radius * scale, fill=color)

    def text(x, y, words, size, color, anchor="ls"):
        pen.text((x * scale, y * scale), words, color, ImageFont.truetype(FONT, size * scale), anchor)

    # The Finder writes the icons' names here, in black or in white, so the ground is halfway between.
    for x in (165, 495):
        box(x - 100, 168, x + 100, 198, 8, PLATE)

    box(268, 104, 378, 112, 4, TEXT)
    pen.polygon([(x * scale, y * scale) for x, y in ((370, 88), (396, 108), (370, 128))], fill=TEXT)

    box(24, 230, 636, 420, 12, PANEL)
    text(44, 262, "The first start (only once)", 18, "#FFFFFF")
    for number, step in enumerate(STEPS):
        y = 294 + number * 32
        pen.ellipse([44 * scale, (y - 15) * scale, 64 * scale, (y + 5) * scale], fill=PLATE)
        text(54, y - 5, str(number + 1), 12, "#FFFFFF", "mm")
        text(74, y, step, 13, TEXT)
    return picture


draw(1).save(os.path.join(FOLDER, "disk-image.png"), optimize=True)
draw(2).save(os.path.join(FOLDER, "disk-image@2x.png"), optimize=True)
