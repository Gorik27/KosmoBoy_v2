#!/usr/bin/env bash
# Кадры тикета 141 «тело отсчёта узла — фиксация при постановке и ручной выбор»:
# полный набор frames137.sh плюс кадры «до»/«после» нового поведения. Аргументы:
# корень дерева и каталог результатов.
set -u
tree="${1:?usage: frames141.sh <tree root> <output directory>}"
out="${2:?usage: frames141.sh <tree root> <output directory>}"
mkdir -p "$out"

bash "$(dirname "$0")/frames137.sh" "$tree" "$out"

app="$tree/src/KosmoBoy.App/bin/Debug/net10.0/KosmoBoy.dll"
frames="$tree/.scratch/kosmo-boy/issues/frames/141"

run() {
  local name="$1"
  shift
  local start=$SECONDS
  dotnet "$@" > "$out/$name.stdout.txt" 2> "$out/$name.err"
  local code=$?
  echo "$code" > "$out/$name.exit"
  printf '%-24s exit=%s  %s s\n' "$name" "$code" "$((SECONDS - start))"
}

# Узел с радиальной Δv 2000 м/с; «до» — сборка до тикета 141 (HEAD без правок),
# «после» — с явным frame_body_id earth. На планетном уровне тело рамки — Земля
# в обеих сборках: кадры побайтно равны. На гелиоцентрическом разница тел отсчёта
# субпиксельная (mpp 1.13e9), видимое закрепление — панель живого окна (см. README).
for view in planet helio; do
  if [ "$view" = planet ]; then mpp=4e7; else mpp=1.13e9; fi
  run "141-node-$view" "$app" --screenshot "$tree/content/scenarios/ship-korvet.json" \
    --node "$frames/node141.json" --time 0 --view "$view" --mpp "$mpp" \
    --settle-prediction --out "$out/141-node-$view.png"
  run "141-node-earth-$view" "$app" --screenshot "$tree/content/scenarios/ship-korvet.json" \
    --node "$frames/node141-earth.json" --time 0 --view "$view" --mpp "$mpp" \
    --settle-prediction --out "$out/141-node-earth-$view.png"
done

# Неизвестный body — ошибка аргумента (exit 2).
run 141-node-badbody "$app" --screenshot "$tree/content/scenarios/ship-korvet.json" \
  --node "$frames/node141-badbody.json" --time 0 --view planet --out "$out/141-node-badbody.png"
