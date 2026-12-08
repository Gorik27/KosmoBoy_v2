# 133. Ядро решает план узла целиком (K8, шаг 1)

Type: task
Status: resolved
Blocked by: 129

## Question

Собрать в ядре всё, что нужно, чтобы из узла манёвра (момент, Δv вдоль и поперёк) получить готовый план: рамку узла, мировой вектор Δv, орбиту после узла, оценку разворота и план приказов. Сегодня это собирает окно: `GameView.Node.BuildNodeContext` сам находит состояние корабля в точке узла, сам передаёт его ядру, сам считает вектор Δv, импульсную орбиту, цель разворота и план приказов. Ядру достаются только обрывки (`ResolveNodeFrame`, `EstimateTurnTimeSec`), а знание «что такое план узла» живёт в окне. Поведение игры не меняется; меняется то, где живёт правило.

### Что нужно знать о плане узла

- Узел манёвра в приложении — `NodePlan(TimeSec, DvAlongMS, DvPerpMS, Revolutions)` (`src/KosmoBoy.App/GameView.Node.cs`, около :110). Компоненты Δv заданы относительно скорости корабля в точке узла относительно тела рамки узла: вдоль скорости («плюс — по движению») и поперёк (`src/KosmoBoy.Sim/ManeuverNodeMath.cs`, около :323-325). Какое это тело и какой знак у поперечной компоненты — решают тикеты 137 и 138; здесь оба правила прежние.
- Баллистическая линия — `ShipPrediction` (`src/KosmoBoy.Sim/ShipPrediction.cs`): `Nodes` — узлы `ShipPredictionNode(GameTimeSec, State, RelativePositionM)` с полным состоянием корабля в гелиоцентрических координатах; `AnchorGameTimeSec`, `FrameBodyId`, `Generation`, `Segments`.
- Состояние корабля в момент линии умеет находить только приложение: `ForecastLineGeometry.TrySample(ForecastLine line, timeSec, BodySnapshot? frameBody, bool followsEphemeris, out MomentSample sample)` (`src/KosmoBoy.App/ForecastLineGeometry.cs`, около :97) — бинарный поиск соседних узлов (по `Segments`, иначе по всему списку), доля `fraction = span > 1e-9 ? … : 0`, линейная интерполяция мировых позиции и скорости, точка отрисовки по конвенции уровня вида. У `ShipPrediction` операции «состояние в момент» нет.
- `Simulation.ResolveNodeFrame(side, shipPositionAtNodeM, shipVelocityAtNodeMS, nodeGameTimeSec)` (`src/KosmoBoy.Sim/Simulation.cs`, около :983-1001) — тело рамки узла по доминирующему телу в точке (`_bodyCatalog.DominantBodyAt`), возвращает `NodeFrameInfo` (`src/KosmoBoy.Sim/NodeFrameInfo.cs`: `BodyId`, `BodyName`, `BodyRadiusM`, `RelativePositionM`, `RelativeVelocityMS`, `GravitationalParameterM3PerS2`). Положение и скорость в точке узла обязан подать вызывающий. Единственный вызывающий в игре — `GameView.Node.BuildNodeContext` (около :179); в тестах вызывается напрямую: `ManeuverNodeForecastTests` (около :130, :259), `NodePostOrbitTests` (около :111, :213).
- `Simulation.EstimateTurnTimeSec(side, targetAngleRad, targetAngularVelocityRadPerSec)` (около :816-826) — шов оценки разворота тикета 119.
- `ManeuverNodeMath` (`src/KosmoBoy.Sim/ManeuverNodeMath.cs`): `DvBasis`/`DvVector`/`ToAlongPerp` (около :295-314), `PresetPerpThresholdMS = 0.5` и `NodeIsPreset` (около :80-83), `BuildOrders` (около :327-350: округления Δv и времён 0,1, угла 1e-4; нулевая Δv — `null`) → `NodeBurnPlan`; `ElementsFromState` → `NodeOrbitElements`.

### Сегодня

