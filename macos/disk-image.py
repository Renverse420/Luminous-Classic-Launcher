# The disk image's content and its window, read by dmgbuild. The arrow and the first start's steps are in the background
# picture, which disk-image-picture.py draws around these places.
import os.path

folder = defines["folder"]
app = defines["app"]

files = [app]
symlinks = {"Applications": "/Applications"}
format = "UDZO"

icon = os.path.join(folder, "AppIcon.icns")
background = os.path.join(folder, "disk-image.png")
window_rect = ((200, 120), (660, 466))
icon_size = 112
text_size = 13
icon_locations = {os.path.basename(app): (165, 108), "Applications": (495, 108)}
