# Ticket 141 live-window verification, full sequence in one run (game dies with the shell).
Add-Type -TypeDefinition (Get-Content 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\tools\WinInput.cs' -Raw)
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$exe = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe'
$scn = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\content\scenarios\ship-korvet.json'
$out = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\kosmo-boy\issues\frames\141'
Remove-Item "$out\live-141-*.png" -ErrorAction SilentlyContinue

function Snap($h, $name) {
    $r = New-Object 'WinInput+RECT'
    [WinInput]::GetWindowRect($h, [ref]$r) | Out-Null
    $bmp = New-Object System.Drawing.Bitmap(($r.Right-$r.Left), ($r.Bottom-$r.Top))
    $g = [System.Drawing.Graphics]::FromImage($bmp); $hdc = $g.GetHdc()
    [WinInput]::PrintWindow($h, $hdc, 2) | Out-Null
    $g.ReleaseHdc($hdc); $g.Dispose()
    $bmp.Save((Join-Path $out $name), [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
    Write-Output "saved $name"
}
function ForceForeground($h) {
    for ($i = 0; $i -lt 5; $i++) {
        [WinInput]::SetForegroundWindow($h) | Out-Null
        Start-Sleep -Milliseconds 200
        if ([WinInput]::GetForegroundWindow() -eq $h) { return }
    }
}
function Key($p, $h, $s, $label) {
    $null = [WinInput]::LoadKeyboardLayout('00000409', 1)
    ForceForeground $h
    $null = (New-Object -ComObject WScript.Shell).AppActivate($p.Id)
    Start-Sleep -Milliseconds 400
    [System.Windows.Forms.SendKeys]::SendWait($s)
    Start-Sleep -Milliseconds 700
    Write-Output "key $label fgOk=$([WinInput]::GetForegroundWindow() -eq $h)"
}
function Click($h, $x, $y) {
    $r = New-Object 'WinInput+RECT'
    [WinInput]::GetWindowRect($h, [ref]$r) | Out-Null
    [WinInput]::SetCursorPos($r.Left + $x, $r.Top + $y) | Out-Null
    Start-Sleep -Milliseconds 250
    [WinInput]::mouse_event(0x0002,0,0,0,[UIntPtr]::Zero); Start-Sleep -Milliseconds 80
    [WinInput]::mouse_event(0x0004,0,0,0,[UIntPtr]::Zero); Start-Sleep -Milliseconds 800
    Write-Output "clicked $x,$y"
}

Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500
Start-Process powershell -WindowStyle Hidden -ArgumentList '-NoProfile','-Command',
    "cmd /c start '' `"$exe`" `"$scn`" -nogoman; Start-Sleep 7200"
Start-Sleep -Seconds 6
$p = Get-Process -Name KosmoBoy | Select-Object -First 1
if (-not $p) { Write-Output 'NO PROCESS'; exit 1 }
$h = $p.MainWindowHandle
[WinInput]::ShowWindow($h, 9) | Out-Null
Start-Sleep -Milliseconds 600
Click $h 212 112
Start-Sleep -Seconds 4

# 1. planet level
Key $p $h '2' 'planet'
Snap $h 'live-141-01-planet.png'

# 2. place node on the orbit line (top of the circle)
Click $h 706 131
Snap $h 'live-141-02-node-placed.png'

# 3. open the combo (panel fixed: combo row at y≈496, x≈690..950)
Click $h 813 496
Snap $h 'live-141-03-combo-open.png'

# 4. pick the second item (Солнце)
Click $h 813 562
Snap $h 'live-141-04-sun-selected.png'

# 5. game keys must not act while combo holds focus: P (no pause), Escape
Key $p $h 'p' 'P-while-combo'
Snap $h 'live-141-05-key-p-blocked.png'
Key $p $h '{ESC}' 'Escape-while-combo'
Snap $h 'live-141-06-escape-blocked.png'

# 6. heliocentric level: reference body must stay Солнце, dashes unchanged
Key $p $h '3' 'helio'
Snap $h 'live-141-07-helio-sun.png'

# focus back selection: pick Земля again via combo (open + first item)
Click $h 813 496
Start-Sleep -Milliseconds 400
Snap $h 'live-141-08-combo-reopen-helio.png'
Click $h 813 528
Snap $h 'live-141-09-earth-selected.png'

# 7. after selection focus is back on the map: '.' multiplier must work
Key $p $h '.' 'dot-after-selection'
Snap $h 'live-141-10-dot-works.png'

Write-Output 'DONE'
