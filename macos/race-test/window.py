#!/usr/bin/env python3
# TEST ONLY (branch dev): the same race in a REAL window, for what only a window shows: whether Enhanced Frame Interpolation keeps its rate, and when the display really shows each picture.
# window.py <work folder> <case>=<data>=<video settings, one per ;> ...        (window.sh does everything; ask the player first: the window is in front and has the keyboard)
# A setting that starts with ! is a variable for the program, e.g. !LCL_NO_WATCH=1. Every run also writes pictures.csv (LCL_PICTURES): what the renderer made of each picture.
# <data> is a clone of a launcher's data folder with a program that was built with renderer.test.patch. One run after the other, 34 s of racing each, without sound. shown.csv comes from the hook in
# aurora-main/lib/dawn/MetalBinding.mm (Mac only): when each image of the window was asked for, when it came, and when the display showed it, 0 for never.
import bisect, csv, os, sys
here = os.path.dirname(os.path.abspath(__file__)); work = os.path.abspath(sys.argv[1]); cases = [c.split('=', 2) for c in sys.argv[2:]]
def functions(data): # race.py's, with this data folder
    sys.argv = ['race.py', data, work]; g = {'__name__': 'race', '__file__': os.path.join(here, 'race.py')}; exec(open(g['__file__'], encoding='utf-8').read().split('\nbad = 0\n')[0], g); return g
def table(file):
    with open(file, newline='') as f: return [{k: float(v) for k, v in x.items() if v} for x in csv.DictReader(f) if None not in x.values() and None not in x]
def spread(v, at): v = sorted(v); return ' '.join('%7.2f' % v[min(len(v) - 1, int(p * len(v)))] for p in at) if v else '-'
bad = 0
for name, data, video in cases:
    g = functions(os.path.abspath(data)); pack = next(p for p in ('Luminous', 'Classic') if os.path.isdir(os.path.join(data, 'Native', p)))
    parts = video.split(';'); env = dict(v[1:].split('=', 1) for v in parts if v.startswith('!')); env['LCL_PICTURES'] = os.path.join(work, name + '_pictures.csv')
    r = g['start'](pack, name, env, '\n'.join(v for v in parts if not v.startswith('!')) + '\n', True); g['play']([r]); o = r.o; x = g['console'](r); print('== %s: %s' % (name, r.end), flush=True)
    told = [l for l in x.splitlines() if any(w in l for w in ('Using present mode', 'present mode ', 'Exclusive fullscreen', 'Frame interpolation:', 'surface texture', 'Skipping present'))]
    for l in told[:14] + (['... %d lines in all' % len(told)] if len(told) > 14 else []): print('     | ' + l[-170:])
    if r.end != 'ok': bad += 1; print('\n'.join('     ' + l[:200] for l in x.splitlines()[-25:])); continue
    P, F = table(os.path.join(o, 'trace.presents.csv')), table(os.path.join(o, 'trace.frames.csv')); origin = int(open(os.path.join(o, 'trace.origin.txt')).read()) / 1e6; end = F[-1]['t_ms']
    P, F = [p for p in P if p['t_ms'] > end - 20000 and 'content_ms' in p], [f for f in F if f['t_ms'] > end - 20000 and 'stride' in f]; seconds = (F[-1]['t_ms'] - F[0]['t_ms']) / 1000; mean = lambda k: sum(f[k] for f in F) / len(F)
    falls = sum(a['stride'] != 0 and b['stride'] == 0 for a, b in zip(F, F[1:])); plain = sum(f['stride'] == 0 for f in F) / len(F) * seconds; pics, steps = len(P) / seconds, len(F) / seconds
    print('     last %.0f s: pictures %.1f a second, steps %.1f; %.1f s of them back at 60 (fell back %d times in them); left out: %d too late, %d for room' % (seconds, pics, steps, plain, falls, sum(f['skip_due'] for f in F), sum(f['skip_admit'] for f in F)))
    print('     graphics %.2f ms, preparing %.2f ms, delay %.1f ms; waited for an image of the window (half, 90, 99 %%, longest): %s ms' % (mean('gpu_ms'), mean('prep_ms'), mean('delay_ms'), spread([p['acquire_ms'] for p in P], (.5, .9, .99, 1))))
    print('     handed over later than planned (half, 90, 99 %%, longest): %s ms' % spread([p['late_ms'] for p in P if p['content_ms']], (.5, .9, .99, 1)))
    s = env['LCL_PICTURES']
    if os.path.exists(s):
        D = [d for d in table(s) if d['done_ms'] - origin > end - 20000]; two = [d for d in D if d['rest_ms'] and d['scene_ms']]
        print('     %d pictures judged, too much %d, without a rest %d; done after its moment (5, 50, 95, 99 %%): %s ms; scene %s ms (50, 99 %%), the rest %s ms (1, 50, 99 %%), scene times exact in %d %%' % (len(D), sum(d['too_much'] for d in D), sum(d['thread_busy'] for d in D),
            spread([d['done_ms'] - d['overdue_ms'] + 25 / 6 for d in D], (.05, .5, .95, .99)), spread([d['scene_ms'] - max(d['submit_ms'], e['done_ms']) for e, d in zip(two, two[1:])], (.5, .99)), spread([d['done_ms'] - max(d['scene_ms'], d['rest_ms']) for d in two], (.01, .5, .99)), 100 * sum(d['exact'] for d in two) // max(len(two), 1)))
    s = os.path.join(o, 'shown.csv')
    if os.path.exists(s):
        S = table(s); asked = [d['asked_ms'] - origin for d in S]; got, never, lag, times = 0, 0, [], []
        for p in P:
            i = bisect.bisect_left(asked, p['acq_start_ms'] - .6)
            if i >= len(S) or abs(asked[i] - p['acq_start_ms']) > .6: continue
            got += 1; at = S[i]['shown_ms']
            if not at: never += 1; continue
            times.append(at - origin)
            if p['content_ms']: lag.append(at - origin - p['content_ms'])
        times.sort(); gaps = [b - a for a, b in zip(times, times[1:])]; even = sum(7.3 < x < 9.4 for x in gaps) / max(len(gaps), 1) * 100
        print('     on the screen: %d of %d pictures found, %d never shown; %.1f %% of them 8.3 ms after the one before; between two (1, 5, 50, 95, 99 %%, longest): %s ms' % (got, len(P), never, even, spread(gaps, (.01, .05, .5, .95, .99, 1))))
        print('     seen after its moment (1, 5, 50, 95, 99 %%, longest): %s ms' % spread(lag, (.01, .05, .5, .95, .99, 1)))
    if name.startswith('now'):
        good = pics > 117 and plain == 0 and abs(steps - 60) < .5; bad += not good; print('%s %s: %s' % ('ok  ' if good else 'FAIL', name, 'keeps its rate, and 60 steps' if good else 'does NOT keep 120 pictures and 60 steps'))
print('ALL PASSED' if not bad else '%d FAILED' % bad); sys.exit(bad)
