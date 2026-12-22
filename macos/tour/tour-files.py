"""Stand-ins for the tour: a tiny pack as GitHub would list it, and a file that passes for a Mario Kart Wii disc.

tour-files.py <folder the server serves> <the server's address> <disc file to make>
"""
import hashlib, io, json, sys, zipfile

folder, address, disc = sys.argv[1:]
xml = """<wiidisc version="1">
  <id game="RMC"/>
  <options>
    <section name="Luminous Redux v2 BETA">
      <option name="Luminous Redux">
        <choice name="On"><patch id="tour"/></choice>
      </option>
    </section>
  </options>
  <patch id="tour"><savegame external="/riivolution/save/RetroWFC_NoVR/{$__gameid}{$__region}"/></patch>
</wiidisc>
"""
files = {
    "LumReduxBETA/Binaries/Version.txt": "1\nBeta 1\n",
    "LumReduxBETA/Tracks/0.szs": "track " * 5000,
    "Riivolution/LuminousReduxBETA.xml": xml,
    "apps/LuminousLauncher/boot.dol": "launcher",
    "LuminousLauncher/launcher.dol": "launcher",
    "wad/LuminousLauncher/channel.wad": "channel",
}
packed = io.BytesIO()
with zipfile.ZipFile(packed, "w", zipfile.ZIP_DEFLATED) as pack:
    for name, text in files.items():
        pack.writestr(name, text)
name = "Luminous.Redux.Beta.1.zip"
with open(f"{folder}/{name}", "wb") as out:
    out.write(packed.getvalue())
asset = {"name": name, "browser_download_url": f"{address}/{name}", "size": len(packed.getvalue()),
         "digest": "sha256:" + hashlib.sha256(packed.getvalue()).hexdigest()}
with open(f"{folder}/packs", "w") as out:
    json.dump([{"tag_name": "luminous-beta-1", "draft": False, "prerelease": True, "assets": [asset]}], out)

header = bytearray(1 << 20)
header[0:6], header[0x18:0x1C], header[0x20:0x2E] = b"RMCP01", b"\x5D\x1C\x9E\xA3", b"MARIO KART WII"
with open(disc, "wb") as out:
    out.write(header)
