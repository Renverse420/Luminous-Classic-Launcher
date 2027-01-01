import hashlib, json, os, sys, urllib.parse
port, out = int(sys.argv[1]), sys.argv[2]; R = []
for spec in sys.argv[3:]:
    tag, *files = spec.split('|'); A = []
    for f in files:
        h = hashlib.sha256(open(f, 'rb').read()).hexdigest(); A.append(dict(name=os.path.basename(f).replace(' ', '.'), size=os.path.getsize(f), digest='sha256:' + h, state='uploaded', browser_download_url='http://127.0.0.1:%d/file?f=%s' % (port, urllib.parse.quote(f))))
    R.append(dict(tag_name=tag, name=tag, draft=False, prerelease=False, body='- notes', html_url='http://127.0.0.1/x', published_at='2027-01-01T12:00:00Z', created_at='2027-01-01T12:00:00Z', assets=A))
json.dump(R, open(out, 'w'), indent=1); print(len(R), 'releases')
