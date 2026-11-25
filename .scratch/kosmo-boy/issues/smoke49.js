// Одноразовая проверка чистого модуля KB из прототипа тикета 49.
// Извлекает код между MATH-BEGIN/END и гоняет обратные тесты Кеплера.
const fs = require('fs');
const path = require('path');

const html = fs.readFileSync(
  path.join(__dirname, '49-maneuver-node-prototype.html'), 'utf8');
const begin = html.indexOf('/*MATH-BEGIN*/');
const end = html.indexOf('/*MATH-END*/');
if (begin < 0 || end < 0) { console.error('МЕТКИ НЕ НАЙДЕНЫ'); process.exit(1); }
const code = html.slice(begin + '/*MATH-BEGIN*/'.length, end);
eval(code + '\nglobalThis.KB = KB;');
const KB = globalThis.KB;

let failures = 0;
function close(a, b, rel, label) {
  const scale = Math.max(1, Math.abs(a), Math.abs(b));
  const ok = Math.abs(a - b) <= rel * scale;
  if (!ok) { failures++; console.log('FAIL ' + label + ': ' + a + ' != ' + b); }
  else console.log('ok   ' + label);
}

const MU_E = 3.986004418e14;
const MU_S = 1.32712440018e20;

// 1. Круговая НОО r=6.7e6: a=r, e=0, период ~5458 с.
{
  const r = 6.7e6, v = Math.sqrt(MU_E / r);
  const st = { x: r, y: 0, vx: 0, vy: v };
  const els = KB.elementsFromState(MU_E, st.x, st.y, st.vx, st.vy, 12345);
  close(els.a, r, 1e-9, 'круговая: a = r');
  close(els.e, 0, 1e-7, 'круговая: e = 0');
  close(KB.periodSec(els), 5458, 2e-3, 'круговая: период ~5458 с');
  const back = KB.stateAtTime(els, MU_E, 12345);
  close(back.x, st.x, 1e-9, 'круговая: roundtrip x');
  close(back.y, st.y, 1e-9, 'круговая: roundtrip y');
  close(back.vx, st.vx, 1e-9, 'круговая: roundtrip vx');
  close(back.vy, st.vy, 1e-9, 'круговая: roundtrip vy');
  const later = KB.stateAtTime(els, MU_E, 12345 + KB.periodSec(els));
  close(later.x, st.x, 1e-6, 'круговая: период замыкает x');
  close(later.vy, st.vy, 1e-6, 'круговая: период замыкает vy');
}

// 2. Разгон +100 м/с по движению в круговой точке: a≈6.882e6, e≈0.0264, апо≈7.06e6.
{
  const r = 6.7e6, v = Math.sqrt(MU_E / r) + 100;
  const els = KB.elementsFromState(MU_E, r, 0, 0, v, 500);
  close(els.e, 1 - r / els.a, 1e-9, 'разгон: точка стала перицентром (e = 1 - r/a)');
  close(els.a, 6.882e6, 2e-3, 'разгон: a ~ 6.882e6');
  close(els.e, 0.0264, 2e-2, 'разгон: e ~ 0.026');
  const back = KB.stateAtTime(els, MU_E, 500);
  close(back.y, 0, 1e-9, 'разгон: roundtrip y');
  close(back.vy, v, 1e-9, 'разгон: roundtrip vy');
  // пери- и апоцентр
  close(KB.periapsisM(els), r, 1e-6, 'разгон: перицентр = точка узла');
}

// 3. Торможение −100 м/с: перицентр уходит под поверхность (6.364e6 < 6.371e6).
{
  const r = 6.7e6, v = Math.sqrt(MU_E / r) - 100;
  const els = KB.elementsFromState(MU_E, r, 0, 0, v, 500);
  close(KB.periapsisM(els), 6.364e6, 2e-3, 'торможение: перицентр ~6.364e6 (под поверхностью)');
}

