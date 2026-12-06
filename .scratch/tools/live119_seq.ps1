# Тикет 119: пакетная последовательность действий в живом окне.
# Использование: powershell -File live119_seq.ps1 -Steps "click:703,446;wait:800;click:138,452;snap:01.png"
param([string]$Steps = '')
$ErrorActionPreference = 'Continue'
$root = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy'
Add-Type -TypeDefinition (Get-Content "$root\.scratch\tools\WinInput.cs" -Raw)
Add-Type @'
using System;
using System.Runtime.InteropServices;
public class Pm119s {
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
}
'@
$p = Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $p) { Write-Output 'NO PROCESS'; exit 1 }
$h = $p.MainWindowHandle
$r = New-Object 'WinInput+RECT'
[WinInput]::GetWindowRect($h, [ref]$r) | Out-Null
$out = "$root\.scratch\kosmo-boy\issues\frames\119"
Add-Type -AssemblyName System.Drawing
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
$keys = @{
  'P' = @(0x50,0x19); 'R' = @(0x52,0x13); 'A' = @(0x41,0x1E); 'D' = @(0x44,0x20);
  'UP' = @(0x26,0x48); 'DOWN' = @(0x28,0x50); 'PERIOD' = @(0xBE,0x34); 'COMMA' = @(0xBC,0x33)
}
foreach ($step in $Steps.Split(';')) {
  if ($step.Trim() -eq '') { continue }
  $parts = $step.Split(':')
  $cmd = $parts[0]; $arg = if ($parts.Count -gt 1) { $parts[1] } else { '' }
  switch ($cmd) {
    'click' {
      $xy = $arg.Split(','); $x = [int]$xy[0]; $y = [int]$xy[1]
      [WinInput]::SetCursorPos($r.Left + $x, $r.Top + $y) | Out-Null
      Start-Sleep -Milliseconds 120
      [WinInput]::mouse_event(0x0002,0,0,0,[UIntPtr]::Zero)
      Start-Sleep -Milliseconds 60
      [WinInput]::mouse_event(0x0004,0,0,0,[UIntPtr]::Zero)
      Start-Sleep -Milliseconds 200
      Write-Output ("click {0},{1}" -f $x,$y)
    }
    'drag' {
      $c = $arg.Split(','); $x1=[int]$c[0]; $y1=[int]$c[1]; $x2=[int]$c[2]; $y2=[int]$c[3]
      [WinInput]::SetCursorPos($r.Left + $x1, $r.Top + $y1) | Out-Null
      Start-Sleep -Milliseconds 150
      [WinInput]::mouse_event(0x0002,0,0,0,[UIntPtr]::Zero)
      Start-Sleep -Milliseconds 100
      for ($i=1; $i -le 10; $i++) {
        [WinInput]::SetCursorPos($r.Left + $x1 + [int](($x2-$x1)*$i/10), $r.Top + $y1 + [int](($y2-$y1)*$i/10)) | Out-Null
        Start-Sleep -Milliseconds 50
      }
      Start-Sleep -Milliseconds 100
      [WinInput]::mouse_event(0x0004,0,0,0,[UIntPtr]::Zero)
      Start-Sleep -Milliseconds 250
      Write-Output ("drag {0}" -f $arg)
    }
    'key' {
      $pair = $keys[$arg.ToUpperInvariant()]
      if (-not $pair) { Write-Output "UNKNOWN KEY $arg"; continue }
      $down = [IntPtr](($pair[1] -shl 16) -bor 0xC0000000)
      $up = [IntPtr](($pair[1] -shl 16) -bor 0xC0000000)
      $null = [Pm119s]::PostMessage($h, 0x0100, [IntPtr]$pair[0], $down)
      Start-Sleep -Milliseconds 40
      $null = [Pm119s]::PostMessage($h, 0x0101, [IntPtr]$pair[0], $up)
      Start-Sleep -Milliseconds 100
      Write-Output ("key {0}" -f $arg)
    }
    'wait' { Start-Sleep -Milliseconds ([int]$arg); Write-Output ("wait {0}" -f $arg) }
    'snap' { Snap $arg }
    default { Write-Output "UNKNOWN CMD $cmd" }
  }
}
