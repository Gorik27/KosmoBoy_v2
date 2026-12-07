# 125. Ближайшее тело, звезда и поиск по идентификатору — функции ядра над снимком тел (K6, шаг 2)

Type: task
Status: resolved
Blocked by: 124

## Question

Перенести в `src/KosmoBoy.Sim` четыре правила над списком тел снимка — «ближайшее тело», «ближайшая планета», «звезда», «тело по идентификатору» — и удалить их копии из приложения и консоли.

### Что нужно знать о снимке тел

- Приложение и консоль читают мир через снимки: `WorldSnapshot.Bodies` — список `BodySnapshot` (`Id`, `Name`, `PositionM`, `RadiusM`, `IsStar`), звезда входит в список с `IsStar = true`. Список один и тот же, а правила над ним записаны в приложении и консоли по отдельности.
- «Ближайшее тело» — тело с минимальным расстоянием центр–центр до заданной точки мира, в метрах. При равных расстояниях результат детерминирован по правилу тикета 93: берётся тело с меньшим `Id` (порядковое сравнение строк), независимо от порядка тел в списке.
- Якорь планетного уровня (тело, на котором центрируется камера) — ближайшая планета без звезды (`GameView.PlanetAnchor`); тело рамки прогноза на корабельном уровне — ближайшее тело включая звезду (`LevelFitMath.ForecastFrameBodyId`, тикет 121); масштаб корабельного уровня — от ближайшего тела включая звезду (`LevelFitMath.ShipFrameRadius`, тикет 44).

### Сегодня

Свёрено на HEAD c59e6ca, до тикета 124 (после него строки сдвинутся — ориентироваться на имена методов).

- Ближайшее тело, включая звезду: `LevelFitMath.NearestBody` (`src/KosmoBoy.App/LevelFitMath.cs:48-68`; при равенстве — меньший `Id`) — вызовы `LevelFitMath.ForecastFrameBodyId` (`:82`), `GameView.TransitionTarget` (`src/KosmoBoy.App/GameView.cs:2041`); `ReportText.NearestBody` (`src/KosmoBoy.Cli/ReportText.cs:387-403`; при равенстве — первое в списке) — вызов `ReportText.cs:82`, строка «Ближайшее тело: …» отчёта о пробном теле.
- Ближайшая планета без звезды: `LevelFitMath.NearestPlanet` (`LevelFitMath.cs:21-42`; при равенстве — меньший `Id`) — вызов `GameView.PlanetAnchor` (`GameView.cs:1932`); вторая копия — LINQ в `GameView.UpdateTargetSelection` (`GameView.cs:1774-1781`): `Where(!IsStar).OrderBy(расстояние).FirstOrDefault() ?? Bodies.FirstOrDefault()` (при равенстве — первое в списке).
- Звезда — `Bodies.FirstOrDefault(body => body.IsStar)`, восемь мест: `GameView.UpdateShipPrediction` (`GameView.cs:1067`), `LevelFocusPoint` (`:1912`), `PlanetAnchor` (`:1933`), `TransitionTarget` (`:2067`), `FitSystem` (`:2090`), `GameView.Node.NodeGoalSec` (`src/KosmoBoy.App/GameView.Node.cs:1376`), `GameView.MarkerProto.SphereOfInfluenceRadiusM` (`src/KosmoBoy.App/GameView.MarkerProto.cs:81`), `LevelFitMath.ForecastFrameBodyId` (`LevelFitMath.cs:84`).
- Тело по идентификатору: `ForecastFrameBody.FindBody` (`src/KosmoBoy.App/ForecastFrameBody.cs:108-124`) — единственный поиск тела рамки с тикета 123, девять вызовов в `GameView.cs` и `GameView.Node.cs`. Вне рамки тот же поиск записан ещё четырежды: `GameView.TargetBody` (`GameView.cs:2138-2141`, цель-тело), имя прежнего якоря в `UpdatePlanetAnchor` (`:1950-1952`), проверка существования цели `Bodies.All(body => body.Id != _targetBodyId)` (`:1775`), имя тела, погубившего корабль, в `GameView.Panels` (`src/KosmoBoy.App/GameView.Panels.cs:290-291`, по `DestroyedByBodyId`).
- Тесты: `LevelFitMathTests` (`tests/KosmoBoy.Sim.Tests/LevelFitMathTests.cs:44-96` — четыре теста `NearestPlanet`/`NearestBody`, через `extern alias KosmoBoyApp`), `CliTests.cs:145` (`Ближайшее тело: earth`), `ForecastFrameBodyRuleTests`, `ForecastFrameBodyTests`. Правило «первое в списке при равенстве» у `ReportText` и `UpdateTargetSelection` не зафиксировано ни одним тестом.

### Что сделать

