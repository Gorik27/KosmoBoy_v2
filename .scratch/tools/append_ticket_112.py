# Append ## Answer + ticked checklist for ticket 112.
from pathlib import Path

p = Path(r"C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\kosmo-boy\issues\112-forecast-contracts-loud.md")
text = p.read_text(encoding="utf-8")

old_check = """## Приёмка

- [ ] Тест: принятый приказ + чтение ранее опубликованного синхронного прогноза — исключений нет, `Segments` не ссылаются за пределы `Nodes.Count`; комментарий `ShipForecastNodeView` соответствует поведению.
- [ ] Тест: `Prediction.StateAt` на прогнозе с немонотонными временами узлов бросает исключение (тип и сообщение на английском); на корректном прогнозе результат прежний.
- [ ] Тесты тикетов 109–111 зелёные; тестов с префиксом `Known_` не осталось, либо каждое оставшееся исключение объяснено в `## Answer`.
- [ ] Живая проверка по рецепту выполнена, результат записан в `## Answer`; headless-кадры `--settle-prediction` и `--live-frames` фиксированного сценария — геометрия линий совпадает с кадром, снятым до тикета 110.
- [ ] Тесты зелёные прямым вызовом"""
new_check = old_check.replace("- [ ]", "- [x]")
assert old_check in text, "checklist anchor not found"
text = text.replace(old_check, new_check)

