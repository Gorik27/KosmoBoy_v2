# 130. Маркеры сближения: правило «корабль уже на орбите вокруг цели» не зависит от уровня вида

Type: task
Status: resolved
Blocked by: 127

## Question

Правило «корабль уже на замкнутой орбите вокруг цели — маркеры сближения и пересечения орбит не рисуются» сегодня проверяется по телу рамки линии прогноза (`prediction.FrameBodyId`), а тело рамки зависит от уровня вида. На корабельном и планетном уровнях рамка линии — Земля, цель — Земля: проверка срабатывает, маркеров нет. На гелиоцентрическом уровне рамка линии — не Земля: проверка не срабатывает, и для корабля, который витает вокруг Земли, при цели «Земля» рисуются маркеры сближения и пересечения орбит. Это ошибка: событие «сближение с орбитой, вокруг которой корабль уже витает» не возникает и не исчезает от смены уровня вида.

Нужно, чтобы правило проверялось по орбите самого корабля — по доминирующему телу корабля в снимке, — а не по рамке линии. Тогда на всех уровнях вида результат одинаковый.

### Что нужно знать

- Код маркеров — `src/KosmoBoy.App/GameView.MarkerProto.cs`. Набор маркеров для одной линии (баллистическая, плановая, предпросмотр) считает `ComputeMarkerSet(ShipPrediction? prediction, BodySnapshot target, double soiM, MarkerLineKind kind)` (:100-172). Подавление — :102-109: `prediction.FrameBodyId == target.Id` → `null` (маркеров нет), до чтения кэша. Дальше кэш наборов и расчёт через `ApproachMarkerMath.FindClosestApproaches` / `FindOrbitCrossings`.
- Доминирующее тело корабля — `ShipSnapshot.DominantBodyId` (`src/KosmoBoy.Sim/ShipSnapshot.cs:123`): тело, вокруг которого корабль фактически летит; от уровня вида не зависит. Его же берёт корабельный уровень для выбора тела рамки (`src/KosmoBoy.App/ForecastFrameBody.cs:100`).
- Тело рамки линии — `prediction.FrameBodyId`: на корабельном и планетном уровнях — доминирующее тело или якорь планетарного уровня, на гелиоцентрическом — иное (`src/KosmoBoy.App/ForecastFrameBody.cs`). Отсюда расхождение между уровнями.
- Цель маркеров — аргумент `target` метода `ComputeMarkerSet`; для headless-кадра цель задаётся аргументом запуска `--target <id>` → `HeadlessSetTargetBody` (:63). Идентификаторы тел — в сценарии (`content/scenarios/ship-korvet.json`), образец кадра с целью — `.scratch/tools/frames123.sh` (`--target mars`).
- Headless-кадры «до»/«после» — по рецепту `AGENTS.md`: `bash .scratch/tools/frames123.sh . <каталог>` (11 кадров), `bash .scratch/tools/evidence117.sh . <каталог>` (12 отчётов); сравнение — побайтно (`cmp`), хеши — SHA256.

### Что сделать

1. В `ComputeMarkerSet` проверку «корабль уже на орбите вокруг цели» заменить на проверку по доминирующему телу корабля: доминирующее тело корабля (`OwnShip?.DominantBodyId`) совпадает с `target.Id` → `null`, до чтения кэша (как сегодня). Проверку по `prediction.FrameBodyId` убрать — она зависела от уровня вида. Если у корабля нет доминирующего тела (`null`), маркеры считаются как раньше.
2. Комментарий у проверки переписать: правило — про орбиту, вокруг которой летит корабль, а не про рамку линии прогноза.

### Что не меняется

- Внешний вид маркеров, их расчёт (`ApproachMarkerMath`), стили, клик по маркеру, кэш наборов, горизонты линий.
- Кадры с целью `mars` (`target-settle-helio`, `target-settle-planet`) и кадры гелиоцентрического уровня без явной цели (`settle-helio`, `live-helio`) — побайтно равны «до».
- Всё, что не связано с подавлением маркеров; модуль геометрии линии (тикет 127) и код узла.

### Изменения поведения — преднамеренные

- Кадры стандартного набора `frames123.sh`, где корабль к моменту t = 400 000 с после приказа прожига уже покинул орбиту Земли (доминирующее тело — Солнце; кадры `settle-*`/`live-*` корабельного и планетарного уровней и без `--view`, `node-settle-helio`, `target-earth-planet`, `target-earth-ship`): маркеры сближения и пересечения с орбитой Земли теперь рисуются и на корабельном, и на планетарном уровнях. До правки их подавляло тело рамки уровня (Земля — рамка оставалась от входа в уровень), хотя корабль вокруг Земли уже не витает; правило «корабль уже витает вокруг цели» к такому кораблю не применяется.

## Приёмка

