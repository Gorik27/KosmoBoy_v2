# 124. Каталог тел ядра: один поиск тела по идентификатору и одно место свёртки «звезда или планета» (K6, шаг 1)

Type: task
Status: resolved
Blocked by: —

## Question

Заменить в `src/KosmoBoy.Sim` четыре копии развёртки «идентификатор тела → звезда или планета» и шесть вызовов поиска доминирующего тела с вручную собранными аргументами одним модулем — каталогом тел карты. Мир остаётся побитово прежним; меняются только тексты исключений о неизвестном теле и результат `Simulation.BodyStateAtTime` для идентификатора звезды (раздел «Изменения поведения — преднамеренные»).

### Что нужно знать о телах карты в ядре

- Карта — `StarSystemDefinition`: звезда (`Star`, покоится в начале координат) и список тел `Bodies`, движущихся по эфемеридам `IEphemeris.StateAt(index, ephemerisTime)`. Эфемеридное время — игровое время плюс сдвиг `ephemerisOffsetSec`; конструктор `Simulation` передаёт карту, эфемериды и сдвиг строителю корабельного прогноза `ShipForecastBuilder`, тот хранит их в собственных полях (`src/KosmoBoy.Sim/ShipForecastBuilder.cs:24-26`, `:43`). Единственное место, где строитель создаётся, — `src/KosmoBoy.Sim/Simulation.cs:207`.
- Клиенты ядра называют тело строкой-идентификатором: тело рамки прогноза (`frameBodyId`), тело сближения (`approachBodyId`), тело орбиты (`ShipOrbitRelativeTo`), тело в момент времени (`BodyStateAtTime`). Внутри ядра тело разворачивается в `EventBody(Id, Name, EphemerisIndex)` (`src/KosmoBoy.Sim/EventBody.cs`): у звезды индекс эфемерид отсутствует, у планеты есть. Состояние тела на игровой момент даёт `Simulation.BodyStateAt(EventBody, gameTimeSec)` (`src/KosmoBoy.Sim/Simulation.cs:2800-2803`): звезда — покой в начале координат, планеты — эфемериды. Этой функцией уже пользуются оба строителя прогноза (делегаты в `Simulation.cs:206`, `:213`).
- Доминирующее тело — тело с наибольшим гравитационным ускорением μ/r² в точке на момент, в худшем случае звезда. Ищет `DominantBodySearch.Find(system, ephemeris, ephemerisOffsetSec, positionM, gameTimeSec)` (`src/KosmoBoy.Sim/DominantBodySearch.cs:25-59`); результат — `DominantBodyChoice(Id, Name, EphemerisIndex, State, GravitationalParameter)`.
- Правило проекта: тексты ошибок в программе — на английском (`AGENTS.md`).

### Сегодня

Свёрено на HEAD c59e6ca.

Развёртка «идентификатор → звезда или планета» написана четыре раза, с тремя разными исходами для неизвестного идентификатора:

| Где | Результат | Неизвестный идентификатор |
|---|---|---|
| `Simulation.ResolveBody` (`src/KosmoBoy.Sim/Simulation.cs:2774-2797`) | `EventBody?`; идентификатор `null` → `null` | `ArgumentException` с русским текстом `Тело «{bodyId}» не найдено в карте «{_system.Id}».` |
| `ShipForecastBuilder.ResolveFrameBody` (`src/KosmoBoy.Sim/ShipForecastBuilder.cs:474-492`) | `EventBody` | `ArgumentException("Forecast frame body not found: {frameBodyId}.")` |
| `Simulation.ShipOrbitRelativeTo` (`src/KosmoBoy.Sim/Simulation.cs:1197-1234`) | орбита корабля относительно тела | `ArgumentException("Unknown body id '{bodyId}'.")` |
| `Simulation.BodyStateAtTime` (`src/KosmoBoy.Sim/Simulation.cs:1240-1253`) | `BodyState?` | `null` |

