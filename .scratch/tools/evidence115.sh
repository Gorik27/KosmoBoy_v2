#!/usr/bin/env bash
# Отпечатки тикета 115: консольные прогоны с манёврами и кадры headless-рендера «до» и «после»
# переключения мира на решатель ManeuverTransitions. Аргумент — каталог для результатов
# (.scratch/shots/baseline-115 или .scratch/shots/after-115); запуск из корня репозитория.
# Консоль не умеет ironman (нет ключа, сценарий не задаёт AttitudeInertiaDivisor), поэтому
# ironman-прогоны делает зонд .scratch/tools/maneuverprobe115 тем же потоком приказов и тем же
# ReportText; прогоны с делителем 100 — сверка зонда с консолью (должны совпасть побитово).
set -u
out="${1:?usage: evidence115.sh <output directory>}"
mkdir -p "$out"

cli=src/KosmoBoy.Cli/bin/Debug/net10.0/kosmoboy-cli.exe
probe=.scratch/tools/maneuverprobe115/bin/Debug/net10.0/maneuverprobe115.exe
app=src/KosmoBoy.App/bin/Debug/net10.0/KosmoBoy.dll
scenario=content/scenarios/ship-korvet.json

run() {
  # run <имя файла> <команда...>: stdout в файл, stderr в <имя>.err, код возврата в <имя>.exit
  local name="$1"
  shift
  local start=$SECONDS
  "$@" > "$out/$name.txt" 2> "$out/$name.err"
  local code=$?
  echo "$code" > "$out/$name.exit"
  printf '%-40s exit=%s  %s s  %s lines\n' "$name" "$code" "$((SECONDS - start))" "$(wc -l < "$out/$name.txt")"
}

echo "== консоль KosmoBoy.Cli (зерно 1, --nologs) =="
run cli-delayed-prograde "$cli" "$scenario" --burn 1000 --burn-at 600 --until 1800 --checkpoint 600 --checkpoint 1000 --nologs
run cli-prograde-3500 "$cli" "$scenario" --burn 3500 --until 3600 --checkpoint 1000 --checkpoint 3600 --nologs
run cli-retrograde-1000 "$cli" "$scenario" --burn 1000 --burn-preset retrograde --until 1200 --checkpoint 600 --nologs
run cli-late-deadline "$cli" "$scenario" --burn 1000 --burn-at 10 --until 600 --checkpoint 10 --checkpoint 600 --nologs

echo "== зонд maneuverprobe115: ironman (делитель инерции 1) =="
run probe-ironman-delayed-prograde "$probe" 1 "$scenario" 1000 prograde 600 1800 600 1000
run probe-ironman-prograde-3500 "$probe" 1 "$scenario" 3500 prograde immediate 3600 1000 3600
run probe-ironman-retrograde-1000 "$probe" 1 "$scenario" 1000 retrograde immediate 1200 600
run probe-ironman-late-deadline "$probe" 1 "$scenario" 1000 prograde 10 600 10 600

echo "== зонд, делитель 100: сверка с консолью =="
run probe-default-delayed-prograde "$probe" 100 "$scenario" 1000 prograde 600 1800 600 1000
run probe-default-prograde-3500 "$probe" 100 "$scenario" 3500 prograde immediate 3600 1000 3600
run probe-default-retrograde-1000 "$probe" 100 "$scenario" 1000 retrograde immediate 1200 600
run probe-default-late-deadline "$probe" 100 "$scenario" 1000 prograde 10 600 10 600

# Ключ --ironman в headless-скриншот не проходит: разбор аргументов скриншота его отвергает
# («screenshot: Unknown option '--ironman'.», код 2), поэтому ironman-доказательство — зонд выше.
echo "== кадры headless-рендера KosmoBoy.App (1400x860, приказ burn prograde 5000, t = 400 000 с) =="
run shot-settle dotnet "$app" --screenshot "$scenario" --order .scratch/shots/burn.json --time 400000 --view helio --mpp 1.13e9 --settle-prediction --out "$out/settle.png"
run shot-live dotnet "$app" --screenshot "$scenario" --order .scratch/shots/burn.json --time 400000 --view helio --mpp 1.13e9 --live-frames 60 --out "$out/live.png"
rm -f "$out"/shot-*.txt
sha256sum "$out"/*.txt "$out"/*.png | sed "s#$out/##"
