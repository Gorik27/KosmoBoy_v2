# 128. Момент узла манёвра: одно разложение на витки и одна квантизация (K9, шаг 2)

Type: task
Status: resolved
Blocked by: 127

## Question

Заменить шесть копий преобразования «абсолютный момент узла ↔ номер витка и доля внутри витка» одним чистым модулем. Сегодня постановка кликом, призрак, перетаскивание, кнопки сдвига витков и ползунок момента в панели каждое по-своему собирают и разбирают момент узла; согласованы они только потому, что формулы скопированы. Поведение игры не меняется; меняется то, что правило момента узла перестаёт зависеть от окна и становится проверяемым тестами.

### Что нужно знать о моменте узла

- Узел манёвра (`CONTEXT.md`, «Узел предрасчёта») хранится в приложении как `NodePlan(TimeSec, DvAlongMS, DvPerpMS, Revolutions)` (`src/KosmoBoy.App/GameView.Node.cs`). `TimeSec` — абсолютный игровой момент; `Revolutions` — сколько полных витков проходит корабль от текущего момента до витка узла. Оба поля описывают один момент, и их согласованность ничем не гарантирована, кроме одинаковых формул в шести местах.
- Орбита корабля замкнута — момент узла лежит в некотором витке: `TimeSec = now + Revolutions·period + fraction`, где `period` — период орбиты корабля из снимка (`OwnShip.Orbit.PeriodSec`; в контексте узла — `NodeContext.AnchorPeriodSec`), `fraction` — доля внутри витка, зажатая в `[минимальное упреждение; period − минимальное упреждение]`. Минимальное упреждение — 60 с (`NodeMinLeadSec`): узел не ставится ближе минуты к текущему моменту и не попадает в последний минутный отрезок витка.
- Орбита незамкнута (гипербола) — витков нет: момент абсолютный, зажат снизу на «сейчас + 60 с».
- Сетка времени узла (тикет 96, `NodeTimeGrid`, `src/KosmoBoy.App/NodeTimeGrid.cs`): соседние допустимые моменты отстоят вдоль линии примерно на 1 px экрана; шаг времени = `StepSec(метров на пиксель, скорость вдоль линии)`, 0 — сетки нет и момент не квантуется. Сетка привязывается к началу витка (замкнутая орбита) или к якорю линии.
- Отображаемый диапазон линии: узел нельзя поставить дальше последнего рисуемого узла линии (`ForecastHorizon.LastDrawableNodeIndex`).
- Перетаскивание узла по линии ищет точку линии в окне ±половина витка вокруг текущего момента узла, чтобы проекция не прыгала на соседний виток линии (тикет 81).
- Скорость вдоль линии для шага сетки выдаёт модуль геометрии линии (тикет 127).

### Сегодня

Свёрено на HEAD 190773d, до тикетов 125–127. После них строки сдвинутся — ориентироваться на имена методов. `src/KosmoBoy.App/GameView.Node.cs`; `MinLead` ниже — 60 с:

| Путь | Где | Что делает |
|---|---|---|
| Постановка кликом и призрак | `QuantizeNodePlacementTimeSec` (:892-905) → `CreateNodeAt` (:907-921) | снап к сетке от якоря линии (:895); замкнутая орбита: `revolutions = max(0, floor((t − now)/period))`, `fraction = clamp(t − (now + revolutions·period), MinLead, period − MinLead)` (:899-901); незамкнутая: `now + max(MinLead, t − now)`, номер витка 0 (:904) |
| Перетаскивание | `SetNodeTimeFromDrag` (:843-862) | незамкнутая орбита → `SetNodeTimeAbsolute` (:850-855); замкнутая: `revolutionStart = now + node.Revolutions·period`, снап от `revolutionStart`, `fraction = clamp(…, MinLead, period − MinLead)` (:857-861) |
| Зажим к отображаемому диапазону | `SetNodeTimeAbsolute` (:864-885) | `t = min(t, момент последнего рисуемого узла − MinLead)`, затем `max(t, 0)` |
| Кнопки «+», «+1 виток», «−» | `ShiftNodeRevolutions` (:933-969) | `revolutions = max(0, Revolutions + delta)`; `fraction = clamp(TimeSec − (now + Revolutions·period), MinLead, period − MinLead)`; новый `TimeSec = now + revolutions·period + fraction` (:958-967) |
| Ползунок «момент в витке»: момент → положение | панель узла (:1965-1971) | `fraction = clamp((TimeSec − (now + Revolutions·period) − MinLead) / (period − 2·MinLead), 0, 1)` |
| Ползунок «момент в витке»: положение → момент | `ContinueNodeSliderDrag`, клавиша `"time"` (:2140-2158) | `TimeSec = now + Revolutions·period + MinLead + fraction·(period − 2·MinLead)`; без снапа к сетке — задумано так (тикет 96: ползунок линеен по витку) |

