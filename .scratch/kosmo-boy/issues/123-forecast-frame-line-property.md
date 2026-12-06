# 123. Рамка — свойство линии прогноза, а не узла (K5, шаг 3)

Type: task
Status: resolved
Blocked by: 122

## Question

Убрать рамку из типа узла прогноза и из вывода «рамки узла» в приложении. Со времён тикета 93 у линии прогноза ровно одна рамка (`ShipPrediction.FrameBodyId`), а поле `ShipPredictionNode.FrameBodyId` её дублирует, и его null имеет собственный смысл. После тикета ядро и приложение утверждают одно: рамка — свойство линии; узел несёт полное состояние корабля и относительное положение в теле рамки линии.

### Что нужно знать о теле рамки

Обе линии прогноза корабля и линия предпросмотра узла рисуются в системе отсчёта одного тела карты — тела рамки (`CONTEXT.md`), выбранного по уровню вида и фиксируемого на всё время уровня. Ядро строит линию в заданной рамке: каждый узел несёт полное состояние корабля (гелиоцентрические координаты) и `RelativePositionM` — положение относительно тела рамки на момент узла.

### Сегодня

- `ShipPredictionNode(GameTimeSec, State, RelativePositionM, FrameBodyId = null)` (`src/KosmoBoy.Sim/ShipPrediction.cs`): по комментарию null означает «рамка ещё не назначена, читатели считают рамкой линии». Фактически ядро пишет в каждый узел идентификатор рамки линии (`ShipForecastBuilder`: создание узлов, `BuildNode`, `RebaseFrameBody`); null встречается только в самодельных узлах тестов.
- Приложение в восьми местах выводит «рамку этого узла» и держит две копии поиска тела по идентификатору:
  - `GameView.DrawForecastLine` (`src/KosmoBoy.App/GameView.cs`): первый, последний узлы и узел столкновения — `FrameBodyOf(nodes[i].FrameBodyId ?? prediction.FrameBodyId)`, середина линии — `FrameBodyOf(prediction.FrameBodyId)`;
  - `GameView.Node` (`src/KosmoBoy.App/GameView.Node.cs`): `FindFrameBody`; `TryProjectTimeOnForecast` возвращает идентификатор рамки («точка рисуется в рамке своего сегмента (тикет 82)»); `TryProjectPointerOnForecastLine` — `bestFrameBodyId = a.FrameBodyId ?? prediction.FrameBodyId`; призрак узла — цепочка `ghostFrameId`;
  - `GameView.MarkerProto` (`src/KosmoBoy.App/GameView.MarkerProto.cs`): «у линии прогноза рамка меняется по сегментам (Земля → Солнце)» — с тикетов 92 и 93 неверно.

### Что сделать

1. **Ядро.** В `ShipPredictionNode` удалить `FrameBodyId`. `RelativePositionM` задокументировать как положение относительно тела, названного `ShipPrediction.FrameBodyId` линии, на момент узла. Три места построения узлов в `ShipForecastBuilder` обновить. Изменение публичного типа преднамеренное: за пределами ядра поле читают только приложение и тесты (`KosmoBoy.Cli`, `KosmoBoy.Shared` его не читают).

2. **Приложение.**

   - Один поиск «идентификатор тела → снимок тела в текущем мире» — в модуле тикета 122; `FrameBodyOf` и `FindFrameBody` удалить.
   - Рамка узла — рамка его линии: `DrawForecastLine`, hit-test линии, призрак узла, линия предпросмотра и код маркеров сближения читают только `prediction.FrameBodyId`.
   - `TryProjectTimeOnForecast` больше не возвращает идентификатор рамки; в `TryProjectPointerOnForecastLine` и призраке узла цепочки идентификаторов рамки удалены.
   - Комментарии о «рамке по сегментам» (эпоха тикета 82) заменены правилом одной рамки (тикет 93).

