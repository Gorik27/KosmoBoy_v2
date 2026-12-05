#!/usr/bin/env bash
# Отпечатки тикета 117: консольные и зондовые прогоны с манёврами «до» и «после» тикета 114.
# Аргументы: корень дерева (репозиторий или .scratch/wt-010c45e) и каталог для результатов.
# Прогон делается из корня указанного дерева, сценарий и бинарники берутся из него же.
set -u
tree="${1:?usage: evidence117.sh <tree root> <output directory>}"
out="${2:?usage: evidence117.sh <tree root> <output directory>}"
mkdir -p "$out"

cli="$tree/src/KosmoBoy.Cli/bin/Debug/net10.0/kosmoboy-cli.exe"
probe115="$tree/.scratch/tools/maneuverprobe115/bin/Debug/net10.0/maneuverprobe115.exe"
probe117="$tree/.scratch/tools/maneuverprobe117/bin/Debug/net10.0/maneuverprobe117.exe"
app="$tree/src/KosmoBoy.App/bin/Debug/net10.0/KosmoBoy.dll"
scenario=content/scenarios/ship-korvet.json

run() {
  local name="$1"
  shift
  local start=$SECONDS
  "$@" > "$out/$name.txt" 2> "$out/$name.err"
  local code=$?
  echo "$code" > "$out/$name.exit"
  printf '%-45s exit=%s  %s s\n' "$name" "$code" "$((SECONDS - start))"
}

pushd "$tree" > /dev/null

echo "== консоль KosmoBoy.Cli (зерно 1, --nologs) =="
run cli-delayed-prograde "$cli" "$scenario" --burn 1000 --burn-at 600 --until 1800 --checkpoint 600 --checkpoint 1000 --nologs
run cli-prograde-3500 "$cli" "$scenario" --burn 3500 --until 3600 --checkpoint 1000 --checkpoint 3600 --nologs
run cli-retrograde-1000 "$cli" "$scenario" --burn 1000 --burn-preset retrograde --until 1200 --checkpoint 600 --nologs
run cli-late-deadline "$cli" "$scenario" --burn 1000 --burn-at 10 --until 600 --checkpoint 10 --checkpoint 600 --nologs

echo "== зонд maneuverprobe115: ironman (делитель инерции 1) =="
run probe-ironman-delayed-prograde "$probe115" 1 "$scenario" 1000 prograde 600 1800 600 1000
run probe-ironman-prograde-3500 "$probe115" 1 "$scenario" 3500 prograde immediate 3600 1000 3600
run probe-ironman-retrograde-1000 "$probe115" 1 "$scenario" 1000 retrograde immediate 1200 600
run probe-ironman-late-deadline "$probe115" 1 "$scenario" 1000 prograde 10 600 10 600

echo "== зонд maneuverprobe117: отмена во время прожига и два корабля =="
run probe117-default-cancel-during-burn "$probe117" cancel 100 "$scenario" 600 700 1000
run probe117-ironman-cancel-during-burn "$probe117" cancel 1 "$scenario" 600 700 1000
run probe117-default-two-ships "$probe117" twoships 100 content/scenarios/detection-approach.json 400 800
run probe117-ironman-two-ships "$probe117" twoships 1 content/scenarios/detection-approach.json 400 800

popd > /dev/null
# sha256sum вычисляется вызывающим по обоим каталогам
