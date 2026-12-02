# RecoverForum.py
# Rebuilds BuildForum.cs's input (threads.jsonl.gz) from the published site, for when the harvest folder and the
# threads.jsonl.gz ExtractForum.cs made from it are gone (as happened in November 2026). The thread pages show
# everything BuildForum uses; a few things only as BuildForum worked them out, which gives the same pages again:
#   - each member's avatar and join month, as the pages show them, go on all their posts;
#   - dates and edit times to the minute (the pages show no seconds);
#   - links between threads and posts go back to the @t:/@p: form BuildForum resolves; links it had already
#     turned into plain text (threads left out) stay plain text;
#   - threads saved twice, which BuildForum left out, aren't recovered (nothing showed them).
# The 2000 pre-beta board's threads (keys p..., added by ExtractPrebeta.py) come back the same way.
# Threads are written in the order of random.html's list, which is the order of the lost file.
#
# Checked on 29 Nov 2026: 24,396 threads and 287,043 posts recovered; BuildForum on the result matched the
# published site except 209 pages that order differently a few threads whose last posts fell in the same minute.
#
#   python -I RecoverForum.py SITEFOLDER OUT.jsonl.gz      (SITEFOLDER: the repository root)
import sys, os, re, gzip, json, html
from collections import defaultdict
from datetime import datetime

repo, out = sys.argv[1:3]
U = html.unescape

def slug(name):
    return re.sub(r'[^a-z0-9]+', '-', name.lower().replace("'", '')).strip('-')

boards = {}
for l in open(os.path.join(repo, 'tools', 'data', 'boards.tsv'), encoding='utf-8'):
    if not l.strip() or l.startswith('#'): continue
    f = l.rstrip('\n').split('\t')
    boards[slug(f[1])] = (f[0], f[1])

files = defaultdict(dict)
for fn in os.listdir(os.path.join(repo, 'thread')):
    m = re.fullmatch(r'([lp]?\d+)(?:-(\d+))?\.html', fn)
    if m: files[m.group(1)][int(m.group(2) or 1)] = fn

MONTHS = 'January February March April May June July August September October November December'.split()
def when(longdate, hm):
    m = re.fullmatch(r'(\w+) (\d+)(?:st|nd|rd|th), (\d{4})', longdate.strip())
    return f'{m.group(3)}-{MONTHS.index(m.group(1)) + 1:02d}-{int(m.group(2)):02d} {hm}'

link_t = re.compile(r'(href|src)="([lp]?\d+)(?:-(\d+))?\.html(#post(\d+))?"')
def unresolve(h):
    h = h.replace('="../images/', '="@img/')
    def f(m):
        return f'{m.group(1)}="@p:{m.group(5)}"' if m.group(5) else f'{m.group(1)}="@t:{m.group(2)}"'
    return link_t.sub(f, h)

post_rx = re.compile(r'<tr class="post"(?: id="post(\d+)")?><td class="alt\d author">(.*?)</td><td class="alt\d body">(.*?)</td></tr>\n'
                     r'<tr class="postfoot" data-pagefind-ignore><td class="alt\d small date"><img src="../images/posticon.gif" alt=""> (.*?) <span class="time">(\d\d:\d\d)</span>', re.S)
gap_rx = re.compile(r'<tr><td colspan="2" class="gap">(.*?)</td></tr>\n')

order = re.search(r'const keys = "([^"]*)"', open(os.path.join(repo, 'random.html'), encoding='utf-8').read()).group(1).split()
assert set(order) == set(files), 'random.html and thread/ list different threads'