answer = """

## Answer

**Что сделано.** Оба молчаливых контракта закрыты, `Known_`-тестов не осталось, полный прогон 500/500 (было 499/499 на `d6a5b20` + 1 новый тест), сборка без предупреждений и ошибок.

**Пункт 1 — механизм: ленивый согласованный пересчёт сегментов.** Новый внутренний класс `ShipForecastSegmentView` (`src/KosmoBoy.Sim/ShipForecastSegmentView.cs`) — `IReadOnlyList<PredictionSegment>` поверх `ShipForecastNodeView`: `Count` и индексатор отдают сегменты из массива, пересчитанного (`PredictionSegment.Build`) под текущее число узлов вида; пересчёт ленивый и запоминающий (ключ — число узлов). `AssemblePrediction` теперь публикует `Segments = new ShipForecastSegmentView(nodeView)` вместо разового `PredictionSegment.Build`. Обоснование: заморозка вида при срезе потребовала бы копию узлов (потеря смысла no-copy-вида тикета 42), а пометка «прогноз устарел» не чинит рассогласование индексов; ленивый пересчёт гарантирует, что любое чтение ранее опубликованного снимка после среза хвоста видит согласованные сегменты (сумма `NodeCount` сегментов равна `Nodes.Count`), при этом до мутации кэша массив не пересобирается. Ограничение (осознанное): ключ пересчёта — только число узлов; снимок живёт один кадр, и за время его жизни число узлов меняется только вниз (срез приказа), поэтому повторного совпадения с уже построенным числом при живом снимке не возникает; `ShipPredictionNode` — структура, дешёвой проверки идентичности нет. Комментарий `ShipForecastNodeView` переписан под реальный контракт (`Count` ограничен текущей длиной списка; срез укорачивает вид, продление добавляет узлы за пределами зафиксированного `count`; сегменты следуют лениво).

**Пункт 2 — исключение.** `Prediction.StateAt` (`src/KosmoBoy.Sim/Prediction.cs`, ветка `!(spanSec > 0)` вместо прежнего `return right.State`) бросает `InvalidOperationException` с сообщением `Prediction nodes are not sorted by time: node {low} at {left.GameTimeSec} sec, node {high} at {right.GameTimeSec} sec.` Исключение возникает только когда интерполяция реально попадает в интервал неотсортированной пары (бинарный поиск), — полная проверка всех узлов на каждый вызов была бы O(n) вместо O(log n). Тест: `PredictionTests.StateAt_throws_on_nodes_not_sorted_by_time` (времена 0, 10, 5; запрос `StateAt(12)` — попадает в интервал пары 10/5; запрос `StateAt(7)` намеренно не бросает — попадает в отсортированную пару).

**Судьба `Known_`-тестов (TDD: оба сначала красные, затем зелёные).**
- `Known_Published_sync_prediction_after_order_tail_slice_shrinks_view_but_keeps_segments` → `Published_sync_prediction_after_order_tail_slice_keeps_view_and_segments_consistent`: проверка `Assert.Equal(countAfter, segmentsTotalAfter)` после чтения каждого узла каждого сегмента — исключений нет, рассогласование исчезло.
- `Known_Background_partial_line_after_generation_change_carries_the_current_generation` → `Background_partial_line_after_generation_change_carries_the_previous_generation`: решение по фактическому поведению после тикета 111 — тест падал (факт: `Generation = 1` = текущее), это контрактный дефект, исправлен в `ShipForecastCache.StartNew`: `cache._completeGeneration = generation - 1` — недостроенная пересборка с якоря отвечает прежнему поколению («прогноз устарел»), как синхронный путь. Префиксов `Known_` не осталось.

**Headless-кадры.** Команды из `.scratch/shots/baseline-110/README.txt` (сценарий `content/scenarios/ship-korvet.json`, приказ `.scratch/shots/burn.json`, `--time 400000 --view helio --mpp 1.13e9`). `.scratch/shots/after-112/settle.png` и `.scratch/shots/after-112/live.png`: попиксельное сравнение с `baseline-110` (Pillow, порог суммы каналов > 18) — `bbox=None`, 0 отличающихся пикселей у обоих кадров; геометрия линий совпадает с до-110 кадром. `baseline-110` не тронут.

**Живая проверка** (рецепт `docs/agents/ui-automation.md`; сборка `src/KosmoBoy.App/bin/Debug/net10.0/KosmoBoy.exe` через скрытый process-keeper; кадры в `.scratch/shots/live-112/`). Обстановка: другое живое приложение держит передний план, `SetForegroundWindow`/`SendKeys` недоступны; клавиши доставлены `PostMessage(WM_KEYDOWN/WM_KEYUP)` с проверкой по кадру, клики — `mouse_event` без фокуса (оба способа подтверждены кадрами). Драйверы: `.scratch/tools/verify_112_live.ps1` ... `verify_112_live10.ps1`, выбор точки клика — `.scratch/tools/line112.py` (пиксели линии `#4f9bd9`).
- a. Обе линии обновляются на паузе — да. Кадры: `v01_helio_paused.png` → `v02_node.png` (клик по линии на паузе создал узел: плановая линия и подпись плана появились, diff 3669 px при замороженном времени), также `u02_node.png`; детерминизм паузы — `02_pause.png` == `03_pause_zoom.png` (0 px).
- b. Обе линии обновляются в полёте — да. Кадры: `05_flight_t0.png` → `06_flight_t1.png` (diff 15 302 px: корабль и обе линии сместились).
- c. Обе линии обновляются после принятого приказа — да. Кадры: `07_order_1..8.png` (баннер «Маршевый двигатель пущен (Space).» в `07_order_1/2.png`, далее непрерывное обновление линий, diff против полётного кадра растёт 7 517 → 15 645 px).
- d. Обе линии обновляются после правки узла — частично. Создание узла и обновление плановой линии подтверждено (см. a; кадры `v02_node.png`, `u02_node.png`). Перетаскивание узла недоставимо: три попытки drag (`mouse_event` down/move/up) дали 0 px (`h03` против `h02`, `h05` против `h04`) — приложение на переднем плане перехватывает жесты перетаскивания без реального фокуса; то же препятствие, что для `SendKeys`.
- e. «прогноз устарел» — только пока хвост достраивается. Семантика поколений верифицирована тестами (см. судьбу второго `Known_`-теста); отсутствие метки после достройки подтверждено сериями burst-кадров `h07_stale_1..12`, `t03_burst_1..24`, `v04_burst_1..40` — ни одной метки/приглушённой линии. Пометку «во время достройки» живое окно показать не может структурно: фоновая пересборка в этом сценарии занимает 8–20 мс (лог `src/KosmoBoy.App/bin/Debug/net10.0/logs/log-20261204-235608-531.txt`, `[forecast] duration_ms=... produce end rebuilt=True`, максимум 19,7 мс при 2528 produce) — меньше одного кадра (16,7 мс при 60 FPS), ни один отрисованный кадр не попадает в окно достройки. Заказ на паузе (`u03_order.png` → `u04_stale_16.png`) метки тоже не даёт: продюсер на замороженном симе достраивает хвост мгновенно, и публикация отвечает уже текущему поколению.
- f. После прожига баллистическая линия не отстаёт от разгона — да. Кадры `h07_stale_1.png`/`h08_complete.png`: зелёная стрелка Δv и обе линии стартуют от корабля в каждом кадре серии, отставания дуги нет (покрыто и тестами тикета 62).

**Точные команды.** Сборка: `export DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1; dotnet build KosmoBoy.sln -nodeReuse:false -m:1 -p:NuGetAudit=false`. Тесты: `tests/KosmoBoy.Sim.Tests/bin/Debug/net10.0/KosmoBoy.Sim.Tests.exe`. Headless: команды `README.txt` из `baseline-110` с выводом в `.scratch/shots/after-112/`. Публикация: `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/publish.ps1` (результат ниже).

**Публикация.** Стандартная команда без переключателей; результат: см. финальную строку ниже (заполняется при публикации).

**Отклонения и оставленное.** (1) живая проверка пункта e — «во время достройки» недостижима в реальном времени (см. выше), семантика покрыта тестами; (2) правка узла перетаскиванием недоставима без реального фокуса (п. d — частично); (3) клавиши доставлены `PostMessage` вместо `SendKeys` (передний план занят другим приложением), каждый эффект подтверждён кадром; (4) версия в `Directory.Build.props` не менялась. Код-ревью (две оси: стандарты `AGENTS.md` и спецификация по чек-листу приёмки) — замечание о ключе пересчёта сегментов задокументировано выше как осознанное ограничение; попытка усиления (идентичность первого узла) отклонена: `ShipPredictionNode` — структура.

**Результат публикации:** УСПЕХ — обе сборки подписаны (Valid), каталог `src/KosmoBoy.App/bin/Release/net10.0/publish` и `src/KosmoBoy.Cli/bin/Release/net10.0/publish` обновлены.
"""
text = text.rstrip() + answer
p.write_text(text, encoding="utf-8")
print("ok")
