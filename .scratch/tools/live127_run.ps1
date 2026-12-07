# Тикет 127: живое окно «до»/«после» — призрак на линии прогноза на трёх уровнях
# (D1/D2/D3), установка узла кликом в точку призрака, перетаскивание узла по линии
# и через виток, пунктирная линия предпросмотра, маркеры сближения (при выбранной цели).
# По образцу live126_run.ps1 (запуск, z-порядок, фокус, PrintWindow) с шагами узлов
# из node106_live.ps1 / node81_live3.ps1 (наведение, клик, перетаскивание на линии).
# Параметры: -Exe, -Out, -Scn, -Steps, -KeepRunning. Пакет шагов один и тот же для
# «до» и «после» — кадры воспроизводимы.
# Шаги (через ';'):
#   key:ИМЯ  — клавиша (P,D1,D2,D3,H,PERIOD,COMMA) через PostMessage
#   snap:имя.png
#   move:x,y       — наведение курсора (окно поднимается в z-порядке, фокус)
#   click:x,y      — клик реальной мышью
#   drag:x1,y1,x2,y2[,шагов] — LDown, промежуточные move, LUp (реальная мышь)
#   wait:мс
#   py:кадр.png,режим[,аргументы] — метрология node81_analyze.py (ship/ghost/node/mcenter)
param(
  [string]$Exe = '',
  [string]$Out = '',
  [string]$Scn = '',
  [string]$Steps = 'click:212,112;key:P;wait:1500;move:673,346;wait:800;snap:g1_ship_ghost.png;key:D2;move:708,460;wheel:-3;wait:1500;move:876,478;wait:800;snap:g2_planet_ghost.png;key:D3;wait:1500;move:683,211;wait:800;snap:g3_helio_ghost.png;wait:400;snap:m1_markers.png;key:D2;wait:1500;move:708,460;wheel:-3;wait:1500;move:876,478;wait:800;click:876,478;wait:1200;drag:712,473,400,700,12;wait:800;snap:p1_click_place.png;drag:876,478,843,330,14;wait:800;snap:d1_drag_along.png;drag:881,447,879,375,8;wait:800;snap:v1_preview_line.png;drag:876,478,890,650,22;wait:600;click:427,577;wait:800;snap:d2_drag_revolution.png',
  [switch]$KeepRunning
)
$ErrorActionPreference = 'Continue'
$root = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy'
if (-not $Exe) { $Exe = "$root\artifacts\publish\kosmoboy-0.1.0-win-x64\KosmoBoy.exe" }
if (-not $Out) { $Out = "$root\.scratch\kosmo-boy\issues\frames\127\before" }
if (-not $Scn) { $Scn = "$root\content\scenarios\ship-korvet.json" }
$scn = $Scn
Add-Type -TypeDefinition (Get-Content "$root\.scratch\tools\WinInput.cs" -Raw)
Add-Type @'
using System;
using System.Runtime.InteropServices;
public class Pm127 {
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
    public struct POINT { public int X; public int Y; }
    public static void KeyDown(IntPtr h, int vk, int scan) {
        PostMessage(h, 0x0100, (IntPtr)vk, (IntPtr)(scan << 16));
    }
    // Перемещение курсора во время удержания кнопки: wParam несёт MK_LBUTTON
    public static void DragMove(IntPtr h, int x, int y) {
        PostMessage(h, 0x0200, (IntPtr)0x0001, (IntPtr)((y << 16) | (x & 0xFFFF)));
    }
    public static void KeyUp(IntPtr h, int vk, int scan) {
        PostMessage(h, 0x0101, (IntPtr)vk, (IntPtr)((uint)scan << 16 | 0xC0000000u));
    }
}
'@
New-Item -ItemType Directory -Force -Path $Out | Out-Null
$log = "$root\.scratch\tools\live127_run.log"
function Log($m) { Add-Content -Path $log -Value ("[{0}] {1}" -f (Get-Date -Format 'HH:mm:ss.fff'), $m) }
Add-Type -AssemblyName System.Drawing
$py = 'C:\Users\Georgiy\.dsh\dsh-runtimes\dsh-primary-runtime\dependencies\python\python.exe'
Log "script start exe=$Exe out=$Out scn=$Scn"

