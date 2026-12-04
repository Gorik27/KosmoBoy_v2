# Ticket 107 live reproduction: planet view, Earth-orbit ship, pause, place a
# maneuver node by clicking the ballistic line above the ship, raise prograde
# dv to ~5000 m/s (UP key), commit to plan (Enter), switch to helio (key 3),
# capture frames. Every key press is verified by a frame diff (keys are lost
# silently without focus). Recipe: docs/agents/ui-automation.md; adapted from
# .scratch/tools/node106_live.ps1 and node81_live.ps1.
param(
    [string]$Tag = 'before',
    [int]$UpSteps = 1000
)
$ErrorActionPreference = 'Continue'
$root = 'C:\\Users\\Georgiy\\dsh_workspace\\KosmoBoy'
$py = 'C:\\Users\\Georgiy\\.dsh\\dsh-runtimes\\dsh-primary-runtime\\dependencies\\python\\python.exe'
$exe = "$root\\src\\KosmoBoy.App\\bin\\Debug\\net10.0\\KosmoBoy.exe"
$scn = "$root\\content\\scenarios\\ship-korvet.json"
$out = "$root\\.scratch\\kosmo-boy\\issues\\frames\\107\\$Tag"
New-Item -ItemType Directory -Force -Path $out | Out-Null

Add-Type -TypeDefinition (Get-Content "$root\\.scratch\\tools\\WinInput.cs" -Raw)
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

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
$w = $r.Right - $r.Left; $ht = $r.Bottom - $r.Top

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

function ForceForeground() {
    for ($i = 0; $i -lt 5; $i++) {
        $fg = [WinInput]::GetForegroundWindow()
        if ($fg -eq $h) { return $true }
        $fgPid = [uint32]0
        $fgThread = [WinDiag]::GetWindowThreadProcessId($fg, [ref]$fgPid)
        $gamePid = [uint32]0
        $gameThread = [WinDiag]::GetWindowThreadProcessId($h, [ref]$gamePid)
        $my = [WinDiag]::GetCurrentThreadId()
        $null = [WinDiag]::AttachThreadInput($my, $fgThread, $true)
        $null = [WinDiag]::AttachThreadInput($my, $gameThread, $true)
        [WinDiag]::SwitchToThisWindow($h, $false)
        $null = [WinInput]::SetForegroundWindow($h)
        $null = [WinInput]::ShowWindow($h, 9)
        $null = [WinDiag]::AttachThreadInput($my, $fgThread, $false)
        $null = [WinDiag]::AttachThreadInput($my, $gameThread, $false)
        Start-Sleep -Milliseconds 300
        if ([WinInput]::GetForegroundWindow() -eq $h) { return $true }
    }
    return $false
}

# Send a key only when the game holds focus; verify the frame changed.
function Key([string]$s, [string]$label, [string]$prevSnap, [string]$nextSnap) {
    if (-not (ForceForeground)) { Write-Output ("key {0} FOCUS FAILED" -f $label); return $false }
    $null = [System.Windows.Forms.SendKeys]::SendWait($s)
    Start-Sleep -Milliseconds 700
    Snap $nextSnap
    if ($prevSnap -ne '') {
        $a = [System.Drawing.Bitmap]::new((Join-Path $out $prevSnap))
        $b = [System.Drawing.Bitmap]::new((Join-Path $out $nextSnap))
        $changed = $false
        for ($yy = 0; $yy -lt $a.Height; $yy += 7) {
            for ($xx = 0; $xx -lt $a.Width; $xx += 7) {
                if ($a.GetPixel($xx, $yy).ToArgb() -ne $b.GetPixel($xx, $yy).ToArgb()) { $changed = $true; break }
            }
            if ($changed) { break }
        }
        $a.Dispose(); $b.Dispose()
        if (-not $changed) { Write-Output ("key {0} NO EFFECT (frame unchanged)" -f $label); return $false }
    }
    Write-Output ("key {0} ok" -f $label)
    return $true
}
function ClickAt($x, $y, $label) {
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
    Start-Sleep -Milliseconds 150
}

