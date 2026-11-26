# Ticket 90 live acceptance: place node, set dv=+1570, commit, run to mid-burn, snap.
# One invocation: the game dies with the pwsh that started it (ui-automation recipe).
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition (Get-Content C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\tools\WinInput.cs -Raw)
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$out = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\kosmo-boy\issues\frames\90'
$exe = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe'
$scn = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\content\scenarios\ship-korvet.json'
$ws = New-Object -ComObject WScript.Shell

Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500
Start-Process powershell -WindowStyle Hidden -ArgumentList '-NoProfile','-Command',
    "cmd /c start '' `"$exe`" `"$scn`" -nogoman; Start-Sleep 7200"
Start-Sleep -Seconds 6
$p = Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $p) { Write-Output 'NO PROCESS'; exit 1 }
$h = $p.MainWindowHandle
[WinInput]::ShowWindow($h, 9) | Out-Null
Start-Sleep -Milliseconds 600
$r = New-Object 'WinInput+RECT'
[WinInput]::GetWindowRect($h, [ref]$r) | Out-Null
Write-Output ("rect {0},{1} {2}x{3}" -f $r.Left, $r.Top, ($r.Right-$r.Left), ($r.Bottom-$r.Top))

function Key([string]$s, [string]$label) {
    for ($i = 0; $i -lt 5; $i++) {
        [WinInput]::SetForegroundWindow($h) | Out-Null
        Start-Sleep -Milliseconds 150
        if ([WinInput]::GetForegroundWindow() -eq $h) { break }
    }
    $null = $ws.AppActivate($p.Id)
    Start-Sleep -Milliseconds 300
    [System.Windows.Forms.SendKeys]::SendWait($s)
    Start-Sleep -Milliseconds 400
    Write-Output ("key {0} fg={1}" -f $label, ([WinInput]::GetForegroundWindow() -eq $h))
}

function ClickAt($x, $y, $label) {
    [WinInput]::SetCursorPos($r.Left + $x, $r.Top + $y) | Out-Null
    Start-Sleep -Milliseconds 250
    [WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 80
    [WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 400
    Write-Output "click $label at $x,$y"
}

function Drag($x1, $y1, $x2, $y2, $label) {
    [WinInput]::SetCursorPos($r.Left + $x1, $r.Top + $y1) | Out-Null
    Start-Sleep -Milliseconds 250
    [WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 150
    for ($i = 1; $i -le 10; $i++) {
        [WinInput]::SetCursorPos(($r.Left + $x1 + [int](($x2 - $x1) * $i / 10)), ($r.Top + $y1 + [int](($y2 - $y1) * $i / 10))) | Out-Null
        Start-Sleep -Milliseconds 60
    }
    Start-Sleep -Milliseconds 200
    [WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 300
    Write-Output "drag $label $x1,$y1 -> $x2,$y2"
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

# 1) resume intro dialog, pause
ClickAt 212 112 'resume'
Key 'p' 'pause'
Start-Sleep -Seconds 2

# 2) place the node on the ballistic line above the ship
ClickAt 712 420 'place-node'
Start-Sleep -Seconds 1
Snap 'live_node.png'

# 3) dv-along slider: track ~x 723..905 at y 628, center 0 at ~800; +1570 of +-10000 -> x~831
Drag 800 628 813 628 'dv-along'
Start-Sleep -Milliseconds 500
Snap 'live_dv.png'

# 4) commit via the check button at node+(52,-44); node marker at ~(703,388)
ClickAt 755 377 'commit'
Start-Sleep -Seconds 1
Snap 'live_plan.png'

# 5) В«РґРѕ СЃРѕР±С‹С‚РёСЏВ» runs to the next event (the node burn) at high speed, drops to x1 at Burning
ClickAt 315 115 'until-event'
Start-Sleep -Seconds 25
Snap 'live_burnstart.png'

# 6) raise to x8 for the remaining burn, wait into mid-burn, pause, snap
Key '.' 'mult x2'
Key '.' 'mult x4'
Key '.' 'mult x8'
Start-Sleep -Seconds 40
Key 'p' 'pause'
Start-Sleep -Seconds 1
Snap 'live_midburn.png'
Write-Output 'DONE'