// 4. Разворот движения: Δv = −2v — орбита меняет направление (ccw=false), roundtrip.
{
  const r = 6.7e6, v0 = Math.sqrt(MU_E / r);
  const els = KB.elementsFromState(MU_E, r * Math.cos(0.7), r * Math.sin(0.7),
    v0 * Math.sin(0.7), -v0 * Math.cos(0.7), 999);
  if (els.ccw) { failures++, console.log('FAIL разворот: ccw=false ожидается, получено ccw=true'); }
  else console.log('ok   разворот: ccw=false');
  const back = KB.stateAtTime(els, MU_E, 999);
  close(back.x, r * Math.cos(0.7), 1e-9, 'разворот: roundtrip x');
  close(back.vx, v0 * Math.sin(0.7), 1e-9, 'разворот: roundtrip vx');
  // эллипс с ccw: точка через половину периода на противоположной стороне
  const half = KB.stateAtTime(els, MU_E, 999 + KB.periodSec(els) / 2);
  close(Math.hypot(half.x, half.y), els.a * 2 - r, 1e-6, 'разворот: апоцентр через полпериода');
}

// 5. Уход: dv = v_esc − v по движению → e≥1, гипербола, roundtrip и вперёд.
{
  const r = 6.7e6, vesc = Math.sqrt(2 * MU_E / r);
  const els = KB.elementsFromState(MU_E, r, 0, 0, vesc, 777);
  if (els.kind !== 'hyperbola') { failures++; console.log('FAIL уход: kind=hyperbola, получено ' + els.kind); }
  else console.log('ok   уход: kind=hyperbola');
  close(els.e, 1, 1e-6, 'уход: e = 1 (парабола, граница)');
  const els2 = KB.elementsFromState(MU_E, r, 0, 0, vesc + 50, 777);
  if (els2.e <= 1) { failures++; console.log('FAIL уход+: e > 1 ожидается'); }
  else console.log('ok   уход+: e = ' + els2.e.toFixed(3));
  const back = KB.stateAtTime(els2, MU_E, 777);
  close(back.y, 0, 1e-9, 'уход+: roundtrip y');
  const later = KB.stateAtTime(els2, MU_E, 777 + 3600);
  if (!(later.r > back.r)) { failures++; console.log('FAIL уход+: радиус растёт'); }
  else console.log('ok   уход+: радиус растёт (' + (later.r / r).toFixed(2) + ' r0 за час)');
  // forwardSec по гиперболе монотонен
  const s1 = KB.stateAtTime(els2, MU_E, 777 + 600);
  const tf = KB.forwardSec(els2, back.nuf, s1.nuf);
  close(tf, 600, 1e-6, 'уход+: forwardSec(600 с) = 600 с');
}

// 6. Межпланетный: круговая на 1.55 а.е., период ~385 сут, +2900 → апоцентр 1.58 а.е.
{
  const r = 1.55e11, v = Math.sqrt(MU_S / r);
  const els = KB.elementsFromState(MU_S, r, 0, 0, v, 0);
  close(KB.periodSec(els) / 86400, 385, 2e-3, 'межпланетный: период ~385 сут');
  const els2 = KB.elementsFromState(MU_S, r, 0, 0, v + 2900, 0);
  close(els2.a * 2 - r, 2.36e11, 2e-3, 'межпланетный: апоцентр ~2.36e11 (за Марсом)');
}

// 7. Пресеты.
{
  const r = 6.7e6, v = Math.sqrt(MU_E / r);
  // круговая в произвольной точке поднятого эллипса
  const raised = KB.elementsFromState(MU_E, r, 0, 0, v + 100, 0);
  const apoT = KB.periodSec(raised) / 2;
  const stApo = KB.stateAtTime(raised, MU_E, apoT);
  const nodeState = { x: stApo.x, y: stApo.y, vx: stApo.vx, vy: stApo.vy, r: stApo.r };
  const circ = KB.presetCircular(nodeState, MU_E);
  // после пресета скорость чисто тангенциальная и равна круговой
  const dv = KB.dvVector(nodeState, circ.dvAlong, circ.dvPerp);
  const nvx = stApo.vx + dv.x, nvy = stApo.vy + dv.y;
  const rx = stApo.x / stApo.r, ry = stApo.y / stApo.r;
  close(nvx * rx + nvy * ry, 0, 1e-6, 'пресет круговой: радиальная скорость = 0');
  close(Math.hypot(nvx, nvy), Math.sqrt(MU_E / stApo.r), 1e-6, 'пресет круговой: скорость круговая');
  const esc = KB.presetEscape(nodeState, MU_E);
  close(esc.dvAlong, Math.sqrt(2 * MU_E / stApo.r) - Math.hypot(stApo.vx, stApo.vy), 1e-9, 'пресет уход: Δv до скорости убегания');
  close(esc.dvPerp, 0, 1e-12, 'пресет уход: поперечной нет');
}