Свёрено на HEAD f611bb9. `src/KosmoBoy.App/GameView.Node.cs`, `BuildNodeContext` (около :144-305):

| Шаг | Где | Как записано |
|---|---|---|
| Состояние корабля в точке узла | около :163-172 | `ForecastLineGeometry.TrySample(ForecastLine.From(ballistic), projectedTimeSec, anchorFrameBody, ForecastFollowsEphemeris, …)` |
| Рамка узла | около :176-184 | `_simulation.ResolveNodeFrame(_playerSide, sample.WorldPositionM, sample.WorldVelocityMS, node.TimeSec)` |
| Мировой вектор Δv | около :190 | `ManeuverNodeMath.DvVector(frame.RelativeVelocityMS, node.DvAlongMS, node.DvPerpMS)` |
| Импульсная орбита после узла | около :199-206 | `ElementsFromState(μ, RelativePositionM, RelativeVelocityMS + dvWorld, node.TimeSec)` |
| Орбита после узла из плановой линии или предпросмотра | около :216-246 | выбор источника по `_nodeInPlan`, `_shipPrediction`, `_nodePreviewPrediction` и совпадению `FrameBodyId` с баллистической линией |
| Оценка разворота | около :250-276 | цель контура: пресет — угол и угловая скорость относительной скорости, иначе угол вектора Δv; `_simulation.EstimateTurnTimeSec(…)` |
| План приказов | около :278-287 | `BuildOrders(…, Math.Max(_snapshot.GameTimeSec + 1, node.TimeSec - turnDurationSec))` |

Вызовы: `BuildNodeContext` — маркер узла, панель узла, призрак (через свой проход), «в план», предпросмотр узла. Тестов на `BuildNodeContext` нет (закрытый код `GameView`); формулы по отдельности покрыты `ManeuverNodeMathTests`, `NodeTurnEstimateParityTests`, `ManeuverNodeForecastTests`, `NodePostOrbitTests`.

### Что сделать

1. **Состояние корабля в момент линии — операция ядра.** У `ShipPrediction` (или в модуле ядра рядом с ним) появляется операция «найти соседние узлы вокруг момента и интерполировать мировые позицию и скорость»; бинарный поиск и интерполяция переезжают из `ForecastLineGeometry` в ядро. Модуль приложения оставляет себе точку отрисовки (конвенция уровня вида) и берёт мировую часть у ядра. Правило прежнее: по `Segments`, когда они есть, иначе по всему списку; момент вне линии — «нет»; тот же допуск на нулевой интервал.

2. **Ядро решает план узла.** Одна операция ядра: вход — сторона, баллистическая линия этой стороны (передаётся или берётся у кэша ядра — выбирает исполнитель), текущее игровое время (приложение передаёт время снимка, как сегодня), момент узла, Δv вдоль и поперёк; выход — рамка узла (`NodeFrameInfo`, тело — доминирующее в точке, как сегодня), мировой вектор Δv, импульсная орбита после узла, длительность разворота и план приказов (`NodeBurnPlan`). Момент вне линии — «нет»; нулевая Δv — план приказов «нет», остальное считается. Зажим «не раньше, чем через 1 с» для момента доворота живёт только здесь. Судьбу `ResolveNodeFrame` (оставить для тестов или сделать деталью операции) выбирает исполнитель; прямые тесты ядра (`ManeuverNodeForecastTests`, `NodePostOrbitTests`) остаются зелёными.

3. **Приложение пользуется ядром.** `BuildNodeContext` — вызов операции ядра плюс то, что принадлежит окну: экранная точка, выбор источника орбиты «после узла» (импульсная, плановая линия, предпросмотр — плановая линия и предпросмотр публикуются окном), период якоря. В `GameView.Node.cs` не остаётся вызова `ResolveNodeFrame` и собственной сборки плана приказов для контекста узла; правило рамки узла записано в ядре один раз.

