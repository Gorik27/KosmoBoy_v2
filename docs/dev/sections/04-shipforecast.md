# 4. Прогноз траектории корабля (ShipForecast)

Раздел описывает скользящий прогноз траектории корабля (rolling forecast): линию будущего
движения корабля на карте, которая каждый кадр начинается с текущего показанного состояния и
доращивается до горизонта по частям.

**Термины.** *Якорь (anchor)* — момент и показанное состояние корабля, от которых линия
начинается. *Покрытие (coverage)* — до какого момента кэш действительно посчитан
(`CoveredUntilGameTimeSec`). *Горизонт (horizon)* — запрошенный конец прогноза (секунды).
*Поколение (generation)* — номер версии траектории стороны; приказ, меняющий траекторию,
увеличивает поколение. *Тело рамки (frame body)* — тело, в системе отсчёта которого рисуется
линия (по умолчанию — доминирующее тело в точке корабля либо звезда при гиперболическом уходе;
с тикетом 59 — ещё и явное тело рамки от интерфейса: по уровню вида, см. ниже). Прогноз
интегрирует полную динамику корабля (`ShipDynamics`), а не только полёт по инерции: уже
запланированный маневр — ожидание, разворот корпуса, удержание и прожиг маршевого двигателя с
расходом топлива — входит в линию, как и ручное управление. Баллистическая линия — исключение
(тикет 62): её якорное состояние стрипается до чистого coast (см. `StripPlannedOrders`), поэтому
она показывает свободный полёт из текущей позиции, скорости и массы, без продолжения тяги.
Единицы: время — секунды (`...Sec`), расстояния — метры (`...M`),
скорости — м/с (`...MS`).

### `src/KosmoBoy.Sim/ShipForecastBuilder.cs`

**Роль.** Строитель прогноза (`internal sealed`): создаёт кэш, продлевает его интегрированием
полной динамики корабля (`ShipDynamics`) вместе с маневром, скользит к текущему моменту, меняет
тело рамки. Правило шага и динамика те же, что у фактического прогона мира, — прогноз и
реальность обязаны совпадать (тикет 48). Перед каждым шагом маневр переводится на новую фазу
(ожидание → разворот → удержание → прожиг) той же логикой, что и у мира на границе шага
(`Simulation.HandleManeuverBoundaries`), поэтому линия прогноза совпадает с траекторией, которой
корабль действительно полетит после принятого приказа. Зависимости конструктора (`StepRule`, `GravityField`,
`StarSystemDefinition`, `IEphemeris`, `ephemerisOffsetSec`,
`Func<EventBody, double, BodyState> bodyStateAt`, `SimulationConfig`) неизменяемы после
постройки — строитель можно передавать в фоновый поток.

- `public ShipForecastCache StartCache(ShipState startState, double anchorGameTimeSec,
  SideId side, string? approachBodyId, int generation)` — кэш с одним якорным узлом; покрытие
  равно якорю, `CompleteGeneration = generation`.
- `public void Extend(ShipForecastCache cache, ShipModel model, double horizonEndGameTimeSec,
  EventBody? approachBody, int? stepBudget, double? wallClockBudgetSec, Func<double>? wallClockSec)`
  — продлевает кэш от последнего узла до горизонта. Бюджет вызова двоякий: *бюджет шагов*
  (`stepBudget`, потолок шагов — консоль и тесты) и *бюджет секунд реального времени*
  (`wallClockBudgetSec`; часы передаёт вызывающий через `wallClockSec` — функцию монотонных
  секунд, ядро своих часов не имеет). Исчерпание любого бюджета обрывает хвост со стопом
  `PredictionStop.StepBudget`; дозревание продолжается следующим вызовом: замыкание линии
  зависит от процессорных секунд, а не от ускорения игрового времени; часы проверяются после
  сделанного шага, поэтому вызов продвигает хвост хотя бы на шаг. Сетка шагов от бюджета не
  зависит (шаг у горизонта обрезается по горизонту), поэтому продление кусками совпадает с
  полным расчётом. Оба бюджета `null` — полный прогон без часов. Каждый шаг: сначала маневр
  переводится на фазу границы (`AdvanceManeuverBoundary`), затем шаг ограничивается правилом
  `StepRule`, горизонтом, ближайшей сменой фазы маневра (`NextManeuverEventSec` — например,
  конец прожига по `BurnTimeForDeltaVMS` или момент исчерпания топлива), квантом
  `AttitudeQuantumSec` при довороте корпуса автопилотом (если есть RCS-топливо) и квантом ручного
  управления (`ShipDynamics.ApplyManualStepQuantum`, тикет 48); сам шаг делает
  `ShipDynamics.Step` — тяга, расход топлива и ручное управление входят в линию. При заданном
  `approachBody` на каждом шаге ищется минимальное сближение той же функцией, что у пробного
  тела (`ClosestApproachEvent.Find`); пробы внутри шага идут той же динамикой корабля с
  запланированным маневром. Событие дробит шаг (состояние доводится до момента события тем же
  `ShipDynamics.Step`, узел ставится в момент события) и добавляет `PredictedEvent` с
  `Kind = PredictedEventKind.ClosestApproach`; повтор в пределах `EventToleranceSec`
  отбрасывается.
