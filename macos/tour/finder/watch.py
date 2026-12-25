# Opens a disk image's window as check-app.sh does, and notes when the Finder shows the app's icon in it:
# watch.py <disk image> <volume> <results folder> <name> <at most so many seconds>
import os, subprocess, sys, time
from PIL import Image

image, volume, results, name = sys.argv[1:5]
limit = float(sys.argv[5])
GROUND = (11, 14, 24)  # the window's background picture there


def shoot(path, *area):
    subprocess.run(["screencapture", "-x", *area, path], check=True)
    return Image.open(path).convert("RGB")


def far(p):
    return max(abs(a - b) for a, b in zip(p, GROUND))


# The window is 660 x 466 with its lower left corner at 200, 120; the icon's middle is at 165, 108 below a 28 high title.
top = shoot("/tmp/screen.png").height - 120 - 466 + 28 + 108 - 65
start = time.time()
subprocess.run(["hdiutil", "attach", "-readonly", image], check=True, stdout=subprocess.DEVNULL)
attached = time.time() - start
start = time.time()
subprocess.run(["open", "/Volumes/" + volume], check=True)
window = shown = early = None
steps, last = [], None
while time.time() - start < limit and not (shown and time.time() - start > max(shown + 2, 5)):
    at = time.time() - start
    region = shoot("/tmp/region.png", f"-R300,{top},130,123")
    there = far(region.getpixel((2, 2))) < 8
    count = sum(far(p) > 20 for p in region.getdata()) if there else -1
    if there and window is None:
        window = at
    if count > 1500:
        shown = shown or at
    if early is None and at >= 4:
        early = "shown" if shown else "not there"
        region.save(f"{results}/{name}-4s.png")
    if count != last:
        steps.append(f"{at:.1f}s:{count}")
        last = count
    time.sleep(0.2)
region.save(f"{results}/{name}-end.png")
shoot(f"{results}/{name}-screen.png")


def text(seconds):
    return "never" if seconds is None else f"{seconds:.1f} s"


print(
    f"RESULT {name:6} window {text(window)}, icon {text(shown)}, after 4 s: {early}, load {os.getloadavg()[0]:.1f}, "
    f"attached in {attached:.1f} s, looks {' '.join(steps)}",
    flush=True,
)
subprocess.run(["osascript", "-e", 'tell application "Finder" to close every window'], stdout=subprocess.DEVNULL)
time.sleep(1)
if subprocess.run(["hdiutil", "detach", "/Volumes/" + volume], stdout=subprocess.DEVNULL).returncode:
    subprocess.run(["hdiutil", "detach", "-force", "/Volumes/" + volume], stdout=subprocess.DEVNULL)
