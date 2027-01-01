"""a made-up CTGP Classic v5.0.0.0 out of the real v5 Beta 68: make_v5.py <CTGP.Classic.v5.Beta.68.zip> <CTGP Classic v5.0.0.0.zip>
The folder ctgpclassicB is called ctgpclassic, the XML says so and has no "Beta" in its ids, Version.txt is "69 / v5.0.0", the changelog starts at v5.0.0. Everything else is Beta 68's."""
import re, sys, zipfile
a = zipfile.ZipFile(sys.argv[1]); n = 0
with zipfile.ZipFile(sys.argv[2], 'w', zipfile.ZIP_DEFLATED, compresslevel=1) as b:
    for i in a.infolist():
        name = i.filename.replace('ctgpclassicB/', 'ctgpclassic/'); data = a.read(i)
        if name.lower() == 'riivolution/ctgpclassic.xml': data = re.sub(rb'(CTGPClassic2?|savetosdrwfcpulsar)Beta', rb'\1', data.replace(b'/ctgpclassicB', b'/ctgpclassic'))
        if name == 'ctgpclassic/Binaries/Version.txt': data = b'69\r\nv5.0.0\r\n'
        if name == 'ctgpclassic/Binaries/Changelog.txt': data = b'v5.0.0\r\n- CTGP Classic is out of beta!\r\n\r\nOnline\r\n- A change under a heading\r\n'
        b.writestr(name, data, zipfile.ZIP_STORED if len(data) > 1 << 20 else zipfile.ZIP_DEFLATED); n += 1
print(n, 'files')
