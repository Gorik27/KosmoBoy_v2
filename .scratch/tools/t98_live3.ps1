# Ticket 98 live check, full run: collapse, drag strip, restart, verify persistence.
Add-Type -TypeDefinition (Get-Content C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\tools\WinInput.cs -Raw)
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$exe = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe'
$scn = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\content\scenarios\ship-korvet.json'
$out = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\kosmo-boy\issues\frames\98'
$statePath = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\src\KosmoBoy.App\bin\Debug\net10.0\ui\layouts.json'
New-Item -ItemType Directory -Force -Path $out | Out-Null

Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

function StartGame() {
    Start-Process powershell -WindowStyle Hidden -ArgumentList '-NoProfile','-Command', "cmd /c start '' `"$exe`" `"$scn`" -nogoman; Start-Sleep 7200"
    Start-Sleep -Seconds 6
}

function GetGame() {
    $p = Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $p) { Write-Output 'NO PROCESS'; return $null }
    $h = $p.MainWindowHandle
    [WinInput]::ShowWindow($h, 9) | Out-Null
    Start-Sleep -Milliseconds 600
    $r = New-Object 'WinInput+RECT'
    [WinInput]::GetWindowRect($h, [ref]$r) | Out-Null
    return @($p, $h, $r)
}

function Snap($name, $r, $h) {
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

function ClickAt($r, [int]$x, [int]$y) {
    [WinInput]::SetCursorPos($r.Left + $x, $r.Top + $y) | Out-Null
    Start-Sleep -Milliseconds 250
    [WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 80
    [WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 400
}

$ws = New-Object -ComObject WScript.Shell

# ==== run 1: collapse four panels, drag a strip, close ====
StartGame
$g = GetGame
if (-not $g) { exit 1 }
$p, $h, $r = $g
ClickAt $r 212 112   # dismiss intro
ClickAt $r 200 233   # collapse Корабль
ClickAt $r 200 543   # collapse Навигация
ClickAt $r 1200 233  # collapse Цель
ClickAt $r 1200 449  # collapse События
Start-Sleep -Milliseconds 500
Snap 'run1_collapsed' $r $h

# drag the ship strip down along the left edge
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
Snap 'run1_drag' $r $h

# graceful close via Alt+F4
$null = $ws.AppActivate($p.Id)
Start-Sleep -Milliseconds 400
[System.Windows.Forms.SendKeys]::SendWait('%{F4}')
Start-Sleep -Seconds 3
$alive = Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue
Write-Output ("after close: alive={0}" -f ($null -ne $alive))
if ($alive) { Stop-Process -Name KosmoBoy -Force; Start-Sleep -Milliseconds 800 }

Write-Output '--- panels_state after close ---'
Get-Content $statePath | Select-String -Pattern 'panels_state' -Context 0,40

# ==== run 2: verify restored state ====
StartGame
$g = GetGame
if (-not $g) { exit 1 }
$p, $h, $r = $g
ClickAt $r 212 112   # dismiss intro
Start-Sleep -Milliseconds 500
Snap 'run2_restarted' $r $h
Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
Write-Output 'done'
