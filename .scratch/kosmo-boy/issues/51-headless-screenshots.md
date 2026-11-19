# 51. Консольные headless-скриншоты интерфейса

```
Type: task
Status: resolved
Resolved by: impl-51 (review pending)
Blocked by: —
```

## Проблема

Приёмка тикетов, меняющих карту и отрисовку, требует запуска игры в живом окне. Рецепты
`docs/agents/ui-automation.md` (PrintWindow, принудительный фокус, хранитель процесса) работают,
но хрупки: потерянный фокус, свёрнутое окно, чужие окна поверх, DPI, пауза игры по «опасности».
Агенту (и будущему CI) нужен детерминированный способ получить PNG интерфейса из консоли,
без окна, фокуса и реального времени.

## Решение

Режим `--screenshot` в существующем exe (`src/KosmoBoy.App`). Окно не создаётся вообще:
Avalonia инициализируется на headless-платформе (пакет `Avalonia.Headless`, версия та же, что
и `Avalonia` в `Directory.Packages.props`, сейчас 12.1.6), контентом становится существующий
`GameView`, кадр рендерится в `RenderTargetBitmap` и сохраняется в PNG. Логика игры не меняется —
только добавляется точка входа и небольшой шов для детерминированного управления временем.

Интерфейс команды:

```
KosmoBoy --screenshot <scenario.json> --out <shot.png>
    [--time <gameSec>]        # прогнать симуляцию до этого игрового времени (по умолчанию 0)
    [--order <json>]          # приказ (в формате Order) перед прогоном времени
    [--size WxH]              # размер растра (по умолчанию 1400x860)
    [--view ship|planet|helio] [--mpp <м/пкс>]   # уровень вида и масштаб камеры
    [--settle-prediction]     # дождаться полного расчёта прогноза до горизонта (без бюджетов)
```

Требования:

1. **Детерминированность**: одинаковые аргументы → пиксельно одинаковый PNG. Прогон времени —
   циклом `AdvanceTo` (как в `.scratch/tools/shapeprobe`), не тиками реального времени;
   `DispatcherTimer` в headless-режиме не запускается, вместо него время драйвера подаётся
   вручную (шов: `GameView` должен уметь создаваться без старта таймера — сегодня он стартует
   в `GameView.cs:221` и завязан на `Stopwatch _clock` `GameView.cs:89`).
2. **`--settle-prediction`**: прогноз считается синхронно до полного горизонта (бюджет
   8 мс/кадр отключается) — иначе скриншот ловит «растущий хвост» и не воспроизводим.
3. Никаких изменений в игровой логике и поведении обычного запуска: режим живёт рядом с
   `Program.Main`, при `--screenshot` не вызывается `StartWithClassicDesktopLifetime`.
4. Ошибки — в лог и ненулевой код выхода; сама игра молча не падает.

## Приёмка

- Из pwsh-консоли DSH (без окна, без фокуса) команда выдаёт PNG за разумное время (< 30 с).
- Повторный запуск с теми же аргументами даёт побайтово тот же PNG.
- Пиксельная проверка по образцу метрологии `verify_43.py`: диск Земли, корабль, линия прогноза
  присутствуют на кадре `--time 3800 --settle-prediction` после прожига 5000 м/с
  (сценарий `content/scenarios/ship-korvet.json`).
- Обычный запуск игры (`KosmoBoy.exe <сценарий> -nogoman`) не изменился.
- Обновить `docs/agents/ui-automation.md`: headless-скриншот — предпочтительный способ
  приёмки, живое окно — только для интерактивных проверок.

## Заметки для реализации

- Рендер: `new RenderTargetBitmap(new PixelSize(w, h))` → `rtb.Render(gameView)` → `Save(path)`
  — API стабильный, не зависит от `CaptureRenderedFrame`.
- Headless-платформа подключается в `BuildAvaloniaApp` ветвлением по аргументам; пакет
  `Avalonia.Headless` добавляется в `KosmoBoy.App.csproj` (не забыть `-p:NuGetAudit=false`
  при сборке по конвенции проекта).
