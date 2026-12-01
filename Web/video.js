// Live video from OBS (through the local server), with an individual focus on one colonist.
// The whole game is streamed; each viewer crops it around the colonist they selected.
// Shares selectedId, draw() and renderPanel() with app.js.

const videoCanvas = document.getElementById('video');
const vctx = videoCanvas.getContext('2d');
const videoStatus = document.getElementById('video-status');
const zoomInput = document.getElementById('zoom');
const roster = document.getElementById('roster');
const overviewBtn = document.getElementById('overview');

let frame = null; // ImageBitmap of the latest video frame
let live = null; // camera and colonist positions that came with it
let shown = null; // how the last frame was placed on the canvas
let focus = null; // smoothed crop center, in frame pixels
let focusId = null;
let lastFrameAt = 0;
let received = 0;
let displayed = 0;
let rosterKey = '';

function connectVideo() {
  const socket = new WebSocket(`ws://${location.host}/ws/video`);
  let meta = null;

  socket.onmessage = async (event) => {
    if (typeof event.data === 'string') {
      meta = JSON.parse(event.data);
      return;
    }
    const order = ++received;
    const frameMeta = meta;
    const bitmap = await createImageBitmap(new Blob([event.data], { type: 'image/jpeg' }));
    if (order < displayed) {
      bitmap.close();
      return;
    }
    displayed = order;
    if (frame) frame.close();
    frame = bitmap;
    // Keep the previous positions if this read of the live file failed.
    live = (frameMeta && frameMeta.live) || live;
    lastFrameAt = Date.now();
    videoStatus.textContent = 'Ao vivo';
    videoStatus.className = 'status ok';
    updateRoster();
    renderVideo();
  };

  socket.onclose = () => setTimeout(connectVideo, 2000);
}

// Explain why there is no picture.
setInterval(async () => {
  if (Date.now() - lastFrameAt < 3000) return;
  let message = 'Sem vídeo: servidor não conectado';
  try {
    const status = await (await fetch('/api/video/status', { cache: 'no-store' })).json();
    message = status.error ? 'Sem vídeo: ' + status.error : 'Aguardando o OBS...';
  } catch (error) {
    // Keep the default message.
  }
  videoStatus.textContent = message;
  videoStatus.className = 'status error';
}, 2000);

// Map cell position -> pixel in the video frame, using the game camera.
function cellToFrame(x, z) {
  const cam = live.camera;
  return {
    u: ((x - (cam.x - cam.halfWidth)) / (2 * cam.halfWidth)) * frame.width,
    v: (1 - (z - (cam.z - cam.halfHeight)) / (2 * cam.halfHeight)) * frame.height,
  };
}

function isInFrame(point) {
  return point.u >= 0 && point.u <= frame.width && point.v >= 0 && point.v <= frame.height;
}

const clamp = (value, min, max) => Math.max(min, Math.min(max, value));

function renderVideo() {
  vctx.fillStyle = '#000';
  vctx.fillRect(0, 0, videoCanvas.width, videoCanvas.height);
  if (!frame) return;

  const hasCamera = live && live.camera && live.camera.halfWidth > 0;
  const selected = hasCamera ? live.pawns.find((p) => p.id === selectedId) : null;
  const target = selected ? cellToFrame(selected.x, selected.z) : null;
  let crop = { x: 0, y: 0, w: frame.width, h: frame.height };

  if (target && isInFrame(target)) {
    // The zoom value is how many map cells fit vertically in the focused view.
    let h = (Number(zoomInput.value) / (2 * live.camera.halfHeight)) * frame.height;
    h = Math.min(h, frame.height);
    let w = h * (videoCanvas.width / videoCanvas.height);
    if (w > frame.width) {
      h *= frame.width / w;
      w = frame.width;
    }
    const jumped = !focus || focusId !== selectedId || Math.hypot(target.u - focus.u, target.v - focus.v) > w / 2;
    focus = jumped
      ? { ...target }
      : { u: focus.u + (target.u - focus.u) * 0.3, v: focus.v + (target.v - focus.v) * 0.3 };
    focusId = selectedId;
    crop = {
      x: clamp(focus.u - w / 2, 0, frame.width - w),
      y: clamp(focus.v - h / 2, 0, frame.height - h),
      w,
      h,
    };
  } else {
    focus = null;
  }

  const scale = Math.min(videoCanvas.width / crop.w, videoCanvas.height / crop.h);
  const dx = (videoCanvas.width - crop.w * scale) / 2;
  const dy = (videoCanvas.height - crop.h * scale) / 2;
  shown = { crop, scale, dx, dy };

  vctx.imageSmoothingEnabled = true;
  vctx.drawImage(frame, crop.x, crop.y, crop.w, crop.h, dx, dy, crop.w * scale, crop.h * scale);

  if (selected && target && !isInFrame(target)) {
    banner(`${selected.name} está fora da câmera do jogo. Afaste o zoom ou mova a câmera.`);
  } else if (selected) {
    banner(`Acompanhando ${selected.name}`);
  }
}

function banner(text) {
  vctx.font = '16px system-ui, sans-serif';
  vctx.textAlign = 'left';
  const width = vctx.measureText(text).width + 24;
  vctx.fillStyle = 'rgba(0,0,0,0.7)';
  vctx.fillRect(10, 10, width, 32);
  vctx.fillStyle = '#f0f1f3';
  vctx.fillText(text, 22, 31);
}

function select(id) {
  selectedId = id;
  updateRoster();
  renderVideo();
  draw();
  renderPanel();
}

function updateRoster() {
  const pawns = (live && live.pawns) || [];
  const key = pawns.map((p) => p.id + p.name).join('|') + '#' + selectedId;
  if (key === rosterKey) return;
  rosterKey = key;
  roster.replaceChildren(...pawns.map((pawn) => {
    const button = document.createElement('button');
    button.type = 'button';
    button.textContent = pawn.name;
    button.className = pawn.id === selectedId ? 'active' : '';
    button.addEventListener('click', () => select(pawn.id));
    return button;
  }));
}

// Clicking a colonist in the video focuses on them.
videoCanvas.addEventListener('click', (event) => {
  if (!frame || !shown || !live || !live.camera) return;
  const rect = videoCanvas.getBoundingClientRect();
  const px = (event.clientX - rect.left) * (videoCanvas.width / rect.width);
  const py = (event.clientY - rect.top) * (videoCanvas.height / rect.height);
  const u = shown.crop.x + (px - shown.dx) / shown.scale;
  const v = shown.crop.y + (py - shown.dy) / shown.scale;

  // Accept clicks within about one and a half map cells of a colonist.
  let bestDistance = (1.5 / (2 * live.camera.halfHeight)) * frame.height;
  let best = null;
  for (const pawn of live.pawns) {
    const point = cellToFrame(pawn.x, pawn.z);
    const distance = Math.hypot(point.u - u, point.v - v);
    if (distance < bestDistance) {
      bestDistance = distance;
      best = pawn;
    }
  }
  if (best) select(best.id);
});

overviewBtn.addEventListener('click', () => select(null));
zoomInput.addEventListener('input', renderVideo);

connectVideo();
