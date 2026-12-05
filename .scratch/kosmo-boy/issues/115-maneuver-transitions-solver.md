# 115. Общий решатель переходов маневра — мир переключён, прогноз при своей копии

Type: task
Status: resolved
Blocked by: 114

## Question

Сделать в ядре один решатель переходов фаз манёвра и следующего события манёвра — `ManeuverTransitions` (статический класс, `src/KosmoBoy.Sim/ManeuverTransitions.cs`) — и перевести на него мир: `Simulation.HandleManeuverBoundaries`, ветки манёвра в `Simulation.NextInternalEventTime` и `Simulation.BeginTurn` становятся тонкой надстройкой, которая превращает результат решателя в события журнала.

Прогноз этим тикетом не переводится: `ShipForecastBuilder.AdvanceManeuverBoundary` и `NextManeuverEventSec` остаются как есть. Так применяется схема «сначала расширить — потом сжать» (expand–contract): новая форма добавляется рядом со старой, вызывающие переводятся, затем старая удаляется (тикет 116), и сборка остаётся зелёной на каждом шаге.

Поведение для вызывающих не меняется: состояние мира побитово прежнее, тесты тикета 114 зелёные без правок.

## Контекст

- Сегодня переходы (Waiting → Turning → Holding → Burning, предупреждение `AutopilotLate`) и «следующее событие манёвра» написаны дважды — в мире и в прогнозе — с расхождениями, зафиксированными тикетом 114: пересчёт плана при начале разворота есть только у мира, допуск — `TimeEpsilon` против литерала `1e-9`, guard'ы планировщика — `> TimeEpsilon` против `> 0`. Общий только предикат выравнивания `BurnGuidance.IsAlignedToManeuver` (ADR 0005, `docs/adr/0005-burn-attitude-guidance.md`).
- Правилом решателя становится правило мира: оно — исполнение, с которым прогноз обязан совпадать (ADR 0005: «иначе прогноз разошёлся бы с исполнением на отлётном прожиге»).
- События журнала — тексты `AttitudeTurnStarted`, `BurnStarted`, `AutopilotLate` — часть интерфейса мира для `KosmoBoy.App` (журнал, `Warnings`) и `KosmoBoy.Cli` (отчёт); тесты (`CollisionTests`) и `DeterminismTests` опираются на них. Тексты не меняются.

## Технические указания

- Решатель — две функции, точные сигнатуры выбирает исполнитель:
  - переход на границе: аргументы — манёвр, состояние корабля, модель, цель наведения (`BurnGuidance`), время границы, допуск; результат — обновлённая запись `ShipManeuver` (фаза, `StartTimeSec`, `TurnStartTimeSec`, `WarnedLate`), перечень происшедших на этой границе переходов (начало разворота, завершение разворота, начало прожига, предупреждение «не успевает») и величины, нужные миру для событий (оценка времени разворота, плановое начало прожига);
  - следующее событие манёвра: аргументы — манёвр, состояние, модель, время границы, допуск; результат — время или +∞; правило мира с guard'ами `> TimeEpsilon` становится единственным.
- Пересчёт плана при Waiting → Turning (`PlanTurn` по текущему состоянию) и переход сразу в `Holding` при нулевой оценке разворота живут в решателе. Выравнивание проверяется только через `BurnGuidance.IsAlignedToManeuver`.
- Допуск — параметр решателя; мир передаёт `TimeEpsilon`. Порог «опоздал» `1e-6` из `BeginTurn` либо остаётся в мире (он относится к предупреждению, а не к фазе), либо переезжает в решатель без изменения значения; выбор записывается в `## Answer`.
- Мир сохраняет: события журнала с прежними текстами, семантику `WarnedLate` и `HasDeadline`, приоритет ручного поворота, `ApplyManeuverAtBoundary`. `NextInternalEventTime` сохраняет приказы, будильники программ и событие топлива ручного двигателя — только ветки манёвра зовут решатель.
- Копия прогноза не трогается, включая её литералы `1e-9`.
- Завершение внутри шага (отсечка по Δv, исчерпание топлива или ресурса — `ShipDynamics`) и отмена (`Maneuver = null`) — не граничные переходы, вне тикета.
- Публичные сигнатуры `Simulation` для `KosmoBoy.App`, `KosmoBoy.Cli` и тестов не меняются.

