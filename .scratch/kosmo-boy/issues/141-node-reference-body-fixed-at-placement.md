# 141. Тело отсчёта узла — фиксация при постановке и ручной выбор

Type: task
Status: resolved
Blocked by: —

## Question

Тело отсчёта узла (node reference body — тело, относительно скорости которого задаются компоненты Δv «вдоль» и «наружу» и от которого отсчитывается «наружу»; в панели — строка «относительно: <тело>») сегодня ядро берёт у баллистической линии при каждом расчёте: `Simulation.ResolveNodePlan` передаёт `frameBodyId: ballistic.FrameBodyId` (`src/KosmoBoy.Sim/Simulation.cs:1068-1070`), а линию тело даёт правило тела рамки уровня вида. Следствие: смена уровня вида (`D1`/`D2`/`D3`) или смена якоря планетного уровня меняет тело отсчёта уже поставленного узла — компоненты Δv, пунктир предпросмотра и оценка разворота перескакивают, например, с Земли на Солнце без всякого действия игрока. Сейчас это записано как намеренное поведение тикета 137: ADR 0006 (`docs/adr/0006-node-reference-body-frame-rule.md:13`, `:22`) и `CONTEXT.md:94`.

Требуется:

1. Тело отсчёта узла фиксируется в момент постановки узла и дальше само не меняется — ни от смены уровня вида, ни от смены якоря планетного уровня, ни от перестройки линии.
2. Игрок выбирает тело отсчёта вручную в панели узла. Варианты — те же тела, которые правило тела рамки даёт уровням вида; перечень не захардкожен и наследует любые изменения правила.
3. Смена тела отсчёта не меняет манёвр: мировой вектор Δv сохраняется, пересчитываются только числа компонент, предпросмотр не прыгает.

### Что нужно знать

