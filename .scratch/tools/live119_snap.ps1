# Помощник живого окна тикета 117: подключается к запущенному KosmoBoy и делает кадр.
# Использование: powershell -File .scratch/tools/live117_snap.ps1 <имя кадра> [доп. pwsh-действия нет]
# Запуск и показ окна — live117_start.ps1. Кадры: .scratch/kosmo-boy/issues/frames\119/
param([string]$Name = 'snap.png')
$ErrorActionPreference = 'Continue'
$root = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy'
$out = "$root\.scratch\kosmo-boy\issues\frames\119"
New-Item -ItemType Directory -Force -Path $out | Out-Null
Add-Type -TypeDefinition (Get-Content "$root\.scratch\tools\WinInput.cs" -Raw)
Add-Type -AssemblyName System.Drawing

$p = Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $p) { Write-Output 'NO PROCESS'; exit 1 }
$h = $p.MainWindowHandle
$r = New-Object 'WinInput+RECT'
[WinInput]::GetWindowRect($h, [ref]$r) | Out-Null
$w = $r.Right - $r.Left; $ht = $r.Bottom - $r.Top
$bmp = New-Object System.Drawing.Bitmap($w, $ht)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.Clear([System.Drawing.Color]::Black)
$hdc = $g.GetHdc()
$ok = [WinInput]::PrintWindow($h, $hdc, 2)
$g.ReleaseHdc($hdc); $g.Dispose()
$bmp.Save((Join-Path $out $Name), [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
Write-Output ("snap {0} ok={1} win {2}x{3} at {4},{5}" -f $Name, $ok, $w, $ht, $r.Left, $r.Top)
Write-Output ("hwnd {0}" -f $h)