3. **Тесты.** Утверждения, читающие поле рамки узла (сегодня — пять в `ShipForecastFrameTests`), переписаны на `FrameBodyId` линии. Самодельные узлы обновлены (сегодня — четыре: `ShipPredictionTests`, `ApproachMarkerMathTests`). Инварианты тикета 121 переформулированы: узел рамки не несёт, `RelativePositionM` согласован с телом рамки линии.

### Что не меняется

Мир побитово прежний; конвенция отрисовки (`ForecastNodeWorld`, `ForecastFollowsEphemeris`); шесть точек входа ядра; `PredictionSegment`.

## Приёмка

- [x] В `ShipPredictionNode` нет `FrameBodyId`; документация `RelativePositionM` называет рамку линии; сборка без предупреждений и ошибок.
- [x] В `src/KosmoBoy.App` нет чтений рамки узла, функций `FrameBodyOf` и `FindFrameBody`, выходного параметра рамки у `TryProjectTimeOnForecast`, комментариев о рамке сегмента; поиск тела рамки один.
- [x] Тесты тикета 121 переформулированы и зелёные; тесты тикетов 122 и 93 (рамочные) зелёные.
- [x] Мир побитово прежний: отчёты драйвера `.scratch/tools/evidence117.sh` побайтно равны «до».
- [x] Эталоны «до» сняты до правок `src/` на HEAD после закрытия тикета 122. Headless-кадры «до» и «после» совпадают попиксельно: три уровня вида (`--view ship`, `--view planet`, `--view helio`) и запуск без `--view`, режимы `--settle-prediction` и `--live-frames 60`, кадр с узлом (`--node`), кадры с маркерами сближения (`--target`, сценарии кадров `.scratch/shots/proto103_*.png` по `## Answer` тикета 103); команды и каталоги — в `## Answer`.
- [x] Живое окно по рецепту `docs/agents/ui-automation.md`, кадры в `.scratch/kosmo-boy/issues/frames/123/`: постановка узла кликом по линии, призрак, перетаскивание узла, пунктир предпросмотра, маркеры сближения — на планетном и гелиоцентрическом уровнях всё лежит в рамке своей линии, разрывов и дрожания стыков нет.
- [x] В `CONTEXT.md` термин «Тело рамки» дополнен: рамка — свойство линии прогноза, узел несёт относительное положение в теле рамки линии.
- [x] Тесты зелёные прямым вызовом `tests\\KosmoBoy.Sim.Tests\\bin\\Debug\\net10.0\\KosmoBoy.Sim.Tests.exe`; сборка в песочнице с `DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1`, `-nodeReuse:false -m:1`, `-p:NuGetAudit=false`; один коммит; после закрытия — строка в `## Decisions so far` карты (`.scratch/kosmo-boy/map.md`), публикация сборки (`scripts\\publish.ps1`) и обновление графа кода по инструкции `AGENTS.md`.

## Answer

**Ядро** (`src/KosmoBoy.Sim`): `ShipPredictionNode(GameTimeSec, State, RelativePositionM)` — поле `FrameBodyId` удалено; документация `RelativePositionM` переформулирована: положение относительно тела, названного `ShipPrediction.FrameBodyId` линии, на момент узла. Три места построения узлов в `ShipForecastBuilder.cs` (создание узла, `BuildNode`, `RebaseFrameBody`) больше не пишут идентификатор рамки в узел; `RebaseFrameBody` пересчитывает только `RelativePositionM`. Шесть точек входа ядра (`PredictShip`, `PredictShipBallistic`, `PredictShipNodePreview`, `CaptureShipForecastJob`, `CaptureBallisticShipForecastJob`, `CaptureNodePreviewShipForecastJob`) не изменили сигнатур (`string? frameBodyId`).