& cmd /c start '' "$Exe" "$scn" -nogoman
Log 'launch issued'
$deadline = (Get-Date).AddSeconds(20)
do {
  Start-Sleep -Milliseconds 500
  $p = Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
} while (-not $p -and (Get-Date) -lt $deadline)
if (-not $p) { Write-Output 'NO PROCESS'; Log 'no process'; exit 1 }
Log ("pid {0}" -f $p.Id)
$h = $p.MainWindowHandle
[Pm127]::ShowWindow($h, 9) | Out-Null
$null = [WinInput]::LoadKeyboardLayout('00000409', 1)
# Принудительный фокус + верх z-порядка (окно браузера DSH перекрывает весь экран;
# проверка — WindowFromPoint в центре окна должен попасть в игру)
function ToClient($x, $y) {
    $cp0 = New-Object 'Pm127+POINT'; $cp0.X = 0; $cp0.Y = 0
    $null = [Pm127]::ClientToScreen($h, [ref]$cp0)
    return , @((($r.Left + [int]$x) - $cp0.X), (($r.Top + [int]$y) - $cp0.Y))
}
function ForceForeground {
    for ($i = 0; $i -lt 5; $i++) {
        $null = [Pm127]::SetForegroundWindow($h)
        $null = [Pm127]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 0x0003) # HWND_TOPMOST
        $null = [Pm127]::SetWindowPos($h, [IntPtr](-2), 0, 0, 0, 0, 0x0003) # HWND_NOTOPMOST
        Start-Sleep -Milliseconds 150
        $ctr = ToClient 700 450
        $ptw = New-Object 'Pm127+POINT'; $ptw.X = $ctr[0]; $ptw.Y = $ctr[1]
        $null = [Pm127]::ClientToScreen($h, [ref]$ptw)
        if ([WinInput]::GetForegroundWindow() -eq $h -and [Pm127]::WindowFromPoint($ptw) -eq $h) {
            return $true
        }
    }
    $null = [Pm127]::ShowWindow($h, 6)   # свернуть/развернуть, как в live126_run.ps1
    Start-Sleep -Milliseconds 200
    $null = [Pm127]::ShowWindow($h, 9)
    Start-Sleep -Milliseconds 300
    for ($i = 0; $i -lt 5; $i++) {
        $null = [Pm127]::SetForegroundWindow($h)
        $null = [Pm127]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 0x0003)
        $null = [Pm127]::SetWindowPos($h, [IntPtr](-2), 0, 0, 0, 0, 0x0003)
        Start-Sleep -Milliseconds 150
        $ctr = ToClient 700 450
        $ptw = New-Object 'Pm127+POINT'; $ptw.X = $ctr[0]; $ptw.Y = $ctr[1]
        $null = [Pm127]::ClientToScreen($h, [ref]$ptw)
        if ([WinInput]::GetForegroundWindow() -eq $h -and [Pm127]::WindowFromPoint($ptw) -eq $h) {
            return $true
        }
    }
    return $false
}
$null = [Pm127]::SetForegroundWindow($h)
Start-Sleep -Milliseconds 400
$r = New-Object 'WinInput+RECT'
[WinInput]::GetWindowRect($h, [ref]$r) | Out-Null
Log ("win {0}x{1}" -f ($r.Right - $r.Left), ($r.Bottom - $r.Top))
Write-Output ("started pid {0} hwnd {1} win {2}x{3}" -f $p.Id, $h, ($r.Right - $r.Left), ($r.Bottom - $r.Top))