# resume intro dialog, pause (verified), then place the node
Snap 'f0.png'
ClickAt 212 112 'resume'
Start-Sleep -Seconds 1
Snap 'f1.png'
if (-not (Key 'p' 'pause' 'f1.png' 'f2.png')) { Write-Output 'PAUSE FAILED'; exit 1 }
Start-Sleep -Seconds 1
Snap 'planet_s0.png'

$shipOut = & $py "$root\\.scratch\\tools\\node81_analyze.py" (Join-Path $out 'planet_s0.png') 'ship'
Write-Output $shipOut
if ($shipOut -notmatch '^SHIP (-?\d+) (-?\d+)') { Write-Output 'SHIP NOT FOUND'; exit 1 }
$sx = [int]$Matches[1]; $sy = [int]$Matches[2]

# place the node: verify the hover ghost first (node81 recipe), try offsets up
$placed = $false
foreach ($dy in 12, 20, 28, 8, 36) {
    $nx = $sx; $ny = $sy - $dy
    MoveTo $nx $ny
    Start-Sleep -Milliseconds 400
    Snap 'hover.png'
    $ghost = & $py "$root\\.scratch\\tools\\node81_analyze.py" (Join-Path $out 'hover.png') 'ghost' "$nx" "$ny" 40
    Write-Output ("ghost at dy={0}: {1}" -f $dy, $ghost)
    if ($ghost -match 'GHOST [1-9]') {
        ClickAt $nx $ny 'place-node'
        Start-Sleep -Seconds 2
        Snap 'node_planet.png'
        $marker = & $py "$root\\.scratch\\tools\\node81_analyze.py" (Join-Path $out 'node_planet.png') 'node' "$nx" "$ny" 60
        Write-Output ("marker {0}" -f $marker)
        if ($marker -match 'NODE [1-9]') { $placed = $true; break }
    }
}
if (-not $placed) { Write-Output 'NODE NOT PLACED'; exit 1 }

# raise prograde dv by NodeDvStepMS = 5 m/s per press, then verify visually
$prev = 'node_planet.png'
if ($UpSteps -gt 0) {
    if (-not (ForceForeground)) { Write-Output 'DV FOCUS FAILED'; exit 1 }
    for ($i = 0; $i -lt $UpSteps; $i++) {
        [WinInput]::Tap(0x26, 0x48) # VK_UP
    }
    Start-Sleep -Milliseconds 800
    Snap 'node_dv.png'
    $d = & $py "$root\\.scratch\\tools\\node81_diff.py" (Join-Path $out $prev) (Join-Path $out 'node_dv.png') 2>$null
    Write-Output ("dv diff: {0}" -f $d)
}

# commit to plan ("v plan" = Enter): marker turns gray, banner appears
if (-not (Key '{ENTER}' 'to-plan' 'node_dv.png' 'plan_planet.png')) { Write-Output 'TO-PLAN FAILED'; exit 1 }

# switch to helio view (key 3, verified by view detector)
$helio = $false
for ($try = 0; $try -lt 5 -and -not $helio; $try++) {
    if (-not (Key '3' ('helio try {0}' -f $try) '' 'helio_check.png')) { continue }
    $v = & $py "$root\\.scratch\\tools\\node106_view.py" (Join-Path $out 'helio_check.png')
    Write-Output $v
    if ($v -match 'VIEW helio') { $helio = $true }
}
if (-not $helio) { Write-Output 'HELIO FAILED'; exit 1 }
Start-Sleep -Seconds 3
Snap 'helio_t3.png'
Start-Sleep -Seconds 6
Snap 'helio_t9.png'
Start-Sleep -Seconds 11
Snap 'helio_t20.png'
Start-Sleep -Seconds 15
Snap 'helio_t35.png'
Start-Sleep -Seconds 85
Snap 'helio_t120.png'
Write-Output 'DONE'
