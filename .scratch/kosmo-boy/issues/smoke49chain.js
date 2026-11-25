// Полная цепочка сюжетных шагов вкладки «Ручки Δv» + драги: проверка серой линии
// предпросмотра после КАЖДОГО шага (мин расстояние до узла на экране).
const fs = require('fs');
const path = require('path');

const html = fs.readFileSync(path.join(__dirname, '49-maneuver-node-prototype.html'), 'utf8');
const script = html.slice(html.indexOf('<script>') + 8, html.indexOf('</script>'));

const commands = [];
function makeCtx() {
  return new Proxy({}, {
    get(t, k) { return (...args) => { commands.push({ op: k, args }); }; },
    set(t, k, v) { commands.push({ op: 'set:' + String(k), args: [v] }); return true; },
  });
}
function makeEl(id) {
  return {
    id, style: {}, textContent: '', innerHTML: '', value: '0', disabled: false,
    className: '', dataset: {}, children: [],
    onclick: null, oninput: null,
    appendChild(c) { this.children.push(c); }, after() {},
    querySelector() { return makeEl('q'); }, querySelectorAll() { return []; },
    classList: { toggle() {}, add() {}, remove() {}, contains() { return false; } },
    addEventListener() {},
  };
}
const els = {};
const canvasHandlers = {};
const canvas = makeEl('map');
canvas.addEventListener = (type, fn) => { (canvasHandlers[type] = canvasHandlers[type] || []).push(fn); };
canvas.getBoundingClientRect = () => ({ left: 0, top: 0 });
canvas.clientWidth = 900; canvas.clientHeight = 600;
const ctx = makeCtx();
canvas.getContext = () => ctx;
globalThis.document = {
  activeElement: null,
  getElementById(id) { return els[id] || (els[id] = id === 'map' ? canvas : makeEl(id)); },
  querySelectorAll() { return []; },
  createElement(t) { return makeEl(t); },
};
const windowHandlers = {};
globalThis.window = { devicePixelRatio: 1, addEventListener(t, f) { (windowHandlers[t] = windowHandlers[t] || []).push(f); } };
const rafQueue = [];
globalThis.requestAnimationFrame = (cb) => rafQueue.push(cb);
globalThis.setInterval = () => 0;
globalThis.clearInterval = () => {};

eval(script);

let ts = 0;
function frames(n) { for (let i = 0; i < n; i++) { ts += 16; rafQueue.shift()(ts); } }
function mouse(type, x, y, extra) {
  const ev = Object.assign({ clientX: x, clientY: y, shiftKey: false, preventDefault() {} }, extra);
  const pool = type === 'mouseup' ? windowHandlers[type] : canvasHandlers[type];
  for (const fn of (pool || [])) fn(ev);
}
const get = (id) => globalThis.document.getElementById(id);

// Собираем полилинии последнего кадра
function polylines() {
  commands.length = 0;
  frames(1);
  const out = [];
  let cur = null;
  for (const c of commands) {
    if (c.op === 'beginPath') cur = { pts: [], dash: null, color: null };
    else if ((c.op === 'moveTo' || c.op === 'lineTo') && cur) cur.pts.push(c.args);
    else if (c.op === 'setLineDash' && cur) cur.dash = JSON.stringify(c.args[0]);
    else if (c.op === 'set:strokeStyle' && cur) cur.color = c.args[0];
    else if (c.op === 'stroke' && cur && cur.pts.length > 10) { out.push(cur); cur = null; }
  }
  return out;
}
function report(label) {
  const pls = polylines();
  // узел: маркер рисуется arc — найдём его экранное положение из панели? Возьмём из ручек нельзя.
  // Маркер узла — второй beginPath с arc(p.x,p.y,6). Ищем arc с радиусом 6.
  commands.length = 0;
  frames(1);
  let nodeP = null;
  for (let i = 0; i < commands.length; i++) {
    if (commands[i].op === 'arc' && commands[i].args[2] === 6) { nodeP = [commands[i].args[0], commands[i].args[1]]; break; }
  }
  const lines = pls.filter((p) => p.pts.length > 100); // только орбиты
  const out = [label + ':'];
  for (const l of lines) {
    let best = Infinity;
    if (nodeP) for (const p of l.pts) best = Math.min(best, Math.hypot(p[0] - nodeP[0], p[1] - nodeP[1]));
    const xs = l.pts.map((p) => p[0]), ys = l.pts.map((p) => p[1]);
    out.push('  ' + (l.color || '?') + ' dash=' + l.dash + ' точек=' + l.pts.length +
      ' x:[' + Math.min(...xs).toFixed(0) + '..' + Math.max(...xs).toFixed(0) + '] y:[' + Math.min(...ys).toFixed(0) + '..' + Math.max(...ys).toFixed(0) + ']' +
      (nodeP ? ' до узла ' + best.toFixed(1) + ' px' : ' (узел не найден)'));
  }
  if (!lines.length) out.push('  (нет орбитальных линий)');
  console.log(out.join('\n'));
}

