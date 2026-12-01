// Read-only viewer. Polls the local server for the latest PawnObserver snapshot.

const JOB_PT = {
  HaulToCell: 'Transportando item',
  HaulToContainer: 'Levando ao depósito',
  FinishFrame: 'Concluindo construção',
  Construct: 'Construindo',
  Deconstruct: 'Desmontando',
  TendPatient: 'Cuidando de paciente',
  LayDown: 'Deitado',
  DoBill: 'Trabalhando na mesa',
  HarvestDesignated: 'Colhendo',
  CutPlant: 'Cortando planta',
  Mine: 'Minerando',
  SocialRelax: 'Socializando',
  Play_Chess: 'Jogando xadrez',
  Play_Horseshoes: 'Jogando ferraduras',
  Hunt: 'Caçando',
  Sow: 'Plantando',
  GotoWander: 'Vagando',
  Insult: 'Insultando',
  AttackMelee: 'Atacando',
  Wait: 'Esperando',
  Clean: 'Limpando',
};

const NEED_PT = { food: 'Alimentação', rest: 'Descanso', mood: 'Humor' };
const CAP_PT = {
  consciousness: 'Consciência',
  moving: 'Movimento',
  manipulation: 'Manipulação',
  sight: 'Visão',
  breathing: 'Respiração',
  bloodPumping: 'Circulação',
};

const panel = document.getElementById('panel');
const statusEl = document.getElementById('connection-status');
let state = null;
let selectedId = null;
// ---- polling -------------------------------------------------------------

async function poll() {
  try {
    const response = await fetch('/api/state', { cache: 'no-store' });
    if (response.status === 404) {
      setStatus('Aguardando o primeiro snapshot do jogo...', '');
      return;
    }
    if (!response.ok) throw new Error('HTTP ' + response.status);
    state = await response.json();
    setStatus('Atualizado às ' + new Date().toLocaleTimeString('pt-BR'), 'ok');
    document.getElementById('colony-name').textContent = state.world.name || 'Colônia';
    renderPanel();
  } catch (error) {
    setStatus('Servidor não conectado', 'error');
  }
}

function setStatus(text, kind) {
  statusEl.textContent = text;
  statusEl.className = 'status' + (kind ? ' ' + kind : '');
}

setInterval(poll, 1000);
poll();

// ---- side panel ----------------------------------------------------------

function esc(text) {
  return String(text ?? '').replace(/[&<>"']/g, (c) => ({
    '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;',
  }[c]));
}

function pct(value) {
  return value == null ? '—' : Math.round(value * 100) + '%';
}

function bar(label, value, warnBelow = 0.4) {
  if (value == null) return `<div class="row"><span>${esc(label)}</span><span>—</span></div>`;
  const cls = value < 0.2 ? 'bad' : value < warnBelow ? 'warn' : '';
  return `
    <div class="row"><span>${esc(label)}</span><span>${pct(value)}</span></div>
    <div class="bar ${cls}"><span style="width:${Math.max(0, Math.min(100, value * 100))}%"></span></div>`;
}

function chips(items) {
  if (!items || items.length === 0) return '<span class="muted">Nenhum</span>';
  return '<div class="chips">' + items.map((i) => `<span class="chip">${esc(i)}</span>`).join('') + '</div>';
}

function describeJob(pawn) {
  const job = pawn.activity && pawn.activity.job;
  if (!job) return 'Sem atividade';
  return JOB_PT[job] || job;
}

function renderPanel() {
  if (!state || !selectedId) {
    panel.innerHTML = '<p class="muted">Escolha um colono para ver os detalhes.</p>';
    return;
  }
  const pawn = state.pawns.find((p) => p.id === selectedId);
  if (!pawn) {
    selectedId = null;
    panel.innerHTML = '<p class="muted">Este colono não está mais na colônia.</p>';
    return;
  }

  const h = pawn.health || {};
  // Everything from the snapshot goes through esc() before becoming HTML, numbers included.
  const cell = (c) => `(${esc(c.x)}, ${esc(c.z)})`;
  const pos = pawn.position ? cell(pawn.position) : '—';
  const act = pawn.activity || {};
  const mov = pawn.movement || {};
  const caps = (h.capacities) || {};
  const needs = pawn.needs || {};

  const target = act.target
    ? `${esc(act.target.def || 'ponto')} em ${act.target.cell ? cell(act.target.cell) : '—'}`
    : 'Nenhum';
  const walking = mov.moving && mov.destination
    ? `Andando para ${cell(mov.destination)}`
    : 'Parado';

  // These lists are plain text: chips() escapes each item.
  const hediffs = (h.hediffs || []).map((d) =>
    `${d.def}${d.part ? ' · ' + d.part : ''} (${Number(d.severity).toFixed(1)})`);

  const weapons = pawn.equipment || [];
  const apparel = pawn.apparel || [];
  const inventory = (pawn.inventory || []).map((i) => `${i.def} ×${i.count}`);
  const carrying = pawn.carrying ? `${esc(pawn.carrying.def)} ×${esc(pawn.carrying.count)}` : 'Nada';

  const capRows = Object.keys(CAP_PT)
    .map((k) => bar(CAP_PT[k], caps[k], 0.5))
    .join('');

  panel.innerHTML = `
    <h2>${esc(pawn.name)}</h2>
    <p class="muted small">${esc(pawn.id)}</p>

    <div class="section">
      <h3>Atividade</h3>
      <div class="row"><span>Trabalho</span><span>${esc(describeJob(pawn))}</span></div>
      <div class="row"><span>Alvo</span><span>${target}</span></div>
      <div class="row"><span>Movimento</span><span>${walking}</span></div>
      <div class="row"><span>Posição</span><span>${pos}</span></div>
    </div>

    <div class="section">
      <h3>Saúde</h3>
      <div class="row"><span>Estado</span><span>${h.downed ? 'Caído' : h.alive === false ? 'Morto' : 'Consciente'}</span></div>
      ${bar('Dor', h.pain, 0.2)}
      ${capRows}
      <div class="section" style="border:0;padding-top:4px">
        <h3>Ferimentos e doenças</h3>
        ${chips(hediffs)}
      </div>
    </div>

    <div class="section">
      <h3>Necessidades</h3>
      ${bar(NEED_PT.food, needs.food)}
      ${bar(NEED_PT.rest, needs.rest)}
      ${bar(NEED_PT.mood, needs.mood)}
    </div>

    <div class="section">
      <h3>Equipamento</h3>
      <p class="muted small">Armas</p>
      ${chips(weapons)}
      <p class="muted small" style="margin-top:8px">Vestimentas</p>
      ${chips(apparel)}
    </div>

    <div class="section">
      <h3>Inventário</h3>
      ${chips(inventory)}
      <div class="row" style="margin-top:8px"><span>Carregando</span><span>${carrying}</span></div>
    </div>
  `;
}
