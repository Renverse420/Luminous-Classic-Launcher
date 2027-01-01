"""a pretend GitHub with the packs' releases: hub.py <port> <releases.json>   (the JSON is read anew for every question; files by their place in it)"""
import http.server, json, os, sys, urllib.parse
class H(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        q = urllib.parse.urlparse(self.path)
        if q.path == '/releases':
            d = json.dumps(json.load(open(sys.argv[2]))).encode(); self.send_response(200); self.send_header('Content-Length', str(len(d))); self.end_headers(); self.wfile.write(d); return
        p = urllib.parse.parse_qs(q.query).get('f', [''])[0]
        if not os.path.exists(p): self.send_error(404); return
        size = os.path.getsize(p); self.send_response(200); self.send_header('Content-Length', str(size)); self.end_headers()
        with open(p, 'rb') as f:
            while b := f.read(1 << 20): self.wfile.write(b)
    def log_message(self, *a): pass
http.server.ThreadingHTTPServer(('127.0.0.1', int(sys.argv[1])), H).serve_forever()