- `public void Slide(ShipForecastCache cache, ShipState displayedState, double anchorGameTimeSec)`
  — скольжение к текущему моменту: прошедшие узлы и события выбрасываются одним `RemoveRange`
  (не `RemoveAt(0)` по одному: на 200 000 узлов кадр тонул в сдвигах массива, тикет 42); первым
  узлом становится показанное состояние — на якоре линия обязана совпадать с тем, что видит
  игрок; если всё прошлое выброшено, покрытие переносится на якорь.
- `public void RebaseFrameBody(ShipForecastCache cache, EventBody frameBody)` — смена тела
  рамки: относительные положения узлов пересчитываются по эфемеридам на время каждого узла,
  без переинтегрирования (тикет 59).
- `internal EventBody ChooseFrameBody(ShipState shipState, double gameTimeSec)` — физический
  выбор по умолчанию (headless, консоль, тесты — когда явное тело не задано): доминирующее
  тело (правило общее с `DominantBodySearch`); при
  неотрицательной удельной энергии корабля относительно него (гиперболический уход, тикет 52)
  возвращается звезда (`EphemerisIndex: null`), иначе линия выглядела бы спиралью. `null` не
  возвращается.
- `internal EventBody ResolveBody(string? bodyId)` — тело карты по идентификатору (используется
  и для тела сближения, и для явного тела рамки, тикет 59): звезда — с
  `EphemerisIndex: null`, неизвестный идентификатор — `ArgumentException`.

Приватные помощники: `RelativePosition(Vec2, EventBody, double)` — положение узла относительно
тела рамки по эфемеридам на время узла; `static ShipState
AdvanceManeuverBoundary(ShipState, ShipModel, double)` — перевод маневра на фазу границы шага
(ожидание → разворот → удержание → прожиг для `ManeuverKind.Burn`; события и предупреждения
прогнозу не нужны); `static double NextManeuverEventSec(ShipState, ShipModel, double)` —
ближайшая смена фазы маневра (начало разворота, конец разворота/удержания для прожига, конец
прожига по `BurnTimeForDeltaVMS` или исчерпание топлива по `MainPropellantKg` и
`MainMassFlowKgPerSecAt`); дальше шаг дробить незачем, `+∞` — событий нет.

### `src/KosmoBoy.Sim/ShipForecastJob.cs`

**Роль.** Задание на прогноз, снятое с мира одним моментом на потоке интерфейса
(`Simulation.CaptureShipForecastJob`, тикет 52), и фоновый производитель. Задание неизменяемо
и потокобезопасно: `ShipState` — record, зависимости после постройки не меняются.

**`public sealed class ShipForecastJob`**: `internal ShipForecastBuilder Builder`,
`internal ShipModel Model`, `internal EventBody? ApproachBody` (тело сближения; `null` — события
не ищутся), `public SideId Side`, `public ShipState ShipState`, `public double
AnchorGameTimeSec`, `public double HorizonEndGameTimeSec`, `public string? ApproachBodyId`,
`public int Generation`, `public string AnchorStateHash` (хеш состояния мира), `public double?
WallClockBudgetSec`, `public Func<double>? WallClockSec` (бюджет и часы; с бюджетом линия
публикуется частями, первый кадр не ждёт полного прогона, тикет 56), `internal EventBody?
FrameBody` — явное тело рамки задания (тикет 59; интерфейс кладёт тело по уровню вида,
`null` — ядро применяет `ChooseFrameBody`).

**`public sealed class ShipForecastProducer`** — один экземпляр на один поток; держит
собственный кэш (кэши `Simulation` трогать нельзя: приказы срезают их хвосты на потоке
интерфейса).

