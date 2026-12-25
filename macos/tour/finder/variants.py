# Makes the icon files to compare: variants.py <released AppIcon.icns> <new AppIcon.icns> <new folder>
import os, struct, sys, zlib
from PIL import Image

old, new, out = sys.argv[1:4]
os.makedirs(out + "/apple.iconset")


def read(path):
    data, at, parts = open(path, "rb").read(), 8, []
    while at < len(data):
        size = struct.unpack(">I", data[at + 4 : at + 8])[0]
        parts.append((data[at : at + 4], data[at + 8 : at + size]))
        at += size
    return parts


def write(name, parts):
    data = b"".join(kind + struct.pack(">I", len(d) + 8) + d for kind, d in parts)
    open(f"{out}/{name}.icns", "wb").write(b"icns" + struct.pack(">I", len(data) + 8) + data)


def tagged(d):
    """The note "these colours are sRGB" behind a PNG's header, where Apple's tool puts it."""
    if d[:4] != b"\x89PNG":
        return d
    chunk = b"sRGB\0"
    return d[:33] + struct.pack(">I", 1) + chunk + struct.pack(">I", zlib.crc32(chunk)) + d[33:]


def unpacked(d, size):
    """The 16 pixel picture, which is packed Apple's way: alpha, red, green and blue one after another."""
    channels, at = bytearray(), 4
    while at < len(d):
        count = d[at]
        if count < 128:
            channels += d[at + 1 : at + 2 + count]
            at += 2 + count
        else:
            channels += d[at + 1 : at + 2] * (count - 125)
            at += 2
    a, r, g, b = (Image.frombytes("L", (size, size), bytes(channels[i * size * size : (i + 1) * size * size])) for i in range(4))
    return Image.merge("RGBA", (r, g, b, a))


parts = read(new)
pictures = dict(parts)
write("old", read(old))
write("new", parts)
write("srgb", [(kind, tagged(d)) for kind, d in parts])
write("light", [(kind, d) for kind, d in parts if kind not in (b"ic04", b"ic05", b"ic10")])
unpacked(pictures[b"ic04"], 16).save(out + "/apple.iconset/icon_16x16.png")
for kind, names in (
    (b"ic11", "16x16@2x 32x32"),
    (b"ic12", "32x32@2x"),
    (b"ic07", "128x128"),
    (b"ic08", "128x128@2x 256x256"),
    (b"ic09", "256x256@2x 512x512"),
    (b"ic10", "512x512@2x"),
):
    for name in names.split():
        open(f"{out}/apple.iconset/icon_{name}.png", "wb").write(pictures[kind])
