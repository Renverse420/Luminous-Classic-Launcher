# A proxy on this PC (HTTPS_PROXY=http://127.0.0.1:<port> for the launcher under test) whose connections to a host go silent: nothing comes any more, but they stay open, as after a computer has slept.
# silent_proxy.py <port> <log> <part of the host's name> <MB before it goes silent>[,<MB for the 2nd connection>...]  [most MB a second for that host]      0 = silent from the first byte; "-" = never. Ends with the shell that started it.
import socket, sys, threading, time
port, log, part = int(sys.argv[1]), open(sys.argv[2], 'w', encoding='utf-8'), sys.argv[3]; limits = [None if x == '-' else float(x) * 1048576 for x in sys.argv[4].split(',')]; rate = float(sys.argv[5]) * 1048576 if len(sys.argv) > 5 else 0
lock, begin, seen = threading.Lock(), time.time(), [0]
def say(*w):
    with lock: print('%7.1f s ' % (time.time() - begin), *w, file=log, flush=True)
def up(a, b):
    try:
        while (d := a.recv(65536)): b.sendall(d)
    except OSError: pass
    try: b.shutdown(socket.SHUT_WR)
    except OSError: pass
def serve(c):
    try:
        head = b''
        while b'\r\n\r\n' not in head:
            d = c.recv(4096)
            if not d: return
            head += d
        what, target = head.split(b' ')[:2]; host, _, p = target.decode().rpartition(':')
        if what != b'CONNECT': c.sendall(b'HTTP/1.1 405 No\r\n\r\n'); return
        s = socket.create_connection((host, int(p)), 20); s.settimeout(None); c.sendall(b'HTTP/1.1 200 OK\r\n\r\n'); limit = None; mine = part in host; n = 0
        if mine:
            with lock: n = seen[0] = seen[0] + 1
            limit = limits[n - 1] if n <= len(limits) else None
        if mine: say('connection', n, 'to', host, 'goes silent after', 'never' if limit is None else '%.1f MB' % (limit / 1048576))
        threading.Thread(target=up, args=(c, s), daemon=True).start(); got, t0 = 0, time.time()
        while (d := s.recv(65536)):
            if limit is not None and got + len(d) > limit:
                say('connection', n, 'is silent now, after', got, 'bytes'); t = time.time(); c.settimeout(None)
                while True:   # until the launcher leaves it
                    time.sleep(0.2)
                    try:
                        c.sendall(b'')
                        import select
                        r, _, x = select.select([c], [], [c], 0)
                        if r and c.recv(1, socket.MSG_PEEK) == b'': break
                    except OSError: break
                say('connection', n, 'was left by the launcher after', '%.1f s' % (time.time() - t)); return
            c.sendall(d); got += len(d)
            if mine and rate and (ahead := got / rate - (time.time() - t0)) > 0: time.sleep(ahead)
        if mine: say('connection', n, 'ended after', got, 'bytes')
    except OSError as e: say('error', e)
    finally:
        for x in (c, locals().get('s')):
            try: x and x.close()
            except OSError: pass
l = socket.create_server(('127.0.0.1', port)); say('listening on', port)
while True: threading.Thread(target=serve, args=(l.accept()[0],), daemon=True).start()