## Приёмка

- [x] Тесты тикета 114 зелёные без правок, включая `Known_` — расхождения не изменились (копия прогноза та же).
- [x] Мир побитово прежний: `DeterminismTests` зелёные; прогон `KosmoBoy.Cli` не менее чем трёх сценариев с манёврами (отложенный прожиг, prograde-прожиг, ironman) даёт те же хеши состояния и отчёты, что сборка до тикета (команды и хеши — в `## Answer`).
- [x] В `Simulation.cs` ручного switch'а по фазам в `HandleManeuverBoundaries` и в ветках манёвра `NextInternalEventTime` не осталось: переходы и времена событий приходят только из `ManeuverTransitions`. `ShipForecastBuilder.cs` не изменён.
- [x] TDD на новом шве: табличные юнит-тесты `ManeuverTransitions` (каждая фаза × условие → результат) написаны до реализации.
- [x] Headless-кадр с манёвром (`--settle-prediction` с поданным планом или `--node` по рецепту тикета 90) совпадает с кадром до тикета пиксельно, кроме показаний часов.
- [x] Тесты зелёные прямым вызовом `tests\KosmoBoy.Sim.Tests\bin\Debug\net10.0\KosmoBoy.Sim.Tests.exe`; сборка в песочнице с `DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1`, `-nodeReuse:false -m:1`, `-p:NuGetAudit=false`; один коммит; после закрытия — публикация сборки (`scripts\publish.ps1`).

## Answer

**Что сделано.** Новый `src/KosmoBoy.Sim/ManeuverTransitions.cs` — статический класс, единая машина фаз мира (решатель, solver). Мир переведён на него: `Simulation.HandleManeuverBoundaries` — цикл «решить → напечатать события → записать маневр», `Simulation.BeginTurn` — вызов `StartTurn` и события, ветка манёвра в `Simulation.NextInternalEventTime` — `Math.Min(next, ManeuverTransitions.NextEventSec(…))`; приватный `Simulation.PlanTurn` удалён, `BuildManeuver` зовёт `ManeuverTransitions.PlanTurn`. Присваиваний `Phase =` в `Simulation.cs` не осталось, кроме `BuildManeuver`, создающего новый манёвр. События журнала (`EmitManeuverTransitions`) — те же тексты и порядок: на старте разворота `AutopilotLate` → `AttitudeTurnStarted`; на каскаде — начало разворота, `BurnStarted`, `AutopilotLate` о незавершённом развороте. `ApplyManeuverAtBoundary` не менялся (только старт разворота, без каскада, с живой целью — манёвр уже Turning). `ShipForecastBuilder.cs` не изменён. Комментарий `BurnGuidance.IsAlignedToManeuver` называет машину мира `ManeuverTransitions` вместо `Simulation.HandleManeuverBoundaries` (правка только комментария). Публичные сигнатуры `Simulation` не менялись.

