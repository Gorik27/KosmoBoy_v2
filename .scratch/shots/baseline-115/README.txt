Улики «до тикета 115» (HEAD 46b93ae, «114: характеризационные тесты фаз маневра»), снятые ДО любых
правок в src/. Спека — тикет .scratch/kosmo-boy/issues/115-maneuver-transitions-solver.md.

Все команды — MSYS Bash, из корня репозитория; сценарий content/scenarios/ship-korvet.json,
зерно 1 (по умолчанию). Сводит их один вызов (вывод — <name>.txt, stderr — <name>.err (пустые
удалены), код возврата — <name>.exit):

  bash .scratch/tools/evidence115.sh .scratch/shots/baseline-115

Повторно этот каталог НЕ перегенерировать: это эталон «до». Кадр приёмки — каталог
.scratch/shots/after-115 (та же команда с другим каталогом), сравнение ниже.

Консоль (KosmoBoy.Cli; src/KosmoBoy.Cli/bin/Debug/net10.0/kosmoboy-cli.exe):
  cli-delayed-prograde:  --burn 1000 --burn-at 600 --until 1800 --checkpoint 600 --checkpoint 1000 --nologs
  cli-prograde-3500:     --burn 3500 --until 3600 --checkpoint 1000 --checkpoint 3600 --nologs      (прожиг из ADR 0005)
  cli-retrograde-1000:   --burn 1000 --burn-preset retrograde --until 1200 --checkpoint 600 --nologs
  cli-late-deadline:     --burn 1000 --burn-at 10 --until 600 --checkpoint 10 --checkpoint 600 --nologs

Ironman (AttitudeInertiaDivisor = 1): у KosmoBoy.Cli нет ключа ironman, а парсер аргументов
скриншота отвергает --ironman («screenshot: Unknown option '--ironman'.», код 2), поэтому ironman
снят зондом .scratch/tools/maneuverprobe115 (тот же поток, что CliRunner, но конфигурация
симуляции задаётся явно: divisor 1 = ironman, 100 = по умолчанию). Зонд с divisor 100 даёт вывод,
побайтно равный выводу kosmoboy-cli.exe с теми же аргументами (probe-default-* = cli-*), это
проверка самого зонда. Примеры аргументов зонда:
  maneuverprobe115.exe 1 content/scenarios/ship-korvet.json 1000 prograde 600 1800 600 1000
  maneuverprobe115.exe 1 content/scenarios/ship-korvet.json 3500 prograde immediate 3600 1000 3600
  maneuverprobe115.exe 1 content/scenarios/ship-korvet.json 1000 retrograde immediate 1200 600
  maneuverprobe115.exe 1 content/scenarios/ship-korvet.json 1000 prograde 10 600 10 600

Headless-кадры (приказ .scratch/shots/burn.json = burn prograde 5000 м/с), как в тикетах 110–112:
  dotnet src/KosmoBoy.App/bin/Debug/net10.0/KosmoBoy.dll --screenshot content/scenarios/ship-korvet.json --order .scratch/shots/burn.json --time 400000 --view helio --mpp 1.13e9 --settle-prediction --out .scratch/shots/baseline-115/settle.png
  dotnet src/KosmoBoy.App/bin/Debug/net10.0/KosmoBoy.dll --screenshot content/scenarios/ship-korvet.json --order .scratch/shots/burn.json --time 400000 --view helio --mpp 1.13e9 --live-frames 60 --out .scratch/shots/baseline-115/live.png

Коды возврата: все 0. Хэши состояния мира «до» (sha256 самих .txt см. в Answer тикета):

  cli-delayed-prograde:        600 с b548d854437a90d4, 1000 с a84d500b6c36d14d, 1800 с 900415ff78724a0c
  cli-prograde-3500:           1000 с 5d2f91a31183dd3e, 3600 с 77d78222bea7b09d
  cli-retrograde-1000:         600 с 21bf1a6db9dee29e, 1200 с 8a20391566baccbc
  cli-late-deadline:           10 с 964833ca52675ff4, 600 с c1b13bfa392e105e
  probe-ironman-delayed-prograde: 600 с 22b19d6e5bb8f10d, 1000 с c09acecfc848cf7c, 1800 с 17ca571792e388e6
  probe-ironman-prograde-3500:    1000 с f7b70f6c1a16aee6, 3600 с 6d653484760e3610
  probe-ironman-retrograde-1000:  600 с 831e05839b2ccf04, 1200 с ee1662719ecd7ffc
  probe-ironman-late-deadline:    10 с 46759aecf7f2cd2a, 600 с a8e16339b2c0eeb7

Кадры settle.png и live.png: 1400x860, 84598 байт, SHA256
066a8c97c6375e04f5aeb44a01c5e9afba1c8dc714720804d73d6d7a8239e299 (оба побайтно равны кадрам
.scratch/shots/baseline-110 — с 110 по 114 код мира не менялся).
