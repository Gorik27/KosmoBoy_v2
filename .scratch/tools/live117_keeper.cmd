@echo off
rem Хранитель живого окна тикета 117: запускает игру и держит cmd 4 часа,
rem чтобы окно не умерло вместе с родительской задачей.
start "" "C:\Users\Georgiy\dsh_workspace\KosmoBoy\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe" "C:\Users\Georgiy\dsh_workspace\KosmoBoy\content\scenarios\ship-korvet.json" -nogoman
timeout /t 14400 /nobreak > nul
