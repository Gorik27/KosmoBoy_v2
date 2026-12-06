#!/usr/bin/env bash
# Кадры тикета 123 «до» и «после»: девять прогонов frames121.sh (три уровня вида,
# запуск без --view, режимы --settle-prediction и --live-frames 60, кадр с узлом)
# плюс два кадра с маркерами сближения (--target mars, планетный и гелиоцентрический
# уровни; команды восстановлены по образцам proto103 — маркеры видны в обоих кадрах).
# Аргументы: корень дерева и каталог результатов.
set -u
tree="${1:?usage: frames123.sh <tree root> <output directory>}"
out="${2:?usage: frames123.sh <tree root> <output directory>}"
mkdir -p "$out"

bash "$(dirname "$0")/frames121.sh" "$tree" "$out"

app="$tree/src/KosmoBoy.App/bin/Debug/net10.0/KosmoBoy.dll"
scenario="$tree/content/scenarios/ship-korvet.json"
burn="$tree/.scratch/shots/burn.json"

run() {
  local name="$1"
  shift
  local start=$SECONDS
  dotnet "$@" > "$out/$name.stdout.txt" 2> "$out/$name.err"
  local code=$?
  echo "$code" > "$out/$name.exit"
  printf '%-16s exit=%s  %s s\n' "$name" "$code" "$((SECONDS - start))"
}

run target-settle-helio "$app" --screenshot "$scenario" --order "$burn" --time 400000 --target mars --view helio --mpp 1.13e9 --settle-prediction --out "$out/target-settle-helio.png"
run target-settle-planet "$app" --screenshot "$scenario" --order "$burn" --time 400000 --target mars --view planet --mpp 1.13e9 --settle-prediction --out "$out/target-settle-planet.png"