// 8. Приказы: чисто по движению → пресет; с поперечной → direction_rad.
{
  const ns = { x: 6.7e6, y: 0, vx: 0, vy: 7713, r: 6.7e6 };
  const o1 = KB.buildOrders({ timeSec: 1234.5, dvAlong: 100, dvPerp: 0, twoOrders: true }, ns, 1100);
  if (o1.length !== 2) { failures++; console.log('FAIL приказы: два приказа'); }
  console.log('ok   приказы: ' + JSON.stringify(o1));
  if (o1[0].kind !== 'attitude' || o1[1].kind !== 'burn') { failures++; console.log('FAIL приказы: порядок attitude→burn'); }
  if (o1[1].arguments.preset !== 'prograde') { failures++; console.log('FAIL приказы: пресет prograde'); }
  const o2 = KB.buildOrders({ timeSec: 1234.5, dvAlong: 100, dvPerp: 50, twoOrders: false }, ns, 1100);
  if (o2.length !== 1 || !('direction_rad' in o2[0].arguments)) { failures++; console.log('FAIL приказы: direction_rad при поперечной'); }
  else console.log('ok   приказы: ' + JSON.stringify(o2));
  const o3 = KB.buildOrders({ timeSec: 1234.5, dvAlong: -100, dvPerp: 0, twoOrders: false }, ns, 1100);
  if (o3[0].arguments.preset !== 'retrograde') { failures++; console.log('FAIL приказы: пресет retrograde'); }
  else console.log('ok   приказы: retrograde');
}

// 9. Разворот: 90° ≈ 2·sqrt((π/2)/α)+30.
{
  const d = KB.turnDurationSec(Math.PI / 2);
  close(d, 2 * Math.sqrt((Math.PI / 2) / 7.8e-5) + 30, 1e-9, 'разворот 90° ~ 314 с');
}

// 10. Аномалия точки на своей орбите: замыкание через forwardSec.
{
  const r = 6.7e6, v = Math.sqrt(MU_E / r);
  const els = KB.elementsFromState(MU_E, r, 0, 0, v, 0);
  const nu = KB.anomalyAtPoint(els, r * Math.cos(1.1), r * Math.sin(1.1));
  close(nu, 1.1, 1e-9, 'anomalyAtPoint: круговая, точка на 1,1 рад');
  const esc = KB.elementsFromState(MU_E, r, 0, 0, Math.sqrt(2 * MU_E / r) + 50, 0);
  const nuIn = KB.anomalyAtPoint(esc, r * Math.cos(-0.5), r * Math.sin(-0.5));
  if (!(nuIn < 0)) failures++, console.log('FAIL anomalyAtPoint: гипербола до перицентра — знак отрицательный (' + nuIn + ')');
  else console.log('ok   anomalyAtPoint: гипербола, знак до перицентра');
}

// 11. Гипербола: дуга от узла (уход из перицентра) начинается в точке узла.
{
  const r = 6.7e6, vesc = Math.sqrt(2 * MU_E / r) + 50;
  const els = KB.elementsFromState(MU_E, r, 0, 0, vesc, 0); // узел = перицентр
  const nu0 = KB.anomalyAtPoint(els, r, 0);
  const rc = r * 25;
  const nuC = KB.nuAtRadius(els, rc);
  const p0 = els.p / (1 + els.e * Math.cos(nu0));
  close(p0, r, 1e-9, 'гипербола: дуга от узла, стартовый радиус = радиусу узла');
  if (!(nuC > Math.abs(nu0))) failures++, console.log('FAIL гипербола: потолок дальше узла');
  else console.log('ok   гипербола: потолок дальше узла');
}

console.log(failures === 0 ? '\nВСЕ ПРОВЕРКИ ПРОШЛИ' : '\nПРОВАЛОВ: ' + failures);
process.exit(failures === 0 ? 0 : 1);