function Snap($name) {
    $w = $r.Right - $r.Left; $ht = $r.Bottom - $r.Top
    $bmp = New-Object System.Drawing.Bitmap($w, $ht)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::Black)
    $hdc = $g.GetHdc()
    $ok = [WinInput]::PrintWindow($h, $hdc, 2)
    $g.ReleaseHdc($hdc); $g.Dispose()
    $bmp.Save((Join-Path $Out $name), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Output ("snap {0} ok={1}" -f $name, $ok)
}
function ToScreen($x, $y) { [WinInput]::SetCursorPos($r.Left + [int]$x, $r.Top + [int]$y) | Out-Null }
function Down { [WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero) }
function Up   { [WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero) }
$keys = @{
  'P' = @(0x50,0x19); 'R' = @(0x52,0x13); 'D1' = @(0x31,0x02); 'D2' = @(0x32,0x03);
  'D3' = @(0x33,0x04); 'PERIOD' = @(0xBE,0x34); 'COMMA' = @(0xBC,0x33); 'H' = @(0x48,0x23)
}
function Key($name) {
    $pair = $keys[$name.ToUpperInvariant()]
    if (-not $pair) { Write-Output "UNKNOWN KEY $name"; return }
    [Pm127]::KeyDown($h, $pair[0], $pair[1])
    Start-Sleep -Milliseconds 80
    [Pm127]::KeyUp($h, $pair[0], $pair[1])
    Start-Sleep -Milliseconds 600
    Write-Output ("key {0}" -f $name)
}
function Py($argstr) {
    $a = $argstr.Split(',')
    $png = Join-Path $Out $a[0]
    $rest = @($a[1]); if ($a.Count -gt 2) { $rest += $a[2..($a.Count-1)] }
    $o = & $py "$root\.scratch\tools\node81_analyze.py" $png @rest
    Write-Output ("py {0}" -f ($o -join ' '))
}
try {
  foreach ($step in $Steps.Split(';')) {
    if ($step.Trim() -eq '') { continue }
    $parts = $step.Split(':'); $cmd = $parts[0]
    $arg = if ($parts.Count -gt 1) { $parts[1] } else { '' }
    switch ($cmd) {
      'key'   { $fg = ForceForeground; Write-Output ("fg={0}" -f $fg); Key $arg }
      'wait'  { Start-Sleep -Milliseconds ([int]$arg); Write-Output ("wait {0}" -f $arg) }
      'snap'  { Snap $arg }
      'py'    { Py $arg }
      'move' {
        $fg = ForceForeground
        $xy = $arg.Split(',')
        ToScreen ([int]$xy[0]) ([int]$xy[1])
        Start-Sleep -Milliseconds 500
        Write-Output ("move {0} fg={1}" -f $arg, $fg)
      }
      'click' {
        $fg = ForceForeground
        $xy = $arg.Split(',')
        ToScreen ([int]$xy[0]) ([int]$xy[1])
        Start-Sleep -Milliseconds 200
        Down; Start-Sleep -Milliseconds 60; Up
        Start-Sleep -Milliseconds 600
        Write-Output ("click {0} fg={1}" -f $arg, $fg)
      }
      'wheel' {
        $d = if ([int]$arg -gt 0) { 120 } else { 4294967176 }
        $n = [Math]::Max(1, [Math]::Abs([int]$arg))
        foreach ($i in 1..$n) { [WinInput]::mouse_event(0x0800, 0, 0, [uint32]$d, [UIntPtr]::Zero); Start-Sleep -Milliseconds 200 }
        Start-Sleep -Milliseconds 400
        Write-Output ("wheel {0}" -f $arg)
      }
      'pdrag' {
        $fg = ForceForeground
        $xy = $arg.Split(',')
        $x1 = [int]$xy[0]; $y1 = [int]$xy[1]; $x2 = [int]$xy[2]; $y2 = [int]$xy[3]
        $n = if ($xy.Count -gt 4) { [int]$xy[4] } else { 10 }
        ToScreen $x1 $y1
        Start-Sleep -Milliseconds 250
        Down
        Start-Sleep -Milliseconds 200
        for ($i = 1; $i -le $n; $i++) {
          $c = ToClient ([int]($x1 + ($x2 - $x1) * $i / $n)) ([int]($y1 + ($y2 - $y1) * $i / $n))
          [Pm127]::DragMove($h, $c[0], $c[1])
          Start-Sleep -Milliseconds 60
        }
        Start-Sleep -Milliseconds 200
        Up
        Start-Sleep -Milliseconds 600
        Write-Output ("pdrag {0} fg={1}" -f $arg, $fg)
      }
      'drag' {
        $fg = ForceForeground
        $xy = $arg.Split(',')
        $x1 = [int]$xy[0]; $y1 = [int]$xy[1]; $x2 = [int]$xy[2]; $y2 = [int]$xy[3]
        $n = if ($xy.Count -gt 4) { [int]$xy[4] } else { 8 }
        ToScreen $x1 $y1
        Start-Sleep -Milliseconds 250
        Down
        Start-Sleep -Milliseconds 150
        for ($i = 1; $i -le $n; $i++) {
          ToScreen ([int]($x1 + ($x2 - $x1) * $i / $n)) ([int]($y1 + ($y2 - $y1) * $i / $n))
          Start-Sleep -Milliseconds 60
        }
        Start-Sleep -Milliseconds 150
        Up
        Start-Sleep -Milliseconds 600
        Write-Output ("drag {0} fg={1}" -f $arg, $fg)
      }
      default { Write-Output "UNKNOWN CMD $cmd" }
    }
  }
}
finally {
  Log 'finally'
  if (-not $KeepRunning) {
    Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
    Write-Output 'game stopped'
  }
}