`public ShipPrediction Produce(ShipForecastJob job)`:
1. Сменились `Side`, `ApproachBodyId` или `Generation`, либо изменился режим тяги в состоянии
   якоря (`IsThrustActive`: прожиг в фазе `Burning` или ручной двигатель с дросселем), либо для
   баллистического задания с последней постройки кэша изменилась масса (тягой или заправкой) и
   скорость якоря ушла от скорости той постройки более чем на `RebuildDeltaVMs = 0.5` м/с —
   пересборка через `StartCache`; иначе — `Slide` к якорю задания. Триггер тяги — тикет 61
   (он работает для расчётной линии: состояние якоря баллистической стрипнуто, и по нему тяга
   всегда неактивна). Триггер Δv — тикет 62, только для баллистической линии: её дуга — coast
   из скорости якоря, и пока прожиг накапливает Δv сверх допуска, кэш пересобирается с якоря,
   иначе скользящая дуга отставала бы от фактического разгона корабля. Расчётная линия скользит
   правомерно — её кэш интегрирует маневр целиком. Условие «изменилась масса» (`TotalFillKg`
   состояния) обязательно: масса меняется только тягой и заправкой, а в чистой гравитации
   дрейф скорости перестраивал бы кэш каждый кадр на любом ускорении времени.
2. Тело рамки: `job.FrameBody ?? job.Builder.ChooseFrameBody(job.ShipState, job.AnchorGameTimeSec)`
   + `RebaseFrameBody` — без переинтегрирования (тикет 59: рамка следует за уровнем вида;
   `null` в задании — прежнее физическое правило для headless/консоли/тестов).
3. Если покрытие не достаёт до горизонта — `Extend` с бюджетом секунд задания.
4. Полное покрытие (`>= horizon - TimeEpsilonValue`) обновляет `CompleteGeneration`; неполное
   отвечает поколению последнего полного покрытия.
5. Срез узлов и событий по горизонту: укорочение горизонта (зум) не переинтегрирует линию,
   наружные узлы остаются в кэше.
6. Публикация: без продления и при том же срезе (пауза) и том же теле рамки возвращается
   прежний экземпляр прогноза без новых массивов (сравнение рамки — тикет 59: смена рамки
   меняет содержимое узлов, прежний экземпляр возвращать нельзя); иначе — полная копия узлов
   (результат пересекает границу потоков и обязан быть неизменяемым) плюс
   `Segments = PredictionSegment.Build(...)`.

### `src/KosmoBoy.Sim/ShipForecastCache.cs`

**Роль.** Кэш скользящего прогноза (`internal sealed`, тикет 40): посчитанные узлы и события от
якоря до покрытия; каждый вызов `Simulation.PredictShip` скользит кэшем и продлевает от
последнего узла, пересчёт с нуля не нужен.

- `public required SideId Side { get; init; }` — сторона; часть ключа кэша.
- `public required string? ApproachBodyId { get; init; }` — тело сближения; часть ключа кэша.
- `public required EventBody FrameBody { get; set; }` — тело карты, на которое выровнены узлы
  (тикет 59; смена — `RebaseFrameBody`).
- `public List<ShipPredictionNode> Nodes { get; }` — узлы по возрастанию времени; первый — якорь,
  последний — край покрытия.
- `public List<PredictedEvent> Events { get; }` — события по возрастанию времени.
- `public double CoveredUntilGameTimeSec { get; set; }` — покрытие: край последнего узла.
- `public double LastHorizonEndGameTimeSec { get; set; }` — конец горизонта последнего запроса.
- `public int CompleteGeneration { get; set; }` — поколение, при котором покрытие в последний раз
  достигало горизонта; пока отстаёт от текущего — хвост недостроен.
- `public PredictionStop LastStop { get; set; } = PredictionStop.ReachedHorizon;` — итог
  последнего продления.
- `public int LastStepCount { get; set; }` — шаги последнего продления.

### `src/KosmoBoy.Sim/ShipForecastNodeView.cs`

**Роль.** Срез узлов кэша без копирования (`internal sealed`, тикет 42): при пределе 200 000
шагов массив-снимок стоил бы ~50 МБ мусора на кадр. `ShipForecastNodeView(
IReadOnlyList<ShipPredictionNode> source, int count) : IReadOnlyList<ShipPredictionNode>`
отдаёт первые `count` узлов по индексу: `Count => Math.Min(count, source.Count)`; индексатор
проверяет границы; оба перечислителя идут по первым `Count` узлам. Допустимо, так как кэш
мутирует только в момент следующего `PredictShip`, а снимок живёт один кадр.

### `src/KosmoBoy.Sim/ShipPrediction.cs`

**Роль.** Публичные типы опубликованного прогноза.

- `public readonly record struct ShipPredictionNode(double GameTimeSec, ShipState State,
  Vec2 RelativePositionM)` — узел: игровой момент, полное состояние (панелям нужны запасы и
  маневр) и положение относительно тела рамки.
