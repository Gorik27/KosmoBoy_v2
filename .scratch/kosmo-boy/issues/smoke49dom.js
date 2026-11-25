// Одноразовый DOM-стенд оболочки прототипа тикета 49 (редакция 3 — после разбора).
// Прокатывает: постановку кликом → ручку Δv → «в план» кнопкой на КАРТЕ → до узла
// (автосброс к ×1, без остановок) → прожиг; затем витки, панель ✕ и удаление кликом мимо узла.
const fs = require('fs');
const path = require('path');

const html = fs.readFileSync(
  path.join(__dirname, '49-maneuver-node-prototype.html'), 'utf8');
const a = html.indexOf('<script>');
const b = html.indexOf('</script>');
if (a < 0 || b < 0) { console.error('SCRIPT НЕ НАЙДЕН'); process.exit(1); }
const script = html.slice(a + '<script>'.length, b);

// ---- Стабы DOM ----------------------------------------------------------------------
function makeEl(id) {
  const el = {
    id, style: {}, textContent: '', innerHTML: '', value: '0', disabled: false,
    className: '', dataset: {}, onclick: null, oninput: null, children: [],
    appendChild(c) { this.children.push(c); },
    after() {}, querySelector() { return makeEl('q'); }, querySelectorAll() { return []; },
    classList: { toggle() {}, add() {}, remove() {}, contains() { return false; } },
    addEventListener() {},
  };
  return el;
}
const els = {};
const canvasHandlers = {};
const canvas = makeEl('map');
canvas.addEventListener = (type, fn) => { (canvasHandlers[type] = canvasHandlers[type] || []).push(fn); };
canvas.getBoundingClientRect = () => ({ left: 0, top: 0 });
canvas.clientWidth = 900; canvas.clientHeight = 600; canvas.width = 0; canvas.height = 0;
const ctxStub = new Proxy({}, { get: (t, k) => (k in t ? t[k] : () => {}), set: () => true });
canvas.getContext = () => ctxStub;
globalThis.document = {
  activeElement: null,
  getElementById(id) { return els[id] || (els[id] = id === 'map' ? canvas : makeEl(id)); },
  querySelectorAll() { return []; },
  createElement(tag) { return makeEl(tag); },
};
const windowHandlers = {};
globalThis.window = {
  devicePixelRatio: 1,
  addEventListener(type, fn) { (windowHandlers[type] = windowHandlers[type] || []).push(fn); },
};
globalThis.requestAnimationFrame = (cb) => { rafQueue.push(cb); };
const rafQueue = [];
const realSetInterval = globalThis.setInterval;
globalThis.setInterval = () => 0;
globalThis.clearInterval = () => {};

eval(script);

let ts = 0;
function frames(n) {
  for (let i = 0; i < n; i++) {
    ts += 16;
    const cb = rafQueue.shift();
    if (!cb) throw new Error('нет кадра в очереди rAF');
    cb(ts);
  }
}
function mouse(type, x, y, extra) {
  const ev = Object.assign({ clientX: x, clientY: y, shiftKey: false, preventDefault() {} }, extra);
  const pool = type === 'mouseup' ? windowHandlers[type] : canvasHandlers[type];
  for (const fn of (pool || [])) fn(ev);
}
const get = (id) => globalThis.document.getElementById(id);

let failures = 0;
function expect(cond, label) {
  if (cond) console.log('ok   ' + label);
  else { failures++; console.log('FAIL ' + label); }
}

// 1. Инициализация.
frames(3);
expect(get('st-time').textContent.length > 0, 'инициализация: время отрисовано (' + get('st-time').textContent + ')');

// 2. Клик по линии (правая точка орбиты (666,300)) ставит узел.
// (журнал — только физика: постановка узла не пишется, проверяем панель)
mouse('mousedown', 666, 300);
mouse('mouseup', 666, 300);
frames(2);
expect(get('nd-empty').style.display === 'none', 'клик по линии: узел поставлен (панель открыта)');

// 3. Ручка по движению: синяя ручка над узлом (скорость вверх в правой точке), тянем на 30 px.
mouse('mousedown', 666, 270);
mouse('mousemove', 666, 240);
mouse('mouseup', 666, 240);
frames(2);
expect(get('nd-along').textContent.indexOf('150') >= 0, 'ручка по движению: Δv = 150 м/с (' + get('nd-along').textContent + ')');