4. **Тесты** (новый файл в `tests/KosmoBoy.Sim.Tests`), пишутся до перевода приложения:

   - операция ядра на синтетической линии: момент на узле линии → состояние этого узла; между узлами → линейная интерполяция; раньше первого и позже последнего узла → «нет»; линия с `Segments` и та же без них → одинаковый результат;
   - рамка узла — доминирующее тело в точке; мировой вектор Δv, импульсная орбита, длительность разворота и план приказов равны сегодняшним формулам (`ManeuverNodeMath`, `ManeuverTransitions.TurnTimeToTarget`) для нескольких узлов на круговой и эллиптической орбитах;
   - момент доворота: если разворот не успевает — ровно «сейчас + 1 с»;
   - паритет с приложением (по образцу `NodeTurnEstimateParityTests`): для одного набора входов контекст узла (`Frame`, `Plan`, `TurnDurationSec`) равен результату операции ядра;
   - `ForecastLineGeometryTests`: мировые позиция и скорость после переноса — прежние значения.

### Что не меняется

- Числа, которые получает окно: маркер, панель, призрак, «в план» и предпросмотр работают как раньше.
- Какое тело является рамкой узла (доминирующее в точке — тикет 137 меняет это правило) и знак поперечной компоненты (тикет 138).
- Подача и отзыв приказов узла (`CommitNodeToPlan`, `RemoveNode`), предпросмотр узла и его горизонт; формат `--node`; `NodePlan`; правило момента узла (тикет 128) и свежесть линии (тикет 129); типы ядра, кроме описанных в пунктах 1–2.

## Приёмка

- [ ] В ядре есть операция «состояние корабля в момент линии» (один бинарный поиск, одна интерполяция) и операция «решить план узла»; `ForecastLineGeometry` берёт мировую часть у ядра и сам ищет по узлам только для отрисовки и hit-test.
- [ ] `BuildNodeContext` не вызывает `ResolveNodeFrame` и не собирает план приказов сам: рамка, вектор Δv, импульсная орбита, разворот и план приходят из ядра одним вызовом.
- [ ] Тесты пункта 4 написаны до перевода приложения; полный набор зелёный прямым вызовом `tests\\KosmoBoy.Sim.Tests\\bin\\Debug\\net10.0\\KosmoBoy.Sim.Tests.exe`.
- [ ] Headless-кадры «до» и «после» совпадают попиксельно: три уровня вида (`--view ship`, `--view planet`, `--view helio`) и запуск без `--view`, режимы `--settle-prediction` и `--live-frames 60`, кадры с узлом (`--node`), кадры с маркерами сближения (`--target`, сценарии по `## Answer` тикета 103); отчёты тикета 117 (`.scratch/tools/evidence117.sh`) — побайтно. Эталоны «до» сняты до правок `src/` на HEAD после закрытия тикета 129; команды и каталоги — в `## Answer`.
- [ ] Живое окно по рецепту `docs/agents/ui-automation.md`, кадры в `.scratch/kosmo-boy/issues/frames/133/`: призрак и маркер узла на трёх уровнях, панель узла, «в план», пунктир предпросмотра — без отличий от «до».
- [ ] Сборка без предупреждений и ошибок; в песочнице — `DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1`, `-nodeReuse:false -m:1`, `-p:NuGetAudit=false`; один коммит; после закрытия — строка в `## Decisions so far` карты (`.scratch/kosmo-boy/map.md`), публикация сборки (`scripts\\publish.ps1`) и обновление графа кода по инструкции `AGENTS.md`.

## Answer

Реализовано по пунктам 1–4; поведение игры не менялось — изменилось только то, где живёт правило.