- Вызовы `ResolveBody`: `CaptureShipForecastJobCore` (`Simulation.cs:925`, `:934`), `PredictShipCore` (`:1080`), `PredictCore` (`:2742`). Вызовы `ResolveFrameBody`: `ShipForecastBuilder.StartCache` (`ShipForecastBuilder.cs:65`), `PredictShipCore` (`Simulation.cs:1111`).
- `BodyStateAtTime` перебирает только `Bodies` и не знает звезду: для идентификатора звезды она возвращает `null`, хотя звезда в карте есть, — это противоречит собственному комментарию «null — тела с таким id в карте нет». Тест `ShipForecastFrameRelativeTests` обходит пробел вручную — для звезды подставляет начало координат (`tests/KosmoBoy.Sim.Tests/ShipForecastFrameRelativeTests.cs:54`); `GameView.MarkerProto.MarkerTargetWorld` (`src/KosmoBoy.App/GameView.MarkerProto.cs:401-413`) при `null` молча не строит позицию маркера.
- `ShipOrbitRelativeTo` не пользуется `BodyStateAt` — содержит собственную ветку «звезда или планета» при построении относительного состояния.
- Шесть вызовов `DominantBodySearch.Find` с вручную собранной тройкой `_system, _ephemeris, _ephemerisOffsetSec`: `Simulation.ResolveNodeFrame` (`Simulation.cs:988`), `ClosedOrbitPeriodSecForState` (`:1267`), `BurnGuidanceFor` (`:2178`), `DominantBody` (`:3195`); `ShipForecastBuilder.ChooseFrameBody` (`ShipForecastBuilder.cs:465`), `LiveGuidance` (`:534`). `ChooseFrameBody` затем снова сворачивает результат в `EventBody` (`:467`); `ResolveNodeFrame` третьим способом берёт радиус тела — по индексу эфемерид из `Bodies`, иначе у `Star` (`Simulation.cs:989-991`).
- Тесты, которые фиксируют нынешнее поведение: `ShipOrbitRelativeToTests` (`tests/KosmoBoy.Sim.Tests/ShipOrbitRelativeToTests.cs:20`, `:31`, `:44`, `:51-57` — тип исключения, без текста), `ShipForecastFrameRelativeTests.Unknown_frame_body_id_throws` (`tests/KosmoBoy.Sim.Tests/ShipForecastFrameRelativeTests.cs:240-246` — начало текста `Forecast frame body not found`), `WarpTests.cs:46-47` (`DominantBodyAt`). Русский текст и текст `Unknown body id` не проверяет ни один тест и ни один файл `content/`.

### Что сделать

1. **Модуль каталога тел** в `src/KosmoBoy.Sim` (имя и размещение выбирает исполнитель; ориентир — `DominantBodySearch`). Владеет картой, эфемеридами и сдвигом времени; создаётся в конструкторе `Simulation` и передаётся `ShipForecastBuilder` вместо трёх полей. Доступность — как у `DominantBodySearch` (`internal`; тесты видят внутренние типы ядра через `InternalsVisibleTo`). Операции (названия выбирает исполнитель):

   - поиск без ошибки: идентификатор → тело; идентификатор `null` — тела нет; неизвестный идентификатор — тела нет (`null`);
   - обязательный поиск: идентификатор → тело; неизвестный идентификатор — `ArgumentException` (тип прежний) с единым сообщением на английском, в тексте — идентификатор тела и идентификатор карты;
   - состояние тела на игровой момент: звезда — покой в начале координат, планеты — эфемериды со сдвигом времени (перенос `Simulation.BodyStateAt`);
   - доминирующее тело в точке на момент (перенос `DominantBodySearch.Find`; тип `DominantBodyChoice` сохраняется);
   - при необходимости — радиус тела (для `ResolveNodeFrame`).

2. **Удаление копий.** `Simulation.ResolveBody` и `ShipForecastBuilder.ResolveFrameBody` удаляются; `ShipOrbitRelativeTo` и `BodyStateAtTime` ищут тело и берут его состояние у каталога — собственной ветки про звезду в них больше нет. `ChooseFrameBody`, `LiveGuidance`, `DominantBody`, `BurnGuidanceFor`, `ClosedOrbitPeriodSecForState`, `ResolveNodeFrame` спрашивают доминирующее тело у каталога. После правки тройка «карта, эфемериды, сдвиг времени» собирается вручную для поиска доминирующего тела только внутри каталога.

3. **Тесты** (сначала тесты каталога, затем перевод вызовов; новый файл в `tests/KosmoBoy.Sim.Tests`):

   - обязательный поиск: звезда → `EventBody` без индекса эфемерид; планета → с индексом; неизвестный идентификатор → `ArgumentException`, текст латиницей и содержит идентификатор тела;
   - поиск без ошибки: `null` → `null`; неизвестный идентификатор → `null`;
   - состояние: звезда в любой момент — покой в начале координат; положение планеты на текущий игровой момент совпадает с `PositionM` её `BodySnapshot` в `WorldSnapshot`;
   - доминирующее тело: у планеты — планета, у звезды — звезда; для набора точек совпадает с `Simulation.DominantBodyAt`;
   - `BodyStateAtTime`: планета — состояние, звезда — покой (новое поведение), неизвестный идентификатор — `null`;
   - `ShipOrbitRelativeTo`: прежние тесты без изменений; неизвестный идентификатор — `ArgumentException` с единым текстом; `ShipForecastFrameRelativeTests.Unknown_frame_body_id_throws` обновляется под единое сообщение.

