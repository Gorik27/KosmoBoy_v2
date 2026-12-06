#!/usr/bin/env bash
# Кадры тикета 121 «до» и «после»: три уровня вида (--view ship / planet / helio),
# запуск без --view (якорное правило), режимы --settle-prediction и --live-frames 60,
# кадр с узлом. Гелиоцентрический уровень повторяет драйвер frames117.sh.
# Аргументы: корень дерева и каталог результатов.
set -u
tree="${1:?usage: frames121.sh <tree root> <output directory>}"
out="${2:?usage: frames121.sh <tree root> <output directory>}"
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

for view in ship planet helio; do
  run "settle-$view" "$app" --screenshot "$scenario" --order "$burn" --time 400000 --view "$view" --mpp 1.13e9 --settle-prediction --out "$out/settle-$view.png"
  run "live-$view" "$app" --screenshot "$scenario" --order "$burn" --time 400000 --view "$view" --mpp 1.13e9 --live-frames 60 --out "$out/live-$view.png"
done

run settle-noview "$app" --screenshot "$scenario" --order "$burn" --time 400000 --mpp 1.13e9 --settle-prediction --out "$out/settle-noview.png"
run live-noview "$app" --screenshot "$scenario" --order "$burn" --time 400000 --mpp 1.13e9 --live-frames 60 --out "$out/live-noview.png"
run node-settle-helio "$app" --screenshot "$scenario" --order "$burnDelayed" --node "$node" --time 400000 --view helio --mpp 1.13e9 --settle-prediction --out "$out/node-settle-helio.png"