n_threads = n_posts = 0
with gzip.open(out, 'wt', encoding='utf-8', newline='\n') as o:
    for key in order:
        pages = files[key]
        rec = None; posts = []; later = gap_after = unsaved = 0; no_start = False
        for pn in sorted(pages):
            s = open(os.path.join(repo, 'thread', pages[pn]), encoding='utf-8').read()
            if rec is None:
                nav = re.search(r'<div class="navbar">.*?&gt; (.*?) &gt; <a href="../forum/([^"]+?)(?:-\d+)?\.html">.*?</a> &gt; (.*?)</b>(?: <span class="small badge">(.*?)</span>)?</div>', s)
                cat, board = boards[nav.group(2)]
                assert U(nav.group(1)) == cat, (key, nav.group(1), cat)
                foot = re.findall(r'<table class="threadnav"><tr><td>.*?</td><td class="right small">(.*?)</td></tr></table>', s)[-1]
                sv = re.match(r'<a href="([^"]*)">The saved copy</a> \((.*)\)$', foot)
                srcname = sv.group(2) if sv else foot
                src = ('archive' if srcname.startswith("Funcom's") else 'live' if srcname.startswith('saved by')
                       else 'prebeta' if srcname.startswith('the 2000 pre-beta') else 'launch')
                rec = {'key': key, 'src': src, 'cat': cat, 'board': board, 'title': U(nav.group(3))}
                if sv: rec['saved'] = U(sv.group(1))
            # walk the rows in order: gaps belong to the post after them; gaps after the last post are gapAfter/later
            body = s[s.index('<table class="tborder posts"'):]
            pending_gap = 0
            pos = 0
            while True:
                mp = post_rx.search(body, pos); mg = gap_rx.search(body, pos)
                if mg and (not mp or mg.start() < mp.start()):
                    t = mg.group(1)
                    if m := re.match(r'A page of this thread', t): pending_gap = 1
                    elif m := re.match(r'(\d+) pages of this thread', t): pending_gap = int(m.group(1))
                    elif m := re.match(r'The last (\d+) pages', t): gap_after = int(m.group(1))
                    elif t.startswith('The last page'): gap_after = 1
                    elif m := re.search(r'its ([\d,]+) later', t): later = int(m.group(1).replace(',', ''))
                    elif t.startswith('The first message of this thread'): no_start = True
                    elif m := re.match(r'(One|\d+) more messages? in this thread', t): unsaved = 1 if m.group(1) == 'One' else int(m.group(1))
                    else: raise ValueError((key, t))
                    pos = mg.end(); continue
                if not mp: break
                pid, auth, cell, date, hm = mp.groups()
                p = {}
                if pending_gap: p['gap'] = pending_gap; pending_gap = 0
                ma = re.match(r'<(?:b|h3) class="name"[^>]*><a href="../member/([^"]+)\.html">(.*?)</a></(?:b|h3)>', auth)
                p['a'] = U(ma.group(2))
                if src not in ('launch', 'prebeta') and ma.group(1).isdigit(): p['uid'] = ma.group(1)
                if mu := re.search(r'<span class="small usertitle"[^>]*>(.*?)</span>', auth): p['ut'] = U(mu.group(1))
                if mv := re.search(r'<img class="avatar" src="../images/avatars/([^"]+)"', auth): p['av'] = mv.group(1)
                if mr := re.search(r'Registered: (\w{3} \d{4})', auth): p['reg'] = mr.group(1)
                p['d'] = when(date, hm)
                if pid: p['pid'] = int(pid)
                if me := re.search(r'<p class="small edited"><i>Last edited by (.*) on (.*?) at (\d\d:\d\d)</i></p>$', cell, re.S):
                    p['edit'] = U(me.group(1)) + '|' + when(me.group(2), me.group(3))
                    cell = cell[:me.start()]
                if mt := re.match(r'<div class="small posttitle">(?:<img src="../images/icons/icon(\d+).gif" alt=""> ?)?(?:<b>(.*?)</b>)?</div>', cell, re.S):
                    if mt.group(1): p['ic'] = int(mt.group(1))
                    if mt.group(2): p['t'] = U(mt.group(2))
                    cell = cell[mt.end():]
                assert cell.startswith('<div class="message">') and cell.endswith('</div>'), key
                cut = cell.rfind('</div><div class="sig">__________________<br>')
                if cut >= 0:
                    msg = cell[len('<div class="message">'):cut]
                    p['sig'] = unresolve(cell[cut + len('</div><div class="sig">__________________<br>'):-len('</div>')])
                else:
                    msg = cell[len('<div class="message">'):-len('</div>')]
                if msg == '<i class="small">(This post is empty in the saved copy.)</i>': msg = ''
                p['h'] = unresolve(msg)
                posts.append(p)
                pos = mp.end()
        rec['later'] = later; rec['gapAfter'] = gap_after
        if rec['src'] == 'prebeta': rec['unsaved'] = unsaved; rec['noStart'] = no_start
        rec['posts'] = posts
        o.write(json.dumps(rec, ensure_ascii=False) + '\n')
        n_threads += 1; n_posts += len(posts)
print(n_threads, 'threads,', n_posts, 'posts')
