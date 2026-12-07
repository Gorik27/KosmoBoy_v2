# Тикет 128: живое окно «до»/«после» — правила момента узла: клик по линии прогноза
# (узел в точке призрака), драг узла к кораблю (упор в lead), драг до конца витка,
# кнопки панели «+», «+1 виток», «−», слайдер «момент в витке» вправо и обратно.
# Драйвер унаследован от live127_run.ps1 (запуск, z-порядок, фокус, PrintWindow):
# параметры -Exe, -Out, -Scn, -Steps, -KeepRunning; пакет шагов один и тот же
# для «до» и «после» — кадры воспроизводимы той же командной строкой.
# Шаги (через ';'):
#   key:ИМЯ  — клавиша (P,D1,D2,D3,H,PERIOD,COMMA) через PostMessage
#   snap:имя.png
#   move:x,y       — наведение курсора (окно поднимается в z-порядке, фокус)
#   click:x,y      — клик реальной мышью
#   drag:x1,y1,x2,y2[,шагов] — LDown, промежуточные move, LUp (реальная мышь)
#   wait:мс
param(
  [string]$Exe = '',
  [string]$Out = '',
  [string]$Scn = '',
  [string]$Steps = 'click:212,112;key:P;wait:1500;key:D2;move:708,460;wheel:-3;wait:1500;move:876,478;wait:800;click:876,478;wait:1200;drag:712,473,400,700,12;wait:800;snap:p1_click_place.png;drag:876,478,895,700,22;wait:600;drag:876,478,895,700,22;wait:800;snap:d1_drag_to_ship.png;drag:877,473,877,420,20;wait:600;drag:877,473,890,400,20;wait:800;snap:d2_drag_to_end.png;click:437,577;wait:800;snap:b1_plus_rev.png;click:392,552;wait:800;snap:b2_minus.png;drag:686,599,476,599,8;wait:600;drag:476,599,686,599,10;wait:800;snap:s1_slider_right.png;drag:686,599,476,599,10;wait:800;snap:s2_slider_left.png',
  [switch]$KeepRunning
)
$ErrorActionPreference = 'Continue'
$root = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy'
if (-not $Exe) { $Exe = "$root\artifacts\publish\kosmoboy-0.1.0-win-x64\KosmoBoy.exe" }
if (-not $Out) { $Out = "$root\.scratch\kosmo-boy\issues\frames\128\before" }
if (-not $Scn) { $Scn = "$root\content\scenarios\ship-korvet.json" }
$scn = $Scn
Add-Type -TypeDefinition (Get-Content "$root\.scratch\tools\WinInput.cs" -Raw)
Add-Type @'
using System;
using System.Runtime.InteropServices;
public class Pm128 {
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
$log = "$root\.scratch\tools\live128_run.log"
function Log($m) { Add-Content -Path $log -Value ("[{0}] {1}" -f (Get-Date -Format 'HH:mm:ss.fff'), $m) }
Add-Type -AssemblyName System.Drawing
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
[Pm128]::ShowWindow($h, 9) | Out-Null
$null = [WinInput]::LoadKeyboardLayout('00000409', 1)
# Принудительный фокус + верх z-порядка (окно браузера DSH перекрывает весь экран;
# проверка — WindowFromPoint в центре окна должен попасть в игру)
function ToClient($x, $y) {
    $cp0 = New-Object 'Pm128+POINT'; $cp0.X = 0; $cp0.Y = 0
    $null = [Pm128]::ClientToScreen($h, [ref]$cp0)
    return , @((($r.Left + [int]$x) - $cp0.X), (($r.Top + [int]$y) - $cp0.Y))
}
function ForceForeground {
    for ($i = 0; $i -lt 5; $i++) {
        $null = [Pm128]::SetForegroundWindow($h)
        $null = [Pm128]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 0x0003) # HWND_TOPMOST
        $null = [Pm128]::SetWindowPos($h, [IntPtr](-2), 0, 0, 0, 0, 0x0003) # HWND_NOTOPMOST
        Start-Sleep -Milliseconds 150
        $ctr = ToClient 700 450
        $ptw = New-Object 'Pm128+POINT'; $ptw.X = $ctr[0]; $ptw.Y = $ctr[1]
        $null = [Pm128]::ClientToScreen($h, [ref]$ptw)
        if ([WinInput]::GetForegroundWindow() -eq $h -and [Pm128]::WindowFromPoint($ptw) -eq $h) {
            return $true
        }
    }
    $null = [Pm128]::ShowWindow($h, 6)   # свернуть/развернуть, как в live126_run.ps1
    Start-Sleep -Milliseconds 200
    $null = [Pm128]::ShowWindow($h, 9)
    Start-Sleep -Milliseconds 300
    for ($i = 0; $i -lt 5; $i++) {
        $null = [Pm128]::SetForegroundWindow($h)
        $null = [Pm128]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 0x0003)
        $null = [Pm128]::SetWindowPos($h, [IntPtr](-2), 0, 0, 0, 0, 0x0003)
        Start-Sleep -Milliseconds 150
        $ctr = ToClient 700 450
        $ptw = New-Object 'Pm128+POINT'; $ptw.X = $ctr[0]; $ptw.Y = $ctr[1]
        $null = [Pm128]::ClientToScreen($h, [ref]$ptw)
        if ([WinInput]::GetForegroundWindow() -eq $h -and [Pm128]::WindowFromPoint($ptw) -eq $h) {
            return $true
        }
    }
    return $false
}
$null = [Pm128]::SetForegroundWindow($h)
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
    [Pm128]::KeyDown($h, $pair[0], $pair[1])
    Start-Sleep -Milliseconds 80
    [Pm128]::KeyUp($h, $pair[0], $pair[1])
    Start-Sleep -Milliseconds 600
    Write-Output ("key {0}" -f $name)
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
