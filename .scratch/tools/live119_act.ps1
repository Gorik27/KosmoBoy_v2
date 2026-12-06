# Тикет 117: нажатия и клики в живом окне по образцу verify_112 (PostMessage + mouse_event).
# Использование: powershell -File live117_act.ps1 -Key P -Snap 01.png   |  -Click 1000,393 -Snap ...
param(
  [string]$Key = '',
  [string]$Click = '',
  [string]$Drag = '',
  [string]$Snap = ''
)
$ErrorActionPreference = 'Continue'
$root = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy'
Add-Type -TypeDefinition (Get-Content "$root\.scratch\tools\WinInput.cs" -Raw)
Add-Type -AssemblyName System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public class Pm117 {
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
}
'@

$p = Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $p) { Write-Output 'NO PROCESS'; exit 1 }
$h = $p.MainWindowHandle
$r = New-Object 'WinInput+RECT'
[WinInput]::GetWindowRect($h, [ref]$r) | Out-Null
$w = $r.Right - $r.Left; $ht = $r.Bottom - $r.Top
# Активация окна: сворачивание и возврат снимают запрет смены переднего плана,
# после которого клики мыши не доходят до карты (наблюдение тикета 117).
[Pm117]::ShowWindow($h, 6) | Out-Null
Start-Sleep -Milliseconds 150
[Pm117]::ShowWindow($h, 9) | Out-Null
[Pm117]::SetForegroundWindow($h) | Out-Null
Start-Sleep -Milliseconds 250
$out = "$root\.scratch\kosmo-boy\issues\frames\119"

function Snap($name) {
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

# Коды клавиш: буква/имя Virtual-Key через скан-код (как в verify_112: VK + scan).
$keys = @{
  'P' = @(0x50,0x19); 'V' = @(0x56,0x2F); 'B' = @(0x42,0x30); 'R' = @(0x52,0x13);
  'A' = @(0x41,0x1E); 'D' = @(0x44,0x20); 'W' = @(0x57,0x11); 'S' = @(0x53,0x1F);
  'SPACE' = @(0x20,0x39); 'ENTER' = @(0x0D,0x1C); 'BACK' = @(0x08,0x0E); 'DELETE' = @(0x2E,0x53);
  'UP' = @(0x26,0x48); 'DOWN' = @(0x28,0x50); 'F3' = @(0x72,0x61); 'F1' = @(0x70,0x3B);
  'D1' = @(0x31,0x02); 'D2' = @(0x32,0x03); 'D3' = @(0x33,0x04);
  'PERIOD' = @(0xBE,0x34); 'COMMA' = @(0xBC,0x33);
}
if ($Key -ne '') {
  $pair = $keys[$Key.ToUpperInvariant()]
  if (-not $pair) { Write-Output "UNKNOWN KEY $Key"; exit 2 }
  $down = [IntPtr]($pair[1] -shl 16)
  $up = [IntPtr](($pair[1] -shl 16) -bor 0xC0000000)
  if ($pair[0] -ge 0x70 -and $pair[0] -le 0x73) {
    # Функциональные клавиши идут реальным вводом: PostMessage F1-F4 игнорируется Avalonia.
    [Pm117]::keybd_event([byte]$pair[0], [byte]$pair[1], 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 80
    [Pm117]::keybd_event([byte]$pair[0], [byte]$pair[1], 2, [UIntPtr]::Zero)
  } else {
    $null = [Pm117]::PostMessage($h, 0x0100, [IntPtr]$pair[0], $down)
    Start-Sleep -Milliseconds 80
    $null = [Pm117]::PostMessage($h, 0x0101, [IntPtr]$pair[0], $up)
  }
  Start-Sleep -Milliseconds 500
  Write-Output ("key {0}" -f $Key)
}
if ($Click -ne '') {
  $xy = $Click.Split(','); $x = [int]$xy[0]; $y = [int]$xy[1]
  [WinInput]::SetCursorPos($r.Left + $x, $r.Top + $y) | Out-Null
  Start-Sleep -Milliseconds 300
  [WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
  Start-Sleep -Milliseconds 80
  [WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
  Start-Sleep -Milliseconds 500
  Write-Output ("click {0},{1}" -f $x, $y)
}
if ($Drag -ne '') {
  $c = $Drag.Split(','); $x1=[int]$c[0]; $y1=[int]$c[1]; $x2=[int]$c[2]; $y2=[int]$c[3]
  [WinInput]::SetCursorPos($r.Left + $x1, $r.Top + $y1) | Out-Null
  Start-Sleep -Milliseconds 300
  [WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
  Start-Sleep -Milliseconds 150
  $steps = 12
  for ($i = 1; $i -le $steps; $i++) {
    [WinInput]::SetCursorPos($r.Left + $x1 + [int](($x2-$x1)*$i/$steps), $r.Top + $y1 + [int](($y2-$y1)*$i/$steps)) | Out-Null
    Start-Sleep -Milliseconds 80
  }
  Start-Sleep -Milliseconds 150
  [WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
  Start-Sleep -Milliseconds 500
  Write-Output ("drag {0}" -f $Drag)
}
if ($Snap -ne '') { Start-Sleep -Milliseconds 700; Snap $Snap }
