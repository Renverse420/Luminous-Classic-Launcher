"""TEST ONLY: a pretend Discord. python -I fakediscord.py <mood> <name or folder> [log]
Windows: serves the pipe \\\\.\\pipe\\<name>0; elsewhere the socket <folder>/discord-ipc-0. Moods: ok (greets and answers) | silent (reads, never says a word) | late:<s> (greets after s seconds)
deaf (doesn't even read) | close (hangs up after the hello) | junk (answers with nonsense) | ping (greets, then pings) | moody (silent for the first two connections, then ok)"""
import json, os, struct, sys, threading, time
mood, name = sys.argv[1:3]; out = open(sys.argv[3], 'w', encoding='utf-8') if len(sys.argv) > 3 else sys.stdout; t0 = time.time(); L = threading.Lock(); count = [0]
def say(t):
    with L: print('%7.3f %s' % (time.time() - t0, t), file=out, flush=True)
READY = json.dumps({'cmd': 'DISPATCH', 'data': {'v': 1, 'user': {'id': '1', 'username': 'test'}}, 'evt': 'READY', 'nonce': None}, separators=(',', ':')).encode()
frame = lambda op, b: struct.pack('<II', op, len(b)) + b
def talk(n, recv, send, close):
    def read(k):
        d = b''
        while len(d) < k:
            x = recv(k - len(d))
            if not x: raise EOFError
            d += x
        return d
    m = mood; m = ('silent' if n <= 2 else 'ok') if m == 'moody' else m
    try:
        if m == 'deaf': say('connection %d: not listening' % n); time.sleep(3600)
        while True:
            op, size = struct.unpack('<II', read(8)); body = read(size)
            try: j = json.loads(body)
            except ValueError: j = {}
            if op == 0:
                say('connection %d: hello from client %s' % (n, j.get('client_id')))
                if m == 'silent': continue
                if m == 'close': close(); say('connection %d: hung up' % n); return
                if m == 'junk': send(b'\xff' * 64); continue
                if m.startswith('late:'): time.sleep(float(m[5:]))
                send(frame(1, READY)); say('connection %d: greeted' % n)
                if m == 'ping': send(frame(3, b'{"x":1}'))
            elif op == 4: say('connection %d: pong %s' % (n, body.decode()))
            elif op == 1:
                a = j.get('args', {}).get('activity', {}); say('connection %d: %s %s' % (n, j.get('cmd'), j.get('evt') or json.dumps(a, ensure_ascii=False)[:150]))
                if m != 'silent': send(frame(1, json.dumps({'cmd': j.get('cmd'), 'data': {}, 'evt': None, 'nonce': j.get('nonce')}).encode()))
            else: say('connection %d: opcode %d' % (n, op))
    except (EOFError, OSError) as e: say('connection %d: over' % n)
    finally:
        try: close()
        except OSError: pass
if os.name == 'nt':
    import ctypes as C, ctypes.wintypes as W
    k = C.WinDLL('kernel32', use_last_error=True); k.CreateNamedPipeW.restype = W.HANDLE; k.CreateNamedPipeW.argtypes = [W.LPCWSTR, W.DWORD, W.DWORD, W.DWORD, W.DWORD, W.DWORD, W.DWORD, C.c_void_p]
    k.ConnectNamedPipe.argtypes = [W.HANDLE, C.c_void_p]; k.ReadFile.argtypes = [W.HANDLE, C.c_void_p, W.DWORD, C.POINTER(W.DWORD), C.c_void_p]; k.WriteFile.argtypes = [W.HANDLE, C.c_void_p, W.DWORD, C.POINTER(W.DWORD), C.c_void_p]
    k.CloseHandle.argtypes = [W.HANDLE]; k.DisconnectNamedPipe.argtypes = [W.HANDLE]
    def serve(h, n):
        def recv(size):
            b = C.create_string_buffer(size); g = W.DWORD()
            if not k.ReadFile(h, b, size, C.byref(g), None): raise EOFError
            return b.raw[:g.value]
        def send(d):
            g = W.DWORD()
            if not k.WriteFile(h, d, len(d), C.byref(g), None): raise EOFError
        def close(): k.DisconnectNamedPipe(h); k.CloseHandle(h)
        talk(n, recv, send, close)
    size = 48 if mood == 'deaf' else 65536; first = True
    while True:
        h = k.CreateNamedPipeW('\\\\.\\pipe\\%s0' % name, 3, 0, 255, size, size, 0, None)
        if h == W.HANDLE(-1).value or h is None: say('no pipe: %d' % C.get_last_error()); sys.exit(1)
        if first: say('ready'); first = False
        if not k.ConnectNamedPipe(h, None) and C.get_last_error() != 535: k.CloseHandle(h); continue
        count[0] += 1; threading.Thread(target=serve, args=(h, count[0]), daemon=True).start()
else:
    import socket
    p = os.path.join(name, 'discord-ipc-0')
    if os.path.exists(p): os.unlink(p)
    s = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
    if mood == 'deaf': s.setsockopt(socket.SOL_SOCKET, socket.SO_RCVBUF, 256)
    s.bind(p); s.listen(20); say('ready')
    while True:
        c, _ = s.accept(); count[0] += 1; threading.Thread(target=talk, args=(count[0], c.recv, c.sendall, c.close), daemon=True).start()