- [ ] В `ComputeMarkerSet` подавление проверяется по доминирующему телу корабля (`OwnShip.DominantBodyId`), а не по `prediction.FrameBodyId`; обращений к `prediction.FrameBodyId` в этом методе нет.
- [ ] Headless-кадр: гелиоцентрический уровень, корабль на орбите Земли (стартовое состояние `content/scenarios/ship-korvet.json` без приказа, `--time 1000`), цель — Земля (`--target earth --view helio`) — маркеров нет; тот же кадр после приказа прожига (`--time 400000`) с целью `mars` — маркеры есть. Команды и каталоги — в `## Answer`.
- [ ] Headless-кадры «до»/«после»: `orbit-earth-helio` — маркеров нет (в «до» — были); `orbit-earth-planet`, `orbit-earth-ship`, кадры с целью `mars`, `settle-helio`, `live-helio` — побайтно равны «до»; кадры, где корабль покинул орбиту Земли, отличаются только появлением маркеров Земли; отчёты `evidence117.sh` — 12/12 побайтно.
- [ ] Живое окно по рецепту `docs/agents/ui-automation.md`, кадры в `.scratch/kosmo-boy/issues/frames/130/`: цель — Земля, корабль на орбите Земли; `D1`/`D2`/`D3` — маркеров нет ни на одном уровне; цель — Марс — маркеры есть.
- [ ] Тесты: полный набор зелёный прямым вызовом `tests\KosmoBoy.Sim.Tests\bin\Debug\net10.0\KosmoBoy.Sim.Tests.exe`; сборка без предупреждений и ошибок (в песочнице — `DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1`, `-nodeReuse:false -m:1`, `-p:NuGetAudit=false`); один коммит; после закрытия — строка в `## Decisions so far` карты (`.scratch/kosmo-boy/map.md`), публикация сборки (`scripts\publish.ps1`) и обновление графа кода по инструкции `AGENTS.md`.

## Answer

Исполнено 07.12.2026. «До» — HEAD eb1d118 (кадры без приказа — со сборки `artifacts/publish-before-127/KosmoBoy.dll`, тот же код), «после» — рабочий код тикета 130.

**Правка.** `src/KosmoBoy.App/GameView.MarkerProto.cs:102-109` — в `ComputeMarkerSet` подавление «корабль уже витает вокруг цели» проверяется по доминирующему телу корабля: `string.Equals(OwnShip?.DominantBodyId, target.Id, StringComparison.Ordinal)` → `return null` до чтения кэша; сравнение с `prediction.FrameBodyId` удалено; комментарий переписан (правило — про орбиту, вокруг которой летит корабль, а не про рамку линии прогноза). `DominantBodyId` — непустая строка (`ShipSnapshot.cs:140`), `OwnShip` — `ShipSnapshot?` (`GameView.cs:2505`); нет доминирующего тела — маркеры считаются как раньше. 4 строки diff. Сборка 0 предупреждений / 0 ошибок; тесты 759/759 (новых тестов нет — подавление в закрытом коде `GameView`, проверяется кадрами).

**Headless-кадры.** Каталоги `.scratch/shots/frames-130-before/` и `.scratch/shots/frames-130-after/` (по 17 PNG: 11 кадров `frames123.sh` + `target-earth-{helio,planet,ship}` + `orbit-earth-{helio,planet,ship}`); SHA256 `.scratch/shots/before-130-frames-SHA256.txt` / `after-130-frames-SHA256.txt`. Отчёты тикета 117: `.scratch/shots/evidence-130-before/` / `.scratch/shots/evidence-130-after/` — 12/12 побайтно равны (`cmp`); SHA256 `.scratch/shots/before-130-SHA256.txt` / `after-130-SHA256.txt`. Команды: `bash .scratch/tools/frames123.sh . <каталог>`; `bash .scratch/tools/evidence117.sh . <каталог>`; `dotnet <KosmoBoy.dll> --screenshot content/scenarios/ship-korvet.json --order .scratch/shots/burn.json --time 400000 --target earth --view <helio|planet|ship> --mpp 1.13e9 --settle-prediction --out <каталог>/target-earth-<вид>.png`; `dotnet <KosmoBoy.dll> --screenshot content/scenarios/ship-korvet.json --time 1000 --target earth --view <helio|planet|ship> --mpp 1.13e9 --settle-prediction --out <каталог>/orbit-earth-<вид>.png`. Сравнение (`cmp` + попиксельно, 1 204 000 пикселей): побайтно равны — `live-helio`, `settle-helio`, `target-earth-helio`, `target-settle-helio`, `target-settle-planet`, `orbit-earth-planet`, `orbit-earth-ship`; `orbit-earth-helio` (корабль на замкнутой орбите Земли, цель Земля, гелио-вид) — маркеры исчезли, 974 пикселя в области (666,262)–(738,319) — это и есть исправление; `settle-*`/`live-*` корабельного и планетарного уровней и без `--view`, `target-earth-planet`, `target-earth-ship` (6 371–6 501 пиксель) и `node-settle-helio` (1 954) — появились маркеры Земли: преднамеренно, корабль к t = 400 000 с после приказа прожига уже покинул орбиту Земли (доминирующее тело — Солнце), раньше их подавляло отставшее тело рамки уровня.

**Живое окно.** `.scratch/kosmo-boy/issues/frames/130/` — `e1_ship_no_markers`, `e2_planet_no_markers`, `e3_helio_no_markers` (старт, корабль на орбите Земли, цель Земля; `D1`/`D2`/`D3` — маркеров нет, в «Событиях» — «сближения нет»; до правки на `D3` маркеры были), `e4_target_mars` (`D3`, клик по Марсу — маркеров нет: сближение с Марсом для земного орбитального корабля вне дистанции интереса), `e5_escape_target_mars` (сценарий `.scratch/live125-content/scenarios/live-125-escape.json`, `D3`, цель Марс — маркеры есть: «Т−499 орб», «1,13 a.e. Т−628 орт», «0,615 a.e. Т−980 орт»). Драйвер `.scratch/tools/live130_run.ps1` (по образцу `live127_run.ps1`, класс `Pm130`; `-Exe/-Out/-Scn/-Steps`); хеши `live-130-SHA256.txt`; README. Crossing-маркеры отдельным кадром не сняты — в обоих сценариях появились только approach-маркеры, правило подавления то же.

**Публикация и карта**: сборка опубликована (`scripts\publish.ps1`, лог `.scratch/publish-130.log`), строка добавлена в `## Decisions so far` `.scratch/kosmo-boy/map.md`.