- **Пункт 1 — выборка состояния в ядре.** `ShipPredictionSampling` (`src/KosmoBoy.Sim/ShipPredictionSampling.cs`): `TryNodesAroundMoment` (один бинарный поиск: по сегментам, когда есть, иначе по всему списку; момент вне линии — false; допуск нулевого интервала прежний), `InterpolateState` (одна интерполяция мировых позиции и скорости) и `TrySampleState`. `ForecastLineGeometry.TryNodesAroundMoment` — делегация в ядро; `TrySample` берёт мировую часть из `InterpolateState`, точку отрисовки и hit-test ищет сам (`SpeedAt` и `TryProjectPointer` остались на собственном поиске — это отрисовка и hit-test).
- **Пункт 2 — операция «решить план узла».** `Simulation.ResolveNodePlan(side, ballistic, nowGameTimeSec, nodeGameTimeSec, dvAlongMS, dvPerpMS)` (`src/KosmoBoy.Sim/Simulation.cs:986-1082`) → `NodePlanSolution(Frame, DvWorldMS, PostElements, TurnDurationSec, Plan)` (`src/KosmoBoy.Sim/NodePlanSolution.cs`). Рамка — доминирующее тело в точке (правило прежнее, тикет 137), знак поперечной компоненты прежний (тикет 138); формула цели разворота, оценка `EstimateTurnTimeSec` и план `BuildOrders` — те же. Зажим «доворот не раньше, чем через 1 с» теперь только здесь. `ResolveNodeFrame` оставлен публичным (прямые тесты зелёные). Решения исполнителя: баллистическая линия передаётся аргументом (не из кэша ядра); зажим «узел позади якоря линии — состояние якоря» (тикет 81) переехал в операцию вместе с выборкой — иначе узел позади якоря стал бы «вне линии», поведение изменилось бы.
- **Пункт 3 — приложение пользуется ядром.** `BuildNodeContext` (`src/KosmoBoy.App/GameView.Node.cs:176-194`) — вызов `ResolveNodePlan` плюс то, что принадлежит окну: точка отрисовки (`ForecastLineGeometry.TrySample`), выбор источника орбиты «после узла» (плановая линия / предпросмотр / импульсная), период якоря. Вызовов `ResolveNodeFrame` и собственной сборки плана приказов в `GameView.Node.cs` нет.
- **Пункт 4 — тесты до перевода приложения.** Новый `tests/KosmoBoy.Sim.Tests/NodePlanResolutionTests.cs` (12 тестов): выборка на синтетической линии (на узле / между узлами / вне линии / с сегментами и без — одинаковый результат); паритет с формулой окна (`AppFormula`) на круговой и эллиптической орбитах, 6 строк (пресеты, поперечная, торможение); рамка — доминирующее тело; нулевая Δv — план «нет», остальное считается; момент вне линии — «нет»; зажим разворота ровно «сейчас + 1 с» (корабль без гиродина, оценка +∞). `ForecastLineGeometryTests` прежние — мировые позиция и скорость после переноса закреплены теми же числами.

**Мир прежний.** Headless-кадры: `frames123.sh` → `.scratch/shots/frames-133-after/` против эталона HEAD тикета 132 (`.scratch/shots/frames-132-after/`) — 10/11 PNG побайтно равны; `live-planet.png` разслился, но повторные прогоны того же бинарника и `git stash`-прогон на HEAD дают оба хеша — недетерминизм живой ветки, не правка (прецедент — тикет 132, `live-ship.png`). Отчёты тикета 117 (`evidence117.sh` → `.scratch/shots/evidence-133-after/`) побайтно равны эталону тикета 132, 12/12 exit=0. Живое окно: `.scratch/kosmo-boy/issues/frames/133/{before,after}/` (эталоны «до» — опубликованная сборка HEAD 5c89dc9), один и тот же пакет шагов драйвера `live129_run.ps1`: призрак, узел с панелью, пунктир предпросмотра (Δv 90 м/с, перицентр 237 км / апоцентр 389 км), «в план», маркер на планетном и гелиоцентрическом уровнях — без отличий от «до»; подробности и команды — `frames/133/README.md`.

**Тесты:** 815/815 зелёных прямым вызовом `tests\KosmoBoy.Sim.Tests\bin\Debug\net10.0\KosmoBoy.Sim.Tests.exe` (+14 в `NodePlanResolutionTests`: 4 факта выборки, 6 строк теории паритета, рамка, нулевая Δv, момент вне линии, зажим разворота). Сборка без предупреждений и ошибок.