- Если `GameView` окажется жёстко завязан на UI-поток/таймеры сверх ожидаемого — допустим
  минимальный рефакторинг времени (инъекция источника тиков), это не расширение игры.

## Answer

Реализовано в `src/KosmoBoy.App` (тикет закрыт, ждёт ревью лида; коммита нет — по правилу
«один закрытый тикет — один коммит» коммитит лид).

Файлы:

- `src/KosmoBoy.App/ScreenshotArgs.cs` — разбор аргументов `--screenshot/--out/--time/--order/
  --size/--view/--mpp/--settle-prediction` (`--order` — литерал JSON или путь к файлу).
- `src/KosmoBoy.App/ScreenshotMode.cs` — headless-режим: `AppBuilder.Configure<App>().UseSkia()
  .UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })`
  — headless-рендер с настоящим Skia (UseHeadlessDrawing=true давал бы заглушку и пустые PNG);
  `GameView` → Measure/Arrange → `RenderTargetBitmap` → PNG. Коды выхода: 0 успех, 1 сбой
  рендера, 2 аргументы/приказ, 3 сценарий не загрузился; сообщения в stderr.
- `src/KosmoBoy.App/HeadlessOptions.cs` — опции headless-конструирования `GameView`.
- `src/KosmoBoy.App/GameView.cs` — шов времени: внутренний конструктор
  `GameView(string[] args, HeadlessOptions? headless)` подменяет `Stopwatch` виртуальными
  часами (`Func<double> _realTimeSec`), `DispatcherTimer` не стартует; `--settle-prediction`
  передаёт `wallClockBudgetSec = null` в `PredictShip`; `HeadlessAdvanceTo/HeadlessSetView/
  TrySubmitHeadlessOrder` — управление прогоном без UI-событий. Игровая логика не тронута.
- `src/KosmoBoy.App/Program.cs` — ветвление в `Main`: при `--screenshot` → `ScreenshotMode.Run`,
  иначе прежний `StartWithClassicDesktopLifetime`.
- `Directory.Packages.props` + `KosmoBoy.App.csproj` — пакет `Avalonia.Headless` 12.1.6.
- `tests/KosmoBoy.Sim.Tests/ScreenshotArgsTests.cs` — тесты парсера (TDD на шве аргументов).
- `docs/agents/ui-automation.md` — headless-скриншот объявлен предпочтительным способом приёмки.
- `.scratch/tools/verify_51.py` — метрология строгих цветов (пороги (2,4,1) отделяют линию
  прогноза `#4f9bd9` от диска Земли `#4a90d9`), приказ `.scratch/shots/burn.json`.

Приёмка (все команды из `src/KosmoBoy.App/bin/Debug/net10.0`, через
`dotnet .\KosmoBoy.dll` — WinExe не ждётся оператором `&`):

1. PNG за 0,5–0,6 с (лимит 30 с), `exit=0`.
2. Детерминированность: два прогона → SHA256 `2BD56D324360E991…` у обоих файлов
   (также совпадают контрольные кадры корабельного вида).
3. Пиксельная проверка `--time 3800 --settle-prediction` после прожига 5000 м/с prograde
   (`--view planet --mpp 100000`): земля 11981 px (диск в центре), корабль 112 px, прогноз
   45 px вдоль ~600-пиксельной линии → PASS (`python .scratch/tools/verify_51.py <png>`).
   Отступление: в тикете вид/масштаб кадра не заданы; после прожига 5 км/с из LEO корабль
   уходит по гиперболе (~2,5·10⁷ м от Земли к t=3800) и на корабельном виде с м/пкс 20000
   Земля не помещается на экран — взят планетный вид с `--mpp 100000`, где видны все три
   элемента.
4. Обычный запуск не менялся: ветка `else` в `Main` идентична прежнему коду, окно не
   трогали; сборка Debug проходит, тесты — в журнале прогона.
5. `docs/agents/ui-automation.md` обновлён (раздел «Приоритет: headless-скриншот…»).

Наблюдение: `--settle-prediction` на этом кадре не меняет PNG (прогноз успевает замкнуться
в бюджете и так); флаг при этом реально отключает бюджет — проводка проверена кодом
(`GameView` ctor + `UpdateShipPrediction`).
