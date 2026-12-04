# Ticket 112 live verification, PostMessage keys (foreground held by another app;
# SendKeys unfocusable). All keys are frame-verified afterwards.
$ErrorActionPreference = 'Continue'
$root = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy'
$py = 'C:\Users\Georgiy\.dsh\dsh-runtimes\dsh-primary-runtime\dependencies\python\python.exe'
$exe = "$root\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe"
$scn = "$root\content\scenarios\ship-korvet.json"
$out = "$root\.scratch\shots\live-112"
New-Item -ItemType Directory -Force -Path $out | Out-Null
Remove-Item "$out\*.png" -ErrorAction SilentlyContinue

Add-Type -TypeDefinition (Get-Content "$root\.scratch\tools\WinInput.cs" -Raw)
Add-Type -AssemblyName System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public class Pm {
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
}
'@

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

# PostMessage key tap: VK + scan; frame verification happens in the analysis step.
function KeyTap($vk, $scan, $label) {
    $down = [IntPtr](($scan -shl 16))
    $up = [IntPtr]((($scan -shl 16)) -bor 0xC0000000)
    $ok1 = [Pm]::PostMessage($h, 0x0100, [IntPtr]$vk, $down)
    Start-Sleep -Milliseconds 60
    $ok2 = [Pm]::PostMessage($h, 0x0101, [IntPtr]$vk, $up)
    Start-Sleep -Milliseconds 400
    Write-Output ("key {0} posted={1}/{2}" -f $label, $ok1, $ok2)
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
function Drag($x1, $y1, $x2, $y2, $label) {
    [WinInput]::SetCursorPos($r.Left + $x1, $r.Top + $y1) | Out-Null
    Start-Sleep -Milliseconds 250
    [WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 120
    $steps = 10
    for ($i = 1; $i -le $steps; $i++) {
        $xx = $x1 + [int](($x2 - $x1) * $i / $steps)
        $yy = $y1 + [int](($y2 - $y1) * $i / $steps)
        [WinInput]::SetCursorPos($r.Left + $xx, $r.Top + $yy) | Out-Null
        Start-Sleep -Milliseconds 40
    }
    Start-Sleep -Milliseconds 120
    [WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 400
    Write-Output ("drag {0} {1},{2} -> {3},{4}" -f $label, $x1, $y1, $x2, $y2)
}
function ShipAt($png) {
    $res = (& $py "$root\.scratch\tools\node81_analyze.py" $png 'ship') -join ' '
    return $res.Trim()
}

# --- start dialog ---
Snap '00_dialog.png'
ClickAt 212 112 'continue'
Start-Sleep -Seconds 4
Snap '01_started.png'

# --- (a) pause: lines drawn and updated while paused ---
KeyTap 0x50 0x19 'pause-on'
Start-Sleep -Seconds 2
Snap '02_pause.png'
[WinInput]::mouse_event(0x0800, 0, 0, 120, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 800
Snap '03_pause_zoom.png'
[WinInput]::mouse_event(0x0800, 0, 0, 4294967176, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 800
Snap '04_pause_unzoom.png'

# --- (b) flight: unpause (already at x1), both lines follow the ship ---
KeyTap 0x50 0x19 'pause-off'
Start-Sleep -Seconds 3
Snap '05_flight_t0.png'
Start-Sleep -Seconds 4
Snap '06_flight_t1.png'

# --- (c) accepted order: engine toggle at base speed; burst frames for the stale mark ---
KeyTap 0x20 0x39 'engine-toggle'
for ($i = 1; $i -le 8; $i++) {
    Start-Sleep -Milliseconds 200
    Snap ("07_order_{0}.png" -f $i)
}
Start-Sleep -Seconds 3
Snap '08_order_complete.png'

# --- (d) node edit: pause, place node on the line above the ship, drag it ---
$shipLine = ShipAt (Join-Path $out '08_order_complete.png')
$placed = $false
if ($shipLine -match '^SHIP (-?\d+) (-?\d+)') {
    $sx = [int]$Matches[1]; $sy = [int]$Matches[2]
    KeyTap 0x50 0x19 'pause-for-node'
    Start-Sleep -Milliseconds 800
    ClickAt $sx ($sy - 14) 'place-node'
    Start-Sleep -Seconds 2
    Snap '09_node_placed.png'
    Drag $sx ($sy - 14) ($sx + 40) ($sy - 14) 'edit-node'
    Start-Sleep -Seconds 2
    Snap '10_node_edited.png'
    $placed = $true
} else {
    Write-Output 'SHIP NOT FOUND - node step skipped'
}

if ($placed) { KeyTap 0x50 0x19 'pause-off-after-node' }
Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
Write-Output 'DONE'
