#!/usr/bin/env bash
# Кадры тикета 117 «до» и «после» тикета 114: settle-prediction, live-frames 60 и узел
# с отложенным прожигом. Аргументы: корень дерева и каталог результатов. Время кадра
# --live-frames 60 печатается отдельно (пункт 4 тикета 117).
set -u
tree="${1:?usage: frames117.sh <tree root> <output directory>}"
out="${2:?usage: frames117.sh <tree root> <output directory>}"
mkdir -p "$out"

app="$tree/src/KosmoBoy.App/bin/Debug/net10.0/KosmoBoy.dll"
scenario="$tree/content/scenarios/ship-korvet.json"
burn="$tree/.scratch/shots/burn.json"
burnDelayed="$tree/.scratch/shots/burn116_delayed.json"
node="$tree/.scratch/shots/node116.json"

run() {
  local name="$1"
  shift
  local start=$SECONDS
  dotnet "$@" > "$out/$name.stdout.txt" 2> "$out/$name.err"
  local code=$?
  echo "$code" > "$out/$name.exit"
  printf '%-16s exit=%s  %s s\n' "$name" "$code" "$((SECONDS - start))"
}

run settle "$app" --screenshot "$scenario" --order "$burn" --time 400000 --view helio --mpp 1.13e9 --settle-prediction --out "$out/settle.png"
run live "$app" --screenshot "$scenario" --order "$burn" --time 400000 --view helio --mpp 1.13e9 --live-frames 60 --out "$out/live.png"
run node "$app" --screenshot "$scenario" --order "$burnDelayed" --node "$node" --time 400000 --view helio --mpp 1.13e9 --settle-prediction --out "$out/node-settle.png"
