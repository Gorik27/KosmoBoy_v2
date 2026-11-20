# 57. Сборка App падает на телеметрии Avalonia в песочнице

Type: task
Status: resolved
Blocked by: —

## Постановка

В песочнице DSH (`workspace-write`) сборка `KosmoBoy.App` (и, как следствие, тестового проекта, который на него ссылается) падает с ошибкой:

```
C:\Users\Georgiy\.nuget\packages\avalonia.buildservices\11.3.2\buildTransitive\Avalonia.BuildServices.targets(9,9):
error MSB4018: System.UnauthorizedAccessException: Access to the path
'C:\Users\Georgiy\AppData\Local\AvaloniaUI\BuildServices\buildtasks.log' is denied.
```

Пакет `avalonia.buildservices` пишет телеметрический лог вне workspace, песочница запись запрещает. Дополнительно: при сборке через дерево проектов (тесты → App) ошибка глотается — MSBuild печатает «Ошибок: 0» при exit 1, потому что сообщение теряется на дочернем узле при обычном вызове `dotnet build`.

## Answer

Выяснились две независимые причины, лечение разное:

1. **Реальная ошибка (MSB4018) убрана в репозитории.** Задача телеметрии `AvaloniaStatsTask` в `Avalonia.BuildServices.targets` исполняется по условию `$(UsedAvaloniaProducts) != ''`; пакет `avalonia` дополняет это свойство в своих props (импортируются до тела csproj), а BuildServices.targets — после, поэтому переопределение в csproj или `Directory.Build.props` не срабатывает. Проверено практически: пустое значение в `Directory.Build.targets` выживает до вычисления условия и задача не запускается во всех проектах сразу. В `Directory.Build.targets` добавлено `<UsedAvaloniaProducts></UsedAvaloniaProducts>` — задача не запускается во всех проектах сразу. Лицензионная логика Avalonia 12 не затронута: задача только пишет статистику.
2. **Молчаливый exit 1 при «Ошибок: 0» — ограничение песочницы, не проекта.** Даже после устранения MSB4018 многопроцессная сборка (`dotnet build` без `-m:1`) в песочнице DSH падает без единой напечатанной ошибки: дочерние узлы MSBuild общаются через именованные каналы, которые песочница запрещает. `dotnet test` не работает по той же причине (тест-хост: `UnauthorizedAccessException` в `System.IO.Pipes.NamedPipeClientStream.TryConnect`), телеметрия Microsoft.Testing.Platform тут ни при чём (opt-out не помогает). Лечение — правило в `AGENTS.md`: `dotnet build` в песочнице только с `$env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER='1' -nodeReuse:false -m:1`; тесты — прямым вызовом `tests\KosmoBoy.Sim.Tests\bin\Debug\net10.0\KosmoBoy.Sim.Tests.exe` (проверено: 290 тестов, 0 провалено).

Заодно численной пробой подтверждена точность прогноза солнечной орбиты при ускорении времени (исходный вопрос тикета): при варпе кусками до 20 суток траектория мира побитово совпадает с эталонной, расхождение прогноза с фактом — только ошибка интерполяции Эрмита между узлами (≤ 6,5 м на орбите 0,1 а.е., относительная ~4·10⁻¹⁰). Механика тикета 17 корректна, новых тикетов по физике не нужно.