**Приложение** (`src/KosmoBoy.App`): единственный поиск «идентификатор тела → снимок тела в текущем мире» — `ForecastFrameBody.FindBody(IReadOnlyList<BodySnapshot>, string?)` в модуле тикета 122 (стал `public static`; `null` на входе даёт `null`). Локальные копии удалены: `FrameBodyOf` (`GameView.cs`, `GameView.MarkerProto.cs`) и `FindFrameBody` (`GameView.Node.cs`). Рамку узла больше никто не читает: `DrawForecastLine` берёт `ForecastFrameBody.FindBody(Bodies, prediction.FrameBodyId)` один раз на линию; hit-test (`TryProjectPointerOnForecastLine`) и `TryProjectTimeOnForecast` потеряли выходной параметр рамки; призрак узла без цепочек `ghostFrameId`/`snappedFrameId`; маркеры сближения (`MarkerNodeWorld`/`MarkerTargetWorld`) и линия предпросмотра читают `prediction.FrameBodyId` линии. Комментарии эпохи тикета 82 («точка рисуется в рамке своего сегмента», «рамка меняется по сегментам Земля → Солнце») заменены правилом одной рамки (тикет 93). `NodeContext.frameBody` переименован в `anchorFrameBody` (это якорное тело узла, не рамка). Заодно убран висячий XML-док-комментарий, оставшийся от `FindFrameBody` (`GameView.Node.cs`).

**Тесты**: пять узловых утверждений в `ShipForecastFrameTests` переписаны на `FrameBodyId` линии (в `Line_stays_in_one_frame_across_dominance_boundary` добавлено утверждение о рамке линии); в `ShipForecastFrameRelativeTests` инварианты тикета 121 переформулированы — узел рамки не несёт, `RelativePositionM` согласован с `BodyStateAtTime` тела рамки линии (`AssertFrameConsistency`, перебаза, звёздная рамка); `ShipForecastPublicationTests` — удалено сравнение рамок узлов между публикациями (линия сравнивается целиком); самодельные узлы в `ShipPredictionTests` — трёхаргументные; узлы `ApproachMarkerMathTests` не менялись (уже пользовались умолчанием). Тесты: до 719/719 (0 ошибок, 0 пропущено), после 719/719; сборка «Предупреждений: 0, Ошибок: 0».

**Эталоны.** Команды «до» и «после» идентичны, каталоги:
- `.scratch/shots/frames-123-before/` и `.scratch/shots/frames-123-after/` — драйвер `.scratch/tools/frames123.sh <корень> <каталог>`: 9 прогонов `frames121.sh` (settle/live × ship/planet/helio + без `--view` + node-settle-helio) и 2 кадра с маркерами по восстановленным командам (в `## Answer` тикета 103 команд не записано): `dotnet src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.dll --screenshot content\scenarios\ship-korvet.json --order .scratch\shots\burn.json --time 400000 --target mars --view planet|helio --mpp 1.13e9 --settle-prediction --out <кадр>`. Результат: 11 из 11 пар кадров побайтно равны (`cmp`).
- `.scratch/shots/evidence-123-before/` и `.scratch/shots/evidence-123-after/` — драйвер `.scratch/tools/evidence117.sh <корень> <каталог>` (12 прогонов: kosmoboy-cli, maneuverprobe115, maneuverprobe117). Результат: 12 из 12 отчётов побайтно равны (`cmp`, diff=0). Зонды maneuverprobe115/117 пересобираются без предупреждений.

