// A thread opened from a search ("...?mark=nano&mark=nanny#p123"): what the search matched is marked. Each mark is the
// words that stand together, as the search found them (search.html writes them). Text only: nothing is run or added.
(() => {
  const bare = w => w.toLowerCase().replace(/['’‘`´ʼ]/g, '').replace(/^[^\p{L}\p{N}]+|[^\p{L}\p{N}]+$/gu, '');
  const marks = new URLSearchParams(location.search).getAll('mark').slice(0, 40)
    .map(m => m.split(/\s+/).map(bare).filter(Boolean)).filter(m => m.length);
  if (!marks.length) return;
  const at = new Map();      // a text node -> the [start, end] pieces to mark in it
  const PARTS = '.message, .sig, .edited, .posttitle, .tf-ptitle, .bigusername, .name';
  for (const el of document.querySelectorAll(PARTS)) {
    if (el.parentElement && el.parentElement.closest(PARTS)) continue;      // a quote's box inside a post: walked with it
    // the words of the whole post, so a phrase is found across a line break, a link, bold text or a smilie
    const walk = document.createTreeWalker(el, NodeFilter.SHOW_TEXT), words = [];
    while (walk.nextNode()) for (const m of walk.currentNode.nodeValue.matchAll(/\S+/g)) {
      const b = bare(m[0]);
      if (b) words.push({ n: walk.currentNode, b, s: m.index + m[0].search(/[\p{L}\p{N}]/u), e: m.index + m[0].replace(/[^\p{L}\p{N}]+$/u, '').length });
    }
    for (let i = 0; i < words.length; i++) {
      const m = marks.find(m => m.every((w, k) => words[i + k] && words[i + k].b === w));
      if (!m) continue;
      let last = null;
      for (const w of words.slice(i, i + m.length)) {
        if (last && last.n === w.n) { last.p[1] = w.e; continue; }      // the same piece of text: one mark over both
        last = { n: w.n, p: [w.s, w.e] };
        if (!at.has(w.n)) at.set(w.n, []);
        at.get(w.n).push(last.p);
      }
      i += m.length - 1;
    }
  }
  for (const [n, ps] of at) {
    const t = n.nodeValue, frag = document.createDocumentFragment();
    let end = 0;
    for (const [a, b] of ps) {
      const mk = document.createElement('mark'); mk.textContent = t.slice(a, b);
      frag.append(t.slice(end, a), mk); end = b;
    }
    frag.append(t.slice(end)); n.replaceWith(frag);
  }
})();
