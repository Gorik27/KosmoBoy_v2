#!/usr/bin/env bash
# Кадры тикета 132 «до» и «после»: полный набор frames123.sh (три уровня вида,
# запуск без --view, режимы --settle-prediction и --live-frames 60, кадр с узлом,
# маркеры сближения) плюс планетный уровень сценариев орбиты Земли, Луны и
# гелиоцентрического перелёта. Аргументы: корень дерева и каталог результатов.
set -u
tree="${1:?usage: frames132.sh <tree root> <output directory>}"
out="${2:?usage: frames132.sh <tree root> <output directory>}"
mkdir -p "$out"

bash "$(dirname "$0")/frames123.sh" "$tree" "$out"

app="$tree/src/KosmoBoy.App/bin/Debug/net10.0/KosmoBoy.dll"

run() {
  local name="$1"
  shift
  local start=$SECONDS
  dotnet "$@" > "$out/$name.stdout.txt" 2> "$out/$name.err"
  local code=$?
  echo "$code" > "$out/$name.exit"
  printf '%-16s exit=%s  %s s\n' "$name" "$code" "$((SECONDS - start))"
}

for scenario in orbit-earth-low orbit-earth-moon orbit-heliocentric; do
  run "planet-$scenario" "$app" --screenshot "$tree/content/scenarios/$scenario.json" --view planet --settle-prediction --out "$out/planet-$scenario.png"
done
run planet-ship-korvet "$app" --screenshot "$tree/content/scenarios/ship-korvet.json" --view planet --settle-prediction --out "$out/planet-ship-korvet.png"
