"""TEST ONLY (branch dev): moods.py <folder with the programs> <statuses> <milliseconds between> <program> [<program> ...] : WiiCompiled's Discord part against a pretend Discord in every mood, all at once.
Every program gets a folder of its own as XDG_RUNTIME_DIR, TMPDIR, TMP and TEMP, where only the pretend Discord is: no real Discord is contacted."""
import glob, os, shutil, subprocess, sys, tempfile, threading, time
H = os.path.dirname(os.path.abspath(__file__)); W, N, MS = sys.argv[1:4]; programs = sys.argv[4:]; res = {}
moods = ['ok', 'silent', 'late:0.4', 'late:3', 'close', 'junk', 'ping', 'deaf', 'moody'] + ([] if glob.glob('/tmp/discord-ipc-*') else ['none'])
def run(m, v):
    d = tempfile.mkdtemp(prefix='lcd', dir='/tmp'); log = os.path.join(d, 'log'); srv = None
    if m != 'none': srv = subprocess.Popen([sys.executable, os.path.join(H, 'fakediscord.py'), m, d, log]); time.sleep(1)
    env = dict(os.environ, XDG_RUNTIME_DIR=d, TMPDIR=d, TMP=d, TEMP=d, TSAN_OPTIONS='exitcode=66', ASAN_OPTIONS='exitcode=66'); t = time.time()
    try: r = subprocess.run([os.path.join(W, v), N, MS, 'exit' if m in ('silent', 'deaf') else 'return'], capture_output=True, timeout=70, env=env); o = r.stdout.decode('utf-8', 'replace').strip().split('\n'); e = r.stderr.decode('utf-8', 'replace'); code = 'code %d after %.1f s' % (r.returncode, time.time() - t)
    except subprocess.TimeoutExpired as x: o, e, code = (x.stdout or b'').decode('utf-8', 'replace').strip().split('\n'), '', 'STILL RUNNING after 70 s'
    time.sleep(.3); got = open(log, encoding='utf-8').read().split('\n') if srv else []
    if srv: srv.kill(); srv.wait()
    s = [g for g in got if 'SET_ACTIVITY' in g]; bad = [l for l in e.split('\n') if 'Sanitizer' in l or 'runtime error' in l]
    res[m, v] = '%-9s %-14s %s | %s | %d waits | Discord: %d connections, %d statuses, last %s | reports: %s' % (m, v, o[-1], code, sum('kept the game' in l for l in o), sum('hello from' in g for g in got), len(s), s[-1].split('"details": ')[1].split(',')[0] if s else '-', 'none' if not bad else bad[0][:160])
    if bad: open(os.path.join(W, 'report_%s_%s.txt' % (v, m.replace(':', ''))), 'w').write(e)
    shutil.rmtree(d, ignore_errors=True)
ts = [threading.Thread(target=run, args=(m, v)) for m in moods for v in programs]; [t.start() for t in ts]; [t.join() for t in ts]
for m in moods:
    for v in programs: print(res[m, v])
