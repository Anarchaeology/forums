# Lists what the Wayback Machine saved of Funcom's pre-beta message board (anarchy-online.com/community/bulletinboard/,
# 2000-2001) and writes a download plan for HarvestWayback.cs (in the Timeline's repository, Anarchaeology/timeline).
# One CDX request per host spelling, tried up to three times, 60 s apart.
#   python -I make_prebeta_plan.py OUTFOLDER
# Writes OUTFOLDER/cdx.txt (the full listing) and OUTFOLDER/plan.tsv (one row per distinct saved page: same
# content saved twice is fetched once).
import sys, os, time, urllib.request, urllib.parse

out = sys.argv[1]
os.makedirs(out, exist_ok=True)
UA = 'AnarchaeologyForums/1.0 (personal research on Anarchy Online history; one request at a time)'
rows = []
for host in ('anarchy-online.com', 'anarchyonline.com'):
    q = urllib.parse.urlencode({'url': host + '/community/bulletinboard/', 'matchType': 'prefix',
                                'fl': 'timestamp,original,mimetype,statuscode,digest,length'})
    for attempt in range(3):
        try:
            req = urllib.request.Request('http://web.archive.org/cdx/search/cdx?' + q, headers={'User-Agent': UA})
            text = urllib.request.urlopen(req, timeout=300).read().decode('utf-8', 'replace')
            break
        except Exception as e:
            print(host, 'listing failed:', e); time.sleep(60)
    else:
        sys.exit(f'could not list {host}')
    rows += [l.split(' ') for l in text.splitlines() if l.strip()]
    time.sleep(7)

with open(os.path.join(out, 'cdx.txt'), 'w', encoding='utf-8', newline='\n') as f:
    for r in rows: f.write(' '.join(r) + '\n')

seen, plan = set(), []
for r in sorted(rows):
    ts, url, mime, status, digest = r[:5]
    if status != '200' or mime != 'text/html' or digest in seen: continue
    seen.add(digest); plan.append((ts, url))
with open(os.path.join(out, 'plan.tsv'), 'w', encoding='utf-8', newline='\n') as f:
    for ts, url in plan: f.write(f'{ts}\t{url}\tpre-beta board\n')
months = {}
for ts, _ in plan: months[ts[:6]] = months.get(ts[:6], 0) + 1
print(f'{len(rows)} saved copies listed, {len(plan)} distinct pages to fetch')
print(' '.join(f'{m}:{n}' for m, n in sorted(months.items())))
