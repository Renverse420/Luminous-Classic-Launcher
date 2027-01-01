#!/usr/bin/env python3
# TEST ONLY (branch dev): plays the packs' programs that nativecheck built with renderer.test.patch in <data> (a CLONE of a launcher's data folder) into a Grand Prix race, without a window and without sound,
# with Enhanced Frame Interpolation on. race.py <data> <new work folder> [--packs Luminous,Classic] [--cases pace,filled]      (race.sh does everything)
#   pace     how many pictures and steps a second and how evenly they come: Luminous at the rate of this computer's display, Classic as if the display had 144 Hz. There is no window: each picture waits for its
#            moment and counts as shown, so this says what the game delivers, not what the display does with it.
#   filled   every second step is left out, and the picture filled in for it is compared with the real one, which the game drew as well (as if the display had 120 Hz): the whole picture, and the item roulette
#            by itself, which is only a small part of it (1.10.0: it turned back at every item, and the whole picture didn't tell)
# The pack is the genuine one; A is pressed every 1.5 s by the program itself (LCL_KEYS): license, menus, first cup, race; there A is held. Every program gets a new NAND and no saves, so that no setting of the
# player ("Boot To Retro WFC") can lead online; a program whose login code says a word is ended at once. Pictures are frames the program writes itself.
import csv, glob, os, re, shutil, subprocess, sys, time
a = sys.argv[1:]; opt = lambda n, d: a[a.index(n) + 1] if n in a else d; j = os.path.join; mac = sys.platform == 'darwin'
data, work = os.path.abspath(a[0]), os.path.abspath(a[1]); packs = opt('--packs', 'Luminous,Classic').split(','); cases = opt('--cases', 'pace,filled').split(',')
FOLDER = {'Luminous': 'LumReduxBETA', 'Classic': 'ctgpclassic'}; KEYS = ' '.join('%.1f:A' % (4 + 1.5 * i) for i in range(120)); WAIT, HOLD, FROM, UNTIL = 110, 9, 14, 34 # seconds: for the race to load; after that: A held, measured from, to
if data.startswith(os.path.expanduser('~/Library/Application Support/')): sys.exit("this is the player's own folder: clone it first")
def clone(s, d):
    if mac: subprocess.run(['cp', '-c', '-R', s, d], check=True)
    elif os.path.isdir(s): subprocess.run(['cmd', '/c', 'mklink', '/J', d, s], check=True, stdout=subprocess.DEVNULL)
    else: shutil.copy(s, d)
class Run: pass
def start(pack, case, env, video='window_width = 854\nwindow_height = 480\nframe_interpolation_fps = 1\n', window=False): # window: a real one, on the screen
    r = Run(); r.pack, r.case = pack, case; r.o = o = j(work, case + '_' + pack); [os.makedirs(j(o, d)) for d in ('UserData', 'nand', 'tmp', 'dump')]; src = j(data, 'Native', pack); r.end = ''; r.race = None; r.shot = 0
    for n in os.listdir(src):
        if n not in ('UserData', 'build.json'): (clone if mac or not os.path.isdir(j(src, n)) else shutil.copytree)(j(src, n), j(o, n))
    p = j(data, 'Packs', pack); sd = j(o, 'sd'); os.makedirs(j(sd, FOLDER[pack])); os.makedirs(j(sd, 'Riivolution'))
    for n in os.listdir(j(p, FOLDER[pack])): clone(j(p, FOLDER[pack], n), j(sd, FOLDER[pack], n))
    for n in os.listdir(j(p, 'Riivolution')):
        if n.endswith('.xml'): shutil.copy(j(p, 'Riivolution', n), j(sd, 'Riivolution', n))
    f = lambda x: x.replace('\\', '/')
    open(j(o, 'UserData', 'Config.toml'), 'w').write('[paths]\ndvd_root = "%s"\nnand_root = "%s"\noverlay_roots = ["%s"]\n\n[video]\n%s\n[audio]\nmuted = true\n\n[discord]\nenabled = false\n' % (f(j(data, 'Native', 'Disc', 'data')), f(j(o, 'nand')), f(j(sd, FOLDER[pack])), video))
    if mac: app = next(n for n in os.listdir(o) if n.endswith('.app')); exe = j(o, app, 'Contents', 'MacOS', app[:-4])
    else: exe = j(o, next(n for n in os.listdir(o) if n.endswith('.exe')))
    own = exe; exe = own[:-4] + ' test.exe' if own.endswith('.exe') else own + ' test'; os.rename(own, exe) # another name: the player's launcher takes any program with the game's name for a running game
    tmp = j(o, 'tmp'); e = dict(os.environ, **({'LCL_SHOWN': j(o, 'shown.csv')} if window else {'LCL_TEST': '1', 'LCL_PRETEND': '1', 'SDL_MAC_BACKGROUND_APP': '1', 'SDL_JOYSTICK_HIDAPI': '0', 'SDL_JOYSTICK_MFI': '0', 'SDL_JOYSTICK_IOKIT': '0'}), LCL_KEYS=KEYS, LCL_KEYFILE=j(o, 'keys'), LCL_SHOT=j(o, 'shot'), MKW_FRAME_TRACE=j(o, 'trace'), TMPDIR=tmp, TMP=tmp, TEMP=tmp, XDG_RUNTIME_DIR=tmp, **env)
    r.p = subprocess.Popen([exe] + ([] if window else ['--headless']), cwd=o, env=e, stdout=open(j(o, 'out.txt'), 'w'), stderr=subprocess.STDOUT); r.t = time.time(); return r
