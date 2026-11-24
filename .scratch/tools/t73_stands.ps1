# Стенды тикета 73: headless-прогоны консоли с диагностическим логом (тикет 72).
# Каждый стенд - свой каталог лога (.scratch\logs-t73\<имя>), эскалация --until для
# проверки нелинейности времени прогона. Запуск из корня репозитория:
#   pwsh -File .scratch\tools\t73_stands.ps1
# Лог каждого прогона: .scratch\logs-t73\<имя>\log-*.txt (KOSMOBOY_LOG_DIR).
# Отчёт о времени: печатается в stdout, дублируется в .scratch\logs-t73\timings.txt.

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot\..\..

$exe = 'src\KosmoBoy.Cli\bin\Debug\net10.0\kosmoboy-cli.exe'
$root = '.scratch\logs-t73'
New-Item -ItemType Directory -Force -Path $root | Out-Null
$timings = "$root\timings.txt"
"KosmoBoy ticket 73 stands, $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')" | Set-Content $timings

function Run-Stand {
    param([string]$Name, [string[]]$CliArgs)
    $logDir = "$root\$Name"
    if (Test-Path $logDir) { Remove-Item $logDir -Recurse -Force }
    $env:KOSMOBOY_LOG_DIR = [System.IO.Path]::GetFullPath($logDir)
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    & $exe @CliArgs > "$root\$Name.out.txt" 2> "$root\$Name.err.txt"
    $code = $LASTEXITCODE
    $sw.Stop()
    $line = '{0} exit={1} wall_ms={2} args={3}' -f $Name, $code, [math]::Round($sw.Elapsed.TotalMilliseconds, 0), ($CliArgs -join ' ')
    $line | Tee-Object -FilePath $timings -Append
}

# A: межпланетный перелёт (прожиг 13 км/с на уход, шаг растёт до предела 21600 с)
Run-Stand 'A-transit-1e5'  @('content\scenarios\ship-korvet.json','--burn','13000','--burn-at','3600','--until','1e5')
Run-Stand 'A-transit-1e6'  @('content\scenarios\ship-korvet.json','--burn','13000','--burn-at','3600','--until','1e6')
Run-Stand 'A-transit-1e7'  @('content\scenarios\ship-korvet.json','--burn','13000','--burn-at','3600','--until','1e7')

# B: окрестность Земли с дроблением шага (НОО, шаг правила ~17 с)
Run-Stand 'B-leo-1e5'      @('content\scenarios\orbit-earth-low.json','--until','1e5')
Run-Stand 'B-leo-1e6'      @('content\scenarios\orbit-earth-low.json','--until','1e6')
Run-Stand 'B-leo-3.6e6'    @('content\scenarios\orbit-earth-low.json','--until','3.6e6')

# B-moon: окрестность Луны (шаг правила ~20 с у поверхности)
Run-Stand 'B-moon-1e6'     @('content\scenarios\orbit-earth-moon.json','--until','1e6')

# C: два корабля - квант сенсоров 0,25 с зажимает шаг (кандидат воспроизведения зависания)
Run-Stand 'C-approach-3.6e4' @('content\scenarios\detection-approach.json','--until','3.6e4')
Run-Stand 'C-approach-3.6e5' @('content\scenarios\detection-approach.json','--until','3.6e5')
Run-Stand 'C-approach-1e6'   @('content\scenarios\detection-approach.json','--until','1e6')

# D: квант автопилота 0,1 с во время разворота перед прожигом
Run-Stand 'D-turn'         @('content\scenarios\ship-korvet.json','--burn','1500','--burn-at','3600','--until','7200')

# E: событийное дробление (перигелий, столкновение)
Run-Stand 'E-perihelion'   @('content\scenarios\event-perihelion.json','--until','3600')
Run-Stand 'E-collision'    @('content\scenarios\collision-debug.json','--until','3600')

"done" | Tee-Object -FilePath $timings -Append
