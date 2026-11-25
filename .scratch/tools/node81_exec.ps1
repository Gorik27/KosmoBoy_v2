# Ticket 81 live acceptance, part 2: execution. Place a node, commit, warp and
# watch the burn run: tempo auto-drop banners, node disappearing after cutoff.
Add-Type -TypeDefinition (Get-Content C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\tools\WinInput.cs -Raw)
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$py = 'C:\Users\Georgiy\.dsh\dsh-runtimes\dsh-primary-runtime\dependencies\python\python.exe'
$exe = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe'
$scn = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\content\scenarios\ship-korvet.json'
$out = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\kosmo-boy\issues\frames\81'
New-Item -ItemType Directory -Force -Path $out | Out-Null
Remove-Item "$out\exec_*.png" -ErrorAction SilentlyContinue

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
    $null = ForceForeground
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

# 1) pause via the status button (center 189,116) and VERIFY the game is frozen:
#    two snaps 1.2 s apart must not differ in the status strip
ClickAt 189 116 'pause'
for ($try = 0; $try -lt 4; $try++) {
    Snap 'exec_chk1.png'
    Start-Sleep -Milliseconds 1200
    Snap 'exec_chk2.png'
    $h1 = (Get-FileHash (Join-Path $out 'exec_chk1.png')).Hash
    $h2 = (Get-FileHash (Join-Path $out 'exec_chk2.png')).Hash
    if ($h1 -eq $h2) { Write-Output 'paused ok'; break }
    Write-Output 'still running, pause again'
    ClickAt 189 116 'pause-retry'
}
Snap 'exec_s0.png'
$shipOut = Run ship @('exec_s0.png','ship')
Write-Output $shipOut
if ($shipOut -notmatch '^SHIP (-?\d+) (-?\d+)') { Write-Output 'NO SHIP'; exit 1 }
$sx = [int]$Matches[1]; $sy = [int]$Matches[2]
$nx = $sx; $ny = $sy - 30
ClickAt $nx $ny 'place-node'
Snap 'exec_node.png'
$mcOut = Run mcenter @('exec_node.png','mcenter',"$nx","$ny",'40')
if ($mcOut -notmatch '^MCENTER (-?\d+) (-?\d+)') {
    Write-Output "retry placement: $mcOut"
    Snap 'exec_s0b.png'
    $shipOut = Run ship @('exec_s0b.png','ship')
    if ($shipOut -match '^SHIP (-?\d+) (-?\d+)') {
        $sx = [int]$Matches[1]; $sy = [int]$Matches[2]
        $nx = $sx; $ny = $sy - 30
        ClickAt $nx $ny 'place-node-retry'
        Snap 'exec_node.png'
        $mcOut = Run mcenter @('exec_node.png','mcenter',"$nx","$ny",'40')
    }
}
if ($mcOut -notmatch '^MCENTER (-?\d+) (-?\d+)') { Write-Output "NO MARKER $mcOut"; exit 1 }
$mcx = [int]$Matches[1]; $mcy = [int]$Matches[2]
Write-Output $mcOut
if ($mcOut -notmatch '^MCENTER (-?\d+) (-?\d+)') { Write-Output "NO MARKER $mcOut"; exit 1 }
$mcx = [int]$Matches[1]; $mcy = [int]$Matches[2]
[WinInput]::SetCursorPos($r.Left + $mcx, $r.Top + $mcy - 30) | Out-Null
Start-Sleep -Milliseconds 250
[WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 150
for ($step = 1; $step -le 2; $step++) { MoveTo $mcx ($mcy - 30 - ($step * 6)) }
[WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 300
Write-Output 'drag done'
Snap 'exec_dragged.png'

# 2) commit via the map check button, then execute: unpause and raise warp with the
#    status "+" button (three clicks: x1 -> x2 -> x5 -> x10) and watch the phases
ClickAt ($mcx + 52) ($mcy - 44) 'commit'
Snap 'exec_committed.png'
ClickAt 189 116 'unpause'
ClickAt 93 116 'warp+1'
ClickAt 93 116 'warp+2'
ClickAt 93 116 'warp+3'
# turn (~30 s) then burn (~10 s at x1 after the auto-drop); snap through the phases
Start-Sleep -Milliseconds 2000
Snap 'exec_t1.png'
Start-Sleep -Milliseconds 2000
Snap 'exec_t2.png'
Start-Sleep -Milliseconds 2000
Snap 'exec_t3.png'
Start-Sleep -Milliseconds 2500
Snap 'exec_t4.png'
Start-Sleep -Milliseconds 2500
Snap 'exec_t5.png'
Start-Sleep -Milliseconds 2500
Snap 'exec_t6.png'
Start-Sleep -Milliseconds 2500
Snap 'exec_t7.png'
Start-Sleep -Milliseconds 2500
Snap 'exec_t8.png'
Start-Sleep -Milliseconds 2500
Snap 'exec_t9.png'
Start-Sleep -Milliseconds 2000
Snap 'exec_t10.png'
ClickAt 189 116 'pause-button'
Snap 'exec_final.png'
# 3) unpause and let the burn finish (~10 more sim-seconds at x1): the node must
#    disappear at cutoff (NodeCompleted), the journal must show burn_completed
ClickAt 189 116 'unpause-tail'
ClickAt 93 116 'tail-warp+1'
ClickAt 93 116 'tail-warp+2'
Start-Sleep -Milliseconds 7000
Snap 'exec_tail1.png'
Start-Sleep -Milliseconds 7000
Snap 'exec_tail2.png'
Start-Sleep -Milliseconds 6000
Snap 'exec_tail3.png'
ClickAt 93 116 'tail-warp+3'
ClickAt 93 116 'tail-warp+4'
Start-Sleep -Milliseconds 8000
Snap 'exec_tail4.png'
Start-Sleep -Milliseconds 5000
ClickAt 189 116 'pause-tail'
Snap 'exec_final2.png'
Write-Output ("marker_final2 {0}" -f (Run node @('exec_final2.png','node',"$mcx","$mcy",'90')))
Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
Write-Output 'DONE'
