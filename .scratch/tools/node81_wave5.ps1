# Ticket 81 wave 5c: live placement + big dV drag (live-driver style), then:
# the truth-eye toggle (F2), escape dV via panel plus, level switch via wheel.
# Every input batch is guarded by a foreground check; abort if it fails.
Add-Type -TypeDefinition (Get-Content C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\tools\WinInput.cs -Raw)
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$py = 'C:\Users\Georgiy\.dsh\dsh-runtimes\dsh-primary-runtime\dependencies\python\python.exe'
$exe = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe'
$scn = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\content\scenarios\ship-korvet.json'
$out = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\kosmo-boy\issues\frames\81'
New-Item -ItemType Directory -Force -Path $out | Out-Null
Remove-Item "$out\w5_*.png", "$out\live_drag.png" -ErrorAction SilentlyContinue

function Run($name, $a) { & $py 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\tools\node81_analyze.py' ($a | ForEach-Object { if ($_ -match '\.png$') { Join-Path $out $_ } else { $_ } }) }

Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500
Start-Process powershell -WindowStyle Hidden -ArgumentList '-NoProfile','-Command', "cmd /c start '' `"$exe`" `"$scn`" -nogoman; Start-Sleep 7200"
Start-Sleep -Seconds 6

$p = Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $p) { Write-Output 'NO PROCESS'; exit 1 }
$h = $p.MainWindowHandle
[WinInput]::ShowWindow($h, 9) | Out-Null
Start-Sleep -Milliseconds 600
$r = New-Object 'WinInput+RECT'
[WinInput]::GetWindowRect($h, [ref]$r) | Out-Null

$ws = New-Object -ComObject WScript.Shell

function ForceForeground() {
    for ($i = 0; $i -lt 6; $i++) {
        [WinInput]::SetForegroundWindow($h) | Out-Null
        $null = $ws.AppActivate($p.Id)
        Start-Sleep -Milliseconds 250
        if ([WinInput]::GetForegroundWindow() -eq $h) { return $true }
    }
    return $false
}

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

function Key([string]$s, [string]$label) {
    if (-not (ForceForeground)) { Write-Output ("FOREGROUND LOST at key {0}" -f $label); exit 1 }
    [System.Windows.Forms.SendKeys]::SendWait($s)
    Start-Sleep -Milliseconds 500
    Write-Output ("key {0} fg={1}" -f $label, ([WinInput]::GetForegroundWindow() -eq $h))
}

function ClickAt($x, $y, $label) {
    if (-not (ForceForeground)) { Write-Output ("FOREGROUND LOST at click {0}" -f $label); exit 1 }
    [WinInput]::SetCursorPos($r.Left + $x, $r.Top + $y) | Out-Null
    Start-Sleep -Milliseconds 250
    [WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 80
    [WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 400
    Write-Output ("click {0} at {1},{2}" -f $label, $x, $y)
}

function MoveTo($x, $y) {
    [WinInput]::SetCursorPos($r.Left + $x, $r.Top + $y) | Out-Null
    Start-Sleep -Milliseconds 120
}

function Wheel($x, $y, $down, $count, $label) {
    if (-not (ForceForeground)) { Write-Output ("FOREGROUND LOST at wheel {0}" -f $label); exit 1 }
    [WinInput]::SetCursorPos($r.Left + $x, $r.Top + $y) | Out-Null
    Start-Sleep -Milliseconds 200
    $data = if ($down) { [uint32]4287102976 } else { [uint32]7864320 }
    for ($i = 0; $i -lt $count; $i++) {
        [WinInput]::mouse_event(0x0800, 0, 0, $data, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 120
    }
    Start-Sleep -Milliseconds 800
    Write-Output ("wheel {0}" -f $label)
}

# 1) resume intro dialog, then pause the sim
ClickAt 212 112 'resume'
Key 'p' 'pause'
Start-Sleep -Seconds 5
Snap 'w5_s0.png'

$shipOut = Run ship @('w5_s0.png','ship')
Write-Output $shipOut
if ($shipOut -notmatch '^SHIP (-?\d+) (-?\d+)') { Write-Output 'NO SHIP'; exit 1 }
$sx = [int]$Matches[1]; $sy = [int]$Matches[2]
$nx = $sx; $ny = $sy - 12

for ($try = 1; $try -le 4; $try++) {
    ClickAt $nx $ny "place-$try"
    Snap 'w5_node.png'
    $panelOut = Run panel @('w5_node.png','panel','672','533','1008','843')
    Write-Output ("panel_try{0} {1}" -f $try, $panelOut)
    if ($panelOut -match 'PANEL ([1-9]\d*)') { break }
}
$mcOut = Run mcenter @('w5_node.png','mcenter',"$nx","$ny",'18')
Write-Output $mcOut
if ($mcOut -notmatch '^MCENTER (-?\d+) (-?\d+) (\d+)') { Write-Output 'NO MCENTER'; exit 1 }
if ([int]$Matches[3] -lt 20) { Write-Output 'MCENTER TOO FEW'; exit 1 }
$mcx = [int]$Matches[1]; $mcy = [int]$Matches[2]

# 2) big dV via the prograde handle: 34 steps of 6 px (~3000 m/s)
[WinInput]::SetCursorPos($r.Left + $mcx, $r.Top + $mcy - 30) | Out-Null
Start-Sleep -Milliseconds 250
[WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 150
for ($step = 1; $step -le 34; $step++) {
    [WinInput]::SetCursorPos($r.Left + $mcx, $r.Top + $mcy - 30 - ($step * 6)) | Out-Null
    Start-Sleep -Milliseconds 110
}
[WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 800
Snap 'w5_dv3000.png'

# 3) the truth eye toggle: ON then OFF (its dashed line may be the user's second line)
Key '{F2}' 'eye-on'
Snap 'w5_eye_on.png'
Key '{F2}' 'eye-off'
Snap 'w5_eye_off.png'

# 4) escape dV: 8 clicks of panel plus at (962,628)
for ($i = 1; $i -le 8; $i++) { ClickAt 962 628 "esc+$i" }
Start-Sleep -Milliseconds 800
Snap 'w5_escape_ship.png'

# 5) the level switch: helio and back
Wheel 708 450 $true 12 'to-helio'
Snap 'w5_escape_helio.png'
Wheel 708 450 $false 12 'back-ship'
Snap 'w5_escape_back_ship.png'

Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
Write-Output 'DONE'
