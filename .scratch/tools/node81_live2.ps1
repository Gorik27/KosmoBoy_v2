# Ticket 81 live acceptance part 2: collapse/reopen of the node editor.
# Place the node, drag dV, commit via the map check (collapse), click the node
# (reopen), close via the panel X (collapse or remove), click the node again,
# then drag the node along the line and verify it stays in the same revolution.
Add-Type -TypeDefinition (Get-Content C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\tools\WinInput.cs -Raw)
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$py = 'C:\Users\Georgiy\.dsh\dsh-runtimes\dsh-primary-runtime\dependencies\python\python.exe'
$exe = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe'
$scn = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\content\scenarios\ship-korvet.json'
$out = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\kosmo-boy\issues\frames\81'
New-Item -ItemType Directory -Force -Path $out | Out-Null
Remove-Item "$out\live2_*.png" -ErrorAction SilentlyContinue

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

ClickAt 212 112 'resume'
Snap 'live2_s0.png'
$shipOut = Run ship @('live2_s0.png','ship')
Write-Output $shipOut
if ($shipOut -match '^SHIP (-?\d+) (-?\d+)') {
    $sx = [int]$Matches[1]; $sy = [int]$Matches[2]
    $nx = $sx; $ny = $sy - 30

    ClickAt $nx $ny 'place-node'
    Snap 'live2_node.png'
    $mcOut = Run mcenter @('live2_node.png','mcenter',"$nx","$ny",'18')
    Write-Output $mcOut
    if ($mcOut -match '^MCENTER (-?\d+) (-?\d+)') {
        $mcx = [int]$Matches[1]; $mcy = [int]$Matches[2]

        # drag the prograde handle so dV becomes non-zero
        [WinInput]::SetCursorPos($r.Left + $mcx, $r.Top + $mcy - 30) | Out-Null
        Start-Sleep -Milliseconds 250
        [WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 150
        for ($step = 1; $step -le 6; $step++) { MoveTo $mcx ($mcy - 30 - ($step * 6)) }
        [WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 400

        # commit via the map check button: the editor must collapse, marker stays
        ClickAt ($mcx + 52) ($mcy - 44) 'commit'
        Snap 'live2_plan.png'
        Write-Output ("panel_after_commit {0}" -f (Run panel @('live2_plan.png','panel','672','533','1008','843')))
        Write-Output ("marker_after_commit {0}" -f (Run node @('live2_plan.png','node',"$mcx","$mcy",'40')))

        # click the collapsed node: editing must reopen
        ClickAt $mcx $mcy 'reopen'
        Snap 'live2_reopen.png'
        Write-Output ("panel_after_reopen {0}" -f (Run panel @('live2_reopen.png','panel','672','533','1008','843')))

        # close via the panel X header button: dV is non-zero -> collapse, marker stays
        ClickAt 984 474 'panel-close'
        Snap 'live2_closed.png'
        Write-Output ("panel_after_close {0}" -f (Run panel @('live2_closed.png','panel','672','533','1008','843')))
        Write-Output ("marker_after_close {0}" -f (Run node @('live2_closed.png','node',"$mcx","$mcy",'40')))

        # reopen and drag the node marker along the line: time stays in the same revolution
        ClickAt $mcx $mcy 'reopen-2'
        Snap 'live2_reopen2.png'
        Write-Output ("panel_after_reopen2 {0}" -f (Run panel @('live2_reopen2.png','panel','672','533','1008','843')))
        [WinInput]::SetCursorPos($r.Left + $mcx, $r.Top + $mcy) | Out-Null
        Start-Sleep -Milliseconds 250
        [WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 150
        MoveTo ($mcx - 20) ($mcy - 20)
        MoveTo ($mcx - 40) ($mcy - 40)
        MoveTo ($mcx - 40) ($mcy - 80)
        [WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 400
        Snap 'live2_nodedrag.png'
        Write-Output ("marker_after_nodedrag {0}" -f (Run node @('live2_nodedrag.png','node',($mcx - 40),($mcy - 80),'50')))
    }
    else { Write-Output 'NO MARKER CENTER' }
}
else { Write-Output 'NO SHIP PIXELS' }

Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
Write-Output 'DONE'
