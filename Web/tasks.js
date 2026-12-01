// Tasks the selected colonist can be told to do. The page only sends the wish; the game decides.
// Shares selectedId, state and esc() with app.js.

const taskCurrent = document.getElementById('task-current');
const taskMessage = document.getElementById('task-message');
const taskList = document.getElementById('task-list');
const taskExtra = document.getElementById('task-extra');
const taskTabs = document.getElementById('task-tabs');

const PASSION_PT = { Minor: '🔥 gosta', Major: '🔥🔥 adora' };

// The three groups, as the mod classifies the tasks.
const CATEGORIES = [
  { id: 'self', name: 'Colono', hint: 'Comer, dormir, descansar e se divertir.' },
  { id: 'work', name: 'Trabalho', hint: 'Produzir recursos: plantar, colher, fabricar, cozinhar.' },
  { id: 'colony', name: 'Colônia', hint: 'Mudar e cuidar da base: construir, demolir, transportar, limpar.' },
];

let taskKey = ''; // redraw only when something changed, so buttons do not vanish under the mouse
let taskOwner = null;
let taskData = null;
let category = 'self'; // the tab the viewer is looking at; kept when changing colonists
let pendingOrder = null; // { id, pawn, sentAt }

function clearTasks(text) {
  taskKey = '';
  taskData = null;
  taskCurrent.textContent = text;
  taskTabs.replaceChildren();
  taskList.replaceChildren();
  taskExtra.textContent = '';
}

function say(text, kind) {
  taskMessage.textContent = text;
  taskMessage.className = 'status' + (kind ? ' ' + kind : '');
}

async function loadTasks() {
  const pawn = selectedId;
  if (pawn !== taskOwner) {
    taskOwner = pawn;
    pendingOrder = null;
    say('', '');
    clearTasks(pawn ? 'Carregando tarefas...' : 'Escolha um colono para ver as tarefas.');
  }
  if (!pawn || document.hidden) return;
  try {
    const response = await fetch('/api/tasks?id=' + encodeURIComponent(pawn), { cache: 'no-store' });
    if (!response.ok || pawn !== selectedId) return;
    drawTasks(await response.json());
  } catch (error) {
    // Half written or server restarting; the next request replaces it.
  }
}

function drawTasks(data) {
  taskData = data;
  const key = JSON.stringify([category, data.id, data.blocked, data.current, data.tasks, data.incapable, data.switchedOff]);
  if (key === taskKey) return;
  taskKey = key;

  taskCurrent.textContent = 'Agora: ' + (data.current || 'sem atividade');
  drawTabs(data);

  const tasks = data.tasks.filter((t) => t.category === category);
  if (data.blocked) {
    taskList.replaceChildren(note(`Não recebe tarefas agora: ${data.blocked}.`));
  } else if (tasks.length === 0) {
    taskList.replaceChildren(note('Nenhuma tarefa deste tipo no momento.'));
  } else {
    // One heading per kind of task; work comes in the colonist's order of priority.
    const rows = [];
    let group = null;
    for (const task of tasks) {
      if (task.work !== group) {
        group = task.work;
        const heading = document.createElement('h3');
        heading.textContent = headingFor(task);
        rows.push(heading);
      }
      const button = document.createElement('button');
      button.type = 'button';
      button.className = 'task';
      button.textContent = task.label;
      if (task.distance != null) {
        const distance = document.createElement('span');
        distance.className = 'muted';
        distance.textContent = `${task.distance} m`;
        button.appendChild(distance);
      }
      button.addEventListener('click', () => sendOrder(data.id, task));
      rows.push(button);
    }
    taskList.replaceChildren(...rows);
  }

  // What the colonist cannot do matters only for the two kinds of work.
  const extra = [];
  if (category !== 'self') {
    if (data.incapable.length) extra.push('Não consegue: ' + data.incapable.join(', '));
    if (data.switchedOff.length) extra.push('Desligado nas prioridades: ' + data.switchedOff.join(', '));
  }
  taskExtra.textContent = extra.join(' · ');
}

function headingFor(task) {
  if (task.priority == null) {
    // A personal need: show how satisfied it is.
    return task.level == null ? task.work : `${task.work} · ${Math.round(task.level * 100)}%`;
  }
  const likes = PASSION_PT[task.passion] ? ` · ${PASSION_PT[task.passion]}` : '';
  const skill = task.skill == null ? '' : ` · nível ${task.skill}`;
  return `${task.work} · prioridade ${task.priority}${skill}${likes}`;
}

function drawTabs(data) {
  const hint = CATEGORIES.find((c) => c.id === category).hint;
  taskTabs.title = hint;
  taskTabs.replaceChildren(...CATEGORIES.map((group) => {
    const button = document.createElement('button');
    button.type = 'button';
    button.setAttribute('role', 'tab');
    button.setAttribute('aria-selected', group.id === category);
    button.className = group.id === category ? 'active' : '';
    button.title = group.hint;
    button.textContent = `${group.name} (${data.tasks.filter((t) => t.category === group.id).length})`;
    button.addEventListener('click', () => {
      category = group.id;
      if (taskData) drawTasks(taskData);
    });
    return button;
  }));
}

function note(text) {
  const p = document.createElement('p');
  p.className = 'muted';
  p.textContent = text;
  return p;
}

async function sendOrder(pawn, task) {
  say(`Enviando: ${task.label}...`, '');
  try {
    const query = `?id=${encodeURIComponent(pawn)}&task=${encodeURIComponent(task.key)}`;
    const response = await fetch('/api/order' + query, { method: 'POST' });
    if (response.status === 429) return say('Espere um segundo entre uma ordem e outra.', 'error');
    if (!response.ok) return say('Não foi possível enviar a ordem.', 'error');
    const { order } = await response.json();
    pendingOrder = { id: order, pawn, sentAt: Date.now() };
  } catch (error) {
    say('Servidor não conectado.', 'error');
  }
}

// Wait for the game's answer.
async function checkOrder() {
  if (!pendingOrder) return;
  const waiting = pendingOrder;
  if (Date.now() - waiting.sentAt > 8000) {
    pendingOrder = null;
    return say('O jogo não respondeu. Ele está aberto na partida?', 'error');
  }
  try {
    const response = await fetch('/api/order/result?id=' + encodeURIComponent(waiting.pawn), { cache: 'no-store' });
    if (!response.ok) return;
    const result = await response.json();
    if (pendingOrder !== waiting || result.order !== waiting.id) return;
    pendingOrder = null;
    say((result.ok ? 'Aceito: ' : 'Recusado: ') + result.message, result.ok ? 'ok' : 'error');
    loadTasks();
  } catch (error) {
    // Try again shortly.
  }
}

setInterval(loadTasks, 1000);
setInterval(checkOrder, 300);
loadTasks();
