#!/usr/bin/env bash
# Живое окно тикета 138 «наружу»: узел на линии, поперечная Δv +10 000 м/с (драг ползунка
# «Δv радиальная» вправо), ручка «наружу» и пунктир предпросмотра — на трёх орбитах.
# Приёмка называет сценарии orbit-earth-low / orbit-earth-moon / orbit-heliocentric, но во всех
# трёх нет своего корабля (только зонд, «прожив недоступен», как в тикете 137) — проверка на
# временных сценариях frames/138/ship-*.json (корвет на тех же орбитах; в поставку не входят).
# Драйвер — live134_run.ps1 (параметры -Exe, -Out, -Scn, -Steps). Замечания: кнопки «+/−»
# панели узла кликами не нажимаются (проверено), поперечная Δv задаётся драгом ползунка
# (строка «Δv радиальная», y=685); координаты совпадают с пикселями захвата окна; для
# гелиоцентрического сценария перед кликом зум колесом к кораблю; «момент в витке» драгом
# к началу витка, чтобы узел был рядом с кораблём.
set -u
root="C:\\Users\\Georgiy\\dsh_workspace\\KosmoBoy"
exe="${root}\\\\src\\\\KosmoBoy.App\\\\bin\\\\Debug\\\\net10.0\\\\KosmoBoy.exe"
dir="${root}\\\\.scratch\\\\kosmo-boy\\\\issues\\\\frames\\\\138"
frames="${root}/.scratch/kosmo-boy/issues/frames"

# Контент для временных сценариев (не коммитится — восстанавливается скриптом).
for d in systems ships modules; do
  [ -d "$frames/$d" ] || cp -r "content/$d" "$frames/$d"
done

# Временные сценарии: корвет на орбитах из приёмки (создаются, если ещё нет).
make_scn() {
  local file="$frames/138/$1" name="$2" body="$3" a="$4" anomaly="$5"
  [ -f "$file" ] && return 0
  cat > "$file" <<EOF
{
  "format_version": 2,
  "id": "frames138-$name",
  "name": "Корвет для кадров тикета 138 (временный сценарий)",
  "system": "sol",
  "epoch_unix_s": 4102444800,
  "sides": [
    {
      "id": "player",
      "name": "Игрок",
      "ship": "korvet",
      "start": {
        "around": "$body",
        "angle_rad": 0,
        "orbit": {
          "semi_major_axis_m": $a,
          "eccentricity": 0,
          "periapsis_longitude_rad": 0,
          "mean_anomaly_rad": $anomaly
        }
      }
    }
  ]
}
EOF
}
make_scn ship-earth-low.json earth-low earth 6678000 0
make_scn ship-at-moon.json earth-moon earth 384400000 0
make_scn ship-heliocentric.json helio sun 149597870700 1.5707963267948966

run() { # $1 сценарий, $2 префикс кадров, $3 точка клика по линии, $4 зум (пусто — без зума)
  local scn="${dir}\\\\$1" prefix="$2" point="$3" zoom="$4"
  local steps="click:212,112;key:P;wait:300;key:P;wait:500;${zoom}click:${point};wait:1000;drag:925,607,760,607,6;wait:600;drag:800,685,930,685,6;wait:800;snap:${prefix}_ship.png;key:D2;wait:1200;snap:${prefix}_planet.png;key:D3;wait:1500;snap:${prefix}_helio.png;key:D1;wait:800;key:P"
  powershell -NoProfile -ExecutionPolicy Bypass -File .scratch/tools/live134_run.ps1 -Exe "$exe" -Out "$dir" -Scn "$scn" -Steps "$steps" 2>&1 | tail -1
}

echo "== orbit-earth-low (корвет на низкой орбите Земли)"
run ship-earth-low.json earth-low "690,335" ""
echo "== orbit-earth-moon (корвет на орбите лунной дистанции)"
run ship-at-moon.json earth-moon "703,415" "move:712,450;wheel:-9;wait:1500;"
echo "== orbit-heliocentric (корвет на орбите 1 а.е.)"
run ship-heliocentric.json helio "710,415" "move:712,450;wheel:-9;wait:1500;"
