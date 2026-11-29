# Adds the 2000 pre-beta bulletin board (www.anarchy-online.com/community/bulletinboard/, conference 3) to the
# build input. Reads the board's pages as the Wayback Machine saved them (downloaded with HarvestWayback.cs from
# a plan made by ao_forum_harvest/tools/make_prebeta_plan.py) and writes THREADS_OUT: THREADS_IN without any earlier
# pre-beta threads, then the pre-beta threads at the end, so the other threads keep their order.
#   python -I ExtractPrebeta.py PREBETAFOLDER THREADS_IN THREADS_OUT
#
# Only copies saved in May 2000 still show the messages' text (22-24 April 2000); later copies show empty
# messages. Each saved message page names the message it answers and lists its replies, so the messages are put
# together into threads by following the replies up to the first message. Messages the pages name but whose text
# wasn't saved are counted on the thread ("unsaved"; a missing first message is "noStart" instead). The board had
# its own accounts, so its members go by name.
import sys, os, re, gzip, json, html
from datetime import datetime

folder, threads_in, threads_out = sys.argv[1:4]
DATE = r'((?:Mon|Tue|Wed|Thu|Fri|Sat|Sun) \w{3} +\d+ \d\d:\d\d:\d\d \d{4})'
head_rx = re.compile(r'Nr (\d+) posted by (\S+)\s+' + DATE)
parent_rx = re.compile(r'In reply to message <a href="[^"]*msgnum=(\d+)">(.*?)</a> from (\S+)', re.S)
title_rx = re.compile(r'<h2>(.*?)</h2></p>\s*<p>(.*?)</p>\s*</td>', re.S)
reply_rx = re.compile(r'<a href="submessage\.conference\?[^"]*msgnum=(\d+)">(\S+?):\s+' + DATE, re.S)

def when(s): return datetime.strptime(re.sub(r' +', ' ', s), '%a %b %d %H:%M:%S %Y').strftime('%Y-%m-%d %H:%M')
def text(s): return html.unescape(re.sub(r'<[^>]+>', '', s)).strip()

def body(h, d):
    # The board's text: lines ending in <br>, a blank line between paragraphs; spaces it kept as &nbsp;. Quoted
    # lines start with "> " already, so the board's colouring of them (<span class=quoted>, <font>) is left out.
    # Pictures become "[picture]" links to the Wayback Machine as of the post's day, as elsewhere in the archive.
    h = h.replace('&nbsp;', ' ')
    h = re.sub(r'</?(?:span|font)\b[^>]*>', '', h, flags=re.I)
    h = re.sub(r'<img\s+src="([^"]+)"[^>]*>', lambda m: f'<a href="https://web.archive.org/web/{d[:10].replace("-", "")}/'
               f'{html.escape(m.group(1))}">[picture]</a>', h, flags=re.I)
    for tag in ('i', 'b'):
        h += f'</{tag}>' * max(0, len(re.findall(f'<{tag}>', h, re.I)) - len(re.findall(f'</{tag}>', h, re.I)))
    lines = [l.strip() for l in re.split(r'\s*<br>\s*', h.strip())]
    while lines and lines[-1] == '': lines.pop()
    return '<br>\n'.join(lines)

msgs, named = {}, {}            # msgnum -> message with text; msgnum -> (parent msgnum, title) for every message named
for row in open(os.path.join(folder, 'done.tsv'), encoding='utf-8'):
    r = row.rstrip('\n').split('\t')
    if len(r) < 9 or r[2] != 'ok' or 'submessage' not in r[1]: continue
    s = open(os.path.join(folder, 'files', r[8]), encoding='latin-1').read()
    s = re.sub(r'(?s)<!--.*?-->', '', s)
    m, t = head_rx.search(s), title_rx.search(s)
    if not m or not t: continue                              # an empty message (copies saved after May 2000)
    n = m.group(1)
    p = parent_rx.search(s)
    if p: named.setdefault(p.group(1), (None, text(p.group(2))))
    for rm in reply_rx.finditer(s): named.setdefault(rm.group(1), (n, None))
    d = when(m.group(3))
    msg = {'n': n, 'a': m.group(2), 'd': d, 'parent': p.group(1) if p else None,
           't': text(t.group(1)), 'h': body(t.group(2), d), 'saved': f'https://web.archive.org/web/{r[0]}/{r[1]}'}
    if n not in msgs or len(msg['h']) > len(msgs[n]['h']): msgs[n] = msg
for n, m in msgs.items(): named[n] = (m['parent'], m['t'])

def root(n):
    seen = set()
    while named.get(n, (None,))[0] and n not in seen: seen.add(n); n = named[n][0]
    return n

groups = {}
for n in named: groups.setdefault(root(n), []).append(n)
# A run of replies whose first message and the reply between weren't saved joins the thread of the same title
def bare(t): return re.sub(r'^(Re: ?)+', '', t or '').strip().lower()
for top in [t for t in groups if t not in msgs]:
    same = [o for o in groups if o != top and o in msgs and bare(msgs[o]['t']) == bare(named[top][1])]
    if len(same) == 1: groups[same[0]] += groups.pop(top)
out_threads = []
for top, ns in groups.items():
    posts = sorted((msgs[n] for n in ns if n in msgs), key=lambda m: (m['d'], int(m['n'])))
    if not posts: continue
    title = msgs[top]['t'] if top in msgs else named[top][1] or posts[0]['t']
    title = re.sub(r'^(Re: ?)+', '', title).strip() or title
    rec = {'key': 'p' + top, 'src': 'prebeta', 'cat': 'Before the Beta', 'board': 'Pre-beta Bulletin Board',
           'title': title, 'saved': (msgs[top] if top in msgs else posts[0])['saved'], 'later': 0, 'gapAfter': 0,
           'unsaved': sum(n not in msgs for n in ns if n != top), 'noStart': top not in msgs, 'posts': []}
    for m in posts:
        p = {'a': m['a'], 'd': m['d'], 'h': m['h']}
        if m['t'] not in (title, 'Re: ' + title): p['t'] = m['t']
        rec['posts'].append(p)
    out_threads.append(rec)
out_threads.sort(key=lambda t: t['posts'][0]['d'])

kept = 0
with gzip.open(threads_out, 'wt', encoding='utf-8', newline='\n') as f:
    for line in gzip.open(threads_in, 'rt', encoding='utf-8'):
        if line.strip() and json.loads(line)['src'] != 'prebeta': f.write(line if line.endswith('\n') else line + '\n'); kept += 1
    for t in out_threads: f.write(json.dumps(t, ensure_ascii=False) + '\n')
print(kept, 'threads kept;', len(out_threads), 'pre-beta threads,', sum(len(t['posts']) for t in out_threads), 'posts,',
      sum(t['unsaved'] for t in out_threads), 'messages named without text')