**Сигнатуры решателя.** `internal static class ManeuverTransitions`; `internal enum [Flags] ManeuverTransition { None, TurnStarted = 1, TurnCompleted = 2, BurnStarted = 4, LateAtTurnStart = 8, LateAtBurnStart = 16 }`; `internal sealed record ManeuverTransitionResult { ShipManeuver Maneuver; ManeuverTransition Transitions; double TurnTimeSec; double PlannedStartTimeSec }`.
- `(double TurnTimeSec, double StartTimeSec) PlanTurn(ShipState state, ShipModel model, BurnGuidance target, double orderTimeSec, double boundaryTimeSec)` — план разворота по текущей массе (бывший `Simulation.PlanTurn`).
- `ManeuverTransitionResult StartTurn(ShipManeuver maneuver, ShipState state, ShipModel model, BurnGuidance guidance, double boundaryTimeSec)` — только старт разворота: пересчёт плана, сдвиг начала прожига, предупреждение `LateAtTurnStart`, нулевая оценка → Holding.
- `ManeuverTransitionResult Advance(ShipManeuver maneuver, ShipState state, ShipModel model, BurnGuidance guidance, double boundaryTimeSec, double timeEpsilonSec)` — граница шага с каскадом Waiting → Turning → Holding → Burning (через `StartTurn`); без переходов возвращает тот же экземпляр манёвра и `None`.
- `double NextEventSec(ShipManeuver maneuver, ShipState state, ShipModel model, double boundaryTimeSec, double timeEpsilonSec)` — ближайшее событие манёвра или +∞; правило с допусками `> timeEpsilonSec` — единственное в мире.

Допуск — параметр решателя, мир передаёт `TimeEpsilon`. `TurnTimeSec` — оценка разворота для текста `AttitudeTurnStarted`; `PlannedStartTimeSec` — плановое начало прожига с пересчёта на старте разворота для текста `AutopilotLate` о развороте (мир и раньше печатал начало из плана, а не поле после каскада; значения совпадают — после старта с ненулевой оценкой каскад `StartTimeSec` не переписывает, — теперь инвариант явный).

**Порог 1e-6.** Переехал в решатель без изменения значения: `ManeuverTransitions.LateThresholdSec = 1e-6`; решатель сам ставит `WarnedLate` и возвращает `LateAtTurnStart`. Значение зафиксировано тестом `Late_threshold_is_pinned_at_one_microsecond` и строками таблицы 5e-7 / 2e-6 с.

**Почему четыре функции, а не две.** Тикет оставляет миру `ApplyManeuverAtBoundary` — старт разворота без каскада (после него `Snapshot`/`PredictShip` между `Submit` и `AdvanceTo` читают состояние) — и `BuildManeuver` с планом разворота. `Advance` и `NextEventSec` — две функции тикета; `StartTurn` и `PlanTurn` — их составные части, которые мир вызывает и отдельно; дублирования логики между ними нет.

**Улики «до»** (`.scratch/shots/baseline-115`, команды в README.txt; сняты на HEAD 46b93ae до правок `src/`). Сценарий `content/scenarios/ship-korvet.json`, зерно 1, сборка `dotnet build KosmoBoy.sln` с флагами песочницы; все коды возврата 0.
- Отложенный прожиг: `kosmoboy-cli.exe content/scenarios/ship-korvet.json --burn 1000 --burn-at 600 --until 1800 --checkpoint 600 --checkpoint 1000 --nologs` — 600 с `b548d854437a90d4`, 1000 с `a84d500b6c36d14d`, 1800 с `900415ff78724a0c`.
- Prograde-прожиг из ADR 0005: `… --burn 3500 --until 3600 --checkpoint 1000 --checkpoint 3600 --nologs` — 1000 с `5d2f91a31183dd3e`, 3600 с `77d78222bea7b09d`.
- Retrograde: `… --burn 1000 --burn-preset retrograde --until 1200 --checkpoint 600 --nologs` — 600 с `21bf1a6db9dee29e`, 1200 с `8a20391566baccbc`.
- Время приказа короче разворота (`AutopilotLate`): `… --burn 1000 --burn-at 10 --until 600 --checkpoint 10 --checkpoint 600 --nologs` — 10 с `964833ca52675ff4`, 600 с `c1b13bfa392e105e`.
- Ironman (`AttitudeInertiaDivisor = 1`): у `KosmoBoy.Cli` нет ключа ironman, а парсер `--screenshot` отвергает `--ironman` («screenshot: Unknown option '--ironman'.», код 2), поэтому снято зондом `.scratch/tools/maneuverprobe115` — тот же поток, что `CliRunner`, с явной конфигурацией симуляции; зонд с делителем 100 даёт вывод, побайтно равный `kosmoboy-cli.exe` с теми же аргументами (проверка зонда). Отложенный prograde 1000 м/с на 600 с: 600 с `22b19d6e5bb8f10d`, 1000 с `c09acecfc848cf7c`, 1800 с `17ca571792e388e6`; prograde 3500 м/с: 1000 с `f7b70f6c1a16aee6`, 3600 с `6d653484760e3610`; retrograde 1000 м/с: 600 с `831e05839b2ccf04`, 1200 с `ee1662719ecd7ffc`; время приказа 10 с: 10 с `46759aecf7f2cd2a`, 600 с `a8e16339b2c0eeb7`.