- `public readonly record struct PredictionSegment(int StartIndex, int NodeCount,
  double StartTimeSec, double EndTimeSec, Vec2 MinRelativeM, Vec2 MaxRelativeM)` — блок узлов
  с габаритом (тикет 56); `public const int NodeCountPerSegment = 256`; `public static
  PredictionSegment[] Build(IReadOnlyList<ShipPredictionNode> nodes, int nodeCount)` разбивает
  узлы на блоки; габарит не зависит от камеры и от сдвига тела рамки (кадр добавляет позицию
  рамки к min/max).
- `public sealed record ShipPrediction`: `AnchorGameTimeSec`, `AnchorStateHash`,
  `HorizonEndGameTimeSec`, `ComputedUntilGameTimeSec` (до какого момента посчитано),
  `PredictionStop Stop`, `int StepCount`, `Nodes`, `Segments`, `Events` (пусто, если тело
  сближения не задано), `ApproachBodyId`, `FrameBodyId`, `Side`, `Generation` (меньше текущего
  в `WorldSnapshot.TrajectoryGenerations` — линия помечается «прогноз устарел»); `public bool
  IsTruncated => Stop == PredictionStop.StepLimit`.

### `src/KosmoBoy.Sim/ClosestApproachEvent.cs`

**Роль.** Событийная функция минимального сближения, общая для пробного тела и корабля
(`internal static`): `g(t) = (Δr · Δv) / |Δr|` — скорость изменения расстояния до тела; смена
знака с минуса на плюс означает минимальное сближение.

Константы: `private const int SamplesPerStep = 8` — интервалов между пробами внутри шага
(9 проб); `private const double MinimumDipRelative = 1e-10` — впадина меньше этой доли
расстояния считается численным шумом (почти постоянное расстояние, например круговая орбита).

Метод `public static ClosestApproach? Find(ProbeState startState, double startTimeSec,
ProbeState endState, double endTimeSec, EventBody body, Func<EventBody, double, BodyState>
bodyStateAt, Func<ProbeState, double, double, ProbeState> propagate, double toleranceSec)`.
Шаг дробится под событие, а не проверяется «попало ли событие в границы шага» — при шаге в часы
события проскакивали бы. Пробы берутся тем же шагом от начала шага через `propagate` (проба —
не интерполяция; у корабля это `ShipDynamics` с запланированным маневром); пара соседних проб со
сменой знака `g` ограничивает корень; квадратичная оценка вершины и проверка `IsVisibleDip`
отсекают шум; затем деление пополам `Bisect` до `toleranceSec`. Событие на конце шага
возвращается на границе (`endTimeSec`), у начала — не возвращается; нечисловые значения
(`!double.IsFinite`) дают `null`.

Вложенный тип `internal readonly record struct ClosestApproach(double GameTimeSec, ProbeState
State, double DistanceM)`. Приватные помощники: `SampleStep`, `IsVisibleDip`, `Bisect`
(правая граница — момент события), `Evaluate` (при нулевом расстоянии `rate = 0`).

**Инварианты.** Пробы и деление пополам используют один и тот же `propagate`; корень получает
узел кэша (`Extend` доводит состояние до события той же динамикой) — узлы и события согласованы;
дубликаты событий в пределах `EventToleranceSec` отфильтрованы; продление кусками по узлам
совпадает с полным прогоном; полнота фиксируется поколением (`CompleteGeneration`).

### Связи

- **От:** `Simulation` (`PredictShip`, `CaptureShipForecastJob`, `SlideShipForecastCache`,
  `TimeEpsilonValue`), `ShipDynamics` (`Step`, `ApplyManualStepQuantum`), `StepRule`,
  `GravityField`, `StarSystemDefinition`, `IEphemeris`, `EventBody`, `BodyState`, `ShipState`,
  `ShipModel`, `SideId`, `SimulationConfig` (`PredictionMaxStepCount`, `AttitudeQuantumSec`,
  `MinimumStepSec`, `ManualThrottleRatePerSec`, `EventToleranceSec`), `DominantBodySearch`,
  `OrbitPropagator`, `PredictedEvent`/`PredictedEventKind`, `PredictionStop`, `ProbeState`,
  `Vec2`, `WorldSnapshot.TrajectoryGenerations`, `GameView.UpdateShipPrediction`; тесты
  `tests/KosmoBoy.Sim.Tests/ShipPredictionTests.cs`.
- **В:** карта и панели потребляют `ShipPrediction`, сегменты и события; фоновый поток —
  `ShipForecastProducer`.