- **Правило тела рамки уровня вида** — `LevelFitMath.ForecastFrameBodyId(ViewLevel level, IReadOnlyList<BodySnapshot> bodies, ShipSnapshot? ship, string? previousBodyId)` (`src/KosmoBoy.App/LevelFitMath.cs:28-37`): корабельный уровень с кораблём — ближайшее к кораблю тело; планетный с кораблём — якорь планетного уровня; гелиоцентрический — звезда; без своего корабля в корабельном и планетном уровнях — `null` (правило тела не называет, линию строит якорное правило ядра). Перечень уровней — `ViewLevel { Ship, Planet, Heliocentric }` (`src/KosmoBoy.App/ViewLevel.cs:4-9`).
- **Состояние рамки вида** держит `ForecastFrameBody` (`src/KosmoBoy.App/ForecastFrameBody.cs:42-82`): `EnterLevel` применяет правило при входе в уровень, `CoreFrameBodyId(bodies, ship)` отдаёт зафиксированное тело или `null`. С этим значением ядро строит баллистическую линию (`src/KosmoBoy.App/GameView.cs:1349`, `:1358`); тело, которым линия реально пользуется, — `ShipPrediction.FrameBodyId`.
- **Решение плана узла** — `Simulation.ResolveNodePlan(SideId side, ShipPrediction ballistic, double nowGameTimeSec, double nodeGameTimeSec, double dvAlongMS, double dvPerpMS)` (`src/KosmoBoy.Sim/Simulation.cs:1045-1154`): выборка состояния корабля в момент узла, рамка через `ResolveNodeFrame(side, positionM, velocityMS, nodeGameTimeSec, frameBodyId)` (`:991-1025`; известный идентификатор — это тело, `null` — доминирующее тело в точке узла), мировой вектор Δv, импульсная орбита после узла (тело элементов — доминирующее тело в точке узла либо звезда, тикет 140, `:1084-1107`), оценка разворота, план приказов. Результат — `NodePlanSolution(Frame, DvWorldMS, PostElements, ElementsBodyId, TurnDurationSec, Plan)` (`src/KosmoBoy.Sim/NodePlanSolution.cs:17-23`).
- **Рамка узла** — `NodeFrameInfo` (`src/KosmoBoy.Sim/NodeFrameInfo.cs:16-29`): `BodyId`, `BodyName`, `BodyRadiusM`, `RelativePositionM`, `RelativeVelocityMS`, `GravitationalParameterM3PerS2`. Компоненты ↔ мировой вектор: `ManeuverNodeMath.DvVector(frame, dvAlong, dvPerp)` (`src/KosmoBoy.Sim/ManeuverNodeMath.cs:316-320`) и `ManeuverNodeMath.ToAlongPerp(frame, dvWorldMS)` (`:323-328`).
- **Приказы плана** несут тело отсчёта аргументом `frame_body_id`: `SubmitNodePlan` берёт его из `solution.Frame.BodyId` для обоих приказов — доворота и прожига (`src/KosmoBoy.Sim/Simulation.cs:1188-1221`); неизвестный идентификатор ядро отвергает как ошибку аргумента. Виртуальный манёвр предпросмотра получает то же тело: `NodePreviewParameters.Build` → `BuildNodePreviewManeuver(..., frameBodyId: solution.Frame.BodyId)` (`src/KosmoBoy.App/NodePreviewParameters.cs:67-73`). Рамка рисования линий — другая сущность: `NodePreviewRequest.FrameBodyId` = `_forecastFrame.CoreFrameBodyId(Bodies, OwnShip)` (`src/KosmoBoy.App/GameView.Node.cs:1073`) — тело уровня вида, от тела отсчёта узла не зависит.
- **Состояние узла в окне** — `private sealed record NodePlan(double TimeSec, double DvAlongMS, double DvPerpMS, int Revolutions)` (`src/KosmoBoy.App/GameView.Node.cs:110`). Узел ставит `CreateNodeAt` (`:656-670`), контекст кадра строит `BuildNodeContext` (`:143-269`; вызов `ResolveNodePlan` — `:178-184`, без тела рамки). Квант Δv — `NodeDvStepMS = 5` (`:33`).
- **Орбита «после узла»** (апсиды, период): `BuildNodeContext` берёт её из финального участка численного прогноза — плановой линии или пунктира — через `NodePostOrbit.FromPlannedFinalSegment(prediction, mu, nodeTimeSec)` (`src/KosmoBoy.App/NodePostOrbit.cs:32-56`): относительное положение — из прогноза (оно относительно тела рамки линии), μ приложение передаёт от рамки узла — `frame.GravitationalParameterM3PerS2` (`GameView.Node.cs:226`, `:238`) — при оговорке `numericSegmentUsable = elementsBodyId == ballistic.FrameBodyId` (`:214`). Пока тело отсчёта узла равно телу рамки линии, μ рамки узла — это μ тела элементов. Когда тела разные (этот тикет), туда попадает μ другого тела.
- **Панель узла** рисуется в `DrawNodePanel` (`src/KosmoBoy.App/GameView.Node.cs:1641-1800`); строка тела — `Text(context, $"относительно: {ctx.Frame.BodyName}", …)` (`:1667`). `GameView` — `internal sealed partial class GameView : Control` (`src/KosmoBoy.App/GameView.cs:28`); игровая клавиатура обрабатывается в `OnKeyDown` (`:675`); дочерних элементов Avalonia у `GameView` сейчас нет, вся панель — отрисовка.
- **Headless-узел** — `--node <json>` (`src/KosmoBoy.App/ScreenshotArgs.cs:106-117`) читается в `TrySetupHeadlessNode` (`GameView.Node.cs:946-994`): поля `time_sec`, `dv_along_m_s`, `dv_perp_m_s`, `in_plan`; панель узла в headless закрыта (`_nodeEditingOpen = false`, `:985`).
- **Относительно выбранного тела уже считаются** (меняются вместе с телом — это ожидаемо): пресет «круговая» (`ManeuverNodeMath.PresetCircular(ctx.Frame)`), масштаб ручек Δv (`NodeDeltaVPerPx`, `GameView.Node.cs:274-275`), оценка разворота и направление «по движению» пресетных узлов (`Simulation.cs:1119-1141`).

### Решение (дизайн утверждён, исполнителю не выбирать)