def console(r):
    for d, _, fs in os.walk(j(r.o, 'UserData', 'Logs')):
        if 'console.log' in fs: return open(j(d, 'console.log'), encoding='utf-8', errors='replace').read()
    return ''
def ask(file, text): open(file + '.new', 'w').write(text + '\n'); os.replace(file + '.new', file)
def play(runs):
    while any(not r.end for r in runs):
        time.sleep(.4)
        for r in runs:
            if r.end: continue
            now = time.time(); x = console(r)
            if r.p.poll() is not None: r.end = 'ENDED BY ITSELF with %s after %d s' % (r.p.returncode, now - r.t); continue
            if 'WWFC_INFO' in x: r.p.kill(); r.end = 'CONTACTED RETRO WFC: stopped'; continue
            if r.race is None:
                if x.count('New race started') >= 3: r.race = now; r.held = False # the pack's own start and the title count as one each
                elif now - r.t > WAIT: r.p.kill(); r.end = 'NO RACE after %d s' % WAIT
                continue
            s = now - r.race
            if not r.held and s >= HOLD: r.held = True; ask(j(r.o, 'keys'), 'A 60')
            if s >= 5 * (r.shot + 1): r.shot += 1; ask(j(r.o, 'shot.want'), j(r.o, 'pic_%02d.bmp' % (5 * r.shot)))
            if s >= UNTIL: r.p.kill(); r.p.wait(); r.end = 'ok'
def at(v, q): v = sorted(v); return v[min(len(v) - 1, int(q * len(v)))]
def pace(r, want): # the last 15 seconds
    P, F = ([{k: float(v) for k, v in x.items() if v} for x in csv.DictReader(open(j(r.o, 'trace.%s.csv' % n))) if None not in x.values()] for n in ('presents', 'frames'))
    P, F = [x for x in P if x['t_ms'] > P[-1]['t_ms'] - 15000 and 'content_ms' in x], [x for x in F if x['t_ms'] > F[-1]['t_ms'] - 15000 and 'cuts' in x]
    iv, late, wake = ([x[k] for x in P] for k in ('interval_ms', 'late_ms', 'wake_late_ms')); mean = lambda k: sum(x[k] for x in F) / len(F); pics, steps = 1000 * len(iv) / sum(iv), 1000 / mean('interval_ms'); q = lambda v: ' '.join('%6.2f' % at(v, p) for p in (.01, .05, .5, .95, .99))
    print('     pictures %.1f a second, steps of the game %.1f a second' % (pics, steps)); print('     ms between two pictures (1 5 50 95 99 %%): %s   longest %.2f' % (q(iv), max(iv))); print('     ms handed over later than planned:         %s;  woken up later: %s' % (q(late), q(wake)))
    print('     delay %.1f ms, preparing %.2f ms, graphics %.2f ms, game busy %.2f ms a step (longest %.1f); left out %d, late steps %d, had to wait %d times, every %d. picture' % (mean('delay_ms'), mean('prep_ms'), mean('gpu_ms'), mean('busy_ms'), max(x['busy_ms'] for x in F), sum(x['skip_due'] + x['skip_admit'] for x in F), sum(x['late_frames'] for x in F), F[-1]['stalls'] - F[0]['stalls'], max(x['stride'] for x in F)))
    print('     per step: ' + ', '.join('%s %.1f' % (k, mean(k)) for k in ('matchable', 'matches', 'frozen', 'spinning', 'changed', 'flat', 'placed', 'particles')))
    good = abs(steps - 60) < .3 and pics > 61 and (want is None or abs(pics - want) < want * .02); r.rate = pics; return good, 'pictures and steps as they should be' if good else 'NOT the rate it should be (%s)' % (want or 'more than 60')
