# Ticket 95 runtime verification: zoom keeps camera center in tracking mode,
# zoom-to-cursor after manual pan, re-anchor (level switch) resets manual offset.
# Copied from .scratch/tools/verify_43_run4.ps1 (proven recipe), per docs/agents/ui-automation.md.
Add-Type -TypeDefinition (Get-Content C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\tools\WinInput.cs -Raw)
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition 'using System.Runtime.InteropServices; public class KbLayout { [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr LoadKeyboardLayout(string pwszKLID, uint Flags); }'

$exe = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe'
$scn = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\content\scenarios\ship-korvet.json'
$out = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy\.scratch\kosmo-boy\issues\frames\95'
New-Item -ItemType Directory -Force -Path $out | Out-Null
Remove-Item "$out\*.png" -ErrorAction SilentlyContinue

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
Write-Output ("rect L={0} T={1} R={2} B={3}" -f $r.Left, $r.Top, $r.Right, $r.Bottom)
$w = $r.Right - $r.Left
$ht = $r.Bottom - $r.Top
# window-relative client center estimate (title bar ~31px)
$cx = [int]($w / 2)
$cy = [int](31 + ($ht - 31) / 2)

function Snap($name) {
    $bmp = New-Object System.Drawing.Bitmap($w, $ht)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::Black)
    $hdc = $g.GetHdc()
    $ok = [WinInput]::PrintWindow($h, $hdc, 2)
    $g.ReleaseHdc($hdc); $g.Dispose()
    $path = Join-Path $out $name
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Output ("saved {0} (printwindow={1})" -f $name, $ok)
}

function Wheel($x, $y, $delta) {
    [WinInput]::SetCursorPos($r.Left + $x, $r.Top + $y) | Out-Null
    Start-Sleep -Milliseconds 120
    [WinInput]::mouse_event(0x0800, 0, 0, $delta, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 250
}

function Key([string]$s, [string]$label) {
    $null = [WinInput]::LoadKeyboardLayout('00000409', 1)
    $ws = New-Object -ComObject WScript.Shell
    for ($i = 0; $i -lt 5; $i++) {
        [WinInput]::SetForegroundWindow($h) | Out-Null
        Start-Sleep -Milliseconds 200
        if ([WinInput]::GetForegroundWindow() -eq $h) { break }
    }
    $null = $ws.AppActivate($p.Id)
    Start-Sleep -Milliseconds 400
    [System.Windows.Forms.SendKeys]::SendWait($s)
    Start-Sleep -Milliseconds 700
    Write-Output ("key {0} fgOk={1}" -f $label, ([WinInput]::GetForegroundWindow() -eq $h))
}

function Drag($x0, $y0, $dx, $dy) {
    # Pan is bound to the middle button (GameView.OnPointerPressed); left drag
    # places maneuver nodes or is captured by body hits.
    [WinInput]::SetCursorPos($r.Left + $x0, $r.Top + $y0) | Out-Null
    Start-Sleep -Milliseconds 150
    [WinInput]::mouse_event(0x0020, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 120
    for ($i = 1; $i -le 15; $i++) {
        [WinInput]::SetCursorPos($r.Left + $x0 + [int]($dx * $i / 15), $r.Top + $y0 + [int]($dy * $i / 15)) | Out-Null
        Start-Sleep -Milliseconds 40
    }
    Start-Sleep -Milliseconds 150
    [WinInput]::mouse_event(0x0040, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 400
}
# resume via the intro button
[WinInput]::SetCursorPos($r.Left + 212, $r.Top + 112) | Out-Null
Start-Sleep -Milliseconds 250
[WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 80
[WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Seconds 3

# 1) tracking-mode zoom: wheel x3 up at cursor offset (150,-100) from client center
Snap 'f0-tracking.png'
$zoomX = $cx + 150; $zoomY = $cy - 100
Wheel $zoomX $zoomY 120; Wheel $zoomX $zoomY 120; Wheel $zoomX $zoomY 120
Snap 'f1-zoom-tracking.png'

# 2) manual pan: middle-drag from EMPTY space away from bodies and panels
#    (body hit rects swallow presses before pan);
#    drag by (-150,-100) to keep the cursor inside the window.
Drag 1000 700 -150 -100
Snap 'f2-panned.png'

# 3) zoom after pan: same offset cursor, expect zoom-to-cursor
Wheel $zoomX $zoomY 120; Wheel $zoomX $zoomY 120; Wheel $zoomX $zoomY 120
Snap 'f3-zoom-panned.png'

# 4) re-anchor: planet level then back to ship level. Key delivery is flaky
#    (~50% per press), so send each level key up to 3 times with a frame per attempt.
foreach ($i in 1..3) { Key '2' "planet-$i"; Start-Sleep -Milliseconds 900; Snap "fa-$i.png" }
foreach ($i in 1..3) { Key '1' "ship-$i"; Start-Sleep -Milliseconds 900; Snap "fb-$i.png" }

# 5) zoom after re-anchor: ship must stay at client center
Wheel $zoomX $zoomY 120; Wheel $zoomX $zoomY 120; Wheel $zoomX $zoomY 120
Snap 'f5-zoom-anchored.png'

Write-Output 'DONE'
