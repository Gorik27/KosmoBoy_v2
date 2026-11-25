# Ticket 81 live acceptance: place the node by clicking the ballistic line,
# verify marker + panel pixels, drag the prograde handle, commit via the
# map check button, cancel via Backspace. Recipe: docs/agents/ui-automation.md
# (keeper process, PrintWindow, ForceForeground keys, clicks without focus).
Add-Type -TypeDefinition (Get-Content C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\tools\WinInput.cs -Raw)
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$py = 'C:\Users\Georgiy\.dsh\dsh-runtimes\dsh-primary-runtime\dependencies\python\python.exe'
$exe = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe'
$scn = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\content\scenarios\ship-korvet.json'
$out = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\kosmo-boy\issues\frames\81'
New-Item -ItemType Directory -Force -Path $out | Out-Null
Remove-Item "$out\live_*.png" -ErrorAction SilentlyContinue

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

$ws = New-Object -ComObject WScript.Shell

function ForceForeground() {
    for ($i = 0; $i -lt 5; $i++) {
        [WinInput]::SetForegroundWindow($h) | Out-Null
        Start-Sleep -Milliseconds 200
        if ([WinInput]::GetForegroundWindow() -eq $h) { return $true }
    }
    return $false
}

function Key([string]$s, [string]$label) {
    $fg = ForceForeground
    $null = $ws.AppActivate($p.Id)
    Start-Sleep -Milliseconds 400
    [System.Windows.Forms.SendKeys]::SendWait($s)
    Start-Sleep -Milliseconds 500
    Write-Output ("key {0} fg={1}" -f $label, ([WinInput]::GetForegroundWindow() -eq $h))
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
    Start-Sleep -Milliseconds 120
}

# 1) resume intro dialog, then pause the sim
ClickAt 212 112 'resume'
Key 'p' 'pause'
Start-Sleep -Seconds 5
Snap 'live_s0.png'

# 2) find the ship, click 12 px above it (on the ballistic line)
$shipOut = Run ship @('live_s0.png','ship')
Write-Output $shipOut
if ($shipOut -match '^SHIP (-?\d+) (-?\d+)') {
    $sx = [int]$Matches[1]; $sy = [int]$Matches[2]
    $nx = $sx; $ny = $sy - 12
    # ghost check: hover over the line BEFORE placing the node
    MoveTo $nx $ny
    Snap 'live_ghost.png'
    Write-Output ("ghost {0}" -f (Run ghost @('live_ghost.png','ghost',"$nx","$ny",'40')))

    ClickAt $nx $ny 'place-node'
    Snap 'live_node.png'
    Write-Output ("marker {0}" -f (Run node @('live_node.png','node',"$nx","$ny",'70')))
    Write-Output ("panel {0}" -f (Run panel @('live_node.png','panel','672','533','1008','843')))
    Write-Output ("slider_before {0}" -f (Run slider @('live_node.png','slider','680','557','1020','880')))
    # second-node attempt: a click ON the line 25 px above the marker (line curvature
    # keeps it within the 14 px tolerance) must be rejected with a banner (ticket 81 В§13)
    $mcOut0 = Run mcenter @('live_node.png','mcenter',"$nx","$ny",'18')
    if ($mcOut0 -match '^MCENTER (-?\d+) (-?\d+)') {
        ClickAt ([int]$Matches[1]) ([int]$Matches[2] - 25) 'second-node-rejected'
        Snap 'live_second_rejected.png'
        Write-Output ("marker_after_second {0}" -f (Run node @('live_second_rejected.png','node',"$nx","$ny",'70')))
    }
    $mcOut = Run mcenter @('live_node.png','mcenter',"$nx","$ny",'18')
    Write-Output $mcOut

    if ($mcOut -match '^MCENTER (-?\d+) (-?\d+)') {
        $mcx = [int]$Matches[1]; $mcy = [int]$Matches[2]

        # 3) drag the prograde handle: it sits ~30 px from the marker along the
        #    velocity direction (up); press on it and pull 36 px further out.
        [WinInput]::SetCursorPos($r.Left + $mcx, $r.Top + $mcy - 30) | Out-Null
        Start-Sleep -Milliseconds 250
        [WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 150
        for ($step = 1; $step -le 6; $step++) { MoveTo $mcx ($mcy - 30 - ($step * 6)) }
        [WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 400
        Snap 'live_drag.png'
        Write-Output ("marker_after_drag {0}" -f (Run node @('live_drag.png','node',"$mcx","$mcy",'70')))
        Write-Output ("slider_after {0}" -f (Run slider @('live_drag.png','slider','680','557','1020','880')))

        # 4) commit via the map check button at (+52,-44) from the node point
        ClickAt ($mcx + 52) ($mcy - 44) 'commit'
        Snap 'live_plan.png'

        # 5) Backspace cancels the planned maneuver (cancel_maneuver order)
        Key '{BACKSPACE}' 'backspace'
        Snap 'live_after_cancel.png'
        Write-Output ("marker_after_cancel {0}" -f (Run node @('live_after_cancel.png','node',"$mcx","$mcy",'70')))
        Write-Output ("panel_after_cancel {0}" -f (Run panel @('live_after_cancel.png','panel','672','533','1008','843')))
    }
    else {
        Write-Output 'NO MARKER CENTER'
    }
}
else {
    Write-Output 'NO SHIP PIXELS'
}

Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
Write-Output 'DONE'