1. **Фиксация при постановке.** Состояние узла хранит тело отсчёта: `NodePlan` получает поле `FrameBodyId` (тип `string?`). `CreateNodeAt` записывает туда тело рамки баллистической линии, по которой поставлен узел (`_shipBallisticPrediction.FrameBodyId`) — это и есть тело, которое правило тела рамки дало текущему уровню вида. Если у линии тело не названо (якорное правило ядра, `FrameBodyId == null`), тело отсчёта фиксируется по первому решённому плану узла: `solution.Frame.BodyId` записывается в узел один раз, без роста ревизии узла. Дальше тело отсчёта меняется только вручную (п. 3).
2. **Ядро получает тело узла аргументом.** `Simulation.ResolveNodePlan` получает необязательный параметр `string? frameBodyId = null`: `null` — прежнее поведение (тело рамки линии), иначе — указанное тело (неизвестное — доминирующее, как в `ResolveNodeFrame`). Окно всегда передаёт тело узла. `SubmitNodePlan` не меняется: тело отсчёта по-прежнему уходит в `frame_body_id` обоих приказов — теперь это тело узла, а не линии.
3. **Ручной выбор.** Строка «относительно: …» панели заменяется выпадающим списком (`ComboBox` Avalonia), выбранное значение — тело отсчёта узла. Варианты строят функцией без состояния окна: для каждого значения `ViewLevel` вызывается `LevelFitMath.ForecastFrameBodyId(level, Bodies, OwnShip, previousBodyId: null)`, `null` пропускается, повторы снимаются с сохранением порядка (корабельный → планетный → гелиоцентрический); текущее тело узла, если оно в перечень не попало, добавляется последним — список всегда показывает текущее значение. Подпись варианта — имя тела из снимка (`SnapshotBodySearch.ById(Bodies, id)?.Name ?? id`). Текст в список вводить нельзя (только выбор). Список работает только при `ctx.Editable` (фаза `Waiting` для узла в плане, любой — для узла вне плана); иначе заблокирован.
4. **Смена тела не меняет манёвр.** Мировой вектор Δv сохраняется: `dvWorld = ctx.Solution.DvWorldMS`; компоненты в базисе нового тела даёт ядро (п. 5) — `ToAlongPerp(newFrame, dvWorld)` — и округляются к действующему кванту Δv (`NodeDvStepMS`). Расхождение мирового вектора после смены — не больше одного кванта по каждой компоненте; пунктир и маркеры апсид остаются на месте. Для узла в плане смена тела — обычная правка: применяется и записывается кнопкой «обновить» (кнопка панели с подписью `_nodeInPlan ? "обновить" : "в план"`, `GameView.Node.cs:1786-1791`), в приказы уходит новое `frame_body_id`.
5. **Операция ядра для пересчёта компонент.** Новая операция `Simulation.RebaseNodeDeltaV(SideId side, ShipPrediction ballistic, double nodeGameTimeSec, Vec2 dvWorldMS, string? frameBodyId)` → `NodeFrameRebase(NodeFrameInfo Frame, double DvAlongMS, double DvPerpMS)` либо `null` (состояние в момент узла не выбирается — те же условия, что в `ResolveNodePlan`). Внутри — та же выборка состояния и тот же `ResolveNodeFrame`, затем `ManeuverNodeMath.ToAlongPerp`; компоненты возвращаются без округления. Окно не выбирает состояние корабля в момент узла само.
6. **μ тела элементов — из решения ядра.** `NodePlanSolution` получает поле `ElementsGravitationalParameterM3PerS2` — μ тела, в котором посчитаны `PostElements` (кандидата по тикету 140 либо звезды). Окно передаёт его в `NodePostOrbit.FromPlannedFinalSegment` вместо `frame.GravitationalParameterM3PerS2`; условия использования численного участка (`numericSegmentUsable`, совпадение рамок прогноза и линии) не меняются.
7. **Элементы управления — настоящие элементы Avalonia** поверх нарисованной панели (не имитация отрисовкой): выпадающий список занимает строку тела в прямоугольнике панели. Способ размещения (дочерние элементы `GameView` или панель-хост поверх него) — на усмотрение исполнителя; требования:
   - клики по элементу не доходят до логики карты (не ставят узел, не начинают перетаскивание панели);
   - пока элемент или его раскрытый список держит фокус, игровые клавиши не действуют: `GameView.OnKeyDown` не обрабатывает ни привязки `Keymap`, ни `Escape` (их получает элемент); после выбора значения фокус возвращается карте;
   - при закрытой панели, без узла и в headless-кадрах без панели элемент в визуальном дереве отсутствует (или невидим и не получает фокус);
   - элемент следует за прямоугольником панели (перетаскивание, сворачивание в полоску, пресеты раскладок `F5/F6/F7`).