### Изменения поведения — преднамеренные

- Неизвестное тело в обязательном поиске: три разных текста (один русский) заменяются одним английским.
- `Simulation.BodyStateAtTime` для идентификатора звезды возвращает состояние покоящейся звезды вместо `null`.

### Что не меняется

- Мир побитово прежний: каталог только читает.
- Сигнатуры публичных методов `Simulation` для приложения, консоли и тестов: шесть точек входа прогноза, `ShipOrbitRelativeTo`, `BodyStateAtTime`, `DominantBodyAt`, `ResolveNodeFrame`, `Predict`.
- Типы `EventBody`, `DominantBodyChoice`, `DominantBodyInfo`; `CONTEXT.md`.

## Приёмка

- [ ] В `src/KosmoBoy.Sim` нет методов `ResolveBody`, `ResolveFrameBody` и собственных веток «звезда или планета» в `ShipOrbitRelativeTo` и `BodyStateAtTime`; все шесть бывших вызовов `DominantBodySearch.Find` идут через каталог.
- [ ] Три обязательных поиска бросают `ArgumentException` с одним сообщением на английском; среди исключений перечисленных методов нет русскоязычных текстов.
- [ ] `BodyStateAtTime` для звезды возвращает покоящееся состояние; тест на это есть.
- [ ] Тесты каталога написаны до перевода вызовов; полный набор зелёный прямым вызовом `tests\\KosmoBoy.Sim.Tests\\bin\\Debug\\net10.0\\KosmoBoy.Sim.Tests.exe`.
- [ ] Мир побитово прежний: эталоны «до» сняты до правок `src/` на HEAD после закрытия тикета 123 (без тикета — хеш в `## Answer`); отчёты драйвера `.scratch/tools/evidence117.sh` побайтно равны «до»; headless-кадры «до» и «после» совпадают попиксельно — три уровня вида (`--view ship`, `--view planet`, `--view helio`) и запуск без `--view`, режимы `--settle-prediction` и `--live-frames 60`, кадр с узлом (`--node`), кадры с маркерами сближения (`--target`, сценарии по `## Answer` тикета 103); команды и каталоги — в `## Answer`.
- [ ] Сборка без предупреждений и ошибок; в песочнице — `DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1`, `-nodeReuse:false -m:1`, `-p:NuGetAudit=false`; один коммит; после закрытия — строка в `## Decisions so far` карты (`.scratch/kosmo-boy/map.md`), публикация сборки (`scripts\\publish.ps1`) и обновление графа кода по инструкции `AGENTS.md`.

## Answer

Исполнено 07.12.2026. «До» — HEAD c59e6ca (после тикета 123), «после» — рабочий код тикета 124.

**Модуль каталога** (`src/KosmoBoy.Sim/BodyCatalog.cs`, `internal sealed class BodyCatalog`, доступность и стиль — по образцу `DominantBodySearch`): владеет картой, эфемеридами и сдвигом времени. Операции: `Find(string?) → EventBody?` (null и неизвестный → null), `Require(string) → EventBody` (неизвестный → `ArgumentException("Unknown body id '{id}' in system '{systemId}'.")` — единое английское сообщение с идентификаторами тела и карты), `StateAt(EventBody, gameTimeSec)` (звезда — покой в начале координат, планета — эфемериды со сдвигом; перенос `Simulation.BodyStateAt`), `DominantBodyAt(positionM, gameTimeSec) → DominantBodyChoice` (перенос вызова `DominantBodySearch.Find`, тип сохранён), `RadiusM(EventBody)` (для `ResolveNodeFrame` и столкновений прогноза), `GravitationalParameter(EventBody)` (для `ShipOrbitRelativeTo`); свойства `StarBody` и `Bodies` — для проверки столкновений `ShipForecastBuilder.ImpactAt`. Создаётся в конструкторе `Simulation`, передаётся `ShipForecastBuilder` вместо трёх полей (`_system`, `_ephemeris`, `_ephemerisOffsetSec`) и делегата `BodyStateAt`; для тестов ядра — `Simulation.Catalog` и `ShipForecastBuilder.Catalog` (internal).