1. **Функции над снимком тел — в `src/KosmoBoy.Sim`**: публичный статический класс без типов Avalonia (отдельный либо в составе модуля тикета 124 — выбирает исполнитель; ориентироваться на `DominantBodySearch`). Операции:

   - ближайшее тело до точки мира, включая звезду;
   - ближайшая планета (тела без `IsStar`);
   - звезда;
   - тело по идентификатору; идентификатор `null` — `null`.

   При равных расстояниях — тело с меньшим `Id`, результат не зависит от порядка тел в списке. Пустой список, отсутствие звезды или тела с таким идентификатором — `null`. Сравнение идентификаторов — порядковое (`string.CompareOrdinal` / `StringComparison.Ordinal`), как сегодня в `LevelFitMath` и `ForecastFrameBody.FindBody`.

2. **Приложение и консоль** берут эти функции у ядра: удалить `LevelFitMath.NearestBody`, `LevelFitMath.NearestPlanet`, `ReportText.NearestBody`, `ForecastFrameBody.FindBody`; восемь поисков звезды, обе копии выбора ближайшей планеты, `TargetBody`, поиск имени прежнего якоря в `UpdatePlanetAnchor`, проверка существования цели-тела и имя тела, погубившего корабль, в `GameView.Panels` идут через функции ядра. `LevelFitMath.ForecastFrameBodyId` сохраняет сигнатуру и семантику (тикет 121).

3. **Тесты** (сначала тесты функций ядра, затем замена вызовов): четыре теста `NearestPlanet`/`NearestBody` переезжают из `LevelFitMathTests` в тестовый файл функций ядра (без `extern alias`); добавляются: равные расстояния → меньший `Id` при обоих порядках списка (ближайшее тело и ближайшая планета); пустой список → `null`; звезда отсутствует → `null`; поиск по идентификатору — найдено, отсутствует, идентификатор `null`.

### Изменение поведения — преднамеренное

- Отчёт консоли («Ближайшее тело») и автоматический выбор цели-тела (`UpdateTargetSelection`) при равных расстояниях берут тело с меньшим `Id` вместо первого в списке. На картах с реальными эфемеридами равные расстояния практически невозможны.

### Что не меняется

- Отрисовка, камера, ориентация, модуль `ForecastFrameBody` (состояния, `EnterLevel`, `CoreFrameBodyId`, `VelocityFrameBody`), мир, `src/KosmoBoy.Sim` сверх нового класса (каталог тикета 124 не трогается).
- `ForecastFrameBodyRuleTests`, `ForecastFrameBodyTests` и остальные тесты `LevelFitMathTests` зелёные без изменений.

## Answer

Исполнено 07.12.2026. «До» — HEAD 190773d (после тикета 124), «после» — рабочий код тикета 125.

**Функции ядра** (`src/KosmoBoy.Sim/SnapshotBodySearch.cs`, `public static class SnapshotBodySearch`, без типов Avalonia; отдельный класс, по образцу `DominantBodySearch` — каталог тикета 124 не тронут): `NearestBody(bodies, positionM)` (включая звезду), `NearestPlanet(bodies, positionM)` (без `IsStar`), `Star(bodies)`, `ById(bodies, bodyId)` (null → null). При равных расстояниях — меньший `Id` (`string.CompareOrdinal`), результат не зависит от порядка тел; пустой список, отсутствие звезды или идентификатора — `null`. Оба «ближайших» делят один приватный `Nearest(..., skipStars)`.

**Удаление копий.** Удалены `LevelFitMath.NearestBody`, `LevelFitMath.NearestPlanet` (в `ForecastFrameBodyId` теперь вызовы ядра; сигнатура и семантика тикета 121 сохранены), `ReportText.NearestBody` (консоль: строка «Ближайшее тело» — через `SnapshotBodySearch.NearestBody`; преднамеренное изменение: при равенстве меньший `Id` вместо первого в списке), `ForecastFrameBody.FindBody` (все 9 вызовов — `SnapshotBodySearch.ById`). Восемь поисков звезды (`GameView.UpdateShipPrediction`, `LevelFocusPoint`, `PlanetAnchor`, `TransitionTarget`, `FitSystem`, `NodeGoalSec`, `SphereOfInfluenceRadiusM`, `ForecastFrameBodyId`) — `SnapshotBodySearch.Star`. Вторая копия ближайшей планеты в `UpdateTargetSelection` заменена на `NearestPlanet` + проверка существования цели через `ById` (преднамеренное изменение: равенство — меньший `Id`); фолбэк пустого списка планет сохранён прежним (`?? Bodies.FirstOrDefault()` — не поиск по идентификатору). Имя прежнего якоря в `UpdatePlanetAnchor` и тело, погубившее корабль, в `GameView.Panels` — `ById`. Перебор списка по идентификатору остался только внутри `SnapshotBodySearch` (grep `src/` — 0 посторонних).

