# 55. Клавиша F3: чит refuel из пользовательского интерфейса

```
Type: task
Status: resolved
Blocked by: —
```

## Проблема

Отладочный приказ `refuel` (тикет 54) доступен только из headless-режима
(`--order '{"kind":"refuel"}'`) и тестов. В живом окне пополнить баки нечем:
для отладки маневров в интерфейсе приходится перезапускать прогон.

## Решение (ТЗ)

Привязка `debug.refuel` → `F3` в `Keymap.Defaults` (`src/KosmoBoy.App/UiSettings.cs`);
обработчик в `GameView` подаёт приказ `OrderKind.Refuel` своему кораблю — тем же
путём, что `burn.execute` (`ExecuteBurn`): проверка `Ended`, проверка своего корабля,
`Submit`, `DrainEvents`, `RefreshState`, баннер «Баки пополнены из интерфейса».

1. `UiSettings.cs`: `["debug.refuel"] = "F3"`.
2. `GameView.cs`: `case "debug.refuel"` в обработчике клавиш; метод `SubmitRefuel()`
   — образец `ExecuteBurn()`, аргументы приказа — пустой `JsonObject` (лишние
   аргументы приказ отклоняет сам).
3. Справка F1 (`GameView.cs`, список клавиш) — строка про F3.
4. `docs/ui-controls.md` — пункт в «Служебных режимах» и строка в таблице клавиш
   (правило: правишь раскладку — правь документ).
5. `content/ui/keybindings.json`, если перечисляет привязки, — дополнить.

Приказ остаётся читом: в Ironman не блокируем (это отладочное удобство, тикет 54
железной границы для него не ставил), боевой механикой и ИИ не используется.

## Приёмка

- Сборка и полный набор `KosmoBoy.Sim.Tests` зелёные.
- Headless-проверка невозможна (клавиатуры в headless нет): нажатие F3 покрыто
  тем, что `debug.refuel` идёт через общий разбор `Keymap` и тот же
  `Simulation.Submit`, что проверены тестами тикета 54.
- Документация: этот тикет, строка в `map.md`, `docs/ui-controls.md`.

## Answer

Реализовано по ТЗ:

- `src/KosmoBoy.App/UiSettings.cs:42`: `["debug.refuel"] = "F3"` в `Keymap.Defaults`.
- `src/KosmoBoy.App/GameView.cs:1451-1453`: `case "debug.refuel"` → `SubmitRefuel()`;
  `SubmitRefuel()` (GameView.cs:1306) — образец `ExecuteBurn()`: проверка `Ended`
  и своего корабля, `Submit(OrderKind.Refuel)` с пустым `JsonObject`, `DrainEvents`,
  `RefreshState`, баннер «Баки пополнены из интерфейса (отладочный чит)».
- `content/ui/keybindings.json`: `"debug.refuel": "F3"`.
- Справка F1: строка «F3 — пополнить баки (отладочный чит refuel)».
- `docs/ui-controls.md`: пункт F3 в «Служебных режимах» и строка в таблице клавиш.
- Тест `tests/KosmoBoy.Sim.Tests/KeymapDefaultsTests.cs`:
  `Debug_refuel_is_bound_to_F3` — привязка и обратный поиск по клавише.
- Набор тестов: 258/258 зелёные (было 257).
- Headless-кадр `.scratch/shot55_default.png` — интерфейс рендерится; нажатие
  клавиши в headless недоступно, путь F3 → `SubmitRefuel` → приказ `refuel`
  покрыт связкой теста привязки и тестов приказа тикета 54.

## Заметки

- Сборка в песочнице DSH падала молча на дочернем узле MSBuild внутри графа
  restore (silent child-node failure); restore и build тестов выполнены с
  разовым повышением прав. Остальные шаги — в обычной песочнице.
- Один закрытый тикет — один коммит; после закрытия — публикация
  (`scripts\publish.ps1`).