**Улики «после»** (`.scratch/shots/after-115`; обе папки снимает `bash .scratch/tools/evidence115.sh <каталог>`): все 12 отчётов (4 консольных, 4 ironman, 4 проверки зонда) побайтно равны «до» (`cmp`, sha256 файлов — в README), все коды возврата 0.

**Headless-кадр.** `--settle-prediction` и `--live-frames 60` с приказом burn prograde 5000 м/с (команды тикетов 110–112, в README baseline-115): оба кадра побайтно равны «до» (SHA256 `066a8c97c6375e04f5aeb44a01c5e9afba1c8dc714720804d73d6d7a8239e299`, 84598 байт), в том числе внутри маски часов (`diff111.py`: `inside_mask=0 outside_mask=0`; `diff112.py`: `diff=0 bbox=None`).

**Тесты.** TDD на шве: `tests/KosmoBoy.Sim.Tests/ManeuverTransitionsTests.cs` (65 случаев) написан до реализации (заглушка с сигнатурами — 62 из 63 красных; после реализации зелёные; по замечанию ревью добавлены строки Burning и Holding-с-предупреждением). Таблицы: `PlanTurn` 11 + ironman, `StartTurn` 10, `Advance` 25, `NextEventSec` 15 + допуск-параметр, порог. Тикет 114: 95/95 без правок, включая `Known_`; `DeterminismTests` 5/5. Весь набор: 660/660 (до работы 595). Сборка: 0 ошибок, 0 предупреждений. Команды: `DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1 dotnet build KosmoBoy.sln -nodeReuse:false -m:1 -p:NuGetAudit=false`; `tests/KosmoBoy.Sim.Tests/bin/Debug/net10.0/KosmoBoy.Sim.Tests.exe` (класс — `-class "KosmoBoy.Sim.Tests.ManeuverTransitionsTests" -noColor`).

**Ревью (code-review, две оси).** Стандарты: жёстких нарушений нет; исправлено — комментарии «с прежними текстами», «как раньше», «по-прежнему», «тот же литерал, что был в BeginTurn» переписаны как описание текущего состояния; «решатель» при первом употреблении получил английский вариант (solver), «зажигание» → «начало прожига» (глоссарий), «дедлайн» → «время приказа» / «срок»; флаг `LateAtIgnition` переименован в `LateAtBurnStart` (одно понятие с `BurnStarted`); тесты переименованы по схеме «метод_сценарий_результат», общая проверка полей плана вынесена в `AssertPlanFields`, время по топливу и Δv считается в одном месте; комментарий `BurnGuidance.cs` обновлён. Спека: соответствие подтверждено; замечание о неявном инварианте (мир печатал `StartTimeSec` после каскада) закрыто полем `PlannedStartTimeSec`; добавлена строка «Burning: ничего не происходит». Оставлено тикету 116: комментарий `ShipForecastBuilder.AdvanceManeuverBoundary` всё ещё называет машину мира `Simulation.HandleManeuverBoundaries` — файл этим тикетом трогать нельзя.