8. **Headless `--node`** получает необязательные поля: `frame_body_id` (строка; тело, отсутствующее в снимке — ошибка аргумента `Node field 'frame_body_id' must name a known body.`; поле отсутствует — как в живом окне) и `panel` (`true` — панель узла открыта в кадре: `_nodeEditingOpen = true`).

Обоснование: тело отсчёта — свойство манёвра, а не вида. Игрок строит манёвр относительно того тела, относительно которого думает; переключить уровень вида, чтобы посмотреть систему целиком, не должно переписывать уже настроенный манёвр. Варианты перечня берутся у правила тела рамки, потому что вторая копия правила в коде узла недопустима (ADR 0006: правило уже менялось — тикеты 92, 122, 126, 132).

### Что сделать

1. **Ядро** (`src/KosmoBoy.Sim`):
   - `Simulation.ResolveNodePlan` — параметр `string? frameBodyId = null` (уходит в `ResolveNodeFrame` вместо `ballistic.FrameBodyId`); обновить doc-комментарий (`<param name="frameBodyId">`).
   - `Simulation.RebaseNodeDeltaV` и запись `NodeFrameRebase` (рядом с `NodeFrameInfo.cs` или в `NodePlanSolution.cs`).
   - `NodePlanSolution.ElementsGravitationalParameterM3PerS2` (позиционный параметр; обновить сборки записи в `ResolveNodePlan` и в `tests/KosmoBoy.Sim.Tests/NodePreviewParametersTests.cs:72`, `:155`).
2. **Приложение** (`src/KosmoBoy.App`):
   - `NodePlan.FrameBodyId`; `CreateNodeAt`, `TrySetupHeadlessNode`, фиксация по первому решённому плану (п. 1 решения).
   - `BuildNodeContext`: `ResolveNodePlan(..., frameBodyId: node.FrameBodyId)`; в оба вызова `NodePostOrbit.FromPlannedFinalSegment` — `ctx.Solution.ElementsGravitationalParameterM3PerS2`.
   - Функция перечня вариантов — `internal static` без состояния окна (уровни → тела, снятие повторов, добавление текущего), рядом с `ForecastFrameBody` либо в `GameView.Node.cs`.
   - Выпадающий список в панели (`DrawNodePanel`, строка `:1667`). Смена тела: `RebaseNodeDeltaV` → компоненты → округление к `NodeDvStepMS` → `_node = node with { FrameBodyId, DvAlongMS, DvPerpMS }` → `BumpNodeRevision()`; баннер `Узел: тело отсчёта — <имя тела>.` (`ShowNodeBanner`, `GameView.Node.cs:674`; в журнал не пишется).
   - Клавиатура и фокус — по п. 7 решения.
   - Headless: поля `frame_body_id`, `panel` (`TrySetupHeadlessNode`, doc-комментарий `:940-945`).
3. **Документы**:
   - ADR 0006 (`docs/adr/0006-node-reference-body-frame-rule.md`) — датированное дополнение (дата, тикет 141): утверждения «пока узел редактируется, ручки и компоненты Δv следуют текущему телу рамки линии: смена уровня вида пересчитывает компоненты» (`:13`) и «смена уровня вида при редактируемом узле пересчитывает его компоненты Δv в новом теле» (`:22`) заменяются: тело отсчёта узла фиксируется при постановке (тело рамки линии в этот момент), выбирается вручную из вариантов правила тела рамки, смена тела сохраняет мировой вектор Δv; приказы по-прежнему фиксируют тело аргументом `frame_body_id`. Обоснование и альтернативы — прежние.
   - `CONTEXT.md`: статья «Тело отсчёта узла» (`:93-95`) — новое правило; статья «Тело рамки прогноза» (`:98`, последнее предложение) — «…становится телом отсчёта узла при его постановке»; статья пресета «план узла» (`:533`, «всегда подаёт тело отсчёта — тело рамки линии») — «…тело отсчёта узла».
   - `docs/ui-controls.md`, раздел «Узел манёвра» (`:59-65`): в описание панели (`:61`) добавить — «выпадающий список „относительно“ — тело отсчёта узла: задаётся при постановке узла, меняется вручную; варианты — тела уровней вида; смена тела пересчитывает компоненты Δv, не меняя манёвра».
