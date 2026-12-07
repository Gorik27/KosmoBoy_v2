# Тикет 129: живое окно «до»/«после» — свежесть линии прогноза vs размещение узла:
# после приказа на прожиг (пауза, ПРОЖИГ / Enter) линия перестраивается и рисуется
# серым #4a5668; сейчас призрак/клик/драг узла работают и по серой линии.
# Драйвер унаследован от live128_run.ps1 (запуск через хранителя, z-порядок,
# форс фокуса, PrintWindow, PostMessage-клавиши): параметры -Exe, -Out, -Scn,
# -Steps, -KeepRunning; один и тот же пакет шагов снимает кадры «до» и «после».
# Шаги (через ';'):
#   key:ИМЯ  — клавиша (P,D1,D2,D3,H,PERIOD,COMMA,ENTER) через PostMessage
#   snap:имя.png
#   move:x,y       — наведение курсора (окно поднимается в z-порядке, фокус)
#   click:x,y      — клик реальной мышью
#   drag:x1,y1,x2,y2[,шагов] — LDown, промежуточные move, LUp (реальная мышь)
#   wait:мс
param(
  [string]$Exe = '',
  [string]$Out = '',
  [string]$Scn = '',
  [string]$Steps = 'click:212,112;key:P;wait:300;key:P;key:D2;wheel:-3;wait:1200;click:1133,713:q;click:1133,713:q;click:1133,713:q;click:1133,713:q;click:1133,713:q;click:1133,713:q;click:1133,713:q;click:1133,713:q;click:1133,713:q;wait:800;click:1132,785:q;snap:s1_stale_line.png;wait:3000;snap:c1_current_line.png;key:P',
  [switch]$KeepRunning
)
$ErrorActionPreference = 'Continue'
$root = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy'
if (-not $Exe) { $Exe = "$root\artifacts\publish\kosmoboy-0.1.0-win-x64\KosmoBoy.exe" }
if (-not $Out) { $Out = "$root\.scratch\kosmo-boy\issues\frames\129\before" }
if (-not $Scn) { $Scn = "$root\content\scenarios\ship-korvet.json" }
$scn = $Scn
Add-Type -TypeDefinition (Get-Content "$root\.scratch\tools\WinInput.cs" -Raw)
Add-Type @'
using System;
using System.Runtime.InteropServices;
public class Pm129 {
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
    public static void DragMove(IntPtr h, int x, int y) {
        PostMessage(h, 0x0200, (IntPtr)0x0001, (IntPtr)((y << 16) | (x & 0xFFFF)));
    }
    public static void KeyUp(IntPtr h, int vk, int scan) {
        PostMessage(h, 0x0101, (IntPtr)vk, (IntPtr)((uint)scan << 16 | 0xC0000000u));
    }
}
'@
New-Item -ItemType Directory -Force -Path $Out | Out-Null
$log = "$root\.scratch\tools\live129_run.log"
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
[Pm129]::ShowWindow($h, 9) | Out-Null
$null = [WinInput]::LoadKeyboardLayout('00000409', 1)
function ToClient($x, $y) {
    $cp0 = New-Object 'Pm129+POINT'; $cp0.X = 0; $cp0.Y = 0
    $null = [Pm129]::ClientToScreen($h, [ref]$cp0)
    return , @((($r.Left + [int]$x) - $cp0.X), (($r.Top + [int]$y) - $cp0.Y))
}
function ForceForeground {
    for ($i = 0; $i -lt 5; $i++) {
        $null = [Pm129]::SetForegroundWindow($h)
        $null = [Pm129]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 0x0003) # HWND_TOPMOST
        $null = [Pm129]::SetWindowPos($h, [IntPtr](-2), 0, 0, 0, 0, 0x0003) # HWND_NOTOPMOST
        Start-Sleep -Milliseconds 150
        $ctr = ToClient 700 450
        $ptw = New-Object 'Pm129+POINT'; $ptw.X = $ctr[0]; $ptw.Y = $ctr[1]
        $null = [Pm129]::ClientToScreen($h, [ref]$ptw)
        if ([WinInput]::GetForegroundWindow() -eq $h -and [Pm129]::WindowFromPoint($ptw) -eq $h) {
            return $true
        }
    }
    $null = [Pm129]::ShowWindow($h, 6)
    Start-Sleep -Milliseconds 200
    $null = [Pm129]::ShowWindow($h, 9)
    Start-Sleep -Milliseconds 300
    for ($i = 0; $i -lt 5; $i++) {
        $null = [Pm129]::SetForegroundWindow($h)
        $null = [Pm129]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 0x0003)
        $null = [Pm129]::SetWindowPos($h, [IntPtr](-2), 0, 0, 0, 0, 0x0003)
        Start-Sleep -Milliseconds 150
        $ctr = ToClient 700 450
        $ptw = New-Object 'Pm129+POINT'; $ptw.X = $ctr[0]; $ptw.Y = $ctr[1]
        $null = [Pm129]::ClientToScreen($h, [ref]$ptw)
        if ([WinInput]::GetForegroundWindow() -eq $h -and [Pm129]::WindowFromPoint($ptw) -eq $h) {
            return $true
        }
    }
    return $false
}
$null = [Pm129]::SetForegroundWindow($h)
Start-Sleep -Milliseconds 400
$r = New-Object 'WinInput+RECT'
[WinInput]::GetWindowRect($h, [ref]$r) | Out-Null
Log ("win {0}x{1}" -f ($r.Right - $r.Left), ($r.Bottom - $r.Top))
Write-Output ("started pid {0} hwnd {1} win {2}x{3}" -f $p.Id, $h, ($r.Right - $r.Left), ($r.Bottom - $r.Top))