**Живое окно** (финальная сборка после всех правок кода; драйверы `.scratch/tools/live123_run.ps1`, `live123_seq.ps1` — по образцам live122_*; добавлены шаги мыши `move`/`click`/`wheel`/`drag` и клавиша DEL; кадры `.scratch/kosmo-boy/issues/frames/123/`, промежуточные кадры вынесены в `.scratch/shots/live-123-scratch/`):
- Планетный уровень (рамка — Земля): `p3_ghost.png` — призрак узла на линии (точка на орбитальном кольце, подпись «узел · через 17,3 мин»); `p4_node.png` — узел поставлен кликом по линии (панель «Узел манёвра»); `p5_drag.png` — узел перетащен по линии (момент сместился); `p10_preview.png` — пунктир предпросмотра после узла с Δv 1000 м/с против движения (подпись «Итог: Δv 1 000 м/с - против движения», апсидные подписи у линии) — эллипс предпросмотра лежит в рамке Земли, стык с баллистической линией без разрыва.
- Гелиоцентрический уровень (рамка — Солнце): `fh_ghost1.png` — призрак узла на линии до постановки (подпись «узел · через 29,8 мин»); `fh_node3.png` — узел поставлен кликом по линии (панель, баннер «Узел в момент прохода через орбиту цели», момент «через 59,3 с»); `fh_drag.png` — узел перетащен по линии (момент сместился 59,3 → 58,7 с); `fh_preview.png` — пунктир предпросмотра с подписью Δv у узла; `fh_max.png` — предпросмотр с Δv 10 000 м/с по движению и маркер пересечения орбиты цели «Т−22,8 орб» на линии предпросмотра (цель — Земля, авто-выбор; рамка — Солнце).
- Маркеры сближения на планетном уровне в живом окне не появились — проверено и подтверждено как свойство горизонта, а не пропуск шага: цель задавалась и кликом по Марсу (панель показывала «Марс 1.85 а.е.», кадры ранних прогонов), и оставалась авто-выбранной (Земля); масштаб менялся от 10 000 км до 3,34 а.е.; на линии и её предпросмотре маркеров не было. Правило: `GameView.MarkerProto.ComputeMarkerSet` возвращает null, когда рамка линии совпадает с целью (`src/KosmoBoy.App/GameView.MarkerProto.cs:106-109` — `prediction.FrameBodyId == target.Id`, на планетном уровне рамка и авто-цель — одна Земля), а для прочих целей порог интереса — `interestM = ApproachMarkerMath.ApproachInterestOrbitFraction (2,5) × a_цели` (`src/KosmoBoy.App/GameView.MarkerProto.cs:145-149`, константа в `src/KosmoBoy.App/ApproachMarkerMath.cs:61`): за короткий горизонт линии (один виток, десятки минут) ни одно тело не подходит ближе этого порога, и внутреннего минимума расстояния на линии нет. Для Земли-рамки маркеры по решению тикета 103 не рисуются. Корректность маркеров на планетном уровне доказана headless-кадром `target-settle-planet.png` (попиксельно равен «до»; многолетний горизонт после прожига даёт сближение с Марсом — маркеры лежат на линии в рамке Земли).
- Разрывов и дрожания стыков линий на всех кадрах нет.

**Поздние правки кода после первых прогонов и повторная сверка** (замечание ревью): две правки вносились после первой съёмки «после» и живой сессии — (1) `GameView.Node.cs`: удалён висячий док-комментарий `/// <summary>Снимок тела по идентификатору (в том числе доминирующего — для маркеров апсид).</summary>` (остался от удалённого `FindFrameBody`); правка только документационная; (2) `ForecastFrameBody.cs`: в `FindBody` добавлен явный ранний выход `if (bodyId is null) { return null; }` (поведение прежнее — `string.Equals` и так не совпадал с null — контракт «null → null» стал явным). Поверка выполнена заново на финальном коде: решение и оба зонда (`maneuverprobe115`, `maneuverprobe117`) — «Предупреждений: 0, Ошибок: 0»; полный прогон 719/0/0/0; кадры «после» и отчёты пересняты заново: снова 11/11 кадров и 12/12 отчётов побайтно равны «до»; живая сессия повторена на финальной сборке — все кадры выше сняты с неё.

**Публикация и карта**: сборка опубликована `scripts\publish.ps1` (лог `.scratch/publish-123.log`); строка добавлена в `## Decisions so far` `.scratch/kosmo-boy/map.md`; термин «Тело рамки» в `CONTEXT.md` дополнен.
