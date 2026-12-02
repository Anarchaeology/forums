// A thread opened from a search ("...?mark=nano&mark=nanny#p123"): what the search matched is marked. Each mark is the
// words that stand together, as the search found them (search.html writes them). Text only: nothing is run or added.
(() => {
  const bare = w => w.toLowerCase().replace(/['’‘`´ʼ]/g, '').replace(/^[^\p{L}\p{N}]+|[^\p{L}\p{N}]+$/gu, '');
  const marks = new URLSearchParams(location.search).getAll('mark').slice(0, 40)
    .map(m => m.split(/\s+/).map(bare).filter(Boolean)).filter(m => m.length);
  if (!marks.length) return;
  const found = [];
  for (const el of document.querySelectorAll('.message, .sig, .edited, .posttitle, .tf-ptitle, .bigusername, .name')) {
    const walk = document.createTreeWalker(el, NodeFilter.SHOW_TEXT);
    while (walk.nextNode()) {
      const n = walk.currentNode, words = [...n.nodeValue.matchAll(/\S+/g)].map(m => [m.index, m[0], bare(m[0])]);
      const at = [];
      for (let i = 0; i < words.length; i++) {
        const m = marks.find(m => m.every((w, k) => words[i + k] && words[i + k][2] === w));
        if (!m) continue;
        const first = words[i], last = words[i + m.length - 1];
        at.push([first[0] + first[1].search(/[\p{L}\p{N}]/u), last[0] + last[1].replace(/[^\p{L}\p{N}]+$/u, '').length]);
        i += m.length - 1;
      }
      if (at.length) found.push([n, at]);
    }
  }
  for (const [n, at] of found) {
    const t = n.nodeValue, frag = document.createDocumentFragment();
    let end = 0;
    for (const [a, b] of at) {
      const mk = document.createElement('mark'); mk.textContent = t.slice(a, b);
      frag.append(t.slice(end, a), mk); end = b;
    }
    frag.append(t.slice(end)); n.replaceWith(frag);
  }
})();
