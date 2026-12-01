// Picture from the mod's own camera, which follows the selected colonist anywhere on the map.
// Shares selectedId, state and renderPanel() with app.js.

const ownCanvas = document.getElementById('own-camera');
const ownCtx = ownCanvas.getContext('2d');
const ownStatus = document.getElementById('own-status');

let ownPictures = 0; // new pictures received since the last status update
let ownBusy = false;
let ownLastAt = 0;
let ownPictureFor = null;
let ownLastFrame = null;
let ownStats = null; // timings that came with the latest picture
let ownWantedId = null;
let ownWantedSince = 0;

// One button per colonist. Rebuilt only when the list or the selection changes.
const roster = document.getElementById('roster');
let rosterKey = '';

function updateRoster() {
  const pawns = (state && state.pawns) || [];
  const key = pawns.map((p) => p.id + p.name).join('|') + '#' + selectedId;
  if (key === rosterKey) return;
  rosterKey = key;
  roster.replaceChildren(...pawns.map((pawn) => {
    const button = document.createElement('button');
    button.type = 'button';
    button.textContent = pawn.name;
    button.className = pawn.id === selectedId ? 'active' : '';
    button.addEventListener('click', () => {
      selectedId = pawn.id;
      updateRoster();
      renderPanel();
    });
    return button;
  }));
}

setInterval(updateRoster, 250);

function clearOwnPicture() {
  ownCtx.fillStyle = '#000';
  ownCtx.fillRect(0, 0, ownCanvas.width, ownCanvas.height);
  ownPictureFor = null;
  ownLastFrame = null;
  ownStats = null;
}

// Keeps telling the mod which colonist is being watched; it stops rendering without this.
function askForColonist() {
  if (!selectedId || document.hidden) return;
  fetch('/api/view/focus?id=' + encodeURIComponent(selectedId), { method: 'POST' }).catch(() => {});
}

setInterval(askForColonist, 500);

// Each viewer fetches only the picture of their own colonist.
setInterval(async () => {
  if (selectedId !== ownWantedId) {
    ownWantedId = selectedId;
    ownWantedSince = Date.now();
    ownLastAt = 0;
    clearOwnPicture();
    askForColonist();
  }
  if (!selectedId || ownBusy || document.hidden) return;
  ownBusy = true;
  try {
    const wanted = selectedId;
    const query = '?id=' + encodeURIComponent(wanted);
    const statusResponse = await fetch('/api/view/status' + query, { cache: 'no-store' });
    if (!statusResponse.ok) return;
    const status = await statusResponse.json();
    if (status.frame === ownLastFrame) return; // nothing new yet
    const response = await fetch('/api/view/image' + query, { cache: 'no-store' });
    if (!response.ok) return;
    const bitmap = await createImageBitmap(await response.blob());
    if (wanted === selectedId) {
      ownCtx.drawImage(bitmap, 0, 0, ownCanvas.width, ownCanvas.height);
      ownPictureFor = wanted;
      ownLastFrame = status.frame;
      ownStats = status;
      ownLastAt = Date.now();
      ownPictures++;
    }
    bitmap.close();
  } catch (error) {
    // A half written file or a restart; the next picture replaces it.
  } finally {
    ownBusy = false;
  }
}, 50);

// Once per second: show how the camera is doing.
setInterval(() => {
  const received = ownPictures;
  ownPictures = 0;
  if (!selectedId) {
    ownStatus.textContent = 'Escolha um colono para acompanhar.';
    return;
  }
  if (Date.now() - ownLastAt > 3000) {
    ownStatus.textContent = Date.now() - ownWantedSince < 3000
      ? 'Ligando a câmera...'
      : 'Sem imagem: o jogo está aberto na partida e com o mod atualizado?';
    return;
  }
  const s = ownStats;
  if (!s) return;
  ownStatus.textContent =
    `${received} imagens/s · ${s.watched} colono(s) assistido(s) · desenho ${s.renderMs} ms · jogo ${s.gameFps} FPS`;
}, 1000);

clearOwnPicture();