**Тесты** (`tests/KosmoBoy.Sim.Tests/SnapshotBodySearchTests.cs`, написаны до замены вызовов; 11 тестов): четыре теста `NearestPlanet`/`NearestBody` переехали из `LevelFitMathTests` (без `extern alias`), добавлены: равные расстояния → меньший `Id` при обоих порядках списка (для обоих «ближайших»), пустой список → `null`, звезды нет → `null`, `ById` — найдено / отсутствует / null. Полный набор: **739/739, 0 ошибок** (732 − 4 переезда + 11 новых), сборка — 0 предупреждений, 0 ошибок.

**Эталоны** (команды и каталоги для тикета 126):
- Драйвер `.scratch/tools/evidence117.sh <корень> <каталог>`: `.scratch/shots/evidence-125-before/` и `.scratch/shots/evidence-125-after/` — **12/12 отчётов побайтно равны** (`cmp`).
- Драйвер `.scratch/tools/frames123.sh <корень> <каталог>`: `.scratch/shots/frames-125-before/` и `.scratch/shots/frames-125-after/` — **11/11 кадров побайтно равны** (`cmp`; включая `live-planet` и `live-noview` — известный недетерминизм области панели x1034–1371, y432–609 в этом прогоне не проявился). `stdout.txt` различаются путём и секундами рендера — не эталон. SHA256: `.scratch/shots/before-125-SHA256.txt`, `.scratch/shots/after-125-SHA256.txt`.
- Живое окно: `.scratch/kosmo-boy/issues/frames/125/` (после) и `…/125/before/` (до), README с командами там же. Драйвер `.scratch/tools/live125_run.ps1` (параметры `-Exe/-Out/-Scn`), сценарий ухода `.scratch/live125-content/scenarios/live-125-escape.json`. Важно: перед каждым сеансом копировать чистый `content/ui/layouts.json` в `ui/layouts.json` публикуемой папки — накопленное состояние панелей делает кадры несравнимыми. «До» снято со сборкой HEAD, опубликованной в worktree `.scratch/head125-wt` (publish `-SkipSign`), «после» — свежей публикацией. Попиксельное сравнение (`.scratch/tools/imgdiff125.py`, python + Pillow): 5–5831 различающийся пиксель из 1 272 984 (0,0004–0,46 %) — только время и позиция корабля в реальном времени; результат в `frames/125/pixel-diff.txt`, хеши в `frames/125/live-125-SHA256.txt`.

**Публикация и карта**: сборка опубликована `powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish.ps1` (лог `.scratch/publish-125.log`); строка добавлена в `## Decisions so far` `.scratch/kosmo-boy/map.md`.

Статус: **resolved**.

## Приёмка

- [ ] В `src/` нет методов `LevelFitMath.NearestBody`, `LevelFitMath.NearestPlanet`, `ReportText.NearestBody`, `ForecastFrameBody.FindBody` и поисков `FirstOrDefault(... body.IsStar ...)`; поиск тела снимка по идентификатору перебором списка (`Bodies.FirstOrDefault`, `Bodies.All`) остался только внутри функций ядра — сравнения идентификаторов между собой не в счёт.
- [ ] Функции ядра — один публичный статический класс в `src/KosmoBoy.Sim` без типов Avalonia; тесты на них написаны до замены вызовов, включая случаи равных расстояний при обоих порядках списка.
- [ ] Полный набор тестов зелёный прямым вызовом `tests\\KosmoBoy.Sim.Tests\\bin\\Debug\\net10.0\\KosmoBoy.Sim.Tests.exe`.
- [ ] Headless-кадры «до» и «после» совпадают попиксельно: три уровня вида (`--view ship`, `--view planet`, `--view helio`) и запуск без `--view`, режимы `--settle-prediction` и `--live-frames 60`, кадр с узлом (`--node`), кадры с маркерами сближения (`--target`, сценарии по `## Answer` тикета 103). Эталоны «до» сняты до правок `src/` на HEAD после закрытия тикета 124; команды и каталоги — в `## Answer`.
- [ ] Живое окно по рецепту `docs/agents/ui-automation.md`, кадры в `.scratch/kosmo-boy/issues/frames/125/`: три уровня, смена ближайшей планеты в полёте на планетном уровне, выбор цели-тела кликом, панель «Навигация» — без отличий от «до».
- [ ] Сборка без предупреждений и ошибок; в песочнице — `DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1`, `-nodeReuse:false -m:1`, `-p:NuGetAudit=false`; один коммит; после закрытия — строка в `## Decisions so far` карты (`.scratch/kosmo-boy/map.md`), публикация сборки (`scripts\\publish.ps1`) и обновление графа кода по инструкции `AGENTS.md`.