4. **Тесты** (`tests/KosmoBoy.Sim.Tests`; проект видит `internal`-типы приложения — пример `NodePreviewParametersTests`):
   - `ResolveNodePlan` с `frameBodyId` другого тела: `Frame.BodyId` равно ему, `DvWorldMS` равно `DvVector(frame, dvAlongMS, dvPerpMS)` этой рамки; без параметра — прежний результат (существующие тесты не меняются).
   - `SubmitNodePlan` для плана с явно заданным телом: `frame_body_id` обоих приказов — это тело (дополнить `FrameBodyOrderTests`).
   - `RebaseNodeDeltaV`: компоненты в теле A → мировой вектор → компоненты в теле B → мировой вектор снова (`DvVector(frameB, …)`) совпадает с исходным с точностью 1e-9; рамка B та же, что даёт `ResolveNodePlan` с телом B; вне линии — `null`.
   - `ElementsGravitationalParameterM3PerS2` равно μ `ElementsBodyId` в обоих случаях тикета 140 (замкнутая орбита вокруг доминирующего тела; звезда).
   - Функция перечня вариантов: порядок и снятие повторов, `null`-уровни пропущены, текущее тело добавлено, когда его нет в перечне.

### Изменения поведения — преднамеренные

- Смена уровня вида и смена якоря планетного уровня больше не меняют тело отсчёта поставленного узла (отмена соответствующих утверждений ADR 0006).
- Панель узла: вместо текста «относительно: …» — выпадающий список.
- Пресет «круговая», масштаб ручек Δv, оценка разворота и направление «по движению» пресетных узлов считаются относительно выбранного тела отсчёта (прежде — относительно тела рамки линии, т. е. уровня вида).
- Headless `--node` с неизвестным `frame_body_id` — ошибка запуска.

### Что не меняется

- Рамка рисования линий и стрелки скорости — по-прежнему уровень вида (`ForecastFrameBody`, правило `LevelFitMath.ForecastFrameBodyId`); сама линия и её тело рамки.
- Тело орбиты «после узла» — доминирующее тело в точке узла либо звезда (тикет 140).
- `frame_body_id` в приказах и исполнение манёвра (ADR 0006: ядро берёт тело из приказа, без тела — доминирующее тело).
- Правила редактируемости узла, кнопки «в план»/«обновить»/«убрать», политика журнала, положение и вид маркера узла.

## Критерии приёмки

- [ ] Узел, поставленный в планетном уровне (тело отсчёта — Земля), после перехода в гелиоцентрический уровень сохраняет тело отсчёта: список показывает Землю, компоненты Δv и пунктир прежние. Headless-кадры `--node` с `frame_body_id: "earth"` при `--view planet` и `--view helio` (`panel: true`) — панель со списком «Земля», пунктир и апсиды в одной точке.
- [ ] Смена тела в списке (Земля → Солнце) меняет только числа компонент; пунктир и маркеры апсид на месте (живое окно; в тесте — расхождение мирового вектора не больше кванта).
- [ ] «круговая» строит круговую орбиту вокруг выбранного тела.
- [ ] Пока список или его раскрытый перечень в фокусе, клавиши игры не действуют (`P`, `,`, `Escape`); после выбора значения фокус у карты, клавиши работают.
- [ ] Узел в плане: смена тела отсчёта и «обновить» — в обоих приказах `frame_body_id` новое тело (тест ядра), плановая линия не прыгает.
- [ ] Кадры `.scratch/tools/frames*.sh` без `--node` — побайтно равны эталонам; кадры с `--node` без `frame_body_id` — побайтно прежние (кроме известного недетерминизма `live-*`); кадры «до»/«после» нового поведения — в `.scratch/kosmo-boy/issues/frames/141/` с рецептом в README.
- [ ] Тесты пункта 4 добавлены; полный набор зелёный прямым вызовом `tests/KosmoBoy.Sim.Tests/bin/Debug/net10.0/KosmoBoy.Sim.Tests.exe`.
- [ ] Живое окно проверено по `docs/agents/ui-automation.md` (кадры в `frames/141/`).
- [ ] Сборка без предупреждений и ошибок (`DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1`, `-nodeReuse:false -m:1`, `-p:NuGetAudit=false`); один коммит; после закрытия — строка в `## Decisions so far` карты, публикация (`scripts\\publish.ps1`), обновление графа кода по `AGENTS.md`.

