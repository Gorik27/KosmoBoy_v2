# Ticket 112, live check (d) — run 2: node with a real dv (panel presets), then the node is
# edited by dragging it along its orbit ring twice (P->Q, Q->P), then both lines in flight.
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
public class PmL2 {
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
function Fg { return ([PmL2]::GetForegroundWindow() -eq $h) }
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
    $null = [PmL2]::PostMessage($h, 0x0100, [IntPtr]$vk, $down)
    Start-Sleep -Milliseconds 60
    $null = [PmL2]::PostMessage($h, 0x0101, [IntPtr]$vk, $up)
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
Snap 'N00_dialog.png'
ClickAt 212 112 'continue'
Start-Sleep -Seconds 3
KeyTap 0x50 0x19 'pause'
Start-Sleep -Seconds 1
Snap 'N01_paused.png'
$pick = (& $py "$root\.scratch\tools\pick112b.py" (Join-Path $out 'N01_paused.png')) -join ' ; '
Write-Output $pick
if ($pick -match 'PICK P=(\d+),(\d+) Q=(\d+),(\d+)') {
    $nx = [int]$Matches[1]; $ny = [int]$Matches[2]
    $tx = [int]$Matches[3]; $ty = [int]$Matches[4]
    ClickAt $nx $ny 'place-node'
    Start-Sleep -Seconds 2
    Snap 'N02_node.png'
    # node panel (fixed top-left): presets "круговая" (135,389) and "сброс" (234,389)
    ClickAt 234 389 'preset-sbros'
    Start-Sleep -Seconds 2
    Snap 'N03_preset.png'
    DragA $nx $ny $tx $ty 'node-drag-PQ'
    Start-Sleep -Seconds 2
    Snap 'N04_drag_Q.png'
    DragA $tx $ty $nx $ny 'node-drag-QP'
    Start-Sleep -Seconds 2
    Snap 'N05_drag_P.png'
    KeyTap 0x50 0x19 'unpause'
    Start-Sleep -Milliseconds 1500
    Snap 'N06_flight1.png'
    Start-Sleep -Milliseconds 1500
    Snap 'N07_flight2.png'
    KeyTap 0x50 0x19 'pause'
    Start-Sleep -Milliseconds 600
    Snap 'N08_paused_again.png'
} else {
    Write-Output 'PICK FAILED - node step skipped'
}
Get-Process -Name KosmoBoy -ErrorAction SilentlyContinue | Stop-Process -Force
Write-Output 'DONE'
