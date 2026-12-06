# Тикет 122: пакетная последовательность действий в живом окне (по образцу live119_seq.ps1).
# Кадры: .scratch/kosmo-boy/issues/frames/122/. Клавиши: PostMessage со скан-кодами,
# раскладка EN US включается при старте (live122_start.ps1).
# Использование: powershell -File .scratch/tools/live122_seq.ps1 -Steps "key:D2;snap:b1_planet.png"
param([string]$Steps = '')
$ErrorActionPreference = 'Continue'
$root = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy'
Add-Type -TypeDefinition (Get-Content "$root\.scratch\tools\WinInput.cs" -Raw)
Add-Type @'
using System;
using System.Runtime.InteropServices;
public class Pm122 {
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
}
'@
$p = Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $p) { Write-Output 'NO PROCESS'; exit 1 }
$h = $p.MainWindowHandle
$r = New-Object 'WinInput+RECT'
[WinInput]::GetWindowRect($h, [ref]$r) | Out-Null
# Активация окна (наблюдение тикета 117): сворачивание и возврат снимают запрет смены
# переднего плана, после чего нажатия доходят до карты.
[Pm122]::ShowWindow($h, 6) | Out-Null
Start-Sleep -Milliseconds 150
[Pm122]::ShowWindow($h, 9) | Out-Null
[Pm122]::SetForegroundWindow($h) | Out-Null
Start-Sleep -Milliseconds 250
$out = "$root\.scratch\kosmo-boy\issues\frames\122"
New-Item -ItemType Directory -Force -Path $out | Out-Null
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
  'W' = @(0x57,0x11); 'S' = @(0x53,0x1F);
  'SPACE' = @(0x20,0x39); 'ENTER' = @(0x0D,0x1C);
  'D1' = @(0x31,0x02); 'D2' = @(0x32,0x03); 'D3' = @(0x33,0x04);
  'PERIOD' = @(0xBE,0x34); 'COMMA' = @(0xBC,0x33)
}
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
      $null = [Pm122]::PostMessage($h, 0x0100, [IntPtr]$pair[0], $down)
      Start-Sleep -Milliseconds 80
      $null = [Pm122]::PostMessage($h, 0x0101, [IntPtr]$pair[0], $up)
      Start-Sleep -Milliseconds 600
      Write-Output ("key {0}" -f $arg)
    }
    'wait' { Start-Sleep -Milliseconds ([int]$arg); Write-Output ("wait {0}" -f $arg) }
    'snap' { Snap $arg }
    default { Write-Output "UNKNOWN CMD $cmd" }
  }
}
