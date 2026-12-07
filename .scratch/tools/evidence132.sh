#!/usr/bin/env bash
# Кадры приёмки тикета 132 «рамка планетного уровня — якорь планетного уровня».
# Аргументы: корень дерева и каталог результатов (по умолчанию .scratch/kosmo-boy/issues/frames/132).
set -u
tree="${1:-$(cd "$(dirname "$0")/../.." && pwd)}"
out="${2:-$tree/.scratch/kosmo-boy/issues/frames/132}"
mkdir -p "$out"

app="$tree/src/KosmoBoy.App/bin/Debug/net10.0/KosmoBoy.dll"
burn="$tree/.scratch/shots/burn.json"
orbit="$tree/content/scenarios/orbit-earth-low.json"
korvet="$tree/content/scenarios/ship-korvet.json"

run() {
  local name="$1"; shift
  local start=$SECONDS
  dotnet "$@" > "$out/$name.stdout.txt" 2> "$out/$name.err"
  local code=$?
  echo "$code" > "$out/$name.exit"
  printf '%-28s exit=%s  %s s\n' "$name" "$code" "$((SECONDS - start))"
}

# 1. Орбита Земли на планетном уровне — без изменений относительно «до».
run earth-orbit-planet "$app" --screenshot "$orbit" --view planet --settle-prediction --out "$out/earth-orbit-planet.png"

# 2. После отлёта от Земли (--time 400000): Земля ещё ближайшая планета (якорь) —
#    линия прогноза и корабль видны в рамке Земли; подсказка только о смене
#    доминирующего тела (Земля → Солнце), подсказки якоря нет.
run departure-earth-frame "$app" --screenshot "$korvet" --order "$burn" --time 400000 --view planet --mpp 400000 --settle-prediction --out "$out/departure-earth-frame.png"

# 3. Смена ближайшей планеты в полёте (--time 20000000): подсказка
#    «Ближайшая планета сменилась: Земля → Венера», камера перешла к Венере,
#    линия прогноза перебазирована в рамку Венеры. anchor-change-mid-flight.png —
#    вид по умолчанию; anchor-change-mid-flight-wide.png — --mpp 5e8, видно,
#    что синяя линия прогноза идёт к Венере, а корабль — у нижнего края.
run anchor-change-mid-flight "$app" --screenshot "$korvet" --order "$burn" --time 20000000 --view planet --settle-prediction --out "$out/anchor-change-mid-flight.png"
run anchor-change-mid-flight-wide "$app" --screenshot "$korvet" --order "$burn" --time 20000000 --view planet --mpp 5e8 --settle-prediction --out "$out/anchor-change-mid-flight-wide.png"
