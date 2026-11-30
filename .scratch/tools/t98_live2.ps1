# Ticket 98 live check, phase 2: collapse four panels, drag a strip, close, relaunch.
Add-Type -TypeDefinition (Get-Content C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\tools\WinInput.cs -Raw)
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$out = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\kosmo-boy\issues\frames\98'
$exe = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe'
$scn = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\content\scenarios\ship-korvet.json'

$p = Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $p) { Write-Output 'NO PROCESS'; exit 1 }
$h = $p.MainWindowHandle
$r = New-Object 'WinInput+RECT'
[WinInput]::GetWindowRect($h, [ref]$r) | Out-Null
Write-Output ("rect L={0} T={1} R={2} B={3}" -f $r.Left, $r.Top, $r.Right, $r.Bottom)

function Snap($name) {
    $w = $r.Right - $r.Left; $ht = $r.Bottom - $r.Top
    $bmp = New-Object System.Drawing.Bitmap($w, $ht)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::Black)
    $hdc = $g.GetHdc()
    $ok = [WinInput]::PrintWindow($h, $hdc, 2)
    $g.ReleaseHdc($hdc); $g.Dispose()
    $path = Join-Path $out "$name.png"
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Output ("saved {0} (printwindow={1})" -f $name, $ok)
}

function ClickAt([int]$x, [int]$y) {
    [WinInput]::SetCursorPos($r.Left + $x, $r.Top + $y) | Out-Null
    Start-Sleep -Milliseconds 250
    [WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 80
    [WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 400
}

# collapse ship, navigation, target, events by clicking their header strips
ClickAt 200 233   # Корабль
ClickAt 200 543   # Навигация
ClickAt 1200 233  # Цель
ClickAt 1200 449  # События
Start-Sleep -Milliseconds 500
Snap 'live_collapsed'

# drag the ship strip down along the left edge: press at strip, move, release
[WinInput]::SetCursorPos($r.Left + 24, $r.Top + 370) | Out-Null
Start-Sleep -Milliseconds 250
[WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 120
[WinInput]::SetCursorPos($r.Left + 24, $r.Top + 500) | Out-Null
Start-Sleep -Milliseconds 120
[WinInput]::SetCursorPos($r.Left + 24, $r.Top + 640) | Out-Null
Start-Sleep -Milliseconds 120
[WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 500
Snap 'live_drag'

# graceful close via Alt+F4 so the app exits through its normal path
$ws = New-Object -ComObject WScript.Shell
$null = $ws.AppActivate($p.Id)
Start-Sleep -Milliseconds 400
[System.Windows.Forms.SendKeys]::SendWait('%{F4}')
Start-Sleep -Seconds 2
$alive = Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue
Write-Output ("after close: alive={0}" -f ($null -ne $alive))
if ($alive) { Stop-Process -Name KosmoBoy -Force; Start-Sleep -Milliseconds 800 }

Write-Output '--- layouts.json panels_state ---'
Get-Content 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\src\KosmoBoy.App\bin\Debug\net10.0\ui\layouts.json' | Select-String -Pattern 'panels_state' -Context 0,40