def load(r, t, p):
    f = glob.glob(j(r.o, 'dump', '%06d_%s_*.raw' % (t, p)))
    if not f: return None
    m = re.search(r'_(\d+)x(\d+)_(bgra|rgba)', f[0]); w, h = int(m[1]), int(m[2]); b = open(f[0], 'rb').read(); return (w, h, m[3], b) if len(b) == w * h * 4 else None
def away(A, B): # how far apart two pictures are, 0 to 255: the largest difference of a color, on average; every third pixel of every third row
    w, h, _, x = A; y = B[3]; s = n = 0
    for k in range(0, h, 3):
        o = k * w * 4; u, v = x[o:o + w * 4], y[o:o + w * 4]; d = [max(abs(p - q), abs(g - i), abs(l - m)) for p, q, g, i, l, m in zip(u[0::12], v[0::12], u[1::12], v[1::12], u[2::12], v[2::12])]; s += sum(d); n += len(d)
    return s / n
def window(P): w, h = P[0], P[1]; return 48 * w // 892, 156 * w // 892, 14 * h // 456, 136 * h // 456 # where the item window is
def away_there(A, B): # the same as away, in the item window: every second pixel of every second row
    w = A[0]; x0, x1, y0, y1 = window(A); s = n = 0
    for k in range(y0, y1, 2):
        o = (k * w + x0) * 4; e = (k * w + x1) * 4; u, v = A[3][o:e], B[3][o:e]; d = [max(abs(p - q), abs(g - i), abs(l - m)) for p, q, g, i, l, m in zip(u[0::8], v[0::8], u[1::8], v[1::8], u[2::8], v[2::8])]; s += sum(d); n += len(d)
    return s / n
