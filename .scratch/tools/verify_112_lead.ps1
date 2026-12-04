# Ticket 112, live check (d) — orchestrator's run in the DEFAULT ship-level view
# (2 000 km ~ 100 px): node edit by dragging the node along its orbit ring. Grab point P and
# target Q come from pick112b.py (on the ring, 40 and 95 px ahead of the ship). Three drag
# variants, a frame after each, then both lines in flight after the edit.
$ErrorActionPreference = 'Continue'
$root = 'C:\Users\Georgiy\dsh_workspace\KosmoBoy'
$py = 'C:\Users\Georgiy\.dsh\dsh-runtimes\dsh-primary-runtime\dependencies\python\python.exe'
$exe = "$root\src\KosmoBoy.App\bin\Debug\net10.0\KosmoBoy.exe"
$scn = "$root\content\scenarios\ship-korvet.json"
$out = "$root\.scratch\shots\live-112-lead"
New-Item -ItemType Directory -Force -Path $out | Out-Null
Add-Type -TypeDefinition (Get-Content "$root\.scratch\tools\WinInput.cs" -Raw)
Add-Type -AssemblyName System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public class PmL {
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
}
'@
Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500
Start-Process powershell -WindowStyle Hidden -ArgumentList '-NoProfile','-Command', "cmd /c start '' `"$exe`" `"$scn`" -nogoman; Start-Sleep 7200"
Start-Sleep -Seconds 6
$p = Get-Process -Name KosmoBoy | Select-Object -First 1
$h = $p.MainWindowHandle
[WinInput]::ShowWindow($h, 9) | Out-Null
Start-Sleep -Milliseconds 600
$r = New-Object 'WinInput+RECT'
[WinInput]::GetWindowRect($h, [ref]$r) | Out-Null
$w = $r.Right - $r.Left; $ht = $r.Bottom - $r.Top
function Fg { return ([PmL]::GetForegroundWindow() -eq $h) }
Write-Output ("win {0}x{1} at {2},{3} fg={4}" -f $w, $ht, $r.Left, $r.Top, (Fg))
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
function KeyTap($vk, $scan, $label) {
    $down = [IntPtr]($scan -shl 16)
    $up = [IntPtr](($scan -shl 16) -bor 0xC0000000)
    $null = [PmL]::PostMessage($h, 0x0100, [IntPtr]$vk, $down)
    Start-Sleep -Milliseconds 60
    $null = [PmL]::PostMessage($h, 0x0101, [IntPtr]$vk, $up)
    Start-Sleep -Milliseconds 400
    Write-Output ("key {0}" -f $label)
}
function ClickAt($x, $y, $label) {
    [WinInput]::SetCursorPos($r.Left + $x, $r.Top + $y) | Out-Null
    Start-Sleep -Milliseconds 300
    [WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 80
    [WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 500
    Write-Output ("click {0} at {1},{2}" -f $label, $x, $y)
}
function DragA($x1, $y1, $x2, $y2, $label) {
    [WinInput]::SetCursorPos($r.Left + $x1, $r.Top + $y1) | Out-Null
    Start-Sleep -Milliseconds 300
    [WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 150
    $steps = 12
    for ($i = 1; $i -le $steps; $i++) {
        $nx = $r.Left + $x1 + [int](($x2 - $x1) * $i / $steps)
        $ny = $r.Top + $y1 + [int](($y2 - $y1) * $i / $steps)
        [WinInput]::SetCursorPos($nx, $ny) | Out-Null
        Start-Sleep -Milliseconds 120
    }
    Start-Sleep -Milliseconds 150
    [WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 600
    Write-Output ("dragA {0} ({1},{2})->({3},{4}) fg={5}" -f $label, $x1, $y1, $x2, $y2, (Fg))
}
function DragB($x1, $y1, $x2, $y2, $label) {
    [WinInput]::SetCursorPos($r.Left + $x1, $r.Top + $y1) | Out-Null
    Start-Sleep -Milliseconds 300
    [WinInput]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 150
    $steps = 12
    $dx = [int](($x2 - $x1) / $steps); $dy = [int](($y2 - $y1) / $steps)
    for ($i = 1; $i -le $steps; $i++) {
        [WinInput]::mouse_event(0x0001, $dx, $dy, 0, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 120
    }
    Start-Sleep -Milliseconds 150
    [WinInput]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 600
    Write-Output ("dragB {0} ({1},{2})->({3},{4}) fg={5}" -f $label, $x1, $y1, $x2, $y2, (Fg))
}
Snap 'M00_dialog.png'
ClickAt 212 112 'continue'
Start-Sleep -Seconds 3
Write-Output ("fg after continue: {0}" -f (Fg))
KeyTap 0x50 0x19 'pause'
Start-Sleep -Seconds 1
Snap 'M01_paused.png'
$pick = (& $py "$root\.scratch\tools\pick112b.py" (Join-Path $out 'M01_paused.png')) -join ' ; '
Write-Output $pick
if ($pick -match 'PICK P=(\d+),(\d+) Q=(\d+),(\d+)') {
    $nx = [int]$Matches[1]; $ny = [int]$Matches[2]
    $tx = [int]$Matches[3]; $ty = [int]$Matches[4]
    ClickAt $nx $ny 'place-node'
    Start-Sleep -Seconds 5
    Snap 'M02_node.png'
    Write-Output ("fg after node click: {0}" -f (Fg))
    DragA $nx $ny $tx $ty 'node-drag-A'
    Start-Sleep -Seconds 2
    Snap 'M03_dragA.png'
    DragB $tx $ty $nx $ny 'node-drag-B-back'
    Start-Sleep -Seconds 2
    Snap 'M04_dragB.png'
    DragA $nx $ny $tx $ty 'node-drag-A2'
    Start-Sleep -Seconds 2
    Snap 'M05_dragA2.png'
    KeyTap 0x50 0x19 'unpause'
    Start-Sleep -Milliseconds 1500
    Snap 'M06_flight1.png'
    Start-Sleep -Milliseconds 1500
    Snap 'M07_flight2.png'
    KeyTap 0x50 0x19 'pause'
    Start-Sleep -Milliseconds 600
    Snap 'M08_paused_again.png'
} else {
    Write-Output 'PICK FAILED - node step skipped'
}
Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
Write-Output 'DONE'