Источник периода во всех шести местах один — `OwnShip?.Orbit is { IsClosed: true, PeriodSec: { } }` (в контексте узла `NodeContext.AnchorPeriodSec`, :286; в постановке — напрямую, :896). Тестами разложение не покрыто: все пути — закрытые методы `GameView`; `NodeTimeGridTests` покрывают только сетку. Headless-узел (`--node`) всегда создаётся с `Revolutions = 0` (`TrySetupHeadlessNode`, :1233-1290).

### Что сделать

1. **Модуль момента узла** в `src/KosmoBoy.App` — статический класс без состояния `GameView` (имя выбирает исполнитель). Владеет минимальным упреждением (константа переезжает сюда; в `GameView` копии не остаётся) и операциями (названия выбирает исполнитель):

   - разложить момент: `(timeSec, nowSec, periodSec)` → `(revolutions, fraction)` — сегодняшние формулы: номер витка `floor((t − now)/period)`, не меньше нуля; доля — зажим в `[упреждение; period − упреждение]`;
   - собрать момент: `(nowSec, periodSec, revolutions, fractionSec)` → абсолютный момент;
   - сдвиг на витки: `(revolutions, delta)` → номер витка не меньше нуля; доля сохраняется;
   - доля ↔ ползунок: доля `[упреждение; period − упреждение]` ↔ положение `[0; 1]` в обе стороны;
   - квантование постановки: `(сырой момент, now, period, шаг сетки, якорь сетки)` → `(момент, номер витка)`: снап к сетке, затем разложение; незамкнутая орбита — `now + max(упреждение, t − now)`, номер витка 0;
   - момент перетаскивания: сырой момент внутри текущего витка → момент с сохранением номера витка, снапом к сетке от начала витка и зажимом доли;
   - зажим к отображаемому диапазону: момент не дальше «последний рисуемый узел − упреждение» и не раньше нуля.

2. **Шесть мест переходят на модуль**: постановка и призрак (`QuantizeNodePlacementTimeSec`, `CreateNodeAt`), перетаскивание (`SetNodeTimeFromDrag`, `SetNodeTimeAbsolute`), сдвиг витков (`ShiftNodeRevolutions`), ползунок в обе стороны. Арифметика `now + revolutions·period + fraction` и зажим упреждения остаются записанными только в модуле. Отличие ползунка (без снапа к сетке) сохраняется.

3. **Тесты** (новый файл в `tests/KosmoBoy.Sim.Tests`, через `extern alias KosmoBoyApp`) — сначала против модуля, затем перевод вызовов:

   - замкнутая орбита: `now + k·period + x` при `x` внутри диапазона → `(k, x)`; `x` меньше упреждения → доля равна упреждению; `x` больше `period − упреждение` → номер витка тот же, доля `period − упреждение`; момент раньше «сейчас» → `(0, упреждение)`;
   - собрать момент — операция, обратная разложению: момент, собранный из доли, раскладывается в ту же пару;
   - сдвиг: `+1` увеличивает номер витка, доля та же; `−1` на нулевом витке оставляет ноль;
   - ползунок: доля-упреждение → 0, `period − упреждение` → 1, середина → 0,5; туда и обратно дают исходную долю;
   - квантование постановки: шаг сетки 0 — момент меняется только разложением; шаг `s` — до разложения момент кратен `s` от якоря сетки; незамкнутая орбита — `now + max(упреждение, t − now)`, номер витка 0;
   - зажим к отображаемому диапазону: момент дальше последнего рисуемого узла подтягивается к «последний − упреждение»; отрицательный — к нулю.

### Что не меняется

- Значения момента узла для каждого действия — те же, что сегодня: призрак и поставленный кликом узел в одной точке, перетаскивание не прыгает на соседний виток, «+1 виток» переносит узел на виток вперёд с той же долей, ползунок линеен по витку.
- `NodePlan` (состав и смысл полей), формат `--node`-JSON, headless-узел с `Revolutions = 0`, `NodeTimeGrid`, `NodeContext.AnchorPeriodSec` как источник периода.
- Модуль геометрии линии тикета 127; ядро; правило свежести линии (тикет 129).

## Приёмка