**Удаление копий.** `Simulation.ResolveBody` и `Simulation.BodyStateAt` удалены; `ShipForecastBuilder.ResolveFrameBody` удалён. `ShipOrbitRelativeTo` и `BodyStateAtTime` берут тело и состояние у каталога — собственной ветки «звезда или планета» нет (звезда в `ShipOrbitRelativeTo` теперь проходит через вычитание нулевого состояния — бит-идентично: `x − 0 = x`). Все шесть бывших вызовов `DominantBodySearch.Find` идут через `_bodyCatalog.DominantBodyAt`: `ChooseFrameBody`, `LiveGuidance`, `Simulation.ResolveNodeFrame`, `ClosedOrbitPeriodSecForState`, `BurnGuidanceFor`, `DominantBody`. Тройка «карта, эфемериды, сдвиг» собирается вручную только внутри каталога.

**Тесты** (`tests/KosmoBoy.Sim.Tests/BodyCatalogTests.cs`, написаны до перевода вызовов; карта «звезда + камень» инлайн-JSON + околоземный сценарий): обязательный поиск (звезда без индекса, планета с индексом, неизвестный → исключение с обоими идентификаторами), поиск без ошибки (null → null, неизвестный → null), состояние (звезда покоится в трёх моментах, планета == `PositionM` снимка мира), доминирующее тело (планета/звезда, совпадение с `Simulation.DominantBodyAt` в четырёх точках), радиус, `BodyStateAtTime` (звезда — покой, планета — состояние, неизвестный — null), `ShipOrbitRelativeTo` — единое сообщение. Обновлены под преднамеренные изменения: `ShipForecastFrameRelativeTests.Unknown_frame_body_id_throws` (теперь `Unknown body id 'nope' in system`), `PanelDataTests.Ship_prediction_rejects_an_unknown_approach_body` (тот же текст вместо русского), два помощника `ShipForecastCacheDecisionTests`/`ShipForecastCachePipelineTests` — с `builder.ResolveFrameBody` на `builder.Catalog.Require`.

**Преднамеренные изменения поведения**: три текста исключений (включая русский `Тело «…» не найдено в карте «…».`) заменены одним английским; `BodyStateAtTime("sun", t)` возвращает покоящееся состояние вместо null.

**Приёмка**: `ResolveBody`/`ResolveFrameBody` в `src/` не осталось (grep — 0); полный набор — `DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1 dotnet build KosmoBoy.sln -nodeReuse:false -m:1 -p:NuGetAudit=false` (0 предупреждений, 0 ошибок), тесты прямым вызовом `tests\KosmoBoy.Sim.Tests\bin\Debug\net10.0\KosmoBoy.Sim.Tests.exe` — **732/732, 0 ошибок** (719 прежних + 13 новых каталога, 2 исключения переписаны на единый текст).

**Эталоны.** Команды и каталоги «до»/«после» идентичны (тикетам 125 и 126 переиспользовать именно их):
- `.scratch/shots/evidence-124-before/` и `.scratch/shots/evidence-124-after/` — драйвер `.scratch/tools/evidence117.sh <корень> <каталог>` (12 прогонов: kosmoboy-cli ×4, maneuverprobe115 ironman ×4, maneuverprobe117 ×4; зонды пересобраны без предупреждений). **12/12 отчётов побайтно равны** (`diff -rq` — ни одного расхождения).
- `.scratch/shots/frames-124-before/` и `.scratch/shots/frames-124-after/` — драйвер `.scratch/tools/frames123.sh <корень> <каталог>` (9 прогонов frames121.sh: settle/live × ship/planet/helio + без `--view` + node-settle-helio; 2 кадра с маркерами `--target mars` planet/helio). Результат: settle-*, node и target-кадры — **побайтно равны**; `live-ship` — пиксельно равен (байты PNG расходятся в метаданных кодировщика); `live-planet`/`live-noview` — различие ровно в одной области панели x1034–1371, y432–609 (список предупреждений сближения ↔ список процессов), которая **переворачивается от прогона к прогону в любой сборке**: повторный прогон live-planet на сборке «после» побайтно равен кадру «до» (0 разных пикселей) и отличается от кадра той же сборки «после». Недетерминизм живого режима UI существовал до тикета и к миру отношения не имеет. SHA256 всех артефактов: `.scratch/shots/before-124-SHA256.txt`, `.scratch/shots/after-124-SHA256.txt` (эталонные отчёты `evidence-124-*` равны попарно, поэтому хеши совпадают с записью «до»).

**Публикация и карта**: сборка опубликована `powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish.ps1`; строка добавлена в `## Decisions so far` `.scratch/kosmo-boy/map.md`.

Статус: **resolved**.
