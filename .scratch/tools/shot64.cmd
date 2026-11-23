@echo off
rem Krasnyy kadr tiketa 64: planovaya liniya obryvaetsya po periodu tekushchey orbity.
.\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe --screenshot content\scenarios\ship-korvet.json --order "{""kind"":""burn"",""arguments"":{""preset"":""prograde"",""delta_v_m_s"":1500}}" --time 100 --view planet --mpp 3e4 --settle-prediction --out .scratch\kosmo-boy\issues\frames\64\red_t100_planet.png

