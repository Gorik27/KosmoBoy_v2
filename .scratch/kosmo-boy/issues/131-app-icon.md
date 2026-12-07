# 131. Иконка приложения: файл .exe, ярлык и окно

Type: task
Status: resolved
Blocked by: —

## Question

Задать игре иконку (источник: `artifacts/kosmoboy.ico`, файл вне репозитория — каталог `artifacts/` в `.gitignore`). Иконка должна отображаться:

1. в панели задач (окно игры);
2. у файла игры `KosmoBoy.exe` в проводнике;
3. у ярлыка игры (ярлык наследует иконку из ресурсов `.exe` — отдельной работы не требует, проверяется вместе с п. 2).

## Что сделать

1. Копия иконки в репозитории: `src/KosmoBoy.App/Assets/kosmoboy.ico` (содержимое — из `artifacts/kosmoboy.ico`; байтовая копия).
2. `src/KosmoBoy.App/KosmoBoy.App.csproj`:
   - `<ApplicationIcon>Assets\kosmoboy.ico</ApplicationIcon>` — иконка вшивается в ресурсы `.exe` (проводник и ярлык);
   - файл `Assets/kosmoboy.ico` объявлен `<AvaloniaResource Include="Assets/kosmoboy.ico" />` — для `Window.Icon`.
3. `src/KosmoBoy.App/MainWindow.cs`: в конструкторе `Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://KosmoBoy/Assets/kosmoboy.ico")))` — иконка окна и панели задач.

## Критерии приёмки

- Сборка `dotnet build` проходит; юнит-тесты (`tests/KosmoBoy.Sim.Tests/bin/Debug/net10.0/KosmoBoy.Sim.Tests.exe`) зелёные.
- В собранном `KosmoBoy.exe` есть ресурс иконки: `rcedit`-эквивалент — проверка, что `.exe` содержит группу иконок (проверяется PowerShell-чтением ресурсов либо просто запуском и наблюдением окна).
- Живое окно показывает иконку в панели задач и в заголовке.
- Headless-режим (`--screenshot`) не ломается: `Icon` назначается в конструкторе окна, headless-скриншоты окно не создают.

## Answer

Сделано.

- Иконка хранится в репозитории: `src/KosmoBoy.App/Assets/kosmoboy.ico` — байтовая копия `artifacts/kosmoboy.ico` (`cmp` — совпадают); каталог `artifacts/` в `.gitignore`, поэтому источник для сборки перенесён в дерево проекта.
- `src/KosmoBoy.App/KosmoBoy.App.csproj`: `<ApplicationIcon>Assets\kosmoboy.ico</ApplicationIcon>` (иконка вшивается в ресурсы `.exe` — проводник и ярлык) и `<AvaloniaResource Include="Assets/kosmoboy.ico" />` (источник для `Window.Icon`).
- `src/KosmoBoy.App/MainWindow.cs`: `Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://KosmoBoy/Assets/kosmoboy.ico")))` — иконка окна и панели задач. Назначение в конструкторе окна; headless-режим окно не создаёт и не затронут.
- Проверки:
  - сборка `dotnet build` — без ошибок и предупреждений по проекту;
  - ресурсы собранного `.exe` проверены разбором PE-таблицы ресурсов: присутствуют `RT_ICON (3)` и `RT_GROUP_ICON (14)`;
  - headless-скриншот `--screenshot content/scenarios/ship-korvet.json --out .scratch/shots/shot131_icon_smoke.png` — успешен (1400x860);
  - юнит-тесты `KosmoBoy.Sim.Tests.exe`: 795/795.
- Ярлык наследует иконку из ресурсов `.exe` — отдельной работы не требует.
- **Публикация отложена**: пока идёт работа агента по тикетам 128/129 (общие `bin`/`artifacts/publish`), `scripts/publish.ps1` не запускался. Опубликовать новую сборку после их завершения.