## Answer

Сделано по решению без отступлений.

- **Ядро** (`src/KosmoBoy.Sim`): `Simulation.ResolveNodePlan` — параметр `string? frameBodyId = null` (уходит в `ResolveNodeFrame`, null — прежнее поведение); новая `Simulation.RebaseNodeDeltaV(side, ballistic, nodeGameTimeSec, dvWorldMS, frameBodyId)` → `NodeFrameRebase(Frame, DvAlongMS, DvPerpMS)` (запись в `NodePlanSolution.cs`; без округления, null вне линии); `NodePlanSolution.ElementsGravitationalParameterM3PerS2` — μ тела элементов; преамбула выборки вынесена в `TryResolveNodeFrameAtNode`.
- **Приложение** (`src/KosmoBoy.App`): `NodePlan.FrameBodyId`; `CreateNodeAt` фиксирует тело рамки линии, при null — по первому решённому плану без роста ревизии; `BuildNodeContext` передаёт тело узла и `ElementsGravitationalParameterM3PerS2` в оба вызова `NodePostOrbit.FromPlannedFinalSegment`; перечень вариантов — `internal static GameView.NodeFrameBodyChoices` (уровни корабельный → планетный → гелиоцентрический, `LevelFitMath.ForecastFrameBodyId`, повторы сняты, текущее тело добавлено последним); ComboBox Avalonia на Canvas-оверлее (`GameView.NodeOverlayHost`, MainWindow оборачивает карту в Panel), следует за прямоугольником панели, клики не доходят до карты, при фокусе игровые клавиши и `Escape` не действуют, после выбора фокус возвращается карте; смена тела — `RebaseNodeDeltaV` → округление к `NodeDvStepMS` → баннер «Узел: тело отсчёта — <имя>.»; headless `--node` — поля `frame_body_id` (неизвестное тело — ошибка `Node field 'frame_body_id' must name a known body.`, exit 2) и `panel`; в headless-кадрах строка «относительно» рисуется текстом (оверлей не подключён к дереву).
- **Документы**: ADR 0006 — датированное дополнение тикета 141; `CONTEXT.md` — «Тело отсчёта узла», «Тело рамки», пресет «план узла»; `docs/ui-controls.md` — панель узла со списком «относительно».
- **Тесты**: новый `tests/KosmoBoy.Sim.Tests/NodeReferenceBodyTests.cs` (15 тестов: явное тело, прежний результат без параметра, μ элементов в обоих случаях тикета 140, round-trip `RebaseNodeDeltaV` 1e-9, null вне линии, округлённый дрейф ≤ кванта, перечень вариантов), `FrameBodyOrderTests` — `frame_body_id` нового тела в обоих приказах, `NodePreviewParametersTests` дополнен μ. Полный набор 864/844→**864/864 зелёных** прямым вызовом `KosmoBoy.Sim.Tests.exe`; сборка без предупреждений.
- **Кадры**: `frames141.sh`; полный набор без `--node` побайтно равен эталону тикета 140, `--node` без `frame_body_id` — побайтно прежний, `after-node50-earth-planet.png` == `before-node50-planet.png`, `check-node-sun-helio.png` == `before-node50-helio.png` (рецепт и сводка — `frames/141/README.md`). Живое окно (`.scratch/tools/live141.ps1`, `live141b.ps1`, `live141c.ps1` по `docs/agents/ui-automation.md`): постановка узла на планетном — «Земля»; выбор «Солнце» — баннер, пунктир на месте; гелиоцентрический уровень — тело отсчёта сохранено; «P»/«,» при открытом перечне не действуют, «Escape» закрывает перечень, после выбора «.» работает (множитель 2.0); «круговая» при теле «Солнце» — Δv 6500 м/с (масштаб круговой скорости вокруг Солнца).

Примечание: для пакета `Avalonia.Themes.Fluent` (список ComboBox) потребовался разовый доступ к сети при restore — согласовано с заказчиком в ходе работы.
