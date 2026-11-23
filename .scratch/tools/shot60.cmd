@echo off
rem ??????? ?????? 60: ???? ????? ????? ???????? ?? ????????? ??????.
.\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe --screenshot content\scenarios\ship-korvet.json --order "{""kind"":""burn"",""arguments"":{""preset"":""prograde"",""delta_v_m_s"":5000}}" --time 400000 --view helio --mpp 1.13e9 --settle-prediction --out .scratch\kosmo-boy\issues\frames\60\impl_t400000_helio.png
.\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe --screenshot content\scenarios\ship-korvet.json --order "{""kind"":""burn"",""arguments"":{""preset"":""prograde"",""delta_v_m_s"":13000}}" --time 400000 --view helio --mpp 4.5e9 --settle-prediction --out .scratch\kosmo-boy\issues\frames\60\impl_hyper_t400000_helio.png
.\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe --screenshot content\scenarios\ship-korvet.json --time 600 --view helio --mpp 3e8 --settle-prediction --out .scratch\kosmo-boy\issues\frames\60\impl_planet_t600_helio.png
