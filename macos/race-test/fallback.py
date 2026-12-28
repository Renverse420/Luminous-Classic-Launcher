#!/usr/bin/env python3
# TEST ONLY (branch dev): what a player gets whose compiler can't take the launcher's changes to the renderer, and whether the setting reaches the game. fallback.py <data> <new work folder>
# <data>: a CLONE of a launcher's data folder with Luminous Redux in it. 1: a launcher whose renderer.patch has a mistake in it builds the pack: it has to be there without the changes, say so, and start.
# 2: the real launcher finds that build out of date, builds it with the changes, switches Enhanced Frame Interpolation to "My monitor", and the game's log says that it has read it.
# Without a window (the program's own --headless, it stays at the title screen) and without sound; the player's own folders are not written to.
import hashlib, json, os, re, shutil, subprocess, sys, time
j = os.path.join; data, work = map(os.path.abspath, sys.argv[1:3]); HERE = os.path.dirname(os.path.abspath(__file__)); mac = sys.platform == 'darwin'; bad = 0
if data.startswith(os.path.expanduser('~/Library/Application Support/')): sys.exit("this is the player's own folder: clone it first")
if os.path.exists(work): sys.exit(work + ' is already there')
def plain(t): return re.sub(r'([/\\]Users[/\\]+)[^/\\ ]+', r'\1<user>', t.replace(data, '<data>'))
def check(ok, what):
    global bad; bad += not ok; print(plain('%s %s' % ('ok  ' if ok else 'FAIL', what)), flush=True)
game = json.load(open(j(data, 'config.json'), encoding='utf-8-sig'))['GameLocation']; SRC = os.path.abspath(j(HERE, '..', '..')); P = ('WheelWizard', 'Resources', 'Native', 'renderer.patch')
for n in ('good', 'broken'): shutil.copytree(SRC, j(work, n), ignore=shutil.ignore_patterns('bin', 'obj', '.git', 'renderer.test.patch'))
t = open(j(work, 'broken', *P), encoding='latin-1', newline='').read(); i = t.index('diff --git a/aurora-main/lib/gfx/picture_clock.cpp'); k = t.index('diff --git ', i + 10); s = t[i:k]; m = re.search(r'@@ -0,0 \+1,(\d+) @@\n', s); lines = s[m.end():].split('\n')[:int(m[1])]
lines[3] = '+this is no C++;'; text = ''.join(l[1:] + '\n' for l in lines).encode('latin-1'); oid = hashlib.sha1(b'blob %d\0' % len(text) + text).hexdigest() # git's id of the file put right, so that the launcher takes it
open(j(work, 'broken', *P), 'w', encoding='latin-1', newline='').write(t[:i] + re.sub(r'index 0{40}\.\.[0-9a-f]{40}', 'index ' + '0' * 40 + '..' + oid, s[:m.end()]) + '\n'.join(lines) + '\n' + t[k:])
def steps(which, *what):
    r = subprocess.run(['dotnet', 'run', '-c', 'Release', '--project', j(work, which, 'macos', 'race-test', 'stepcheck'), '--', data, game, *what], stdout=subprocess.PIPE, stderr=subprocess.STDOUT, encoding='utf-8', errors='replace')
    out = [l for l in r.stdout.splitlines() if re.match(r'(ok  |FAIL|     )\S?', l) and 'warning' not in l or 'error' in l]; print('== %s launcher: %s' % (which, ' '.join(what))); print('\n'.join(plain(l)[:300] for l in out), flush=True); check(r.returncode == 0, 'steps done (%d)' % r.returncode); return r.stdout
O = j(data, 'Native', 'Luminous')
def info(): return json.load(open(j(O, 'build.json'), encoding='utf-8-sig'))
def runs(seconds): # the finished program itself, from its place
    if mac: a = next(n for n in os.listdir(O) if n.endswith('.app')); exe = j(O, a, 'Contents', 'MacOS', a[:-4])
    else: exe = j(O, next(n for n in os.listdir(O) if n.endswith('.exe')))
    tmp = j(work, 'tmp'); os.makedirs(tmp, exist_ok=True); L = j(O, 'UserData', 'Logs'); before = set(os.listdir(L)) if os.path.isdir(L) else set(); t0 = time.time()
    p = subprocess.Popen([exe, '--race-cpu', '--headless'], cwd=O, env=dict(os.environ, SDL_MAC_BACKGROUND_APP='1', TMPDIR=tmp, TMP=tmp, TEMP=tmp, XDG_RUNTIME_DIR=tmp), stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    while time.time() - t0 < seconds and p.poll() is None: time.sleep(.5)
    alive = p.poll() is None
    if alive: p.kill(); p.wait()
    x = ''.join(open(j(d, f), encoding='utf-8', errors='replace').read() for n in sorted(set(os.listdir(L)) - before) for d, _, fs in os.walk(j(L, n)) for f in fs if f == 'console.log'); return alive, x
out = steps('broken', 'build:luminous', 'status:luminous', 'rate:luminous'); b = info()
check(b['Renderer'] == '' and b['RendererFailed'] != '' and b['RendererFailures'] >= 1, 'built without the changes, and the launcher knows it (failures %s, "%s")' % (b['RendererFailures'], str(b['RendererError'])[:160])); check('setting: none' in out, 'the setting is not offered for this build')
alive, x = runs(20); check(alive and 'WiiCompiled' in x, 'that program runs for 20 s without a window')
out = steps('good', 'status:luminous', 'build:luminous', 'status:luminous', 'rate:luminous', 'rate:luminous:1'); b = info()
check(b['Renderer'] != '' and b['RendererFailed'] == '' and b['RendererFailures'] == 0, 'built with the changes again'); check('setting: 1' in out, 'the setting is on')
c = open(j(O, 'UserData', 'Config.toml'), encoding='utf-8').read(); check(re.search(r'(?m)^frame_interpolation_fps\s*=\s*1\s*$', c[c.index('[video]'):]) is not None, "it is in the game's own settings file")
alive, x = runs(20); check(alive, 'the program with the changes runs for 20 s without a window'); check('frame_interpolation_fps=1' in x, 'and says in its log that it has read the setting')
print('ALL PASSED' if not bad else '%d FAILED' % bad); sys.exit(bad)