// 4. Ручка «против движения» (красная, под узлом — скорость вверх): тяга наружу даёт −350.
mouse('mousedown', 666, 330);
mouse('mousemove', 666, 400);
mouse('mouseup', 666, 400);
frames(1);
expect(get('nd-along').textContent.indexOf('−200') >= 0 || get('nd-along').textContent.indexOf('-200') >= 0,
  'ручка против движения: Δv = −200 м/с (' + get('nd-along').textContent + ')');

// 4б. Толкание синей ручки внутрь ничего не меняет (ход только наружу).
mouse('mousedown', 666, 270);
mouse('mousemove', 666, 340);
mouse('mouseup', 666, 340);
frames(1);
expect(get('nd-along').textContent.indexOf('200') >= 0, 'толкание синей ручки внутрь не меняет Δv (−200)');

// 5. Кнопка «в план» на КАРТЕ (зелёная галочка сверху справа от узла, (52,−44) от точки).
mouse('mousedown', 718, 256);
mouse('mouseup', 718, 256);
frames(1);
expect(get('mn-state').textContent.indexOf('Маневр: ожидание разворота') >= 0, 'галочка на карте: узел в плане (' + get('mn-state').textContent + ')');

// 6. «До узла» на ×10⁵: пауз нет — у разворота темп сам падает к ×1
// (в журнал автосброс не пишется — ускорение не физика; баннер на карте).
for (let i = 0; i < 12; i++) get('btn-faster').onclick();
get('btn-until').onclick();
frames(2);
expect(get('st-warp').textContent.indexOf('×1') >= 0, 'до узла: автосброс к ×1 на развороте (' + get('st-warp').textContent + ')');

// 7. Проводим прожиг: поднимаем темп (на старте прожига он снова сбросится — поднимаем в цикле).
for (let bursts = 0; bursts < 25 && get('log').innerHTML.indexOf('Узел исполнен') < 0; bursts++) {
  for (let i = 0; i < 15; i++) get('btn-faster').onclick();
  frames(40);
}
expect(get('log').innerHTML.indexOf('Узел исполнен') >= 0, 'узел исполнен: событие в журнале');
expect(get('log').innerHTML.indexOf('остаток 0') >= 0, 'остаток 0 м/с');
get('btn-pause').onclick(); // после прожига время на ×10⁷ — для витков и удаления нужна неподвижная карта
frames(1);

// 8. Витки: узел, «+1 виток» — панель показывает «1 виток»; правка Δv не сбрасывает.
mouse('mousedown', 666, 300);
mouse('mouseup', 666, 300);
frames(1);
get('nd-orbitplus').onclick();
frames(1);
expect(get('nd-count').textContent.indexOf('1 виток') >= 0, '«+1 виток»: ' + get('nd-count').textContent);
get('nd-aplus').onclick();
frames(1);
expect(get('nd-count').textContent.indexOf('1 виток') >= 0, 'правка Δv не сбросила виток: ' + get('nd-count').textContent);
// сдвиг узла кликом (перемещение) тоже сохраняет виток
mouse('mousedown', 666, 300);
mouse('mousemove', 666, 300);
mouse('mouseup', 666, 300);
frames(1);
expect(get('nd-count').textContent.indexOf('1 виток') >= 0, 'перемещение узла не сбросило виток: ' + get('nd-count').textContent);

// 9. Панель ✕ убирает узел (отмена плана в журнал не пишется).
get('nd-panel-close').onclick();
frames(1);
expect(get('nd-empty').style.display !== 'none', 'панель ✕: узел убран (панель пуста)');

// 10. Клик мимо узла с нулевой Δv удаляет узел.
mouse('mousedown', 666, 300);
mouse('mouseup', 666, 300);
frames(1);
get('nd-zero').onclick();
frames(1);
mouse('mousedown', 450, 340); // у центра, далеко от узла и от линии
mouse('mouseup', 450, 340);
frames(1);
expect(get('nd-empty').style.display !== 'none', 'клик мимо узла с Δv=0: узел удалён (панель пуста)');

console.log(failures === 0 ? '\nОБОЛОЧКА: ВСЕ ПРОВЕРКИ ПРОШЛИ' : '\nОБОЛОЧКА: ПРОВАЛОВ ' + failures);
globalThis.setInterval = realSetInterval;
process.exit(failures === 0 ? 0 : 1);
