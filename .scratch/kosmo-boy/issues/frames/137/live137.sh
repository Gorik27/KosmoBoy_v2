#!/usr/bin/env bash
# Живое окно тикета 137 (кадры этой папки): временный сценарий ship-at-moon.json
# (орбита лунной дистанции вокруг Земли; в поставке content/scenarios такой сценарий
# без корабля — orbit-earth-moon содержит только зонд, узел в нём поставить нельзя).
# Драйвер — live134_run.ps1 (параметры -Exe, -Out, -Scn, -Steps). Контент (systems,
# ships, modules) копируется из content/ рядом с папкой frames/ — пути контента
# разрешаются относительно родителя каталога сценария.
#
# Пакеты шагов:
#   A (L1/L2/L3) — узел на линии, «момент в витке» в начало, Δv вдоль −50 («против
#      движения»), кадры на трёх уровнях вида; в панели «Узел манёвра» строка
#      «относительно:» меняется Земля → Земля (якорь планетного уровня) → Солнце.
#   B (B2/B3/B4) — «в план», множитель ×10, переключение уровня во время разворота
#      (D3) и прожига (D2), возврат на D1; финальный кадр после прожига.
#   C (C4)       — тот же график пауз без переключений; финальный кадр.
# Результат: масса/Рск/тяга в B4 и C4 совпадают (прожиг исполнен одинаково);
# траектория и состояние не зависят от переключений уровня вида.
set -u
root="C:\\Users\\Georgiy\\dsh_workspace\\KosmoBoy"
exe="${root}\\\\src\\\\KosmoBoy.App\\\\bin\\\\Debug\\\\net10.0\\\\KosmoBoy.exe"
out="${root}\\\\.scratch\\\\kosmo-boy\\\\issues\\\\frames\\\\137"
scn="${root}\\\\.scratch\\\\kosmo-boy\\\\issues\\\\frames\\\\137\\\\ship-at-moon.json"
frames="${root}/.scratch/kosmo-boy/issues/frames"

# Контент для временного сценария (не коммитится — восстанавливается скриптом).
for d in systems ships modules; do
  [ -d "$frames/$d" ] || cp -r "content/$d" "$frames/$d"
done

run() { powershell -NoProfile -ExecutionPolicy Bypass -File .scratch/tools/live134_run.ps1 -Exe "$exe" -Out "$out" -Scn "$scn" -Steps "$1" 2>&1 | tail -1; }

stepsA="click:212,112;key:P;wait:300;key:P;wait:500;click:690,435;wait:1000;drag:955,605,765,605,6;wait:600;move:932,646;click:932,646;click:932,646;click:932,646;click:932,646;click:932,646;move:700,300;wheel:-9;wait:1200;snap:L1_retro_ship.png;key:D2;wait:1800;snap:L2_retro_planet.png;key:D3;wait:1800;snap:L3_retro_helio.png;key:D1;wait:800;key:P"
stepsB="click:212,112;key:P;wait:300;key:P;wait:500;click:690,435;wait:1000;drag:955,605,765,605,6;wait:600;move:932,646;click:932,646;click:932,646;click:932,646;click:932,646;click:932,646;move:726,760;wait:300;click:726,760;wait:600;key:PERIOD;key:PERIOD;key:PERIOD;wait:2500;key:P;wait:300;key:D3;wait:800;snap:B2_turn_helio.png;key:D2;wait:500;key:P;wait:6000;key:P;wait:300;snap:B3_after_burn_planet.png;key:D1;wait:500;key:P;wait:5000;key:P;wait:300;snap:B4_end_ship.png"
stepsC="click:212,112;key:P;wait:300;key:P;wait:500;click:690,435;wait:1000;drag:955,605,765,605,6;wait:600;move:932,646;click:932,646;click:932,646;click:932,646;click:932,646;click:932,646;move:726,760;wait:300;click:726,760;wait:600;key:PERIOD;key:PERIOD;key:PERIOD;wait:2500;key:P;wait:1100;key:P;wait:6000;key:P;wait:800;key:P;wait:5000;key:P;wait:300;snap:C4_end_ship.png"

echo "== A: ручка «против движения» на трёх уровнях"
run "$stepsA"
echo "== B: «в план», переключение уровня во время разворота и прожига"
run "$stepsB"
echo "== C: тот же график без переключений"
run "$stepsC"
