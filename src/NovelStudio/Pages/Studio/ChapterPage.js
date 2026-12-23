// The chapter page with script: a press on a piece plays the audio play from there, and the piece being heard is marked. Without script the rows lead to the file at that time.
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