function FastForeground {
    # Быстрая проверка без сна: окно уже в фокусе и под курсором — ничего не делать
    for ($i = 0; $i -lt 3; $i++) {
        $ctr = ToClient 700 450
        $ptw = New-Object 'Pm129+POINT'; $ptw.X = $ctr[0]; $ptw.Y = $ctr[1]
        $null = [Pm129]::ClientToScreen($h, [ref]$ptw)
        if ([WinInput]::GetForegroundWindow() -eq $h -and [Pm129]::WindowFromPoint($ptw) -eq $h) { return $true }
        Start-Sleep -Milliseconds 30
    }
    return (ForceForeground)
}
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
  'D3' = @(0x33,0x04); 'PERIOD' = @(0xBE,0x34); 'COMMA' = @(0xBC,0x33); 'H' = @(0x48,0x23);
  'ENTER' = @(0x0D,0x1C)
}
function Key($name, [int]$tailMs) {
    $pair = $keys[$name.ToUpperInvariant()]
    if (-not $pair) { Write-Output "UNKNOWN KEY $name"; return }
    [Pm129]::KeyDown($h, $pair[0], $pair[1])
    Start-Sleep -Milliseconds 80
    [Pm129]::KeyUp($h, $pair[0], $pair[1])
    if ($tailMs -gt 0) { Start-Sleep -Milliseconds $tailMs }
    Write-Output ("key {0} tail={1}" -f $name, $tailMs)
}
try {
  foreach ($step in $Steps.Split(';')) {
    if ($step.Trim() -eq '') { continue }
    $parts = $step.Split(':'); $cmd = $parts[0]
    $arg = if ($parts.Count -gt 1) { $parts[1] } else { '' }
    $arg2 = if ($parts.Count -gt 2) { $parts[2] } else { '' }
    switch ($cmd) {
      'key'   { $fg = ForceForeground; Write-Output ("fg={0}" -f $fg); Key $arg ([int]($arg2 -as [int])) }
      'sendkey' {
        # Клавиша через SendKeys при принудительном фокусе — для клавиш,
        # которые PostMessage не доставляет (например, ENTER — прожиг)
        $fg = ForceForeground
        Add-Type -AssemblyName System.Windows.Forms
        $map = @{ 'ENTER' = '{ENTER}'; 'P' = 'p' }
        $sk = $map[$arg.ToUpperInvariant()]; if (-not $sk) { $sk = $arg }
        [System.Windows.Forms.SendKeys]::SendWait($sk)
        if (-not $arg2) { Start-Sleep -Milliseconds 600 } else { Start-Sleep -Milliseconds ([int]$arg2) }
        Write-Output ("sendkey {0} tail={1} fg={2}" -f $arg, $arg2, $fg)
      }
      'wait'  { Start-Sleep -Milliseconds ([int]$arg); Write-Output ("wait {0}" -f $arg) }
      'snap'  { Snap $arg }
      'move' {
        $quick = ($parts.Count -gt 2 -and $parts[2] -eq 'q')
        $fg = if ($quick) { FastForeground } else { ForceForeground }
        $xy = $arg.Split(',')
        ToScreen ([int]$xy[0]) ([int]$xy[1])
        if (-not $quick) { Start-Sleep -Milliseconds 500 } else { Start-Sleep -Milliseconds 20 }
        Write-Output ("move {0} q={1} fg={2}" -f $arg, $quick, $fg)
      }
      'click' {
        $quick = ($arg2 -eq 'q')
        $fg = if ($quick) { FastForeground } else { ForceForeground }
        $xy = $arg.Split(',')
        ToScreen ([int]$xy[0]) ([int]$xy[1])
        Start-Sleep -Milliseconds $(if ($quick) { 100 } else { 200 })
        Down; Start-Sleep -Milliseconds 60; Up
        if (-not $quick) { Start-Sleep -Milliseconds 600 } else { Start-Sleep -Milliseconds 20 }
        Write-Output ("click {0} q={1} fg={2}" -f $arg, $quick, $fg)
      }
      'wheel' {
        $d = if ([int]$arg -gt 0) { 120 } else { 4294967176 }
        $n = [Math]::Max(1, [Math]::Abs([int]$arg))
        foreach ($i in 1..$n) { [WinInput]::mouse_event(0x0800, 0, 0, [uint32]$d, [UIntPtr]::Zero); Start-Sleep -Milliseconds 200 }
        Start-Sleep -Milliseconds 400
        Write-Output ("wheel {0}" -f $arg)
      }
      'drag' {
        $xy = $arg.Split(',')
        $n = if ($xy.Count -gt 4) { [int]$xy[4] } else { 8 }
        $quick = ($xy.Count -gt 5 -and $xy[5] -eq 'q')
        $fg = if ($quick) { FastForeground } else { ForceForeground }
        $x1 = [int]$xy[0]; $y1 = [int]$xy[1]; $x2 = [int]$xy[2]; $y2 = [int]$xy[3]
        ToScreen $x1 $y1
        Start-Sleep -Milliseconds $(if ($quick) { 100 } else { 250 })
        Down
        Start-Sleep -Milliseconds $(if ($quick) { 80 } else { 150 })
        for ($i = 1; $i -le $n; $i++) {
          ToScreen ([int]($x1 + ($x2 - $x1) * $i / $n)) ([int]($y1 + ($y2 - $y1) * $i / $n))
          Start-Sleep -Milliseconds $(if ($quick) { 30 } else { 60 })
        }
        Start-Sleep -Milliseconds $(if ($quick) { 50 } else { 150 })
        Up
        if (-not $quick) { Start-Sleep -Milliseconds 600 } else { Start-Sleep -Milliseconds 20 }
        Write-Output ("drag {0} q={1} fg={2}" -f $arg, $quick, $fg)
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
