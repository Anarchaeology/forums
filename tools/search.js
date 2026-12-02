// The search page: Pagefind's own interface, and three things of ours. The address holds the search, so Back brings it
// back and it can be shared; curly quotation marks and apostrophes work like straight ones (Pagefind takes only
// straight ones in an exact phrase); and a result opens at its post with the matches marked (mark.js, on the thread pages).
(async () => {
  const box = document.getElementById('search'), cfg = box.dataset;
  const straight = s => s.replace(/[“”„]/g, '"').replace(/[‘’]/g, "'");
  const typed = () => straight((box.querySelector('input') || {}).value || '').trim();
  const bare = w => w.toLowerCase().replace(/&[lg]t;/g, '').replace(/['’‘`´ʼ]/g, '').replace(/^[^\p{L}\p{N}]+|[^\p{L}\p{N}]+$/gu, '');
  // a result's addresses, with what it matched: single words, or for a "quoted search" the words that stand together
  function open(r) {
    if (r.url.includes('mark=')) return r;
    const words = (r.raw_content || r.content || '').split(/\s+/), hits = new Set(r.locations || []);
    const t = typed(), n = /^".+"$/.test(t) ? t.slice(1, -1).trim().split(/\s+/).length : 1, marks = new Set();
    for (const i of [...hits].sort((a, b) => a - b)) {
      const run = [...Array(n).keys()].map(k => i + k);
      if (!run.every(k => hits.has(k))) continue;
      const m = run.map(k => bare(words[k] || '')).filter(Boolean).join(' ');
      if (m) marks.add(m);
      if (marks.size > 11) break;
    }
    const q = [...marks].map(m => 'mark=' + encodeURIComponent(m)).join('&');
    const to = u => { const [page, at] = u.split('#');
      return page + (q ? '?' + q : '') + (at ? '#' + at.replace(/^h(?=[0-9]+$)/, cfg.post) : ''); };   // the name's heading: its post
    const whole = r.url;
    r.url = to(r.url);
    for (const s of r.sub_results || []) s.url = s.url === whole ? r.url : to(s.url);
    return r;
  }
  try {
    if (!window.PagefindUI) throw 0;
    // the index is tried first, so a failed load says so instead of "Searching for ..." for ever
    const pf = await import(new URL('pagefind/pagefind.js', location.href)); await pf.init();
    const ui = new PagefindUI({ element: '#search', showSubResults: true, showImages: false, resetStyles: false, pageSize: 10,
      ...(cfg.base ? { baseUrl: new URL(cfg.base, location.href).pathname } : {}),
      processTerm: straight, processResult: open, translations: { placeholder: 'Search posts, titles and names' } });
    const q = new URLSearchParams(location.search).get('q');
    if (q) ui.triggerSearch(q);
    let timer;
    const sync = () => { clearTimeout(timer); const v = ((box.querySelector('input') || {}).value || '').trim();
      history.replaceState(history.state, '', location.pathname + (v ? '?q=' + encodeURIComponent(v) : '')); };
    for (const e of ['input', 'click']) box.addEventListener(e, () => { clearTimeout(timer); timer = setTimeout(sync, 300); });
    addEventListener('pagehide', sync);
  } catch (e) { box.innerHTML = '<p>Search could not load. Try reloading the page.</p>'; }
})();
