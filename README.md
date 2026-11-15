# KosmoBoy

2D-симулятор космического боя в жёсткой научной фантастике: настоящие орбиты, конечное топливо, ракеты, летящие часами, и обнаружение с задержкой света. Проект в разработке; проектные решения и порядок сборки — в `.scratch/kosmo-boy/` (`map.md`, `issues/`), термины — в `CONTEXT.md`.

Сейчас закрыт милестоун 0 (тикет 15): четыре проекта собираются, единственный фасад симуляции отдаёт заглушки, консоль прогоняет сценарий и печатает отчёт. Физики ещё нет.

## Требования

- .NET SDK 10.0 (проект целится в `net10.0`).
- Windows x64 для интерфейса; консоль собирается и под `linux-x64`.
- Интерфейс — Avalonia 12; игрового движка нет.

## Состав решения

| Проект | Что содержит |
|---|---|
| `src/KosmoBoy.Sim` | Ядро: единственный фасад `Simulation`, данные сценария, снимок мира, отчёт, события |
| `src/KosmoBoy.App` | Окно Avalonia (на милестоуне 0 — заглушка) |
| `src/KosmoBoy.Cli` | Headless-прогон: сценарий на входе, отчёт на выходе |
| `tests/KosmoBoy.Sim.Tests` | Тесты xUnit через фасад; T21 гоняет консольный путь (`KosmoBoy.Cli`) |

Контент — `content/`: сейчас это сценарий песочницы `content/scenarios/sandbox-default.json`.

## Сборка, тесты, публикация

```powershell
dotnet build
dotnet test
```

Тестовый проект — исполняемая программа на xunit.v3: `dotnet test` запускает её через Microsoft.Testing.Platform. Если тестовый хост не запускается (например, в среде, где запрещены именованные каналы), тот же набор прогоняется напрямую:

```powershell
tests\KosmoBoy.Sim.Tests\bin\Debug\net10.0\KosmoBoy.Sim.Tests.exe
```

Публикация консоли — самодостаточной папкой, без установщика:

```powershell
dotnet publish src/KosmoBoy.Cli -c Release -r win-x64 --self-contained -o artifacts/publish/win-x64
dotnet publish src/KosmoBoy.Cli -c Release -r linux-x64 --self-contained -o artifacts/publish/linux-x64
```

Если сборка идёт в среде без доступа на запись в `%LOCALAPPDATA%` (например, в песочнице), задача телеметрии Avalonia падает на своём журнале; перед сборкой задайте `AVALONIA_TELEMETRY_OPTOUT=1`.

```powershell
$env:AVALONIA_TELEMETRY_OPTOUT = "1"
```

## Прогон консоли

```powershell
dotnet run --project src/KosmoBoy.Cli -- content/scenarios/sandbox-default.json
dotnet run --project src/KosmoBoy.Cli -- content/scenarios/sandbox-default.json --seed 7 --until 3600
```

Опубликованная консоль ищет сценарии в папке `scenarios/` рядом с исполняемым файлом:

```powershell
artifacts/publish/win-x64/kosmoboy-cli.exe artifacts/publish/win-x64/scenarios/sandbox-default.json
```

Отчёт детерминирован: время, короткий хеш состояния (16 hex-цифр) и число событий. Повторный прогон того же сценария с тем же зерном даёт тот же отчёт и хеш (тест T21).

## Правила шва

- Единственный вход в мир — `Simulation`: `Create`, `AdvanceTo`, `Submit`, `Observe`, `Snapshot`, `Report`, `DrainEvents`. Клиент не создаёт объекты мира и не двигает их.
- `Observation` — сенсорная картина стороны; истинные чужие положения отдаёт только `Snapshot` (сохранение, тесты, отладочный слой).
- В расчёте нет системных часов, файлов, сети и вывода в консоль; это проверяет архитектурный тест по IL сборки `KosmoBoy.Sim`. Файл сценария открывает консоль и отдаёт ядру поток.
- Тесты говорят только на языке фасада; фикстуры — обычный контент, который можно прогонять консолью. Отдельно тесты проверяют саму консоль (`CliRunner`), иначе T21 проверял бы копию консольного пути, а не его.
