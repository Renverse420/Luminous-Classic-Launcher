#!/usr/bin/env python3
# TEST ONLY (branch dev): plays the packs' programs that native.sh / nativecheck built in <data> (a CLONE of a launcher's data folder) into a Grand Prix race, without a window and without sound.
# race.py <data> <new work folder> [--seconds 150] [--packs Luminous,Classic]      needs programs from a workspace with headless_patch.py (race.sh does both)
# The pack is the genuine one; A is pressed every 1.5 s by the program itself (LCL_KEYS): license, menus, first cup, race. Every program gets a new NAND and no saves, so that no setting of
# the player ("Boot To Retro WFC") can lead online; a program whose login code says a word is ended at once. Pictures are frames the program writes itself.
import json, os, re, shutil, subprocess, sys, time
a = sys.argv[1:]; opt = lambda n, d: a[a.index(n) + 1] if n in a else d; j = os.path.join
data, work = os.path.abspath(a[0]), os.path.abspath(a[1]); LIMIT = float(opt('--seconds', '150')); packs = opt('--packs', 'Luminous,Classic').split(','); mac = sys.platform == 'darwin'
FOLDER = {'Luminous': 'LumReduxBETA', 'Classic': 'ctgpclassicB'}; KEYS = ' '.join('%.1f:A' % (4 + 1.5 * i) for i in range(int((LIMIT - 4) / 1.5)))
if data.startswith(os.path.expanduser('~/Library/Application Support/')): sys.exit("this is the player's own folder: clone it first")
def clone(s, d):
    if mac: subprocess.run(['cp', '-c', '-R', s, d], check=True)
    elif os.path.isdir(s): subprocess.run(['cmd', '/c', 'mklink', '/J', d, s], check=True, stdout=subprocess.DEVNULL)
    else: shutil.copy(s, d)
class Run: pass
def start(pack):
    r = Run(); r.pack = pack; r.o = o = j(work, pack); os.makedirs(j(o, 'UserData')); os.makedirs(j(o, 'nand')); src = j(data, 'Native', pack); r.end = ''; r.pics = []
    for n in os.listdir(src):
        if n not in ('UserData', 'build.json'): (clone if mac or not os.path.isdir(j(src, n)) else shutil.copytree)(j(src, n), j(o, n))
    p = j(data, 'Packs', pack); sd = j(o, 'sd'); os.makedirs(j(sd, FOLDER[pack])); os.makedirs(j(sd, 'Riivolution'))
    for n in os.listdir(j(p, FOLDER[pack])): clone(j(p, FOLDER[pack], n), j(sd, FOLDER[pack], n))
    for n in os.listdir(j(p, 'Riivolution')):
        if n.endswith('.xml'): shutil.copy(j(p, 'Riivolution', n), j(sd, 'Riivolution', n))
    f = lambda x: x.replace('\\', '/')
    open(j(o, 'UserData', 'Config.toml'), 'w').write('[paths]\ndvd_root = "%s"\nnand_root = "%s"\noverlay_roots = ["%s"]\n\n[video]\nwindow_width = 854\nwindow_height = 480\n\n[audio]\nmuted = true\n' % (f(j(data, 'Native', 'Disc', 'data')), f(j(o, 'nand')), f(j(sd, FOLDER[pack]))))
    if mac: app = next(n for n in os.listdir(o) if n.endswith('.app')); exe = j(o, app, 'Contents', 'MacOS'); exe = j(exe, os.listdir(exe)[0])
    else: exe = j(o, next(n for n in os.listdir(o) if n.endswith('.exe')))
    env = dict(os.environ, LCL_TEST='1', LCL_KEYS=KEYS, LCL_SHOT=j(o, 'shot'), SDL_MAC_BACKGROUND_APP='1')
    r.p = subprocess.Popen([exe, '--headless'], cwd=o, env=env, stdout=open(j(o, 'out.txt'), 'w'), stderr=subprocess.STDOUT); r.t = time.time(); return r
def console(r):
    for d, _, fs in os.walk(j(r.o, 'UserData', 'Logs')):
        if 'console.log' in fs: return open(j(d, 'console.log'), encoding='utf-8', errors='replace').read()
    return ''
runs = [start(p) for p in packs]; print('%d programs started, A pressed every 1.5 s, %d s' % (len(runs), LIMIT), flush=True); shot = 0; t0 = time.time()
while time.time() - t0 < LIMIT and any(not r.end for r in runs):
    time.sleep(.5)
    for r in runs:
        if r.end: continue
        if r.p.poll() is not None: r.end = 'ENDED BY ITSELF with %s after %d s' % (r.p.returncode, time.time() - r.t); continue
        if 'WWFC_INFO' in console(r): r.p.kill(); r.end = 'CONTACTED RETRO WFC: stopped'
    if time.time() - t0 >= 10 + shot * 10:
        for r in runs:
            if not r.end: n = j(r.o, 'pic_%03d.bmp' % (10 + shot * 10)); open(j(r.o, 'shot.new'), 'w').write(n + '\n'); os.replace(j(r.o, 'shot.new'), j(r.o, 'shot.want'))
        shot += 1
bad = 0
for r in runs:
    if not r.end: r.p.kill(); r.p.wait(); r.end = 'still running after %d s' % LIMIT; ok = True
    else: ok = False
    x = console(r); starts = x.count('New race started'); pics = sorted(n for n in os.listdir(r.o) if n.startswith('pic_') and n.endswith('.bmp'))
    crash = [j(d, n) for d, _, fs in os.walk(j(r.o, 'UserData', 'Logs')) for n in fs if n == 'crash_summary.json']
    if r.pack == 'Luminous': ok = ok and 'Race from /Binaries/LumMenus.pul' in x # the race's own archive; the title screen never opens it
    ok = ok and starts >= 3 and not crash; bad += not ok # the pack's own start and the title count as one each, every race after that as one more
    print('%s %s: %s, "New race started" %d times%s, %d pictures, crash reports %d' % ('ok  ' if ok else 'FAIL', r.pack, r.end, starts, ", the race's archive was opened" if 'Race from /Binaries' in x else '', len(pics), len(crash)))
    for c in crash: print(open(c, errors='replace').read()[:1500])
    if not ok: print('\n'.join('     ' + l[:200] for l in x.splitlines()[-30:]))
print('ALL PASSED: now look at the pictures, the last ones must show a race with a running clock' if not bad else '%d FAILED' % bad); sys.exit(bad)
