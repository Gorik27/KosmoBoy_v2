# Тикет 123: полный прогон живого окна в одном процессе — запуск, действия, кадры.
# По образцу live122_run.ps1; добавлены шаги мыши: click:x,y (клик в координатах окна),
# wheel:n (прокрутка в точке последнего клика), drag:x,y (нажать, сместить, отпустить).
# Использование: powershell -File live123_run.ps1 -Steps "key:D2;snap:a1.png" [-KeepRunning]
param([string]$Steps = '', [switch]$KeepRunning)
$ErrorActionPreference = 'Continue'
$root = 'C:\\Users\\Georgiy\\dsh_workspace\\KosmoBoy'
$exe = "$root\\src\\KosmoBoy.App\\bin\\Debug\\net10.0\\KosmoBoy.exe"
$scn = "$root\\content\\scenarios\\ship-korvet.json"
Add-Type -TypeDefinition (Get-Content "$root\\.scratch\\tools\\WinInput.cs" -Raw)
Add-Type @'
using System;
using System.Runtime.InteropServices;
public class Pm123r {
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
}
'@
$out = "$root\\.scratch\\kosmo-boy\\issues\\frames\\123"
New-Item -ItemType Directory -Force -Path $out | Out-Null
$log = "$root\\.scratch\\tools\\live123_run.log"
function Log($m) { Add-Content -Path $log -Value ("[{0}] {1}" -f (Get-Date -Format 'HH:mm:ss.fff'), $m) }
Add-Type -AssemblyName System.Drawing
Log 'script start'

& cmd /c start '' "$exe" "$scn" -nogoman
Log 'launch issued'
$deadline = (Get-Date).AddSeconds(20)
do {
  Start-Sleep -Milliseconds 500
  $p = Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
} while (-not $p -and (Get-Date) -lt $deadline)
if (-not $p) { Write-Output 'NO PROCESS'; Log 'no process'; exit 1 }
Log ("pid {0}" -f $p.Id)
$h = $p.MainWindowHandle
[WinInput]::ShowWindow($h, 9) | Out-Null
$null = [WinInput]::LoadKeyboardLayout('00000409', 1)
[Pm123r]::SetForegroundWindow($h) | Out-Null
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
    $bmp.Save((Join-Path $out $name), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Output ("snap {0} ok={1}" -f $name, $ok)
}
function ToScreen($x, $y) { [WinInput]::SetCursorPos($r.Left + [int]$x, $r.Top + [int]$y) | Out-Null }
function Down { [WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero) }
function Up { [WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero) }
$script:lastX = 0; $script:lastY = 0
$keys = @{
  'P' = @(0x50,0x19); 'R' = @(0x52,0x13); 'A' = @(0x41,0x1E); 'D' = @(0x44,0x20);
  'W' = @(0x57,0x11); 'S' = @(0x53,0x1F);
  'SPACE' = @(0x20,0x39); 'ENTER' = @(0x0D,0x1C);
  'D1' = @(0x31,0x02); 'D2' = @(0x32,0x03); 'D3' = @(0x33,0x04);
  'PERIOD' = @(0xBE,0x34); 'COMMA' = @(0xBC,0x33)
}
try {
  foreach ($step in $Steps.Split(';')) {
    if ($step.Trim() -eq '') { continue }
    $parts = $step.Split(':')
    $cmd = $parts[0]; $arg = if ($parts.Count -gt 1) { $parts[1] } else { '' }
    switch ($cmd) {
      'key' {
        $pair = $keys[$arg.ToUpperInvariant()]
        if (-not $pair) { Write-Output "UNKNOWN KEY $arg"; continue }
        $down = [IntPtr]($pair[1] -shl 16)
        $up = [IntPtr](($pair[1] -shl 16) -bor 0xC0000000)
        $null = [Pm123r]::PostMessage($h, 0x0100, [IntPtr]$pair[0], $down)
        Start-Sleep -Milliseconds 80
        $null = [Pm123r]::PostMessage($h, 0x0101, [IntPtr]$pair[0], $up)
        Start-Sleep -Milliseconds 600
        Write-Output ("key {0}" -f $arg)
      }
      'wait' { Start-Sleep -Milliseconds ([int]$arg); Write-Output ("wait {0}" -f $arg) }
      'snap' { Snap $arg }
      'move' {
        $xy = $arg.Split(',')
        $script:lastX = [int]$xy[0]; $script:lastY = [int]$xy[1]
        ToScreen $script:lastX $script:lastY
        Start-Sleep -Milliseconds 500
        Write-Output ("move {0}" -f $arg)
      }
      'click' {
        $xy = $arg.Split(',')
        $script:lastX = [int]$xy[0]; $script:lastY = [int]$xy[1]
        ToScreen $script:lastX $script:lastY
        Start-Sleep -Milliseconds 120
        Down; Start-Sleep -Milliseconds 60; Up
        Start-Sleep -Milliseconds 600
        Write-Output ("click {0}" -f $arg)
      }
      'wheel' {
        $d = if ([int]$arg -gt 0) { 120 } else { 4294967176 }
        [WinInput]::mouse_event(0x0800, 0, 0, [uint32]$d, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 400
        Write-Output ("wheel {0}" -f $arg)
      }
      'drag' {
        $xy = $arg.Split(',')
        ToScreen $script:lastX $script:lastY
        Start-Sleep -Milliseconds 120
        Down
        $steps = 12
        for ($i = 1; $i -le $steps; $i++) {
          $nx = $script:lastX + ([int]($xy[0]) - $script:lastX) * $i / $steps
          $ny = $script:lastY + ([int]($xy[1]) - $script:lastY) * $i / $steps
          ToScreen $nx $ny
          Start-Sleep -Milliseconds 40
        }
        Start-Sleep -Milliseconds 150
        Up
        Start-Sleep -Milliseconds 600
        Write-Output ("drag to {0}" -f $arg)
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