def strip(r, name, rows): # item windows: the real one, the filled-in one and the next one, twice as large, next to each other; one row for each
    lines = []
    for three in rows:
        w, kind = three[0][0], three[0][2]; x0, x1, y0, y1 = window(three[0])
        for k in range(y0, y1):
            line = b''
            for P in three:
                o = (k * w + x0) * 4; u = bytearray(P[3][o:o + (x1 - x0) * 4])
                if kind == 'rgba': u[0::4], u[2::4] = u[2::4], u[0::4]
                line += b''.join(bytes(u[i:i + 4]) * 2 for i in range(0, len(u), 4))
            lines += [line, line]
    body = b''.join(reversed(lines)); le = lambda v: v.to_bytes(4, 'little'); open(j(r.o, name), 'wb').write(b'BM' + le(54 + len(body)) + le(0) + le(54) + le(40) + le(len(lines[0]) // 4) + le(len(lines)) + b'\1\0\x20\0' + le(0) * 6 + body)
def sheet(r, name, A, B): # the real one | the filled-in one | where they differ, four times as strong
    w, h, kind, x = A; y = B[3]; rows = []
    for k in range(h - 1, -1, -1):
        o = k * w * 4; u, v = bytearray(x[o:o + w * 4]), bytearray(y[o:o + w * 4]); d = bytearray(min(255, 4 * abs(p - q)) for p, q in zip(u, v))
        if kind == 'rgba':
            for z in (u, v, d): z[0::4], z[2::4] = z[2::4], z[0::4]
        rows.append(bytes(u) + bytes(v) + bytes(d))
    body = b''.join(rows); le = lambda v: v.to_bytes(4, 'little'); open(j(r.o, name), 'wb').write(b'BM' + le(54 + len(body)) + le(0) + le(54) + le(40) + le(3 * w) + le(h) + b'\1\0\x20\0' + le(0) * 6 + body)
def filled(r): # frame t is left out of the interpolation, the first picture of frame t + 1 is what is filled in for it
    rows, turning, shown = [], [], []; rolls = {int(l.split()[0]) for l in open(j(r.o, 'dump', 'notes.txt')) if l.split()[1:] == ['roll']} # the program says when both item pictures changed
    for number, f in enumerate(sorted(glob.glob(j(r.o, 'dump', '*_p1_*.raw')))):
        t = int(os.path.basename(f)[:6])
        if os.path.getmtime(f) < r.race + FROM or t & 1: continue
        real, mid, new = load(r, t - 1, 'p0'), load(r, t, 'p0'), load(r, t, 'p1')
        if not (real and mid and new): continue
        if number % 5 == 0: rows.append((away(real, mid), away(real, new), t))
        if t in rolls:
            turning.append((away_there(real, mid), away_there(real, new), t))
            if len(turning) % 2 == 1 and len(shown) < 6: shown.append((real, mid, new))
    if len(rows) < 8: return False, 'only %d pictures to compare' % len(rows)
    e, n = (sum(x[i] for x in rows) / len(rows) for i in (0, 1)); worst = max(rows); moved = [x for x in rows if x[1] > 2] or rows; best = min(moved, key=lambda x: x[0] / x[1])
    print('     %d filled-in pictures against the real ones, 0 to 255: %.2f off on average (the next picture instead: %.2f); worst %.2f of %.2f, at frame %d' % (len(rows), e, n, worst[0], worst[1], worst[2]))
    for name, x in (('worst.bmp', worst), ('best.bmp', best)): sheet(r, name, load(r, x[2] - 1, 'p0'), load(r, x[2], 'p0'))
    good = e < n * .6; say = 'filled-in pictures are %s to the real ones' % ('close' if good else 'NOT close'); r.rolled = len(turning) >= 4
    if r.rolled:
        a, b = (sum(x[i] for x in turning) / len(turning) for i in (0, 1)); evenly = a < b * .5; good = good and evenly; strip(r, 'roulette.bmp', shown)
        print('     the item roulette, %d filled-in pictures where the next item came in: %.1f off (the next picture instead: %.1f)' % (len(turning), a, b)); say += ', the roulette %s' % ('turns on evenly' if evenly else 'does NOT turn on evenly')
    else: print('     no item roulette in this race (%d pictures of one)' % len(turning))
    return good, say
bad = 0
for case in cases:
    env = {'pace': {'Luminous': {}, 'Classic': {'FPS_DEV_REFRESH': '144'}}, 'filled': {p: {'FPS_DEV_REFRESH': '120', 'FPS_DEV_DOUBLE': '1', 'DLSS_DUMP_FROM': '2401', 'DLSS_DUMP_EVERY': '8', 'DLSS_DUMP_COUNT': '2'} for p in FOLDER}}[case]
    runs = [start(p, case, dict(env[p], **({'DLSS_DUMP': j(work, case + '_' + p, 'dump')} if case == 'filled' else {}))) for p in packs]; print('== %s: %d programs started' % (case, len(runs)), flush=True); play(runs)
    for r in runs:
        x = console(r); crash = [j(d, n) for d, _, fs in os.walk(j(r.o, 'UserData', 'Logs')) for n in fs if n == 'crash_summary.json']; ok, say = r.end == 'ok' and not crash, r.end
        if ok and r.pack == 'Luminous' and 'Race from /Binaries/LumMenus.pul' not in x: ok, say = False, "the race's own archive was never opened" # the title screen never opens it
        if ok: ok, say = (pace(r, 144 if r.pack == 'Classic' else None) if case == 'pace' else filled(r))
        bad += not ok; print('%s %s, %s: %s; the race loaded after %s s, %d pictures, crash reports %d' % ('ok  ' if ok else 'FAIL', case, r.pack, say, '%.0f' % (r.race - r.t) if r.race else '-', len(glob.glob(j(r.o, 'pic_*.bmp'))), len(crash)), flush=True)
        for c in crash: print(open(c, errors='replace').read()[:1500])
        if not ok: print('\n'.join('     ' + l[:200] for l in x.splitlines()[-30:]))
        for f in glob.glob(j(r.o, 'dump', '*.raw')): os.remove(f)
    if case == 'filled' and not any(getattr(r, 'rolled', False) for r in runs): bad += 1; print('FAIL no pack hit an item box in this run, so the roulette was not tested: run it again with --cases filled')
print('ALL PASSED: now look at the pictures, they must show a race with a running clock' if not bad else '%d FAILED' % bad); sys.exit(bad)
