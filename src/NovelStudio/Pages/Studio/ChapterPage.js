// The chapter page with script. While a dialog is open (a figure being changed) the live region does not ask again: a chapter that ends then would read the page again and lose the edit.
customElements.whenDefined('b-region').then(() => {
  for (const region of document.querySelectorAll('b-region')) {
    const ask = region.refresh.bind(region);
    let waiting = false;
    region.refresh = () => {
      const open = document.querySelector('dialog[open]');
      if (!open) return ask();
      if (waiting) return undefined;
      waiting = true;
      open.addEventListener('close', () => { waiting = false; region.refresh(); }, { once: true });
      return undefined;
    };
  }
});

// Stopgap for base (CODE-07): the job panel writes a <noscript> refresh of the page for a browser without script. In the answer the live region asks for, it is parsed as a real element, and putting the new
// panel in reloaded the whole page at every refresh (what was opened closed again). So a refresh meta never comes in by script. Goes when base's JobPanel or LiveRegion does this itself.
const importNode = document.importNode.bind(document);
document.importNode = (node, deep) => {
  const copy = importNode(node, deep);
  copy.querySelectorAll?.('meta[http-equiv="refresh"]').forEach((meta) => meta.remove());
  return copy;
};

// And: a press on a piece plays the audio play from there, and the piece being heard is marked. Without script the rows lead to the file at that time.
const player = document.querySelector('audio.media-audio');
const rows = () => [...document.querySelectorAll('a.row[href*="/play#t="]')];
const start = (row) => Number(row.getAttribute('href').split('#t=')[1]);

if (player) {
  document.addEventListener('click', (event) => {
    const row = event.target.closest?.('a.row[href*="/play#t="]');
    if (!row || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey) return;
    event.preventDefault();
    player.currentTime = start(row);
    player.play().catch(() => {});
  });
  player.addEventListener('timeupdate', () => {
    let now = null;
    for (const row of rows()) if (start(row) <= player.currentTime + 0.05) now = row;
    for (const row of rows()) {
      if (row === now) row.setAttribute('aria-current', 'true');
      else row.removeAttribute('aria-current');
    }
  });
}

// "Show the whole text" opens it in place: the part waits in the card's template, so it is asked only now. What this adds stays when the live region asks again (it writes only what the server changed).
document.addEventListener('click', (event) => {
  const link = event.target.closest?.('#translated-text [data-preview] a');
  if (!link || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey) return;
  const card = link.closest('#translated-text');
  const part = card.querySelector('template');
  if (!part) return;
  event.preventDefault();
  card.querySelector('[data-preview]').hidden = true;
  card.append(document.importNode(part.content, true));
});