frames(2);
// Узел в левой точке орбиты
mouse('mousedown', 234, 300);
mouse('mouseup', 234, 300);
frames(1);
console.log('узел поставлен: ' + get('log').innerHTML.includes('Узел поставлен'));
report('после постановки (dv=0)');

// Шаг 2: +100 по движению (кнопка +)
get('nd-aplus').onclick = get('nd-aplus').onclick; // существует?
// Шаги пресетами, как сюжет:
get('nd-aplus').onclick();
report('после +10 (кнопка)');

get('nd-circ').onclick();
report('после пресета «круговая»');

get('nd-esc').onclick();
report('после пресета «уход» (гипербола)');

get('nd-zero').onclick();
report('после «сброс» (dv=0)');

// Драг ручки до 447: синяя ручка под узлом... узел после сброса где? arc радиуса 6 найдётся в report.
// Повторим драг: найдём узел из последнего кадра.
commands.length = 0;
frames(1);
let nodeP = null;
for (let i = 0; i < commands.length; i++) {
  if (commands[i].op === 'arc' && commands[i].args[2] === 6) { nodeP = [commands[i].args[0], commands[i].args[1]]; break; }
}
console.log('узел на экране: ' + nodeP);
// ручка along+ на 30 px ниже узла (экранная y инвертирована: u=(0,-1) → экран вниз)
mouse('mousedown', nodeP[0], nodeP[1] + 30);
mouse('mousemove', nodeP[0], nodeP[1] + 30 + 90);
mouse('mouseup', nodeP[0], nodeP[1] + 30 + 90);
frames(1);
console.log('Δv: ' + get('nd-along').textContent + ' / ' + get('nd-total').textContent);
report('после драга до ~450 м/с');

// Ещё: двигаем узел кнопками времени и смотрим
get('nd-tplus').onclick();
report('после «+» времени узла');

// Зум колесом и повторный кадр
mouse('wheel', 450, 300, { deltaY: -120 });
mouse('wheel', 450, 300, { deltaY: -120 });
report('после зума ×1.18²');

// Регресс удвоения аномалии: каждый маркер апо/перицентра (arc радиуса 3) обязан лежать
// на одной из нарисованных орбитальных линий (в пределах 2 px).
{
  commands.length = 0;
  frames(1);
  const arcs = [];
  for (let i = 0; i < commands.length; i++) {
    if (commands[i].op === 'arc' && Math.abs(commands[i].args[2] - 3) < 0.01) {
      arcs.push([commands[i].args[0], commands[i].args[1]]);
    }
  }
  const lines = polylines().filter((p) => p.pts.length > 100);
  let bad = 0;
  for (const m of arcs) {
    let best = Infinity;
    for (const l of lines) for (const p of l.pts) {
      best = Math.min(best, Math.hypot(p[0] - m[0], p[1] - m[1]));
    }
    if (best > 2) { bad++; console.log('FAIL маркер (' + m[0].toFixed(0) + ',' + m[1].toFixed(0) + ') отстоит от линий на ' + best.toFixed(1) + ' px'); }
  }
  console.log((bad === 0 ? 'ok   ' : 'FAIL ') + 'все маркеры апо/перицентров лежат на линиях (' + arcs.length + ' шт.)');
  if (bad > 0) process.exit(1);
}