- [ ] В `src/KosmoBoy.App` есть один модуль момента узла; в `GameView.Node.cs` не осталось собственных записей разложения момента на витки, зажима доли, `now + revolutions·period + …` и константы минимального упреждения.
- [ ] Постановка, призрак, перетаскивание, кнопки сдвига витков и ползунок (в обе стороны) ходят через модуль; `NodePlan` и формат `--node` не изменились.
- [ ] Тесты модуля написаны до перевода вызовов и покрывают все случаи пункта 3; полный набор зелёный прямым вызовом `tests\KosmoBoy.Sim.Tests\bin\Debug\net10.0\KosmoBoy.Sim.Tests.exe`.
- [ ] Headless-кадры «до» и «после» совпадают попиксельно: три уровня вида (`--view ship`, `--view planet`, `--view helio`) и запуск без `--view`, режимы `--settle-prediction` и `--live-frames 60`, кадры с узлом (`--node`), кадры с маркерами сближения (`--target`, сценарии по `## Answer` тикета 103). Эталоны «до» сняты до правок `src/` на HEAD после закрытия тикета 127; команды и каталоги — в `## Answer`.
- [ ] Живое окно по рецепту `docs/agents/ui-automation.md`, кадры в `.scratch/kosmo-boy/issues/frames/128/`: постановка узла кликом (призрак совпадает с поставленным узлом), перетаскивание вплотную к кораблю и к концу витка (зажим упреждения), кнопки «+», «+1 виток» и «−», ползунок «момент в витке» туда и обратно — узел каждый раз в том же месте, что и до правок.
- [ ] Сборка без предупреждений и ошибок; в песочнице — `DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1`, `-nodeReuse:false -m:1`, `-p:NuGetAudit=false`; один коммит; после закрытия — строка в `## Decisions so far` карты (`.scratch/kosmo-boy/map.md`), публикация сборки (`scripts\\publish.ps1`) и обновление графа кода по инструкции `AGENTS.md`.

## Answer

Исполнено 07.12.2026. «До» — HEAD 6703c22 (после тикетов 127 и 130), «после» — рабочий код тикета 128.

**Модуль.** `NodeMoment` (`src/KosmoBoy.App/NodeMoment.cs`) — внутренний статический класс без состояния `GameView`; владеет минимальным упреждением `MinLeadSec` = 60 с (`NodeMoment.cs:18` — бывший `NodeMinLeadSec` из `GameView`; в `GameView` копии не осталось). Типы: `Decomposition(int Revolutions, double FractionSec)` (`NodeMoment.cs:22`), `Placement(double TimeSec, int Revolutions)` (`NodeMoment.cs:25`). Операции: `Decompose(timeSec, nowSec, periodSec)` (`NodeMoment.cs:39`) — номер витка `max(0, floor((t − now)/period))`, доля зажата в `[lead; period − lead]`; `Compose(nowSec, periodSec, revolutions, fractionSec)` (`NodeMoment.cs:48`) — сборка момента; `FractionWithin(timeSec, nowSec, periodSec, revolutions)` (`NodeMoment.cs:31`) — доля относительно заданного (сохранённого в узле) витка, без пересчёта номера; `ShiftRevolutions(revolutions, delta)` (`NodeMoment.cs:55`) — номер витка не меньше нуля; `FractionToSlider`/`SliderToFraction` (`NodeMoment.cs:62`, `:72`) — доля = `lead + s·(period − 2·lead)`, линейно в обе стороны; `QuantizePlacement(rawTimeSec, nowSec, periodSec, gridStepSec, gridAnchorSec)` (`NodeMoment.cs:80`) — квант экранной сетки (`NodeTimeGrid.SnapSec` от якоря) применяется внутри модуля, затем разложение; орбита незамкнута → `now + max(lead, raw − now)`, виток 0; `DragMoment(rawTimeSec, nowSec, periodSec, revolutions, gridStepSec)` (`NodeMoment.cs:102`) — снап от начала витка узла, доля зажата, номер витка сохранён; `ClampToDrawable(timeSec, lastDrawableMomentSec)` (`NodeMoment.cs:118`) — `max(0, min(t, last − lead))`, «нет рисуемых узлов» передаётся как `double.PositiveInfinity`.

