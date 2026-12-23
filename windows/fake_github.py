# Answers as GitHub's API would, for LCL_GITHUB_API_URL: fake_github.py <port> <version> <file> [<file> ...]
# Offers one launcher release with these files, so a self-update can be tried before the release is public.
import http.server, json, os, sys
port, version, files = int(sys.argv[1]), sys.argv[2], {os.path.basename(f): f for f in sys.argv[3:]}
class Handler(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        name = self.path.split('?')[0].rsplit('/', 1)[-1]
        if name == 'releases':
            assets = [{'name': n, 'browser_download_url': f'http://127.0.0.1:{port}/{n}'} for n in files]
            kind, body = 'application/json', json.dumps([{'tag_name': 'v' + version, 'prerelease': False, 'published_at': '2026-01-01T00:00:00Z', 'assets': assets}]).encode()
        elif name in files: kind, body = 'application/octet-stream', open(files[name], 'rb').read()
        else: return self.send_error(404)
        self.send_response(200); self.send_header('Content-Type', kind); self.send_header('Content-Length', str(len(body))); self.end_headers(); self.wfile.write(body)
http.server.ThreadingHTTPServer(('127.0.0.1', port), Handler).serve_forever()