**GameView.** `src/KosmoBoy.App/GameView.Node.cs`: константа `NodeMinLeadSec` удалена; собственная арифметика витков в шести местах заменена вызовами модуля — постановка и призрак (`QuantizeNodePlacementTimeSec` → `QuantizePlacement`, `GameView.Node.cs:653-657`; шаг `NodeTimeStepSecAt` и якорь прогноза передаются аргументами, собственный вызов `SnapNodeTimeToScreenGrid` из этого метода удалён), перетаскивание (`SetNodeTimeFromDrag` → `DragMoment`, `GameView.Node.cs:600-614`; без прогноза шаг 0 — как раньше), зажим к диапазону (`SetNodeTimeAbsolute` → `ClampToDrawable`, `GameView.Node.cs:624-644`), сдвиг витков (`ShiftNodeRevolutions` → `ShiftRevolutions` + `FractionWithin` по сохранённому витку + `Compose`, `GameView.Node.cs:692-722` — формула доли по сохранённому витку, как в исходной), ползунок туда (`FractionToSlider(FractionWithin(...))`, `GameView.Node.cs:1728-1729`) и обратно (`ContinueNodeSliderDrag`, ветка `"time"` → `SliderToFraction` + `Compose`, `GameView.Node.cs:1894-1912`; без снапа к сетке — задумано так, тикет 96). Grep: `NodeMinLeadSec` — 0 попаданий. `NodePlan(TimeSec, DvAlongMS, DvPerpMS, Revolutions)`, формат `--node`-JSON, headless-узел с `Revolutions = 0` (`GameView.Node.cs:1297`), `NodeTimeGrid`, `NodeContext.AnchorPeriodSec` — без изменений. Сборка 0 предупреждений / 0 ошибок.

**Тесты.** Новый `tests/KosmoBoy.Sim.Tests/NodeMomentTests.cs` — 27 тестов: 23 по всем случаям пункта 3 (разложение, обратимость `Compose`, сдвиг, ползунок туда-обратно, `QuantizePlacement` с шагом 0 и с шагом `s`, незамкнутая орбита, `ClampToDrawable`) + 4 на долю по сохранённому витку после хода игрового времени (`FractionWithin(13800, 5401, 5400, 2)` = 60 при `Decompose` → (1, 2999); ползунок при этом → 0). Написаны до перевода `GameView` на модуль, через `extern alias KosmoBoyApp`. Сьют 786/786 (прямой вызов `tests\KosmoBoy.Sim.Tests\bin\Debug\net10.0\KosmoBoy.Sim.Tests.exe`).

**Headless-кадры.** «До» сняты на HEAD 6703c22 (пересобран), «после» — на финальном коде. Кадры: `.scratch/shots/frames-128-before/` и `frames-128-after/` — 11/11 PNG побайтно равны (`cmp`); команда `bash .scratch/tools/frames123.sh . <каталог>`; SHA256 `.scratch/shots/before-128-frames-SHA256.txt` / `after-128-frames-SHA256.txt`. Отчёты тикета 117: `.scratch/shots/evidence-128-before/` и `evidence-128-after/` — 12/12 побайтно равны; команда `bash .scratch/tools/evidence117.sh . <каталог>`; SHA256 `.scratch/shots/before-128-SHA256.txt` / `after-128-SHA256.txt`. Мир прежний.

**Живое окно.** `.scratch/kosmo-boy/issues/frames/128/` — `before/` и `after/` (по 7 кадров), `pixel-diff.txt`, `live-128-before-SHA256.txt`, `live-128-after-SHA256.txt`, README со значениями панели по каждому кадру. Драйвер `.scratch/tools/live128_run.ps1` (по образцу `live127_run.ps1`; класс `Pm128`; параметры `-Exe`, `-Out`, `-Scn`, `-Steps`); команда: `powershell -NoProfile -ExecutionPolicy Bypass -File .scratch/tools/live128_run.ps1 -Out .scratch/kosmo-boy/issues/frames/128/<before|after>`. Значения панели одинаковы «до» и «после»: `p1_click_place` — узел в точке призрака (876,478), 01:29, «через 1,48 ч», текущий виток, ползунок у правого конца; `d1_drag_to_ship` — 01:22, «через 1,38 ч», узел дальше не следует; `d2_drag_to_end` — драг вверх без изменений (побайтно как d1); `b1_plus_rev` — 02:53, «через 2,89 ч», «через 1 виток», доля сохранена; `b2_minus` — 01:22, 1,38 ч, текущий виток; `s1_slider_right` — 01:28, 1,48 ч; `s2_slider_left` — 00:02, «через 2,64 мин», ползунок у левого конца (= минимум упреждения). Пиксельное сравнение: 3 206–3 752 различающихся пикселя из 1 272 984 (0,252–0,295 %) — дрейф времени паузы; поведенческих отличий нет. Ограничение, одинаковое «до» и «после» (зафиксировано в README): перетаскиванием не удаётся дойти до упора упреждения (узел останавливается на 1,38 ч), драг вверх — пустая операция; упоры достигаются ползунком (s1/s2).

**Публикация и карта**: сборка опубликована (`scripts\publish.ps1`, лог `.scratch/publish-128.log`, в коммит не входит), строка добавлена в `## Decisions so far` `.scratch/kosmo-boy/map.md`.
